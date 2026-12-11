using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private void EnsureFeedback()
    {
        EnsurePageViewSynchronously(4);
        RefreshFeedback();
    }

    private IEnumerable<object?> BuildFeedback()
    {
        // Complete each authored group off-tree. Its actual control text and
        // effective fonts are prepared before mounting; hidden details stay cold.
        _feedbackPage = new Control { Name = "FeedbackPage", Visible = false };
        _content.AddChild(_feedbackPage); _feedbackPage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var page = new VBoxContainer(); page.AddThemeConstantOverride("separation", 24);
        _feedbackPage.AddChild(page); page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Label Text(string key, int size = 18, bool muted = false)
        {
            var label = _palette.Label("", size, muted); label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.Text = JsonUiTextProvider.CreateUi13(_languageCode).Get(key);
            _feedbackLabels.Add((label, key)); return label;
        }
        Button Action(string key, System.Action action, bool primary = false)
        {
            var button = _palette.Button(JsonUiTextProvider.CreateUi13(_languageCode).Get(key), primary); button.CustomMinimumSize = new(112, 44);
            button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            button.AddThemeFontSizeOverride("font_size", 18); button.Pressed += action;
            _feedbackButtons.Add((button, key)); return button;
        }
        PanelContainer Panel(string fill, int padding = 24)
        {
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
        var heading = new VBoxContainer(); heading.AddThemeConstantOverride("separation", 14); AttachPageBuildGroup(headingHost, heading);
        heading.AddChild(Text("feedback.title", 30));

        // Keep the normal page compact; retain scrolling for expanded details and smaller windows.
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill };
        page.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 16); scroll.AddChild(body);
        var cards = new HBoxContainer { Name = "FeedbackSteps" };
        cards.AddThemeConstantOverride("separation", 16); body.AddChild(cards);
        yield return "chrome";
        VBoxContainer Card(string titleKey)
        {
            var panel = Panel(_palette.Surface); panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            panel.SizeFlagsStretchRatio = 1; AttachPageBuildGroup(cards, panel);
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

        var export = Card("feedback.export.title");
        export.AddChild(Text("feedback.export.help", 17, true));
        yield return "export-header";
        var exportActions = Actions(export);
        _feedbackExport = Action("feedback.export", StartFeedbackExport, true); _feedbackExport.Name = "FeedbackExport";
        exportActions.AddChild(_feedbackExport);
        _feedbackStatus = Receipt(export);
        _feedbackExportReceipt = Receipt(export);
        yield return "export-actions";
        _feedbackArtifact = Panel(_palette.Canvas, 16); _feedbackArtifact.Visible = _feedbackResult is not null; AttachPageBuildGroup(export, _feedbackArtifact);
        var artifact = new VBoxContainer(); artifact.AddThemeConstantOverride("separation", 10); _feedbackArtifact.AddChild(artifact);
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
        _feedbackCopy = Action("feedback.copy", () =>
        {
            if (_feedbackResult is null) return;
            DisplayServer.ClipboardSet(_feedbackResult.Path); _feedbackExportMessage = "feedback.copied"; RefreshFeedback();
        }); fileActions.AddChild(_feedbackCopy);
        _feedbackWarnings = Receipt(export);
        _feedbackWarnings.AddThemeColorOverride("font_color", _palette.Warning);
        yield return "export-artifact";

        var submit = Card("feedback.submit.title");
        submit.AddChild(Text(GameModHelper.CanOpenLink ? "feedback.submit.help" : "feedback.submit.copy_help", 17, true));
        var checklist = new VBoxContainer(); checklist.AddThemeConstantOverride("separation", 8); submit.AddChild(checklist);
        foreach (string key in new[] { "feedback.submit.describe", "feedback.submit.attach" }) checklist.AddChild(Text(key, 16, true));
        var submitActions = Actions(submit);
        _feedbackIssue = Action(GameModHelper.CanOpenLink ? "feedback.github" : "feedback.copy_github",
            () => RequestFeedbackIssue("github"), true); submitActions.AddChild(_feedbackIssue);
        _feedbackCopyIssue = Action("feedback.copy_issue", () => RequestFeedbackIssue("copy")); submitActions.AddChild(_feedbackCopyIssue);
        var emailRow = Actions(submit);
        var email = _palette.Label(FeedbackEmail, 16, true); email.CustomMinimumSize = new(0, 44);
        email.VerticalAlignment = VerticalAlignment.Center; emailRow.AddChild(email);
        emailRow.AddChild(Action("feedback.email", () =>
        {
            DisplayServer.ClipboardSet(FeedbackEmail);
            _feedbackSubmitMessage = "feedback.email_copied";
            _feedbackShowGitHubLimit = false;
            RefreshFeedback();
        }));
        submit.AddChild(Text("feedback.submit.public", 15, true));
        _feedbackSubmitReceipt = Receipt(submit);
        yield return "submit";

        var rule = new ColorRect { CustomMinimumSize = new(0, 1), MouseFilter = MouseFilterEnum.Ignore };
        MainPanelTheme.SetBackground(rule, _palette.Line);
        body.AddChild(rule);
        var footer = new HBoxContainer(); footer.AddThemeConstantOverride("separation", 40); body.AddChild(footer);
        var support = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        support.AddThemeConstantOverride("separation", 10); AttachPageBuildGroup(footer, support);
        _feedbackDetailsToggle = Action("feedback.details", () =>
        { _feedbackDetails.Visible = !_feedbackDetails.Visible; RefreshFeedback(); });
        _feedbackDetailsToggle.AddThemeStyleboxOverride("normal", new StyleBoxEmpty()); support.AddChild(_feedbackDetailsToggle);
        _feedbackDetails = Panel(_palette.Surface, 20); _feedbackDetails.Visible = false; AttachPageBuildGroup(body, _feedbackDetails);
        var details = new VBoxContainer(); details.AddThemeConstantOverride("separation", 12); _feedbackDetails.AddChild(details);
        details.AddChild(Text("feedback.privacy", 16, true));
        details.AddChild(Text("feedback.details.help", 16, true));
        details.AddChild(Text("feedback.boundary", 16, true));
        details.AddChild(Text("feedback.versions.help", 16, true));
        _feedbackPath = new LineEdit { Editable = false, ExpandToTextLength = false, CustomMinimumSize = new(0, 38) };
        StyleSettingsInput(_feedbackPath); _feedbackPath.AddThemeFontSizeOverride("font_size", 15); details.AddChild(_feedbackPath);
        yield return "details";
        var versions = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        versions.AddThemeConstantOverride("separation", 8); AttachPageBuildGroup(footer, versions);
        versions.AddChild(Action(GameModHelper.CanOpenLink ? "feedback.versions.open" : "feedback.versions.copy", OpenFeedbackReleases));
        _feedbackVersionReceipt = Receipt(versions);
        yield return "versions";
    }

    private void RefreshFeedback()
    {
        IUiTextProvider text = JsonUiTextProvider.CreateUi13(_languageCode);
        foreach (var (label, key) in _feedbackLabels) label.Text = text.Get(key);
        foreach (var (button, key) in _feedbackButtons) button.Text = text.Get(key);
        bool busy = _feedbackTask is not null;
        if (_feedbackExport is not null)
        {
            _feedbackExport.Disabled = busy;
            _feedbackExport.Text = text.Get(_feedbackResult is not null ? "feedback.export.again" : "feedback.export");
        }
        if (_feedbackIssue is not null) _feedbackIssue.Disabled = busy;
        if (_feedbackCopyIssue is not null) _feedbackCopyIssue.Disabled = busy;
        if (_feedbackFolder is not null) _feedbackFolder.Disabled = _feedbackResult is null;
        if (_feedbackCopy is not null) _feedbackCopy.Disabled = _feedbackResult is null;
        if (_feedbackArtifact is not null) _feedbackArtifact.Visible = _feedbackResult is not null;
        if (_feedbackPath is not null)
        {
            _feedbackPath.Visible = _feedbackResult is not null;
            _feedbackPath.Text = _feedbackResult?.Path ?? "";
            _feedbackPath.TooltipText = _feedbackPath.Text;
        }
        if (_feedbackFileName is not null)
        {
            _feedbackFileName.Text = _feedbackResult is { } file ? Path.GetFileName(file.Path) : "";
            _feedbackFileName.TooltipText = _feedbackResult?.Path ?? "";
        }
        if (_feedbackFileSize is not null)
            _feedbackFileSize.Text = _feedbackResult is { } bundle
                ? text.Format("feedback.file_size", (bundle.Bytes / 1048576d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                : "";
        UpdateReceipt(_feedbackStatus, busy ? "feedback.working" : "");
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
            _feedbackWarnings.Text = string.Join("\n", warnings);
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
            label.AddThemeColorOverride("font_color", githubLimit || key.Contains("failed", StringComparison.Ordinal)
                ? _palette.Warning : _palette.Color(_palette.Text));
        }
    }
}
