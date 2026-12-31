using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

// Cost only: no candidate evaluation, RNG, joint-family work or new probability
// solver. The old eight N numerical classes and 33/42/210ns CPU envelopes are
// reference anchors, not measurements of the current device/optimization.
internal static class NeowWorkEstimate
{
    internal const double DirectGpuDrawNanoseconds = .10;
    internal const double DenseDirectDrawNanoseconds = .04;
    internal const double CompactRecheckNanoseconds = .20;
    internal static double? FirstDrawReach(NeowFamilyGpuPlan gpu, NeowGpuOptimizations options)
    {
        var intervals = options.LeafyStrikeCheckpoint
            ? NeowFamilyGpuExecutor.CompileTransformFirstDraw(gpu)?.Intervals
            : NeowFamilyGpuExecutor.CompileOfferInterval(gpu)?.Intervals;
        return intervals?.Sum(range => (double)(range.UpperExclusive - range.LowerInclusive)) /
            NeowStaticDrawGateCompiler.MantissaSpace;
    }
    internal readonly record struct Work(double Draws, double PoolVisits, double Comparisons, int Routes)
    {
        internal double GpuNanoseconds => .10 * Draws + .002 * PoolVisits + .015 * Comparisons;
    }

    internal static Work Describe(NeowReplayPlan p)
    {
        if (p.StructuredConditions.Length == 0 && !p.HasFinalCurseFastProjection) return default;
        bool rewards = p.NeedsRewards;
        bool niche = p.NeedsNicheOrKaleidoscopePools;
        bool transform = p.NeedsTransformations;
        bool potion = p.Authority.UsesChildShuffle ? p.NeedsPotions : (p.EnabledDomains & Beta110FastDomain.PhialHolsterPotions) != 0;
        var sources = LocalSources(p);
        // An unpinned Bones route executes two acquired sources, not the whole
        // eligible pool. Bound by the two heaviest possible local operations.
        var work = sources.Select(id => Source(id, p.Authority.EffectCatalog, rewards,
            id == Beta110FastRelicCatalog.NewLeaf && p.Authority.UsesChildShuffle ? transform : niche, transform, potion))
            .OrderByDescending(w => w.Draws + w.Visits / 16).Take(p.Bones ? 2 : 1).ToArray();
        double advances = p.AuthoredUpgrades is { } upgrades
            ? upgrades.Advances.Select(a => (double)Math.Max(0, a)).DefaultIfEmpty().Max() * (p.Bones ? 2 : 1) : 0;
        return new(work.Sum(w => w.Draws) + advances + Math.Max(0, p.SharedNicheDraws) + Math.Max(0, p.SharedPotionDraws) +
                (p.HasFinalCurseFastProjection ? 1 : 0),
            work.Sum(w => w.Visits), p.StructuredConditions.Sum(row => (double)Math.Max(1, (int)row.TargetCount)) +
                p.RequiredFinalCurseIds.Length + p.BannedFinalCurseIds.Length,
            p.Bones && (p.First == byte.MaxValue || p.Second == byte.MaxValue) ? 2 : 1);
    }

    private static IEnumerable<byte> LocalSources(NeowReplayPlan p)
    {
        if (!p.Bones) return [p.Selected];
        var pool = p.Authority.BonesEligibleRelicIds;
        // An unordered requirement can pin both identities just as firmly
        // as an explicit order. Never price a third, unreachable pickup.
        if (NeowBonesTargets.Find(p) is { IsPair: true } targets)
            return [pool[targets.First], pool[targets.Second]];
        if (p.First != byte.MaxValue && p.Second != byte.MaxValue) return [p.First, p.Second];
        return pool.Where(id => (p.BonesBan & Beta110FastRelicCatalog.Bit(id)) == 0);
    }

    // The reference R replay executes a non-Capsule pickup to reach the same
    // Rewards state even when that pickup has no authored output predicate.
    // Reuse numerical-operation weights only: no N identity/filter charge.
    internal static Work CapsuleCompanion(NeowReplayPlan p)
    {
        if (!p.Bones) return default;
        var sources = LocalSources(p);
        // One of the two actual pickups must be the observed Capsule. For an
        // unpinned companion use one heaviest eligible source, not the whole pool.
        var work = sources.Where(id => id is not (Beta110FastRelicCatalog.SmallCapsule or Beta110FastRelicCatalog.LargeCapsule))
            .Select(id => Source(id, p.Authority.EffectCatalog, true, true, false, false))
            .OrderByDescending(w => w.Draws + w.Visits / 16).FirstOrDefault();
        return new(work.Draws, work.Visits, 0, p.First == byte.MaxValue ? 2 : 1);
    }

