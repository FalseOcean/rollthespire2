using RolltheSpire2.Infrastructure.Persistence;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private OptionButton _collectionPicker = null!;
    private Label _collectionPickerIssue = null!;
    private DrawingCardCollectionPreferenceStore _collectionPreferenceStore = null!;
    private CardCollectionStore _collectionLibrary = null!;
    private readonly List<CardCollectionSnapshot?> _collectionChoices = [];
    private string? _collectionPreferenceIssue;

    private string CollectionText(string key) => _text.Get("predictor.map.card_collection." + key);
    private string OverviewCollectionName => _overviewCardCollection?.Name ?? CollectionText("all_rare");

    private void InitializeCollectionPicker()
    {
        string state = PlayerDataFiles.StateDirectory(OS.GetUserDataDir());
        _collectionPreferenceStore = new(state);
        _collectionLibrary = new(state);
        _collectionPicker = new OptionButton { Name = "OverviewCardCollectionPicker", FitToLongestItem = false,
            ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Stop, Theme = MainPanelTheme.Create() };
        MainPanelTheme.ApplyOptionButton(_collectionPicker);
        MainPanelTheme.ApplyFont(_collectionPicker);
        _collectionPicker.AddThemeFontSizeOverride("font_size", NavigationFontSize);
        _collectionPicker.GetPopup().AddThemeFontSizeOverride("font_size", NavigationFontSize);
        _collectionPicker.GetPopup().Theme = _collectionPicker.Theme;
        AddChild(_collectionPicker);
        _collectionPickerIssue = new Label { Name = "OverviewCardCollectionIssue", Visible = false,
            MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        MainPanelTheme.ApplyFont(_collectionPickerIssue);
        _collectionPickerIssue.AddThemeFontSizeOverride("font_size", 14);
        _collectionPickerIssue.AddThemeColorOverride("font_color", new Color("f1b08a"));
        AddChild(_collectionPickerIssue);
        _collectionPicker.GetPopup().AboutToPopup += () =>
        {
            PrepareBottomMenu(_collectionPicker, _collectionPicker.GetPopup());
            PopulateOverviewCollections();
        };
        _collectionPicker.ItemSelected += SelectOverviewCollection;
        InitializeNavigation();
        ReloadOverviewCollectionPreference();
        PopulateOverviewCollections();
        UpdateCollectionPicker();
    }

    private void ReloadOverviewCollectionPreference()
    {
        try
        {
            _overviewCardCollection = _collectionPreferenceStore.Load()?.Copy();
            _collectionPreferenceIssue = null;
        }
        catch (Exception error)
        {
            // Preserve the current choice and the unreadable file. On a first
            // opening the explicit message discloses the all-rare default.
            _collectionPreferenceIssue = "load_failed";
            RuntimeLog.WarnException("inRunMapCollectionPreferenceFailed=true;stage=load", error);
        }
        RefreshOverviewCardCollection();
    }

    private static bool SameOverviewCollection(CardCollectionSnapshot? left, CardCollectionSnapshot? right) =>
        left == null || right == null ? left == right : left.Id == right.Id && left.Name == right.Name &&
            left.Revision == right.Revision && left.Cards.SequenceEqual(right.Cards);

    private void PopulateOverviewCollections()
    {
        _collectionPicker.Clear();
        _collectionChoices.Clear();
        _collectionChoices.Add(null);
        _collectionPicker.AddItem(CollectionText("all_rare"), 0);
        _collectionLibrary.Refresh();
        foreach (var collection in _collectionLibrary.GetAll().OrderBy(value => value.Name, StringComparer.CurrentCulture))
        {
            _collectionChoices.Add(collection);
            _collectionPicker.AddItem(collection.Name, _collectionChoices.Count - 1);
        }
        int selected = _collectionChoices.FindIndex(value => SameOverviewCollection(value, _overviewCardCollection));
        if (selected < 0)
        {
            selected = _collectionChoices.Count;
            _collectionChoices.Add(_overviewCardCollection!.Copy());
            _collectionPicker.AddItem(_text.Format("predictor.map.card_collection.saved_version", OverviewCollectionName), selected);
        }
        if (_collectionLibrary.LoadIssues.Count > 0)
        {
            _collectionPicker.AddItem(CollectionText("library_failed"));
            _collectionPicker.SetItemDisabled(_collectionPicker.ItemCount - 1, true);
        }
        _collectionPicker.Select(selected);
        UpdateCollectionPicker();
    }

    private void SelectOverviewCollection(long index)
    {
        if (index < 0 || index >= _collectionChoices.Count) return;
        var selection = _collectionChoices[(int)index]?.Copy();
        try
        {
            // A failed save must not pretend the new selection was remembered.
            _collectionPreferenceStore.Save(selection);
            _collectionPreferenceIssue = null;
            if (selection == null) UseDefaultOverviewCardCollection();
            else UseOverviewCardCollection(selection);
        }
        catch (Exception error)
        {
            _collectionPreferenceIssue = "save_failed";
            RuntimeLog.WarnException("inRunMapCollectionPreferenceFailed=true;stage=save", error);
            int previous = _collectionChoices.FindIndex(value => SameOverviewCollection(value, _overviewCardCollection));
            if (previous >= 0) _collectionPicker.Select(previous);
        }
        UpdateCollectionPicker();
    }

    private (Rect2 Bounds, Rect2 Tools, float AttentionY)? _pickerLayout;

    private void UpdateCollectionPicker()
    {
        _pickerLayout = null;
        FollowCollectionPicker();
    }

    private void FollowCollectionPicker()
    {
        if (_collectionPicker == null) return;
        bool visible = _featureEnabled && _screen.IsOpen && IsVisibleInTree() &&
            ActiveScreenContext.Instance.IsCurrent(_screen);
        if (!visible)
        {
            if (_pickerLayout == null && !_collectionPicker.Visible) return;
            _pickerLayout = null;
            _collectionPicker.Hide(); _collectionPickerIssue.Hide();
            _collectionPicker.GetPopup().Hide(); _cardLocations.GetPopup().Hide();
            _cardLocations.Hide(); _returnToSource.Hide();
            _comparisonMenu.GetPopup().Hide(); _comparisonMenu.Hide(); _pinCards.Hide();
            CloseAnalysisRouteMenu(); _analysisRouteMenu.Hide();
            return;
        }
        if (!_collectionPicker.Visible) RefreshAnalysisRouteAvailability();
        var inverse = GetGlobalTransform().AffineInverse();
        var canvas = GetCanvasTransform().AffineInverse() * GetViewportRect();
        var bounds = inverse * _screen.GetGlobalRect().Intersection(canvas);
        var tools = _screen.GetNodeOrNull<Control>("%DrawingTools");
        var area = tools == null ? new Rect2(bounds.Position.X + 12, bounds.End.Y - 50, 0, 38) : inverse * tools.GetGlobalRect();
        float attentionY = _attentionRow is { } row ? RowCenter(row, inverse * _map.GetGlobalTransform()) : 0;
        if (_pickerLayout == (bounds, area, attentionY)) return;
        if (_pickerLayout is { } old && old.Bounds == bounds && old.Tools == area)
        {
            _pickerLayout = (bounds, area, attentionY);
            AlignNavigation(bounds, attentionY);
            return;
        }
        _pickerLayout = (bounds, area, attentionY);
        _collectionPicker.Show();
        _collectionPickerIssue.Text = _collectionPreferenceIssue == "load_failed"
            ? _text.Format("predictor.map.card_collection.load_failed", OverviewCollectionName)
            : _collectionPreferenceIssue is { } issue ? CollectionText(issue) : "";
        _collectionPickerIssue.Visible = _collectionPickerIssue.Text.Length > 0;
        _collectionPicker.Text = _text.Format("predictor.map.card_collection.current", OverviewCollectionName);
        float width = Math.Max(1, Math.Min(280, bounds.Size.X - 24));
        // Reserve one height even before the first match or missing floor.
        float height = Math.Max(_cardLocations.GetCombinedMinimumSize().Y, _returnToSource.GetCombinedMinimumSize().Y);
        _collectionPicker.CustomMinimumSize = new(width, Math.Max(38, height));
        _collectionPicker.Size = new(width, _collectionPicker.GetCombinedMinimumSize().Y);
        var position = new Vector2(area.End.X + 12, area.GetCenter().Y - _collectionPicker.Size.Y * .5f);
        if (position.X + width > bounds.End.X - 12)
            position = new(area.Position.X, area.Position.Y - _collectionPicker.Size.Y - 8);
        position.X = Math.Clamp(position.X, bounds.Position.X + 12, Math.Max(bounds.Position.X + 12, bounds.End.X - width - 12));
        position.Y = Math.Clamp(position.Y, bounds.Position.Y + 12,
            Math.Max(bounds.Position.Y + 12, bounds.End.Y - _collectionPicker.Size.Y - 12));
        _collectionPicker.Position = position;
        _collectionPickerIssue.CustomMinimumSize = new(width, 0);
        _collectionPickerIssue.Size = new(width, _collectionPickerIssue.GetMinimumSize().Y);
        AlignNavigation(bounds, attentionY);
    }

    private bool CollectionPickerBlocksMap(Vector2 global) => _collectionPicker != null &&
        (_collectionPicker.GetPopup().Visible || _collectionPicker.IsVisibleInTree() && _collectionPicker.GetGlobalRect().HasPoint(global));
}
