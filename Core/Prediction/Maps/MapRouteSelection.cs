using System.Numerics;

namespace RolltheSpire2.Core.Prediction.Maps;

internal readonly record struct MapStrokePoint(double Column, double Row);

/// <summary>Explicit UI-authored commitment tied to one immutable standard-map snapshot.</summary>
internal sealed class MapRouteCommitment
{
    public MapPrediction Map { get; }
    public IReadOnlyList<MapPosition> Coordinates { get; }
    public MapRouteCommitment(MapPrediction map, IEnumerable<MapPosition> coordinates)
        : this(map, coordinates, []) { }

    internal MapRouteCommitment(MapPrediction map, IEnumerable<MapPosition> coordinates, IReadOnlyList<MapPosition> walked)
        : this(map, coordinates, walked, null, false) { }

    internal MapRouteCommitment(MapPrediction map, IEnumerable<MapPosition> coordinates, IReadOnlyList<MapPosition> walked,
        int wingedBootsUses, bool freeTravel)
        : this(map, coordinates, walked, (int?)wingedBootsUses, freeTravel) { }

    private MapRouteCommitment(MapPrediction map, IEnumerable<MapPosition> coordinates, IReadOnlyList<MapPosition> walked,
        int? wingedBootsUses, bool freeTravel)
    {
        var copy = coordinates.ToArray();
        var routes = new MapRouteSet(map);
        if (!(wingedBootsUses is { } uses ? routes.AllowsObservedPrefix(copy, walked, uses, freeTravel)
            : routes.AllowsObservedPrefix(copy, walked))) throw new ArgumentException("Not a complete map route.");
        Map = map;
        Coordinates = Array.AsReadOnly(copy);
    }
}

/// <summary>
/// Map-local DAG matching and scalar extrema. Adapted from the research evaluator's
/// reverse min-path DP and dead-end exclusion, without its Search query surface.
/// Counts and ranks optimal paths instead of materializing an exponential route list.
/// Start is the unique lowest-row node; destination is the terminal Boss (including second Boss).
/// </summary>
internal sealed partial class MapRouteSet
{
    private readonly MapPredictionPoint[] _nodes;
    private readonly Dictionary<MapPosition, int> _indices;
    private readonly int[][] _next;
    private readonly BigInteger[] _counts;
    private readonly int _end;
    public BigInteger Count => _counts[0];
    public int Value { get; }

