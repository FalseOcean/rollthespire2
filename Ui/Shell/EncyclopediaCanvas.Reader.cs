using Godot;
using System.Text;
using System.Text.RegularExpressions;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class EncyclopediaCanvas
{
    private ScrollContainer? _articleScroll;
    private string? _readingId;
    private Edition _readingEdition;
    private readonly Dictionary<(string, Edition), int> _readingPositions = new();
    private sealed record Chapter(string Title, Control Anchor, int Level);

    private void RememberReadingPosition()
    {
        if (_readingId is { } id && GodotObject.IsInstanceValid(_articleScroll))
            _readingPositions[(id, _readingEdition)] = _articleScroll!.ScrollVertical;
    }

    private void RenderMarkdownArticle(ArticleDefinition definition)
    {
        _mentionedRelics.Clear();
        _readingId = definition.Id;
        ArticleDefinition? parent = Articles.FirstOrDefault(a => a.Id == definition.ParentId);
        var back = Button(_main, parent is null ? _labels.Get("encyclopedia.home") : "‹  " + ArticleName(parent), 0, 0, 270, 38,
            () => { if (parent is not null) ShowArticle(parent.Id); else { _articleId = null; Render(); } });
        back.Alignment = HorizontalAlignment.Left;
        StyleQuietButton(back, false);
        var breadcrumb = Label(_main, (parent is null ? _labels.Get("encyclopedia.encyclopedia") : ArticleName(parent)) + "  /  " + ArticleName(definition), 16, 288, 9, true);
        breadcrumb.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        breadcrumb.Size = new Vector2(650, 26);
        if (definition.ReturnToSearch)
        {
            var search = Button(_main, _labels.Get("encyclopedia.back_to_filters"), 1030, 0, 184, 38, () => ReturnToSearchRequested?.Invoke());
            StyleQuietButton(search, false);
        }

        Rule(_main, 954, -10, 1, 710);
        var scroll = NewScroll(_main, 0, 54, 944, 642);
        _articleScroll = scroll;
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (string side in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + side, 28);
        margin.AddThemeConstantOverride("margin_top", 26); margin.AddThemeConstantOverride("margin_bottom", 30);
        scroll.AddChild(margin);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        margin.AddChild(content);

        using Stream? source = OpenArticle(definition, out _readingEdition, out string textLanguage);
        if (source is null) { content.AddChild(ArticleText(_labels.Get("encyclopedia.article_text_is_unavailable"))); return; }
        using var reader = new StreamReader(source);
        string[] lines = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n');
        int firstHeading = Array.FindIndex(lines, line => Regex.IsMatch(line, @"^#{1,3}\s"));
        string title = firstHeading >= 0 ? lines[firstHeading].TrimStart('#', ' ') : ArticleName(definition);
        string sourceVersion = _readingEdition switch { Edition.Beta115 => "0.115", Edition.Beta113 => "0.113", _ => "0.111.0" };
        var eyebrow = ArticleText(_labels.Get("encyclopedia.conventions_design") + "   /   BETA " + sourceVersion,
            14, _palette.Secondary);
        content.AddChild(eyebrow);
        var heading = ArticleText(title, 30, _palette.Selected, firstRelicIcons: false);
        content.AddChild(heading);
        if (_language != textLanguage)
            content.AddChild(ArticleText(textLanguage == "zh"
                ? _labels.Get("encyclopedia.fallback.chinese") : _labels.Get("encyclopedia.fallback.english"), 16, _palette.Secondary));
        string? takeaway = Read115 ? null : Takeaway(definition.Id);
        if (takeaway is not null) AddCallout(content, takeaway, _labels.Get("encyclopedia.at_a_glance"));

        var chapters = new List<Chapter> { new(_labels.Get("encyclopedia.overview"), eyebrow, 1) };
        RenderDocumentBlocks(content, lines, firstHeading, chapters);
        AddArticleFooter(content, definition);
        RenderTableOfContents(chapters, scroll);
        int saved = _readingPositions.GetValueOrDefault((definition.Id, _readingEdition));
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(scroll) && scroll.IsInsideTree()) scroll.ScrollVertical = saved;
        }).CallDeferred();
    }

    private string? Takeaway(string id) => id switch
    {
        IntroductionId => _labels.Get("encyclopedia.takeaway.seed"),
        NeowOfferId => _labels.Get("encyclopedia.takeaway.bones"),
        TransformEventResultsId => _labels.Get("encyclopedia.takeaway.transform"),
        MapRoutesId => _labels.Get("encyclopedia.takeaway.routes"),
        "multiplayer" => _labels.Get("encyclopedia.takeaway.party"),
        _ => null
    };

    private void RenderDocumentBlocks(VBoxContainer content, string[] lines, int titleLine, List<Chapter> chapters)
    {
        for (int i = 0; i < lines.Length;)
        {
            string line = lines[i].TrimEnd().TrimEnd('\\');
            if (i == titleLine || string.IsNullOrWhiteSpace(line) || line == "---" ||
                line.TrimStart('>', ' ').StartsWith("适用版本：", StringComparison.Ordinal)) { i++; continue; }
            Match heading = Regex.Match(line, @"^(#{1,3})\s+(.+)$");
            if (heading.Success)
            {
                int level = heading.Groups[1].Length;
                var section = new MarginContainer();
                section.AddThemeConstantOverride("margin_top", level == 3 ? 12 : 22);
                section.AddThemeConstantOverride("margin_bottom", 4);
                section.AddChild(ArticleText(heading.Groups[2].Value, level == 3 ? 22 : 25, _palette.Selected));
                content.AddChild(section);
                if (level <= 2) chapters.Add(new(heading.Groups[2].Value, section, level));
                i++; continue;
            }
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                i++; var code = new List<string>();
                while (i < lines.Length && !lines[i].StartsWith("```", StringComparison.Ordinal)) code.Add(lines[i++]);
                if (i < lines.Length) i++;
                var box = BlockPanel(_palette.OptionSurface);
                var text = ArticleText(string.Empty, 18, _palette.Secondary);
                text.PushMono(); text.AddText(string.Join('\n', code)); text.Pop(); box.AddChild(text); content.AddChild(box);
                continue;
            }
            if (line.StartsWith('>'))
            {
                var quote = new List<string>();
                while (i < lines.Length && lines[i].StartsWith('>')) quote.Add(lines[i++].TrimStart('>', ' ').TrimEnd('\\'));
                AddCallout(content, string.Join('\n', quote)); continue;
            }
            if (line.StartsWith('|'))
            {
                var rows = new List<string[]>();
                while (i < lines.Length && lines[i].StartsWith('|')) rows.Add(TableCells(lines[i++]));
                AddTable(content, rows); continue;
            }
            bool list = Regex.IsMatch(line, @"^(?:[-*] |\d+\. )");
            var paragraph = new List<string>();
            while (i < lines.Length)
            {
                string current = lines[i].TrimEnd().TrimEnd('\\');
                if (string.IsNullOrWhiteSpace(current) || current == "---" || current.StartsWith('>') || current.StartsWith('|') ||
                    current.StartsWith("```", StringComparison.Ordinal) || Regex.IsMatch(current, @"^#{1,3}\s") || i == titleLine) break;
                bool currentList = Regex.IsMatch(current, @"^(?:[-*] |\d+\. )");
                if (paragraph.Count > 0 && currentList != list) break;
                paragraph.Add(current.StartsWith("- ", StringComparison.Ordinal) || current.StartsWith("* ", StringComparison.Ordinal) ? "•  " + current[2..] : current);
                i++;
            }
            if (paragraph.Count > 0) content.AddChild(ArticleText(string.Join('\n', paragraph)));
            else i++;
        }
    }

    private RichTextLabel ArticleText(string text, int size = 20, string? color = null, bool firstRelicIcons = true, bool heading = false)
    {
        var label = new RichTextLabel
        {
            FitContent = true, ScrollActive = false, BbcodeEnabled = true,
            SelectionEnabled = false, FocusMode = FocusModeEnum.None,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        MainPanelTheme.ApplyFont(label, heading || size >= 22);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size", "bold_italics_font_size", "mono_font_size" })
            label.AddThemeFontSizeOverride(font, size);
        MainPanelTheme.SetColor(label, "default_color", color ?? _palette.Text);
        label.AddThemeConstantOverride("line_separation", 5);
        label.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        label.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        label.MetaClicked += meta =>
        {
            string target = meta.AsString();
            if (target.StartsWith("article:", StringComparison.Ordinal) && Articles.Any(a => a.Id == target[8..])) ShowArticle(target[8..]);
            else if (target.StartsWith("seed:", StringComparison.Ordinal)) OpenSeedRequested?.Invoke(target[5..]);
        };
        RenderInline(label, text, firstRelicIcons);
        return label;
    }

    private PanelContainer BlockPanel(string? fill = null, bool accent = false)
    {
        var box = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        var style = new StyleBoxFlat
        {
            BgColor = fill is null ? Colors.Transparent : _palette.Color(fill),
            BorderColor = _palette.Color(accent ? _palette.Selected : _palette.Line), BorderWidthLeft = accent ? 2 : 0,
            ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 13, ContentMarginBottom = 13,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4
        };
        box.AddThemeStyleboxOverride("panel", style);
        return box;
    }

    private void AddCallout(VBoxContainer content, string text, string? caption = null)
    {
        var panel = BlockPanel(_palette.OptionSurface, true);
        var inner = new VBoxContainer(); inner.AddThemeConstantOverride("separation", 7);
        panel.AddChild(inner);
        if (caption is not null) inner.AddChild(ArticleText(caption, 13, _palette.Selected));
        inner.AddChild(ArticleText(text, 20));
        content.AddChild(panel);
    }

    private static string[] TableCells(string line)
    {
        // Authored links use a pipe inside [[id|label]]; it is not a column boundary.
        var cells = new List<string>(); var cell = new StringBuilder(); bool link = false;
        string value = line.Trim().Trim('|');
        for (int i = 0; i < value.Length; i++)
        {
            if (i + 1 < value.Length && value[i] == '[' && value[i + 1] == '[') link = true;
            if (value[i] == '|' && !link) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(value[i]);
            if (i > 0 && value[i] == ']' && value[i - 1] == ']') link = false;
        }
        cells.Add(cell.ToString().Trim()); return cells.ToArray();
    }

    private void AddTable(VBoxContainer content, List<string[]> rows)
    {
        bool header = rows.Count > 1 && rows[1].All(c => c.Length > 0 && c.Trim('-', ':', ' ').Length == 0);
        var table = new VBoxContainer(); table.AddThemeConstantOverride("separation", 2);
        int index = 0;
        foreach (string[] cells in rows)
        {
            if (cells.All(c => c.Trim('-', ':', ' ').Length == 0)) continue;
            var row = BlockPanel(index == 0 && header ? _palette.OptionSurface : null);
            ((StyleBoxFlat)row.GetThemeStylebox("panel")).BorderWidthBottom = 1;
            var grid = new HBoxContainer(); grid.AddThemeConstantOverride("separation", 18); row.AddChild(grid);
            foreach (string cell in cells)
                grid.AddChild(ArticleText(cell, 18, heading: index == 0 && header));
            table.AddChild(row); index++;
        }
        content.AddChild(table);
    }

    private void RenderTableOfContents(List<Chapter> chapters, ScrollContainer article)
    {
        Label(_main, _labels.Get("encyclopedia.on_this_page"), 15, 976, 72, true);
        var nav = NewScroll(_main, 964, 110, 264, 488);
        var items = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        items.AddThemeConstantOverride("separation", 5); nav.AddChild(items);
        var links = new List<Button>();
        for (int i = 0; i < chapters.Count; i++)
        {
            Chapter chapter = chapters[i];
            int number = i;
            var button = new Button { CustomMinimumSize = new Vector2(0, 44), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            StyleQuietButton(button, false);
            button.AddThemeStyleboxOverride("focus", _palette.FocusRing());
            string chapterTitle = InlinePlainText(chapter.Title);
            var title = ArticleText(chapterTitle, 16, _palette.Secondary);
            title.SelectionEnabled = false;
            title.MouseFilter = MouseFilterEnum.Ignore;
            title.Position = new Vector2(32, 8);
            title.Size = new Vector2(202, 0);
            title.Resized += () => button.CustomMinimumSize = new Vector2(0, Math.Max(44, title.GetContentHeight() + 16));
            button.AddChild(title);
            button.ClipContents = true;
            Label(button, i == 0 ? "·" : i.ToString("00"), 12, 9, 12, true);
            button.AccessibilityName = chapterTitle;
            button.Pressed += () => article.ScrollVertical = number == 0 ? 0 : Math.Max(0, (int)chapter.Anchor.Position.Y + 14);
            items.AddChild(button); links.Add(button);
        }
        var progress = Label(_main, string.Empty, 14, 976, 634, true);
        Rule(_main, 976, 618, 224);
        var top = Button(_main, _labels.Get("encyclopedia.back_to_top"), 964, 662, 245, 34, () => article.ScrollVertical = 0);
        StyleQuietButton(top, false);
        int highlighted = -1;
        void Update()
        {
            if (!GodotObject.IsInstanceValid(article) || !article.IsInsideTree()) return;
            double maximum = article.GetVScrollBar().MaxValue - article.GetVScrollBar().Page;
            int percent = maximum > 0 ? (int)Math.Clamp(article.ScrollVertical / maximum * 100, 0, 100) : 100;
            progress.Text = _labels.Format("encyclopedia.reading_progress", percent);
            int current = 0;
            for (int i = 1; i < chapters.Count; i++) if (chapters[i].Anchor.Position.Y <= article.ScrollVertical + 28) current = i;
            if (current == highlighted) return;
            for (int i = 0; i < links.Count; i++) StyleQuietButton(links[i], i == current);
            highlighted = current;
        }
        article.GetVScrollBar().ValueChanged += _ => Update();
        Callable.From(Update).CallDeferred();
    }

    private void AddArticleFooter(VBoxContainer content, ArticleDefinition definition)
    {
        var spacer = new Control { CustomMinimumSize = new Vector2(0, 18) }; content.AddChild(spacer);
        if (definition.RelatedIds.Length > 0)
        {
            content.AddChild(ArticleText(_labels.Get("encyclopedia.explore_further"), 14, _palette.Secondary));
            var related = ArticleText(string.Empty, 18);
            foreach (string id in definition.RelatedIds)
                if (Articles.FirstOrDefault(a => a.Id == id) is { } target)
                { AddArticleLink(related, target.Id, ArticleName(target)); related.AddText("    "); }
            content.AddChild(related);
        }
        ArticleDefinition? previous = Articles.FirstOrDefault(a => a.NextId == definition.Id);
        ArticleDefinition? next = Articles.FirstOrDefault(a => a.Id == definition.NextId);
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 14); content.AddChild(row);
        foreach (var (target, caption) in new[] { (previous, _labels.Get("encyclopedia.previous")), (next, _labels.Get("encyclopedia.next")) })
        {
            if (target is null) continue;
            var button = new Button { CustomMinimumSize = new Vector2(0, 84), SizeFlagsHorizontal = SizeFlags.ExpandFill };
            StyleQuietButton(button, false, 18);
            Label(button, caption, 14, 18, 12, true);
            var name = Label(button, ArticleName(target), 20, 18, 40);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; name.Size = new Vector2(366, 30);
            button.AccessibilityName = caption + " · " + ArticleName(target);
            BindClippedTitle(button, name);
            button.Pressed += () => ShowArticle(target.Id);
            row.AddChild(button);
        }
    }

    private Stream? OpenArticle(ArticleDefinition definition, out Edition edition, out string language)
    {
        Stream? Open(string folder, out string usedLanguage)
        {
            Stream? Read(string lang) => UiLanguages.OpenText(
                UiLanguages.ResourcePrefix(lang) + $"Encyclopedia.{folder}{definition.ResourceStem}.md");
            usedLanguage = _language;
            var stream = Read(usedLanguage);
            if (stream is not null) return stream;
            if (usedLanguage != "en")
            {
                usedLanguage = "en";
                if (Read(usedLanguage) is { } english) return english;
            }
            usedLanguage = "zh";
            return Read(usedLanguage);
        }

        if (Read115)
        {
            edition = Edition.Beta115;
            return Open("v115.", out language);
        }
        if (ReadBeta113 && Open("v113.", out language) is { } modern)
        {
            edition = Edition.Beta113;
            return modern;
        }
        edition = Edition.Beta111;
        return Open(string.Empty, out language);
    }

    private string InlinePlainText(string text) => InlineToken.Replace(text, match =>
    {
        if (match.Groups["bold"].Success) return InlinePlainText(match.Groups["bold"].Value);
        if (match.Groups["content"].Success)
        {
            var (kind, category) = match.Groups["kind"].Value switch
            {
                "card" => (GameContentKind.Card, BaseGameModelKeys.Categories.Card),
                "event" => (GameContentKind.Event, BaseGameModelKeys.Categories.Event),
                "act" => (GameContentKind.Act, BaseGameModelKeys.Categories.Act),
                "encounter" => (GameContentKind.Encounter, BaseGameModelKeys.Categories.Encounter),
                _ => (GameContentKind.Relic, BaseGameModelKeys.Categories.Relic)
            };
            return _contentNames.Resolve(new ModelKey(category, match.Groups["content"].Value), kind);
        }
        if (match.Groups["article"].Success)
            return match.Groups["label"].Success ? match.Groups["label"].Value :
                Articles.FirstOrDefault(a => a.Id == match.Groups["article"].Value) is { } target ? ArticleName(target) : match.Value;
        if (match.Groups["seed"].Success) return match.Groups["seedLabel"].Success ? match.Groups["seedLabel"].Value : match.Groups["seed"].Value;
        return match.Groups["code"].Success ? match.Groups["code"].Value : match.Value;
    });
    private string ArticleName(ArticleDefinition article) => article.Id switch
    {
        NeowSilkenTressId => _contentNames.Resolve(BaseGameModelKeys.Relics.SilkenTress, GameContentKind.Relic),
        _ => _labels.Get(article.NameKey)
    };
}
