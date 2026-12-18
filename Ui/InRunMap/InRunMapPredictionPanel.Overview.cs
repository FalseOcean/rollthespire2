using System.Diagnostics;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    // First measuring several new CJK names at once can stall the entire
    // drawing gesture. Only the map labels wait for native glyphs. The floor
    // list, node details, route and choices are available immediately.
    private sealed record PendingOverview(MapPosition Point, string NodeId, PanelContainer Surface,
        InRunMapDetailObject[] Items, string? Prerequisite, string? Boots);
    private readonly List<PendingOverview> _waitingLabels = [];
    private InRunMapNodeDetailData? _openingPrompt;
    private MainPanelFontPreparation? _labelGlyphs;
    private bool _prepareLabels = true;

    private void CancelOverview()
    {
        _labelGlyphs?.Dispose();
        _labelGlyphs = null;
        _waitingLabels.Clear();
        _openingPrompt = null;
    }

    private bool PrepareNames(IEnumerable<string> names, TimeSpan remaining)
    {
        if (!_prepareLabels) return true;
        try
        {
            _labelGlyphs ??= new MainPanelFontPreparation(names.Select(name => (MainPanelTheme.Regular, name)));
            if (!_labelGlyphs.Advance(remaining)) return false;
        }
        catch (Exception ex)
        {
            _prepareLabels = false;
            RuntimeLog.WarnException("inRunMapGlyphPreparationFailed=true;fallback=direct", ex);
        }
        _labelGlyphs?.Dispose();
        _labelGlyphs = null;
        return true;
    }

    private static IEnumerable<string> OpeningLabels(InRunMapNodeDetailData prompt)
    {
        yield return prompt.Title;
        foreach (string line in prompt.Information) yield return line;
        foreach (var section in prompt.Sections)
        {
            yield return section.Title;
            yield return section.Text;
            foreach (var choice in section.Choices) yield return choice.Label;
        }
    }

    private void PrioritizeVisibleLabel()
    {
        // Recheck when the map scrolls between labels. Finish a partially
        // prepared name before switching its font work to another point.
        if (_waitingLabels.Count < 2 || _labelGlyphs != null) return;
        var toView = _map.GetGlobalTransformWithCanvas();
        var view = GetViewportRect();
        float bestDistance = float.MaxValue;
        int best = 0;
        for (int i = 0; i < _waitingLabels.Count; i++)
        {
            var label = _waitingLabels[i];
            if (!_ink.Regions.TryGetValue(label.Point, out var region)) continue;
            Vector2 center = toView * region.GetCenter();
            if (!view.HasPoint(center)) continue;
            float distance = Math.Abs(center.Y - view.GetCenter().Y);
            if (label.Items.Any(item => item.Kind == GameContentKind.Card)) distance -= view.Size.Y;
            if (distance < bestDistance) { best = i; bestDistance = distance; }
        }
        if (best != 0) (_waitingLabels[0], _waitingLabels[best]) = (_waitingLabels[best], _waitingLabels[0]);
    }

    private bool AdvanceOverview()
    {
        if (_waitingLabels.Count == 0 && _openingPrompt == null) return true;
        var budget = TimeSpan.FromMilliseconds(4);
        long start = Stopwatch.GetTimestamp();
        while (_waitingLabels.Count > 0)
        {
            PrioritizeVisibleLabel();
            var next = _waitingLabels[0];
            // Hover failures can replace an individual panel before it is ready.
            if (_annotations.GetValueOrDefault(next.Point) != next.Surface)
            {
                _labelGlyphs?.Dispose();
                _labelGlyphs = null;
                _waitingLabels.RemoveAt(0);
                continue;
            }
            TimeSpan remaining = budget - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero || !PrepareNames(next.Items.Select(OverviewName), remaining)) return false;
            _waitingLabels.RemoveAt(0);
            try { BuildOverview(next.Surface, next.Items, next.Prerequisite, next.Boots); }
            catch (Exception ex) { NodeInformationFailure((_actIndex, next.Point), next.NodeId, "node-label", ex); }
        }
        // The gift is the first decision on a fresh drawing. Warm only its
        // already projected text, after the labels. Never evaluate previews.
        if (_openingPrompt is { } prompt)
        {
            TimeSpan remaining = budget - Stopwatch.GetElapsedTime(start);
            if (remaining <= TimeSpan.Zero || !PrepareNames(OpeningLabels(prompt), remaining)) return false;
            _openingPrompt = null;
        }
        return true;
    }

    private void BuildOverview(PanelContainer surface, InRunMapDetailObject[] items, string? prerequisite, string? boots)
    {
        bool tracked = items.Any(item => item.Kind == GameContentKind.Card);
        var accent = new Color(tracked ? UsesDefaultOverviewCardCollection ? "ffda80" : "94f1dc" : "9ebcc7");
        surface.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new(.051f, .075f, .098f, .88f), BorderColor = accent, BorderWidthLeft = 3,
            ContentMarginLeft = 10, ContentMarginRight = 9, ContentMarginTop = 4, ContentMarginBottom = 4,
            CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5, CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5
        });
        var rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 2);
        surface.AddChild(rows);
        // Long shops and multi-reward encounters use two columns. The event
        // or encounter name, crossing and prerequisite each get a full row.
        int rewards = items.Count(item => item.Kind is not (GameContentKind.Encounter or GameContentKind.Event));
        var grid = new GridContainer { Columns = rewards > 4 ? 2 : 1, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 1);
        rows.AddChild(grid);
        foreach (var item in items)
        {
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 5);
            bool title = item.Kind is GameContentKind.Encounter or GameContentKind.Event;
            if (title)
            {
                rows.AddChild(row);
                rows.MoveChild(row, grid.GetIndex());
            }
            else grid.AddChild(row);
            if (item.Key.IsValid && _icons.Resolve(item.Key, item.Kind, IconVariant.Small).Texture is { } texture)
                row.AddChild(new TextureRect { Texture = texture, CustomMinimumSize = new(25, 25),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
            string name = OverviewName(item);
            bool card = item.Kind == GameContentKind.Card;
            row.AddChild(OverviewLine(name, card ? accent : new Color(title && rewards > 0 ? "c6d5db" : "f5f5ef"),
                card ? 21 : 19, grid.Columns == 2 && !title ? 200 : 300));
        }
        if (boots != null) rows.AddChild(OverviewLine(boots, new Color("98ebf2"), 18, 300));
        if (prerequisite != null)
        {
            var need = OverviewLine(prerequisite, new Color("ffd4a3"), 17, 260);
            need.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            need.ClipText = false;
            need.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            rows.AddChild(need);
        }
    }

    private string OverviewName(InRunMapDetailObject item) =>
        item.DisplayName ?? _names.Resolve(item.Key, item.Kind) +
            (item.UpgradeLevel > 0 ? "+" + (item.UpgradeLevel > 1 ? item.UpgradeLevel.ToString() : "") : "");

    private static Label OverviewLine(string text, Color color, int size, int maximumWidth)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore,
            ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new(Math.Min(maximumWidth, Mathf.Ceil(MainPanelTheme.Regular.GetStringSize(text, fontSize: size).X) + 2), size + 4),
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        MainPanelTheme.ApplyFont(label);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private readonly List<Rect2> _overviewObstacles = [];
    private readonly HashSet<MapPosition> _deferred = [];

    private void PositionOverview()
    {
        if (_annotations.Count == 0) return;
        var inverse = _screen.GetGlobalTransform().AffineInverse();
        var mapToScreen = inverse * _map.GetGlobalTransform();
        var canvas = GetCanvasTransform().AffineInverse() * GetViewportRect();
        var bounds = inverse * _screen.GetGlobalRect().Intersection(canvas);
        float top = Math.Max(bounds.Position.Y + 6, VisibleTopBarRegion() is { } bar ? (inverse * bar).End.Y + 6 : 90);
        var area = new Rect2(bounds.Position.X + 8, top, Math.Max(1, bounds.Size.X - 16), Math.Max(1, bounds.End.Y - top - 10));
        _overviewObstacles.Clear();
        foreach (var region in _ink.Regions.Values)
        {
            var obstacle = mapToScreen * region;
            if (area.Intersects(obstacle)) _overviewObstacles.Add(obstacle.Grow(6));
        }
        void Avoid(Control? control)
        {
            if (control != null && control.IsVisibleInTree()) _overviewObstacles.Add((inverse * control.GetGlobalRect()).Grow(5));
        }
        Avoid(_collectionPicker);
        Avoid(_collectionPickerIssue);
        Avoid(_cardLocations);
        Avoid(_pinCards);
        Avoid(_comparisonMenu);
        Avoid(_returnToSource);
        Avoid(_analysisRouteMenu);
        Avoid(_forecastStatus);
        Avoid(_screen.GetNodeOrNull<Control>("%DrawingTools"));
        Avoid(_screen.GetNodeOrNull<Control>("%MapLegend"));
        Avoid(_screen.GetNodeOrNull<Control>("%ShareButton"));
        Avoid(_screen.GetNodeOrNull<Control>("Back"));
        // Every uncomputed point retains its own hover explanation. Repeat
        // the same waiting source only once per visible stretch of the route.
        int firstWaiting = int.MaxValue;
        foreach (var waiting in _deferred)
            if (_ink.Regions.TryGetValue(waiting, out var pending) && area.HasPoint((mapToScreen * pending).GetCenter()))
                firstWaiting = Math.Min(firstWaiting, waiting.Row);
        foreach (var (point, annotation) in _annotations)
        {
            if (annotation.GetChildCount() == 0 || !_ink.Regions.TryGetValue(point, out var local)) { annotation.Hide(); continue; }
            var region = mapToScreen * local;
            var center = region.GetCenter();
            if (!area.HasPoint(center) || _deferred.Contains(point) && point.Row != firstWaiting) { annotation.Hide(); continue; }
            // Reserve the same space while hovering so adjacent labels don't jump.
            annotation.Visible = !(_details.HoverNodeId is { } shown && _nodeDetails.TryGetValue(point, out var detail) && detail.NodeId == shown);
            var box = PlaceOverview(area, region, annotation.Size, _overviewObstacles);
            if (annotation.Position != box.Position) annotation.Position = box.Position;
            _overviewObstacles.Add(box.Grow(5));
        }
    }

    internal static Rect2 PlaceOverview(Rect2 area, Rect2 anchor, Vector2 size, List<Rect2> obstacles)
    {
        float center = anchor.GetCenter().Y - size.Y * .5f;
        bool preferRight = anchor.GetCenter().X < area.GetCenter().X;
        var best = default(Rect2);
        float bestCost = float.MaxValue;
        // First try a centered label on either side. Above and below are
        // useful in the narrow space between two adjacent map points.
        for (int i = 0; i < 8; i++)
        {
            bool right = (i % 2 == 0) == preferRight;
            float x = i < 6 ? right ? anchor.End.X + 12 : anchor.Position.X - size.X - 12
                : anchor.GetCenter().X - size.X * .5f;
            float y = i < 2 ? center : i is 2 or 3 or 6 ? anchor.Position.Y - size.Y - 9 : anchor.End.Y + 9;
            var box = new Rect2(Math.Clamp(x, area.Position.X, Math.Max(area.Position.X, area.End.X - size.X)),
                Math.Clamp(y, area.Position.Y, Math.Max(area.Position.Y, area.End.Y - size.Y)), size.X, size.Y);
            float cost = 0;
            foreach (var obstacle in obstacles)
            {
                if (!box.Intersects(obstacle)) continue;
                cost += box.Intersection(obstacle).Area;
                if (cost >= bestCost) break;
            }
            if (cost == 0) return box;
            if (cost < bestCost) { best = box; bestCost = cost; }
        }
        return best;
    }
}
