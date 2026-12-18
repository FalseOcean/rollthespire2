using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

// The queue is shared. The player who enters an event owns its result.
// A result without a position condition does not imply an encounter.
internal sealed record EventSearchGoals(EventSequenceSearchCondition[] Queue,
    EventResultSearchCondition[] Outcomes, SearchDisposition Verdict)
{
    internal static EventSearchGoals?[] From(SearchQuery query, int seats, SearchDisposition verdict)
    {
        var goals = new EventSearchGoals?[seats];
        var shared = query.EventSequenceConstraints.Concat(query.Players.SelectMany(p =>
            p.Conditions.EventSequenceConstraints)).Where(c => !c.IsEmpty).ToArray();
        for (int slot = 0; slot < seats; slot++)
        {
            var local = seats == 1 ? query : query.Players.FirstOrDefault(p => p.Slot == slot)?.Conditions;
            var outcomes = local?.EventResultConditions.Where(c => Enum.IsDefined(c.Kind)).ToArray() ?? [];
            if (shared.Length > 0 || outcomes.Length > 0) goals[slot] = new(shared, outcomes, verdict);
        }
        return goals;
    }

    private static bool Requests(EventSequenceSearchCondition row, ModelKey key) =>
        row.Keys.Any.Contains(key) || row.Keys.All.Contains(key);

    internal int FocusAct => Queue.FirstOrDefault(row => Outcomes.Any(outcome =>
        Requests(row, EventOpportunityPresentation.ResultKey(outcome))))?.Act ?? Queue.FirstOrDefault()?.Act ?? 1;

    internal bool ShowOnAct(EventResultSearchCondition outcome, int act)
    {
        var key = EventOpportunityPresentation.ResultKey(outcome);
        if (Queue.Any(row => Requests(row, key))) return Queue.Any(row => row.Act == act && Requests(row, key));
        return act == FocusAct;
    }
}

internal sealed partial class AnalysisPage
{
    private void ShowEventGoals(Node section, int act, EventPoolActSequenceViewModel? info,
        Action<EventPoolSequenceEntryViewModel>? inspect)
    {
        if (_searchGoals.Events is not { } goals || _liveRunPremises is not null) return;
        var conditions = goals.Queue.Where(c => c.Act == act).ToArray();
        var outcomes = goals.Outcomes.Where(c => goals.ShowOnAct(c, act)).ToArray();
        if (conditions.Length == 0 && outcomes.Length == 0) return;

        var area = WColumn();
        area.Name = "EventSearchScope";
        section.AddChild(area);
        area.AddChild(WNote(Text(goals.Verdict switch
        {
            SearchDisposition.Match => "predictor.events.search.goal",
            SearchDisposition.NoMatch => "predictor.events.search.miss",
            _ => "predictor.events.search.unverified"
        })));
        var labels = new SearchConditionSummary.ConditionText(_uiText!, _uiText!, _contentNames!);
        var targets = new HashSet<ModelKey>();
        int index = 0;
        foreach (var condition in conditions)
        {
            var keys = condition.Keys;
            var line = labels.FormatEventCondition(condition);
            var range = info?.Entries.Where(e => condition.Covers(e.Ordinal, e.Source)).ToArray() ?? [];
            bool exact = info?.Precision == PredictionPrecision.Exact && range.All(e => e.Precision == PredictionPrecision.Exact);
            var found = range.Where(e => keys.Any.Contains(e.EventDisplay.ModelKey) || keys.All.Contains(e.EventDisplay.ModelKey)
                || keys.Ban.Contains(e.EventDisplay.ModelKey)).ToArray();
            if (!exact) line += " · " + Text("predictor.events.search.unconfirmed");
            else if (condition.RangeMode == SearchSequenceRangeMode.ExactSlot && range.Length == 0)
                line += " · " + Text("predictor.events.search.missing");
            else if (found.Length == 0) line += " · " + Text("predictor.events.search.outside");
            else if (!QueryKeySetPredicate.MatchesKeySet(found.Select(e => e.EventDisplay.ModelKey), keys))
                line += " · " + Text("predictor.events.search.missing");
            var label = WNote(line);
            label.Name = "EventSearchCondition" + index++;
            area.AddChild(label);
            foreach (var entry in found) targets.Add(entry.EventDisplay.ModelKey);
        }
        int branchIndex = 0;
        foreach (var group in outcomes.GroupBy(Branch))
        {
            foreach (var outcome in group)
            {
                var label = WNote(Text("predictor.events.search.entry") + " · " +
                    EventOpportunityPresentation.DescribeResult(_uiText!, _contentNames!, outcome));
                label.Name = "EventSearchOutcome" + index++;
                area.AddChild(label);
                targets.Add(EventOpportunityPresentation.ResultKey(outcome));
            }
            if (group.Key.HasValue) OfferCrystalPreview(area, group.ToArray(), ++branchIndex);
        }
        static (int, CrystalSphereSearchRelics)? Branch(EventResultSearchCondition c) =>
            c.Kind == EventResultConditionKind.CrystalSphereRewards && c.CrystalDivinations.HasValue
                ? CrystalSphereSearchSemantics.BranchKey(c) : null;
        if (inspect is null || info is null) return;
        HFlowContainer? links = null;
        foreach (var entry in info.Entries.Where(e => targets.Contains(e.EventDisplay.ModelKey)))
        {
            if (links is null) area.AddChild(links = new HFlowContainer());
            var jump = WAction("predictor.events.search.inspect");
            jump.Name = "EventSearchPosition" + entry.Ordinal;
            jump.Text = _uiText!.Format("predictor.events.search.inspect", entry.Ordinal, entry.EventDisplay.DisplayName);
            jump.Pressed += () => inspect(entry);
            links.AddChild(jump);
        }
    }
}