    // Only repeated unused-selection/shuffle walks scale with pool size.
    // Arcane, NewLeaf and Leafy with an empty used set remain direct indexes.
    private static (double Draws, double Visits) Source(byte id, Beta110FastEffectCatalog c,
        bool rewards, bool niche, bool transform, bool potion) => id switch {
        Beta110FastRelicCatalog.SmallCapsule when rewards => (1, 0),
        Beta110FastRelicCatalog.LargeCapsule when rewards => (2, 0),
        Beta110FastRelicCatalog.ArcaneScroll when rewards => (1, 0),
        // Three normal cards each consume rarity, selection and upgrade rolls;
        // the two selections with nonempty used sets count/select their pools.
        Beta110FastRelicCatalog.MassiveScroll when rewards => (9, 4d * c.MultiplayerRewardPool.TotalCount),
        Beta110FastRelicCatalog.HeftyTablet when rewards => (3, 4d * c.CharacterRewardPool.Rare.Length),
        Beta110FastRelicCatalog.LeadPaperweight when rewards => (6, 2d * c.ColorlessRewardPool.TotalCount),
        Beta110FastRelicCatalog.LostCoffer when rewards => (11, 4d * c.CharacterRewardPool.TotalCount),
        Beta110FastRelicCatalog.Kaleidoscope when rewards => (18 + 2d * Math.Max(0, c.OtherCharacterPools.Length - 1),
            c.OtherCharacterPools.Sum(pool => 2d * pool.TotalCount) + 2d * c.OtherCharacterPools.Length),
        Beta110FastRelicCatalog.Kaleidoscope when niche => (2d * Math.Max(0, c.OtherCharacterPools.Length - 1), 0),
        Beta110FastRelicCatalog.ScrollBoxes when rewards => (8, 8d * c.CharacterRewardPool.Common.Length + 2d * c.CharacterRewardPool.Uncommon.Length),
        Beta110FastRelicCatalog.LeafyPoultice when transform => (2, 0),
        Beta110FastRelicCatalog.NewLeaf when niche => (1, 0),
        Beta110FastRelicCatalog.PhialHolster when potion => (4, 2d * c.PotionPool.TotalCount),
        _ => (0, 0)
    };

    internal static double PickupReach(NeowReplayPlan p, NeowFamilyGpuPlan gpu, bool compact)
    {
        int bones = p.Authority.BonesEligibleRelicIds.Length;
        int curses = p.Authority.EligibleCurseRelicIds.Length;
        bool pair = !gpu.IsMultiplayer && p.Bones && gpu.Meta.Length > 67 && gpu.Meta[67] == 1;
        double entry = !p.OfferConditioned && curses > 0 ? 1d / curses : 1;
        if (pair && bones > 1) entry *= 2d / (bones * (bones - 1d));
        else if (!gpu.IsMultiplayer && p.Bones && bones > 1)
        {
            // Both the ordinary replay and an early identity gate test the offer
            // before computing either pickup's output. Price the reached lanes.
            ulong required = p.BonesAll != 0 ? p.BonesAll : p.BonesAny;
            if (BitOperations.IsPow2(required))
            {
                int misses = p.Authority.BonesEligibleRelicIds.Count(id =>
                    (Beta110FastRelicCatalog.Bit(id) & required) == 0);
                entry *= 1 - (double)misses * (misses - 1) / (bones * (bones - 1));
            }
        }
        // The staged kernel compacts before local work. The fused kernel
        // executes that body for every warp with at least one surviving lane.
        bool compactedPickups = !compact && gpu.UsesStagedDense;
        return compactedPickups ? entry : 1 - Math.Pow(1 - Math.Clamp(entry, 0, 1), 32);
    }

