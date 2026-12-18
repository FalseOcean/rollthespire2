using System.Text.Json;
using System.Reflection;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Tests.FastSearch;

// The existing functional runner, bounded authored semantics and transport corpus.
// Generation/RNG parity is unchanged and belongs to the prior map integration checks.
internal static class MapDrawingIntegrationChecks
{
    private static int _checks;
    private static string Seed(ulong ordinal) => VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, ordinal);
    private static void Check(bool ok, string why)
    { _checks++; if (!ok) throw new InvalidOperationException("Map drawing: " + why); }
    private static StandardMapRouteCondition Route(int act, params StandardMapRoomType[][] groups) =>
        new(act, groups.Select(nodes => new StandardMapRouteGroup(nodes)).ToArray());

    internal static int Run() => RunAsync().GetAwaiter().GetResult();
    private static async Task<int> RunAsync()
    {
        MapRouteSequenceChecks.RunSemantics();
        var authority = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Ironclad, 1, 0, 1);
        var context = SearchContextFactory.From(RuntimeProfileId.Beta111, BaseGameModelKeys.Characters.Ironclad, 1,
            authority, new("0.111.0", "0.111.0", "beta", "MapDrawingIntegration", true, ""), AncientOptionConditionProfile.BroadDefault);
        CompiledSearch Compile(SearchQuery query) => SearchCompiler.Compile(query, context);
        PreparedSearch Request(SearchQuery query, ulong first = 0) =>
            SearchPreparationCompiler.Compile(Compile(query), new(Seed(first), 9, 9, 1)).Plan
            ?? throw new InvalidOperationException("Map drawing fixture admission");
        SearchQuery Query(params StandardMapRouteCondition[] routes) => SearchQuery.Empty with { StandardMapRoutes = routes };
        string Fingerprint(StandardMapRouteCondition route) => Compile(Query(route)).SemanticFingerprint;
        var grouped = Route(1, [StandardMapRoomType.Elite, StandardMapRoomType.RestSite], [StandardMapRoomType.Shop]);
        Check(Fingerprint(grouped) == Fingerprint(Route(1, [StandardMapRoomType.RestSite, StandardMapRoomType.Elite], [StandardMapRoomType.Shop])),
            "group multiset order is semantically canonical");
        Check(Fingerprint(grouped) != Fingerprint(Route(1, [StandardMapRoomType.Shop], [StandardMapRoomType.Elite, StandardMapRoomType.RestSite])),
            "axis group order changes identity");
        Check(Fingerprint(grouped) != Fingerprint(Route(1, [StandardMapRoomType.Elite, StandardMapRoomType.Elite, StandardMapRoomType.RestSite], [StandardMapRoomType.Shop])),
            "duplicate occurrence changes identity");
        Check(Compile(Query(Route(1, []))).SemanticFingerprint == Compile(SearchQuery.Empty).SemanticFingerprint,
            "empty drawing does not manufacture an active condition");
        foreach (int act in new[] { 0, 4 })
        {
            bool rejected = false;
            try { Compile(Query(Route(act, [StandardMapRoomType.Elite]))); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "invalid drawing Act rejected");
        }
        var total = new StandardMapSearchCondition(0, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 1, true);
        var daily = total with { Scope = 2 };
        var mixed = Query(Route(1, [StandardMapRoomType.Unknown])) with { StandardMaps = [total, daily,
            new(1, StandardMapMetric.GuaranteedMonster, StandardMapComparison.AtLeast, 0)] };
        Check(Compile(mixed).NormalizedQuery.StandardMaps.Count == 3 && Compile(mixed).NormalizedQuery.StandardMapRoutes.Count == 1,
            "total independent maxima + other Act daily + drawing + independent properties coexist");
        bool conflict = false;
        try { Compile(mixed with { StandardMaps = [daily with { Scope = 1 }] }); }
        catch (ArgumentException) { conflict = true; }
        Check(conflict, "one Act cannot execute both route modes");
        Check(Compile(SearchQuery.Empty with { StandardMaps = [total] }).SemanticFingerprint ==
            Compile(SearchQuery.Empty with { StandardMaps = [total], StandardMapRoutes = [] }).SemanticFingerprint,
            "empty route extension preserves scalar-only query identity");
        var estimate = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(Compile(Query(grouped))));
        Check(estimate.Probability is null && estimate.UnknownComponents.Any(s => s.Contains("RouteSequenceJointMissing")),
            "missing drawing joint probability remains explicitly unknown");
        CheckPartyRouteBinding();
        CheckDrawingEstimates();
        CheckMixedDrawingCountProofs();

        // Guaranteed authored witness from a complete source-faithful map; skip
        // generated fixed rooms exactly as the player-facing drawing contract says.
        var map = Beta111StandardMapGenerator.GenerateStandardMap(Seed(0), StandardMapFamily.Context(1, 1), mode: MapReplayMode.Reference);
        var path = new List<MapNode>(); var node = map.Start;
        while (true) { path.Add(node); if (node == map.Boss) break; node = node.Children.First(); }
        var rooms = path.Where(n => n.CanBeModified && n.PointType is MapPointType.Monster or MapPointType.Elite or MapPointType.RestSite or MapPointType.Shop or MapPointType.Unknown)
            .Take(4).Select(n => Enum.Parse<StandardMapRoomType>(n.PointType.ToString())).ToArray();
        Check(rooms.Length > 0, "positive fixture has authored rooms");
        var positive = Query(Route(1, rooms.Take(2).ToArray(), rooms.Skip(2).ToArray()));
        SearchQuery[] queries = [positive, Query(grouped), mixed,
            Query(Route(2, [StandardMapRoomType.Elite, StandardMapRoomType.Elite])),
            Query(Route(3, [StandardMapRoomType.Shop], [StandardMapRoomType.Unknown])),
            Query(Route(1, Enumerable.Repeat(StandardMapRoomType.Monster, 40).ToArray()))];
        Check(StandardMapExactEvaluator.Evaluate(Request(positive).Model, Seed(0)).Disposition == SearchDisposition.Match,
            "complete natural path supplies positive drawing witness");
        foreach (var query in queries)
        {
            var roundTrip = JsonSerializer.Deserialize<SearchQuery>(JsonSerializer.Serialize(query, ProductionSearchReplay.JsonOptions), ProductionSearchReplay.JsonOptions)!;
            Check(Compile(query).SemanticFingerprint == Compile(roundTrip).SemanticFingerprint, "query JSON retains authored route identity");
            var request = Request(roundTrip);
            var batch = new SearchBatch(0, 9);
            bool[] truth = Enumerable.Range(0, 9).Select(i => StandardMapExactEvaluator.Evaluate(request.Model, Seed((ulong)i)).Disposition == SearchDisposition.Match).ToArray();
            var execution = new FilterRuntimeServices(requiresGpu: false);
            var body = StandardMapFamily.Prepare(request.Model, FilterExecutionPreferences.From(request.RunOptions));
            var family = (StandardMapExecution)body.CreateExecution!(body, execution);
            try
            {
                for (int i = 0; i < 9; i++)
                {
                    var exact = ProductionExactSearchEvaluator.Evaluate(request.Model,
                        TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, Seed((ulong)i)));
                    Check(exact.IsMatch == truth[i], "Production Exact agrees with independent map Exact");
                    if (exact.IsMatch) ValidateWitnesses(request, Seed((ulong)i), exact.Evaluation.Evidence);
                }
                foreach (bool compact in new[] { false, true })
                {
                    var input = compact ? FamilyCandidateSet.FromAbi1(batch, [0, 2, 5, 8]) : FamilyCandidateSet.Dense(batch);
                    ulong[] expected = input.EnumerateLogicalOrdinals().Where(i => truth[(int)i]).ToArray();
                    var actual = await family.FilterAsync(execution, input, default);
                    Check(actual.Batch == batch && actual.ExportAbi1().Span.SequenceEqual(expected), "M full CPU ordered batch-local dense/compact ABI1 agrees with independent Exact");
                }
            }
            finally { await family.DisposeAsync(execution); await execution.DisposeAsync(); }
        }
        var plan = Request(positive);
        var executionPlan = FamilyPlanner.InOrder([StandardMapFamily.Prepare(plan.Model, FilterExecutionPreferences.From(plan.RunOptions))]);
        await using (var session = new ProductionSearchSession(plan, executionPlan,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, executionPlan), executionPlan), 9, 16, null, ""))
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            var candidates = new List<SearchCandidate>();
            while (session.TryReadCandidate(out var candidate)) { candidates.Add(candidate!); session.AcknowledgeCandidate(candidate!.Seed); }
            Check(candidates.Any(c => c.Seed == Seed(0)) && candidates.All(c => !c.IsUnverified), "real small Search publishes confirmed positive drawing seed");
            Check(candidates.All(c => c.MatchEvidence.Any(e => e.ConditionId == "M.StandardMap")), "Search preserves map final evidence");
            foreach (var candidate in candidates) ValidateWitnesses(plan, candidate.Seed, candidate.MatchEvidence);
            Check(session.GetProgress().State == SearchRunState.Completed && session.CaptureContinuation()!.PendingCandidates.Count == 0,
                "small Search finishes without pending work");
        }
        Console.WriteLine($"MAP_DRAWING_INTEGRATION_PASS checks={_checks};queries={queries.Length};seeds=9;M=Dense+Compact;Exact=Independent+Production;Search=realSmallSession");
        return 0;
    }

    private static void CheckDrawingEstimates()
    {
        const StandardMapRoomType shop = StandardMapRoomType.Shop, elite = StandardMapRoomType.Elite;
        const StandardMapMetric rest = StandardMapMetric.ReachableMaxRest;
        const StandardMapComparison min = StandardMapComparison.AtLeast;
        static StandardMapRouteCondition Draw(int act, StandardMapRoomType room, int n) =>
            Route(act, [room], Enumerable.Repeat(room, n - 1).ToArray());

        // Independent tallies of the frozen samples, in Monster, Elite, Rest,
        // Shop, Unknown order. The numeric maxima in the samples count fixed rooms.
        var first = Draw(1, shop, 2);
        var second = Draw(2, elite, 4);
        foreach (var (version, asc, players, denominator, expected, both) in new[]
        {
            ("0.111.0", 0, 1, 65536, new[] { 3317, 1147, 30972, 9520, 970 }, 0),
            ("0.112.0", 1, 1, 65536, new[] { 701, 11022, 30510, 9533, 1018 }, 0),
            ("0.111.1", 0, 2, 65536, new[] { 93, 961, 28992, 8228, 729 }, 829),
            ("0.112.0", 1, 4, 65536, new[] { 6, 9889, 25141, 8218, 764 }, 8571),
            ("0.113.0", 0, 1, 49152, new[] { 3516, 782, 32172, 5574, 694 }, 691),
            ("0.113.1", 1, 1, 49152, new[] { 1105, 8261, 32124, 5567, 663 }, 7282),
            ("0.114.0", 0, 2, 49152, new[] { 171, 706, 25153, 4680, 458 }, 593),
            ("0.115.0", 1, 3, 49152, new[] { 45, 8459, 25183, 4687, 399 }, 7299),
            ("0.115.0", 10, 4, 49152, new[] { 45, 8459, 25183, 4687, 399 }, 7299)
        })
        {
            var context = PairedMapEvidenceChecks.Context(version, asc, players);
            var label = $"{version} A{asc} x{players}";
            CompiledSearch Compile(params StandardMapRouteCondition[] routes)
            {
                var query = SearchQuery.Empty with { StandardMapRoutes = routes };
                if (players > 1)
                    query = SearchQuery.Empty with { Players = Enumerable.Range(0, players).Select(i =>
                        new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = query }).ToArray() };
                return SearchCompiler.Compile(query, context);
            }

            int[] counts = [10, 4, 3, 3, 8];
            foreach (var room in Enum.GetValues<StandardMapRoomType>())
            {
                var compiled = Compile(Draw(2, room, counts[(int)room]));
                var preview = RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview.Compute(compiled, 1, 1, true);
                Check(preview.Map?.MapSample == (expected[(int)room], denominator) &&
                    preview.Joint.Probability == (double)expected[(int)room] / denominator &&
                    compiled.NormalizedQuery.StandardMaps.Count == 0 &&
                    compiled.NormalizedQuery.StandardMapRoutes.Single().Groups.Count == 2,
                    $"{label} / {room} drawing counted once, original groups retained");
            }
            var across = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(Compile(first, second)));
            if (both > 0) Check(across.Probability == (double)both / denominator, label + " same-seed drawings");
            else Check(across.Probability > 0 && across.MapSample is null &&
                across.Assumptions.Any(x => x.Contains("CrossActAndOtherFamilies=AssumedIndependent")),
                label + " legacy cross-Act estimate has no paired denominator");
            foreach (var mixed in new[] { Route(2, [shop, elite]), Route(2, [shop], [elite]), Route(2, [elite], [shop]) })
            {
                var result = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(Compile(first, mixed)));
                Check(result.Probability is null && !result.ExactlyImpossible &&
                    result.UnknownComponents.Any(c => c.Contains("RouteSequenceJointMissing")),
                    label + " never use marginals for mixed groups or sequence");
            }
            Console.WriteLine($"DRAWN_MAP {label} hits={string.Join(",", expected)}/{denominator} across={across.Probability:R}");
        }

        var solo = PairedMapEvidenceChecks.Context("0.115.0", 0, 1);
        RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview Preview(SearchQuery query) =>
            RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview.Compute(SearchCompiler.Compile(query, solo), 1, 1, true);
        var pair = SearchQuery.Empty with { StandardMapRoutes = [first, second] };
        Check(Preview(pair with { StandardMaps = [new(3, rest, min, 3)] }).Joint.Probability == 688d / 49152 &&
            Preview(pair with { StandardMaps = [new(3, rest, min, 2)] }).Joint.Probability == 691d / 49152 &&
            Preview(pair with { StandardMaps = [new(0, rest, min, 12, true)] }).Joint.Probability == 188d / 49152,
            "changing an explicit per-Act or total threshold keeps both drawings");
        var restDrawing = SearchQuery.Empty with { StandardMapRoutes = [Draw(2, StandardMapRoomType.RestSite, 3)] };
        Check(Preview(restDrawing with { StandardMaps = [new(2, rest, StandardMapComparison.AtMost, 3)] }).Joint.ExactlyImpossible,
            "three extra campfires cannot fit a ceiling of three total");
        Check(Preview(restDrawing with { StandardMaps = [new(2, rest, min, 4)] }).Joint.Probability == 32172d / 49152,
            "a redundant scalar predicate must not square the frequency");
        var unseen = Preview(pair with { StandardMapRoutes = [Draw(2, elite, 5)] });
        Check(unseen.Map?.MapSample == (0, 49152) && unseen.Joint is { Probability: null, ExactlyImpossible: false },
            "an unseen drawing remains unknown");
        var partial = Preview(pair with { StandardMapRoutes = [second, Route(3, [shop, elite])] });
        Check(partial.Map?.Probability is null && partial.Joint.Probability is null && partial.KnownConditionProbability == 782d / 49152,
            "separate Act stays known without fragmenting mixed drawing");
        foreach (var id in new[] { "FLIGHT", "BIG_GAME_HUNTER" })
        {
            var changed = Preview(pair with { CustomRun = new("Standard", [new(id)]) });
            Check(changed.Map is { Probability: null, MapSample: null } && changed.Joint.Probability is null &&
                changed.KnownConditionProbability is null, "no borrowed drawing estimates for " + id);
        }
        Check(Preview(pair with { CustomRun = new("Standard", [new("HOARDER")]) }).Joint.Probability == 691d / 49152,
            "unchanged map under Hoarder");
    }

    private static void CheckMixedDrawingCountProofs()
    {
        const StandardMapRoomType m = StandardMapRoomType.Monster, f = StandardMapRoomType.RestSite,
            s = StandardMapRoomType.Shop, e = StandardMapRoomType.Elite;
        var ceiling = new StandardMapSearchCondition(2, StandardMapMetric.ReachableMaxRest, StandardMapComparison.AtMost, 3);
        var crossAct = SearchQuery.Empty with { StandardMaps = [ceiling], StandardMapRoutes = [Route(1, [s], [e]), Route(2, [f, f, f])] };
        var sameAct = crossAct with { StandardMapRoutes = [Route(2, [f, f], [s, f])] };

        void Verify(SearchContext context, SearchQuery query, bool impossible, string label)
        {
            if (context.Party is { } party)
                query = query with { Players = Enumerable.Range(0, party.Players.Count)
                    .Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)).ToArray() };
            var compiled = SearchCompiler.Compile(query, context);
            var preview = RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview.Compute(compiled, 1, 1, true);
            Check(preview.Map is { MapSample: null } map && map.ExactlyImpossible == impossible &&
                map.Probability == (impossible ? 0d : null) && preview.Joint.ExactlyImpossible == impossible &&
                preview.Joint.Probability == (impossible ? 0d : null) &&
                StandardMapProbabilityEstimator.CompareThresholds(compiled) is null, label);
        }

        foreach (var (version, players) in new[] { ("0.115.0", 1), ("0.115.0", 2), ("0.111.1", 1), ("0.111.1", 2) })
        {
            var context = PairedMapEvidenceChecks.Context(version, 0, players);
            foreach (var query in new[] { crossAct, sameAct })
            {
                Verify(context, query, true, $"{version} x{players}: three extra rests contradict a maximum of three");
                Verify(context, query with { StandardMaps = [ceiling with { Value = 4 }] }, false,
                    $"{version} x{players}: four allows the required count while the mixed route stays unpriced");
            }
        }

        var solo = PairedMapEvidenceChecks.Context("0.115.0", 0, 1);
        Verify(solo, sameAct with { StandardMaps = [ceiling with { Metric = StandardMapMetric.GuaranteedRest }] }, false,
            "a ceiling on the guaranteed minimum does not cap every path");
        var eleven = SearchQuery.Empty with { StandardMapRoutes = [Route(2, Enumerable.Repeat(m, 9).ToArray(), [f, s])] };
        Verify(solo, eleven, false, "eleven drawn rooms fit the solo row budget");
        Verify(PairedMapEvidenceChecks.Context("0.115.0", 0, 2), eleven, true,
            "eleven drawn rooms exceed the ten available multiplayer rows");
        foreach (string modifier in new[] { "FLIGHT", "BIG_GAME_HUNTER" })
            Verify(solo, sameAct with { CustomRun = new("Standard", [new(modifier)]) }, false,
                "standard counts do not prove a contradiction for " + modifier);
        Console.WriteLine("MIXED_DRAWING_COUNT_PROOF_PASS crossAct=3/4 sameAct=3/4 historicalAndParty=true variantGuards=true");
    }

    private static void CheckPartyRouteBinding()
    {
        var captured = ProductionSearchReplay.Read<ProductionSearchReplayContext>("tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        var factory = typeof(CombinationRegressionChecks).GetMethod("PartyContext", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (int players in new[] { 2, 4 })
        {
            var context = (SearchContext)factory.Invoke(null, [captured, players, null, null])!;
            var route = Route(1, Enumerable.Repeat(StandardMapRoomType.Monster, 40).ToArray());
            var table = SearchQuery.Empty with { Players = Enumerable.Range(0, players).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                { Conditions = slot == players - 1 ? SearchQuery.Empty with { StandardMapRoutes = [route] } : SearchQuery.Empty }).ToArray() };
            var bound = PartyInitialQuery.BindSharedConditions(table);
            Check(bound.StandardMapRoutes.Count == 1 && bound.Players.All(p => p.Conditions.StandardMapRoutes.Count == 0),
                "party seat route is retained once at shared level " + players);
            var compiled = SearchCompiler.Compile(table, context);
            var request = SearchPreparationCompiler.Compile(compiled, new(Seed(0), 1, 1, 1)).Plan
                ?? throw new InvalidOperationException("Party map fixture admission");
            Check(request.Model.CompiledSearch.NormalizedQuery.StandardMapRoutes.Single().Groups[0].Nodes.Count == 40,
                "party request keeps original route multiset " + players);
            Check(StandardMapExactEvaluator.Evaluate(request.Model, Seed(0)).Disposition == SearchDisposition.NoMatch &&
                ProductionExactSearchEvaluator.Evaluate(request.Model, TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, Seed(0))).Evaluation.Disposition == SearchDisposition.NoMatch,
                "independent contradiction rejects through whole-table Exact " + players);
            var estimate = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(compiled));
            Check(estimate is { Probability: 0, ExactlyImpossible: true },
                "forty drawn rooms exceed the multiplayer row limit " + players);
            var preview = RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview.Compute(compiled, 1, 1, true);
            Check(preview.Map is { Probability: 0, ExactlyImpossible: true, MapSample: null },
                "party workbench distinguishes rule bounds from unseen drawings " + players);
            Check(FamilyExecutionCoordinator.CreateRegisteredFamilies(request, false).All(f => f.FamilyId != StandardMapFamily.Id),
                "party does not acquire a new M registration " + players);
        }
    }

    private static void ValidateWitnesses(PreparedSearch plan, string seed, IReadOnlyList<SearchMatchEvidence> evidence)
    {
        static MapPosition[] Parse(string value) => value.Split('>', StringSplitOptions.RemoveEmptyEntries).Select(piece =>
        {
            string[] pair = piece.Split(':');
            return new MapPosition(int.Parse(pair[1].AsSpan(1)), int.Parse(pair[0].AsSpan(1)));
        }).ToArray();
        foreach (var route in plan.Model.CompiledSearch.NormalizedQuery.StandardMapRoutes)
        {
            var proof = evidence.Single(e => e.ConditionId == $"M.StandardMap.RouteSequence.Act{route.Act}");
            var map = Beta111MapPredictor.Predict(seed, RuntimeProfileId.Beta111,
                new ModelKey("ACT", StandardMapFamily.Context(route.Act, plan.Model.Ascension).Act.ToString().ToUpperInvariant()),
                route.Act - 1, plan.Model.Ascension, 1, false, default);
            string prefix = $"act-{route.Act}:";
            Check(proof.RouteId?.StartsWith(prefix) == true, "drawing proof identifies its Act");
            var path = Parse(proof.RouteId![prefix.Length..]);
            Check(new MapRouteSet(map).IsLegal(path), "drawing proof is one complete legal independently generated path");
            var nodes = map.Points.ToDictionary(p => p.Position);
            var groups = proof.OutcomeId!.Split('|').Select(g => Parse(g.Trim('[', ']'))).ToArray();
            Check(groups.Length == route.Groups.Count, "drawing proof retains each authored group");
            int previous = -1;
            for (int i = 0; i < groups.Length; i++)
            {
                int[] indices = groups[i].Select(p => Array.IndexOf(path, p)).ToArray();
                Check(indices.All(index => index > previous) && indices.Distinct().Count() == indices.Length,
                    "groups cannot reuse or interleave witness rooms");
                Check(groups[i].All(p => nodes[p].CanBeModified), "generated fixed endpoints never pay authored occurrences");
                Check(groups[i].Select(p => nodes[p].Type.ToString()).Order().SequenceEqual(route.Groups[i].Nodes.Select(t => t.ToString()).Order()),
                    "each proof group preserves authored multiset including duplicates");
                if (indices.Length > 0) previous = indices.Max();
            }
        }
    }
}
