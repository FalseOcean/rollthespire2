using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.Shell;

internal static class InRunLauncherNotice
{
    internal static void Show(Button entry, string key)
    {
        Clear(entry);
        var label = new Label
        {
            Name = "OpenFailure", Text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode).Get(key),
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 5);
        entry.AddChild(label);
        float width = Math.Min(300, entry.GetViewportRect().Size.X / (2 * entry.Scale.X) - 8);
        label.Size = new(width, 0);
        label.Position = new(entry.GlobalPosition.X > entry.GetViewportRect().Size.X / 2 ? -width - 6 : entry.Size.X + 6, 0);
    }

    internal static void Clear(Button entry)
    {
        if (entry.GetNodeOrNull<Label>("OpenFailure") is not { } label) return;
        entry.RemoveChild(label);
        label.QueueFree();
    }
}
