using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// R-local operation summaries. Runtime pools supply loop lengths; target names
// and measured-key equality are not an estimate admission rule. The coefficients
// are retained 20260913 shuffle/tracked/Shop references, not new body timings.
internal static class RelicWorkEstimate
{
    private const double CompactTrackedBase = 1.55;
    private const double CompactShuffleDraw = .00085;
    private const double CompactTrackedUpdate = .01175;
    private const double ShopDraw = .05;

    internal static FamilyPhysicalQuote? ModernCapsule(RelicFamilyPlan sequence, ModernCapsuleGpuPlan gpu,
        FamilyPhysicalQuoteRequest geometry)
    {
        if (gpu.NumericalVariant == GpuNumericalVariant.IntegerRne && (geometry.PrivateInput || geometry.PrivateOutput))
            return null;
        uint[] m = gpu.Metadata;
        double entry = geometry.CompactInput ? CompactTrackedBase : .98;
        double reach = 1;
        if (gpu.UsesShopFirstDraw)
        {
            // The first-Shop kernel draws one eligible position before opening the capsule.
            var pool = sequence.Pool;
            int bucket = sequence.LastRequiredBucket;
            int length = pool.BucketLengths[bucket];
            ushort target = sequence.ShopPredicates[0].TargetIds[0];
            int mass = pool.DenseRelicIds.AsSpan(pool.BucketOffsets[bucket], length).Count(target);
            reach = 1 - Math.Pow(1 - (double)mass / length, 32);
            entry += CompactShuffleDraw * (bucket + 1) + (length > 1 ? ShopDraw : 0);
        }
        else if (!gpu.CapsuleOnly)
        {
            if (Ordinary(sequence, geometry, null, false) is not { } ordinary) return null;
            entry = ordinary.NanosecondsPerInput;
        }
        double offer = gpu.NeedsPositiveOffer ? 1.10 : NeowWorkEstimate.DirectGpuDrawNanoseconds;
        double pair = gpu.HasBones ? .02 * Math.Max(0d, m[25] - 1d) : 0;
        double tail = CapsuleTail(gpu);
        double ns = entry + reach * (offer + pair + tail);
        string shape = gpu.UsesShopFirstDraw && gpu.UsesTrackedRanks ? "R.ModernShopFirstTrackedCapsule" :
            gpu.UsesTrackedRanks ? "R.ModernCapsuleTracked" : "R.ModernCapsuleFullLanes";
        return FamilyCoarsePricing.Gpu(RelicFamily.Id, shape, ns, RelicFamilyGpuExecutor.Capacity, geometry,
            FormattableString.Invariant($"CapsuleOnly={gpu.CapsuleOnly};ShopActive32={reach:G9};CapsuleTailOnce={tail:G9};MaximumRouteDraws={m[7]};EligibleLanesUpperEnvelope;SharedRootDecodeWithinR;ExistingRShuffleAndTrackedAnchors;NumericalVariant={gpu.NumericalVariant};NoHostTransport"));
    }

    internal static double CapsuleTail(ModernCapsuleGpuPlan gpu)
    {
        uint[] m = gpu.Metadata;
        int orders = gpu.HasBones && m[3] == byte.MaxValue ? 2 : 1;
        double heads = 0;
        for (int lane = 0; lane < 3; lane++)
        {
            int bucket = 37 + lane * 3;
            uint tracked = m[48 + lane * 3];
            if (m[bucket + 2] == 0 || !gpu.UsesShopFirstDraw && gpu.IsDirectSingleTarget && tracked == 0) continue;
            double draws = Math.Max(0d, m[bucket + 1] - 1d);
            // Once a route reaches a lane, the other pickup order shares its heads.
            heads += draws * (gpu.UsesTrackedRanks ? CompactShuffleDraw + CompactTrackedUpdate * (1 + tracked) : .008);
        }
        return CompactShuffleDraw * (m[6] + 1) + heads + orders * ShopDraw * m[7];
    }

