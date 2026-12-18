namespace RolltheSpire2.Search.FamilyExecution;

// One complete fast predicate on the first output of a root-derived stream.
// Family preparation owns the covered obligations and the ordered rank mapping.
internal sealed record FamilyFirstDraw(string Group, ulong StreamOffset, NeowStaticDrawGateCompiler.Gate AcceptedRanks)
{
    internal bool UsesStandaloneTransformInterval { get; init; }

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
        NeowStaticDrawGateCompiler.TryCompileRanks(bound, accepts, bound, out var gate, binary64: true)
            ? new(group, streamOffset, gate!) : null;
}
