using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunOperations;

internal static class CombatPotionDropTip
{
    internal static MarginContainer Create(CombatPotionDrops drops, RoomType? room, Texture2D monsterBadge, Texture2D eliteBadge)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        var ignore = Control.MouseFilterEnum.Ignore;
        var panel = new MarginContainer { Name = "Rt2DropTip", ZIndex = 100, MouseFilter = ignore };
        panel.AddChild(NativeNightSurface.Backdrop());
        var padding = new MarginContainer { MouseFilter = ignore };
        padding.AddThemeConstantOverride("margin_left", 18);
        padding.AddThemeConstantOverride("margin_right", 18);
        padding.AddThemeConstantOverride("margin_top", 12);
        padding.AddThemeConstantOverride("margin_bottom", 14);
        panel.AddChild(padding);
        var column = new VBoxContainer { MouseFilter = ignore };
        padding.AddChild(column);
        var heading = Label(text.Get(room == null ? "operation.dropTip.next" : "operation.dropTip.current"), 22);
        heading.AddThemeFontOverride("font", MainPanelTheme.Medium);
        heading.AddThemeColorOverride("font_color", new Color("e9cf8d"));
        column.AddChild(heading);
        if (room == null || room == RoomType.Monster) Row(monsterBadge, "operation.dropTip.normal", drops.Monster);
        if (room == null || room == RoomType.Elite) Row(eliteBadge, "operation.dropTip.elite", drops.Elite);
        if (room == null || room == RoomType.Boss) Row(monsterBadge, "operation.dropTip.boss", drops.Boss);
        column.AddChild(Label(text.Get("operation.dropTip.note"), 16));
        return panel;

        void Row(Texture2D badge, string key, PotionModel? potion)
        {
            var line = new HBoxContainer { MouseFilter = ignore };
            line.AddThemeConstantOverride("separation", 8);
            line.AddChild(new TextureRect { Texture = badge, CustomMinimumSize = new(24, 22),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = ignore });
            line.AddChild(Label(text.Format(key, potion?.Title.GetFormattedText() ?? text.Get("operation.dropTip.none")), 19));
            column.AddChild(line);
        }
    }

    private static Label Label(string value, int size)
    {
        var label = new Label { Text = value, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", MainPanelTheme.Regular);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }
}
