using Godot;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private NormalMerchantPotionProjection? ProjectShopPotionsAndSale(IRunState? run) =>
        ObservePreview(run is null ? "ShopPotions" : "LiveShopPotions", () =>
        {
            var authority = LastRequest!.Authority;
            var custom = run is null ? OpeningConfiguration :
                new CustomRunSearchConfig("Standard", _liveRunPremises!.Modifiers.Select(m =>
                    new CustomRunModifier(m.Key.Entry, m.Character?.Entry)).ToArray());
            bool cards = CustomWorldRules.HasMerchantCardStock(custom, authority);
            if (run is not null) return LiveMerchantStock.ProjectPotions(run, authority, cards, ShopPreviewCount);
            return TryGetProjectionRoot(out ulong root)
                ? NormalMerchantPotionProjector.Project(root, authority, ShopPreviewCount, cardStockKnown: cards) : null;
        });

    private void ShowShopPotionIssues(Node parent, NormalMerchantPotionProjection? projection)
    {
        if (projection?.Merchants.Count != ShopPreviewCount)
        {
            string reason = projection?.IssueCode.Split(':', 2)[0] switch
            {
                "MerchantPotionPoolUnobserved" => "pool",
                "MerchantPotionStockExhausted" => "stock",
                "MerchantPotionCloneRuleUnobserved" => "rule",
                _ => "inventory"
            };
            parent.AddChild(WNote(Text("predictor.shop_potions.issue." + reason)));
        }
    }

    private void AddShopPotions(HBoxContainer inventory, PricedShop shelf, NormalMerchantPotions? shop)
    {
        var column = WColumn();
        column.Name = "ShopPotions";
        column.AddThemeConstantOverride("separation", 4);
        inventory.AddChild(column);
        if (shop is null)
        {
            column.AddChild(WNote(Text("predictor.unavailable")));
            return;
        }
        for (int slot = 0; slot < shop.Slots.Count; slot++)
        {
            var potion = shop.Slots[slot];
            string name = _contentNames!.Resolve(potion.Key, GameContentKind.Potion);
            var price = ShopPriceTag(shelf, PriceSlot.Potion1 + slot, potion.Key, name, potion.Cost);
            column.AddChild(WInventoryTile(potion.Key, GameContentKind.Potion, name, null, price));
        }
    }
}
