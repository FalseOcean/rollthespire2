using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private const int NavigationFontSize = 19;
    private MenuButton _cardLocations = null!;
    private Button _returnToSource = null!;
    private readonly List<MapPosition> _cardPoints = [];
    private int? _attentionRow;

    private void InitializeNavigation()
    {
        _cardLocations = new MenuButton { Name = "OverviewCardLocations", Theme = _collectionPicker.Theme, Flat = false, Visible = false };
        _returnToSource = new Button { Name = "OverviewReturnToSource", Theme = _collectionPicker.Theme, Visible = false };
        InitializeComparison();
        InitializeAnalysisRouteMenu();
        foreach (var button in new Button[] { _cardLocations, _pinCards, _comparisonMenu, _returnToSource, _analysisRouteMenu })
        {
            button.MouseFilter = MouseFilterEnum.Stop;
            MainPanelTheme.ApplyButton(button);
            MainPanelTheme.ApplyFont(button);
            button.AddThemeFontSizeOverride("font_size", NavigationFontSize);
            AddChild(button);
        }
        var menu = _cardLocations.GetPopup();
        menu.Theme = _collectionPicker.Theme;
        menu.AddThemeFontSizeOverride("font_size", NavigationFontSize);
        menu.AddThemeConstantOverride("v_separation", 10);
        menu.AboutToPopup += () => PrepareBottomMenu(_cardLocations, menu);
        menu.IndexPressed += index =>
        {
            if (index >= 0 && index < _cardPoints.Count) ScrollToRow(_cardPoints[(int)index].Row);
        };
        _returnToSource.Pressed += () => { if (_attentionRow is { } row) ScrollToRow(row); };
    }

    private void PrepareBottomMenu(Button button, PopupMenu menu)
    {
        CancelStroke();
        _details.CloseHover();
        // Godot may shift a wide popup left. Wait for its final width and
        // keep it clear of any actions wrapped above the trigger, too.
        Callable.From(() =>
        {
            if (!IsInstanceValid(menu) || !menu.Visible || !IsInstanceValid(button) || !button.IsVisibleInTree()) return;
            if (!menu.IsEmbedded()) return;
            int bottom = (int)button.GetGlobalTransformWithCanvas().Origin.Y;
            void Avoid(Control? control)
            {
                if (control == null || !control.IsVisibleInTree()) return;
                var box = control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);
                if (box.End.X > menu.Position.X && box.Position.X < menu.Position.X + menu.Size.X)
                    bottom = Math.Min(bottom, (int)box.Position.Y);
            }
            Avoid(_cardLocations);
            Avoid(_pinCards);
            Avoid(_comparisonMenu);
            Avoid(_returnToSource);
            Avoid(_analysisRouteMenu);
            Avoid(_collectionPickerIssue);
            Avoid(_screen.GetNodeOrNull<Control>("%DrawingTools"));
            Avoid(_screen.GetNodeOrNull<Control>("%ShareButton"));
            menu.Position = new(menu.Position.X, Math.Max(0, bottom - menu.Size.Y - 6));
        }).CallDeferred();
    }

    private void ClearNavigation()
    {
        _cardPoints.Clear();
        _attentionRow = null;
        _pickerLayout = null;
        if (_cardLocations == null) return;
        var menu = _cardLocations.GetPopup();
        menu.Hide(); menu.Clear();
        _cardLocations.Hide(); _returnToSource.Hide();
        ClearComparisonControls();
        CloseAnalysisRouteMenu();
    }

    private void RefreshNavigation()
    {
        if (_cardLocations == null || DisplayedDraft is not { } draft) return;
        _cardLocations.Text = _text.Format(UsesDefaultOverviewCardCollection
            ? "predictor.map.rare_locations" : "predictor.map.card_locations", _cardPoints.Distinct().Count());

        // A drawn suffix can be several screens away from the choice it
        // depends on. Take the player back to the first actionable row.
        if (_presenter.EarlierInput() is { } input && PredictorMapNodeIdentity.TryParse(input.NodeId, out var earlier))
            _attentionRow = earlier.Point.Row;
        else if (_deferred.Count > 0 && _prediction.Forecast?.Nodes.LastOrDefault() is { Advanced: false } last &&
            PredictorMapNodeIdentity.TryParse(last.Position.NodeId, out var source))
            _attentionRow = source.Point.Row;
        else if (draft.ReadyPrefix.Length < draft.Selected.Length)
            _attentionRow = (draft.Previous?.Row ?? -1) + draft.ReadyPrefix.Length + 1;
        if (_attentionRow is { } row)
            _returnToSource.Text = _text.Format("predictor.map.locate_floor", _run.TotalFloor + row - (draft.Previous?.Row ?? -1));
    }

    private float RowCenter(int row, Transform2D toPanel)
    {
        foreach (var (point, region) in _ink.Regions)
            if (point.Row == row) return (toPanel * region.GetCenter()).Y;
        return 0;
    }

    private void AlignNavigation(Rect2 bounds, float attentionY)
    {
        var picker = _collectionPicker.GetRect();
        var next = new Vector2(picker.End.X + 10, picker.Position.Y);
        var inverse = GetGlobalTransform().AffineInverse();
        float right = bounds.End.X - 12;
        if (_screen.GetNodeOrNull<Control>("%ShareButton") is { } share && share.IsVisibleInTree())
            right = Math.Min(right, (inverse * share.GetGlobalRect()).Position.X - 10);
        // On narrow canvases use the space above the native drawing tools
        // too, so the location and comparison stay together on one row.
        float wrapLeft = Math.Clamp(_pickerLayout?.Tools.Position.X ?? picker.Position.X,
            bounds.Position.X + 12, Math.Max(bounds.Position.X + 12, picker.Position.X));
        float wrapTop = Math.Min(picker.Position.Y, _pickerLayout?.Tools.Position.Y ?? picker.Position.Y);
        bool showTarget = _attentionRow != null && (attentionY < bounds.Position.Y + 90 || attentionY > bounds.End.Y - 90);
        void Place(Button button, bool show)
        {
            button.Visible = show;
            if (!show) return;
            button.Size = new(button.GetCombinedMinimumSize().X + 16, picker.Size.Y);
            if (next.X + button.Size.X > right)
                next = new(wrapLeft, Math.Min(wrapTop, next.Y) - button.Size.Y - 6);
            button.Position = next;
            next.X += button.Size.X + 10;
        }
        Place(_cardLocations, _cardPoints.Count != 0);
        Place(_pinCards, _showPin);
        Place(_comparisonMenu, _showComparison);
        Place(_returnToSource, showTarget);
        _analysisRouteMenu.Text = AnalysisRouteText("menu");
        Place(_analysisRouteMenu, ShowAnalysisRouteMenu);
        // Each wrap moves up one row. Leave room for every visible action
        // even when a long menu has to scroll.
        if (_collectionPickerIssue.Visible)
            _collectionPickerIssue.Position = new(picker.Position.X, next.Y - _collectionPickerIssue.Size.Y - 6);
        float available = (GetGlobalTransformWithCanvas() * next).Y - 6;
        var max = new Vector2I((int)Math.Max(1, bounds.Size.X - 24), (int)Math.Max(1, Math.Min(bounds.Size.Y * .7f, available)));
        _collectionPicker.GetPopup().MaxSize = max;
        if (_cardLocations.Visible) _cardLocations.GetPopup().MaxSize = max;
        if (_comparisonMenu.Visible) _comparisonMenu.GetPopup().MaxSize = max;
        if (_analysisRouteMenu.Visible) _analysisRouteMenu.GetPopup().MaxSize = max;
    }

    private bool RouteNavigationBlocksMap(Vector2 global) => _cardLocations != null &&
        (_cardLocations.GetPopup().Visible || _comparisonMenu.GetPopup().Visible || _analysisRouteMenu.GetPopup().Visible ||
        _pinCards.IsVisibleInTree() && _pinCards.GetGlobalRect().HasPoint(global) ||
        _comparisonMenu.IsVisibleInTree() && _comparisonMenu.GetGlobalRect().HasPoint(global) ||
        _cardLocations.IsVisibleInTree() && _cardLocations.GetGlobalRect().HasPoint(global) ||
        _returnToSource.IsVisibleInTree() && _returnToSource.GetGlobalRect().HasPoint(global) ||
        _analysisRouteMenu.IsVisibleInTree() && _analysisRouteMenu.GetGlobalRect().HasPoint(global));

    private void ScrollToRow(int row)
    {
        if (!_featureEnabled || !_screen.IsOpen || _actIndex != _run.CurrentActIndex || _nativeDrawing != null ||
            !_visuals.Keys.Any(point => point.Row == row)) return;
        // Use the native map's own row-to-scroll conversion and smooth scroll
        // target. Do not focus, select or send input to a map point.
        _details.CloseHover();
        if (NativeRowScroll(_screen, row) is { } y && float.IsFinite(y))
            _screen.Set(NMapScreen.PropertyName._targetDragPos, new Vector2(0, y));
    }

    internal static float? NativeRowScroll(NMapScreen screen, int row)
    {
        // 0.111 uses this conversion inline in NMapScreen. Referencing the
        // later generated MethodName field would fail before HasMethod runs.
        const string method = "GetRowScrollPos";
        if (screen.HasMethod(method))
        {
            var scroll = screen.Call(method, row);
            return scroll.VariantType == Variant.Type.Float ? scroll.AsSingle() : null;
        }
        var distance = screen.Get("_distY");
        return distance.VariantType == Variant.Type.Float && distance.AsSingle() > 0
            ? -600f + row * distance.AsSingle() : null;
    }
}