    internal static FamilyPhysicalQuote? Gpu(NeowFamily family, Work work, FamilyPhysicalQuoteRequest g)
    {
        if (family.Coverage.Count != 1 || family.GpuPlan is not { } gpu) return null;
        if (!g.CompactInput && gpu.NumericalVariant == NeowGpuNumericalVariant.NativeFloat64 && family.UsesDenseFirstDraw)
        {
            var shape = family.WorkEstimateOptimizations(false);
            bool tiled = shape.FourSuffixTiles && !shape.CompatibleSeedHash;
            // The measured terminal draw reuses four adjacent suffix tiles.
            // Preserve the original estimate for other arithmetic and fused draws.
            return FamilyCoarsePricing.Gpu(family.FamilyId, "N.DenseDirectFirstDraw", tiled ? .030 : DenseDirectDrawNanoseconds,
                NeowFamilyGpuExecutor.Capacity, g,
                tiled ? "N.DenseDirectFirstDraw.FourSuffixTiles.20261212;AcceptanceAnchor=0.1;NoHostTransport" :
                    "N.DenseDirectFirstDraw.DispatchSlope.20261125;AcceptanceAnchors=0.1,0.3,0.5;InputAnchor=4194304..16777216;NoHostTransport",
                setupMilliseconds: 2400, publicTransportClass: "LargeResidentAppend32");
        }
        var p = family.Replay;
        int bones = p.Authority.BonesEligibleRelicIds.Length;
        int curses = p.Authority.EligibleCurseRelicIds.Length;
        bool local = work.Routes > 0;
        bool pair = !gpu.IsMultiplayer && p.Bones && gpu.Meta.Length > 67 && gpu.Meta[67] == 1;
        bool resolved = !gpu.IsMultiplayer && curses is > 0 and <= 32 && gpu.Meta.Length > 69 &&
            BitOperations.PopCount(gpu.Meta[68] | gpu.Meta[69]) >= curses;
        string kind;
        double ns;
        bool singleCheckpoint = !g.CompactInput && gpu.UsesSingleBonesCheckpoint;
        double compactPoolReplay = 1.6 + .02 * Math.Max(0, bones - 1);
        var options = family.WorkEstimateOptimizations(g.CompactInput);
        // Stage zero now uses the same four tiles for either first draw.
        // Only the accepted interval mass pays for the compact recheck.
        // Leafy padding can slightly increase the number of reached roots.
        double? firstDrawReach = options.FourSuffixTiles && !family.UsesCompatibilityGpu && gpu.UsesStagedDense
            ? FirstDrawReach(gpu, options) : null;
        if (firstDrawReach is not null)
        {
            kind = options.LeafyStrikeCheckpoint ? "DenseTransformFirstDraw" : "DenseOfferFirstDraw";
            ns = .020 + CompactRecheckNanoseconds * firstDrawReach.Value;
        }
        else if (singleCheckpoint)
        {
            // The dense first draw feeds a compact identity pass. Use the full
            // compact shuffle price as an upper estimate for tracking one slot.
            kind = "SingleBonesCheckpoint";
            ns = .04 + compactPoolReplay / curses;
            if (!gpu.UseTerminalPair)
                ns += 2d / (curses * bones) * compactPoolReplay; // recover the partner
        }
        else if (p.Bones && (g.CompactInput || !family.UsesDenseFirstDraw))
        {
            kind = pair ? "TrackedPair" : "BonesPoolReplay";
            ns = pair ? (g.CompactInput ? 1 : .14) + .003 * Math.Max(0, bones - 28)
                : (g.CompactInput ? 1.6 : .30) + .02 * Math.Max(0, bones - 1);
        }
        else
        {
            kind = resolved ? "FirstDraw" : "PositivePool";
            ns = resolved ? g.CompactInput ? .68 : .28 : g.CompactInput ? 1.6 : 1.1;
        }
        // These anchors already contain the identity prefix: never add it twice.
        if (!p.Bones && local)
        {
            int anchor = gpu.UsesLeafyPreGate ? 2 : gpu.DirectNestedMode switch {
                3 or 40 or 50 => 0, 6 or 7 => 3, 21 or 31 => 4, 11 => 5, 22 => 6, 42 => 7,
                10 => p.StructuredConditions.All(c => c.Kind == Beta110FastStructuredConditionKind.LostCofferPotion) ? 7 : 6,
                _ => -1
            };
            if (anchor >= 0)
            {
                var a = NeowPhysicalPricing.ReferenceWork(anchor);
                kind = a.Shape[2..];
                ns = g.CompactInput ? a.CompactNs : a.DenseNs;
                // Only size-dependent walks receive an increment. Direct-index
                // transforms must not become slower merely for a larger mod pool.
                double referenceVisits = p.StructuredConditions.Select(c => c.SourceRelicId).Distinct().Sum(id => id switch {
                    Beta110FastRelicCatalog.Kaleidoscope => 648d,
                    Beta110FastRelicCatalog.LostCoffer => 320d,
                    Beta110FastRelicCatalog.LeadPaperweight => 106d,
                    Beta110FastRelicCatalog.PhialHolster => 96d,
                    Beta110FastRelicCatalog.ScrollBoxes => 230d,
                    Beta110FastRelicCatalog.HeftyTablet => 100d,
                    _ => 0d
                });
                ns += .002 * Math.Max(0, work.PoolVisits - referenceVisits);
            }
            else ns += .10 * work.Routes * work.Draws + .002 * work.Routes * work.PoolVisits + .015 * work.Comparisons;
        }
        else if (local)
        {
            double localReach = PickupReach(p, gpu, g.CompactInput);
            ns += localReach * work.Routes * work.GpuNanoseconds;
        }
        if (options.LeafyLocalPrefix) ns = Math.Max(.12, ns - .04); // amortized shared prefix hash; estimated operation saving
        if (options.CurseFirst && !g.CompactInput && firstDrawReach is null) ns *= .9; // bounded first-gate saving, not a measured variant ratio
        double integerFactor = family.UsesCompatibilityGpu ? 1.5 : 1;
        ns *= integerFactor; // estimated arithmetic work, not FP64 measurement identity reuse
        // A party child runs the packed seat's predicate. The party wrapper
        // already composes every selected stage, including repeated seat work.
        return FamilyCoarsePricing.Gpu(family.FamilyId, "N." + kind, ns, NeowFamilyGpuExecutor.Capacity, g,
            $"N.WorkEstimate.20261028.v1;Anchors=N.WorkShape.20260910.v2;OwnCoverageOnly;Draws={work.Draws:R};PoolVisits={work.PoolVisits:R};Comparisons={work.Comparisons:R};Routes={work.Routes};" +
            $"NumericalVariant={gpu.NumericalVariant};OptimizationReference={options.Revision};IntegerArithmeticFactorEstimated={integerFactor};" +
            (firstDrawReach is double reach ? FormattableString.Invariant($"DenseFirstDrawReference=.020ns;CompactRecheckReference=.20ns;FirstDrawIntervalMassSum={reach:R};") : "") +
            (gpu.IsMultiplayer ? "OnePackedSeatPerGpuStage;" : "") +
            (firstDrawReach.HasValue ? "NoJointPrice;DenseDrawReference.20261212" : "NoJointPrice;NoNewMeasurement"),
            setupMilliseconds: gpu.UsesStagedDense ? 4200 : 2400, publicTransportClass: "LargeResidentAppend32");
    }

