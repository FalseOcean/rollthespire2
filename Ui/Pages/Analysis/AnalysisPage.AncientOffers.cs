using Godot;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

// The Ancient is shared. Showing a different seat must never transplant the
// requested player's menu, eligibility or Sea Glass target to their teammate.
internal sealed record AncientOfferGoals(AncientOfferGoals.Menu[] Menus)
{
    internal sealed record Menu(int Act, AncientSearchBranchCondition[] Alternatives, ActModelKeySetFilter[] Identities,
        ActModelKeySetFilter[] Options, ActModelKeySetFilter[] Targets, ModelKeySetFilter[] NeowOffers,
        NeowOfferWhitelistSearchCondition? Only)
    {
        internal bool Personal => Options.Length + Targets.Length + NeowOffers.Length > 0 || Only is not null ||
            Alternatives.Any(a => a.OptionAny.Count > 0 || a.SeaGlassTargetAny.Count > 0);

        internal SearchDisposition Compare(SeedPredictionFacts facts)
        {
            if (Act == 1 && (NeowOffers.Length > 0 || Only is not null))
            {
                var failure = ProductionQueryValidator.NeowOfferFailure(facts.Neow, NeowOffers.FirstOrDefault() ??
                    ModelKeySetFilter.Empty, Only, out var choices);
                if (failure is not null) return failure.Disposition;
                if (NeowOffers.Skip(1).Any(filter => !PartyInitialQuery.Matches(filter, choices.Select(c => c.RelicKey))))
                    return SearchDisposition.NoMatch;
            }
            return ProductionQueryValidator.EvaluateAncientOffers(facts, Alternatives, Identities, Options, Targets).Disposition;
        }

        internal IEnumerable<string> Describe(SearchConditionSummary.ConditionText names)
        {
            if (Alternatives.Length > 0) yield return string.Join(" / ", Alternatives.Select(names.FormatAncientBranch));
            foreach (var row in Identities) yield return names.FormatKeyFilter(row.Keys, GameContentKind.Ancient);
            foreach (var row in Options) yield return names.FormatKeyFilter(row.Keys, GameContentKind.Relic);
            foreach (var row in Targets) yield return names.FormatSeaGlassRefinement(row);
            foreach (var row in NeowOffers) yield return names.FormatKeyFilter(row, GameContentKind.Relic);
            if (Only is not null) yield return names.FormatNeowWhitelist(Only);
        }
    }

    internal Menu Focus => Menus.FirstOrDefault(m => m.Personal) ?? Menus[0];

    internal static AncientOfferGoals?[] From(SearchQuery source, int playerCount)
    {
        var goals = new AncientOfferGoals?[playerCount];
        var shared = source.Players.Count > 0 ? PartyInitialQuery.SharedAncientIdentities(source) :
            source.LegacyWorld.AncientIdentityFilters;
        for (int slot = 0; slot < playerCount; slot++)
        {
            var seat = source.Players.FirstOrDefault(p => p.Slot == slot);
            var query = seat?.Conditions ?? (source.Players.Count == 0 ? source : SearchQuery.Empty);
            var neow = new[] { query.LegacyNeow.NeowRelics, seat?.Offers ?? ModelKeySetFilter.Empty }
                .Where(f => !f.IsEmpty).ToArray();
            var menus = new List<Menu>();
            for (int act = 1; act <= 3; act++)
            {
                var branches = query.AncientBranches.Where(b => b.Act == act && b.IsValid).ToArray();
                var options = query.LegacyWorld.AncientOptionFilters.Where(f => f.Act == act && !f.IsEmpty).ToArray();
                var targets = query.LegacyWorld.AncientSeaGlassTargetFilters.Where(f => act > 1 && f.Act == act && !f.IsEmpty).ToArray();
                // A branch already states the identity disjunction it contributed
                // to the table. Other seats' narrower restrictions still apply.
                var identities = shared.Where(f => f.Act == act && !f.IsEmpty &&
                    !(branches.Length > 0 && f.Keys.All.Count == 0 && f.Keys.Ban.Count == 0 &&
                      f.Keys.Any.ToHashSet().SetEquals(branches.Select(b => b.AncientKey)))).ToArray();
                if (branches.Length + options.Length + identities.Length + targets.Length == 0 &&
                    (act != 1 || neow.Length == 0 && query.NeowOfferWhitelist is null)) continue;
                menus.Add(new(act, branches, identities, options, targets, act == 1 ? neow : [],
                    act == 1 ? query.NeowOfferWhitelist : null));
            }
            if (menus.Count > 0) goals[slot] = new(menus.ToArray());
        }
        return goals;
    }
}

internal sealed partial class AnalysisPage
{
    private void ShowAncientOffers(Node parent, int act)
    {
        if (_liveRunPremises is not null || LastFacts is not { } facts ||
            _searchGoals.Offers?.Menus.FirstOrDefault(m => m.Act == act) is not { } menu) return;
        var comparison = ObservePreview("AncientOfferComparison", () =>
        {
            var labels = new SearchConditionSummary.ConditionText(_uiText!, _uiText!, _contentNames!);
            string result = Text(menu.Compare(facts) switch
            {
                SearchDisposition.Match => "predictor.reward_search.met",
                SearchDisposition.NoMatch => "predictor.reward_search.miss",
                _ => "predictor.reward_search.pending"
            });
            string source = Text(_searchGoals.Verdict switch
            {
                SearchDisposition.Match => "predictor.ancient.offers.request",
                SearchDisposition.NoMatch => "predictor.ancient.offers.rejected",
                _ => "predictor.ancient.offers.unverified"
            });
            return source + " · " + string.Join(" · ", menu.Describe(labels)) + " → " + result;
        });
        var label = WNote(comparison ?? Text("predictor.reward_search.pending"));
        label.Name = "AncientOfferSearchScope";
        parent.AddChild(label);
    }
}
