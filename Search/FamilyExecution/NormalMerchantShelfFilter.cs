using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class NormalMerchantShelfFilter
{
    private const int SubwindowCapacity = 1 << 20;

    internal static FilterBodyDescription? TryPrepare(SearchModel model, FilterExecutionPreferences preferences)
    {
        const string id = MerchantRelicCondition.Domain;
        string revision = id + ".Gpu.PersonalBagShops.Modern113.v1";
        NormalMerchantShelfGpuPlan? plan;
        try
        {
            if (!NormalMerchantShelfGpuPlan.TryCompile(model, out plan, out string issue) || plan is null)
            {
                RuntimeLog.TryBackgroundInfo($"merchantShelfGpu=Unprepared;cause={issue};context={model.SnapshotFingerprint}");
                return null;
            }
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            FamilyAuxiliaryEvidence.Report(error, id, "GpuPlanPreparation", model.SnapshotFingerprint);
            return null;
        }

        if (plan.UsesRawTailGate) revision += ".RawTailGate.v1";
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        var preparation = new PreparedFilter(id)
        {
            Obligations = [new(id)],
            Remainders = plan.MayRetainUnknown ? [id + ":ProductionExactOnly"] : [],
            Survival = plan.RawTailSurvival is { } gatePass
                ? FamilySurvivalProjection.Resolved(id, gatePass, "MerchantRelic.RawTailGateOnly;FullShelfSurvivalUpperEstimate")
                : FamilySurvivalProjection.Unresolved(id, "MerchantRelic.JointShelfProbabilityUnknown")
        };
        return new(preparation, revision, profile.ProfileId)
        {
            UsesGpu = true,
            NumericRequirements = GpuNumericRequirements.Int64,
            PlayersCount = 1,
            CpuWorkers = preferences.WorkerCount,
            InputIdentity = model.SnapshotFingerprint,
            Cost = new() { Quote = (_, geometry, _) => Quote(plan, geometry) },
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense,
            CreateExecution = (body, _) => new GpuFilterExecution<PublicOrdinalGpuExecutor>(body,
                device => new(device, id, plan.Buffers, plan.ShaderSource(), SubwindowCapacity),
                (resource, input, token) =>
                {
                    var output = resource.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs, metrics.ReadbackMs, metrics.ReadbackBytes);
                }, resource => resource.Dispose(), plan.Reference, profile, resource => (resource.Device, resource.SetupMs),
                paritySample: 256)
        };
    }

    private static FamilyPhysicalQuote? Quote(NormalMerchantShelfGpuPlan plan, FamilyPhysicalQuoteRequest geometry)
    {
        if (geometry.PrivateInput || geometry.PrivateOutput) return null;
        var meta = plan.Buffers[0];
        double priorShopDraws = (meta[0] - 1) * meta[7];
        // 4060 Laptop reference, 67M dense roots: three-shop replays without the
        // bag-tail gate took roughly 5–6 ns/root in dispatch+sync; the gated
        // three/five-target cases took roughly 3/1.7. These are coarse anchors.
        double fullReplay = 2 + .05 * priorShopDraws;
        double ns = plan.RawTailSurvival is { } pass
            ? 1.6 + (1 - Math.Pow(1 - pass, 32)) * fullReplay : fullReplay;
        if (geometry.CompactInput) ns += .4; // Ordinal decode on the device.
        return FamilyCoarsePricing.Gpu(MerchantRelicCondition.Domain,
            plan.UsesRawTailGate ? "MerchantShelf.RawTail" : "MerchantShelf.Replay", ns, SubwindowCapacity, geometry,
            FormattableString.Invariant($"Shops={meta[0]};PriorShopDraws={priorShopDraws};RawTailPass={plan.RawTailSurvival:G6};Reference=ShelfDispatch.20261201;NoHostTransport"));
    }
}