    internal static FamilyPhysicalQuote? PartyDirectGpu(string familyId, IReadOnlyList<NeowFamilyGpuPlan> seats,
        FamilyPhysicalQuoteRequest geometry)
    {
        if (seats.Count == 0 || seats.Any(seat => seat.PartyDirectDraw is null)) return null;
        var firstDraw = NeowPhysicalPricing.ReferenceWork(0);
        var pairGate = NeowPhysicalPricing.ReferenceWork(2);
        double reach = 1, ns = 0;
        void Add(double pass, double denseAnchor, double compactAnchor, double additionalNs)
        {
            // The first gate owns the root decode/hash. Subsequent gates pay
            // only arithmetic in lanes which can still reach that observation.
            ns += ns == 0 ? (geometry.CompactInput ? compactAnchor : denseAnchor) :
                (1 - Math.Pow(1 - reach, 32)) * additionalNs;
            reach *= pass;
        }
        foreach (var seat in seats.Where(seat => seat.PartyDirectDraw!.TargetCount == 2))
            Add(TransformPass(seat), pairGate.DenseNs, pairGate.CompactNs, DirectGpuDrawNanoseconds);
        foreach (var seat in seats)
            Add(BitOperations.PopCount(seat.Meta[68]) / (double)seat.Meta[39], firstDraw.DenseNs, firstDraw.CompactNs, DirectGpuDrawNanoseconds);
        foreach (var seat in seats.Where(seat => seat.PartyDirectDraw!.TargetCount == 1))
            Add(TransformPass(seat), firstDraw.DenseNs, firstDraw.CompactNs, 2 * DirectGpuDrawNanoseconds);

        return FamilyCoarsePricing.Gpu(familyId, "N.PartyDirectDraw", ns, NeowFamilyGpuExecutor.Capacity, geometry,
            $"PartyDirectDrawWork;Seats={seats.Count};RootHashOnce;FirstGateAnchors=FirstDrawOrTwoTransformPreGate;" +
            "FurtherSingleDraw=.10ns;FurtherTwoDraw=.20ns;Reach=OwnedGateMarginalsWith32LaneEnvelope;NoSharedArrivalCredit;NoNewMeasurement",
            setupMilliseconds: 2400, publicTransportClass: "LargeResidentAppend32");
    }

