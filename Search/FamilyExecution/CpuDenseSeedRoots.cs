using System.Runtime.CompilerServices;

namespace RolltheSpire2.Search.FamilyExecution;

// A contiguous range advances only its four-byte suffix until a base-34 block
// boundary. Share the exact pre-suffix xxHash64 operation with the GPU tables.
internal struct CpuDenseSeedRoots
{
    private const int PairCount = Beta110SeedCodec.Radix * Beta110SeedCodec.Radix;
    private static readonly uint[] Pairs = BuildPairs();

    private ulong _block;
    private ulong _prefix;
    private int _highPair;
    private int _lowPair;

    internal CpuDenseSeedRoots(ulong first)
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
