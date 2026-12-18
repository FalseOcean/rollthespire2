using System.Numerics;

namespace RolltheSpire2.Core.Prediction.Maps;

internal static partial class Beta111StandardMapGenerator
{
    private static SortedDictionary<string, List<MapNode[]>> FindGraphSegmentDictionary(
        MapNode start, ReferenceRng rng)
    {
        // Before layout each edge advances one row and each column names a
        // unique node within that row. Stop at the first boss, as FindAllPaths
        // does. The longest standard map has Start + 15 rooms + Boss.
        const int rows = 17;
        const int kinds = (int)MapPointType.Ancient + 1;
        var nodes = new MapNode[rows * MapWidth];
        var children = new uint[nodes.Length];
        var columnsByType = new uint[rows * kinds];
        var starts = new List<MapNode>();
        bool Index(MapNode node)
        {
            rng.CheckCancellation();
            int id = node.Row * MapWidth + node.Col;
            if (nodes[id] is not null)
                return node.PointType == MapPointType.Boss || children[id] != 0;
            nodes[id] = node;
            if (node.PointType != MapPointType.Boss)
            {
                foreach (MapNode child in node.Children)
                    if (Index(child)) children[id] |= 1u << child.Col;
                if (children[id] == 0) return false; // no complete path from here
                if (IsValidSegmentStart(node)) starts.Add(node);
            }
            columnsByType[node.Row * kinds + (int)node.PointType] |= 1u << node.Col;
            return true;
        }

        Index(start);
        var sorted = new SortedDictionary<string, List<MapNode[]>>(StringComparer.Ordinal);
        var prefix = new uint[rows];
        var available = new uint[rows];
        var path = new MapNode[rows];

        // For a single key, replay *all* eligible paths in original child order.
        // A first path can block a later pair even if it has no disjoint partner
        // itself. On retention its whole interior becomes unavailable, so the
        // rest of each such subtree can be skipped while unwinding.
        bool Retain(MapNode node, int first, int last, List<MapNode[]> group)
        {
            rng.CheckCancellation();
            int row = node.Row;
            uint bit = 1u << node.Col;
            if ((available[row] & bit) == 0) return false;
            path[row] = node;
            if (row == last)
            {
                group.Add(path[first..(last + 1)]);
                return true;
            }
            foreach (MapNode child in node.Children)
                if (Retain(child, first, last, group))
                {
                    available[row] &= ~bit;
                    return true;
                }
            return false;
        }

        // All columns in a frontier can be reached with the same room sequence.
        // Two retained segments need distinct columns at EVERY interior row.
        // Only a shared child of two frontier columns can finish such a pair.
        void Explore(MapNode source, int row, uint frontier)
        {
            rng.CheckCancellation();
            uint next = 0, merges = 0;
            while (frontier != 0)
            {
                uint edges = children[row * MapWidth + BitOperations.TrailingZeroCount(frontier)];
                merges |= next & edges;
                next |= edges;
                frontier &= frontier - 1;
            }
            row++;
            while (merges != 0)
            {
                int col = BitOperations.TrailingZeroCount(merges);
                merges &= merges - 1;
                if (!IsValidSegmentEnd(nodes[row * MapWidth + col])) continue;
                Array.Copy(prefix, source.Row + 1, available, source.Row + 1, row - source.Row - 1);
                available[row] = 1u << col;
                var group = new List<MapNode[]>();
                path[source.Row] = source;
                foreach (MapNode child in source.Children) Retain(child, source.Row, row, group);
                if (group.Count > 1) sorted.Add(GenerateSegmentKey(group[0]), group);
            }
            if (BitOperations.PopCount(next) < 2) return;
            for (int kind = 0; kind < kinds; kind++)
            {
                uint matching = next & columnsByType[row * kinds + kind];
                if (BitOperations.PopCount(matching) < 2) continue;
                prefix[row] = matching;
                Explore(source, row, matching);
            }
        }

        foreach (MapNode source in starts) Explore(source, source.Row, 1u << source.Col);
        return sorted;
    }
}
