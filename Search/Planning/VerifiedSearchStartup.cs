using System.Diagnostics;
using System.Runtime.ExceptionServices;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
    // Pure planning creates no GPU resources. A speculative FP64 plan can
    // only be published after the current local device verifies both widths.
    private sealed record ConcurrentPlan(FamilyExecutionPlan Plan, double ElapsedMs,
        IReadOnlyList<FilterConstructionWarning> Warnings);

    internal static bool CanReuseVerifiedPlan(FamilyGpuNumericReceipt numerics, long quotedAt, out bool sameDevice)
    {
        sameDevice = quotedAt == SearchPerformanceProfileFoundation.QuoteDeviceRevision;
        return numerics.Int64 && numerics.Float64 && sameDevice;
    }

    private static ConcurrentPlan? PrepareDuringVerification(PreparedSearch request,
        Task<FamilyGpuNumericReceipt> verification, CancellationToken token)
    {
        if (token.IsCancellationRequested || verification.IsCompleted) return null;
        long started = Stopwatch.GetTimestamp();
        var candidate = FilterConstructionWarning.Collect(
            () => PlanWithRegisteredFamilies(request, gpuAvailable: true, gpuFloat64Available: true,
                gpuInt64Available: true, out _, token),
            out var warnings);
        return new(candidate, Stopwatch.GetElapsedTime(started).TotalMilliseconds, warnings);
    }

    // The owner used for verification is transferred to the selected session.
    // CPU selection, cancellation and failed admission release it here instead.
    internal static async Task<ProductionSearchSession> StartVerifiedAsync(PreparedSearch plan,
        CancellationToken token, int queueCapacity = 64, string traceSingleCandidateSeed = "",
        bool failOnPhysicalRecovery = false, bool? gpuAvailable = null, SearchContinuationSnapshot? continuation = null,
        Func<FamilyGpuNumericProbe, bool>? injectMismatch = null)
    {
        token.ThrowIfCancellationRequested();
        if (!GpuAvailability(gpuAvailable) || !FamilyExactTimingDomains.HasQueryWork(plan.Model.CompiledSearch.NormalizedQuery))
            return Start(plan, queueCapacity, traceSingleCandidateSeed: traceSingleCandidateSeed,
                failOnPhysicalRecovery: failOnPhysicalRecovery, gpuAvailable: false, continuation: continuation);

        using var scope = RuntimeLog.SearchScope(RuntimeLog.SessionId.Length > 0 ? RuntimeLog.SessionId : Guid.NewGuid().ToString("N"));
        FamilyGpuExecutionOwner? owner = null;
        Exception? failure = null;
        try
        {
            SearchContinuationIdentity.BeginPreparation(plan);
            FamilyGpuNumericReceipt numerics;
            var preview = FamilyGpuNumerics.Preview();
            long pricingDevice = SearchPerformanceProfileFoundation.QuoteDeviceRevision;
            bool overlap = !FamilyDeviceProfileFoundation.Initialization.Capture().IsMetal &&
                (preview is null or { Int64: true, Float64: true }) &&
                !plan.RunOptions.SkipExactValidation && !HasExplicitPhysicalControl();
            ConcurrentPlan? candidate = null;
            ExceptionDispatchInfo? planningError = null;
            try
            {
                owner = new FamilyGpuExecutionOwner();
                var verification = owner.VerifyNumericsAsync(token, injectMismatch).AsTask();
                if (overlap && !verification.IsCompleted)
                {
                    // The owner runs its probe on its own thread. Always join both
                    // operations, including cancellation or a failed optional GPU.
                    try
                    {
                        candidate = await Task.Run(() => PrepareDuringVerification(plan, verification, token))
                            .ConfigureAwait(false);
                    }
                    catch (Exception error) { planningError = ExceptionDispatchInfo.Capture(error); }
                }
                numerics = await verification.ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException &&
                !failOnPhysicalRecovery && !plan.RunOptions.SkipExactValidation && !HasExplicitPhysicalControl())
            {
                if (planningError is not null)
                    FamilyAuxiliaryEvidence.Report(planningError.SourceException, nameof(FamilyExecutionCoordinator),
                        "DiscardedGpuPlan", plan.SnapshotFingerprint);
                string stage = owner?.TryGetCreationFailure(error, out _) == true
                    ? "CreateLocalRenderingDevice" : "VerifyLocalDeviceNumerics";
                FamilyAuxiliaryEvidence.Read(nameof(FamilyExecutionCoordinator), "DeviceVerificationFailure", () =>
                {
                    RuntimeIssueLedger.Current.Record(error, "GpuInitializationUnavailable", nameof(FamilyExecutionCoordinator), stage,
                        "issues.cpu_after_gpu_failure", RuntimeIssueSeverity.Warning, plan.SnapshotFingerprint);
                    return true;
                }, false, plan.SnapshotFingerprint);
                if (owner is not null)
                {
                    await owner.DisposeAsync().ConfigureAwait(false);
                    owner = null;
                }
                token.ThrowIfCancellationRequested();
                return StartPrepared(plan, queueCapacity, null, traceSingleCandidateSeed, failOnPhysicalRecovery,
                    false, continuation, null);
            }
            token.ThrowIfCancellationRequested();
            if (CanReuseVerifiedPlan(numerics, pricingDevice, out bool sameDevice))
            {
                planningError?.Throw();
                if (candidate is not null)
                    foreach (var warning in candidate.Warnings) warning.Publish();
            }
            else
            {
                if (candidate is not null)
                    RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ConcurrentPlanDiscarded;sameQuoteDevice={sameDevice};int64={numerics.Int64};fp64={numerics.Float64}");
                if (planningError is not null)
                    FamilyAuxiliaryEvidence.Report(planningError.SourceException, nameof(FamilyExecutionCoordinator),
                        "DiscardedGpuPlan", plan.SnapshotFingerprint);
                candidate = null;
            }
            var session = StartPrepared(plan, queueCapacity, null, traceSingleCandidateSeed, failOnPhysicalRecovery,
                true, continuation, null, numerics, owner, candidate);
            if (session.ExecutionPlan.OrderedFamilies.Any(body => body.UsesGpu)) owner = null;
            return session;
        }
        catch (Exception error)
        {
            failure = error;
            if (error is not OperationCanceledException)
                Infrastructure.Snapshots.ProductionSearchReplay.LogSessionWorkload(plan, RuntimeLog.SessionId);
            throw;
        }
        finally
        {
            if (owner is not null)
            {
                try { await owner.DisposeAsync().ConfigureAwait(false); }
                catch (Exception cleanup) when (failure is not null)
                { throw new AggregateException("VerifiedSearchStartup.OwnerCleanup", failure, cleanup); }
            }
        }
    }
}
