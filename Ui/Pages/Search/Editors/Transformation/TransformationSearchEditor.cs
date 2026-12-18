using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class TransformationSearchEditor : Control
{
    internal RolltheSpire2.Ui.Workspace.SearchWorkspace? HintPreferences { get; init; }
    private readonly SearchEditorLayout _presentation = new();
    private readonly WorkspacePalette _p = WorkspacePalette.MainPanel;
    private readonly IGameIconResolver _icons = new ReflectionGameIconResolver("transformation-prototype");
    private readonly Action<IReadOnlyList<ModelKey>, Action<ModelKey>> _pickCards;
    private readonly Control _body = new();
    private readonly Dictionary<int, SeatDraft> _drafts = [];
    private SeatDraft _draft = new();
    private IUiTextProvider _text = JsonUiTextProvider.CreateUi13("zh");
    private IGameContentNameResolver _names = RuntimeGameContentNameResolver.Create("zh");
    private IReadOnlyList<TransformationSearchSource> _sources = [];
    private IReadOnlySet<string>? _declaredSourceIds;
    private IReadOnlyList<ModelKey> _cards = [];
    private IReadOnlyList<ModelKey> _openingRelics = [];
    private int? _startingStrikeDefendCount;
    private int _seat;
    internal Func<bool>? StarterDeckReplaced { get; set; }
    private bool _guideExpanded;

    private class GroupDraft
    {
        public HashSet<string> TakenOver { get; } = new(StringComparer.Ordinal);
        public int Objective;
        public int RareCount = 1;
        public int CardsRareCount;
        public List<ModelKey> Cards { get; } = [];
    }

    private sealed class SeatDraft : GroupDraft
    {
        public List<GroupDraft> AdditionalGroups { get; } = [];
        public Dictionary<string, TransformationSearchSource> KnownSources { get; } = new(StringComparer.Ordinal);
        public int? PandoraCountOverride;
        public bool ExplicitRequirements;
        public bool SingleCombination = true;
    }

    private IEnumerable<GroupDraft> Groups => _draft.AdditionalGroups.Prepend(_draft);
    private IEnumerable<string> TakenOver => Groups.SelectMany(group => group.TakenOver).Distinct(StringComparer.Ordinal);

    public TransformationSearchEditor(Action<IReadOnlyList<ModelKey>, Action<ModelKey>> pickCards)
    {
        _pickCards = pickCards;
        AddChild(_body);
    }
    public event Action? GuideRequested;
    public event Action<int, string>? TakeoverChanged;
    public event Action<string>? SourcePageRequested;
    public event Action<TransformationSearchSource>? SourceEditorRequested;

    public bool IsTakenOver(int seat, string sourceId) =>
        _drafts.TryGetValue(seat, out SeatDraft? draft) &&
        (draft.TakenOver.Contains(sourceId) || draft.AdditionalGroups.Any(group => group.TakenOver.Contains(sourceId)));

    internal void RegisterDrafts(WorkbenchDraftTable table) =>
        table.Register(_drafts, draft => new
        {
            draft.TakenOver, draft.Objective, draft.RareCount, draft.CardsRareCount, draft.Cards,
            draft.PandoraCountOverride, draft.ExplicitRequirements, draft.SingleCombination, draft.AdditionalGroups
        });

    public void Refresh(string language, IUiTextProvider text, int seat,
        IReadOnlyList<TransformationSearchSource> sources, IReadOnlyList<ModelKey> cards, bool render = true,
        IReadOnlySet<string>? declaredSourceIds = null, int? startingStrikeDefendCount = null,
        IReadOnlyList<ModelKey>? openingRelics = null)
    {
        _text = text;
        _names = RuntimeGameContentNameResolver.Create(language);
        if (!_drafts.TryGetValue(seat, out SeatDraft? draft)) _drafts[seat] = draft = new SeatDraft();
        _seat = seat;
        _draft = draft;
        _sources = sources;
        _declaredSourceIds = declaredSourceIds;
        _startingStrikeDefendCount = startingStrikeDefendCount;
        _openingRelics = openingRelics ?? [];
        foreach (var source in sources) _draft.KnownSources[source.Id] = source;
        _cards = cards.Distinct(ModelKeyComparer.Instance).ToArray();
        if (render) Render();
    }

    private void Render()
    {
        _presentation.Begin();
        bool paused = StarterDeckReplaced?.Invoke() == true;
        SearchEditorViewport.ClearPage(_body, keepViewports: !paused);
        _body.Size = Size;
        if (paused)
        {
            Text(_body, _text.Get("query.custom.starter_targets_paused"), 16, 16, Size.X - 32, 17, true);
            _presentation.Finish();
            return;
        }
        var guide = SearchEditorGuide.Build(_text, HintPreferences, _body, _p, Size.X - 20, _text.Get("query.transform.guide.title"),
            PartyAncientsOnly || _sources.Count == 0 ? null : "hint.search.transform",
            PartyAncientsOnly ? [_text.Get("query.transform.party.help"), _text.Get("query.transform.party.targets"),
                _text.Get("query.transform.ancient.exclusive")] :
            [_text.Get("query.transform.guide.usage"), _text.Get("query.transform.guide.boundary"),
                _text.Get("query.transform.guide.targets")],
            _guideExpanded, () => { _guideExpanded = !_guideExpanded; Render(); }, () => GuideRequested?.Invoke());
        float width = Size.X - 28;
        var content = SearchEditorViewport.Rebuild(_body, guide, "ConditionViewport", 0, Size.X, width);

        var group = _draft;
        if (_sources.Count == 0 && !TakenOver.Any())
        {
            Text(content, _text.Get("query.transform.empty.title"), 16, 12, width - 32, 22);
            Text(content, _text.Get(PartyAncientsOnly ? "query.transform.party.help" : "query.transform.empty.help"), 16, 52, width - 32, 16, true);
            if (!PartyAncientsOnly)
            {
                Button(content, _text.Get("query.domain.neow"), 16, 104, 160, () => SourcePageRequested?.Invoke("neow"), false, 44);
                Button(content, _text.Get("query.domain.events"), 188, 104, 160, () => SourcePageRequested?.Invoke("events"), false, 44);
            }
            Button(content, _text.Get("query.domain.ancients"), PartyAncientsOnly ? 16 : 360, 104, 160,
                () => SourcePageRequested?.Invoke("ancient"), false, 44);
            float emptyBottom = RenderSavedRequirements(content, width, RenderDormantTargets(content, width, 168, group));
            content.CustomMinimumSize = new(width, emptyBottom);
            _presentation.Section(content, 0, emptyBottom);
            _presentation.Finish();
            return;
        }
        Text(content, _text.Get("query.transform.sources.title"), 16, 0, width - 272, 20);
        bool variable = _sources.Any(source => group.TakenOver.Contains(source.Id) && VariesByOpening(source));
        var resultCount = Text(content, _text.Format("query.transform.total_cards",
            _sources.Any(source => group.TakenOver.Contains(source.Id) && !SourceCount(source).HasValue) ? "—" :
                (variable ? "≤" : "") + ResultCount(group)),
            width - 240, 4, 224, 15, true);
        resultCount.HorizontalAlignment = HorizontalAlignment.Right;
        if (PartyAncientsOnly)
            Text(content, _text.Get("query.transform.party.summary"), 16, 32, width - 32, 14, true);
        float y = RenderSources(content, PartyAncientsOnly ? 64 : 36, group);
        if (!ActiveTakeovers(group).Any())
        {
            Text(content, _text.Get("query.transform.none_managed"), 16, y + 14, width - 32, 16, true);
            float inactiveBottom = RenderSavedRequirements(content, width, RenderDormantTargets(content, width, y + 54, group));
            content.CustomMinimumSize = new(width, inactiveBottom);
            _presentation.Section(content, 0, inactiveBottom);
            _presentation.Finish();
            return;
        }
        if (HasResultTarget(group) && _sources.FirstOrDefault(source => source.IsAncient && group.TakenOver.Contains(source.Id)) is { } ancient)
            y = RenderAncientPremises(content, width, y, ancient);
        float objectiveTop = y;
        _presentation.Section(content, 0, y);
        Text(content, _text.Get("query.transform.objective"), 16, y, width - 32, 20);
        y += 36;
        string[] objectives = ["query.transform.objective.rare", "query.transform.objective.cards", "query.transform.objective.cards_rare"];
        float x = 16;
        for (int index = 0; index < objectives.Length; index++)
        {
            int captured = index;
            string title = _text.Get(objectives[index]);
            float segmentWidth = Math.Min(width - 32, Math.Max(120,
                Mathf.Ceil(content.GetThemeFont("font", "Button").GetStringSize(title, fontSize: 14).X) + 24));
            if (x > 16 && x + segmentWidth > width - 16) { x = 16; y += 44; }
            Button button = ModeButton(content, title, x, y, segmentWidth,
                () => { group.Objective = captured; Render(); }, group.Objective == index, 36);
            button.Name = "TransformationObjective" + index;
            button.AddThemeFontSizeOverride("font_size", 14);
            UiTooltip.Set(button, _text.Get(objectives[index] + "_tooltip"));
            x += segmentWidth + 8;
        }
        y += 46;
        if (group.Objective == 0)
        {
            y = AddRareCount("query.transform.rare_count", "TransformationRareCount", group.RareCount,
                value => group.RareCount = value);
        }
        else
        {
            Text(content, _text.Format("query.transform.selected_cards", group.Cards.Count), 16, y, width - 32, 16, true);
            y += 30;
            int shown = group.Cards.Count;
            int columns = Math.Max(1, (int)((width - 32 + 12) / (WorkspaceResultTile.CompactWidth + 12)));
            Vector2 TilePosition(int index) => new(16 + index % columns * (WorkspaceResultTile.CompactWidth + 12),
                y + index / columns * (WorkspaceResultTile.CompactHeight + 14));
            for (int index = 0; index < shown; index++)
            {
                int slot = index;
                content.AddChild(new WorkspaceResultTile(_p, _icons, _names, _text, group.Cards[index],
                    GameContentKind.Card, () => PickCard(group, slot),
                    () => { group.Cards.RemoveAt(slot); Render(); }, compact: true)
                { Position = TilePosition(index) });
            }
            bool addTarget = shown < ResultCount(group);
            if (addTarget)
            {
                int slot = shown;
                var add = new WorkspaceResultTile(_p, _icons, _names, _text, null,
                    GameContentKind.Card, () => PickCard(group, slot), () => { }, compact: true)
                { Name = "TransformationAddTarget", Position = TilePosition(shown) };
                content.AddChild(add);
            }
            y += Math.Max(1, (shown + (addTarget ? 1 : 0) + columns - 1) / columns) * (WorkspaceResultTile.CompactHeight + 14);
            if (group.Objective == 2)
            {
                Text(content, variable ? _text.Get("query.transform.remaining_rare_by_opening") :
                    _text.Format("query.transform.remaining_rare", Math.Max(0, ResultCount(group) - Math.Max(1, shown))),
                    16, y, width - 32, 16, true);
                y += 38;
            }
            else
            {
                y = AddRareCount("query.transform.rare_count_optional", "TransformationCardsRareCount", group.CardsRareCount,
                    value => group.CardsRareCount = value);
            }
        }
        y = RenderSavedRequirements(content, width, y);
        content.CustomMinimumSize = new(width, y + 18);
        _presentation.Section(content, objectiveTop, y + 18);
        _presentation.Finish();

        float AddRareCount(string key, string name, int value, Action<int> set)
        {
            var label = Text(content, _text.Get(key), 16, y + 5, width - 32, 15, true);
            var quantity = new MapQuantityInput(_p, value, true, compact: true) { Name = name };
            content.AddChild(quantity);
            quantity.ResetSize();
            float labelWidth = Mathf.Ceil(label.GetThemeFont("font").GetStringSize(label.Text, fontSize: 15).X);
            label.Size = new(Math.Min(width - 32, labelWidth + 2), 28);
            float inputX = label.Position.X + label.Size.X + 12;
            bool wraps = inputX + quantity.Size.X > width - 16;
            quantity.Position = wraps ? new(16, y + 34) : new(inputX, y);
            quantity.ValueChanged += set;
            return quantity.Position.Y + 50;
        }
    }

    private void PickCard(GroupDraft group, int slot)
    {
        if (_cards.Count == 0) return;
        _pickCards(_cards, card =>
        {
            if (!ReferenceEquals(group, _draft) || !_cards.Contains(card, ModelKeyComparer.Instance)) return;
            if (slot < group.Cards.Count) group.Cards[slot] = card;
            else if (group.Cards.Count < ResultCount(group)) group.Cards.Add(card);
            Render();
        });
    }

    internal bool OpenSource(string sourceId)
    {
        if (IsTakenOver(_seat, sourceId)) return true;
        // The workbench selects and renders this page after applying the source.
        return ApplySourceTakeover(sourceId, true, render: false);
    }

    internal bool SetSourceTakenOver(string sourceId, bool enabled) =>
        ApplySourceTakeover(sourceId, enabled, render: true);

    private bool ApplySourceTakeover(string sourceId, bool enabled, bool render)
    {
        if (enabled && (!_sources.Any(source => source.Id == sourceId) || ConflictsWithAncientTakeover(sourceId))) return false;
        bool changed = enabled ? _draft.TakenOver.Add(sourceId) : _draft.TakenOver.Remove(sourceId);
        if (!changed) return true;
        TakeoverChanged?.Invoke(_seat, sourceId);
        if (render) Render();
        return true;
    }

    private bool ConflictsWithAncientTakeover(string sourceId) => TransformationSearchSource.IsAncientId(sourceId) &&
        (TakenOver.Any(id => id != sourceId && TransformationSearchSource.IsAncientId(id) && IsSourceDeclared(id)) ||
            _sources.Any(source => source.IsAncient && source.Id != sourceId && source.HasIndependentResult));

    private float RenderSavedRequirements(Control host, float width, float y)
    {
        if (_draft.AdditionalGroups.Count == 0) return y;
        Text(host, _text.Get("query.transform.saved.title"), 16, y, width - 32, 18);
        y += 32;
        for (int index = 0; index < _draft.AdditionalGroups.Count; index++)
        {
            var saved = _draft.AdditionalGroups[index];
            var sources = saved.TakenOver.Order(StringComparer.Ordinal).Select(id => SourceName(
                _draft.KnownSources.GetValueOrDefault(id) ?? RetainedSource(id)));
            var caption = Text(host, string.Join(" + ", sources), 16, y, width - 88, 16);
            caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            var remove = Button(host, "×", width - 52, y, 36, () =>
            {
                _draft.AdditionalGroups.Remove(saved);
                TakeoverChanged?.Invoke(_seat, saved.TakenOver.FirstOrDefault() ?? string.Empty);
                Render();
            }, false, 34);
            remove.Name = "TransformationRemoveSavedRequirement" + index;
            remove.AccessibilityName = _text.Get("query.transform.saved.remove");
            List<string> targets = DescribeTargets(saved);
            if (saved.Objective == 2) targets.Add(_text.Get("query.transform.objective.cards_rare"));
            if (!ActiveTakeovers(saved).Any()) targets.Add(_text.Get("query.transform.saved.inactive"));
            var label = Text(host, string.Join(" · ", targets), 16, y + 35, width - 32, 15, true);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.Size = new(width - 32, Math.Max(28, label.GetMinimumSize().Y));
            y = label.Position.Y + label.Size.Y + 10;
        }
        return y;
    }

    private float RenderDormantTargets(Control host, float width, float y, GroupDraft group)
    {
        if (group.Cards.Count == 0 && group.CardsRareCount == 0 && (group.TakenOver.Count == 0 || group.Objective != 0)) return y + 8;
        Text(host, _text.Get("query.transform.retained.inactive"), 16, y, width - 32, 15, true);
        y += 36;
        var label = Text(host, string.Join(" · ", DescribeTargets(group)), 16, y, width - 32, 16);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.Size = new(width - 32, Math.Max(28, label.GetMinimumSize().Y));
        return y + label.Size.Y + 12;
    }

    private List<string> DescribeTargets(GroupDraft group)
    {
        if (group.Objective == 0) return [_text.Format("query.transform.summary.rare_count", group.RareCount)];
        var targets = DescribeCardCopies(group.Cards, _names);
        if (group.Objective == 1 && group.CardsRareCount > 0)
            targets.Add(_text.Format("query.transform.summary.rare_count", group.CardsRareCount));
        return targets;
    }

    internal static List<string> DescribeCardCopies(IEnumerable<ModelKey> cards, IGameContentNameResolver names) =>
        cards.GroupBy(key => key, ModelKeyComparer.Instance).Select(group =>
        {
            string name = names.Resolve(group.Key, GameContentKind.Card);
            return group.Count() > 1 ? $"{name} ×{group.Count()}" : name;
        }).ToList();

    private float RenderSources(Control content, float y, GroupDraft group)
    {
        float width = Size.X - 28;
        var displayed = _sources.Concat(group.TakenOver.Where(id => !_sources.Any(source => source.Id == id))
            .Select(id => _draft.KnownSources.GetValueOrDefault(id) ?? RetainedSource(id)));
        foreach (TransformationSearchSource source in displayed)
        {
            bool available = _sources.Any(current => current.Id == source.Id);
            bool takenOver = group.TakenOver.Contains(source.Id);
            bool conflicting = !takenOver && ConflictsWithAncientTakeover(source.Id);
            string name = SourceName(source);
            bool participates = takenOver && IsSourceDeclared(source.Id) && HasResultTarget(group);
            var button = ModeButton(content, takenOver ? "✓" : "○", 16, y + 4, 36,
                () => SetSourceTakenOver(source.Id, !takenOver), takenOver, 36);
            button.Name = "TransformationSourceToggle_" + source.Id.Replace('.', '_');
            button.ToggleMode = true;
            button.ButtonPressed = takenOver;
            button.Disabled = conflicting;
            button.AccessibilityName = (takenOver ? "✓  " : "+  ") + name;
            UiTooltip.Set(button, _text.Get(takenOver ? "query.transform.sources.release" : "query.transform.sources.takeover"));
            GameContentKind kind = source.Id.StartsWith("E.", StringComparison.Ordinal) ? GameContentKind.Event : GameContentKind.Relic;
            content.AddChild(new TextureRect
            {
                Position = new(64, y + 6), Size = new(32, 32), Texture = _icons.Resolve(source.Identity, kind, IconVariant.Small).Texture,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore
            });
            string origin = source.IsAncient ? "A" : source.Id.StartsWith("E.", StringComparison.Ordinal) ? "E" : "N";
            string stage = source.IsAncient && source.AncientAct > 0 ? _text.Format("query.ancient.act", source.AncientAct) + " · " : "";
            string? amount = SourceCount(source)?.ToString();
            var count = Text(content, amount is null ? "—" : (VariesByOpening(source) ? "≤" : "×") + amount, 0, y + 8, 1, 16, true);
            count.Size = new(Mathf.Ceil(count.GetThemeFont("font").GetStringSize(count.Text, fontSize: 16).X) + 2, 28);
            count.AccessibilityName = _text.Get("query.transform.result_count") + " · " + (amount ?? "—");
            var caption = Text(content, origin + " · " + stage + name, 108, y + 2, width - 312, 16);
            float nameWidth = Mathf.Ceil(caption.GetThemeFont("font").GetStringSize(caption.Text, fontSize: 16).X) + 2;
            caption.Size = new(Math.Max(1, Math.Min(nameWidth, width - 320 - count.Size.X)), 40);
            count.Position = new(caption.Position.X + caption.Size.X + 8, count.Position.Y);
            caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            caption.MaxLinesVisible = 2;
            caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.AccessibilityName = name;
            caption.MouseFilter = MouseFilterEnum.Ignore;
            if (participates) MainPanelTheme.SetColor(caption, "font_color", _p.Selected);
            Button(content, _text.Get("query.transform.sources.edit"), width - 192, y + 4, 176,
                () => { if (available) SourceEditorRequested?.Invoke(source);
                    else SourcePageRequested?.Invoke(source.IsAncient ? "ancient" : source.Id.StartsWith("E.", StringComparison.Ordinal) ? "events" : "neow"); }, false, 36);
            y += 44;
            if (!available || conflicting)
            {
                string issue = conflicting ? "query.transform.ancient.exclusive" : IsSourceDeclared(source.Id)
                    ? "query.transform.retained.source_missing" : "query.transform.retained.source_inactive";
                var conflict = Text(content, _text.Get(issue), 108, y + 4, width - 124, 15, true);
                conflict.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                conflict.ClipText = false;
                conflict.Size = new(width - 124, 40);
                y += 48;
            }
        }
        return y;
    }

    private float RenderAncientPremises(Control content, float width, float y, TransformationSearchSource source)
    {
        var premise = Text(content, _text.Get(VariesByOpening(source) ? "query.transform.ancient.premise.reward_opening" :
            source.AncientPremiseKey), 16, y + 6, width - 32, 15, true);
        premise.Name = "TransformationAncientPremise";
        premise.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        premise.ClipText = false;
        float height = Math.Max(24, premise.GetMinimumSize().Y);
        premise.Size = new(width - 32, height);
        return y + height + 12;
    }

    internal static TransformationSearchSource RetainedSource(string id) => id switch
    {
        "N.LeafyPoultice" => new(id, BaseGameModelKeys.Relics.LeafyPoultice, 2),
        "N.NewLeaf" => new(id, BaseGameModelKeys.Relics.NewLeaf, 1),
        "N.BonesLeafyNewLeaf" => new(id, BaseGameModelKeys.Relics.NeowsBones, 3),
        "N.BonesLeafyOther" or "N.BonesLeafyAnyCompanion" => new(id, BaseGameModelKeys.Relics.NeowsBones, 2),
        TransformationSearchSource.AstrolabeId => new(id, new("RELIC", "ASTROLABE"), 3),
        TransformationSearchSource.PandoraId => new(id, new("RELIC", "PANDORAS_BOX"), 0),
        _ => new(id, new ModelKey("EVENT", id.StartsWith("E.", StringComparison.Ordinal) ? id[2..] : id),
            id is "E.MORPHIC_GROVE" or "E.TRIAL" ? 2 : 1)
    };

    private string SourceName(TransformationSearchSource source)
    {
        if (source.Id == "N.BonesLeafyNewLeaf")
            return _names.Resolve(BaseGameModelKeys.Relics.NeowsBones, GameContentKind.Relic) + " · " +
                _names.Resolve(BaseGameModelKeys.Relics.LeafyPoultice, GameContentKind.Relic) + " + " +
                _names.Resolve(BaseGameModelKeys.Relics.NewLeaf, GameContentKind.Relic);
        if (source.Id == "N.BonesLeafyAnyCompanion")
            return _names.Resolve(BaseGameModelKeys.Relics.NeowsBones, GameContentKind.Relic) + " · " +
                _names.Resolve(BaseGameModelKeys.Relics.LeafyPoultice, GameContentKind.Relic);
        if (source.Id == "N.BonesLeafyOther")
            return _names.Resolve(BaseGameModelKeys.Relics.NeowsBones, GameContentKind.Relic) + " · " +
                _names.Resolve(BaseGameModelKeys.Relics.LeafyPoultice, GameContentKind.Relic) + " + " +
                (source.OtherRelic is { } other ? _names.Resolve(other, GameContentKind.Relic) : string.Empty);
        if (source.Id == "E.TRIAL") return _names.Resolve(source.Identity, GameContentKind.Event) + " · " + _text.Get("query.event.results.case_3") + " ×2";
        return _names.Resolve(source.Identity, source.Id.StartsWith("E.", StringComparison.Ordinal)
            ? GameContentKind.Event : GameContentKind.Relic);
    }

    private Button ModeButton(Control parent, string title, float x, float y, float width, Action action, bool active, float height = 40)
    {
        var button = Button(parent, title, x, y, width, action, false, height);
        _p.SetModeActive(button, active);
        return button;
    }

    private Button Button(Control parent, string title, float x, float y, float width, Action action, bool selected, float height)
    {
        Button button = _p.CompactButton(title, height, height < 32 ? 16 : 18, selected);
        button.Position = new(x, y);
        button.Size = new(width, height);
        button.CustomMinimumSize = new(0, height);
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }


    private Label Text(Control parent, string value, float x, float y, float width, int size, bool secondary = false)
    {
        Label label = _p.Label(value, size, secondary);
        label.Position = new(x, y);
        label.Size = new(width, 28);
        label.ClipText = true;
        parent.AddChild(label);
        return label;
    }

    private void AddLine(Control parent, float y, float width)
    {
        Color color = _p.Color(_p.Line);
        color.A *= .45f;
        parent.AddChild(new ColorRect { Position = new(8, y), Size = new(Math.Max(1, width - 16), 1), Color = color, MouseFilter = MouseFilterEnum.Ignore });
    }

}
