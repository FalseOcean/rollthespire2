using System.Text.Json;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

// This belongs to one delivered row, including after an explicit manual check.
// SearchSubmission is shared by the history pack. Keep the proof independent of
// the sampled diagnostic lists, the current run and the active editor.
internal sealed record SearchRowReceipt(string RowId, string? BatchId, string Seed,
    JsonElement? SearchSubmission, JsonElement? OriginalDecision, JsonElement? ManualDecision = null,
    JsonElement? BeforeManualCheck = null)
{
    internal static SearchRowReceipt Delivered(SearchStartContext start, SearchFeedbackAttempt? attempt, SearchCandidate candidate) =>
        new(Guid.NewGuid().ToString("N"), start.BatchId, candidate.Seed,
            attempt?.BatchId == start.BatchId ? attempt.Request : null, Decision(candidate));

    internal static SearchRowReceipt ManuallyChecked(PersistedSearchResult prior, SearchCandidate candidate)
    {
        var before = prior.Delivery?.BeforeManualCheck ??
            TryCapture(new { Source = "StoredBeforeManualCheck", prior.Seed, prior.ValidationDisposition, prior.IsUnverified,
                prior.ValidationIssue, prior.IsUnfiltered, prior.WitnessOpeningRouteId, prior.QueryFingerprint,
                prior.RewardOpenings, prior.RewardHits, prior.MapRouteWitnesses, prior.CustomOpening,
                prior.Party, prior.TreasureSources, Context = prior.Context });
        var original = prior.Delivery ?? new SearchRowReceipt(Guid.NewGuid().ToString("N"), null, prior.Seed, null, before);
        return original with { ManualDecision = Decision(candidate), BeforeManualCheck = before };
    }

    private static JsonElement? Decision(SearchCandidate candidate) => TryCapture(new
    {
        CapturedUtc = DateTimeOffset.UtcNow, candidate.Seed, candidate.CharacterKey,
        candidate.Ascension, candidate.ProfileId, candidate.SnapshotFingerprint,
        candidate.IsUnfiltered, candidate.ValidationDisposition, candidate.ValidationIssue,
        candidate.ExecutionWarnings, candidate.Evaluation
    });

    private static JsonElement? TryCapture(object value)
    {
        try { return JsonSerializer.SerializeToElement(value, SearchFeedbackAttempt.Json); }
        catch (Exception error)
        {
            RuntimeIssueLedger.Current.Record(error, "FeedbackMetadataCaptureFailed", nameof(SearchRowReceipt),
                "DeliveryEvidence", "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
            return null;
        }
    }
}

// Row objects are immutable after publication (a later recheck replaces the row).
// Freeze the list and the actual recheck alongside it at the button press. Do not
// look up a seed in today's workspace when opening the next result or exporting.
internal sealed record SearchResultFeedback(string EntryPoint, string OpenedWith, int Index, int Count,
    string HistoryId, WorkbenchSearchDraft? RecordedDraft, SearchEnvironmentSignature? RecordedEnvironment,
    PersistedSearchResult Row, PersistedSearchResult? Recheck, SearchEnvironmentSignature? RecheckEnvironment,
    string? ShownStatus = null, bool? RecheckVisible = null)
{
    internal string? LinkIssue
    {
        get
        {
            if (Row.SourceAssociation?.SearchRecordId is { Length: > 0 } source && source != HistoryId)
                return "ConflictingHistoryId";
            if (Row.Delivery is not { BatchId.Length: > 0 } delivery)
                return "NoRecordedBatchId";
            if (delivery.Seed != Row.Seed || !Guid.TryParseExact(delivery.BatchId, "N", out _) ||
                !Guid.TryParseExact(delivery.RowId, "N", out _))
                return "ConflictingDelivery";
            if (delivery.OriginalDecision is { } proof && !Matches(proof, "Seed", Row.Seed))
                return "ConflictingOriginalDecision";
            if (delivery.SearchSubmission is not { ValueKind: JsonValueKind.Object } request ||
                !Matches(request, "BatchId", delivery.BatchId) ||
                !request.TryGetProperty("StartedAtUtc", out var start) || start.ValueKind != JsonValueKind.String ||
                !start.TryGetDateTimeOffset(out var time) || time != Row.SearchStartedAtUtc)
                return "MissingOrConflictingSubmission";
            if (HistoryId.Length > 0 && !Matches(request, "HistoryId", HistoryId))
                return "ConflictingHistoryId";
            if (Row.SourceAssociation is { QueryKey.Length: > 0 } association &&
                !Matches(request, "QueryKey", association.QueryKey))
                return "ConflictingQuery";
            if (delivery.ManualDecision is null && Row.QueryFingerprint.Length > 0 &&
                !Matches(request, "QueryFingerprint", Row.QueryFingerprint))
                return "ConflictingQueryFingerprint";
            return null;
        }
    }

    private static bool Matches(JsonElement obj, string name, string value) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String && field.GetString() == value;

    internal string? VerifiedBatchId => LinkIssue is null ? Row.Delivery!.BatchId : null;

    internal static void SeedCopied(string seed, string source, FeedbackJournal? history,
        PersistedSearchResult? row = null, string? historyId = null)
    {
        FeedbackPlayObservation.Copied(null);
        if (history is null || row?.Delivery is not { } receipt || row.Seed != seed || row.Context is not { } context)
            return;
        try
        {
            var origin = new SearchResultFeedback(source, "CopiedSeed", 0, 1,
                historyId ?? row.SourceAssociation?.SearchRecordId ?? "", null, null, row, null, null);
            if (origin.VerifiedBatchId is not { } id ||
                context.Players.Where((p, i) => p.Slot != i).Any()) return;
            var config = context.CustomRun;
            var setup = new FeedbackRunSetup(row.Seed, context.GameVersion, context.Profile.ToString(),
                context.Ascension, context.Players.Select(p => p.Character.Serialized).ToArray(),
                config?.BaseMode ?? "Standard", config?.Modifiers.Select(m => m.Id + "/" + m.Character).ToArray() ?? [],
                config is { BaseMode: "Standard" } or { Modifiers.Length: > 0 });
            var now = DateTimeOffset.UtcNow;
            FeedbackPlayObservation.Copied(new(receipt.RowId, id, source, now, setup, history));
            history.Write("ResultAction", Guid.NewGuid().ToString("N"), "CopiedSeed",
                new { Source = source, BatchId = id, Seed = seed }, outcome: "Copied", rowId: receipt.RowId);
        }
        catch (Exception error)
        {
            RuntimeIssueLedger.Current.Record(error, "FeedbackMetadataCaptureFailed", nameof(SearchResultFeedback),
                "SeedCopied", "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
        }
    }

    internal object Evidence() => new
    {
        EntryPoint, OpenedWith, Index, Count, HistoryId, ShownStatus,
        Link = LinkIssue ?? "DeliveredRow", VerifiedBatchId, Row,
        QueryEvidence = LinkIssue is null ? "SubmittedRequest" :
            RecordedDraft is null || LinkIssue == "ConflictingHistoryId" ? "Missing" : "ContainingHistoryOnly",
        DecisionEvidence = Row.Delivery?.OriginalDecision is null ? "StoredRowOnly" :
            Row.Delivery.BatchId is null ? "StoredBeforeManualCheck" : "OriginalEvaluation",
        // In older versions the containing history is the best available
        // evidence. Its conditions are not proof of a particular execution.
        ContainingQuery = LinkIssue == "ConflictingHistoryId" ? null : RecordedDraft?.WithoutCapturedAuthority(),
        RecordedEnvironment, Recheck, RecheckEvaluation = Recheck?.RecheckEvaluation, RecheckEnvironment, RecheckVisible
    };
}
