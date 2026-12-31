using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using static RolltheSpire2.Search.Selectivity.CombatCardOpeningSupport;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

/// <summary>
/// Card and potion predicates over the existing six-battle reward window.
/// </summary>
internal sealed partial class CombatRewardSearchEditor : Control
{
    internal RolltheSpire2.Ui.Workspace.SearchWorkspace? HintPreferences { get; init; }
    internal bool Professional { get; set; }
    internal Func<(bool Fixed, bool Any)>? OpeningPolicy { get; set; }
    internal Action<bool>? AcceptAnyOpening { get; set; }

    private readonly SearchEditorLayout _presentation = new();
    private const int MinimumBattleRange = 1, MaximumBattleRange = 6, DefaultBattleRange = 3;
    private readonly ModRuntimeSnapshot _runtime;
    private readonly ObjectPickerPanel _picker;
    private readonly Func<int, int, SearchQuery> _authoredOpening;
    private readonly WorkspacePalette _p = WorkspacePalette.MainPanel;
    private readonly IGameIconResolver _icons = new ReflectionGameIconResolver("combat-reward-prototype");
    private readonly Control _body = new();
    private readonly Dictionary<int, SeatDraft> _drafts = [];
    private readonly Dictionary<int, SeatDraft> _partyDrafts = [];
    private SeatDraft _draft = new();
    private IUiTextProvider _text = JsonUiTextProvider.CreateUi13("zh");
    private IGameContentNameResolver _names = RuntimeGameContentNameResolver.Create("zh");
    private CombatRewardSearchUiCatalog? _catalog { get => _draft.Catalog; set => _draft.Catalog = value; }
    private string _problem { get => _draft.Problem; set => _draft.Problem = value; }
    private Label? _notice;
    private int _players = 1;
    private bool _guideExpanded;

    private sealed class SeatDraft : Inputs
    {
        public string Context = string.Empty, Problem = string.Empty;
        public CombatRewardSearchUiCatalog? Catalog;
        public CustomRunSearchConfig? CatalogConfig;
        public ModelKey[] RewardRelics = [];
        public int Removed;
        public double NoticeSeconds;
        public string CardRangeProblem = string.Empty, PotionRangeProblem = string.Empty;
        public int Ascension;
        public CardOpeningProfiles CardOpenings;
        public bool CardSupportKnown => CardOpenings != CardOpeningProfiles.Unknown;
        public string SupportContext = string.Empty, CandidateContext = string.Empty;
        public Dictionary<string, CardSupport> SupportResults { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, IReadOnlyList<ModelKey>> CandidateResults { get; } = [];
    }

    private class Inputs
    {
        public bool Unordered = true;
        public int BattleRange = DefaultBattleRange;
        public ModelKey?[] Slots { get; } = new ModelKey?[MaximumBattleRange];
        public ModelKey?[] Relics { get; } = new ModelKey?[MaximumBattleRange];
        public int RelicRange = DefaultBattleRange;
        public bool RelicsUnordered = true;
        public int PotionRange = DefaultBattleRange;
        public int ExclusionBattleCount = DefaultBattleRange;
        public CombatCardCollectionMode CollectionMode;
        public RolltheSpire2.Core.Collections.CardCollectionSnapshot? ExcludedCollection;
        public CombatCardExclusionSearchCondition? Exclusion;
        public bool PotionsUnordered = true;
        public CombatPotionRewardSlotSearchCondition[] Potions { get; } = Enumerable.Range(0, MaximumBattleRange)
            .Select(_ => new CombatPotionRewardSlotSearchCondition(CombatPotionSlotRequirement.Neutral, null)).ToArray();
    }

    public CombatRewardSearchEditor(ModRuntimeSnapshot runtime, ObjectPickerPanel picker, Func<int, int, SearchQuery> authoredOpening)
    {
        _runtime = runtime;
        _picker = picker;
        _authoredOpening = authoredOpening;
        AddChild(_body);
    }

    public event Action? GuideRequested;

    internal void RegisterDrafts(WorkbenchDraftTable table) =>
        table.Register(table.Party ? _partyDrafts : _drafts, draft => (Inputs)draft);

