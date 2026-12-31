namespace RolltheSpire2.Search.FamilyExecution;

// One complete fast predicate on the first output of a root-derived stream.
// Family preparation owns the covered obligations and the ordered rank mapping.
internal sealed record FamilyFirstDraw(string Group, ulong StreamOffset, NeowStaticDrawGateCompiler.Gate AcceptedRanks)
{
    internal bool UsesStandaloneTransformInterval { get; init; }

    internal const string CpuRevision = ".FirstDrawIntervals.v2";

    // A complete one-output predicate has no subsequent draw or ordinary
    // replay. The dense P1 envelope includes root generation and partitioning.
    internal FamilyPhysicalQuote? CpuQuote(string familyId, int workers, FamilyPhysicalQuoteRequest geometry)
    {
        if (geometry.CompactInput) return null;
        int n = AcceptedRanks.Intervals.Count;
        double p = AcceptedRanks.Intervals.Sum(r => (double)(r.UpperExclusive - r.LowerInclusive)) /
            NeowStaticDrawGateCompiler.MantissaSpace;
        // The same scanner took 6-9 ns for sparse output, 15-19 ns at
        // half acceptance, and 9-10 ns near saturation. Account for both
        // the branch and the cost of publishing ordered ordinals.
        double ns = 7 + n - 1 + 36 * p * (1 - p) + 2 * p;
        return FamilyCoarsePricing.Cpu(familyId, "FirstDrawIntervals", ns, workers, geometry,
            FormattableString.Invariant($"FirstOutputAndIntervals;Intervals={n};Acceptance={p:R};NoFurtherReplay"));
    }

    // Use the same binary64 intervals as the physical GPU followers.
    // Keep the single-interval path free of a per-candidate predicate loop.
    internal Func<ulong, bool> CpuMatcher()
    {
        ulong offset = StreamOffset;
        if (AcceptedRanks.Intervals is [var range])
        {
            ulong lower = range.LowerInclusive, width = range.UpperExclusive - lower;
            return root => unchecked((Beta110FastRng.FirstOutput(root + offset) >> 11) - lower) < width;
        }
        var ranges = AcceptedRanks.Intervals.ToArray();
        return root =>
        {
            ulong value = Beta110FastRng.FirstOutput(unchecked(root + offset)) >> 11;
            foreach (var interval in ranges)
                if (value >= interval.LowerInclusive && value < interval.UpperExclusive) return true;
            return false;
        };
    }

    // Substitution is a property of the compiled fast predicate. Keep
    // deferred obligations and projections, including V given W, even
    // though the GPU now emits the intersection in a single dispatch.
    internal static bool CanFollow(SearchCandidateSource source, FilterBodyDescription first, FilterBodyDescription next) =>
        !ReferenceEquals(first, next) && next.FirstDraw is not null && !source.Supplies(next.FirstDraw) &&
        !source.Supplies(first.FirstDraw) && (next.FamilyId != EventResultFamily.Id || source.EventPair is null || source.Covers(first.Coverage)) &&
        next.Coverage is [var id] && id == next.FamilyId &&
        CanShareRoot(first, next);

    internal static bool CanShareRoot(FilterBodyDescription first, FilterBodyDescription next) =>
        first.RequiredPassedCoverage is null && next.RequiredPassedCoverage is null &&
        first.PlayersCount == 1 && next.PlayersCount == 1 && first.ProfileId == next.ProfileId &&
        first.InputIdentity == next.InputIdentity && first.NumericRequirements == next.NumericRequirements &&
        first.NumericRequirements == (GpuNumericRequirements.Int64 | GpuNumericRequirements.Float64) &&
        first.UsesGpu && next.UsesGpu && first.CanBindPrivateSerial && next.CanBindPrivateSerial;

    // FamilyFirstDraw.glsl reads this tail after the unmodified family metadata.
    // The compiled shader is independent of the event target and its pool positions.
    internal uint[] AppendTo(uint[] header)
    {
        var ranges = AcceptedRanks.Intervals;
        var result = new uint[checked(header.Length + 3 + 4 * ranges.Count)];
        header.CopyTo(result, 0);
        int at = header.Length;
        Write(unchecked(StreamOffset + 0x9e3779b97f4a7c15UL)); // Read the initial s1 with one SplitMix step.
        result[at++] = (uint)ranges.Count;
        foreach (var interval in ranges)
        {
            Write(interval.LowerInclusive);
            Write(interval.UpperExclusive);
        }
        return result;

        void Write(ulong value)
        {
            result[at++] = (uint)value;
            result[at++] = (uint)(value >> 32);
        }
    }

    internal static FamilyFirstDraw? Compile(string group, ulong streamOffset, int bound, Func<int, bool> accepts) =>
        NeowStaticDrawGateCompiler.TryCompileRanks(bound, accepts, bound, out var gate)
            ? new(group, streamOffset, gate!) : null;
}
