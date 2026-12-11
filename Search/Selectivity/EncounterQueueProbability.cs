using System.Numerics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Selectivity;

internal static class EncounterQueueProbability
{
    internal static double? ForVariant(SearchSelectivityInput input, Beta109ActGenerationSnapshot act,
        IReadOnlyList<EncounterQueueSearchCondition> conditions)
    {
        if (conditions.Any(row => row.VariantKey is { } key && key != act.ActKey)) return 0;
        var world = input.Authority.WorldAuthority!;
        var generation = world.Beta109Generation!;
        if (!act.HasExactEncounterInputs || !generation.WorldGenerationHooksExact) return null;
        int weak = act.WeakEncounters.Count == 0 ? 0 : act.WeakEncounterSlots;
        int strong = act.RegularEncounters.Count == 0 ? 0 : Math.Max(0, act.TotalNormalRooms - act.WeakEncounterSlots);
        int elite = act.EliteEncounters.Count == 0 ? 0 : act.EliteEncounterSlots;
        bool discovery = !generation.CustomRunSkipsDiscovery && act.ActKey.Entry == "OVERGROWTH" &&
            (!generation.TestModeFactExact || generation.TestModeIsOff);
        if (discovery && world.EncounterNumberOfRuns is null) return null;
        bool firstRun = discovery && world.EncounterNumberOfRuns == 0;
        if (firstRun && (!generation.TestModeFactExact || !generation.ModeFactsExact ||
                generation.GameMode != WorldGameMode.Singleplayer || generation.Profile != Compatibility.RuntimeProfileId.Beta111)) return null;
        var normalRows = new Dictionary<int, HashSet<ModelKey>>();
        var eliteRows = new Dictionary<int, HashSet<ModelKey>>();
        foreach (var row in conditions)
        {
            int size = row.Kind switch { EncounterQueueKind.Weak => weak, EncounterQueueKind.Strong => strong, _ => elite };
            if (row.RangeValue > size) return 0;
            var rows = row.Kind == EncounterQueueKind.Elite ? eliteRows : normalRows;
            int offset = row.Kind == EncounterQueueKind.Strong ? weak : 0;
            int start = row.RangeMode == SearchSequenceRangeMode.FirstN ? 1 : row.RangeValue;
            for (int n = start; n <= row.RangeValue; n++)
            {
                if (rows.TryGetValue(offset + n, out var set)) set.IntersectWith(row.AllowedKeys);
                else rows[offset + n] = row.AllowedKeys.ToHashSet();
            }
        }
        if (firstRun)
        {
            static double? Prefix(Dictionary<int, HashSet<ModelKey>> rows, ModelKey[] fixedOrder)
            {
                if (rows.Any(pair => pair.Key <= fixedOrder.Length && !pair.Value.Contains(fixedOrder[pair.Key - 1]))) return 0;
                return rows.Keys.All(position => position <= fixedOrder.Length) ? 1 : null;
            }
            return Combine(Prefix(normalRows, Beta109EncounterSequenceProjection.FirstRunPrefix(false)),
                Prefix(eliteRows, Beta109EncounterSequenceProjection.FirstRunPrefix(true)));
        }
        return Combine(Queue(normalRows, act.WeakEncounters, weak, act.RegularEncounters),
            Queue(eliteRows, act.EliteEncounters, elite, []));
    }

    private static double? Combine(double? a, double? b) => a == 0 || b == 0 ? 0 : a * b;

    private static double? Queue(Dictionary<int, HashSet<ModelKey>> rows, IReadOnlyList<Beta109EncounterEntrySnapshot> first,
        int firstSlots, IReadOnlyList<Beta109EncounterEntrySnapshot> second)
    {
        if (rows.Count == 0) return 1;
        int end = rows.Keys.Max();
        if (first.Count > 63 || end > firstSlots && second.Count > 63) return null;
        var entries = first.Concat(second).ToArray();
        var memo = new Dictionary<(int, ulong, int), double>();
        bool exhausted = false;
        double Visit(int position, ulong remaining, int previous)
        {
            if (position > end) return 1;
            if (exhausted) return 0;
            bool later = position > firstSlots;
            int offset = later ? first.Count : 0;
            int count = later ? second.Count : first.Count;
            if (remaining == 0 || position == firstSlots + 1) remaining = (1UL << count) - 1;
            var state = (position, remaining, previous);
            if (memo.TryGetValue(state, out double p)) return p;
            if (memo.Count >= 65536) { exhausted = true; return 0; }
            ulong eligible = remaining;
            if (previous >= 0)
                for (ulong bits = remaining; bits != 0; bits &= bits - 1)
                {
                    int i = BitOperations.TrailingZeroCount(bits);
                    if (!Beta109EncounterReplayRules.DoesNotRepeat(entries[offset + i], entries[previous])) eligible &= ~(1UL << i);
                }
            if (eligible == 0) eligible = remaining; // Native fallback draws any remaining entry.
            rows.TryGetValue(position, out var allowed);
            double mass = 0;
            for (ulong bits = eligible; bits != 0; bits &= bits - 1)
            {
                int i = BitOperations.TrailingZeroCount(bits);
                if (allowed == null || allowed.Contains(entries[offset + i].EncounterKey))
                    mass += Visit(position + 1, remaining & ~(1UL << i), offset + i);
            }
            return memo[state] = mass / BitOperations.PopCount(eligible);
        }
        double result = Visit(1, 0, -1);
        return exhausted ? null : result;
    }
}
