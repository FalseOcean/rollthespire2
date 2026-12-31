using System.Numerics;
using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>Allocation-free SplitMix64-initialized xoshiro256** for Fast kernels.</summary>
internal struct Beta110FastRng
{
    private const double DoubleUnit = 1.1102230246251565E-16;
    private const ulong SplitMixIncrement = 11400714819323198485UL;
    private const ulong SplitMixMultiplier1 = 13787848793156543929UL;
    private const ulong SplitMixMultiplier2 = 10723151780598845931UL;
    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    public Beta110FastRng(ulong seed)
    {
        ulong state = seed;
        _s0 = SplitMixNext(ref state);
        _s1 = SplitMixNext(ref state);
        _s2 = SplitMixNext(ref state);
        _s3 = SplitMixNext(ref state);
    }

    public Beta110FastRng(UpFrontRngCheckpoint checkpoint)
    {
        _s0 = checkpoint.S0;
        _s1 = checkpoint.S1;
        _s2 = checkpoint.S2;
        _s3 = checkpoint.S3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public UpFrontRngCheckpoint CaptureCheckpoint() => new(_s0, _s1, _s2, _s3);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int NextInt(int maxExclusive) => Rank(NextUnit53(), maxExclusive);

    // Same rounding rule as NextIntIntegerRne.glsl. At bound <= 2048 the
    // 53-bit mantissa product fits in one ulong. Rounding to binary64
    // moves it by at most 1024 product units (half an ULP below 2^64).
    // Only the upper edge of a rank can round into its neighbor.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Rank(ulong mantissa, int bound)
    {
        if ((uint)bound <= 2048)
        {
            const ulong unit = 1UL << 53;
            ulong product = mantissa * (uint)bound;
            if ((product & (unit - 1)) < unit - 1024) return (int)(product >> 53);
        }
        return (int)(mantissa * DoubleUnit * bound);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool NextBool() => NextInt(2) == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float NextFloat() => (float)NextDouble();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double NextDouble() => NextUnit53() * DoubleUnit;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ulong NextUnit53() => NextUInt64() >> 11;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint NextHigh32() => (uint)(NextUInt64() >> 32);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UnstableShuffle<T>(Span<T> values)
    {
        for (int count = values.Length; count > 1; count--)
        {
            int selected = NextInt(count);
            int tail = count - 1;
            (values[selected], values[tail]) = (values[tail], values[selected]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ConsumeUnstableShuffle(int count)
    {
        for (; count > 1; count--) _ = NextInt(count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UnstableShuffle<T>(Span<T> values, RngSemanticProfileId semanticProfile)
    {
        if (!RuntimeProfilePolicies.UsesChildStreamShuffle(semanticProfile))
        {
            UnstableShuffle(values);
            return;
        }
        var child = ForkShuffle();
        child.UnstableShuffle(values);
    }

    // Fisher-Yates finalizes the last slot on its first swap. Advance
    // the parent exactly as a full shuffle would, even on legacy streams.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int ShuffleLast(int count, bool childShuffle)
    {
        if (childShuffle) return Rank(FirstOutput(NextUInt64()) >> 11, count);
        int last = NextInt(count);
        ConsumeUnstableShuffle(count - 1);
        return last;
    }

    // Terminal unordered membership for at most 64 original positions.
    // No continuation depends on the order of the kept entries. A target
    // at the old tail moves to 'pick', and higher bits become unreachable.
    internal static bool RetainsAll(Beta110FastRng shuffle, int count, int kept, ulong required)
    {
        for (int tail = count - 1; tail >= kept; tail--)
        {
            int pick = shuffle.NextInt(tail + 1);
            if ((required & (1UL << pick)) != 0) return false;
            required |= ((required >> tail) & 1) << pick;
        }
        return true;
    }

    public Beta110FastRng ForkShuffle() => new(NextUInt64());
    public void ConsumeShuffleSeed() => _ = NextUInt64();

    public void ConsumeUnstableShuffle(int count, RngSemanticProfileId semanticProfile)
    {
        if (RuntimeProfilePolicies.UsesChildStreamShuffle(semanticProfile)) ConsumeShuffleSeed();
        else ConsumeUnstableShuffle(count);
    }

    // A standalone first draw (including the seed of a child shuffle)
    // needs only s1. Callers that continue the parent must use NextUInt64.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong FirstOutput(ulong seed)
    {
        seed = unchecked(seed + SplitMixIncrement);
        return Output(SplitMixNext(ref seed));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong SecondOutput(ulong secondInput, ulong b)
    {
        // At xoshiro's second output s1 has become b ^ a ^ c. A mapped
        // first draw already supplied b and its pre-mix input.
        ulong first = unchecked(secondInput - 2 * SplitMixIncrement);
        return Output(b ^ SplitMixNext(ref first) ^ SplitMixNext(ref secondInput));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Output(ulong b) => unchecked(BitOperations.RotateLeft(b * 5UL, 7) * 9UL);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong NextUInt64()
    {
        unchecked
        {
            ulong result = Output(_s1);
            ulong temporary = _s1 << 17;
            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= temporary;
            _s3 = BitOperations.RotateLeft(_s3, 45);
            return result;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong SplitMixNext(ref ulong state)
    {
        unchecked
        {
            ulong result = state += SplitMixIncrement;
            result = (result ^ (result >> 30)) * SplitMixMultiplier1;
            result = (result ^ (result >> 27)) * SplitMixMultiplier2;
            return result ^ (result >> 31);
        }
    }
}
