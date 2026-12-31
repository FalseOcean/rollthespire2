using Interval = RolltheSpire2.Search.FamilyExecution.NeowStaticDrawGateCompiler.Interval;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class SearchCandidateSource
{
    internal sealed record DrawPair(Interval First, Interval Second);

    private readonly Stripe[]? _stripes;
    private readonly record struct Stripe(ulong Start, ulong Lower, ulong Width, ulong Lower2, ulong Width2);

    private Stripe[]? PairStripes(DrawPair[] pairs)
    {
        var byRank = pairs.ToLookup(p => p.First);
        if (byRank.Count != _ranges.Length) return null;
        var stripes = new Stripe[_ranges.Length];
        for (int i = 0; i < stripes.Length; i++)
        {
            var matches = byRank[_ranges[i]].ToArray();
            if (matches.Length is < 1 or > 2) return null;
            var second = matches[0].Second;
            var alternative = matches.Length == 2 ? matches[1].Second : default;
            stripes[i] = new(_ranges[i].LowerInclusive << 11, second.LowerInclusive,
                second.UpperExclusive - second.LowerInclusive, alternative.LowerInclusive,
                alternative.UpperExclusive - alternative.LowerInclusive);
        }
        return stripes;
    }

    // This check belongs to the dense root decoder, independent of the
    // first predicate. Sparse ABI1 ordinals still use their normal matcher.
    // The extra two mixes are paid on every word. The 1/8 crossover is
    // a CPU pricing heuristic for this decoder, never a proof condition.
    internal bool ScansPair => _stripes is not null && Pair!.Rate <= .125;
    internal bool ScansPairAt(FamilyConditionPerformanceProjection entry) => ScansPair && entry.ScansDenseRoots;

    // Separate and fused GPU windows on 0.115 measured 26.54/23.69
    // and 26.54/25.96. Only a body using the recovered state earns the
    // latter price. Merely asking for some event does not change N.
    internal double EntryFactor(FilterBodyDescription body) =>
        body.UsesGpu && EventPair is not null && body.Coverage is [EventResultFamily.Id] ? 1.03 : RelativeCost;

    // Dense CPU measurements include inversion, the two remaining mixes
    // and sparse output. Charge the original call only on survivors. Keep
    // measured text call coefficients out of the projection for this gate.
    internal double? EntryTime(FilterBodyDescription body, FamilyConditionPerformanceProjection entry,
        double? milliseconds, double inputs = 1)
    {
        if (!ScansPairAt(entry)) return milliseconds * EntryFactor(body);
        double ratio = FamilyCanonicalMeasuredCost.CpuWorkerRatio(body.FamilyId, body.CpuWorkers, false).Ratio;
        return inputs * (7e-6 * ratio) + Pair!.Rate * milliseconds;
    }

    internal bool TryPairedRoot(ulong i, out ulong root)
    {
        if (_stripes is null || i >= _striped)
        {
            root = RootAt(i);
            return Pair!.Matches(root);
        }
        var rows = _stripes;
        int rank = 0;
        if (rows.Length == 2) { rank = (int)(i & 1); i >>= 1; }
        else if (rows.Length > 2)
        {
            rank = (int)(i % (ulong)rows.Length);
            i /= (ulong)rows.Length;
        }
        ref readonly var stripe = ref rows[rank];
        ulong b = StateAt(stripe.Start + i);
        ulong value = InputOf(b);
        root = unchecked(value - _bias);
        ulong y = Beta110FastRng.SecondOutput(value, b) >> 11;
        return unchecked(y - stripe.Lower) < stripe.Width || unchecked(y - stripe.Lower2) < stripe.Width2;
    }

    // These disjoint first/second rectangles describe a necessary test.
    // Keep the full family for counts, identity, pickup order and later
    // observations. No pair state crosses ABI1.
    internal sealed class RequiredPair(ulong stream, DrawPair[] pairs, double firstRate)
    {
        internal double Rate { get; } = Math.Min(1, pairs.Sum(p => Width(p.First) * Width(p.Second)) / firstRate);
        private static double Width(Interval i) => Math.ScaleB((double)(i.UpperExclusive - i.LowerInclusive), -53);

        internal Func<ulong, bool> Before(Func<ulong, bool> predicate) =>
            root => Matches(root) && predicate(root);

        internal bool Matches(ulong root)
        {
            var rng = new Beta110FastRng(unchecked(root + stream));
            ulong a = rng.NextUnit53(), b = rng.NextUnit53();
            foreach (var p in pairs)
                if (a >= p.First.LowerInclusive && a < p.First.UpperExclusive &&
                    b >= p.Second.LowerInclusive && b < p.Second.UpperExclusive) return true;
            return false;
        }

        internal string Shader(bool supplied)
        {
            static string Contains(Interval range, string name) =>
                $"({name}-{Word(range.LowerInclusive)} < {Word(range.UpperExclusive - range.LowerInclusive)})";
            string test = string.Join(" || ", pairs.Select(p => $"({Contains(p.First,"first")} && {Contains(p.Second,"second")})"));
            string parameters = supplied ? ", uint64_t word, uint64_t b" : "";
            string init = supplied ? "" : $"uint64_t x = seed + {Word(Step)}; uint64_t b = splitmix_next(x); " +
                "uint64_t word = rotl64(b * uint64_t(5u), 7u) * uint64_t(9u);";
            return $$"""
                bool rt2_required_pair(uint64_t root{{parameters}}) {
                    uint64_t seed = root + {{Word(stream)}};
                    {{init}}
                    uint64_t first = word >> 11u;
                    uint64_t second = rt2_second_word(seed, b) >> 11u;
                    return {{test}};
                }
                """;
        }
    }
}
