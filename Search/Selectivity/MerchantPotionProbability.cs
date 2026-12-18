using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static class MerchantPotionProbability
{
    internal static JointSelectivityResult Compose(SearchSelectivityInput input, JointSelectivityResult baseline)
    {
        if (baseline.ExactlyImpossible) return baseline;
        var compiled = input.CompiledSearch;
        if (SearchFeasibilityAnalyzer.Analyze(compiled) is { IsImpossible: true } proof)
            return JointSelectivityResult.Exact(0, JointSelectivityCombinationMethod.ExactImpossible,
                "Probability.MerchantPotion.Impossible", proof.Proof!.Diagnostic, "P=0");

        var rows = compiled.NormalizedQuery.MerchantPotionConditions!;
        var authority = input.Authority;
        var stock = NormalMerchantPotionProjector.Stock(authority);
        bool firstOnly = rows.All(r => r.LastMerchant == 1) &&
            authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        bool shape = firstOnly || NormalMerchantPotionProjector.KnowsCardConsumption(authority) &&
            CustomWorldRules.HasMerchantCardStock(compiled.Context.AppliedCustomRun, authority);
        // The editor can author at most 15 distinct targets. Imported overlapping
        // windows beyond that still go to Exact, without an exponential estimate.
        double? probability = shape && rows.Count <= 15 && stock is not null &&
            Beta111NormalMerchantShopsContinuation.HasUnconditionalPotionStock(stock) &&
            stock.DistinctBy(p => p.PotionKey).Count() == stock.Count ? Solve(stock, rows) : null;
        var component = new JointSelectivityComponent(MerchantPotionCondition.Domain, "Shop potions", "Initial normal shops",
            probability, "Probability.MerchantPotion.Windows", JointSelectivityCombinationMethod.WithoutReplacementJoint,
            SearchSelectivityDependencyClass.AssumedIndependent, probability.HasValue, probability > 0,
            "Three rarity draws with distinct items from each rarity, resetting stock each visit.",
            ["FreshStockEachShop;NoRestocks;DistinctShopsWordsAssumedIndependent"]);
        return FirstActUnknownEventProbability.Combine(baseline, component, MerchantPotionCondition.Domain);
    }

    // Keep just the unmet rows and the number of each rarity already drawn
    // this visit. An unmet active target must still be on the shelf's draw list.
    private readonly record struct State(int Missing, int Common, int Uncommon);

    internal static double? Solve(IReadOnlyList<NeowEffectPotionSnapshot> stock, IReadOnlyList<MerchantPotionCondition> rows)
    {
        var counts = new[] { EffectPotionRarity.Common, EffectPotionRarity.Uncommon, EffectPotionRarity.Rare }
            .Select(r => stock.Count(p => p.Rarity == r)).ToArray();
        var targets = rows.Select((row, i) => (row, i)).GroupBy(t => t.row.TargetPotionKey)
            .Select(group => (Lane: (int)stock.First(p => p.PotionKey == group.Key).Rarity, Rows: group.ToArray())).ToArray();
        if (targets.Any(target => (uint)target.Lane >= (uint)counts.Length)) return null;
        if (rows.Count == 1)
        {
            // Each of the three positions has the same marginal chance. A
            // particular bottle can appear only once, and each visit resets stock.
            int lane = targets[0].Lane;
            double oneShop = 3 * PotionRarityRules.Probability((EffectPotionRarity)lane) / counts[lane];
            int visits = rows[0].LastMerchant - rows[0].FirstMerchant + 1;
            return visits == 1 ? oneShop : 1 - Math.Pow(1 - oneShop, visits);
        }
        Dictionary<State, double> current = new() { [new((1 << rows.Count) - 1, 0, 0)] = 1 };
        int shops = rows.Max(r => r.LastMerchant);
        for (int visit = 1; visit <= shops; visit++)
        {
            int due = 0;
            List<int>[] active = [[], [], []];
            foreach (var target in targets)
            {
                int mask = 0;
                foreach (var (row, i) in target.Rows)
                {
                    if (row.FirstMerchant <= visit && visit <= row.LastMerchant) mask |= 1 << i;
                    if (row.LastMerchant == visit) due |= 1 << i;
                }
                if (mask != 0) active[target.Lane].Add(mask);
            }
            for (int draw = 0; draw < 3; draw++)
            {
                var next = new Dictionary<State, double>();
                foreach (var (state, mass) in current)
                for (int lane = 0; lane < 3; lane++)
                {
                    int remaining = counts[lane] - (lane switch { 0 => state.Common, 1 => state.Uncommon, _ => draw - state.Common - state.Uncommon });
                    double unit = mass * PotionRarityRules.Probability((EffectPotionRarity)lane) / remaining;
                    int other = remaining;
                    foreach (int mask in active[lane])
                    {
                        if ((state.Missing & mask) == 0) continue;
                        Add(state.Missing & ~mask, unit);
                        other--;
                    }
                    if (other > 0) Add(state.Missing, other * unit);
                    void Add(int missing, double weight)
                    {
                        if (draw == 2 && (missing & due) != 0) return;
                        var after = draw == 2 ? new State(missing, 0, 0) :
                            new State(missing, state.Common + (lane == 0 ? 1 : 0), state.Uncommon + (lane == 1 ? 1 : 0));
                        next[after] = next.GetValueOrDefault(after) + weight;
                    }
                }
                current = next;
            }
        }
        return current.TryGetValue(default, out double total) && total > 0 ? Math.Min(1, total) : null;
    }
}