    public MapRouteSet(MapPrediction map, MapPointType? metric = null, bool minimize = false, bool freeTravel = false)
    {
        _nodes = map.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column).ToArray();
        if (_nodes.Length < 2 || _nodes[0].Position.Row == _nodes[1].Position.Row)
            throw new ArgumentException("Expected a unique map start.");
        _indices = _nodes.Select((p, i) => (p.Position, i)).ToDictionary(p => p.Position, p => p.i);
        _end = Array.FindLastIndex(_nodes, p => p.Type == MapPointType.Boss);
        if (_end < 0 || _nodes[_end].Children.Count != 0) throw new ArgumentException("Expected terminal Boss.");
        _next = new int[_nodes.Length][];
        _counts = new BigInteger[_nodes.Length];
        var scores = new int[_nodes.Length];
        var flightRows = freeTravel ? _nodes.ToLookup(p => p.Position.Row, p => p.Position) : null;
        for (int i = _nodes.Length - 1; i >= 0; i--)
        {
            var next = flightRows is null ? _nodes[i].Children : flightRows[_nodes[i].Position.Row + 1];
            var children = next.Distinct().Select(p => _indices.TryGetValue(p, out int j)
                && p.Row > _nodes[i].Position.Row ? j : throw new ArgumentException("Invalid map DAG edge."))
                .OrderBy(j => _nodes[j].Position.Row).ThenBy(j => _nodes[j].Position.Column).ToArray();
            int own = _nodes[i].Type == metric ? 1 : 0;
            if (i == _end) { _counts[i] = 1; scores[i] = own; _next[i] = Array.Empty<int>(); continue; }
            var reachable = children.Where(j => _counts[j] > 0).ToArray();
            if (reachable.Length == 0) { _next[i] = Array.Empty<int>(); continue; }
            int best = minimize ? reachable.Min(j => scores[j]) : reachable.Max(j => scores[j]);
            scores[i] = own + best;
            _next[i] = metric is null ? reachable : reachable.Where(j => scores[j] == best).ToArray();
            foreach (int j in _next[i]) _counts[i] += _counts[j];
        }
        if (Count == 0) throw new ArgumentException("No complete Start to Boss route.");
        Value = scores[0];
    }

    public MapPosition[] At(BigInteger rank)
    {
        if (rank < 0 || rank >= Count) throw new ArgumentOutOfRangeException(nameof(rank));
        var path = new List<MapPosition>();
        int i = 0;
        while (true)
        {
            path.Add(_nodes[i].Position);
            if (i == _end) return path.ToArray();
            foreach (int j in _next[i])
                if (rank < _counts[j]) { i = j; break; } else rank -= _counts[j];
        }
    }

    public bool IsLegal(IReadOnlyList<MapPosition> path)
    {
        if (path.Count < 2 || path[0] != _nodes[0].Position || path[^1] != _nodes[_end].Position) return false;
        for (int p = 1; p < path.Count; p++)
            if (!_indices.TryGetValue(path[p - 1], out int i) || !_indices.TryGetValue(path[p], out int j) || !_next[i].Contains(j)) return false;
        return true;
    }

    internal bool AllowsObservedPrefix(IReadOnlyList<MapPosition> path, IReadOnlyList<MapPosition> walked)
    {
        if (IsLegal(path)) return true;
        if (walked.Count == 0 || path.Count < 2 || path[0] != _nodes[0].Position || path[^1] != _nodes[_end].Position) return false;
        int prefix = WalkedPrefixLength(path, walked);
        if (prefix < 0) return false;
        for (int i = 1; i < path.Count; i++)
            if (!_indices.TryGetValue(path[i - 1], out int a) || !_indices.TryGetValue(path[i], out int b) ||
                path[i].Row <= path[i - 1].Row || i >= prefix && !_next[a].Contains(b)) return false;
        return true;
    }

    internal bool AllowsObservedPrefix(IReadOnlyList<MapPosition> path, IReadOnlyList<MapPosition> walked,
        int wingedBootsUses, bool freeTravel) => RemainingBoots(path, walked, wingedBootsUses, freeTravel) is not null;

    internal int? RemainingBoots(IReadOnlyList<MapPosition> path, IReadOnlyList<MapPosition> walked,
        int wingedBootsUses, bool freeTravel)
    {
        ValidateWingedBootsUses(wingedBootsUses);
        if (path.Count < 2 || path[0] != _nodes[0].Position || path[^1] != _nodes[_end].Position) return null;
        int prefix = WalkedPrefixLength(path, walked);
        if (prefix < 0) return null;
        int previous = 0;
        for (int p = 1; p < path.Count; p++)
        {
            if (!_indices.TryGetValue(path[p], out int next) || next <= previous || path[p].Row <= path[p - 1].Row)
                return null;
            if (p >= prefix)
            {
                int spent = TravelCost(previous, next, wingedBootsUses, freeTravel);
                if (spent < 0) return null;
                wingedBootsUses -= spent;
            }
            previous = next;
        }
        return wingedBootsUses;
    }

    internal static int WalkedPrefixLength(IReadOnlyList<MapPosition> path, IReadOnlyList<MapPosition> walked)
    {
        if (walked.Count == 0) return 0;
        int start = path[0] == walked[0] ? 0 : 1;
        return path.Skip(start).Take(walked.Count).SequenceEqual(walked) ? start + walked.Count : -1;
    }

    public BigInteger Rank(IReadOnlyList<MapPosition> path)
    {
        if (!IsLegal(path)) throw new ArgumentException("Route not in this set.");
        BigInteger rank = 0;
        for (int p = 1; p < path.Count; p++)
            foreach (int j in _next[_indices[path[p - 1]]])
                if (_nodes[j].Position == path[p]) break; else rank += _counts[j];
        return rank;
    }

    public MapPosition[] Match(IReadOnlyList<MapStrokePoint> stroke)
        => MatchFrom(stroke, []);

    public MapPosition[] MatchFrom(IReadOnlyList<MapStrokePoint> stroke, IReadOnlyList<MapPosition> walked)
    {
        var desired = DesiredColumns(stroke);
        var cost = Enumerable.Repeat(double.PositiveInfinity, _nodes.Length).ToArray();
        var chosen = new int[_nodes.Length];
        for (int i = _nodes.Length - 1; i >= 0; i--)
        {
            if (_counts[i] == 0) continue;
            double own = Math.Pow(_nodes[i].Position.Column - desired[_nodes[i].Position.Row], 2);
            if (i == _end) { cost[i] = own; continue; }
            foreach (int j in _next[i])
                if (own + cost[j] < cost[i] - 1e-9) { cost[i] = own + cost[j]; chosen[i] = j; }
        }
        var path = new List<MapPosition> { _nodes[0].Position };
        int cursor = 0;
        foreach (var pos in walked)
        {
            if (path[^1] == pos) continue;
            if (!_indices.TryGetValue(pos, out int next) || pos.Row <= path[^1].Row || _counts[next] == 0)
                return Match(stroke);
            cursor = next;
            path.Add(pos);
        }
        while (cursor != _end) { cursor = chosen[cursor]; path.Add(_nodes[cursor].Position); }
        return path.ToArray();
    }

    internal MapPosition[] MatchFrom(IReadOnlyList<MapStrokePoint> stroke, IReadOnlyList<MapPosition> walked,
        int wingedBootsUses, bool freeTravel)
    {
        ValidateWingedBootsUses(wingedBootsUses);
        var desired = DesiredColumns(stroke);
        var path = new List<MapPosition> { _nodes[0].Position };
        int cursor = 0;
        for (int i = 0; i < walked.Count; i++)
        {
            var position = walked[i];
            if (i == 0 && position == path[0]) continue;
            if (!_indices.TryGetValue(position, out int next) || position.Row <= path[^1].Row) return [];
            cursor = next;
            path.Add(position);
        }

        // The same node can have different suffixes depending on how many
        // charges remain. The fixed historical prefix costs no charges here.
        var byRow = _nodes.Select((point, index) => (point, index)).ToLookup(pair => pair.point.Position.Row, pair => pair.index);
        // A short stroke asks us to complete the rest of the route. Never
        // spend a charge merely to stay near the last column beyond the pen.
        double low = stroke.Min(p => p.Row) - .5, high = stroke.Max(p => p.Row) + .5;
        var suffixes = new (double Cost, int Uses, double Extension, int Next)[_nodes.Length, wingedBootsUses + 1];
        for (int i = _nodes.Length - 1; i >= cursor; i--)
        {
            var position = _nodes[i].Position;
            double own = Math.Pow(position.Column - desired[position.Row], 2);
            bool outside = wingedBootsUses > 0 && !freeTravel && (position.Row < low || position.Row > high);
            double drawn = outside ? 0 : own;
            double extension = outside ? own : 0;
            var children = _nodes[i].Children.Select(point => _indices[point]);
            var nextRow = byRow[position.Row + 1];
            var next = (freeTravel ? nextRow : wingedBootsUses == 0 ? children : children.Union(nextRow)).Order().ToArray();
            for (int uses = 0; uses <= wingedBootsUses; uses++)
            {
                var best = (Cost: double.PositiveInfinity, Uses: int.MaxValue, Extension: double.PositiveInfinity, Next: -1);
                if (i == _end) best = (drawn, 0, extension, -1);
                else foreach (int child in next)
                {
                    int spent = TravelCost(i, child, uses, freeTravel);
                    if (spent < 0) continue;
                    var suffix = suffixes[child, uses - spent];
                    if (double.IsPositiveInfinity(suffix.Cost)) continue;
                    double cost = drawn + suffix.Cost;
                    double extra = extension + suffix.Extension;
                    int totalUses = spent + suffix.Uses;
                    if (cost < best.Cost - 1e-9 || Math.Abs(cost - best.Cost) <= 1e-9 &&
                        (totalUses < best.Uses || totalUses == best.Uses && extra < best.Extension - 1e-9))
                        best = (cost, totalUses, extra, child);
                }
                suffixes[i, uses] = best;
            }
        }
        if (double.IsPositiveInfinity(suffixes[cursor, wingedBootsUses].Cost)) return [];
        while (cursor != _end)
        {
            int next = suffixes[cursor, wingedBootsUses].Next;
            wingedBootsUses -= TravelCost(cursor, next, wingedBootsUses, freeTravel);
            path.Add(_nodes[next].Position);
            cursor = next;
        }
        return path.ToArray();
    }

    private static void ValidateWingedBootsUses(int uses)
    {
        if (uses is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(uses));
    }

    private int TravelCost(int previous, int next, int uses, bool freeTravel)
    {
        var target = _nodes[next].Position;
        bool line = _nodes[previous].Children.Contains(target);
        if (!freeTravel && line) return 0;
        if (target.Row != _nodes[previous].Position.Row + 1) return -1;
        if (line) return 0;
        return uses > 0 ? 1 : freeTravel ? 0 : -1;
    }

    private Dictionary<int, double> DesiredColumns(IReadOnlyList<MapStrokePoint> stroke)
    {
        if (stroke.Count < 2 || stroke.Any(p => !double.IsFinite(p.Column) || !double.IsFinite(p.Row)))
            throw new ArgumentException("A finite stroke with at least two points is required.");
        return _nodes.Select(p => p.Position.Row).Distinct().ToDictionary(r => r, r => DesiredColumn(stroke, r));
    }

    // Row intersections, averaged for loops. Reversing the stroke has the same samples.
    // Partial strokes extend the nearest endpoint/row sample to the remaining map rows.
    internal static double DesiredColumn(IReadOnlyList<MapStrokePoint> stroke, double row)
    {
        var intersections = new List<double>();
        for (int i = 1; i < stroke.Count; i++)
        {
            var a = stroke[i - 1]; var b = stroke[i];
            if (row < Math.Min(a.Row, b.Row) || row > Math.Max(a.Row, b.Row)) continue;
            intersections.Add(Math.Abs(a.Row - b.Row) < 1e-9 ? (a.Column + b.Column) / 2
                : a.Column + (b.Column - a.Column) * (row - a.Row) / (b.Row - a.Row));
        }
        if (intersections.Count > 0) return intersections.OrderBy(x => x).Average();
        double nearest = stroke.Min(p => Math.Abs(p.Row - row));
        return stroke.Where(p => Math.Abs(Math.Abs(p.Row - row) - nearest) < 1e-9).Select(p => p.Column).OrderBy(x => x).Average();
    }
}
