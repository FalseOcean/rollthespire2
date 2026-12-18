using Godot;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using GamePointType = MegaCrit.Sts2.Core.Map.MapPointType;

using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

/// <summary>Pure display of an immutable standard map. All Godot work stays on the UI thread.</summary>
internal sealed partial class VerticalMapView : Control
{
    internal static readonly Color PaperColor = new("c8bda8");
    private const float VerticalPadding = 60;
    private const float RoomFraction = .95f;
    internal int PreferredRoomSize { get; init; }
    private MapPrediction? _map;
    private Texture2D?[] _bossIcons = Array.Empty<Texture2D?>();
    private Texture2D? _ancientIcon;
    private IUiTextProvider? _text;
    private ShaderMaterial? _material;
    private Color _backgroundColor = PaperColor;
    private MapPointType? _pointTypeHighlight;
    private MapPosition? _currentPosition;
    private Persistence.SeenAct? _walked;
    private int _updateDepth;
    private bool _redrawPending;
    private MapPredictionPoint[] _rooms = [];
    private readonly List<TextureRect> _icons = [];
    private readonly Dictionary<TextureRect, Label> _captions = [];
    private Node2D? _edges;
    private readonly List<Line2D> _lines = [];

    // Binding a map also restores its route, highlighted rooms and walked path.
    // Keep the result synchronous while constructing only the final set of nodes.
    internal IDisposable BeginUpdate()
    {
        _updateDepth++;
        return new MapUpdate(this);
    }

    private sealed class MapUpdate(VerticalMapView owner) : IDisposable
    {
        public void Dispose()
        {
            if (--owner._updateDepth == 0 && owner._redrawPending) owner.DrawMap();
        }
    }

