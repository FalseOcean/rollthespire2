using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

// Internal coordinates in the Final sample. Keep drawing groups, property
// identities and the required route witness intact in the player's query.
internal readonly record struct MapSampleBound(int Scope, int Dimension, StandardMapComparison Comparison, int Value)
{
    // Six minima/prefix fields precede the five route maxima in MapOutcomeSignature.
    private const int FirstMaximum = 6;
    internal int MaximumDimension => Dimension < FirstMaximum ? -1 : Dimension - FirstMaximum;
    internal int FixedOccurrences => MaximumDimension is 0 or 2 ? 1 : 0;
    internal bool Accepts(int actual) => Comparison == StandardMapComparison.AtLeast ? actual >= Value : actual <= Value;

    internal static MapSampleBound From(StandardMapSearchCondition condition) =>
        new(condition.Scope, condition.Metric switch
        {
            StandardMapMetric.GuaranteedMonster => 0, StandardMapMetric.GuaranteedElite => 1,
            StandardMapMetric.GuaranteedRest => 2, StandardMapMetric.GuaranteedUnknown => 4,
            StandardMapMetric.ForcedMonsterPrefix => 5, StandardMapMetric.ReachableMaxMonster => 6,
            StandardMapMetric.ReachableMaxElite => 7, StandardMapMetric.ReachableMaxRest => 8,
            StandardMapMetric.ReachableMaxUnknown => 10, _ => throw new ArgumentOutOfRangeException(nameof(condition))
        }, condition.Comparison, condition.Value);

    internal static bool TryProjectDrawings(SearchContext context, IReadOnlyList<StandardMapRouteCondition> routes,
        out MapSampleBound[] bounds)
    {
        bounds = [];
        if (routes.Count == 0) return true;
        if (!StandardMapProbabilityEstimator.UsesStandardLayout(context)) return false;

        var projected = new List<MapSampleBound>(routes.Count);
        foreach (var route in routes)
        {
            // Extra rooms and gaps are allowed. If every requested room has
            // the same type, its first k occurrences satisfy all ordered groups.
            // This argument fails even for two types in a single unordered group.
            var required = RequiredDrawingRooms(route);
            if (required.Length > 1) return false;
            projected.AddRange(required);
        }
        bounds = projected.ToArray();
        return true;
    }

    // These are necessary room counts, even for mixed groups or sequences.
    // A standard path also visits the fixed first Monster and final RestSite.
    internal static MapSampleBound[] RequiredDrawingRooms(StandardMapRouteCondition route) => route.ToSequenceQuery().Groups
        .SelectMany(group => group.Nodes).GroupBy(MapBasisScalars.Index)
        .Select(rooms =>
        {
            var bound = new MapSampleBound(route.Act, FirstMaximum + rooms.Key, StandardMapComparison.AtLeast, rooms.Count());
            return bound with { Value = checked(bound.Value + bound.FixedOccurrences) };
        }).ToArray();
}
