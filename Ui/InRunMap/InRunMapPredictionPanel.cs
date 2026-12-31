using System.Collections.Immutable;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunConsole;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel : Control
{
    internal const string NodeName = "RolltheSpire2_MapPrediction";
    private NMapScreen _screen = null!;
    private IRunState _run = null!;
    private Control _map = null!, _pointLayer = null!;
    private IUiTextProvider _text = null!;
    private InRunMapRouteInk _ink = null!;
    private readonly Dictionary<int, PredictorMapRouteDraft> _drafts = [];
    private readonly Dictionary<MapPosition, PointVisual> _visuals = [];
    private readonly HashSet<MapPosition> _hits = [];
    private readonly List<Vector2> _stroke = [];
    private int _actIndex;
    private NMapDrawings? _nativeDrawing;
    private PredictorMapStrokeMode _strokeMode;
    private string? _message;
    private PredictorMapTravelAllowance _actualTravel;
    private bool _featureEnabled;
    private int _featureRevision;
    private Player? _localPlayer;
    private Player[] _observedParty = [];
    internal bool PredictionEnabled => _featureEnabled;
    internal PredictorMapRouteDraft? DisplayedDraft => _drafts.GetValueOrDefault(_actIndex);
    private sealed record PointVisual(Control Node, Vector2 Scale);

    internal static void EnsureAttached(NMapScreen screen, IRunState run, ModRuntimeSnapshot runtime)
    {
        if (screen.GetNodeOrNull<Node>(NodeName) is { } existing)
        {
            if (existing is InRunMapPredictionPanel attached) attached.RebindRun(run);
            return;
        }
        RuntimeSnapshotThreadGuard.BindCurrentThread();
        string language = UiLanguagePreferences.LanguageCode;
        var panel = new InRunMapPredictionPanel { Name = NodeName, _screen = screen, _run = run,
            _runtime = runtime, _language = language,
            _text = JsonUiTextProvider.CreatePredictorUi13(language), _actIndex = run.CurrentActIndex,
            MouseFilter = MouseFilterEnum.Ignore };
        screen.AddChild(panel);
        panel.OnMapChanged();
        RuntimeLog.Info("inRunMapPredictionAttached=true;nativeMap=true;scope=ActualCurrentAct;realRunWrites=false");
    }

    private void RebindRun(IRunState run)
    {
        RefreshLocalization();
        if (ReferenceEquals(_run, run)) return;
        _feedbackEdits.Clear();
        ObserveInventory(null);
        CancelStroke(); _visuals.Clear();
        _drafts.Clear(); ResetInformation();
        _run = run; _actIndex = run.CurrentActIndex;
        _message = null; _routeSaveNotice = null; _hasAnalysisDrawing = false; _ink.Hide();
        OnMapChanged(); UpdateStatus();
    }

    public override void _Ready()
    {
        _featureEnabled = InRunFeaturePreferences.MapPredictionEnabled;
        RunManager.Instance.RoomEntered += RememberEnteredRoute;
        _map = _screen.GetNode<Control>("TheMap");
        _ink = new InRunMapRouteInk { Name = "RolltheSpire2_RouteInk", Visible = false };
        _map.AddChild(_ink);
        GetWindow().FocusExited += CancelStroke;
        InitializeInformation();
        ConsoleActions.RunInputsChanged += OnConsoleInputsChanged;
        InitializeCollectionPicker();
        _forecastStatus.AddThemeColorOverride("font_outline_color", Colors.Black);
        _forecastStatus.AddThemeConstantOverride("outline_size", 5);
        UpdateStatus(); AlignStatus();
        InRunFeaturePreferences.MapChanged += ApplyFeaturePreference;
        ApplyFeaturePreference(_featureEnabled);
    }

    private void ApplyFeaturePreference(bool enabled)
    {
        try
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            _featureEnabled = enabled; _featureRevision++; _predictionQueued = false;
            SetProcess(enabled); Visible = enabled;
            if (enabled) { RefreshLocalization(); OnMapChanged(); return; }
            // Keep local mode, route drafts, chosen outcomes and session history.
            // Only the active gesture and rendered observations are transient.
            ObserveInventory(null);
            CancelStroke(); _ink.Hide();
            CloseInformation(); ClearAnnotations();
        }
        catch (Exception ex) { RuntimeLog.WarnException("inRunMapFeaturePreferenceFailed=true", ex); }
    }

    public override void _Process(double delta)
    {
        if (!_featureEnabled) return;
        RefreshLocalization();
        FollowCollectionPicker();
        AlignStatus();
        if (!_screen.IsOpen || !IsVisibleInTree()) return;
        if (!ActiveScreenContext.Instance.IsCurrent(_screen))
        { CancelStroke(); CloseInformation(); return; }
        if (_run.Players.Count > 1 && !ReferenceEquals(_localPlayer, LocalContext.GetMe(_run.Players)))
            OnMapChanged();
        RecognizeNativeStroke();
        if (PredictionEnabled || _nativeDrawing != null) RefreshVisuals();
        UpdateInformationPositions();
        bool canLeave = _screen.IsTravelEnabled && !_screen.IsTraveling;
        var progress = PredictorLiveRunCapture.RoomProgress(_run, out int completedRestChoices);
        if (canLeave != _lastDepartureBoundary || progress != _lastRoomProgress || completedRestChoices != _lastCompletedRestChoices)
        {
            _lastDepartureBoundary = canLeave;
            _lastRoomProgress = progress;
            _lastCompletedRestChoices = completedRestChoices;
            QueueInformationRefresh();
        }
    }
    private void AlignStatus()
    {
        if (_forecastStatus == null || !_forecastStatus.Visible) return;
        // Routine mode/counter/provenance chrome is gone. Only an actual
        // failure, missing entry boundary or incompatible drawing needs an explanation.
        var bounds = _pickerLayout?.Bounds ?? new Rect2(Vector2.Zero, _screen.Size);
        float width = Math.Min(500, Math.Max(1, bounds.Size.X - 32));
        _forecastStatus.CustomMinimumSize = new(width, 0);
        _forecastStatus.Size = new(width, _forecastStatus.GetMinimumSize().Y);
        float left = bounds.Position.X + 16;
        float bottom = bounds.End.Y - 16;
        void Avoid(Rect2 region)
        {
            if (region.End.X > left && region.Position.X < left + width)
                bottom = Math.Min(bottom, region.Position.Y - 12);
        }
        if (_pickerLayout is { } layout) Avoid(layout.Tools);
        void AvoidButton(Control? control)
        {
            if (control != null && control.Visible) Avoid(control.GetRect());
        }
        AvoidButton(_collectionPicker);
        AvoidButton(_collectionPickerIssue);
        AvoidButton(_cardLocations);
        AvoidButton(_pinCards);
        AvoidButton(_comparisonMenu);
        AvoidButton(_returnToSource);
        AvoidButton(_analysisRouteMenu);
        _forecastStatus.Position = new(left, Math.Max(bounds.Position.Y + 16, bottom - _forecastStatus.Size.Y));
    }
    private Rect2? VisibleTopBarRegion()
    {
        // The native TopBar root spans the entire viewport. Its background is
        // the visible strip used for both placement and mouse-input exclusion.
        if (_screen.GetParent() is NGlobalUi { TopBar: { } topBar } && topBar.IsVisibleInTree()
            && topBar.GetNodeOrNull<Control>("BgImage") is { } background && background.IsVisibleInTree())
            return background.GetGlobalTransform() * new Rect2(Vector2.Zero, background.Size);
        return null;
    }

    internal void OnMapChanged()
    {
        if (!_featureEnabled || _map == null) return;
        try
        {
            _message = null;
            ObserveInventory(_run.Players.Count > 1 ? LocalContext.GetMe(_run.Players) : LocalContext.GetMe(_run));
            CancelStroke();
            if (_run.Map is MegaCrit.Sts2.Core.Map.NullActMap) return;
            int actual = _run.CurrentActIndex;
            // A new actual Act owns a new live map and boundary. Old drafts
            // do not provide a route into an Act that has not been entered.
            foreach (int old in _drafts.Keys.Where(index => index != actual).ToArray()) _drafts.Remove(old);
            if (_actIndex != actual) { _routeSaveNotice = null; ResetComparison(); }
            _actIndex = actual;
            var map = InRunMapSnapshot.Actual(_run);
            var previous = _run.CurrentMapCoord is { } coord ? InRunMapSnapshot.Position(coord) : (MapPosition?)null;
            BindDraft(actual, map, previous, InRunMapSnapshot.Travel(_run));
            CloseAnalysisRouteMenu();
            RefreshAnalysisRouteAvailability();
            ShowActual();
            UpdateStatus();
        }
        catch (Exception ex) { PreviewFailure(ex); }
    }
    internal void OnMapOpened()
    {
        OnMapChanged();
    }
    internal void OnMapClosed()
    {
        CancelStroke(); _ink.Hide(); CloseInformation();
    }

    private void ObserveInventory(Player? player)
    {
        if (ReferenceEquals(player, _localPlayer)) return;
        if (_localPlayer is { } previous)
        {
            previous.PotionProcured -= PotionChanged;
            previous.PotionDiscarded -= PotionChanged;
            previous.UsedPotionRemoved -= PotionChanged;
            previous.MaxPotionCountChanged -= PotionCapacityChanged;
        }
        foreach (var seat in _observedParty)
        {
            seat.RelicObtained -= RelicChanged;
            seat.RelicRemoved -= RelicChanged;
            seat.Deck.ContentsChanged -= RefreshInventory;
        }
        _localPlayer = player;
        _observedParty = player != null && _run.Players.Count > 1 ? _run.Players.ToArray() : [];
        if (player == null) return;
        // Another seat can still take a reward (e.g. Juzu Bracelet) while
        // the local player is already drawing on the open map.
        foreach (var seat in _observedParty)
        {
            seat.RelicObtained += RelicChanged;
            seat.RelicRemoved += RelicChanged;
            seat.Deck.ContentsChanged += RefreshInventory;
        }
        player.PotionProcured += PotionChanged;
        player.PotionDiscarded += PotionChanged;
        player.UsedPotionRemoved += PotionChanged;
        player.MaxPotionCountChanged += PotionCapacityChanged;
    }

    // The top bar can change bottles while the same map and room stay open.
    // Defer the normal refresh so it reads the updated native belt in order.
    private void RelicChanged(RelicModel _) => RefreshInventory();
    private void PotionChanged(PotionModel _) => RefreshInventory();
    private void PotionCapacityChanged(int _) => RefreshInventory();
    private void RefreshInventory()
    {
        if (_screen.IsOpen) QueueInformationRefresh();
    }
    private void OnConsoleInputsChanged(RunState run)
    {
        if (!ReferenceEquals(_run, run)) return;
        _prediction.InvalidateLiveCapture();
        ResetComparison();
        ClearAnnotations();
        CloseInformation();
        if (_screen.IsOpen) OnMapChanged();
    }

    private void BindDraft(int act, MapPrediction map, MapPosition? previous, PredictorMapTravelAllowance travel)
    {
        _actualTravel = travel;
        if (!_drafts.TryGetValue(act, out var draft))
        {
            draft = new(map, previous, travel);
            _drafts.Add(act, draft);
            var book = Persistence.MapRouteNotebook.Local().Read(Persistence.RouteBookKey.ForRun(_run));
            var saved = book.NativeDrawn.GetValueOrDefault(act);
            if (saved is { Length: > 0 }) draft.RestoreDrawnPoints(saved, book.ReadNativeDrawingFragments(act));
        }
        else if (!InRunMapSnapshot.SameMap(draft.Map, map) || draft.Previous != previous)
            draft.Rebase(map, previous, travel);
        else draft.UpdateTravel(travel);
    }

    private void RememberEnteredRoute()
    {
        if (!ReferenceEquals(_run, RunManager.Instance.DebugOnlyGetState()) ||
            _run.Map is null or MegaCrit.Sts2.Core.Map.NullActMap) return;
        try
        {
            var seen = Persistence.SeenAct.Capture(_run);
            Persistence.MapRouteNotebook.Local().Edit(Persistence.RouteBookKey.ForRun(_run), b => b.Seen[_run.CurrentActIndex + 1] = seen);
        }
        catch (Exception ex) { RuntimeLog.WarnException("mapRouteEntryCaptureFailed", ex); }
    }

    private void ShowActual()
    {
        _pointLayer = _map.GetNode<Control>("Points");
        CaptureVisuals(_pointLayer.GetChildren().OfType<NMapPoint>()
            .Where(n => !n.IsQueuedForDeletion())
            .ToDictionary(n => InRunMapSnapshot.Position(n.Point.coord), n => (Control)n));
        _ink.Visible = _featureEnabled && PredictionEnabled && _screen.IsOpen;
    }
    private void CaptureVisuals(IReadOnlyDictionary<MapPosition, Control> nodes)
    {
        _visuals.Clear(); _ink.Regions.Clear();
        foreach (var (position, node) in nodes)
            _visuals.Add(position, new(node, node.Scale));
    }
    private Rect2 Region(PointVisual visual) => PointRegion(visual, _pointLayer.GetTransform());

    private static Rect2 PointRegion(PointVisual visual, Transform2D toMap)
    {
        // Follow map layout/scroll, but keep native focus and Ancient pulse
        // animation out of drawing hit regions and the information anchor.
        var node = visual.Node;
        var local = new Transform2D(node.Rotation, visual.Scale, 0, Vector2.Zero);
        var pivot = node.PivotOffset;
        local.Origin = node.Position + pivot - local * pivot;
        return toMap * local * new Rect2(Vector2.Zero, node.Size);
    }
    private ImmutableArray<MapPosition> _inkSelection;
    private void RefreshVisuals()
    {
        var draft = DisplayedDraft;
        var selected = draft?.Selected ?? [];
        int ready = draft is { ReadyPrefix.Length: > 0 } ? draft.ReadyPrefix[^1].Row : -1;
        bool compatible = draft?.IsCompatible != false;
        bool dirty = _nativeDrawing != null || _ink.ReadyThrough != ready || _ink.Compatible != compatible;
        if (_inkSelection != selected)
        {
            _inkSelection = selected;
            _ink.Selected = selected.ToHashSet();
            dirty = true;
        }
        // The ink is a child of the map. Scrolling moves both without
        // rebuilding point sets or redrawing every circle on every frame.
        var toMap = _pointLayer?.GetTransform() ?? Transform2D.Identity;
        foreach (var (point, visual) in _visuals)
        {
            var region = PointRegion(visual, toMap);
            if (_ink.Regions.TryGetValue(point, out var cached) && cached == region) continue;
            _ink.Regions[point] = region;
            dirty = true;
        }
        if (!dirty) return;
        _ink.ReadyThrough = ready;
        _ink.Pending = _hits;
        _ink.Erasing = _strokeMode == PredictorMapStrokeMode.Erase;
        _ink.Compatible = compatible;
        _ink.QueueRedraw();
    }

    private void UpdateStatus()
    {
        UpdateStatusText();
        QueueInformationRefresh();
    }
    private void UpdateStatusText()
    {
        if (_forecastStatus == null) return;
        var draft = DisplayedDraft;
        _forecastStatus.Text = _predictionFault != null ? _text.Get(_predictionFault) :
            _message != null ? _text.Get(_message) :
            _prediction.WaitingForSeat ? _text.Get("predictor.map.waiting_seat") :
            _prediction.WaitingForBoundary && _run.Players.Count > 1 ? _text.Get("predictor.map.party_waiting") :
            _prediction.RoomChoiceInterrupted ? _text.Get("predictor.map.room_choice_interrupted") :
            _prediction.WaitingForBoundary && _prediction.Snapshot == null ? _text.Get(_prediction.WaitingForRoomChoice
                ? "predictor.map.waiting_room_choice" : "predictor.map.waiting_boundary") : RouteIssue(draft);
        if (_routeSaveNotice is not null)
            _forecastStatus.Text = string.Join("\n", new[] { _forecastStatus.Text, _text.Get(_routeSaveNotice) }.Where(line => line.Length != 0));
        _forecastStatus.Visible = _forecastStatus.Text.Length > 0 && _featureEnabled && _screen.IsOpen;
        AlignStatus();
    }
    private string RouteIssue(PredictorMapRouteDraft? draft)
    {
        if (draft == null || draft.Selected.IsEmpty) return "";
        if (draft.ReadyPrefix.Length == draft.Selected.Length)
            return _prediction.Snapshot?.Context.Live?.Party != null ? _text.Get("predictor.map.party_local") : "";
        var cause = _prediction.Forecast?.TerminalBoundary?.PendingCauses
            .FirstOrDefault(c => c.Code is "WingedBootsTravelUnavailable" or "WingedBootsTravelPending");
        if (cause != null) return InRunMapPrerequisiteProjection.Action(cause, _text);
        int next = draft.ReadyPrefix.Length;
        if (draft.Selected[next].Row > (draft.Previous?.Row ?? -1) + next + 1)
            return _text.Format("predictor.map.missing_floor", _run.TotalFloor + next + 1);
        return _text.Get("predictor.map.incompatible");
    }
    private void PreviewFailure(Exception ex)
    {
        RuntimeLog.WarnException($"inRunMapPreviewFailed=true;act={_actIndex + 1}", ex);
        CancelStroke(); _actIndex = _run.CurrentActIndex;
        _message = "predictor.map.unavailable"; ShowActual(); UpdateStatus();
    }

    private bool IsMapArea(Vector2 global)
    {
        if (CollectionPickerBlocksMap(global) || RouteNavigationBlocksMap(global)) return false;
        if (!_screen.GetGlobalRect().HasPoint(global) || _details?.BlocksMapInput(global) == true) return false;
        foreach (string path in new[] { "%DrawingTools", "%MapLegend", "Back", "%ShareButton" })
            if (_screen.GetNodeOrNull<Control>(path) is { } control && control.IsVisibleInTree() && control.GetGlobalRect().HasPoint(global)) return false;
        if (VisibleTopBarRegion() is { } topBarRegion && topBarRegion.HasPoint(global)) return false;
        return true;
    }
    private Vector2 LocalMouse(Vector2 global) => _map.GetGlobalTransform().AffineInverse() * global;
    // Segment/rectangle clipping uses the frozen native region, independent of
    // rendering scale and event sampling rate; fast strokes cannot skip a node.
    internal static bool Crosses(Rect2 rect, Vector2 from, Vector2 to)
    {
        float enter = 0, leave = 1; Vector2 d = to - from;
        bool Clip(float p, float q)
        {
            if (Math.Abs(p) < .00001f) return q >= 0;
            float t = q / p;
            if (p < 0) { if (t > leave) return false; enter = Math.Max(enter, t); }
            else { if (t < enter) return false; leave = Math.Min(leave, t); }
            return true;
        }
        return Clip(-d.X, from.X - rect.Position.X) && Clip(d.X, rect.End.X - from.X)
            && Clip(-d.Y, from.Y - rect.Position.Y) && Clip(d.Y, rect.End.Y - from.Y);
    }
    internal void CancelStroke()
    {
        _nativeDrawing = null; _recognitionDirty = false; _hits.Clear(); _stroke.Clear();
        _details?.SetDrawingSuppressed(false);
        if (_ink != null) { _ink.Visible = _featureEnabled && PredictionEnabled && _screen.IsOpen; _ink.QueueRedraw(); }
    }
    public override void _ExitTree()
    {
        ObserveInventory(null);
        ConsoleActions.RunInputsChanged -= OnConsoleInputsChanged;
        InRunFeaturePreferences.MapChanged -= ApplyFeaturePreference;
        RunManager.Instance.RoomEntered -= RememberEnteredRoute;
        _featureRevision++;
        GetWindow().FocusExited -= CancelStroke; DisposeInformation();
        if (_ink != null && IsInstanceValid(_ink)) _ink.QueueFree();
    }
}
