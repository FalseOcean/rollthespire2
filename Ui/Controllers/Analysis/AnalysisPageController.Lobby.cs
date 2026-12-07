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

    // A lobby supplies the run setup even before the player has entered a seed.
    internal bool ReadCustomOpeningLobby(StartRunLobby? lobby)
    {
        var config = lobby is null ? null : LobbyUnlockReadout.SearchConfiguration(lobby);
        if (config?.Modifiers.Any(m => OpeningCardAction.For(m.Id) != null) != true)
        {
            if (_usingCustomLobby)
            {
                ClearSeedLibraryOverrides();
                SetPartyDraft(null);
                var saved = _persistence.PredictorContext;
                var role = ModelKey.TryParseExact(saved.CharacterKey, out var key) && key.IsValid ? key : BaseGameModelKeys.Characters.Silent;
                _page.SetPredictorContext(role, saved.Ascension, 1, 0, saved.AncientOptionConditions,
                    saved.PreferredOpeningRouteId, saved.PreferredOpeningChoiceSlotIndex >= 0 ? saved.PreferredOpeningChoiceSlotIndex : null,
                    saved.PreferredRewardRouteGroupId, false);
                RestorePartyConfiguration(saved, true);
                AnalyzeIfSeedEntered();
            }
            return true;
        }
        bool solo = LobbyUnlockReadout.IsSingleplayer(lobby!);
        var players = solo ? lobby!.Players.ToArray() : LobbyUnlockReadout.ReadSearchPartyPlayers(lobby!, SeedPredictionInputLimits.MaximumPlayers);
        if (players is not { Length: > 0 } || solo && players.Length != 1 ||
            players.Any(p => p.character == null || p.unlockState?.UnlockedEpochs == null || p.unlockState.EncountersSeen == null))
            return false;
        var roster = players.Select((p, slot) => new SeedLibraryPlayer(slot, new ModelKey("CHARACTER", p.character.Id.Entry),
            LobbyUnlockReadout.Copy(p.unlockState), "CapturedLobbySlot", AncientOptionConditionProfile.BroadDefault, SearchQuery.Empty, null)).ToArray();
        int selected = Array.FindIndex(players, p => p.id == lobby!.NetService.NetId);
        if (selected < 0) return false;

        ClearSeedLibraryOverrides();
        _usingCustomLobby = true;
        _partySelections.Clear();
        _partyExplicitSelections.Clear();
        int ascension = config.BaseMode == "Dread" ? 10 : lobby!.Ascension;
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
        _page.SetSearchRunConfiguration(config);
        AnalyzeIfSeedEntered();
        return true;
    }

    private void AnalyzeIfSeedEntered()
    {
        if (ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, _page.CurrentDraft.RawSeed, out _, out _))
            AnalyzeCurrentDraft();
    }

    private RuntimeContextAuthoritySnapshot BindOpeningCardPools(RuntimeContextAuthoritySnapshot authority, SerializableUnlockState unlocks)
    {
        if (!_page.HasCustomOpeningCards) return authority;
        try { return CustomCharacterCardPoolCapture.Bind(authority, _page.OpeningConfiguration, () => UnlockState.FromSerializable(unlocks)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportAuxiliaryFailure(ex, "CustomOpeningCardPools", _page.CurrentDraft.RawSeed);
            return authority;
        }
    }
}
