using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private bool _usingCustomLobby;
    private string? _pendingCustomLobby;

    // A lobby supplies the run setup even before the player has entered a seed.
    internal bool ReadCustomOpeningLobby(StartRunLobby? lobby, bool retry = false)
    {
        if (_page.UsesOrdinaryEnvironment && _page.OrdinaryData is null) return true;
        var pending = _pendingCustomLobby;
        _pendingCustomLobby = null;
        if (retry && pending is not null && !_usingCustomLobby) return true;
        var config = lobby is null ? null : LobbyUnlockReadout.SearchConfiguration(lobby);
        bool dread = DreadSearchRules.IsDread(config);
        // Vintage replaces combat cards and Big Game Hunter changes the map.
        // Neither deals an opening card, but both require the actual lobby.
        bool standard = config is { BaseMode: "Standard", Modifiers.Length: > 0 };
        if (config == null || !dread && !standard && !config.Modifiers.Any(m => OpeningCardAction.For(m.Id) != null))
        {
            if (_usingCustomLobby) { RestoreBeforeCustomLobby(); AnalyzeIfSeedEntered(); }
            return true;
        }
        bool solo = LobbyUnlockReadout.IsSingleplayer(lobby!);
        var players = solo ? lobby!.Players.ToArray() : LobbyUnlockReadout.ReadSearchPartyPlayers(lobby!, SeedPredictionInputLimits.MaximumPlayers);
        if (players is not { Length: > 0 } || solo && players.Length != 1 || players.Any(p => p.character == null)) return false;
        int selected = Array.FindIndex(players, p => p.id == lobby!.NetService.NetId);
        if (selected < 0) return false;
        if (!_page.UsesOrdinaryEnvironment && players.Any(p => !LobbyUnlockReadout.HasProgress(p.unlockState)))
        {
            if (solo) return false;
            // As in party search, preserve known seats and state the full-unlock
            // assumption for unread seats. Retry only while this lobby is active.
            _pendingCustomLobby = System.Text.Json.JsonSerializer.Serialize(new
            {
                selected, config, lobby!.Ascension,
                roster = players.Select(p => new { p.id, p.slotId, p.character.Id.Entry, p.unlockState })
            });
            if (retry && pending == _pendingCustomLobby) return false;
        }
        var roster = players.Select((p, slot) =>
        {
            var (unlocks, source) = _page.OrdinaryData is { } data
                ? (data.FullUnlocks(), "AssumedFullyUnlocked")
                : LobbyUnlockReadout.ReadSeatUnlocks(p.unlockState);
            return new SeedLibraryPlayer(slot, new ModelKey("CHARACTER", p.character.Id.Entry),
                unlocks, source, AncientOptionConditionProfile.BroadDefault, SearchQuery.Empty, null);
        }).ToArray();

        ClearSeedLibraryOverrides();
        _usingCustomLobby = true;
        _partySelections.Clear();
        _partyExplicitSelections.Clear();
        int ascension = dread ? DreadSearchRules.Ascension : lobby!.Ascension;
        var seat = roster[selected];
        _partyDraft = solo ? null : PartyDraftFromContext(new SeedLibraryContext(_runtime.Detection.NormalizedVersion,
            _runtime.Profile.ProfileId, WorldGameMode.Multiplayer, ascension, roster, selected) { CustomRun = config });
        _partySelectionSeed = _page.CurrentDraft.RawSeed;
        if (solo)
        {
            _librarySoloCustomRun = config;
            _librarySoloUnlocks = seat.Unlocks;
            _librarySoloUnlockSource = seat.UnlockSource;
        }
        _page.ConfigureParty(roster.Length);
        _page.SetPredictorContext(seat.Character, ascension, roster.Length, selected, seat.AncientPremises, "", null, "", false);
        _page.SetSearchRunConfiguration(config, lobbySources: roster.Select(p => p.UnlockSource).ToArray());
        AnalyzeIfSeedEntered();
        return _pendingCustomLobby is null;
    }

    private void RestoreBeforeCustomLobby()
    {
        ClearSeedLibraryOverrides();
        SetPartyDraft(null);
        var saved = _persistence.PredictorContext;
        var role = ModelKey.TryParseExact(saved.CharacterKey, out var key) && key.IsValid ? key : BaseGameModelKeys.Characters.Silent;
        _page.SetPredictorContext(role, saved.Ascension, 1, 0, saved.AncientOptionConditions,
            saved.PreferredOpeningRouteId, saved.PreferredOpeningChoiceSlotIndex >= 0 ? saved.PreferredOpeningChoiceSlotIndex : null,
            saved.PreferredRewardRouteGroupId, false);
        RestorePartyConfiguration(saved, true);
    }

    private void AnalyzeIfSeedEntered()
    {
        if (ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, _page.CurrentDraft.RawSeed, out _, out _))
            AnalyzeCurrentDraft();
    }

    private RuntimeContextAuthoritySnapshot BindOpeningCardPools(RuntimeContextAuthoritySnapshot authority, SerializableUnlockState unlocks)
    {
        if (_page.UsesOrdinaryEnvironment || !_page.HasCustomCombatRewards) return authority;
        try { return CustomCharacterCardPoolCapture.Bind(authority, _page.OpeningConfiguration, () => UnlockState.FromSerializable(unlocks)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportAuxiliaryFailure(ex, "CustomOpeningCardPools", _page.CurrentDraft.RawSeed);
            return authority;
        }
    }
}
