namespace RolltheSpire2.Search.FamilyExecution;

// The general Shop matcher continues or replays the ordinary parent stream.
// A separately checked shop position leaves only its survivors for ordinary work.
internal sealed record RelicCpuWorkEstimate(double ParentSteps, double ChildInitializations,
    double ActiveShuffleSteps, double PositionUpdates, double ShopEntries, double ShopDraws,
    double Probes, double FirstRawChecks, bool HasOrdinary, bool HasShop, bool AlwaysReject)
{
    internal double MaskDraws { get; init; }
    internal bool DirectShop { get; init; }
    internal bool SingleShopPosition { get; init; }

    internal static RelicCpuWorkEstimate Describe(RelicFamilyPlan plan, int ordinaryBuckets,
        int? shop, FamilyExpectedFilteringCostProjection? expected, double firstRawRejectProbability = 0,
        RelicShopPosition? shopPosition = null)
    {
        var pool = plan.Pool;
        uint mask = plan.RequiredPrefixMask();
        int shopDrawCount = plan.CompileOrderedShopDraws()?.Length ?? 0;
        bool directShop = shopDrawCount > 0;
        if (mask != 0 || directShop)
        {
            int bucket = plan.LastRequiredBucket, length = pool.BucketLengths[bucket];
            int limit = directShop ? Math.Min(length - 1, shopDrawCount) : length - plan.Predicates[0].RangeValue;
            double draws = RelicWorkEstimate.PrefixDraws(length, limit, System.Numerics.BitOperations.PopCount(mask), directShop, 1);
            return new(bucket + 1, 1, directShop ? 0 : draws, 0, 0, directShop ? draws : 0,
                directShop ? draws : 0, 0, !directShop, directShop, false)
                { MaskDraws = directShop ? 0 : draws, DirectShop = directShop };
        }
        if (shopPosition?.Prefix is { } prefix)
        {
            double visit = shopPosition.Survival;
            double draws = RelicWorkEstimate.PrefixDraws(prefix.Length, prefix.Length - prefix.Depth,
                System.Numerics.BitOperations.PopCount(prefix.Mask), false, 1, visit);
            return new(shopPosition.Bucket + 1 + visit * (prefix.Bucket + 1), 1 + visit, draws, 0,
                0, shopPosition.ExpectedDraws, shopPosition.ExpectedDraws, 0, true, true, false)
                { MaskDraws = draws, SingleShopPosition = true };
        }
        bool restarts = shop is { } index && ordinaryBuckets > index;
        // The existing reach projection uses source bucket order. When the
        // CPU visits Shop last despite its earlier position, use the full envelope.
        double[] reach = expected is { IsResolved: true } && !restarts
            ? expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.BucketProgression)
                .Select(s => s.ReachProbability).ToArray() : [];
        double Reach(int bucket) => shopPosition?.Survival ?? (bucket < reach.Length ? reach[bucket] : 1);
        double parent = 0, forks = 0, active = 0, updates = 0, probes = 0;
        double shopEntries = 0, shopDraws = 0, firstRawChecks = 0;
        double Skip(int bucket) => pool.UsesChildShuffle ? 1 : Math.Max(0, pool.BucketLengths[bucket] - 1);
        for (int bucket = 0; bucket < ordinaryBuckets; bucket++)
        {
            double visit = Reach(bucket);
            int lane = pool.BucketKinds[bucket] - 1;
            int tracked = pool.BucketScopes[bucket] == 1 && lane is >= 0 and < 3 ? plan.TrackedCountsByLane[lane] : 0;
            if (tracked == 0)
            {
                parent += visit * Skip(bucket);
                continue;
            }
            double steps = visit * Math.Max(0, pool.BucketLengths[bucket] - 1);
            if (pool.UsesChildShuffle) { parent += visit; forks += visit; }
            active += steps;
            updates += steps * tracked;
            probes += visit * plan.Predicates.Where(p => p.Lane == lane).Sum(p => p.AnyCount + p.AllCount + p.BanCount);
        }
        if (shopPosition is not null)
        {
            parent += shopPosition.Bucket + 1;
            forks++;
            shopDraws = shopPosition.ExpectedDraws;
            probes += shopDraws;
        }
        else if (shop is { } shopBucket)
        {
            double visit = Reach(shopBucket);
            for (int bucket = restarts ? 0 : ordinaryBuckets; bucket < shopBucket; bucket++)
                parent += visit * Skip(bucket);
            if (pool.UsesChildShuffle) { parent += visit; forks += visit; }
            int length = pool.BucketLengths[shopBucket];
            int eligible = 0;
            foreach (var flag in pool.EntryFlags.AsSpan(pool.BucketOffsets[shopBucket], length))
                if ((flag & 1) != 0) eligible++;
            shopEntries = length * visit * (1 - firstRawRejectProbability);
            if (firstRawRejectProbability > 0)
            {
                firstRawChecks = visit;
                // The original loop would spend one comparison and (unless the
                // bag is a singleton) one partial shuffle on each gated rejection.
                double rejected = visit * firstRawRejectProbability;
                if (length > 1) shopDraws -= rejected;
                probes -= rejected;
            }
            int depth = Math.Max(plan.PositiveDepthByLane[3], plan.ExclusionDepthByLane[3]);
            var used = new HashSet<ushort>();
            double previousDraws = 0;
            for (int slot = 1; slot <= depth && visit > 0; slot++)
            {
                double draws = RelicFamilyAnalyticalCost.ExpectedShopDraws(length, eligible, slot);
                shopDraws += visit * (draws - previousDraws);
                previousDraws = draws;
                // Other predicates may also reject at this slot. Their later
                // work is an upper envelope. Ordered positions have an exact
                // reach under the uniform permutation of unique sellable IDs.
                ushort required = ushort.MaxValue;
                bool conflict = false;
                foreach (var row in plan.ShopPredicates)
                {
                    if (slot > row.Count) continue;
                    if (row.OrderMode != 0)
                    {
                        if (slot == row.Count)
                            probes += visit * 2 * slot * row.TargetIds.Count(id => id != ushort.MaxValue);
                        continue;
                    }
                    ushort id = row.TargetIds[slot - 1];
                    if (id == ushort.MaxValue) continue;
                    probes += visit;
                    if (required != ushort.MaxValue && required != id) conflict = true;
                    required = id;
                }
                foreach (var row in plan.Predicates)
                    if (row.Lane == 3 && row.RangeValue == slot)
                        probes += visit * (row.RangeMode == 0 ? slot : 1) * (row.AnyCount + row.AllCount + row.BanCount);
                if (required != ushort.MaxValue)
                {
                    int remaining = eligible - used.Count;
                    visit = !conflict && used.Add(required) && remaining > 0 ? visit / remaining : 0;
                }
            }
        }
        return new(parent, forks, active, updates, shopEntries, shopDraws, probes, firstRawChecks, ordinaryBuckets != 0,
            shop.HasValue, plan.AlwaysReject) { SingleShopPosition = shopPosition is not null };
    }

    internal FamilyPhysicalQuote? Quote(FamilyPhysicalQuoteRequest geometry, int workers)
    {
        // Independent historical P1 complete-invocation anchor (CanonicalCostReference,
        // tr08-r-shop, 227.53 ns): 205 skipped old stream steps, 26 initialized slots
        // and ~1.04 partial draws/probes. The old R step/draw/probe coefficients
        // leave ~13 ns for the numerical root and fixed matcher/ABI1 work at .25 ns/slot.
        // Compact ordinals need an independent 12-digit decode and hash per input.
        double entry = 13 + (geometry.CompactInput ? Beta110SeedCodec.SeedLength : 0);
        double ns = AlwaysReject ? entry : entry + .93 * (ParentSteps + ActiveShuffleSteps)
            + 2.93 * FirstRawChecks + 4 * ChildInitializations + 1.31 * PositionUpdates + .25 * ShopEntries + (DirectShop || SingleShopPosition ? .93 : 15) * ShopDraws + 4 * MaskDraws + 2 * Probes;
        string shape = SingleShopPosition ? "R.SingleShopPosition" : DirectShop ? "R.OrderedShopDraws" : MaskDraws > 0 ? "R.RequiredPrefixMask" : !HasShop ? "R.Tracked" : HasOrdinary ? "R.TrackedShop" : "R.ShopPrefix";
        string shopBasis = SingleShopPosition ? "SingleShopPosition" : "OrderedShopPrefixReach";
        string basis = FormattableString.Invariant($"R.FamilyCostClosure.20260913;CpuMatcherWork;EntryAnchor=tr08-r-shop.P1;CompactFullDecode={geometry.CompactInput};ParentSteps={ParentSteps:G9};ChildInitializations={ChildInitializations:G9};ActiveShuffleSteps={ActiveShuffleSteps:G9};TrackedUpdates={PositionUpdates:G9};ShopEntries={ShopEntries:G9};ShopDraws={ShopDraws:G9};Probes={Probes:G9};FirstRawChecks={FirstRawChecks:G9};MaskDraws={MaskDraws:G9};DirectShop={DirectShop};{shopBasis};AlwaysReject={AlwaysReject}");
        return FamilyCoarsePricing.Cpu(RelicFamily.Id, shape, ns, workers, geometry, basis);
    }
}
