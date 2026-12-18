namespace RolltheSpire2.Search.FamilyExecution;

// Given only the upper word of xoshiro256** state word 1, determine whether
// its output could enter the requested half-open 53-bit mantissa interval.
internal static class XoshiroDrawHighWord
{
    // An interior high word is certain even if the missing low product
    // contributes its maximum carry. Exclude both boundary words, since
    // either of them may represent only part of a mantissa interval.
    internal static (uint Start, uint Possible, uint Certain)? DecisionRange(NeowStaticDrawGateCompiler.Interval interval)
    {
        var (start, count) = MayMatchRange(interval.LowerInclusive, interval.UpperExclusive);
        if (count is <= 2 * Margin or > uint.MaxValue) return null;
        return (start, (uint)count, (uint)count - 2 * Margin);
    }
    internal const uint Margin = 5760;

    internal static (uint Start, ulong Count) MayMatchRange(ulong lowerInclusive, ulong upperExclusive)
    {
        // rotl(5*x,7)*9 = 5760*x + 9*((5*x mod 2^64)>>57), modulo 2^64.
        // The low word contributes at most 5759 to the result's high word.
        // Compare 5760 * high32(x) to this cyclic range by unsigned subtraction.
        uint first = (uint)(lowerInclusive >> 21);
        uint last = (uint)((upperExclusive - 1) >> 21);
        return (unchecked(first - 5759u), (ulong)last - first + 5760);
    }
}
