using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using RolltheSpire2.Search.Contracts;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search.Event;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class EventSearchEditor : Control
{
    internal RolltheSpire2.Ui.Workspace.SearchWorkspace? HintPreferences { get; init; }
    internal bool Professional { get; set; }

    private readonly SearchEditorLayout _presentation = new();
    private readonly ModRuntimeSnapshot _runtime;
    private readonly WorkspacePalette _p = WorkspacePalette.MainPanel;
    private readonly EventThumbnailProvider _thumbnails = new();
    private readonly IGameIconResolver _icons = new ReflectionGameIconResolver("event-editor-prototype");
    private readonly Control _body = new();
    private ScrollContainer? _editorScroll;
    private readonly Dictionary<int, SeatDraft> _drafts = [];
    private readonly Dictionary<int, SeatDraft> _partyDrafts = [];
    private readonly List<QueueCondition> _partyQueue = [];
    private List<QueueCondition> QueueConditions => _queuePickerPlayers > 1 ? _partyQueue : _draft.QueueConditions;
    private SeatDraft _draft = new();
    private IUiTextProvider _text = JsonUiTextProvider.CreateUi13("zh");
    private IUiTextProvider _occurrenceText = JsonUiTextProvider.CreatePredictorUi13("zh");
    private IGameContentNameResolver _names = RuntimeGameContentNameResolver.Create("zh");
    private bool _guideExpanded;
    private int _activeSeat;
    private readonly UnknownRoomPrefixEditorState _partyUnknownPrefix = new();
    internal UnknownRoomPrefixEditorState UnknownRoomPrefix => _draft.UnknownPrefix;

    private sealed record QueueCondition(int Act, int Position, bool Exact, bool Excluded, ModelKey Event);

    private sealed class SeatDraft
    {
        public string Context = string.Empty;
        public EventSequenceSearchUiCatalog Catalog = EventSequenceSearchUiCatalog.Empty(
            RuntimeProfileId.Unsupported, "event-template-uninitialized");
        public int ExpandedCondition = -1;
        public int QueueAct = 1;
        public int QueuePosition = 3;
        public bool QueueAdvanced;
        public bool QueueExact;
        public bool QueueExcluded;
        public UnknownRoomPrefixEditorState UnknownPrefix { get; } = new();
        public int UnknownEventPrefixCount { get => UnknownPrefix.EventCount; set => UnknownPrefix.EventCount = value; }
        public int UnknownMonsterPrefixCount { get => UnknownPrefix.MonsterCount; set => UnknownPrefix.MonsterCount = value; }
        public List<QueueCondition> QueueConditions { get; } = [];
        public ModelKey? SelectedEvent;
        public ModelKey? CharacterColor;
        public int TrialCase = -1;
        public int TinkerType = -1;
        public string? TinkerEffect;
        public HashSet<string> PrototypeTargets { get; } = [];
        public Dictionary<EventResultConditionKind, ModelKey?[]> Results { get; } = [];
        public List<EventResultSearchCondition> OpportunityResults { get; } = [];
        public EventResultConditionKind? DollMode;
        public int CrystalDivinations = 3;
        public Core.Effects.Snapshots.NeowEffectAuthoritySnapshot? CrystalEffects;
        public ModelKey CrystalCharacter;
        public CrystalSphereSearchRelics CrystalRelics;
        public HashSet<string> InactiveResultEvents { get; } = new(StringComparer.Ordinal);
        public Func<int, IReadOnlyList<ModelKey>> TransformCandidates = _ => [];
        public IReadOnlyDictionary<ModelKey, CardPickerCandidateMetadata> CardPickerMetadata =
            new Dictionary<ModelKey, CardPickerCandidateMetadata>(ModelKeyComparer.Instance);
        public IReadOnlySet<ModelKey> MultiplayerOnlyCards = new HashSet<ModelKey>(ModelKeyComparer.Instance);
    }

    public EventSearchEditor(ModRuntimeSnapshot runtime)
    {
        _runtime = runtime;
        AddChild(_body);
        AddChild(_queuePickerOverlay);
        SetProcessUnhandledKeyInput(true);
    }

    public event Action? GuideRequested;
    public event Action? QueueChanged;
    public event Action? UnknownRoomPrefixChanged;
    public event Action<string>? TransformationRequested;
    internal Func<int, string, bool>? TransformTakenOver { get; set; }
    internal IEnumerable<string> DeclaredTransformationSourceIds(int seat) =>
        _drafts.TryGetValue(seat, out var draft)
            ? draft.QueueConditions.Where(condition => !condition.Excluded && condition.Event.Entry is
                "MORPHIC_GROVE" or "AROMA_OF_CHAOS" or "WHISPERING_HOLLOW" or "SYMBIOTE" or "TRIAL")
                .Select(condition => "E." + condition.Event.Entry).Distinct(StringComparer.Ordinal)
            : [];
    internal IReadOnlyList<TransformationSearchSource> TransformationSources(int seat)
    {
        bool party = _queuePickerPlayers > 1;
        if (!(party ? _partyDrafts : _drafts).TryGetValue(seat, out var draft)) return [];
        string[] supported = ["MORPHIC_GROVE", "AROMA_OF_CHAOS", "WHISPERING_HOLLOW", "SYMBIOTE", "TRIAL"];
        var independent = draft.Results.Where(pair => EventResultTransformSemantics.IsTransform(pair.Key) &&
                pair.Value.Any(key => key.HasValue) && !draft.InactiveResultEvents.Contains(ResultEventId(pair.Key)))
            .Select(pair => ResultEventId(pair.Key)).ToHashSet(StringComparer.Ordinal);
        return (party ? _partyQueue : draft.QueueConditions).Where(condition => !condition.Excluded &&
                supported.Contains(condition.Event.Entry, StringComparer.Ordinal) &&
                draft.Catalog.CandidatesForAct(condition.Act).Any(candidate => candidate.EventKey == condition.Event))
            .OrderBy(condition => condition.Act)
            .Select(condition => new TransformationSearchSource("E." + condition.Event.Entry,
                condition.Event, condition.Event.Entry is "MORPHIC_GROVE" or "TRIAL" ? 2 : 1)
            { EventAct = condition.Act, HasIndependentResult = independent.Contains(condition.Event.Entry) })
            .DistinctBy(source => source.Id).ToArray();
    }

    internal object SharedInputs => new { Queue = _partyQueue, _partyUnknownPrefix.EventCount, _partyUnknownPrefix.MonsterCount };

    internal void RegisterDrafts(WorkbenchDraftTable table) =>
        table.Register(table.Party ? _partyDrafts : _drafts, draft => new
        {
            draft.QueueConditions, draft.UnknownEventPrefixCount, draft.UnknownMonsterPrefixCount, draft.Results,
            draft.OpportunityResults, draft.InactiveResultEvents, draft.CharacterColor, draft.TrialCase,
            draft.TinkerType, draft.TinkerEffect, draft.PrototypeTargets, draft.CrystalDivinations, draft.CrystalRelics
        });

    public void Refresh(string language, IUiTextProvider text, ModelKey character, int ascension,
        int players, int seat, SerializableUnlockState? unlocks = null, bool render = true,
        Core.Authority.RuntimeContextAuthoritySnapshot? partyAuthority = null, EditorRefreshContext? sharedContext = null)
    {
        CloseQueuePicker();
        _text = text;
        _occurrenceText = JsonUiTextProvider.CreatePredictorUi13(language);
        _names = RuntimeGameContentNameResolver.Create(language);
        _queuePickerPlayers = players;
        _activeSeat = seat;
        var drafts = players > 1 ? _partyDrafts : _drafts;
        if (!drafts.TryGetValue(seat, out SeatDraft? draft)) drafts[seat] = draft = new SeatDraft();
        _draft = draft;
        partyAuthority = sharedContext?.Authority ?? partyAuthority;
        var seatUnlocks = sharedContext?.Unlocks ?? (players == 1
            ? SaveManager.Instance.GenerateUnlockStateFromProgress().ToSerializable()
            : unlocks);
        string unlockKey = sharedContext?.Key ?? (seatUnlocks is null ? "unread" : System.Text.Json.JsonSerializer.Serialize(seatUnlocks));
        string context = $"{character}/{ascension}/{players}/{seat}/{unlockKey}/{partyAuthority?.WorldSnapshotFingerprint}";
        if (_draft.Context != context)
        {
            _draft.Context = context;
            try
            {
                if (seatUnlocks is null)
                    _draft.Catalog = EventSequenceSearchUiCatalog.Empty(
                        _runtime.Profile.ProfileId, "event-template-unlocks-unread");
                else
                {
                    var world = partyAuthority?.WorldAuthority;
                    if (partyAuthority is null)
                    {
                        string seed = ProfileSeedGenerator.CreateProbeSeed(_runtime.Profile);
                        world = ReflectionNeowEffectSnapshotAdapter.CaptureWorld(_runtime.Profile, seed,
                            CharacterIdentity.FromKey(character), ascension, players, seat, noRunModifiers: true,
                            effects: null, gameVersion: _runtime.Detection.DisplayVersion, explicitUnlockState: UnlockState.FromSerializable(seatUnlocks));
                    }
                    _draft.Catalog = EventSequenceSearchUiCatalog.FromAuthority(_runtime.Profile.ProfileId, world);
                }
            }
            catch (Exception exception)
            {
                _draft.Catalog = EventSequenceSearchUiCatalog.Empty(
                    _runtime.Profile.ProfileId, "event-template-catalog-unavailable");
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "EditorCatalogCaptureFailed", "EventEditorPrototype", "PickerCatalog", "issues.capture_failed", Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning);
            }
            try
            {
                CaptureResultPools(character, ascension, players, seat, partyAuthority,
                    seatUnlocks is null ? null : UnlockState.FromSerializable(seatUnlocks), sharedContext?.OrdinaryData);
            }
            catch (Exception exception)
            {
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "EditorCatalogCaptureFailed", "EventEditorPrototype",
                    "ResultPools", "issues.capture_failed", Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning);
            }
        }
        if (render) Render();
    }

    private void Render()
    {
        _presentation.Begin();
        int scrollTop = _editorScroll is not null && GodotObject.IsInstanceValid(_editorScroll) ? _editorScroll.ScrollVertical : 0;
        Clear(_body);
        _body.Size = Size;
        VBoxContainer guide = FamilyGuide(_body, Size.X - 20);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        void Layout()
        {
            float top = guide.Size.Y + 12;
            scroll.Position = new(0, top);
            scroll.Size = new(Size.X, Math.Max(0, Size.Y - top));
        }
        guide.Resized += Layout;
        Layout();
        _body.AddChild(scroll);
        var content = new Control { CustomMinimumSize = new(Size.X - 20, 1) };
        scroll.AddChild(content);
        float width = Size.X - 28;

        float queueTop = 0;
        if (_queuePickerPlayers == 1)
        {
            Text(content, _text.Get("query.unknown.prefix.title"), 16, 4, 240, 16, true);
            QueueOptions(content, _draft.UnknownPrefix.Options(_text),
                _draft.UnknownPrefix.Selection, 270, 0, Math.Max(180, Math.Min(360, width - 286)), index =>
                { _draft.UnknownPrefix.Select(index); UnknownRoomPrefixChanged?.Invoke(); Render(); }).Name = "FirstActUnknownEventPrefix";
            queueTop = 44;
        }
        float bottom = RenderQueue(content, width, queueTop);
        content.CustomMinimumSize = new(width, bottom + 12);
        _presentation.Finish();
        _editorScroll = scroll;
        if (scrollTop > 0) scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollTop);
    }

    private string EventTopic()
    {
        if (_queuePickerPlayers == 1 && _draft.UnknownPrefix.Selection != 0) return "hint.search.unknown";
        if (StoredResultEvents().Any(id => !QueueConditions.Any(c => !c.Excluded && c.Event.Entry == id)))
            return "hint.search.restore_event";
        if (_queuePickerPlayers == 1 && _draft.SelectedEvent is { } key && StarterDeckReplaced?.Invoke() != true &&
            TransformationSources(_activeSeat).Any(s => s.Identity == key)) return "hint.search.event_transform";
        return "hint.search.event";
    }

    private VBoxContainer FamilyGuide(Control host, float width) =>
        SearchEditorGuide.Build(_text, HintPreferences, host, _p, width, _text.Get("query.event.guide.title"),
            EventTopic(),
            [_text.Get("query.event.guide.usage"), _text.Get("query.event.guide.boundary"),
                .. _queuePickerPlayers == 1
                    ? new[] { _text.Get("query.event.unknown.title") + "\n" + _text.Get("query.event.unknown.premise") }
                    : Array.Empty<string>()],
            _guideExpanded, () => { _guideExpanded = !_guideExpanded; Render(); }, () => GuideRequested?.Invoke());

    private float RenderResultEditor(Control content, float width, float top, bool inline = false)
    {
        if (_draft.SelectedEvent is not { } selected)
        {
            Text(content, _text.Get("query.event.results.none"), 0, top, width, 16, true);
            return top + 36;
        }

        const float identityWidth = 216;
        float editorLeft = inline ? 16 : 248;
        if (!inline)
        {
            Text(content, _names.Resolve(selected, GameContentKind.Event), 0, top, identityWidth, 19);
            var portrait = new EventThumbnailView(_thumbnails.Resolve(selected), new Vector2(196, 132),
                EventThumbnailPresentation.Contain) { Position = new Vector2(0, top + 34) };
            content.AddChild(portrait);
        }

        float editorTop = top + 2;
        float editorWidth = width - editorLeft - 16;
        EventResultPrototypeDescriptor? descriptor = ResultDescriptor(selected);
        float editorBottom = descriptor?.EditorKind switch
        {
            EventResultPrototypeEditorKind.FakeMerchantRelic => RenderSingleObjectEditor(content, editorLeft, editorTop,
                "query.event.results.fake_relic"),
            EventResultPrototypeEditorKind.SingleTransform => RenderTransformEditor(content, editorLeft, editorTop, 1),
            EventResultPrototypeEditorKind.DoubleTransform => RenderTransformEditor(content, editorLeft, editorTop, 2),
            EventResultPrototypeEditorKind.TrashHeap => RenderTrashHeapEditor(content, editorLeft, editorTop),
            EventResultPrototypeEditorKind.CharacterColor => RenderCharacterColorEditor(content, editorLeft, editorTop),
            EventResultPrototypeEditorKind.Trial => RenderTrialResults(content, selected, editorLeft, editorTop, editorWidth),
            EventResultPrototypeEditorKind.TinkerTime => RenderTinkerTimeEditor(content, editorLeft, editorTop),
            EventResultPrototypeEditorKind.DollRoom => RenderDollResults(content, editorLeft, editorTop, editorWidth),
            EventResultPrototypeEditorKind.MuseumOfTorture => RenderOpportunityRelics(content, editorLeft, editorTop, editorWidth,
                EventResultConditionKind.MuseumOfTortureOfferedRelic),
            EventResultPrototypeEditorKind.ThermaeNonupeipe => RenderOpportunityRelics(content, editorLeft, editorTop, editorWidth,
                EventResultConditionKind.ThermaeNonupeipeDrinkRelic),
            EventResultPrototypeEditorKind.CrystalSphere => RenderCrystalResults(content, selected, editorLeft, editorTop, editorWidth),
            EventResultPrototypeEditorKind.RelicRarity => RenderRarityResults(content, selected, editorLeft, editorTop, editorWidth),
            _ => RenderRetainedOpportunities(content, selected, editorLeft, editorTop, editorWidth)
        };
        float bottom = Math.Max(top + (inline ? 32 : 178), editorBottom);
        if (!inline) AddLine(content, identityWidth + 12, top, 1, bottom - top);
        return bottom + 8;
    }

    private float RenderSingleObjectEditor(Control content, float x, float y, string labelKey)
    {
        Text(content, _text.Get(labelKey), x, y, 220, 16, true);
        ResultTile(content, x, y + 28, EventResultConditionKind.FakeMerchantOfferedFakeRelic);
        return y + 108;
    }

    internal Func<bool>? StarterDeckReplaced { get; set; }

    private float RenderTransformEditor(Control content, float x, float y, int slots)
    {
        if (StarterDeckReplaced?.Invoke() == true)
        {
            Text(content, _text.Get("query.custom.starter_targets_paused"), x, y, 480, 16, true);
            return y + 48;
        }
        Text(content, _text.Get("query.event.results.transform_targets"), x, y, 220, 16, true);
        if (_draft.SelectedEvent is { } selected &&
            TransformTakenOver?.Invoke(_activeSeat, "E." + selected.Entry) == true)
        {
            Text(content, _text.Get("query.transform.managed"), x, y + 32, 320, 16, true);
            return y + 82;
        }
        var kind = _draft.SelectedEvent?.Entry switch {
            "MORPHIC_GROVE" => EventResultConditionKind.MorphicGroveGroupInitialBasicsContains,
            "SYMBIOTE" => EventResultConditionKind.SymbioteInitialBasicTransform,
            "AROMA_OF_CHAOS" => EventResultConditionKind.AromaOfChaosInitialBasicTransform,
            "WHISPERING_HOLLOW" => EventResultConditionKind.WhisperingHollowInitialBasicTransform,
            _ => throw new InvalidOperationException("EventResult.TransformOutsideWhitelist") };
        TransformPremise(content, _draft.SelectedEvent!.Value.Entry, x, y + 26);
        ResultTile(content, x, y + 96, kind);
        if (slots == 2) ResultTile(content, x + WorkspaceResultTile.CompactWidth + 12, y + 96, kind, 1);
        return y + 176;
    }

    private void TransformPremise(Control content, string eventId, float x, float y)
    {
        string premise = _text.Get("query.event.transform.premise." + eventId);
        Label label = Text(content, premise, x, y, 400, 14, true);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.Size = new(400, 62);
        label.MouseFilter = MouseFilterEnum.Pass;
        UiTooltip.Set(label, premise);
    }

    private float RenderTrashHeapEditor(Control content, float x, float y)
    {
        Text(content, _text.Get("query.event.results.card_target"), x, y, 120, 16, true);
        ResultTile(content, x, y + 28, EventResultConditionKind.TrashHeapGrabCard);
        float relicLeft = x + WorkspaceResultTile.CompactWidth + 12;
        Text(content, _text.Get("query.event.results.relic_target"), relicLeft, y, 120, 16, true);
        ResultTile(content, relicLeft, y + 28, EventResultConditionKind.TrashHeapDiveRelic);
        return y + 108;
    }

    private float RenderCharacterColorEditor(Control content, float x, float y)
    {
        Text(content, _text.Get("query.event.results.character_color"), x, y, 180, 16, true);
        var characters = ColorChoices();
        for (int index = 0; index < characters.Length; index++)
        {
            ModelKey key = characters[index];
            string name = _names.Resolve(key, GameContentKind.Character);
            var button = Button(content, string.Empty, x + index * 62, y + 32, 54,
                () => { _draft.CharacterColor = _draft.CharacterColor == key ? null : key; Render(); },
                _draft.CharacterColor == key, 54);
            button.Name = "EventColor_" + key.Entry;
            button.AccessibilityName = name;
            AddPicture(button, key, GameContentKind.Character, IconVariant.CharacterPortrait, 7, 7, 40);
            if (button.GetChildCount() == 0) { button.Text = name; button.ClipText = true; }
        }
        if (_draft.CharacterColor is { } retained && !characters.Contains(retained))
        {
            string name = _names.Resolve(retained, GameContentKind.Character);
            var button = Button(content, _text.Format("query.event.results.retained_color", name), x, y + 96, 360,
                () => { _draft.CharacterColor = null; Render(); }, true, 38);
            button.Name = "EventRetainedColor";
            return y + 148;
        }
        return y + 100;
    }

    private float RenderTrialEditor(Control content, float x, float y)
    {
        if (StarterDeckReplaced?.Invoke() != true && TransformTakenOver?.Invoke(_activeSeat, "E.TRIAL") == true)
        {
            Text(content, _text.Get("query.transform.managed") + " · " + _text.Get("query.event.results.case_3"), x, y, 440, 16, true);
            return y + 82;
        }
        Text(content, _text.Get("query.event.results.trial_case"), x, y, 130, 16, true);
        float[] caseWidths = [142, 142, 190];
        float caseLeft = x;
        for (int index = 0; index < 3; index++)
        {
            int captured = index;
            Button(content, _text.Get($"query.event.results.case_{index + 1}"), caseLeft, y + 30, caseWidths[index], () =>
            {
                _draft.TrialCase = _draft.TrialCase == captured ? -1 : captured;
                if (_draft.TrialCase != 2 && StarterDeckReplaced?.Invoke() != true)
                {
                    _draft.Results.Remove(EventResultConditionKind.TrialNondescriptInitialBasicsContains);
                }
                Render();
            }, _draft.TrialCase == index, 38);
            caseLeft += caseWidths[index] + 10;
        }
        if (_draft.TrialCase != 2) return y + 76;
        float transformTop = y + 86;
        if (StarterDeckReplaced?.Invoke() == true)
        {
            Text(content, _text.Get("query.custom.starter_targets_paused"), x, transformTop, 480, 16, true);
            return transformTop + 48;
        }
        Text(content, _text.Get("query.event.results.transform_targets"), x, transformTop, 180, 16, true);
        TransformPremise(content, "TRIAL", x, transformTop + 26);
        ResultTile(content, x, transformTop + 96, EventResultConditionKind.TrialNondescriptInitialBasicsContains);
        ResultTile(content, x + WorkspaceResultTile.CompactWidth + 12, transformTop + 96, EventResultConditionKind.TrialNondescriptInitialBasicsContains, 1);
        return transformTop + 176;
    }

    private float RenderTinkerTimeEditor(Control content, float x, float y)
    {
        Text(content, _text.Get("query.event.results.target_type"), x, y, 160, 16, true);
        for (int index = 0; index < 3; index++)
        {
            int captured = index;
            Button(content, _text.Get($"query.event.results.card_type_{index + 1}"), x + index * 104, y + 30, 94, () =>
            {
                _draft.TinkerType = _draft.TinkerType == captured ? -1 : captured;
                IReadOnlyList<string> legal = EventResultPrototypeWhitelist.TinkerEffects(_draft.TinkerType);
                if (_draft.TinkerEffect is not null && !legal.Contains(_draft.TinkerEffect, StringComparer.Ordinal))
                    _draft.TinkerEffect = null;
                Render();
            }, _draft.TinkerType == index, 38);
        }
        if (_draft.TinkerType < 0) return y + 76;
        float effectTop = y + 86;
        Text(content, _text.Get("query.event.results.target_effect"), x, effectTop, 160, 16, true);
        IReadOnlyList<string> effects = EventResultPrototypeWhitelist.TinkerEffects(_draft.TinkerType);
        for (int index = 0; index < effects.Count; index++)
        {
            string effect = effects[index];
            Button(content, _text.Get($"query.event.results.rider.{effect}"), x + index * 128, effectTop + 30, 118,
                () => { _draft.TinkerEffect = _draft.TinkerEffect == effect ? null : effect; Render(); },
                _draft.TinkerEffect == effect, 38);
        }
        return effectTop + 76;
    }

    private void AddEventTile(Control content, ModelKey key, int index, float x, float y, int columns,
        bool selected, Action action)
    {
        const float width = 96, height = 80, gap = 8;
        var button = Button(content, string.Empty, x + index % columns * (width + gap),
            y + index / columns * (height + gap), width, action, selected, height);
        Label label = Text(button, _names.Resolve(key, GameContentKind.Event), 4, 2, width - 8, 12);
        label.Size = new(width - 8, 18);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.MouseFilter = MouseFilterEnum.Ignore;
        button.AddChild(new EventThumbnailView(_thumbnails.Resolve(key), new Vector2(62, 52),
            EventThumbnailPresentation.PickerSquareCrop) { Position = new Vector2(17, 24) });
    }

    private void PrototypeResultTile(Control content, float x, float y, string stateKey)
    {
        bool selected = _draft.PrototypeTargets.Contains(stateKey);
        PrototypeResultTile(content, x, y, selected, () =>
        {
            if (!_draft.PrototypeTargets.Add(stateKey)) _draft.PrototypeTargets.Remove(stateKey);
            Render();
        });
    }

    private void PrototypeResultTile(Control content, float x, float y, bool selected, Action action)
    {
        Button tile = ModeButton(content, selected ? "✓" : "+", x, y, WorkspaceResultTile.CompactWidth,
            action, selected, WorkspaceResultTile.CompactHeight);
        tile.AddThemeFontSizeOverride("font_size", selected ? 24 : 30);
    }

    private void AddPicture(Control parent, ModelKey key, GameContentKind kind, IconVariant variant,
        float x, float y, float size)
    {
        Texture2D? texture = _icons.Resolve(key, kind, variant).Texture;
        if (texture is null) return;
        parent.AddChild(new TextureRect
        {
            Position = new(x, y), Size = new(size, size), Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        });
    }

    private Button ModeButton(Control parent, string title, float x, float y, float width, Action action, bool active, float height = 40)
    {
        var button = Button(parent, title, x, y, width, action, false, height);
        _p.SetModeActive(button, active, inset: true);
        return button;
    }

    private Button Button(Control parent, string title, float x, float y, float width, Action action,
        bool selected, float height)
    {
        var button = _p.CompactButton(title, height, height < 32 ? 16 : 18, selected, inset: title.Length != 0);
        button.Position = new(x, y);
        button.Size = new(width, height);
        button.CustomMinimumSize = new(0, height);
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

    private void AddLine(Control parent, float x, float y, float width)
    {
        Color color = _p.Color(_p.Line);
        color.A *= .45f;
        parent.AddChild(new ColorRect { Position = new(x + 8, y), Size = new(Math.Max(1, width - 16), 1), Color = color, MouseFilter = MouseFilterEnum.Ignore });
    }

    private void AddLine(Control parent, float x, float y, float width, float height)
    {
        Color color = _p.Color(_p.Line);
        color.A *= .45f;
        parent.AddChild(new ColorRect { Position = new(x, y), Size = new(width, height), Color = color, MouseFilter = MouseFilterEnum.Ignore });
    }

    private static void Clear(Node parent)
    {
        foreach (Node child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
    }
}
