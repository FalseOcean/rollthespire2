using System.Numerics;
using RolltheSpire2.Search.Contracts;
using DrawPair = RolltheSpire2.Search.FamilyExecution.SearchCandidateSource.DrawPair;
using Interval = RolltheSpire2.Search.FamilyExecution.NeowStaticDrawGateCompiler.Interval;
using Relic = RolltheSpire2.Search.FamilyExecution.Beta110FastRelicCatalog;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial record NeowReplayPlan
{
    private ulong OfferStream => unchecked(NeowSingleplayerReplay.EventHash + (ulong)Authority.PlayerSlotIndex);
    // For identity gates that do not continue the NEOW stream.
    internal byte FirstCurse(ulong root)
    {
        var pool = Authority.EligibleCurseRelicIds;
        return pool[FixedOfferRank ??
            Beta110FastRng.Rank(Beta110FastRng.FirstOutput(unchecked(root + OfferStream)) >> 11, pool.Length)];
    }

    internal int? FixedOfferRank { get; private init; }
    internal bool OfferConditioned { get; private init; }
    internal bool TransformConditioned { get; private init; }

    // A conditioned offer can fill a whole batch. The staged Bones
    // checkpoint assumes the unconditioned offer rate, including in N/R.
    internal NeowReplayPlan ForCandidates(SearchCandidateSource source) =>
        source.ConditionsStream(OfferStream) ? this with
        {
            OfferConditioned = true,
            FixedOfferRank = source.FixedRank(OfferStream, Authority.EligibleCurseRelicIds.Length)
        } :
        source.ConditionsStream(unchecked(NeowSoloResultObservation.TransformationsHash + (ulong)Authority.PlayerSlotIndex))
            ? this with { TransformConditioned = true } : this;

    internal FamilyFirstDraw? OfferDraw(ulong allowed)
    {
        var ids = Authority.EligibleCurseRelicIds;
        return FamilyFirstDraw.Compile("NeowOffer", OfferStream, ids.Length,
            rank => (allowed & Relic.Bit(ids[rank])) != 0);
    }

    internal void OfferDraws(SearchModel model, SearchCandidateSource.Draws draws)
    {
        if (NeowIdentityOfferFacts.FirstDraw(this) is { } offers && OfferDraw(offers.Allowed) is { } draw)
        {
            // Conditioning on this slot makes the expensive part of opening
            // replay much more frequent. F1a CPU observed about 3x per input.
            draws.Require(draw.StreamOffset, draw.AcceptedRanks, relativeCost: 3);
        }
        if (!Authority.IdentityAuthorityExact) return;
        var c = Authority.EffectCatalog;
        bool StartsAtFirstDraw(byte id, Func<byte, bool> preserves)
        {
            if (!Bones) return Selected == id;
            if (!Authority.BonesAuthorityExact || (BonesAll & Relic.Bit(id)) == 0) return false;
            if (First == id || id == Relic.LeafyPoultice && LeafyBonesInitialTransformInvariant) return true;
            ulong other = BonesAll & ~Relic.Bit(id);
            return BitOperations.IsPow2(other) && preserves((byte)BitOperations.TrailingZeroCount(other));
        }

        // Modern Bones shuffles on NonCombatGeneration. If both orders
        // are possible the companion must also leave Rewards untouched.
        if (NeedsRewards && (!Bones || Authority.UsesChildShuffle) &&
            StartsAtFirstDraw(Relic.ArcaneScroll, id =>
                RelicOpeningPrefixPlan.TryProveCompanionRewardsDraws(this, id, out int used) && used == 0))
        {
            var pool = c.CharacterRewardPool.Rare;
            foreach (var row in StructuredConditions)
                if (row.Kind == Beta110FastStructuredConditionKind.ArcaneScrollGeneratedCard)
                    draws.Require(unchecked(NeowFamilyReplay.RewardsHash + (ulong)Authority.PlayerSlotIndex),
                        pool.Length, rank => pool[rank] == row.Target0);
        }

        if (!NeedsTransformations ||
            model.Authority.EffectAuthority is not { DeckExact: true, TransformPoolsExact: true }) return;
        // A removal may change the source card without consuming this stream.
        bool StartsTransformations(byte id) => StartsAtFirstDraw(id, companion =>
            companion is not (Relic.PreciseScissors or Relic.PrecariousShears) &&
            NeowBonesOrderReuse.PreservesTransformationStream(companion));
        ulong stream = unchecked(NeowSoloResultObservation.TransformationsHash + (ulong)Authority.PlayerSlotIndex);
        var leaf = StructuredConditions.Where(r => r.Kind == Beta110FastStructuredConditionKind.NewLeafTransform
            && r.TargetCount == 1 && Authority.UsesChildShuffle && c.NewLeafTransformAuthorityExact).ToArray();
        var potion = StructuredConditions.Where(r => r.Kind == Beta110FastStructuredConditionKind.LeafyPoulticeTransforms
            && r.TargetCount == 2 && c.LeafyTransformAuthorityExact).ToArray();
        Interval[] Pool(ushort[] pool, ushort target) => SearchCandidateSource.Draws.Ranks(pool.Length, i => pool[i] == target);

        if (ModernTransformGate is { } shared)
        {
            // Both pickups use the same stream. The first observed draw must
            // be necessary in every permitted order, with the union of ranks.
            if (shared.LeafyFirst && potion.Length != 1 || shared.NewLeafFirst && leaf.Length != 1) return;
            var ranges = new List<Interval>();
            if (shared.LeafyFirst)
            {
                ranges.AddRange(Pool(c.LeafyStrikeTransformPool, potion[0].Target0));
                ranges.AddRange(Pool(c.LeafyStrikeTransformPool, potion[0].Target1));
            }
            if (shared.NewLeafFirst) ranges.AddRange(Pool(c.NewLeafTransformPool, leaf[0].Target0));
            draws.Require(stream, ranges, original: true);
            return;
        }
        if (StartsTransformations(Relic.NewLeaf))
            foreach (var row in leaf)
                draws.Require(stream, Pool(c.NewLeafTransformPool, row.Target0), original: true);
        if (!StartsTransformations(Relic.LeafyPoultice)) return;
        foreach (var row in potion)
        {
            var a = Pool(c.LeafyStrikeTransformPool, row.Target0);
            var b = Pool(c.LeafyStrikeTransformPool, row.Target1);
            var pairs = (from x in a from y in Pool(c.LeafyDefendTransformPool, row.Target1) select new DrawPair(x,y))
                .Concat(from x in b from y in Pool(c.LeafyDefendTransformPool, row.Target0) select new DrawPair(x,y))
                .Distinct().ToArray();
            bool solo = model.Authority.PlayersCount == 1;
            draws.Require(stream, a.Concat(b), original: true, pairs: pairs, solo: solo);
        }
    }
}
