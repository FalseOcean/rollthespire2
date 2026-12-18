using Godot;
using RolltheSpire2.Core.Prediction.Maps;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class VerticalMapView
{
    private MapPosition[] _highlight = Array.Empty<MapPosition>();
    private bool _committed;
    private bool _drawing;
    private readonly List<MapStrokePoint> _stroke = new();
    private Line2D? _strokeLine;
    public event Action<IReadOnlyList<MapStrokePoint>>? StrokeFinished;
    public event Action? StrokeStarted;
    public bool IsDrawing => _drawing;
    public bool ReadOnly { get; set; }
    public override void _EnterTree()
    {
        GetWindow().FocusExited += CancelStroke;
        if (_map is not null && _material is null) DrawMap();
    }

    private bool _showFlightJumps;
    public void SetRoute(IReadOnlyList<MapPosition>? path, bool committed, bool clearStroke = false, bool showFlightJumps = false)
    {
        _highlight = path?.ToArray() ?? Array.Empty<MapPosition>();
        _committed = committed;
        _showFlightJumps = showFlightJumps;
        if (clearStroke) _stroke.Clear();
        DrawMap();
    }

    private readonly record struct MapLayout(float Left, float Top, float Column, float Row, int MaxRow)
    {
        internal Vector2 Position(MapStrokePoint point) =>
            new(Left + (float)point.Column * Column, Top + (MaxRow - (float)point.Row) * Row);
    }

    private MapLayout RouteLayout()
    {
        int maxRow = _map?.Points.Max(p => p.Position.Row) ?? 1;
        float padding = PreferredRoomSize > 0 ? PreferredRoomSize : VerticalPadding;
        float row = Math.Min(52, Math.Max(1, (Size.Y - padding) / Math.Max(1, maxRow)));
        float width = Math.Min(Math.Max(1, Size.X - 56), 310);
        return new((Size.X - width) / 2, (Size.Y - maxRow * row) / 2, width / Math.Max(1, (_map?.Columns ?? 7) - 1), row, maxRow);
    }
    internal Vector2 StrokePosition(MapStrokePoint point) => RouteLayout().Position(point);
    private void AppendStroke(Vector2 local)
    {
        var l = RouteLayout();
        var sample = new MapStrokePoint((local.X - l.Left) / l.Column, l.MaxRow - (local.Y - l.Top) / l.Row);
        if (_stroke.Count > 0 && l.Position(_stroke[^1]).DistanceSquaredTo(local) < 4) return;
        // Bounded UI history; preserve the whole gesture if an unusually long scribble arrives.
        if (_stroke.Count >= 2048)
            for (int i = _stroke.Count - 2; i > 0; i -= 2) _stroke.RemoveAt(i);
        _stroke.Add(sample);
        // Resizing reprojects the full stroke in DrawMap. Normal motion only
        // adds the new point. Starting over or thinning the history replaces it.
        if (IsInstanceValid(_strokeLine) && _strokeLine!.GetPointCount() == _stroke.Count - 1)
            _strokeLine.AddPoint(l.Position(sample));
        else UpdateStrokeLine();
    }
    private void UpdateStrokeLine()
    {
        if (!IsInstanceValid(_strokeLine)) return;
        if (_stroke.Count == 0) { _strokeLine!.ClearPoints(); return; }
        var layout = RouteLayout();
        var points = new Vector2[_stroke.Count];
        for (int i = 0; i < points.Length; i++) points[i] = layout.Position(_stroke[i]);
        _strokeLine!.Points = points;
    }
    private void CancelStroke()
    {
        if (!_drawing) return;
        _drawing = false; _stroke.Clear(); UpdateStrokeLine();
    }
    public override void _GuiInput(InputEvent @event)
    {
        if (ReadOnly) return;
        if (_map is not null && @event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } down)
        {
            _drawing = true; _stroke.Clear(); StrokeStarted?.Invoke(); AppendStroke(down.Position); AcceptEvent();
        }
    }
    public override void _Input(InputEvent @event)
    {
        if (!_drawing) return;
        if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true })
        {
            CancelStroke(); GetViewport().SetInputAsHandled(); return;
        }
        if (@event is InputEventMouseMotion motion)
        {
            AppendStroke(GetGlobalTransformWithCanvas().AffineInverse() * motion.Position);
            GetViewport().SetInputAsHandled();
        }
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false } up)
        {
            AppendStroke(GetGlobalTransformWithCanvas().AffineInverse() * up.Position);
            _drawing = false;
            if (_stroke.Count >= 2) StrokeFinished?.Invoke(Array.AsReadOnly(_stroke.ToArray()));
            else { _stroke.Clear(); UpdateStrokeLine(); }
            GetViewport().SetInputAsHandled();
        }
    }
}
