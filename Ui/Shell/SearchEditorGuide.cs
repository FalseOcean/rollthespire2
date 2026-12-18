using RolltheSpire2.Presentation.Localization;
using Godot;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

/// <summary>Shared presentation for editor headings and optional reference copy.</summary>
internal static class SearchEditorGuide
{
    // The workbench owns the same page action across editor rebuilds and paused pages.
    internal const int ActionWidth = 148, ActionInset = 20;

    internal static VBoxContainer Build(IUiTextProvider labels, SearchWorkspace? preferences, Control host, WorkspacePalette palette, float width,
        string title, string? topic, string[] details, bool expanded, Action toggle, Action openArticle)
    {
        var guide = new VBoxContainer { Size = new(width, 0) };
        guide.AddThemeConstantOverride("separation", 8);
        host.AddChild(guide);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        guide.AddChild(header);
        var heading = palette.Label(title, 24, heading: true);
        heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        heading.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(heading);
        void Link(string text, Action action)
        {
            var button = palette.CompactButton(text, 32, 15);
            // Give container links an explicit width: trimming styles can report
            // a zero text minimum even when ClipText is disabled.
            button.ClipText = false;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            button.CustomMinimumSize = new(112, 32);
            button.AddThemeFontSizeOverride("font_size", 15);
            button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
            button.Pressed += action;
            header.AddChild(button);
        }
        Link(expanded ? labels.Get("editor.guide.hide_help") : labels.Get("editor.guide.help"), toggle);
        Link(labels.Get("editor.guide.guide"), openArticle);
        header.AddChild(new Control { CustomMinimumSize = new(ActionWidth, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
        // This guide lives in a manually positioned pane. Give back the row when
        // a hint is dismissed, including when the cached editor is off screen.
        guide.MinimumSizeChanged += () => guide.Size = new(width, 0);
        if (topic is not null && !expanded)
        {
            var hint = palette.Label(labels.Get(topic), 16, true);
            hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            guide.AddChild(new WorkbenchHint(preferences, topic, hint, labels));
        }
        if (expanded)
        {
            var panel = new PanelContainer();
            var box = palette.Box(palette.Surface);
            box.ContentMarginLeft = box.ContentMarginRight = 12;
            box.ContentMarginTop = box.ContentMarginBottom = 8;
            panel.AddThemeStyleboxOverride("panel", box);
            guide.AddChild(panel);
            var scroll = new ScrollContainer
            {
                CustomMinimumSize = new(0, 104),
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            panel.AddChild(scroll);
            var paragraphs = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            paragraphs.AddThemeConstantOverride("separation", 8);
            scroll.AddChild(paragraphs);
            foreach (string text in (topic is null ? details : details.Prepend(labels.Get(topic)))
                         .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
            {
                var paragraph = palette.Label(text, 15, true);
                paragraph.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                paragraph.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                paragraphs.AddChild(paragraph);
            }
        }
        // Preserve the guide height used by editor panes without drawing a rule.
        guide.AddChild(new Control
        {
            CustomMinimumSize = new(0, 1),
            MouseFilter = Control.MouseFilterEnum.Ignore
        });
        return guide;
    }
}
