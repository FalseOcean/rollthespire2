using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record WorldEffectiveEventPrefix(
    uint Eligible, uint FirstTargets, uint FirstLimit, uint SecondTargets, uint SecondLimit, double PassBound)
{
    internal uint[] Pack() => [Eligible, FirstTargets, FirstLimit, SecondTargets, SecondLimit];

    internal bool Matches(int count, ref Beta110FastRng parent)
    {
        var child = parent.ForkShuffle();
        uint eligible = Eligible, first = FirstTargets, second = SecondTargets;
        if (eligible == 0) return false;
        int rank = BitOperations.PopCount(eligible);
        bool needsEligibleCursor = false;
        for (int tail = count - 1; tail > 0; tail--)
        {
            int selected = child.NextInt(tail + 1);
            uint bit = 1u << selected;
            if (((first | second) & bit) != 0)
            {
                uint limit = (first & bit) != 0 ? FirstLimit : SecondLimit;
                if (rank > limit + 1) return false;
                if (rank > limit) needsEligibleCursor = true;
            }
            rank -= (int)((eligible >> selected) & 1u);
            eligible = MoveTail(eligible, tail, selected, bit);
            first = MoveTail(first, tail, selected, bit);
            second = MoveTail(second, tail, selected, bit);
        }
        return ((first | second) & 1u) == 0 && (!needsEligibleCursor || (eligible & 1u) != 0);
    }

    // Fisher-Yates fixes the selected identity at the tail and moves the old
    // tail into the selected live slot. Frozen bits are never selected again.
    private static uint MoveTail(uint mask, int tail, int selected, uint selectedBit) =>
        (mask & ~selectedBit) | (((mask >> tail) & 1u) << selected);

    internal static WorldEffectiveEventPrefix? Compile(WorldFastActPlan act)
    {
        if (act.EventPredicates.Length == 0 || act.EventCandidates.Length is < 2 or > 32) return null;
        var limits = new SortedDictionary<uint, uint>();
        var required = new Dictionary<ushort, uint>();
        foreach (var p in act.EventPredicates)
        {
            if (p.RangeMode != 0 || p.RangeValue == 0 || p.SourceFilter != byte.MaxValue ||
                p.Keys.AlwaysReject || p.Keys.Ban.Length != 0 || p.Keys.Any.Length + p.Keys.All.Length != 1)
                return null;
            ushort id = p.Keys.Any.Length == 1 ? p.Keys.Any[0] : p.Keys.All[0];
            uint limit = Math.Min(p.RangeValue, (uint)act.EventCandidates.Length);
            required[id] = Math.Min(required.GetValueOrDefault(id, limit), limit);
        }
        foreach (uint limit in required.Values) limits.TryAdd(limit, 0u);
        if (limits.Count > 2) return null;
        uint eligible = 0;
        var seen = new HashSet<ushort>();
        for (int i = 0; i < act.EventCandidates.Length; i++)
        {
            var candidate = act.EventCandidates[i];
            if (!candidate.StaticEligible) continue;
            uint bit = 1u << i;
            eligible |= bit;
            if (!required.TryGetValue(candidate.EventId, out uint limit)) continue;
            if (!seen.Add(candidate.EventId)) return null;
            limits[limit] |= bit;
        }

        var first = limits.First();
        var last = limits.Last();
        // Conditional on the number of effective entries, their identities are
        // uniformly ordered. Skipping raw zero can shorten an observed prefix.
        int count = BitOperations.PopCount(eligible), assigned = 0;
        double passBound = seen.Count == required.Count ? 1 : 0;
        if (passBound > 0)
            foreach (uint limit in required.Values.Order())
            {
                passBound *= Math.Max(0, Math.Min((int)limit, count) - assigned) / (double)(count - assigned);
                assigned++;
            }
        return new(passBound > 0 ? eligible : 0u, first.Value, first.Key,
            limits.Count == 2 ? last.Value : 0u, last.Key, passBound);
    }
}
