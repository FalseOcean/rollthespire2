using RolltheSpire2.Search.FamilyExecution.TransformationCounts;
namespace RolltheSpire2.Search.FamilyExecution;

// Read only pre-existing rank -> counter effects offered by the family.
// Fall back instead of assuming a missing row, life cycle, or consumes-first
// prefix. "Hidden" says the count classifier is not sufficient, even locally.
internal static class CountLayout
{
    internal enum Layout { Ancient, Scoped, Joint, Interval }
    internal readonly record struct Flags(Layout Layout, bool Prefix, bool Remainder, bool LimitTargetCopies, bool Partial);
    private static int I(uint n) => checked((int)n);
    private static int Upper(uint n) => (int)Math.Min(int.MaxValue, n);
    internal static Model? Read(uint[][] body, Flags f)
    {
        if (body is not [var a, var p] || p.Length == 0 || f.Layout == Layout.Interval) return null;
        int at = 0;
        uint Next() => a[at++];
        int Value() => I(Next());
        ulong Key() => Next() | ((ulong)Next() << 32);
        if (f.Layout == Layout.Ancient)
        {
            if (a.Length < 9) return null;
            ulong shift = Key();
            int n = Value(), poolSize = Value(), targets = Value(), rare = Value(), all = Value(), c = Value();
            if (c > CountProjection.Rows || p.Length != poolSize || all > 1 || a.Length != 9 + 2 * c || n < 1) return null;
            var rows = new List<Row>();
            for (int i = 0; i < c; i++) rows.Add(new(Value(), Upper(Next())));
            if (targets != rows.Sum(x => x.Min) || all == 0 && rows.Any(x => x.Max < n)) return null;
            bool checkRare = rare > 0;
            if (checkRare) rows.Add(new(rare, int.MaxValue));
            if (rows.Count > CountProjection.Rows) return null;
            int before = Value();
            var vals = new ulong[p.Length];
            for (int i = 0; i < vals.Length; i++)
            {
                uint x = p[i]; int counter = (int)(x & 0x3fffffffu);
                if (counter > c) return null;
                if ((x & 0x40000000u) != 0) { if (all == 0) return null; vals[i] = CountProjection.Blocked; continue; }
                if (counter != 0) vals[i] |= CountProjection.Unit(counter - 1);
                if (checkRare && (x & 0x80000000u) != 0) vals[i] |= CountProjection.Unit(c);
            }
            return new(rows.ToArray(), [new Run(shift, before, n, vals)], f.Partial);
        }
        var blocks = new List<Run>(); bool hidden = f.Partial;
        int streams, count = 0, allDraws = 0, required = 0;
        bool joint = f.Layout == Layout.Joint;
        Row[] claims;
        if (joint)
        {
            count = Value(); streams = Value(); required = Value();
            if (count > CountProjection.Rows) return null;
            claims = new Row[count];
            for (int i = 0; i < count; i++) claims[i] = new(Value(), Upper(Next()));
            if (required != claims.Sum(x => x.Min)) return null;
        }
        else
        {
            required = Value(); allDraws = Value(); streams = Value();
            if (required == 0 || !f.Remainder && f.LimitTargetCopies) return null;
            claims = [new(required, f.LimitTargetCopies ? required : int.MaxValue)];
        }
        int observed = 0;
        if (streams is < 1 or > 24) return null;
        for (int i = 0; i < streams; i++)
        {
            ulong shift = Key(); int n = Value(), before = 0;
            if (n < 1 || n > 24) return null;
            if (joint || f.Prefix)
            {
                uint pool = Next(), wanted = Next();
                if (wanted > pool) return null;
                if (pool != 0) before++;
                if (wanted != 0) hidden = true; // ignored as a necessary relaxation
            }
            for (int j = 0; j < n; j++)
            {
                int start = Value(), len = Value(), amount = Value();
                if (len is < 1 or > 8192 || amount is < 1 or > 96 || start > p.Length - len) return null;
                uint contributes = joint ? 1 : Next();
                if (contributes > 1) return null;
                if (contributes == 1) observed += amount;
                var rank = new ulong[len];
                if (contributes == 1)
                {
                    for (int slot = 0; slot < len; slot++)
                    {
                        uint v = p[start + slot];
                        if (!joint)
                        {
                            if (v > 2 || !f.Remainder && v == 2) return null;
                            rank[slot] = v == 2 ? CountProjection.Blocked : v;
                        }
                        else
                        {
                            if (v == uint.MaxValue) { if (!f.Remainder) return null; rank[slot] = CountProjection.Blocked; continue; }
                            if (v >= p.Length) return null;
                            int num = I(p[v]);
                            if (num > count || v + num >= p.Length) return null;
                            for (int d = 1; d <= num; d++)
                            {
                                int id = I(p[v + d]); if (id >= count) return null;
                                ulong bit = CountProjection.Unit(id);
                                if ((rank[slot] & bit) != 0) return null;
                                rank[slot] |= bit;
                            }
                        }
                    }
                }
                if (rank.Any(v => v != 0))
                {
                    // Joining adjacent repetitions changes no cursor and
                    // preserves the exact rank signatures of this block.
                    if (j > 0 && blocks.Count > 0 && blocks[^1] is var z && z.Stream == shift && z.Skip + z.Count == before && z.Rank.SequenceEqual(rank))
                        blocks[^1] = z with { Count = z.Count + amount };
                    else blocks.Add(new(shift, before, amount, rank));
                }
                before += amount;
            }
        }
        if (at != a.Length || !joint && allDraws != observed ||
           joint && !f.Remainder && claims.Any(x => x.Max < observed)) return null;
        return new(claims, blocks.ToArray(), hidden);
    }
}
