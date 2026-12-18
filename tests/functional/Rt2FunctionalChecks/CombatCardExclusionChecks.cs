using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Selectivity;

internal static class CombatCardExclusionChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string name)
        { if (!value) throw new InvalidDataException("CombatCardExclusion: " + name); checks++; }
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        var source = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(
            "tools/ProductionSearchHost/Corpus/classic-product-v1/B-SourceCapsules-positive.json");
        var absent = new ModelKey("CARD", "STRIKE_IRONCLAD");
        var target = new ModelKey("CARD", "HEADBUTT");
        var missing = new ModelKey("CARD", "EXCLUSION_TEST_UNAVAILABLE");
        ModelKey[] identities = [absent, target];
        context = context with { Authority = context.Authority.WithAvailableCardIdentities(identities) };
        SearchQuery Exclude(int n, params ModelKey[] keys) => SearchQuery.Empty with { CombatCardExclusion = new(n, keys) };
        PreparedSearch Compile(SearchQuery query)
        {
            var result = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
                source.Options with { StartSeed = "000000000000", ScanCount = 1, WorkerCount = 1 });
            return result.Plan ?? throw new InvalidDataException("Exclusion compile: " + result.Disposition + ":" + result.Issue);
        }
        var query = Exclude(6, absent);
        var compiled = SearchCompiler.Compile(query, context);
        var plan = Compile(query);
        Check(compiled.NormalizedQuery.HasCombatRewardConstraints && plan.Model.Evaluation.RequiresNormalCombatRewardDomain,
            "standalone negative condition requires reward preparation and Exact");
        Check(plan.Model.Evaluation.CombatCardExclusion!.BattleCount == 6, "projection retains full horizon");
        var physical = FamilyExecutionCoordinator.Plan(plan, gpuAvailable: false);
        Check(CombatRewardFamily.TryPrepare(plan.Model, FilterExecutionPreferences.From(plan.RunOptions), out var prepared, preferGpu: false) &&
            prepared!.Replay.Plan.CollectionFilterCovered, "standalone collection has an actual CPU Fast predicate");
        Check(prepared!.Replay.Plan.MaximumBattleOrdinal == 6 && prepared.Replay.Plan.Predicates.Length == 6 &&
            prepared.Replay.Plan.Predicates.All(row => !row.IsAnyBattle && row.CardBan.Length == 0),
            "a registered member outside the reward pool keeps all six fixed rows and coverage even with empty bans");
        Check(!physical.FilterRemainders.Contains("CombatCardExclusion:ProductionExactOnly"), "compiled collection is not reported as Exact-only");
        var skipped = FamilyExecutionCoordinator.Plan(plan with { RunOptions = plan.RunOptions with { SkipExactValidation = true } }, false);
        Check(skipped.FinalValidationSkipped, "skip Exact never claims final verification");
        var probability = CombatRewardProbabilityEstimator.Estimate(SearchSelectivityInput.From(compiled));
        Check(probability.IsPriced && probability.Probability == 1,
            "an available Basic outside the captured reward pool has exclusion probability one; execution remains Exact-only");
        Check(compiled.SemanticFingerprint != SearchCompiler.Compile(Exclude(5, absent), context).SemanticFingerprint &&
              compiled.SemanticFingerprint != SearchCompiler.Compile(Exclude(6, target), context).SemanticFingerprint,
            "horizon and card members participate in cache identity");
        var whitelist = query.CombatCardExclusion! with { Mode = CombatCardCollectionMode.Whitelist };
        var any = query.CombatCardExclusion! with { Mode = CombatCardCollectionMode.AnyOffered };
        var anyQuery = query with { CombatCardExclusion = any };
        Check(new[] { query, query with { CombatCardExclusion = whitelist }, anyQuery }
            .Select(q => SearchCompiler.Compile(q, context).SemanticFingerprint).Distinct().Count() == 3,
            "the same authored set and window distinguish all three predicates");
        var anyPlan = Compile(anyQuery);
        Check(CombatRewardFamily.TryPrepare(anyPlan.Model, FilterExecutionPreferences.From(anyPlan.RunOptions),
            out var anyPrepared, preferGpu: false) && anyPrepared!.Replay.Plan is { MaximumBattleOrdinal: 6, CollectionFilterCovered: true } &&
            anyPrepared.Replay.Plan.Predicates is [{ IsAnyBattle: true, CardAny.Length: 1 }],
            "a registered outside-pool member stays an existential target, never an empty wildcard");
        var stale = Compile(anyQuery with { CombatCardExclusion = any with { CardKeys = [target, missing] } });
        Check(!CombatRewardFamily.TryPrepare(stale.Model, FilterExecutionPreferences.From(stale.RunOptions),
            out _, preferGpu: false), "unavailable members prevent Fast from rejecting an unverified absence");
        var staleWithTarget = Compile(stale.Model.CompiledSearch.NormalizedQuery with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [target]) });
        Check(CombatRewardFamily.TryPrepare(staleWithTarget.Model, FilterExecutionPreferences.From(staleWithTarget.RunOptions),
            out var partial, preferGpu: false) && partial!.Replay.Plan is { CollectionFilterCovered: false, CardPredicateCount: 1 },
            "an unresolved collection leaves the independent battle target in the numerical filter");
        Check(compiled.SemanticFingerprint != SearchCompiler.Compile(query with { CombatCardExclusion = whitelist }, context).SemanticFingerprint,
            "blacklist and whitelist have distinct query identities");
        Check(System.Text.Json.JsonSerializer.Deserialize<CombatCardExclusionSearchCondition>(
            "{\"BattleCount\":3,\"CardKeys\":[{\"Category\":\"CARD\",\"Entry\":\"HEADBUTT\"}]}")!.Mode == CombatCardCollectionMode.Blacklist,
            "saved conditions without a mode retain blacklist behavior");
        Check(!System.Text.Json.JsonSerializer.Serialize(query.CombatCardExclusion).Contains("\"Mode\"", StringComparison.Ordinal),
            "default blacklist does not add a field to legacy query JSON");
        Check(System.Text.Json.JsonSerializer.Serialize(whitelist).Contains("\"Mode\"", StringComparison.Ordinal),
            "whitelist mode is saved explicitly");
        Check(System.Text.Json.JsonSerializer.Deserialize<CombatCardExclusionSearchCondition>(
            System.Text.Json.JsonSerializer.Serialize(any))!.Mode == CombatCardCollectionMode.AnyOffered,
            "new mode survives a query JSON round trip");
        Check(SearchCompiler.Compile(Exclude(6, target, absent, target), context).SemanticFingerprint ==
              SearchCompiler.Compile(Exclude(6, absent, target), context).SemanticFingerprint,
            "set order and duplicate identities canonicalize");
        Check(compiled.SemanticFingerprint != SearchCompiler.Compile(query, context with {
            Authority = context.Authority.WithAvailableCardIdentities(null) }).SemanticFingerprint, "identity authority participates in cache identity");
        foreach (var invalid in new[] { Exclude(0, absent), Exclude(7, absent), Exclude(1), Exclude(1, new ModelKey("RELIC", "INVALID")),
            anyQuery with { CombatCardExclusion = any with { Mode = (CombatCardCollectionMode)99 } } })
        {
            bool rejected = false;
            try { SearchCompiler.Compile(invalid, context); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "malformed exclusion is not silently discarded");
        }
        Check(context.Authority.WithEffectAuthority(context.Authority.EffectAuthority).WithWorldAuthority(context.Authority.WorldAuthority)
            .AvailableCardIdentities!.SequenceEqual(context.Authority.AvailableCardIdentities!), "authority copies preserve all registered identities");
        identities[0] = missing;
        Check(!context.Authority.AvailableCardIdentities!.Contains(missing), "authority owns a defensive identity copy");

        // Reuse a current corpus authority and the actual predictor for preparation;
        // local route fixtures below replace only reward facts to test conjunction binding.
        // Existing CombinationRegressionChecks.CheckCombatAssignments establishes
        // v1/context + zero seed as a real positive neutral-continuation fixture.
        var baseline = ProductionExactSearchEvaluator.Evaluate(plan.Model, TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, plan.CanonicalStartSeed));
        Check(baseline.IsMatch, "standalone negative condition completes Production Exact: " + baseline.FailureCode);
        var sequence = baseline.Facts!.CombatRewards!;
        var original = sequence.Routes.First(r => r.Battles.Count == 6);
        Check(original.Battles.Select(b => b.BattleOrdinal).SequenceEqual(Enumerable.Range(1, 6)), "Exact actually predicts six battles");
        var first = original.Battles[0];
        var card = first.CardRewards.SelectMany(r => r.Cards).First();
        var targetCard = card with { CardKey = target, Precision = PredictionPrecision.Exact };
        var absentCard = card with { CardKey = absent, Precision = PredictionPrecision.Exact };
        var clear = original with { Battles = original.Battles.Select(b => b with { Cards = [targetCard], CardRewards =
            [new NormalCombatRewardCardRewardResult(1, true, [targetCard], b.EvidenceCode)] }).ToArray() };
        SearchDisposition Match(CombatCardExclusionSearchCondition c, NormalCombatRewardRoutePredictionResult r,
            IReadOnlyList<ModelKey>? available) => CombatCardExclusionMatcher.Evaluate(c, r, available).Disposition;
        var condition = query.CombatCardExclusion!;
        var allowTarget = new CombatCardExclusionSearchCondition(6, [target]) { Mode = CombatCardCollectionMode.Whitelist };
        Check(Match(allowTarget, clear, context.Authority.AvailableCardIdentities) == SearchDisposition.Match, "whitelist accepts all offered options inside authored set");
        Check(Match(allowTarget with { CardKeys = [target, missing] }, clear, context.Authority.AvailableCardIdentities) == SearchDisposition.Match,
            "missing unused allowed identity does not alter the authored set or invent an observation dependency");
        Check(Match(allowTarget, clear, null) == SearchDisposition.Unknown, "whitelist retains missing identity authority");
        Check(Match(condition, clear, context.Authority.AvailableCardIdentities) == SearchDisposition.Match, "all initial options exclude the registered non-reward member");
        var sixthHit = clear with { Battles = clear.Battles.Select(b => b.BattleOrdinal == 6 ? b with { CardRewards =
            [new(1, true, [targetCard], b.EvidenceCode), new(2, false, [absentCard with { UpgradeState = NormalCombatCardUpgradeState.Upgraded }], b.EvidenceCode)] } : b).ToArray() };
        Check(Match(condition, sixthHit, null) == SearchDisposition.NoMatch, "sixth battle additional reward hits even upgraded and identity catalogue unknown");
        Check(Match(allowTarget, sixthHit, null) == SearchDisposition.NoMatch, "whitelist rejects known outside identity in extra sixth reward group");
        Check(Match(allowTarget with { BattleCount = 5 }, sixthHit, context.Authority.AvailableCardIdentities) == SearchDisposition.Match,
            "whitelist has its own exact window");
        Check(Match(new(5, [absent]), sixthHit, context.Authority.AvailableCardIdentities) == SearchDisposition.Match, "N does not inspect later battles");
        Check(Match(new(6, [absent, missing]), sixthHit, context.Authority.AvailableCardIdentities) == SearchDisposition.NoMatch,
            "known hit disproves even with missing collection member");
        Check(Match(new(6, [absent, missing]), clear, context.Authority.AvailableCardIdentities) == SearchDisposition.Unknown,
            "unavailable member cannot prove no hit");
        Check(Match(condition, clear, null) == SearchDisposition.Unknown, "old frozen identity authority is unknown");
        Check(Match(condition, clear with { Battles = clear.Battles.Take(5).ToArray() }, context.Authority.AvailableCardIdentities) == SearchDisposition.Unknown,
            "missing battle is unknown");
        Check(Match(condition, clear with { Battles = clear.Battles.Select(b => b.BattleOrdinal == 2
            ? b with { Cards = [], CardRewards = [] } : b).ToArray() }, context.Authority.AvailableCardIdentities) == SearchDisposition.Unknown,
            "empty card observation cannot prove complete absence");
        var uncertain = clear with { Battles = clear.Battles.Select(b => b.BattleOrdinal == 2 ? b with { CardRewards =
            [new(1, true, [absentCard with { Precision = PredictionPrecision.Unknown }], b.EvidenceCode)] } : b).ToArray() };
        Check(Match(condition, uncertain, context.Authority.AvailableCardIdentities) == SearchDisposition.Unknown, "unknown identity is not absence");
        Check(Match(allowTarget, uncertain, context.Authority.AvailableCardIdentities) == SearchDisposition.Unknown, "unknown candidate cannot prove whitelist membership");
        var known = context.Authority.AvailableCardIdentities;
        var mixed = any with { CardKeys = [absent, missing] };
        Check(Match(any, clear, known) == SearchDisposition.NoMatch && Match(any with { BattleCount = 5 }, sixthHit, known) == SearchDisposition.NoMatch,
            "no offered member through the requested window is a proven miss");
        Check(Match(any, sixthHit, null) == SearchDisposition.Match && Match(mixed, sixthHit, known) == SearchDisposition.Match &&
            CombatCardExclusionMatcher.Evaluate(any, sixthHit, known).Evidence.Single() is { Ordinal: 6, RelatedKey: { } seen } && seen == absent,
            "the sixth battle's upgraded extra offer establishes the hit and its ordinal independently of other identities");
        Check(Match(mixed, clear, known) == SearchDisposition.Unknown && Match(any, clear, null) == SearchDisposition.Unknown &&
            Match(any, uncertain, known) == SearchDisposition.Unknown && Match(any, clear with { Battles = clear.Battles.Take(5).ToArray() }, known) == SearchDisposition.Unknown,
            "no visible hit cannot reject incomplete membership, observation or identity authority");
        Check(Match(any, sixthHit with { Battles = sixthHit.Battles.Skip(2).ToArray() }, known) == SearchDisposition.Match &&
            Match(any with { CardKeys = [target] }, uncertain, known) == SearchDisposition.Match,
            "a known offer can establish presence independently of missing or uncertain earlier options");

        var positiveAndNegative = Compile(query with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [target]) });
        var conflicting = sixthHit with { RouteGroupId = "exclusion.A", EquivalentRoutes = original.EquivalentRoutes.Select(d => d with { RouteId = "exclusion.A" }).ToArray() };
        var noTarget = clear with { RouteGroupId = "exclusion.B", EquivalentRoutes = original.EquivalentRoutes.Select(d => d with { RouteId = "exclusion.B" }).ToArray(),
            Battles = clear.Battles.Select(b => b with { Cards = [], CardRewards =
                [new(1, true, [targetCard with { CardKey = new("CARD", "ANGER") }], b.EvidenceCode)] }).ToArray() };
        SearchQueryEvaluation EvaluateRoutes(PreparedSearch prepared, params NormalCombatRewardRoutePredictionResult[] routes)
        {
            var facts = baseline.Facts! with { CombatRewards = sequence with { Routes = routes } };
            return ProductionQueryValidator.EvaluateRewards(prepared.Model, facts,
                SearchQueryEvaluation.Match(witnesses: [new(plan.CanonicalStartSeed, "", [], [], "", null, [])]));
        }
        Check(EvaluateRoutes(positiveAndNegative, conflicting, noTarget).Disposition == SearchDisposition.NoMatch,
            "positive target and negative pass cannot borrow different opening witnesses");
        var joint = clear with { RouteGroupId = "exclusion.C", EquivalentRoutes = original.EquivalentRoutes.Select(d => d with { RouteId = "exclusion.C" }).ToArray() };
        Check(EvaluateRoutes(positiveAndNegative, conflicting, joint).Disposition == SearchDisposition.Match, "another complete same-route witness may match");
        var anyAndFixed = Compile(anyQuery with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [target]) });
        var onlyAny = noTarget with { Battles = [.. noTarget.Battles.Take(5), sixthHit.Battles[5]] };
        Check(EvaluateRoutes(anyAndFixed, joint, onlyAny).Disposition == SearchDisposition.NoMatch,
            "a member on one route and a first-battle requirement on another never form a joint hit");
        Check(EvaluateRoutes(anyAndFixed, conflicting, onlyAny).Disposition == SearchDisposition.Match,
            "a single opening can fulfill the first-battle requirement and a sixth-battle extra group");
        Check(EvaluateRoutes(staleWithTarget, noTarget).Disposition == SearchDisposition.NoMatch,
            "an independently rejected fixed battle still rules out a route with unresolved collection membership");
        checks += CombinationRegressionChecks.CheckCardExclusionParty(context);
        Console.WriteLine($"COMBAT_CARD_EXCLUSION checks={checks};failures=0;sameWitness=preserved;unknowns=preserved");
        return 0;
    }
}


