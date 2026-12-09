namespace RolltheSpire2.Search.FamilyExecution;

// Each position can fill at most one requested card slot. Draws from other
// sources and draws after the prefix are all credited before this test.
internal sealed record TransformationCountPrefix(int Draws, int Minimum, uint[] Words)
{
    internal int IntervalCount => (Words.Length - 2) / 2;

    // Coarse workload estimate for the full numerical replay after the prefix.
    // Ranks include padded boundaries. A sum also credits any overlapping padding.
    internal double EstimateReplayFraction()
    {
        double rank = Math.Min(1.0, (Words[3] + (IntervalCount == 2 ? (double)Words[5] : 0)) / (1L << 32));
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
        int countedDraws, int requiredCopies, int poolSize, Func<int, bool> isRequiredRank, int maxIntervals)
    {
        int slack = countedDraws - requiredCopies;
        if (slack is < 0 or >= 8) return null;
        int draws = Math.Min(firstBlockDraws, Math.Min(8, slack + 3));
        int minimum = draws - slack;
        if (minimum < 2 || !NeowStaticDrawGateCompiler.TryCompileRanks(
            poolSize, isRequiredRank, maxIntervals, out var gate, binary64: true)) return null;

        ulong accepted = 0;
        var words = new List<uint> { (uint)streamOffset, (uint)(streamOffset >> 32) };
        foreach (var interval in gate!.Intervals)
        {
            accepted += interval.UpperExclusive - interval.LowerInclusive;
            if (accepted > NeowStaticDrawGateCompiler.MantissaSpace / 16) return null;
            var (start, width) = XoshiroDrawHighWord.MayMatchRange(interval.LowerInclusive, interval.UpperExclusive);
            words.Add(start);
            words.Add(checked((uint)width));
        }
        return accepted == 0 ? null : new(draws, minimum, words.ToArray());
    }
}
