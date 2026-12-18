using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using Output = RolltheSpire2.Search.Runtime.TransformationAggregateValidator.Output;
using Predicate = RolltheSpire2.Search.Semantics.TransformationAggregatePredicate;

internal static class TransformationScopeChecks
{
    private const string Leafy = "N.LeafyPoultice";
    private const string Astrolabe = "A.ASTROLABE";
    private const string Pandora = "A.PANDORAS_BOX";
    private static readonly ModelKey Rare = new("CARD", "OFFERING");
    private static readonly ModelKey OtherRare = new("CARD", "FEED");
    private static readonly ModelKey Common = new("CARD", "ANGER");

    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string issue)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("TransformationScope: " + issue);
        }

        var baseline = new TransformationAggregateCondition(TransformationOpening.LeafyPoultice,
            TransformationPickupOrder.Any, false, false, false, Predicate.ContainsMultiset, 0, [OtherRare]);
        var combined = baseline with
        {
            AncientSource = TransformationAncientSource.Astrolabe,
            AncientAct = 2,
            ResultRequirements =
            [
                new([Leafy], Predicate.ContainsMultiset, 0, [Rare]),
                new([Leafy], Predicate.RareCountAtLeast, 1, []),
                new([Leafy, Astrolabe], Predicate.ContainsMultisetAndRareCount, 2, [Rare, Rare])
            ]
        };
        Output[] result =
        [
            new(Rare, true, Leafy), new(Common, false, Leafy),
            new(Rare, true, Astrolabe), new(Common, false, Astrolabe), new(Common, false, Astrolabe)
        ];
        SearchDisposition Evaluate(TransformationAggregateCondition condition, Output[] outputs) =>
            TransformationAggregateValidator.EvaluateOutputs(condition.Normalize(), outputs);
        Check(Evaluate(combined, result) == SearchDisposition.Match,
            "groups reuse actual cards and named rare cards count toward the scoped rare threshold");
        var wronglyScoped = combined with { ResultRequirements = [new([Leafy], Predicate.ContainsMultiset, 0, [Rare, Rare])] };
        Check(Evaluate(wronglyScoped, result) == SearchDisposition.NoMatch,
            "a duplicate outside the scoped source cannot supply the second named instance");
        var pending = result.ToArray();
        pending[0] = new(null, null, Leafy);
        Check(Evaluate(combined, pending) == SearchDisposition.Unknown, "missing in-scope card remains unresolved");
        Check(Evaluate(wronglyScoped, pending) == SearchDisposition.NoMatch,
            "even the unknown in-scope card cannot fill both named instances");

        var requiredTogether = combined with
        {
            ResultRequirements =
            [
                new([Leafy], Predicate.ContainsMultiset, 0, [Rare]),
                new([Astrolabe], Predicate.ContainsMultiset, 0, [OtherRare])
            ]
        };
        var otherPickupOrder = result.ToArray();
        otherPickupOrder[0] = new(Common, false, Leafy);
        otherPickupOrder[2] = new(OtherRare, true, Astrolabe);
        Check(Evaluate(requiredTogether with { ResultRequirements = [requiredTogether.ResultRequirements[0]] }, result) == SearchDisposition.Match &&
            Evaluate(requiredTogether with { ResultRequirements = [requiredTogether.ResultRequirements[1]] }, otherPickupOrder) == SearchDisposition.Match,
            "each condition has an individual witness in a different outcome");
        Check(Evaluate(requiredTogether, result) == SearchDisposition.NoMatch &&
            Evaluate(requiredTogether, otherPickupOrder) == SearchDisposition.NoMatch,
            "every group must hold in the same outcome");

        var large = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
            false, false, false, Predicate.RareCountAtLeast, 0, [])
        {
            AncientSource = TransformationAncientSource.PandorasBox,
            AncientAct = 3,
            PandoraAutomaticCount = 8,
            PandoraCountOverride = 40,
            ResultRequirements = [new([Pandora], Predicate.ContainsMultisetAndRemainingRare, 0,
                Enumerable.Repeat(Common, 36).ToArray())]
        };
        Output[] largeResults = [.. Enumerable.Repeat(new Output(Common, false, Pandora), 36), .. Enumerable.Repeat(new Output(Rare, true, Pandora), 4)];
        Check(Evaluate(large, largeResults) == SearchDisposition.Match, "above-auto override supports more than 31 named targets");
        largeResults[^1] = new(OtherRare, false, Pandora);
        Check(Evaluate(large, largeResults) == SearchDisposition.NoMatch, "unrequested non-rare remainder invalidates that witness");
        largeResults[^1] = new(null, null, Pandora);
        Check(Evaluate(large, largeResults) == SearchDisposition.Unknown, "unknown remainder stays unresolved");

        var oldRemainder = baseline with
        {
            Opening = TransformationOpening.BonesLeafyNewLeaf,
            Predicate = Predicate.ContainsMultisetAndRemainingRare
        };
        CheckRemainderOracle(oldRemainder, 1, Check);
        CheckRemainderOracle(large with
        {
            PandoraCountOverride = 4,
            Predicate = Predicate.ContainsMultisetAndRemainingRare,
            ResultRequirements = []
        }, 4, Check);

        var authority = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Ironclad, 10, 0, 1, "0.113.1");
        var nextVersion = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Ironclad, 10, 0, 1, "0.114.99");
        var effects = nextVersion.EffectAuthority!;
        var nativePool = effects.SharedRelicPoolSource!.Select(relic => relic with { SourceAssembly = "sts2" }).ToArray();
        var nativeEffects = effects with { SharedRelicPoolSource = nativePool, CharacterRelicPoolSource = [] };
        Check(OpeningTransformationContinuation.HasNativeCapsuleCursor(nextVersion.WithEffectAuthority(nativeEffects)),
            "a newer build with the Modern113 profile inherits the native Capsule cursor rule");
        Check(!OpeningTransformationContinuation.HasNativeCapsuleCursor(nextVersion.WithEffectAuthority(nativeEffects with
            { CharacterRelicPoolSource = [nativePool[0] with { SourceModId = "custom" }] })),
            "an unknown modded pickup in the captured pool can change the Capsule cursor");
        var context = new SearchContext(RuntimeProfileId.Beta111, authority.Character.CharacterKey, 10, authority,
            new("0.113.1", "0.113.1", "beta", "transformation-scope-fixture", true, ""), SearchEvaluationAssumptions.BroadDefault);
        SearchQuery Query(TransformationAggregateCondition condition) => SearchQuery.Empty with { TransformationAggregate = condition };
        CompiledSearch Compile(TransformationAggregateCondition condition) => SearchCompiler.Compile(Query(condition), context);
        var starter = new MorphicGroveCard(new("CARD", "STRIKE_IRONCLAD"), "IRONCLAD", "Attack", "Basic", 0, 1, true, true, null);
        CheckScopedCountStreams(context, starter, Check);
        var offered = starter with { CardKey = Common, Rarity = "Common" };
        CheckTrialWithoutSecondPool(context, starter, offered, Check);
        TransformationAggregateCondition MixedEvents(bool closedPool, params string[] sources) =>
            large with
            {
                Symbiote = true,
                EventScenario = new MorphicGroveScenario(authority, new("test", closedPool, false, null),
                    [new("basic:0", starter, [offered])]),
                ResultRequirements = [new(sources, Predicate.ContainsMultiset, 0, [Rare])]
            };
        Func<ulong, List<Output>?>? PrepareEventCheck(TransformationAggregateCondition c)
        {
            var compiled = Compile(c);
            var model = new SearchModel(compiled, CompiledSearchEvaluationProjector.Project(compiled).Evaluation,
                CombatRewardRoutePolicyContract.None, compiled.SemanticFingerprint);
            return TransformationAggregateValidator.PrepareIndependentEventCheck(model);
        }
        var knownMiss = PrepareEventCheck(MixedEvents(true, "E.SYMBIOTE"));
        var unknownEvent = PrepareEventCheck(MixedEvents(false, "E.SYMBIOTE"));
        Check(knownMiss is not null && knownMiss(1) is null, "an independent known event miss rejects every Ancient witness");
        Check(unknownEvent is not null && unknownEvent(1) is [{ Card: null, Rare: null }],
            "an unresolved event remains available for the full mixed replay");
        Check(PrepareEventCheck(MixedEvents(true, "E.SYMBIOTE", Pandora)) is null,
            "a jointly scoped card may still come from the Ancient");


        var json = SearchPresetStore.CreateJsonOptions();
        var original = Compile(combined);
        void Reject(TransformationResultRequirement requirement, string issue)
        {
            bool rejected = false;
            try { _ = Compile(combined with { ResultRequirements = [requirement] }); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, issue);
        }
        Reject(new([Leafy, Leafy], Predicate.RareCountAtLeast, 3, []), "the group's capacity never counts a source twice");
        Reject(new([Pandora], Predicate.RareCountAtLeast, 1, []), "unselected source references are rejected instead of dropped");
        Reject(new([], Predicate.RareCountAtLeast, 1, []), "empty group scope is rejected instead of widened to all sources");
        var restored = JsonSerializer.Deserialize<SearchQuery>(JsonSerializer.Serialize(Query(combined), json), json)!;
        var recompiled = SearchCompiler.Compile(restored, context);
        Check(restored.TransformationAggregate!.ResultRequirements.Count == 3 &&
            restored.TransformationAggregate.ResultRequirements[2].TargetMultiset.SequenceEqual([Rare, Rare]),
            "scope requirements round trip with duplicate targets");
        Check(original.SemanticFingerprint == recompiled.SemanticFingerprint &&
            SearchContinuationIdentity.For(original) == SearchContinuationIdentity.For(recompiled),
            "semantic and continuation identity survive source-scope serialization");
        var reordered = Compile(combined with
        {
            ResultRequirements = [combined.ResultRequirements[0], combined.ResultRequirements[1],
                combined.ResultRequirements[2] with { Sources = [Astrolabe, Leafy, Leafy] }]
        });
        Check(original.SemanticFingerprint == reordered.SemanticFingerprint &&
            SearchContinuationIdentity.For(original) == SearchContinuationIdentity.For(reordered),
            "scope membership has canonical order and cannot count the same source twice");
        var edited = Compile(combined with
        {
            ResultRequirements = [combined.ResultRequirements[0] with { Sources = [Astrolabe] },
                .. combined.ResultRequirements.Skip(1)]
        });
        Check(original.SemanticFingerprint != edited.SemanticFingerprint &&
            SearchContinuationIdentity.For(original) != SearchContinuationIdentity.For(edited),
            "changing only a requirement's scope changes both identities");
        var beforeOverride = Compile(large);
        var overrideEdited = Compile(large with { PandoraCountOverride = 41 });
        Check(beforeOverride.SemanticFingerprint != overrideEdited.SemanticFingerprint &&
            SearchContinuationIdentity.For(beforeOverride) != SearchContinuationIdentity.For(overrideEdited),
            "the effective Pandora count participates in both identities");
        var automaticBox = large with
        {
            PandoraCountOverride = null,
            ResultRequirements = [new([Pandora], Predicate.ContainsMultiset, 0, [Common])]
        };
        var eightRolls = Compile(automaticBox);
        var sevenRolls = Compile(automaticBox with { PandoraAutomaticCount = 7 });
        Check(eightRolls.SemanticFingerprint != sevenRolls.SemanticFingerprint &&
            SearchContinuationIdentity.For(eightRolls) != SearchContinuationIdentity.For(sevenRolls),
            "automatic Pandora counts are distinct search and continuation premises");

        ModelKey astrolabeKey = new("RELIC", "ASTROLABE");
        ModelKey pandoraKey = new("RELIC", "PANDORAS_BOX");
        ModelKey darv = new("EVENT", "DARV");
        ModelKey alternateAncient = new("EVENT", "TEZCATARA");
        var ancientQuery = Query(combined) with
        {
            AncientBranches = [new(2, darv, [pandoraKey], []), new(2, alternateAncient, [], [])]
        };
        var projection = CompiledSearchEvaluationProjector.Project(SearchCompiler.Compile(ancientQuery, context)).Evaluation;
        Check(projection.RequiresWorldDomain && projection.AncientOptionFilters.Any(filter =>
                filter.Act == 2 && filter.Keys.All.SequenceEqual([astrolabeKey]) && filter.Keys.Any.Count == 0),
            "the selected Ancient item is a mandatory offer in the selected act");
        Check(projection.AncientBranchConditions.Count == 2 && projection.AncientBranchConditions.Any(branch =>
            branch.Act == 2 && branch.AncientKey == darv && branch.OptionAny.SequenceEqual([pandoraKey])),
            "the mandatory offer leaves independently authored Ancient OR branches intact");

        var capsule = SearchCompiler.Compile(Query(large) with { OpeningRoute = new(BaseGameModelKeys.Relics.LargeCapsule) }, context);
        var capsuleProjection = CompiledSearchEvaluationProjector.Project(capsule).Evaluation;
        Check(capsuleProjection.RequiresEffectColdPath && !CompiledSearchEvaluationProjector.Project(beforeOverride).Evaluation.RequiresEffectColdPath,
            "an authored capsule opening requires effect continuation for otherwise identical Pandora goals");
        var capsuleModel = new SearchModel(capsule, capsuleProjection, CombatRewardRoutePolicyContract.None, capsule.SemanticFingerprint);
        var run = new PreparedSearch(capsuleModel, new("000000000000", 1 << 24, 1, 16),
            "000000000000", 1 << 24, capsule.SemanticFingerprint);
        var slowCpu = new FilterBodyDescription(new("Test.Cpu"), "test", RuntimeProfileId.Beta111)
            { WindowCapacity = 65536, PreferredRootWindowSize = 65536 };
        var gpuBody = new FilterBodyDescription(new("Test.Gpu"), "test", RuntimeProfileId.Beta111) { UsesGpu = true };
        Check(FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [slowCpu, gpuBody]) == 1 << 24,
            "an ordinary CPU private chunk must not underfill an established GPU root batch");
        Check(FamilyExecutionCoordinator.ResolveExecutionWindowSize(run,
                [slowCpu with { MaximumRootWindowSize = 1024 }, gpuBody]) == 1024 &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run,
                [gpuBody, slowCpu with { MaximumRootWindowSize = 1024 }]) == 1024,
            "expensive replay's explicit public bound survives GPU mixing and manual order");
        var registered = FamilyExecutionCoordinator.CreateRegisteredFamilies(run, gpuAvailable: false);
        var scopedCpu = registered.Last();
        Check(scopedCpu.FamilyId == TransformationAggregateFamily.Id && scopedCpu.MaximumRootWindowSize is null &&
            scopedCpu.MaximumEntryRootWindowSize == scopedCpu.WindowCapacity &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [scopedCpu, gpuBody]) == scopedCpu.WindowCapacity &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [gpuBody, scopedCpu]) == 1 << 24,
            "CPU T bounds dense entry and keeps the preceding GPU's default root window");
        var parallelLead = slowCpu with { CpuWorkers = 16 };
        Check(FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [parallelLead, scopedCpu]) == 16 * scopedCpu.WindowCapacity &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [slowCpu, scopedCpu]) == scopedCpu.WindowCapacity &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [scopedCpu, parallelLead]) == scopedCpu.WindowCapacity &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(run, [parallelLead with { MaximumRootWindowSize = 2048 }, scopedCpu]) == 2048,
            "a compact replay gives the CPU lead one window per worker and respects hard public caps");
        var expandable = gpuBody with { SupportsStandaloneLargeWindow = true, LargeWindowRole = GpuLargeWindowRole.Dense };
        var requested = run with { RunOptions = run.RunOptions with { GpuRootBatchSize = 1 << 27 } };
        var expanded = FamilyExecutionCoordinator.WithGpuRootBatchSize(FamilyPlanner.InOrder([expandable, scopedCpu]), 1 << 27);
        Check(expanded.Stages[0].Family.WindowCapacity == 1 << 26 && ReferenceEquals(expanded.Stages[1].Family, scopedCpu) &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(requested, expanded.OrderedFamilies) == 1 << 26 &&
            FamilyExecutionCoordinator.ResolveExecutionWindowSize(requested, [scopedCpu, expandable]) == scopedCpu.WindowCapacity,
            "a CPU T suffix preserves the full standalone GPU ceiling while a CPU T entry keeps its own bound");
        Check(SearchAuthorityProjector.TryProjectForSeed(capsuleModel, "000000000000", out var capsuleAuthority, out _, out _) &&
            capsuleAuthority.EffectAuthority is { HasExactRelicBag: true, CaptureDiagnosticCode: "SearchPerSeedRelicBagProjected" },
            "an unowned capsule opening still replays its per-seed nested relic bag for Pandora");

        var sharedOpeningQuery = Query(combined) with { OpeningRoute = new(BaseGameModelKeys.Relics.LeafyPoultice) };
        var missingPool = context with { Authority = authority.WithEffectAuthority(authority.EffectAuthority! with { TransformPool = null }) };
        var quickView = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(sharedOpeningQuery, missingPool));
        Check(quickView.Rows.Any(row => row.Kind == SearchProbabilityRowKind.Neow && row.Probability is > 0) &&
            quickView.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability is null,
            "a missing replacement pool leaves the shared opening offer probability available");

        var legacy = JsonSerializer.SerializeToNode(Query(baseline), json)!;
        var legacyCondition = legacy[nameof(SearchQuery.TransformationAggregate)]!.AsObject();
        foreach (string name in new[] { "AncientSource", "AncientAct", "PandoraCountOverride", "PandoraAutomaticCount", "ResultRequirements",
            "UsesAncient", "UsesExtendedRequirements", "AncientOpportunityCount" })
            legacyCondition.Remove(name);
        var legacyQuery = legacy.Deserialize<SearchQuery>(json)!;
        Check(legacyQuery.TransformationAggregate is { UsesExtendedRequirements: false, ResultRequirements.Count: 0 } &&
            SearchContinuationIdentity.For(Compile(baseline)) == SearchContinuationIdentity.For(SearchCompiler.Compile(legacyQuery, context)),
            "legacy single-predicate JSON loads and retains its continuation identity");

        Console.WriteLine($"TransformationScopeChecks passed: {checks}");
        return 0;
    }

    private static void CheckScopedCountStreams(SearchContext context, MorphicGroveCard starter, Action<bool, string> check)
    {
        var effects = context.Authority.EffectAuthority!;
        var characterPool = effects.TransformPool!.Where(card => card.PoolId == "character");
        var pool = new[] { characterPool.First(card => card.Rarity == EffectCardRarity.Common),
            characterPool.First(card => card.Rarity == EffectCardRarity.Rare) };
        var target = pool[0].CardKey;
        var other = pool[1].CardKey;
        var authority = context.Authority.WithEffectAuthority(effects with { TransformPool = pool });
        var compiled = SearchCompiler.Compile(SearchQuery.Empty, context with { Authority = authority });
        ScopedTransformationCountPlan? TryBind(TransformationAggregateCondition condition) =>
            ScopedTransformationCountPlan.TryCreate(new(compiled,
                ExactSearchEvaluationProjection.Empty with { TransformationAggregate = condition.Normalize() },
                CombatRewardRoutePolicyContract.None, compiled.SemanticFingerprint));
        ScopedTransformationCountPlan Bind(TransformationAggregateCondition condition) => TryBind(condition) ??
            throw new InvalidOperationException("Synthetic scoped transformation count must bind");

        var pandora = new TransformationAggregateCondition(TransformationOpening.NewLeaf, TransformationPickupOrder.Any,
            false, false, false, Predicate.ContainsMultiset, 0, [target])
        {
            AncientSource = TransformationAncientSource.PandorasBox, AncientAct = 2, PandoraCountOverride = 1,
            ResultRequirements = [new([Pandora], Predicate.ContainsMultiset, 0, [target])]
        };
        var afterNewLeaf = Bind(pandora);
        var cursorMeta = afterNewLeaf.PackGpu()[0];
        check(cursorMeta[2] == 1 && cursorMeta[5] == 2 && cursorMeta[8] == 1 && cursorMeta[9] == 0 &&
            cursorMeta[12] == 1 && cursorMeta[13] == 1,
            "the personal stream packs one uncounted New Leaf draw before the counted Pandora draw");

        var grovePool = new[] { starter with { CardKey = target, Rarity = "Common" }, starter with { CardKey = other, Rarity = "Rare" } };
        var jointCondition = pandora with
        {
            Opening = TransformationOpening.None, MorphicGrove = true,
            EventScenario = new(authority, new("synthetic Grove", true, true, 4),
                [new("basic:0", starter, grovePool), new("basic:1", starter, grovePool)]),
            ResultRequirements = [new(["E.MORPHIC_GROVE", Pandora], Predicate.ContainsMultiset, 0, [target, target, target])]
        };
        var narrowPool = Enumerable.Repeat(pool[1], 31).Prepend(pool[0]).ToArray();
        var narrow = SearchCompiler.Compile(SearchQuery.Empty, context with
        {
            Authority = authority.WithEffectAuthority(effects with { TransformPool = narrowPool })
        });
        ScopedTransformationCountPlan Narrow(TransformationAggregateCondition condition) =>
            ScopedTransformationCountPlan.TryCreate(new(narrow,
                ExactSearchEvaluationProjection.Empty with { TransformationAggregate = condition.Normalize() },
                CombatRewardRoutePolicyContract.None, narrow.SemanticFingerprint))
                ?? throw new InvalidOperationException("The narrow counted stream must bind");
        var eightAcrossTwelve = jointCondition with
        {
            PandoraCountOverride = 10,
            ResultRequirements = [new(["E.MORPHIC_GROVE", Pandora], Predicate.ContainsMultiset, 0,
                Enumerable.Repeat(target, 8).ToArray())]
        };
        check(Narrow(eightAcrossTwelve).CompileRequiredDrawPrefix() is { Draws: 7, Minimum: 3 },
            "ten Pandora and two Grove draws allow five target copies outside the first seven Pandora draws");
        check(Narrow(eightAcrossTwelve with
        {
            ResultRequirements = [new(["E.MORPHIC_GROVE", Pandora], Predicate.ContainsMultiset, 0, [target, target])]
        }).CompileRequiredDrawPrefix() is null, "the Grove alone can supply both requested copies");
        check(Narrow(eightAcrossTwelve with { Opening = TransformationOpening.NewLeaf }).CompileRequiredDrawPrefix()
                is { Skip: 1, Draws: 7, Minimum: 3 },
            "New Leaf advances the stream without contributing to the Pandora and Grove row");
        var extended = Narrow(eightAcrossTwelve with { Opening = TransformationOpening.NewLeaf })
            .CompileRequiredDrawPrefix()!.ExtendToBlockLimit();
        check(extended is { Skip: 1, Draws: 10, Minimum: 6 },
            "the pooled gate credits both Grove draws and stops before the next block");
        var ranges = TransformationCountPrefix.TryCompile(123, 10, 12, 8, 16, i => i is 0 or 15, skip: 1)!
            .ExtendToBlockLimit();
        int valid = 0, rejected = 0;
        for (ulong root = 0; root < 65536; root++)
        {
            var rng = new Xoshiro256StarStar(root + 123);
            rng.NextUInt64();
            int copies = 0;
            for (int i = 0; i < 10; i++)
                if (rng.NextInt(16) is 0 or 15) copies++;
            bool possible = ranges.MayMatch(root);
            if (!possible) rejected++;
            if (copies < 6) continue;
            valid++;
            check(possible, "the extended two-range gate must keep every exact six-copy possibility");
        }
        check(valid > 0 && rejected > 0, "the extended gate covers both matches and rejections");
        var twoCards = TransformationCountPrefix.TryCompile(123, 3, 3, 2, 80,
            i => i is 4 or 40);
        check(twoCards is { Draws: 3, Minimum: 2, IntervalCount: 2 },
            "three draws for two different target cards can miss either card on the first draw");
        check(twoCards!.EstimateReplayFraction() is > 0.0018 and < 0.0019,
            "the price credits two of three draws in either of two narrow ranges");
        var scattered = TransformationCountPrefix.TryCompile(123, 8, 8, 6, 80, i => i is 0 or 40 or 79, skip: 2);
        check(scattered is { Skip: 2, Draws: 5, Minimum: 3, UsesMask: true },
            "a scattered pool keeps one upper-word mask independent of target count");
        foreach (int rank in new[] { 0, 40, 79 })
        {
            var lower = NeowStaticDrawGateCompiler.Binary64Boundary(rank, 80);
            var upper = NeowStaticDrawGateCompiler.Binary64Boundary(rank + 1, 80);
            var (start, width) = XoshiroDrawHighWord.MayMatchRange(lower, upper);
            foreach (uint edge in new[] { start, unchecked(start + (uint)width - 1) })
            {
                int bucket = (int)(edge >> 22);
                check((scattered!.Words[2 + bucket / 32] & (1u << (bucket % 32))) != 0,
                    "both outward-rounded endpoints survive, including the wrap before rank zero");
            }
        }
        check(TransformationCountPrefix.TryCompile(1, 12, 12, 3, 4, _ => true) is null,
            "a full pool cannot reject any draw");
        var joint = Bind(jointCondition);
        check(joint.PackGpu()[0][2] == 2, "Grove and Pandora pack separate streams");

        check(joint.EstimateWork() is { Survival: 0.125 }, "three fair draws must supply all three targets from the two streams");
        var capturedWorld = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context.Authority.WorldAuthority;
        var probabilityContext = context with { Authority = authority.WithWorldAuthority(capturedWorld) };
        CheckScopedProbability(probabilityContext, jointCondition, check);
        CheckBonesOrderProbabilities(probabilityContext, jointCondition, check);
        CheckMixedFamilyBodies(probabilityContext, jointCondition, check);

        var star = jointCondition with
        {
            Opening = TransformationOpening.NewLeaf, AncientSource = TransformationAncientSource.Astrolabe,
            PandoraCountOverride = null,
            ResultRequirements = [new(["N.NewLeaf", Astrolabe, "E.MORPHIC_GROVE"], Predicate.ContainsMultiset, 0, [target, target, target])]
        };
        var starJoint = Bind(star);
        var starOnly = Bind(star with { ResultRequirements = [new([Astrolabe], Predicate.ContainsMultiset, 0, [target])] });
        check(starJoint.EstimateWork() is { Survival: 0.65625 } && starOnly.EstimateWork() is { Survival: 0.875 },
            "Astrolabe counts three rolls after New Leaf; Grove contributes two independent rolls only when included");

        int aboveDeck = effects.OrderedDeck!.Count + 1;
        var overridePlan = Bind(pandora with
        {
            Opening = TransformationOpening.None, PandoraCountOverride = aboveDeck,
            ResultRequirements = [new([Pandora], Predicate.ContainsMultiset, 0, [target])]
        });
        var interval = overridePlan.CompileDrawInterval() ??
            throw new InvalidOperationException("Fixed single-pool count must bind the draw interval");
        check(afterNewLeaf.CompileDrawInterval() is null && joint.CompileDrawInterval() is null,
            "interval cannot ignore prior draws or multiple contributing streams");
        check(overridePlan.PackGpu()[0][8] == aboveDeck, "the authored Pandora count can exceed the captured deck size");
        int changed = 0, shared = 0;
        var jointSupply = joint.CompileSupplyCheck();
        var afterLeafSupply = afterNewLeaf.CompileSupplyCheck();
        for (ulong root = 0; root < 64; root++)
        {
            var personal = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
            bool first = personal.NextInt(2) == 0;
            bool second = personal.NextInt(2) == 0;
            if (first != second) changed++;
            check(afterNewLeaf.Matches(root) == second, "New Leaf advances Pandora even when only Pandora counts");
            check(afterLeafSupply(root) == second, "CPU supply skips the opening output but advances its stream");
            var local = Beta109WorldRng.CreateEventLocal(root, 0, true, Beta111MorphicGroveProjector.EventEntry);
            bool grove = local.NextInt(2, "first committed basic") == 0 && local.NextInt(2, "second committed basic") == 0;
            if (first && grove) shared++;
            check(jointSupply(root) == (first && grove), "CPU supply credits both event draws and the independent Ancient draw");
            check(joint.Matches(root) == (first && grove), "three targets require both Grove draws and the independent Pandora draw");
            bool supplied = first || second;
            for (int i = 2; i < aboveDeck; i++) supplied |= personal.NextInt(2) == 0;
            check(overridePlan.Matches(root) == supplied, "authored Pandora draws execute without a deck-size veto");
            check(interval.Matches(root) == supplied, "CPU interval can stop without changing the minimum copy predicate");

            var starRng = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
            int leafHits = starRng.NextInt(2) == 0 ? 1 : 0;
            int starHits = 0;
            for (int draw = 0; draw < 3; draw++) if (starRng.NextInt(2) == 0) starHits++;
            var groveRng = Beta109WorldRng.CreateEventLocal(root, 0, true, Beta111MorphicGroveProjector.EventEntry);
            int eventHits = (groveRng.NextInt(2, "first committed basic") == 0 ? 1 : 0) +
                (groveRng.NextInt(2, "second committed basic") == 0 ? 1 : 0);
            check(starJoint.Matches(root) == (leafHits + starHits + eventHits >= 3),
                "scoped New Leaf, Astrolabe and Grove count each included source on its own stream");
            check(starOnly.Matches(root) == (starHits > 0), "Astrolabe-only scope skips the New Leaf draw and excludes Grove");
        }
        check(changed > 0 && shared is > 0 and < 64, "fixture distinguishes the opening cursor and exercises joint hits and misses");
        CheckScopedEventStreams(jointCondition, target, TryBind, check);
    }

    private static void CheckTrialWithoutSecondPool(SearchContext context, MorphicGroveCard starter,
        MorphicGroveCard offered, Action<bool, string> check)
    {
        var scenario = new MorphicGroveScenario(context.Authority, new("Authored Trial and Symbiote", true, false, null),
            [new("basic:0", starter, [offered]), new("basic:1", starter, null)]);
        var trial = new EventResultSearchCondition(EventResultConditionKind.TrialNondescriptInitialBasicsContains,
            offered.CardKey) { MorphicGroveScenario = scenario };
        var aggregate = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
            false, false, false, Predicate.ContainsMultiset, 0, [offered.CardKey])
        {
            EventScenario = scenario, TrialNondescript = true, Symbiote = true,
            ResultRequirements = [new(["E.SYMBIOTE"], Predicate.ContainsMultiset, 0, [offered.CardKey])]
        };
        SearchModel Prepare(SearchQuery query) => SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
            new SearchRunOptions("000000000000", 16, int.MaxValue, 1)).Plan!.Model;
        var eventModel = Prepare(SearchQuery.Empty with { EventResultConditions = [trial] });
        var aggregateModel = Prepare(SearchQuery.Empty with { TransformationAggregate = aggregate });
        var unknownOnly = Prepare(SearchQuery.Empty with { TransformationAggregate = aggregate with
        {
            ResultRequirements = [new(["E.TRIAL"], Predicate.ContainsMultiset, 0, [offered.CardKey, offered.CardKey])]
        } });
        var caseGate = ScopedTransformationGeneralPlan.TryCreate(unknownOnly, out _, allowPartial: true);
        check(caseGate?.PartialCoverage?.Contains("CheckedRows=0/1", StringComparison.Ordinal) == true &&
            caseGate.PackGpu()[0][0] == 0, "a missing Trial pair still admits its independent case to GPU");
        var cases = new HashSet<bool>();
        for (ulong root = 0; root < 16; root++)
        {
            bool nondescript = Beta109WorldRng.CreateEventLocal(root, 0, false, "TRIAL").NextInt(3, "Accept:case") == 2;
            cases.Add(nondescript);
            check(caseGate!.Matches(root) == nondescript, "a case-only GPU predicate keeps unknown Trial results");
            var trialVerdict = ProductionExactSearchEvaluator.Evaluate(unknownOnly, TrustedRootHashInput.RootOnly(root)).Evaluation.Disposition;
            check(trialVerdict == (nondescript ? SearchDisposition.Unknown : SearchDisposition.NoMatch),
                "the remaining unknown Trial card is still confirmed only by Exact");
            var input = TrustedRootHashInput.RootOnly(root);
            var aggregateVerdict = ProductionExactSearchEvaluator.Evaluate(aggregateModel, input).Evaluation.Disposition;
            check(aggregateVerdict == (nondescript ? SearchDisposition.Match : SearchDisposition.NoMatch),
                $"root {root}: a confirmed Symbiote target still requires the selected Trial case, got {aggregateVerdict}");
            var eventVerdict = ProductionExactSearchEvaluator.Evaluate(eventModel, input).Evaluation.Disposition;
            check(eventVerdict == (nondescript ? SearchDisposition.Unknown : SearchDisposition.NoMatch),
                $"root {root}: the Trial case is knowable independently of its second card pool, got {eventVerdict}");
        }
        check(cases.Count == 2, "the interval exercises the required case and a wrong case");
    }

    private static void CheckScopedProbability(SearchContext context, TransformationAggregateCondition joint,
        Action<bool, string> check)
    {
        SearchProbabilityQuickView View(SearchQuery query) =>
            SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query, context));
        double? TransformationRow(SearchProbabilityQuickView view) =>
            view.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability;

        ModelKey darv = new("EVENT", "DARV");
        ModelKey box = new("RELIC", "PANDORAS_BOX");
        var prerequisites = SearchQuery.Empty with
        {
            OpeningRoute = new(BaseGameModelKeys.Relics.NewLeaf),
            AncientBranches = [new(2, darv, [box], [])]
        };
        var query = prerequisites with { TransformationAggregate = joint with { Opening = TransformationOpening.NewLeaf } };
        // New Leaf advances the stream. Only Grove's two draws and Pandora's one
        // contribute to this requirement, and all three must hit the target.
        var explicitView = View(query);
        var explicitMass = View(prerequisites).TotalProbability;
        check(TransformationRow(explicitView) == 0.125 && explicitMass is > 0 and < 1 &&
            explicitView.TotalProbability is { } total && Math.Abs(total / explicitMass.Value - 0.125) < 1e-12,
            $"the quick view counts the combined Grove and Pandora draws once, conditional on New Leaf and Darv offering Pandora (parents {explicitMass:R}, total {explicitView.TotalProbability:R}, rows {string.Join(", ", explicitView.Rows)})");
        var impliedView = View(query with { OpeningRoute = null, AncientBranches = [new(2, darv, [], [])] });
        check(impliedView.TotalProbability is { } implied && explicitView.TotalProbability is { } authored &&
            Math.Abs(implied / authored - 1) < 1e-12 &&
            impliedView.Rows.Single(r => r.Kind == SearchProbabilityRowKind.Neow).Probability ==
            explicitView.Rows.Single(r => r.Kind == SearchProbabilityRowKind.Neow).Probability,
            "T's mandatory opening and menu option have the same mass when authored only on T");

        var partialView = View(query with { ElitePrefixResearch = new(1, 3) });
        check(partialView.Status == SearchProbabilityQuickViewStatus.Partial && partialView.TotalProbability is null &&
            TransformationRow(partialView) == 0.125,
            "the quick view retains the known conditional T row when another requirement has no probability model");

        var groveOpening = prerequisites with
        {
            AncientBranches = [],
            EventSequenceConstraints = [new(1, null, SearchSequenceRangeMode.FirstN, 3, new([new("EVENT", "MORPHIC_GROVE")], [], []))]
        };
        var openingAndGrove = View(groveOpening).TotalProbability;
        var implicitMenu = View(groveOpening with { TransformationAggregate = query.TransformationAggregate });
        var menuOnly = View(SearchQuery.Empty with { LegacyWorld = SearchQuery.Empty.LegacyWorld with
        {
            AncientOptionFilters = [new(2, new([], [box], []))]
        } }).TotalProbability;
        check(menuOnly is > 0 and < 1 && implicitMenu.Rows.Single(r => r.Kind == SearchProbabilityRowKind.Ancient).Probability is { } menuRow &&
            Math.Abs(menuRow / menuOnly.Value - 1) < 1e-12,
            "an implicit Act 2 Pandora menu without an authored Ancient identity has its own unconditional offer row");
        check(openingAndGrove is > 0 && TransformationRow(implicitMenu) == 0.125 &&
            (implicitMenu.TotalProbability is null || implicitMenu.TotalProbability < openingAndGrove * 0.125),
            $"T still requires the Act 2 Pandora offer when only Grove's first-three position is authored on W (before T {openingAndGrove:R}, total {implicitMenu.TotalProbability:R})");

        var trial = joint with { TrialNondescript = true };
        var trialConflict = View(query with
        {
            TransformationAggregate = trial,
            EventResultConditions = [new(EventResultConditionKind.EventRelicRarityRoll, new("EVENT", "TRIAL"))
            {
                RelicRarityBranch = EventRelicRarityBranch.MerchantGuilty, RelicRaritySelection = EventRelicRaritySelection.First,
                RelicRarity = EffectRelicRarity.Uncommon
            }]
        });
        check(trialConflict.TotalProbability == 0, "the Trial cannot both transform initial cards and find the merchant guilty");

        CheckOverlappingProbabilities(query, explicitMass!.Value, View, check);
    }

    private static void CheckOverlappingProbabilities(SearchQuery query, double parentMass, Func<SearchQuery, SearchProbabilityQuickView> view,
        Action<bool, string> check)
    {
        const string grove = "E.MORPHIC_GROVE";
        var aggregate = query.TransformationAggregate!;
        var pool = aggregate.EventScenario!.Targets[0].OrderedSourceCandidates!;
        var common = pool.Single(card => card.Rarity == "Common").CardKey;
        var rare = pool.Single(card => card.Rarity == "Rare").CardKey;
        string[] both = [grove, Pandora];

        // Enumerate the two Grove draws, one Pandora draw and three possible Trial cases.
        // Each oracle describes the physical cards, independently of the production requirement matcher.
        void Compare(string name, TransformationResultRequirement[] requirements, Func<int, bool, bool> accepts, bool trial = false)
        {
            var outcomes = from first in pool from second in pool from box in pool from trialCase in Enumerable.Range(0, 3)
                           let groveRares = (first.CardKey == rare ? 1 : 0) + (second.CardKey == rare ? 1 : 0)
                           select (!trial || trialCase == 2) && accepts(groveRares, box.CardKey == rare);
            double expected = outcomes.Count(hit => hit) / 24d;
            var result = view(query with { TransformationAggregate = aggregate with
            {
                ResultRequirements = requirements, TrialNondescript = trial
            } });
            var actual = result.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability;
            check(actual is { } local && Math.Abs(local - expected) < 1e-12 &&
                result.TotalProbability is { } total && Math.Abs(total / parentMass - expected) < 1e-12,
                $"{name}: 24 equiprobable outcomes give {expected:R}, T row {actual:R}, total {result.TotalProbability:R}");
        }

        Compare("one Grove card satisfies both overlapping target scopes",
            [new([grove], Predicate.ContainsMultiset, 0, [rare]), new(both, Predicate.ContainsMultiset, 0, [rare])],
            (groveRares, _) => groveRares >= 1);
        Compare("a single Pandora card cannot satisfy two distinct identities",
            [new([Pandora], Predicate.ContainsMultiset, 0, [common]), new([Pandora], Predicate.ContainsMultiset, 0, [rare])],
            (_, _) => false);
        Compare("two rare copies can be supplied across sources alongside a Grove common",
            [new([grove], Predicate.ContainsMultiset, 0, [common]), new(both, Predicate.ContainsMultiset, 0, [rare, rare])],
            (groveRares, boxRare) => groveRares == 1 && boxRare);
        Compare("different named targets share a rare-count requirement",
            [new(both, Predicate.ContainsMultisetAndRareCount, 2, [common, rare])],
            (groveRares, boxRare) => groveRares + (boxRare ? 1 : 0) == 2);
        Compare("named cards are assigned before requiring all remaining cards to be rare",
            [new(both, Predicate.ContainsMultisetAndRemainingRare, 0, [common, rare]), new([Pandora], Predicate.RareCountAtLeast, 1, [])],
            (groveRares, boxRare) => groveRares == 1 && boxRare);
        Compare("the Trial case is required once even when only Pandora's card is counted",
            [new([Pandora], Predicate.RareCountAtLeast, 1, []), new([Pandora], Predicate.ContainsMultiset, 0, [rare])],
            (_, boxRare) => boxRare, trial: true);
    }

    private static void CheckBonesOrderProbabilities(SearchContext context, TransformationAggregateCondition joint, Action<bool, string> check)
    {
        const string bones = "N.BonesLeafyNewLeaf";
        var relics = BaseGameModelKeys.Relics.NeowsBones;
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var newLeaf = BaseGameModelKeys.Relics.NewLeaf;
        var effects = context.Authority.EffectAuthority!;
        var pool = effects.TransformPool!;
        var common = pool.Single(card => card.Rarity == EffectCardRarity.Common);
        var rare = pool.Single(card => card.Rarity == EffectCardRarity.Rare);
        SearchQuery Request(TransformationAggregateCondition condition, ModelKey companion)
        {
            bool reverse = condition.PickupOrder is TransformationPickupOrder.NewLeafThenLeafy or TransformationPickupOrder.CompanionThenLeafy;
            return SearchQuery.Empty with
            {
                OpeningRoute = new(relics),
                OpeningRouteRelicRequirement = new(relics, reverse ? [companion, leafy] : [leafy, companion],
                    condition.PickupOrder == TransformationPickupOrder.Any ? BonesRouteOrderMode.AnyOrder : BonesRouteOrderMode.ExactOrder),
                AncientBranches = condition.UsesAncient ? [new(2, new("EVENT", "DARV"), [condition.RequiredAncientKey], [])] : [],
                TransformationAggregate = condition
            };
        }
        var opening = joint with
        {
            Opening = TransformationOpening.BonesLeafyNewLeaf, MorphicGrove = false, EventScenario = null,
            AncientSource = TransformationAncientSource.None, AncientAct = 0, PandoraCountOverride = null,
            ResultRequirements = [new([bones], Predicate.ContainsMultiset, 0, [rare.CardKey, rare.CardKey])]
        };
        // A captured modded companion can be absent from the legacy N numeric ID table.
        // Vanilla Exact still checks the actual offer. T only contributes the two card rolls.
        var modded = new ModelKey("RELIC", "SCOPED_TEST_MOD_PICKUP");
        var moddedAuthority = context.Authority.WithEffectAuthority(effects with { BonesEligibleRelics = [leafy, modded] });
        var moddedContext = context with { Authority = moddedAuthority };
        var legacySingleRow = opening with
        {
            Opening = TransformationOpening.BonesLeafyOther, CompanionRelic = modded,
            PickupOrder = TransformationPickupOrder.Any, ResultRequirements = [],
            Predicate = Predicate.ContainsMultiset, MinimumRareCount = 0, TargetMultiset = [rare.CardKey]
        };
        var moddedQuery = SearchCompiler.Compile(Request(legacySingleRow, modded), moddedContext);
        var moddedModel = new SearchModel(moddedQuery, CompiledSearchEvaluationProjector.Project(moddedQuery).Evaluation,
            CombatRewardRoutePolicyContract.None, moddedQuery.SemanticFingerprint);
        check(TransformationAggregateFamily.TryCreate(moddedModel, new(1, false, MapLossyOptions.Default), out var promoted) &&
            promoted is { UsesGpu: true } && promoted.PhysicalRevision.Contains("NecessaryRows", StringComparison.Ordinal),
            "a mod companion outside the identity table leaves a single implicit T row on GPU");
        check(!TransformationAggregateFamily.TryCreate(moddedModel, new(1, true, MapLossyOptions.Default), out var skip) ||
            skip is not { UsesGpu: true }, "a candidate-only run does not silently drop the opening obligation");
        var optional = ScopedTransformationGeneralPlan.TryCreate(moddedModel, out _, allowPartial: true) ?? throw new InvalidOperationException("Missing modded numerical T");
        int positives = 0, removed = 0;
        for (ulong root = 0; root < 256; root++)
        {
            var disposition = TransformationAggregateValidator.Evaluate(moddedModel, root, moddedAuthority).Disposition;
            if (disposition == SearchDisposition.Match) positives++;
            if (!optional.Matches(root)) removed++;
            check(optional.Matches(root) || disposition == SearchDisposition.NoMatch,
                "the GPU card check keeps every exact modded companion hit and unresolved candidate");
        }
        check(positives > 0 && removed > 0, "the modded companion fixture has nonempty hits and misses");

        // Tied ordinals retain capture order for Leafy and Pandora. New Leaf
        // resolves the tie by card identity, producing the opposite rank order.
        var orderedPools = effects with
        {
            TransformPool = [rare with { PoolOrder = 0 }, common with { PoolOrder = 0 }],
            SnapshotFingerprint = effects.SnapshotFingerprint + ":tied-transform-ordinals"
        };
        var different = context with { Authority = context.Authority.WithEffectAuthority(orderedPools) };
        foreach (bool samePools in new[] { true, false })
        foreach (bool laterSources in new[] { false, true })
        {
            var selected = samePools ? context : different;
            var condition = laterSources ? joint with
            {
                Opening = opening.Opening,
                ResultRequirements = [.. opening.ResultRequirements,
                    new([bones, "E.MORPHIC_GROVE"], Predicate.RareCountAtLeast, 3, []),
                    new([bones, Pandora], Predicate.ContainsMultiset, 0, [common.CardKey, common.CardKey])]
            } : opening;

            // Encode each word by Leafy's rare outcome. New Leaf maps that same
            // word to the opposite outcome in the tied-ordinal capture.
            // Grove and the subsequent Pandora draw are shared by both witnesses.
            var paths = (from a in new[] { 0, 1 } from b in new[] { 0, 1 } from c in new[] { 0, 1 }
                         from e1 in new[] { 0, 1 } from e2 in new[] { 0, 1 }
                         from box in new[] { 0, 1 }
                         let left = a + b + (samePools ? c : 1 - c)
                         let right = (samePools ? a : 1 - a) + b + c
                         let leftEnough = left >= 2 && (!laterSources || left + e1 + e2 >= 3)
                         let rightEnough = right >= 2 && (!laterSources || right + e1 + e2 >= 3)
                         let leftCommons = !laterSources || 4 - left - box >= 2
                         let rightCommons = !laterSources || 4 - right - box >= 2
                         select (Left: leftEnough && leftCommons, Right: rightEnough && rightCommons,
                             EachRowFindsAnOrder: (leftEnough || rightEnough) && (leftCommons || rightCommons),
                             FourRaresWithGrove: left + e1 + e2 >= 4 || right + e1 + e2 >= 4)).ToArray();
            check(paths.Any(p => p.Left && p.Right) && (samePools ? paths.All(p => p.Left == p.Right) :
                paths.Any(p => p.Left && !p.Right) && paths.Any(p => !p.Left && p.Right)),
                "the shared-word oracle exercises equivalent, distinct and overlapping acquisition witnesses");
            if (!samePools && laterSources)
                check(paths.Any(p => p.EachRowFindsAnOrder && !p.Left && !p.Right),
                    "some roots have an individual witness for each scope but no acquisition order that satisfies all scopes");
            foreach (var order in new[] { TransformationPickupOrder.LeafyThenNewLeaf, TransformationPickupOrder.NewLeafThenLeafy, TransformationPickupOrder.Any })
            {
                double expected = paths.Count(p => order switch
                {
                    TransformationPickupOrder.LeafyThenNewLeaf => p.Left,
                    TransformationPickupOrder.NewLeafThenLeafy => p.Right,
                    _ => p.Left || p.Right
                }) / (double)paths.Length;
                var query = Request(condition with { PickupOrder = order }, newLeaf);
                var compiled = SearchCompiler.Compile(query, selected);
                var model = new SearchModel(compiled, CompiledSearchEvaluationProjector.Project(compiled).Evaluation,
                    CombatRewardRoutePolicyContract.None, compiled.SemanticFingerprint);
                var jointPlan = ScopedTransformationGeneralPlan.TryCreate(model, out var issue);
                if (samePools || order != TransformationPickupOrder.Any)
                    check(jointPlan is not null, $"GPU joint binds the fixed/equivalent Bones draw sequence: {issue}");
                else
                    check(jointPlan is null && issue == "T.BonesDistinctPickupOrdersRequireJointReplay",
                        "two different Bones draw sequences retain their ordered CPU witnesses");
                var preview = !samePools && laterSources && order == TransformationPickupOrder.Any
                    ? WorkbenchProbabilityPreview.Compute(compiled, 1, 1, true).View!
                    : SearchProbabilityPresentationBuilder.Build(compiled);
                var parents = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query with { TransformationAggregate = null }, selected));
                var t = preview.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability;
                check(t is { } local && Math.Abs(local - expected) < 1e-12 && parents.TotalProbability is > 0 &&
                    preview.TotalProbability is { } total && Math.Abs(total / parents.TotalProbability.Value - expected) < 1e-12,
                    $"Bones {order}, equal pools {samePools}, shared E/A {laterSources}: expected {expected:R}, T {t:R}, parents {parents.TotalProbability:R}, total {preview.TotalProbability:R}");
                if (order != TransformationPickupOrder.Any || laterSources) continue;
                var tOnly = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query with
                    { OpeningRoute = null, OpeningRouteRelicRequirement = null }, selected));
                var namedPair = parents.Rows.Single(row => row.Kind == SearchProbabilityRowKind.Neow).Probability;
                check(tOnly.Rows.Single(row => row.Kind == SearchProbabilityRowKind.Neow).Probability is { } implicitPair &&
                    namedPair is > 0 && Math.Abs(implicitPair / namedPair.Value - 1) < 1e-12 &&
                    tOnly.TotalProbability is { } implicitTotal && preview.TotalProbability is { } explicitTotal &&
                    Math.Abs(implicitTotal / explicitTotal - 1) < 1e-12,
                    "selecting the Bones pair only on T pays the same two-relic offer and shows it on the N row");
                foreach (bool grove in new[] { false, true })
                {
                    var legacy = opening with
                    {
                        ResultRequirements = [], Predicate = Predicate.RareCountAtLeast, MinimumRareCount = grove ? 4 : 2,
                        TargetMultiset = [], MorphicGrove = grove, EventScenario = grove ? joint.EventScenario : null
                    };
                    var old = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(Request(legacy, newLeaf), selected));
                    double legacyExpected = grove ? paths.Count(p => p.FourRaresWithGrove) / (double)paths.Length : expected;
                    check(old.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability is { } oldLocal &&
                        Math.Abs(oldLocal - legacyExpected) < 1e-12 && old.TotalProbability is { } oldTotal &&
                        Math.Abs(oldTotal / parents.TotalProbability!.Value - legacyExpected) < 1e-12,
                        $"legacy unrestricted Bones rare-count, with Grove {grove}, equal pools {samePools}: expected {legacyExpected:R}, total {old.TotalProbability:R}");
                }
            }
        }
        var capsule = BaseGameModelKeys.Relics.LargeCapsule;
        var capsulePair = opening with
        {
            Opening = TransformationOpening.BonesLeafyOther, CompanionRelic = capsule, PickupOrder = TransformationPickupOrder.CompanionThenLeafy,
            ResultRequirements = [new(["N.BonesLeafyOther"], Predicate.ContainsMultiset, 0, [rare.CardKey])]
        };
        var pair = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(Request(capsulePair, capsule), context));
        var reverse = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(Request(capsulePair with
            { PickupOrder = TransformationPickupOrder.LeafyThenCompanion }, capsule), context));
        var forwardT = pair.Rows.Single(r => r.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability;
        check(pair.TotalProbability > 0 && pair.Rows.Any(r => r.Kind == SearchProbabilityRowKind.Neow && r.Probability > 0) &&
            forwardT > 0 && forwardT == reverse.Rows.Single(r => r.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability,
            "Capsule consumes no declared transform opportunity in either order; the pair offer is priced separately");
        foreach (var (ancient, source, draws) in new[] { (TransformationAncientSource.PandorasBox, Pandora, 1),
                                                         (TransformationAncientSource.Astrolabe, Astrolabe, 3) })
        {
            var ancientOnly = joint with
            {
                Opening = TransformationOpening.None, AncientSource = ancient, MorphicGrove = false, EventScenario = null,
                PandoraCountOverride = ancient == TransformationAncientSource.PandorasBox ? draws : null,
                ResultRequirements = [new([source], Predicate.ContainsMultiset, 0, [rare.CardKey])]
            };
            var query = Request(ancientOnly, newLeaf);
            var parents = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query with { TransformationAggregate = null }, different));
            var view = SearchProbabilityPresentationBuilder.Build(SearchCompiler.Compile(query, different));
            double expected = 1 - Math.Pow(0.5, draws);
            check(view.Rows.Single(row => row.Kind == SearchProbabilityRowKind.TransformationAggregate).Probability == expected &&
                parents.TotalProbability is > 0 && view.TotalProbability is { } total &&
                Math.Abs(total / parents.TotalProbability.Value - expected) < 1e-12,
                $"Bones selected only on N advances the shared stream while T counts just {draws} {source} draws");
        }
    }

    private static void CheckMixedFamilyBodies(SearchContext context, TransformationAggregateCondition joint, Action<bool, string> check)
    {
        const string grove = "E.MORPHIC_GROVE";
        var pool = joint.EventScenario!.Targets[0].OrderedSourceCandidates!;
        var common = pool.Single(card => card.Rarity == "Common").CardKey;
        var rare = pool.Single(card => card.Rarity == "Rare").CardKey;
        string[] both = [grove, Pandora];
        var effects = context.Authority.EffectAuthority!;
        var authority = context.Authority.WithEffectAuthority(effects with
        {
            SharedRelicPoolSource = effects.SharedRelicPoolSource!.Select(r => r with { SourceAssembly = "sts2", SourceModId = null }).ToArray(),
            CharacterRelicPoolSource = []
        });
        SearchModel Model(TransformationAggregateCondition condition)
        {
            var query = SearchQuery.Empty with
            {
                OpeningRoute = new(condition.UsesNeow ? condition.RequiredOpeningKey : BaseGameModelKeys.Relics.LargeCapsule),
                AncientBranches = [new(2, new("EVENT", "DARV"), [new("RELIC", "PANDORAS_BOX")], [])],
                TransformationAggregate = condition
            };
            var compiled = SearchCompiler.Compile(query, context with { Authority = authority });
            return new(compiled, CompiledSearchEvaluationProjector.Project(compiled).Evaluation, CombatRewardRoutePolicyContract.None,
                compiled.SemanticFingerprint);
        }
        void Compare(string name, TransformationAggregateCondition source, TransformationResultRequirement[] requirements,
            Func<ulong, int, int, bool> accepts, bool singleTarget = false)
        {
            var model = Model(source with { ResultRequirements = requirements });
            Func<ulong, bool> reference;
            if (singleTarget)
            {
                var count = ScopedTransformationCountPlan.TryCreate(model) ??
                    throw new InvalidOperationException(name + " did not bind the same-card kernel");
                reference = count.Matches;
            }
            else
            {
                var jointPlan = ScopedTransformationGeneralPlan.TryCreate(model, out var reason) ??
                    throw new InvalidOperationException(name + " did not bind the general kernel: " + reason);
                reference = jointPlan.Matches;
            }
            check(TransformationAggregateFamily.TryCreate(model, new(1, false, MapLossyOptions.Default), out var body) &&
                body is { UsesGpu: true } && (singleTarget || body.PhysicalRevision.Contains("ScopedJoint", StringComparison.Ordinal)),
                name + " selects its scoped GPU body through the public family");
            int hits = 0;
            for (ulong ordinal = 0; ordinal < 256; ordinal++)
            {
                ulong root = Beta111Profile.Instance.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(ordinal));
                var e = Beta109WorldRng.CreateEventLocal(root, 0, true, "MORPHIC_GROVE");
                int groveRares = e.NextInt(2, "first basic") + e.NextInt(2, "second basic");
                var a = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
                bool expected = accepts(root, groveRares, a.NextInt(2));
                check(reference(root) == expected, $"{name} disagrees with its own draws at ordinal {ordinal}");
                if (expected) hits++;
            }
            check(hits is > 0 and < 256, name + " exercises both outcomes");
        }
        Compare("rare target plus rare remainder", joint, [new(both, Predicate.ContainsMultisetAndRemainingRare, 0, [rare, rare])],
            (_, e, a) => e + a == 3, singleTarget: true);
        Compare("nonrare target cannot spill into the rare remainder", joint,
            [new(both, Predicate.ContainsMultisetAndRemainingRare, 0, [common, common])],
            (_, e, a) => e + a == 1, singleTarget: true);
        Compare("different named cards and overlapping rarity rows", joint,
            [new(both, Predicate.ContainsMultisetAndRareCount, 2, [common, rare]), new([grove], Predicate.ContainsMultiset, 0, [common])],
            (_, e, a) => e == 1 && a == 1);
        Compare("Pandora cannot supply a missing Grove rare", joint,
            [new([grove], Predicate.RareCountAtLeast, 2, []), new(both, Predicate.ContainsMultisetAndRemainingRare, 0, [common, rare])],
            (_, e, a) => e == 2 && a == 0);
        foreach (var scope in new[] { new[] { grove }, new[] { Pandora }, both })
        {
            bool usesGrove = scope.Contains(grove), usesPandora = scope.Contains(Pandora);
            Compare("a rare from " + string.Join("+", scope) + " alongside a Grove common", joint,
                [new(scope, Predicate.RareCountAtLeast, 1, []), new([grove], Predicate.ContainsMultiset, 0, [common])],
                (_, e, a) => (usesGrove ? e : 0) + (usesPandora ? a : 0) >= 1 && e < 2);
        }
        Compare("New Leaf and Pandora consume consecutive personal draws while Grove uses its own pair",
            joint with { Opening = TransformationOpening.NewLeaf },
            [new(["N.NewLeaf", grove], Predicate.ContainsMultiset, 0, [rare, rare]),
                new([Pandora], Predicate.ContainsMultiset, 0, [common])],
            (root, e, _) =>
            {
                var personal = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
                return personal.NextInt(2) + e >= 2 && personal.NextInt(2) == 0;
            });
        var events = joint with { AromaOfChaos = true, WhisperingHollow = true, Symbiote = true, TrialNondescript = true };
        Compare("three selected events and an uncounted Trial case", events,
            [new(["E.AROMA_OF_CHAOS", "E.WHISPERING_HOLLOW"], Predicate.ContainsMultiset, 0, [common, rare]),
                new(["E.SYMBIOTE"], Predicate.RareCountAtLeast, 1, [])],
            (root, _, _) =>
            {
                var trial = Beta109WorldRng.CreateEventLocal(root, 0, false, "TRIAL");
                var aroma = Beta109WorldRng.CreateEventLocal(root, 0, false, "AROMA_OF_CHAOS");
                var hollow = Beta109WorldRng.CreateEventLocal(root, 0, false, "WHISPERING_HOLLOW");
                var symbiote = Beta109WorldRng.CreateEventLocal(root, 0, false, "SYMBIOTE");
                _ = hollow.NextInt(19, "gold");
                return trial.NextInt(3, "case") == 2 && aroma.NextInt(2, "card") + hollow.NextInt(2, "card") == 1 &&
                    symbiote.NextInt(2, "card") == 1;
            });
        var missing = new MorphicGroveScenario(joint.EventScenario.Authority, joint.EventScenario.Premises,
            [joint.EventScenario.Targets[0], joint.EventScenario.Targets[1] with { OrderedSourceCandidates = null }]);
        var unclosed = Model(joint with { EventScenario = missing, ResultRequirements =
            [new([grove], Predicate.ContainsMultiset, 0, [common, rare]), new([Pandora], Predicate.RareCountAtLeast, 1, [])] });
        var independent = ScopedTransformationGeneralPlan.TryCreate(unclosed, out _, allowPartial: true);
        check(independent?.PartialCoverage?.Contains("CheckedRows=1/2", StringComparison.Ordinal) == true &&
            TransformationAggregateFamily.TryCreate(unclosed, new(1, false, MapLossyOptions.Default), out var partial) &&
            partial is { UsesGpu: true } && partial.PhysicalRevision.Contains("NecessaryRows", StringComparison.Ordinal),
            "a missing Grove pool still permits the independent Pandora row to run on the GPU");
        check(TransformationAggregateFamily.TryCreate(unclosed, new(1, true, MapLossyOptions.Default), out var candidateOnly) &&
            candidateOnly is { UsesGpu: false }, "candidate-only execution keeps its full CPU filter when a row is missing");
        for (ulong root = 0; root < 64; root++)
        {
            var rng = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
            bool pandoraRare = rng.NextInt(2) == 1;
            check(independent!.Matches(root) == pandoraRare, "only the independent Pandora row can reject this seed");
            var result = ProductionExactSearchEvaluator.Evaluate(unclosed, TrustedRootHashInput.RootOnly(root)).Evaluation;
            check(independent.Matches(root) || result.Disposition == SearchDisposition.NoMatch,
                "partial rows retain candidates with missing evidence");
        }
        var legacyAuthority = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Ironclad, 10, 0, 1, "0.111.0");
        var legacyContext = new SearchContext(RuntimeProfileId.Beta111, legacyAuthority.Character.CharacterKey, 10, legacyAuthority,
            new("0.111.0", "0.111.0", "beta", "transformation-scope-fixture", true, ""), SearchEvaluationAssumptions.BroadDefault);
        var legacyScenario = new MorphicGroveScenario(legacyAuthority, joint.EventScenario.Premises, joint.EventScenario.Targets);
        var legacyEvents = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
            true, false, true, Predicate.ContainsMultiset, 0, [common])
        {
            EventScenario = legacyScenario,
            ResultRequirements = [new([grove], Predicate.ContainsMultiset, 0, [common]),
                                  new(["E.WHISPERING_HOLLOW"], Predicate.RareCountAtLeast, 1, [])]
        };
        var compiledEvents = SearchCompiler.Compile(SearchQuery.Empty with { TransformationAggregate = legacyEvents }, legacyContext);
        var legacyModel = new SearchModel(compiledEvents, CompiledSearchEvaluationProjector.Project(compiledEvents).Evaluation,
            CombatRewardRoutePolicyContract.None, compiledEvents.SemanticFingerprint);
        var eventPlan = ScopedTransformationGeneralPlan.TryCreate(legacyModel, out string legacyReason);
        check(eventPlan is not null && eventPlan.PartialCoverage is null &&
            TransformationAggregateFamily.TryCreate(legacyModel, new(1, false, MapLossyOptions.Default), out var legacyBody) &&
            legacyBody is { UsesGpu: true }, "0.111 independent scoped event rows use their event streams: " + legacyReason);
        var eventCases = new HashSet<bool>();
        for (ulong root = 0; root < 64; root++)
        {
            bool hit = eventPlan!.Matches(root);
            eventCases.Add(hit);
            var verdict = ProductionExactSearchEvaluator.Evaluate(legacyModel, TrustedRootHashInput.RootOnly(root)).Evaluation;
            check(verdict.Disposition == (hit ? SearchDisposition.Match : SearchDisposition.NoMatch),
                "0.111 scoped events agree with full Exact");
        }
        check(eventCases.Count == 2, "old-version event rows exercise both outcomes");

        foreach (var (opening, key, source, stream) in new[]
        {
            (TransformationOpening.NewLeaf, BaseGameModelKeys.Relics.NewLeaf, "N.NewLeaf", "niche"),
            (TransformationOpening.LeafyPoultice, BaseGameModelKeys.Relics.LeafyPoultice, Leafy, "transformations")
        })
        {
            var legacyEffects = legacyAuthority.EffectAuthority! with { TransformPool = effects.TransformPool };
            var withOpening = legacyAuthority.WithEffectAuthority(legacyEffects);
            var scoped = legacyEvents with
            {
                Opening = opening,
                EventScenario = new(withOpening, legacyScenario.Premises, legacyScenario.Targets),
                ResultRequirements = [new([source], Predicate.ContainsMultiset, 0, [rare]),
                                      new([grove], Predicate.RareCountAtLeast, 1, [])]
            };
            var compiled = SearchCompiler.Compile(SearchQuery.Empty with { OpeningRoute = new(key), TransformationAggregate = scoped },
                legacyContext with { Authority = withOpening });
            var model = new SearchModel(compiled, CompiledSearchEvaluationProjector.Project(compiled).Evaluation,
                CombatRewardRoutePolicyContract.None, compiled.SemanticFingerprint);
            var plan = ScopedTransformationGeneralPlan.TryCreate(model, out string reason);
            check(plan is { PartialCoverage: null } && TransformationAggregateFamily.TryCreate(model,
                new(1, false, MapLossyOptions.Default), out var body) && body is { UsesGpu: true },
                "direct old-version pickup with event rows selects the joint GPU: " + reason);
            var pools = SearchOpeningTransformations.CapturePools(legacyEffects, key)!;
            int exactHits = 0, numericalHits = 0;
            for (ulong root = 0; root < 256; root++)
            {
                var rng = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, stream));
                bool openingHit = pools.Select(pool => pool[rng.NextInt(pool.Length)].CardKey).Contains(rare);
                var groveRng = Beta109WorldRng.CreateEventLocal(root, 0, true, "MORPHIC_GROVE");
                bool expected = openingHit && (groveRng.NextInt(2, "first") + groveRng.NextInt(2, "second") > 0);
                check(plan!.Matches(root) == expected, "legacy direct opening and Grove consume their respective streams");
                var verdict = TransformationAggregateValidator.Evaluate(model, root, withOpening);
                if (verdict.Disposition == SearchDisposition.Match) exactHits++;
                if (expected) numericalHits++;
                check(expected || verdict.Disposition == SearchDisposition.NoMatch, "numeric device rejection agrees with Exact");
            }
            check(exactHits > 0 && numericalHits < 256 && numericalHits > exactHits,
                "the old-version fixture exercises the independent opening offer and the stream predicates");
        }
    }

    private static void CheckScopedEventStreams(TransformationAggregateCondition joint, ModelKey target,
        Func<TransformationAggregateCondition, ScopedTransformationCountPlan?> tryBind, Action<bool, string> check)
    {
        const string aroma = "E.AROMA_OF_CHAOS", hollow = "E.WHISPERING_HOLLOW", symbiote = "E.SYMBIOTE", trial = "E.TRIAL";
        var scenario = joint.EventScenario!;
        var first = scenario.Targets[0];
        var second = scenario.Targets[1] with { OrderedSourceCandidates = [first.OrderedSourceCandidates![1]] };
        var singles = joint with
        {
            MorphicGrove = false, AromaOfChaos = true, WhisperingHollow = true, Symbiote = true,
            EventScenario = new(scenario.Authority, scenario.Premises, [first, second])
        };
        ScopedTransformationCountPlan Scope(TransformationAggregateCondition source, int minimum, params string[] counted) =>
            tryBind(source with { ResultRequirements = [new(counted, Predicate.ContainsMultiset, 0,
                Enumerable.Repeat(target, minimum).ToArray())] }) ??
            throw new InvalidOperationException("Synthetic event combination must bind");
        var aromaPair = Scope(singles, 2, Pandora, aroma);
        var hollowPair = Scope(singles, 2, Pandora, hollow);
        var symbiotePair = Scope(singles, 2, Pandora, symbiote);
        var aromaWork = aromaPair.EstimateWork()!.Value;
        var hollowWork = hollowPair.EstimateWork()!.Value;
        check(aromaWork.Survival == 0.25 && hollowWork.Survival == 0.25 && symbiotePair.EstimateWork()?.Survival == 0.25,
            "only the chosen one-draw event and Pandora contribute from the two fair pools");
        check(hollowWork.Draws > aromaWork.Draws, "Hollow prices the gold roll ahead of its replacement");

        var withTrial = singles with { TrialNondescript = true, EventScenario = scenario };
        var missingSecondPool = withTrial with
        {
            EventScenario = new(scenario.Authority, scenario.Premises,
                [first, scenario.Targets[1] with { OrderedSourceCandidates = null }]),
            ResultRequirements = [new([trial, Pandora], Predicate.ContainsMultiset, 0, [target])]
        };
        check(tryBind(missingSecondPool) is null, "Trial cards need both ordered pools before the GPU can reject a root");
        var independentGate = Scope(missingSecondPool, 1, Pandora);
        var trialAndSymbiote = Scope(withTrial, 3, Pandora, trial, symbiote);
        var trialGateOnly = Scope(withTrial, 1, Pandora);
        check(Math.Abs(trialAndSymbiote.EstimateWork()!.Value.Survival - 5d / 48) < 1e-12 &&
            Math.Abs(trialGateOnly.EstimateWork()!.Value.Survival - 1d / 6) < 1e-12,
            "the mandatory Trial case applies once, including when no Trial card is counted");

        int earlyHitRejected = 0, jointHit = 0, distinguishHollowPrefix = 0;
        for (ulong root = 0; root < 128; root++)
        {
            var personal = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "transformations"));
            bool boxHit = personal.NextInt(2) == 0;
            bool aromaHit = Beta109WorldRng.CreateEventLocal(root, 0, false, "AROMA_OF_CHAOS").NextInt(2, "LetGo") == 0;
            bool symbioteHit = Beta109WorldRng.CreateEventLocal(root, 0, false, "SYMBIOTE").NextInt(2, "transform") == 0;
            var hug = Beta109WorldRng.CreateEventLocal(root, 0, false, "WHISPERING_HOLLOW");
            hug.NextInt(19, "CalculateVars");
            bool hollowHit = hug.NextInt(2, "Hug") == 0;
            bool withoutPrefix = Beta109WorldRng.CreateEventLocal(root, 0, false, "WHISPERING_HOLLOW").NextInt(2, "Hug") == 0;
            if (boxHit && withoutPrefix != hollowHit) distinguishHollowPrefix++;
            check(aromaPair.Matches(root) == (boxHit && aromaHit) && hollowPair.Matches(root) == (boxHit && hollowHit) &&
                symbiotePair.Matches(root) == (boxHit && symbioteHit),
                "single-card events use their own seed, prefix and first target even with a different second pool");

            var court = Beta109WorldRng.CreateEventLocal(root, 0, false, "TRIAL");
            bool nondescript = court.NextInt(3, "Accept:case") == 2;
            int trialHits = (court.NextInt(2, "transform:0") == 0 ? 1 : 0) + (court.NextInt(2, "transform:1") == 0 ? 1 : 0);
            bool jointMatch = nondescript && trialHits + (boxHit ? 1 : 0) + (symbioteHit ? 1 : 0) >= 3;
            if (nondescript && trialHits == 1 && boxHit && symbioteHit) jointHit++;
            if (!nondescript && boxHit) earlyHitRejected++;
            check(trialAndSymbiote.Matches(root) == jointMatch && trialGateOnly.Matches(root) == (nondescript && boxHit),
                "an earlier card hit cannot bypass Trial, and excluded event cards cannot satisfy the threshold");
            check(independentGate.Matches(root) == (nondescript && boxHit),
                "an uncounted Trial case gate remains decidable when its second card pool is unknown");
        }
        check(earlyHitRejected > 0 && jointHit > 0 && distinguishHollowPrefix > 0,
            "the sample exercises early hits rejected by Trial, three-source hits and Hollow's consumed prefix");
    }

    private static void CheckRemainderOracle(TransformationAggregateCondition condition, int minimumTargetCount,
        Action<bool, string> check)
    {
        var sample = (from card in new ModelKey?[] { Common, Rare, null }
            from rarity in new bool?[] { false, true, null }
            select new Output(card, rarity)).ToArray();
        var outputs = new Output[condition.OpportunityCount];
        var targetLists = (from count in Enumerable.Range(minimumTargetCount, outputs.Length - minimumTargetCount + 1)
            from rareCount in Enumerable.Range(0, count + 1)
            select Enumerable.Repeat(Common, count - rareCount).Concat(Enumerable.Repeat(Rare, rareCount)).ToArray()).ToArray();

        void VisitOutputMultisets(int position, int firstSample)
        {
            if (position == outputs.Length)
            {
                foreach (var targets in targetLists)
                {
                    var expected = AssignmentOracle(targets, outputs);
                    var actual = TransformationAggregateValidator.EvaluateOutputs(condition with { TargetMultiset = targets }, outputs);
                    check(actual == expected, $"remaining-rare instance assignment expected {expected}, got {actual} for " +
                        $"[{string.Join(',', targets)}] with [{string.Join(',', outputs)}]");
                }
                return;
            }

            for (int index = firstSample; index < sample.Length; index++)
            {
                outputs[position] = sample[index];
                VisitOutputMultisets(position + 1, index);
            }
        }
        VisitOutputMultisets(0, 0);
    }

    private static SearchDisposition AssignmentOracle(ModelKey[] targets, Output[] outputs)
    {
        // Explore individual assignments. This deliberately does not use counts
        // or share the production matcher's rules for interchangeable copies.
        SearchDisposition Visit(int outputIndex, int filled, bool proven)
        {
            if (outputIndex == outputs.Length)
                return filled != (1 << targets.Length) - 1 ? SearchDisposition.NoMatch :
                    proven ? SearchDisposition.Match : SearchDisposition.Unknown;

            var output = outputs[outputIndex];
            var result = output.Rare == false ? SearchDisposition.NoMatch :
                Visit(outputIndex + 1, filled, proven && output.Rare == true);
            for (int target = 0; target < targets.Length && result != SearchDisposition.Match; target++)
            {
                int slot = 1 << target;
                if ((filled & slot) != 0 || output.Card is { } card && card != targets[target]) continue;
                var candidate = Visit(outputIndex + 1, filled | slot, proven && output.Card.HasValue);
                if (candidate != SearchDisposition.NoMatch) result = candidate;
            }
            return result;
        }

        return Visit(0, 0, true);
    }
}
