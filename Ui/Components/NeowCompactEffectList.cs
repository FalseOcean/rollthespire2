using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

/// <summary>
/// Player-facing compact rendering of already-structured Neow effect facts.
/// Results are grouped by player-readable result type while preserving the source
/// predictor's group/order semantics. Kaleidoscope can explicitly expose its two
/// real offer groups without falling back to report/debug narration.
/// </summary>
internal sealed partial class NeowCompactEffectList : VBoxContainer
{
    private readonly IGameIconResolver _icons;
    private readonly string _groupShortFormat;
    private const float IconSize = 26;

    public NeowCompactEffectList(IGameIconResolver icons, string groupShortFormat)
    {
        _icons = icons;
        _groupShortFormat = groupShortFormat;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddThemeConstantOverride("separation", 2);
    }

    public void Bind(IReadOnlyList<PredictedEffectGroupViewModel> groups, string missingIconTooltip)
    {
        // Lost Coffer offers one card choice and a separate potion. Put the
        // potion at the end of the row, outside the wrapping group of cards.
        // Match the actual grants so this also works for a scoped Bones pickup.
        bool withPotion = groups is [var cards, { OrderedItems: [{ ContentKind: GameContentKind.Potion, TargetContent: not null }] }] &&
            cards.OrderedItems.Count is > 0 and <= 4 &&
            cards.OrderedItems.All(item => item.ContentKind == GameContentKind.Card && item.TargetContent is not null);
        bool twoOffers = groups.Count == 2 && groups.All(g => g.OrderedItems.Count == 3 &&
            g.OrderedItems.All(item => item.ContentKind == GameContentKind.Card && item.TargetContent is not null));
        int index = 0;
        foreach (var group in groups)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            index++;
            if (!twoOffers && groups.Count > 1 && groups.Any(g => g.OrderedItems[0].ContentKind == group.OrderedItems[0].ContentKind && g != group))
            {
                string caption = string.IsNullOrWhiteSpace(group.DisplayLabel) ||
                    group.GroupId.StartsWith("kaleidoscope-group-", StringComparison.Ordinal)
                    ? string.Format(_groupShortFormat, index) : group.DisplayLabel;
                var label = MainPanelTheme.Label(caption, Ui1TextRole.Muted, wrap: false);
                label.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                row.AddChild(label);
            }
            var lines = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            lines.AddThemeConstantOverride("separation", 2);
            row.AddChild(lines);
            foreach (var chunk in group.OrderedItems.OrderBy(item => item.ItemOrder).Chunk(4))
            {
                var items = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                items.AddThemeConstantOverride("h_separation", 16);
                items.AddThemeConstantOverride("v_separation", 2);
                foreach (var item in chunk)
                {
                    var entry = BuildItem(item, missingIconTooltip);
                    if (chunk.Length > 1 && item.TargetContent is not null)
                        entry.SizeFlagsHorizontal = SizeFlags.Expand | SizeFlags.ShrinkCenter;
                    items.AddChild(entry);
                }
                lines.AddChild(items);
            }
            if (withPotion)
            {
                var potion = BuildItem(groups[1].OrderedItems[0], missingIconTooltip);
                potion.Name = "OpeningRewardPotion";
                row.AddChild(potion);
                AddChild(row);
                return;
            }
            AddChild(row);
        }
    }

    private Control BuildItem(PredictedEffectItemViewModel item, string missingIconTooltip)
    {
        string visibleText = string.IsNullOrWhiteSpace(item.CompactDisplayText)
            ? item.DisplayText
            : item.CompactDisplayText;

        if (item.TargetContent is { } target)
        {
            return BuildAnchoredContentIdentity(target, visibleText, missingIconTooltip);
        }

        // Text-only predicted facts are atomic. The parent typed row owns layout;
        // proprietary/game object names are never character-wrapped here.
        Label text = MainPanelTheme.Label(visibleText, Ui1TextRole.Body, wrap: false);
        text.CustomMinimumSize = new Vector2(0f, IconSize);
        text.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        text.MouseFilter = Control.MouseFilterEnum.Ignore;
        return text;
    }

    private Control BuildAnchoredContentIdentity(
        GameContentDisplayViewModel target,
        string visibleText,
        string missingIconTooltip)
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            SizeFlagsStretchRatio = 1f,
            Alignment = BoxContainer.AlignmentMode.Begin
        };
        row.AddThemeConstantOverride("separation", 6);

        IconDescriptor descriptor = _icons.Resolve(target.ModelKey, target.ContentKind, IconVariant.Small);
        var iconHost = new Control
        {
            CustomMinimumSize = new Vector2(IconSize, IconSize),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var texture = new TextureRect
        {
            Texture = descriptor.Texture,
            Visible = !descriptor.IsMissing && descriptor.Texture is not null,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        texture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        texture.OffsetLeft = 3f;
        texture.OffsetTop = 3f;
        texture.OffsetRight = -3f;
        texture.OffsetBottom = -3f;

        Label missing = MainPanelTheme.Label(texture.Visible ? string.Empty : "?", Ui1TextRole.Muted, wrap: false);
        missing.HorizontalAlignment = HorizontalAlignment.Center;
        missing.VerticalAlignment = VerticalAlignment.Center;
        missing.MouseFilter = Control.MouseFilterEnum.Ignore;
        missing.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        iconHost.AddChild(texture);
        iconHost.AddChild(missing);

        UiTooltip.BindItem(row, target.ModelKey, target.ContentKind, target.DisplayName,
            texture.Visible ? string.Empty : missingIconTooltip);

        Label name = MainPanelTheme.Label(visibleText, Ui1TextRole.Body, wrap: false);
        name.CustomMinimumSize = new Vector2(0f, IconSize);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(iconHost);
        row.AddChild(name);
        return row;
    }

}
