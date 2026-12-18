using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private readonly Button _simpleMode = new() { Name = "FilterSimple" };
    private readonly Button _professionalMode = new() { Name = "FilterPro" };
    private bool Professional => _persistence!.ProfessionalInterface;

    private Control BuildModeSwitch()
    {
        var modes = new HBoxContainer { Name = "InterfaceMode", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        modes.AddThemeConstantOverride("separation", 0);
        var group = new ButtonGroup();
        foreach (var button in new[] { _simpleMode, _professionalMode })
        {
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.CustomMinimumSize = new(60, 36);
            button.AddThemeFontSizeOverride("font_size", 16);
            button.Pressed += () => SwitchInterface(button == _professionalMode);
            modes.AddChild(button);
        }
        return modes;
    }

    private void RefreshModeButtons()
    {
        var text = JsonUiTextProvider.CreateUi13(_languageCode);
        foreach (var button in new[] { _simpleMode, _professionalMode })
        {
            bool pro = button == _professionalMode;
            button.Text = text.Get(pro ? "shell.mode.professional" : "shell.mode.simple");
            bool selected = Professional == pro;
            button.SetPressedNoSignal(selected);
            _palette.ApplyButton(button);
            _palette.SetModeActive(button, selected, horizontalPadding: 11);
            MainPanelTheme.SetColor(button, "font_color", selected ? _palette.Text : _palette.Secondary);
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                var style = (StyleBoxFlat)button.GetThemeStylebox(state);
                style.ContentMarginTop = style.ContentMarginBottom = 4;
                if (pro) style.CornerRadiusTopLeft = style.CornerRadiusBottomLeft = 0;
                else style.CornerRadiusTopRight = style.CornerRadiusBottomRight = 0;
            }
        }
    }

    private void SwitchInterface(bool professional, bool fromIntro = false)
    {
        bool changed = professional != Professional;
        _persistence!.SetProfessionalInterface(professional, fromIntro);
        if (!changed) return;
        RefreshModeButtons();
        _references?.RefreshInterface();
        RefreshStatus();
    }
}
