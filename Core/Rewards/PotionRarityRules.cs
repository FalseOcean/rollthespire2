using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Effects.Snapshots;

namespace RolltheSpire2.Core.Rewards;

/// <summary>PotionFactory rarity selection. Both boundaries are inclusive.</summary>
public static class PotionRarityRules
{
    private const double RareCutoff = .10;
    private const double UncommonCutoff = .35;

    internal const float RareInclusive = (float)RareCutoff;
    internal const float UncommonInclusive = (float)UncommonCutoff;

    public static EffectPotionRarity Evaluate(float roll) => roll switch
    {
        <= RareInclusive => EffectPotionRarity.Rare,
        <= UncommonInclusive => EffectPotionRarity.Uncommon,
        _ => EffectPotionRarity.Common
    };

    // Conditional on the ordinary factory successfully producing a potion.
    // NextItem of any nonempty lane takes one draw, irrespective of its size.
    // Do not infer an index or fabricate an identity from the raw catalog.
    internal static EffectPotionRarity RollWithUnknownOptions(Xoshiro256StarStar rewards, out float roll)
    {
        roll = rewards.NextFloat();
        rewards.NextUInt64();
        return Evaluate(roll);
    }

    // Continuous approximation for the probability displays. Actual rolls
    // use the game's rounded float and inclusive cutoffs above.
    internal static double Probability(EffectPotionRarity rarity) => rarity switch
    {
        EffectPotionRarity.Common => 1 - UncommonCutoff,
        EffectPotionRarity.Uncommon => UncommonCutoff - RareCutoff,
        EffectPotionRarity.Rare => RareCutoff,
        _ => 0
    };
}
