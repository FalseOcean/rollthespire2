using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

// Each position can fill at most one requested card slot. Draws from other
// sources and draws after the prefix are all credited before this test.
internal sealed record TransformationCountPrefix(int Draws, int Minimum, uint[] Words, int Skip)
{
    // The first two words are the named RNG stream offset. Up to two
    // intervals use direct comparisons. Scattered ranks share a 128-byte map.
    private const int BucketShift = 22;
    private const int Buckets = 1 << (32 - BucketShift);
    private int BlockLimit { get; init; }
    internal TransformationCountPrefix ExtendToBlockLimit() =>
        BlockLimit > Draws ? this with { Draws = BlockLimit, Minimum = Minimum + BlockLimit - Draws } : this;
    internal bool UsesMask => Words.Length == 2 + Buckets / 32;
    internal int IntervalCount => UsesMask ? 0 : (Words.Length - 2) / 2;

    internal string Shader(int offset, string buffer, bool wholeFollows = false)
    {
        // Extending the prefix is safe only when this invocation owns the
        // complete block. Shared upstream gates keep the original boundary.
        if (wholeFollows && CountPrefixShader.Select(this, Math.Max(Draws, BlockLimit)) is { } choice)
            return CountPrefixShader.Program(this, offset, buffer, choice);

        string defines = FormattableString.Invariant($"#define PREFIX_META {offset}u\n#define PREFIX_DRAWS {Draws}u\n#define PREFIX_MINIMUM {Minimum}u\n");
        defines += FormattableString.Invariant($"#define PREFIX_SKIP {Skip}u\n") + (UsesMask ? "#define PREFIX_MASK\n" : "");
        string helper = defines + FamilyGpuComputeUtility.LoadEmbeddedShader("TransformationCountPrefix.glsl");
        return GpuIntegerNumerics.ReplaceUnique(helper, "/*__RT2_T_EXTRA_RANK_RANGE__*/",
            IntervalCount == 2 ? " || approx - plan.v[at + 4u] < plan.v[at + 5u]" : "", "T")
            .Replace("plan.v[", buffer + "[", StringComparison.Ordinal);
    }

    // Verification only. The standalone transformation still sees the entire
    // output of E and must independently reproduce the next stage's population.
    internal bool MayMatch(ulong root)
    {
        var rng = new Core.Rng.Xoshiro256StarStar(unchecked(root + (Words[0] | ((ulong)Words[1] << 32))));
        rng.Advance(Skip);
        int count = 0;
        for (int i = 0; i < Draws; i++)
        {
            uint high = unchecked((uint)(rng.State.S1 >> 32) * 5760u);
            uint bucket = high >> BucketShift;
            if (UsesMask ? (Words[2 + (bucket >> 5)] & 1u << (int)(bucket & 31)) != 0 :
                unchecked(high - Words[2]) < Words[3] || IntervalCount == 2 && unchecked(high - Words[4]) < Words[5])
                count++;
            rng.NextUInt64();
        }
        return count >= Minimum;
    }

    // Coarse workload estimate for the full numerical replay after the prefix.
    // Ranks include padded boundaries. A sum also credits any overlapping padding.
    internal double EstimateReplayFraction()
    {
        double rank = UsesMask ? Words.Skip(2).Sum(BitOperations.PopCount) / (double)Buckets :
            Math.Min(1.0, (Words[3] + (IntervalCount == 2 ? (double)Words[5] : 0)) / (1L << 32));
        double fraction = 0;
        int combinations = 1;
        for (int hits = 0; hits <= Draws; hits++)
        {
            if (hits >= Minimum)
                fraction += combinations * Math.Pow(rank, hits) * Math.Pow(1 - rank, Draws - hits);
            combinations = combinations * (Draws - hits) / (hits + 1);
        }
        return fraction;
    }

    internal static TransformationCountPrefix? TryCompile(ulong streamOffset, int firstBlockDraws,
        int countedDraws, int requiredCopies, int poolSize, Func<int, bool> isRequiredRank, int skip = 0)
    {
        // The search may ignore a block's results, but not its consumption.
        // Limit speculative work. Any unsupported shape keeps full replay.
        const int maxDraws = 12;
        int slack = countedDraws - requiredCopies;
        int limit = Math.Min(firstBlockDraws, maxDraws);
        if (skip is < 0 or > 4 || slack < 0 || slack > limit - 2 ||
            !NeowStaticDrawGateCompiler.TryCompileRanks(poolSize, isRequiredRank, poolSize,
                out var gate, binary64: true) || gate!.Intervals.Count == 0) return null;

        bool mask = gate.Intervals.Count > 2;
        uint[] words = new uint[2 + (mask ? Buckets / 32 : 2 * gate.Intervals.Count)];
        words[0] = (uint)streamOffset;
        words[1] = (uint)(streamOffset >> 32);
        int at = 2;
        foreach (var interval in gate.Intervals)
        {
            var (start, width) = XoshiroDrawHighWord.MayMatchRange(interval.LowerInclusive, interval.UpperExclusive);
            if (width > uint.MaxValue) return null;
            if (!mask)
            {
                words[at++] = start;
                words[at++] = (uint)width;
                continue;
            }

            // Mark every touched bucket, rounding outwards at both ends. A
            // padded range at rank zero wraps through the last bucket.
            ulong last = (start + width - 1) >> BucketShift;
            for (ulong i = start >> BucketShift; i <= last; i++)
            {
                int bucket = (int)(i % Buckets);
                words[2 + bucket / 32] |= 1u << (bucket % 32);
            }
        }
        // Only a cost decision. A longer prefix can pay for itself if several
        // ranks contribute. Every survivor still runs the original predicate.
        for (int draws = Math.Min(limit, slack + 3); draws <= limit; draws++)
        {
            var prefix = new TransformationCountPrefix(draws, draws - slack, words, skip) { BlockLimit = limit };
            if (prefix.EstimateReplayFraction() <= .01) return prefix;
        }
        return null;
    }
}
