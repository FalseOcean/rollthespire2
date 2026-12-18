using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private ColorRect? _modeIntro;
    internal Button? IntroFocus { get; private set; }

    // Only a visible menu opening should offer this choice. Creating a hidden
    // shell, viewing a live run or reading the release notes doesn't count.
    private void ShowModeIntro()
    {
        if (_modeIntro is not null || _liveRun is not null || _persistence!.Preferences.SearchModeIntroSeen) return;
        var text = JsonUiTextProvider.CreateUi13(_languageCode);
        _modeIntro = new ColorRect
        {
            Name = "SearchModeIntro", Color = new Color(0.01f, 0.025f, 0.055f, .72f),
            MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false
        };
        AddChild(_modeIntro);
        _modeIntro.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _modeIntro.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = _palette.InformationPanel(32, 26);
        center.AddChild(panel);
        var body = new VBoxContainer { CustomMinimumSize = new(648, 0) };
        panel.AddChild(body);
        body.AddThemeConstantOverride("separation", 14);

        Label Caption(string key, int size, bool heading = false)
        {
            var label = _palette.Label(text.Get("shell.intro." + key), size, !heading, heading);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            return label;
        }

        body.AddChild(Caption("title", 28, true));
        body.AddChild(Caption("switch", 18));
        var choices = new HBoxContainer();
        choices.AddThemeConstantOverride("separation", 20);
        body.AddChild(choices);
        Button Choice(bool pro)
        {
            string key = pro ? "pro" : "simple";
            var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 10);
            choices.AddChild(column);
            var button = _palette.Button(text.Get("shell.intro." + key), primary: true, selected: pro == Professional, inset: true);
            button.Name = pro ? "ChoosePro" : "ChooseSimple";
            button.Pressed += () => FinishModeIntro(pro);
            column.AddChild(button);
            var detail = Caption(key + "_detail", 17);
            button.AccessibilityDescription = detail.Text;
            column.AddChild(detail);
            return button;
        }
        var simple = Choice(false);
        var professional = Choice(true);
        foreach (var button in new[] { simple, professional })
        {
            var other = button.GetPathTo(button == simple ? professional : simple);
            button.FocusNext = button.FocusPrevious = button.FocusNeighborLeft = button.FocusNeighborRight = other;
            button.FocusNeighborTop = button.FocusNeighborBottom = button.GetPathTo(button);
            button.FocusEntered += () => IntroFocus = button;
            button.GuiInput += input =>
            {
                if (input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Tab or Key.Left or Key.Right }) return;
                button.AcceptEvent();
                (button == simple ? professional : simple).GrabFocus();
            };
        }

        body.AddChild(new WorkspaceDivider { CustomMinimumSize = new(0, 1), Color = _palette.Color(_palette.Line) });
        var footer = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        body.AddChild(footer);
        if (Rt2Artwork.Header is { } mark)
            footer.AddChild(new TextureRect
            {
                Texture = mark, CustomMinimumSize = new(30, 32), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore
            });
        var notes = Caption("notes", 17);
        notes.AutowrapMode = TextServer.AutowrapMode.Off;
        notes.VerticalAlignment = VerticalAlignment.Center;
        MainPanelTheme.SetColor(notes, "font_color", _palette.Active);
        footer.AddChild(notes);
        IntroFocus = Professional ? professional : simple;
        if (IntroFocus.IsVisibleInTree()) IntroFocus.GrabFocus();
    }

    private void FinishModeIntro(bool professional)
    {
        if (_modeIntro is null) return;
        RemoveModeIntro();
        SwitchInterface(professional, fromIntro: true);
        (professional ? _professionalMode : _simpleMode).GrabFocus();
        BeginNotesReminder();
    }

    private void RemoveModeIntro()
    {
        IntroFocus = null;
        _modeIntro?.Hide();
        _modeIntro?.QueueFree();
        _modeIntro = null;
    }
}
