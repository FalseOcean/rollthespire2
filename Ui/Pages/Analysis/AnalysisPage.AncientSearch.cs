using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

// The number of draws used to check the request is independent of how many
// future draws the player wants to preview. No card pool is saved here.
internal sealed record AncientTransformGoal(int Act, ModelKey Relic, int? Count, int? PriorDraws,
    TransformationAggregateCondition Condition, SearchDisposition Verdict)
{
    internal static AncientTransformGoal? From(SearchQuery query, SearchDisposition verdict, RecordedRewardOpening? witness)
    {
        if (query.TransformationAggregate is not { UsesAncient: true, AncientAct: 2 or 3 } condition) return null;
        int? count = condition.AncientOpportunityCount;
        int? offset;
        if (!condition.UsesNeow && query.OpeningRoute is null && query.HasCombatRewardConstraints)
        {
            // Only an unpinned battle has a baseline still awaiting the actual
            // opening. A known opening has already affected the stored count.
            var picks = witness?.Pickups;
            offset = picks?.Sum(SearchOpeningTransformations.DrawCount);
            if (condition.IsAutomaticPandora)
                count = picks is not null && offset.HasValue ? PandoraRewardOpening.DrawCount(condition, offset.Value,
                    picks.Contains(BaseGameModelKeys.Relics.LargeCapsule)) : null;
        }
        else
        {
            var bound = condition.WithOpeningPremise(query);
            var opening = bound.OpeningRoute?.RouteRelicKey;
            if (opening == BaseGameModelKeys.Relics.NeowsBones)
            {
                // An unspecified companion might itself transform a card. A
                // lone named pickup is not a complete order for that case.
                var picks = bound.OpeningRouteRelicRequirement?.RequiredRelicKeys;
                if (condition.AnyBonesCompanion)
                {
                    var pair = witness?.Pickups;
                    offset = pair is { Length: 2 } && pair.Contains(BaseGameModelKeys.Relics.LeafyPoultice)
                        ? pair.Sum(SearchOpeningTransformations.DrawCount) : null;
                }
                else offset = picks?.Sum(SearchOpeningTransformations.DrawCount) ?? 0;
            }
            else offset = opening is { } key ? SearchOpeningTransformations.DrawCount(key) : 0;
        }
        if (offset is < 0 or > SearchOpeningTransformations.MaximumOpeningDraws) offset = null;
        return new(condition.AncientAct, condition.RequiredAncientKey, count, offset, condition, verdict);
    }
}

internal sealed partial class AnalysisPage
{
    private void ShowAncientGoal(Node section, AncientPredictionViewModel ancient)
    {
        if (_searchGoals.Transform is not { } goal || goal.Act != ancient.Act || _liveRunPremises is not null) return;
        var condition = goal.Condition;
        var parts = new List<string> { Text(goal.Verdict switch
        {
            SearchDisposition.Match => "predictor.ancient.search.goal",
            SearchDisposition.NoMatch => "predictor.ancient.search.miss",
            _ => "predictor.ancient.search.unverified"
        }), _contentNames!.Resolve(goal.Relic, GameContentKind.Relic) };
        parts.Add(goal.Count is { } draws ? _uiText!.Format("predictor.ancient.search.draws", draws) :
            Text("predictor.ancient.search.depends"));
        if (goal.Verdict == SearchDisposition.Match && goal.PriorDraws is null)
            parts.Add(Text("predictor.ancient.search.missing_opening"));
        string source = "A." + goal.Relic.Entry;
        if (condition.ResultRequirements.Count == 0)
            Describe(condition.Predicate, condition.MinimumRareCount, condition.TargetMultiset, !condition.IsAncientOnly);
        else foreach (var row in condition.ResultRequirements.Where(r => r.Sources.Contains(source)))
            Describe(row.Predicate, row.MinimumRareCount, row.TargetMultiset, row.Sources.Count > 1);
        if (goal.Verdict == SearchDisposition.Match && ancient.Options.All(o => o.OptionDisplay.ModelKey != goal.Relic))
            parts.Add(Text("predictor.ancient.search.different"));
        var note = WNote(string.Join(" · ", parts));
        note.Name = "AncientTransformSearchScope";
        section.AddChild(note);

        void Describe(TransformationAggregatePredicate predicate, int rare, IReadOnlyList<ModelKey> cards, bool grouped)
        {
            if (grouped) parts.Add(Text("predictor.ancient.search.combined"));
            foreach (var group in cards.GroupBy(k => k))
            {
                string name = _contentNames!.Resolve(group.Key, GameContentKind.Card);
                parts.Add(group.Count() > 1 ? $"{name} ×{group.Count()}" : name);
            }
            if (predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare)
                parts.Add(Text("query.transform.remaining_rare_by_opening"));
            if (predicate is TransformationAggregatePredicate.RareCountAtLeast or TransformationAggregatePredicate.ContainsMultisetAndRareCount)
                parts.Add(_uiText!.Format("query.transform.summary.rare_count", rare));
        }
    }
}
