using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static class MerchantRelicProbability
{
    private static readonly ModelKey Circlet = new("RELIC", "CIRCLET");

    internal static JointSelectivityResult Compose(SearchSelectivityInput input, JointSelectivityResult baseline)
    {
        if (baseline.ExactlyImpossible) return baseline;
        var component = Estimate(input);
        if (component.Probability == 0) return JointSelectivityResult.Exact(0, JointSelectivityCombinationMethod.ExactImpossible,
            component.AuthoritySource, component.BranchReason, "No assignment satisfies the ordinary shelf windows.", components: [component]);
        var query = input.CompiledSearch.NormalizedQuery;
        if (query.RelicSequenceConstraints.Any(c => !c.IsEmpty && c.Lane != RelicSequenceKind.Shop) ||
            !query.LegacyNeow.CapsuleContainedRelics.IsEmpty || query.LegacyNeow.RequireWarPaint || query.LegacyNeow.RequireWhetstone ||
            query.StructuredOpeningEffects.Any(NeowReplayPlan.IsCapsule))
            return JointSelectivityResult.Partial("Probability.MerchantRelic.SharedBag", "The requested sequence and shop draw from the same personal bag.",
                "Shelf probability is conditional on a pristine bag.", [..baseline.KnownComponents, component],
                [..baseline.UnknownComponents, "MerchantRelic.SharedBag"], assumptions: baseline.Assumptions);
        return FirstActUnknownEventProbability.Combine(baseline, component, MerchantRelicCondition.Domain);
    }

    internal static JointSelectivityComponent Estimate(SearchSelectivityInput input)
    {
        var authority = input.Authority;
        var rows = input.CompiledSearch.NormalizedQuery.MerchantRelicConditions;
        JointSelectivityComponent Result(double? probability, string reason) => new(MerchantRelicCondition.Domain,
            "Ordinary shop relics", "Initial personal bags and normal shops", probability, "Probability.MerchantRelic." + reason,
            JointSelectivityCombinationMethod.WithoutReplacementJoint, SearchSelectivityDependencyClass.AssumedIndependent,
            probability.HasValue, probability > 0, reason, ["NormalShopWindows;TwoOrdinarySlots;NoRefill;UniformEligibleBagOrder"]);
        if (authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 ||
            authority.PlayersCount != 1 || authority.PredictionGameMode != WorldGameMode.Singleplayer)
            return Result(null, "UnsupportedContext");
        int shops = rows.Max(r => r.LastMerchant);
        if (shops > 1 && authority.EffectAuthority?.MerchantInitialInventoryShapeExact != true &&
            !Beta111NormalMerchantShopsContinuation.HasUnconditionalPotionStock(authority.EffectAuthority?.MerchantPotionStock))
            return Result(null, "ShopContinuationUnknown");
        // Only membership, eligibility and stock counts are read. No shuffled
        // position of this layout enters the probability.
        var bag = RelicSequencePredictor.PredictFromRootHash(Beta111Profile.Instance, 0, "shop-pool", authority.WorldAuthority);
        if (bag.Status != SeedDomainEvaluationStatus.Evaluated || bag.RngSemantics != RngSemanticProfileId.Modern113)
            return Result(null, "PoolUnavailable");
        var stock = bag.ShopStockCount;
        if (shops > 1 && (stock is null || stock.Value.Certain < shops - 1 && stock.Value.Certain != stock.Value.Possible))
            return Result(null, "ExclusiveFallbackUnknown");
        var pools = new List<ModelKey>[3];
        for (int lane = 0; lane < pools.Length; lane++)
        {
            var items = bag.GetPlayerLane((RelicSequenceKind)lane);
            if (items == null || items.IssueCode.Length > 0 || items.FullEntries.Count != items.TotalCount)
                return Result(null, "PoolUnavailable");
            pools[lane] = [];
            foreach (var item in items.FullEntries)
            {
                if (item.RelicKey == BaseGameModelKeys.Relics.MassiveScroll) continue;
                var allowed = item.ShopEligible;
                if (item.RelicKey == StandardOpeningRelicEligibility.LastingCandy) allowed &= bag.EarlyLastingCandyEligible;
                if (!allowed.HasValue) return Result(null, "ShopEligibilityUnknown");
                if (allowed.Value) pools[lane].Add(item.RelicKey);
            }
        }
        if (pools.SelectMany(p => p).Distinct().Count() != pools.Sum(p => p.Count) || pools.Any(p => p.Contains(Circlet)))
            return Result(null, "RepeatedBagIdentity");
        return Result(Solve(pools, stock?.Certain ?? 0, rows), "InitialShopWindows");
    }

    internal static double Solve(IReadOnlyList<ModelKey>[] pools, int exclusiveStock, IReadOnlyList<MerchantRelicCondition> rows)
    {
        int shops = rows.Max(r => r.LastMerchant);
        int Window(MerchantRelicCondition row) =>
            ((1 << (2 * (row.LastMerchant - row.FirstMerchant + 1))) - 1) << (2 * (row.FirstMerchant - 1));
        var targets = new List<int>[] { [], [], [] };
        int[] circlets = rows.Where(r => r.TargetRelicKey == Circlet).Select(Window).ToArray();
        foreach (var group in rows.Where(r => r.TargetRelicKey != Circlet).GroupBy(r => r.TargetRelicKey))
        {
            int lane = Array.FindIndex(pools, p => p.Contains(group.Key));
            int window = group.Select(Window).Aggregate((a, b) => a & b);
            if (lane < 0 || window == 0) return 0;
            targets[lane].Add(window);
        }
        if (targets.Sum(t => t.Count) > 2 * shops) return 0;

        // Conditional on the slots which drew this rarity, each specified
        // unique identity occupies one distinct position in the uniform bag.
        var cache = new Dictionary<int, double>[] { [], [], [] };
        double Assign(int lane, int visible)
        {
            if (cache[lane].TryGetValue(visible, out double value)) return value;
            var ways = new Dictionary<int, double> { [0] = 1 };
            for (int t = 0; t < targets[lane].Count; t++)
            {
                var next = new Dictionary<int, double>();
                foreach (var (used, mass) in ways)
                    for (int free = visible & targets[lane][t] & ~used; free != 0; free &= free - 1)
                    {
                        int chosen = used | (free & -free);
                        next[chosen] = next.GetValueOrDefault(chosen) + mass / (pools[lane].Count - t);
                    }
                ways = next;
            }
            return cache[lane][visible] = ways.Values.Sum();
        }
        int[] available = pools.Select(p => p.Count).ToArray();
        int[] visible = new int[3];
        int Pull(int rolled)
        {
            while (rolled < 3 && available[rolled] == 0) rolled++;
            if (rolled < 3) available[rolled]--;
            return rolled;
        }
        double Visit(int slot, int circletSlots)
        {
            if (slot == 2 * shops)
                return circlets.All(window => (window & circletSlots) != 0) ? Assign(0, visible[0]) * Assign(1, visible[1]) * Assign(2, visible[2]) : 0;
            double total = 0;
            for (int roll = 0; roll < 3; roll++)
            {
                int lane = Pull(roll);
                if (lane < 3) visible[lane] |= 1 << slot;
                // The third shelf consumes an ordinary relic if the exclusive
                // bag is exhausted, but cannot satisfy an ordinary-slot row.
                int right = slot % 2 == 1 && slot / 2 >= exclusiveStock ? Pull(0) : 3;
                double mass = roll switch { 0 => .5, 1 => .33, _ => .17 };
                total += mass * Visit(slot + 1, lane == 3 ? circletSlots | 1 << slot : circletSlots);
                if (right < 3) available[right]++;
                if (lane < 3) { available[lane]++; visible[lane] &= ~(1 << slot); }
            }
            return total;
        }
        return Math.Clamp(Visit(0, 0), 0, 1);
    }
}
