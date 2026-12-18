using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Merchant;

public sealed record Beta111NormalMerchantProjection(
    int MerchantOrdinal,
    ModelKey UncommonColorless,
    ModelKey RareColorless,
    Beta109RngStateSnapshot IncomingShopsState,
    Beta109RngStateSnapshot OutgoingShopsState,
    int UncommonAbsoluteCall,
    int RareAbsoluteCall)
{
    internal double UncommonPriceRoll { get; init; }
    internal double RarePriceRoll { get; init; }
}

/// <summary>
/// Versioned Shops continuation for consecutive successful initial normal
/// merchant inventories, including each colorless identity and its initial price roll.
/// </summary>
public static class Beta111NormalMerchantShopsContinuation
{
    public const int CallsPerMerchant = 28;
    public const int UncommonCallWithinMerchant = 13;
    public const int RareCallWithinMerchant = 15;

    // 0.113 constructs relics/potions first (14), then five character
    // cards (rarity, identity, upgrade, price each), U/R and the sale.
    internal readonly record struct Calls(int Total, int Uncommon, int Rare, int UpgradeCallsOnShops, int FirstPotion, int Sale)
    {
        internal int At(int ordinal, bool uncommon) => (ordinal - 1) * Total + (uncommon ? Uncommon : Rare);

        internal MerchantSaleSlot DrawSale(Xoshiro256StarStar shops, int start)
        {
            shops.Advance(Sale - 1 - (shops.CallCount - start));
            return (MerchantSaleSlot)shops.NextInt(5);
        }
    }

    internal static Calls For(bool modern) => modern ? new(42, 35, 38, 1, FirstPotion: 6, Sale: 41) :
        new(CallsPerMerchant, UncommonCallWithinMerchant, RareCallWithinMerchant, 0, FirstPotion: 20, Sale: 1);

    internal static bool HasUnconditionalPotionStock(IReadOnlyList<NeowEffectPotionSnapshot>? stock) =>
        stock != null && new[] { EffectPotionRarity.Common, EffectPotionRarity.Uncommon, EffectPotionRarity.Rare }
            .All(r => stock.Count(p => p.Rarity == r) >= 3 && stock.Where(p => p.Rarity == r).All(p => p.MerchantCloneRuleExact));

    // The first two calls roll ordinary relic rarities, then all three relics receive prices.
    // Each shop starts a fresh potion list even though Shops continues across visits.
    internal static string? CheckPotionStock(IReadOnlyList<NeowEffectPotionSnapshot>? stock,
        Xoshiro256StarStar shopStart, int ordinal)
    {
        if (stock == null) return $"MerchantInventoryShapeUnobserved:{ordinal}";
        var rng = shopStart.Clone();
        rng.Advance(For(true).FirstPotion - 1);
        return NormalMerchantPotionProjector.Draw(stock, rng, ordinal, new NormalMerchantPotionSlot[3]);
    }

    public static Beta111NormalMerchantProjection AdvanceOne(
        Beta109WorldRng shops,
        int merchantOrdinal,
        IReadOnlyList<ModelKey> uncommonPool,
        IReadOnlyList<ModelKey> rarePool) =>
        AdvanceOne(shops, merchantOrdinal, uncommonPool, rarePool, For(false));

    internal static Beta111NormalMerchantProjection AdvanceOne(Beta109WorldRng shops, int merchantOrdinal,
        IReadOnlyList<ModelKey> uncommonPool, IReadOnlyList<ModelKey> rarePool, Calls calls)
    {
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(uncommonPool);
        ArgumentNullException.ThrowIfNull(rarePool);
        if (merchantOrdinal is < 1 or > Beta111NormalMerchantColorlessSequenceProjector.PreviewMerchantCount) throw new ArgumentOutOfRangeException(nameof(merchantOrdinal));
        if (uncommonPool.Count == 0) throw new InvalidOperationException("MerchantColorlessUncommonPoolEmpty");
        if (rarePool.Count == 0) throw new InvalidOperationException("MerchantColorlessRarePoolEmpty");

        Beta109RngStateSnapshot incoming = shops.CaptureState();
        int baseCall = shops.CallCount;

        Burn(shops, calls.Uncommon - 1, merchantOrdinal, "pre-colorless");
        ModelKey uncommon = shops.NextModelKey(uncommonPool, $"merchant-{merchantOrdinal}:colorless-uncommon");
        Burn(shops, calls.UpgradeCallsOnShops, merchantOrdinal, "uncommon-upgrade");
        double uncommonPrice = shops.NextDouble($"merchant-{merchantOrdinal}:uncommon-price");
        ModelKey rare = shops.NextModelKey(rarePool, $"merchant-{merchantOrdinal}:colorless-rare");
        Burn(shops, calls.UpgradeCallsOnShops, merchantOrdinal, "rare-upgrade");
        double rarePrice = shops.NextDouble($"merchant-{merchantOrdinal}:rare-price");
        Burn(shops, calls.Total - calls.Rare - calls.UpgradeCallsOnShops - 1, merchantOrdinal, "post-colorless");

        if (shops.CallCount - baseCall != calls.Total)
            throw new InvalidOperationException("MerchantShopsContinuationCallCountInvariant");

        return new Beta111NormalMerchantProjection(
            merchantOrdinal,
            uncommon,
            rare,
            incoming,
            shops.CaptureState(),
            baseCall + calls.Uncommon,
            baseCall + calls.Rare)
        { UncommonPriceRoll = uncommonPrice, RarePriceRoll = rarePrice };
    }

    private static void Burn(Beta109WorldRng shops, int count, int ordinal, string stage)
    {
        if (shops.TrySkipUnobservedDoubles(count)) return;
        for (int index = 0; index < count; index++)
            _ = shops.NextDouble($"merchant-{ordinal}:{stage}:{index + 1}");
    }
}
