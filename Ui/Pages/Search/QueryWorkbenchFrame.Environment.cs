using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    // A stored query represents one active roster. In memory the two modes
    // and even temporarily absent seats belong to the same environment.
    private readonly Dictionary<SeedSearchEnvironment, Action> _parkedEditors = [];
    private WorkbenchSearchDraft? _firstActive, _firstOther;

    internal void SaveEnvironmentDraft(SeedSearchEnvironment previous)
    {
        _firstActive = _firstOther = null;
        if (!_restored || _loadFailed || OrdinarySearchUnavailable) return;
        try
        {
            _firstActive = CaptureInputs(editorOnly: true).WithoutCapturedAuthority() with { Environment = previous };
            _persistence.SaveWorkbench(_firstActive);
        }
        catch (Exception error) { AuxiliaryFailure(error, "DraftSave"); }
        if (_parkedEditors.Count > 0 || !_multiplayer && !_partyConfigured) return;

        // Only the first visit can inherit compatible inputs. Read the inactive
        // mode while still bound to the original catalogs and local profile.
        var current = (_multiplayer, _seat);
        try
        {
            _multiplayer = !_multiplayer;
            _seat = 0;
            if (RefreshEditorContexts(false))
                _firstOther = CaptureInputs(editorOnly: true).WithoutCapturedAuthority() with { Environment = previous };
        }
        catch (Exception error) { AuxiliaryFailure(error, "DraftCapture"); }
        finally { (_multiplayer, _seat) = current; }
    }

    private Action ParkEditors()
    {
        DiscardClearUndo();
        var solo = _soloDrafts.Park();
        var party = _partyDrafts.Park();
        var maps = _actInformationEditor.ParkMaps();
        var ancients = _ancientEditor.ParkSharedAncients();
        var events = _eventEditor.ParkSharedEvents();
        var chests = _relicEditor.ParkChests();
        var mode = (_multiplayer, _seat, _soloCharacter, _soloAscension, _partyAscension, _partyConfigured);
        var roster = _seatCharacters.ToArray();
        var unlocks = _lobbyUnlocks.ToArray();
        var sources = _partyUnlockSources.ToArray();
        var config = (_soloCustomRun, _partyCustomRun, _soloLobbyUnlocks, _readLobby);
        var special = (_fishingRodDrawResearch, _fishingRodDrawRequirements, _manualFamilyOrder);
        var binding = _lobbyBinding;
        _multiplayer = _partyConfigured = false;
        _seat = 0;
        _soloCharacter = NewSeatCharacter();
        _soloAscension = _partyAscension = 10;
        Array.Fill(_seatCharacters, _soloCharacter);
        _soloCustomRun = _partyCustomRun = null;
        _soloLobbyUnlocks = null;
        _readLobby = null;
        _manualFamilyOrder = null;
        _fishingRodDrawResearch = false;
        _fishingRodDrawRequirements = null;
        return () =>
        {
            solo(); party(); maps(); ancients(); events(); chests();
            (_multiplayer, _seat, _soloCharacter, _soloAscension, _partyAscension, _partyConfigured) = mode;
            roster.CopyTo(_seatCharacters, 0);
            unlocks.CopyTo(_lobbyUnlocks, 0);
            sources.CopyTo(_partyUnlockSources, 0);
            if (binding == _lobbyBinding)
                (_soloCustomRun, _partyCustomRun, _soloLobbyUnlocks, _readLobby) = config;
            (_fishingRodDrawResearch, _fishingRodDrawRequirements, _manualFamilyOrder) = special;
        };
    }

    internal void RestoreEnvironmentDraft(SeedSearchEnvironment selected)
    {
        _boundEditorFreshness = null;
        _analysisKey = _editorPartyKey = _lastSaved = "";
        _restoredCaptureStamp = null;
        _showResults = false;
        _loadFailed = false;
        _restoreFailure = "";
        _persistence.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(_runtime, selected));
        try
        {
            if (_parkedEditors.Remove(selected, out var restore))
            {
                restore();
                _checkEditedPreview = true;
                return;
            }
            var saved = _persistence.LoadWorkbench(selected);
            var active = saved is null ? InitialEnvironmentDraft(selected, _firstActive) : PrepareSavedEditorParty(saved);
            var other = new[] { _firstActive, _firstOther }.FirstOrDefault(d =>
                d is not null && (d.Players.Count > 0) != (active.Players.Count > 0));
            if (other is not null && TransferableDraft(selected, other) is { } secondary)
                RestoreDraft(secondary, render: false);
            RestoreDraft(active with { Environment = selected }, render: false);
        }
        catch (Exception error)
        {
            _loadFailed = true;
            _restoreFailure = error.Message;
            if (_restoreFailure != "integration.draft_read_unavailable")
                _persistence.RecordPresentationFailure(error, "WorkbenchRestore");
        }
    }

    private WorkbenchSearchDraft? TransferableDraft(SeedSearchEnvironment selected, WorkbenchSearchDraft? previous)
    {
        if (previous is not null && previous.Query.CustomRun is not { ChangesRules: true })
        {
            var catalogs = SeedSearchEnvironmentInputs.Catalogs(selected, _runtime);
            var resolution = SearchPresetCompatibilityResolver.Resolve(previous.ToPresetIntent(), catalogs.Content, catalogs.Encounters);
            if (resolution is { CanLoad: true, Draft: { } intent })
                return BindPresetEnvironment(intent with { UseFullUnlocks = selected == SeedSearchEnvironment.Ordinary }, selected);
        }
        return null;
    }

    private WorkbenchSearchDraft InitialEnvironmentDraft(SeedSearchEnvironment selected, WorkbenchSearchDraft? previous) =>
        TransferableDraft(selected, previous) ??
        new WorkbenchSearchDraft(NewSeatCharacter(), _soloAscension, SearchQuery.Empty,
            AncientOptionConditionProfile.BroadDefault) { Environment = selected, UseFullUnlocks = selected == SeedSearchEnvironment.Ordinary };
}
