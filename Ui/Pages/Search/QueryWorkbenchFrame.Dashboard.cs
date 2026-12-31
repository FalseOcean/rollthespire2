using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Ui.Theme;
namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private sealed record FamilyEntry(string Id,string Title,double? Probability,string Speed,string Detail,string Source = "",bool JointlyAttributed = false,
        string ProbabilityNote = "", CompiledSearch? MapThresholdSource = null, bool ExecutionOnly = false, string StageNote = "", ConditionLine[]? Lines = null);
    private readonly List<FamilyEntry> _familyEntries=[];
    private VBoxContainer? _conditionSummary, _conditionReadings, _familyRows, _estimateContent, _executionReadings;
    private Control? _estimateStatistics;
    private GridContainer? _liveReadings;
    private Label? _liveReadingsHeading;
    private string FamilyTitle(string id) => _text.Get(id switch
    {
        "U" => "query.event.unknown.title",
        "Treasure" => "workflow.source.treasure",
        "N/R" => "workflow.family.nr_joint",
        RolltheSpire2.Search.FamilyExecution.CustomOpeningCardFilter.Id => "query.custom.opening_cards",
        MerchantRelicCondition.Domain => "query.shop.ordinary.title",
        MerchantPotionCondition.Domain => "query.shop.potions.title",
        FishingRodDrawResearch.Id => "query.ideas.fishing_rod.title",
        _ => "workflow.family." + id.ToLowerInvariant()
    });
    private Label? _combinedEstimate;

    private void UpdateCombinedEstimate()
    {
        if (_combinedEstimate is null) return;
        var total = _shownEstimate?.Probability;
        var known = _shownEstimate?.Known;
        bool partial = total is null && known.HasValue;
        int conditions = _familyEntries.Count(x => !x.ExecutionOnly);
        MainPanelTheme.SetColor(_combinedEstimate, "font_color", partial ? "D99783" : _p.Active);
        _combinedEstimate.Visible = partial || total.HasValue && (conditions > 1 || conditions == 1 && _sidebarSettingsEntry?.ButtonPressed == true ||
            conditions == 1 && !_familyEntries.Any(x => !x.ExecutionOnly && x.Probability == total));
        _combinedEstimate.Text = (total ?? known) is { } value
            ? _text.Format(partial ? "workflow.combined_partial" : "workflow.combined", Rarity(value, _language))
            : "";
    }

    private readonly Label?[] _expectationValues = new Label?[2];
    private Label? _expectationNote, _familyHeading;
    private string _expectationContext = "";
    private (double? Time, double? Probability, double? Rate, double? Known, string Note, bool Empty, double? Delivery, bool Unverified)? _shownEstimate;

    private void BuildSearchSidebar()
    {
        bool settingsWereOpen = _sidebarSettingsEntry is { } previous && GodotObject.IsInstanceValid(previous) &&
            previous.ButtonPressed && !_persistence.Runtime.Receiving;
        var sidebar = new VBoxContainer { Name = "SearchInformationRail", Position = new(RightRailLeft + ColumnInset, 0),
            Size = new(RightRailWidth - ColumnInset * 2, CanvasHeight) };
        sidebar.AddThemeConstantOverride("separation", 11);
        AddChild(sidebar);
        if (OrdinarySearchUnavailable)
        {
            var unavailable = _p.Label(_text.Get("query.environment.ordinary_data_unavailable"), 15, true);
            unavailable.Name = "OrdinarySearchUnavailable";
            unavailable.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            sidebar.AddChild(unavailable);
        }
        var environment = ContextOptions(0, 0, 144);
        environment.Reparent(sidebar, false);
        environment.Name = "RunSearchEnvironment";
        environment.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        environment.CustomMinimumSize = new(0, 38);
        Components.SeedSearchEnvironmentControls.Bind(environment, _persistence, _text);

        _idleSearchSettings = null;
        _targetCount = null;
        _seedRange = null;
        _start = _p.Button(_text.Get("query.action.start"), primary: true); _start.CustomMinimumSize = new(0, 46);
        _start.Name = "StartSearch";
        _start.Disabled = OrdinarySearchUnavailable;
        // The main action uses a blue surface; gold remains authored-condition ink.
        _start.AddThemeStyleboxOverride("normal", _p.Box(_p.SelectedSurface, _p.Line, 1));
        _start.Pressed += () => { if (_persistence.Runtime.Receiving) _persistence.Runtime.Cancel(); else StartSearch(); }; sidebar.AddChild(_start);
        _savedResultsEntry = _p.CompactButton("", 44, 18);
        _savedResultsEntry.Name = "ViewLastSearchResults";
        _p.SetActive(_savedResultsEntry, false, horizontalPadding: 8);
        _savedResultsEntry.Pressed += ShowLastResults;
        sidebar.AddChild(_savedResultsEntry);
        if (_persistence.Preferences.SkipExactValidation)
        {
            var notice = _p.Label(_text.Get("workflow.candidate_mode"), 15, true);
            notice.AutowrapMode = TextServer.AutowrapMode.WordSmart; sidebar.AddChild(notice);
        }

        var scroll = new ScrollContainer { Name = "SearchInformationScroll", SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        sidebar.AddChild(scroll);
        _sidebarSettingsEntry = null;
        _executionOrderMode = null;
        var sidebarContent = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sidebarContent.AddThemeConstantOverride("separation", 16); AddScrollContent(scroll, sidebarContent);
        _conditionReadings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _conditionReadings.AddThemeConstantOverride("separation", 10);
        sidebarContent.AddChild(_conditionReadings);
        _familyHeading = _p.Label(_text.Get("workflow.current_conditions"), 18, heading: true);
        var conditionsHeader = new HBoxContainer { Name = "CurrentConditionsHeader" };
        _conditionSummary = new VBoxContainer { Name = "ConditionSummary" };
        _conditionSummary.AddThemeConstantOverride("separation", 10);
        _conditionSummary.AddChild(conditionsHeader);
        _familyHeading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _familyHeading.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _familyHeading.VerticalAlignment = VerticalAlignment.Center;
        conditionsHeader.AddChild(_familyHeading);
        _clearConditions = new ClearConditionsButton("ClearAllConditions", ClearAllConditions, UndoClearConditions)
        {
            // Keep the scope of a destructive action readable in every language.
            ClipText = false, TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming,
            CustomMinimumSize = new(96, ConditionActionsHeight)
        };
        conditionsHeader.AddChild(_clearConditions);
        UpdateConditionActions();
        _familyRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _familyRows.AddThemeConstantOverride("separation", 14);
        _combinedEstimate = _p.Label("", 20, heading: true);
        _combinedEstimate.Name = "CombinedProbability";
        _combinedEstimate.HorizontalAlignment = HorizontalAlignment.Left;
        _combinedEstimate.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        _conditionReadings.AddChild(_familyRows);
        sidebarContent.AddChild(new RolltheSpire2.Ui.Components.GpuInitializationPanel(_language, () => HasActiveSearch, compact: true));
        var content = new VBoxContainer { Name = "SearchEstimateContent", Visible = Professional, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 16); sidebarContent.AddChild(content); _estimateContent = content;
        var statistics = new PanelContainer { Name = "SearchEstimateStatistics" };
        var statisticsStyle = _p.ContentBox(0);
        statisticsStyle.ContentMarginLeft = statisticsStyle.ContentMarginRight = 12;
        statisticsStyle.ContentMarginTop = statisticsStyle.ContentMarginBottom = 12;
        statistics.AddThemeStyleboxOverride("panel", statisticsStyle); sidebar.AddChild(statistics);
        sidebar.MoveChild(statistics, scroll.GetIndex());
        _estimateStatistics = statistics;
        statistics.Visible = !_showResults;
        _conditionSummary.AddChild(_combinedEstimate);
        sidebar.AddChild(_conditionSummary);
        sidebar.MoveChild(_conditionSummary, scroll.GetIndex());
        if (Professional) BuildAdvancedSearch(sidebar, settingsWereOpen);
        var secondaryValues = new HBoxContainer(); secondaryValues.AddThemeConstantOverride("separation", 12);
        string[] keys = ["workflow.expected_speed", "workflow.eta"];
        for (int i = 0; i < keys.Length; i++)
        {
            var row = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 3);
            secondaryValues.AddChild(row);
            var caption = _p.Label(_text.Get(keys[i]), 14, true);
            caption.SizeFlagsHorizontal = SizeFlags.ExpandFill; caption.VerticalAlignment = VerticalAlignment.Center;
            caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            UiTooltip.Set(caption, _text.Get(keys[i] + "_hint")); caption.MouseFilter = MouseFilterEnum.Pass; row.AddChild(caption);
            var value = _p.Label("—", 18);
            value.Name = "SearchEstimateValue" + (i + 1);
            value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(value); _expectationValues[i] = value;
        }
        statistics.AddChild(secondaryValues);
        _expectationNote = _p.Label("", 14, true); _expectationNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _expectationNote.SizeFlagsHorizontal = SizeFlags.ExpandFill; _conditionReadings.AddChild(_expectationNote);
        _executionReadings = new VBoxContainer { Name = "ExecutionReadings" };
        _executionReadings.AddThemeConstantOverride("separation", 10);
        content.AddChild(_executionReadings);
        _shownEstimate = null;
        PresentExpectations(null, null, null);
        RenderFamilyDashboard();
        UpdateResultNavigation();
    }

    private void BuildAdvancedSearch(VBoxContainer sidebar, bool open)
    {
        var settingsEntry = _p.CompactButton(_text.Get("layout.settings"), 38, 17);
        settingsEntry.Alignment = HorizontalAlignment.Left;
        settingsEntry.TooltipText = "";
        var arrow = _p.Label("▾", 16, true);
        arrow.MouseFilter = MouseFilterEnum.Ignore;
        arrow.HorizontalAlignment = HorizontalAlignment.Right;
        arrow.VerticalAlignment = VerticalAlignment.Center;
        settingsEntry.AddChild(arrow);
        arrow.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        arrow.OffsetRight = -12;
        settingsEntry.Name = "OpenSearchSettings";
        settingsEntry.ToggleMode = true;
        sidebar.AddChild(settingsEntry);
        sidebar.MoveChild(settingsEntry, 0);
        var settingsScroll = new ScrollContainer { Name = "SearchOptionsScroll", Visible = false, FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        sidebar.AddChild(settingsScroll);
        sidebar.MoveChild(settingsScroll, 1);
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        var style = _p.Box(_p.Surface, _p.Line, 1);
        style.BorderColor = new Color(style.BorderColor, 0.5f);
        style.ContentMarginLeft = style.ContentMarginRight = 12;
        style.ContentMarginTop = style.ContentMarginBottom = 10;
        card.AddThemeStyleboxOverride("panel", style);
        AddScrollContent(settingsScroll, card);
        var settings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        settings.AddThemeConstantOverride("separation", 10);
        card.AddChild(settings);
        BuildSearchFields(settings);
        BuildExecutionOrder(settings);
        var order = _executionOrderMode!;
        void FitOrderMode() => FitSettingOptions(order, order.CustomMinimumSize.X, canGrow: true);
        if (settings.IsNodeReady()) FitOrderMode();
        else settings.Ready += FitOrderMode;
        // The order and the condition list can both grow. Keep their scroll
        // areas separate, with the estimate and the summary always in view.
        void FitSettings()
        {
            if (!settingsScroll.Visible) return;
            float free = sidebar.Size.Y;
            foreach (var child in sidebar.GetChildren().OfType<Control>())
                if (child.Visible && child != settingsScroll)
                    free -= child.GetCombinedMinimumSize().Y + sidebar.GetThemeConstant("separation");
            settingsScroll.CustomMinimumSize = new(0, Math.Min(card.GetCombinedMinimumSize().Y, Math.Max(0, free * 0.72f)));
        }
        card.MinimumSizeChanged += FitSettings;
        sidebar.MinimumSizeChanged += FitSettings;
        sidebar.Resized += FitSettings;
        _sidebarSettingsEntry = settingsEntry;
        settingsEntry.Toggled += expanded =>
        {
            arrow.Text = expanded ? "▴" : "▾";
            settingsScroll.Visible = expanded;
            if (expanded) { RenderExecutionOrder(); FitSettings(); }
            UpdateCombinedEstimate();
        };
        if (open) settingsEntry.ButtonPressed = true;
    }

    private string OverallRarity(double? probability, double? known)
    {
        if (probability.HasValue) return Rarity(probability, _language);
        string unknown = _text.Get("coverage.unknown");
        return known.HasValue ? Rarity(known, _language) + " + " + unknown : unknown;
    }

    private void PresentExpectations(double? time, double? probability, double? rate, double? known = null)
    {
        bool candidates = _showResults ? _persistence.ResultBatch?.Start?.Plan.RunOptions.SkipExactValidation == true :
            _persistence.Preferences.SkipExactValidation;
        // A late preview must not replace a running or completed batch's measured rate.
        if (_showResults && _currentScanningSpeed is > 0) { rate = _currentScanningSpeed; time = null; }
        if (candidates) { time = null; rate = null; }
        bool empty = !_showResults && !_familyEntries.Any(entry => !entry.ExecutionOnly);
        var eta = _showResults ? _runEta : _previewEta;
        double? delivery = DeliveryProbability(eta, probability);
        double? displayRate = rate * (eta?.EquivalentScanFactor ?? 1d);
        bool unverified = candidates || (_showResults && _lastProgress?.UnverifiedCandidateCount > 0);
        var next = (time, probability, displayRate, known, _expectationContext, empty, delivery, unverified);
        if (_shownEstimate == next) return;
        string[] values = empty ? ["—", "—"] : [Rate(displayRate), AverageText(time, delivery, rate, candidates, unverified)];
        for (int i = 0; i < values.Length; i++)
            if (_expectationValues[i] is { } label) label.Text = values[i];
        if (_expectationNote is not null)
        { _expectationNote.Text = _expectationContext; _expectationNote.Visible = _expectationContext.Length > 0; }
        _shownEstimate = next;
        UpdateCombinedEstimate();
    }
    private void RenderFamilyDashboard()
    {
        if(_familyRows is null) return;
        UpdateCombinedEstimate();
        foreach (var parent in new[] { _familyRows, _executionReadings! })
            foreach (var child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
        if(_draftCompileIssue.Length>0) {
            var issue=_p.Label(_draftCompileIssue,14,true);issue.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            issue.SizeFlagsHorizontal=SizeFlags.ExpandFill;_familyRows.AddChild(issue);
        }
        if (!_probabilityPending && !_familyEntries.Any(entry => !entry.ExecutionOnly) && _draftCompileIssue.Length == 0)
        {
            var empty = _p.Label(_text.Get("workflow.conditions.empty"), 15, true);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart; _familyRows.AddChild(empty);
        }
        foreach (var entry in _familyEntries)
        {
            if (entry.ExecutionOnly && !Professional) continue;
            var row = new VBoxContainer
            {
                Name = "ConditionEstimate_" + entry.Id.Replace('/', '_'),
                CustomMinimumSize = new(0, 30),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddThemeConstantOverride("separation", 4);
            if (entry.ExecutionOnly && _executionReadings!.GetChildCount() == 0)
                _executionReadings.AddChild(_p.Label(_text.Get("layout.estimates"), 17, heading: true));
            (entry.ExecutionOnly ? _executionReadings! : _familyRows).AddChild(row);
            var reading = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass };
            reading.AddThemeConstantOverride("separation", 8);
            row.AddChild(reading);
            var lines = entry.Lines ?? [];
            bool hasDetail = lines.Length > 0 || !entry.ExecutionOnly &&
                entry.Detail.Length > 0 && entry.Detail != _text.Get("workflow.shared") &&
                entry.Detail != entry.ProbabilityNote && (entry.Id != "E" || entry.ProbabilityNote.Length == 0);
            void AddLine(Container parent, string value, bool heading, ConditionLine? line = null, int index = 0)
            {
                int size = heading ? 18 : 15;
                if (!_showResults && line is not null && CanLocate(line))
                {
                    var jump = _p.CompactButton(value, 28, size);
                    jump.Name = "ChangeCondition_" + entry.Id + (index == 0 ? "" : "_" + index);
                    jump.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    jump.Alignment = HorizontalAlignment.Left;
                    jump.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    _p.SetActive(jump, false, horizontalPadding: 0);
                    MainPanelTheme.ApplyFont(jump, heading);
                    MainPanelTheme.SetColor(jump, "font_color", heading ? _p.Text : _p.Secondary);
                    jump.Pressed += () => LocateCondition(line);
                    parent.AddChild(jump);
                    return;
                }
                var label = _p.Label(value, size, secondary: !heading, heading: heading);
                label.Name = heading ? "FamilyHeading" : "FamilyCondition";
                label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                label.VerticalAlignment = VerticalAlignment.Center;
                label.MouseFilter = MouseFilterEnum.Ignore;
                parent.AddChild(label);
            }
            AddLine(reading, entry.Title, heading: true);
            if (!entry.ExecutionOnly)
            {
                var rarity = _p.Label(entry.Probability is { } probability
                    ? probability == 0 ? Rarity(0) : _text.Format("workflow.approx", Rarity(probability, _language))
                    : entry.JointlyAttributed ? _text.Get("workbench.not_itemized")
                        : _text.Get("coverage.unknown"), 15, true);
                rarity.Name = "FamilyRarity";
                rarity.VerticalAlignment = VerticalAlignment.Center;
                rarity.HorizontalAlignment = HorizontalAlignment.Right;
                if (entry.Probability.HasValue && _familyEntries.Count(x => !x.ExecutionOnly) == 1)
                    MainPanelTheme.SetColor(rarity, "font_color", _p.Active);
                reading.AddChild(rarity);
            }
            for (int i = 0; i < lines.Length; i++)
                AddLine(row, lines[i].Text, false, lines[i], i);
            if (lines.Length == 0 && hasDetail) AddLine(row, entry.Detail, false);
            if (Professional && entry.Speed is not ("" or "—"))
            {
                var speed = _p.Label(entry.Speed, 14, true);
                speed.Name = "FamilyCheckSpeed";
                speed.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                row.AddChild(speed);
            }
            string probabilityNote = entry.ProbabilityNote;
            if (Professional && entry.StageNote.Length > 0)
                probabilityNote = probabilityNote.Length == 0 ? entry.StageNote : probabilityNote + "\n" + entry.StageNote;
            if (probabilityNote.Length > 0)
            {
                var note = _p.Label(probabilityNote, 14, true);
                note.Name = "FamilyProbabilityNote";
                note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                note.MouseFilter = MouseFilterEnum.Ignore; row.AddChild(note);
            }
            if (Professional && entry.MapThresholdSource is { } mapSource)
                AddMapThresholdDetails(row, mapSource);
            // These families can combine several editing sources. The other titles
            // already identify their source without repeating it on every row.
            bool sourceAlreadyShown = entry.Id == "E" && entry.ProbabilityNote.Length > 0;
            if (entry.Source.Length > 0 && !sourceAlreadyShown &&
                (entry.Id is "T" or "N/R" || !hasDetail || entry.JointlyAttributed))
            {
                var source = _p.Label(entry.Source, 14, true);
                source.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                source.MouseFilter = MouseFilterEnum.Ignore; row.AddChild(source);
            }
        }
    }
}
