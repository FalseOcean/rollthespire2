using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

/// <summary>
/// Authoritative player-facing sequence semantics for Normal Merchant sequence UI.
/// Ordered means positional slot matching: every non-empty authored slot is bound
/// to that exact Merchant ordinal. Empty slots are positional wildcards.
/// Unordered means target multiplicity within the first N Merchants; authored slot
/// positions have no meaning in that mode.
/// </summary>
internal static class ShopSequenceSemantics
{
    public static bool Matches(
        IReadOnlyList<ModelKey> actual,
        int count,
        CombatRewardSequenceOrderMode orderMode,
        IReadOnlyList<ModelKey?> slots)
    {
        return MatchPrefix(actual, count, orderMode, slots, complete: true) == true;
    }

    // A shop-exclusive bag may run out before the selected horizon. Remaining
    // shops then sell ordinary stock in this slot. An unobserved suffix, on
    // the other hand, can still contain some or all of the missing targets.
    internal static bool? MatchPrefix(IReadOnlyList<ModelKey> actual, int count,
        CombatRewardSequenceOrderMode orderMode, IReadOnlyList<ModelKey?> slots, bool complete)
    {
        if (count < 0 || slots.Count < count) return false;
        int observed = Math.Min(actual.Count, count);
        if (orderMode == CombatRewardSequenceOrderMode.Ordered)
        {
            bool missing = false;
            for (int i = 0; i < count; i++)
            {
                if (slots[i] is not { } target) continue;
                if (i >= observed) missing = true;
                else if (actual[i] != target) return false;
            }
            return missing && !complete ? null : !missing;
        }
        if (orderMode != CombatRewardSequenceOrderMode.Unordered) return false;
        var needed = new Dictionary<ModelKey, int>();
        foreach (var slot in slots.Take(count))
            if (slot is { } key) needed[key] = needed.GetValueOrDefault(key) + 1;
        for (int i = 0; i < observed; i++)
            if (needed.TryGetValue(actual[i], out int remaining) && remaining > 0) needed[actual[i]] = remaining - 1;
        int missingCount = needed.Values.Sum();
        if (missingCount == 0) return true;
        return complete || missingCount > count - observed ? false : null;
    }

    public static bool MatchesDense(
        ReadOnlySpan<ushort> actual,
        int count,
        bool ordered,
        ReadOnlySpan<ushort> targets,
        ushort neutral)
    {
        if (count < 0 || actual.Length < count || targets.Length < count) return false;

        if (ordered)
        {
            for (int index = 0; index < count; index++)
            {
                ushort target = targets[index];
                if (target != neutral && actual[index] != target) return false;
            }
            return true;
        }

        for (int index = 0; index < count; index++)
        {
            ushort target = targets[index];
            if (target == neutral) continue;
            int requested = 0;
            int available = 0;
            for (int probe = 0; probe < count; probe++)
            {
                if (targets[probe] == target) requested++;
                if (actual[probe] == target) available++;
            }
            if (available < requested) return false;
        }
        return true;
    }
}
