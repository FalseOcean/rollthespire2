using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private Control? _firstSearchEnvironmentChoice;

    private void PresentFirstSearchEnvironmentChoice()
    {
        if (_persistence is not { HasChosenSearchEnvironment: false } workspace || _firstSearchEnvironmentChoice is not null)
            return;

        var text = JsonUiTextProvider.CreateUi13(_languageCode);
        var modal = new ColorRect
        {
            Name = "FirstSearchEnvironment",
            Color = new Color(0f, 0f, 0f, 0.7f),
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = UiZLayers.ConfirmationModal
        };
        _firstSearchEnvironmentChoice = modal;
        AddChild(modal);
        modal.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        modal.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer { CustomMinimumSize = new(640, 0) };
        MainPanelTheme.ApplyPanel(panel, Ui1SurfaceRole.Drawer, 5f, 2, 26f);
        center.AddChild(panel);

        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 15);
        panel.AddChild(rows);
        rows.AddChild(_palette.Label(text.Get("settings.search_environment.choose"), 28, heading: true));
        rows.AddChild(_palette.Label(text.Get("settings.search_environment.scope"), 16, secondary: true));

        var options = new ButtonGroup();
        CheckButton Choice(string name, string title, string description, bool selected)
        {
            var option = new CheckButton
            {
                Name = name, Text = text.Get(title), ButtonGroup = options, ButtonPressed = selected
            };
            option.AddThemeFontSizeOverride("font_size", 20);
            rows.AddChild(option);
            var help = _palette.Label(text.Get(description), 17);
            help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            help.CustomMinimumSize = new(580, 0);
            rows.AddChild(help);
            return option;
        }
        var ordinary = Choice("FirstSearchEnvironmentOrdinary", "settings.search_environment.recommended",
            "settings.search_environment.ordinary_help", selected: true);
        var compatible = Choice("FirstSearchEnvironmentCompatible", "settings.search_environment.compatible",
            "settings.search_environment.compatible_help", selected: false);
        var confirm = _palette.Button(text.Get("settings.search_environment.confirm"));
        confirm.Name = "ConfirmSearchEnvironment";
        confirm.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        confirm.CustomMinimumSize = new(120, 40);
        rows.AddChild(confirm);
        confirm.Pressed += () =>
        {
            workspace.SetSearchEnvironment(compatible.ButtonPressed ? SeedSearchEnvironment.Compatible : SeedSearchEnvironment.Ordinary);
            if (!workspace.HasChosenSearchEnvironment) return;
            _firstSearchEnvironmentChoice = null;
            RemoveChild(modal);
            modal.QueueFree();
            _search.GrabFocus();
        };
        Button[] focusOrder = [ordinary, compatible, confirm];
        for (int i = 0; i < focusOrder.Length; i++)
        {
            var current = focusOrder[i];
            current.FocusNext = current.FocusNeighborBottom = current.GetPathTo(focusOrder[(i + 1) % focusOrder.Length]);
            current.FocusPrevious = current.FocusNeighborTop = current.GetPathTo(focusOrder[(i + focusOrder.Length - 1) % focusOrder.Length]);
        }
        Callable.From(() =>
        {
            if (ordinary.IsInsideTree() && ordinary.IsVisibleInTree()) ordinary.GrabFocus();
        }).CallDeferred();
    }
}
