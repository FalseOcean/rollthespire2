using RolltheSpire2.Ui.Workspace;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Diagnostics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.FamilyExecution.TransformationCounts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Core.Events;

internal static class SearchFailureContinuationChecks
{
    private static int _checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Search failure continuation: " + message);
        _checks++;
    }

    internal static int Run() => RunAsync().GetAwaiter().GetResult();

    private static async Task<int> RunAsync()
    {
        var context = CombinationRegressionChecks.Ordinary();
        var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(SearchQuery.Empty, context),
            new("000000000000", 4, 10, 1));
        Check(compiled.Success && compiled.Plan is not null, "ordinary context compiles");
        var plan = compiled.Plan!;
        await CheckRejectionExamples(plan);
        await CheckMappedRange(plan);
        await CheckMappedParty();
        await CheckJointDraws();
        await CheckMappedRankBoundary();
        CheckCountDraws();
        CheckAncientFirstRanks();
        var (continuation, _) = await CheckPendingAndAcknowledgement(plan);
        await CheckResume(plan, continuation, failsAgain: false);
        await CheckResume(plan, continuation, failsAgain: true);
        await CheckLiveExactCheckpoint(plan);
        await CheckRecompiledPersistenceResume(plan);
        Console.WriteLine($"PASS search recovery: {_checks} checks");
        return 0;
    }

    private static async Task CheckRejectionExamples(PreparedSearch reference)
    {
        var plan = Recompile(reference, new("000000000000", 50, 50, 1));
        await using var session = Start(plan, (request, input) =>
        {
            var ordinal = Ordinal(input.CanonicalSeed);
            string reason = ordinal < 14 ? "ordinary" : $"distinct-{ordinal}";
            return new(null, null, request.Authority, SearchQueryEvaluation.NoMatch(reason), reason);
        });
        await Finish(session);
        var samples = session.RejectionExamples();
        Check(samples.Length == 22 && samples.Take(6).All(s => s.GetProperty("FailureCode").GetString() == "ordinary") &&
            samples.Skip(6).Select(s => s.GetProperty("FailureCode").GetString()).Distinct().Count() == 16 &&
            samples.Skip(6).Any(s => s.GetProperty("seed").GetString() == Seed(14)),
            "six early rejections plus bounded new reasons even after many identical failures");
        var summary = session.GetDiagnosticSummary();
        Check(summary.FailureReasonCounts.Count == 37 && summary.FailureReasonCounts["ordinary"] == 14 &&
            summary.RepresentativeSeeds["distinct-49"] == Seed(49) && session.GetProgress().ScannedCount == 50,
            "all counts and representative seeds remain independent of the detail limit");
    }

    private static async Task CheckMappedRankBoundary()
    {
        if (!OrdinarySearchData.TryGet("0.115.0", out var data)) throw new InvalidOperationException("Missing 0.115");
        var regent = BaseGameModelKeys.Characters.Regent;
        var context = CombinationRegressionChecks.Ordinary() with { CharacterKey = regent, Authority = data.Solo(regent, 10) };
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var target = new ModelKey("CARD", "COSMIC_INDIFFERENCE");
        var query = SearchQuery.Empty with
        {
            OpeningRoute = new(leafy),
            StructuredOpeningEffects = [new(leafy, NeowStructuredConditionKind.ExactUnorderedPair,
                NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [target, target], AllowDuplicateOutputs: true)]
        };
        const string seed = "5CV4D0XNSBHC2";
        var profile = Beta111Profile.Instance;
        var search = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
            new("000000000000", 1, 1, 1, AllowMappedCandidates: true, MappedStartOrdinal: 648, SeedRange: SearchSeedRange.Extended)).Plan!;
        Check(!ProductionSearchReplay.SerializeWorkload(search).Contains("mappedSourceIdentity", StringComparison.OrdinalIgnoreCase),
            "the original v1 cursor still opens with the strict pre-pin reader");
        var natural = search with { RunOptions = search.RunOptions with { SeedRange = SearchSeedRange.Natural } };
        Check(Math.Abs(search.EquivalentScanFactor - 80) < 1e-8 &&
            Math.Abs(natural.EquivalentScanFactor - 9.724) < .01 &&
            (natural with { CandidateSource = SearchCandidateSource.Text }).EquivalentScanFactor == 1,
            "same first draw, different delivery ranges, ordinary text scans remain unscaled");
        var n = NeowReplayPlan.Compile(search.Model, false);
        ulong root = search.CandidateSource.RootAt(648);
        Check(root == profile.ComputeRootSeed(seed) && NeowSingleplayerReplay.Matches(root, n) &&
            ProductionExactSearchEvaluator.Evaluate(search.Model, TrustedRootHashInput.FromCanonicalSeed(profile, seed)).IsMatch,
            "mapped first draw at the binary64 lower endpoint is a real match");
        var rng = new Beta110FastRng(unchecked(root + NeowSoloResultObservation.TransformationsHash));
        ulong first = rng.NextUnit53(), second = rng.NextUnit53();
        Check(NeowSingleplayerGpuPlan.TryCreate(n, out var gpu, out _) &&
            NeowFamilyGpuExecutor.CompileLeafyIntervals(gpu!) is { } pair &&
            pair.Strike0.Contains(first) && pair.Defend1.Contains(second), "GPU pair includes rank 18/80 at its first mantissa");
        NeowStaticDrawGateCompiler.TryCompileRanks(80, r => r == 18, 1, out var accepted);
        var draw = new FamilyFirstDraw("boundary", NeowSoloResultObservation.TransformationsHash, accepted!);
        if (CpuFirstDrawMask.TryCompile(draw) is { } four)
        {
            var scalar = draw.CpuMatcher();
            int expected = 1 | (scalar(0) ? 2 : 0) | (scalar(1) ? 4 : 0) | (scalar(ulong.MaxValue) ? 8 : 0);
            Check(four.PassMask(root, 0, 1, ulong.MaxValue) == expected, "four-way rank boundary and lane order");
        }

        // A one-ordinal window cannot silently replace this boundary hit with a later match.
        await using var session = await FamilyExecutionCoordinator.StartVerifiedAsync(search, default, gpuAvailable: false);
        await Finish(session);
        var row = Drain(session).Single();
        Check(row.ValidationDisposition == SearchDisposition.Match && profile.ComputeRootSeed(row.Seed) == root,
            "the lower endpoint reaches verified delivery");
        session.AcknowledgeCandidate(row.Seed);
    }

    // A new counter needs no draw decoder. In an 80-card fixed pool,
    // require two copies of 18 and one of 19/23/71, in any order.
    private static void CheckCountDraws()
    {
        const ulong stream = 1234;
        var ranks = new ulong[80];
        ranks[18] = CountProjection.Unit(0);
        ranks[19] = ranks[23] = ranks[71] = CountProjection.Unit(1);
        var counts = Model.Create([new(2, 2), new(1, 3)], [new(stream, 0, 3, ranks)])!;
        var offers = new List<SearchCandidateSource>();
        TransformationGate.OfferFirstDraws(counts, new(TransformationAggregateFamily.Id, offers));
        var source = offers.First();
        Check(source.ScansPair && Enumerable.Range(0, 4).Select(i => Draws(source.RootAt((ulong)i)).First)
            .SequenceEqual([18, 19, 23, 71]), "adjacent ranks take turns and separated choices retain the second draw");
        (int First, int Second, int Third) Draws(ulong root)
        {
            var r = new RolltheSpire2.Core.Rng.Xoshiro256StarStar(unchecked(root + stream));
            return (r.NextInt(80), r.NextInt(80), r.NextInt(80));
        }
        int matches = 0;
        for (ulong i = 0; i < 65536; i++)
        {
            bool possible = source.TryPairedRoot(i, out ulong root);
            if (root != source.RootAt(i)) throw new InvalidOperationException("pair decoder changed the ordinal");
            var (a, b, c) = Draws(root);
            if (ranks[a] + ranks[b] + ranks[c] != 2 * ranks[18] + ranks[19]) continue;
            matches++;
            Check(possible, "second draw retains every matching order");
        }
        Check(matches > 0, "count fixture includes matching draws");
    }

    private static async Task CheckJointDraws()
    {
        var context = CombinationRegressionChecks.Ordinary();
        const TransformationAggregatePredicate contains = TransformationAggregatePredicate.ContainsMultiset;
        var leaf = BaseGameModelKeys.Relics.NewLeaf;
        var walls = Enumerable.Repeat(new ModelKey("CARD", "BARRICADE"), 2).ToArray();
        SearchQuery Query(int offerings) => SearchQuery.Empty with
        {
            OpeningRoute = new(leaf),
            AncientBranches = [new(2, new("EVENT", "DARV"), [new("RELIC", "ASTROLABE")], [])],
            TransformationAggregate = new(TransformationOpening.NewLeaf, TransformationPickupOrder.Any, false,
                false, false, contains, 0, walls)
            {
                AncientAct = 2, AncientSource = TransformationAncientSource.Astrolabe,
                ResultRequirements = [new(["N.NewLeaf", "A.ASTROLABE"], contains, 0, walls),
                    new(["A.ASTROLABE"], contains, 0, Enumerable.Repeat(new ModelKey("CARD", "OFFERING"), offerings).ToArray())]
            }
        };
        var options = new SearchRunOptions("000000000000", 1, 1, 1, SeedRange: SearchSeedRange.Extended,
            AllowMappedCandidates: true);
        var input = SearchCompiler.Compile(Query(2), context);
        var plan = SearchPreparationCompiler.Compile(input, options).Plan!;
        const ulong ordinal = 76814496300264072;
        var profile = Beta111Profile.Instance;
        ulong wanted = profile.ComputeRootSeed("DD8F0U2M0BDP");
        Check(plan.CandidateSource.Kind == SearchCandidateKind.FirstDraw && plan.CandidateSource.RootAt(ordinal) == wanted,
            "two Offerings leave only one Astrolabe slot for Barricade, so New Leaf is forced");
        Check(SearchPreparationCompiler.Compile(input, options with { MappedStartOrdinal = 0 }).Plan?.CandidateSource ==
            SearchCandidateSource.Direct, "unversioned replay keeps its original enumeration");
        Check(!SearchPreparationCompiler.Compile(input, options with { MappedStartOrdinal = 0,
            MappedSourceIdentity = "unrecognized" }).Success, "a stale cursor cannot change enumeration");
        var replay = JsonSerializer.Deserialize<ProductionSearchReplayWorkload>(
            ProductionSearchReplay.SerializeWorkload(plan), ProductionSearchReplay.JsonOptions)!;
        var resumed = SearchPreparationCompiler.Compile(input, replay.Options with { MappedStartOrdinal = ordinal }).Plan!;
        Check(resumed.SourceIdentity == plan.SourceIdentity && resumed.MappedStartOrdinal == ordinal,
            "new workload pins source and global ordinal");
        await using var session = await FamilyExecutionCoordinator.StartVerifiedAsync(resumed, default, gpuAvailable: false);
        await Finish(session);
        var row = Drain(session).Single();
        Check(row.ValidationDisposition == SearchDisposition.Match && profile.ComputeRootSeed(row.Seed) == wanted,
            "joint first-draw source delivers canonical Exact result");
        session.AcknowledgeCandidate(row.Seed);

        // An older direct scan failed to deliver the very same root. Automatic
        // repricing may change the decoder but must not strand this receipt.
        var previous = SearchPreparationCompiler.Compile(input, options with { MappedStartOrdinal = wanted }).Plan!;
        var receipt = new SearchContinuationSnapshot(input.SemanticFingerprint, previous.SnapshotFingerprint, wanted + 1, [], [])
        {
            CandidateSourceIdentity = previous.SourceIdentity, ContinuationFingerprint = SearchContinuationIdentity.For(previous),
            UnreceivedOrdinals = [wanted]
        };
        var recovery = SearchContinuationIdentity.ForOutstandingWork(plan, [receipt]);
        Check(recovery.CandidateSource == SearchCandidateSource.Direct &&
            recovery.MappedStartOrdinal == profile.ComputeRootSeed(options.StartSeed) % recovery.OrdinalLimit,
            "unreceived direct work keeps its decoder, not the archived scan location");
        await using var retry = await FamilyExecutionCoordinator.StartVerifiedAsync(recovery, default,
            gpuAvailable: false, continuation: receipt with { NextOrdinal = recovery.MappedStartOrdinal });
        await Finish(retry);
        var delivered = Drain(retry).Single();
        Check(delivered.ValidationDisposition == SearchDisposition.Match && profile.ComputeRootSeed(delivered.Seed) == wanted,
            "outstanding direct root reaches full Exact under its original ordinal");
        retry.AcknowledgeCandidate(delivered.Seed);
        Check(SearchContinuationIdentity.ForOutstandingWork(plan, [Snapshot(retry)]) == plan,
            "settled receipts do not pin the old source");
        Check(SearchContinuationIdentity.ForOutstandingWork(plan, [receipt with { ContinuationFingerprint = "other" }]) == plan,
            "different request cannot select the decoder");

        // With one Offering, both walls can come from Astrolabe. Here they do.
        const string other = "1LMB3Y8JREEW";
        var loose = SearchPreparationCompiler.Compile(SearchCompiler.Compile(Query(1), context),
            options with { StartSeed = other }).Plan!;
        Check(loose.CandidateSource == SearchCandidateSource.Direct &&
            ProductionExactSearchEvaluator.Evaluate(loose.Model, TrustedRootHashInput.FromCanonicalSeed(profile, other)).IsMatch,
            "a different first card is legal for a one-Offering request");
        var counts = ScopedTransformationGeneralPlan.TryCreate(loose.Model, out _)!.Counts()!;
        Check(TransformationGate.MayMatch(counts, profile.ComputeRootSeed(other)), "joint CPU counts retain that first card");
    }

    private static void CheckAncientFirstRanks()
    {
        if (!OrdinarySearchData.TryGet("0.115.0", out var data)) throw new InvalidOperationException("Missing 0.115");
        var ironclad = BaseGameModelKeys.Characters.Ironclad;
        var context = CombinationRegressionChecks.Ordinary() with { CharacterKey = ironclad, Authority = data.Solo(ironclad, 10) };
        PreparedSearch Ancient(string card, bool restRare, bool legacy = false)
        {
            var target = new ModelKey("CARD", card);
            var predicate = restRare ? TransformationAggregatePredicate.ContainsMultisetAndRemainingRare :
                TransformationAggregatePredicate.ContainsMultiset;
            var t = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any, false,
                false, false, predicate, 0, [target, target])
            {
                AncientAct = 2, AncientSource = TransformationAncientSource.Astrolabe,
                ResultRequirements = [new(["A.ASTROLABE"], predicate, 0, [target, target])]
            };
            if (!restRare) t = t with { ResultRequirements = [..t.ResultRequirements,
                new(["A.ASTROLABE"], TransformationAggregatePredicate.RareCountAtLeast, 1, [])] };
            var q = SearchQuery.Empty with
            {
                AncientBranches = [new(2, new("EVENT", "DARV"), [new("RELIC", "ASTROLABE")], [])],
                TransformationAggregate = t
            };
            return SearchPreparationCompiler.Compile(SearchCompiler.Compile(q, context),
                new("000000000000", 1, 3, 1, SeedRange: SearchSeedRange.Extended,
                    AllowMappedCandidates: true, MappedStartOrdinal: legacy ? 0UL : null)).Plan!;
        }
        var plan = Ancient("ANGER", true);
        var source = plan.CandidateSource;
        Check(source.Kind == SearchCandidateKind.FirstDraw && Ancient("ANGER", false).SourceIdentity == plan.SourceIdentity,
            "two non-rare cards plus one rare constrain all three Astrolabe draws");
        var old = Ancient("ANGER", true, legacy: true);
        Check(old.SourceIdentity != plan.SourceIdentity && old.OrdinalLimit == plan.OrdinalLimit,
            "a v1 ordinal still refers to the merged ranks and the same full space");
        var first = TransformationAncientNumericalPlan.TryCreate(plan.Model)!.RequiredFirst()!.Value;
        var targets = Enumerable.Range(0, first.Count).Where(first.Accept).ToHashSet();
        int Rank(ulong i) => Beta110FastRng.Rank(Beta110FastRng.FirstOutput(
            unchecked(source.RootAt(i) + first.Offset)) >> 11, first.Count);
        Check(Enumerable.Range(0, targets.Count).Select(i => Rank((ulong)i)).ToHashSet().SetEquals(targets) &&
            targets.Contains(Rank(source.Count - 1)), "equal turns for adjacent ranks plus the unequal residual tail");
        Check(Ancient("BARRICADE", false).CandidateSource == SearchCandidateSource.Direct,
            "two rare cards already pay for the rare minimum, leaving the third rank open");
    }

    private static async Task CheckMappedParty()
    {
        if (!OrdinarySearchData.TryGet("0.115.0", out var data)) throw new InvalidOperationException("Missing 0.115");
        var ironclad = BaseGameModelKeys.Characters.Ironclad;
        var party = data.Party([ironclad, ironclad], 10);
        var context = CombinationRegressionChecks.Ordinary() with { Party = party, Authority = party.Players[0] };
        var capsule = BaseGameModelKeys.Relics.LargeCapsule;
        var one = SearchQuery.Empty with
        {
            OpeningRoute = new(capsule),
            StructuredOpeningEffects = [new(capsule, NeowStructuredConditionKind.ExactUnorderedPair,
                NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic,
                [new("RELIC", "SHOVEL"), new("RELIC", "GIRYA")])]
        };
        var query = SearchQuery.Empty with { Players = Enumerable.Range(0, 2).Select(i =>
            new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = one }).ToArray() };
        const ulong first = 13317302482038517203UL;
        var plan = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
            new("000000000000", 1, 1, 1, SeedRange: SearchSeedRange.Extended,
                AllowMappedCandidates: true, MappedStartOrdinal: first)).Plan!;
        var root = TrustedRootHashInput.RootOnly(first);
        var spelling = GameSeedText.Find(first, SearchSeedRange.Extended, default)!;
        var unbound = PartySeedInformation.Project(root, party, true, true, new HashSet<int> { 0, 1 });
        var bound = PartySeedInformation.Project(spelling, party);
        Check(unbound.HasMatchingRoot && bound.HasMatchingRoot && !(unbound with { Root = first + 1 }).HasMatchingRoot,
            "party root identity checked before and after binding");
        (unbound with { Seed = spelling }).RequireSameObservation(bound);
        var exact = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, root, default);
        var fromText = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
            TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, spelling), default);
        Check(exact.Evaluation.Disposition == SearchDisposition.NoMatch &&
            exact.Evaluation.FailureCode == "Party.NoJointOpeningWitness" &&
            exact.Evaluation.Disposition == fromText.Evaluation.Disposition, "same party opening for root and text");
        await using var session = await FamilyExecutionCoordinator.StartVerifiedAsync(plan, default, gpuAvailable: false);
        await Finish(session);
        var rows = Drain(session);
        Check(Snapshot(session).PendingCandidates.Count == 0 && rows.Length == 0 && session.GetSafeNextOrdinal() == first + 1,
            "mapped party acceptance matches the text oracle");

        var four = data.Party([ironclad, ironclad, ironclad, ironclad], 10);
        var fourContext = context with { Party = four, Authority = four.Players[0] };
        var positive = SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(CombinationRegressionChecks.FourIronclads(), fourContext),
            new(CombinationRegressionChecks.PartySeed, 1, 1, 1)).Plan!;
        var positiveRoot = Beta111Profile.Instance.ComputeRootSeed(CombinationRegressionChecks.PartySeed);
        var match = ProductionExactSearchEvaluator.EvaluateCandidate(positive.Model, TrustedRootHashInput.RootOnly(positiveRoot));
        Check(match.IsMatch && match.Facts?.Party?.Root == positiveRoot,
            "P1 Bones, P2 Golden Pearl and P4 transformation plus combat keep their seats before binding");
    }

    private static async Task CheckRareDeliveries(PreparedSearch baseline, PreparedSearch first)
    {
        const double threshold = 1d / 1e10;
        // Same natural odds on either side of an arbitrarily large change in
        // device time and conditional delivery probability.
        (double? Natural, double Delivery, double Ms, bool Extra)[] cases =
        [
            (Math.BitIncrement(threshold), 1e-14, 900_000, false),
            (threshold, 1e-14, 900_000, true),
            (threshold, .2, 10, true),
            (threshold / 2, .2, 10, true),
            (0, 1e-14, 900_000, false),
            (null, 1e-14, 900_000, false)
        ];
        static ProductionSearchSession Run(PreparedSearch plan, double? natural, double delivery, double ms,
            SearchContinuationSnapshot? resume = null)
        {
            var execution = FamilyPlanner.InOrder([]) with { AllConditionsUnfiltered = true };
            var eta = FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, execution), execution)
                with { NaturalQueryProbability = natural, AcceptedResultProbability = delivery, FirstResultSearchMeanMs = ms };
            return new(plan, execution, eta, 1, 16, null, "", continuation: resume);
        }
        const string blocked = "0000000000XX";
        var window = Recompile(baseline, new(blocked, 2, 1, 1));
        foreach (var test in cases)
        {
            await using var run = Run(window, test.Natural, test.Delivery, test.Ms);
            await Finish(run);
            var rows = Drain(run);
            var progress = run.GetProgress();
            Check(rows.Length == (test.Extra ? 2 : 1) && rows[^1].Seed == Seed(Ordinal(blocked) + 1) &&
                rows.All(r => r.ValidationDisposition == SearchDisposition.Match) &&
                progress is { MatchCount: 1, TargetCandidateCount: 1, UnverifiedCandidateCount: 0, ScannedCount: 2 },
                "blocked extra before full natural target");
            if (test.Extra)
            {
                Check(rows[0].Seed == blocked && Snapshot(run).UnreceivedOrdinals?.Count == 2, "both receipts outstanding");
                run.AcknowledgeCandidate(rows[1].Seed);
                await using var restored = Run(window, null, .2, 10, Snapshot(run));
                await Finish(restored);
                Check(Drain(restored).Single().Seed == blocked && restored.GetProgress().MatchCount == 0,
                    "recovery preserves an already granted extra");
                restored.AcknowledgeCandidate(blocked);
                Check(Snapshot(restored).UnreceivedOrdinals?.Count == 0, "extra acknowledged");
            }
        }
        var profile = Beta111Profile.Instance;
        ulong aliasRoot = profile.ComputeRootSeed("XX0000000000");
        var natural = GameSeedText.Find(aliasRoot, SearchSeedRange.Natural, default, includeBlockedFallback: true);
        Check(natural is not null && GameSeedText.Natural(natural) && profile.ComputeRootSeed(natural) == aliasRoot,
            "same run prefers an eligible natural spelling");
        var transform = Recompile(first, first.RunOptions with { MappedStartOrdinal = 3409 });
        const string bonus = "3QPZJN5H0EX6";
        Check(transform.CandidateSource.Kind == SearchCandidateKind.FirstDraw &&
            transform.CandidateSource.RootAt(3409) == profile.ComputeRootSeed(bonus) &&
            GameSeedText.Find(profile.ComputeRootSeed(bonus), SearchSeedRange.Natural, default) is null,
            "first draw fixture has no natural alias");
        foreach (var test in cases)
        {
            await using var run = Run(transform, test.Natural, test.Delivery, test.Ms);
            await Finish(run);
            var rows = Drain(run);
            var progress = run.GetProgress();
            Check(rows.Length == (test.Extra ? 1 : 0) && progress is { MatchCount: 0, TargetCandidateCount: 0,
                UnverifiedCandidateCount: 0, PendingCandidateCount: 0, ScannedCount: 1 }, "extra never consumes a quota");
            if (!test.Extra) continue;
            var row = rows.Single();
            Check(row.Seed == bonus && row.ValidationDisposition == SearchDisposition.Match &&
                Snapshot(run).UnreceivedOrdinals is [3409], "mapped extra carries bound Exact and receipt");
            run.AcknowledgeCandidate(row.Seed);
            Check(Snapshot(run).UnreceivedOrdinals is [], "mapped extra acknowledged");
        }
    }

    private static async Task CheckMappedRange(PreparedSearch baseline)
    {
        var profile = Beta111Profile.Instance;
        var leaf = BaseGameModelKeys.Relics.NewLeaf;
        var transform = SearchQuery.Empty with
        {
            OpeningRoute = new(leaf),
            StructuredOpeningEffects = [new(leaf, NeowStructuredConditionKind.ExactSingle,
                NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [new("CARD", "BODY_SLAM")])]
        };
        var transformInput = SearchCompiler.Compile(transform, baseline.Model.CompiledSearch.Context);
        var automatic = new SearchRunOptions("000000000000", 1, 1, 1, AllowMappedCandidates: true);
        var pinned = SearchPreparationCompiler.Compile(transformInput, automatic with { MappedStartOrdinal = 0 });
        Check(pinned.Plan is { CandidateSource.Kind: SearchCandidateKind.FirstDraw, MappedStartOrdinal: 0 },
            "explicit mapped window keeps a first draw even for a cheap natural query");

        await CheckRareDeliveries(baseline, pinned.Plan!);
        const string natural = "SE1KRNPV2VRM";
        Check(GameSeedText.Natural(natural) && !GameSeedText.Natural("XX0000000000"), "native natural exclusions");
        var clean = GameSeedText.Find(profile.ComputeRootSeed(natural), SearchSeedRange.Natural, default);
        Check(clean is not null && profile.ComputeRootSeed(clean) == profile.ComputeRootSeed(natural), "natural spelling");
        const string blocked = "XX0000000001";
        ulong root = profile.ComputeRootSeed(blocked);
        var alias = GameSeedText.Find(root, SearchSeedRange.Extended, default);
        Check(alias is { Length: > 12 } && !GameSeedText.IsBlocked(alias) &&
            profile.ComputeRootSeed(alias) == root, "hidden 12 uses the same run");
        Check(GameSeedText.Find(root, SearchSeedRange.Extended, default, true) == blocked, "opt-in blocked spelling");
        var longSeed = GameSeedText.Find(204, SearchSeedRange.Extended, default);
        Check(longSeed is { Length: 14 } && profile.ComputeRootSeed(longSeed) == 204 &&
            SearchResultProjection.TryManualOrdinal(profile, longSeed, out ulong manual) && manual == 204,
            "14-character run reachable for manual verification");
        foreach (var range in new[] { SearchSeedRange.Natural, SearchSeedRange.Extended })
        foreach (bool show in new[] { false, true })
        {
            var window = Recompile(baseline, new(blocked, 1, 1, 1, SeedRange: range, ShowBlockedSeeds: show));
            await using var scan = await FamilyExecutionCoordinator.StartVerifiedAsync(window, default, gpuAvailable: false);
            await Finish(scan);
            var visible = Drain(scan);
            Check(range == SearchSeedRange.Extended && show
                ? visible.Length == 1 && visible[0].Seed == blocked && visible[0].ValidationDisposition == SearchDisposition.Match
                : visible.Length == 0 && Snapshot(scan).UnreceivedOrdinals?.Count == 0, "blocked text window");
        }
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try { GameSeedText.Find(0, SearchSeedRange.Extended, cancel.Token); Check(false, "cancel"); }
        catch (OperationCanceledException) { }
        var options = new SearchRunOptions(natural, 4, 10, 1, SeedRange: SearchSeedRange.Extended,
            AllowMappedCandidates: true, MappedStartOrdinal: ulong.MaxValue - 2);
        var single = Recompile(baseline, options with { MappedStartOrdinal = 204, ScanCount = 1 });
        await using (var failed = Start(single, (_, _) => throw new IOException("MappedExactFailure")))
        {
            await Finish(failed);
            var pending = Snapshot(failed);
            Check(pending.PendingCandidates is [{ Ordinal: 204 }] && Drain(failed).Length == 0,
                "failed mapped root is not delivered");
            var next = Recompile(baseline, options with { MappedStartOrdinal = 205, ScanCount = 1, TargetMatchCount = 1 });
            await using var recovered = await FamilyExecutionCoordinator.StartVerifiedAsync(next, default,
                gpuAvailable: false, continuation: pending);
            await Finish(recovered);
            var result = Drain(recovered).Single();
            Check(result.Seed == longSeed && result.ValidationDisposition == SearchDisposition.Match,
                "retry evaluates the original 14-character seed before newer work");
            recovered.AcknowledgeCandidate(result.Seed);
            Check(Snapshot(recovered).PendingCandidates.Count == 0, "mapped failure cleared on receipt");
        }
        var mapped = Recompile(baseline, options);
        Check(mapped.IsMapped && mapped.ScanCount == 2 && mapped.MappedStartOrdinal == ulong.MaxValue - 2, "mapped tail");
        var text = Recompile(baseline, options with { AllowMappedCandidates = false, MappedStartOrdinal = null });
        Check(!text.IsMapped && text.CanonicalStartSeed == natural, "explicit text window");
        Check(SearchContinuationIdentity.For(mapped) != SearchContinuationIdentity.For(text), "separate attempts");
        await using var session = await FamilyExecutionCoordinator.StartVerifiedAsync(mapped, default, gpuAvailable: false);
        await Finish(session);
        var rows = Drain(session);
        Check(rows.Length == 2 && rows.All(r => r.ValidationDisposition == SearchDisposition.Match), "tail exact");
        Check(rows.Any(r => r.Seed.Length > 12), "extended candidate");
        var unreceived = Snapshot(session);
        Check(unreceived.UnreceivedOrdinals?.Count == 2, "delivery receipts");
        var restored = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(unreceived))!;
        Check(SearchContinuationIdentity.ForRecordedCheck(text, restored) == restored.ContinuationFingerprint,
            "manual check preserves source identity");
        await using var retry = await FamilyExecutionCoordinator.StartVerifiedAsync(mapped, default,
            gpuAvailable: false, continuation: restored);
        await Finish(retry);
        Check(Drain(retry).Select(r => r.Seed).Order().SequenceEqual(rows.Select(r => r.Seed).Order()),
            "unreceived tail survives restart once");
        foreach (var row in rows) session.AcknowledgeCandidate(row.Seed);
        Check(Snapshot(session).NextOrdinal == ulong.MaxValue && Snapshot(session).UnreceivedOrdinals?.Count == 0, "numeric ack");
        using var tmp = new TestProfile();
        var store = new SearchWorkspace(tmp.Folder, false);
        store.SetProfessionalInterface(true, fromIntro: true);
        store.SetSeedRange(SearchSeedRange.Extended);
        Check(store.EffectiveSeedRange == SearchSeedRange.Extended, "professional");
        store.SetProfessionalInterface(false);
        Check(store.EffectiveSeedRange == SearchSeedRange.Natural, "simple");
        store.SetProfessionalInterface(true);
        Check(store.EffectiveSeedRange == SearchSeedRange.Extended, "remember extended");
        store.SetShowBlockedSeeds(true);
        store.EnsureEnvironment(new SearchEnvironmentSignature { CaptureComplete = true, Fingerprint = "mapped",
            GameVersionIdentity = baseline.Model.Authority.GameVersion });
        var draft = new WorkbenchSearchDraft(baseline.Model.CharacterKey, baseline.Model.Ascension,
            baseline.Model.CompiledSearch.NormalizedQuery, AncientOptionConditionProfile.BroadDefault);
        var prepared = store.PrepareSearchStart(draft, mapped, null);
        string originalText = store.CurrentNextCursorSeed;
        store.BindPreparedResultWorkspace(prepared, prepared.Batch.Start!.Resolution);
        store.SaveCheckpoint(session.GetProgress(), unreceived, unreceived.NextOrdinal, false, prepared.History, prepared.Batch);
        store.FlushAll();
        store = new(tmp.Folder, false);
        var resumed = store.ResolveSearchStart(draft, Recompile(baseline, options with { MappedStartOrdinal = 0 }));
        Check(store.Preferences.ShowBlockedSeeds && store.EffectiveSeedRange == SearchSeedRange.Extended &&
            resumed.Plan.MappedStartOrdinal == ulong.MaxValue - 2 && store.CurrentNextCursorSeed == originalText &&
            resumed.Continuation?.UnreceivedOrdinals?.Count == 2, "mapped cursor and missing receipts persist separately");
        Check(store.TrySetPersistentOrigin(natural, out _, out _) && !store.AllowMappedCandidates, "manual origin");
        var manualStart = store.PrepareSearchStart(draft, text, null);
        Check(!manualStart.Batch.Start!.Plan.IsMapped && manualStart.Batch.Start.Resolution.Continuation is null,
            "manual window does not inherit mapped receipts");
        store.BindPreparedResultWorkspace(manualStart, manualStart.Batch.Start.Resolution);
        Check(store.AllowMappedCandidates, "manual origin consumed once");
    }

    private static async Task CheckLiveExactCheckpoint(PreparedSearch original)
    {
        var plan = Recompile(original, new(Seed(0), 1024, 10, 1));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input)
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            if (ordinal == 512)
            {
                reached.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Exact checkpoint test paused");
            }
            return ordinal == 3 ? Match(request, input) : Reject(request);
        }
        await using var session = Start(plan, Evaluate, window: 1024);
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Check(session.GetSafeNextOrdinal() == 512 && Snapshot(session).NextOrdinal == 3,
                "a live Exact prefix advances inside a batch and preserves the unacknowledged result");
            var output = Drain(session).Single();
            session.AcknowledgeCandidate(output.Seed);
            Check(Snapshot(session).NextOrdinal == 512,
                "after receipt the live checkpoint starts at the first unfinished candidate");
        }
        finally { release.Set(); }
        await Finish(session);
        Check(Snapshot(session).NextOrdinal == 1024, "the remainder completes from the in-batch frontier");
    }

    private static async Task<(SearchContinuationSnapshot Partial, SearchContinuationSnapshot Compacted)>
        CheckPendingAndAcknowledgement(PreparedSearch plan)
    {
        var original = new IOException("InjectedCandidateCheckFailure", new InvalidOperationException("OriginalCandidateCause"));
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input) =>
            Ordinal(input.CanonicalSeed) switch
            {
                0 => throw original,
                3 => Reject(request),
                _ => Match(request, input)
            };
        await using var session = Start(plan, Evaluate);
        await Finish(session);
        var outputs = Drain(session);
        var progress = session.GetProgress();
        Check(progress.State == SearchRunState.Completed && progress.ScannedCount == 4 &&
            progress.PendingCandidateCount == 1 && progress.MatchCount == 2 &&
            progress.UnverifiedCandidateCount == 0 && progress.DeliveredCandidateCount == 2 &&
            progress.DeliveredCandidateCount < progress.TargetMatchCount,
            "a failed seed remains pending while later normal seeds complete without counting the failure toward target");
        Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(new ulong[] { 1, 2 }) &&
            outputs.All(c => c.ValidationDisposition == SearchDisposition.Match),
            "the failed seed is never published as Match or ordinary unresolved output");
        var summary = session.GetDiagnosticSummary();
        Check(summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Match)) == 2 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.NoMatch)) == 1 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Unknown)) == 0 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Unsupported)) == 0,
            "only actual model outcomes enter disposition accounting");
        var unacknowledged = Snapshot(session);
        Check(session.GetSafeNextOrdinal() == 4 && unacknowledged.NextOrdinal == 1,
            "durable frontier stays behind an unacknowledged result despite the advanced in-memory scan frontier");
        var pending = unacknowledged.PendingCandidates.Single();
        Check(pending.Ordinal == 0 && pending.Seed == Seed(0) && pending.Stage == "CandidateCheck" &&
            pending.Attempts == 1 && pending.ExceptionText.Contains("InjectedCandidateCheckFailure", StringComparison.Ordinal) &&
            pending.ExceptionText.Contains("OriginalCandidateCause", StringComparison.Ordinal) &&
            pending.QueryFingerprint == plan.Model.CompiledSearch.SemanticFingerprint && pending.SnapshotFingerprint == plan.SnapshotFingerprint,
            "pending preserves original exception chain, seed, stage and frozen request identity");

        // P2 is durably received first. P1 remains unacknowledged, so resume must
        // revisit P1 while remembering that the later result was already received.
        session.AcknowledgeCandidate(Seed(2));
        var partialReceipt = Snapshot(session);
        Check(partialReceipt.NextOrdinal == 1 && partialReceipt.PublishedOrdinals.SequenceEqual(new ulong[] { 2 }) &&
            partialReceipt.PendingCandidates.Single() == pending,
            "received tail is retained independently from the clamped frontier and pending candidate");
        session.AcknowledgeCandidate(Seed(2));
        session.AcknowledgeCandidate(Seed(3));
        Check(JsonSerializer.Serialize(Snapshot(session)) == JsonSerializer.Serialize(partialReceipt),
            "duplicate ACK and ACK of a nonpublication do not resolve pending work or invent a received result");
        var serialized = JsonSerializer.Serialize(partialReceipt);
        var persisted = JsonSerializer.Deserialize<SearchContinuationSnapshot>(serialized)!;
        Check(persisted.NextOrdinal == partialReceipt.NextOrdinal && persisted.PendingCandidates.Single() == pending &&
            persisted.PublishedOrdinals.SequenceEqual(partialReceipt.PublishedOrdinals),
            "continuation serialization retains pending evidence and acknowledged tail identities");
        session.AcknowledgeCandidate(Seed(1));
        var acknowledged = Snapshot(session);
        Check(acknowledged.NextOrdinal == 4 && acknowledged.PendingCandidates.Single() == pending,
            "ACK permits durable frontier advancement without deleting pending work below it");
        bool rejectedInvalidAck = false;
        try { session.AcknowledgeCandidate("invalid delivery seed"); }
        catch (ArgumentException exception) when (exception.Message.StartsWith("SearchDeliverySeedInvalid:", StringComparison.Ordinal))
        { rejectedInvalidAck = true; }
        Check(rejectedInvalidAck && JsonSerializer.Serialize(Snapshot(session)) == JsonSerializer.Serialize(acknowledged),
            "invalid ACK retains its original rejection and cannot mutate the recovery snapshot");
        return (persisted, acknowledged);
    }

    private static async Task CheckResume(PreparedSearch original, SearchContinuationSnapshot continuation, bool failsAgain)
    {
        var calls = new ConcurrentDictionary<ulong, int>();
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input)
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            calls.AddOrUpdate(ordinal, 1, (_, count) => count + 1);
            if (ordinal == 0 && failsAgain) throw new IOException("InjectedRetryFailure");
            return ordinal == 3 ? Reject(request) : Match(request, input);
        }
        var plan = ResumePlan(original, continuation.NextOrdinal);
        await using var session = Start(plan, Evaluate, continuation: continuation);
        await Finish(session);
        var outputs = Drain(session);
        Check(session.GetProgress().State == SearchRunState.Completed && calls.GetValueOrDefault(0UL) == 1 &&
            calls.GetValueOrDefault(1UL) == 1 && calls.GetValueOrDefault(2UL) == 0 && calls.GetValueOrDefault(3UL) == 1,
            "explicit resume retries pending exactly once and never re-evaluates an acknowledged later seed");
        Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(failsAgain ? new ulong[] { 1 } : new ulong[] { 0, 1 }),
            "resume republishes the unacknowledged result and excludes the already received tail");
        var snapshot = Snapshot(session);
        if (failsAgain)
        {
            var pending = snapshot.PendingCandidates.Single();
            Check(pending.Ordinal == 0 && pending.Attempts == 2 &&
                pending.FirstFailedAtUtc == continuation.PendingCandidates.Single().FirstFailedAtUtc &&
                pending.ExceptionText.Contains("InjectedRetryFailure", StringComparison.Ordinal) &&
                session.GetProgress().PendingCandidateCount == 1 && session.GetProgress().MatchCount == 1,
                "another failed explicit retry increases Attempts, retains first failure time and remains outside target progress");
        }
        else
        {
            Check(snapshot.PendingCandidates.Single() == continuation.PendingCandidates.Single() &&
                session.GetProgress().PendingCandidateCount == 1 &&
                session.GetProgress().MatchCount == 2 && snapshot.NextOrdinal == 1,
                "unacknowledged retry stays pending while the ordinary unacknowledged result alone clamps the frontier");
        }
        foreach (var output in outputs) session.AcknowledgeCandidate(output.Seed);
        Check(Snapshot(session).NextOrdinal == 4 && Snapshot(session).PendingCandidates.Count == (failsAgain ? 1 : 0),
            "resumed ACKs preserve the independent pending obligation");
    }

    private static void Checkpoint(SearchWorkspace store, IProductionSearchSession session, bool complete)
    {
        var continuation = session.CaptureContinuation();
        ulong next;
        bool safe = continuation is not null ? (next = continuation.NextOrdinal) <= Beta110SeedCodec.SpaceSize : session.TryGetSafeNextOrdinal(out next);
        store.SaveCheckpoint(session.GetProgress(), continuation, safe ? next : null, complete && safe && next == Beta110SeedCodec.SpaceSize);
    }

    private static ProductionSearchSession Start(PreparedSearch plan,
        Func<SearchModel, TrustedRootHashInput, ProductionExactSearchResult> evaluator,
        SearchContinuationSnapshot? continuation = null, FilterBodyDescription? family = null, int window = 4,
        Func<int, CancellationToken, ValueTask>? beforePublish = null,
        IRuntimePredictionDiagnosticSink? sink = null, string traceSeed = "",
        long payloadLimit = ProductionSearchSession.DefaultPendingPayloadLimitBytes,
        Func<SearchPendingCandidate, long>? measurePayload = null, Action? receiptWaitStarted = null)
    {
        var execution = FamilyPlanner.InOrder(family is null ? [] : [family]) with
        {
            AllConditionsUnfiltered = family is null,
            FinalValidationSkipped = plan.RunOptions.SkipExactValidation
        };
        return new(plan, execution, FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, execution), execution), window, 16,
            sink, traceSeed, exactEvaluator: evaluator, beforeCandidatePublish: beforePublish, continuation: continuation,
            pendingPayloadLimitBytes: payloadLimit, measurePendingPayload: measurePayload,
            recoveryReceiptWaitStarted: receiptWaitStarted);
    }

    private static Task Finish(ProductionSearchSession session) => session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
    private static SearchContinuationSnapshot Snapshot(ProductionSearchSession session) =>
        session.CaptureContinuation() ?? throw new InvalidOperationException("Missing initialized continuation");
    private static SearchCandidate[] Drain(ProductionSearchSession session)
    {
        var result = new List<SearchCandidate>();
        while (session.TryReadCandidate(out var candidate)) result.Add(candidate!);
        return result.ToArray();
    }
    private static async Task<SearchCandidate> ReadOne(ProductionSearchSession session)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (session.TryReadCandidate(out var candidate)) return candidate!;
            if (session.Completion.IsCompleted) throw new InvalidOperationException("Session ended without the required first publication");
            await Task.Delay(5, timeout.Token);
        }
    }
    private static PreparedSearch Recompile(PreparedSearch plan, SearchRunOptions options)
    {
        var result = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch, options);
        Check(result.Success && result.Plan is not null, "actual execution compiler accepts resumed options: " + result.Issue);
        return result.Plan!;
    }

    private static PreparedSearch ResumePlan(PreparedSearch plan, ulong start) =>
        Recompile(plan, plan.RunOptions with { StartSeed = Seed(start), ScanCount = checked(4 - (long)start) });

    private static async Task CheckRecompiledPersistenceResume(PreparedSearch original)
    {
        using var temporaryProfile = new TestProfile();
        string directory = temporaryProfile.Folder;
        var environment = new SearchEnvironmentSignature { CaptureComplete = true, Fingerprint = "compiled-environment",
            GameVersionIdentity = original.Model.Authority.GameVersion };
        var draft = new WorkbenchSearchDraft(original.Model.CharacterKey, original.Model.Ascension,
            original.Model.CompiledSearch.NormalizedQuery, AncientOptionConditionProfile.BroadDefault);
        var store = new SearchWorkspace(directory, false);
        store.EnsureEnvironment(environment);
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace(original.Model.CompiledSearch.SemanticFingerprint, draft, null));
        SearchPendingCandidate firstFailure;
        await using (var first = Start(original, (request, input) => Ordinal(input.CanonicalSeed) switch
        { 0 => throw new IOException("CompiledResumeOriginalFailure"), 3 => Reject(request), _ => Match(request, input) }))
        {
            await Finish(first);
            var results = Drain(first);
            var acceptedTail = results.Single(candidate => candidate.Seed == Seed(2));
            store.AppendResult(acceptedTail, original.Model.CompiledSearch.SemanticFingerprint);
            first.AcknowledgeCandidate(acceptedTail.Seed);
            Checkpoint(store, first, true);
            firstFailure = SearchWorkspace.PendingForHistory(store.Workspace.QueryHistory.Single()).Single();
            store.FlushAll();
        }
        store = new(directory, false);
        Check(store.CurrentNextCursorSeed == Seed(1), "actual persisted cursor stops at the unACKed ordinary result");
        var resumed = Recompile(original, new(store.CurrentNextCursorSeed, 5, 20, 2));
        Check(resumed.SnapshotFingerprint != original.SnapshotFingerprint &&
            SearchContinuationIdentity.For(resumed) == SearchContinuationIdentity.For(original),
            "start/count/target/workers change attempt identity, not stable request identity");
        var continuation = store.ContinuationFor(draft, resumed);
        Check(continuation is not null && continuation.PendingCandidates.Single() == firstFailure &&
            continuation.PublishedOrdinals.SequenceEqual(new ulong[] { 2 }), "restart plus real Compile finds pending and ACK tail");

        var changedQuery = original.Model.CompiledSearch.NormalizedQuery with
        { LegacyNeow = original.Model.CompiledSearch.NormalizedQuery.LegacyNeow with
            { NeowRelics = new ModelKeySetFilter([BaseGameModelKeys.Relics.Kaleidoscope], [], []) } };
        var changedCompiled = SearchCompiler.Compile(changedQuery, original.Model.CompiledSearch.Context);
        var changed = SearchPreparationCompiler.Compile(changedCompiled, resumed.RunOptions).Plan!;
        Check(changed is not null && store.ContinuationFor(draft, changed) is null,
            "another actual request cannot reuse pending/ACK even under the same history lookup");
        store.EnsureEnvironment(new() { CaptureComplete = true, Fingerprint = "another-content-environment" });
        Check(store.ContinuationFor(draft, resumed) is null && store.PendingHistories.Count == 1,
            "a genuinely different captured environment preserves but cannot reuse the old pending");
        store.EnsureEnvironment(environment);

        var calls = new ConcurrentDictionary<ulong, int>();
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace(resumed.Model.CompiledSearch.SemanticFingerprint, draft, null));
        await using (var retry = Start(resumed, (request, input) =>
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            calls.AddOrUpdate(ordinal, 1, (_, count) => count + 1);
            return ordinal <= 2 ? Match(request, input) : Reject(request);
        }, continuation: continuation))
        {
            await Finish(retry);
            var outputs = Drain(retry);
            Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(new ulong[] { 0, 1 }) &&
                calls.GetValueOrDefault(0UL) == 1 && calls.GetValueOrDefault(1UL) == 1 && calls.GetValueOrDefault(2UL) == 0,
                "real recompiled resume retries failure once, delivers the unACKed result and never repeats the acknowledged tail");
            foreach (var output in outputs)
            { store.AppendResult(output, resumed.Model.CompiledSearch.SemanticFingerprint); retry.AcknowledgeCandidate(output.Seed); }
            Checkpoint(store, retry, true);
            store.FlushAll();
        }
        store = new(directory, false);
        Check(store.PendingHistories.Count == 0 && store.DisplayResults.Select(r => r.Seed).Order().SequenceEqual(
            new[] { Seed(0), Seed(1), Seed(2) }), "results and resolved pending/ACK survive the next restart together");
        var finalPlan = Recompile(original, new(store.CurrentNextCursorSeed, 1, 20, 1));
        Check(store.ContinuationFor(draft, finalPlan) is { PendingCandidates.Count: 0 },
            "next actual compilation finds the updated continuation without retaining the resolved older snapshot");
    }
    private static string Seed(ulong ordinal) => Beta110SeedCodec.FormatOrdinal(ordinal);
    private static ulong Ordinal(string seed)
    {
        if (!VisibleSeedCandidateCodec.TryParseOrdinal(Beta111Profile.Instance, seed, out var ordinal, out _, out var issue))
            throw new InvalidOperationException("Fixture seed identity: " + issue);
        return ordinal;
    }
    private static ProductionExactSearchResult Reject(SearchModel request) =>
        new(null, null, request.Authority, SearchQueryEvaluation.NoMatch("ExplicitFixtureMismatch"), "ExplicitFixtureMismatch");
    private static ProductionExactSearchResult Match(SearchModel request, TrustedRootHashInput input)
    {
        if (!SeedPredictionRequest.TryCreateFromRootHash(input, CharacterIdentity.FromKey(request.CharacterKey), request.Ascension,
            request.Authority.PlayersCount, request.Authority.PlayerSlotIndex, request.Authority,
            request.Evaluation.AncientOptionConditions, SeedPredictionDomainSelection.None,
            SeedPredictionInputLimits.DefaultRelicSequencePreviewCount, true, out var predictionRequest, out var issue))
            throw new InvalidOperationException("FailureContinuationFixtureRequest:" + issue);
        var facts = new SeedPredictionFacts
        {
            Context = PredictionContext.FromRequest(predictionRequest!, request.Detection.DisplayVersion, request.ProfileId),
            PredictorId = "FailureContinuationFixture", OriginalSeed = input.CanonicalSeed, CanonicalSeed = input.CanonicalSeed,
            InputStatus = SeedPredictionInputStatus.Ready, Warnings = [], Diagnostics = []
        };
        return new(predictionRequest, facts, request.Authority,
            SearchQueryEvaluation.Match([new("FixtureEvidence")], ["fixture:" + input.CanonicalSeed]), "");
    }

}
