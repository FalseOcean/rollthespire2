using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    // Only RT2's displayed, pre-discount prices participate. Two offers of the
    // same item are separate choices, even at the same shop.
    private enum PriceSlot { Left, Middle, Right, UncommonCard, RareCard, Potion1, Potion2, Potion3 }
    private readonly record struct ShopPick(int Shop, PriceSlot Slot, ModelKey Item, int Gold);
    private readonly HashSet<ShopPick> _markedPrices = [];
    private (StyleBoxEmpty Plain, StyleBoxFlat Hover, StyleBoxFlat Active, StyleBoxFlat Focus)? _priceStyles;

    private sealed record PricedShop(int Number, VBoxContainer Body, Action Refresh, HashSet<ShopPick> Previous);

    private PricedShop ShopColumn(Control grid, int ordinal, bool upcoming, MerchantSaleSlot? saleSlot)
    {
        var column = WCard(grid, "", compact: true);
        column.Name = "ShopPreview" + ordinal;
        column.AddThemeConstantOverride("separation", 5);
        string title = _uiText!.Format(upcoming ? "predictor.shop_upcoming_number" : "predictor.shop_number", ordinal);
        string shortTitle = upcoming ? _uiText.Format("predictor.shop_subtotal.upcoming", ordinal) : title;
        var heading = WLabel(title, true, 17);
        heading.Name = "ShopHeading";
        heading.VerticalAlignment = VerticalAlignment.Center;
        heading.CustomMinimumSize = new(0, heading.GetThemeFont("font").GetHeight(17));
        heading.Modulate = _palette.Color(_palette.Selected);
        var header = new HBoxContainer();
        header.AddChild(heading);
        if (saleSlot is { } slot)
        {
            var sale = WNote(Text("predictor.shop_sale." + slot));
            sale.Name = "ShopSaleSlot";
            // The sale is a short caption, not half of the shelf. Leave all
            // remaining width to the subtotal so marking a price keeps its row.
            sale.AutowrapMode = TextServer.AutowrapMode.Off;
            sale.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
            sale.HorizontalAlignment = HorizontalAlignment.Right;
            sale.VerticalAlignment = VerticalAlignment.Center;
            header.AddChild(sale);
        }
        column.AddChild(header);

        // Live panes are rebuilt on each visit. Restore only slots whose item
        // and quote still agree. A missing offer or unknown price drops out.
        var previous = _markedPrices.Where(p => p.Shop == ordinal).ToHashSet();
        _markedPrices.ExceptWith(previous);
        column.VisibilityChanged += () => { if (column.IsVisibleInTree()) Refresh(); };
        Refresh();
        return new(ordinal, column, Refresh, previous);

        void Refresh()
        {
            int count = 0;
            long total = 0;
            foreach (var pick in _markedPrices)
            {
                if (pick.Shop != ordinal) continue;
                count++;
                total += pick.Gold;
            }
            heading.AddThemeFontSizeOverride("font_size", count == 0 ? 17 : 15);
            heading.Text = count == 0 ? title : _uiText!.Format("predictor.shop_subtotal", shortTitle, count, total);
        }
    }

    private Control ShopPriceTag(PricedShop shop, PriceSlot slot, ModelKey item, string displayName,
        int? gold, bool centered = false)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        const string iconPath = "res://images/packed/sprite_fonts/gold_icon.png";
        string description = gold is int amount ? _uiText!.Format("predictor.shop_relics.gold", amount)
            : Text("predictor.shop_relics.unknown_price");
        if (gold.HasValue && _shopGoldIcon is null && ResourceLoader.Exists(iconPath))
            _shopGoldIcon = GD.Load<Texture2D>(iconPath);
        string priceText = description;
        if (gold is int value && _shopGoldIcon is not null)
        {
            priceText = value.ToString();
            row.AddChild(new TextureRect { Texture = _shopGoldIcon, CustomMinimumSize = new Vector2(15, 15),
                Modulate = _palette.Color(_palette.Selected).Lightened(.18f),
                SizeFlagsVertical = SizeFlags.ShrinkCenter, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
        }
        var label = WLabel(priceText, fontSize: 15);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.AccessibilityName = description;
        label.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        row.AddChild(label);
        if (gold is not int price)
        {
            if (!centered) row.Alignment = BoxContainer.AlignmentMode.Begin;
            return row;
        }
        label.AddThemeColorOverride("font_color", _palette.Color(_palette.Selected).Lerp(_palette.Color(_palette.Text), .5f));
        var pick = new ShopPick(shop.Number, slot, item, price);
        bool selected = shop.Previous.Contains(pick);
        if (selected) { _markedPrices.Add(pick); shop.Refresh(); }

        var check = _palette.Label(selected ? "✓" : "+", 14, true);
        check.CustomMinimumSize = new Vector2(14, 0);
        check.HorizontalAlignment = HorizontalAlignment.Center;
        check.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(check);

        // Keep the native price label and coin readable over a keyboard-accessible
        // toggle. The surrounding inventory tile still owns its hover preview.
        var tag = new Button
        {
            Name = "ShopPrice" + slot, ToggleMode = true, ButtonPressed = selected,
            FocusMode = FocusModeEnum.All, MouseFilter = MouseFilterEnum.Pass,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            AccessibilityName = $"{displayName} · {description}",
            CustomMinimumSize = new Vector2(72, 22)
        };
        tag.AddThemeFontSizeOverride("font_size", 1);
        var (plain, hover, active, focus) = _priceStyles ??= (new StyleBoxEmpty(), TagBox(_palette.Hover, 0),
            TagBox(_palette.SelectedSurface, 1), TagBox(_palette.Canvas, 1, focus: true));
        tag.AddThemeStyleboxOverride("normal", plain);
        tag.AddThemeStyleboxOverride("hover", hover);
        tag.AddThemeStyleboxOverride("pressed", active);
        tag.AddThemeStyleboxOverride("hover_pressed", active);
        tag.AddThemeStyleboxOverride("focus", focus);
        tag.FocusEntered += () =>
        {
            if (!_reportScroll.GetGlobalRect().Encloses(tag.GetGlobalRect())) _reportScroll.EnsureControlVisible(tag);
        };
        var layer = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = centered ? SizeFlags.ShrinkCenter : SizeFlags.ShrinkBegin };
        layer.AddThemeStyleboxOverride("panel", plain);
        layer.AddChild(tag);
        layer.AddChild(row);
        tag.Toggled += on =>
        {
            if (on) _markedPrices.Add(pick);
            else _markedPrices.Remove(pick);
            check.Text = on ? "✓" : "+";
            shop.Refresh();
        };
        return layer;

        StyleBoxFlat TagBox(string color, int width, bool focus = false)
        {
            var box = _palette.Box(color, focus ? _palette.Text : _palette.Selected, width);
            box.ContentMarginLeft = box.ContentMarginRight = box.ContentMarginTop = box.ContentMarginBottom = 0;
            box.DrawCenter = !focus;
            return box;
        }
    }
}
