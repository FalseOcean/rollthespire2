using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class NormalMerchantShelfFilter
{
    private const int SubwindowCapacity = 1 << 20;

    internal static FilterBodyDescription? TryPrepare(SearchModel model, FilterExecutionPreferences preferences, bool preferGpu)
    {
        const string id = MerchantRelicCondition.Domain;
        string revision = id + ".Gpu.PersonalBagShops.Modern113.v1" + PublicOrdinalGpuExecutor.MirrorRevision;
        NormalMerchantShelfPlan? plan;
        try
        {
            if (!NormalMerchantShelfPlan.TryCompile(model, out plan, out string issue, allowPartyCpu: !preferGpu) || plan is null)
            {
                RuntimeLog.TryBackgroundInfo($"merchantShelf=Unprepared;preferGpu={preferGpu};cause={issue};context={model.SnapshotFingerprint}");
                return null;
            }
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            FamilyAuxiliaryEvidence.Report(error, id, "ShelfPlanPreparation", model.SnapshotFingerprint);
            return null;
        }

        if (model.CompiledSearch.Context.AppliedCustomRun?.Has("DEADLY_EVENTS") == true)
            revision += ".ModifierBagRemoval.v1";
        if (plan.UsesRawTailGate) revision += plan.UsesShortTailShader ? ".RawTailGate.v2" : ".RawTailGate.v1";
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        var preparation = new PreparedFilter(id)
        {
            Obligations = [new(id)],
            Remainders = plan.MayRetainUnknown ? [id + ":ProductionExactOnly"] : [],
            Survival = plan.RawTailSurvival is { } gatePass
                ? FamilySurvivalProjection.Resolved(id, gatePass, "MerchantRelic.RawTailGateOnly;FullShelfSurvivalUpperEstimate")
                : FamilySurvivalProjection.Unresolved(id, "MerchantRelic.JointShelfProbabilityUnknown")
        };
        if (model.Authority.PlayersCount > 1 && plan.MayRetainUnknown) return null;
        var cpu = PrepareCpu(preparation, plan, profile, preferences.WorkerCount, model);
        if (!preferGpu) return cpu;
        return new(preparation, revision, profile.ProfileId)
        {
            UsesGpu = true,
            NumericRequirements = GpuNumericRequirements.Int64,
            PlayersCount = 1,
            CpuWorkers = preferences.WorkerCount,
            CpuAlternatives = cpu is null ? [] : [cpu],
            SmallTailCpuMatcher = cpu?.SmallTailCpuMatcher,
            InputIdentity = model.SnapshotFingerprint,
            Cost = new() { Quote = (_, geometry, _) => Quote(plan, geometry) },
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense,
            CreateExecution = (body, _) => new GpuFilterExecution<PublicOrdinalGpuExecutor>(body,
                device => new(device, id, plan.Buffers, plan.ShaderSource(), SubwindowCapacity, mirrorSmallOutputs: true),
                (resource, input, token) =>
                {
                    var output = resource.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs, metrics.ReadbackMs, metrics.ReadbackBytes);
                }, resource => resource.Dispose(), plan.Reference, profile, resource => (resource.Device, resource.SetupMs),
                paritySample: 256)
        };
    }

    private static FilterBodyDescription? PrepareCpu(PreparedFilter preparation, NormalMerchantShelfPlan plan,
        IRuntimeProfile profile, int workers, SearchModel model)
    {
        string identity = model.SnapshotFingerprint;
        var replay = NormalMerchantShelfCpuPlan.Prepare(plan.Buffers[0], plan.Buffers[1], model.Authority.PlayerSlotIndex);
        if (replay is null) return null;
        const string id = MerchantRelicCondition.Domain;
        string revision = model.Authority.PlayersCount > 1 ? id + ".Cpu.PartyShopBagTail.v1" : id + ".Cpu.ShopBagTail.v1";
        if (!replay.CoversAll) preparation = preparation with { Remainders = [id + ":ProductionExactOnly"] };
        FamilyConditionPerformanceProjection Condition(bool compact) =>
            CpuFilterExecution.Describe(id, revision, workers, 65536, true, false, compact);
        var costs = FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(id, "CpuCostSnapshot", CpuCostCalibration.Capture, null, identity);
        FamilyPhysicalQuote? Raw(FamilyPhysicalQuoteRequest geometry) => replay.Quote(geometry, workers);
        return new(preparation, revision, profile.ProfileId)
        {
            InputIdentity = identity, PlayersCount = model.Authority.PlayersCount, CpuWorkers = workers,
            WindowCapacity = 65536, CpuChunkCapacity = CpuFilterExecution.Capacity,
            PerformanceProjection = Condition,
            Cost = new() { CalibrationQuote = Raw, Quote = (body, geometry, _) => Raw(geometry) is { } raw
                ? costs?.Local(raw, body.ResolveConditionPerformance(geometry.CompactInput).PhysicalImplementationRevision,
                    workers, geometry.CompactInput) ?? raw : null },
            SmallTailCpuMatcher = replay.Matches,
            CreateExecution = (selected, _) => new CpuFilterExecution(selected, profile, replay.Matches, true)
        };
    }

    private static FamilyPhysicalQuote? Quote(NormalMerchantShelfPlan plan, FamilyPhysicalQuoteRequest geometry)
    {
        if (geometry.PrivateInput || geometry.PrivateOutput) return null;
        var meta = plan.Buffers[0];
        double priorShopDraws = (meta[0] - 1) * meta[7];
        // 4060 Laptop reference, 67M dense roots: three-shop replays without the
        // bag-tail gate took roughly 5–6 ns/root in dispatch+sync; the gated
        // three/five-target cases took roughly 3/1.7. With the short position
        // gate, two 4.29B five-target intervals took 1.12 and 1.24 ns/root.
        double fullReplay = 2 + .05 * priorShopDraws;
        double ns = plan.RawTailSurvival is { } pass
            ? (plan.UsesShortTailShader ? 1.3 : 1.6) + (1 - Math.Pow(1 - pass, 32)) * fullReplay : fullReplay;
        if (geometry.CompactInput) ns += .4; // Ordinal decode on the device.
        return FamilyCoarsePricing.Gpu(MerchantRelicCondition.Domain,
            plan.UsesRawTailGate ? "MerchantShelf.RawTail" : "MerchantShelf.Replay", ns, SubwindowCapacity, geometry,
            FormattableString.Invariant($"Shops={meta[0]};PriorShopDraws={priorShopDraws};RawTailPass={plan.RawTailSurvival:G6};ShortTail={plan.UsesShortTailShader};Reference=ShelfDispatch.20261201+20261213;NoHostTransport"));
    }
}
