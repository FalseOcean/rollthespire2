using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class CombatRewardReplay
{
    private readonly NeowReplayPlan? _offeredMenu;
    internal bool UsesOfferedMenu => _offeredMenu is not null;

    private Beta110OpeningRewardState ReplayOffered(ulong root, in NeowReplayObservation menu, int route,
        out UpFrontRngCheckpoint? nicheState)
    {
        byte offer = route == 0 ? menu.First : route == 1 ? menu.Second : menu.Curse;
        return ObservedOpening!.Replay(root, route == 3 ? 1 : 0, this, _playerSlot, _ascension, _defect,
            PrecedingNicheDraws, out nicheState, offer);
    }

    private bool MatchesOfferedMenu(ulong root, NeowReplayPlan menu, bool useAssignmentEarly, bool observedHotOnly)
    {
        var offered = NeowFamilyReplay.Observe(root, menu);
        if (offered.First >= 30 || offered.Second >= 30 || offered.Curse >= 30 ||
            offered.First == Beta110FastRelicCatalog.NeowsBones || offered.Second == Beta110FastRelicCatalog.NeowsBones)
            return true;
        int count = offered.Curse == Beta110FastRelicCatalog.NeowsBones ? 4 : 3;
        Span<Beta110OpeningRewardState> states = stackalloc Beta110OpeningRewardState[4];
        int distinct = 0;
        bool keep = false;
        for (int i = 0; i < count; i++)
        {
            byte id = i == 0 ? offered.First : i == 1 ? offered.Second : offered.Curse;
            var state = useAssignmentEarly && id is not (Beta110FastRelicCatalog.NeowsBones or
                Beta110FastRelicCatalog.SmallCapsule or Beta110FastRelicCatalog.LargeCapsule)
                ? ObservedOpening!.DirectRewardState(offered.RewardsAfterBones, id, menu.UnobservedRewardsDraws[id])
                : ReplayOffered(root, offered, i, out _);
            int j = 0;
            while (j < distinct && !states[j].EquivalentTo(state)) j++;
            if (j != distinct) continue;
            states[distinct++] = state;
            // One whole reward predicate per continuation. Combining cards
            // from one opening with potions from a different opening is invalid.
            keep |= Evaluate(state, false, useAssignmentEarly, observedHotOnly);
        }
        return keep;
    }
}
