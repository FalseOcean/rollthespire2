using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.Merchant;

internal static class MerchantRelicPrice
{
    internal static float Roll(Xoshiro256StarStar shops) =>
        (float)(shops.NextDouble() * (1.15f - .85f) + .85f);

    internal static int Calculate(int merchantCost, float roll) => (int)Math.Round(merchantCost * roll);
}
