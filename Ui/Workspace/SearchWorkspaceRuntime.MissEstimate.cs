using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspaceRuntime
{
    internal SearchMissEstimate? CurrentMissEstimate()
    {
        // Count only this attempt from its actual (possibly resumed) entrance.
        // History coverage may include other origins, retries and overlapping runs.
        if (_startupCancellation is not null ||
            _eta is not { HasReliableQueryProbability: true, AcceptedResultProbability: { } p } ||
            _lastBatch is not { Start: { ScanStartOrdinal: { } first } start } || SessionResults.Count != 0 ||
            !ReferenceEquals(_lastBatch, store.ResultBatch) || start.Plan.RunOptions.SkipExactValidation ||
            start.Resolution.Continuation?.PublishedOrdinals.Count > 0 ||
            SessionProgress is not { } progress) return null;

        var workspace = store.Workspace;
        if (workspace.ResultBatchId != start.BatchId || !ReferenceEquals(workspace.ResultProgress, progress) ||
            workspace.ResultContinuation is not { } checkpoint ||
            checkpoint.SnapshotFingerprint != start.Plan.SnapshotFingerprint ||
            checkpoint.NextOrdinal > Beta110SeedCodec.SpaceSize) return null;
        return SearchMissEstimate.From(p, first, checkpoint, progress);
    }
}
