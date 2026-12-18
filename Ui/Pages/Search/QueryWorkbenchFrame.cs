using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Pages.Search.Editors;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Search;

/// <summary>Search authoring and presentation. Editors export intent; execution
/// commands and received state belong to the shared workspace.</summary>
internal sealed partial class QueryWorkbenchFrame : Control
{
    // The shell places this 1536 x 772 canvas at (32,96) in its logical 1600 x 900 surface.
    private const float CanvasWidth = WorkspaceLayout.CanvasWidth, CanvasHeight = WorkspaceLayout.CanvasHeight;
    private const float LeftRailWidth = WorkspaceLayout.LeftRailWidth, RightRailWidth = WorkspaceLayout.RightRailWidth, RailGap = WorkspaceLayout.RailGap;
    private const float AuthoringHeaderHeight = 32, DockHeight = 32, ContextControlHeight = 32;
    private const float ConditionActionsHeight = 32, ContextTop = 32;
    private const float ColumnInset = WorkspaceLayout.ColumnInset, RailContentWidth = LeftRailWidth - ColumnInset * 2;
    private const float SelectorColumnStride = 108, SelectorWidth = 100, CenterTop = 0;
    private const float DockTop = CanvasHeight - DockHeight;
    private const float PresetActionsTop = CanvasHeight - AuthoringHeaderHeight;
    private const float CenterLeft = WorkspaceLayout.CenterLeft;
    private const float RightRailLeft = WorkspaceLayout.RightRailLeft;
    private const float CenterWidth = WorkspaceLayout.CenterWidth;
    private float CharacterTop => _multiplayer ? ContextTop + (ShowsLobbyControl ? 164 : 122) : ContextTop + (ShowsLobbyControl ? 84 : 42);
    private float DomainTop => CharacterTop + (CanChooseProfileSeat ? 120 : ShowsUnlockStatus ? 110 : 86) + 42;
    private float EditorTop => _multiplayer ? WorkspaceLayout.HeaderHeight : CenterTop;
    private const float DomainRowHeight = 40;
    private ScrollContainer? _domainScroll;
    private Label? _currentUnlockStatus;

    private readonly WorkspacePalette _p = WorkspacePalette.MainPanel;
    private readonly IGameIconResolver _icons = new ReflectionGameIconResolver("query-workbench-frame");
    private readonly ISearchCategoryTabIconProvider _domainIcons;
    private readonly NativeCharacterPoolIconProvider _characterIcons;
    private readonly Dictionary<string, Button> _domainButtons = [];
    private readonly Dictionary<string, Label> _domainCountLabels = [];
    private string _language = "zh", _selectedDomain = "neow";
    private bool IsSeatSpecificPage => _selectedDomain is "neow" or "combat" or "shop" or "transform" ||
        _selectedDomain == "relics" && !_relicEditor.IsPartyChestPage;
    private IUiTextProvider _text = JsonUiTextProvider.CreateUi13("zh");
    // Product UI cap; the backend party collection has no four-player limit.
    private const int MaximumPreviewPlayers = 4;
    private readonly WorkbenchDraftTable _soloDrafts = new(party: false);
    private readonly WorkbenchDraftTable _partyDrafts = new(party: true);
    private WorkbenchDraftTable CurrentDrafts => _multiplayer ? _partyDrafts : _soloDrafts;
    private WorkbenchDraftTable.Opening OpeningFor(int seat) => seat < 0 ? _soloDrafts.At(0) : _partyDrafts.At(seat);
    private bool _multiplayer;
    private int _seat;
    private int _playerCount => _partyDrafts.Count;
    private readonly MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState?[] _lobbyUnlocks = Enumerable.Range(0, MaximumPreviewPlayers).Select(_ => (MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState?)MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable()).ToArray();
    private readonly Dictionary<int, Button> _seatButtons = [];
    private MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby? _readLobby;
    private double _rosterPoll;
    // Godot embeds popup Windows on canvas layer 1024. This text-only layer
    // remains above them without creating another window or intercepting input.
    private readonly CanvasLayer _searchTooltipLayer = new() { Layer = 1025, Name = "SearchTextTooltips" };
    private readonly AnchoredTooltipHost _searchTooltipHost = AnchoredTooltipHost.CreateDefault();
    private ModelKey _soloCharacter;
    private int _soloAscension = 10;
    private readonly ModelKey[] _seatCharacters = new ModelKey[MaximumPreviewPlayers];

