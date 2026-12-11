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
        string ProbabilityNote = "");
    private readonly List<FamilyEntry> _familyEntries=[];
    private VBoxContainer? _familyRows, _estimateContent;
    private GridContainer? _liveReadings;
    private Label? _liveReadingsHeading;
    private string FamilyTitle(string id) => _text.Get(id switch
    {
        "N/R" => "workflow.family.nr_joint",
        RolltheSpire2.Search.FamilyExecution.CustomOpeningCardFilter.Id => "query.custom.opening_cards",
        MerchantRelicCondition.Domain => "query.shop.ordinary.title",
        FishingRodDrawResearch.Id => "query.ideas.fishing_rod.title",
        _ => "workflow.family." + id.ToLowerInvariant()
    });
    private static string DashboardRarity(double? probability)=>Rarity(probability);
    private readonly Label?[] _expectationValues = new Label?[3];
    private Label? _expectationNote, _familyHeading;
    private string _expectationContext = "";

    private void BuildSearchSidebar()
    {
        bool settingsWereOpen = _sidebarSettingsEntry is { } previous && GodotObject.IsInstanceValid(previous) &&
            previous.ButtonPressed && !_persistence.Runtime.Receiving;
        var sidebar = new VBoxContainer { Name = "SearchInformationRail", Position = new(RightRailLeft + ColumnInset, 0),
            Size = new(RightRailWidth - ColumnInset * 2, CanvasHeight) };
        sidebar.AddThemeConstantOverride("separation", 14);
        AddChild(sidebar);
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
        if (OrdinarySearchUnavailable)
        {
            var unavailable = _p.Label(_text.Get("query.environment.ordinary_data_unavailable"), 15, true);
            unavailable.Name = "OrdinarySearchUnavailable";
            unavailable.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            sidebar.AddChild(unavailable);
        }
        var settingsScroll = new ScrollContainer { Name = "SearchOptionsScroll", Visible = false, FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        sidebar.AddChild(settingsScroll);
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        var style = _p.Box(_p.Surface, _p.Line, 1);
        style.BorderColor = new Color(style.BorderColor, 0.5f);
        style.ContentMarginLeft = style.ContentMarginRight = 12;
        style.ContentMarginTop = style.ContentMarginBottom = 10;
        card.AddThemeStyleboxOverride("panel", style);
        settingsScroll.AddChild(card);
        var settings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        settings.AddThemeConstantOverride("separation", 10);
        card.AddChild(settings);
        var showSettings = BuildRunSettings(settings);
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
        void FitSettings()
        {
            if (!settingsScroll.Visible) return;
            float available = sidebar.Size.Y;
            foreach (var child in sidebar.GetChildren().OfType<Control>())
                if (child.Visible && child != settingsScroll)
                    available -= child.GetCombinedMinimumSize().Y + sidebar.GetThemeConstant("separation");
            settingsScroll.CustomMinimumSize = new(0, Math.Clamp(card.GetCombinedMinimumSize().Y, 0, Math.Max(0, available)));
        }
        card.MinimumSizeChanged += FitSettings;
        sidebar.Resized += FitSettings;
        settingsEntry.Toggled += open =>
        {
            arrow.Text = open ? "▴" : "▾";
            settingsScroll.Visible = open;
            scroll.Visible = !open;
            if (open) { showSettings(); FitSettings(); }
        };
        _sidebarSettingsEntry = settingsEntry;
        if (settingsWereOpen) settingsEntry.ButtonPressed = true;
        var sidebarContent = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sidebarContent.AddThemeConstantOverride("separation", 16); scroll.AddChild(sidebarContent);
        sidebarContent.AddChild(new RolltheSpire2.Ui.Components.GpuInitializationPanel(_language, () => HasActiveSearch, compact: true));
        var content = new VBoxContainer { Name = "SearchEstimateContent", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 16); sidebarContent.AddChild(content); _estimateContent = content;
        content.AddChild(_p.Label(_text.Get("layout.estimates"), 17, heading: true));
        var statistics = new PanelContainer { Name = "SearchEstimateStatistics" };
        var statisticsStyle = _p.ContentBox(0);
        statisticsStyle.ContentMarginLeft = statisticsStyle.ContentMarginRight = 12;
        statisticsStyle.ContentMarginTop = statisticsStyle.ContentMarginBottom = 12;
        statistics.AddThemeStyleboxOverride("panel", statisticsStyle); content.AddChild(statistics);
        var values = new VBoxContainer(); values.AddThemeConstantOverride("separation", 10); statistics.AddChild(values);
        var secondaryValues = new HBoxContainer(); secondaryValues.AddThemeConstantOverride("separation", 12);
        string[] keys = ["workflow.total_rarity", "workflow.expected_speed", "workflow.eta"];
        for (int i = 0; i < keys.Length; i++)
        {
            var row = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 3);
            if (i == 0) values.AddChild(row); else secondaryValues.AddChild(row);
            var caption = _p.Label(_text.Get(keys[i]), 14, true);
            caption.SizeFlagsHorizontal = SizeFlags.ExpandFill; caption.VerticalAlignment = VerticalAlignment.Center;
            caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            SearchTooltip.Set(caption, _text.Get(keys[i] + "_hint")); caption.MouseFilter = MouseFilterEnum.Pass; row.AddChild(caption);
            var value = _p.Label("—", i == 0 ? 26 : 18);
            value.Name = "SearchEstimateValue" + i;
            value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(value); _expectationValues[i] = value;
        }
        values.AddChild(secondaryValues);
        _expectationNote = _p.Label("", 14, true); _expectationNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _expectationNote.SizeFlagsHorizontal = SizeFlags.ExpandFill; content.AddChild(_expectationNote);
        _familyHeading = _p.Label(_text.Get("workflow.family_estimates"), 17);
        content.AddChild(_familyHeading);
        _familyRows=new VBoxContainer {SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _familyRows.AddThemeConstantOverride("separation",14);content.AddChild(_familyRows);
        PresentExpectations(null, null, null);
        RenderFamilyDashboard();
        UpdateResultNavigation();
    }

    private string OverallRarity(double? probability, double? known)
    {
        if (probability.HasValue) return Rarity(probability);
        string unknown = _text.Get("coverage.unknown");
        return known.HasValue ? Rarity(known) + " + " + unknown : unknown;
    }

    private void PresentExpectations(double? time, double? probability, double? rate, double? known = null)
    {
        if (_showResults ? _persistence.ResultBatch?.Start?.Plan.RunOptions.SkipExactValidation == true : _persistence.Preferences.SkipExactValidation)
        { time = null; rate = null; }
        string[] values = [OverallRarity(probability, known), Rate(rate), Duration(time)];
        for (int i = 0; i < values.Length; i++)
            if (_expectationValues[i] is { } label) label.Text = values[i];
        if (_expectationNote is not null)
        { _expectationNote.Text = _expectationContext; _expectationNote.Visible = _expectationContext.Length > 0; }
    }
    private void RenderFamilyDashboard()
    {
        if(_familyRows is null) return;
        foreach(var child in _familyRows.GetChildren()){_familyRows.RemoveChild(child);child.QueueFree();}
        if(_draftCompileIssue.Length>0) {
            var issue=_p.Label(_draftCompileIssue,14,true);issue.AutowrapMode=TextServer.AutowrapMode.WordSmart;
            issue.SizeFlagsHorizontal=SizeFlags.ExpandFill;_familyRows.AddChild(issue);
        }
        if (_familyEntries.Count == 0 && _draftCompileIssue.Length == 0)
        {
            var empty = _p.Label(_probabilityPending
                ? (_language == "zh" ? "正在更新条件估算…" : "Updating condition estimates…")
                : _text.Get("workflow.conditions.empty"), 15, true);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart; _familyRows.AddChild(empty);
        }
        var order = _showResults && _runEta is { } run
            ? run.Plan.ExecutionOrderUnits.Select(FamilyExecutionCoordinator.FamilyOrderKey)
            : _plannedFamilyOrder;
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string unit in order)
        {
            int position = ranks.Count;
            foreach (string family in unit.Split('+')) ranks.TryAdd(family.Split('.')[0], position);
        }
        foreach(var entry in _familyEntries.OrderBy(e => e.Id.Split('/').Min(id => ranks.GetValueOrDefault(id, int.MaxValue))))
        {
            var row = new VBoxContainer
            {
                Name = "ConditionEstimate_" + entry.Id.Replace('/', '_'),
                CustomMinimumSize = new(0, 30),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddThemeConstantOverride("separation", 4);
            _familyRows.AddChild(row);
            var title = _p.Label(entry.Title, 17);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.MouseFilter = MouseFilterEnum.Ignore; row.AddChild(title);
            // One reading line: probability is primary, the measured backend rate secondary.
            // Both can wrap within their own width; neither steals width from the family name.
            var reading = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            reading.AddThemeConstantOverride("separation", 12); row.AddChild(reading);
            bool undisplayed = entry.JointlyAttributed && entry.Probability is null;
            var rarity = _p.Label(undisplayed ? (_language == "zh" ? "未单列" : "Not itemized") : entry.Probability is null
                ? (_language == "zh" ? "未知" : "Unknown") : DashboardRarity(entry.Probability), 19);
            rarity.Name = "FamilyRarity";
            rarity.VerticalAlignment = VerticalAlignment.Center;
            rarity.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            rarity.SizeFlagsStretchRatio = 1.35f;
            rarity.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            rarity.MouseFilter = MouseFilterEnum.Ignore; reading.AddChild(rarity);
            var speed = _p.Label(entry.Speed, 14, true);
            speed.Name = "FamilyCheckSpeed";
            speed.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            speed.VerticalAlignment = VerticalAlignment.Center;
            speed.HorizontalAlignment = HorizontalAlignment.Right;
            speed.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            speed.MouseFilter = MouseFilterEnum.Ignore; reading.AddChild(speed);
            if (entry.ProbabilityNote.Length > 0)
            {
                var note = _p.Label(entry.ProbabilityNote, 14, true);
                note.Name = "FamilyProbabilityNote";
                note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                note.MouseFilter = MouseFilterEnum.Ignore; row.AddChild(note);
            }
            // These families can combine several editing sources. The other titles
            // already identify their source without repeating it on every row.
            if (entry.Source.Length > 0 && (entry.Id is "W" or "R" or "T" or "N/R" || entry.JointlyAttributed))
            {
                var source = _p.Label(entry.Source, 14, true);
                source.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                source.MouseFilter = MouseFilterEnum.Ignore; row.AddChild(source);
            }
        }
    }
}
