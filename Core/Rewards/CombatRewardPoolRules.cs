using RolltheSpire2.Core.Effects.Snapshots;

namespace RolltheSpire2.Core.Rewards;

/// <summary>
/// Inputs for the normal encounter draw, after capture applied run constraints.
/// Combat generation and deck editing have different membership requirements.
/// Keep duplicates visible to validation rather than silently changing their weights.
/// </summary>
internal static class CombatRewardPoolRules
{
    internal static bool HasCardIdentities(NeowEffectAuthoritySnapshot authority) =>
        !authority.RewardCardOptionsUnobserved && authority.CharacterRewardPool is not null &&
        (authority.CharacterRewardPoolExact || authority.CharacterRewardIdentityPoolExact);

    internal static bool IncludesCard(NeowEffectCardSnapshot card, bool multiplayer) =>
        (multiplayer || !card.IsMultiplayerOnly) && card.EligibleForPostCombatRewardByPoolMembership &&
        card.IsUnlockedInCapturedPool &&
        card.Rarity is EffectCardRarity.Common or EffectCardRarity.Uncommon or EffectCardRarity.Rare;

    internal static IOrderedEnumerable<NeowEffectCardSnapshot> Cards(
        IEnumerable<NeowEffectCardSnapshot> source, bool multiplayer) =>
        source.Where(card => IncludesCard(card, multiplayer)).OrderBy(card => card.PoolOrder);

    internal static IOrderedEnumerable<NeowEffectPotionSnapshot> Potions(
        IEnumerable<NeowEffectPotionSnapshot> source, bool multiplayer) =>
        source.Where(potion => (multiplayer || !potion.IsMultiplayerOnly) &&
            potion.Rarity is EffectPotionRarity.Common or EffectPotionRarity.Uncommon or EffectPotionRarity.Rare)
            .OrderBy(potion => potion.PoolOrder);
}
