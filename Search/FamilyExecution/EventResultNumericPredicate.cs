using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// E-owned allocation-free event-result predicates. Missing authority cannot reject;
/// Production Exact remains final truth.
/// </summary>
internal static class EventResultNumericPredicate
{
    internal static readonly ulong TrashHeapHash = XxHash64.Hash("TRASH_HEAP"u8, 0UL);
    internal static readonly ulong FakeMerchantHash = XxHash64.Hash("FAKE_MERCHANT"u8, 0UL);
    internal static readonly ulong ColorfulHash = XxHash64.Hash("COLORFUL_PHILOSOPHERS"u8, 0UL);
    internal static readonly ulong TrialHash = XxHash64.Hash("TRIAL"u8, 0UL);
    internal static readonly ulong TinkerTimeHash = XxHash64.Hash("TINKER_TIME"u8, 0UL);

    // Random Doll, Museum and Thermae index their own pool directly.
    // Taking time in the Doll Room instead shuffles the sorted pool.
    internal readonly record struct RelicOffer(ulong Offset, int Count, int Target, bool TakeTwo)
    {
        internal static RelicOffer? Compile(EventResultSearchCondition row, int slot)
        {
            if (row.Kind == EventResultConditionKind.EventRelicRarityRoll ||
                !EventOpportunitySemantics.TryGetEventKey(row, out var key)) return null;
            bool takeTwo = row.Kind == EventResultConditionKind.DollRoomTakeSomeTimeRelic;
            var pool = takeTwo ? Beta111EventRules.DollOfferOrder : EventOpportunitySemantics.RelicTargets(row.Kind);
            int target = IndexOf(pool, row.TargetKey);
            if (target < 0 || takeTwo && pool.Count != 3) return null;
            return new(Beta109WorldRng.DeriveEventLocalSeed(0, slot, false, key.Entry), pool.Count, target, takeTwo);
        }

        internal bool Matches(ulong root, bool childShuffle)
        {
            ulong seed = unchecked(root + Offset);
            if (TakeTwo && childShuffle) seed = Beta110FastRng.FirstOutput(seed);
            int rank = Beta110FastRng.Rank(Beta110FastRng.FirstOutput(seed) >> 11, Count);
            // With three choices the first swap identifies the excluded one.
            return TakeTwo ? rank != Target : rank == Target;
        }

        internal FamilyFirstDraw? FirstDraw(bool childShuffle)
        {
            if (TakeTwo && childShuffle) return null;
            var (offset, count, target, takeTwo) = this;
            return FamilyFirstDraw.Compile("EventRelic", offset, count, i => takeTwo ? i != target : i == target);
        }
    }

    internal readonly record struct Target(EventResultConditionKind Kind, int Index);

    // E-private request metadata. Pool order and occurrences remain those of the catalog;
    // only fixed identity mapping and group discovery move out of the per-root matcher.
    internal sealed class Compiled
    {
        internal bool CanReject { get; }
        internal bool ColorfulPoolKnown { get; }
        internal bool NeedsTrashGrab { get; }
        internal bool NeedsTrashDive { get; }
        internal ulong RequiredFakePositions { get; }
        internal bool ChildShuffle { get; }
        internal bool NeedsColorful { get; }
        internal EventResultSearchCondition[] CheapConditions { get; }
        internal Target[] TrashTargets { get; }
        internal Target[] InventoryTargets { get; }
        internal int[] ColorfulPool { get; }

        // Both choices observe the same uniform sample. Project the smaller
        // catalog from the larger rank only for a binary-exact factor of two.
        internal bool AcceptsTrash(int rank, bool fromGrab) => TrashTargets.All(t => t.Index ==
            (fromGrab && t.Kind == EventResultConditionKind.TrashHeapDiveRelic ? rank / 2 : rank));

