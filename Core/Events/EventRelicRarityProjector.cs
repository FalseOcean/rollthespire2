using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World.Beta109;

namespace RolltheSpire2.Core.Events;

/// <summary>Modern113 rarity rolls conditional on ordinary eligible entry and the named branch.</summary>
internal static class EventRelicRarityProjector
{
    // Gold amounts and menu choices are unobserved. A child shuffle consumes one parent draw.
    internal static int PrefixDraws(EventRelicRarityBranch branch) => branch switch
    {
        EventRelicRarityBranch.OfferTribute or EventRelicRarityBranch.Ornate or EventRelicRarityBranch.TradeOffers => 1,
        EventRelicRarityBranch.GivePotion or EventRelicRarityBranch.GiveGold or EventRelicRarityBranch.GiveRelic => 2,
        _ => 0
    };

    internal static bool Project(ulong root, int slot, EventRelicRarityOpportunity opportunity,
        Span<EffectRelicRarity> rarity)
    {
        var branch = opportunity.Branch;
        var rng = new Xoshiro256StarStar(Beta109WorldRng.DeriveEventLocalSeed(root, slot,
            branch == EventRelicRarityBranch.Setting3, opportunity.EventKey.Entry));
        if (branch == EventRelicRarityBranch.MerchantGuilty && Beta111EventRules.TrialCase(rng) != 0)
            return false;
        rng.Advance(PrefixDraws(branch));
        for (int index = 0; index < opportunity.RollCount; index++)
            rarity[index] = NeowRewardGenerator.RollRelicRarity(rng);
        return true;
    }
}