    public void Refresh(string language, IUiTextProvider text, ModelKey character, int ascension,
        int players, int seat, SerializableUnlockState? unlocks = null, bool render = true, EditorRefreshContext? sharedContext = null)
    {
        _text = text;
        _collectionContent = sharedContext?.OrdinaryData?.RuntimeAuthority;
        _names = RuntimeGameContentNameResolver.Create(language);
        _players = players;
        var drafts = players > 1 ? _partyDrafts : _drafts;
        if (!drafts.TryGetValue(seat, out var draft)) drafts[seat] = draft = new SeatDraft();
        _draft = draft;
        var config = PlayConfig();
        if (config?.PausesCombatRewardFilters == true)
        {
            if (render) Render();
            return;
        }

        string unlockKey = sharedContext?.Key ?? (players == 1
            ? System.Text.Json.JsonSerializer.Serialize(SaveManager.Instance.GenerateUnlockStateFromProgress().ToSerializable())
            : unlocks is null ? "unread" : System.Text.Json.JsonSerializer.Serialize(unlocks));
        string context = $"{character}/{ascension}/{players}/{seat}/{unlockKey}";
        if (_draft.Context != context || _draft.CatalogConfig != config)
        {
            _draft.Context = context;
            _draft.CatalogConfig = config;
            _draft.RewardRelics = [];
            _catalog = null;
            _problem = string.Empty;
            try
            {
                if (players > 1 && unlocks is null)
                    _problem = _text.Get("query.combat.context.read_unlocks_required");
                else
                {
                    UnlockState resolved = sharedContext is not null ? UnlockState.FromSerializable(sharedContext.Unlocks) : players == 1
                        ? SaveManager.Instance.GenerateUnlockStateFromProgress()
                        : UnlockState.FromSerializable(unlocks!);
                    _catalog = CombatRewardSearchUiCatalog.CaptureForPicker(
                        _runtime, character, ascension, players, seat, resolved, BindCustomPools(sharedContext, config), config);
                    if (!_catalog.CardCatalogAvailable) _problem = _text.Get("query.combat.context.catalog_unavailable");

                }
            }
            catch (Exception exception)
            {
                _catalog = null;
                _problem = _text.Get("query.combat.context.catalog_unavailable");
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "EditorCatalogCaptureFailed", "CombatRewardEditorPrototype", "PickerCatalog", "issues.capture_failed", Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning);
            }
        }
        RefreshCardSupport(ascension, players, seat, sharedContext?.Authority);
        if (render) Render();
    }

    public override void _Process(double delta)
    {
        if (!Visible || _draft.NoticeSeconds <= 0) return;
        _draft.NoticeSeconds -= delta;
        if (_draft.NoticeSeconds <= 0) { _draft.Removed = 0; if (GodotObject.IsInstanceValid(_notice)) _notice!.Hide(); }
    }

    private void Render()
    {
        _presentation.Begin();
        bool paused = PlayConfig()?.PausesCombatRewardFilters == true;
        SearchEditorViewport.ClearPage(_body, keepViewports: !paused);
        _body.Size = Size;
        if (paused)
        {
            Text(_body, _text.Get("query.domain.combat_rewards"), 0, 0, Size.X, 24);
            var message = Text(_body, _text.Get("query.combat.paused_hunter"), 0, 44, Size.X - 16, 17, true);
            message.Name = "CombatRewardsPaused";
            message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            message.ClipText = false;
            _presentation.Finish();
            return;
        }
        var guide = FamilyGuide(_body, Size.X - 20);
        var content = SearchEditorViewport.Rebuild(_body, guide, "ConditionViewport", 0, Size.X, Size.X - 20);
        RenderAuthoring(content, Size.X - 28);
        _presentation.Finish();
        if (_draft.Removed > 0)
        {
            _notice = Text(_body, _text.Format("query.combat.notice.removed_invalid", _draft.Removed), 0, Size.Y - 28, Size.X - 16, 17, true);
            _notice.ZIndex = 10;
        }
    }

    private VBoxContainer FamilyGuide(Control host, float width) => SearchEditorGuide.Build(_text, HintPreferences,
        host, _p, width, _text.Get("query.combat.guide.title"),
        _draft.Exclusion is not null ? "hint.search.collection" :
            PlayConfig()?.Has("VINTAGE") == true ? "hint.search.vintage" :
            !_draft.Unordered || (Professional && !_draft.PotionsUnordered) ? "hint.search.specific" : "hint.search.combat",
        [_text.Get(PlayConfig()?.Has("VINTAGE") == true ? "query.combat.guide.vintage_usage" : Professional ? "query.combat.guide.usage" : "query.simple.combat"),
            _text.Get("query.combat.guide.summary"),
            _text.Get("query.combat.guide.legality"),
            _text.Get("query.combat.mode.specific_tooltip"), _text.Get("query.combat.mode.unordered_tooltip"),
            _text.Get("query.combat.cards.slot_tooltip"),
            Professional ? _text.Get("query.combat.potions.requirement_tooltip") : string.Empty,
            Professional ? _text.Get("query.combat.exclusion.scope") : string.Empty,
            _players == 1 && PlayConfig()?.Modifiers.Length is not > 0 ? _text.Get("query.combat.guide.opening") : string.Empty],
        _guideExpanded, () => { _guideExpanded = !_guideExpanded; Render(); }, () => GuideRequested?.Invoke());

