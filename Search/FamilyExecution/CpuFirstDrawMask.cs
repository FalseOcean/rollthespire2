using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Interval = RolltheSpire2.Search.FamilyExecution.NeowStaticDrawGateCompiler.Interval;

namespace RolltheSpire2.Search.FamilyExecution;

// Method reference: shion0528 (Egoistic今宵), v1.3.5-resource.17,
// da82f7f9023c3d3598d50b8642e93f2801c37ccc. Four-lane SplitMix from the
// checked ExternalCpuOptimizationChecks prototype. Consume the same
// binary64 acceptance intervals as scalar and GPU first-draw predicates.
internal sealed class CpuFirstDrawMask
{
    internal const string Revision = ".FourWayFirstDraw.v2";
    private readonly ulong _offset;
    private readonly Interval[] _ranges;
    internal double Reach { get; }

    private CpuFirstDrawMask(FamilyFirstDraw draw)
    {
        _offset = draw.StreamOffset;
        _ranges = draw.AcceptedRanks.Intervals.ToArray();
        Reach = _ranges.Sum(r => (double)(r.UpperExclusive - r.LowerInclusive)) /
            NeowStaticDrawGateCompiler.MantissaSpace;
    }

    internal static CpuFirstDrawMask? TryCompile(FamilyFirstDraw? draw)
    {
        if (!Avx2.IsSupported || draw is null) return null;
        string? option = Environment.GetEnvironmentVariable("RT2_CPU_FOUR_WAY_PREFILTER");
        if (option is not null && !string.Equals(option, "on", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(option, "legacy", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(option, "off", StringComparison.OrdinalIgnoreCase)) return null;
            throw new InvalidOperationException($"Invalid RT2_CPU_FOUR_WAY_PREFILTER={option}, expected on|off|legacy");
        }
        var mask = new CpuFirstDrawMask(draw);
        return mask.Reach < 1 ? mask : null;
    }

    // Values and endpoints fit in signed 54 bits, including lower - 1.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int PassMask(ulong a, ulong b, ulong c, ulong d)
    {
        var m = Avx2.ShiftRightLogical(FirstDraws(Vector256.Create(a, b, c, d)), 11).AsInt64();
        var hits = Vector256<long>.Zero;
        foreach (var range in _ranges)
        {
            var low = Avx2.CompareGreaterThan(m, Vector256.Create((long)range.LowerInclusive - 1));
            var high = Avx2.CompareGreaterThan(Vector256.Create((long)range.UpperExclusive), m);
            hits = Avx2.Or(hits, Avx2.And(low, high));
        }
        return Avx.MoveMask(hits.AsDouble());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector256<ulong> FirstDraws(Vector256<ulong> roots)
    {
        var state = Avx2.Add(roots, Vector256.Create(unchecked(_offset + 2UL * 11400714819323198485UL)));
        state = Multiply(Avx2.Xor(state, Avx2.ShiftRightLogical(state, 30)), 13787848793156543929UL);
        state = Multiply(Avx2.Xor(state, Avx2.ShiftRightLogical(state, 27)), 10723151780598845931UL);
        state = Avx2.Xor(state, Avx2.ShiftRightLogical(state, 31));
        state = Avx2.Add(state, Avx2.ShiftLeftLogical(state, 2));
        state = Avx2.Or(Avx2.ShiftLeftLogical(state, 7), Avx2.ShiftRightLogical(state, 57));
        return Avx2.Add(state, Avx2.ShiftLeftLogical(state, 3));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ulong> Multiply(Vector256<ulong> value, ulong factor)
    {
        var lower = Avx2.Multiply(value.AsUInt32(), Vector256.Create((uint)factor));
        var cross = Avx2.Add(Avx2.Multiply(value.AsUInt32(), Vector256.Create((uint)(factor >> 32))),
            Avx2.Multiply(Avx2.ShiftRightLogical(value, 32).AsUInt32(), Vector256.Create((uint)factor)));
        return Avx2.Add(lower, Avx2.ShiftLeftLogical(cross, 32));
    }
}
