using System.Numerics;
using System.Runtime.Intrinsics.X86;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class CustomOpeningCardFilter
{
    private delegate bool CpuAction(ref Beta110FastRng rng);
    private readonly record struct Target(int Lane, int Shown, int Picked);
    private double _estimatedCpuNs = 45; // visible root and ordered output

    private bool Matches(ulong root)
    {
        foreach (var seat in _seats)
        {
            var rng = new Beta110FastRng(unchecked(root + seat.Stream));
            foreach (var action in seat.Actions)
                if (!action(ref rng)) return false;
        }
        return true;
    }

    private static bool Advance(ref Beta110FastRng rng, int draws)
    {
        for (int i = 0; i < draws; ++i) rng.NextHigh32();
        return true;
    }

    private static bool AwardsMatch(ref Beta110FastRng rng, Target[] targets, int draws, uint[] pool, int rareNeed)
    {
        Span<int> hits = stackalloc int[targets.Length];
        hits.Clear();
        for (int i = 0; i < draws; ++i)
        {
            uint card = pool[rng.NextInt(pool.Length)];
            rareNeed -= (int)(card >> 31);
            int target = (int)(card & 0x7fffffffu) - 1;
            if (target >= 0) hits[target]++;
        }
        for (int t = 0; t < targets.Length; ++t)
            if (hits[t] < targets[t].Picked) return false;
        return rareNeed <= 0;
    }

    private static bool GridMatches(ref Beta110FastRng rng, Target[] targets, OpeningCardAction action,
        int[][] laneTargets, int targetLanes, CardBaseOddsThresholds odds, float increment, int shownRare, int pickedRare,
        int spareRounds, bool extraRareNeeded)
    {
        Span<uint> rounds = stackalloc uint[targets.Length];
        rounds.Clear();
        int draws = action.Recipe.CardCount;
        // At most one removal per draw, regardless of the size of a combined pool.
        Span<int> removed = stackalloc int[3 * draws];
        Span<int> left = stackalloc int[3];
        Span<ulong> available = stackalloc ulong[3];
        bool sealedDeck = action.Groups == 1;
        float offset = sealedDeck ? CardRarityRules.InitialOffset : 0;
        uint rareRounds = 0;
        int rareCount = 0;
        for (int group = 0; group < action.Groups; ++group)
        {
            bool offersRequiredPick = false;
            for (int lane = 0; lane < left.Length; ++lane)
            {
                left[lane] = laneTargets[lane].Length;
                available[lane] = left[lane] >= 64 ? ulong.MaxValue : (1UL << left[lane]) - 1;
            }
            for (int draw = 0; draw < draws; ++draw)
            {
                float roll = rng.NextFloat(), rare = odds.Rare + offset;
                int lane = roll < rare ? 2 : roll < rare + odds.Uncommon ? 1 : 0;
                if (sealedDeck) offset = lane == 2 ? CardRarityRules.InitialOffset : Math.Min(.4f, offset + increment);
                while (left[lane] == 0) lane = (lane + 1) % 3;
                int taken = laneTargets[lane].Length - left[lane];
                int pos = rng.NextInt(left[lane]--);
                if ((targetLanes & (1 << lane)) != 0)
                {
                    if (Bmi2.X64.IsSupported && laneTargets[lane].Length <= 64)
                    {
                        ulong bit = Bmi2.X64.ParallelBitDeposit(1UL << pos, available[lane]);
                        available[lane] ^= bit;
                        pos = BitOperations.TrailingZeroCount(bit);
                    }
                    else pos = RemoveRank(removed.Slice(lane * draws, draws), taken, pos);
                    int target = laneTargets[lane][pos] - 1;
                    if (target >= 0)
                    {
                        rounds[target] |= 1u << group;
                        offersRequiredPick |= targets[target].Picked > 0;
                    }
                }
                offersRequiredPick |= lane == 2 && extraRareNeeded;
                if (lane == 2) { rareCount++; rareRounds |= 1u << group; }
            }
            if (!sealedDeck && !offersRequiredPick && --spareRounds < 0) return false;
        }

        return rareCount >= Math.Max(shownRare, pickedRare) &&
            PicksMatch(targets, rounds, sealedDeck, rareRounds, pickedRare);
    }

    private static bool PicksMatch(Target[] targets, ReadOnlySpan<uint> rounds, bool sealedDeck, uint rareRounds, int pickedRare)
    {
        // The compiler checked the available pick count, including the extra rare picks.
        // The single sealed grid has no per-round conflict. Draft needs a different round per pick.
        Span<uint> choices = stackalloc uint[10];
        int slots = 0;
        for (int t = 0; t < targets.Length; ++t)
        {
            var target = targets[t];
            if (BitOperations.PopCount(rounds[t]) < Math.Max(target.Shown, target.Picked)) return false;
            if (sealedDeck) continue;
            choices.Slice(slots, target.Picked).Fill(rounds[t]);
            slots += target.Picked;
            if (target.Lane == 2) pickedRare -= target.Picked;
        }
        if (sealedDeck) return true;
        int extra = Math.Max(0, pickedRare);
        choices.Slice(slots, extra).Fill(rareRounds);
        slots += extra;
        Span<int> owner = stackalloc int[10];
        owner.Fill(-1);
        for (int pick = 0; pick < slots; ++pick)
        {
            uint visited = 0;
            if (!TryAssignRound(pick, choices, owner, ref visited)) return false;
        }
        return true;
    }

    // For large combined pools or CPUs without PDEP, restore the original rank by
    // skipping just the removed cards (at most 30), keeping them in pool order.
    private static int RemoveRank(Span<int> excluded, int taken, int pos)
    {
        int index = 0;
        while (index < taken && excluded[index] <= pos) { pos++; index++; }
        excluded[index..taken].CopyTo(excluded[(index + 1)..]);
        excluded[index] = pos;
        return pos;
    }

    private static bool TryAssignRound(int pick, ReadOnlySpan<uint> choices, Span<int> owner, ref uint visited)
    {
        for (uint available = choices[pick] & ~visited; available != 0; available &= ~visited)
        {
            int round = BitOperations.TrailingZeroCount(available);
            visited |= 1u << round;
            if (owner[round] >= 0 && !TryAssignRound(owner[round], choices, owner, ref visited)) continue;
            owner[round] = pick;
            return true;
        }
        return false;
    }
}
