using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private int _partyAscension = 10;
    private readonly string[] _partyUnlockSources = Enumerable.Repeat("AssumedFullyUnlocked", MaximumPreviewPlayers).ToArray();
    private bool _partyConfigured;

    private void ResizeParty(int count)
    {
        if (count == _playerCount) return;
        DiscardClearUndo();
        _partyDrafts.Resize(count);
        _ancientEditor.SyncPartyMode();
        _seat = Math.Min(_seat, count - 1);
    }

    // An offline manual roster has one local player at most. A preset replaces
    // captured progress by CurrentContext, retaining the position of that seat.
    private static int ManualProfileSlot(WorkbenchSearchDraft draft)
    {
        var local = draft.Players.Where(p => p.UnlockSource is "CapturedLocalProfile" or "CurrentContext").Take(2).ToArray();
        return local is [var player] ? player.Slot : 0;
    }

    private static (SerializableUnlockState Unlocks, string Source) ManualSeatUnlocks(int slot, bool fullUnlocks = false, int localSlot = 0)
    {
        if (!fullUnlocks && slot == localSlot && LobbyUnlockReadout.ReadLocalProfile(nameof(QueryWorkbenchFrame), slot) is { } progress)
            return (progress, "CapturedLocalProfile");
        return (UnlockState.all.ToSerializable(), "AssumedFullyUnlocked");
    }

    private int ActiveProfileSeat => Array.IndexOf(_partyUnlockSources, "CapturedLocalProfile", 0, _playerCount);
    private bool CanChooseProfileSeat => CompatibleSearch && _multiplayer && _readLobby is null &&
        !_partyUnlockSources.Take(_playerCount).Any(source => source is "CapturedLobbySlot" or LobbyUnlockReadout.AssumedUnreadSlot);

    private void SetManualProfileSeat(int seat)
    {
        if (!CanChooseProfileSeat || _persistence.Runtime.Receiving || seat < -1 || seat >= _playerCount) return;
        var local = seat < 0 ? null : LobbyUnlockReadout.ReadLocalProfile(nameof(QueryWorkbenchFrame), seat);
        if (seat >= 0 && local is null)
        {
            ReceiptText(_text.Get("query.context.local_read_failed"));
            return;
        }
        MarkSearchContextManual();
        _partyDrafts.UseFullUnlocks = seat < 0;
        for (int slot = 0; slot < MaximumPreviewPlayers; slot++)
            (_lobbyUnlocks[slot], _partyUnlockSources[slot]) = slot == seat
                ? (local!, "CapturedLocalProfile") : (UnlockState.all.ToSerializable(), "AssumedFullyUnlocked");
        _editorParty = null;
        _editorPartyKey = "";
        InvalidateEnvironmentProbabilityPreview();
        RefreshEditorContexts();
    }

    private (SerializableUnlockState Unlocks, string Source) ManualSearchSeatUnlocks(int slot) =>
        !CompatibleSearch && _ordinarySearchData is { } data
            ? (data.FullUnlocks(), "AssumedFullyUnlocked")
            : ManualSeatUnlocks(slot, !CompatibleSearch || _partyDrafts.UseFullUnlocks);

    private void UseManualPartyUnlocks()
    {
        _readLobby = null;
        _partyConfigured = true;
        for (int slot = 0; slot < MaximumPreviewPlayers; slot++)
            (_lobbyUnlocks[slot], _partyUnlockSources[slot]) = ManualSearchSeatUnlocks(slot);
    }

    private WorkbenchSearchDraft PrepareSavedEditorParty(WorkbenchSearchDraft draft)
    {
        // A saved editor can outlive its lobby and account. Results and checkpoints
        // retain their original snapshots through their own restore paths.
        if (!CompatibleSearch && _ordinarySearchData is { } ordinary)
            return draft with
            {
                UseFullUnlocks = true, SoloLobbyUnlocks = null, RequiresLobbyRead = false,
                Players = draft.Players.Select(p => p with
                    { Unlocks = ordinary.FullUnlocks(), UnlockSource = "AssumedFullyUnlocked" }).ToArray(),
                GameVersion = _runtime.Detection.NormalizedVersion, Profile = _runtime.Profile.ProfileId
            };
        if (draft.Players.Count == 0) return draft with { SoloLobbyUnlocks = null };
        if (draft.RequiresLobbyRead) return draft;
        int localSlot = ManualProfileSlot(draft);
        var players = draft.Players.Select(p =>
        {
            var (unlocks, source) = ManualSeatUnlocks(p.Slot, draft.UseFullUnlocks, localSlot);
            return p with { Unlocks = unlocks, UnlockSource = source };
        }).ToArray();
        return draft with { Players = players, GameVersion = _runtime.Detection.NormalizedVersion, Profile = _runtime.Profile.ProfileId };
    }

    private OrderedPartyAuthority? _editorParty;
    private string _editorPartyKey = "";
    private string _editorContextIssue = "";
    private bool TryEditorParty(out OrderedPartyAuthority? party)
    {
        try
        {
            party = EditorParty();
            _editorContextIssue = "";
            return true;
        }
        catch (Exception ex)
        {
            party = null;
            if (_editorContextIssue != ex.Message)
                Bootstrap.RuntimeLog.Fault("partyEditorContextFailed=true", ex);
            _editorContextIssue = ex.Message;
            _editorParty = null; _editorPartyKey = "";
            _probabilityPreview.Invalidate(); _probabilityPending = false; _analysisKey = "";
            if (_start is not null) _start.Disabled = true;
            if (_status is not null) _status.Text = Explain(ex);
            return false;
        }
    }
    private OrderedPartyAuthority? EditorParty()
    {
        if (!_multiplayer || _lobbyUnlocks.Take(_playerCount).Any(u => u is null)) return null;
        string key = System.Text.Json.JsonSerializer.Serialize(new
        { Freshness = _editorInputs.Freshness, Ascension = _partyAscension, Characters = _seatCharacters.Take(_playerCount), Unlocks = _lobbyUnlocks.Take(_playerCount), Sources = _partyUnlockSources.Take(_playerCount) });
        if (key != _editorPartyKey)
        {
            _editorParty = _editorInputs.Party(_runtime,
                _seatCharacters.Take(_playerCount).ToArray(), _lobbyUnlocks.Take(_playerCount).Select(u => u!).ToArray(),
                _partyAscension, _partyUnlockSources.Take(_playerCount).ToArray());
            _editorPartyKey = key;
        }
        return _editorParty;
    }

    private WorkbenchSearchDraft CapturePartyDraft(bool editorOnly = false)
    {
        var players = Enumerable.Range(0, _playerCount).Select(slot => new WorkbenchPlayerDraft(slot, _seatCharacters[slot],
            _lobbyUnlocks[slot], _partyUnlockSources[slot])
        { AncientEditor = _ancientEditor.ExportPartyEditorState(slot), NeowEditor = _neowEditor.ExportPartyEditorState(slot),
            EventEditor = _eventEditor.ExportPartyEditorState(slot), CombatRewardEditor = _combatEditor.ExportPartyEditorState(slot) }).ToArray();
        string? unfinished = null;
        var queries = new List<PlayerOfferQuery>();
        for (int slot = 0; slot < _playerCount; slot++)
        {
            var local = _neowEditor.ExportPartyConditions(slot) with
            {
                RelicSequenceConstraints = _relicEditor.BuildPartyConditions(slot),
                TreasureRelics = _relicEditor.BuildPartyTreasureCondition(slot),
                CombatCardRewards = _combatEditor.ExportPartyCondition(slot),
                CustomOpeningCardGoals = ExportGoals(slot), CombatRelicRewards = _combatEditor.ExportRelicCondition(slot),
                CombatPotionRewards = _combatEditor.ExportPartyPotionCondition(slot),
                CombatCardExclusion = _combatEditor.ExportPartyExclusionCondition(slot)
            };
            try { local = _ancientEditor.ExportPartyQuery(slot, local); }
            catch (InvalidOperationException ex) when (IsUnfinishedTransformation(ex))
            {
                if (!editorOnly)
                {
                    ex.Data["TransformationSeat"] = slot;
                    throw;
                }
                unfinished ??= ex.Message;
                local = _ancientEditor.ExportSeatInputs(slot, local, false);
            }
            local = _shopEditor.ExportPartyQuery(slot, _eventEditor.ExportPartyQuery(slot, local));
            queries.Add(_ancientEditor.PlayerConditions(slot, WithRewardOpeningPreference(local, slot)));
        }
        var q = _eventEditor.ExportSharedPartyQuery(_ancientEditor.ExportSharedPartyQuery(_actInformationEditor.ExportQuery(SearchQuery.Empty))) with
        { Players = queries, CustomRun = CurrentCustomRun, TreasureRelics = _relicEditor.SharedChest };
        return new(players[0].Character, _partyAscension, q, AncientOptionConditionProfile.BroadDefault)
        { Version = 4, Players = players, UnfinishedTransformation = unfinished, UseFullUnlocks = !CompatibleSearch || _partyDrafts.UseFullUnlocks ||
              CanChooseProfileSeat && ActiveProfileSeat < 0 && _partyUnlockSources.Contains("CapturedLocalProfile"),
            PartyAncientEditor = _ancientEditor.ExportSharedPartyEditorState(),
            MapEditor = _actInformationEditor.ExportMapState(),
            Mode = Core.World.Snapshots.WorldGameMode.Multiplayer, GameVersion = _runtime.Detection.NormalizedVersion,
            Profile = _runtime.Profile.ProfileId, ObservationVersion = PartyNeowQuery.HasTransactions(q) ? Core.Effects.PartyNeowAdmission.ObservationVersion : OrderedPartyAuthority.ObservationVersion };
    }

    private static SearchQuery EditableConditions(PlayerOfferQuery player)
    {
        var local = player.Conditions;
        if (!player.Offers.IsEmpty)
        {
            // Two separate menu predicates cannot share one editor selection.
            if (!local.LegacyNeow.NeowRelics.IsEmpty) throw new InvalidOperationException("integration.load_shape");
            local = local with { LegacyNeow = local.LegacyNeow with { NeowRelics = player.Offers } };
        }
        return player.SelectedOption is { } plan
            ? local with { OpeningRoute = new(plan.Option), StructuredOpeningEffects = player.Results }
            : local;
    }

    private void RestorePartyDraft(WorkbenchSearchDraft draft, bool render)
    {
        if (draft.Players.Count is < 2 or > MaximumPreviewPlayers || draft.Query.Players.Count != draft.Players.Count ||
            draft.Players.Where((p, i) => p.Slot != i || draft.Query.Players[i].Slot != i).Any())
            throw new InvalidOperationException("Party.InvalidDraftSlots");
        if (draft.Query.TreasureRelics is { IsPartyFirstChest: false })
            throw new InvalidOperationException("integration.load_shape");
        draft = draft.RefreshAssumedPartyUnlocks(_runtime);
        bool legacyPending = draft.RequiresLobbyRead;
        if (legacyPending)
        {
            Persistence.SearchPresetCompatibilityResolver.ValidateWorkbenchShape(draft.ToPresetIntent());
            // Older editors could save an expired roster or individually unread seats.
            // Rebind only the editable draft. Stored execution snapshots remain exact.
            bool incomplete = draft.Players.Any(p => p.Unlocks is null);
            draft = draft with { Players = draft.Players.Select(p =>
            {
                if (incomplete && p.Unlocks is not null) return p;
                var (unlocks, source) = CompatibleSearch ? ManualSeatUnlocks(p.Slot) : ManualSearchSeatUnlocks(p.Slot);
                return p with { Unlocks = unlocks, UnlockSource = source };
            }).ToArray(), RequiresLobbyRead = false };
        }
        else if (draft.UnfinishedTransformation is not null) draft.Query.CustomRun?.Validate();
        else if (draft.Query.CustomRun is null) _editorInputs.Compile(draft, _runtime);
        else draft.Query.CustomRun.Validate();
        // Map predicates on a saved player are shared facts at compilation too.
        // Import that same bound map intent instead of losing it in personal editors.
        var boundMaps = PartyInitialQuery.BindSharedConditions(draft.Query);
        var mapQuery = draft.Query with { StandardMaps = boundMaps.StandardMaps,
            StandardMapRoutes = boundMaps.StandardMapRoutes, ElitePrefixResearch = boundMaps.ElitePrefixResearch,
            EncounterQueues = boundMaps.EncounterQueues };
        ValidateRepresentable(mapQuery with { Players = [] }, allowSharedAncientIdentity: true);
        var personal = draft.Query.Players.Select(EditableConditions).ToArray();
        foreach (var local in personal) ValidateRepresentable(local);
        MarkSearchContextManual();
        StoreCustomRun(draft.Query.CustomRun, multiplayer: true);
        _readLobby = null; _partyConfigured = true;
        // The target is always the multiplayer table, including loads from solo.
        ReplaceDrafts(draft);
        for (int slot = draft.Players.Count; slot < MaximumPreviewPlayers; slot++)
        {
            _seatCharacters[slot] = NewSeatCharacter();
            (_lobbyUnlocks[slot], _partyUnlockSources[slot]) = ManualSearchSeatUnlocks(slot);
        }
        _multiplayer = true; _seat = 0; _partyAscension = draft.Ascension;
        _editorParty = null; _editorPartyKey = "";
        foreach (var p in draft.Players)
        {
            _seatCharacters[p.Slot] = p.Character; _lobbyUnlocks[p.Slot] = p.Unlocks is null ? null : LobbyUnlockReadout.Copy(p.Unlocks);
            _partyUnlockSources[p.Slot] = p.UnlockSource;
        }
        // Shared identity/mode owns personal A interpretation. Import it before any
        // personal refresh can revalidate against the previous table's identities.
        _ancientEditor.ImportSharedPartyQuery(draft.Query, draft.PartyAncientEditor, draft.Players);
        if (!RefreshEditorContexts(false)) throw new InvalidOperationException(_editorContextIssue);
        _eventEditor.ImportSharedPartyQuery(draft.Query);
        foreach (var p in draft.Query.Players)
        {
            _seat = p.Slot;
            if (!RefreshEditorContexts(false)) throw new InvalidOperationException(_editorContextIssue);
            var local = personal[p.Slot];
            _neowEditor.ImportQuery(local);
            if (draft.Players[p.Slot].NeowEditor is { } neowState) _neowEditor.ImportEditorState(neowState);
            _relicEditor.ImportQuery(local); _combatEditor.ImportQuery(local);
            if (draft.Players[p.Slot].CombatRewardEditor is { } combatState) _combatEditor.ImportEditorState(combatState);
            _ancientEditor.ImportQuery(local, p.AncientPremises, draft.Players[p.Slot].AncientEditor,
                usePlayerOffers: !p.Offers.IsEmpty);
            _eventEditor.ImportQuery(local, importQueue: false);
            if (draft.Players[p.Slot].EventEditor is { } eventState) _eventEditor.ImportEditorState(eventState);
            _shopEditor.ImportQuery(local);
        }
        _seat = 0;
        _relicEditor.ImportSharedChest(draft.Query.TreasureRelics);
        _ancientEditor.ImportSharedPartyQuery(draft.Query, draft.PartyAncientEditor, draft.Players);
        _actInformationEditor.ImportQuery(mapQuery, draft.MapEditor); RefreshEditorContexts(render);
        if (legacyPending && System.Text.Json.JsonSerializer.Serialize(draft.Query) !=
            System.Text.Json.JsonSerializer.Serialize(CapturePartyDraft().Query))
            throw new InvalidOperationException("integration.load_shape");
    }
}
