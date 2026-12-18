using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static partial class CombinationRegressionChecks
{
    // Forced pairs and damaged captures isolate the point at which an
    // observation is lost. They do not assert vanilla eligibility.
    private static void CheckOpeningFacts(SearchContext captured)
    {
        const string seed = "0000000001FA";
        var coffer = BaseGameModelKeys.Relics.LostCoffer;
        var tablet = BaseGameModelKeys.Relics.HeftyTablet;
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var effects = captured.Authority.EffectAuthority!;
        SearchContext With(NeowEffectAuthoritySnapshot snapshot) =>
            captured with { Authority = captured.Authority.WithEffectAuthority(snapshot) };
        SearchQuery Ordered(ModelKey first, ModelKey second) => SearchQuery.Empty with
        {
            OpeningRoute = new(Bones),
            OpeningRouteRelicRequirement = new(Bones, [first, second], BonesRouteOrderMode.ExactOrder)
        };
        NeowStructuredEffectSearchCondition Offer(ModelKey source, ModelKey target) =>
            new(source, NeowStructuredConditionKind.ExactSingle, NeowStructuredEffectScope.SelectableOfferGroups,
                target.Category == "POTION" ? NeowStructuredOutputKind.Potion : NeowStructuredOutputKind.Card, [target]);
        void Pending(SearchContext context, SearchQuery query, string reason)
        {
            var result = Exact(context, query, seed);
            Check(result.Evaluation.Disposition == SearchDisposition.Unknown, $"{reason} {result.Evaluation.Disposition} {result.FailureCode}");
            CheckCpuFamilies(context, query, seed, []);
        }

        var full = With(effects with { BonesEligibleRelics = [coffer, tablet] });
        var broken = With(full.Authority.EffectAuthority! with { PotionPool = null, PotionPoolExact = false });
        var order = Ordered(coffer, tablet);
        var projection = new NeowEffectProjectionEngine(Beta111Profile.Instance, "opening.facts", seed, full.Authority).Project(Bones);
        var route = projection.BonesOutcome!.OriginalRoutes.Single(r => r.AcquisitionOrder[0] == coffer);
        ModelKey[] Outputs(ModelKey relic, PredictedEffectKind kind) => route.RelicScopedResults.Single(r => r.SourceRelicKey == relic)
            .EffectGroups.Where(g => g.SelectionPolicy != EffectSelectionPolicy.NoPlayerChoice)
            .SelectMany(g => g.OrderedItems).Where(e => e.Kind == kind).Select(e => e.TargetKey!.Value).ToArray();
        var cards = Outputs(coffer, PredictedEffectKind.AddCard);
        Check(cards.Length == 3, "Coffer generated its three cards before the potion");
        var card = order with { StructuredOpeningEffects = [Offer(coffer, cards[0])] };
        Expect(full, card, seed, true, "Coffer full projection");
        Expect(broken, card, seed, true, "Coffer cards survive missing later potion");
        CheckCpuFamilies(broken, card, seed, []);
        var absent = effects.CharacterRewardPool!.First(c => !cards.Contains(c.CardKey)).CardKey;
        Expect(broken, order with { StructuredOpeningEffects = [Offer(coffer, absent)] }, seed, false,
            "A missing potion cannot conceal a Coffer card mismatch");
        Pending(broken, order with { StructuredOpeningEffects = [Offer(coffer, Outputs(coffer, PredictedEffectKind.AddPotion).Single())] },
            "Coffer potion unavailable");
        var potion = Offer(coffer, Outputs(coffer, PredictedEffectKind.AddPotion).Single());
        var wrongCard = Offer(coffer, absent);
        var battle = new CombatPotionRewardSequenceSearchCondition(1, CombatRewardSequenceOrderMode.Ordered,
            [new(CombatPotionSlotRequirement.NoDrop, null)]);
        foreach (var conditions in new[] { new[] { potion, wrongCard }, new[] { wrongCard, potion } })
            Expect(broken, order with { StructuredOpeningEffects = conditions, CombatPotionRewards = battle },
                seed, false, "A missing later potion and combat cursor cannot hide an earlier card mismatch");
        Pending(broken, card with { CombatPotionRewards = battle }, "The missing potion blocks a copied post-offer reward cursor");
        var tabletTarget = Outputs(tablet, PredictedEffectKind.AddCard).First();
        Pending(broken, order with { StructuredOpeningEffects = [Offer(tablet, tabletTarget)] },
            "Tablet cannot start from the pre-potion cursor");
        Pending(With(full.Authority.EffectAuthority! with { CharacterRewardPool = null, CharacterRewardPoolExact = false }),
            Ordered(tablet, coffer) with { StructuredOpeningEffects = [Offer(tablet, tabletTarget)] },
            "Injury is independent of the missing Tablet offer");

        var limited = With(effects with { BranchBudget = 0 });
        var pair = Ordered(leafy, Leaf);
        var noBag = new Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>(() => throw new InvalidOperationException("Unused bag"));
        var control = Compile(captured, pair, seed);
        Check(SearchAuthorityProjector.TryProjectForRootHash(control.Model, Input(seed).RootHash, seed,
            out var authority, out _, out _, out var deferred, noBag) && deferred == noBag,
            "The opening decides whether the bag is needed");
        var generated = new NeowEffectProjectionEngine(Beta111Profile.Instance, "opening.facts", seed, authority)
            .Project(Bones, null, noBag);
        Check(!noBag.IsValueCreated && generated.BonesOutcome?.OriginalRoutes.Count == 2,
            "Neither real order consumes a bag without a Capsule");
        var initial = new NeowEffectProjectionEngine(Beta111Profile.Instance, "opening.facts", seed, captured.Authority)
            .Project(Bones).BonesOutcome!.OriginalRoutes.Single(r => r.AcquisitionOrder[0] == leafy);
        var targets = initial.RelicScopedResults.SelectMany(r => r.EffectGroups).SelectMany(g => g.OrderedItems)
            .Where(e => e.Kind == PredictedEffectKind.TransformCard).Select(e => e.TargetKey!.Value).ToArray();
        var aggregate = pair with { TransformationAggregate = new(TransformationOpening.BonesLeafyNewLeaf,
            TransformationPickupOrder.LeafyThenNewLeaf, false, false, false,
            TransformationAggregatePredicate.ContainsMultiset, 0, targets) };
        Check(targets.Length == 3, "Both real transform pickups generated their cards");
        Expect(limited, aggregate, seed, true, "A missing branch does not remove a known order or its independently replayable draws");
        CheckCpuFamilies(limited, aggregate, seed, []);
        var actual = Exact(captured, aggregate, seed);
        Check(actual.IsMatch, "The ordered opening supplies the aggregate witness");
        // A later reader has the exact generated cards but no duplicate pool
        // or candidate list. It may confirm identities, never invent rarity.
        var model = Compile(captured, aggregate, seed).Model;
        var detached = With(effects with { TransformPool = null, BonesEligibleRelics = null });
        var reader = model with { CompiledSearch = model.CompiledSearch with { Context = detached } };
        var root = Input(seed).RootHash;
        Check(TransformationAggregateValidator.Evaluate(reader, root, detached.Authority).Disposition == SearchDisposition.Unknown &&
            TransformationAggregateValidator.Evaluate(reader, root, detached.Authority,
                openingChoices: actual.Facts!.Neow!.Choices).Disposition == SearchDisposition.Match,
            "The observed pair and same-order transform cards suffice without rerolling");
        var rare = reader with { Evaluation = reader.Evaluation with { TransformationAggregate =
            aggregate.TransformationAggregate! with { Predicate = TransformationAggregatePredicate.RareCountAtLeast,
                MinimumRareCount = 1, TargetMultiset = [] } } };
        Check(TransformationAggregateValidator.Evaluate(rare, root, detached.Authority,
            openingChoices: actual.Facts!.Neow!.Choices).Disposition == SearchDisposition.Unknown,
            "An identity alone does not establish rarity");
        var unknown = pair with { LegacyNeow = SearchQuery.Empty.LegacyNeow with {
            RequiredFinalCurse = initial.SharedContinuation.FinalCurseKey!.Value } };
        Expect(captured, unknown, seed, true, "The control really has the requested final curse");
        var wrong = unknown with { OpeningRouteRelicRequirement = new(Bones, [leafy, tablet]) };
        foreach (var context in new[] { limited, PartyContext(limited, 2) })
        {
            SearchQuery Request(SearchQuery q) => context.Party is null ? q : Table(2, (0, q));
            Expect(context, Request(pair), seed, true, "The ordered pair exists before resolving nested effects");
            if (context.Party is not null)
                Check(Exact(context, Request(pair), seed).Facts!.Party!.Transactions.Single().AcquisitionOrder!
                    .SequenceEqual([leafy, Leaf]), "The archived acquisition order never substitutes the Bones parent");
            CheckCpuFamilies(context, Request(pair), seed, []);
            Expect(context, Request(wrong), seed, false, "A known wrong partner contradicts even a pending effect");
            Pending(context, Request(unknown), "Exhausted branch budget cannot prove an unobserved effect");
        }
        var party = PartyContext(captured, 2);
        var keys = Choices(party, seed, 0, pair).Select(c => c.RelicKey).ToArray();
        var sibling = keys.First(k => k != Bones);
        var required = pair with { LegacyNeow = pair.LegacyNeow with { NeowRelics = new([], [sibling], []) } };
        Expect(party, Table(2, (0, pair with { NeowOfferWhitelist = new(keys) })), seed, true,
            "The full offer passes an exact whitelist");
        Expect(party, Table(2, (0, pair with { NeowOfferWhitelist =
            new(BaseGameModelKeys.Relics.AllNeow.Where(k => k != sibling).ToArray()) })), seed, false,
            "An unselected offer outside the whitelist still rejects the menu");
        Expect(party, Table(2, (0, required)), seed, true, "A selected route must retain the two unselected offers");
        CheckCpuFamilies(party, Table(2, (0, required)), seed, []);
        foreach (var q in new[] { pair, required })
        {
            var plan = Compile(party, Table(2, (0, q)), seed);
            var old = new SearchContinuationSnapshot(plan.Model.CompiledSearch.SemanticFingerprint, plan.SnapshotFingerprint, 42, [], [])
                { ContinuationFingerprint = SearchContinuationIdentity.For(plan.Model.CompiledSearch) };
            Check(SearchContinuationIdentity.UsesPreviousScanRules(old, plan) == (q == required) &&
                SearchContinuationIdentity.Matches(old, plan, SearchContinuationIdentity.For(plan)) == (q == pair),
                "Only the selected-seat menu correction invalidates its old scan");
        }
        Expect(party, Table(2, (0, pair with { LegacyNeow = pair.LegacyNeow with {
            NeowRelics = new([], [], [sibling]) } })), seed, false, "Banning an unselected offer still rejects the menu");
        var option = keys.First(PartyNeowAdmission.Options.Contains);
        var shared = party.Party!.World;
        var noBags = shared with { Beta109Generation = shared.Beta109Generation! with
            { PartyRelicBuckets = [], CapturedPartyRelicBagSourcesExact = false } };
        var players = party.Party.Players.Select(p => p.WithWorldAuthority(p.WorldAuthority! with
            { Beta109Generation = p.WorldAuthority!.Beta109Generation! with
                { PartyRelicBuckets = [], CapturedPartyRelicBagSourcesExact = false } })).ToArray();
        var legacyContext = party with { Authority = players[0], Party = new(players,
            party.Party.UnlockProvenance, noBags, party.Party.UnlockSources) };
        var legacy = Table(2) with { Players = [new(0, ModelKeySetFilter.Empty)
            { SelectedOption = new(option, PartyNeowIntent.PremiseOnly, []) }, new(1, ModelKeySetFilter.Empty)] };
        Expect(legacyContext, legacy, seed, true, "A saved non-Capsule transaction has no party bag dependency");
        var incomplete = players.ToArray();
        incomplete[0] = players[0].WithEffectAuthority(null);
        var missingPools = party with { Authority = incomplete[0], Party = new(incomplete,
            party.Party.UnlockProvenance, noBags, party.Party.UnlockSources) };
        Pending(missingPools, legacy, "Missing effect authority on a saved transaction remains unconfirmed");
    }
}
