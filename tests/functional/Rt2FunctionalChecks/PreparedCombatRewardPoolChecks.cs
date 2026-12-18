using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static class PreparedCombatRewardPoolChecks
{
    internal static int Run(int count = 32)
    {
        int checks = 0, projectedRoutes = 0;
        void Check(bool ok, string reason)
        { checks++; if (!ok) throw new InvalidOperationException("PreparedRewardPools:" + reason); }
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        var source = context.Authority.EffectAuthority!;
        var world = context.Authority.WorldAuthority;
        var profile = RuntimeProfileRegistry.Select(context.Detection);
        foreach (var id in Enum.GetValues<RuntimeProfileId>().Distinct().Append((RuntimeProfileId)999))
        {
            Check(OpeningCombatRewardImpactAdapterRegistry.BuildImpactFingerprint(id, []) ==
                OpeningCombatRewardImpactAdapterRegistry.BuildImpactFingerprint(id, [default]),
                "empty and all-invalid impact sources give the same profile-specific neutral fingerprint");
        }
        CheckRewardPrefix(context, Check);
        CheckFirstDrop(context, Check);
        string? old = Environment.GetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS");
        try
        {
            var card = source.CharacterRewardPool!.First(c => c.IsUnlockedInCapturedPool && !c.IsMultiplayerOnly &&
                c.Rarity == EffectCardRarity.Common).CardKey;
            var query = SearchQuery.Empty with { CombatCardRewards = new(1,
                CombatRewardSequenceOrderMode.Ordered, [card]) };
            PreparedSearch Compile(string? mode)
            {
                Environment.SetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS", mode);
                return SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
                    new("000000000000", 65536, 30, 1)).Plan
                    ?? throw new InvalidOperationException("PreparedRewardPools.Compile");
            }
            var off = Compile("off");
            var on = Compile("on");
            var defaultPlan = Compile(null);
            var offOwner = off.Model.RewardPoolPreparation!;
            var onOwner = on.Model.RewardPoolPreparation!;
            var pools = onOwner.Pools ?? throw new InvalidOperationException("PreparedRewardPools.SourceNotApplicable");
            Check(!offOwner.Enabled && offOwner.Pools is null && offOwner.Capture().PreparationAttempts == 0,
                "off captures the switch without fixed-pool preparation");
            Check(onOwner.Enabled && onOwner.Capture().PreparationAttempts == 1 && onOwner.Capture().PreparedCount == 1,
                "on prepares the compiled request exactly once");
            Check(defaultPlan.Model.RewardPoolPreparation is { Enabled: true, Pools: not null } &&
                defaultPlan.Model.RewardPoolPreparation.Capture().PreparationAttempts == 1,
                "the production default prepares eligible fixed pools without an environment switch");
            Environment.SetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS", "off");
            Check(onOwner.Enabled && !offOwner.Enabled, "already compiled requests do not reread the comparison environment");
            var fp64Free = FamilyExecutionCoordinator.CreateRegisteredFamilies(on, true, false);
            Check(fp64Free.Any(f => f.FamilyId == "C.CombatReward") &&
                fp64Free.All(f => (f.GpuNumericRequirements & GpuNumericRequirements.Float64) == 0) &&
                ReferenceEquals(on.Model.RewardPoolPreparation?.Pools, pools),
                "Core fixed-pool preparation is independent of NativeFloat64 and retains the existing FP64-free C body");
            Check(on.SnapshotFingerprint == off.SnapshotFingerprint &&
                on.Model.Authority.EffectSnapshotFingerprint == off.Model.Authority.EffectSnapshotFingerprint,
                "fixed preparation does not rename the semantic or captured authority identity");
            Check(!ReferenceEquals(pools.OwnedAuthority.CharacterRewardPool, source.CharacterRewardPool) &&
                !ReferenceEquals(pools.OwnedAuthority.PotionPool, source.PotionPool), "raw captured pools are detached");
            bool readOnly = false;
            try { ((IList<NeowEffectCardSnapshot>)pools.Cards)[0] = pools.Cards[0]; }
            catch (NotSupportedException) { readOnly = true; }
            Check(readOnly, "prepared card pool rejects mutation");
            readOnly = false;
            try { ((IList<NeowEffectPotionSnapshot>)pools.OwnedAuthority.PotionPool!)[0] = pools.Potions[0]; }
            catch (NotSupportedException) { readOnly = true; }
            Check(readOnly, "owned source potion pool rejects mutation");
            Check(pools.IsCompatible(profile.ProfileId, pools.OwnedAuthority with { SnapshotFingerprint = "root-local-bag" }, world),
                "root-local authority projection may change unrelated bag identity while sharing owned pool references");
            Check(!pools.IsCompatible(profile.ProfileId, source, world) &&
                !pools.IsCompatible(RuntimeProfileId.Unsupported, pools.OwnedAuthority, world) &&
                !pools.IsCompatible(profile.ProfileId, pools.OwnedAuthority with {
                    CharacterRewardPool = pools.OwnedAuthority.CharacterRewardPool!.ToArray() }, world),
                "a fingerprint or equal contents alone cannot certify different pool ownership/profile");

            var offBefore = offOwner.Capture();
            var onBefore = onOwner.Capture();
            for (ulong i = 0; i < (ulong)Math.Max(1, count); i++)
            {
                string seed = VisibleSeedCandidateCodec.FormatOrdinal(profile, i + 1);
                var input = TrustedRootHashInput.FromCanonicalSeed(profile, seed);
                SeedPredictionRequest Prediction(PreparedSearch plan)
                {
                    Check(SeedPredictionRequest.TryCreateFromRootHash(input, plan.Model.Authority.Character, plan.Model.Ascension,
                        1, 0, plan.Model.Authority, plan.Model.Evaluation.AncientOptionConditions,
                        SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards,
                        10, false, out var request, out _), "real copied-data prediction request is valid");
                    request!.RewardPoolPreparation = plan.Model.RewardPoolPreparation;
                    var copy = request.WithComplexBonesDeckInteractions(false);
                    Check(ReferenceEquals(copy.RewardPoolPreparation, plan.Model.RewardPoolPreparation),
                        "request copies preserve the immutable compiled preparation owner");
                    return copy;
                }
                var a = RuntimeProfileRegistry.ObserveFromRootHash(off.Model.Detection, Prediction(off), input);
                var b = RuntimeProfileRegistry.ObserveFromRootHash(on.Model.Detection, Prediction(on), input);
                var baselineRewards = new[] { a.CombatRewards }.Where(r => r is not null).ToArray();
                var preparedRewards = new[] { b.CombatRewards }.Where(r => r is not null).ToArray();
                Check(baselineRewards.Length > 0 && JsonSerializer.Serialize(baselineRewards) == JsonSerializer.Serialize(preparedRewards),
                    "complete Core reward outputs, continuation, RNG counts and diagnostics remain identical");
                projectedRoutes += preparedRewards.Sum(r => r!.Routes.Count(route => route.Battles.Count > 0));
                if (i == 0)
                {
                    foreach (int poolSize in new[] { 2, 3 })
                    {
                        var narrow = source with { CharacterRewardPool = pools.Cards
                            .Where(card => card.Rarity == EffectCardRarity.Common).Take(poolSize).ToArray() };
                        var prep = new CombatRewardPoolPreparation(true);
                        prep.Prepare(profile.ProfileId, narrow, world);
                        NormalCombatRewardSequencePredictionResult Replay(NeowEffectAuthoritySnapshot authority,
                            CombatRewardPoolPreparation? owner) => NormalCombatRewardSequencePredictor.PredictFromRootHash(
                                profile, input.RootHash, seed, 0, context.Ascension, a.Neow!.Choices,
                                authority, world, NormalCombatRewardProjectionRequest.RichAnalysis, owner);
                        var narrowResult = Replay(prep.Pools!.OwnedAuthority, prep);
                        Check(JsonSerializer.Serialize(narrowResult) == JsonSerializer.Serialize(Replay(narrow, null)) &&
                            (poolSize == 2
                                ? narrowResult.Routes.Any(route => route.IssueCode.StartsWith("CardRewardPoolExhausted:"))
                                : narrowResult.Routes.Any(route => route.Battles.Any(battle =>
                                    battle.Cards.Select(card => card.CardKey).Distinct().Count() == 3))),
                            "one-rarity pools preserve source-order ranks, exclusions, fallback and exhaustion");
                    }
                }
                var exactA = ProductionExactSearchEvaluator.Evaluate(off.Model, input);
                var exactB = ProductionExactSearchEvaluator.Evaluate(on.Model, input);
                Check(exactA.FailureCode == exactB.FailureCode &&
                    JsonSerializer.Serialize(exactA.Evaluation) == JsonSerializer.Serialize(exactB.Evaluation),
                    "actual Production Exact disposition and full match/route evidence remain identical");
            }
            var offAfter = offOwner.Capture(); var onAfter = onOwner.Capture();
            Check(projectedRoutes > 0 && onAfter.PreparedHits > onBefore.PreparedHits &&
                onAfter.UnpreparedBuilds == 0 && onAfter.CompatibilityMisses == 0,
                "nonempty real reward routes actually use the prepared Core path");
            Check(offAfter.PredictionCalls - offBefore.PredictionCalls == onAfter.PredictionCalls - onBefore.PredictionCalls &&
                offAfter.UnpreparedBuilds - offBefore.UnpreparedBuilds == onAfter.PreparedHits - onBefore.PreparedHits &&
                offAfter.PreparedHits == 0 && onAfter.PreparationAttempts == 1,
                "same call boundary counts off repeated builds versus on fixed preparation/hits");

            var input0 = TrustedRootHashInput.FromCanonicalSeed(profile, VisibleSeedCandidateCodec.FormatOrdinal(profile, 1));
            NormalCombatRewardSequencePredictionResult Predict(NeowEffectAuthoritySnapshot? authority,
                CombatRewardPoolPreparation? preparation) => NormalCombatRewardSequencePredictor.PredictFromRootHash(
                    profile, input0.RootHash, input0.SeedIdentity, 0, context.Ascension, Array.Empty<NeowChoiceResult>(),
                    authority, world, NormalCombatRewardProjectionRequest.RichAnalysis, preparation);
            foreach (var invalid in new NeowEffectAuthoritySnapshot?[] { null,
                source with { CapturedProfileId = RuntimeProfileId.Unsupported },
                source with { CharacterRewardPool = null }, source with { PotionPool = null },
                source with { CharacterRewardPoolExact = false, CharacterRewardIdentityPoolExact = false },
                source with { RewardCardOptionsUnobserved = true },
                source with { CharacterRewardPool = source.CharacterRewardPool!.Concat([source.CharacterRewardPool![0]]).ToArray() } })
            {
                var rejectedPreparation = new CombatRewardPoolPreparation(true);
                rejectedPreparation.Prepare(profile.ProfileId, invalid, world);
                Check(rejectedPreparation.Pools is null &&
                    JsonSerializer.Serialize(Predict(invalid, null)) == JsonSerializer.Serialize(Predict(invalid, rejectedPreparation)),
                    "missing/invalid source preserves the original failure result and precedence");
            }
            var identityOnly = source with { CharacterRewardPoolExact = false, CharacterRewardIdentityPoolExact = true };
            var partial = new CombatRewardPoolPreparation(true);
            partial.Prepare(profile.ProfileId, identityOnly, world);
            Check(partial.Pools is { } prepared && prepared.Cards.Count == pools.Cards.Count &&
                !prepared.OwnedAuthority.CharacterRewardPoolExact &&
                JsonSerializer.Serialize(Predict(identityOnly, null)) == JsonSerializer.Serialize(Predict(prepared.OwnedAuthority, partial)),
                "identity-only inputs preserve order without claiming upgrade behavior");
            var repeat = pools.Potions.First();
            var weighted = source with { PotionPool = [.. source.PotionPool!, repeat with
                { PoolOrder = source.PotionPool!.Max(p => p.PoolOrder) + 1 }] };
            var weightedPreparation = new CombatRewardPoolPreparation(true);
            weightedPreparation.Prepare(profile.ProfileId, weighted, world);
            Check(weightedPreparation.Pools is { } weightedPools && weightedPools.Potions.Count == pools.Potions.Count + 1 &&
                weightedPools.Potions.Last().PotionKey == repeat.PotionKey && weightedPools.PotionPoolFingerprint != pools.PotionPoolFingerprint,
                "a second position of the same potion is retained, including in the fingerprint");
            var emptyPotions = source with { PotionPool = [] };
            var emptyPreparation = new CombatRewardPoolPreparation(true);
            emptyPreparation.Prepare(profile.ProfileId, emptyPotions, world);
            Check(emptyPreparation.Pools is { Potions.Count: 0 } emptyPools &&
                JsonSerializer.Serialize(Predict(emptyPotions, null)) ==
                JsonSerializer.Serialize(Predict(emptyPools.OwnedAuthority, emptyPreparation)),
                "A known empty potion pool can be prepared without changing the reward projection");
            var mismatched = new CombatRewardPoolPreparation(true);
            mismatched.Prepare(profile.ProfileId, source, world);
            Check(JsonSerializer.Serialize(Predict(source, null)) == JsonSerializer.Serialize(Predict(source, mismatched)) &&
                mismatched.Capture().CompatibilityMisses == 1 && mismatched.Capture().UnpreparedBuilds == 1,
                "unowned authority retains the original pool construction instead of consuming cached data");
            var fresh = Compile("on");
            Check(!ReferenceEquals(fresh.Model.RewardPoolPreparation, onOwner) &&
                fresh.Model.RewardPoolPreparation!.Capture().PredictionCalls == 0 &&
                fresh.Model.RewardPoolPreparation.Capture().PreparationAttempts == 1,
                "a new compiled request has its own bounded preparation lifetime");

            // Existing controlled slot fixture: this proves unchanged copied-
            // data Party execution, not a captured multiplayer speed claim.
            var party = (SearchContext)typeof(CombinationRegressionChecks).GetMethod("PartyContext",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, [context, 2, null, null])!;
            var tableQuery = SearchQuery.Empty with { Players = party.Party!.Players.Select(owner =>
                new PlayerOfferQuery(owner.PlayerSlotIndex, ModelKeySetFilter.Empty) { Conditions = query }).ToArray() };
            PreparedSearch CompileParty(string mode)
            {
                Environment.SetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS", mode);
                return SearchPreparationCompiler.Compile(SearchCompiler.Compile(tableQuery, party),
                    new("000000000000", 65536, 30, 1)).Plan
                    ?? throw new InvalidOperationException("PreparedRewardPools.PartyCompile");
            }
            var partyOff = CompileParty("off"); var partyOn = CompileParty("on");
            Check(partyOff.Model.RewardPoolPreparation is null && partyOn.Model.RewardPoolPreparation is null &&
                ReferenceEquals(partyOff.Model.Authority, partyOn.Model.Authority),
                "Party is outside preparation reuse while retaining its original captured authority");
            for (int slot = 0; slot < party.Party.Players.Count; slot++)
            {
                var childOff = SearchPreparationCompiler.ForPlayer(partyOff.Model, partyOff.Model.CompiledSearch.PlayerSearches[slot]);
                var childOn = SearchPreparationCompiler.ForPlayer(partyOn.Model, partyOn.Model.CompiledSearch.PlayerSearches[slot]);
                Check(childOn.Evaluation.RequiresNormalCombatRewardDomain && childOn.RewardPoolPreparation is null &&
                    childOff.RewardPoolPreparation is null && ReferenceEquals(childOn.Authority, childOff.Authority) &&
                    !childOn.ExactOptions.OpeningReuse && !childOff.ExactOptions.OpeningReuse &&
                    ReferenceEquals(childOn.Authority.EffectAuthority!.CharacterRewardPool,
                        party.Party.Players[slot].EffectAuthority!.CharacterRewardPool),
                    "ForPlayer keeps the original Party C pool/prediction path without per-candidate preparation");
            }
            foreach (bool float64 in new[] { false, true })
                Check(FamilyExecutionCoordinator.CreateRegisteredFamilies(partyOn, true, float64)
                    .Any(f => f.FamilyId == "C.CombatReward"),
                    "preparation's solo scope does not prohibit Party C registration with or without FP64");
            for (ulong i = 0; i < (ulong)Math.Clamp(count, 1, 4); i++)
            {
                var input = TrustedRootHashInput.FromCanonicalSeed(profile, VisibleSeedCandidateCodec.FormatOrdinal(profile, i + 1));
                var a = ProductionExactSearchEvaluator.Evaluate(partyOff.Model, input);
                var b = ProductionExactSearchEvaluator.Evaluate(partyOn.Model, input);
                Check(a.FailureCode == b.FailureCode && JsonSerializer.Serialize(a.Evaluation) == JsonSerializer.Serialize(b.Evaluation),
                    "Party original Exact predictions retain complete dispositions/evidence across the preparation switch");
            }
        }
        finally { Environment.SetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS", old); }
        Console.WriteLine($"PreparedCombatRewardPool checks={checks};projectedRoutes={projectedRoutes};PASS");
        return 0;
    }

    private static void CheckFirstDrop(SearchContext context, Action<bool, string> check)
    {
        var source = context.Authority.EffectAuthority!;
        var profile = RuntimeProfileRegistry.Select(context.Detection);
        for (ulong ordinal = 0; ordinal < 128; ordinal++)
        {
            string seed = VisibleSeedCandidateCodec.FormatOrdinal(profile, ordinal);
            var input = TrustedRootHashInput.FromCanonicalSeed(profile, seed);
            if (!SeedPredictionRequest.TryCreateFromRootHash(input, context.Authority.Character, context.Ascension, 1, 0,
                context.Authority, null, SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards,
                10, false, out var request, out _)) throw new InvalidOperationException("FirstDrop.Request");
            var original = RuntimeProfileRegistry.ObserveFromRootHash(context.Detection, request!, input);
            var route = original.CombatRewards!.Routes.FirstOrDefault(r => r.Battles.FirstOrDefault()?.Potion.PotionKey is not null &&
                r.EquivalentRoutes.Any(d => d.RootRelicKey != BaseGameModelKeys.Relics.NeowsBones));
            if (route is null) continue;
            var pinned = route.EquivalentRoutes.First(d => d.RootRelicKey != BaseGameModelKeys.Relics.NeowsBones).RootRelicKey;
            var scoped = context with { Authority = context.Authority.WithEffectAuthority(source with { PotionPoolExact = false }) };
            SearchQueryEvaluation Exact(SearchQuery query)
            {
                var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query with { OpeningRoute = new(pinned) },
                    scoped), new(seed, 1, 1, 1));
                return ProductionExactSearchEvaluator.Evaluate((prepared.Plan ?? throw new InvalidOperationException(prepared.Issue)).Model,
                    input).Evaluation;
            }
            var drop = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.DropAny, null);
            var none = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.NoDrop, null);
            var specific = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.DropSpecific, route.Battles[0].Potion.PotionKey);
            SearchQuery Potions(params CombatPotionRewardSlotSearchCondition[] slots) =>
                SearchQuery.Empty with { CombatPotionRewards = new(slots.Length, CombatRewardSequenceOrderMode.Ordered, slots) };
            var result = Exact(Potions(drop));
            check(result.Disposition == SearchDisposition.Match && result.Witnesses.Count > 0 &&
                Exact(Potions(none)).Disposition == SearchDisposition.NoMatch &&
                Exact(Potions(specific)).Disposition == SearchDisposition.Unknown &&
                Exact(Potions(drop, drop)).Disposition == SearchDisposition.Unknown,
                "An offered first-fight route retains its drop witness without identifying the bottle or continuing another fight");
            var key = route.Battles[0].Cards[0].CardKey;
            var cards = new ModelKeySetFilter([key], [], []);
            SearchQuery Combined(NormalCombatPotionRequirement potion, int? minGold = null) => SearchQuery.Empty with
            {
                LegacyCombatRewardConstraints = [new(1, cards, potion, ModelKeySetFilter.Empty, minGold, null)]
            };
            check(Exact(Combined(NormalCombatPotionRequirement.MustDrop)).Disposition == SearchDisposition.Unknown &&
                Exact(Combined(NormalCombatPotionRequirement.MustNotDrop)).Disposition == SearchDisposition.NoMatch &&
                Exact(Combined(NormalCombatPotionRequirement.MustDrop, route.Battles[0].Gold + 1)).Disposition == SearchDisposition.NoMatch &&
                Exact(SearchQuery.Empty with { CombatCardExclusion = new(1, [key]) }).Disposition == SearchDisposition.Unknown,
                "Missing cards cannot hide known gate/gold contradictions or prove their exclusion");
            Console.WriteLine($"PartialFirstDrop seed={seed};opening={pinned};gate={result.Disposition};specific=Unknown;second=Unknown");
            return;
        }
        throw new InvalidOperationException("Expected an offered first-drop route in the captured reward fixture");
    }

    private static void CheckRewardPrefix(SearchContext context, Action<bool, string> check)
    {
        var profile = RuntimeProfileRegistry.Select(context.Detection);
        var source = context.Authority.EffectAuthority!;
        var world = context.Authority.WorldAuthority!;
        // Find a real offered route with two no-drop fights followed by a known potion.
        for (ulong ordinal = 0; ordinal < 128; ordinal++)
        {
            string seed = VisibleSeedCandidateCodec.FormatOrdinal(profile, ordinal);
            var input = TrustedRootHashInput.FromCanonicalSeed(profile, seed);
            if (!SeedPredictionRequest.TryCreateFromRootHash(input, context.Authority.Character, context.Ascension, 1, 0,
                    context.Authority, null, SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards,
                    10, false, out var request, out _)) throw new InvalidOperationException("RewardPrefix.Request");
            var original = RuntimeProfileRegistry.ObserveFromRootHash(context.Detection, request!, input);
            var route = original.CombatRewards!.Routes.FirstOrDefault(route =>
                route.Battles.Count == 3 && !route.Battles[0].Potion.Generated && !route.Battles[1].Potion.Generated &&
                route.Battles[2].Potion.Rarity.HasValue && route.EquivalentRoutes.Any(descriptor =>
                    descriptor.RootRelicKey != BaseGameModelKeys.Relics.NeowsBones));
            if (route is null) continue;

            var pinned = route.EquivalentRoutes.First(descriptor => descriptor.RootRelicKey != BaseGameModelKeys.Relics.NeowsBones).RootRelicKey;
            var effects = source with { PotionPool = source.PotionPool!.Where(p => p.Rarity != route.Battles[2].Potion.Rarity).ToArray() };
            var generation = world.Beta109Generation!;
            var partialWorld = world with { SourceAuthority = SourceAuthority.Incomplete, Completeness = SnapshotCompleteness.Partial,
                Beta109Generation = generation with { EventAuthority = generation.EventAuthority with { SharedRawOrderExact = false } } };
            var scoped = context with { Authority = context.Authority.WithWorldAuthority(partialWorld).WithEffectAuthority(effects) };
            var projection = NormalCombatRewardSequencePredictor.PredictFromRootHash(profile, input.RootHash, seed, 0,
                context.Ascension, original.Neow!.Choices, effects, partialWorld,
                new(NormalCombatRewardProjectionScope.SearchExact, NormalCombatRewardRouteSelectionMode.PinnedRealRoute, pinned));
            var prefix = projection.Routes.Single();
            check(prefix.Battles.Count == 3 && prefix.Battles.Take(2).All(b => !b.Potion.Generated) &&
                prefix.Battles[2] is { Potion: { Generated: true, PotionKey: null }, CardRewardsComplete: false,
                    RngCallCountAfter: null, CardRarityOffsetAfter: null } &&
                prefix.Battles[2].Gold == route.Battles[2].Gold &&
                prefix.IssueCode.StartsWith("PotionPoolEmptyForRolledRarity:Battle3:", StringComparison.Ordinal),
                "A third-fight empty rarity preserves both completed fights and the actual failure");
            if (!SeedPredictionRequest.TryCreate(seed, scoped.Authority.Character, context.Ascension, 1, 0,
                scoped.Authority, null, SeedPredictionDomainSelection.NormalCombatRewards, false, out var visible, out _))
                throw new InvalidOperationException("RewardPrefix.VisibleRequest");
            var firstOnly = visible!.WithCombatRewardProjection(new(NormalCombatRewardProjectionScope.SearchExact,
                NormalCombatRewardRouteSelectionMode.PinnedRealRoute, pinned) { BattleCount = 1 });
            var firstRoute = RuntimeProfileRegistry.Observe(context.Detection, firstOnly).CombatRewards!.Routes.Single();
            check(firstRoute.Battles.Count == 1 && string.IsNullOrEmpty(firstRoute.IssueCode) &&
                JsonSerializer.Serialize(firstRoute.Battles[0]) == JsonSerializer.Serialize(prefix.Battles[0]),
                "The visible-seed entry returns the requested first fight without consulting the missing third reward");

            SearchDisposition Exact(CombatRewardSequenceOrderMode order, params CombatPotionRewardSlotSearchCondition[] slots)
            {
                var query = SearchQuery.Empty with { OpeningRoute = new(pinned),
                    CombatPotionRewards = new(slots.Length, order, slots) };
                var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, scoped), new(seed, 1, 1, 1));
                var plan = prepared.Plan ?? throw new InvalidOperationException("RewardPrefix.Compile: " + prepared.Issue);
                return ProductionExactSearchEvaluator.Evaluate(plan.Model, input).Evaluation.Disposition;
            }
            var noDrop = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.NoDrop, null);
            var drop = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.DropAny, null);
            var neutral = new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.Neutral, null);
            check(Exact(CombatRewardSequenceOrderMode.Ordered, noDrop) == SearchDisposition.Match,
                "Exact evaluates a first-fight filter with partial world data");
            check(Exact(CombatRewardSequenceOrderMode.Ordered, noDrop, noDrop, drop) == SearchDisposition.Match &&
                Exact(CombatRewardSequenceOrderMode.Ordered, noDrop, noDrop,
                    new(CombatPotionSlotRequirement.DropSpecific, effects.PotionPool![0].PotionKey)) == SearchDisposition.Unknown,
                "A known third drop settles the three gates; its specific identity is unresolved");
            check(Exact(CombatRewardSequenceOrderMode.Ordered, drop, neutral, noDrop) == SearchDisposition.NoMatch,
                "A missing third fight does not hide a first-fight contradiction");
            check(Exact(CombatRewardSequenceOrderMode.Unordered, noDrop, noDrop, neutral) == SearchDisposition.Match &&
                  Exact(CombatRewardSequenceOrderMode.Unordered, drop, drop, neutral) == SearchDisposition.NoMatch,
                "Two known no-drops already prove the unordered pair, and one unknown fight cannot supply two drops");
            var current = CombatRewardWindow.From(prefix);
            var noGate = CombatRewardWindow.From(prefix with { Battles = [prefix.Battles[0] with
                { Potion = prefix.Battles[0].Potion with { Precision = PredictionPrecision.Unknown } }, prefix.Battles[2]] });
            check(current.Potions(new(3, CombatRewardSequenceOrderMode.Unordered, [drop, noDrop, noDrop]))
                    is { Disposition: SearchDisposition.Match, Battles: [3, 1, 2] } &&
                noGate.Potions(new(3, CombatRewardSequenceOrderMode.Ordered, [neutral, neutral, drop]))
                    is { Disposition: SearchDisposition.Match, Battles: [3] } &&
                noGate.Potions(new(3, CombatRewardSequenceOrderMode.Unordered, [noDrop, noDrop, neutral])).Disposition == SearchDisposition.Unknown &&
                noGate[1].Potion(noDrop) == SearchDisposition.Unknown && noGate[1].Potion(drop) == SearchDisposition.Unknown &&
                noGate[3].Potion(noDrop) == SearchDisposition.NoMatch && noGate[3].Potion(drop) == SearchDisposition.Match,
                "Keep gaps in place and do not confuse an unavailable drop gate with a known drop of unknown identity");
            var withoutCards = source with { CharacterRewardPool = null };
            var partial = NormalCombatRewardSequencePredictor.PredictFromRootHash(profile, input.RootHash, seed, 0,
                context.Ascension, original.Neow!.Choices, withoutCards, world,
                new(NormalCombatRewardProjectionScope.SearchExact, NormalCombatRewardRouteSelectionMode.PinnedRealRoute, pinned)).Routes.Single();
            check(partial.Battles.Single() is { CardRewardsComplete: false, Potion.Generated: false } &&
                partial.Battles[0].Gold == route.Battles[0].Gold && partial.IssueCode == "MissingCharacterRewardPool",
                "An unavailable card catalogue preserves the first gate and gold without advancing another fight");
            return;
        }
        throw new InvalidOperationException("Expected a two-no-drop opening in the captured reward fixture");
    }
}
