using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class ShopSearchEditor
{
    private bool SupportsOrdinaryRelics =>
        RuntimeVersionCompatibility.Resolve(_runtime.Detection.DisplayVersion).SemanticProfileId == RngSemanticProfileId.Modern113;

    internal static string DescribeOrdinaryRelic(MerchantRelicCondition condition, IUiTextProvider text,
        IGameContentNameResolver names) => DescribeWindow(condition.FirstMerchant, condition.LastMerchant, text) +
        " · " + names.Resolve(condition.TargetRelicKey, GameContentKind.Relic);

    internal static string DescribePotion(MerchantPotionCondition condition, IUiTextProvider text,
        IGameContentNameResolver names) => DescribeWindow(condition.FirstMerchant, condition.LastMerchant, text) +
        " · " + names.Resolve(condition.TargetPotionKey, GameContentKind.Potion);

    private static string DescribeWindow(int first, int last, IUiTextProvider text) => first == last
        ? text.Format("query.shop.column.shop", first) : text.Format("query.shop.ordinary.range", first, last);

    private const int MaximumOrdinaryShops = 3;

    private float RenderOrdinaryShelf(Control content, float top, float width)
    {
        var draft = _draft;
        var targets = draft.OrdinaryShelf;
        int shops = draft.OrdinaryShopCount;
        const int slots = 2;
        void SetCount(int value)
        {
            draft.OrdinaryShopCount = value;
            Render();
        }
        Text(content, _text.Get("query.shop.ordinary.title"), 16, top + 4, 196, _wideText ? 18 : 20);
        Text(content, _text.Get("query.shop.ordinary.first_shops"), 212, top + 4, 110, 17, true);
        var decrease = Button(content, "−", 326, top, 38, () => SetCount(shops - 1), false, 36);
        decrease.Name = "OrdinaryShelfDecrease";
        decrease.AccessibilityName = _text.Get("query.shop.range.decrease");
        decrease.Disabled = shops == 1 || targets.Count > (shops - 1) * slots;
        var count = Text(content, shops.ToString(), 372, top + 4, 34, 20);
        count.HorizontalAlignment = HorizontalAlignment.Center;
        var increase = Button(content, "+", 418, top, 38, () => SetCount(shops + 1), false, 36);
        increase.Name = "OrdinaryShelfIncrease";
        increase.AccessibilityName = _text.Get("query.shop.range.increase");
        increase.Disabled = shops >= MaximumOrdinaryShops;

        top += 48;
        const float tileWidth = WorkspaceResultTile.TileWidth;
        const float stride = tileWidth + 12;
        const float rowHeight = WorkspaceResultTile.CompactHeight + 8;
        int columns = Math.Max(1, (int)((width - 32 + 12) / stride));
        Vector2 At(int index) => new(16 + index % columns * stride, top + index / columns * rowHeight);
        for (int index = 0; index < targets.Count; index++)
        {
            int slot = index;
            var tile = new WorkspaceResultTile(_p, _icons, _names, _text, targets[slot], GameContentKind.Relic,
                () => PickOrdinaryRelic(slot), () => { targets.RemoveAt(slot); Render(); },
                compact: true, compactWidth: tileWidth) { Position = At(slot) };
            content.AddChild(tile);
        }
        int tiles = targets.Count;
        if (tiles < shops * slots)
        {
            var pos = At(tiles++);
            var add = Button(content, _text.Get("query.shop.ordinary.add"), pos.X, pos.Y, tileWidth,
                () => PickOrdinaryRelic(null), false, WorkspaceResultTile.CompactHeight);
            add.Name = "AddOrdinaryShopRelic";
            add.AddThemeFontSizeOverride("font_size", 15);
            add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
            add.Disabled = !SupportsOrdinaryRelics || draft.Relics?.OrdinaryShopCandidates.Count is not > 0;
        }
        top += ((tiles + columns - 1) / columns) * rowHeight;

        foreach (var saved in draft.OtherShopWindows)
            top = SavedTile(content, top, width, saved.TargetRelicKey, GameContentKind.Relic,
                DescribeOrdinaryRelic(saved, _text, _names), () => draft.OtherShopWindows.Remove(saved));
        return top + 8;
    }

    // Existing requests still apply with their original visit ranges, even in a mixed party.
    private float RenderSavedPotions(Control content, float top, float width)
    {
        Text(content, _text.Get("query.shop.potions.title"), 16, top, width - 32, 18);
        top += 36;
        foreach (var saved in _draft.SavedPotions)
            top = SavedTile(content, top, width, saved.TargetPotionKey, GameContentKind.Potion,
                DescribePotion(saved, _text, _names), () => _draft.SavedPotions.Remove(saved));
        if (_draft.PotionCatalog is not { Count: > 0 } && string.IsNullOrEmpty(_draft.Problem))
        {
            Text(content, _text.Get("query.shop.potions.unknown"), 16, top, width - 32, 16, true);
            top += 36;
        }
        return top + 8;
    }

    private float SavedTile(Control content, float top, float width, ModelKey key, GameContentKind kind,
        string label, Action remove)
    {
        content.AddChild(new WorkspaceResultTile(_p, _icons, _names, _text, key,
            kind, null, () => { remove(); Render(); },
            compact: true, compactWidth: width - 32, displayNameOverride: label) { Position = new(16, top) });
        return top + WorkspaceResultTile.CompactHeight + 8;
    }

    private void PickOrdinaryRelic(int? slot)
    {
        if (!SupportsOrdinaryRelics || _draft.Relics is not { } catalog) return;
        var targets = _draft.OrdinaryShelf;
        var candidates = catalog.OrdinaryShopCandidates
            .Where(AllowsBagRelic)
            .Where(key => !targets.Contains(key) || (slot is int i && targets[i] == key)).ToArray();
        _picker.Open(new(candidates, key =>
        {
            if (slot is int i) targets[i] = key;
            else targets.Add(key);
            Render();
        }, _names, _text, _icons, key => catalog.Categories.GetValueOrDefault(key).ToString(), Players: _players));
    }
    internal Func<ModelKey, bool> AllowsBagRelic { get; set; } = _ => true;
}
