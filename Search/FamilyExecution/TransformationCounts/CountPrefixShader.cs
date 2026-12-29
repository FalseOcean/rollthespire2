using System.Text;
using System.Globalization;
namespace RolltheSpire2.Search.FamilyExecution;

// GPU implementation of a bounded count with a fixed RNG cursor.
// Each time we need only the high word of b. No game, card, family or key.
internal static class CountPrefixShader
{
    internal readonly record struct Choice(char Body, int Count, int Cut);
    // The original packed gate remains the authority on allowed and
    // required positions. A cost hint cannot alter a shared intermediate.
    internal static Choice? Select(TransformationCountPrefix x, int budget)
    {
        int slack = x.Draws - x.Minimum;
        double p = x.UsesMask ? x.Words.Skip(2).Sum(System.Numerics.BitOperations.PopCount) / 1024.0 :
            Math.Min(1.0, (x.Words[3] + (x.IntervalCount == 2 ? (double)x.Words[5] : 0)) / 4294967296.0);
        double Group(int j)
        {
            if (j <= slack) return 1;
            double survive = 0;
            int n = 1;
            for (int k = 0; k <= slack; k++)
            {
                survive += n * Math.Pow(p, j - k) * Math.Pow(1 - p, k);
                n = n * (j - k) / (k + 1);
            }
            return 1 - Math.Pow(1 - Math.Clamp(survive, 0.0, 1.0), 32);
        }
        const double price = 24;
        double branch = 0.98; // one transition, rounded up after D3D12 pilots
        double initial = x.Draws + price * Group(x.Draws);
        double best = initial;
        int take = x.Draws, cut = 0;
        for (int n = x.Draws; n <= budget; n++)
        {
            double tail = price * Group(n);
            for (int j = slack; j < n; j++)
            {
                int after = j == slack ? 0 : j;
                double fee = after == 0 ? n : after + branch + (n - after) * Group(after);
                if (fee + tail < best - 1e-8) { best = fee + tail; take = n; cut = after; }
            }
        }
        if (take <= 5 && initial - best < 0.50) return null;
        return new(take >= 9 ? 'g' : 'q', take, cut);
    }

    internal static string Program(TransformationCountPrefix x, int offset, string buf, Choice choice)
    {
        int n = choice.Count, used = x.Skip + n, slack = x.Draws - x.Minimum;
        return Build(used, x.Skip, n - slack, offset, buf, x.IntervalCount, choice);
    }
    private static string Build(int used, int skip, int required, int offset, string words, int intervals, Choice choice)
    {
        bool pair = choice.Body == 'g';
        var body = new StringBuilder();
        void Add(FormattableString value) => body.Append("    ").Append(FormattableString.Invariant(value)).Append('\n');
        string Word(int k) => words + "[" + (offset + k).ToString(CultureInfo.InvariantCulture) + "u]";
        body.Append("bool may_supply_prefix(uint64_t root) {\n");
        Add($"uint tally=0u;");
        Add($"uint64_t prefixStream=root+make_u64({Word(0)}, {Word(1)});");
        if (pair)
        {
            Add($"uint64_t wa=splitmix_next(prefixStream); uint64_t wb=splitmix_next(prefixStream);");
            Add($"uint64_t wc=splitmix_next(prefixStream); uint64_t wd=splitmix_next(prefixStream);");
            foreach (char t in "abcd") Add($"uvec2 {t}=uvec2(uint(w{t}),uint(w{t}>>32u));");
            Add($"uvec2 f=a^d; c=c^a^b;");
        }
        else
        {
            Add($"uint64_t a=splitmix_next(prefixStream); uint64_t b=splitmix_next(prefixStream);");
            Add($"uint64_t c=splitmix_next(prefixStream); uint64_t d=splitmix_next(prefixStream);");
            Add($"uint64_t f=a^d; c=c^a^b;");
        }
        int slack = choice.Count - required;
        for (int j = 0; j < used; j++)
        {
            Add($"{{");
            if (j >= skip)
            {
                Add($"uint z={(pair ? "b.y" : "uint(b>>32u)")}*5760u;");
                if (intervals == 0)
                {
                    Add($"uint part=z>>22u;");
                    Add($"tally += ({words}[{offset + 2}u+(part>>5u)]>>(part&31u))&1u;");
                }
                else if (intervals == 1) Add($"tally+=uint(z-{Word(2)}<{Word(3)});");
                else if (intervals == 2) Add($"tally+=uint(z-{Word(2)}<{Word(3)} || z-{Word(4)}<{Word(5)});");
                else throw new InvalidDataException();
                int seen = j - skip + 1;
                if (seen == choice.Cut) Add($"if(tally<{seen - slack}u)return false;");
            }
            if (j + 1 < used)
            {
                if (j + 2 == used) Add($"b=c;");
                else if (pair)
                {
                    Add($"uvec2 y=f^uvec2(b.x<<17u,(b.y<<17u)|(b.x>>15u));");
                    if (j + 3 < used)
                        Add($"uvec2 t=d^b;d=(t.yx<<13u)|(t>>19u);f^=b^d;");
                    Add($"b=c;c=y;");
                }
                else
                {
                    Add($"uint64_t y=f^(b<<17u);");
                    if (j + 3 < used) Add($"d=rt2_rotate_left45_split32(d^b); f^=b^d;");
                    Add($"b=c;c=y;");
                }
            }
            Add($"}}");
        }
        Add($"return tally>={required}u;");
        return body.Append("}\n").ToString();
    }
}
