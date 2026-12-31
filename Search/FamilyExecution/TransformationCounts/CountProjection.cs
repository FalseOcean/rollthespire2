using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution.TransformationCounts;

// A draw contributes zero or one per row, possibly to multiple rows.
// Repetition has replacement. A fixed number of words is consumed.
// Different factors need not be probabilistically independent.
internal readonly record struct Row(int Min, int Max);
internal sealed record Run(ulong Stream, int Skip, int Count, ulong[] Rank);
// Only effects of known draws. Preserve offsets even for unobserved
// draws. A hidden prefix or omitted row still needs its original replay.
internal sealed record Model(Row[] Bounds, Run[] Blocks, bool Hidden = false)
{
    internal static Model? Create(Row[] rows, IEnumerable<Run> observed, bool hidden = false)
    {
        var blocks = new List<Run>();
        foreach (var item in observed)
        {
            if (!item.Rank.Any(x => x != 0)) continue;
            if (blocks.Count > 0 && blocks[^1] is var z && z.Stream == item.Stream &&
                z.Skip + z.Count == item.Skip && z.Rank.SequenceEqual(item.Rank))
                blocks[^1] = z with { Count = z.Count + item.Count };
            else blocks.Add(item);
        }
        var result = new Model(rows, blocks.ToArray(), hidden);
        return CountProjection.Valid(result) ? result : null;
    }
}
internal readonly record struct Mark(uint Subset, int Lower);
internal sealed record Useful(int[] Symbol, Mark[] Gates, long Effort)
{
    internal bool Marked(uint subset, int rank) => Symbol[rank] >= 0 && ((subset >> Symbol[rank]) & 1) != 0;
}

// A proof on all sequences of rank choices, not on observed outcomes.
// Abort the optional proof on large state spaces. Never truncate a set.
internal static class CountProjection
{
    internal const ulong Blocked = ulong.MaxValue;
    internal const int Classes = 10;
    internal const int Rows = 8;
    internal const int Depth = 16;
    internal const int Total = 96;
    internal const int Limit = 2_000_000;
    internal static ulong Unit(int i) => i >= 0 && i < Rows ? 1UL << (i * 8) : throw new ArgumentOutOfRangeException(nameof(i));
    internal static int Get(ulong key, int i) => (int)((key >> (8 * i)) & 255);
    internal static bool Valid(Model m)
    {
        if (m.Bounds.Length > Rows || m.Blocks.Length is < 1 or > 24 ||
                m.Bounds.Any(x => x.Min < 0 || x.Max < x.Min) ||
                m.Blocks.Any(z => z.Count < 1 || z.Skip < 0 || z.Rank.Length is < 1 or > 8192) ||
                m.Blocks.Sum(z => (long)z.Count) > Total) return false;
        ulong legal = 0;
        for (int j = 0; j < m.Bounds.Length; j++) legal |= Unit(j);
        return m.Blocks.All(z => z.Rank.All(x => x == Blocked || (x & ~legal) == 0));
    }

    private sealed class Stop : Exception;
    private sealed class Work(int allowance)
    {
        internal int Cost;
        private void Step(int n) { Cost += n; if (Cost > allowance) throw new Stop(); }
        // Exact sums needed only up to each effective saturation. For rows
        // with no real upper bound the suffix can only add nonnegative amounts.
        private HashSet<ulong> Elsewhere(Model m, int focus)
        {
            var states = new HashSet<ulong> { 0 }; int total = m.Blocks.Sum(x => x.Count);
            for (int b = 0; b < m.Blocks.Length; b++)
            {
                if (b == focus) continue;
                var block = m.Blocks[b];
                ulong[] options = block.Rank.Where(a => a != Blocked).Distinct().ToArray();
                if (options.Length > 128) throw new Stop();
                if (options is [0]) continue;
                for (int i = 0; i < block.Count; i++)
                {
                    var next = new HashSet<ulong>();
                    Step(checked(states.Count * options.Length));
                    foreach (ulong a in states)
                        foreach (ulong b1 in options)
                        {
                            ulong s = a + b1;
                            bool ok = true;
                            for (int k = 0; k < m.Bounds.Length; k++)
                            {
                                var r = m.Bounds[k]; int c = Get(s, k);
                                if (c > r.Max) { ok = false; break; }
                                if (r.Max >= total && c > r.Min) s -= (ulong)(c - r.Min) * Unit(k);
                            }
                            if (ok) next.Add(s);
                        }
                    if (next.Count > 25000) throw new Stop();
                    states = next;
                    if (states.Count == 0) return states;
                }
            }
            return states;
        }
        private static bool Fits(ulong t, Row[] rows)
        {
            for (int k = 0; k < rows.Length; k++)
            {
                int c = Get(t, k);
                if (c < rows[k].Min || c > rows[k].Max) return false;
            }
            return true;
        }
        // Find necessary counts across every feasible histogram, including
        // all possible contributions from the other draw blocks.
        internal Useful? Solve(Model m, int b)
        {
            Run z = m.Blocks[b];
            if (z.Count > Depth) return null;
            var cls = z.Rank.Where(v => v != Blocked).Distinct().ToArray();
            if (cls.Length is < 1 or > Classes) return null;
            int[] symbol = z.Rank.Select(v => Array.IndexOf(cls, v)).ToArray();
            var other = Elsewhere(m, b);
            if (other.Count == 0) return null;
            int[] h = new int[cls.Length], counts = new int[1 << cls.Length];
            uint[] support = new uint[counts.Length];
            int n = 0;
            void Enumerate(int k, int left, ulong sum)
            {
                if (k == cls.Length - 1)
                {
                    h[k] = left; sum += cls[k] * (uint)left;
                    Step(other.Count);
                    bool possible = false;
                    foreach (var add in other) if (Fits(sum + add, m.Bounds)) { possible = true; break; }
                    if (!possible) return;
                    n++; Step(support.Length);
                    for (int s = 1; s < support.Length; s++)
                    {
                        counts[s] = counts[s & (s - 1)] + h[BitOperations.TrailingZeroCount((uint)s)];
                        support[s] |= 1u << counts[s];
                    }
                    return;
                }
                for (int j = 0; j <= left; j++)
                {
                    h[k] = j; Enumerate(k + 1, left - j, sum + cls[k] * (uint)j);
                }
            }
            Enumerate(0, z.Count, 0);
            if (n == 0) return null;
            var gates = new Mark[support.Length - 1];

            for (uint s = 1; s < support.Length; s++)
            {
                int low = BitOperations.TrailingZeroCount(support[s]);

                gates[s - 1] = new(s, low);
            }
            return new(symbol, gates, Cost);
        }
    }
    internal static Useful? Infer(Model m, int focus, int allowance = Limit)
    {
        if (!Valid(m) || focus < 0 || focus >= m.Blocks.Length) return null;
        try { return new Work(allowance).Solve(m, focus); } catch (Stop) { return null; }
    }
}