    // Probability that at least one of the issued lanes still needs each draw.
    // In the ordinary bag no required entry may freeze outside FirstN. An
    // ordered Shop survivor must instead have drawn exactly the next identity.
    internal static double PrefixDraws(int length, int limit, int required, bool orderedShop, int lanes, double reach = 1)
    {
        double draws = 0;
        for (int i = 0; i < limit; i++)
        {
            draws += lanes == 1 ? reach : 1 - Math.Pow(1 - reach, lanes);
            int remaining = length - i;
            reach *= orderedShop ? 1d / remaining : Math.Max(0d, remaining - required) / remaining;
        }
        return draws;
    }

    internal static FamilyPhysicalQuote? Ordinary(RelicFamilyPlan plan,
        FamilyPhysicalQuoteRequest geometry, FamilyExpectedFilteringCostProjection? expected,
        bool cpu, int workers = 1, bool referenceMatcher = false,
        RelicShopPosition? shopPosition = null)
    {
        double shuffle = 0, tracked = 0, activeOrdinarySteps = 0;
        int last = Math.Min(plan.LastRequiredBucket, plan.Pool.BucketCount - 1);
        for (int bucket = 0; bucket <= last; bucket++)
        {
            double steps = Math.Max(0, plan.Pool.BucketLengths[bucket] - 1);
            shuffle += steps;
            int lane = plan.Pool.BucketKinds[bucket] - 1;
            if (plan.Pool.BucketScopes[bucket] == 1 && lane >= 0 && lane < 3)
            {
                tracked += steps * plan.TrackedCountsByLane[lane];
                if (plan.TrackedCountsByLane[lane] != 0) activeOrdinarySteps += steps;
            }
        }
        double probes = plan.Predicates.Sum(p => (double)p.AnyCount + p.AllCount + p.BanCount);
        double shopDepth = plan.ShopPredicates.Select(p => (double)p.Count)
            .Concat(plan.Predicates.Where(p => p.Lane == 3).Select(p => (double)p.RangeValue)).DefaultIfEmpty(0).Max();
        double shopLength = Enumerable.Range(0, plan.Pool.BucketCount)
            .Where(i => plan.Pool.BucketScopes[i] == 1 && plan.Pool.BucketKinds[i] == 4)
            .Select(i => (double)plan.Pool.BucketLengths[i]).DefaultIfEmpty(0).Max();
        double eligible = Enumerable.Range(0, plan.Pool.BucketCount)
            .Where(i => plan.Pool.BucketScopes[i] == 1 && plan.Pool.BucketKinds[i] == 4)
            .Sum(i => Enumerable.Range(plan.Pool.BucketOffsets[i], plan.Pool.BucketLengths[i])
                .Count(at => (plan.Pool.EntryFlags[at] & 1) != 0));
        // Rejected/ineligible entries still consume their existing partial draw.
        double shopDraws = Math.Min(shopLength, shopDepth * shopLength / Math.Max(1, eligible));
        probes += plan.ShopPredicates.Sum(p => p.OrderMode == 0 ? (double)p.Count :
            (double)p.Count * p.TargetIds.Count(id => id != ushort.MaxValue));
        if (cpu && expected is { IsResolved: true } && shopDepth == 0)
        {
            shuffle = Math.Min(shuffle, expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.HistoricalNextInt).Sum(s => s.ExpectedContribution));
            tracked = Math.Min(tracked, expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.TrackedPositionUpdateAttempt).Sum(s => s.ExpectedContribution));
        }
        double ns = cpu ? 243 + .93 * shuffle + 1.31 * tracked + 15 * shopDraws + 2 * probes :
            (geometry.CompactInput ? CompactTrackedBase + CompactShuffleDraw * shuffle + CompactTrackedUpdate * tracked :
                .98 + .00254 * shuffle + .0101 * tracked) + ShopDraw * shopDraws + .02 * probes;
        if (plan.AlwaysReject) ns = cpu ? 22 : .12;
        if (referenceMatcher) ns *= 2;
        string workClass = shopDepth == 0 ? "R.Tracked" : plan.Predicates.Any(p => p.Lane < 3) ? "R.TrackedShop" : "R.ShopPrefix";
        string basis = FormattableString.Invariant($"R.FamilyCostClosure.20260913;Shuffle={shuffle:G9};TrackedUpdates={tracked:G9};ShopDraws={shopDraws:G9};Probes={probes:G9};RuntimeBucketLengths;OneSharedTraversal;FullPathGpuEnvelope;ReferenceMatcher={referenceMatcher};AlwaysReject={plan.AlwaysReject}");
        if (cpu) return FamilyCoarsePricing.Cpu("R.Relic", workClass, ns, workers, geometry, basis);
        uint mask = plan.RequiredPrefixMask();
        if (mask != 0)
        {
            int length = plan.Pool.BucketLengths[last];
            double issued = PrefixDraws(length, length - plan.Predicates[0].RangeValue,
                System.Numerics.BitOperations.PopCount(mask), false, 32);
            // One child fork, then a scalar selected-index or mask test per
            // live draw. Keep the existing independent compact-root decode.
            ns = (geometry.CompactInput ? CompactTrackedBase : .09) + .006 * (last + 1) + .018 * issued;
            workClass = "R.RequiredPrefixMask";
            basis = FormattableString.Invariant($"ParentDraws={last + 1};ChildForks=1;IssuedPrefixDraws32={issued:G9};NoPerEntryPermutation;Reference=ModernPrefix4060");
        }
        else if (shopPosition is not null)
        {
            double waveReach = 1 - Math.Pow(1 - shopPosition.Survival, 32);
            int parentDraws = shopPosition.Bucket + 1;
            double ordinaryNs = tracked > 0 ? waveReach * (.006 * (last + 1) + .00254 * activeOrdinarySteps + .0101 * tracked) : 0;
            if (shopPosition.Prefix is { } prefix)
            {
                parentDraws = Math.Max(shopPosition.Bucket, prefix.Bucket) + 1;
                double issued = PrefixDraws(prefix.Length, prefix.Length - prefix.Depth,
                    System.Numerics.BitOperations.PopCount(prefix.Mask), false, 32, shopPosition.Survival);
                ordinaryNs = .018 * issued;
            }
            double shopSteps = shopPosition.OrderedDraws is null ? shopPosition.Depth :
                PrefixDraws(shopPosition.Length, Math.Min(shopPosition.Length - 1, shopPosition.Depth), 0, true, 32);
            ns = (geometry.CompactInput ? CompactTrackedBase : .09) + .006 * parentDraws + .018 * shopSteps + ordinaryNs;
            workClass = shopPosition.OrderedDraws is null ? "R.SingleShopPosition" : "R.OrderedShopDraws";
            if (shopPosition.Prefix is not null) workClass += ".WithRequiredPrefix";
            basis = FormattableString.Invariant($"ParentDraws={parentDraws};ShopPositionDraws={shopSteps:G9};OrdinaryWaveReach={waveReach:G9};Reference=ModernPrefix4060");
        }
        var quote = FamilyCoarsePricing.Gpu("R.Relic", workClass, ns, RelicFamilyGpuExecutor.Capacity, geometry, basis, 390);
        // Retain the existing compact underfill envelope separately from the
        // per-input loop estimate. Submission/materialization remain downstream.
        return quote is not null && geometry.CompactInput && geometry.MeanInputPopulation is > 0 and < 262144
            ? quote with { FixedWindowMilliseconds = .25, Evidence = quote.Evidence + ";CompactMatrix.20260919;UnderfillEnvelopeMs=0.25;NotNewMeasurement" }
            : quote;
    }

    internal static FamilyPhysicalQuote? Capsule(ExactSearchEvaluationProjection evaluation, NeowReplayPlan route,
        RelicFamilyPool pool, RelicFullGpuPlan? gpuPlan, FamilyPhysicalQuoteRequest geometry,
        bool cpu, int workers = 1, bool compiledMatcher = true)
    {
        var conditions = route.Filter.StructuredNeowEffects.Where(NeowReplayPlan.IsCapsule).ToArray();
        int targets = Math.Max(1, conditions.SelectMany(c => c.OutputKeys).Distinct().Count());
        double shuffle = pool.BucketLengths.Sum(n => (double)Math.Max(0, n - 1));
        double tracked = Enumerable.Range(0, pool.BucketCount).Where(i => pool.BucketScopes[i] == 1 && pool.BucketKinds[i] is >= 1 and <= 3)
            .Sum(i => (double)Math.Max(0, pool.BucketLengths[i] - 1)) * targets / 3;
        bool sequence = evaluation.RelicSequenceConditions.Any(c => !c.IsEmpty) ||
            evaluation.RelicShopSequenceConditions.Any(c => !c.IsEmpty);
        int sourceCount = route.Bones ? 2 : 1;
        bool large = route.Selected == Beta110FastRelicCatalog.LargeCapsule ||
            conditions.Any(c => c.SourceRelicKey.Entry == "LARGE_CAPSULE");
        bool fullBag = gpuPlan?.GenericReplay == true || !compiledMatcher;
        var companion = cpu && !compiledMatcher ? NeowWorkEstimate.CapsuleCompanion(route) : default;
        double ns;
        if (cpu)
        {
            // Old direct SmallC / LargeUR anchors were conditional input samples.
            // Reuse their scale as a declared estimate, never their admission or
            // measured status for an unconditional, changed or different target.
            double entry = route.Bones ? 268 : large ? 130 : 268;
            ns = entry * Math.Max(.25, shuffle / 201) + Math.Max(0, targets - (large ? 2 : 1)) * 8;
            if (sequence) ns += 80 + .93 * shuffle;
            if (fullBag) ns += 120 + pool.BucketLengths.Sum(n => (double)n);
            ns += companion.Routes * (12 * companion.Draws + .3 * companion.PoolVisits);
        }
        else
        {
            ns = (route.Bones || !large ? 1.6 : .28) +
                (geometry.CompactInput ? 1.55 + .00085 * shuffle + .01175 * tracked : .98 + .00254 * shuffle + .0101 * tracked);
            if (sequence) ns += .00254 * shuffle + .02 * evaluation.RelicSequenceConditions.Count;
            if (fullBag) ns += .008 * pool.BucketLengths.Sum(n => (double)n);
        }
        string basis = FormattableString.Invariant($"R.CapsuleFoundation.20260913;CpuDirectSmallC268-LargeUR130.20261013;SourceCount={sourceCount};Bones={route.Bones};Large={large};Targets={targets};Shuffle={shuffle:G9};TrackedUpdates={tracked:G9};FullBag={fullBag};WithSequence={sequence};CompanionReplayDraws={companion.Draws:G9};CompanionPoolVisits={companion.PoolVisits:G9};CompanionRoutes={companion.Routes};ReferenceCompanionOnly;NoAdditionalNFilterCharge;NumericalVariant={gpuPlan?.NumericalVariant};SameOperationCoefficientsNotVariantMeasurement;NoSourceSurvivalSelector;NotConditionalAnchorMeasurement");
        return cpu ? FamilyCoarsePricing.Cpu("R.Relic", fullBag ? "R.CapsuleReference" : "R.CapsuleTracked", ns, workers, geometry, basis) :
            FamilyCoarsePricing.Gpu("R.Relic", fullBag ? "R.CapsuleFullBag" : "R.CapsuleTracked", ns,
                RelicFamilyGpuExecutor.Capacity, geometry, basis, 750);
    }
}
