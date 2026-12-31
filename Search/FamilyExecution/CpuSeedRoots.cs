using System.Runtime.CompilerServices;

namespace RolltheSpire2.Search.FamilyExecution;

// A contiguous partition advances only its four-byte suffix until a base-34 block
// boundary. Share the exact pre-suffix xxHash64 operation with the GPU tables.
internal struct CpuSeedRoots
{
    private const int PairCount = Beta110SeedCodec.Radix * Beta110SeedCodec.Radix;
    private static readonly uint[] Pairs = BuildPairs();

    private ulong _block;
    private ulong _prefix;
    private int _highPair;
    private int _lowPair;

    internal CpuSeedRoots(ulong first)
    {
        _block = first / NeowPrefixHashCache.BlockSize;
        _prefix = NeowPrefixHashCache.ComputePrefixHash(NeowPrefixHashCache.EncodeFirst8(_block));
        int suffix = (int)(first % NeowPrefixHashCache.BlockSize);
        _highPair = suffix / PairCount;
        _lowPair = suffix % PairCount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal readonly ulong Hash() =>
        NeowPrefixHashCache.ComputeRootHashFromPrefix(_prefix, Pairs[_highPair] | (Pairs[_lowPair] << 16));

    // Four consecutive inputs normally have one prefix and high pair.
    // Preserve carries (including the very last legal four-word batch).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReadFour(Span<ulong> roots, bool more)
    {
        int low = _lowPair;
        if (low < PairCount - 4)
        {
            uint high = Pairs[_highPair];
            ulong prefix = _prefix;
            roots[0] = NeowPrefixHashCache.ComputeRootHashFromPrefix(prefix, high | (Pairs[low] << 16));
            roots[1] = NeowPrefixHashCache.ComputeRootHashFromPrefix(prefix, high | (Pairs[low + 1] << 16));
            roots[2] = NeowPrefixHashCache.ComputeRootHashFromPrefix(prefix, high | (Pairs[low + 2] << 16));
            roots[3] = NeowPrefixHashCache.ComputeRootHashFromPrefix(prefix, high | (Pairs[low + 3] << 16));
            _lowPair = low + 4;
            return;
        }
        for (int lane = 0; lane < 4; lane++)
        {
            roots[lane] = Hash();
            if (more || lane != 3) Advance();
        }
    }

    // Sparse ABI1 ordinals keep the same ordering. Only this partition
    // retains its current prefix. Gaps may span any number of blocks.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ulong HashAt(ulong ordinal)
    {
        ulong block = ordinal / NeowPrefixHashCache.BlockSize;
        if (block != _block)
        {
            _prefix = NeowPrefixHashCache.ComputePrefixHash(NeowPrefixHashCache.EncodeFirst8(block));
            _block = block;
        }
        int suffix = (int)(ordinal % NeowPrefixHashCache.BlockSize);
        _highPair = suffix / PairCount;
        _lowPair = suffix % PairCount;
        return Hash();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Advance()
    {
        if (++_lowPair < PairCount) return;
        _lowPair = 0;
        if (++_highPair < PairCount) return;
        _highPair = 0;
        _prefix = NeowPrefixHashCache.ComputePrefixHash(NeowPrefixHashCache.EncodeFirst8(++_block));
    }

    private static uint[] BuildPairs()
    {
        var result = new uint[PairCount];
        for (int i = 0; i < result.Length; i++)
            result[i] = (uint)Beta110SeedCodec.Alphabet[i / Beta110SeedCodec.Radix] |
                ((uint)Beta110SeedCodec.Alphabet[i % Beta110SeedCodec.Radix] << 8);
        return result;
    }
}