    private void RenderAuthoring(Control content, float width)
    {
        bool vintage = PlayConfig()?.Has("VINTAGE") == true;
        if (OpeningPolicy?.Invoke() is { } policy && (Professional || policy.Any))
        {
            var (fixedOpening, any) = policy;
            var option = new CheckButton { Name = "SettingsAnyCombatRewardOpening",
                Text = _text.Get(fixedOpening ? "query.combat.fixed_opening" : "query.combat.any_opening"),
                // Reserve the switch at the right edge even when a translation is long.
                ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                Position = new(626, 0), Size = new(width - 642, 36), Disabled = fixedOpening };
            option.AddThemeFontSizeOverride("font_size", 16);
            option.SetPressedNoSignal(any);
            option.Toggled += enabled => AcceptAnyOpening?.Invoke(enabled);
            content.AddChild(option);
        }
        if (vintage)
            RenderRelicRewards(content, width);
        else
        {
            RenderRewardControls(content, "query.combat.cards.title", 0, _draft.BattleRange, _draft.Unordered,
                SetBattleRange, SetMode, "CombatCardSpecificMode");
            RenderCards(content, width);
            if (_draft.Relics.Any(k => k.HasValue))
                AddConflict(content, width, _text.Get("editor.relic_targets_require_vintage"),
                    () => Array.Clear(_draft.Relics));
        }
        float potionTop = content.CustomMinimumSize.Y;
        _presentation.Section(content, 0, potionTop);
        if (Professional || _draft.Potions.Any(potion => !potion.IsNeutral))
        {
            RenderPotions(content, width, potionTop);
            _presentation.Section(content, potionTop, content.CustomMinimumSize.Y);
        }
        float exclusionTop = content.CustomMinimumSize.Y;
        if (Professional && !vintage || _draft.Exclusion != null)
        {
            RenderCardExclusion(content, width, exclusionTop);
            _presentation.Section(content, exclusionTop, content.CustomMinimumSize.Y);
        }
    }

    private const float ModeLeft = 450;
    private const float SlotGap = 12;
    private const float SlotTop = 48;
    private static float TargetWidth(float width, int columns) =>
        MathF.Floor((width - 32 - SlotGap * (columns - 1)) / columns);

    private void RenderRange(Control content, string title, float top, int count, Action<int> setRange, string prefix)
    {
        Text(content, _text.Get(title), 16, top + 4, 192, 18);
        var decrease = Button(content, "−", 214, top, 38, () => setRange(count - 1), false, 36);
        decrease.Name = prefix + "Decrease";
        decrease.AccessibilityName = _text.Get("query.combat.range.decrease");
        decrease.Disabled = count <= MinimumBattleRange;
        var range = Text(content, count == 1 ? _text.Get("query.combat.range.first") :
            _text.Format("query.combat.range.count", count), 252, top + 4, 140, 16);
        range.Name = prefix + "Range";
        range.HorizontalAlignment = HorizontalAlignment.Center;
        var increase = Button(content, "+", 392, top, 38, () => setRange(count + 1), false, 36);
        increase.Name = prefix + "Increase";
        increase.AccessibilityName = _text.Get("query.combat.range.increase");
        increase.Disabled = count >= MaximumBattleRange;
    }

    private void RenderRewardControls(Control content, string title, float top, int battleRange, bool unordered,
        Action<int> setRange, Action<bool> setMode, string modeName)
    {
        RenderRange(content, title, top, battleRange, setRange, modeName);
        bool ordered = !unordered;
        var specific = ModeButton(content, (ordered ? "✓  " : "○  ") + _text.Get("query.combat.mode.specific"),
            ModeLeft, top, 164, () => setMode(!unordered), ordered, 36);
        specific.Name = modeName;
        specific.AddThemeFontSizeOverride("font_size", 16);
        specific.ToggleMode = true;
        specific.ButtonPressed = ordered;
    }

