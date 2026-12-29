using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static class CombinationRegressionChecks
{
    // Run from repository root: --combination-regressions. Fixed seed fixtures;
    // no GPU, discovery scan, native host, timing loop or live RunState.
    private static int _checks;
    private static readonly ModelKey Bones = BaseGameModelKeys.Relics.NeowsBones;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Combination regression: " + message);
        _checks++;
    }

    internal static SearchContext Ordinary(string version = "0.115.0", int ascension = 10)
    {
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var authority = data.Solo(BaseGameModelKeys.Characters.Ironclad, ascension);
        return new(authority.ProfileId, authority.Character.CharacterKey, ascension, authority,
            new(version, version, "beta", "player-case", true, ""), SearchEvaluationAssumptions.BroadDefault);
    }

    internal static int Run()
    {
        CheckFixedCompanion();
        CheckCombatAssignments(Ordinary());
        CheckShops();
        CheckParty();
        Console.WriteLine($"PASS decisions: {_checks} checks");
        return 0;
    }

    internal const string PartySeed = "0000000001FA";
    private static readonly ModelKey[] PartyOrder = [BaseGameModelKeys.Relics.BoomingConch, BaseGameModelKeys.Relics.StoneHumidifier];

    internal static SearchQuery FourIronclads()
    {
        var leaf = BaseGameModelKeys.Relics.NewLeaf;
        var first = SearchQuery.Empty with
        {
            OpeningRoute = new(Bones),
            OpeningRouteRelicRequirement = new(Bones, PartyOrder, BonesRouteOrderMode.ExactOrder)
        };
        var second = SearchQuery.Empty with
        {
            LegacyNeow = SearchQuery.Empty.LegacyNeow with
            {
                NeowRelics = new([], [BaseGameModelKeys.Relics.GoldenPearl], [])
            }
        };
        var fourth = SearchQuery.Empty with
        {
            OpeningRoute = new(leaf),
            StructuredOpeningEffects = [new(leaf, NeowStructuredConditionKind.ExactSingle,
                NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [new("CARD", "BODY_SLAM")])],
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", "FLAME_BARRIER")])
        };
        return Table(first, second, SearchQuery.Empty, fourth);
    }

    private static SearchQuery Table(params SearchQuery[] conditions) => SearchQuery.Empty with
    {
        Players = conditions.Select((q, i) =>
            new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = q }).ToArray()
    };

    private static void CheckParty()
    {
        const string seed = PartySeed;
        if (!OrdinarySearchData.TryGet("0.115.0", out var data)) throw new InvalidOperationException("Missing 0.115");
        var party = data.Party(Enumerable.Repeat(BaseGameModelKeys.Characters.Ironclad, 4).ToArray(), 10);
        var context = Ordinary() with { Authority = party.Players[0], Party = party };

        // P2 only asks about an offer. Empty P3 must not shift P4's personal rolls.
        var empty = SearchQuery.Empty;
        var request = FourIronclads();
        var first = request.Players[0].Conditions;
        var second = request.Players[1].Conditions;
        var fourth = request.Players[3].Conditions;
        Expect(context, request, seed, true, "P1 Bones + P2 menu + P4 transform and reward");
        Expect(context, Table(first, empty, second, fourth), seed, false, "P3 cannot borrow P2's Golden Pearl");
        Expect(context, Table(first, second, fourth, empty), seed, false, "P3 cannot use P4's New Leaf");
        var wrong = fourth with
        {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", "BODY_SLAM")])
        };
        Expect(context, Table(first, second, empty, wrong), seed, false, "P4 transform cannot satisfy first battle");
        var result = Exact(context, request, seed);
        var delivered = RolltheSpire2.Ui.Workspace.SearchResultProjection.RewardOpenings(
            result.ToCandidate(Compile(context, request, seed), seed));
        Check(delivered is [{ Player: 1 }, { Player: 4 }] && delivered[0].Order.SequenceEqual(PartyOrder.Select(k => k.Serialized)) &&
            delivered[1].Relic == BaseGameModelKeys.Relics.NewLeaf.Serialized, "Only P1 and P4 need to take specified openings");
        CheckCpuFamilies(context, request, seed, ["N.Neow", "C.CombatReward"]);
    }

    private static void CheckShops()
    {
        var first = new ModelKey("RELIC", "ANCHOR");
        var second = new ModelKey("RELIC", "LANTERN");
        var third = new ModelKey("RELIC", "POTION_BELT");
        ModelKey[] shops = [first, second, third];
        var ordered = CombatRewardSequenceOrderMode.Ordered;
        var any = CombatRewardSequenceOrderMode.Unordered;
        bool Match(CombatRewardSequenceOrderMode order, params ModelKey?[] slots) =>
            ShopSequenceSemantics.Matches(shops, slots.Length, order, slots);
        Check(Match(ordered, null, second) && !Match(ordered, null, first), "Empty slot keeps position");
        Check(!Match(any, third, null) && Match(any, third, null, null), "Shop three is outside the first two");
        Check(!Match(any, first, first) && Match(any, second, first), "No reuse of a single offer");
    }

    private static PreparedSearch Compile(SearchContext context, SearchQuery query, string seed, int workers = 1)
    {
        var result = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new(seed, 1, 1, workers));
        Check(result.Success, "compile " + result.Issue);
        return result.Plan!;
    }

    private static ProductionExactSearchResult Exact(SearchContext context, SearchQuery query, string seed) =>
        ProductionExactSearchEvaluator.Evaluate(Compile(context, query, seed).Model, Input(seed));

    private static TrustedRootHashInput Input(string seed) => TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);

    private static void Expect(SearchContext context, SearchQuery query, string seed, bool match, string name)
    {
        var result = Exact(context, query, seed);
        Check(result.Evaluation.Disposition == (match ? SearchDisposition.Match : SearchDisposition.NoMatch),
            $"{name}: {result.Evaluation.Disposition} {result.FailureCode}");
        Check(result.IsMatch == match, name + " complete Exact result");
        if (result.Evaluation.FailureCode is "NoNormalCombatRewardRouteMatched" or "NoReliableNormalCombatRewardRouteMatched")
            Check(result.Evaluation.RouteRejections.Count > 0 && result.Evaluation.RouteRejections.All(r => r.Reason.Length > 0),
                name + " retains the reward route rejection detail");
    }

    private static void CheckCombatAssignments(SearchContext context)
    {
        const string seed = "000000000000";
        // Request three battles without constraining the opening. Expected facts
        // come from Core's real neutral continuation, not the Fast C donor.
        var probe = Exact(context, SearchQuery.Empty with { LegacyCombatRewardConstraints = [
            new(3, ModelKeySetFilter.Empty, NormalCombatPotionRequirement.Any, ModelKeySetFilter.Empty, 0, null)] }, seed);
        Check(probe.IsMatch, "neutral reward fixture is an Exact positive");
        var routes = probe.Facts!.CombatRewards!.Routes;
        Check(routes.Count > 0 && routes.All(r => r.Battles.Count >= 3), "three neutral battles are available");
        var battles = routes[0].Battles.Take(3).ToArray();
        string Signature(NormalCombatRewardRoutePredictionResult r) => string.Join(";", r.Battles.Take(3)
            .Select(b => string.Join(",", b.Cards.Select(c => c.CardKey.Serialized)) + "/" + b.Potion.PotionKey));
        Check(routes.All(r => Signature(r) == Signature(routes[0])), "all neutral witnesses share the tested reward facts");
        var cards = battles.Select(b => b.Cards.Select(c => c.CardKey).ToHashSet()).ToArray();
        ModelKey[] unique = [new("CARD", "HEADBUTT"), new("CARD", "SHRUG_IT_OFF"), new("CARD", "ANGER")];
        Check(unique.Select((key, index) => cards[index].Contains(key) && cards.Where((_, other) => other != index).All(set => !set.Contains(key))).All(v => v),
            "frozen single-battle witnesses retain their exact positions");
        SearchQuery Second(ModelKey target) => SearchQuery.Empty with
        {
            CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered, [null, target])
        };
        Expect(context, Second(unique[0]), seed, false, "First battle alone cannot satisfy battle two");
        Expect(context, Second(unique[1]), seed, true, "Battle two counts even when battle one is unspecified");
        Expect(context, Second(unique[2]), seed, false, "Battle three is too late");
        var a = unique[0];
        var b = unique[1];
        NormalCombatRewardSearchCondition Row(ModelKeySetFilter keys) => new(0, keys,
            NormalCombatPotionRequirement.Any, ModelKeySetFilter.Empty, null, null);
        SearchQuery Legacy(params NormalCombatRewardSearchCondition[] rows) => SearchQuery.Empty with { LegacyCombatRewardConstraints = rows };
        var rowA = Row(new([], [a], []));
        var rowB = Row(new([], [b], []));
        Expect(context, Legacy(rowA, rowA), seed, true, "duplicate existential rows may reuse one battle");
        Expect(context, Legacy(rowA, rowB), seed, true, "separate rows can use separate battles");
        Expect(context, Legacy(Row(new([], [a, b], []))), seed, false, "one All row cannot splice two battles");
        Expect(context, Legacy(Row(new([a, b], [], [a]))), seed, true, "Any plus Ban chooses the other battle");
        Expect(context, Legacy(Row(new([a, a, b, b], [b, b], [a, a]))), seed, true, "set duplicates are idempotent");
        Expect(context, Legacy(Row(new([], [a], [b]))), seed, true, "Ban applies to the witnessing battle, not the full window");

        var duplicate = SearchQuery.Empty with { CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [a, a, null]) };
        Expect(context, duplicate, seed, false, "two typed copies require distinct battles");
        var distinct = duplicate with { CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [a, b, null]) };
        CheckCombatAssignmentFiltering(context, duplicate, distinct, probe, seed);
        Expect(context, distinct,
            seed, true, "two distinct battle witnesses satisfy typed slots");

        var six = NormalCombatRewardSequencePredictor.PredictFromRootHash(Beta111Profile.Instance, Input(seed).RootHash, seed,
            0, context.Ascension, probe.Facts!.Neow!.Choices,
            probe.Authority.EffectAuthority, probe.Authority.WorldAuthority,
            new(NormalCombatRewardProjectionScope.SearchExact, NormalCombatRewardRouteSelectionMode.ProvablyNeutralRealRoutes) { BattleCount = 6 });
        Check(six.Routes.Count > 0 && six.Routes.All(r => r.Status == SeedDomainEvaluationStatus.Evaluated && r.Battles.Count == 6),
            "six-battle source projection is complete");
        var potions = six.Routes[0].Battles.Select(battle => battle.Potion.Generated
            ? new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.DropSpecific, battle.Potion.PotionKey)
            : new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.NoDrop, null)).ToArray();
        var independent = SearchQuery.Empty with {
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [unique[2], unique[0], unique[1]]),
            CombatPotionRewards = new(6, CombatRewardSequenceOrderMode.Unordered, potions)
        };
        Check(potions.Select(p => (p.Requirement, p.PotionKey)).Distinct().Count() > 1, "potion permutation control is nontrivial");
        Expect(context, independent, seed, true, "card and potion sequences retain their separate three/six-battle windows");
        Expect(context, independent with { CombatCardRewards = independent.CombatCardRewards! with { OrderMode = CombatRewardSequenceOrderMode.Ordered } },
            seed, false, "ordered card control rejects the rotated targets");
        var latePotion = six.Routes[0].Battles.Skip(3).First(battle => battle.Potion.Generated).Potion.PotionKey;
        Check(battles.All(battle => !battle.Potion.Generated), "first three battles cannot witness the late potion");
        Expect(context, SearchQuery.Empty with {
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [a, null, null]),
            CombatPotionRewards = new(6, CombatRewardSequenceOrderMode.Unordered,
                [new(CombatPotionSlotRequirement.DropSpecific, latePotion), .. Enumerable.Repeat(new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.Neutral, null), 5)])
        }, seed, true, "card and potion first targets require different battle witnesses");
        var lateCard = six.Routes[0].Battles.Skip(3).SelectMany(battle => battle.Cards).Select(card => card.CardKey)
            .First(key => cards.All(set => !set.Contains(key)));
        var narrowCard = independent with { CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [lateCard, null, null]) };
        Expect(context, narrowCard, seed, false, "six-battle potion window cannot widen the card window");
        Expect(context, narrowCard with { CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Unordered, [lateCard, null, null, null, null, null]) },
            seed, true, "late card becomes valid only when its own window widens");
        Console.WriteLine($"COMBINATION_COMBAT seed={seed};singleBattleCards={string.Join(',', unique)};completePositiveMatching=true;distinctBattlesAndDomainWindows=true");
    }

    private static void CheckCombatAssignmentFiltering(SearchContext context, SearchQuery duplicate,
        SearchQuery distinct, ProductionExactSearchResult probe, string seed)
    {
        // Only compare rejection on a real neutral opening. Without a pinned
        // opening C may conservatively pass a numeric mismatch to Exact.
        var route = probe.Facts!.CombatRewards!.Routes[0].RepresentativeContinuation;
        Check(OpeningRewardNeutralityClassifier.Classify(route) == OpeningRewardNeutrality.ProvablyNeutral,
            "the assignment comparison has a neutral opening witness");
        var pinnedDuplicate = duplicate with { OpeningRoute = new(route.Route.RootRelicKey) };
        var pinnedDistinct = distinct with { OpeningRoute = pinnedDuplicate.OpeningRoute };
        var root = Input(seed).RootHash;
        Check(!new CombatRewardReplay(Compile(context, pinnedDuplicate, seed).Model).Matches(root),
            "on the pinned opening C rejects reuse of one battle for two slots");
        Expect(context, pinnedDuplicate, seed, false, "Exact rejects that same pinned assignment");
        Check(new CombatRewardReplay(Compile(context, pinnedDistinct, seed).Model).Matches(root),
            "on the same opening C keeps two distinct battle witnesses");
        Expect(context, pinnedDistinct, seed, true, "Exact confirms that same pinned assignment");
    }
    private static void CheckCpuFamilies(SearchContext context, SearchQuery query, string seed, string[] expectedFamilies)
    {
        var request = Compile(context, query, seed);
        var families = FamilyExecutionCoordinator.CreateRegisteredFamilies(request, false);
        var execution = new FilterRuntimeServices(requiresGpu: false, failOnPhysicalRecovery: true);
        var handles = families.Select(body => body.CreateExecution!(body, execution)).ToArray();
        try
        {
            Check(expectedFamilies.All(id => families.Any(f => f.FamilyId == id)), "required CPU families are registered");
            Check(VisibleSeedCandidateCodec.TryParseOrdinal(Beta111Profile.Instance, seed, out ulong ordinal, out _, out _), "fixed seed ordinal");
            var batch = new SearchBatch(ordinal, 1);
            foreach (var handle in handles)
            {
                var family = handle.Body;
                Check(!family.ConditionPerformance.UsesGpu, "CPU-only regression execution");
                var result = handle.FilterAsync(execution, FamilyCandidateSet.Dense(batch), default).AsTask().GetAwaiter().GetResult();
                Check(result.EnumerateLogicalOrdinals().SequenceEqual(new[] { 0UL }),
                    family.FamilyId + " retains the fixed root");
            }
        }
        finally
        {
            foreach (var handle in handles) handle.DisposeAsync(execution).AsTask().GetAwaiter().GetResult();
            execution.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
    // Fresh native Ironclad A10 runs. Tablet generates three cards before
    // skipping. The first ordinary battle then drops nothing / Flex Potion.
    private static void CheckFixedCompanion()
    {
        const string hit = "000000001VBA", miss = "000000000236";
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var tablet = BaseGameModelKeys.Relics.HeftyTablet;
        var hammer = new ModelKey("CARD", "BLUDGEON");
        var ordered = CombatRewardSequenceOrderMode.Ordered;
        static SearchQuery Implied(SearchQuery query) => query with { OpeningRoute = null, OpeningRouteRelicRequirement = null };
        SearchQuery Pair(ModelKey other, ModelKey card) => SearchQuery.Empty with
        {
            OpeningRoute = new(Bones), OpeningRouteRelicRequirement = new(Bones, [leafy, other]),
            TransformationAggregate = new(TransformationOpening.BonesLeafyOther, TransformationPickupOrder.Any,
                false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [card]) { CompanionRelic = other }
        };
        var aggregate = Pair(tablet, hammer) with
        {
            CombatPotionRewards = new(1, ordered, [new(CombatPotionSlotRequirement.NoDrop, null)])
        };
        var local = aggregate with
        {
            TransformationAggregate = null,
            StructuredOpeningEffects = [new(leafy, NeowStructuredConditionKind.ExactUnorderedPair,
                NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [hammer], AllowDuplicateOutputs: true)]
        };
        foreach (string version in new[] { "0.114.0", "0.115.0" })
        {
            if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
            var authority = data.Solo(BaseGameModelKeys.Characters.Ironclad, 10);
            var context = new SearchContext(authority.ProfileId, authority.Character.CharacterKey, 10, authority,
                new(version, version, "beta", "fixed-companion", true, ""), SearchEvaluationAssumptions.BroadDefault);
            foreach (var order in new[] { TransformationPickupOrder.Any, TransformationPickupOrder.LeafyThenCompanion,
                         TransformationPickupOrder.CompanionThenLeafy })
            {
                bool both = order == TransformationPickupOrder.Any;
                ModelKey[] pair = order == TransformationPickupOrder.CompanionThenLeafy ? [tablet, leafy] : [leafy, tablet];
                var route = new OpeningRouteRelicRequirement(Bones, pair, both ? BonesRouteOrderMode.AnyOrder : BonesRouteOrderMode.ExactOrder);
                var q = aggregate with { OpeningRouteRelicRequirement = route,
                    TransformationAggregate = aggregate.TransformationAggregate! with { PickupOrder = order } };
                var a = Exact(context, q, hit);
                var b = Exact(context, local with { OpeningRouteRelicRequirement = route }, hit);
                Check(a.IsMatch && b.IsMatch && a.Evaluation.Witnesses.Count == (both ? 2 : 1) &&
                    a.Evaluation.Witnesses.All(w => (both || w.AcquisitionOrder.SequenceEqual(pair)) &&
                        w.MatchedConditions.Contains("transformation-aggregate") && w.MatchedBattleOrdinal == 1 &&
                        w.MatchedConditions.Contains("combat-potion-reward-slot-1") &&
                        w.RewardContinuationFingerprint.Length > 0 && b.Evaluation.Witnesses.Any(other =>
                            other.AcquisitionOrder.SequenceEqual(w.AcquisitionOrder) && other.OpeningRouteId == w.OpeningRouteId &&
                            other.RewardContinuationFingerprint == w.RewardContinuationFingerprint) &&
                        a.Evaluation.Evidence.Any(e => e.Code == "TransformationAggregateMatched" &&
                            e.AcquisitionOrder!.SequenceEqual(w.AcquisitionOrder) && e.OutcomeId == "CARD:BULLY,CARD:BLUDGEON")),
                    $"Both forms need the same Tablet continuation {version} {order} {a.FailureCode}");
                CheckCpuFamilies(context, q, hit, ["T.TransformationAggregate", "C.CombatReward"]);
                var canonical = SearchCompiler.Compile(q, context).SemanticFingerprint;
                foreach (var reduced in new[] { Implied(q), q with { OpeningRouteRelicRequirement = null },
                             q with { OpeningRouteRelicRequirement = new(Bones, [leafy]) },
                             q with { TransformationAggregate = aggregate.TransformationAggregate },
                             q with { OpeningRouteRelicRequirement = new(Bones, [leafy, tablet]) } })
                    Check(SearchCompiler.Compile(reduced, context).SemanticFingerprint == canonical,
                        $"One declaration fixes the pair and order for every consumer {version} {order}");
                Expect(context, Implied(q), hit, true, "The transform commits to taking Tablet without a duplicate route");
                Expect(context, Implied(q), miss, false, "A missing outer declaration must not permit a different route");
                CheckCpuFamilies(context, Implied(q), hit, ["T.TransformationAggregate", "C.CombatReward"]);
                Expect(context, q, miss, false, "Tablet advances Rewards before the potion roll");
                var drop = q with { CombatPotionRewards = new(1, ordered, [new(CombatPotionSlotRequirement.DropAny, null)]) };
                Expect(context, drop, hit, false, "No potion after skipping Tablet");
                Expect(context, drop, miss, true, "Potion after skipping Tablet");
            }

            // Both offer Anger after battle. Only 2150 transforms into one.
            var anger = new ModelKey("CARD", "ANGER");
            var sameCard = Pair(tablet, anger) with { CombatCardRewards = new(1, ordered, [anger]) };
            Expect(context, sameCard, "000000000933", false, "An offered card does not count as a transformation");
            Expect(context, sameCard, "000000002150", true, "The same card may occur independently in both streams");
            CheckCpuFamilies(context, sameCard, "000000002150", ["T.TransformationAggregate", "C.CombatReward"]);
            Expect(context, sameCard with { TransformationAggregate = sameCard.TransformationAggregate! with
                { TargetMultiset = [anger, anger] } }, "000000002150", false, "Never add a battle card to a transform multiset");

            var joint = Pair(tablet, hammer) with
            {
                CombatCardRewards = new(1, ordered, [new("CARD", "BURNING_PACT")]),
                RelicShopSequenceConditions = [new(1, ordered, [new("RELIC", "DRAGON_FRUIT")])]
            };
            Expect(context, joint, miss, true, "Transform, first battle and first shop relic");
            Expect(context, Implied(joint), miss, true, "One commitment reaches both battle and shop");
            CheckCpuFamilies(context, joint, miss, ["T.TransformationAggregate", "C.CombatReward", "R.Relic"]);
            Expect(context, joint with { CombatCardExclusion = new(1, [new("CARD", "MOLTEN_FIST")]) },
                miss, false, "The same battle must also pass exclusions");
        }
    }
}
