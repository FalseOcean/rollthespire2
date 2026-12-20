using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private const string DataUnavailable = "predictor.environment.unavailable";
    private const string CharacterUnavailable = "predictor.environment.character";

    private void InitializeEnvironment(SeedSearchEnvironment environment)
    {
        BindEnvironment(environment);
        _page.EnvironmentPicker.ItemSelected += index =>
        {
            var picker = _page.EnvironmentPicker;
            if (!HasLiveRunPredictionBinding && !_persistence.Runtime.Receiving)
            {
                var selected = (SeedSearchEnvironment)picker.GetItemId((int)index);
                _persistence.SetSearchEnvironment(selected);
                // A record may be in a different environment to the workbench.
                // Choosing the existing preference raises no workspace event.
                if (_page.EnvironmentMode != _persistence.SearchEnvironment)
                    ChangeEnvironment(_persistence.SearchEnvironment);
            }
            picker.Select(picker.GetItemIndex((int)_page.EnvironmentMode));
        };
        void Subscribe()
        {
            _persistence.SearchEnvironmentChanged += ChangeEnvironment;
            RefreshEnvironmentLock();
        }
        if (_page.IsInsideTree()) Subscribe();
        _page.TreeEntered += Subscribe;
        _page.TreeExiting += () => _persistence.SearchEnvironmentChanged -= ChangeEnvironment;
        _page.VisibilityChanged += RefreshEnvironmentLock;
    }

    internal void RefreshEnvironmentLock() =>
        _page.EnvironmentPicker.Disabled = HasLiveRunPredictionBinding || _persistence.Runtime.Receiving;

    private void BindEnvironment(SeedSearchEnvironment mode)
    {
        OrdinarySearchData? data = null;
        IReadOnlyList<ModelKey> characters;
        if (mode == SeedSearchEnvironment.Ordinary)
            characters = OrdinarySearchData.TryGet(_runtime.Detection.NormalizedVersion, out data)
                ? data.Characters : BaseGameModelKeys.Characters.All;
        else characters = RuntimeCharacterCatalogCapture.Capture().EffectiveCharacters;
        _page.SetEnvironment(mode, data, characters);
        RefreshEnvironmentLock();
    }

    private void ResetEnvironment(SeedSearchEnvironment mode, string? liveSeed = null)
    {
        _page.InvalidateEnvironment(liveSeed);
        ClearSeedLibraryOverrides();
        _lastFeedbackInputs = null;
        _feedbackPartySelections = null;
        LastAttemptedRequestId = null;
        _lastPredictionUnlocks = null;
        _partySelections.Clear();
        _partyExplicitSelections.Clear();
        _partyDraft = _lastPartyDraft = null;
        _soloDraft = null;
        _soloSelection = default;
        _sourcePartyDraftKey = _partySelectionSeed = "";
        _pendingCustomLobby = null;
        BindEnvironment(mode);
    }

    private string? OrdinaryIssue(AnalysisRequestDraft draft)
    {
        if (!_page.UsesOrdinaryEnvironment) return null;
        if (_page.OrdinaryData is not { } data) return DataUnavailable;
        if (!data.Characters.Contains(draft.CharacterKey) ||
            _partyDraft?.Players.Any(p => p.Slot != draft.PlayerSlotIndex && !data.Characters.Contains(p.Character)) == true)
            return CharacterUnavailable;
        return null;
    }

    private void ChangeEnvironment(SeedSearchEnvironment selected)
    {
        if (HasLiveRunPredictionBinding || selected == _page.EnvironmentMode) return;
        var current = _page.CurrentDraft;
        var roster = _partyDraft;
        var rules = roster is null ? _librarySoloCustomRun : roster.Query.CustomRun;
        bool fromLobby = _usingCustomLobby;
        ResetEnvironment(selected);
        _usingCustomLobby = fromLobby;
        if (roster is null) _librarySoloCustomRun = rules;
        var saved = _persistence.PredictorFor(selected);
        // The player is comparing the same seed and ordered roster. Choices,
        // physical pools and seat progress belong only to the target source.
        if (roster is not null)
        {
            var prior = saved?.Party;
            bool sameRoster = prior is not null && prior.Players.Select(p => p.Character)
                .SequenceEqual(roster.Players.Select(p => p.Character));
            var players = roster.Players.Select(p =>
            {
                if (selected == SeedSearchEnvironment.Compatible && sameRoster)
                {
                    var previous = prior!.Players[p.Slot];
                    return new WorkbenchPlayerDraft(p.Slot, p.Character, LobbyUnlockReadout.Copy(previous.Unlocks), previous.UnlockSource);
                }
                return new WorkbenchPlayerDraft(p.Slot, p.Character, FullUnlocks(), "AssumedFullyUnlocked");
            }).ToArray();
            _partyDraft = _lastPartyDraft = new WorkbenchSearchDraft(players[0].Character, current.Ascension,
                SearchQuery.Empty with { CustomRun = rules, Players = roster.Query.Players.Select(p => new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty)
                    { AncientPremises = p.AncientPremises }).ToArray() }, roster.AncientPremises)
                { Mode = WorldGameMode.Multiplayer, Environment = selected, Players = players };
            _partySelectionSeed = current.RawSeed;
            if (sameRoster && saved!.PartySeed == current.RawSeed && prior!.Ascension == current.Ascension &&
                prior.GameVersion == _runtime.Detection.NormalizedVersion && prior.Profile == _runtime.Profile.ProfileId)
                InstallPartySelections(prior, true);
        }
        else if (saved is not null) RestorePartyConfiguration(saved, false);
        _page.ConfigureParty(current.PlayersCount);
        _page.SetSearchRunConfiguration(rules);
        var pick = _partySelections.GetValueOrDefault(current.PlayerSlotIndex);
        if (roster is null && saved is { PlayersCount: 1 } && saved.Seed == current.RawSeed &&
            saved.Ascension == current.Ascension && saved.CharacterKey == current.CharacterKey.Serialized)
            pick = (saved.PreferredOpeningChoiceSlotIndex >= 0 ? saved.PreferredOpeningChoiceSlotIndex : null,
                saved.PreferredOpeningRouteId);
        _page.SetPredictorContext(current.CharacterKey, current.Ascension, current.PlayersCount, current.PlayerSlotIndex,
            current.AncientOptionConditions, pick.Route ?? "", pick.Choice, "", false);
        if (OrdinaryIssue(current) is { } issue) _page.ShowAnalysisFailure(issue);
        else if (_page.HasVisibleSeed) AnalyzeCurrentDraft();
        else PersistPartyConfiguration();
    }

    private SerializableUnlockState? FullUnlocks() => _page.UsesOrdinaryEnvironment
        ? _page.OrdinaryData?.FullUnlocks() : UnlockState.all.ToSerializable();

    private WorkbenchSearchDraft ForEnvironment(WorkbenchSearchDraft draft)
    {
        if (_page.OrdinaryData is not { } ordinary) return draft;
        return draft with
        {
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
            Players = draft.Players.Select(p => p with
                { Unlocks = ordinary.FullUnlocks(), UnlockSource = "AssumedFullyUnlocked" }).ToArray()
        };
    }

    // Old analyses used live content. Never infer vanilla from an all-unlocked
    // account. Opening a record leaves the editor and any running search alone.
    internal void UseRecordEnvironment(SeedSearchEnvironment? environment, string? liveSeed = null)
    {
        var mode = environment ?? SeedSearchEnvironment.Compatible;
        if (mode != _page.EnvironmentMode) ResetEnvironment(mode, liveSeed);
        if (_page.UsesOrdinaryEnvironment && _page.OrdinaryData is null)
            throw new InvalidOperationException(DataUnavailable);
    }
}
