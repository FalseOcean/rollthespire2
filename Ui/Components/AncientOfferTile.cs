using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class AncientOfferTile : Button
{
    private Label? _arrow;

    internal static AncientOfferTile Create(IGameIconResolver icons, ModelKey key, string name, string summary,
        bool selected, bool? expanded, string missingIcon = "", Action? toggleDetails = null, Control? identitySummary = null, string? previewCaption = null)
    {
        var palette = WorkspacePalette.MainPanel;
        var button = new AncientOfferTile
        {
            AccessibilityName = name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, summary.Length == 0 && identitySummary is null ? 46 : 70)
        };
        palette.ApplyButton(button, selected: selected);
        palette.ApplyCandidateSurface(button, selected);
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        button.AddChild(column);
        column.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        column.OffsetLeft = 9; column.OffsetRight = -9;
        column.AddThemeConstantOverride("separation", 1);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 6);
        column.AddChild(row);
        var icon = icons.Resolve(key, GameContentKind.Relic, IconVariant.Small);
        row.AddChild(new TextureRect { Texture = icon.Texture, CustomMinimumSize = new Vector2(32, 32),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore });
        row.AddChild(Caption(name, 17));
        if (previewCaption is not null)
        {
            var preview = palette.Label(previewCaption, 14, true);
            preview.Name = "OpeningPreviewOnly";
            preview.MouseFilter = Control.MouseFilterEnum.Ignore;
            preview.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(preview);
        }
        if (toggleDetails is not null)
        {
            // In multiplayer the tile also commits an opening for shared chests.
            // Give its arrow a separate target so inspection never commits a pickup.
            var toggle = new Button { Name = "Disclosure", Text = expanded == true ? "▴" : "▾",
                Flat = true, CustomMinimumSize = new Vector2(38, 36) };
            toggle.Pressed += toggleDetails;
            row.AddChild(toggle);
        }
        else if (expanded.HasValue)
        {
            var arrow = Caption(expanded.Value ? "▴" : "▾", 15);
            arrow.Name = "Disclosure";
            arrow.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            arrow.CustomMinimumSize = new Vector2(16, 0);
            row.AddChild(arrow);
            button._arrow = arrow;
        }
        if (identitySummary is not null) column.AddChild(identitySummary);
        else if (summary.Length > 0)
        {
            var result = Caption(summary, 15);
            result.Name = "OfferSummary";
            result.AddThemeColorOverride("font_color", palette.Color(palette.Selected));
            column.AddChild(result);
        }
        UiTooltip.BindItem(button, key, GameContentKind.Relic, name, icon.IsMissing ? missingIcon : "");
        return button;

        Label Caption(string text, int size)
        {
            var label = palette.Label(text, size);
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            return label;
        }
    }

    internal void SetDisclosure(bool expanded)
    {
        if (_arrow is not null) _arrow.Text = expanded ? "▴" : "▾";
    }
}
