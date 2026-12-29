using System.Numerics;
namespace RolltheSpire2.Search.FamilyExecution.TransformationCounts;

// Offline aggregate declarations, without knowledge of game identities or regimes.
// A bound can use the whole result or only prove a mismatch. There is no
// probability assumption here. Runs can even subscribe to the same physical word.
internal readonly record struct Column(int Shift, uint Mask, int Min, int Max, int Cap);
internal readonly record struct View(ulong Stream, int Cursor, int Table);
internal sealed record Pack(Column[] Columns, View[] Views, uint[] Data, int Log)
{
    internal const int Half = 16;
}

internal static class MakePack
{
    private const int Bits = Pack.Half;
    private const int MaxCalls = 24, MaxUnique = 12, MaxTable = 1 << 17;
    private static int Value(ulong x, int row, int count) => x == CountProjection.Blocked ?
            row == count ? 1 : 0 : row == count ? 0 : CountProjection.Get(x, row);
    private static int Peak(Run z, int j, int count) => z.Rank.Max(x => Value(x, j, count));
    private static int[]? BuildColumns(Model m, out Column[] result)
    {
        int count = m.Bounds.Length, offset = 0;
        int n = count + (m.Blocks.Any(b => b.Rank.Contains(CountProjection.Blocked)) ? 1 : 0);
        var cols = new List<Column>(); var ids = new List<int>();
        result = [];
        for (int j = 0; j < n; j++)
        {
            int cap = m.Blocks.Sum(b => Peak(b, j, count) * b.Count);
            Row x = j == count ? new(0, 0) : m.Bounds[j];
            if (cap < x.Min) return null; // let caller handle contradictions
            if (x.Min == 0 && x.Max >= cap) continue;
            int width = BitOperations.Log2((uint)cap) + 1;
            if (offset + width > Bits) return null;
            cols.Add(new(offset, (1u << width) - 1, x.Min, x.Max, cap)); ids.Add(j);
            offset += width;
        }
        result = cols.ToArray();
        return ids.Count == 0 ? null : ids.ToArray();
    }

    // The true output high word is in [estimate,estimate+5759] mod 2^32.
    // For each bucket include every rank whose exact range can touch it.
    private static uint[] Buckets(int log, Run[] uses, int[] ids, Column[] columns, int count,
        Func<int, int, ulong> boundary)
    {
        int n = 1 << log;
        uint[] map = new uint[n];
        foreach (var z in uses)
        {
            uint union = 0;
            for (int j = 0; j < ids.Length; j++) union |= 1u << columns[j].Shift;
            uint[] lo = Enumerable.Repeat(union, n).ToArray(), hi = new uint[n];
            ulong lower = 0;
            for (int i = 0; i < z.Rank.Length; i++)
            {
                ulong upper = boundary(i + 1, z.Rank.Length);
                if (upper <= lower || upper > (1ul << 53)) throw new InvalidDataException();
                uint word = 0;
                for (int j = 0; j < ids.Length; j++)
                    if (Value(z.Rank[i], ids[j], count) != 0) word |= 1u << columns[j].Shift;
                long start = ((long)(lower >> 21) - 5759) >> (32 - log);
                long last = (long)((upper - 1) >> 21) >> (32 - log);
                for (long k = start; k <= last; k++)
                {
                    int key = (int)k & (n - 1);
                    lo[key] &= word; hi[key] |= word;
                }
                lower = upper;
            }
            for (int i = 0; i < n; i++) map[i] += lo[i] | (hi[i] << Bits);
        }
        return map;
    }
    internal static Pack? Compile(Model? m, int log, Func<int, int, ulong> binary64Boundary)
    {
        if (m is null || !CountProjection.Valid(m) || log < 4 || log > 15) return null;
        var ids = BuildColumns(m, out var columns);
        if (ids == null) return null;
        var use = m.Blocks.SelectMany(z => Enumerable.Range(z.Skip, z.Count).Select(i => (z, i)))
            .GroupBy(x => x.z.Stream).ToArray();
        if (use.Sum(g => (long)g.Max(x => x.i) + 1) > MaxCalls) return null;
        var data = new List<uint>(); var abi = new List<View>();
        var seen = new List<(uint[] table, int offset)>();
        foreach (var group in use)
            foreach (var node in group.GroupBy(x => x.i).OrderBy(x => x.Key))
            {
                var all = node.Select(x => x.z).ToArray();
                uint[] table = Buckets(log, all, ids, columns, m.Bounds.Length, binary64Boundary);
                int found = seen.FindIndex(x => x.table.AsSpan().SequenceEqual(table));
                int at;
                if (found < 0)
                {
                    if (seen.Count >= MaxUnique || data.Count + table.Length > MaxTable) return null;
                    at = data.Count; seen.Add((table, at)); data.AddRange(table);
                }
                else at = seen[found].offset;
                abi.Add(new(group.Key, node.Key, at));
            }
        return new(columns, abi.ToArray(), data.ToArray(), log);
    }
}
