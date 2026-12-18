using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Ui.Pages.Search;
using System.Numerics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;

internal static class MapRouteChecks
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static int MeasureCost()
    {
        var authority = RolltheSpire2.Tests.FastSearch.Beta110FastSearchFixtureAuthority.CreateBeta111(
            BaseGameModelKeys.Characters.Ironclad, 10, 0, 1);
        var context = RolltheSpire2.Search.Semantics.SearchContextFactory.From(RuntimeProfileId.Beta111,
            BaseGameModelKeys.Characters.Ironclad, 10, authority,
            new("0.111.0", "0.111.0", "beta", "MapCost", true, ""),
            RolltheSpire2.Core.World.AncientOptionConditionProfile.BroadDefault);
        foreach (int acts in new[] { 1, 3 })
        {
            var conditions = Enumerable.Range(1, acts).Select(act =>
                new RolltheSpire2.Search.Semantics.StandardMapSearchCondition(act,
                    RolltheSpire2.Search.Semantics.StandardMapMetric.GuaranteedMonster,
                    RolltheSpire2.Search.Semantics.StandardMapComparison.AtLeast, 0)).ToArray();
            var compiled = RolltheSpire2.Search.Semantics.SearchCompiler.Compile(
                RolltheSpire2.Search.Semantics.SearchQuery.Empty with { StandardMaps = conditions }, context);
            var request = RolltheSpire2.Search.Compilation.SearchPreparationCompiler.Compile(compiled,
                new("000000000000", 1, 1, 1)).Plan!;
            var fastServices = new RolltheSpire2.Search.FamilyExecution.FilterRuntimeServices(false);
            var fastBody = RolltheSpire2.Search.FamilyExecution.StandardMapFamily.Prepare(request.Model,
                RolltheSpire2.Search.Contracts.FilterExecutionPreferences.From(request.RunOptions));
            var fast = (RolltheSpire2.Search.FamilyExecution.StandardMapExecution)fastBody.CreateExecution!(fastBody,fastServices);
            var allocation = RolltheSpire2.Search.FamilyExecution.FamilyExecutionCoordinator.Plan(request, false);
            var eta = RolltheSpire2.Search.FamilyExecution.FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, allocation), allocation);
            Check(eta.Status == RolltheSpire2.Search.FamilyExecution.FamilySearchEtaStatus.Unavailable &&
                eta.TargetFamilyPipelineMs is null && fast.Body.Survival.SurvivalProbability == 1,
                "Map pricing remains deferred; explicit research timing does not restore a production quote");
            Console.WriteLine($"SOLO_MAP_ETA acts={acts};targetMs={eta.TargetSearchMeanMs};" +
                $"familyMs={eta.TargetFamilyPipelineMs};exactMs={eta.TargetExactTailMs}");
            foreach (string boundary in new[] { "FastFinalCpu", "WholeProductionExact" })
            {
                ulong offset = (ulong)((acts - 1) * 4096 + (boundary == "WholeProductionExact" ? 2048 : 0));
                bool Evaluate(ulong ordinal)
                {
                    string seed = RolltheSpire2.Search.FamilyExecution.VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, ordinal);
                    return boundary == "FastFinalCpu"
                        ? fast.MatchesRoot(Beta111Profile.Instance.ComputeRootSeed(seed))
                        : RolltheSpire2.Search.Runtime.ProductionExactSearchEvaluator.Evaluate(request.Model,
                            RolltheSpire2.Core.Prediction.TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed)).IsMatch;
                }
                for (ulong i = 0; i < 64; i++) _ = Evaluate(offset + i);
                for (int repeat = 0; repeat < 3; repeat++)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    int hits = 0;
                    for (ulong i = 0; i < 64; i++) if (Evaluate(offset + (ulong)(repeat + 1) * 64 + i)) hits++;
                    Console.WriteLine($"SOLO_MAP_COST acts={acts};boundary={boundary};repeat={repeat};" +
                        $"roots=64;start={offset + (ulong)(repeat + 1) * 64};elapsedMs={watch.Elapsed.TotalMilliseconds:F4};" +
                        $"hits={hits};warmup=64DisjointRoots;compileExcluded=true");
                }
            }
            foreach (int workers in new[] { 1, 4, 8 })
            {
                var parallelRequest = RolltheSpire2.Search.Compilation.SearchPreparationCompiler.Compile(compiled,
                    new("000000000000", 1024, 1, workers)).Plan!;
                var parallelBody = RolltheSpire2.Search.FamilyExecution.StandardMapFamily.Prepare(parallelRequest.Model,
                    RolltheSpire2.Search.Contracts.FilterExecutionPreferences.From(parallelRequest.RunOptions));
                var batch = new RolltheSpire2.Search.FamilyExecution.SearchBatch(2048, 1024);
                var input = RolltheSpire2.Search.FamilyExecution.FamilyCandidateSet.Dense(batch);
                var window = batch;
                var execution = new RolltheSpire2.Search.FamilyExecution.FilterRuntimeServices(requiresGpu: false);
                var parallelFamily = parallelBody.CreateExecution!(parallelBody,execution);
                try
                {
                    _ = parallelFamily.FilterAsync(execution, input, default).AsTask().GetAwaiter().GetResult();
                    for (int repeat = 0; repeat < 3; repeat++)
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var result = parallelFamily.FilterAsync(execution, input, default).AsTask().GetAwaiter().GetResult();
                        Console.WriteLine($"SOLO_MAP_WINDOW acts={acts};workers={workers};repeat={repeat};" +
                            $"roots=1024;start=2048;elapsedMs={watch.Elapsed.TotalMilliseconds:F4};" +
                            $"survivors={result.Count};boundary=CpuCanonicalAbi1Ready;warmup=1");
                    }
                }
                finally
                {
                    parallelFamily.DisposeAsync(execution).AsTask().GetAwaiter().GetResult();
                    execution.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
        }
        return 0;
    }
    private static void CheckProbabilityCorpus()
    {
        RolltheSpire2.Search.Semantics.SearchContext ContextForVersion(string version)
        {
            var character = BaseGameModelKeys.Characters.Ironclad;
            var authority = RolltheSpire2.Tests.FastSearch.Beta110FastSearchFixtureAuthority.CreateBeta111(character, 10, 0, 1, version);
            return RolltheSpire2.Search.Semantics.SearchContextFactory.From(RuntimeProfileId.Beta111, character, 10, authority,
                new(version, version, "", "MapProbability", true, ""), RolltheSpire2.Core.World.AncientOptionConditionProfile.BroadDefault);
        }
        var context = ContextForVersion("0.111.0");
        RolltheSpire2.Search.Selectivity.JointSelectivityResult Price(params RolltheSpire2.Search.Semantics.StandardMapSearchCondition[] conditions) =>
            RolltheSpire2.Search.Selectivity.JointSelectivityEstimator.EstimateQuery(RolltheSpire2.Search.Selectivity.SearchSelectivityInput.From(
                RolltheSpire2.Search.Semantics.SearchCompiler.Compile(RolltheSpire2.Search.Semantics.SearchQuery.Empty with {StandardMaps=conditions},context)));
        var above=new RolltheSpire2.Search.Semantics.StandardMapSearchCondition(1,RolltheSpire2.Search.Semantics.StandardMapMetric.GuaranteedElite,RolltheSpire2.Search.Semantics.StandardMapComparison.AtLeast,1);
        var below=above with {Comparison=RolltheSpire2.Search.Semantics.StandardMapComparison.AtMost,Value=0};
        Check(Math.Abs(Price(above).Probability!.Value+Price(below).Probability!.Value-1)<1e-12,"Map empirical complementary counts");
        Check(Price(above).Confidence==RolltheSpire2.Search.Selectivity.SearchSelectivityConfidence.Low,"Map is labeled empirical");
        Check(Price(above with {Value=100}).ExactlyImpossible,"One Act cannot have a hundred elite rooms on one path");
        var total=above with {Scope=0,RouteObjective=true,Metric=RolltheSpire2.Search.Semantics.StandardMapMetric.ReachableMaxElite,Value=0};
        Check(Price(total).Probability == 1 && Price(total with {Value=2}).Assumptions.Any(a=>a.Contains("NotPairedSeedJointData")),
            "Nonnegative counts are certain; nontrivial totals use the explicit convolution model");
        Check(Math.Abs(Price(total,above).Probability!.Value-Price(above).Probability!.Value)<1e-12,"Act property paid once inside total histogram model");
        var max=above with {Metric=RolltheSpire2.Search.Semantics.StandardMapMetric.ReachableMaxElite,Value=2};
        Check(Price(above,max).Probability is {} joint && joint<=Price(above).Probability && joint<=Price(max).Probability,"Same-map joint bounded by marginals");
        Check(Price(max,max with {Metric=RolltheSpire2.Search.Semantics.StandardMapMetric.ReachableMaxRest}).Probability is null,"Missing multiple-max projection stays unknown");
        var unseen=Price(above with {Value=12});
        Check(unseen.Probability == null && !unseen.ExactlyImpossible, "No sampled success within room count bounds is not a proof");
        Check(RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame.MapProbabilityExplanation(unseen.EvidenceCode,false,"zh").Contains("仍可能有解"),"Unseen can still match");
        Check(RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame.MapProbabilityExplanation(unseen.EvidenceCode,false,"en").Contains("A match may still exist"),"No-sample is not impossible in English UI");
        var original = Price(above).Probability;
        foreach (string version in new[] { "0.111.1", "0.112.0" })
        {
            context = ContextForVersion(version);
            Check(Price(above).Probability == original, "Same map rules inherit the sampled frequency: " + version);
        }
        PairedMapEvidenceChecks.CheckEstimates();
        Console.WriteLine("MAP_PROBABILITY_CORPUS_PASS");
    }
    private static string Key(IEnumerable<MapPosition> path) => string.Join(";", path.Select(p => $"{p.Row:D2},{p.Column:D2}"));
    internal static int Run()
    {
        CheckProbabilityCorpus();
        int routesChecked = 0;
        // First four MapResearchGolden vectors, plus a full second-Boss graph.
        foreach (var (seed, level, act, index) in new[] {
            ("000000000000",0,"OVERGROWTH",0), ("000000000006",0,"OVERGROWTH",0),
            ("000000000000",1,"OVERGROWTH",0), ("000000000004",1,"OVERGROWTH",0),
            ("000000067C0S",10,"GLORY",2) })
        {
            var map = Beta111MapPredictor.Predict(seed, RuntimeProfileId.Beta111, new ModelKey("ACT",act), index, level, 1, index == 2, default);
            routesChecked += Verify(map);
        }
        // Native 0.114 Hive Spoils Map, single player with Swarming Elites.
        // Choosing equally at each fork gives the two 4/2 routes less mass
        // than drawing uniformly among 90 complete coordinate paths.
        var spoils = Beta111StandardMapGenerator.GenerateSpoilsMap("2HK5A62DC77P",
            new("ACT", "HIVE"), 10, semantics: RngSemanticProfileId.Modern113);
        var combinations = new MapRouteSet.EliteRestRoutes(new MapRouteSet(spoils));
        routesChecked += Verify(spoils);
        Check(new MapRouteSet(spoils).Count == 90 && !combinations.Cells.ContainsKey((4, 3)) &&
              combinations.Cells[(4, 2)].Count == 2 &&
              Math.Abs(combinations.Cells[(4, 2)].ForkProbability - 1d / 64) < 1e-12,
            "Combining maxima or treating fork choices as uniformly distributed complete routes");
        Check(combinations.Cells[(4, 2)] is { EliteFirst: 3d / 32, RestFirst: 0 } &&
              combinations.Cells[(3, 3)] is { EliteFirst: 0, RestFirst: 1d / 32 },
            "A reachable pair can have zero probability under a local preference");
        var means = combinations.Averages();
        Check(Math.Abs(means.Random.Elites - 47d / 24) < 1e-12 && Math.Abs(means.Random.Rests - 107d / 48) < 1e-12 &&
              Math.Abs(means.EliteFirst.Elites - 23d / 8) < 1e-12 && Math.Abs(means.EliteFirst.Rests - 25d / 16) < 1e-12 &&
              Math.Abs(means.RestFirst.Elites - 17d / 12) < 1e-12 && Math.Abs(means.RestFirst.Rests - 133d / 48) < 1e-12,
            "Whole-Act averages under the three choices on the native Spoils graph");
        // Research adversary: separate Elite/Rest branches, and a Shop dead end.
        MapPredictionPoint Node(int x, int y, MapPointType type, params MapPosition[] next) => new(new(x,y),type,true,next);
        var adversary = new MapPrediction("fixture",new("ACT","OVERGROWTH"),0,7,new[] {
            Node(3,0,MapPointType.Ancient,new(1,1),new(5,1),new(0,1)), Node(1,1,MapPointType.Elite,new MapPosition(3,3)),
            Node(5,1,MapPointType.RestSite,new MapPosition(3,3)), Node(0,1,MapPointType.Shop), Node(3,3,MapPointType.Boss) },0);
        Verify(adversary);
        // Two immediate Elites tie despite different numbers of complete paths.
        // The right Elite cannot lead to a second one. A global optimizer would skip it.
        var tie = adversary with { Points = new[] {
            Node(3,0,MapPointType.Ancient,new(1,1),new(3,1),new(5,1)),
            Node(1,1,MapPointType.Elite,new(1,2),new(3,2)), Node(3,1,MapPointType.Elite,new MapPosition(3,2)),
            Node(5,1,MapPointType.RestSite,new MapPosition(3,2)), Node(1,2,MapPointType.Elite,new MapPosition(3,3)),
            Node(3,2,MapPointType.Monster,new MapPosition(3,3)), Node(3,3,MapPointType.Boss) } };
        Verify(tie);
        Check(new MapRouteSet.EliteRestRoutes(new MapRouteSet(tie)).Cells[(2, 0)].EliteFirst == .5,
            "Split equally among preferred rooms before looking any further");
        Check(new MapRouteSet(adversary,MapPointType.Shop).Value == 0,"Dead-end counted as route");
        var elite = new MapRouteSet(adversary,MapPointType.Elite).At(0);
        Check(!elite.Contains(new MapPosition(5,1)),"Independent extrema spliced");
        var commitment = new MapRouteCommitment(adversary,elite); elite[1] = new(0,1);
        Check(commitment.Coordinates[1] == new MapPosition(1,1),"Commitment not immutable");
        var crossing = adversary with { Points = new[] {
            Node(3,0,MapPointType.Ancient,new(1,1),new(5,1)),
            Node(1,1,MapPointType.Monster,new MapPosition(5,2)), Node(5,1,MapPointType.Unknown,new MapPosition(1,2)),
            Node(5,2,MapPointType.Monster,new MapPosition(3,3)), Node(1,2,MapPointType.Unknown,new MapPosition(3,3)), Node(3,3,MapPointType.Boss) } };
        var crossingSet = new MapRouteSet(crossing);
        Check(!crossingSet.IsLegal(new[]{new MapPosition(3,0),new MapPosition(1,1),new MapPosition(1,2),new MapPosition(3,3)}),"Greedy invalid path fixture");
        Check(crossingSet.IsLegal(crossingSet.Match(new[]{new MapStrokePoint(1,0),new MapStrokePoint(1,3)})),"Crossing-neighbor stroke failed");
        CheckObservedTravelMatching();
        // 2^80 equally optimal routes: count/rank must not overflow or enumerate the set.
        var many = new List<MapPredictionPoint> { Node(3,0,MapPointType.Ancient,new(1,1),new(5,1)) };
        for(int row=1; row<=80;row++) foreach(int col in new[]{1,5})
            many.Add(Node(col,row,MapPointType.Unknown,row==80 ? new[]{new MapPosition(3,81)} : new[]{new MapPosition(1,row+1),new MapPosition(5,row+1)}));
        many.Add(Node(3,81,MapPointType.Boss));
        var huge = new MapRouteSet(adversary with { Points=many },MapPointType.Unknown);
        Check(huge.Count == BigInteger.One << 80,"Big route count");
        Check(huge.Rank(huge.At(huge.Count-1)) == huge.Count-1,"Big route rank");
        var hugePairs = new MapRouteSet.EliteRestRoutes(new MapRouteSet(adversary with { Points = many }));
        Check(hugePairs.Cells[(0, 0)].Count == huge.Count && hugePairs.Cells[(0, 0)].ForkProbability == 1 &&
              hugePairs.At((0, 0), huge.Count - 1).SequenceEqual(huge.At(huge.Count - 1)),
            "Last route in a combination with more than 64 bits of routes");
        Console.WriteLine($"MapRoute PASS: 6 research/current graphs; {routesChecked} exhaustive paths; elite/rest pairs, fork probabilities, scalar extrema, all optimal ranks, matching/reversal, dead ends, immutable commitment, 2^80 count.");
        return 0;
    }

    private static void CheckObservedTravelMatching()
    {
        MapPosition start = new(3, 0), boss = new(3, 6), rightFirst = new(5, 1), leftSecond = new(1, 2);
        var points = new List<MapPredictionPoint> { new(start, MapPointType.Ancient, false, [new(1, 1), rightFirst]) };
        for (int row = 1; row < boss.Row; row++)
            foreach (int column in new[] { 1, 5 })
                points.Add(new(new(column, row), MapPointType.Monster, true, [row == boss.Row - 1 ? boss : new(column, row + 1)]));
        var pocket = new MapPosition(6, 3);
        points.Add(new(pocket, MapPointType.Shop, true, []));
        points.Add(new(boss, MapPointType.Boss, false, []));
        var map = new MapPrediction("observed", new("ACT", "OVERGROWTH"), 0, 7, points, 0);
        var graph = points.ToDictionary(point => point.Position);
        var routes = new MapRouteSet(map);
        MapStrokePoint[][] strokes =
        [
            [new(3, 0), new(3, boss.Row)],
            [new(5, 1), new(1, 2), new(5, 3), new(1, 4), new(5, 5)],
            [new(6, 3), new(6, 4)],
            [new(0, 2), new(5, 2), new(1, 4), new(4, 4)]
        ];
        foreach (var observed in new MapPosition[][] { [], [rightFirst], [start, rightFirst, leftSecond], [rightFirst, leftSecond], [pocket] })
        foreach (int remaining in Enumerable.Range(0, 4))
        foreach (bool flight in new[] { false, true })
        foreach (var stroke in strokes)
        {
            MapPosition[] prefix = observed.Length == 0 || observed[0] != start ? [start, .. observed] : observed;
            var candidates = new List<(MapPosition[] Path, int Spent)>();
            var candidate = prefix.ToList();
            void Enumerate(int jumps)
            {
                var point = candidate[^1];
                if (point == boss) { candidates.Add((candidate.ToArray(), Math.Min(remaining, jumps))); return; }
                foreach (var next in points.Where(next => next.Position.Row == point.Row + 1))
                {
                    int totalJumps = jumps + (graph[point].Children.Contains(next.Position) ? 0 : 1);
                    if (!flight && totalJumps > remaining) continue;
                    candidate.Add(next.Position);
                    Enumerate(totalJumps);
                    candidate.RemoveAt(candidate.Count - 1);
                }
            }
            Enumerate(0);
            double Cost(MapPosition[] path) => path.Sum(p => Math.Pow(p.Column - MapRouteSet.DesiredColumn(stroke, p.Row), 2));
            int firstRow = (int)Math.Ceiling(stroke.Min(s => s.Row) - .5);
            int lastRow = (int)Math.Floor(stroke.Max(s => s.Row) + .5);
            var expected = candidates.OrderBy(route => Cost(remaining == 0 || flight ? route.Path :
                    route.Path.Where(p => p.Row >= firstRow && p.Row <= lastRow).ToArray()))
                .ThenBy(route => route.Spent).ThenBy(route => Cost(route.Path))
                .ThenBy(route => Key(route.Path), StringComparer.Ordinal).FirstOrDefault().Path ?? [];
            var actual = routes.MatchFrom(stroke, observed, remaining, flight);
            Check(actual.SequenceEqual(expected), $"Observed Boots/Flight matching vs exhaustive oracle; observed={Key(observed)}; remaining={remaining}; flight={flight}");
            Check(actual.SequenceEqual(routes.MatchFrom(stroke.AsEnumerable().Reverse().ToArray(), observed, remaining, flight)),
                "Reversing a hand-drawn route preserves the budgeted match");
            if (actual.Length == 0) continue;
            Check(routes.AllowsObservedPrefix(actual, observed, remaining, flight), "Budgeted match can be read back");
            Check(routes.RemainingBoots(actual, observed, remaining, flight) ==
                  remaining - candidates.Single(c => c.Path.SequenceEqual(actual)).Spent, "Only unwalked jumps spend charges");
            var commitment = new MapRouteCommitment(map, actual, observed, remaining, flight);
            Check(commitment.Coordinates.SequenceEqual(actual), "Budgeted route commitment retains the matched coordinates");
        }
        var tied = routes.MatchFrom(strokes[0], [rightFirst], 3, false);
        var bend = new MapRouteSet(map with { Points = points.Select(p => p.Position == rightFirst
            ? p with { Children = [leftSecond] } : p).ToArray() });
        var shortLine = bend.MatchFrom([new(3, 0), new(5, 1)], [start], 3, false);
        Check(shortLine[1] == rightFirst && shortLine[2] == leftSecond &&
            bend.RemainingBoots(shortLine, [start], 3, false) == 3,
            "a short stroke to the first room does not request a jump where the printed path bends later");
        Check(tied[2] == new MapPosition(5, 2), "Equal stroke fit prefers an ordinary line even when the crossed neighbor sorts first");
        Check(routes.MatchFrom(strokes[0], [pocket], 0, false).Length == 0, "An observed dead end never falls back to an unrelated route");
        Check(!routes.AllowsObservedPrefix(tied, [new(1, 1)], 3, true), "Even a legal flight path cannot override a different observed prefix");
        Check(!routes.AllowsObservedPrefix([start, rightFirst, new(1, 3), new(1, 4), new(1, 5), boss], [rightFirst], 3, true),
            "Unwalked free travel cannot jump over a row");
        Console.WriteLine("MAP_OBSERVED_TRAVEL_MATCH_PASS independent exhaustive suffixes; Boots 0–3; Flight; preserved prefix; tie preference; forward/reverse; commitment readback");
    }

    private static int Verify(MapPrediction map)
    {
        var nodes = map.Points.ToDictionary(p=>p.Position);
        var start = map.Points.MinBy(p=>p.Position.Row)!.Position;
        var end = map.Points.Where(p=>p.Type==MapPointType.Boss).MaxBy(p=>p.Position.Row)!.Position;
        var paths = new List<MapPosition[]>(); var scratch = new List<MapPosition>();
        void Walk(MapPosition p)
        {
            scratch.Add(p);
            if(p==end) paths.Add(scratch.ToArray()); else foreach(var next in nodes[p].Children) Walk(next);
            scratch.RemoveAt(scratch.Count-1);
        }
        Walk(start); paths = paths.OrderBy(Key,StringComparer.Ordinal).ToList();
        var all = new MapRouteSet(map);
        Check(all.Count==paths.Count,"All path count vs enumeration");
        var distribution = new MapRouteSet.EliteRestRoutes(all);
        // Independent forward enumeration, including only exits found on complete paths.
        var exits = paths.SelectMany(path => path.Zip(path.Skip(1))).Distinct().ToLookup(edge => edge.First, edge => edge.Second);
        double Weight(MapPosition[] path, MapPointType? prefer)
        {
            double probability = 1;
            foreach (var (from, to) in path.Zip(path.Skip(1)))
            {
                var options = exits[from];
                if (options.Any(option => nodes[option].Type == prefer))
                    options = options.Where(option => nodes[option].Type == prefer);
                if (!options.Contains(to)) return 0;
                probability /= options.Count();
            }
            return probability;
        }
        var groups = paths.GroupBy(path => (path.Count(p => nodes[p].Type == MapPointType.Elite),
            path.Count(p => nodes[p].Type == MapPointType.RestSite))).ToArray();
        Check(distribution.Cells.Count == groups.Length &&
              Math.Abs(distribution.Cells.Values.Sum(cell => cell.ForkProbability) - 1) < 1e-12,
            "Every completed route should belong to exactly one combination");
        foreach (var group in groups)
        {
            var cell = distribution.Cells[group.Key];
            Check(cell.Count == group.Count(), "Wrong coordinate route count for an elite/rest combination");
            Check(Math.Abs(group.Sum(p => Weight(p, null)) - cell.ForkProbability) < 1e-12 &&
                  Math.Abs(group.Sum(p => Weight(p, MapPointType.Elite)) - cell.EliteFirst) < 1e-12 &&
                  Math.Abs(group.Sum(p => Weight(p, MapPointType.RestSite)) - cell.RestFirst) < 1e-12,
                "Next-room preference vs exhaustive path weights at " + group.Key);
            int rank = 0;
            foreach (var path in group)
                Check(path.SequenceEqual(distribution.At(group.Key, rank++)), "Combination browser skipped or reordered a route");
        }
        foreach(var metric in new[]{MapPointType.Unknown,MapPointType.Elite,MapPointType.RestSite,MapPointType.Shop,MapPointType.Monster})
        {
            int Count(MapPosition[] path) => path.Count(p=>nodes[p].Type==metric);
            int target = metric==MapPointType.Monster ? paths.Min(Count) : paths.Max(Count);
            var expected = paths.Where(p=>Count(p)==target).ToArray();
            var optimal = new MapRouteSet(map,metric,metric==MapPointType.Monster);
            Check(optimal.Value==target && optimal.Count==expected.Length,"Extrema/count vs exhaustive");
            for(int i=0;i<expected.Length;i++)
                Check(optimal.IsLegal(optimal.At(i)) && Key(optimal.At(i))==Key(expected[i]) && optimal.Rank(expected[i])==i,"Optimal lexicographic rank");
            var restricted = optimal.Match(new[]{new MapStrokePoint(-3,0),new MapStrokePoint(9,end.Row)});
            Check(optimal.IsLegal(restricted) && Count(restricted)==target,"Optimal-set stroke restriction");
        }
        var strokes = new List<MapStrokePoint[]>();
        foreach(double x in new double[]{-5,0,3,6,11}) strokes.Add(new[]{new MapStrokePoint(x,0),new MapStrokePoint(x,end.Row)});
        strokes.Add(new[]{new MapStrokePoint(-5,0),new MapStrokePoint(10,end.Row)});
        strokes.Add(map.Points.GroupBy(p=>p.Position.Row).OrderBy(g=>g.Key).Select(g=>new MapStrokePoint(g.Key%2==0 ? g.Min(p=>p.Position.Column):g.Max(p=>p.Position.Column),g.Key)).ToArray());
        strokes.Add(new[]{new MapStrokePoint(2,4),new MapStrokePoint(5,4)});
        foreach(var stroke in strokes)
        {
            var actual = all.Match(stroke);
            double Cost(MapPosition[] path)=>path.Sum(p=>Math.Pow(p.Column-MapRouteSet.DesiredColumn(stroke,p.Row),2));
            Check(all.IsLegal(actual),"Illegal global match");
            Check(Math.Abs(Cost(actual)-paths.Min(Cost))<1e-7,"Not globally minimal");
            Check(Key(actual)==Key(all.Match(stroke.AsEnumerable().Reverse().ToArray())),"Drawing direction changed route");
        }
        return paths.Count;
    }
}