internal static partial class CombinationRegressionChecks
{
    internal static int CheckCardExclusionParty(SearchContext captured)
    {
        int checks = 0;
        void Assert(bool value, string message)
        { if (!value) throw new InvalidDataException("CombatCardExclusion.Party: " + message); checks++; }
        var context = PartyContext(captured, 2);
        var rawParty = context.Party!;
        var players = rawParty.Players.Select(p => p.WithAvailableCardIdentities(captured.Authority.AvailableCardIdentities)).ToArray();
        var party = new OrderedPartyAuthority(players, rawParty.UnlockProvenance, rawParty.World, rawParty.UnlockSources);
        context = context with { Authority = players[0], Party = party };
        var member = captured.Authority.AvailableCardIdentities!.First(k => k.Entry == "STRIKE_IRONCLAD");
        var q = Table(2, (1, SearchQuery.Empty with { CombatCardExclusion = new(6, [member]) }));
        var compiled = SearchCompiler.Compile(q, context);
        var plan = Compile(context, q, "000000000000");
        var child0 = SearchPreparationCompiler.ForPlayer(plan.Model, compiled.PlayerSearches[0]);
        var child1 = SearchPreparationCompiler.ForPlayer(plan.Model, compiled.PlayerSearches[1]);
        Assert(!child0.Evaluation.RequiresNormalCombatRewardDomain && child1.Evaluation.CombatCardExclusion?.BattleCount == 6,
            "negative-only condition belongs to selected seat");
        var physical = FamilyExecutionCoordinator.Plan(plan, false);
        Assert(CombatRewardFamily.TryPrepareParty(child1, FilterExecutionPreferences.From(plan.RunOptions), 0, 0,
            out var prepared, preferGpu: false) && prepared!.Replay.Plan.CollectionFilterCovered, "per-seat collection has a real Fast filter");
        Assert(!physical.FilterRemainders.Contains("CombatCardExclusion:slot=1:ProductionExactOnly"), "per-seat covered collection is not Exact-only");
        var unknownPlayers = players.Select((p, i) => i == 1 ? p.WithAvailableCardIdentities(null) : p).ToArray();
        var unknownParty = new OrderedPartyAuthority(unknownPlayers, rawParty.UnlockProvenance, rawParty.World, rawParty.UnlockSources);
        Assert(compiled.SemanticFingerprint != SearchCompiler.Compile(q, context with { Party = unknownParty }).SemanticFingerprint,
            "table fingerprint includes relevant seat's global identity authority");
        var unknownCompiled = SearchCompiler.Compile(q, context with { Party = unknownParty });
        var unknownChild = SearchPreparationCompiler.ForPlayer(plan.Model with { CompiledSearch = unknownCompiled }, unknownCompiled.PlayerSearches[1]);
        Assert(!CombatRewardFamily.TryPrepareParty(unknownChild, FilterExecutionPreferences.From(plan.RunOptions), 0, 0,
            out _, preferGpu: false), "collection-only without identity authority cannot claim a numerical filter");
        var result = ProductionExactSearchEvaluator.Evaluate(plan.Model, TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, plan.CanonicalStartSeed));
        Assert(result.IsMatch, "negative-only seat participates in joint Exact: " + result.FailureCode);
        return checks;
    }
}
