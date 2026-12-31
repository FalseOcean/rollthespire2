using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private Control _settingsPage = null!;
    private Workspace _settingsReturn = Workspace.Search;
    private OptionButton _language = null!;
    private Button? _launcherShortcut;
    private bool _listeningForLauncherShortcut;
    private CheckButton _mainMenuEntry = null!, _runPredictionEntry = null!, _consoleEnabled = null!, _mapPrediction = null!;
    private CheckButton _showHints = null!;
    private Button _restoreHints = null!;
    private Control? _settingsSaveNotice;
    private Button _settingsBack = null!;
    private readonly List<(Label Label, string Key)> _settingsLabels = [];
    private readonly List<(Button Button, string Key)> _settingsButtons = [];
    private IUiTextProvider? _settingsText;

    private void EnsureSettings()
    {
        EnsurePageViewSynchronously(0);
        LocalizeSettings(JsonUiTextProvider.CreateUi13(_languageCode));
    }

    private void BuildSettings()
    {
        _settingsPage = new Control { Name = "SettingsPage", Visible = false };
        AttachPageBuildGroup(_content, _settingsPage); _settingsPage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", 14);
        _settingsPage.AddChild(body); body.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var heading = new HBoxContainer(); body.AddChild(heading);
        var title = SettingsLabel("shell.settings", 28); title.SizeFlagsHorizontal = SizeFlags.ExpandFill; heading.AddChild(title);
        _settingsBack = SettingsButton("settings.back", CloseSettings); heading.AddChild(_settingsBack);
        _settingsBack.Name = "SettingsBack";
        var saveNotice = new HBoxContainer { Name = "SettingsSaveNotice", Visible = false };
        _settingsSaveNotice = saveNotice;
        var saveWarning = SettingsLabel("settings.save_failed", 17, wrap: true);
        saveWarning.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        saveWarning.AddThemeColorOverride("font_color", _palette.Warning);
        saveNotice.AddChild(saveWarning);
        var retrySave = SettingsButton("issues.retry_save", () =>
        {
            _persistence!.FlushPreferences();
            RefreshSettings();
        });
        retrySave.Name = "SettingsRetrySave";
        saveNotice.AddChild(retrySave);
        body.AddChild(saveNotice);
        var scroll = new ScrollContainer { Name = "SettingsScroll", SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        var groups = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        groups.AddThemeConstantOverride("separation", 16);
        WorkspacePalette.AddScrollContent(scroll, groups);
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 16);
        groups.AddChild(columns);
        var general = SettingsColumn(columns, "settings.group.general");
        var features = SettingsColumn(columns, "settings.in_run");
        BuildInterfaceSettings(general);
        BuildSearchPreferences(SettingsColumn(groups, "layout.settings"));
        BuildOperationPredictionSettings(features);
        _mapPrediction = Toggle(features, "SettingsMapPrediction", "settings.map.title", "settings.map.summary",
            enabled => _persistence!.SetMapPredictionEnabled(enabled));
        _runPredictionEntry = Toggle(features, "SettingsRunPredictionEntry", "settings.run_prediction.title",
            "settings.run_prediction.summary", enabled =>
            {
                _persistence!.SetShowInRunPredictionEntry(enabled);
                InRunPredictionLauncher.ApplyPreference(GetTree(), enabled || _persistence.Preferences.PersistentSearch);
            });
        _consoleEnabled = Toggle(features, "SettingsConsoleEnabled", "settings.console.title", "settings.console.summary",
            enabled =>
            {
                var prefs = _persistence!.Preferences;
                _persistence.SetInRunConsole(enabled, prefs.InRunConsoleVerticalPercent, prefs.InRunConsoleScalePercent);
                InRunConsole.InRunConsoleLauncher.ApplyPreferences(GetTree(), enabled,
                    prefs.InRunConsoleVerticalPercent, prefs.InRunConsoleScalePercent);
            });
    }

    private VBoxContainer SettingsColumn(Control parent, string key)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 14);
        var panel = _palette.InformationPanel(20, 16);
        panel.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        parent.AddChild(panel);
        panel.AddChild(column);
        column.AddChild(SettingsLabel(key, 22));
        return column;
    }

    private HBoxContainer SettingsRow(VBoxContainer column, string title, string? detail = null)
    {
        column.AddChild(new ColorRect { Color = _palette.Color(_palette.Line), CustomMinimumSize = new(0, 1),
            MouseFilter = MouseFilterEnum.Ignore });
        var row = new HBoxContainer { CustomMinimumSize = new(0, 76) };
        row.AddThemeConstantOverride("separation", 20);
        column.AddChild(row);
        var intro = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        intro.AddThemeConstantOverride("separation", 6);
        row.AddChild(intro);
        intro.AddChild(SettingsLabel(title, 19, wrap: true));
        if (detail is not null) intro.AddChild(SettingsLabel(detail, 16, true, wrap: true));
        if (title == "settings.launcher.show")
        {
            const string topic = "hint.settings.drag";
            var instruction = new RolltheSpire2.Ui.Components.WorkbenchHint(_persistence, topic,
                SettingsLabel(topic, 15, true, wrap: true), _settingsText!);
            intro.AddChild(instruction);
            if (instruction.GetNodeOrNull<Button>("DismissHint") is { } dismiss)
                dismiss.Pressed += RefreshSettings;
        }
        return row;
    }

    private CheckButton Toggle(VBoxContainer column, string name, string title, string? detail, Action<bool> change)
    {
        var button = new CheckButton { Name = name, SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new(64, 44) };
        var rest = _palette.Box(_palette.Canvas, _palette.Line, 1);
        rest.ContentMarginLeft = rest.ContentMarginRight = 8;
        button.AddThemeStyleboxOverride("normal", rest);
        SettingsRow(column, title, detail).AddChild(button);
        button.Toggled += enabled => change(enabled);
        _settingToggleNames.Add((button, title));
        return button;
    }

    private readonly List<(CheckButton Button, string Key)> _settingToggleNames = [];

    private void StyleSettingChoice(OptionButton field)
    {
        foreach (var (state, fill) in new[] { ("normal", _palette.Canvas), ("hover", _palette.Hover),
            ("pressed", _palette.SelectedSurface), ("disabled", _palette.Surface) })
            field.AddThemeStyleboxOverride(state, _palette.Box(fill, _palette.Line, 1));
        field.AddThemeStyleboxOverride("focus", _palette.FocusRing());
        field.AddThemeFontSizeOverride("font_size", 18);
    }

    private void BuildInterfaceSettings(VBoxContainer general)
    {
        var language = SettingsRow(general, "settings.language");
        _language = new() { Name = "SettingsLanguage", CustomMinimumSize = new(310, 44), FitToLongestItem = false,
            SizeFlagsVertical = SizeFlags.ShrinkCenter };
        for (int i = 0; i <= UiLanguages.All.Count; i++) _language.AddItem("");
        _language.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        StyleSettingChoice(_language);
        var popup = _language.GetPopup();
        popup.MaxSize = new Vector2I(640, 360);
        popup.VisibilityChanged += async () =>
        {
            if (!popup.Visible) return;
            // OptionButton resets MinSize to all rows when opening on Godot 4.5.
            // MaxSize alone cannot constrain it. Keep native keyboard/scroll handling.
            popup.MinSize = Vector2I.Zero;
            popup.Size = new Vector2I(Math.Max((int)_language.Size.X, popup.Size.X), Math.Min(360, popup.Size.Y));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (GodotObject.IsInstanceValid(popup) && popup.Visible) popup.ScrollToItem(_language.Selected);
        };
        language.AddChild(_language);
        _language.ItemSelected += index =>
        {
            _persistence!.SetLanguageOverride(index > 0 ? UiLanguages.All[(int)index - 1].Code : "");
            _persistence.FlushPreferences();
            _languageCode = ""; RefreshLanguage();
        };

        var font = new VBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        SettingsRow(general, "settings.font.title").AddChild(font);
        BuildFontSettings(font);
        _mainMenuEntry = Toggle(general, "SettingsMainMenuEntry", "settings.launcher.show", "settings.launcher.summary",
            show => _persistence!.SetMainMenuLauncherHidden(!show));
        _showHints = Toggle(general, "SettingsShowHints", "settings.hints.title", "settings.hints.summary", show =>
        {
            _persistence!.ShowHints(show);
            RefreshSettings();
        });
        _restoreHints = SettingsButton("settings.hints.restore", () =>
        {
            _persistence!.ShowHints(true, restore: true);
            RefreshSettings();
        });
        _restoreHints.Name = "SettingsRestoreHints";
        _restoreHints.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _showHints.GetParent().AddChild(_restoreHints);
        _showHints.GetParent().MoveChild(_restoreHints, _showHints.GetIndex());
        var launcher = SettingsRow(general, "settings.shortcut.title");
        var shortcuts = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        shortcuts.AddThemeConstantOverride("separation", 8);
        launcher.AddChild(shortcuts);
        _launcherShortcut = _palette.Button("", inset: true);
        _launcherShortcut.Name = "SettingsLauncherShortcut";
        _launcherShortcut.CustomMinimumSize = new(168, 44);
        shortcuts.AddChild(_launcherShortcut);
        _launcherShortcut.Pressed += () =>
        {
            _launcherShortcut.GrabFocus();
            _listeningForLauncherShortcut = true;
            RefreshLauncherShortcut();
        };
        _launcherShortcut.FocusExited += StopLauncherShortcutCapture;
        _launcherShortcut.VisibilityChanged += () =>
        {
            if (!_launcherShortcut.IsVisibleInTree()) StopLauncherShortcutCapture();
        };
        var reset = SettingsButton("settings.launcher.reset", () =>
        {
            _persistence!.SetMainMenuLauncherShortcut(SearchWorkspace.DefaultMainMenuLauncherShortcut);
            StopLauncherShortcutCapture();
        });
        reset.Name = "SettingsLauncherShortcutReset";
        shortcuts.AddChild(reset);
    }

    private bool CaptureLauncherShortcut(InputEvent input)
    {
        if (!_listeningForLauncherShortcut || input is not InputEventKey key) return false;
        GetViewport().SetInputAsHandled();
        if (!key.Pressed || key.Echo) return true;
        if (key.Keycode is Key.None or Key.Unknown or Key.Ctrl or Key.Shift or Key.Alt or Key.Meta) return true;
        if (key.Keycode != Key.Escape)
            _persistence!.SetMainMenuLauncherShortcut(key.GetKeycodeWithModifiers());
        StopLauncherShortcutCapture();
        return true;
    }

    private void StopLauncherShortcutCapture()
    {
        _listeningForLauncherShortcut = false;
        RefreshLauncherShortcut();
    }

    private void RefreshLauncherShortcut()
    {
        if (_launcherShortcut is null || _settingsText is null || _persistence is null) return;
        _launcherShortcut.Text = _listeningForLauncherShortcut
            ? _settingsText.Get("settings.launcher.listen")
            : _settingsText.Format("settings.shortcut.key", OS.GetKeycodeString(_persistence.Preferences.MainMenuLauncherShortcut));
    }

    private Label SettingsLabel(string key, int size, bool secondary = false, bool wrap = false)
    {
        var label = _palette.Label("", size, secondary);
        if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.Text = _settingsText!.Get(key);
        _settingsLabels.Add((label, key)); return label;
    }

    private Button SettingsButton(string key, Action action, bool primary = false)
    {
        var button = _palette.Button(_settingsText!.Get(key), primary, inset: key != "settings.back");
        button.CustomMinimumSize = new(112, 40);
        button.AddThemeFontSizeOverride("font_size", 18); button.Pressed += action;
        _settingsButtons.Add((button, key)); return button;
    }

    private void StyleSettingsInput(LineEdit input)
    {
        input.AddThemeFontSizeOverride("font_size", 18);
        input.AddThemeColorOverride("font_color", _palette.Color(_palette.Text));
        input.AddThemeColorOverride("font_uneditable_color", _palette.Color(_palette.Secondary));
        input.AddThemeStyleboxOverride("normal", _palette.Box(_palette.Canvas, _palette.Line, 1));
        input.AddThemeStyleboxOverride("read_only", _palette.Box(_palette.Canvas));
        input.AddThemeStyleboxOverride("focus", _palette.FocusRing());
    }

    private void OpenSettings()
    {
        if (_workspace != Workspace.Settings) _settingsReturn = _workspace;
        SelectTask(Workspace.Settings);
        if (IsCurrentPageReady) _settingsBack.GrabFocus();
    }

    private void CloseSettings()
    {
        if (_workspace != Workspace.Settings) return;
        SelectTask(_settingsReturn); _settings.GrabFocus();
    }

    private void LocalizeSettings(IUiTextProvider text)
    {
        if (_settingsPage is null) return;
        _settingsText = text;
        RefreshFontSettings();
        foreach (var (label, key) in _settingsLabels)
        {
            label.Text = text.Get(key);
            if (label.GetParent() is RolltheSpire2.Ui.Components.WorkbenchHint hint &&
                hint.GetNodeOrNull<Button>("DismissHint") is { } dismiss)
                dismiss.AccessibilityName = text.Get("settings.hints.dismiss");
        }
        foreach (var (button, key) in _settingsButtons) button.Text = text.Get(key);
        if (_language is not null)
        {
            _language.SetItemText(0, text.Get("settings.language.follow_game"));
            _language.Select(0);
            for (int i = 0; i < UiLanguages.All.Count; i++)
            {
                var entry = UiLanguages.All[i];
                _language.SetItemText(i + 1, entry.Name);
                if (entry.Code == _persistence!.Preferences.LanguageOverride) _language.Select(i + 1);
            }
        }
        foreach (var (button, key) in _settingToggleNames) button.AccessibilityName = text.Get(key);
        LocalizeSearchPreferences(text);
        RefreshSettings();
    }

    private void RefreshSettings()
    {
        if (_settingsText is not { } text || _persistence is not { } store || !_builtPageViews.Contains(0)) return;
        _settingsSaveNotice!.Visible = store.PreferencesSaveFailed;
        store.SyncFeaturePreferences();
        var preferences = store.Preferences;
        RefreshSearchPreferences();
        RefreshOperationTiers(text);
        _showHints.SetPressedNoSignal(!preferences.HideWorkbenchHints);
        _restoreHints.Visible = preferences.DismissedWorkbenchHints is { Count: > 0 };
        _mainMenuEntry.SetPressedNoSignal(!preferences.MainMenuLauncherHidden);
        _mapPrediction.SetPressedNoSignal(preferences.MapPredictionEnabled);
        _runPredictionEntry.SetPressedNoSignal(preferences.ShowInRunPredictionEntry);
        _consoleEnabled.SetPressedNoSignal(preferences.ShowInRunConsole);
        RefreshLauncherShortcut();
    }
}
