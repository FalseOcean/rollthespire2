using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static partial class EventResultProbabilityEstimator
{
    // Alternative branches of the same event share a stream. Until their joint
    // distribution is modeled, retain an unknown estimate instead of multiplying
    // marginals. This never changes execution or the authored predicates.
    private static bool HasUnpricedOpportunityDependence(IReadOnlyList<EventResultSearchCondition> conditions) =>
        conditions.Any(c => c.Kind == EventResultConditionKind.DollRoomRandomRelic) &&
        conditions.Any(c => c.Kind == EventResultConditionKind.DollRoomTakeSomeTimeRelic);

    private static SearchSelectivityEstimate RarityJoint(SearchSelectivityInput plan, EventResultSearchCondition[] rows)
    {
        if (!EventOpportunitySemantics.SupportsProfile(EventResultConditionKind.EventRelicRarityRoll, plan.ProfileId,
                plan.Authority.VersionResolution.SemanticProfileId))
            return SearchSelectivityEstimate.Unpriced("Probability.EventResult.OpportunityRulesUnavailable", "No rarity rule for this profile.");
        var specs = rows.Select(row => (Row: row, Rule: EventOpportunitySemantics.FindRarityOpportunity(row)!)).ToArray();
        // Branches of one event can observe the same RNG words. Enumerate the
        // distinct observed positions once (at most three in the native rules).
        int first = specs.Min(s => EventRelicRarityProjector.PrefixDraws(s.Rule.Branch));
        int length = specs.Max(s => EventRelicRarityProjector.PrefixDraws(s.Rule.Branch) + s.Rule.RollCount) - first;
        var draws = new EffectRelicRarity[length];
        double common = FloatBelowProbability(.5f), combined = FloatBelowProbability(.83f);
        double Visit(int position)
        {
            if (position == length)
                return specs.All(s => EventOpportunitySemantics.MatchesRolledRarities(s.Row,
                    draws.AsSpan(EventRelicRarityProjector.PrefixDraws(s.Rule.Branch) - first, s.Rule.RollCount))) ? 1 : 0;
            draws[position] = EffectRelicRarity.Common;
            double p = common * Visit(position + 1);
            draws[position] = EffectRelicRarity.Uncommon;
            p += (combined - common) * Visit(position + 1);
            draws[position] = EffectRelicRarity.Rare;
            return p + (1 - combined) * Visit(position + 1);
        }
        double probability = Visit(0);
        if (specs.Any(s => s.Rule.Branch == EventRelicRarityBranch.MerchantGuilty)) probability /= 3;
        return SearchSelectivityEstimate.Exact(probability, SearchSelectivityMethod.ConditionalChain,
            SearchSelectivityCoverage.ExactRequestedConjunction, SearchSelectivityDependencyClass.SharedContinuation,
            "Probability.EventResult.SharedRarityRolls", "One rarity per distinct event-local draw; the Trial case is paid once.");
    }

    private static SearchSelectivityEstimate? EstimateOpportunity(SearchSelectivityInput plan, EventResultSearchCondition condition)
    {
        if (condition.Kind == EventResultConditionKind.CrystalSphereRewards)
            return CrystalSphereProbability.Estimate(plan, [condition]);
        if (EventOpportunitySemantics.IsEventLocalOpportunity(condition.Kind) &&
            !EventOpportunitySemantics.SupportsProfile(condition.Kind, plan.Authority.ProfileId,
                plan.Authority.VersionResolution.SemanticProfileId))
            return SearchSelectivityEstimate.Unpriced("Probability.EventResult.OpportunityRulesUnavailable",
                "The event-local opportunity rule is unavailable for this game version.");
        double probability;
        switch (condition.Kind)
        {
            case EventResultConditionKind.DollRoomRandomRelic:
            case EventResultConditionKind.DollRoomTakeSomeTimeRelic:
            case EventResultConditionKind.MuseumOfTortureOfferedRelic:
            case EventResultConditionKind.ThermaeNonupeipeDrinkRelic:
                var pool = EventOpportunitySemantics.RelicTargets(condition.Kind);
                probability = !pool.Contains(condition.TargetKey) ? 0 :
                    (condition.Kind == EventResultConditionKind.DollRoomTakeSomeTimeRelic ? 2d : 1d) / pool.Count;
                break;
            case EventResultConditionKind.EventRelicRarityRoll:
                double belowCommon = FloatBelowProbability(0.5f), belowRare = FloatBelowProbability(0.83f);
                double single = condition.RelicRarity switch
                {
                    EffectRelicRarity.Common => belowCommon,
                    EffectRelicRarity.Uncommon => belowRare - belowCommon,
                    EffectRelicRarity.Rare => 1 - belowRare,
                    _ => throw new InvalidOperationException("EventResult.InvalidRelicRarity")
                };
                int count = EventOpportunityCatalog.RarityBranches.Single(opportunity =>
                    opportunity.Branch == condition.RelicRarityBranch).RollCount;
                probability = condition.RelicRaritySelection switch
                {
                    EventRelicRaritySelection.Any => 1 - Math.Pow(1 - single, count),
                    EventRelicRaritySelection.All => Math.Pow(single, count),
                    _ => single
                };
                if (condition.RelicRarityBranch == EventRelicRarityBranch.MerchantGuilty) probability /= 3;
                break;
            default:
                return null;
        }
        return SearchSelectivityEstimate.Exact(probability, SearchSelectivityMethod.ConditionalChain,
            SearchSelectivityCoverage.ExactRequestedPredicate, SearchSelectivityDependencyClass.UnknownDependence,
            "Probability.EventResult.OpportunityConditional",
            "Conditional on the declared event entry and branch. Relic rarity denotes its roll, before bag fallback.",
            ["EventOccurrenceNotProven=true", "NormalEventEntryPremises=true", "RelicBagFallbackExcluded=true"]);
    }

    private static double FloatBelowProbability(float threshold)
    {
        // NextDouble is a uniform 53-bit grid before the native float rounding.
        const double grid = 9007199254740992d;
        double boundary = ((double)threshold + MathF.BitDecrement(threshold)) * 0.5d;
        double count = Math.Ceiling(boundary * grid);
        // At the midpoint, ties round to the even float mantissa. An odd upper
        // threshold rounds downward and therefore includes this one grid point.
        if ((BitConverter.SingleToInt32Bits(threshold) & 1) != 0 && boundary * grid == Math.Floor(boundary * grid)) count++;
        return count / grid;
    }
}
