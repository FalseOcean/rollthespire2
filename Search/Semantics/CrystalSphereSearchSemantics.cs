using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

internal static class CrystalSphereSearchSemantics
{
    internal static (int Moves, CrystalSphereSearchRelics Relics) BranchKey(EventResultSearchCondition condition) =>
        (condition.CrystalDivinations!.Value, condition.CrystalRelics.GetValueOrDefault());

    internal static bool CouldPreviouslyMissNamedCards(CompiledSearch compiled)
    {
        const EventResultConditionKind kind = EventResultConditionKind.CrystalSphereRewards;
        if (!EventOpportunitySemantics.SupportsProfile(kind, compiled.Context.ProfileId,
                compiled.Context.Authority.VersionResolution.SemanticProfileId)) return false;
        return compiled.Context.Party is null ? Affected(compiled) : compiled.PlayerSearches.Any(Affected);

        static bool Affected(CompiledSearch seat) => seat.NormalizedQuery.EventResultConditions
            .Where(row => row.Kind == EventResultConditionKind.CrystalSphereRewards && row.IsValid)
            .GroupBy(BranchKey).Any(group => group.Any(row => row.CrystalTargetCards is { Count: > 0 }) &&
                group.All(row => row.RelicRarity is null));
    }

    // The premise is inventory at event entry, not proof of obtaining these relics.
    // Pools retain native enumeration order: Prismatic prefixes unlocked character
    // pools, Dingy appends colorless, then native Union removes duplicate identities.
    internal static IReadOnlyList<NeowEffectCardSnapshot>? Pool(NeowEffectAuthoritySnapshot? effects,
        int players, CrystalSphereSearchRelics relics, ModelKey ownerCharacter)
    {
        if (effects is null || !effects.HasExactCharacterRewardIdentityPool) return null;
        IEnumerable<NeowEffectCardSnapshot> pool = effects.CharacterRewardPool!;
        if (relics.HasFlag(CrystalSphereSearchRelics.PrismaticGem))
        {
            if (!(effects.OtherCharacterIdentityPoolsExact || effects.OtherCharacterPoolsExact) || effects.OtherCharacterPools is null ||
                effects.NativeCharacterPoolOrder is not { } order) return null;
            var byCharacter = effects.OtherCharacterPools.ToLookup(p => p.CharacterKey, p => p.Cards);
            var orderedPools = new List<IReadOnlyList<NeowEffectCardSnapshot>>(order.Count);
            foreach (var key in order)
            {
                if (key == ownerCharacter)
                {
                    orderedPools.Add(effects.CharacterRewardPool!);
                    continue;
                }
                var entries = byCharacter[key];
                var cards = entries.FirstOrDefault();
                if (cards is null || entries.Skip(1).Any(other => other is null ||
                    !ReferenceEquals(cards, other) && !RewardIdentities(cards).SequenceEqual(RewardIdentities(other))))
                    return null;
                orderedPools.Add(cards);
            }
            pool = orderedPools.SelectMany(cards => cards).Concat(pool);
        }
        if (relics.HasFlag(CrystalSphereSearchRelics.DingyRug))
        {
            if (!(effects.ColorlessRewardIdentityPoolExact || effects.ColorlessRewardPoolExact) || effects.ColorlessRewardPool is null) return null;
            pool = pool.Concat(effects.ColorlessRewardPool!);
        }
        return Eligible(pool).ToArray();

        IEnumerable<NeowEffectCardSnapshot> Eligible(IEnumerable<NeowEffectCardSnapshot> cards) =>
            cards.Where(card => (players > 1 || !card.IsMultiplayerOnly) &&
                card.IsUnlockedInCapturedPool && card.EligibleForPostCombatRewardByPoolMembership)
                .DistinctBy(card => card.CardKey);

        IEnumerable<(ModelKey, EffectCardRarity)> RewardIdentities(IReadOnlyList<NeowEffectCardSnapshot> cards) =>
            Eligible(cards).Select(card => (card.CardKey, card.Rarity));
    }
}
