using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

// Display only. Price a conjunction of authored conditions with the normal
// joint estimator, which owns shared draws, conditional probabilities and party facts.
internal static class PartialQueryProbability
{
    internal static double? Estimate(CompiledSearch compiled, JointSelectivityResult full)
    {
        if (full.Probability.HasValue) return null;
        return FamilyAuxiliaryEvidence.Read<double?>(nameof(PartialQueryProbability), "KnownConditions",
            () => Estimate(compiled), null, compiled.SemanticFingerprint);
    }

    private static double? Estimate(CompiledSearch compiled)
    {
        var source = compiled.NormalizedQuery;
        // Keep the lobby, opening-route policy and seats in every projection.
        static SearchQuery Premises(SearchQuery q) => SearchQuery.Empty with
            { CustomRun = q.CustomRun, AllowAnyCombatRewardOpening = q.AllowAnyCombatRewardOpening };
        var included = Premises(source) with { Players = source.Players.Select(p => p with
            { Offers = ModelKeySetFilter.Empty, SelectedOption = null, Results = [], Conditions = Premises(p.Conditions) }).ToArray() };
        double? probability = null;
        void Include(SearchQuery candidate)
        {
            var value = FamilyAuxiliaryEvidence.Read<double?>(nameof(PartialQueryProbability), "Subset", () =>
            {
                var projected = SearchCompiler.Compile(candidate, compiled.Context);
                return JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(projected)).Probability;
            }, null, compiled.SemanticFingerprint);
            if (value is not (> 0 and <= 1)) return;
            included = candidate;
            probability = value;
        }
        foreach (var add in Conditions(source)) Include(add(included));
        for (int i = 0; i < source.Players.Count; i++)
        {
            var authored = source.Players[i];
            void IncludeSeat(PlayerOfferQuery seat)
            {
                var seats = included.Players.ToArray();
                seats[i] = seat;
                Include(included with { Players = seats });
            }
            if (!authored.Offers.IsEmpty || authored.SelectedOption != null || authored.Results.Count > 0)
                IncludeSeat(included.Players[i] with { Offers = authored.Offers, SelectedOption = authored.SelectedOption, Results = authored.Results });
            foreach (var add in Conditions(authored.Conditions))
                IncludeSeat(included.Players[i] with { Conditions = add(included.Players[i].Conditions) });
        }
        return probability;
    }

    // Keep alternatives within an authored condition together. Always reprice
    // the accumulated subset. Two individually priced rows can share one draw.
    private static IEnumerable<Func<SearchQuery, SearchQuery>> Conditions(SearchQuery q)
    {
        if (q.OpeningRoute != null || q.OpeningRouteRelicRequirement != null)
            yield return s => s with { OpeningRoute = q.OpeningRoute, OpeningRouteRelicRequirement = q.OpeningRouteRelicRequirement };
        if (q.NeowOfferWhitelist != null ||
            q.StructuredOpeningEffects.Count > 0 || TransformationAggregateCondition.HasLegacyNeow(q.LegacyNeow))
            yield return s => s with { OpeningRoute = q.OpeningRoute, OpeningRouteRelicRequirement = q.OpeningRouteRelicRequirement,
                NeowOfferWhitelist = q.NeowOfferWhitelist, StructuredOpeningEffects = q.StructuredOpeningEffects, LegacyNeow = q.LegacyNeow };
        if (q.VariantBossBranches.Count > 0 || q.LegacyWorld.BossFilters.Count > 0 || q.LegacyWorld.BossOrdinalFilters.Count > 0)
            yield return s => s with { VariantBossBranches = q.VariantBossBranches, LegacyWorld = s.LegacyWorld with
                { BossFilters = q.LegacyWorld.BossFilters, BossOrdinalFilters = q.LegacyWorld.BossOrdinalFilters } };
        if (q.AncientBranches.Count > 0 || q.LegacyWorld.AncientIdentityFilters.Count > 0 ||
            q.LegacyWorld.AncientOptionFilters.Count > 0 || q.LegacyWorld.AncientSeaGlassTargetFilters.Count > 0)
            yield return s => s with { AncientBranches = q.AncientBranches, LegacyWorld = s.LegacyWorld with
                { AncientIdentityFilters = q.LegacyWorld.AncientIdentityFilters, AncientOptionFilters = q.LegacyWorld.AncientOptionFilters,
                  AncientSeaGlassTargetFilters = q.LegacyWorld.AncientSeaGlassTargetFilters } };
        if (q.TransformationAggregate != null) yield return s => s with { TransformationAggregate = q.TransformationAggregate };
        foreach (var row in q.RelicSequenceConstraints)
            yield return s => s with { RelicSequenceConstraints = [..s.RelicSequenceConstraints, row] };
        foreach (var row in q.RelicShopSequenceConditions)
            yield return s => s with { RelicShopSequenceConditions = [..s.RelicShopSequenceConditions, row] };
        if (q.TreasureRelics != null) yield return s => s with { TreasureRelics = q.TreasureRelics };
        foreach (var row in q.EventSequenceConstraints)
            yield return s => s with { EventSequenceConstraints = [..s.EventSequenceConstraints, row] };
        if (q.FirstActUnknownEventPrefixCount > 0 || q.FirstActUnknownMonsterPrefixCount > 0)
            yield return s => s with { FirstActUnknownEventPrefixCount = q.FirstActUnknownEventPrefixCount,
                FirstActUnknownMonsterPrefixCount = q.FirstActUnknownMonsterPrefixCount };
        foreach (var row in q.EventResultConditions)
            yield return s => s with { EventResultConditions = [..s.EventResultConditions, row] };
        foreach (var row in q.LegacyCombatRewardConstraints)
            yield return s => s with { LegacyCombatRewardConstraints = [..s.LegacyCombatRewardConstraints, row] };
        if (q.CombatCardRewards is { IsEmpty: false }) yield return s => s with { CombatCardRewards = q.CombatCardRewards };
        if (q.CombatCardExclusion is { IsEmpty: false }) yield return s => s with { CombatCardExclusion = q.CombatCardExclusion };
        if (q.CombatPotionRewards is { IsEmpty: false }) yield return s => s with { CombatPotionRewards = q.CombatPotionRewards };
        foreach (var row in q.MerchantColorlessConditions)
            yield return s => s with { MerchantColorlessConditions = [..s.MerchantColorlessConditions, row] };
        foreach (var row in q.MerchantColorlessSequenceConditions)
            yield return s => s with { MerchantColorlessSequenceConditions = [..s.MerchantColorlessSequenceConditions, row] };
        foreach (var row in q.EncounterQueues) yield return s => s with { EncounterQueues = [..s.EncounterQueues, row] };
        foreach (var row in q.MerchantRelicConditions) yield return s => s with { MerchantRelicConditions = [..s.MerchantRelicConditions, row] };
        foreach (var row in q.MerchantPotionConditions ?? []) yield return s => s with { MerchantPotionConditions = [..s.MerchantPotionConditions ?? [], row] };
        if (q.ElitePrefixResearch != null) yield return s => s with { ElitePrefixResearch = q.ElitePrefixResearch };
        if (q.FishingRodDrawResearch) yield return s => s with { FishingRodDrawResearch = true, FishingRodDrawRequirements = q.FishingRodDrawRequirements };
        foreach (var goal in q.CustomOpeningCardGoals ?? [])
            yield return s => s with { CustomOpeningCardGoals = [..s.CustomOpeningCardGoals ?? [], goal] };
        if (q.CombatRelicRewards != null) yield return s => s with { CombatRelicRewards = q.CombatRelicRewards };
        foreach (var row in q.StandardMaps) yield return s => s with { StandardMaps = [..s.StandardMaps, row] };
        // Each Act is one independent authored drawing. Never split its groups.
        foreach (var route in q.StandardMapRoutes)
            yield return s => s with { StandardMapRoutes = [..s.StandardMapRoutes, route] };
    }
}