        internal IEnumerable<(FamilyFirstDraw Draw, int Conditions)> InitialDraws(int slot)
        {
            if (!CanReject) yield break;
            if (TrashTargets.Length != 0)
            {
                int grab = Beta111EventResultCatalog.TrashHeapGrabCards.Count;
                int dive = Beta111EventResultCatalog.TrashHeapDiveRelics.Count;
                int bound = NeedsTrashGrab ? grab : dive;
                bool shared = NeedsTrashGrab && NeedsTrashDive;
                bool Accept(int rank) => AcceptsTrash(rank, NeedsTrashGrab);
                if ((!shared || grab == 2 * dive) &&
                    FamilyFirstDraw.Compile("TrashHeap", EventSeed(0, slot, false, TrashHeapHash), bound, Accept) is { } trash)
                    yield return (trash, TrashTargets.Length);
            }
            foreach (var condition in CheapConditions)
                if (condition.Kind == EventResultConditionKind.TrialCase && condition.TrialCase is { } wanted &&
                    FamilyFirstDraw.Compile("Trial", EventSeed(0, slot, false, TrialHash), Beta111EventRules.TrialCaseCount,
                        rank => rank == (int)wanted) is { } trial)
                    yield return (trial, 1);
        }

        internal Compiled(IReadOnlyList<EventResultSearchCondition> conditions, Beta111EventResultAuthority? authority)
        {
            CanReject = authority is { IsBeta111: true } && conditions.All(condition => condition.Kind switch
            {
                EventResultConditionKind.TrashHeapGrabCard => authority.HasCatalog(EventResultCatalogParts.TrashGrab),
                EventResultConditionKind.TrashHeapDiveRelic => authority.HasCatalog(EventResultCatalogParts.TrashDive),
                EventResultConditionKind.FakeMerchantOfferedFakeRelic => authority.HasCatalog(EventResultCatalogParts.FakeMerchant),
                _ => true
            });
            ColorfulPoolKnown = authority?.ColorfulPoolAuthorityExact == true;
            var semantics = authority?.RngSemantics ?? RngSemanticProfileId.Modern110;
            ChildShuffle = RuntimeProfilePolicies.UsesChildStreamShuffle(semantics);
            // Exact uses the captured order when available. Use its own local
            // indices, including repeated positions with the same identity.
            var colors = CanReject && ColorfulPoolKnown &&
                conditions.Any(c => c.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor)
                ? authority!.ColorfulCandidates() : [];
            CheapConditions = conditions.Where(c => c.Kind is EventResultConditionKind.TrialCase or
                EventResultConditionKind.TinkerTimeTypeAndRider).ToArray();
            var trash = new List<Target>();
            var inventory = new List<Target>();
            foreach (var condition in conditions)
            {
                switch (condition.Kind)
                {
                    case EventResultConditionKind.TrashHeapGrabCard:
                        NeedsTrashGrab = true;
                        trash.Add(new(condition.Kind, IndexOf(Beta111EventResultCatalog.TrashHeapGrabCards, condition.TargetKey)));
                        break;
                    case EventResultConditionKind.TrashHeapDiveRelic:
                        NeedsTrashDive = true;
                        trash.Add(new(condition.Kind, IndexOf(Beta111EventResultCatalog.TrashHeapDiveRelics, condition.TargetKey)));
                        break;
                    case EventResultConditionKind.FakeMerchantOfferedFakeRelic:
                        int index = IndexOf(Beta111EventResultCatalog.FakeMerchantRelics, condition.TargetKey);
                        if (index >= 0) RequiredFakePositions |= 1UL << index;
                        inventory.Add(new(condition.Kind, index));
                        break;
                    case EventResultConditionKind.ColorfulPhilosophersOfferedColor:
                        NeedsColorful = true;
                        inventory.Add(new(condition.Kind, IndexOf(colors, condition.TargetKey)));
                        break;
                }
            }
            TrashTargets = trash.ToArray();
            InventoryTargets = inventory.ToArray();
            ColorfulPool = colors.Select(key => IndexOf(colors, key)).ToArray();
        }
    }

