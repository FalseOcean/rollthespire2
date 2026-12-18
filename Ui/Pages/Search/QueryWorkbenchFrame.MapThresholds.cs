using RolltheSpire2.Presentation.Localization;
using Godot;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private sealed record MapThresholdState(string Fingerprint, bool Open, MapThresholdComparison? Comparison);

    private MapThresholdState? _mapThresholdState;

    private void AddMapThresholdDetails(VBoxContainer row, CompiledSearch compiled)
    {
        const string key = "workflow.map_thresholds.";
        var toggle = _p.CompactButton(_text.Get(key + "open"), 30, 14);
        toggle.Name = "MapThresholdDetailsToggle";
        toggle.Alignment = HorizontalAlignment.Left;
        toggle.ToggleMode = true;
        var details = new VBoxContainer
        {
            Name = "MapThresholdDetails",
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        details.AddThemeConstantOverride("separation", 4);
        row.AddChild(toggle);
        row.AddChild(details);
        toggle.Toggled += open =>
        {
            if (_mapThresholdState is { } state && state.Fingerprint == compiled.SemanticFingerprint)
                _mapThresholdState = state with { Open = open };
            else if (open)
                _mapThresholdState = new(compiled.SemanticFingerprint, true,
                    StandardMapProbabilityEstimator.CompareThresholds(compiled));
            ShowComparison(open, _mapThresholdState?.Comparison);
        };
        // Estimate refreshes recreate the row even when its captured query is unchanged.
        if (_mapThresholdState is { Open: true } saved && saved.Fingerprint == compiled.SemanticFingerprint)
        {
            toggle.SetPressedNoSignal(true);
            ShowComparison(true, saved.Comparison);
        }

        void ShowComparison(bool open, MapThresholdComparison? comparison)
        {
            details.Visible = open;
            toggle.Text = _text.Get(key + (open ? "close" : "open"));
            if (!open || details.GetChildCount() != 0) return;

            if (comparison is null)
            {
                AddLine(_text.Get(key + "unavailable"));
                return;
            }

            const string topic = "hint.search.threshold";
            var premise = _p.Label(_text.Get(topic), 14, true);
            premise.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            details.AddChild(new RolltheSpire2.Ui.Components.WorkbenchHint(_persistence, topic, premise, _text));
            if (compiled.NormalizedQuery.StandardMapRoutes.Count > 0) AddLine(_text.Get("hint.search.keep_drawing"));
            AddLine(_text.Format(key + "current", Number(comparison.Hits), Number(comparison.Seeds)));
            var improvements = comparison.Changes.Where(c => c.Hits > comparison.Hits)
                .OrderByDescending(c => c.Hits).ToArray();
            foreach (var change in improvements)
            {
                var condition = change.Condition;
                string scope = _text.Get(condition.Scope == 0 ? "query.map.scope.total" : $"query.map.scope.act{condition.Scope}");
                var kind = Enum.Parse<MapMetricKind>(condition.Metric.ToString());
                string metric = _text.Get(ActInformationSearchEditor.PropertyLabelKey(kind));
                string relation = _text.Get(condition.Comparison == StandardMapComparison.AtLeast
                    ? "query.map.route.at_least" : "query.map.route.at_most");
                AddLine(_text.Format(key + "change", scope, metric, relation, condition.Value, change.NewValue,
                    Number(change.Hits), Number(comparison.Seeds), Number(change.Hits - comparison.Hits)));
            }
            if (improvements.Length == 0)
                AddLine(_text.Get(key + "no_gain"));
            else if (improvements.Length < comparison.Changes.Count)
                AddLine(_text.Get(key + "other_bounds"));
        }

        void AddLine(string value)
        {
            var line = _p.Label(value, 14, true);
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            line.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.MouseFilter = MouseFilterEnum.Ignore;
            details.AddChild(line);
        }
        string Number(int value) => value.ToString("N0", UiLanguages.Culture(_language));
    }
}
