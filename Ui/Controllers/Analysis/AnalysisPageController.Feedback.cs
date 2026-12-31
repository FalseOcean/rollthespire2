using System.Text.Json;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private sealed record AnalysisSelection(AnalysisRequestDraft Draft, SeedSearchEnvironment Environment,
        string OpeningRoute, int? Choice, string RewardRoute);
    private AnalysisSelection? _previousSelection;
    private SearchResultFeedback? _attemptSource;
    private string? _feedbackAttempt;
    private bool _insideAnalysis;
    private bool _viewFailed;
    private string? _analysisError;
    private readonly Queue<(string Request, string Attempt, string? Row)> _recentRequests = new();
    internal string? LastAnalysisOutcome { get; private set; }
    internal string? LastAnalysisAttempt => _feedbackAttempt;

    private void BeginAnalysis(AnalysisRequestDraft draft, string action)
    {
        _feedbackAttempt = Guid.NewGuid().ToString("N");
        LastAttemptedRequestId = null;
        LastAnalysisOutcome = null;
        _analysisError = null;
        _viewFailed = false;
        var source = _page.FeedbackSource;
        if (!ReferenceEquals(_attemptSource, source)) _previousSelection = null;
        _attemptSource = source;
        _persistence.Feedback.Write("Analysis", _feedbackAttempt, action, new
        {
            Before = _previousSelection, Submitted = draft, _page.EnvironmentMode,
            _runtime.Detection.NormalizedVersion, _runtime.Profile.ProfileId,
            Origin = source is null ? null : new
            {
                source.EntryPoint, source.OpenedWith, source.HistoryId, source.VerifiedBatchId,
                source.Row.Seed, source.Row.ValidationDisposition, source.Row.WitnessOpeningRouteId
            }
        }, rowId: source?.Row.Delivery?.RowId);
    }

    private void Analyze(AnalysisRequestDraft draft)
    {
        _insideAnalysis = true;
        try
        {
            BeginAnalysis(draft, "Analyze");
            AnalyzeSubmitted(draft);
        }
        catch (Exception error) { _analysisError = error.ToString(); throw; }
        finally
        {
            _insideAnalysis = false;
            EndAnalysis();
        }
    }

    private void EndAnalysis()
    {
        if (_feedbackAttempt is null) return;
        try
        {
            var facts = _page.LastFacts;
            bool matching = facts is not null && facts.Context.RequestId.Serialized == LastAttemptedRequestId;
            string? error = _analysisError ?? (_libraryPredictionIssue.Length > 0 ? _libraryPredictionIssue : null);
            LastAnalysisOutcome = error is not null || !matching ? "Failed" :
                _viewFailed || facts!.InputStatus != SeedPredictionInputStatus.Ready ||
                facts.Warnings.Any(warning => warning.Code == PredictionWarningCode.AnalysisFailed) ? "Partial" : "Completed";
            if (LastAnalysisOutcome != "Completed") _persistence.AnalysisInputs.Preserve(LastAttemptedRequestId);
            _persistence.Feedback.Write("Analysis", _feedbackAttempt, "Result", new
            {
                Error = error, AttemptedRequestId = LastAttemptedRequestId,
                ProjectedRequestId = facts?.Context.RequestId.Serialized, Matching = matching,
                Projection = matching ? _page.CaptureFeedbackEvidence() : null,
                Warnings = matching ? facts!.Warnings : null, Diagnostics = matching ? facts!.Diagnostics : null
            }, LastAttemptedRequestId, LastAnalysisOutcome, _attemptSource?.Row.Delivery?.RowId);
        }
        catch (Exception error) { ReportAuxiliaryFailure(error, "FeedbackAnalysisResult", _feedbackAttempt); }
    }

    private void ObserveSelection(AnalysisSelection selection)
    {
        // Opening another result can populate controls before its Analyze
        // callback runs. That binding must not amend the previous receipt.
        if (!ReferenceEquals(_attemptSource, _page.FeedbackSource) || _previousSelection == selection) return;
        if (_feedbackAttempt is not null)
            _persistence.Feedback.Write("Analysis", _feedbackAttempt, _insideAnalysis ? "Binding" : "SelectionChanged",
                new { Before = _previousSelection, After = selection }, LastAttemptedRequestId,
                rowId: _attemptSource?.Row.Delivery?.RowId);
        _previousSelection = selection;
    }

    private void ObservePageAction(string stage, string requestId, object value, bool failed)
    {
        if (requestId.Length == 0) return;
        if (failed) _persistence.AnalysisInputs.Preserve(requestId);
        if (failed && requestId == LastAttemptedRequestId)
        {
            _viewFailed = true;
            if (LastAnalysisOutcome == "Completed") LastAnalysisOutcome = "Partial";
        }
        // An asynchronous map callback can arrive after the user has moved on.
        var binding = _recentRequests.LastOrDefault(item => item.Request == requestId);
        _persistence.Feedback.Write("Analysis", binding.Attempt ?? requestId, stage, value, requestId,
            failed ? "Partial" : binding.Attempt is null ? "ObservationOnly" : null, binding.Row);
    }

    internal FeedbackFocus FocusFor(SearchResultFeedback source)
    {
        string? batch = source.VerifiedBatchId;
        bool own = ReferenceEquals(_attemptSource, source);
        return new(batch, own ? LastAttemptedRequestId : null, batch is null ? null : source.Row.Delivery?.RowId,
            own ? _feedbackAttempt : null);
    }

    internal object CaptureComparison(SearchResultFeedback source)
    {
        SeedLibraryContext? present = null;
        string? contextIssue = null;
        try { present = CaptureSeedLibraryContext() with { SearchEnvironment = _page.EnvironmentMode }; }
        catch (Exception error) { contextIssue = error.Message; }
        var recorded = source.Row.Context;
        object? prior = SearchFeedbackAttempt.SearchContext(recorded, includeEncounters: true);
        object? now = SearchFeedbackAttempt.SearchContext(present, includeEncounters: true);
        var focus = FocusFor(source);
        var projected = _page.LastFacts?.Context.RequestId.Serialized;
        return new
        {
            SchemaVersion = 1, CapturedUtc = DateTimeOffset.UtcNow,
            Source = source.Evidence(),
            Analysis = new
            {
                AttemptId = focus.AnalysisAttemptId, LastAttemptedRequestId = focus.RequestId,
                LastAnalysisOutcome = focus.AnalysisAttemptId is null ? null : LastAnalysisOutcome,
                Projection = focus.AnalysisAttemptId is null ? "NoAnalysisForSelectedRow" : projected is null ? "NoProjectedResult" :
                    projected == focus.RequestId ? "MatchingRequest" : "DifferentRequestOnScreen",
                ProjectedRequestId = projected, _page.CurrentReactiveDraft,
                _page.EnvironmentMode, _page.PreferredOpeningChoiceSlotIndex, _page.PreferredOpeningRouteId,
                _page.PreferredRewardRouteGroupId, _page.OpeningConfiguration, ReopenedWithoutRequestedOpening,
                Context = now, ContextIssue = contextIssue
            },
            Changes = Differences(prior, now)
        };
    }

    // Compare values, including order and multiplicity. Absence of a captured
    // context is a gap, never a positive claim that the premises agree.
    internal static object Differences(object? before, object? after)
    {
        if (before is null || after is null)
            return new { Status = "ContextUnavailable", BeforeAvailable = before is not null, AfterAvailable = after is not null };
        var differences = new List<object>();
        void Compare(string path, JsonElement a, JsonElement b)
        {
            if (JsonElement.DeepEquals(a, b)) return;
            if (a.ValueKind == JsonValueKind.Object && b.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in a.EnumerateObject().Concat(b.EnumerateObject()).Select(p => p.Name).Distinct())
                {
                    bool left = a.TryGetProperty(name, out var x), right = b.TryGetProperty(name, out var y);
                    if (left && right) Compare(path + "." + name, x, y);
                    else differences.Add(new { Field = path + "." + name, Before = left ? (JsonElement?)x : null,
                        After = right ? (JsonElement?)y : null });
                }
            }
            else if (path == "Context.Players" && a.ValueKind == JsonValueKind.Array && b.ValueKind == JsonValueKind.Array &&
                     a.GetArrayLength() == b.GetArrayLength())
            {
                for (int i = 0; i < a.GetArrayLength(); i++) Compare($"{path}[{i}]", a[i], b[i]);
            }
            else differences.Add(new { Field = path, Before = a, After = b });
        }
        Compare("Context", JsonSerializer.SerializeToElement(before, SearchFeedbackAttempt.Json),
            JsonSerializer.SerializeToElement(after, SearchFeedbackAttempt.Json));
        return new { Status = "ComparedRecordedPremises", Fields = differences };
    }
}
