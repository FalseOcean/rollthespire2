using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record WorldEffectiveEventPrefix(
    uint Eligible, uint FirstTargets, uint FirstPositions, uint SecondTargets, uint SecondPositions, double PassBound)
{
    internal const string Revision = ".EffectiveEventPositions.v2";
    internal uint[] Pack() => [Eligible, FirstTargets, FirstPositions, SecondTargets, SecondPositions];

    internal bool Matches(int count, ref Beta110FastRng parent)
    {
        var child = parent.ForkShuffle();
        uint eligible = Eligible, first = FirstTargets, second = SecondTargets;
        if (eligible == 0) return false;
        int rank = BitOperations.PopCount(eligible);
        // The final raw slot zero is skipped. Bit 0 permits an eligible
        // cursor (rank decreases by one), bit 1 an ineligible cursor.
        uint cursors = 3;
        for (int tail = count - 1; tail > 0; tail--)
        {
            int selected = child.NextInt(tail + 1);
            uint bit = 1u << selected;
            if (((first | second) & bit) != 0)
            {
                uint positions = (first & bit) != 0 ? FirstPositions : SecondPositions;
                cursors &= positions >> (rank - 1);
                if (cursors == 0) return false;
            }
            rank -= (int)((eligible >> selected) & 1u);
            eligible = MoveTail(eligible, tail, selected, bit);
            first = MoveTail(first, tail, selected, bit);
            second = MoveTail(second, tail, selected, bit);
        }
        return ((first & ~FirstPositions | second & ~SecondPositions) & 1u) == 0 &&
            (cursors & (2u - (eligible & 1u))) != 0;
    }

    // Fisher-Yates fixes the selected identity at the tail and moves the old
    // tail into the selected live slot. Frozen bits are never selected again.
    private static uint MoveTail(uint mask, int tail, int selected, uint selectedBit) =>
        (mask & ~selectedBit) | (((mask >> tail) & 1u) << selected);

    internal static WorldEffectiveEventPrefix? Compile(WorldFastActPlan act)
    {
        if (act.EventPredicates.Length == 0 || act.EventCandidates.Length is < 2 or > 32) return null;
        // Bits 1..31 are effective positions, bit 0 means the identity
        // itself may land on the skipped cursor. Intersect obligations on
        // each identity before grouping equal masks for the shuffle.
        uint eligible = 0;
        var positions = new Dictionary<int, uint>();
        for (int i = 0; i < act.EventCandidates.Length; i++)
            if (act.EventCandidates[i].StaticEligible) eligible |= 1u << i;
        foreach (var p in act.EventPredicates)
        {
            // A multi-choice OR or a purely negative exact-position test
            // needs an additional witness (a matching choice or slot).
            if (p.RangeValue == 0 || p.Keys.AlwaysReject || p.Keys.Any.Length > 1 ||
                p.RangeMode != 0 && p.Keys.Any.Length + p.Keys.All.Length == 0) return null;
            int n = (int)Math.Min(31u, p.RangeValue);
            uint range = p.RangeMode == 0 ? (uint.MaxValue >> (31 - n)) & ~1u :
                p.RangeValue > 31 ? 0 : 1u << n;
            foreach (var (id, excluded) in p.Keys.Any.Concat(p.Keys.All).Select(id => (id, false))
                         .Concat(p.Keys.Ban.Select(id => (id, true))))
            {
                int index = -1;
                for (int i = 0; i < act.EventCandidates.Length; i++)
                {
                    var item = act.EventCandidates[i];
                    if (!item.StaticEligible || item.EventId != id ||
                        p.SourceFilter != byte.MaxValue && p.SourceFilter != item.Source) continue;
                    if (index >= 0) return null;
                    index = i;
                }
                if (index < 0)
                {
                    if (excluded) continue;
                    return Impossible;
                }
                var allowed = positions.GetValueOrDefault(index, uint.MaxValue) & (excluded ? ~range : range);
                if (allowed == 0) return Impossible;
                positions[index] = allowed;
            }
        }
        var groups = positions.GroupBy(kv => kv.Value, kv => 1u << kv.Key)
            .Select(g => (Positions: g.Key, Targets: g.Aggregate(0u, (a,b) => a | b))).ToArray();
        if (groups.Length is 0 or > 2) return null;

        // Positive targets occupy distinct slots. Ignore exclusions and
        // skipped identities in this planning upper bound, never in Matches.
        double passBound = 1;
        int count = BitOperations.PopCount(eligible), assigned = 0;
        foreach (uint mask in positions.Values.Where(m => (m & 1) == 0).OrderBy(m => BitOperations.Log2(m)))
        {
            int available = Math.Min(count, BitOperations.Log2(mask)) - assigned;
            if (available <= 0) return Impossible;
            passBound *= (double)Math.Min(available, BitOperations.PopCount(mask)) / (count - assigned++);
        }
        var first = groups[0];
        var second = groups.Length > 1 ? groups[1] : default;
        return new(eligible, first.Targets, first.Positions, second.Targets, second.Positions, passBound);
    }

    private static readonly WorldEffectiveEventPrefix Impossible = new(0, 0, 0, 0, 0, 0);
}
