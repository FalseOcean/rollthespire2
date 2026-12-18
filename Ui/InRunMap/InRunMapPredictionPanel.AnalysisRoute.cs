using System.Collections.Immutable;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Ui.Persistence;
using NullActMap = MegaCrit.Sts2.Core.Map.NullActMap;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private enum AdoptionStatus { UnverifiedMap, DifferentMap, InvalidRoute, OffRoute, Complete, Unreachable, AlreadyPlanned, Ready }
    private sealed record AdoptionBoundary(RouteBookKey Key, PredictorMapRouteDraft Draft, MapPosition? Previous,
        PredictorMapTravelAllowance Travel);

    private MenuButton _analysisRouteMenu = null!;
    private bool _hasAnalysisDrawing;
    private bool ShowAnalysisRouteMenu => _hasAnalysisDrawing || DisplayedDraft?.CanUndoAdoption == true;
    private AdoptionBoundary? _analysisMenuBoundary;
    private readonly Dictionary<int, SavedAnalysisDrawing?> _analysisChoices = [];

    private string AnalysisRouteText(string key, params object[] args) => _text.Format("predictor.map.analysis_route." + key, args);

    private void InitializeAnalysisRouteMenu()
    {
        _analysisRouteMenu = new MenuButton { Name = "AnalysisRouteMenu", Theme = _collectionPicker.Theme, Flat = false, Visible = false };
        var popup = _analysisRouteMenu.GetPopup();
        popup.Theme = _collectionPicker.Theme;
        popup.AddThemeFontSizeOverride("font_size", NavigationFontSize);
        popup.AddThemeConstantOverride("v_separation", 10);
        // MenuButton will not open an empty popup. Replace this row with
        // options checked against the live map every time the menu opens.
        popup.AddItem(AnalysisRouteText("changed"));
        popup.SetItemDisabled(0, true);
        _analysisRouteMenu.AboutToPopup += () => PopulateAnalysisRouteMenu(popup);
        popup.AboutToPopup += () => PrepareBottomMenu(_analysisRouteMenu, popup);
        popup.IndexPressed += SelectAnalysisRoute;
    }

    private void CloseAnalysisRouteMenu()
    {
        _analysisRouteMenu?.GetPopup().Hide();
        _analysisMenuBoundary = null;
        _analysisChoices.Clear();
    }

    private void RefreshAnalysisRouteAvailability()
    {
        if (_analysisRouteMenu == null) return;
        _hasAnalysisDrawing = DisplayedDraft != null && _run.Map is not (null or NullActMap) &&
            MapRouteNotebook.Local().ReadAnalysisDrawings(RouteBookKey.ForRun(_run), _actIndex + 1).Length != 0;
        _pickerLayout = null;
    }

    private AdoptionBoundary? GetAnalysisBoundary()
    {
        if (!_featureEnabled || !_screen.IsOpen || _actIndex != _run.CurrentActIndex ||
            !ActiveScreenContext.Instance.IsCurrent(_screen) || _screen.IsTraveling ||
            DisplayedDraft is not { } draft || _run.Map is null or NullActMap) return null;
        MapPosition? previous = _run.CurrentMapCoord is { } coord ? InRunMapSnapshot.Position(coord) : null;
        if (previous != draft.Previous || draft.Map.Seed != _run.Rng.StringSeed ||
            !InRunMapSnapshot.SameMap(draft.Map, InRunMapSnapshot.Actual(_run))) return null;
        return new(RouteBookKey.ForRun(_run), draft, previous, InRunMapSnapshot.Travel(_run));
    }

    private static AdoptionStatus CheckAnalysisDrawing(SavedAnalysisDrawing drawing, string shape, AdoptionBoundary live,
        IReadOnlyDictionary<MapPosition, MapPredictionPoint> points, out ImmutableArray<MapPosition> suffix)
    {
        suffix = [];
        if (string.IsNullOrEmpty(drawing.Shape)) return AdoptionStatus.UnverifiedMap;
        if (!string.Equals(drawing.Shape, shape, StringComparison.Ordinal)) return AdoptionStatus.DifferentMap;
        var path = drawing.Coordinates;
        if (path.Length < 2 || path.Where((position, row) => position.Row != row || !points.ContainsKey(position)).Any())
            return AdoptionStatus.InvalidRoute;
        int first = 0;
        if (live.Previous is { } previous)
        {
            if (previous.Row >= path.Length || path[previous.Row] != previous) return AdoptionStatus.OffRoute;
            first = previous.Row + 1;
        }
        if (first == path.Length)
            return points[path[^1]] is { Type: MapPointType.Boss, Children.Count: 0 }
                ? AdoptionStatus.Complete : AdoptionStatus.InvalidRoute;
        // A previous divergence is history. The same current coordinate is
        // enough to rejoin, and only today's travel can make the suffix legal.
        suffix = ImmutableArray.Create(path, first, path.Length - first);
        if (!live.Draft.CanAdopt(suffix, live.Travel)) return AdoptionStatus.Unreachable;
        return suffix.SequenceEqual(live.Draft.Selected) ? AdoptionStatus.AlreadyPlanned : AdoptionStatus.Ready;
    }

    private void PopulateAnalysisRouteMenu(PopupMenu popup)
    {
        popup.Clear();
        _analysisChoices.Clear();
        _analysisMenuBoundary = GetAnalysisBoundary();
        if (_analysisMenuBoundary is not { } live)
        {
            Disabled(AnalysisRouteText("changed"));
            return;
        }
        var map = live.Draft.Map;
        var points = map.Points.ToDictionary(p => p.Position);
        string shape = RouteBook.MapShape(map);
        var ready = new List<(SavedAnalysisDrawing Drawing, ImmutableArray<MapPosition> Suffix)>();
        AdoptionStatus? status = null;
        foreach (var drawing in MapRouteNotebook.Local().ReadAnalysisDrawings(live.Key, _actIndex + 1))
        {
            var check = CheckAnalysisDrawing(drawing, shape, live, points, out var suffix);
            if (check == AdoptionStatus.Ready && ready.All(entry => !entry.Suffix.SequenceEqual(suffix))) ready.Add((drawing, suffix));
            if (status is null || check > status.Value) status = check;
        }
        foreach (var (drawing, suffix) in ready)
        {
            string label = ready.Count == 1 ? AnalysisRouteText("adopt", suffix.Length) :
                AnalysisRouteText("adopt_variant", AnalysisRouteText(drawing.Variant),
                    AnalysisRouteText(drawing.FromRun ? "from_run" : "from_seed"), suffix.Length);
            _analysisChoices.Add(popup.ItemCount, drawing);
            popup.AddItem(label);
        }
        if (ready.Count == 0 && status is { } reason) Disabled(AnalysisRouteText(reason switch
        {
            AdoptionStatus.UnverifiedMap => "unverified_map",
            AdoptionStatus.DifferentMap => "different_map",
            AdoptionStatus.OffRoute => "off_route",
            AdoptionStatus.Complete => "complete",
            AdoptionStatus.Unreachable => "unreachable",
            AdoptionStatus.AlreadyPlanned => "already_planned",
            _ => "invalid_route"
        }));
        if (live.Draft.CanUndoAdoption)
        {
            if (popup.ItemCount > 0) popup.AddSeparator();
            _analysisChoices.Add(popup.ItemCount, null);
            popup.AddItem(AnalysisRouteText("undo"));
        }
        if (popup.ItemCount == 0) Disabled(AnalysisRouteText("changed"));

        void Disabled(string label)
        {
            popup.AddItem(label);
            popup.SetItemDisabled(popup.ItemCount - 1, true);
        }
    }

    private void SelectAnalysisRoute(long index)
    {
        if (!_analysisChoices.TryGetValue((int)index, out var drawing)) return;
        var live = GetAnalysisBoundary();
        if (live is null || live != _analysisMenuBoundary)
        {
            _message = "predictor.map.analysis_route.changed";
            UpdateStatusText();
            return;
        }
        var draft = live.Draft;
        bool changed;
        if (drawing is null) changed = draft.UndoAdoption();
        else
        {
            var latest = MapRouteNotebook.Local().ReadAnalysisDrawings(live.Key, _actIndex + 1);
            var map = draft.Map;
            if (!latest.Any(plan => plan.Variant == drawing.Variant && plan.FromRun == drawing.FromRun &&
                plan.Shape == drawing.Shape && plan.Coordinates.SequenceEqual(drawing.Coordinates)) ||
                CheckAnalysisDrawing(drawing, RouteBook.MapShape(map), live, map.Points.ToDictionary(p => p.Position),
                    out var suffix) != AdoptionStatus.Ready)
            {
                _message = "predictor.map.analysis_route.changed";
                UpdateStatusText();
                return;
            }
            changed = draft.Adopt(suffix, live.Travel);
        }
        if (!changed) return;
        _details.CloseEditor();
        SaveNativeDrawing(live.Key, draft);
        _message = null;
        UpdateStatus();
    }
}
