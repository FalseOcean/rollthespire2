using System.Numerics;
using System.Runtime.Intrinsics.X86;

namespace RolltheSpire2.Search.FamilyExecution;

// A boss, ancient or later act needs the real encounter retries, even when
// the query never reads encounter identities. Bit i denotes source index i;
// selecting the nth set bit preserves the source bag's stable removal order.
internal sealed class WorldCpuEncounterReplay
{
    private readonly Queue _weak, _regular, _elite;
    private readonly ulong[] _regularAfterWeak;

    private WorldCpuEncounterReplay(WorldFastActPlan act)
    {
        var conflicts = act.EncounterConflictSourceOrdinals;
        _weak = new(act.WeakEncounters, act.WeakEncounterSlots, conflicts);
        _regular = new(act.RegularEncounters, act.RegularEncounterSlots, conflicts);
        _elite = new(act.EliteEncounters, act.EliteEncounterSlots, conflicts);
        _regularAfterWeak = AllowedAfter(act.WeakEncounters, act.RegularEncounters, conflicts);
    }

    internal static WorldCpuEncounterReplay? TryCreate(WorldFastActPlan act) =>
        Bmi2.X64.IsSupported && !act.HasEncounterPredicate && act.WeakEncounters.Length <= 64 &&
        act.RegularEncounters.Length <= 64 && act.EliteEncounters.Length <= 64 ? new(act) : null;

    private static ulong[] AllowedAfter(WorldFastEncounterEntry[] previous, WorldFastEncounterEntry[] source, int[] conflicts)
    {
        var allowed = new ulong[previous.Length];
        for (int i = 0; i < previous.Length; i++)
            for (int j = 0; j < source.Length; j++)
                if (Beta110WorldFastStage.DoesNotRepeat(source[j], previous[i], conflicts))
                    allowed[i] |= 1UL << j;
        return allowed;
    }

    internal void Consume(ref Beta110FastRng rng, ref int draws)
    {
        int weak = _weak.Consume(ulong.MaxValue, ref rng, ref draws);
        _regular.Consume(weak < 0 ? ulong.MaxValue : _regularAfterWeak[weak], ref rng, ref draws);
        _elite.Consume(ulong.MaxValue, ref rng, ref draws);
    }

    private sealed class Queue(WorldFastEncounterEntry[] source, int slots, int[] conflicts)
    {
        private readonly ulong _full = source.Length == 64 ? ulong.MaxValue : (1UL << source.Length) - 1;
        private readonly ulong[] _allowedAfter = AllowedAfter(source, source, conflicts);

        internal int Consume(ulong allowed, ref Beta110FastRng rng, ref int draws)
        {
            if (slots <= 0) return -1;
            if (_full == 0)
            {
                for (int i = 0; i < slots; i++) rng.NextDouble();
                draws += slots;
                return -1;
            }
            int previous = -1;
            ulong bag = _full;
            for (int slot = 0; slot < slots; slot++)
            {
                if (bag == 0) bag = _full;
                int count = BitOperations.PopCount(bag);
                ulong eligible = bag & allowed;
                ulong selected;
                do
                {
                    int rank = (int)(rng.NextDouble() * count);
                    selected = Bmi2.X64.ParallelBitDeposit(1UL << rank, bag);
                    draws++;
                } while (eligible != 0 && (eligible & selected) == 0);
                bag ^= selected;
                previous = BitOperations.TrailingZeroCount(selected);
                allowed = _allowedAfter[previous];
            }
            return previous;
        }
    }
}
