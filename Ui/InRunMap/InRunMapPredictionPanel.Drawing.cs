using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private bool _recognitionDirty, _bootsExhausted;
    private string? _routeSaveNotice;

    // Native tools own the line, its rendering, network messages and save data.
    // The observer retains only the current local gesture, never old native ink.
    internal void BeginNativeStroke(NMapDrawings drawings, Vector2 position, DrawingMode mode)
    {
        if (!_featureEnabled) return;
        CancelStroke();
        if (!_screen.IsOpen || _actIndex != _run.CurrentActIndex || DisplayedDraft == null ||
            mode is not (DrawingMode.Drawing or DrawingMode.Erasing)) return;
        Vector2 global = drawings.GetGlobalTransform() * position;
        if (!IsMapArea(global)) return;
        _nativeDrawing = drawings;
        _strokeMode = mode == DrawingMode.Erasing ? PredictorMapStrokeMode.Erase : PredictorMapStrokeMode.Draw;
        _details.CloseHover(); _details.SetDrawingSuppressed(true);
        _stroke.Add(LocalMouse(global)); _recognitionDirty = true;
        RecognizeNativeStroke(); _ink.Show();
    }

    internal void SampleNativeStroke(NMapDrawings drawings, Vector2 position)
    {
        if (!_featureEnabled || !ReferenceEquals(_nativeDrawing, drawings)) return;
        Vector2 point = LocalMouse(drawings.GetGlobalTransform() * position);
        if (_stroke.Count != 0 && _stroke[^1].DistanceSquaredTo(point) < 1) return;
        _stroke.Add(point); _recognitionDirty = true;
    }

    private void RecognizeNativeStroke()
    {
        if (!_recognitionDirty || _nativeDrawing == null || DisplayedDraft is not { } draft) return;
        _recognitionDirty = _bootsExhausted = false; _hits.Clear();
        if (_strokeMode == PredictorMapStrokeMode.Erase)
        {
            // Native erase is a brush, not a deleted-stroke notification. Retain
            // the established local policy: only touched selected nodes are removed.
            foreach (var point in draft.Selected)
                if (_visuals.TryGetValue(point, out var visual))
                {
                    var drawingToMap = _map.GetGlobalTransform().AffineInverse() * _nativeDrawing.GetGlobalTransform();
                    float radius = 12 * Math.Max(drawingToMap.X.Length(), drawingToMap.Y.Length());
                    var region = Region(visual).Grow(radius);
                    for (int i = 0; i < _stroke.Count; i++)
                        if (Crosses(region, _stroke[Math.Max(0, i - 1)], _stroke[i])) { _hits.Add(point); break; }
                }
        }
        else
        {
            var targets = _visuals.Select(pair =>
            {
                var region = Region(pair.Value); var center = region.GetCenter();
                return new PredictorMapStrokeTarget(pair.Key, new(center.X, center.Y), Math.Min(region.Size.X, region.Size.Y) * .5f);
            }).ToArray();
            _hits.UnionWith(PredictorMapStrokeRecognition.Recognize(draft.Map, targets,
                _stroke.Select(p => new System.Numerics.Vector2(p.X, p.Y)).ToArray(), draft.Previous, draft.Travel,
                draft.ReadyPrefix, out _bootsExhausted));
        }
        RefreshVisuals();
    }

    internal void EndNativeStroke(NMapDrawings drawings)
    {
        if (!_featureEnabled || !ReferenceEquals(_nativeDrawing, drawings)) return;
        RecognizeNativeStroke();
        var hits = _hits.ToArray(); var mode = _strokeMode;
        CancelStroke();
        var draft = DisplayedDraft;
        var before = draft?.Selected;
        var result = draft != null && hits.Length != 0
            ? draft.ApplyNativeStroke(hits, mode) : (PredictorMapDraftEditResult?)null;
        bool changed = result == PredictorMapDraftEditResult.Changed;
        if (draft != null && (changed || _routeSaveNotice is not null))
            SaveNativeDrawing(RouteBookKey.ForRun(_run), draft);
        // A second pass over the same ink can retry a failed save without
        // discarding the current forecast or rebuilding its controls.
        bool retry = _predictionFault != null || _nodeInformationFailures.Count > 0 || _message == "predictor.map.unavailable";
        _message = _bootsExhausted ? "predictor.map.boots_exhausted" : null;
        RecordMapEdit("Stroke", new { Mode = mode.ToString(), Hits = hits, Before = before, After = draft?.Selected,
            Result = result?.ToString(), BootsExhausted = _bootsExhausted, SaveNotice = _routeSaveNotice, Retry = retry });
        if (changed || retry) UpdateStatus();
        else UpdateStatusText();
    }

    private void SaveNativeDrawing(RouteBookKey key, PredictorMapRouteDraft draft)
    {
        bool saved = MapRouteNotebook.Local().Edit(key, b => b.StoreNativeDrawing(_actIndex, draft));
        _routeSaveNotice = saved ? null : draft.Selected.IsEmpty ? "predictor.map.clear_unsaved" : "predictor.map.route_unsaved";
    }

    internal void ClearNativePlans()
    {
        if (!_featureEnabled) return;
        CancelStroke(); CloseInformation();
        bool hadPlan = DisplayedDraft?.Selected.Length > 0 || _routeSaveNotice is not null;
        var before = _drafts.Select(d => new { Act = d.Key + 1, d.Value.Selected }).ToArray();
        foreach (var draft in _drafts.Values) draft.Reset();
        bool saved = Persistence.MapRouteNotebook.Local().Edit(Persistence.RouteBookKey.ForRun(_run), b => b.ClearNativeDrawing(_actIndex));
        _routeSaveNotice = !saved && hadPlan ? "predictor.map.clear_unsaved" : null;
        _prediction.ClearPlans();
        RecordMapEdit("Clear", new { Before = before, Saved = saved });
        _presenter = new(_prediction, _names, _text);
        ClearAnnotations(); _message = null;
        if (_pinnedCards != null || _previousPin != null) RefreshComparison(TrackedCards(), []);
        UpdateStatus();
    }

    internal bool AllowsNativeDrawing(InputEvent input)
    {
        if (!_featureEnabled) return true;
        // Do not intercept release/motion: native tools must finish normally,
        // including a gesture ending over the overlay or outside the map.
        if (input is not InputEventMouseButton { Pressed: true } button) return true;
        if (_nativeDrawing != null) return true;
        if (_details?.EditorOpen == true || _details?.HoverSurfaceContains(button.GlobalPosition) == true) return false;
        if (_details?.HoverNodeId is { } shown && FindObservation(shown) is { } location &&
            _visuals.TryGetValue(location.Point, out var visual) && GlobalRegion(visual).HasPoint(button.GlobalPosition))
            _details.CloseHover();
        return IsMapArea(button.GlobalPosition);
    }
}
