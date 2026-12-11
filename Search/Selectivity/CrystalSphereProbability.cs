using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static class CrystalSphereProbability
{
    internal const string Estimated = "Probability.EventResult.CrystalOddsModel";
    internal const string DifferentBranches = "Probability.EventResult.CrystalDifferentPremises";

    internal static SearchSelectivityEstimate Estimate(SearchSelectivityInput input, IReadOnlyList<EventResultSearchCondition> rows) =>
        Estimate(input, rows, out _);

    internal static SearchSelectivityEstimate Estimate(SearchSelectivityInput input, IReadOnlyList<EventResultSearchCondition> rows,
        out (double Low, double High)? jointRange)
    {
        jointRange = null;
        if (rows.Any(row => !row.IsValid))
            return SearchSelectivityEstimate.Unpriced("Probability.EventResult.Invalid", "Invalid Crystal Sphere condition.");
        var version = input.Authority.VersionResolution;
        if (!version.IsProvisional && version.SemanticProfileId is (RngSemanticProfileId.Stable107Legacy or RngSemanticProfileId.Modern109))
            return SearchSelectivityEstimate.Unpriced("Probability.EventResult.CrystalOlderRules", "The earlier event rules are outside this model.");

        var branches = new List<CrystalOddsBranch>();
        SearchSelectivityEstimate? unknown = null;
        foreach (var group in rows.GroupBy(CrystalSphereSearchSemantics.BranchKey))
        {
            var (moves, relics) = group.Key;
            var tiers = group.Where(row => row.RelicRarity.HasValue).Select(row => row.RelicRarity!.Value).Distinct().ToArray();
            if (moves < CrystalSphereSeedSearch.MinimumRelicDivinations && tiers.Length > 0)
                return Impossible("CrystalRelicRequiresFourMoves", "The four relic corners require at least four flips.");
            var u = default(CrystalOddsCard);
            var r = default(CrystalOddsCard);
            var groups = group.Aggregate(CrystalSphereSeedCards.None, (mask, row) => mask | row.CrystalCards.GetValueOrDefault());
            var names = group.SelectMany(row => row.CrystalTargetCards ?? []).Distinct().ToArray();
            if (names.Length > 0)
            {
                var pool = CrystalSphereSearchSemantics.Pool(input.Authority.EffectAuthority, input.Authority.PlayersCount,
                    relics, input.Authority.Character.CharacterKey);
                if (pool is null)
                {
                    unknown ??= SearchSelectivityEstimate.Unpriced("Probability.EventResult.CrystalPoolUnavailable", "The requested ordered card pool is unavailable.");
                    continue;
                }
                if (names.Any(key => !pool.Any(card => card.CardKey == key)))
                    return Impossible("CrystalTargetOutsidePool", "A named card is outside the captured eligible pool.");
                var targets = CrystalSphereSeedCardTargets.Create(pool, [.. names]);
                if (targets is null || targets.Uncommon.Length > 1 || targets.Rare.Length > 1 ||
                    group.Any(row => row.CrystalTargetCards?.GroupBy(key => key).Any(g => g.Count() > 1) == true))
                {
                    unknown ??= SearchSelectivityEstimate.Unpriced("Probability.EventResult.CrystalGeometryUnpriced", "This card combination is outside the ordinary-board model.");
                    continue;
                }
                if (targets.Uncommon.Length == 1)
                {
                    u = new(targets.UncommonPool.Length, targets.UncommonPool.IndexOf(targets.Uncommon[0]));
                    groups |= CrystalSphereSeedCards.Uncommon;
                }
                if (targets.Rare.Length == 1)
                {
                    r = new(targets.RarePool.Length, targets.RarePool.IndexOf(targets.Rare[0]));
                    groups |= CrystalSphereSeedCards.Rare;
                }
            }
            if (tiers.Length > 1)
            {
                unknown ??= SearchSelectivityEstimate.Unpriced("Probability.EventResult.CrystalGeometryUnpriced", "Multiple different relic tiers require a board outside this model.");
                continue;
            }
            int tier = tiers.Length == 0 ? 0 : tiers[0] switch
            {
                EffectRelicRarity.Common => 1, EffectRelicRarity.Uncommon => 2, EffectRelicRarity.Rare => 3,
                _ => throw new ArgumentOutOfRangeException(nameof(rows))
            };
            branches.Add(new(moves, (u.Named || r.Named) && relics.HasFlag(CrystalSphereSearchRelics.Driftwood),
                groups, tier, u, r));
        }
        if (unknown is not null) return unknown;
        var distinct = branches.Distinct().ToArray();
        var required = distinct.Where(b => !distinct.Any(other => other != b && other.Implies(b))).ToArray();
        if (required.Length == 0)
            return SearchSelectivityEstimate.Unpriced("Probability.EventResult.CrystalGeometryUnpriced", "No modeled Crystal Sphere condition.");
        if (required.Length > 1)
        {
            // Frechet bounds on the shared seed population, conditional on the modeled marginals.
            var rates = required.Select(CrystalSphereOddsModel.Estimate).ToArray();
            jointRange = (Math.Max(0, rates.Sum() - (rates.Length - 1)), rates.Min());
            return SearchSelectivityEstimate.Unpriced(DifferentBranches, "Different entry choices share one reward stream.");
        }
        double rate = CrystalSphereOddsModel.Estimate(required[0]);
        return SearchSelectivityEstimate.Modeled(rate, SearchSelectivityConfidence.Medium, SearchSelectivityMethod.ConditionalChain,
            SearchSelectivityCoverage.ExactRequestedConjunction, SearchSelectivityDependencyClass.SharedContinuation, Estimated,
            "Conditional frequency model for rewards attainable along one legal flip order.",
            assumptions: ["EventOccurrenceNotProven=true", "ConditionalOnEntryAndDeclaredRelics", "OrdinaryCrystalBoardAndMenuRules",
                "SamePathWithinEachBranch", "RelicRarityBeforeBagFallback"]) with { Probability = rate };
    }

    private static SearchSelectivityEstimate Impossible(string code, string notes) =>
        SearchSelectivityEstimate.Exact(0, SearchSelectivityMethod.StructuralAssignment, SearchSelectivityCoverage.ExactRequestedConjunction,
            SearchSelectivityDependencyClass.StructuralDependence, "Probability.EventResult." + code, notes);
}
