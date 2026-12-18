using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;
using Ordinary = RolltheSpire2.Core.Identity.BaseGameModelKeys.OrdinaryRelics;
using Relics = RolltheSpire2.Core.Identity.BaseGameModelKeys.Relics;

internal static class NeowCapsuleNonCombatChecks
{
    internal static int Run()
    {
        const string version = "0.113.0";
        var hero = BaseGameModelKeys.Characters.Ironclad;
        var fixture = Beta110FastSearchFixtureAuthority.CreateBeta111(hero, 10, 0, 1, version);
        var effects = fixture.EffectAuthority!;
        var oldCoin = new NeowEffectRelicSnapshot(Ordinary.OldCoin, 0, EffectRelicRarity.Rare,
            NestedRelicEffectKind.UnknownHook, SourceAssembly: "sts2");
        var authority = fixture.WithEffectAuthority(effects with { SharedRelicPoolSource = [..effects.SharedRelicPoolSource!, oldCoin] });
        var curse = new NeowStructuredEffectSearchCondition(Relics.NeowsBones, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.FinalCurse, NeowStructuredOutputKind.Curse, [BaseGameModelKeys.Cards.Guilty]);
        var coin = new NeowStructuredEffectSearchCondition(Relics.SmallCapsule, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [Ordinary.OldCoin]);
        var query = SearchQuery.Empty with
        {
            OpeningRoute = new(Relics.NeowsBones),
            OpeningRouteRelicRequirement = new(Relics.NeowsBones, [Relics.LeafyPoultice, Relics.SmallCapsule]),
            StructuredOpeningEffects = [curse, coin]
        };
        SearchModel Model(SearchQuery request, RuntimeContextAuthoritySnapshot snapshot)
        {
            var context = SearchContextFactory.From(RuntimeProfileId.Beta111, hero, 10, snapshot,
                new(version, version, "beta", "Capsule fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
            var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(request, context), new("000000000000", 64, 1, 1));
            if (!prepared.Success) throw new InvalidDataException(prepared.Issue);
            return prepared.Plan!.Model;
        }

        NeowReplayPlan Compile(SearchQuery request, RuntimeContextAuthoritySnapshot snapshot) =>
            NeowReplayPlan.Compile(Model(request, snapshot), false);

        var modRelic = oldCoin with { RelicKey = new ModelKey("RELIC", "MOD_CAPSULE_TEST"), SourceAssembly = "ExampleMod",
            SourceModId = "example", NestedClassificationExact = false, UsesDefaultDropEligibility = true };
        var modAuthority = authority.WithEffectAuthority(effects with { SharedRelicPoolSource = [modRelic], CharacterRelicPoolSource = [] });
        var modWorld = fixture.WorldAuthority;
        if (modWorld?.Beta109Generation is { } generation)
            modWorld = modWorld with { Beta109Generation = generation with { NoUnknownHooksOrModifiers = false } };
        var modCapture = new RuntimeContextAuthoritySnapshot(fixture.Character, 10, 0, 1, true,
            fixture.VanillaNeowCatalogExact, fixture.AllCharacterCardPoolsUnlocked, fixture.UnlockedCommonCards,
            fixture.UnlockedUncommonCards, version, fixture.ProfileId, false, "example", "ExampleMod",
            SourceAuthority.ModdedRuntimeBestEffort, fixture.Completeness, fixture.ResolutionStatus,
            modAuthority.EffectAuthority! with { SourceAuthority = SourceAuthority.ModdedRuntimeBestEffort },
            modWorld, fixture.PredictionGameMode, fixture.PredictionGameModeAuthority,
            capturedNeowOffers: fixture.CapturedNeowOffers);
        var unbound = Compile(query with { StructuredOpeningEffects = [curse] }, modCapture);
        Check(NeowCapsuleNonCombatContinuation.AdvanceMask(unbound, Beta110FastRelicCatalog.SmallCapsule) == 3 &&
            NeowModernCapsuleObservation.Compile(Model(query, modCapture), unbound) is null,
            "mod capture bounds an unbound small capsule to zero or one without claiming the exact bag observation");
        var modKeyCondition = coin with { OutputKeys = [modRelic.RelicKey] };
        var modPlan = Compile(query with { StructuredOpeningEffects = [curse, modKeyCondition] }, modAuthority);
        Check(!HasRemainder(modPlan) && NeowCapsuleNonCombatContinuation.AdvanceMask(modPlan,
            Beta110FastRelicCatalog.SmallCapsule) == 1, "fully bound mod identity consumes zero with unaudited pickup hook");
        var direct = SearchQuery.Empty with { OpeningRoute = new(Relics.SmallCapsule), StructuredOpeningEffects = [modKeyCondition] };
        var good = Model(direct, modAuthority);
        var custom = Model(direct, modAuthority.WithEffectAuthority(effects with { SharedRelicPoolSource =
            [modRelic with { UsesDefaultDropEligibility = false }], CharacterRelicPoolSource = [] }));
        string witness = "";
        for (int i = 0; i < 256; i++)
        {
            string seed = i.ToString("D12");
            ulong hash = Beta111Profile.Instance.ComputeRootSeed(seed);
            if (!TrustedRootHashInput.TryBindCanonicalSeed(Beta111Profile.Instance, hash, seed, out var input, out var issue))
                throw new InvalidDataException(issue);
            if (ProductionExactSearchEvaluator.Evaluate(good, input).Evaluation.Disposition != SearchDisposition.Match) continue;
            var unresolved = ProductionExactSearchEvaluator.Evaluate(custom, input);
            Check(unresolved.Evaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported,
                $"a custom, unevaluated drop predicate keeps the production result unverified ({seed}: {unresolved.Evaluation.Disposition}, {unresolved.FailureCode}, {string.Join(",", unresolved.Evaluation.RouteRejections.Select(r => r.Reason))})");
            witness = seed;
            break;
        }
        Check(witness.Length > 0, "production Exact obtains a registered mod relic inheriting default eligibility");
        foreach (var relicKey in new[] { Ordinary.Whetstone, Ordinary.WarPaint })
        {
            var kind = relicKey == Ordinary.Whetstone ? NestedRelicEffectKind.Whetstone : NestedRelicEffectKind.WarPaint;
            var pickup = oldCoin with { RelicKey = relicKey, NestedEffectKind = kind };
            var only = authority.WithEffectAuthority(effects with { SharedRelicPoolSource = [pickup], CharacterRelicPoolSource = [] });
            NeowEffectProjection Project(bool declared) => new NeowEffectProjectionEngine(Beta111Profile.Instance, witness, 19, only)
            { AuthoredCapsuleEffects = declared ? null : new Dictionary<ModelKey, IReadOnlySet<ModelKey>>() }.Project(Relics.SmallCapsule);
            var full = Project(true);
            var limited = Project(false);
            var fullState = full.OpeningRewardContinuations?.Routes.Single().NonCombatGenerationState;
            var limitedState = limited.OpeningRewardContinuations?.Routes.Single().NonCombatGenerationState;
            Check(fullState?.CallCount == 1 && fullState == limitedState &&
                !limited.EffectGroups.SelectMany(g => g.OrderedItems).Any(item => item.Kind == PredictedEffectKind.UpgradeCard),
                "actual modern upgrade consumes exactly one player child seed with or without declared deck effects");
        }
        foreach (var rules in Enum.GetValues<RngSemanticProfileId>())
        {
            var reference = new Xoshiro256StarStar(19);
            var discarded = reference.Clone();
            foreach (int length in new[] { 0, 1, 8, 3, 70 })
            {
                reference.UnstableShuffle(Enumerable.Range(0, length).ToArray(), rules);
                discarded.ConsumeUnstableShuffle(length, rules);
                Check(reference.State == discarded.State && reference.CallCount == discarded.CallCount,
                    $"discarded relic bucket preserves parent RNG for {rules} and {length} entries");
            }
        }
        var common = modRelic with { Rarity = EffectRelicRarity.Common };
        List<NeowEffectRelicSnapshot> Duplicates(NeowEffectRelicSnapshot relic) =>
            NeowRewardGenerator.BuildOrderedRelicBag(Beta111Profile.Instance, 19, [relic], [relic],
                RngSemanticProfileId.Modern113).ToList();
        var branch = new RolltheSpire2.Core.Effects.Shadow.NeowEffectWorkingState(effects, null,
            Duplicates(common with { ModStackable = true }), NeowEffectRngContext.CreateFromRootHash(Beta111Profile.Instance, 19, 0));
        string before = branch.RelicBagDescriptor;
        var sibling = branch.Clone();
        Check(branch.PullRelic(EffectRelicRarity.Common, _ => true) is not null && branch.RelicBagDescriptor != before &&
            sibling.RelicBagDescriptor == before && sibling.PullRelic(EffectRelicRarity.Common, _ => true) is not null &&
            sibling.RelicBagDescriptor == branch.RelicBagDescriptor,
            "forks preserve their private bag removals and their observable bag fingerprints");
        foreach (bool? stackable in new bool?[] { false, true, null })
        {
            var repeated = Duplicates(common with { ModStackable = stackable });
            Check(repeated.Count == 2, "modern personal bag retains both source positions through shuffling");
            var first = NeowRewardGenerator.PullRelicWithFallback(repeated, EffectRelicRarity.Common, _ => true);
            var second = NeowRewardGenerator.PullRelicWithFallback(repeated, EffectRelicRarity.Common, _ => true);
            Check(first?.RelicKey == common.RelicKey &&
                (stackable == true ? second?.RelicKey == common.RelicKey :
                    stackable == false ? second?.RelicKey == Ordinary.Circlet : second is null),
                "repeated mod identity respects actual pickup stackability; absent evidence only blocks the next copy");
        }
        Console.WriteLine($"CapsuleModDefaultProductionExact={witness};customPredicate=unverified");
        var complete = Compile(query, authority);
        var unspecified = Compile(query with { StructuredOpeningEffects = [curse] }, authority);
        var upgrade = Compile(query with { StructuredOpeningEffects = [curse, coin with { OutputKeys = [Ordinary.Whetstone] }] }, authority);
        var missingSources = authority.WithEffectAuthority(authority.EffectAuthority! with { RelicBagSourcePoolsExact = false });
        var incomplete = Compile(query, missingSources);
        Check(incomplete.FilterRemainders.Contains("N.Neow:CapsuleNonCombatContinuation"), "missing bag authority retains its original warning");
        Check(!HasRemainder(complete), "complete Old Coin binding");
        Check(HasRemainder(unspecified) && !HasRemainder(upgrade) && HasRemainder(incomplete),
            "unbound contents have bounded advances; an exact upgrade binding has precisely one");

        var leafyResult = new NeowStructuredEffectSearchCondition(Relics.LeafyPoultice,
            NeowStructuredConditionKind.ExactUnorderedPair, NeowStructuredEffectScope.TransformResults,
            NeowStructuredOutputKind.Card, [new ModelKey("CARD", "BENCH_CHARACTER_0"), new ModelKey("CARD", "BENCH_CHARACTER_1")]);
        var leafyQuery = query with { StructuredOpeningEffects = [curse, coin, leafyResult] };
        var leafyCoin = Compile(leafyQuery, authority);
        var leafyUnknown = Compile(leafyQuery with { StructuredOpeningEffects = [curse, leafyResult] }, authority);
        var leafyUpgrade = Compile(leafyQuery with { StructuredOpeningEffects = [curse, leafyResult,
            coin with { OutputKeys = [Ordinary.Whetstone] }] }, authority);
        var leafyMissing = Compile(leafyQuery, missingSources);
        Check(leafyCoin.LeafyBonesInitialTransformInvariant, "Old Coin preserves Leafy inputs in both orders");
        Check(!leafyUnknown.LeafyBonesInitialTransformInvariant && !leafyUpgrade.LeafyBonesInitialTransformInvariant &&
            !leafyMissing.LeafyBonesInitialTransformInvariant, "unproved capsule contents cannot hoist Leafy");
        foreach (var order in new[] { new[] { Relics.LeafyPoultice, Relics.SmallCapsule },
                     new[] { Relics.SmallCapsule, Relics.LeafyPoultice } })
        {
            var ordered = leafyQuery with { OpeningRouteRelicRequirement =
                new(Relics.NeowsBones, order, BonesRouteOrderMode.ExactOrder) };
            Check(Compile(ordered, authority).LeafyBonesInitialTransformInvariant,
                "fully bound exact order preserves Leafy inputs");
        }

        byte leafy = Beta110FastRelicCatalog.LeafyPoultice, small = Beta110FastRelicCatalog.SmallCapsule;
        var bounded = unspecified with { SmallCapsuleNonCombatAdvances = 3, First = small, Second = leafy };
        Check(NeowCapsuleNonCombatContinuation.DescribeRemainder(bounded) == NeowCapsuleNonCombatContinuation.BoundedRemainder,
            "multiple known arrivals defer the actual pickup to Exact");
        var partial = bounded with { SmallCapsuleNonCombatAdvances = 0, CapsulesWithKnownZeroNonCombatAdvance = 0 };
        Check(NeowCapsuleNonCombatContinuation.DescribeRemainder(partial) == NeowCapsuleNonCombatContinuation.Remainder,
            "missing bag authority remains a distinct cause");
        string planned = "N.Neow:" + NeowCapsuleNonCombatContinuation.BoundedRemainder;
        string missing = "N.Neow:" + NeowCapsuleNonCombatContinuation.Remainder;
        var allocation = new FamilyExecutionPlan("capsule", "", default, [], null, [], []) { FilterRemainders = [planned, missing] };
        Check(FamilyExecutionCoordinator.FilterWarningRemainders(allocation).SequenceEqual([missing]) &&
            FamilyExecutionCoordinator.FilterWarningRemainders(allocation with { FinalValidationSkipped = true })
                .SequenceEqual([planned, missing]), "warn for missing input and every skipped final duty");

        int rejected = 0;
        for (ulong root = 0; root < 64; root++)
        {
            var rng = NeowFamilyReplay.NonCombatRng(root, complete);
            var pool = complete.Authority.EffectCatalog.GeneratedCurseIds;
            bool expected = pool[rng.NextInt(pool.Length)] == complete.RequiredFinalCurseIds.Single();
            Check(NeowFamilyReplay.Route(root, complete, leafy, small, default) == expected &&
                NeowFamilyReplay.Route(root, complete, small, leafy, default) == expected, "both acquisition orders");
            bool withUpgrade = pool[rng.NextInt(pool.Length)] == complete.RequiredFinalCurseIds.Single();
            Check(NeowFamilyReplay.Route(root, upgrade, leafy, small, default) == withUpgrade,
                "a bound upgrade advances the final curse by one player draw");
            Check(NeowFamilyReplay.Route(root, unspecified, leafy, small, default) == (expected || withUpgrade),
                "unbound contents retain either actual advance without weakening known exclusions");
            if (!expected) rejected++;
        }
        Check(rejected is > 0 and < 64, "fixture distinguishes retained and rejected candidates");
        Console.WriteLine($"CAPSULE_NONCOMBAT_CONTINUATION_PASS rejected={rejected}/64");
        return 0;

        static bool HasRemainder(NeowReplayPlan plan) => plan.FilterRemainders.Any(r => r is "N.Neow:CapsuleNonCombatContinuation" or "N.Neow:CapsuleNonCombatContinuation:ProductionExactOnly");
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException("CapsuleNonCombatContinuation: " + reason);
        }
    }
}
