using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.Merchant;

internal readonly record struct NormalMerchantPotionSlot(ModelKey Key, EffectPotionRarity Rarity, int Cost);
// MerchantInventory._coloredCardTypes, in native shelf order.
internal enum MerchantSaleSlot { FirstAttack, SecondAttack, FirstSkill, SecondSkill, Power }
internal sealed record NormalMerchantPotions(int MerchantOrdinal, IReadOnlyList<NormalMerchantPotionSlot> Slots,
    MerchantSaleSlot? SaleSlot);
internal sealed record NormalMerchantPotionProjection(IReadOnlyList<NormalMerchantPotions> Merchants, string IssueCode);

/// <summary>Three potions before price hooks and, when the full inventory is known to generate, its half-price slot.</summary>
internal static class NormalMerchantPotionProjector
{
    internal const int MerchantCount = Beta111NormalMerchantColorlessSequenceProjector.MerchantCount;
    private static readonly ConditionalWeakTable<IReadOnlyList<NeowEffectPotionSnapshot>, NeowEffectPotionSnapshot[][]> Lanes = new();

    internal static IReadOnlyList<NeowEffectPotionSnapshot>? Stock(RuntimeContextAuthoritySnapshot authority)
    {
        var effects = authority.EffectAuthority;
        if ((effects?.MerchantPotionStock ?? effects?.ObservedMerchantPotionStock) is { } ordered) return ordered;
        // The shipped 0.111 captures predate separate merchant stock. In those
        // vanilla pools no key is repeated and none has a party-only restriction.
        return authority.GameVersion is "0.111.0" or "0.111.1" && authority.IsVanilla &&
            !authority.UsesBestEffortModel && effects?.PotionPoolExact == true ? effects.PotionPool : null;
    }

    internal static NormalMerchantPotionProjection Project(ulong rootHash, RuntimeContextAuthoritySnapshot authority,
        int merchantCount = MerchantCount, bool cardStockKnown = true)
    {
        ulong playerSeed = unchecked(rootHash + (ulong)authority.PlayerSlotIndex);
        var shops = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(playerSeed, "shops"));
        return ProjectShelves(authority, shops, Stock(authority), merchantCount, cardStockKnown);
    }

    internal static bool KnowsCardConsumption(RuntimeContextAuthoritySnapshot authority) =>
        authority.EffectAuthority?.MerchantInitialInventoryShapeExact == true ||
        authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 &&
            authority.EffectAuthority?.MerchantPotionStock is not null;

    internal static NormalMerchantPotionProjection ProjectShelves(RuntimeContextAuthoritySnapshot authority,
        Xoshiro256StarStar shops, IReadOnlyList<NeowEffectPotionSnapshot>? stock,
        int merchantCount = MerchantCount, bool cardStockKnown = true)
    {
        if (merchantCount is < 1 or > Beta111NormalMerchantColorlessSequenceProjector.PreviewMerchantCount) throw new ArgumentOutOfRangeException(nameof(merchantCount));
        if (authority.ProfileId != RuntimeProfileId.Beta111 || authority.PlayerSlotIndex < 0 ||
            authority.PlayerSlotIndex >= authority.PlayersCount) return new([], "MerchantPotionSeatUnavailable");
        if (stock is null) return new([], "MerchantPotionPoolUnobserved");
        bool modern = authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        bool cards = cardStockKnown && KnowsCardConsumption(authority);
        var calls = Beta111NormalMerchantShopsContinuation.For(modern);
        var merchants = new List<NormalMerchantPotions>(merchantCount);
        for (int ordinal = 1; ordinal <= merchantCount; ordinal++)
        {
            // 0.113 rolls potions before any cards. Legacy starts with cards.
            if (!cards && (!modern || ordinal > 1)) return new(merchants, $"MerchantInventoryShapeUnobserved:{ordinal}");
            int start = shops.CallCount;
            // Legacy chooses before generating cards. Modern Setup chooses after
            // all seven cards. Rarity changes names and prices, never the number
            // of draws per filled slot. A failed inventory yields no sale.
            MerchantSaleSlot? sale = modern ? null : calls.DrawSale(shops, start);
            shops.Advance(calls.FirstPotion - 1 - (shops.CallCount - start));
            var slots = new NormalMerchantPotionSlot[3];
            if (Draw(stock, shops, ordinal, slots) is { } issue) return new(merchants, issue);
            for (int i = 0; i < slots.Length; i++)
                slots[i] = slots[i] with { Cost = Price(slots[i].Rarity, shops) };
            if (modern && cards) sale = calls.DrawSale(shops, start);
            merchants.Add(new(ordinal, slots, sale));
            shops.Advance(calls.Total - (shops.CallCount - start));
        }
        return new(merchants, string.Empty);
    }

    internal static int Price(EffectPotionRarity rarity, Xoshiro256StarStar shops)
    {
        int cost = rarity switch { EffectPotionRarity.Rare => 100, EffectPotionRarity.Uncommon => 75, _ => 50 };
        return (int)MathF.Round(cost * (float)(shops.NextDouble() * (1.05f - .95f) + .95f));
    }

    // PotionFactory starts a fresh ordered list every visit. Keep repeated
    // entries and skip only the first remaining copy of each selected model.
    internal static string? Draw(IReadOnlyList<NeowEffectPotionSnapshot> stock, Xoshiro256StarStar rng, int ordinal,
        Span<NormalMerchantPotionSlot> slots)
    {
        var lanes = Lanes.GetValue(stock, static pool => [
            pool.Where(p => p.Rarity == EffectPotionRarity.Common).ToArray(),
            pool.Where(p => p.Rarity == EffectPotionRarity.Uncommon).ToArray(),
            pool.Where(p => p.Rarity == EffectPotionRarity.Rare).ToArray()
        ]);
        for (int i = 0; i < slots.Length; i++)
        {
            var rarity = PotionRarityRules.Evaluate(rng.NextFloat());
            var lane = lanes[(int)rarity];
            ModelKey? first = i > 0 && slots[0].Rarity == rarity ? slots[0].Key : null;
            ModelKey? second = i > 1 && slots[1].Rarity == rarity ? slots[1].Key : null;
            int remaining = lane.Length - (first.HasValue ? 1 : 0) - (second.HasValue ? 1 : 0);
            if (remaining == 0) return $"MerchantPotionStockExhausted:{ordinal}:{i + 1}:{rarity}";
            int rank = rng.NextInt(remaining);
            foreach (var item in lane)
            {
                if (first == item.PotionKey) { first = null; continue; }
                if (second == item.PotionKey) { second = null; continue; }
                if (rank-- != 0) continue;
                if (!item.MerchantCloneRuleExact) return $"MerchantPotionCloneRuleUnobserved:{ordinal}:{i + 1}:{item.PotionKey}";
                slots[i] = new(item.PotionKey, rarity, 0);
                break;
            }
        }
        return null;
    }
}
