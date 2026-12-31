using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.Events;
using static RolltheSpire2.Search.FamilyExecution.EventResultNumericPredicate;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class EventResultFamilyPlan
{
    // Use the same compiled targets as the CPU. Independent observations
    // reject before either inventory, including when a group is absent.
    private uint[] PackGpu(out uint[] colorfulPool)
    {
        var ordinary = _ordinaryNumeric;
        ValidateFixedPoolGeometry(Conditions, Beta111EventResultCatalog.TrashHeapGrabCards.Count,
            Beta111EventResultCatalog.TrashHeapDiveRelics.Count, Beta111EventResultCatalog.FakeMerchantRelics.Count,
            ordinary.ColorfulPool.Length);
        int count = ordinary.CheapConditions.Length + _morphic.Length + _localOpportunities.Length;
        if (count + ordinary.TrashTargets.Length + ordinary.InventoryTargets.Length != Conditions.Length)
            throw new NotSupportedException("E.GpuPredicateUnavailable");
        colorfulPool = ordinary.ColorfulPool.Select(position => checked((uint)position)).ToArray();
        int masks = 9 + count * 2;
        var output = new List<uint>(new uint[masks + 3]);
        output[0] = (uint)count;
        output[1] = (uint)colorfulPool.Length;
        output[2] = (uint)PlayerSlot;
        WriteU64(output, 3, TrashHeapHash);
        WriteU64(output, 5, FakeMerchantHash);
        WriteU64(output, 7, ColorfulHash);

        // A single ten-way draw carries both Trash observations. All bits
        // set means there is no work on this stream. Zero is a contradiction.
        for (int rank = 0; rank < 10; rank++)
            if (ordinary.AcceptsTrash(rank, fromGrab: true)) output[masks] |= 1u << rank;
        output[masks + 1] = checked((uint)ordinary.RequiredFakePositions);
        foreach (var target in ordinary.InventoryTargets)
        {
            if (target.Index < 0) output[masks] = 0;
            else if (target.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor)
                output[masks + 2] |= 1u << target.Index;
        }

        int index = 9;
        foreach (var condition in ordinary.CheapConditions)
        {
            bool trial = condition.Kind == EventResultConditionKind.TrialCase;
            ulong hash = trial ? TrialHash : TinkerTimeHash;
            int value = trial ? (int)condition.TrialCase! : (int)condition.TinkerCardType! * 4 +
                (condition.TinkerRider is { } rider ? (int)rider % 3 + 1 : 0);
            output[index++] = trial ? 7u : 8u;
            output[index++] = (uint)output.Count;
            output.Add((uint)hash);
            output.Add((uint)(hash >> 32));
            output.Add(checked((uint)value));
        }
        foreach (var plan in _morphic)
        {
            var morphic = plan ?? throw new NotSupportedException("E.UncompiledTransform");
            output[index++] = morphic.DrawCount == 1 ? 6u : morphic.RequiresPair ? 5u : 4u;
            output[index++] = (uint)output.Count;
            output.Add(unchecked((uint)morphic.EventSeedOffset));
            output.Add(unchecked((uint)(morphic.EventSeedOffset >> 32)));
            output.Add(checked((uint)morphic.TargetPositions.Length));
            output.Add(morphic.Prefix);
            output.AddRange(morphic.TargetPositions);
        }
        foreach (var (condition, relic) in _localOpportunities)
        {
            output[index + 1] = (uint)output.Count;
            output[index] = PackOpportunity(output, condition, PlayerSlot, relic);
            index += 2;
        }
        return output.ToArray();
    }

    private static uint PackOpportunity(List<uint> words, EventResultSearchCondition row, int slot, RelicOffer? relic)
    {
        if (row.Kind != EventResultConditionKind.EventRelicRarityRoll)
        {
            var draw = relic
                ?? throw new InvalidOperationException("E.UnknownOpportunityTarget:" + row.TargetKey);
            words.Add((uint)draw.Offset);
            words.Add((uint)(draw.Offset >> 32));
            words.Add((uint)draw.Count);
            words.Add((uint)draw.Target);
            return draw.TakeTwo ? 10u : 9u;
        }

        var opportunity = EventOpportunitySemantics.FindRarityOpportunity(row)
            ?? throw new InvalidOperationException("E.UnknownRarityBranch");
        ulong offset = Beta109WorldRng.DeriveEventLocalSeed(0, slot,
            opportunity.Branch == EventRelicRarityBranch.Setting3, opportunity.EventKey.Entry);
        words.Add((uint)offset);
        words.Add((uint)(offset >> 32));
        uint selected = row.RelicRaritySelection switch {
            EventRelicRaritySelection.First => 1u, EventRelicRaritySelection.Second => 2u,
            EventRelicRaritySelection.Third => 4u, _ => (1u << opportunity.RollCount) - 1u
        };
        words.AddRange([(uint)EventRelicRarityProjector.PrefixDraws(opportunity.Branch),
            opportunity.Branch == EventRelicRarityBranch.MerchantGuilty ? 1u : 0u,
            selected, row.RelicRaritySelection == EventRelicRaritySelection.All ? 1u : 0u, (uint)row.RelicRarity!.Value]);
        foreach (ulong cutoff in RelicRarityCutoffs)
        {
            words.Add((uint)cutoff);
            words.Add((uint)(cutoff >> 32));
        }
        return 11u;
    }

    // Compare the same 53-bit mantissa as NextFloat, including binary32 tie rounding.
    private static readonly ulong[] RelicRarityCutoffs = [Beta110GpuCombatRewardHotLoopCompiler.FindNextFloatCutoff(0.5f, false),
        Beta110GpuCombatRewardHotLoopCompiler.FindNextFloatCutoff(0.83f, false)];

    // The shader uses fixed-size inventories and derives Dive by Grab/2.
    // Check only selected observables so a changed pool cannot disable unrelated E paths.
    internal static void ValidateFixedPoolGeometry(IReadOnlyList<EventResultSearchCondition> conditions,
        int trashGrabCount, int trashDiveCount, int fakeCount, int colorfulCount)
    {
        foreach (var condition in conditions)
        {
            string? issue = condition.Kind switch
            {
                EventResultConditionKind.TrashHeapGrabCard or EventResultConditionKind.TrashHeapDiveRelic
                    when trashGrabCount != 10 || trashDiveCount != 5 => $"TrashHeap:grab={trashGrabCount};dive={trashDiveCount};expected=10/5",
                EventResultConditionKind.FakeMerchantOfferedFakeRelic when fakeCount != 9 => $"FakeMerchant:count={fakeCount};expected=9",
                EventResultConditionKind.ColorfulPhilosophersOfferedColor when colorfulCount > 6 => $"ColorfulPhilosophers:count={colorfulCount};maximum=6",
                _ => null
            };
            if (issue != null) throw new NotSupportedException("E.GpuFixedPoolGeometryUnsupported:" + issue);
        }
    }

    private static void WriteU64(List<uint> values, int offset, ulong value)
    {
        values[offset] = unchecked((uint)value);
        values[offset + 1] = unchecked((uint)(value >> 32));
    }
}
