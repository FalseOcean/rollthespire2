using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private Control? _runtimeSurface, _scanSpeedPanel;
    private Label? _activeGpuBatch, _speedTitle;
    private readonly Label?[] _runValues = new Label?[4];
    private readonly record struct RunReadings(double? Speed, double Scanned, double Seconds, string Average, bool Running,
        int? ActiveBatch, bool Limited);
    private RunReadings? _shownReadings;
    private SearchMissNote? _missNote;
    private SearchProgressSnapshot? _lastProgress;
    private FamilySearchEtaProjectionV1? _runEta;
    private readonly SearchScanningSpeed _scanningSpeed = new();
    private double? _currentScanningSpeed;
    private SearchEtaQuickView? _predictedRunEta, _displayedRunEta;

    private void BeginRuntimeProgress(FamilySearchEtaProjectionV1 eta, SearchProgressSnapshot progress)
    {
        _runEta = eta;
        if (_showResults) RenderExecutionOrder();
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
        _shownReadings = null;
        var runtimeColumn = new VBoxContainer { Name="SearchRuntime", Position=new(CenterLeft+8,CenterTop),
            Size=new(CenterWidth-16,DockTop-CenterTop-12),Visible=_showResults };
        runtimeColumn.AddThemeConstantOverride("separation", 16);
        _runtimeSurface = runtimeColumn;
        AddChild(_runtimeSurface);
        _liveReadingsHeading = _p.Label(_text.Get("layout.runtime"), 17, heading: true);
        _liveReadingsHeading.Name = "SearchLiveHeading"; runtimeColumn.AddChild(_liveReadingsHeading);
        _liveReadings = new GridContainer { Name = "SearchLiveReadings", Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _liveReadings.AddThemeConstantOverride("h_separation", 8); _liveReadings.AddThemeConstantOverride("v_separation", 8);
        runtimeColumn.AddChild(_liveReadings);
        string[] keys=["workflow.current_speed","workflow.scanned","workflow.elapsed","workflow.eta"];
        for(int i=0;i<keys.Length;i++)
        {
            var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            if (i == 0) _scanSpeedPanel = panel;
            panel.AddThemeStyleboxOverride("panel", _p.ContentBox(0));
            _liveReadings!.AddChild(panel);

            var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 6); panel.AddChild(column);
            var title=_p.Label(_text.Get(keys[i]),14,true);
            if (i == 0) _speedTitle = title;
            title.ClipText = true; title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            UiTooltip.Set(title, title.Text); title.MouseFilter = MouseFilterEnum.Pass; column.AddChild(title);
            var value=_p.Label("",i == 3 ? 19 : 21); value.CustomMinimumSize = new(0, 36);
            value.ClipText = true; value.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            value.MouseFilter = MouseFilterEnum.Pass; column.AddChild(value); _runValues[i]=value;
        }
        _activeGpuBatch = _p.Label("", 16, true);
        _activeGpuBatch.Name = "SearchActiveGpuRootBatchSize";
        runtimeColumn.AddChild(_activeGpuBatch);
        _resultSurface = new ScrollContainer { Name = "SearchResultsScroll", SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        _runtimeSurface.AddChild(_resultSurface);
        var resultsColumn = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddScrollContent(_resultSurface, resultsColumn);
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
        _missNote = new SearchMissNote(_p.Label("", 16, true), resultsColumn);
        // Planner diagnostics remain available in logs; omit the advanced UI for now.
        UpdateRuntimeStats(); UpdateRuntimeVisibility();
    }
    private void UpdateRuntimeVisibility()
    {
        UpdateExecutionOrderAvailability();
        bool hasReadings = _showResults && (_persistence.Runtime.Receiving || _lastProgress is not null);
        if (_liveReadingsHeading is not null) _liveReadingsHeading.Visible = hasReadings && _persistence.Runtime.Receiving;
        if (_liveReadings is not null) _liveReadings.Visible = hasReadings;
        if (_estimateStatistics is not null)
            _estimateStatistics.Visible = !_showResults;
        // Saved history has no frozen quote. Never show the editable draft's
        // conditions or a previous batch's probability beside its results.
        bool showEstimates = !_showResults || _runEta is not null && _displayedEstimateBatch is not null &&
            _displayedEstimateBatch == _persistence.ResultBatch?.Start?.BatchId;
        if (_estimateContent is not null) _estimateContent.Visible = Professional && showEstimates;
        if (_conditionReadings is not null) _conditionReadings.Visible = showEstimates;
        if (_conditionSummary is not null) _conditionSummary.Visible = showEstimates;

    }

    private void UpdateRuntimeStats()
    {
        // The sidebar quote can arrive independently, even after the last scan.
        var progress = _lastProgress;
        double? probability = null;
        double? rate = _currentScanningSpeed ?? EtaRate(_runEta);
        double? quote = _currentScanningSpeed is > 0 ? null : _displayedRunEta?.FirstResultMeanMs;
        if(_showResults) {
            var estimate = _runProbability is { } cached && cached.Batch == _persistence.ResultBatch?.Start?.BatchId
                ? cached : (Batch: "", Total: _runEta?.NaturalQueryProbability, Known: (double?)null);
            PresentExpectations(quote,estimate.Total,rate,estimate.Known);
            if (_runEta is not null) probability = DeliveryProbability(_runEta, estimate.Total);
            if (Professional) _missNote?.Update(_persistence.Runtime, _text, _persistence.Runtime.SessionResults.Count == 0);
        }
        var scale = _persistence.ResultBatch?.Start?.Plan.EquivalentScanFactor ?? _runEta?.EquivalentScanFactor ?? 1d;
        int? batch = _persistence.Runtime.Receiving ? progress?.ActiveGpuRootBatchSize : null;
        var next = new RunReadings(_currentScanningSpeed * scale, (progress?.ScannedCount ?? 0) * scale, progress?.ElapsedSeconds ?? 0,
            AverageText(quote, probability, rate,
                _persistence.ResultBatch?.Start?.Plan.RunOptions.SkipExactValidation == true,
                progress?.UnverifiedCandidateCount > 0), progress?.State == SearchRunState.Running, batch, batch > 0 && _persistence.Runtime.SearchFrameRateLimited);
        if (_shownReadings == next) return;
        if (_speedTitle is { } title && _shownReadings?.Running != next.Running)
        {
            title.Text = _text.Get(next.Running ? "workflow.current_speed" : "workflow.mean_speed");
            UiTooltip.Set(title, title.Text);
        }
        if (_activeGpuBatch is { } batchLabel && GodotObject.IsInstanceValid(batchLabel) &&
            (_shownReadings is null || _shownReadings.Value.ActiveBatch != batch || _shownReadings.Value.Limited != next.Limited))
        {
            batchLabel.Visible = Professional && batch > 0;
            if (batch is > 0)
                batchLabel.Text = _text.Format("workflow.active_gpu_root_batch",
                    batch.Value.ToString("N0", UiLanguages.Culture(_language))) +
                    (next.Limited ? " · " + _text.Get("workflow.search_fps.active") : "");
        }
        if (_shownReadings?.Speed != next.Speed || !_shownReadings.HasValue) WriteReading(0, Rate(next.Speed));
        if (_shownReadings?.Scanned != next.Scanned) WriteReading(1, CompactNumber(next.Scanned, _language));
        if (_shownReadings?.Seconds != next.Seconds) WriteReading(2, Duration(next.Seconds * 1000));
        if (_shownReadings?.Average != next.Average) WriteReading(3, next.Average);
        _shownReadings = next;
    }

    private void WriteReading(int index, string text)
    {
        // A changing timer can still round to the same string. Rebinding the
        // same tooltip would restart layout under a stationary pointer.
        if (_runValues[index] is not { } label || !GodotObject.IsInstanceValid(label) || label.Text == text) return;
        label.Text = text;
        UiTooltip.Set(label, text);
    }
}
