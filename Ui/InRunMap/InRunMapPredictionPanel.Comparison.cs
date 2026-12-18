using System.Collections.Immutable;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Presentation.ContentNames;
using static RolltheSpire2.Ui.InRunMap.InRunMapCardComparison;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private sealed record ComparisonOrigin(string Seed, ModelKey Character, int Act, string Fingerprint, MapPosition? Previous);
    private ComparisonOrigin? _comparisonOrigin;
    private Line? _pinnedCards, _previousPin, _currentCards;
    private HashSet<ModelKey>? _comparisonTargets;
    private long _comparisonRevision;
    private Button _pinCards = null!;
    private MenuButton _comparisonMenu = null!;
    private bool _showPin, _showComparison;
    private readonly Dictionary<int, Action> _comparisonActions = [];

    private void InitializeComparison()
    {
        _pinCards = new Button { Name = "PinRouteCards", Theme = _collectionPicker.Theme, Visible = false };
        _pinCards.Pressed += () => SetComparison(_currentCards);
        _comparisonMenu = new MenuButton { Name = "CompareRouteCards", Theme = _collectionPicker.Theme, Flat = false, Visible = false };
        var popup = _comparisonMenu.GetPopup();
        popup.Theme = _collectionPicker.Theme;
        popup.AddThemeFontSizeOverride("font_size", NavigationFontSize);
        popup.AddThemeColorOverride("font_disabled_color", new Color("b5c8d5"));
        popup.AddThemeConstantOverride("v_separation", 10);
        popup.AboutToPopup += () => PrepareBottomMenu(_comparisonMenu, popup);
        popup.IndexPressed += index =>
        {
            if (ComparisonIsCurrent() && _comparisonActions.TryGetValue((int)index, out var action)) action();
        };
    }

    private void ResetComparison()
    {
        _comparisonOrigin = null;
        _pinnedCards = _previousPin = null;
        if (_comparisonMenu != null) ClearComparisonControls();
    }

    // Clearing a drawing is a normal way to start the second line. Discard
    // transient menu targets, not the comparison or the drawing's own undo.
    private void ClearComparisonControls()
    {
        _currentCards = null;
        _comparisonTargets = null;
        _showPin = _showComparison = false;
        _pinCards.Hide(); _comparisonMenu.Hide();
        var popup = _comparisonMenu.GetPopup();
        popup.Hide(); popup.Clear();
        _comparisonActions.Clear();
        _pickerLayout = null;
    }

    private void RefreshComparison(HashSet<ModelKey>? tracked, List<Floor> floors)
    {
        if (_comparisonMenu == null) return;
        if (_prediction.Snapshot is not { } source || DisplayedDraft is not { } draft ||
            source.State.Position.Act != _actIndex + 1)
        {
            ResetComparison();
            return;
        }
        var origin = new ComparisonOrigin(source.Context.Seed, source.Context.Character,
            source.State.Position.Act, source.Fingerprint, draft.Previous);
        if (_comparisonOrigin != origin) ResetComparison();
        _comparisonOrigin = origin;
        if (tracked == null || tracked.Count == 0) return;
        var anchor = floors.FirstOrDefault() ?? _pinnedCards?.Floors.FirstOrDefault();
        if (anchor == null && _previousPin == null) return;
        // Include every missing row through the end of the stroke, even when
        // both forecasts stopped at the same event or illegal crossing.
        if (anchor != null && !draft.Selected.IsEmpty)
            for (int row = anchor.Row; row <= draft.Selected[^1].Row; row++)
                if (!floors.Any(f => f.Row == row)) floors.Add(new(anchor.Number + row - anchor.Row, row, false, []));
        _currentCards = new(floors.OrderBy(f => f.Number).ToImmutableArray());
        _comparisonTargets = tracked;
        _comparisonRevision = _prediction.Revision;
        PopulateComparison();
    }

    private bool ComparisonIsCurrent() => _featureEnabled && PredictionEnabled && _screen.IsOpen &&
        _actIndex == _run.CurrentActIndex && !_predictionQueued && _nativeDrawing == null &&
        _currentCards != null && _comparisonRevision == _prediction.Revision;

    private void SetComparison(Line? line, bool undo = false)
    {
        if (!ComparisonIsCurrent()) return;
        _previousPin = undo ? null : _pinnedCards;
        _pinnedCards = line;
        _details.CloseHover();
        PopulateComparison();
        UpdateCollectionPicker();
    }

    private string CompareText(string key, params object[] args) => _text.Format("predictor.map.compare." + key, args);

    private void PopulateComparison()
    {
        var popup = _comparisonMenu.GetPopup();
        popup.Hide(); popup.Clear();
        _comparisonActions.Clear();
        bool canPin = _currentCards!.Floors.Any(f => f.Complete);
        _showComparison = _pinnedCards != null || _previousPin != null;
        _showPin = !_showComparison && canPin;
        _pinCards.Text = CompareText("pin");
        if (!_showComparison) return;
        void Item(string text, Action? action = null)
        {
            int index = popup.ItemCount;
            popup.AddItem(text);
            if (action == null) popup.SetItemDisabled(index, true);
            else _comparisonActions.Add(index, action);
        }
        if (_pinnedCards != null)
        {
            var result = Compare(_pinnedCards, _currentCards, _comparisonTargets!);
            bool changedAtEqualCount = result.Before == result.After && result.Changed;
            string count = result.Pending.IsEmpty ? "count" : "partial";
            _comparisonMenu.Text = result.Compared.IsEmpty ? CompareText("waiting") :
                CompareText(changedAtEqualCount ? count + "_changed" : count, result.Before, result.After);
            if (!result.Compared.IsEmpty)
                Item(CompareText("floors", FloorRanges(result.Compared), result.Before, result.After));
            if (!result.Pending.IsEmpty) Item(CompareText("pending", FloorRanges(result.Pending)));
            if (!result.Changed && !result.Compared.IsEmpty) Item(CompareText("unchanged"));
            static bool Regrouped(ChoiceRow row) => row.Side is ChoiceSide.NowTogether or ChoiceSide.NowSeparate;
            void AddGroup(ChoiceRow choice)
            {
                foreach (var line in OfferLines(choice.Floor, choice.Group, choice.Numbered, choice.Side))
                    Item(line, () => ScrollToRow(choice.Row));
            }
            foreach (var choice in result.Choices.Where(Regrouped)) AddGroup(choice);
            foreach (var entry in result.Changes.GroupBy(change => change))
            {
                var change = entry.Key;
                string line = DescribeChange(change);
                if (entry.Count() > 1) line += " ×" + entry.Count();
                Item(line, () => ScrollToRow((change.After ?? change.Before!).Row));
            }
            if (result.Choices.Any(Regrouped)) Item(PickText("forecast"));
            var details = result.Choices.Where(row => !Regrouped(row)).ToArray();
            if (details.Length > 0 && !result.Changes.IsEmpty) popup.AddSeparator();
            foreach (var choice in details) AddGroup(choice);
            popup.AddSeparator();
        }
        else _comparisonMenu.Text = CompareText("options");
        if (canPin) Item(CompareText(_pinnedCards == null ? "pin" : "replace"), () => SetComparison(_currentCards));
        if (_previousPin != null) Item(CompareText(_pinnedCards == null ? "restore" : "undo"), () => SetComparison(_previousPin, undo: true));
        if (_pinnedCards != null) Item(CompareText("clear"), () => SetComparison(null));
    }

    private string DescribeChange(Change change)
    {
        string Name(Hit hit)
        {
            string name = OverviewName(new(hit.Card.Key, GameContentKind.Card, hit.Card.Level));
            return hit.Card.InShop ? CompareText("stock", name) : name;
        }
        if (change.Before is not { } before) return CompareText("added", change.After!.Floor, Name(change.After));
        if (change.After is not { } after) return CompareText("lost", before.Floor, Name(before));
        if (before.Floor == after.Floor)
            return CompareText(before.Card.InShop == after.Card.InShop ? "level" : "source", after.Floor, Name(before), Name(after));
        string card = before.Card == after.Card ? Name(after) : Name(before) + " → " + Name(after);
        return CompareText(before.Floor > after.Floor ? "earlier" : "later", before.Floor, after.Floor, card);
    }

    private static string FloorRanges(ImmutableArray<int> floors)
    {
        List<string> ranges = [];
        for (int i = 0; i < floors.Length; i++)
        {
            int start = floors[i];
            while (i + 1 < floors.Length && floors[i + 1] == floors[i] + 1) i++;
            ranges.Add(start == floors[i] ? start.ToString() : $"{start}–{floors[i]}");
        }
        return string.Join(", ", ranges);
    }
}
