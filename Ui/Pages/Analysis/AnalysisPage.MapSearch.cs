using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed record MapSearchGoals(StandardMapSearchCondition[] Properties, StandardMapRouteCondition[] Routes,
    ElitePrefixResearchCondition[] Prefixes)
{
    internal static MapSearchGoals? From(SearchQuery source)
    {
        static bool HasMaps(SearchQuery q) => q.StandardMaps.Count > 0 || q.StandardMapRoutes.Count > 0 ||
            q.ElitePrefixResearch is not null;
        if (!HasMaps(source) && !source.Players.Any(p => HasMaps(p.Conditions))) return null;
        var queries = source.Players.Select(p => p.Conditions).Prepend(source).Where(HasMaps).ToArray();
        var properties = queries.SelectMany(q => q.StandardMaps).Where(c => c.IsValid).Distinct().ToArray();
        var routes = queries.SelectMany(q => q.StandardMapRoutes).Where(c => c.IsValid && !c.IsEmpty)
            .DistinctBy(c => c.Fingerprint).OrderBy(c => c.Act).ToArray();
        var prefixes = queries.Select(q => q.ElitePrefixResearch).OfType<ElitePrefixResearchCondition>()
            .Where(c => c.IsValid).Distinct().ToArray();
        return properties.Length + routes.Length + prefixes.Length == 0 ? null : new(properties, routes, prefixes);
    }

    internal int FocusAct => Routes.FirstOrDefault()?.Act ?? (Prefixes.Length > 0 ? 1 :
        Properties.Where(p => p.Scope > 0).Select(p => p.Scope).DefaultIfEmpty(1).Min());

    internal bool Includes(int act) => Properties.Any(c => c.Scope == 0 || c.Scope == act) ||
        Routes.Any(r => r.Act == act) || act == 1 && Prefixes.Length > 0;

    internal sealed record Comparison(
        (StandardMapSearchCondition Condition, int Value, int[] Split)[] Properties,
        (StandardMapRouteCondition Route, MapRouteSequenceResult Match)[] Routes,
        (ElitePrefixResearchCondition Prefix, bool Met)[] Prefixes);

    internal Comparison Compare(StandardMapObservation maps)
    {
        return new(Properties.Select(c => (c, StandardMapFamily.Measure(c, maps.Scalars),
                c.Scope == 0 ? Enumerable.Range(1, 3).Select(a => StandardMapFamily.Value(maps.Scalars(a), c.Metric)).ToArray() : [])).ToArray(),
            Routes.Select(c => (c, maps.Route(c))).ToArray(), Prefixes.Select(c => (c, maps.Prefix(c).Matches)).ToArray());
    }
}

internal sealed partial class AnalysisPage
{
    private Task<MapSearchGoals.Comparison>? _mapComparison;

    private async void ShowMapGoals(int act)
    {
        if (_liveRunPremises is not null || _searchGoals.Map is not { } goals || !goals.Includes(act) ||
            LastRequest is not { } request || LastFacts is not { } facts) return;
        // Keep details on the scrollable report. The map and its controls keep
        // their existing height even for a long ordered list of rooms.
        var label = WNote(Text("ui1.map.loading"));
        label.Name = "MapSearchScope";
        _wbCenter.AddChild(label);
        var token = (_overviewLifetime ??= new CancellationTokenSource()).Token;
        bool CanPublish() => !token.IsCancellationRequested && ReferenceEquals(_searchGoals.Map, goals) &&
            IsInstanceValid(label) && label.IsInsideTree() && _wbPage == act - 1;
        try
        {
            if (request.Authority.ProfileId != RuntimeProfileId.Beta111)
            {
                label.Text = Text("ui1.map.unavailable");
                return;
            }
            bool hunter = UsesHunterMap, flight = AppliesMapModifier("FLIGHT");
            // No Godot objects cross into the worker. The saved witness keeps
            // its separate context checks and its own route preview.
            if (_mapComparison is null or { IsFaulted: true } or { IsCanceled: true })
            {
                var maps = new StandardMapObservation(facts.CanonicalSeed, request.Ascension, request.PlayersCount,
                    request.Authority.VersionResolution.SemanticProfileId, hunter, flight, token);
                _mapComparison = Task.Run(() => goals.Compare(maps), token);
            }
            var result = await _mapComparison;
            if (!CanPublish()) return;
            var names = new SearchConditionSummary.ConditionText(_uiText!, _uiText!, _contentNames!);
            string heading = Text(_searchGoals.Verdict switch
            {
                SearchDisposition.Match => "predictor.map.search.request",
                SearchDisposition.NoMatch => "predictor.map.search.rejected",
                _ => "predictor.map.search.unverified"
            });
            if (hunter) heading += " · " + Text("predictor.map.search.hunter");
            if (flight) heading += " · " + Text("predictor.map.search.flight");
            string Verdict(bool met) => Text(met ? "predictor.reward_search.met" : "predictor.reward_search.miss");
            var lines = new List<string> { heading };
            foreach (var (condition, value, split) in result.Properties)
            {
                if (condition.Scope != 0 && condition.Scope != act) continue;
                string count = split.Length == 0 ? value.ToString() : string.Join(" + ", split) + " = " + value;
                lines.Add(names.FormatMapCondition(condition) + " → " + count + " · " +
                    Verdict(StandardMapFamily.Accepts(condition, value)));
            }
            foreach (var (query, match) in result.Routes)
            {
                if (query.Act != act) continue;
                string line = names.FormatMapRoute(query) + " · " + Verdict(match.Matches);
                if (match.Matches)
                {
                    // The starting Ancient is floor 1. A group can be met in any
                    // order, so keep its floor numbers together.
                    string groups = string.Join(" → ", match.MatchedGroups.Where(group => group.Count > 0)
                        .Select(group => string.Join(" / ", group.Select(p => p.Row + 1))));
                    line += " · " + _uiText!.Format("predictor.map.search.floors", groups);
                }
                lines.Add(line);
            }
            if (act == 1)
                foreach (var (prefix, met) in result.Prefixes)
                    lines.Add(names.FormatMapPrefix(prefix) + " · " + Verdict(met));
            label.Text = string.Join("\n", lines);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            RuntimeIssueLedger.Current.Record(ex, "MapSearchComparisonFailed", nameof(AnalysisPage), "MapSearch",
                "issues.capture_failed", correlationId: $"seed={facts.CanonicalSeed};act={act}");
            if (CanPublish()) label.Text = Text("predictor.reward_search.pending");
        }
    }
}
