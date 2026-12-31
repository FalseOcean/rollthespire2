using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record ModernNeowCapsuleComposite(ModernCapsuleGpuPlan Capsule, long SourceMask)
{
    internal const string Revision = ".ModernCapsuleLocalSameRoute.20261114.v1";
    private const string Neow = "N.Neow";

    internal static bool TryCreate(SearchModel model, NeowReplayPlan n, FilterBodyDescription neow,
        FilterBodyDescription relic, bool allowFloat64, out FilterBodyDescription? composite, bool useCompatibleSeedHash = false)
    {
        composite = null;
        if (!n.AuditedModern113IdentityReplay || n.Authority.PlayersCount != 1 || !n.Bones ||
            n.StructuredConditions.Length == 0 && !n.HasFinalCurseFastProjection ||
            n.ExactOnly.Any(issue => issue is not (NeowCapsuleNonCombatContinuation.Remainder or NeowCapsuleNonCombatContinuation.BoundedRemainder)) ||
            !neow.UsesGpu || neow.FamilyId != Neow || !neow.Coverage.SequenceEqual([Neow]) ||
            !relic.UsesGpu || relic.FamilyId != RelicFamily.Id ||
            !relic.Coverage.SequenceEqual([ModernCapsuleRelicFamily.Obligation]) ||
            relic.CapsuleSource is not { } bag) return false;
        var r = bag.Route;
        if (r.Selected != n.Selected || !r.Bones || r.First != n.First || r.Second != n.Second) return false;

        var variant = allowFloat64 ? GpuNumericalVariant.NativeFloat64 : GpuNumericalVariant.IntegerRne;
        if (bag.PackGpu(variant, withLocalNeow: true) is not { } capsule) return false;
        var packed = neow.NeowFirstDrawSource?.Plan;
        if (packed is null && (!NeowSingleplayerGpuPlan.TryCreate(n, out packed, out _) || packed is null)) return false;
        var gpu = packed with
        {
            NumericalVariant = allowFloat64 ? NeowGpuNumericalVariant.NativeFloat64 : NeowGpuNumericalVariant.IntegerUnitFloat,
            DirectNestedMode = 0
        };
        var local = new ModernNeowCapsuleComposite(capsule, gpu.FixedPairLocalSourceMask);
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        var options = (neow.NeowFirstDrawSource?.Options ??
            NeowGpuOptimizations.Capture() with { CompatibleSeedHash = useCompatibleSeedHash }).ForLocalCapsule(gpu);
        string RevisionFor(bool compact) => (compact ? NeowFamilyGpuPlan.CompactRevision :
            gpu.UsesStagedDense ? NeowFamilyGpuPlan.StagedDenseRevision : NeowFamilyGpuPlan.DenseRevision) +
            Revision + (capsule.UsesTrackedRanks ? ".TrackedRanks" : "") +
            (allowFloat64 ? ".NativeFloat64" : ".IntegerUnitFloat") +
            gpu.FixedPairLocalSourceRevision(compact || !gpu.UsesStagedDense ? 3 : 2) +
            (gpu.UsePairMask ? NeowFamilyGpuPlan.PairMaskRevision : "") +
            gpu.LocalObservationRevision + gpu.ModernTransformGateRevision + gpu.EntryIdentityRevision +
            options.Applicable(gpu, compact).Revision + NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision;
        var preparation = PreparedFilter.Together(Neow, neow, relic);
        if (bag.LocalHasUnresolvedPickup)
            preparation = preparation with { Remainders = [..preparation.Remainders,
                Neow + ":UnresolvedCapsulePickupContinuationRetainedForExact"] };
        composite = new(preparation, RevisionFor(false), profile.ProfileId)
        {
            InputIdentity = model.SnapshotFingerprint,
            UsesGpu = true,
            PlayersCount = 1,
            CpuWorkers = neow.CpuWorkers,
            WindowCapacity = NeowFamilyGpuExecutor.Capacity,
            PreferredRootWindowSize = neow.PreferredRootWindowSize,
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense,
            NumericRequirements = gpu.GpuNumericRequirements,
            PhysicalBodies = [neow, relic],
            DenseGpuCheckpointBytesAtBaseWindow = neow.DenseGpuCheckpointBytesAtBaseWindow,
            Cost = new() {
                Quote = (_, geometry, passed) => local.Quote(n, gpu, neow, relic, geometry, passed)
            },
            PerformanceProjection = compact => new(Neow, RevisionFor(compact),
                "ModernNeowCapsule.LocalSameOrderedPickups", 1, "IndependentAbi1;SharedOrderedPickupWork", true),
            CreateExecution = (self, _) => new GpuFilterExecution<NeowFamilyGpuExecutor>(self,
                device => new(device, gpu, 0x4d4e5243u, optimizations: options, modernLocalCapsule: local), (execution, input, token) =>
                {
                    var output = execution.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs,
                        metrics.ReadbackMs, metrics.ReadbackBytes);
                }, execution => execution.Dispose(), root => bag.MatchesLocal(root, n), profile,
                execution => (execution.Device, execution.SetupMs), 256)
        };
        return true;
    }

    // Both implementations run the same staged offer and pair gates.
    // If a Capsule can be taken first, testing its contents before the
    // companion can avoid a whole reward replay. The reverse order cannot
    // claim that saving. Charge tracked heads once across both orders.
    private FamilyPhysicalQuote? Quote(NeowReplayPlan route, NeowFamilyGpuPlan gpu, FilterBodyDescription n,
        FilterBodyDescription r, FamilyPhysicalQuoteRequest geometry, IReadOnlySet<string> passed)
    {
        if (geometry.CompactInput || geometry.PrivateOutput || geometry.PrivateInput ||
            // In a single module the added route can change register
            // pressure even on rejected lanes. Only the staged kernel
            // isolates that cost to a compacted pair checkpoint.
            !gpu.UsesStagedDense || !Capsule.UsesTrackedRanks || SourceMask < 0 ||
            gpu.UsesIndependentBonesOrder(2) || !route.NeedsRewards ||
            route.HasFinalCurseFastProjection || route.HasCapsuleRarityGate ||
            FamilyPhysicalQuote.Computation(n, geometry, geometry.CostSnapshot, passed) is not { } entry ||
            r.ResolveSurvival(new HashSet<string>(passed) { Neow }).SurvivalProbability is not double retain) return null;
        bool capsuleFirst = route.First is Beta110FastRelicCatalog.InvalidId or
            Beta110FastRelicCatalog.LargeCapsule or Beta110FastRelicCatalog.SmallCapsule;
        double avoided = capsuleFirst ? (1 - retain) * NeowWorkEstimate.CapsuleCompanion(route).GpuNanoseconds : 0;
        double extra = RelicWorkEstimate.CapsuleTail(Capsule);
        double reach = NeowWorkEstimate.PickupReach(route, gpu, false);
        double ns = entry.NanosecondsPerInput + reach * (extra - avoided) * entry.GpuCostRatio;
        if (!(ns > 0)) return null;
        return entry with {
            Shape = "NR.OrderedCapsulePickups", NanosecondsPerInput = ns,
            ReferencePeakThroughput = 1e9 / ns, LocalCostSource = "ComponentComposition",
            Evidence = FormattableString.Invariant($"NR.SameRoute;PairReach={reach:G9};TrackedHeadsNs={extra:G9};CompanionAvoidedNs={avoided:G9};EstimatedNotMeasured;") + entry.Evidence
        };
    }

    internal string ShaderSource(int stage)
    {
        string binding = stage == 2 ? "13" : "11";
        string numeric = Capsule.NumericalVariant == GpuNumericalVariant.IntegerRne
            ? FamilyGpuComputeUtility.LoadEmbeddedShader("NextIntIntegerRne.glsl") + """

                uint mc_child_index(inout RngState child, uint bound) {
                    uint64_t word = next_u64(child);
                    return rt2_next_int_rne_raw32(uint(word), uint(word >> 32u), bound);
                }
                """
            : """
                uint mc_child_index(inout RngState child, uint bound) {
                    double unit = double(next_u64(child) >> 11u) * 1.1102230246251565e-16lf;
                    return uint(unit * double(bound));
                }
                """;
        return "#define RT2_N_MODERN_LOCAL_CAPSULE 1\n#define MC_LOCAL_NEOW 1\n#define MC_META_BINDING " + binding +
            "\n#define MC_CHILD_INDEX(bound) mc_child_index(child,bound)\n" +
            "#define MC_COMPANION_INDEX(bound) mc_child_index(rewards,bound)\n#define MC_COMPANION_WORD() next_u64(rewards)\n" +
            "#define MC_MAX_LANE " +
            Math.Max(1, Capsule.MaxLaneLength).ToString(System.Globalization.CultureInfo.InvariantCulture) +
            "\n#define MC_TRACKED " + (Capsule.UsesTrackedRanks ? "1\n" : "0\n") + numeric + "\n" +
            FamilyGpuComputeUtility.LoadEmbeddedShader("ModernCapsuleRelic.glsl") + "\n" +
            FamilyGpuComputeUtility.LoadEmbeddedShader("ModernNeowCapsuleLocal.glsl");
    }
}
