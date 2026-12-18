using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal readonly record struct CustomCombatInputs(string? CardIssue, bool HasPotionPool, bool HasBag, bool StandardPotionDraw = false);

// An interrupted reward has no usable continuation. Keep the facts observed
// before the gap available to both the search matcher and the analysis page.
internal readonly record struct CustomBattle(PredictorGeneratedRewards Generated, bool DropsPotion, string? Issue, bool UnknownPotion = false)
{
    internal CombatRewardOffer Offer()
    {
        var offer = CombatRewardOffer.From(Generated.Rewards);
        if (UnknownPotion) offer = offer with { Dropped = true, Potions = null };
        return Issue is null ? offer : offer with
        {
            CardsComplete = false, Relics = null, Dropped = DropsPotion,
            Potions = DropsPotion && offer.Dropped != true ? null : offer.Potions
        };
    }
}

internal static class CustomCombatSearch
{
    internal static int BattleCount(SearchQuery query) => new[] { query.CombatCardRewards?.Count ?? 0, query.CombatRelicRewards?.Count ?? 0,
            query.CombatPotionRewards?.Count ?? 0, query.CombatCardExclusion?.BattleCount ?? 0,
            query.LegacyCombatRewardConstraints.Select(c => c.BattleOrdinal == 0 ? 3 : c.BattleOrdinal).DefaultIfEmpty().Max() }.Max();

    internal static CustomBattle NextBattle(PredictorContext context, PredictorState state, int ordinal, CustomCombatInputs inputs,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var tutorial = PredictorRun.IsTutorialIronclad(context) ? PredictorRun.TutorialMonsterPlans(ordinal) : null;
        var plans = tutorial?.ToList();
        if (plans == null)
        {
            plans = [context.Ascension >= 3 ? new(PredictorRewardKind.Gold, 7, 15) : new(PredictorRewardKind.Gold, 10, 20)];
            PredictorRewardGeneration.AddEncounterDrops(ref state, plans, PredictorCombatKind.Monster);
        }
        // Standard custom modifiers and the admitted starters preserve the potion gate.
        // Tutorial offers have fixed identities. Vintage replaces a populated card
        // group later, so an unknown replacement cannot alter earlier gold/potions.
        bool drops = plans.Any(p => p.Kind == PredictorRewardKind.Potion);
        string? issue = null;
        bool unknownPotion = tutorial is null && drops && inputs.StandardPotionDraw;
        if (tutorial is null && drops && !inputs.HasPotionPool && !unknownPotion)
        {
            issue = "CustomRun.PotionPoolIncomplete";
            plans.RemoveAll(p => p.Kind == PredictorRewardKind.Potion);
        }
        if (tutorial is null) issue ??= inputs.CardIssue;
        if (!inputs.HasBag) issue ??= "CustomRun.PersonalRelicBagUnavailable";
        if (issue is not null) plans.RemoveAll(p => p.Kind == PredictorRewardKind.Card);
        return new(PredictorRewardGeneration.Generate(context, state, plans, PredictorCombatKind.Monster, token,
            unknownMonsterPotionOptions: unknownPotion), drops, issue, unknownPotion);
    }

    internal static SearchQueryEvaluation Evaluate(SearchQuery query, PredictorContext context,
        PredictorState afterOpening, CustomCombatInputs inputs, CancellationToken token, IReadOnlyList<ModelKey>? cardIdentities, int player)
    {
        int count = BattleCount(query);
        if (count == 0) return SearchQueryEvaluation.Match();
        var battles = new CombatRewardOffer[count];
        var state = afterOpening;
        string? issue = null;
        int complete = 0;
        for (int index = 0; index < count; index++)
        {
            var battle = NextBattle(context, state, index + 1, inputs, token);
            battles[index] = battle.Offer();
            if (battle.Issue is not null)
            {
                issue = battle.Issue;
                break;
            }
            state = battle.Generated.State;
            complete++;
        }
        var window = new CombatRewardWindow(battles);
        bool pending = false;
        bool Rejected(SearchDisposition status)
        {
            pending |= status == SearchDisposition.Unknown;
            return status == SearchDisposition.NoMatch;
        }
        var hits = new CombatRewardHitBuilder(player);
        CombatRewardAssignment cardAssignment = default, relicAssignment = default, potionAssignment = default;
        if (query.CombatCardRewards is { } cards && Rejected((cardAssignment = window.Cards(cards)).Disposition))
            return SearchQueryEvaluation.NoMatch("CombatCardRewardSequenceRejected");
        if (query.CombatRelicRewards is { } relics && Rejected((relicAssignment = window.Relics(relics)).Disposition))
            return SearchQueryEvaluation.NoMatch("CombatRelicRewardSequenceRejected");
        if (query.CombatPotionRewards is { } pots && Rejected((potionAssignment = window.Potions(pots)).Disposition))
            return SearchQueryEvaluation.NoMatch("CombatPotionRewardSequenceRejected");
        foreach (var row in query.LegacyCombatRewardConstraints)
        {
            var status = window.Legacy(row, out int battle);
            if (Rejected(status)) return SearchQueryEvaluation.NoMatch("CustomRun.CombatRewardRejected");
            if (status == SearchDisposition.Match) hits.Legacy(row, battle, window[battle]);
        }
        if (query.CombatCardExclusion is { } collection)
        {
            var result = CombatCardExclusionMatcher.EvaluateGenerated(collection, battles.Select(b => b.Cards ?? []),
                cardIdentities, context.Modifiers.Any(m => m.Key.Entry == "VINTAGE"));
            if (result.Disposition != SearchDisposition.Match)
                return result.Disposition == SearchDisposition.Unknown && issue is not null
                    ? SearchQueryEvaluation.Unknown(issue) : result;
            if (result.Evidence.FirstOrDefault() is { Code: "CombatCardCollection.AnyOffered", RelatedKey: { } member, Ordinal: { } at })
                hits.Card(at, member, window[at]);
        }
        if (pending) return SearchQueryEvaluation.Unknown(issue ?? "CustomRun.CombatRewardNotReliablyEvaluated");
        if (cardAssignment.Battles is { Length: > 0 }) hits.Cards(query.CombatCardRewards!, cardAssignment, window);
        if (relicAssignment.Battles is { Length: > 0 }) hits.Relics(query.CombatRelicRewards!, relicAssignment);
        if (potionAssignment.Battles is { Length: > 0 }) hits.Potions(query.CombatPotionRewards!, potionAssignment, window);
        var evidence = new List<SearchMatchEvidence>();
        for (int i = 0; i < complete; i++)
        {
            var b = battles[i];
            if (b.Potions is null) continue; // Record individual hits, never a truncated panel as complete.
            evidence.Add(new("CustomRun.CombatReward", OrderedOptionKeys: [.. b.Cards!, .. b.Potions, .. b.Relics!], Ordinal: i + 1));
        }
        if (hits.Finish() is { } assigned)
            evidence.Add(new("CustomRun.CombatRewardMatched") { RewardHits = assigned });
        return SearchQueryEvaluation.Match(evidence);
    }
}
