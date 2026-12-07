using RolltheSpire2.Core.Effects.Snapshots;

namespace RolltheSpire2.Core.Merchant;

internal static class MerchantCardPrice
{
    internal static int Calculate(EffectCardRarity rarity, bool colorless, double roll)
    {
        int basePrice = rarity switch
        {
            EffectCardRarity.Rare => 150,
            EffectCardRarity.Uncommon => 75,
            _ => 50
        };
        if (colorless) basePrice = (int)MathF.Round(basePrice * 1.15f);
        float multiplier = (float)(roll * (1.05f - .95f) + .95f);
        return (int)MathF.Round(basePrice * multiplier);
    }
}