    private static double TransformPass(NeowFamilyGpuPlan seat)
    {
        const int targetOffset = Beta110FastRelicCatalog.LeafyPoultice * 5 + 1;
        uint first = seat.Conditions[targetOffset], second = seat.Conditions[targetOffset + 1];
        double strikeFirst = TargetMass(seat.Strike, seat.Meta[58], first);
        double defendFirst = TargetMass(seat.Defend, seat.Meta[59], first);
        if (seat.PartyDirectDraw!.TargetCount == 1) return 1 - (1 - strikeFirst) * (1 - defendFirst);
        if (first == second) return strikeFirst * defendFirst;
        return strikeFirst * TargetMass(seat.Defend, seat.Meta[59], second) +
            TargetMass(seat.Strike, seat.Meta[58], second) * defendFirst;
    }

    private static double TargetMass(uint[] pool, uint length, uint target) =>
        pool.Take((int)length).Count(value => value == target) / (double)length;

    internal static FamilyPhysicalQuote? Cpu(NeowFamily family, Work work, FamilyPhysicalQuoteRequest g, int workers,
        NeowCpuPreGate? gate = null, NeowIdentityCpuPlan? tracked = null, bool directLocal = false, CpuFirstDrawMask? fourWay = null,
        int capacity = 65536, NeowCpuKaleidoscopeDrawGate? drawGate = null, bool checksPairBeforeResults = false)
    {
        if (family.Coverage.Count != 1) return null;
        var p = family.Replay;
        double identity = 210 + (p.Bones ? 3d * Math.Max(0, p.Authority.BonesEligibleRelicIds.Length - 1) : 0);
        double local = work.Routes * (12 * work.Draws + .3 * work.PoolVisits + 2 * work.Comparisons);
        string kind = "Replay";
        double ns = identity + local;
        if (tracked is not null || checksPairBeforeResults)
        {
            int pool = p.Authority.BonesEligibleRelicIds.Length;
            kind = checksPairBeforeResults ? "TrackedPairWithResults" : tracked!.FixedPair ? "TrackedPair" : "TrackedSingle";
            ns = 42 + .5 * Math.Max(0, pool - 28);
            // The matcher only replays pickup routes after both required identities
            // reach the final two slots. Their order is immaterial to this gate.
            if (checksPairBeforeResults) ns += 2d / (pool * (pool - 1d)) * local;
        }
        else if (gate is not null)
        {
            kind = gate.IdentityOnly ? "FirstDraw" : "IdentityPreGate";
            ns = gate.IdentityOnly ? 33 : 33 + Math.Clamp(gate.GateSurvival, 0, 1) *
                ((gate.DirectIdentityComplete ? 0 : identity) + local);
        }
        else if (directLocal)
        {
            kind = "LocalFirst";
            double reach = 1;
            if (p.StructuredConditions is [var row] && row.TargetCount == 1)
            {
                var c = p.Authority.EffectCatalog;
                ushort[] pool = row.Kind == Beta110FastStructuredConditionKind.NewLeafTransform ? c.NewLeafTransformPool :
                    row.Kind == Beta110FastStructuredConditionKind.ArcaneScrollGeneratedCard ? c.CharacterRewardPool.Rare : [];
                if (pool.Length > 0) reach = (double)pool.Count(id => id == row.Target0) / pool.Length;
            }
            ns = 33 + local + reach * identity;
        }
        string gateEvidence = ";NoNewMeasurement";
        if (drawGate is not null)
        {
            var front = drawGate.EstimateWork();
            // Rounded P1 dense cost for the root, integer advances and interval
            // checks. The expensive character-pool replay only follows passing groups.
            ns = 15 + 1.5 * front.Draws + front.ReplayReach * ns;
            kind += ".KaleidoscopeGroupDraws";
            gateEvidence = FormattableString.Invariant($";GroupGateDraws={front.Draws:G9};ConditionalReplayReach={front.ReplayReach:G9};CostBasis=CpuGroupGateHistory40And49");
        }
        if (!g.CompactInput && fourWay is not null)
        {
            double reach = fourWay.Reach;
            // Dense root + four-way gate took 6.9-7.6 ns per input with
            // a trivial survivor, 7.3-8.4 ns for a pure curse selection.
            ns = 7.5 + reach * (gate is { IdentityOnly: true } ? 8 : ns);
            gateEvidence += $";FourWayNs=7.5;IdentityReplayOnly={gate?.IdentityOnly == true}";
            kind += ".FourWay";
        }
        if (g.CompactInput) ns += 17;
        return FamilyCoarsePricing.Cpu(family.FamilyId, "N." + kind, ns, workers, g,
            $"N.WorkEstimate.20261028.v1;CpuAnchors=33,42,210ns;Draws={work.Draws:R};PoolVisits={work.PoolVisits:R};Comparisons={work.Comparisons:R};Routes={work.Routes};" +
            "OwnFirstGateReachOnly;UnknownLocalReachUsesFullWork;NoJointPrice" + gateEvidence, capacity);
    }
}
