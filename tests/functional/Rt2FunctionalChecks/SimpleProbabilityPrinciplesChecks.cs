using System.Reflection;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

internal static class SimpleProbabilityPrinciplesChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string name)
        { checks++; if (!condition) throw new InvalidDataException("SimpleProbabilityPrinciples: " + name); }
        void Near(double? actual, double expected, string name) => Check(actual.HasValue &&
            Math.Abs(actual.Value - expected) < 1e-12, name + ";actual=" + actual + ";expected=" + expected);
        var captured = ProductionSearchReplay.Read<ProductionSearchReplayContext>("tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        SearchSelectivityInput Input(SearchQuery query, SearchContext? context = null) =>
            SearchSelectivityInput.From(SearchCompiler.Compile(query, context ?? captured));
        ModelKey a = new("RELIC", "ANCHOR"), b = new("RELIC", "BAG_OF_PREPARATION"),
            c = new("RELIC", "PANTOGRAPH"), d = new("RELIC", "PRAYER_WHEEL");
        SearchContext Bags(params ModelKey[][] lanes)
        {
            var world = captured.Authority.WorldAuthority!;
            string[] names = ["Common", "Uncommon", "Rare"];
            var generation = world.Beta109Generation! with { SharedRelicBuckets = names.Select((name, i) =>
                new Beta109RelicBucketSnapshot("shared:" + name, lanes[i], true)).ToArray() };
            return captured with { Authority = captured.Authority.WithWorldAuthority(world with { Beta109Generation = generation }) };
        }
        var tiny = Bags([a, b], [c], [d]);
        SearchQuery Treasure(int start, int count, TreasureRelicOrderMode order, params ModelKey?[] targets) =>
            SearchQuery.Empty with { TreasureRelics = new(start, count, order, targets) };
        double? Chest(SearchQuery q, SearchContext? context = null) => TreasureRelicProbability.Estimate(Input(q, context ?? tiny)).Probability;
        Near(Chest(Treasure(1, 1, TreasureRelicOrderMode.Ordered, a)), .25, "common target rarity times uniform shared bag");
        Near(Chest(Treasure(2, 1, TreasureRelicOrderMode.Ordered, a)), .25, "second encounter includes prior consumption");
        Near(Chest(Treasure(1, 2, TreasureRelicOrderMode.Ordered, a, b)), .125, "two common targets without replacement");
        Near(Chest(Treasure(1, 2, TreasureRelicOrderMode.Unordered, a, b)), .25, "unordered two-target union");
        Near(Chest(Treasure(1, 2, TreasureRelicOrderMode.Unordered, a, a)), 0, "one shared identity cannot fill two slots");
        Near(Chest(Treasure(1, 2, TreasureRelicOrderMode.Ordered, a, d)), .0425, "distinct rarity draws preserve their own masses");
        Near(Chest(Treasure(1, 1, TreasureRelicOrderMode.Ordered, c), Bags([], [c], [d])), .83, "empty common falls upward");
        Near(Chest(Treasure(1, 1, TreasureRelicOrderMode.Ordered, new ModelKey("RELIC", "CIRCLET")), Bags([], [], [])), 1, "known exhausted bags produce Circlet");
        var suppressed = Treasure(1, 1, TreasureRelicOrderMode.Ordered, a) with { OpeningRoute = new(new("RELIC", "SILVER_CRUCIBLE")) };
        Near(Chest(suppressed), 0, "explicit first-treasure suppression");
        var missing = tiny with { Authority = tiny.Authority.WithWorldAuthority(tiny.Authority.WorldAuthority! with { Beta109Generation = null }) };
        Near(Chest(suppressed, missing), 0, "A suppressed first chest is impossible before reading the shared bags");
        Check(Chest(Treasure(1, 1, TreasureRelicOrderMode.Ordered, a), missing) is null, "missing shared bags remain Unknown");
        var acquiredA = Treasure(1, 1, TreasureRelicOrderMode.Ordered, a) with {
            OpeningRoute = new(BaseGameModelKeys.Relics.SmallCapsule), StructuredOpeningEffects = [new(
                BaseGameModelKeys.Relics.SmallCapsule, NeowStructuredConditionKind.ExactSingle,
                NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [a])] };
        Near(Chest(acquiredA), 1, "explicit acquired relic already satisfies its treasure goal");
        Near(Chest(acquiredA, missing), 1, "known opening acquisition does not need unrelated future bag authority");
        Near(Chest(acquiredA with { TreasureRelics = new(1, 2, TreasureRelicOrderMode.Unordered, [a, a]) }), 0,
            "one acquired identity cannot discharge repeated treasure goals twice");

        var prefix = SearchQuery.Empty with { FirstActUnknownEventPrefixCount = 3 };
        double neutral = FirstActUnknownEventProbability.ConditionalPrefix(3, false);
        foreach (var source in new[] { BaseGameModelKeys.Relics.NeowsBones, BaseGameModelKeys.Relics.SmallCapsule, BaseGameModelKeys.Relics.LargeCapsule })
            Near(FirstActUnknownEventProbability.Estimate(Input(prefix with { OpeningRoute = new(source) })).Probability,
                neutral, "unspecified opening slots do not invent Juzu: " + source);
        ModelKey juzu = new("RELIC", "JUZU_BRACELET");
        var explicitJuzu = prefix with { OpeningRoute = new(BaseGameModelKeys.Relics.LargeCapsule),
            LegacyNeow = prefix.LegacyNeow with { CapsuleContainedRelics = new([], [juzu], []) } };
        Near(FirstActUnknownEventProbability.Estimate(Input(explicitJuzu)).Probability,
            FirstActUnknownEventProbability.ConditionalPrefix(3, true), "explicit All Juzu changes room odds");
        Near(FirstActUnknownEventProbability.Estimate(Input(explicitJuzu with { LegacyNeow = explicitJuzu.LegacyNeow with {
            CapsuleContainedRelics = new([juzu, a], [], []) } })).Probability, neutral, "multi-Any does not guarantee Juzu");
        var contextFactory = typeof(CombinationRegressionChecks).GetMethod("PartyContext", BindingFlags.NonPublic | BindingFlags.Static)!;
        var party = (SearchContext)contextFactory.Invoke(null, [captured, 3, null, null])!;
        var sharedPrefix = SearchQuery.Empty with { FirstActUnknownEventPrefixCount = 1,
            Players = Enumerable.Range(0, 3).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty) {
                Conditions = SearchQuery.Empty with { FirstActUnknownEventPrefixCount = slot + 1 } }).ToArray() };
        Near(FirstActUnknownEventProbability.Estimate(Input(sharedPrefix, party)).Probability, neutral,
            "shared party prefix uses maximum once, not personal product");

        var effects = captured.Authority.EffectAuthority!;
        var grab = new EventResultSearchCondition(EventResultConditionKind.TrashHeapGrabCard, new("CARD", "ENTRENCH"));
        var crystal = new EventResultSearchCondition(EventResultConditionKind.CrystalSphereRewards, new("EVENT", "CRYSTAL_SPHERE"))
            { CrystalDivinations = 3, CrystalTargetCards = [new("CARD", "OFFERING")], CrystalRelics = CrystalSphereSearchRelics.PrismaticGem };
        // This replay predates capture of the native character order needed by Prismatic Gem.
        CrystalSphereProbabilityChecks.Run(captured, Check);
        var shopRelic = SearchQuery.Empty with
        {
            RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Unordered, [null, null, new("RELIC", "DOLLYS_MIRROR")])]
        };
        var partial = JointSelectivityEstimator.EstimateQuery(Input(shopRelic with { EventResultConditions = [grab, crystal] }));
        double shopP = JointSelectivityEstimator.EstimateQuery(Input(shopRelic)).Probability!.Value;
        double? Prefix(SearchQuery query, SearchContext? context = null)
        {
            var input = Input(query, context);
            return PartialQueryProbability.Estimate(input.CompiledSearch, JointSelectivityEstimator.EstimateQuery(input));
        }
        double? Total(SearchQuery query) => JointSelectivityEstimator.EstimateQuery(Input(query)).Probability;
        Near(Prefix(shopRelic with { EventResultConditions = [grab, crystal] }), shopP / 10, "known shop and grab with unknown crystal");
        Check(Prefix(SearchQuery.Empty with { EventResultConditions = [crystal] }) == null, "all unknown has no artificial 1/1 prefix");
        Check(Prefix(shopRelic) == null, "complete estimate needs no suffix");
        var guaranteedRest = new StandardMapSearchCondition(1, StandardMapMetric.GuaranteedRest, StandardMapComparison.AtLeast, 1);
        Near(Total(SearchQuery.Empty with { StandardMaps = [guaranteedRest] }), 1, "fixed final campfire");
        Near(Total(SearchQuery.Empty with { StandardMaps = [guaranteedRest with { Value = 2 },
            new(1, StandardMapMetric.ReachableMaxRest, StandardMapComparison.AtMost, 1)], EventResultConditions = [crystal] }), 0,
            "route minimum cannot exceed maximum even when another event lacks a frequency");
        IReadOnlyList<ModelKey>[] shelf = [[a,b,c], [new("RELIC","U1"),new("RELIC","U2")], [d,new("RELIC","R2")]];
        double Shelf(params MerchantRelicCondition[] rows) => MerchantRelicProbability.Solve(shelf, 2, rows);
        Near(Shelf(new MerchantRelicCondition(1,1,a)), 1d/3, "first shop two independent common rolls from a bag of three");
        Near(Shelf(new(1,1,a),new(1,1,b)), 1d/12, "two distinct common identities offered in one shop");
        Near(Shelf(new(1,1,a),new(2,2,a)), 0, "a unique relic cannot occur in disjoint shop windows");
        Near(Shelf(new(1,2,a),new(2,2,a)), Shelf(new MerchantRelicCondition(2,2,a)), "repeated identity uses intersection of its windows");
        Near(MerchantRelicProbability.Solve([[],[],[]],0,[new(1,1,new("RELIC","CIRCLET"))]),1,"empty ordinary bags yield Circlet");
        Near(FishingRodDrawResearch.LastSlotProbability(FishingRodDrawResearch.DefaultRequirements), 1d/55, "fishing rod default");
        Near(FishingRodDrawResearch.LastSlotProbability(FishingRodDrawResearch.NormalizeRequirements([new(2,4),new(2,20),new(5,5)])!),
            .01, "same fishing rod word priced once using the largest pool");
        var hive = captured.Authority.WorldAuthority!.Beta109Generation!.OrderedActCatalog.First(act => act.Act == 2);
        var allowed = hive.WeakEncounters[0].EncounterKey;
        var firstWeak = new EncounterQueueSearchCondition(2, EncounterQueueKind.Weak, SearchSequenceRangeMode.ExactSlot, 1, [allowed]);
        double firstWeakChance = (double)hive.WeakEncounters.Count(e => e.EncounterKey == allowed) / hive.WeakEncounters.Count;
        Near(Total(SearchQuery.Empty with { EncounterQueues = [firstWeak] }), firstWeakChance, "first weak identity drawn from Act 2 pool");
        Near(Total(SearchQuery.Empty with { EncounterQueues = [firstWeak,firstWeak] }), firstWeakChance, "one encounter slot requested twice costs one draw");
        Near(Total(SearchQuery.Empty with { EncounterQueues = [firstWeak, firstWeak with {
            AllowedKeys = [hive.WeakEncounters.First(e => e.EncounterKey != allowed).EncounterKey] }] }), 0,
            "one encounter slot cannot contain distinct identities");
        Near(Prefix(SearchQuery.Empty with { EventResultConditions = [crystal], EncounterQueues = [firstWeak] }),
            firstWeakChance, "unknown event preserves encounter probability");
        var previous = hive.WeakEncounters[0];
        var remaining = hive.WeakEncounters.Skip(1).ToArray();
        var eligible = remaining.Where(e => RolltheSpire2.Core.World.Beta109.Beta109EncounterReplayRules.DoesNotRepeat(e, previous)).ToArray();
        if (eligible.Length == 0) eligible = remaining;
        var secondKey = eligible[0].EncounterKey;
        Near(Total(SearchQuery.Empty with { EncounterQueues = [firstWeak, firstWeak with { RangeValue = 2, AllowedKeys = [secondKey] }] }),
            firstWeakChance * eligible.Count(e => e.EncounterKey == secondKey) / eligible.Length,
            "second weak fight excludes previously used entries and conflicting tags");
        var eliteMax = new StandardMapSearchCondition(1, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtMost, 1);
        Near(Total(SearchQuery.Empty with { StandardMaps = [eliteMax, eliteMax with { Scope = 2 }, eliteMax with { Scope = 3 },
            eliteMax with { Scope = 0, Comparison = StandardMapComparison.AtLeast, Value = 4, RouteObjective = true }] }),
            0, "three one-elite act ceilings cannot add up to four");
        Check(partial.Probability is null && partial.UnknownComponents.Any(c => c.Contains("Crystal", StringComparison.Ordinal)),
            "unknown event carries its actual cause");
        Near(partial.KnownComponents.Single(c => c.Id == "remainder:relic-shop").Probability, shopP, "shop after an unpriced event keeps its own odds");
        var missingColorless = captured with { Authority = captured.Authority.WithEffectAuthority(effects with {
            MerchantColorlessOrderedPool = [], ColorlessRewardPool = [] }) };
        var missingShop = shopRelic with { EventResultConditions = [grab],
            MerchantColorlessConditions = [new(1, MerchantColorlessSlot.Rare, new("CARD", "APOTHEOSIS"))] };
        var withoutColorless = JointSelectivityEstimator.EstimateQuery(Input(missingShop with { MerchantColorlessConditions = [] }, missingColorless));
        var withColorless = JointSelectivityEstimator.EstimateQuery(Input(missingShop, missingColorless));
        Check(withColorless.Probability is null && withColorless.UnknownComponents.Any(c => c.Contains("MerchantColorless", StringComparison.Ordinal)),
            "missing colorless pool keeps the total unknown");
        foreach (string term in new[] { "event-result:conditional", "remainder:relic-shop" })
            Near(withColorless.KnownComponents.Single(c => c.Id == term).Probability,
                withoutColorless.KnownComponents.Single(c => c.Id == term).Probability!.Value, term + " survives missing shop authority");
        var bothMissing = JointSelectivityEstimator.EstimateQuery(Input(missingShop with { EventResultConditions = [grab, crystal] }, missingColorless));
        Check(bothMissing.Probability is null && bothMissing.UnknownComponents.Any(c => c.Contains("Crystal")) &&
            bothMissing.UnknownComponents.Any(c => c.Contains("MerchantColorless")), "two missing families keep both causes");
        Near(bothMissing.KnownComponents.Single(c => c.Id == "remainder:relic-shop").Probability, shopP, "two missing families preserve the third");
        var impossibleRelic = shopRelic with { EventResultConditions = [crystal], RelicShopSequenceConditions =
            [new(2, CombatRewardSequenceOrderMode.Ordered, [new("RELIC", "DOLLYS_MIRROR"), new("RELIC", "DOLLYS_MIRROR")])] };
        Check(JointSelectivityEstimator.EstimateQuery(Input(impossibleRelic)).ExactlyImpossible,
            "an impossible shop sequence still rules out an unpriced crystal query");
        var noVariant = captured with { Authority = captured.Authority.WithWorldAuthority(captured.Authority.WorldAuthority! with { Beta109Generation = null }) };
        var withVariant = JointSelectivityEstimator.EstimateQuery(Input(SearchQuery.Empty with {
            VariantBossBranches = [new(1, new("ACT", "OVERGROWTH"), ModelKeySetFilter.Empty, ModelKeySetFilter.Empty, false)],
            EventResultConditions = [grab] }, noVariant));
        Check(withVariant.Probability is null, "missing Act selection has no joint probability");
        Near(withVariant.KnownComponents.Single(c => c.Id == "event-result:conditional").Probability,
            EventResultProbabilityEstimator.EstimateSingle(Input(SearchQuery.Empty, noVariant), grab).Probability!.Value,
            "event-local draw remains known without Act priors");
        var partialParty = JointSelectivityEstimator.EstimateQuery(Input(SearchQuery.Empty with
        {
            Players = Enumerable.Range(0, 3).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                { Conditions = slot == 0 ? shopRelic with { EventResultConditions = [crystal] } : SearchQuery.Empty }).ToArray()
        }, party));
        Check(partialParty.Probability is null, "one unknown personal event keeps the party total unresolved");
        var shopOnlyParty = JointSelectivityEstimator.EstimateQuery(Input(SearchQuery.Empty with {
            Players = Enumerable.Range(0, 3).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                { Conditions = slot == 0 ? shopRelic : SearchQuery.Empty }).ToArray() }, party));
        Near(partialParty.KnownComponents.Single(c => c.Id == "party:player:0/R").Probability, shopOnlyParty.Probability!.Value,
            "same seat shop term survives its unpriced event without being charged twice");
        var template = effects.CharacterRewardPool!.First(card => card.Rarity == EffectCardRarity.Common && card.IsUnlockedInCapturedPool);
        ModelKey[] cards = Enumerable.Range(0, 4).Select(i => new ModelKey("CARD", "SIMPLE_PROBABILITY_" + i)).ToArray();
        var cardContext = captured with { Authority = captured.Authority.WithEffectAuthority(effects with {
            CharacterRewardIdentityPoolExact = true,
            CharacterRewardPool = cards.Select((key, i) => template with { CardKey = key, PoolOrder = i, CardType = EffectCardType.Attack }).ToArray() })
                .WithAvailableCardIdentities(cards) };
        SearchQuery Ban(int horizon, params ModelKey[] banned) => SearchQuery.Empty with { CombatCardExclusion = new(horizon, banned) };
        Near(CombatRewardProbabilityEstimator.Estimate(Input(Ban(1, cards[0]), cardContext)).Probability, .25,
            "three distinct choices avoid one of four with probability one quarter");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(Ban(2, cards[0]), cardContext)).Probability, .0625,
            "each battle has its own distinct reward group");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(Ban(1, cards), cardContext)).Probability, 0,
            "excluding captured full pool is impossible in declared distribution");
        var combined = Ban(1, cards[0]) with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [cards[1]]) };
        Near(CombatRewardProbabilityEstimator.EstimateOptimizedConditions(Input(combined, cardContext)).Probability, .75,
            "positive-only projection strips the collection");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(combined, cardContext)).Probability, .25,
            "positive and collection share the same reward group");
        SearchQuery White(int horizon, params ModelKey[] allowed) => SearchQuery.Empty with {
            CombatCardExclusion = new(horizon, allowed) { Mode = CombatCardCollectionMode.Whitelist } };
        Near(CombatRewardProbabilityEstimator.Estimate(Input(White(1, cards.Skip(1).ToArray()), cardContext)).Probability, .25,
            "whitelist checks every distinct offered option against authored set");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(White(2, cards.Skip(1).ToArray()), cardContext)).Probability, .0625,
            "whitelist checks every battle, rather than one safe battle");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(White(1, cards), cardContext)).Probability, 1,
            "full-pool whitelist retains all probability mass");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(White(1, cards.Skip(1).ToArray()) with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [cards[0]]) }, cardContext)).Probability, 0,
            "target outside whitelist cannot borrow a separate reward witness");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(White(1, cards.Skip(1).ToArray()) with {
            CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered, [null, cards[0]]) }, cardContext)).Probability, .1875,
            "collection window does not constrain later target battles");
        SearchQuery AnyOffered(int horizon, params ModelKey[] members) => SearchQuery.Empty with {
            CombatCardExclusion = new(horizon, members) { Mode = CombatCardCollectionMode.AnyOffered } };
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(1, cards[0]), cardContext)).Probability, .75,
            "one member among four appears in three distinct options three quarters of the time");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(2, cards[0]), cardContext)).Probability, .9375,
            "one appearance over both battles suffices");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(6, cards), cardContext)).Probability, 1,
            "full-pool collection is guaranteed to appear");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(1, cards[0]) with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [cards[0]]) }, cardContext)).Probability, .75,
            "one offer can satisfy both the collection and an ordered target");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(1, cards[0]) with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [cards[1]]) }, cardContext)).Probability, .5,
            "different targets share the same three offers, without independent multiplication");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(1, cards[0]) with {
            CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered, [null, cards[0]]) }, cardContext)).Probability, .5625,
            "a second-battle fixed target cannot satisfy a one-battle collection");
        Near(CombatRewardProbabilityEstimator.EstimateOptimizedConditions(Input(Ban(1, cards[0]), cardContext)).Probability, 1,
            "exclusion-only request has no optimized C condition");
        var unknownCards = cardContext with { Authority = cardContext.Authority.WithEffectAuthority(effects with { CharacterRewardPool = null }) };
        Check(CombatRewardProbabilityEstimator.Estimate(Input(Ban(1, cards[0]), unknownCards)).Probability is null,
            "missing captured card pool never becomes successful absence");
        foreach (var identities in new IReadOnlyList<ModelKey>?[] { null, [], cards.Skip(1).ToArray() })
        {
            var missingIdentity = cardContext with { Authority = cardContext.Authority.WithAvailableCardIdentities(identities) };
            Check(CombatRewardProbabilityEstimator.Estimate(Input(Ban(1, cards[0]), missingIdentity)).Probability is null,
                "null, empty or incomplete registered identity authority retains Exact's Unknown boundary");
            Check(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(2, cards[0], cards[1]), missingIdentity)).Probability is null,
                "a partially missing saved collection cannot be priced as a smaller set");
        }
        ModelKey ineligible = new("CARD", "SIMPLE_PROBABILITY_REGISTERED_OUTSIDE_POOL");
        var registeredOutsidePool = cardContext with { Authority = cardContext.Authority.WithAvailableCardIdentities([..cards, ineligible]) };
        Near(CombatRewardProbabilityEstimator.Estimate(Input(Ban(1, ineligible), registeredOutsidePool)).Probability, 1,
            "known registered identity absent from the captured reward pool has known absence probability");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(6, ineligible), registeredOutsidePool)).Probability, 0,
            "a registered outside-pool card never appears in the modeled offers");
        Near(CombatRewardProbabilityEstimator.Estimate(Input(AnyOffered(1, cards[0], ineligible), registeredOutsidePool)).Probability, .75,
            "an outside-pool identity leaves a member's offer probability intact");

        var aggregate = new TransformationAggregateCondition(TransformationOpening.LeafyPoultice,
            TransformationPickupOrder.Any, false, false, false, TransformationAggregatePredicate.RareCountAtLeast, 1, []);
        var parent = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.LeafyPoultice) };
        var extra = parent with { LegacyNeow = parent.LegacyNeow with {
            NeowRelics = new([], [BaseGameModelKeys.Relics.Pomander], []) } };
        var parentP = JointSelectivityEstimator.EstimateQuery(Input(parent));
        var extraP = JointSelectivityEstimator.EstimateQuery(Input(extra));
        var aggregateP = JointSelectivityEstimator.EstimateQuery(Input(parent with { TransformationAggregate = aggregate }));
        var combinedP = JointSelectivityEstimator.EstimateQuery(Input(extra with { TransformationAggregate = aggregate }));
        Check(parentP.Probability is > 0 && extraP.JointlyPriced && aggregateP.JointlyPriced, "T and extra N captured source marginals available");
        Near(combinedP.Probability, aggregateP.Probability!.Value * extraP.Probability!.Value / parentP.Probability!.Value,
            "T extra N uses approved independence and pays parent identity once");
        var companion = aggregate with { Opening = TransformationOpening.BonesLeafyOther,
            CompanionRelic = BaseGameModelKeys.Relics.SmallCapsule };
        var companionQuery = SearchQuery.Empty with { TransformationAggregate = companion,
            OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
            OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones,
                [BaseGameModelKeys.Relics.LeafyPoultice, BaseGameModelKeys.Relics.SmallCapsule]) };
        var compiledCompanion = SearchCompiler.Compile(companionQuery, captured);
        var request = new PreparedSearch(new SearchModel(compiledCompanion,
            CompiledSearchEvaluationProjector.Project(compiledCompanion).Evaluation, CombatRewardRoutePolicyContract.None, compiledCompanion.SemanticFingerprint),
            new("000000000000", 1, 1, 1), "000000000000", 1, compiledCompanion.SemanticFingerprint);
        var numerical = new TransformationAggregateNumericalPlan(request.Model);
        var companionProbability = TransformationAggregateProbability.Build(numerical);
        Check(numerical.Closed && numerical.ProbabilityClosed && companionProbability.QueryHitProbability.HasValue,
            "a declared Leafy pickup and captured output pools determine both transform draws");
        Near(companionProbability.StageSurvival, companionProbability.QueryHitProbability!.Value,
            "the numerical gate observes the declared transform draws");
        if (!TransformationAggregateFamily.TryCreate(request.Model, FilterExecutionPreferences.From(request.RunOptions), out var companionFamily, preferGpu: false) || companionFamily is null)
            throw new Exception("Companion family preparation");
        Near(companionFamily.Survival.SurvivalProbability, companionProbability.QueryHitProbability.Value,
            "the family prices the complete opening and transform condition");
        Near(companionFamily.ResolveSurvival(new HashSet<string> { "N.Neow" }).SurvivalProbability,
            companionProbability.QueryHitProbability.Value / companionProbability.IdentityProbability,
            "once the required Bones pair passed, only the conditional transform probability remains");
        Check(companionProbability.QueryHitProbability is double companionQ && companionQ > 0 && companionQ < companionProbability.IdentityProbability &&
            Enumerable.Range(0, 8192).Select(i => (ulong)i).Any(numerical.MatchesCollected),
            "the collector admits a witness while the transform condition reduces survival");
        var incomplete = captured with { Authority = captured.Authority.WithEffectAuthority(
            captured.Authority.EffectAuthority! with { TransformPool = null }) };
        var noPools = SearchCompiler.Compile(companionQuery, incomplete);
        var unobserved = new TransformationAggregateNumericalPlan(new SearchModel(noPools,
            CompiledSearchEvaluationProjector.Project(noPools).Evaluation, CombatRewardRoutePolicyContract.None, noPools.SemanticFingerprint));
        var unknown = TransformationAggregateProbability.Build(unobserved);
        Check(!unobserved.Closed && !unobserved.ProbabilityClosed && unknown.StageSurvival is null && unknown.QueryHitProbability is null,
            "missing transform pools cannot establish survival or rarity");
        Console.WriteLine($"SimpleProbabilityPrinciples checks={checks};PASS");
        return 0;
    }
}
