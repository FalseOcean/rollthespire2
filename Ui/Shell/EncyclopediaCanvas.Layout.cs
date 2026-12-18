using Godot;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class EncyclopediaCanvas
{
    private ScrollContainer? _railScroll;
    private readonly HashSet<string> _expandedTopics = new(StringComparer.Ordinal) { DefaultEnvironmentId };
    private bool _revealArticle;

    private static ArticleChild[] ChildrenFor(string id) => id switch
    {
        "neow" => NeowChildren, "ancient" => AncientChildren, "shop" => ShopChildren,
        "combat" => CombatChildren, "events" => EventChildren, "map" => MapChildren,
        "relics" => RelicChildren, _ => []
    };

    private static readonly string[] LegacyRoots = [ReadingGuideId, DefaultEnvironmentId, "multiplayer", "mods", FaqId];

    private string[] NavigationChildren(string id) => Read115
        ? Articles.Where(a => a.ParentId == id).Select(a => a.Id).ToArray()
        : id switch
    {
        DefaultEnvironmentId => FilterTopics.Select(t => t.Id).ToArray(),
        "neow" => [NeowOfferId, NeowKaleidoscopeId, NeowTransformId, NeowBonesCurseId],
        _ => Articles.Where(a => a.ParentId == id).Select(a => a.Id).ToArray()
    };

    private void ExpandArticlePath(string id)
    {
        _expandedTopics.Add(id);
        while (Articles.FirstOrDefault(a => a.Id == id)?.ParentId is { } parent)
        { _expandedTopics.Add(parent); id = parent; }
    }

    private void PrepareArticle()
    {
        if (_articleId is not { } id) return;
        if (!Articles.Any(a => a.Id == id)) { _articleId = null; return; }
        ExpandArticlePath(id);
    }

    private void Render()
    {
        foreach (Node child in GetChildren().Where(child => child != _rail && child != _main && child != _tooltip).ToArray())
        { RemoveChild(child); child.QueueFree(); }
        PrepareArticle();

        Label(this, _labels.Get("encyclopedia.encyclopedia"), 28, 8, 5);
        Label(this, _labels.Get("encyclopedia.game_version"), 17, 666, 17, true);
        var edition = new OptionButton { Name = "EncyclopediaEdition", Position = new(788, 4),
            Size = new(230, 46), FitToLongestItem = false };
        MainPanelTheme.ApplyOptionButton(edition);
        edition.AddItem(_detectedEdition.HasValue ? _labels.Get("encyclopedia.auto") + " · " + _detectedVersion
            : _labels.Get("encyclopedia.auto_no_matching_edition"), (int)Edition.Auto);
        edition.AddItem("0.111", (int)Edition.Beta111);
        edition.AddItem("0.113", (int)Edition.Beta113);
        edition.AddItem("0.115", (int)Edition.Beta115);
        edition.Select(edition.GetItemIndex((int)_edition));
        edition.ItemSelected += index =>
        {
            _edition = (Edition)edition.GetItemId((int)index);
            if (_search is not null) _search.PlaceholderText = SearchHint();
            PrepareArticle();
            _revealArticle = _articleId is not null;
            RenderRail();
            RenderMain();
        };
        AddChild(edition);
        _search = new LineEdit
        {
            Position = new Vector2(1036, 4), Size = new Vector2(500, 46),
            PlaceholderText = SearchHint(),
            Text = _query, ClearButtonEnabled = true
        };
        MainPanelTheme.ApplyLineEdit(_search);
        _search.AddThemeFontSizeOverride("font_size", 17);
        AddChild(_search);
        _search.TextChanged += query => { _query = query; _articleId = null; RenderRail(); RenderMain(); };
        _search.TextSubmitted += _ =>
        {
            if (Read115)
            {
                if (Matches115().FirstOrDefault() is { } match) ShowArticle(match.Id);
                return;
            }
            if (GuideTopics.FirstOrDefault(AdditionalMatches) is { } guide) { ShowArticle(guide.Id); return; }
            if (IntroductionMatches()) { ShowArticle(IntroductionId); return; }
            if (FilterTopics.FirstOrDefault(Matches) is { } topic) ShowArticle(topic.Id);
            else if (FilterTopics.SelectMany(t => ChildrenFor(t.Id)).FirstOrDefault(ChildMatches) is { } child) ShowArticle(child.Id);
            else if (AdditionalTopics.FirstOrDefault(AdditionalMatches) is { } additional) ShowArticle(additional.Id);
        };
        Rule(this, 0, 62, 1536);
        Rule(this, 282, 62, 1, 710);
        RenderRail();
        RenderMain();
    }

    private string SearchHint() => _labels.Get(Read115 ? "encyclopedia.v115.search" : "encyclopedia.search_hint");

    private void RenderRail()
    {
        int position = GodotObject.IsInstanceValid(_railScroll) ? _railScroll!.ScrollVertical : 0;
        Clear(_rail);
        var scroll = NewScroll(_rail, 0, 0, 268, 700);
        scroll.FollowFocus = false;
        _railScroll = scroll;
        var content = new Control { CustomMinimumSize = new Vector2(250, 0) };
        scroll.AddChild(content);
        Control? selected = null;
        float y = 0;
        var home = RailItem(content, _labels.Get("encyclopedia.encyclopedia_home"), y, _articleId is null, 18, 18,
            () => { _articleId = null; _query = string.Empty; Render(); });
        if (_articleId is null) selected = home;
        y += 52;

        void AddEntry(string id, int depth)
        {
            ArticleDefinition definition = Articles.Single(a => a.Id == id);
            string[] children = NavigationChildren(id);
            bool expanded = _expandedTopics.Contains(id);
            Topic? topic = FilterTopics.FirstOrDefault(t => t.Id == id);
            ArticleChild? authored = FilterTopics.SelectMany(t => ChildrenFor(t.Id)).FirstOrDefault(c => c.Id == id);
            Texture2D?[] icons = topic is not null ? [_icons.Resolve(topic.Icon).Texture]
                : authored is not null ? ChildIcons(authored) : [];
            float indent = depth * 12;
            string title = Read115 ? ArticleName(definition) : topic is not null ? NameOf(topic) : authored is not null ? ChildName(authored) : ArticleName(definition);
            var item = RailItem(content, title, y,
                _articleId == id, depth == 0 ? 18 : 16, icons.Length == 0 ? 16 : 54, () => ShowArticle(id), indent);
            if (children.Length == 0)
                foreach (string state in new[] { "normal", "hover", "pressed" })
                    ((StyleBoxFlat)item.GetThemeStylebox(state)).ContentMarginRight = 10;
            if (authored is not null) BindClippedTitle(item);
            float iconSize = Math.Min(20, 42f / Math.Max(1, icons.Length));
            for (int i = 0; i < icons.Length; i++) AddIcon(item, icons[i], 12 + i * iconSize, (40 - iconSize) / 2, iconSize);
            if (_articleId == id) selected = item;
            if (children.Length > 0)
            {
                var toggle = new Button { FocusMode = FocusModeEnum.All, Position = new Vector2(222, y + 6), Size = new Vector2(28, 28) };
                toggle.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
                toggle.AddThemeStyleboxOverride("hover", _palette.Box(_palette.Hover));
                toggle.AddThemeStyleboxOverride("pressed", _palette.Box(_palette.SelectedSurface));
                toggle.AddThemeStyleboxOverride("focus", _palette.FocusRing());
                toggle.AccessibilityName = expanded ? _labels.Get("encyclopedia.collapse_topics") : _labels.Get("encyclopedia.expand_topics");
                if (topic is not null) UiTooltip.Set(toggle, toggle.AccessibilityName);
                toggle.Draw += () => toggle.DrawPolyline(expanded
                    ? [new Vector2(8, 11), new Vector2(14, 17), new Vector2(20, 11)]
                    : [new Vector2(11, 8), new Vector2(17, 14), new Vector2(11, 20)],
                    _palette.Color(expanded ? _palette.Text : _palette.Secondary), 1.5f, true);
                toggle.Pressed += () => { if (!_expandedTopics.Remove(id)) _expandedTopics.Add(id); RenderRail(); };
                toggle.FocusEntered += () => RevealRailItem(toggle);
                content.AddChild(toggle);
            }
            y += depth == 0 ? 46 : 42;
            if (expanded) foreach (string child in children) AddEntry(child, depth + 1);
            if (depth == 0) y += 8;
        }
        foreach (string id in TopLevelIds) AddEntry(id, 0);
        content.CustomMinimumSize = new Vector2(250, y + 20);
        bool reveal = _revealArticle; _revealArticle = false;
        Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(scroll) || !scroll.IsInsideTree() || scroll != _railScroll) return;
            scroll.ScrollVertical = position;
            if (reveal && GodotObject.IsInstanceValid(selected)) RevealRailItem(selected!);
        }).CallDeferred();
    }
    private static void BindClippedTitle(Button button, Label? label = null)
    {
        Control textControl = (Control?)label ?? button;
        void Refresh()
        {
            if (!IsInstanceValid(textControl) || !IsInstanceValid(button)) return;
            string text = label?.Text ?? button.Text;
            float width = textControl.GetThemeFont("font").GetStringSize(text,
                fontSize: textControl.GetThemeFontSize("font_size")).X;
            float available = label is not null ? label.Size.X
                : button.Size.X - button.GetThemeStylebox("normal").GetMinimumSize().X;
            UiTooltip.Set(button, width > available ? text : string.Empty);
        }
        textControl.Resized += Refresh;
        textControl.ThemeChanged += Refresh;
        Refresh();
    }

    private Button RailItem(Control parent, string title, float y, bool selected, int size, int textOffset, Action action, float indent = 0)
    {
        var button = Button(parent, title, 4 + indent, y, 246 - indent, 40, action);
        button.Alignment = HorizontalAlignment.Left;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        button.ClipContents = true;
        StyleQuietButton(button, selected, textOffset);
        button.AddThemeFontSizeOverride("font_size", size);
        button.Size = new Vector2(246 - indent, 40);
        button.FocusEntered += () => RevealRailItem(button);
        return button;
    }

    private void RevealRailItem(Control item)
    {
        if (!GodotObject.IsInstanceValid(_railScroll) || !item.IsInsideTree() || !_railScroll!.IsAncestorOf(item)) return;
        float top = item.Position.Y, bottom = top + item.Size.Y;
        float position = _railScroll.ScrollVertical, height = _railScroll.Size.Y;
        // Keep visible entries in place. Only move the rail when the destination is outside it.
        if (top < position || bottom > position + height)
            _railScroll.ScrollVertical = (int)Math.Max(0, (top + bottom - height) / 2);
    }

    private void StyleQuietButton(Button button, bool selected, int inset = 12)
    {
        MainPanelTheme.ApplyFont(button, heading: true);
        foreach (string state in new[] { "normal", "hover", "pressed" })
        {
            var style = new StyleBoxFlat
            {
                BgColor = state == "normal" ? Colors.Transparent : _palette.Color(state == "hover" ? _palette.Hover : _palette.SelectedSurface),
                BorderWidthLeft = selected ? 2 : 0, BorderColor = _palette.Color(_palette.Selected),
                ContentMarginLeft = inset, ContentMarginRight = inset == 0 ? 0 : 26,
                ContentMarginTop = 4, ContentMarginBottom = 4
            };
            button.AddThemeStyleboxOverride(state, style);
        }
        MainPanelTheme.SetColor(button, "font_color", selected ? _palette.Text : _palette.Secondary);
        foreach (string state in new[] { "font_hover_color", "font_pressed_color", "font_focus_color" })
            MainPanelTheme.SetColor(button, state, _palette.Text);
        button.AddThemeStyleboxOverride("focus", _palette.FocusRing());
        button.AddThemeFontSizeOverride("font_size", 17);
    }

    private ScrollContainer NewScroll(Control parent, float x, float y, float width, float height)
    {
        var scroll = new ScrollContainer
        {
            Position = new Vector2(x, y), Size = new Vector2(width, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = true
        };
        parent.AddChild(scroll);
        var bar = scroll.GetVScrollBar();
        var track = new StyleBoxEmpty { ContentMarginLeft = 3, ContentMarginRight = 3 };
        bar.AddThemeStyleboxOverride("scroll", track);
        foreach (string state in new[] { "grabber", "grabber_highlight", "grabber_pressed" })
        {
            var thumb = _palette.Box(state == "grabber" ? _palette.Line : _palette.Secondary);
            thumb.ContentMarginLeft = thumb.ContentMarginRight = 3;
            thumb.ContentMarginTop = thumb.ContentMarginBottom = 12;
            bar.AddThemeStyleboxOverride(state, thumb);
        }
        return scroll;
    }

    private void RenderMain()
    {
        RememberReadingPosition();
        Clear(_main);
        _articleScroll = null;
        if (string.IsNullOrWhiteSpace(_query) && Articles.FirstOrDefault(a => a.Id == _articleId) is { } article)
            RenderMarkdownArticle(article);
        else RenderIndex();
    }

    private string TopicDescription(string id) =>
        Read115 && _labels.TryGet("encyclopedia.v115.hint." + id, out var hint) ? hint : id switch
    {
        ReadingGuideId => _labels.Get("encyclopedia.description.guide"),
        DefaultEnvironmentId => _labels.Get("encyclopedia.description.environment"),
        SeedHistoryId => _labels.Get("encyclopedia.description.seed_history"),
        FaqId => _labels.Get("encyclopedia.description.faq"),
        IntroductionId => _labels.Get("encyclopedia.seeds_random_states_and_choices"),
        "neow" => _labels.Get("encyclopedia.description.neow"),
        "ancient" => _labels.Get("encyclopedia.description.ancient"),
        "shop" => _labels.Get("encyclopedia.how_shop_inventories_are_generated"),
        "combat" => _labels.Get("encyclopedia.description.combat"),
        "events" => _labels.Get("encyclopedia.event_appearance_and_conditional_outcomes"),
        "boss" => _labels.Get("encyclopedia.description.world"),
        "map" => _labels.Get("encyclopedia.route_bounds_and_map_generation"),
        "relics" => _labels.Get("encyclopedia.description.relics"),
        "transform" => _labels.Get("encyclopedia.combine_transformation_sources_and_targets"),
        "multiplayer" => _labels.Get("encyclopedia.personal_conditions_and_shared_facts"),
        MultiplayerSharedId => _labels.Get("encyclopedia.description.multiplayer"),
        "mods" => _labels.Get("encyclopedia.description.mods"),
        _ => _labels.Get("encyclopedia.rules_premises_and_practical_examples")
    };

    private void RenderIndex()
    {
        var scroll = NewScroll(_main, 0, 0, 1240, 700);
        var content = new Control { CustomMinimumSize = new Vector2(1216, 0) };
        scroll.AddChild(content);
        bool searching = !string.IsNullOrWhiteSpace(_query);
        Label(content, searching ? _labels.Get("encyclopedia.find_an_explanation") : _labels.Get(Read115 ? "encyclopedia.v115.home" : "encyclopedia.start_with_your_environment"), 30, 12, 2);
        Label(content, searching ? _labels.Format("encyclopedia.topics_matching", _query.Trim()) :
            _labels.Get(Read115 ? "encyclopedia.v115.intro" : "encyclopedia.home_intro"), 18, 12, 49, true);
        float y = 94;
        if (!searching)
        {
            for (int i = 0; i < TopLevelIds.Length; i++)
            {
                ArticleDefinition entry = Articles.Single(a => a.Id == TopLevelIds[i]);
                var card = Button(content, string.Empty, 12 + i % 2 * 604, y + i / 2 * 120, 586, 104, () => ShowArticle(entry.Id));
                _palette.ApplyCandidateSurface(card);
                var title = Label(card, ArticleName(entry), 23, 22, 19);
                title.Size = new Vector2(528, 32);
                title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                var description = Label(card, TopicDescription(entry.Id), 17, 22, 61, true);
                description.Size = new Vector2(538, 28);
                description.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            }
            content.CustomMinimumSize = new Vector2(1216, y + (TopLevelIds.Length + 1) / 2 * 120 + 16);
            return;
        }
        Label(content, _labels.Get("encyclopedia.matching_topics"), 16, 12, y, true);
        y += 36;
        var cards = new List<(string Id, string Name, string Description, Texture2D?[] Icons)>();
        if (Read115)
        {
            foreach (var article in Matches115())
            {
                var topic = FilterTopics.FirstOrDefault(t => t.Id == article.Id);
                var child = FilterTopics.SelectMany(t => ChildrenFor(t.Id)).FirstOrDefault(c => c.Id == article.Id);
                var description = child is null ? TopicDescription(article.Id) : _labels.Get(child.TitleKey);
                cards.Add((article.Id, ArticleName(article), description, topic is not null
                    ? [_icons.Resolve(topic.Icon).Texture] : child is not null ? ChildIcons(child) : []));
            }
        }
        else
        {
            foreach (AdditionalTopic topic in GuideTopics.Where(AdditionalMatches))
                cards.Add((topic.Id, _labels.Get(topic.NameKey), TopicDescription(topic.Id), []));
            if (IntroductionMatches())
                cards.Add((IntroductionId, _labels.Get("encyclopedia.article.why_future_can_be_predicted"), TopicDescription(IntroductionId), []));
            foreach (Topic topic in FilterTopics.Where(Matches))
                cards.Add((topic.Id, NameOf(topic), TopicDescription(topic.Id), [_icons.Resolve(topic.Icon).Texture]));
            foreach (ArticleChild child in FilterTopics.SelectMany(t => ChildrenFor(t.Id)).Where(ChildMatches))
                cards.Add((child.Id, ChildName(child), _labels.Get(child.TitleKey), ChildIcons(child)));
            foreach (AdditionalTopic topic in AdditionalTopics.Where(AdditionalMatches))
                cards.Add((topic.Id, _labels.Get(topic.NameKey), TopicDescription(topic.Id), []));
        }
        for (int i = 0; i < cards.Count; i++)
        {
            var item = cards[i];
            var card = Button(content, string.Empty, 12 + i % 3 * 402, y + i / 3 * 132, 386, 116, () => ShowArticle(item.Id));
            _palette.ApplyCandidateSurface(card);
            for (int j = 0; j < item.Icons.Length; j++) AddIcon(card, item.Icons[j], 22 + j * 32, 23, 28);
            if (item.Icons.Length == 0) Label(card, "＋", 27, 24, 17, true);
            float titleX = Math.Max(66, 34 + item.Icons.Length * 32);
            var name = Label(card, item.Name, 22, titleX, 20);
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.Size = new Vector2(336 - titleX, 34);
            Label(card, "›", 24, 350, 21, true);
            var description = Label(card, item.Description, 16, 22, 64, true);
            description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            description.Size = new Vector2(340, 44);
        }
        if (cards.Count == 0)
        {
            Label(content, _labels.Get("encyclopedia.no_matching_topic_yet"), 23, 20, y + 38);
            Label(content, _labels.Get("encyclopedia.search_example"), 18, 20, y + 82, true);
        }
        content.CustomMinimumSize = new Vector2(1216, y + Math.Max(1, (cards.Count + 2) / 3) * 132 + 16);
    }
    private void ShowArticle(string id)
    {
        _query = string.Empty; _articleId = id; _revealArticle = true;
        ExpandArticlePath(id);
        Render();
    }

    private Texture2D?[] ChildIcons(ArticleChild child) => child.UseMapUnknownIcon
        ? [ResolveMapUnknownIcon()]
        : child.IconKeys.Select(key => _entryIcons.Resolve(key, child.IconKind, child.IconVariant).Texture).ToArray();

    private static void AddIcon(Control parent, Texture2D? texture, float x, float y, float size)
    {
        if (texture is null) return;
        parent.AddChild(new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Texture = texture, Position = new Vector2(x, y), Size = new Vector2(size, size),
            MouseFilter = MouseFilterEnum.Ignore
        });
    }

    private static Texture2D? ResolveMapUnknownIcon()
    {
        try
        {
            return NativeMapRoomIcons.Resolve(MegaCrit.Sts2.Core.Map.MapPointType.Unknown);
        }
        catch { return null; }
    }
}
