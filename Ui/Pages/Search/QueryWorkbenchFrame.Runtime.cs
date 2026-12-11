using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private Control? _runtimeSurface, _firstEtaPanel, _scanSpeedPanel;
    private Label? _activeGpuBatch;
    private readonly Label?[] _runValues = new Label?[4];
    private SearchProgressSnapshot? _lastProgress;
    private FamilySearchEtaProjectionV1? _runEta;
    private readonly SearchScanningSpeed _scanningSpeed = new();
    private double? _currentScanningSpeed;
    private SearchEtaQuickView? _predictedRunEta, _displayedRunEta;

    private void BeginRuntimeProgress(FamilySearchEtaProjectionV1 eta, SearchProgressSnapshot progress)
    {
        _runEta = eta;
        _predictedRunEta = _persistence.ResultBatch?.Start?.Plan.RunOptions.SkipExactValidation == true ? null : SearchEtaPresentationBuilder.Build(eta);
        _scanningSpeed.Reset();
        ObserveRuntimeProgress(progress);
    }

    private void ObserveRuntimeProgress(SearchProgressSnapshot progress)
    {
        _lastProgress = progress;
        double? rolling = _scanningSpeed.Observe(progress.ElapsedSeconds, progress.ScannedCount);
        _currentScanningSpeed = SearchScanningSpeed.Terminal(progress, rolling);
        // This is presentation over the frozen session quote. Cold startup, stalls
        // without a positive rate, and terminal states use the predicted view.
        _displayedRunEta = progress.UnverifiedCandidateCount == 0 && _predictedRunEta is { } predicted
            ? SearchEtaPresentationBuilder.Live(predicted, progress, _currentScanningSpeed)
            : null;
    }

    private void BuildRuntimeSurface()
    {
        var runtimeColumn = new VBoxContainer { Name="SearchRuntime", Position=new(CenterLeft+8,CenterTop),
            Size=new(CenterWidth-16,DockTop-CenterTop-12),Visible=_showResults };
        runtimeColumn.AddThemeConstantOverride("separation", 16);
        _runtimeSurface = runtimeColumn;
        AddChild(_runtimeSurface);
        _liveReadingsHeading = _p.Label(_text.Get("layout.runtime"), 17, heading: true);
        _liveReadingsHeading.Name = "SearchLiveHeading"; runtimeColumn.AddChild(_liveReadingsHeading);
        _liveReadings = new GridContainer { Name = "SearchLiveReadings", Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _liveReadings.AddThemeConstantOverride("h_separation", 8); _liveReadings.AddThemeConstantOverride("v_separation", 8);
        runtimeColumn.AddChild(_liveReadings);
        string[] keys=["workflow.current_speed","workflow.scanned","workflow.elapsed","workflow.first_eta"];
        for(int i=0;i<keys.Length;i++)
        {
            var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            if (i == 0) _scanSpeedPanel = panel;
            panel.AddThemeStyleboxOverride("panel", _p.ContentBox(0));
            if (i < 3) _liveReadings!.AddChild(panel);
            else { _firstEtaPanel = panel; _estimateContent!.AddChild(panel); }
            var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 6); panel.AddChild(column);
            var title=_p.Label(_text.Get(keys[i]),14,true);
            title.ClipText = true; title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            SearchTooltip.Set(title, title.Text); title.MouseFilter = MouseFilterEnum.Pass; column.AddChild(title);
            var value=_p.Label("—",23); value.CustomMinimumSize = new(0, 36);
            value.ClipText = true; value.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            value.MouseFilter = MouseFilterEnum.Pass; column.AddChild(value); _runValues[i]=value;
        }
        _activeGpuBatch = _p.Label("", 16, true);
        _activeGpuBatch.Name = "SearchActiveGpuRootBatchSize";
        runtimeColumn.AddChild(_activeGpuBatch);
        _resultSurface=new ScrollContainer {SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        _runtimeSurface.AddChild(_resultSurface);
        var resultsColumn = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _resultSurface.AddChild(resultsColumn);
        _explainIssue = _p.Button(_text.Get("issues.explain_action"));
        _explainIssue.Name = "ExplainSearchIssue";
        _explainIssue.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _explainIssue.Visible = false;
        resultsColumn.AddChild(_explainIssue);
        _issueExplanation = _p.Label("", 16, true);
        _issueExplanation.Name = "SearchIssueExplanation";
        _issueExplanation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _issueExplanation.Visible = false;
        resultsColumn.AddChild(_issueExplanation);
        _explainIssue.Pressed += () =>
        {
            _issueExplanation.Visible = !_issueExplanation.Visible;
            _explainIssue.Text = _text.Get(_issueExplanation.Visible ? "issues.hide_details" : "issues.explain_action");
        };
        _resultRows=new VBoxContainer {SizeFlagsHorizontal=SizeFlags.ExpandFill};
        _resultRows.AddThemeConstantOverride("separation",10);resultsColumn.AddChild(_resultRows);
        // Planner diagnostics remain available in logs; omit the advanced UI for now.
        UpdateRuntimeStats(); UpdateRuntimeVisibility();
    }
    private void UpdateRuntimeVisibility()
    {
        UpdateExecutionOrderAvailability();
        bool hasReadings = _showResults && (_persistence.Runtime.Receiving || _lastProgress is not null);
        if (_liveReadingsHeading is not null) _liveReadingsHeading.Visible = hasReadings && _persistence.Runtime.Receiving;
        if (_liveReadings is not null) _liveReadings.Visible = hasReadings;
        if (_scanSpeedPanel is not null) _scanSpeedPanel.Visible = _persistence.Runtime.Receiving || _currentScanningSpeed is not null;
        if (_estimateContent is not null) _estimateContent.Visible = !_showResults || _runEta is not null;
        bool showFamilyEstimates = !_showResults || _familyEntries.Count > 0;
        if (_familyRows is not null) _familyRows.Visible = showFamilyEstimates;
        if (_familyHeading is not null) _familyHeading.Visible = showFamilyEstimates;
        if (_firstEtaPanel is not null) _firstEtaPanel.Visible = _showResults && _displayedRunEta?.FirstResultMeanMs is not null;
    }

    private void UpdateRuntimeStats()
    {
        var progress=_lastProgress;
        if (_activeGpuBatch is { } batchLabel && GodotObject.IsInstanceValid(batchLabel))
        {
            batchLabel.Visible = _persistence.Runtime.Receiving && progress?.ActiveGpuRootBatchSize is > 0;
            if (progress?.ActiveGpuRootBatchSize is int size && size > 0)
                batchLabel.Text = _text.Format("workflow.active_gpu_root_batch",
                    size.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
            if (batchLabel.Visible && _persistence.Runtime.SearchFrameRateLimited)
                batchLabel.Text += " · " + _text.Get("workflow.search_fps.active");
        }
        if(_showResults) {
            var estimate = _runProbability is { } cached && cached.Batch == _persistence.ResultBatch?.Start?.BatchId
                ? cached : (Batch: "", Total: _runEta?.AcceptedResultProbability, Known: (double?)null);
            PresentExpectations(_displayedRunEta?.FirstResultMeanMs,estimate.Total,EtaRate(_runEta),estimate.Known);
        }
        string[] values=[Rate(_currentScanningSpeed),progress is null?"0":CompactNumber(progress.ScannedCount),
            Duration(progress is null?0:progress.ElapsedSeconds*1000),Duration(_displayedRunEta?.FirstResultMeanMs)];
        for(int i=0;i<values.Length;i++) if(_runValues[i] is { } label && GodotObject.IsInstanceValid(label))
        { label.Text=values[i]; SearchTooltip.Set(label, values[i]); }
    }
}
