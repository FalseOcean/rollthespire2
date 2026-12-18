using RolltheSpire2.Presentation.Localization;
using Godot;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Components;

/// <summary>Plain-text title/note transaction; storage and seed context remain with the caller.</summary>
internal sealed partial class SeedLibraryNoteOverlay : Control
{
    private readonly Label _title;
    private readonly Label _context;
    private readonly Label _notice;
    private readonly Label _titleLabel;
    private readonly LineEdit _titleInput;
    private readonly Label _noteLabel;
    private readonly TextEdit _note;
    private readonly Label _issue;
    private readonly Button _cancel;
    private readonly Button _save;

    public SeedLibraryNoteOverlay()
    {
        Name = "SeedLibraryNoteOverlay";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        ZIndex = UiZLayers.TransactionModal;
        SetProcessUnhandledKeyInput(true);
        var backdrop = new ColorRect { Color = new Color(0, 0, 0, .66f), MouseFilter = MouseFilterEnum.Stop };
        AddChild(backdrop); backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center); center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(720, 480) };
        MainPanelTheme.ApplyPanel(panel, Ui1SurfaceRole.Drawer, 5, 2, 18);
        center.AddChild(panel);
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 12);
        panel.AddChild(column);
        _title = MainPanelTheme.Label("", Ui1TextRole.SectionTitle, true); column.AddChild(_title);
        _context = MainPanelTheme.Label("", Ui1TextRole.Meta, true); column.AddChild(_context);
        _notice = MainPanelTheme.Label("", Ui1TextRole.Warning, true); column.AddChild(_notice);
        _titleLabel = MainPanelTheme.Label("", Ui1TextRole.Meta); column.AddChild(_titleLabel);
        _titleInput = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        MainPanelTheme.ApplyLineEdit(_titleInput); column.AddChild(_titleInput);
        _noteLabel = MainPanelTheme.Label("", Ui1TextRole.Meta); column.AddChild(_noteLabel);
        _note = new TextEdit { CustomMinimumSize = new Vector2(660, 210), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, WrapMode = TextEdit.LineWrappingMode.Boundary, TabInputMode = false };
        MainPanelTheme.ApplyTextEdit(_note); column.AddChild(_note);
        _issue = MainPanelTheme.Label("", Ui1TextRole.Warning, true); column.AddChild(_issue);
        var actions = new HBoxContainer(); actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _cancel = new Button { CustomMinimumSize = new Vector2(104, 38) };
        _save = new Button { CustomMinimumSize = new Vector2(104, 38) };
        MainPanelTheme.ApplyButton(_cancel, Ui1ButtonRole.Ghost); MainPanelTheme.ApplyButton(_save, Ui1ButtonRole.Primary);
        _cancel.Pressed += Cancel;
        _save.Pressed += () => SaveRequested?.Invoke(_titleInput.Text, _note.Text);
        actions.AddChild(_cancel); actions.AddChild(_save); column.AddChild(actions);
        Control[] focus = [_titleInput, _note, _cancel, _save];
        for (int i = 0; i < focus.Length; i++)
        {
            NodePath next = focus[i].GetPathTo(focus[(i + 1) % focus.Length]);
            NodePath previous = focus[i].GetPathTo(focus[(i + focus.Length - 1) % focus.Length]);
            focus[i].FocusNext = focus[i].FocusNeighborRight = focus[i].FocusNeighborBottom = next;
            focus[i].FocusPrevious = focus[i].FocusNeighborLeft = focus[i].FocusNeighborTop = previous;
        }
    }

    public event Action<string, string>? SaveRequested;
    public event Action? Cancelled;
    public bool IsOpen => Visible;

    public void Open(string language, string title, string context, string note, string notice = "", string seedTitle = "")
    {
        var labels = JsonUiTextProvider.CreateUi13(language);
        _title.Text = title; _context.Text = context;
        _notice.Text = notice; _notice.Visible = !string.IsNullOrWhiteSpace(notice);
        _titleLabel.Text = labels.Get("library.note.title");
        _titleInput.PlaceholderText = labels.Get("library.note.title_placeholder");
        _titleInput.Text = seedTitle;
        _noteLabel.Text = labels.Get("library.note.note");
        _note.PlaceholderText = labels.Get("library.note.note_placeholder");
        _cancel.Text = labels.Get("library.note.cancel"); _save.Text = labels.Get("library.note.save");
        _note.Text = note;
        ShowIssue(""); Visible = true; _titleInput.GrabFocus();
    }

    public void ShowIssue(string message) { _issue.Text = message; _issue.Visible = !string.IsNullOrWhiteSpace(message); }
    public void CloseCommitted() => Visible = false;
    public void Cancel() { if (!Visible) return; Visible = false; Cancelled?.Invoke(); }
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (IsVisibleInTree() && @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        { Cancel(); GetViewport().SetInputAsHandled(); }
    }
}
