using System.Numerics;
using Relic = RolltheSpire2.Search.FamilyExecution.Beta110FastRelicCatalog;

namespace RolltheSpire2.Search.FamilyExecution;

// A finalized Fisher-Yates position never returns to the first two slots.
// A single target proves membership only. A pair also fixes both identities,
// but neither fact determines the player's chosen acquisition order.
internal readonly record struct NeowBonesTargets(ulong Required, int First, int Second)
{
    internal bool IsPair => Second >= 0;
    internal static NeowBonesTargets? Find(NeowReplayPlan plan)
    {
        if (!plan.Bones || !plan.Authority.BonesAuthorityExact) return null;
        ulong required = plan.BonesAll;
        if (plan.First != Relic.InvalidId && plan.Second != Relic.InvalidId)
            required |= Relic.Bit(plan.First) | Relic.Bit(plan.Second);
        if (required == 0 && BitOperations.IsPow2(plan.BonesAny)) required = plan.BonesAny;
        int count = BitOperations.PopCount(required);
        var pool = plan.Authority.BonesEligibleRelicIds;
        if (count is not (1 or 2) || pool.Length < 2) return null;
        int first = -1, second = -1;
        ulong seen = 0;
        for (int i = 0; i < pool.Length; i++)
        {
            ulong bit = Relic.Bit(pool[i]);
            if ((bit & required) == 0) continue;
            if ((bit & seen) != 0) return null;
            seen |= bit;
            if (first < 0) first = i;
            else second = i;
        }
        return seen == required ? new(required, first, second) : null;
    }

    internal double Survival(int length) => IsPair ? 2d / (length * (length - 1)) : 2d / length;

    internal bool Survives(ulong playerRoot, bool childShuffle, int length)
    {
        var rng = new Beta110FastRng(childShuffle
            ? Beta110FastRng.FirstOutput(unchecked(playerRoot + NeowFamilyReplay.NonCombatHash))
            : unchecked(playerRoot + NeowFamilyReplay.RewardsHash));
        int a = First, b = Second;
        if (b < 0)
        {
            for (int count = length; count > 2; count--)
            {
                int selected = rng.NextInt(count);
                if (a == selected) return false;
                if (a == count - 1) a = selected;
            }
            return true;
        }
        for (int count = length; count > 2; count--)
        {
            int selected = rng.NextInt(count), tail = count - 1;
            if (a == selected || b == selected) return false;
            if (a == tail) a = selected;
            if (b == tail) b = selected;
        }
        return true;
    }
}
