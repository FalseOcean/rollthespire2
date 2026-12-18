using Godot;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed record WorldSearchGoals(WorldSearchGoals.ActGoals[] Acts, SearchDisposition Verdict)
{
    internal sealed record ActGoals(int Act, EncounterQueueSearchCondition[] Queues, VariantScopedBossBranch[][] Variants,
        ActModelKeySetFilter[] Bosses, ActOrdinalModelKeySetFilter[] Ordinals);

    internal int FocusAct => Acts[0].Act;

    internal static WorldSearchGoals? From(SearchQuery query, SearchDisposition verdict)
    {
        // Encounters and bosses describe one world. Preserve each independent
        // set of alternatives when an older record names the world per seat.
        static bool HasGoals(SearchQuery q) => q.EncounterQueues.Count > 0 || q.VariantBossBranches.Count > 0 ||
            q.LegacyWorld.BossFilters.Count > 0 || q.LegacyWorld.BossOrdinalFilters.Count > 0;
        if (!HasGoals(query) && !query.Players.Any(p => HasGoals(p.Conditions))) return null;
        var requests = query.Players.Select(p => p.Conditions).Prepend(query).Where(HasGoals).ToArray();
        var acts = new List<ActGoals>();
        for (int act = 1; act <= 3; act++)
        {
            var queues = requests.SelectMany(r => r.EncounterQueues).Where(c => c.Act == act && c.IsValid).ToArray();
            var variants = requests.Select(r => r.VariantBossBranches.Where(b => b.Act == act && b.IsValid).ToArray())
                .Where(group => group.Length > 0).ToArray();
            var bosses = requests.SelectMany(r => r.LegacyWorld.BossFilters).Where(b => b.Act == act && !b.IsEmpty).ToArray();
            var ordinals = requests.SelectMany(r => r.LegacyWorld.BossOrdinalFilters).Where(b => b.Act == act && !b.IsEmpty).ToArray();
            if (queues.Length + variants.Length + bosses.Length + ordinals.Length > 0)
                acts.Add(new(act, queues, variants, bosses, ordinals));
        }
        return acts.Count == 0 ? null : new(acts.ToArray(), verdict);
    }
}

internal sealed partial class AnalysisPage
{
    private bool _revealWorldGoal;

    private void ShowWorldGoals(Node parent, int act)
    {
        if (_liveRunPremises is not null || _searchGoals.World is not { } source ||
            source.Acts.FirstOrDefault(a => a.Act == act) is not { } goals || LastRequest is not { } request) return;
        var text = ObservePreview("CompareWorld", CompareWorld);
        var label = WNote(text ?? Text("predictor.reward_search.pending"));
        label.Name = "WorldSearchScope";
        parent.AddChild(label);
        if (_revealWorldGoal && source.FocusAct == act)
        {
            _revealWorldGoal = false;
            RevealReportRow(label);
        }

        string CompareWorld()
        {
            var world = LastFacts?.World;
            var labels = new SearchConditionSummary.ConditionText(_uiText!, _uiText!, _contentNames!);
            var selectedAct = world?.SelectedActs.ElementAtOrDefault(act - 1);
            var lines = new List<string> { Text(source.Verdict switch
            {
                SearchDisposition.Match => "predictor.world.search.request",
                SearchDisposition.NoMatch => "predictor.world.search.rejected",
                _ => "predictor.world.search.unverified"
            }) + (selectedAct is { IsValid: true } current
                ? " · " + _contentNames!.Resolve(current, GameContentKind.Act) : "") };
            string Status(SearchDisposition status) => Text(status switch
            {
                SearchDisposition.Match => "predictor.reward_search.met",
                SearchDisposition.NoMatch => "predictor.reward_search.miss",
                _ => "predictor.reward_search.pending"
            });
            foreach (var c in goals.Queues)
            {
                var window = EncounterQueueMatcher.Compare(c, world, request.Authority.WorldAuthority);
                string sequence = c.IsTrain ? Text("query.encounter.kind." + c.Kind) : Text(c.Kind == EncounterQueueKind.Elite ? "predictor.elite_sequence" : "predictor.combat_sequence");
                string shown = window.Entries.Count == 0 ? "" : sequence + " " + string.Join(" / ", window.Entries.Select(e =>
                    $"#{e.Ordinal} {_contentNames!.Resolve(e.EncounterKey, c.Kind == EncounterQueueKind.TrainEvent ? GameContentKind.Event : GameContentKind.Encounter)}")) + " · ";
                lines.Add(labels.FormatEncounterCondition(c) + " → " + shown + Status(window.Disposition));
            }
            foreach (var alternatives in goals.Variants)
            {
                // A raw analysis request may precede act selection. The
                // projected world publishes the exact selected acts, if known.
                var status = selectedAct is { IsValid: true } selected
                    ? ProductionQueryValidator.CompareBossBranches(alternatives, act, selected, world).Disposition
                    : SearchDisposition.Unknown;
                lines.Add(string.Join(" / ", alternatives.Select(labels.FormatBossBranch)) + " → " + Status(status));
            }
            foreach (var b in goals.Bosses)
            {
                var result = world?.BossStatus == SeedDomainEvaluationStatus.Evaluated
                    ? QueryKeySetPredicate.MatchActBosses(world.Bosses, act, request.Ascension, b.Keys) : SearchDisposition.Unknown;
                lines.Add(Text("predictor.boss") + " · " + labels.FormatKeyFilter(b.Keys, GameContentKind.Encounter) + " → " + Status(result));
            }
            foreach (var b in goals.Ordinals)
            {
                var boss = world?.Bosses.FirstOrDefault(e => e.Act == act && e.Ordinal == b.Ordinal);
                var result = world?.BossStatus != SeedDomainEvaluationStatus.Evaluated ||
                    boss is null || !ProductionQueryValidator.IsBossIdentityUsableForSearch(boss)
                    ? SearchDisposition.Unknown : QueryKeySetPredicate.MatchesKeySet([boss.BossKey], b.Keys)
                        ? SearchDisposition.Match : SearchDisposition.NoMatch;
                lines.Add(Text("predictor.boss") + $" #{b.Ordinal} · " +
                    labels.FormatKeyFilter(b.Keys, GameContentKind.Encounter) + " → " + Status(result));
            }
            return string.Join("\n", lines);
        }
    }
}
