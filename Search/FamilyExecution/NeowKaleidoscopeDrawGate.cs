namespace RolltheSpire2.Search.FamilyExecution;

// Kaleidoscope rolls three independent (rarity, rank, upgrade) triples
// per group. A card with one supplying rank must land inside both draw intervals
// at the same item. The full operator still checks the shuffled supplying pool.
internal static class NeowKaleidoscopeDrawGate
{
    internal const int OffsetIndex = 10;

    internal static bool TryPack(Beta110FastCardPool[] pools, int ascension, ushort first, ushort second, out uint[] bounds)
        => TryPack(pools, ascension, [first, second], out bounds);

    internal static bool TryPack(Beta110FastCardPool[] pools, int ascension, ReadOnlySpan<ushort> targets, out uint[] bounds)
    {
        bounds = [];
        if (targets.Length is < 1 or > 2 || targets.Contains(Beta110FastDenseId.Invalid) ||
            pools.Any(p => p.Common.Length == 0 || p.Uncommon.Length == 0 || p.Rare.Length == 0)) return false;

        // OpeningRewardDraws.RollCard uses a float cast followed by strict comparisons.
        float rare = ascension >= 7 ? 0.0149f : 0.03f;
        ulong rareEnd = Beta110GpuCombatRewardHotLoopCompiler.FindNextFloatCutoff(rare, inclusive: false);
        ulong uncommonEnd = Beta110GpuCombatRewardHotLoopCompiler.FindNextFloatCutoff(rare + 0.37f, inclusive: false);
        var packed = new uint[4 * targets.Length];
        for (int i = 0; i < targets.Length; i++)
            if (!PackTarget(targets[i], 4 * i)) return false;
        bounds = packed;
        return true;

        bool PackTarget(ushort target, int offset)
        {
            bool found = false;
            foreach (var pool in pools)
            {
                if (!CheckLane(pool.Common, uncommonEnd, NeowStaticDrawGateCompiler.MantissaSpace) ||
                    !CheckLane(pool.Uncommon, rareEnd, uncommonEnd) ||
                    !CheckLane(pool.Rare, 0, rareEnd)) return false;
            }
            return found;

            bool CheckLane(ushort[] lane, ulong rarityMin, ulong rarityEnd)
            {
                int index = Array.IndexOf(lane, target);
                if (index < 0) return true;
                if (found || Array.LastIndexOf(lane, target) != index) return false;
                found = true;
                // Keep the high 32 bits of both endpoints, including the entire
                // partially covered bucket at each edge. This gate only rejects.
                packed[offset] = (uint)(rarityMin >> 21);
                packed[offset + 1] = (uint)((rarityEnd - 1) >> 21);
                packed[offset + 2] = (uint)(NeowStaticDrawGateCompiler.Binary64Boundary(index, lane.Length) >> 21);
                packed[offset + 3] = (uint)((NeowStaticDrawGateCompiler.Binary64Boundary(index + 1, lane.Length) - 1) >> 21);
                return true;
            }
        }
    }
}
