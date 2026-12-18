using RolltheSpire2.Core.Effects.Snapshots;

namespace RolltheSpire2.Core.Rewards;

/// <summary>
/// PotionRewardOdds.Roll after the forced-drop hook. An early return consumes
/// neither the gate draw nor a pity step. Never clamp the stored float.
/// </summary>
internal static class PotionDropRules
{
    internal const float InitialChance = .4f;
    internal static bool Drops(float roll, float chance, bool elite = false) =>
        roll < chance + (elite ? .25f * .5f : 0f);

    internal static float Advance(float chance, bool dropped) => chance + (dropped ? -.1f : .1f);
}

internal static class CardUpgradeRules
{
    // CardFactory.RollForUpgrade converts the draw to decimal before comparing.
    // An extra float ULP at a boundary need not change that decimal.
    internal static decimal Odds(EffectCardRarity rarity, int act, int ascension) =>
        rarity == EffectCardRarity.Rare ? 0m : Math.Max(0, act - 1) * (ascension >= 7 ? .125m : .25m);

    internal static bool Passes(float roll, decimal odds) => (decimal)roll <= odds;
}
