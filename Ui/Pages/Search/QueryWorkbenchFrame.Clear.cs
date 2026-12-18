using System.Buffers;
using System.Text.Json;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private ClearConditionsButton? _clearConditions, _clearCategory;
    private (string Domain, bool Chest, int Seat)? _clearedPage;
    private Action? _restoreClearedConditions;
    private string _clearConditionsContext = "";
    private byte[]? _clearUndoStamp;
    private readonly ArrayBufferWriter<byte> _undoScratch = new();
    private (string Domain, bool Chest, int Seat) CurrentClearPage =>
        (_selectedDomain, _selectedDomain == "relics" && _relicEditor.TreasurePage,
            _multiplayer && IsSeatSpecificPage ? _seat : -1);

    private void DiscardClearUndo()
    {
        _restoreClearedConditions = null;
        _clearUndoStamp = null;
        _clearedPage = null;
    }

    // Read the values that undo could overwrite. The editing grammar includes
    // unfinished targets and suspended alternatives that no SearchQuery can hold.
    // Only the receipt needs a copy of this reusable buffer.
    private ReadOnlyMemory<byte>? ConditionUndoStamp()
    {
        try
        {
            _undoScratch.ResetWrittenCount();
            using var writer = new Utf8JsonWriter(_undoScratch);
            writer.WriteStartArray();
            CurrentDrafts.WriteInputs(writer);
            JsonSerializer.Serialize(writer, ActiveCustomRun);
            JsonSerializer.Serialize(writer, _actInformationEditor.AuthoredInputs);
            if (_multiplayer)
            {
                JsonSerializer.Serialize(writer, _ancientEditor.ExportSharedPartyEditorState());
                JsonSerializer.Serialize(writer, _eventEditor.SharedInputs);
                JsonSerializer.Serialize(writer, _relicEditor.SharedChestInputs);
            }
            else
            {
                writer.WriteBooleanValue(_fishingRodDrawResearch);
                JsonSerializer.Serialize(writer, _fishingRodDrawRequirements);
            }
            writer.WriteEndArray();
            writer.Flush();
            return _undoScratch.WrittenMemory;
        }
        catch (Exception error)
        {
            _persistence.RecordPresentationFailure(error, "ConditionUndo");
            return null;
        }
    }

    // EditorPartyKey owns cache reuse and deliberately changes on every read
    // when an observation is incomplete. Undo owns authored state instead.
    // OrderedPartyAuthority's semantic fingerprint includes version, roster,
    // unlock provenance/sources and shared world; retain effect semantics too.
    // The draft stamp separately checks the player-authored inputs.
    private string ClearConditionsContext() => _multiplayer
        ? $"party:{_runtime.Profile.ProfileId}:{_runtime.Detection.NormalizedVersion}:{_playerCount}:{_partyAscension}:" +
            $"{string.Join(",", _seatCharacters.Take(_playerCount))}:{_editorParty?.Fingerprint}:" +
            string.Join(",", _editorParty?.Players.Select(player => player.EffectSnapshotFingerprint) ?? [])
        : $"solo:{_runtime.Profile.ProfileId}:{_runtime.Detection.NormalizedVersion}:{_soloCharacter}:{_soloAscension}";

    private bool HasAuthoredConditions() => CurrentDrafts.HasOpeningGoals || _neowEditor.HasConditions(_multiplayer) ||
        _combatEditor.HasConditions(_multiplayer) || _shopEditor.HasConditions(_multiplayer) ||
        _relicEditor.HasConditions(_multiplayer) || _ancientEditor.HasConditions(_multiplayer) ||
        _eventEditor.HasConditions(_multiplayer) || _actInformationEditor.HasConditions(_multiplayer) ||
        CurrentTransformations.HasConditions() || !_multiplayer && HasFishingRodResearchDraft;

    private bool CanChangeConditions => !_persistence.Runtime.Receiving && _presetBlocked.Count == 0;

    // Keep position, hit area and keyboard focus stable when the action switches.
    private sealed partial class ClearConditionsButton : Button
    {
        private readonly string _actionName;
        private bool _undo;
        private string? _hint;

        public ClearConditionsButton(string actionName, Action clear, Action undo)
        {
            _actionName = actionName;
            Name = actionName;
            var palette = WorkspacePalette.MainPanel;
            ClipText = true;
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            using var donor = palette.CompactButton("", ConditionActionsHeight, 15);
            foreach (string state in new[] { "hover", "pressed", "focus" })
                AddThemeStyleboxOverride(state, donor.GetThemeStylebox(state));
            foreach (string state in new[] { "normal", "disabled" })
                AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            foreach (string state in new[] { "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
                AddThemeColorOverride(state, donor.GetThemeColor(state));
            AddThemeFontSizeOverride("font_size", 15);
            Pressed += () => { if (_undo) undo(); else clear(); };
        }

        internal void Present(bool undo, string label, string hint, bool enabled)
        {
            if (_hint is null || _undo != undo)
            {
                _undo = undo;
                Name = undo ? "UndoClearConditions" : _actionName;
                var palette = WorkspacePalette.MainPanel;
                MainPanelTheme.SetColor(this, "font_color", undo ? palette.Selected : palette.Secondary);
            }
            if (Text != label) Text = label;
            if (_hint != hint) UiTooltip.Set(this, _hint = hint);
            Disabled = !enabled;
        }
    }

    private void UpdateConditionActions()
    {
        if (_restoreClearedConditions is not null &&
            (_persistence.Runtime.Receiving || _clearConditionsContext != ClearConditionsContext() ||
             _clearUndoStamp is null || ConditionUndoStamp() is not { } current || !current.Span.SequenceEqual(_clearUndoStamp)))
            DiscardClearUndo();

        bool research = _selectedDomain == ResearchDomain;
        bool ideas = _selectedDomain == ResearchIdeasDomain;
        // A legacy research entry can disappear when its last condition is cleared.
        bool undoAll = _restoreClearedConditions is not null && (_clearedPage is null ||
            _clearedPage.Value.Domain == ResearchIdeasDomain && !HasFishingRodResearchDraft ||
            _clearedPage.Value.Domain == ResearchDomain && !ResearchVisible);
        bool undoPage = _restoreClearedConditions is not null && !undoAll && _clearedPage == CurrentClearPage;
        if (_clearCategory is not null)
        {
            bool shared = _multiplayer && CurrentClearPage.Seat < 0;
            bool standalone = research || ideas || _selectedDomain == "neow" && UsesCustomOpening;
            if (_multiplayer && _selectedDomain == "relics" && _currentDomain is not null &&
                _showingSharedRelics != shared)
            {
                _showingSharedRelics = shared;
                _currentDomain.Text = PartyScopeCaption(_selectedDomain);
            }
            _clearCategory.Visible = !_showResults;
            float actionTop = standalone ? CenterTop : EditorTop;
            if (_clearCategory.Position.Y != actionTop) _clearCategory.Position = new(_clearCategory.Position.X, actionTop);
            _clearCategory.Present(undoPage,
                _text.Get(undoPage ? "workflow.conditions.undo" : research ? "query.dead_seed.clear" : "workflow.conditions.clear_category"),
                undoPage || research ? "" : _text.Get(shared ? "workflow.conditions.clear_category.shared" : "workflow.conditions.clear_category.personal"),
                CanChangeConditions && (undoPage || CanClearPage()));
        }
        if (_clearConditions is not null)
        {
            _clearConditions.Visible = !_showResults;
            _clearConditions.Present(undoAll, _text.Get(undoAll ? "workflow.conditions.undo" : "workflow.conditions.clear"),
                undoAll ? "" : _text.Get(_multiplayer ? "workflow.conditions.clear.party_hint" : "workflow.conditions.clear.hint"),
                CanChangeConditions && (undoAll || HasAuthoredConditions()));
        }
    }

    private bool CanClearPage() => _selectedDomain switch
    {
        ResearchDomain => HasResearchDraft,
        ResearchIdeasDomain => HasFishingRodResearchDraft,
        "neow" => UsesCustomOpening
            ? Goals(GoalSeat).Any(g => CustomRunPredicates.HasOpeningSource(ActiveCustomRun, g))
            : _neowEditor.HasPageConditions,
        "ancient" => _ancientEditor.HasConditions(_multiplayer, includeResearch: false),
        "shop" => _shopEditor.HasPageConditions,
        "combat" => ActiveCustomRun?.PausesCombatRewardFilters != true && _combatEditor.HasPageConditions,
        "events" => _eventEditor.HasConditions(_multiplayer),
        "boss" => _actInformationEditor.BossVariantConditionCount() > 0,
        "map" => _actInformationEditor.MapConditionCount() > 0 || _eventEditor.UnknownRoomPrefix.HasConditions,
        "transform" => ActiveCustomRun?.ClearsStarterDeck != true && CurrentTransformations.HasPageConditions,
        "relics" => _relicEditor.HasPageConditions,
        _ => false
    };

    internal void ClearAllConditions()
    {
        if (!CanChangeConditions || !HasAuthoredConditions()) return;
        var restores = new List<Action>
        {
            _neowEditor.ClearConditions(_multiplayer), _combatEditor.ClearConditions(_multiplayer),
            _shopEditor.ClearConditions(_multiplayer), _relicEditor.ClearConditions(_multiplayer),
            _ancientEditor.ClearConditions(_multiplayer), _eventEditor.ClearConditions(_multiplayer),
            _actInformationEditor.ClearConditions(_multiplayer)
        };
        restores.Add(CurrentDrafts.ClearOpeningGoals());
        restores.Add(CurrentTransformations.ClearConditions());
        if (!_multiplayer && ClearResearchIdeasCondition() is { } restoreIdeas) restores.Add(restoreIdeas);
        RefreshAfterConditionChange(() => { foreach (var restore in restores) restore(); });
    }

    internal void UndoClearConditions()
    {
        UpdateConditionActions();
        if (!CanChangeConditions || _restoreClearedConditions is not { } restore) return;
        DiscardClearUndo();
        restore();
        RefreshAfterConditionChange();
        Receipt("workflow.conditions.restored");
    }

    internal void ClearCategoryConditions()
    {
        if (!CanChangeConditions || !CanClearPage()) return;
        var page = CurrentClearPage;
        bool customPage = _selectedDomain == "neow" && UsesCustomOpening;
        var restoreTransformation = !_multiplayer && !customPage && _selectedDomain is ("neow" or "events" or "ancient")
            ? _transformationEditor.PreserveConditionsForUndo() : null;
        int slot = _multiplayer ? _seat : 0;
        Action? restoreCategory = _selectedDomain switch
        {
            "neow" when customPage => ClearCustomOpeningPage(),
            "neow" => _neowEditor.ClearConditions(_multiplayer, slot),
            "combat" => _combatEditor.ClearConditions(_multiplayer, slot),
            "shop" => _shopEditor.ClearConditions(_multiplayer, slot),
            "relics" => _relicEditor.ClearPageConditions(),
            "ancient" => _ancientEditor.ClearConditions(_multiplayer, keepResearch: true),
            "events" => _eventEditor.ClearConditions(_multiplayer),
            "map" => _actInformationEditor.ClearPageConditions(_multiplayer, true),
            "boss" => _actInformationEditor.ClearPageConditions(_multiplayer, false),
            ResearchDomain => ClearResearchConditions(),
            ResearchIdeasDomain => ClearResearchIdeasCondition(),
            "transform" => CurrentTransformations.ClearConditions(_multiplayer ? slot : null),
            _ => null
        };
        if (restoreTransformation is not null && restoreCategory is { } restorePage)
            restoreCategory = () => { restorePage(); restoreTransformation(); };
        if (_selectedDomain == "map" && restoreCategory is { } restoreMap)
        {
            var restorePrefix = _eventEditor.ClearUnknownRoomPrefixes(_multiplayer);
            restoreCategory = () => { restoreMap(); restorePrefix(); };
        }
        RefreshAfterConditionChange(restoreCategory, page);
    }

    private Action? ClearCustomOpeningPage()
    {
        int seat = GoalSeat;
        var previous = Goals(seat);
        var retained = previous.Where(g => !CustomRunPredicates.HasOpeningSource(ActiveCustomRun, g)).ToArray();
        if (previous.Length == retained.Length) return null;
        var row = OpeningFor(seat);
        row.Goals = retained;
        return () => row.Goals = previous;
    }

    private Action ClearResearchConditions()
    {
        var neow = _ancientEditor.ClearResearchConditions(_multiplayer);
        var map = _actInformationEditor.ClearResearchConditions(_multiplayer);
        return () => { neow(); map(); };
    }

    private void RefreshAfterConditionChange(Action? restoreCleared = null, (string Domain, bool Chest, int Seat)? page = null)
    {
        // Do not publish an undo receipt while dictionary owners, active editor
        // bindings and context projections are being replaced. Their final
        // authored state is the comparison boundary, not an intermediate frame.
        DiscardClearUndo();
        _probabilityPreview.Invalidate(); _probabilityPending = false; _analysisKey = "";
        _familyEntries.Clear(); _draftCompileIssue = ""; _lastIssue = ""; _restoreAdjusted = false;
        _showResults = false;
        Refresh(_language, _text);
        SaveDraft();
        _persistence.FlushAll();
        if (restoreCleared is not null)
        {
            _clearedPage = page;
            _clearConditionsContext = ClearConditionsContext();
            _clearUndoStamp = ConditionUndoStamp()?.ToArray();
            if (_clearUndoStamp is not null) _restoreClearedConditions = restoreCleared;
        }
        UpdateConditionActions();
    }
}
