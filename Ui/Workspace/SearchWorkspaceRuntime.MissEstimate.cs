using RolltheSpire2.Presentation.Ui1;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspaceRuntime
{
    internal SearchMissEstimate? CurrentMissEstimate()
    {
        // Count only this attempt from its actual (possibly resumed) entrance.
        // History coverage may include other origins, retries and overlapping runs.
        if (_startupCancellation is not null ||
            _eta is not { HasReliableQueryProbability: true, AcceptedResultProbability: { } p } ||
            _lastBatch is not { Start: { } start } || SessionResults.Count != 0 ||
            !ReferenceEquals(_lastBatch, store.ResultBatch) || start.Plan.RunOptions.SkipExactValidation ||
            start.Resolution.Continuation?.PublishedOrdinals.Count > 0 ||
            SessionProgress is not { } progress) return null;

        // Only a text scan contributes to saved text coverage. A mapped scan
        // still has a contiguous prefix in its own frozen candidate space.
        ulong? entrance = start.Plan.IsMapped ? start.Plan.MappedStartOrdinal : start.ScanStartOrdinal;
        var workspace = store.Workspace;
        if (workspace.ResultBatchId != start.BatchId || !ReferenceEquals(workspace.ResultProgress, progress) ||
            workspace.ResultContinuation is not { } checkpoint ||
            checkpoint.SnapshotFingerprint != start.Plan.SnapshotFingerprint ||
            checkpoint.CandidateSourceIdentity != start.Plan.SourceIdentity ||
            entrance is not { } first || checkpoint.NextOrdinal > start.Plan.OrdinalLimit) return null;
        return SearchMissEstimate.From(p, first, checkpoint, progress);
    }
}
