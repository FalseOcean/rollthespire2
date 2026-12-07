using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal static class StandardMapExactEvaluator
{
    internal const string FlightTravelPolicy = "MapTravel.Flight";
    internal const string RouteEvidenceCode = "StandardActMap.RouteSequence.Final";

    internal static SearchQueryEvaluation Evaluate(SearchModel request, string seed, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var conditions = request.CompiledSearch.NormalizedQuery.StandardMaps;
        var routes = request.CompiledSearch.NormalizedQuery.StandardMapRoutes;
        var research = request.CompiledSearch.NormalizedQuery.ElitePrefixResearch;
        if (conditions.Count == 0 && routes.Count == 0 && research is null) return SearchQueryEvaluation.Match();
        if (request.ProfileId != RolltheSpire2.Compatibility.RuntimeProfileId.Beta111)
            return SearchQueryEvaluation.Unsupported("StandardMap.Beta111Required");
        var config = request.CompiledSearch.Context.AppliedCustomRun;
        bool bigGame = config?.Has("BIG_GAME_HUNTER") == true;
        bool flight = config?.Has("FLIGHT") == true;
        var values = new Dictionary<int,MapOutcomeSignature>();
        var travel = new Dictionary<int, (MapNode Start, MapNode Boss)>();
        (MapNode Start, MapNode Boss) Travel(int act)
        {
            if (travel.TryGetValue(act, out var graph)) return graph;
            var map = Beta111StandardMapGenerator.GenerateSearchMap(seed, StandardMapFamily.Context(act, request.Ascension,
                request.Authority.VersionResolution.SemanticProfileId)
                with { IsMultiplayer = request.Authority.PlayersCount > 1 }, bigGame, token);
            graph = map.TravelGraph(flight);
            travel.Add(act, graph);
            return graph;
        }
        bool match = StandardMapFamily.Matches(conditions,act =>
        {
            if (values.TryGetValue(act,out var value)) return value;
            var graph = Travel(act);
            value=MapBasisScalars.Evaluate(graph.Start, graph.Boss); values.Add(act,value); return value;
        });
        if (!match) return SearchQueryEvaluation.NoMatch("StandardMap.PredicateRejected");
        var evidence = new List<SearchMatchEvidence>();
        if (conditions.Count > 0 || routes.Count > 0)
            evidence.Add(new("StandardActMap.PreHook.Final", StreamDomain:"act_map", ConditionId:"M.StandardMap"));
        static string Positions(IEnumerable<MapPosition> path) => string.Join(">", path.Select(p => $"r{p.Row}:c{p.Column}"));
        if (research is not null)
        {
            var start = Travel(1).Start;
            var result = research.Mode == ElitePrefixResearchMode.FloorSeven
                ? ElitePrefixResearchEvaluator.EvaluateFloorSeven(start, token)
                : ElitePrefixResearchEvaluator.Evaluate(start, research.ExtraMonsters, research.Unknowns, token);
            if (!result.Matches) return SearchQueryEvaluation.NoMatch("ElitePrefixResearch.AllPathsRejected");
            // This certifies the universal graph predicate, not a single route witness.
            evidence.Add(new("StandardActMap.ElitePrefixResearch.AllPaths.Final", Act:1, StreamDomain:"act_map",
                ConditionId:"ElitePrefixResearch",
                OutcomeId:"allPaths=true;" + (research.Mode == ElitePrefixResearchMode.FloorSeven
                    ? "firstEliteFloor=7;prefixIcons=Monster,Unknown;counts=unrestricted;"
                    : $"fixedMonsters=1;extraMonsters={research.ExtraMonsters};unknowns={research.Unknowns};") +
                    $"visitedStates={result.VisitedStates};firstElites=" + Positions(result.FirstElites)));
        }
        foreach (var route in routes)
        {
            var graph = Travel(route.Act);
            var result = MapRouteSequenceEvaluator.Evaluate(graph.Start, graph.Boss, route.ToSequenceQuery(), token);
            if (!result.Matches) return SearchQueryEvaluation.NoMatch("StandardMap.RouteSequenceRejected");
            // Map path identity is evidence local to this Act graph, never an opening
            // choice or a commitment to follow this path in the real game.
            evidence.Add(new(RouteEvidenceCode, Act:route.Act, StreamDomain:"act_map",
                ChoicePolicyId: flight ? FlightTravelPolicy : null,
                EvidenceCode: bigGame ? new RolltheSpire2.Core.Prediction.EvidenceCode("search.map.big-game-hunter") : default,
                ConditionId:$"M.StandardMap.RouteSequence.Act{route.Act}",
                RouteId:$"act-{route.Act}:" + Positions(result.Path),
                OutcomeId:string.Join("|", result.MatchedGroups.Select(group => "[" + Positions(group) + "]"))));
        }
        return SearchQueryEvaluation.Match(evidence);
    }
}
