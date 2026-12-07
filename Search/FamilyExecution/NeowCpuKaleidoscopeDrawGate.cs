using System.Runtime.CompilerServices;

namespace RolltheSpire2.Search.FamilyExecution;

// Rewards determines a candidate slot before the independent character-pool shuffle.
// The original route verifies the supplying pool, all later pickups and their curse.
internal sealed class NeowCpuKaleidoscopeDrawGate
{
    private readonly record struct Bounds(uint Rarity, uint RaritySpan, uint Rank, uint RankSpan)
    {
        internal static Bounds Read(uint[] data, int offset)
        {
            // CPU NextInt multiplies a binary64 mantissa. Its rounded product
            // can select the next rank one mantissa below the integer boundary.
            uint lo = data[offset + 2], hi = data[offset + 3];
            if (lo != 0) lo--;
            return new(data[offset], data[offset + 1] - data[offset], lo, hi - lo);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Allows(uint rarity, uint rank) => rarity - Rarity <= RaritySpan && rank - Rank <= RankSpan;

        internal double Fraction => Math.ScaleB(((double)RaritySpan + 1) * ((double)RankSpan + 1), -64);
    }

    private readonly Bounds _a, _b;
    private readonly bool _two, _ordered;
    private readonly int _skip, _count;

    // Scheduling only. A group has three slots. Count the expanded integer
    // rectangles the CPU actually tests; overlapping slots may make this
    // estimate conservative. The downstream route still decides which pool supplied a card.
    internal (double Draws, double ReplayReach) EstimateWork()
    {
        if (!_two) return (_skip + 3 * _count, Math.Min(1, _count * _a.Fraction));
        double groupA = Math.Min(1, 3 * _a.Fraction);
        double groupB = Math.Min(1, 3 * _b.Fraction);
        double second = _ordered ? groupA : Math.Min(1, groupA + groupB);
        double reach = Math.Min(second, (_ordered ? 1 : 2) * groupA * groupB);
        return (9 * (1 + second), reach);
    }

    private NeowCpuKaleidoscopeDrawGate(uint[] packed, Beta110FastStructuredCondition row)
    {
        _a = Bounds.Read(packed, 0);
        _b = Bounds.Read(packed, 4);
        _two = row.TargetCount == 2;
        _ordered = row.OrderedKaleidoscope;
        _skip = _ordered && row.KaleidoscopeFirstTarget == Beta110FastDenseId.Invalid ? 9 : 0;
        _count = !_two && !_ordered ? 6 : 3;
    }

    internal static NeowCpuKaleidoscopeDrawGate? TryCompile(NeowReplayPlan plan)
    {
        var a = plan.Authority;
        if (!a.AllCharacterCardPoolsUnlocked || !a.EffectCatalog.OtherCharacterCardAuthorityExact ||
            plan.StructuredConditions is not [{ Kind: Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets,
                TargetCount: 1 or 2 } row]) return null;
        return NeowKaleidoscopeDrawGate.TryPack(a.EffectCatalog.OtherCharacterPools, a.Ascension,
            row.Target0, row.TargetCount == 1 ? row.Target0 : row.Target1, out var bounds) ? new(bounds, row) : null;
    }

    internal bool Allows(ulong root)
    {
        var rng = new Beta110FastRng(unchecked(root + NeowSingleplayerReplay.RewardsHash));
        for (int i = 0; i < _skip; i++) rng.NextHigh32();
        if (!_two)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_a.Allows(rng.NextHigh32(), rng.NextHigh32())) return true;
                rng.NextHigh32();
            }
            return false;
        }
        int first = Group(ref rng);
        if ((_ordered ? first & 1 : first) == 0) return false;
        int second = Group(ref rng);
        return _ordered ? (second & 2) != 0 :
            ((first >> 1 | first << 1) & second) != 0;
    }

    private int Group(ref Beta110FastRng rng)
    {
        int found = 0;
        for (int i = 0; i < 3; i++)
        {
            uint rarity = rng.NextHigh32(), rank = rng.NextHigh32();
            if (_a.Allows(rarity, rank)) found |= 1;
            if (_b.Allows(rarity, rank)) found |= 2;
            rng.NextHigh32();
        }
        return found;
    }
}
