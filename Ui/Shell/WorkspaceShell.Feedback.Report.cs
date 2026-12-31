using Godot;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private sealed record ResultReport(string Seed, FeedbackFocus Focus, string? LinkIssue,
        string? Comparison, string? Analysis, string? Search, string[] Warnings);

    private ResultReport? _reportedResult;
    private Label? _feedbackSubject;
    private TextEdit? _feedbackDescription;
    private ScrollContainer? _feedbackScroll;
    private string _ordinaryDraft = "", _mismatchDraft = "";
    private string? _mismatchRow;
    private int _feedbackRevision, _exportRevision;
    private bool _bindingDescription;

    private void OpenGeneralFeedback()
    {
        if (_reportedResult is not null) SetFeedbackSubject(null);
        SelectTask(Workspace.Feedback);
    }

    // Freeze while the player can still see the analysis. Leaving the page can
    // release maps and change the current seat before the export button is pressed.
    private void OpenMismatchFeedback()
    {
        if (_predictor?.FeedbackSource is not { } source || _predictorController is null ||
            _predictor.CurrentDraft.RawSeed != source.Row.Seed || !_predictor.HasVisibleSeed) return;
        var warnings = new List<string>();
        string? Snapshot(string name, Func<object?> read)
        {
            try { return read() is { } value ? JsonSerializer.Serialize(value, SearchFeedbackAttempt.Json) : null; }
            catch (Exception error) { warnings.Add(name + ": " + error); return null; }
        }
        var focus = _predictorController.FocusFor(source);
        string? id = focus.BatchId;
        bool bound = focus.RequestId is not null && _predictor.LastFacts?.Context.RequestId.Serialized == focus.RequestId;
        if (!bound) warnings.Add("AnalysisEvidence: No matching projection for the selected request");
        var latest = _persistence?.Workspace.LatestSearchFeedback;
        SetFeedbackSubject(new(source.Row.Seed, focus, source.LinkIssue,
            Snapshot("ResultComparison", () => _predictorController.CaptureComparison(source)),
            bound ? Snapshot("AnalysisEvidence", () => _predictor.CaptureFeedbackEvidence(detailed: true)) : null,
            Snapshot("SearchEvidence", () => new
            {
                SchemaVersion = 2, Selection = "ReportedResult", ReportedRow = source.Row,
                RecordedBatchId = id, source.LinkIssue, source.HistoryId,
                RunningExactRejections = _persistence?.Runtime.PendingRejections(id),
                LatestAttempt = id is not null && latest?.BatchId == id ? latest : null
            }), warnings.ToArray()));
        SelectTask(Workspace.Feedback);
    }

    private void SetFeedbackSubject(ResultReport? subject)
    {
        if (subject is not null && (subject.Focus.RowId is null || subject.Focus.RowId != _mismatchRow))
        {
            _mismatchDraft = "";
            _mismatchRow = subject.Focus.RowId;
        }
        _reportedResult = subject;
        InvalidateFeedbackExport();
        if (_feedbackScroll is not null) _feedbackScroll.ScrollVertical = 0;
        if (_feedbackDescription is null) return;
        _bindingDescription = true;
        try { _feedbackDescription.Text = FeedbackDescription; _feedbackDescription.ClearUndoHistory(); }
        finally { _bindingDescription = false; }
    }

    private string FeedbackDescription => _reportedResult is null ? _ordinaryDraft : _mismatchDraft;

    private void EditDescription()
    {
        if (_bindingDescription || _feedbackDescription is null) return;
        string value = _feedbackDescription.Text;
        if (FeedbackDescription == value) return;
        bool refresh = FeedbackDescription.Length == 0 || value.Length == 0 || FeedbackPath is not null ||
            _feedbackRecovery is not null || _feedbackExportMessage.Length > 0 || _feedbackSubmitMessage.Length > 0;
        if (_reportedResult is null) _ordinaryDraft = value;
        else _mismatchDraft = value;
        InvalidateFeedbackExport();
        if (refresh) RefreshFeedback();
    }

    private void InvalidateFeedbackExport()
    {
        _feedbackRevision++;
        _feedbackAfterExport = "";
        ClearFeedbackSelection();
    }

    private static FeedbackInputAttachment SelectedInput(FeedbackInputFile source, string name, string? id, string? reason)
    {
        if (!string.IsNullOrWhiteSpace(id)) return source.ForExport(id);
        // A legacy result or a failed admission has no eligible "latest" file.
        return new("prediction-inputs/" + name + ".json", null,
            () => new("not-observed", null, null, reason ?? "NoMatchingRequest"));
    }
}
