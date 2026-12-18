using System.Numerics;

namespace RolltheSpire2.Core.Prediction.Maps;

internal sealed partial class MapRouteSet
{
    // Count complete coordinate paths and independently split probability at
    // each fork. Merged suffixes are reused, even when their prefixes differ.
    internal sealed class EliteRestRoutes
    {
        internal readonly record struct Totals(BigInteger Count, double ForkProbability, double EliteFirst, double RestFirst);
        internal readonly record struct Means(double Elites, double Rests);
        private readonly MapRouteSet _routes;
        private readonly Dictionary<(int Elites, int Rests), Totals>[] _suffix;
        internal IReadOnlyDictionary<(int Elites, int Rests), Totals> Cells => _suffix[0];

        internal EliteRestRoutes(MapRouteSet routes)
        {
            _routes = routes;
            _suffix = new Dictionary<(int, int), Totals>[routes._nodes.Length];
            for (int i = _suffix.Length - 1; i >= 0; i--)
            {
                var cells = _suffix[i] = new();
                if (i == routes._end)
                {
                    cells[(0, 0)] = new(1, 1, 1, 1);
                    continue;
                }
                var exits = routes._next[i];
                var type = routes._nodes[i].Type;
                // Look only one step ahead. Split ties between preferred exits;
                // if there are none, all exits have equal probability.
                int eliteExits = exits.Count(j => routes._nodes[j].Type == MapPointType.Elite);
                int restExits = exits.Count(j => routes._nodes[j].Type == MapPointType.RestSite);
                foreach (int child in exits)
                {
                    var next = routes._nodes[child].Type;
                    double Share(MapPointType target, int choices) =>
                        choices == 0 ? 1d / exits.Length : next == target ? 1d / choices : 0;
                    double eliteShare = Share(MapPointType.Elite, eliteExits);
                    double restShare = Share(MapPointType.RestSite, restExits);
                    foreach (var ((elites, rests), value) in _suffix[child])
                    {
                        var key = (elites + (type == MapPointType.Elite ? 1 : 0),
                            rests + (type == MapPointType.RestSite ? 1 : 0));
                        var before = cells.GetValueOrDefault(key);
                        cells[key] = new(before.Count + value.Count,
                            before.ForkProbability + value.ForkProbability / exits.Length,
                            before.EliteFirst + value.EliteFirst * eliteShare,
                            before.RestFirst + value.RestFirst * restShare);
                    }
                }
            }
        }

        internal (Means Random, Means EliteFirst, Means RestFirst) Averages()
        {
            Means Summarize(Func<Totals, double> probability) => new(
                Cells.Sum(row => row.Key.Elites * probability(row.Value)),
                Cells.Sum(row => row.Key.Rests * probability(row.Value)));
            return (Summarize(t => t.ForkProbability), Summarize(t => t.EliteFirst), Summarize(t => t.RestFirst));
        }

        // Same left-to-right order as the existing route browser, skipping
        // subtrees by their count for the remaining pair.
        internal MapPosition[] At((int Elites, int Rests) pair, BigInteger rank)
        {
            if (rank < 0 || rank >= Cells.GetValueOrDefault(pair).Count)
                throw new ArgumentOutOfRangeException(nameof(rank));
            var path = new List<MapPosition>();
            int i = 0;
            while (true)
            {
                var node = _routes._nodes[i];
                path.Add(node.Position);
                if (i == _routes._end) return path.ToArray();
                if (node.Type == MapPointType.Elite) pair.Elites--;
                if (node.Type == MapPointType.RestSite) pair.Rests--;
                foreach (int child in _routes._next[i])
                {
                    var count = _suffix[child].GetValueOrDefault(pair).Count;
                    if (rank < count) { i = child; break; }
                    rank -= count;
                }
            }
        }
    }
}