    internal static bool RejectsEventResultForFamily(ulong rootHash, Compiled compiled, int playerSlot)
    {
        if (!compiled.CanReject) return false;

        foreach (EventResultSearchCondition condition in compiled.CheapConditions)
        {
            switch (condition.Kind)
            {
                case EventResultConditionKind.TrialCase:
                {
                    var rng = new Beta110FastRng(EventSeed(rootHash, playerSlot, false, TrialHash));
                    if (rng.NextInt(3) != (int)condition.TrialCase!) return true;
                    break;
                }
                case EventResultConditionKind.TinkerTimeTypeAndRider:
                {
                    var rng = new Beta110FastRng(EventSeed(rootHash, playerSlot, false, TinkerTimeHash));
                    // Both offers keep two of three entries. Only the
                    // excluded slot matters. Rider IDs have a per-type base.
                    int type = (int)condition.TinkerCardType!;
                    if ((uint)type >= 3 || rng.ShuffleLast(3, compiled.ChildShuffle) == type) return true;
                    if (condition.TinkerRider is { } rider)
                    {
                        int slot = (int)rider - type * 3;
                        if ((uint)slot >= 3 || rng.ShuffleLast(3, compiled.ChildShuffle) == slot) return true;
                    }
                    break;
                }
            }
        }

        int grab = -1, dive = -1;
        Span<int> colorfulOrder = stackalloc int[compiled.ColorfulPool.Length];
        int colorfulCount = 0;

        if (compiled.NeedsTrashGrab || compiled.NeedsTrashDive)
        {
            var rng = new Beta110FastRng(EventSeed(rootHash, playerSlot, shared: false, TrashHeapHash));
            // Both projections originally start from the same fresh checkpoint.
            double sample = rng.NextDouble();
            if (compiled.NeedsTrashGrab) grab = (int)(sample * Beta111EventResultCatalog.TrashHeapGrabCards.Count);
            if (compiled.NeedsTrashDive) dive = (int)(sample * Beta111EventResultCatalog.TrashHeapDiveRelics.Count);
        }
        // Preserve the original cheap-group rejection before independent inventories.
        foreach (Target target in compiled.TrashTargets)
        {
            if (target.Index < 0 || (target.Kind == EventResultConditionKind.TrashHeapGrabCard ? grab : dive) != target.Index)
                return true;
        }
        if (compiled.RequiredFakePositions != 0)
        {
            ulong seed = EventSeed(rootHash, playerSlot, shared: true, FakeMerchantHash);
            var shuffle = new Beta110FastRng(compiled.ChildShuffle ? Beta110FastRng.FirstOutput(seed) : seed);
            if (!Beta110FastRng.RetainsAll(shuffle, 9, 6, compiled.RequiredFakePositions)) return true;
        }
        if (compiled.NeedsColorful && compiled.ColorfulPoolKnown)
        {
            compiled.ColorfulPool.AsSpan().CopyTo(colorfulOrder);
            colorfulCount = compiled.ColorfulPool.Length;
            var rng = ColorfulRng(rootHash, playerSlot);
            int targetCount = Math.Min(3, colorfulCount);
            while (colorfulCount > targetCount)
            {
                int remove = rng.NextInt(colorfulCount);
                for (int i = remove; i < colorfulCount - 1; i++) colorfulOrder[i] = colorfulOrder[i + 1];
                colorfulCount--;
            }
        }

        foreach (Target target in compiled.InventoryTargets)
        {
            bool isColorful = target.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor;
            // Missing owner/unlock authority cannot produce a Fast rejection.
            if (isColorful && !compiled.ColorfulPoolKnown) continue;
            if (target.Index < 0) return true;
            if (!isColorful) continue;
            bool found = false;
            for (int i = 0; i < colorfulCount; i++) found |= colorfulOrder[i] == target.Index;
            if (!found) return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Beta110FastRng ColorfulRng(ulong rootHash, int playerSlot) =>
        new(EventSeed(rootHash, playerSlot, shared: false, ColorfulHash));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong EventSeed(ulong rootHash, int playerSlotIndex, bool shared, ulong eventHash)
    {
        unchecked
        {
            long signed = (long)rootHash + (shared ? 0L : playerSlotIndex);
            return (ulong)signed + eventHash;
        }
    }

    private static bool Contains(IReadOnlyList<ModelKey> values, ModelKey target)
    {
        for (int i = 0; i < values.Count; i++)
            if (values[i] == target) return true;
        return false;
    }

    private static int IndexOf(IReadOnlyList<ModelKey> values, ModelKey target)
    {
        for (int i = 0; i < values.Count; i++)
            if (values[i] == target) return i;
        return -1;
    }
}