    public VerticalMapView()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Stop;
        VisibilityChanged += () => { if (!IsVisibleInTree()) CancelStroke(); };
        Resized += DrawMap;
    }
    public void Bind(MapPrediction map, Texture2D?[] bosses, Texture2D? ancient, IUiTextProvider text)
    {
        Clear();
        _map = map; _bossIcons = bosses; _ancientIcon = ancient; _text = text;
        _rooms = map.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column).ToArray();
        _icons.EnsureCapacity(_rooms.Length);
        _lines.EnsureCapacity(_rooms.Length + _rooms.Length / 2);
        DrawMap();
    }
    internal void SetWalkedRoute(Persistence.SeenAct? seen)
    {
        if (ReferenceEquals(_walked, seen)) return;
        _walked = seen;
        DrawMap();
    }
    public void SetBackgroundColor(Color color)
    {
        if (_backgroundColor == color) return;
        _backgroundColor = color;
        _material?.SetShaderParameter("map_color", color.Lerp(Colors.Gray, .5f));
    }
    public void SetPointTypeHighlight(MapPointType? type)
    {
        if (_pointTypeHighlight == type) return;
        _pointTypeHighlight = type;
        DrawMap();
    }
    public void SetCurrentPosition(MapPosition? position)
    {
        if (_currentPosition == position) return;
        _currentPosition = position;
        DrawMap();
    }
    public void Clear()
    {
        CancelStroke();
        _highlight = Array.Empty<MapPosition>(); _stroke.Clear(); _resolvedRooms.Clear();
        _currentPosition = null; _previewRooms.Clear();
        _map = null; _walked = null; _bossIcons = []; _ancientIcon = null;
        _rooms = []; _icons.Clear(); _captions.Clear();
        _edges = null; _lines.Clear(); _strokeLine = null;
        if (GetChildCount() > 0)
            foreach (var child in GetChildren()) child.Free();
    }
    public void ApplyLocalization(IUiTextProvider text) { _text = text; DrawMap(); }
    public override void _ExitTree() { CancelStroke(); GetWindow().FocusExited -= CancelStroke; _material?.Dispose(); _material = null; }
    private void DrawMap()
    {
        if (_updateDepth > 0) { _redrawPending = true; return; }
        _redrawPending = false;
        if (_map is null || _text is null) return;
        _material ??= CreateIconMaterial(_backgroundColor);
        var layout = RouteLayout();
        float side = Math.Min(PreferredRoomSize > 0 ? PreferredRoomSize : 48,
            RoomFraction * Math.Min(layout.Row, layout.Column));
        float edgeInset = side * .32f;
        Vector2 At(MapPosition p) => layout.Position(new MapStrokePoint(p.Column, p.Row));
        var selected = _highlight.ToHashSet();
        var selectedEdges = _highlight.Zip(_highlight.Skip(1)).ToHashSet();
        Color accent = _committed ? new Color("187b62") : new Color("bd6515");
        // For this immutable map, rooms retain their identities and links
        // retain their draw order across highlights, route edits and resizes.
        if (_edges is null) { _edges = new Node2D(); AddChild(_edges); }
        int lineIndex = 0;
        void Line(Vector2[] points, float width, Color color)
        {
            bool create = lineIndex == _lines.Count;
            var line = create ? new Line2D { Antialiased = true } : _lines[lineIndex];
            lineIndex++;
            line.Points = points;
            line.Width = width;
            line.DefaultColor = color;
            if (create) { _lines.Add(line); _edges.AddChild(line); }
        }
        void Ring(MapPosition position, float fraction, float width, Color color)
        {
            var center = At(position);
            var ring = new Vector2[33];
            for (int i = 0; i < ring.Length; i++) ring[i] = center + Vector2.FromAngle(i * Mathf.Tau / 32) * side * fraction;
            Line(ring, width, color);
        }
        void DrawEdge(MapPosition from, MapPosition to, bool active)
        {
            Vector2 a = At(from), b = At(to), d = (b - a).Normalized();
            Line([a + d * edgeInset, b - d * edgeInset], active ? 3.5f : 1.25f,
                active ? accent : new Color("756b5c", selected.Count > 0 ? .35f : 1f));
        }
        foreach (var p in _map.Points)
            foreach (var child in p.Children)
                DrawEdge(p.Position, child, selectedEdges.Remove((p.Position, child)));
        if (_showFlightJumps)
            foreach (var (from, to) in selectedEdges) DrawEdge(from, to, true);
        var walked = _walked?.Walked ?? [];
        var walkedSet = walked.ToHashSet();
        foreach (var (from, to) in walked.Zip(walked.Skip(1)))
        {
            Vector2 a = At(from), b = At(to), d = (b - a).Normalized();
            Line([a + d * edgeInset, b - d * edgeInset], 4, new Color("315b98"));
        }
        int bossIndex = 0;
        var roomIcons = new Dictionary<MapPointType, Texture2D?>();
        for (int index = 0; index < _rooms.Length; index++)
        {
            var p = _rooms[index];
            Texture2D? icon;
            bool special = p.Type is MapPointType.Boss or MapPointType.Ancient;
            string label = _text.Get("ui1.map.type." + p.Type);
            var actualRoom = _walked?.Rooms.FirstOrDefault(r => r.Position == p.Position);
            bool resolved = p.Type == MapPointType.Unknown && (actualRoom is not null || _resolvedRooms.ContainsKey(p.Position));
            if (resolved)
            {
                var category = actualRoom?.Type ?? _resolvedRooms[p.Position];
                icon = NativeMapRoomIcons.ResolveHistoryIcon(GamePointType.Unknown, category);
                label = string.Format(_text.Get("ui1.map.unknown.tooltip"), _text.Get(category == MegaCrit.Sts2.Core.Rooms.RoomType.Elite ? "ui1.map.type.Elite" : "ui1.map.room." + category));
                if (_previewRooms.Contains(p.Position)) label += "\n" + _text.Get("predictor.runtime.unknown_preview");
            }
            else if (p.Type == MapPointType.Boss) icon = _bossIcons.ElementAtOrDefault(bossIndex++);
            else if (p.Type == MapPointType.Ancient) icon = _ancientIcon;
            else if (!roomIcons.TryGetValue(p.Type, out icon))
                roomIcons[p.Type] = icon = ResolveRoomIcon(p.Type);
            if (selected.Contains(p.Position)) Ring(p.Position, .4f, 2, accent);
            if (_pointTypeHighlight == p.Type) Ring(p.Position, .47f, 1.25f, new Color("ead39b"));
            if (_currentPosition == p.Position || walked.Length > 0 && walked[^1] == p.Position)
                Ring(p.Position, .52f, 3, new Color("9b551b"));
            bool create = index == _icons.Count;
            var texture = create ? new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Pass } : _icons[index];
            var size = Vector2.One * (special ? side * .85f : side);
            texture.Texture = icon;
            texture.Position = At(p.Position) - size / 2;
            // Godot stores the far edge as an offset. Derive it at the new
            // position to avoid carrying rounding error across resizes.
            texture.Size = size;
            UiTooltip.Set(texture, label + $" · {p.Position.Row}");
            texture.Modulate = selected.Count > 0 && !selected.Contains(p.Position) && !walkedSet.Contains(p.Position)
                ? new Color(1, 1, 1, .38f) : Colors.White;
            if (p.Type == MapPointType.Unknown)
                texture.Name = (resolved ? "ResolvedUnknown_" : "Unknown_") + $"{p.Position.Column}_{p.Position.Row}";
            texture.Material = special || resolved ? null : _material;
            if (create) { _icons.Add(texture); AddChild(texture); }
            if (icon is null)
            {
                if (!_captions.TryGetValue(texture, out var caption))
                {
                    caption = MainPanelTheme.Label(label, Ui1TextRole.Meta);
                    caption.Size = new Vector2(130, 20);
                    caption.HorizontalAlignment = HorizontalAlignment.Center;
                    caption.MouseFilter = MouseFilterEnum.Ignore;
                    _captions.Add(texture, caption);
                    AddChild(caption);
                    MoveChild(caption, texture.GetIndex() + 1);
                }
                caption.Text = label;
                caption.Position = At(p.Position) + new Vector2(-65, 0);
            }
            else if (_captions.Remove(texture, out var prior)) prior.Free();
        }
        for (int i = _lines.Count - 1; i >= lineIndex; i--) _lines[i].Free();
        _lines.RemoveRange(lineIndex, _lines.Count - lineIndex);
        if (_strokeLine is null)
        {
            _strokeLine = new Line2D { Name = "RouteStroke", Width = 3, DefaultColor = new Color(.1f, .4f, .75f, .45f), Antialiased = true };
            AddChild(_strokeLine);
        }
        UpdateStrokeLine();
    }
    internal static Texture2D? ResolveRoomIcon(MapPointType type) => NativeMapRoomIcons.Resolve((GamePointType)(int)type);

    internal static ShaderMaterial CreateIconMaterial(Color backgroundColor) =>
        NativeMapRoomIcons.CreateMaterial(ResourceLoader.Load<PackedScene>("res://scenes/ui/normal_map_point.tscn"), backgroundColor);
}
