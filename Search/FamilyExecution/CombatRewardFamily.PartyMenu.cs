using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// CPU with final validation. Reject a party only after checking preceding seats.
internal static partial class CombatRewardFamily
{
    internal static bool PlainPartyRewards(SearchModel parent)
    {
        var c = parent.CompiledSearch;
        var q = c.NormalizedQuery;
        if (c.Context.Party is not { Players.Count: >= 2 and <= 4 } roster ||
            !c.UsesPartyFamilyProjection || c.Context.AppliedCustomRun is not null ||
            q.Players.Count != roster.Players.Count || !(q with { Players = [] }).HasEmptyShape() ||
            !q.Players.Any(p => p.Conditions.HasCombatRewardConstraints)) return false;
        return q.Players.All(p => p.Offers.IsEmpty && p.SelectedOption is null && p.Results.Count == 0 &&
            (p.Conditions with { CombatCardRewards = null, CombatPotionRewards = null, CombatCardExclusion = null,
                AllowAnyCombatRewardOpening = false }).HasEmptyShape());
    }

    internal static IReadOnlyList<FilterBodyDescription> PartyRewardFilters(SearchModel parent,
        SearchModel[] children, FilterExecutionPreferences preferences)
    {
        var active = children.Take(parent.CompiledSearch.Context.Party!.Players.Count)
            .Where(c => c.CompiledSearch.NormalizedQuery.HasCombatRewardConstraints).ToArray();
        if (SearchRuleRemainders.For(parent.CompiledSearch).Causes.Length != 0) return [];
        var stages = new List<PartyFilterStage>();
        // Visit() can stop at Unknown before a numerical failure on the next seat.
        // Never reorder past such a seat. With a missing initial observation even
        // an earlier local failure may remain unobserved, hence the whole gate.
        CombatRewardReplay.UnknownOffer[] prefix = [];
        foreach (var m in active)
        {
            var replay = CombatRewardReplay.TryPartyContinuation(m, prefix);
            if (replay is null) return [];
            prefix = replay.PendingPrefix;
            var body = Prepare(m, preferences, replay, false, GpuNumericalVariant.NativeFloat64).Body;
            stages.Add(new(m.Authority.PlayerSlotIndex, body));
        }
        return stages.Count == 0 ? [] : [PartyFamily.Prepare(parent, preferences, stages)];
    }
}

internal sealed partial class CombatRewardReplay
{
    // Unpinned combat rewards only. A route can be observed incompletely before a later seat
    // is even visited. Compose the guard in seat order during preparation,
    // independently of the order chosen for filtering. On complete menus
    // PendingPrefix is empty, so the commutative case costs no menu replay.
    internal sealed record UnknownOffer(NeowReplayPlan Menu, uint Blocked)
    {
        internal bool MayAffect(ulong root)
        {
            var row = NeowFamilyReplay.Observe(root, Menu);
            bool Block(byte id) => id >= 30 || (Blocked & (1u << id)) != 0;
            return Block(row.First) || Block(row.Second) || Block(row.Curse) ||
                row.Curse == Beta110FastRelicCatalog.NeowsBones &&
                (Block(row.BonesFirst) || Block(row.BonesSecond));
        }
    }

    internal UnknownOffer[] PendingPrefix { get; private init; } = [];
    internal bool UnknownMayPrecede(ulong root)
    {
        foreach (var guard in PendingPrefix)
            if (guard.MayAffect(root)) return true;
        return false;
    }
    private const int UnprovenDraw = int.MinValue;

    internal static CombatRewardReplay? TryPartyContinuation(SearchModel model, UnknownOffer[]? previous = null)
    {
        var a = model.Authority;
        bool any = model.CombatRewardRoutePolicy.ExactPolicy == CombatRewardExactRoutePolicy.UnpinnedVerifyAnyRealRoute;
        if (!any && model.CombatRewardRoutePolicy.ExactPolicy != CombatRewardExactRoutePolicy.UnpinnedVerifyNeutralRealRoute)
            return null;
        if (a.PlayersCount is < 2 or > 4 || a.PlayerSlotIndex < 0 || a.PlayerSlotIndex >= a.PlayersCount ||
            a.ProfileId != RuntimeProfileId.Beta111 || !a.CanUseCurrentModel ||
            a.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 ||
            a.WorldAuthority?.Beta109Generation is not { HasExactPartyRelicBags: true, IsMultiplayer: true } g ||
            g.PlayerCount != a.PlayersCount || g.PersonalPlayerSlot != a.PlayerSlotIndex ||
            a.EffectAuthority is not { HasExactDeck: true, HasExactTransformPool: true, BranchBudget: >= 2 } ||
            SearchRuleRemainders.For(model.CompiledSearch).Causes.Length != 0 ||
            !TryCompile(model, out var catalog, out var plan, out _, requireCapturedPools: true, forOfferedMenu: any) ||
            CompletePartyMenu(model, catalog, plan) is not { } menu ||
            !SamePartyBag(model)) return null;
        uint blocked = 0;
        for (int i = 0; i < menu.UnobservedRewardsDraws.Length; i++)
            if (menu.UnobservedRewardsDraws[i] == UnprovenDraw) blocked |= 1u << i;
        if (a.EffectAuthority.BranchBudget < 64)
            blocked |= 1u << Beta110FastRelicCatalog.NeowsBones;
        previous ??= [];
        var replay = new CombatRewardReplay(model, 0, catalog, plan, offeredMenu: any ? menu : null,
            partyNeutral: any ? null : menu) {
            PendingPrefix = blocked == 0 ? previous : [..previous, new(menu with { Bones = true }, blocked)]
        };
        return !replay.ConservativelyKeeps && (!any ||
            replay.ObservedOpening is { Available: true, HasUnresolvedEffects: false }) ? replay : null;
    }

    private static bool SamePartyBag(SearchModel model)
    {
        var a = model.Authority;
        var e = a.EffectAuthority!;
        var g = a.WorldAuthority!.Beta109Generation!;
        // The party bag starts after the shared buckets and every previous
        // player's buckets. Exact uses PartyRelicBuckets; the C observer consumes
        // the same prefix and then uses PlayerRelicBuckets. Compare actual lanes.
        var lanes = g.PartyRelicBuckets[a.PlayerSlotIndex];
        var source = e.SharedRelicPoolSource!.Concat(e.CharacterRelicPoolSource!)
            .DistinctBy(r => r.RelicKey).ToDictionary(r => r.RelicKey);
        if (lanes.Count != g.PlayerRelicBuckets.Count) return false;
        for (int i = 0; i < lanes.Count; i++)
        {
            var personal = g.PlayerRelicBuckets[i];
            string rarity = personal.BucketId[(personal.BucketId.LastIndexOf(':')+1)..];
            if (!lanes[i].OrderedRelics.SequenceEqual(personal.OrderedEntries.Select(r => r.RelicKey)) ||
                lanes[i].OrderedRelics.Any(key => !source.TryGetValue(key, out var r) ||
                    !string.Equals(rarity, r.Rarity.ToString(), StringComparison.OrdinalIgnoreCase))) return false;
        }
        return true;
    }
}
