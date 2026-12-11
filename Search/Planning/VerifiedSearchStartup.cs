using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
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
            try
            {
                owner = new FamilyGpuExecutionOwner();
                numerics = await owner.VerifyNumericsAsync(token, injectMismatch).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException &&
                !failOnPhysicalRecovery && !plan.RunOptions.SkipExactValidation && !HasExplicitPhysicalControl())
            {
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
            var session = StartPrepared(plan, queueCapacity, null, traceSingleCandidateSeed, failOnPhysicalRecovery,
                true, continuation, null, numerics, owner);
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
