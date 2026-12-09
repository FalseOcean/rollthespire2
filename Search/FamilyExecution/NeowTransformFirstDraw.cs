namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record NeowTransformFirstDraw(NeowStaticDrawGateCompiler.Interval[] Intervals)
{
    internal static NeowTransformFirstDraw? TryCreate(IEnumerable<NeowStaticDrawGateCompiler.Interval> ranges)
    {
        var intervals = ranges.Distinct().ToArray();
        ulong width = 0;
        foreach (var interval in intervals) width += interval.UpperExclusive - interval.LowerInclusive;
        // The checkpoint has one slot per four roots. Overlapping intervals
        // only overestimate the width against the conservative 1/16 limit.
        return width is > 0 and <= NeowStaticDrawGateCompiler.MantissaSpace / 16 ? new(intervals) : null;
    }

    internal string MayMatchExpression() => string.Join(" || ", Intervals.Select(interval =>
    {
        var (start, count) = XoshiroDrawHighWord.MayMatchRange(interval.LowerInclusive, interval.UpperExclusive);
        return FormattableString.Invariant($"(approx - {start}u < {count}u)");
    }));
}
