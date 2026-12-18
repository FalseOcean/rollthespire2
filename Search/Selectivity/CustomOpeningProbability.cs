using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static class CustomOpeningProbability
{
    internal const string Id = "CustomOpeningCards";

    internal static JointSelectivityResult? Estimate(CompiledSearch compiled)
    {
        var q = compiled.NormalizedQuery;
        if (q.CustomRun is not { } config || CustomRunPredicates.Unsupported(config) != null) return null;
        bool reuse = CustomWorldRules.CanReuseVanillaFamilies(compiled.Context);
        bool standardMap = StandardMapProbabilityEstimator.UsesStandardLayout(compiled.Context);
        // These observations read the same event-local word, initial shop bag or
        // projected act catalog under the standard custom lobby. The ordinary
        // estimator receives the already projected world (including bag removals).
        SearchQuery Ordinary(SearchQuery source) => !reuse ? SearchQuery.Empty : SearchQuery.Empty with
        {
            AllowAnyCombatRewardOpening = source.AllowAnyCombatRewardOpening,
            MerchantRelicConditions = source.MerchantRelicConditions,
            MerchantPotionConditions = source.MerchantPotionConditions,
            StandardMaps = standardMap ? source.StandardMaps : [],
            StandardMapRoutes = standardMap ? source.StandardMapRoutes : [],
            RelicShopSequenceConditions = source.RelicShopSequenceConditions,
            EncounterQueues = source.EncounterQueues, VariantBossBranches = source.VariantBossBranches,
            LegacyWorld = SearchQuery.Empty.LegacyWorld with { BossFilters = source.LegacyWorld.BossFilters,
                BossOrdinalFilters = source.LegacyWorld.BossOrdinalFilters },
            EventResultConditions = source.EventResultConditions.Where(c => c.Kind is EventResultConditionKind.TrashHeapGrabCard or
                EventResultConditionKind.TrashHeapDiveRelic or EventResultConditionKind.EventRelicRarityRoll or
                EventResultConditionKind.TrialCase || EventOpportunitySemantics.IsEventLocalOpportunity(c.Kind)).ToArray()
        };
        var ordinary = Ordinary(q) with { Players = q.Players.Select(p => p with {
            Offers = ModelKeySetFilter.Empty, SelectedOption = null, Results = [], Conditions = Ordinary(p.Conditions) }).ToArray() };
        var covered = ordinary with { CustomRun = config, AllowAnyCombatRewardOpening = q.AllowAnyCombatRewardOpening,
            CustomOpeningCardGoals = q.CustomOpeningCardGoals, Players = ordinary.Players.Select((p, i) => p with {
                Conditions = p.Conditions with { CustomOpeningCardGoals = q.Players[i].Conditions.CustomOpeningCardGoals } }).ToArray() };
        bool coversAll = SearchCompiler.Compile(covered, compiled.Context).SemanticFingerprint == compiled.SemanticFingerprint;
        var baseline = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(SearchCompiler.Compile(ordinary, compiled.Context)));
        JointSelectivityResult Missing(JointSelectivityResult priced, string issue) =>
            JointSelectivityEstimator.WithUnpricedBlock(priced, "Probability.CustomRun." + issue,
                "Some requested modifier effects have no probability model.", issue, []);
        JointSelectivityResult Finish(JointSelectivityResult priced) => coversAll || priced.ExactlyImpossible
            ? priced : Missing(priced, "OtherModifierConditions");
        if (baseline.ExactlyImpossible) return baseline;
        var players = compiled.Context.Party?.Players ?? [compiled.Context.Authority];
        var seats = compiled.Context.Party == null ? new[] { (Slot: 0, Goals: q.CustomOpeningCardGoals) } :
            q.Players.Select(p => (p.Slot, Goals: p.Conditions.CustomOpeningCardGoals)).ToArray();
        if (!seats.Any(s => s.Goals is { Length: > 0 })) return Finish(baseline);
        var hasOpening = CustomOpeningSearch.HasNeow(players);
        if (hasOpening == null) return Missing(baseline, "OpeningUnlockUnknown");
        double probability = hasOpening.Value ? 1 : 0;
        var sources = config.Modifiers.Where(m => CustomRunPredicates.GivesCards(m.Id)).Select(m => m.Id).ToArray();
        if (sources.Length == 0 || sources.Distinct().Count() != sources.Length) return Missing(baseline, "OpeningSourceUnavailable");
        foreach (var seat in seats.Where(s => s.Goals is { Length: > 0 } && probability > 0))
        {
            var pools = CustomOpeningSearch.PrepareFilterPools(players[seat.Slot], config).ToDictionary(a => a.Source);
            foreach (var goals in seat.Goals!.GroupBy(g => g.Source ?? (sources.Length == 1 ? sources[0] : null)))
            {
                if (goals.Key == null || !pools.TryGetValue(goals.Key, out var action) || action.Action.OffersSelection)
                    return Missing(baseline, "OpeningPoolOrSelectionJointUnavailable");
                int copies = action.Action.Copies * (config.Has("HOARDER") ? 3 : 1);
                double factor = Awards(action.Pool, action.Action.Groups, copies, goals.ToArray());
                if (probability > 0 && factor > 0 && probability * factor == 0) return Missing(baseline, "ProbabilityUnderflow");
                probability *= factor;
            }
        }
        var component = new JointSelectivityComponent(Id, "Uniform opening awards", "Declared modifier actions", probability,
            "Probability.CustomOpening.UniformAwards", JointSelectivityCombinationMethod.ConditionalChain,
            SearchSelectivityDependencyClass.AssumedIndependent, true, probability > 0,
            "Uniform card awards with replacement, accounting for copies and rare totals.", []);
        if (probability == 0) return JointSelectivityResult.Exact(0, JointSelectivityCombinationMethod.ExactImpossible,
            component.AuthoritySource, component.BranchReason, "No accessible opening award satisfies the requested counts.", components: [component]);
        return Finish(FirstActUnknownEventProbability.Combine(baseline, component, Id));
    }

    internal static double Awards(NeowEffectCardSnapshot[] pool, int draws, int copies, CustomOpeningCardGoal[] goals)
    {
        int Picks(int copiesNeeded) => copiesNeeded == 0 ? 0 : 1 + (copiesNeeded - 1) / copies;
        var targets = goals.SelectMany(g => g.Cards).GroupBy(c => c.Card).ToDictionary(g => g.Key, g => Picks(g.Max(c => c.Minimum)));
        int rareMinimum = Picks(goals.Max(g => g.MinimumRare));
        if (rareMinimum > draws || targets.Values.Sum(v => (long)v) > draws || targets.Keys.Any(k => !pool.Any(c => c.CardKey == k))) return 0;
        var buckets = pool.GroupBy(c => (Target: targets.ContainsKey(c.CardKey) ? c.CardKey : (Core.Identity.ModelKey?)null,
            Rare: c.Rarity == EffectCardRarity.Rare));
        // Insert each category's k occurrences among the previous categories.
        // The binomial coefficient counts all interleavings of those draws.
        var mass = new double[draws + 1, rareMinimum + 1];
        mass[0, 0] = 1;
        foreach (var bucket in buckets)
        {
            int minimum = bucket.Key.Target is { } key ? targets[key] : 0;
            double chance = (double)bucket.Count() / pool.Length;
            var next = new double[draws + 1, rareMinimum + 1];
            for (int used = 0; used <= draws; used++)
            for (int rare = 0; rare <= rareMinimum; rare++)
            {
                double value = mass[used, rare];
                if (value == 0) continue;
                for (int k = 0; used + k <= draws; k++)
                {
                    if (k >= minimum) next[used + k, bucket.Key.Rare ? Math.Min(rareMinimum, rare + k) : rare] += value;
                    value *= chance * (used + k + 1) / (k + 1);
                }
            }
            mass = next;
        }
        return Math.Clamp(mass[draws, rareMinimum], 0, 1);
    }
}
