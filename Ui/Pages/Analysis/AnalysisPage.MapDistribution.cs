using System.Globalization;
using Godot;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Ui.Components;
using BigInteger = System.Numerics.BigInteger;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    // Retired from all player pages. Isolated map fixtures can still exercise
    // the comparison and its interaction with saved drawings.
    internal bool EnableDistributionFixture { get; set; }

    // Preview belongs to this map view only. The existing editor owns every
    // committed route, notebook write, undo and ordinary-room refresh.
    private Action BindRouteCombinations(HBoxContainer modes, MapRouteSet allRoutes, VerticalMapView surface,
        IReadOnlyList<MapPosition> walked, Action<string> showPreview, Action restore, Action<MapPosition[]> adopt)
    {
        var toggle = WAction("predictor.map.pairs");
        toggle.Name = "MapRouteCombinations";
        modes.AddChild(toggle);
        var container = WColumn();
        container.Name = "MapCombinationPanel";
        container.Hide();
        _wbCenter.AddChild(container);
        _wbCenter.MoveChild(container, modes.GetIndex() + 1);

        void Dismiss()
        {
            if (!container.Visible) return;
            container.Hide();
            _palette.SetModeActive(toggle, false);
            WClear(container);
        }

        toggle.Pressed += () =>
        {
            if (container.Visible) { restore(); return; }
            BuildRouteCombinations(container, allRoutes, surface, walked, showPreview, restore, adopt);
            container.Show();
            _palette.SetModeActive(toggle, true);
        };
        surface.StrokeStarted += () => { if (container.Visible) restore(); };
        surface.VisibilityChanged += () =>
        {
            if (surface.IsInsideTree() && !surface.IsVisibleInTree() &&
                IsInstanceValid(container) && container.IsInsideTree() && container.Visible) restore();
        };
        return Dismiss;
    }

    private void BuildRouteCombinations(VBoxContainer parent, MapRouteSet allRoutes, VerticalMapView surface,
        IReadOnlyList<MapPosition> walked, Action<string> showPreview, Action restore, Action<MapPosition[]> adopt)
    {
        var distribution = new MapRouteSet.EliteRestRoutes(allRoutes);
        var body = WCard(parent, "");
        var heading = new HBoxContainer();
        body.AddChild(heading);
        heading.AddChild(WLabel(_uiText!.Format("predictor.map.pairs.total", allRoutes.Count), true));
        var compare = WAction("predictor.map.pairs.compare");
        compare.Name = "CompareMapChoices";
        heading.AddChild(compare);
        var close = WAction("predictor.map.pairs.back");
        close.Name = "CloseMapCombinations";
        close.Pressed += restore;
        heading.AddChild(close);

        var rests = distribution.Cells.Keys.Select(k => k.Rests).Distinct().Order().ToArray();
        var elites = distribution.Cells.Keys.Select(k => k.Elites).Distinct().OrderDescending().ToArray();
        var grid = new GridContainer { Columns = rests.Length + 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 4);
        body.AddChild(grid);

        var details = WLabel(Text("predictor.map.pairs.choose"));
        details.Name = "MapCombinationDetails";
        body.AddChild(details);
        var actions = new HBoxContainer { Visible = false };
        body.AddChild(actions);
        var previous = _palette.Button("‹");
        var next = _palette.Button("›");
        previous.Name = "PreviousMapCombination";
        next.Name = "NextMapCombination";
        previous.CustomMinimumSize = next.CustomMinimumSize = new(46, 34);
        var index = WLabel("");
        index.Name = "MapCombinationIndex";
        index.HorizontalAlignment = HorizontalAlignment.Center;
        index.VerticalAlignment = VerticalAlignment.Center;
        var use = WAction("predictor.map.pairs.use");
        use.Name = "UseMapCombination";
        actions.AddChild(previous);
        actions.AddChild(index);
        actions.AddChild(next);
        actions.AddChild(use);

        (int Elites, int Rests) selected = default;
        BigInteger rank = 0;
        MapPosition[] preview = [];
        Button? current = null;
        var comparison = WColumn();
        comparison.Name = "MapChoiceComparison";
        comparison.Hide();
        body.AddChild(comparison);
        Action<MapRouteSet.EliteRestRoutes.Totals>? updateOdds = null;
        compare.Pressed += () =>
        {
            comparison.Visible = !comparison.Visible;
            _palette.SetModeActive(compare, comparison.Visible);
            compare.Text = Text(comparison.Visible ? "predictor.map.pairs.collapse" : "predictor.map.pairs.compare");
            if (!comparison.Visible) return;
            updateOdds ??= BuildChoiceComparison(comparison, distribution);
            if (current is not null) updateOdds(distribution.Cells[selected]);
        };
        void Browse(int delta)
        {
            var cell = distribution.Cells[selected];
            rank = (rank + delta + cell.Count) % cell.Count;
            preview = distribution.At(selected, rank);
            string pair = _uiText.Format("predictor.map.pairs.preview", selected.Elites, selected.Rests);
            using var update = surface.BeginUpdate();
            surface.SetPointTypeHighlight(null);
            surface.SetUnknownRooms(null);
            surface.SetRoute(preview, committed: false, clearStroke: true);
            showPreview(pair);
            actions.Show();
            previous.Disabled = next.Disabled = cell.Count == 1;
            index.Text = _uiText.Format("predictor.design.map_route_count", rank + 1, cell.Count);
            string chance = FormatChoiceProbability(cell.ForkProbability);
            details.Text = pair + "   ·   " + _uiText.Format("predictor.map.pairs.chance", chance);
            if (MapRouteSet.WalkedPrefixLength(preview, walked) < 0)
                details.Text += "\n" + Text("predictor.map.pairs.walked");
        }
        previous.Pressed += () => Browse(-1);
        next.Pressed += () => Browse(1);
        use.Pressed += () => { if (preview.Length > 0) adopt(preview); };

        void Caption(string text)
        {
            var label = _palette.Label(text, 16);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            grid.AddChild(label);
        }
        Caption(Text("predictor.map.pairs.axes"));
        foreach (var rest in rests) Caption(rest.ToString());
        foreach (var elite in elites)
        {
            Caption(elite.ToString());
            foreach (var rest in rests)
            {
                if (!distribution.Cells.TryGetValue((elite, rest), out var cell))
                {
                    Caption("—");
                    continue;
                }
                var button = _palette.Button(cell.Count.ToString());
                button.Name = $"MapPair{elite}x{rest}";
                button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                button.CustomMinimumSize = new(0, 34);
                button.AddThemeFontSizeOverride("font_size", 16);
                _palette.SetModeActive(button, false);
                grid.AddChild(button);
                button.Pressed += () =>
                {
                    if (current is not null) _palette.SetModeActive(current, false);
                    current = button;
                    _palette.SetModeActive(button, true);
                    selected = (elite, rest);
                    rank = 0;
                    Browse(0);
                    updateOdds?.Invoke(cell);
                };
            }
        }
    }

    private static string FormatChoiceProbability(double value) => value switch
    {
        0 => "0%",
        < .0001 => "<0.01%",
        _ => (value * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%"
    };

    private Action<MapRouteSet.EliteRestRoutes.Totals> BuildChoiceComparison(VBoxContainer panel,
        MapRouteSet.EliteRestRoutes distribution)
    {
        panel.AddThemeConstantOverride("separation", 6);
        var table = new GridContainer { Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        table.AddThemeConstantOverride("h_separation", 10);
        panel.AddChild(table);
        Label Cell(string value, bool heading = false)
        {
            var label = _palette.Label(value, 16, secondary: heading);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            table.AddChild(label);
            return label;
        }
        Cell(Text("predictor.map.pairs.fork"), true);
        Cell(Text("predictor.map.pairs.meanElite"), true);
        Cell(Text("predictor.map.pairs.meanRest"), true);
        Cell(Text("predictor.map.pairs.odds"), true);
        Label Row(string key, string id, MapRouteSet.EliteRestRoutes.Means means)
        {
            Cell(Text(key));
            Cell(means.Elites.ToString("0.##", CultureInfo.InvariantCulture)).Name = id + "MeanElite";
            Cell(means.Rests.ToString("0.##", CultureInfo.InvariantCulture)).Name = id + "MeanRest";
            var odds = Cell("—");
            odds.Name = id + "Odds";
            return odds;
        }
        var means = distribution.Averages();
        var random = Row("predictor.map.pairs.random", "MapRandom", means.Random);
        var elites = Row("predictor.map.pairs.eliteFirst", "MapEliteFirst", means.EliteFirst);
        var rests = Row("predictor.map.pairs.restFirst", "MapRestFirst", means.RestFirst);
        panel.AddChild(WNote(Text("predictor.map.pairs.rule")));
        return cell =>
        {
            random.Text = FormatChoiceProbability(cell.ForkProbability);
            elites.Text = FormatChoiceProbability(cell.EliteFirst);
            rests.Text = FormatChoiceProbability(cell.RestFirst);
        };
    }
}
