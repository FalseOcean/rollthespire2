using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Search.Runtime;

public sealed partial class ProductionSearchSession
{
    private SearchCandidate CreateCandidate(TrustedRootHashInput input, SearchBatch batch,
        ProductionExactSearchResult? exact = null)
    {
        var warnings = BatchExecutionWarnings(batch);
        var mapSearch = CaptureMapSearch(batch.BatchBase, checked(batch.BatchBase + (ulong)batch.BatchCandidateCount));
        if (exact is not null) return exact.ToCandidate(_plan, input.CanonicalSeed, warnings, mapSearch);
        return new(input.CanonicalSeed, _plan.Model.ProfileId, _plan.Model.CharacterKey, _plan.Model.Ascension,
            _plan.SnapshotFingerprint, _plan.Model.Authority, SearchQueryEvaluation.NotEvaluatedByPolicy("CandidateValidationSkipped"))
        {
            ValidationIssue = "CandidateValidationSkipped", IsUnfiltered = ExecutionPlan.AllConditionsUnfiltered || BatchHasNoFilters(batch),
            ExecutionWarnings = warnings, MapSearch = mapSearch
        };
    }

    private async ValueTask<bool> PublishCandidateAsync(TrustedRootHashInput input, SearchBatch batch,
        ulong ordinal, CancellationToken cancellationToken, ProductionExactSearchResult? exact = null,
        bool modeledNonHitSample = false, bool retrying = false, bool extraBlocked = false)
    {
        if (!input.HasCanonicalSeed) throw new InvalidOperationException("MissingDeliverySeed");
        if (exact is not { IsMatch: true } && !_plan.ShowBlockedSeeds && GameSeedText.IsBlocked(input.CanonicalSeed))
        {
            _recovery.ResolveCandidate(ordinal);
            return true;
        }
        bool countsTowardTarget = !extraBlocked && (exact is null || exact.IsMatch);
        bool limitedUnverified = !extraBlocked && !countsTowardTarget && !modeledNonHitSample && !retrying;
        int reservation = countsTowardTarget ? TryReserve(ref _reservedMatches)
            : limitedUnverified ? TryReserve(ref _reservedUnverified) : 0;
        if (countsTowardTarget && reservation == 0) return false;
        // Keep a bounded set of unresolved rows alongside the requested hits. Outstanding
        // receipts from an earlier run must still be delivered even if its target was larger.
        if ((limitedUnverified && reservation == 0) || !_recovery.BeginDelivery(ordinal, modeledNonHitSample, input.CanonicalSeed))
        {
            _recovery.ResolveCandidate(ordinal);
            return true;
        }
        SearchCandidate output;
        try
        {
            output = CreateCandidate(input, batch, exact);
            if (_beforeCandidatePublish is not null && !modeledNonHitSample)
                await _beforeCandidatePublish(reservation, cancellationToken).ConfigureAwait(false);
            await _candidates.Writer.WriteAsync(output, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _recovery.AbandonDelivery(ordinal);
            if (countsTowardTarget) Interlocked.Decrement(ref _reservedMatches);
            if (limitedUnverified) Interlocked.Decrement(ref _reservedUnverified);
            throw;
        }
        if (extraBlocked)
        {
            _recovery.ResolveCandidate(ordinal, published: true);
            return true;
        }
        // Count only successfully published outputs, including in diagnostic candidate mode.
        int classificationCount = output.IsUnverified ? Interlocked.Increment(ref _unverifiedCandidates)
            : Interlocked.Increment(ref _confirmedCandidates);
        Interlocked.Increment(ref _matches);
        if (modeledNonHitSample) Interlocked.Increment(ref _modeledNonHitSampleCount);
        if (exact is not null) _recovery.ResolveCandidate(ordinal, published: true);
        RecordPublishedCandidate(output, classificationCount);
        if (countsTowardTarget && Interlocked.Increment(ref _targetCandidates) >= _plan.TargetMatchCount)
        {
            Interlocked.Exchange(ref _targetReached, 1);
            _lifetime.Cancel();
        }
        return true;
    }

    private bool BatchHasNoFilters(SearchBatch batch) => _families.Count > 0 &&
        _executionContext.CaptureFilterIsolations(batch).Any(i => i.FamilyId == _families[0].Body.FamilyId);
}
