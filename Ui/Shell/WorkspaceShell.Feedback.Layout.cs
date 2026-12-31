using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Theme;

using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private void EnsureFeedback()
    {
        EnsurePageViewSynchronously(4);
        RefreshFeedback();
    }

    private VBoxContainer? _feedbackExportHelp;
    private LineEdit? _logPath;
    private Label? _logFeedback;
    private string _logReceiptKey = "";

    private IEnumerable<object?> BuildFeedback()
    {
        // Complete each authored group off-tree. Its actual control text and
        // effective fonts are prepared before mounting; hidden details stay cold.
        _feedbackPage = new Control { Name = "FeedbackPage", Visible = false };
        // A read or attachment action belongs to the visit that requested it.
        _feedbackPage.Hidden += () => { _feedbackRecovery = null; CancelFeedbackAttachmentAction(); };
        _feedbackPage.TreeExiting += CancelFeedbackAttachmentAction;
        _content.AddChild(_feedbackPage); _feedbackPage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var page = new VBoxContainer(); page.AddThemeConstantOverride("separation", 14);
        _feedbackPage.AddChild(page); page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Label Text(string key, int size = 18, bool muted = false)
        {
            var label = _palette.Label("", size, muted); label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.Text = JsonUiTextProvider.CreateUi13(_languageCode).Get(key);
            _feedbackLabels.Add((label, key)); return label;
        }
        Button Action(string key, System.Action action, bool primary = false)
        {
            var button = _palette.Button(JsonUiTextProvider.CreateUi13(_languageCode).Get(key), primary, inset: !primary);
            if (primary) _palette.ApplyCandidateSurface(button);
            button.CustomMinimumSize = new(112, 40);
            button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            button.AddThemeFontSizeOverride("font_size", 18); button.Pressed += action;
            _feedbackButtons.Add((button, key)); return button;
        }
        PanelContainer Panel(string fill, int padding = 24)
        {
            if (fill == _palette.Surface) return _palette.InformationPanel(20, 16);
            var panel = new PanelContainer(); var style = _palette.Box(fill);
            style.ContentMarginLeft = style.ContentMarginRight = padding;
            style.ContentMarginTop = style.ContentMarginBottom = padding;
            panel.AddThemeStyleboxOverride("panel", style); return panel;
        }
        HFlowContainer Actions(VBoxContainer parent)
        {
            var row = new HFlowContainer(); row.AddThemeConstantOverride("h_separation", 12);
            row.AddThemeConstantOverride("v_separation", 8); AttachPageBuildGroup(parent, row); return row;
        }
        // Reserve the first layout position before deferred font preparation
        // mounts the complete heading group.
        var headingHost = new VBoxContainer { Name = "FeedbackHeading" }; page.AddChild(headingHost);
        var heading = new HBoxContainer(); heading.AddThemeConstantOverride("separation", 14); AttachPageBuildGroup(headingHost, heading);
        var title = Text("feedback.title", 28);
        title.AutowrapMode = TextServer.AutowrapMode.Off;
        heading.AddChild(title);
        var intro = Text("feedback.intro", 17, true);
        intro.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        intro.VerticalAlignment = VerticalAlignment.Center;
        heading.AddChild(intro);

        // Keep the normal page compact; retain scrolling for expanded details and smaller windows.
        var scroll = _feedbackScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill };
        page.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 16); WorkspacePalette.AddScrollContent(scroll, body);
        // The deferred page builder attaches font-ready groups later. Reserve
        // the subject above both action cards in either preparation mode.
        var reportHost = new VBoxContainer();
        body.AddChild(reportHost);
        var report = new VBoxContainer { Name = "FeedbackReport" };
        report.AddThemeConstantOverride("separation", 8);
        _feedbackSubject = Text("feedback.description.title", 19);
        _feedbackSubject.Name = "FeedbackSubject";
        report.AddChild(_feedbackSubject);
        _feedbackDescription = new TextEdit
        {
            Name = "FeedbackDescription", Text = FeedbackDescription, CustomMinimumSize = new(0, 90),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, WrapMode = TextEdit.LineWrappingMode.Boundary,
            TabInputMode = false
        };
        MainPanelTheme.ApplyTextEdit(_feedbackDescription);
        _feedbackDescription.AddThemeFontSizeOverride("font_size", 17);
        _feedbackDescription.TextSet += EditDescription;
        _feedbackDescription.TextChanged += EditDescription;
        report.AddChild(_feedbackDescription);
        report.AddChild(Text("feedback.description.private", 16, true));
        AttachPageBuildGroup(reportHost, report);
        var cards = new HBoxContainer { Name = "FeedbackSteps" };
        cards.AddThemeConstantOverride("separation", 16); body.AddChild(cards);
        yield return "chrome";
        VBoxContainer Card(HBoxContainer parent, string titleKey)
        {
            var panel = Panel(_palette.Surface); panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            panel.SizeFlagsStretchRatio = 1; AttachPageBuildGroup(parent, panel);
            var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 12); panel.AddChild(column);
            column.AddChild(Text(titleKey, 22));
            return column;
        }
        Label Receipt(VBoxContainer parent)
        {
            var label = _palette.Label("", 17);
            label.Visible = false;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            AttachPageBuildGroup(parent, label);
            return label;
        }

        var export = Card(cards, "feedback.export.title");
        _feedbackExportHelp = new VBoxContainer { Visible = FeedbackPath is null };
        _feedbackExportHelp.AddThemeConstantOverride("separation", 12);
        export.AddChild(_feedbackExportHelp);
        _feedbackExportHelp.AddChild(Text("feedback.export.help", 17, true));
        _feedbackExportHelp.AddChild(Text(GameModHelper.CanOpenLink ? "feedback.submit.help" : "feedback.submit.copy_help", 16, true));
        yield return "export-header";
        var exportActions = Actions(export);
        _feedbackExport = Action("feedback.export", StartFeedbackExport, true); _feedbackExport.Name = "FeedbackExport";
        exportActions.AddChild(_feedbackExport);
        if (PlayerDataFiles.CanShowFolder)
        {
            _feedbackRecover = Action("feedback.previous.use", RecoverFeedbackBundle);
            exportActions.AddChild(_feedbackRecover);
        }
        _feedbackStatus = Receipt(export);
        _feedbackExportReceipt = Receipt(export);
        yield return "export-actions";
        _feedbackArtifact = Panel(_palette.Canvas, 16); _feedbackArtifact.Visible = FeedbackPath is not null; AttachPageBuildGroup(export, _feedbackArtifact);
        var artifact = new VBoxContainer(); artifact.AddThemeConstantOverride("separation", 10); _feedbackArtifact.AddChild(artifact);
        _feedbackOrigin = Receipt(artifact);
        _feedbackOrigin.AddThemeColorOverride("font_color", _palette.Warning);
        var fileRow = new HBoxContainer(); fileRow.AddThemeConstantOverride("separation", 12); artifact.AddChild(fileRow);
        _feedbackFileName = _palette.Label("", 16, true); _feedbackFileName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _feedbackFileName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; _feedbackFileName.ClipText = true;
        fileRow.AddChild(_feedbackFileName);
        _feedbackFileSize = _palette.Label("", 16, true);
        fileRow.AddChild(_feedbackFileSize);
        var fileActions = Actions(artifact);
        if (PlayerDataFiles.CanShowFolder)
        {
            _feedbackFolder = Action("feedback.folder", OpenFeedbackFolder);
            fileActions.AddChild(_feedbackFolder);
        }
        _feedbackCopy = Action("feedback.copy", CopyFeedbackPath); fileActions.AddChild(_feedbackCopy);
        yield return "export-artifact";

        _feedbackDetailsToggle = Action("feedback.details", () =>
        { _feedbackDetails.Visible = !_feedbackDetails.Visible; RefreshFeedback(); });
        _feedbackDetailsToggle.Name = "FeedbackDetailsToggle";
        _feedbackDetailsToggle.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        AttachPageBuildGroup(export, _feedbackDetailsToggle);
        var submit = Card(cards, "feedback.submit.title");
        submit.AddChild(Text("feedback.submit.attach", 17, true));
        submit.AddChild(Text("feedback.submit.public", 16, true));
        var emailRow = Actions(submit);
        var email = _palette.Label(FeedbackEmail, 16, true); email.CustomMinimumSize = new(0, 44);
        email.VerticalAlignment = VerticalAlignment.Center; emailRow.AddChild(email);
        emailRow.AddChild(Action("feedback.email", () =>
        {
            DisplayServer.ClipboardSet(FeedbackEmail);
            _feedbackSubmitMessage = "feedback.email_copied";
            _feedbackShowGitHubLimit = false;
            RefreshFeedback();
        }, true));
        var submitActions = Actions(submit);
        _feedbackIssue = Action(GameModHelper.CanOpenLink ? "feedback.github" : "feedback.copy_github",
            () => RequestFeedbackIssue("github")); submitActions.AddChild(_feedbackIssue);
        _feedbackCopyIssue = Action("feedback.copy_issue", () => RequestFeedbackIssue("copy")); submitActions.AddChild(_feedbackCopyIssue);
        _feedbackSubmitReceipt = Receipt(submit);
        yield return "submit";

        _feedbackWarnings = Receipt(body);
        _feedbackWarnings.AddThemeColorOverride("font_color", _palette.Warning);
        _feedbackDetails = new VBoxContainer { Visible = false };
        _feedbackDetails.AddThemeConstantOverride("separation", 8);
        AttachPageBuildGroup(body, _feedbackDetails);
        _feedbackDetails.AddChild(Text("feedback.privacy", 16, true));
        _feedbackDetails.AddChild(Text("feedback.details.help", 16, true));
        if (!PlayerDataFiles.CanShowFolder) _feedbackDetails.AddChild(Text("feedback.previous.manual", 16, true));
        _feedbackPath = new LineEdit { Editable = false, ExpandToTextLength = false, CustomMinimumSize = new(0, 38) };
        StyleSettingsInput(_feedbackPath); _feedbackPath.AddThemeFontSizeOverride("font_size", 15);
        _feedbackDetails.AddChild(_feedbackPath);
        yield return "details";

        var logPanel = Panel(_palette.Surface);
        AttachPageBuildGroup(body, logPanel);
        var logColumn = new VBoxContainer();
        logPanel.AddChild(logColumn);
        var logs = new HBoxContainer { Name = "FeedbackLogRow" };
        logs.AddThemeConstantOverride("separation", 12);
        logColumn.AddChild(logs);
        var logTitle = Text("settings.logs.title", 20);
        logTitle.AutowrapMode = TextServer.AutowrapMode.Off;
        logTitle.VerticalAlignment = VerticalAlignment.Center;
        logs.AddChild(logTitle);
        _logPath = new LineEdit { Name = "SettingsLogPath", Editable = false, ExpandToTextLength = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new(0, 40) };
        StyleSettingsInput(_logPath);
        _logPath.AddThemeFontSizeOverride("font_size", 16);
        logs.AddChild(_logPath);
        if (PlayerDataFiles.CanShowFolder)
            logs.AddChild(Action("settings.logs.open", () =>
            {
                OperationalFileLog.Flush();
                _logReceiptKey = PlayerDataFiles.TryShowFolder() ? "" : "settings.logs.open_failed";
                RefreshFeedback();
            }));
        logs.AddChild(Action("settings.logs.copy", () =>
        {
            _logReceiptKey = string.IsNullOrWhiteSpace(RuntimeLog.CurrentLogPath)
                ? "settings.logs.directory_copied" : "settings.logs.copied";
            DisplayServer.ClipboardSet(CurrentLogLocation());
            RefreshFeedback();
        }));
        if (_liveRun is not null) logs.AddChild(Action("settings.diagnostics.issues", ShowIssues));
        _logFeedback = Receipt(logColumn);
        yield return "logs";

        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 16);
        body.AddChild(footer);
        var support = Card(footer, "feedback.about");
        support.AddChild(Text("feedback.boundary", 17, true));
        yield return "support";
        var versions = Card(footer, "feedback.versions.title");
        versions.AddChild(Text("feedback.versions.help", 17, true));
        var releases = Actions(versions);
        var version = _palette.Label($"RT2 v{typeof(ModRuntime).Assembly.GetName().Version?.ToString(3)}", 17, true);
        version.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        releases.AddChild(version);
        releases.AddChild(Action(GameModHelper.CanOpenLink ? "feedback.versions.open" : "feedback.versions.copy", OpenFeedbackReleases));
        _feedbackVersionReceipt = Receipt(versions);
        yield return "versions";
    }

    private static string CurrentLogLocation() =>
        string.IsNullOrWhiteSpace(RuntimeLog.CurrentLogPath) ? RuntimeLog.LogDirectory : RuntimeLog.CurrentLogPath;

    private void RefreshFeedback()
    {
        IUiTextProvider text = JsonUiTextProvider.CreateUi13(_languageCode);
        foreach (var (label, key) in _feedbackLabels) label.Text = text.Get(key);
        foreach (var (button, key) in _feedbackButtons) button.Text = text.Get(key);
        if (_feedbackSubject is not null)
            _feedbackSubject.Text = _reportedResult is { } selected
                ? text.Format(selected.LinkIssue is null ? "feedback.description.result" : "feedback.description.legacy", selected.Seed)
                : text.Get("feedback.description.title");
        if (_feedbackDescription is not null)
            _feedbackDescription.PlaceholderText = text.Get(_reportedResult is null
                ? "feedback.submit.describe" : "feedback.description.extra");
        if (_logPath is not null)
        {
            var location = CurrentLogLocation();
            // Avoid exposing account and Windows user names in feedback screenshots.
            _logPath.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(location));
            UiTooltip.Set(_logPath, location);
            _logFeedback!.Text = _logReceiptKey.Length == 0 ? "" : text.Get(_logReceiptKey);
            _logFeedback.Visible = _logReceiptKey.Length > 0;
        }
        CheckFeedbackSelection();
        string? path = FeedbackPath;
        bool reading = _feedbackRecovery is not null;
        bool busy = _feedbackTask is not null || reading;
        bool checking = _feedbackAttachmentAction is not null;
        if (_feedbackExport is not null)
        {
            _feedbackExport.Disabled = _feedbackTask is not null;
            _feedbackExport.Text = text.Get(_feedbackPrevious is not null ? "feedback.export.new"
                : _feedbackResult is not null || _feedbackExportMessage == "feedback.failed"
                ? "feedback.export.again" : "feedback.export");
        }
        if (_feedbackRecover is not null)
        {
            _feedbackRecover.Disabled = busy;
            _feedbackRecover.Visible = path is null && _reportedResult is null && FeedbackDescription.Length == 0;
        }
        if (_feedbackIssue is not null) _feedbackIssue.Disabled = busy || (checking && GameModHelper.CanOpenLink);
        if (_feedbackCopyIssue is not null) _feedbackCopyIssue.Disabled = busy || checking;
        if (_feedbackFolder is not null) _feedbackFolder.Disabled = path is null;
        if (_feedbackCopy is not null) _feedbackCopy.Disabled = path is null || checking;
        if (_feedbackExportHelp is not null) _feedbackExportHelp.Visible = path is null;
        if (_feedbackArtifact is not null) _feedbackArtifact.Visible = path is not null;
        if (_feedbackOrigin is not null)
        {
            _feedbackOrigin.Visible = _feedbackPrevious is not null;
            _feedbackOrigin.Text = _feedbackPrevious is { } previous
                ? text.Format("feedback.previous.selected", previous.ExportedUtc.ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)) : "";
        }
        if (_feedbackPath is not null)
        {
            _feedbackPath.Visible = path is not null;
            _feedbackPath.Text = path ?? "";
            UiTooltip.Set(_feedbackPath, _feedbackPath.Text);
        }
        if (_feedbackFileName is not null)
        {
            _feedbackFileName.Text = Path.GetFileName(path) ?? "";
            UiTooltip.Set(_feedbackFileName, path ?? "");
        }
        if (_feedbackFileSize is not null)
            _feedbackFileSize.Text = (_feedbackResult?.Bytes ?? _feedbackPrevious?.Bytes) is { } bytes
                ? text.Format("feedback.file_size", (bytes / 1048576d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                : "";
        UpdateReceipt(_feedbackStatus, reading ? "feedback.previous.reading" : busy ? "feedback.working"
            : checking ? "feedback.attachment_checking" : "");
        UpdateReceipt(_feedbackExportReceipt, _feedbackExportMessage);
        UpdateReceipt(_feedbackSubmitReceipt, _feedbackSubmitMessage, _feedbackShowGitHubLimit);
        UpdateReceipt(_feedbackVersionReceipt, _feedbackVersionMessage);
        if (_feedbackWarnings is not null)
        {
            var gaps = _feedbackResult?.Gaps ?? FeedbackBundleGaps.None;
            var warnings = new List<string>();
            if (gaps.HasFlag(FeedbackBundleGaps.SearchInputs)) warnings.Add(text.Get("feedback.missing.search_inputs"));
            if (gaps.HasFlag(FeedbackBundleGaps.AnalysisInputs)) warnings.Add(text.Get("feedback.missing.analysis_inputs"));
            if (gaps.HasFlag(FeedbackBundleGaps.Rt2Log)) warnings.Add(text.Get("feedback.missing.rt2_log"));
            if (gaps.HasFlag(FeedbackBundleGaps.GodotLog)) warnings.Add(text.Get("feedback.missing.game_log"));
            if (warnings.Count > 0) warnings.Add(text.Get("feedback.missing.help"));
            _feedbackWarnings.Text = string.Join("  ", warnings);
            _feedbackWarnings.Visible = !busy && warnings.Count > 0;
        }
        if (_feedbackDetailsToggle is not null) _feedbackDetailsToggle.Text = (_feedbackDetails?.Visible == true ? "⌄  " : "›  ") + text.Get("feedback.details");

        void UpdateReceipt(Label? label, string key, bool githubLimit = false)
        {
            if (label is null) return;
            string message = key.Length > 0 ? text.Get(key) : "";
            if (githubLimit) message += "\n" + text.Get("feedback.oversized");
            label.Text = message;
            label.Visible = message.Length > 0;
            label.AddThemeColorOverride("font_color", githubLimit || key == "feedback.attachment_unavailable" || key.Contains("failed", StringComparison.Ordinal)
                ? _palette.Warning : _palette.Color(_palette.Text));
        }
    }
}
