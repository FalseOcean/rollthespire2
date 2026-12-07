using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private Button? _clearConditions, _undoClearConditions;
    private HBoxContainer? _clearConditionsNotice;
    private Action? _restoreClearedConditions;
    private string _clearConditionsContext = "";
    private string? _clearUndoStamp;
    private Button? _clearCategory;
    private string? ConditionUndoStamp()
    {
        try
        {
            if (_multiplayer) return System.Text.Json.JsonSerializer.Serialize(CapturePartyDraft());
            // Undo compares authored state, including incomplete T declarations.
            // Compiling T here would collapse every missing-source edit into the
            // same failure stamp and allow an old snapshot to overwrite new work.
            var query = _neowEditor.ExportQuery() with
            {
                CustomRun = CurrentCustomRun, CustomOpeningCardGoals = ExportGoals(-1), CombatRelicRewards = _combatEditor.ExportRelicCondition(),
                RelicSequenceConstraints = _relicEditor.BuildConditions(),
                TreasureRelics = _relicEditor.BuildTreasureCondition(),
                CombatCardRewards = _combatEditor.ExportCondition(),
                CombatPotionRewards = _combatEditor.ExportPotionCondition(),
                CombatCardExclusion = _combatEditor.ExportExclusionCondition(),
                FishingRodDrawResearch = _fishingRodDrawResearch,
                FishingRodDrawRequirements = _fishingRodDrawRequirements
            };
            query = _shopEditor.ExportQuery(_actInformationEditor.ExportQuery(
                _eventEditor.ExportQuery(_ancientEditor.ExportQuery(query))));
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                Query = query,
                AncientPremises = _ancientEditor.OptionConditions,
                Neow = _neowEditor.ExportEditorState(), Ancient = _ancientEditor.ExportEditorState(),
                Events = _eventEditor.ExportEditorState(), Transformation = _transformationEditor.ExportEditorState(),
                CombatRewardEditor = _combatEditor.ExportEditorState(), MapEditor = _actInformationEditor.ExportMapState()
            });
        }
        catch { return null; }
    }

    // EditorPartyKey owns cache reuse and deliberately changes on every read
    // when an observation is incomplete. Undo owns authored state instead.
    // OrderedPartyAuthority's semantic fingerprint includes version, roster,
    // unlock provenance/sources and shared world; retain effect semantics too.
    // The full draft stamp below separately checks actual unlocks and sidecars.
    private string ClearConditionsContext() => _multiplayer
        ? $"party:{_runtime.Profile.ProfileId}:{_runtime.Detection.NormalizedVersion}:{_playerCount}:{_partyAscension}:" +
            $"{string.Join(",", _seatCharacters.Take(_playerCount))}:{_editorParty?.Fingerprint}:" +
            string.Join(",", _editorParty?.Players.Select(player => player.EffectSnapshotFingerprint) ?? [])
        : $"solo:{_runtime.Profile.ProfileId}:{_runtime.Detection.NormalizedVersion}:{_soloCharacter}:{_soloAscension}";

    private bool HasAuthoredConditions() => _openingGoals.Any(p => (p.Key >= 0) == _multiplayer && p.Value.Length > 0) || _neowEditor.HasConditions(_multiplayer) ||
        _combatEditor.HasConditions(_multiplayer) || _shopEditor.HasConditions(_multiplayer) ||
        _relicEditor.HasConditions(_multiplayer) || _ancientEditor.HasConditions(_multiplayer) ||
        _eventEditor.HasConditions(_multiplayer) || _actInformationEditor.HasConditions(_multiplayer) ||
        !_multiplayer && (_transformationEditor.HasConditions() || HasFishingRodResearchDraft);

    private bool CanChangeConditions => !_persistence.Runtime.Receiving && _presetBlocked.Count == 0;

    private void BuildConditionActions()
    {
        _clearConditions = new ClearConditionsButton(_text.Get("workflow.conditions.clear"), lightAction: true);
        _clearConditions.Name = "ClearAllConditions";
        _clearConditions.CustomMinimumSize = new(88, ConditionActionsHeight);
        SearchTooltip.Set(_clearConditions, _text.Get(_multiplayer ? "workflow.conditions.clear.party_hint" : "workflow.conditions.clear.hint"));
        _clearConditions.Pressed += ClearAllConditions;
        Place(_clearConditions, ColumnInset, ConditionActionsTop, RailContentWidth, ConditionActionsHeight);
        _clearConditionsNotice = new HBoxContainer { Name = "ConditionsClearedNotice" };
        _clearConditionsNotice.AddThemeConstantOverride("separation", 8);
        Place(_clearConditionsNotice, ColumnInset, ConditionActionsTop, RailContentWidth, ConditionActionsHeight);
        var notice = _p.Label(_text.Get("workflow.conditions.cleared"), 14, true);
        notice.SizeFlagsHorizontal = SizeFlags.ExpandFill; notice.VerticalAlignment = VerticalAlignment.Center;
        notice.ClipText = true; notice.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _clearConditionsNotice.AddChild(notice);
        _undoClearConditions = _p.CompactButton(_text.Get("workflow.conditions.undo"), ConditionActionsHeight, 14);
        _undoClearConditions.Name = "UndoClearConditions";
        _undoClearConditions.TooltipText = "";
        _undoClearConditions.CustomMinimumSize = new(72, ConditionActionsHeight);
        _undoClearConditions.Pressed += UndoClearConditions; _clearConditionsNotice.AddChild(_undoClearConditions);
        UpdateConditionActions();
    }

    // Match the existing compact action style; tooltip presentation is shared by SearchTooltip.
    private sealed partial class ClearConditionsButton : Button
    {
        public ClearConditionsButton(string text, bool lightAction = false)
        {
            var palette = WorkspacePalette.MainPanel;
            Text = text; ClipText = true;
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            using var donor = palette.CompactButton(text, ConditionActionsHeight, 16);
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
                AddThemeStyleboxOverride(state, donor.GetThemeStylebox(state));
            foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color" })
                AddThemeColorOverride(state, donor.GetThemeColor(state));
            if (lightAction)
            {
                foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
                {
                    var box = (StyleBoxFlat)donor.GetThemeStylebox(state).Duplicate();
                    box.DrawCenter = false;
                    box.BorderWidthLeft = box.BorderWidthTop = box.BorderWidthRight = box.BorderWidthBottom = 0;
                    AddThemeStyleboxOverride(state, box);
                }
                MainPanelTheme.SetColor(this, "font_color", palette.Secondary);
            }
            AddThemeFontSizeOverride("font_size", 16);
        }
    }

    private void UpdateConditionActions()
    {
        bool hasConditions = HasAuthoredConditions();
        if (_clearCategory is not null)
        {
            _clearCategory.Visible = !_showResults;
            bool research = _selectedDomain == ResearchDomain;
            _clearCategory.Disabled = !CanChangeConditions || research && !HasResearchDraft ||
                _selectedDomain == "combat" && ActiveCustomRun?.PausesCombatRewardFilters == true ||
                _selectedDomain == "transform" && ActiveCustomRun?.ClearsStarterDeck == true ||
                _selectedDomain == ResearchIdeasDomain && !HasFishingRodResearchDraft;
            _clearCategory.Text = _text.Get(research ? "query.dead_seed.clear" : "workflow.conditions.clear_category");
            SearchTooltip.Set(_clearCategory, research ? string.Empty : _text.Get(_multiplayer && _selectedDomain is "ancient" or "events" or "boss" or "map"
                ? "workflow.conditions.clear_category.shared" : "workflow.conditions.clear_category.personal"));
        }
        if (_restoreClearedConditions is not null &&
            (_clearConditionsContext != ClearConditionsContext() || _persistence.Runtime.Receiving || _clearUndoStamp is not null && _clearUndoStamp != ConditionUndoStamp()))
            _restoreClearedConditions = null;
        if (_clearConditions is not null)
        {
            _clearConditions.Disabled = !CanChangeConditions || !hasConditions;
            _clearConditions.Visible = _restoreClearedConditions is null;
        }
        if (_clearConditionsNotice is not null) _clearConditionsNotice.Visible = _restoreClearedConditions is not null;
        if (_undoClearConditions is not null) _undoClearConditions.Disabled = !CanChangeConditions || _restoreClearedConditions is null;
    }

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
        var cleared = _openingGoals.Where(p => (p.Key >= 0) == _multiplayer).ToArray();
        foreach (var p in cleared) _openingGoals.Remove(p.Key);
        restores.Add(() => { foreach (var p in cleared) _openingGoals[p.Key] = p.Value; });
        if (!_multiplayer) restores.Add(_transformationEditor.ClearConditions());
        if (!_multiplayer && ClearResearchIdeasCondition() is { } restoreIdeas) restores.Add(restoreIdeas);
        RefreshAfterConditionChange(() => { foreach (var restore in restores) restore(); });
    }

    internal void UndoClearConditions()
    {
        UpdateConditionActions();
        if (!CanChangeConditions || _restoreClearedConditions is not { } restore) return;
        _restoreClearedConditions = null;
        restore();
        RefreshAfterConditionChange();
        Receipt("workflow.conditions.restored");
    }

    internal void ClearCategoryConditions()
    {
        if (!CanChangeConditions) return;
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
            "relics" => _relicEditor.ClearConditions(_multiplayer, slot),
            "ancient" => _ancientEditor.ClearConditions(_multiplayer, keepResearch: true),
            "events" => _eventEditor.ClearConditions(_multiplayer),
            "map" => _actInformationEditor.ClearPageConditions(_multiplayer, true),
            "boss" => _actInformationEditor.ClearPageConditions(_multiplayer, false),
            ResearchDomain => ClearResearchConditions(),
            ResearchIdeasDomain => ClearResearchIdeasCondition(),
            "transform" => _transformationEditor.ClearConditions(),
            _ => null
        };
        if (restoreTransformation is not null && restoreCategory is { } restorePage)
            restoreCategory = () => { restorePage(); restoreTransformation(); };
        if (_selectedDomain == "map" && restoreCategory is { } restoreMap)
        {
            var restorePrefix = _eventEditor.ClearUnknownRoomPrefixes(_multiplayer);
            restoreCategory = () => { restoreMap(); restorePrefix(); };
        }
        RefreshAfterConditionChange(restoreCategory);
    }

    private Action? ClearCustomOpeningPage()
    {
        int seat = GoalSeat;
        var previous = Goals(seat);
        var retained = previous.Where(g => !CustomRunPredicates.HasOpeningSource(ActiveCustomRun, g)).ToArray();
        if (previous.Length == retained.Length) return null;
        _openingGoals[seat] = retained;
        return () => _openingGoals[seat] = previous;
    }

    private Action ClearResearchConditions()
    {
        var neow = _ancientEditor.ClearResearchConditions(_multiplayer);
        var map = _actInformationEditor.ClearResearchConditions(_multiplayer);
        return () => { neow(); map(); };
    }

    private void RefreshAfterConditionChange(Action? restoreCleared = null)
    {
        // Do not publish an undo receipt while dictionary owners, active editor
        // bindings and context projections are being replaced. Their final
        // authored state is the comparison boundary, not an intermediate frame.
        _restoreClearedConditions = null; _clearUndoStamp = null;
        _probabilityPreview.Invalidate(); _probabilityPending = false; _analysisKey = "";
        _familyEntries.Clear(); _draftCompileIssue = ""; _lastIssue = ""; _restoreAdjusted = false;
        _showResults = false;
        Refresh(_language, _text);
        SaveDraft();
        _persistence.FlushAll();
        if (restoreCleared is not null)
        {
            _clearConditionsContext = ClearConditionsContext();
            _clearUndoStamp = ConditionUndoStamp();
            if (_clearUndoStamp is not null) _restoreClearedConditions = restoreCleared;
        }
        UpdateConditionActions();
    }
}