    private ModelKey[] _characters;
    private Label? _currentDomain;
    private readonly ObjectPickerPanel _objectPicker;
    private readonly NeowSearchEditor _neowEditor;
    private readonly CombatRewardSearchEditor _combatEditor;
    private readonly ShopSearchEditor _shopEditor;
    private readonly RelicSequenceSearchEditor _relicEditor;
    private readonly AncientSearchEditor _ancientEditor;
    private readonly EventSearchEditor _eventEditor;
    private readonly ActInformationSearchEditor _actInformationEditor;
    private readonly TransformationSearchEditor _transformationEditor;
    private readonly TransformationSearchEditor _partyTransformations;
    private TransformationSearchEditor CurrentTransformations => _multiplayer ? _partyTransformations : _transformationEditor;
    public event Action<string>? Navigate;
    public event Action<bool>? ModalChanged;
    internal event Action<string?>? CardCollectionEditRequested;
    internal void ConfigureCardCollections(RolltheSpire2.Ui.Persistence.CardCollectionStore store) => _combatEditor.ConfigureCardCollections(store);

    public QueryWorkbenchFrame(RolltheSpire2.Bootstrap.ModRuntimeSnapshot runtime,
        RolltheSpire2.Ui.Workspace.SearchWorkspace persistence)
    {
        _runtime = runtime; _persistence = persistence;
        if (OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out var ordinary))
            _ordinarySearchData = ordinary;
        _characters = SearchEnvironmentCharacters();
        _soloCharacter = NewSeatCharacter();
        Array.Fill(_seatCharacters, _soloCharacter);
        _editorInputs = new EditorInputs(persistence);
        _domainIcons = new SearchCategoryTabIconProvider(_icons);
        _objectPicker = new ObjectPickerPanel();
        AddChild(_objectPicker);
        _neowEditor = new NeowSearchEditor(runtime, _objectPicker) { HintPreferences = persistence };
        AddChild(_neowEditor);
        _combatEditor = new CombatRewardSearchEditor(runtime, _objectPicker, CombatOpeningForPicker) { HintPreferences = persistence, Visible = false };
        AddChild(_combatEditor);
        _shopEditor = new ShopSearchEditor(runtime, _objectPicker) { HintPreferences = persistence, Visible = false };
        AddChild(_shopEditor);
        _relicEditor = new RelicSequenceSearchEditor(runtime, _objectPicker) { HintPreferences = persistence, Visible = false };
        AddChild(_relicEditor);
        _ancientEditor = new AncientSearchEditor(runtime) { HintPreferences = persistence, Visible = false };
        _combatEditor.PlayConfig = () => ActiveCustomRun;
        _combatEditor.OpeningPolicy = () =>
        {
            var query = _multiplayer ? _neowEditor.ExportPartyConditions(_seat) : _neowEditor.ExportQuery();
            return (query.OpeningRoute is not null, AcceptsAnyRewardOpening(query, _multiplayer ? _seat : -1));
        };
        _combatEditor.AcceptAnyOpening = enabled =>
        {
            CurrentDrafts.At(_seat).AllowAnyRewardOpening = enabled;
            _renderedEditorDomains.Remove("combat");
            RefreshCombatContext();
            UpdateDraftStatus();
        };
        _ancientEditor.StarterDeckReplaced = () => ActiveCustomRun?.ClearsStarterDeck == true;
        _ancientEditor.PandoraAvailable = () => ActiveCustomRun?.ClearsStarterDeck != true;
        _shopEditor.AllowsBagRelic = _relicEditor.AllowsBagRelic = key => ActiveCustomRun?.AllowsBagRelic(key) != false;
        AddChild(_ancientEditor);
        _eventEditor = new EventSearchEditor(runtime) { HintPreferences = persistence, Visible = false, Picker = _objectPicker };
        _eventEditor.StarterDeckReplaced = () => ActiveCustomRun?.ClearsStarterDeck == true;
        AddChild(_eventEditor);
        _actInformationEditor = new ActInformationSearchEditor(runtime, persistence) { Visible = false };
        AddChild(_actInformationEditor);
        // The two controls share authored state; cached hidden controls must be
        // rebuilt when their peer changes that state.
        _eventEditor.UnknownRoomPrefixChanged += () => _renderedEditorDomains.Remove("map");
        _actInformationEditor.UnknownRoomPrefixChanged += () => _renderedEditorDomains.Remove("events");
        _transformationEditor = new TransformationSearchEditor(PickTransformationCards) { HintPreferences = persistence, Visible = false,
            StarterDeckReplaced = () => ActiveCustomRun?.ClearsStarterDeck == true };
        AddChild(_transformationEditor);
        _partyTransformations = new TransformationSearchEditor(PickTransformationCards)
        {
            HintPreferences = persistence, Name = "PartyTransformationEditor", Visible = false,
            StarterDeckReplaced = () => ActiveCustomRun?.ClearsStarterDeck == true,
            PartyAutomaticCount = AutomaticPandoraCount, PandoraOpening = PandoraOpeningForSeat
        };
        AddChild(_partyTransformations);
        foreach (var table in new[] { _soloDrafts, _partyDrafts })
        {
            _neowEditor.RegisterDrafts(table);
            _combatEditor.RegisterDrafts(table);
            _shopEditor.RegisterDrafts(table);
            _relicEditor.RegisterDrafts(table);
            _ancientEditor.RegisterDrafts(table);
            _eventEditor.RegisterDrafts(table);
            (table.Party ? _partyTransformations : _transformationEditor).RegisterDrafts(table);
        }
        _ancientEditor.PartyCombinations = _partyTransformations;
        _neowEditor.TransformTakenOver = (slot, source) => !_multiplayer && _transformationEditor.IsTakenOver(slot, source);
        _eventEditor.TransformTakenOver = (slot, source) => !_multiplayer && _transformationEditor.IsTakenOver(slot, source);
        _ancientEditor.TransformTakenOver = (slot, source) => CurrentTransformations.IsTakenOver(slot, source);
        _ancientEditor.AutomaticPandoraCount = AutomaticPandoraCount;
        _ancientEditor.PandoraOpening = PandoraOpeningForSeat;
        _transformationEditor.PandoraOpening = PandoraOpeningForSeat;
        _ancientEditor.PickTransformationTarget = selected =>
            PickTransformationCards(_neowEditor.AncientTransformationCardCandidates(_multiplayer ? _seat : 0), selected);
        _transformationEditor.TakeoverChanged += (seat, sourceId) =>
        {
            // Takeover changes the active projection, never the saved source requirements.
            using var observation = _editorInputs.Observe(_runtime);
            RefreshTransformationContext(render: false);
            _renderedEditorDomains.Remove("neow");
            _renderedEditorDomains.Remove("combat");
            _renderedEditorDomains.Remove("events");
            _neowEditor.Refresh(_language, _multiplayer ? _seatCharacters[_seat] : _soloCharacter,
                _multiplayer ? _partyAscension : _soloAscension, _multiplayer ? _playerCount : 1,
                _multiplayer ? _seat : 0, _multiplayer ? _lobbyUnlocks[_seat] : null,
                render: _selectedDomain == "neow", sharedContext: ActiveEditorContext());
            RefreshCombatContext(render: _selectedDomain == "combat");
            RefreshEventContext(render: _selectedDomain == "events");
            _renderedEditorDomains.Remove("ancient");
        };
        _objectPicker.ModalChanged += open => ModalChanged?.Invoke(open);
        _eventEditor.ModalChanged += open => ModalChanged?.Invoke(open);
        _neowEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:neow");
        _combatEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:combat");
        _combatEditor.CardCollectionEditRequested += id => CardCollectionEditRequested?.Invoke(id);
        _shopEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:shop");
        _relicEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:relics");
        _ancientEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:ancient");
        _eventEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:events");
        _actInformationEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:" + (_selectedDomain == "map" ? "map" : "boss"));
        _transformationEditor.GuideRequested += () => Navigate?.Invoke("encyclopedia:transform");
        _transformationEditor.SourcePageRequested += SelectDomain;
        _partyTransformations.GuideRequested += () => Navigate?.Invoke("encyclopedia:transform");
        _partyTransformations.SourcePageRequested += SelectDomain;
        _partyTransformations.TakeoverChanged += (_, _) => _renderedEditorDomains.Remove("ancient");
        _partyTransformations.SourceEditorRequested += source =>
        {
            SelectDomain("ancient");
            _ancientEditor.FocusTransformationSource(source.AncientAct);
        };
        _transformationEditor.SourceEditorRequested += source =>
        {
            bool isEvent = source.Id.StartsWith("E.", StringComparison.Ordinal);
            SelectDomain(source.IsAncient ? "ancient" : isEvent ? "events" : "neow");
            if (isEvent) _eventEditor.FocusEvent(source.Identity);
            if (source.IsAncient) _ancientEditor.FocusTransformationSource(source.AncientAct);
        };
        _eventEditor.TransformationRequested += OpenTransformationSource;
        _ancientEditor.TransformationRequested += OpenTransformationSource;
        _neowEditor.OpeningChanged += OpeningContextChanged;
        _eventEditor.QueueChanged += EventQueueChanged;
        _ancientEditor.TransformationContextChanged += AncientTransformationContextChanged;
        _characterIcons = new NativeCharacterPoolIconProvider(_icons);
        Name = "QueryWorkbenchFrame";
        AddChild(_searchTooltipLayer);
        _searchTooltipLayer.AddChild(_searchTooltipHost);
        _searchTooltipHost.EnergyCharacter = () => !_multiplayer ? _soloCharacter :
            IsSeatSpecificPage ? _seatCharacters[_seat] : null;
        UiTooltip.AttachScope(this, _searchTooltipHost);
        VisibilityChanged += () =>
        {
            bool visible = IsVisibleInTree();
            if (GodotObject.IsInstanceValid(_searchTooltipLayer)) _searchTooltipLayer.Visible = visible;
            if (visible)
            {
                RefreshEnvironmentInputs();
                if (_followLobby && !_persistence.Runtime.Receiving) SyncSearchLobby();
            }
            if (!visible)
            {
                StopResultCheck();
                SuspendProbabilityPreview();
                UiTooltip.DismissScope(this);
            }
        };
    }

    public void AttachOverlay(Control shell)
    {
        _objectPicker.AttachOverlay(shell, this); _eventEditor.AttachOverlay(shell); AttachPresetOverlays(shell);
        _searchTooltipLayer.Reparent(shell);
        UiTooltip.AttachScope(this, _searchTooltipHost, shell);
    }

    public override void _Process(double delta)
    {
        // Execution/receipts/checkpoints continue in SearchWorkspaceRuntime.
        // This retained page only does presentation while its ancestors are visible.
        if (!IsVisibleInTree()) return;
        PollProduction(delta);
        PollResultChecks(delta);
        UpdateRuntimeVisibility();
        UpdateDomainCounts(); UpdateConditionActions();
        PollSearchLobby(delta);
    }

    public bool CloseModal() => ClosePresetModal() || _objectPicker.ClosePicker() || _eventEditor.CloseQueuePicker();

    public override void _EnterTree()
    {
        _persistence.SearchEnvironmentChanging += BeforeSearchEnvironmentChange;
        _persistence.SearchEnvironmentChanged += OnSearchEnvironmentChanged;
    }

    public override void _ExitTree()
    {
        StopResultCheck();
        CloseSearch();
        UnsubscribeSoloLobby();
        _persistence.SearchEnvironmentChanging -= BeforeSearchEnvironmentChange;
        _persistence.SearchEnvironmentChanged -= OnSearchEnvironmentChanged;
        TryAuxiliary(() =>
        {
            if (GodotObject.IsInstanceValid(_objectPicker))
            {
                _objectPicker.ClosePicker();
                if (_objectPicker.GetParent() != this) _objectPicker.QueueFree();
            }
            UiTooltip.DetachScope(this);
            if (GodotObject.IsInstanceValid(_searchTooltipLayer) && _searchTooltipLayer.GetParent() != this)
                _searchTooltipLayer.QueueFree();
            _characterIcons.Dispose();
        }, "ExitPresentation");
    }
}