    private void RenderCards(Control content, float width)
    {
        string feasibility = string.IsNullOrWhiteSpace(_problem) ? CardFeasibilityNotice : _problem;
        float labelTop = SlotTop, tileTop = SlotTop + 30;
        if (_draft.CardRangeProblem.Length > 0)
        {
            var rangeNotice = Text(content, _draft.CardRangeProblem, 16, labelTop, width - 32, 16, true);
            rangeNotice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            rangeNotice.ClipText = false;
            rangeNotice.Size = new(width - 32, 44);
            labelTop += 56; tileTop += 56;
        }
        if (feasibility.Length > 0)
        {
            var note = Text(content, feasibility, 16, labelTop, width - 32, 16, true);
            note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            note.ClipText = false;
            note.Size = new(width - 32, 44);
            labelTop += 56; tileTop += 56;
        }
        float cellWidth = TargetWidth(width, Math.Max(3, _draft.BattleRange));
        for (int i = 0; i < _draft.BattleRange; i++)
        {
            float left = 16 + i * (cellWidth + SlotGap);
            var label = Text(content, _text.Format(_draft.Unordered ? "query.combat.potions.target" : "query.combat.battle", i + 1),
                left, labelTop, cellWidth, 16, true);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MouseFilter = MouseFilterEnum.Pass;
            AddSlot(content, i, left, tileTop, cellWidth);
        }
        content.CustomMinimumSize = new(width, tileTop + WorkspaceResultTile.CompactHeight +
            (HasImpossibleCardSelection ? 36 : 8));
    }

    private void AddSlot(Control parent, int index, float x, float y, float cellWidth)
    {
        if (!_draft.Slots[index].HasValue)
        {
            var add = Button(parent, _text.Get("query.combat.cards.add"), x, y, cellWidth,
                () => OpenPicker(index), false, 64);
            add.AddThemeFontSizeOverride("font_size", 16);
            add.Disabled = _catalog?.CardCatalogAvailable != true;
            add.AccessibilityName = _text.Get("picker.any_choose_result");
            add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
            return;
        }
        var tile = new WorkspaceResultTile(_p, _icons, _names, _text, _draft.Slots[index],
            GameContentKind.Card, () => OpenPicker(index), () => { _draft.Slots[index] = null; _draft.CardRangeProblem = string.Empty; Render(); }, compact: true, compactWidth: cellWidth)
        { Position = new(x, y) };
        parent.AddChild(tile);
        if (HasImpossibleCardSelection)
        {
            string issue = _catalog?.CardSupportProofAvailable == true
                ? _text.Get("editor.target_conflict")
                : _text.Get("editor.model_impossible");
            Text(parent, issue, x, y + WorkspaceResultTile.CompactHeight + 2, cellWidth, 14, true);
        }
    }

    private void OpenPicker(int index)
    {
        if (_catalog is null || !_catalog.CardCatalogAvailable) return;
        var candidates = ResidualCandidates(index);
        CardPickerContext context = _catalog.CreateCardPickerContext($"combat-reward-v13:battle:{index + 1}", candidates);
        var draft = _draft;
        _picker.Open(new(candidates, key => { draft.Slots[index] = key; draft.CardRangeProblem = string.Empty; Render(); },
            _names, _text, _icons, _ => "Other", context, _catalog.MultiplayerOnlyCards, _players));
    }

    private void SetMode(bool unordered)
    {
        if (_draft.Unordered == unordered) return;
        _draft.Unordered = unordered;
        Render();
    }

    private void SetBattleRange(int value)
    {
        int next = Math.Clamp(value, MinimumBattleRange, MaximumBattleRange);
        if (next == _draft.BattleRange) return;
        int required = Array.FindLastIndex(_draft.Slots, key => key.HasValue) + 1;
        if (next < required)
        {
            _draft.CardRangeProblem = _text.Format("query.combat.cards.range.targets_preserved", required);
            Render();
            return;
        }
        _draft.BattleRange = next;
        _draft.CardRangeProblem = string.Empty;
        Render();
    }

    private Button ModeButton(Control parent, string title, float x, float y, float width, Action action, bool active, float height = 40)
    {
        var button = Button(parent, title, x, y, width, action, false, height);
        _p.SetModeActive(button, active, inset: true);
        return button;
    }

    private Button Button(Control parent, string title, float x, float y, float width, Action action, bool selected, float height = 40)
    {
        var button = _p.CompactButton(title, height, height < 32 ? 16 : 18, selected, inset: title.Length != 0);
        button.Position = new(x, y);
        button.CustomMinimumSize = new(0, height);
        button.Size = new(width, height);
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private Label Text(Control parent, string value, float x, float y, float width, int size, bool secondary = false)
    {
        var label = _p.Label(value, size, secondary);
        label.Position = new(x, y);
        label.Size = new(width, 28);
        label.ClipText = true;
        parent.AddChild(label);
        return label;
    }

}
