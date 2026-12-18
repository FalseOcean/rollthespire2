using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Components;

// Stable rules and operations can be learned once. Live state, conditions
// that change this result and warnings stay outside the dismissible row.
internal sealed partial class WorkbenchHint : HBoxContainer
{
    private readonly SearchWorkspace? _workspace;
    private readonly string _key;
    private bool _relevant = true;

    internal WorkbenchHint(SearchWorkspace? workspace, string key, Label message, IUiTextProvider text)
    {
        _workspace = workspace;
        _key = key;
        Name = "Hint_" + key.Replace('.', '_');
        message.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        message.VerticalAlignment = VerticalAlignment.Center;
        AddChild(message);
        if (workspace is null) return;
        var close = WorkspacePalette.MainPanel.CompactButton("×", 28, 18);
        close.Name = "DismissHint";
        close.ClipText = false;
        close.CustomMinimumSize = new(36, 28);
        WorkspacePalette.MainPanel.SetActive(close, false, horizontalPadding: 4);
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var style = close.GetThemeStylebox(state);
            style.ContentMarginTop = style.ContentMarginBottom = 0;
        }
        close.AccessibilityName = text.Get("settings.hints.dismiss");
        close.Pressed += () => workspace.DismissHint(key);
        AddChild(close);
    }

    internal void SetRelevant(bool relevant)
    {
        _relevant = relevant;
        Refresh();
    }

    public override void _EnterTree()
    {
        if (_workspace is not null) _workspace.HintsChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (_workspace is not null) _workspace.HintsChanged -= Refresh;
    }

    private void Refresh() => Visible = _relevant && (_workspace?.ShowsHint(_key) ?? true);
}
