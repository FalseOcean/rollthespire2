using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal static class StandardMapExactEvaluator
{
    internal const string FlightTravelPolicy = "MapTravel.Flight";
    internal const string RouteEvidenceCode = "StandardActMap.RouteSequence.Final";

    internal static SearchQueryEvaluation Evaluate(SearchModel request, TrustedRootHashInput input, CancellationToken token = default)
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
        var map = new StandardMapObservation(input, request.Ascension, request.Authority.PlayersCount,
            request.Authority.VersionResolution.SemanticProfileId, bigGame, flight, token);
        int required = StandardMapFamily.RequiredActs(request.CompiledSearch.NormalizedQuery);
        int missing = required & ~StandardMapLayout.ForSeed(request.Authority.WorldAuthority?.Beta109Generation,
            request.Authority.PlayersCount > 1, required, input);
        foreach (var c in conditions)
            if ((missing & StandardMapLayout.Scope(c.Scope)) == 0 &&
                !StandardMapFamily.Accepts(c, StandardMapFamily.Measure(c, map.Scalars)))
                return SearchQueryEvaluation.NoMatch("StandardMap.PredicateRejected");
        var evidence = new List<SearchMatchEvidence>();
        if (conditions.Count > 0 || routes.Count > 0)
            evidence.Add(new("StandardActMap.PreHook.Final", StreamDomain:"act_map", ConditionId:"M.StandardMap"));
        static string Positions(IEnumerable<MapPosition> path) => string.Join(">", path.Select(p => $"r{p.Row}:c{p.Column}"));
        if (research is not null && (missing & 1) == 0)
        {
            var result = map.Prefix(research);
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
            if ((missing & StandardMapLayout.Scope(route.Act)) != 0) continue;
            var result = map.Route(route);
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
        if (missing != 0)
            return SearchQueryEvaluation.Unknown("StandardMap.ActLayoutUnknown:Act" +
                string.Join(",", Enumerable.Range(1, 3).Where(act => (missing & StandardMapLayout.Scope(act)) != 0)));
        return SearchQueryEvaluation.Match(evidence);
    }
}

// A per-seed view of the initial search graphs. Route counts, same-path
// groups and universal prefixes all use the same travel rules. These graphs
// never refer to a played map or to a route the player has drawn in Analysis.
internal sealed class StandardMapObservation(TrustedRootHashInput input, int ascension, int players, RngSemanticProfileId semantics,
    bool bigGame, bool flight, CancellationToken token)
{
    internal StandardMapObservation(string canonicalSeed, int ascension, int players, RngSemanticProfileId semantics,
        bool bigGame, bool flight, CancellationToken token)
        : this(TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, canonicalSeed),
            ascension, players, semantics, bigGame, flight, token) { }

    private readonly Dictionary<int, MapOutcomeSignature> _values = [];
    private readonly Dictionary<int, (MapNode Start, MapNode Boss)> _travel = [];

    private (MapNode Start, MapNode Boss) Travel(int act)
    {
        if (_travel.TryGetValue(act, out var graph)) return graph;
        var map = Beta111StandardMapGenerator.GenerateSearchMap(input, StandardMapFamily.Context(act, ascension, semantics)
            with { IsMultiplayer = players > 1 }, bigGame, token);
        graph = map.TravelGraph(flight);
        _travel.Add(act, graph);
        return graph;
    }

    internal MapOutcomeSignature Scalars(int act)
    {
        if (_values.TryGetValue(act, out var value)) return value;
        var graph = Travel(act);
        value = MapBasisScalars.Evaluate(graph.Start, graph.Boss);
        _values.Add(act, value);
        return value;
    }

    internal MapRouteSequenceResult Route(StandardMapRouteCondition route)
    {
        var graph = Travel(route.Act);
        return MapRouteSequenceEvaluator.Evaluate(graph.Start, graph.Boss, route.ToSequenceQuery(), token);
    }

    internal ElitePrefixResearchResult Prefix(ElitePrefixResearchCondition research)
    {
        var start = Travel(1).Start;
        return research.Mode == ElitePrefixResearchMode.FloorSeven
            ? ElitePrefixResearchEvaluator.EvaluateFloorSeven(start, token)
            : ElitePrefixResearchEvaluator.Evaluate(start, research.ExtraMonsters, research.Unknowns, token);
    }
}
