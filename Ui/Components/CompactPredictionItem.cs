using Godot;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

/// <summary>
/// Compact rendering of one already-presented effect item. It does not infer
/// content kind, icon identity, selection policy, or precision.
/// </summary>
internal sealed partial class CompactPredictionItem : PanelContainer
{
    public CompactPredictionItem(
        PredictedEffectItemViewModel item,
        IGameIconResolver icons,
        string missingIconTooltip,
        bool showFullText)
    {
        SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        CustomMinimumSize = new Vector2(150f, 44f);
        MainPanelTheme.ApplyPanel(this, Ui1SurfaceRole.Input, 3f, 1, 6f);

        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);

        string visibleText = showFullText ? item.DisplayText : item.CompactDisplayText;
        if (item.TargetContent is { } targetContent)
        {
            IconDescriptor descriptor = icons.Resolve(
                targetContent.ModelKey,
                targetContent.ContentKind,
                IconVariant.Small);
            var icon = new IconWithLabel(34f, Ui1TextRole.Meta, WorkspacePalette.MainPanel)
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            icon.Bind(descriptor, visibleText, string.Empty, missingIconTooltip);
            string detail = item.Tooltip == visibleText ? string.Empty : item.Tooltip;
            if (descriptor.IsMissing)
                detail = detail.Length == 0 ? missingIconTooltip : detail + "\n" + missingIconTooltip;
            SearchTooltip.Set(icon, detail);
            row.AddChild(icon);
        }
        else
        {
            Label text = MainPanelTheme.Label(visibleText, Ui1TextRole.Meta, true);
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(text);
        }

        if (item.Precision != PredictionPrecision.Exact)
        {
            Label precision = MainPanelTheme.Label(
                item.PrecisionLabel,
                Ui1TextRole.Meta);
            precision.HorizontalAlignment = HorizontalAlignment.Right;
            precision.AddThemeColorOverride("font_color", PrecisionColor(item.Precision));
            row.AddChild(precision);
        }

        AddChild(row);
    }

    private static Color PrecisionColor(PredictionPrecision precision) => precision switch
    {
        PredictionPrecision.Exact => MainPanelTheme.Palette.Success,
        PredictionPrecision.Partial => MainPanelTheme.Palette.Partial,
        PredictionPrecision.Unsupported => MainPanelTheme.Palette.Unsupported,
        PredictionPrecision.Unknown => MainPanelTheme.Palette.Unknown,
        _ => MainPanelTheme.Palette.TextSecondary
    };
}
