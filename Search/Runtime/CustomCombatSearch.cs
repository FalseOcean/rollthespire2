using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal static class CustomCombatSearch
{
    private sealed record Battle(ModelKey[] Cards, ModelKey[] Potions, ModelKey[] Relics, int Gold);

    internal static int BattleCount(SearchQuery query) => new[] { query.CombatCardRewards?.Count ?? 0, query.CombatRelicRewards?.Count ?? 0,
            query.CombatPotionRewards?.Count ?? 0, query.CombatCardExclusion?.BattleCount ?? 0,
            query.LegacyCombatRewardConstraints.Select(c => c.BattleOrdinal == 0 ? 3 : c.BattleOrdinal).DefaultIfEmpty().Max() }.Max();

    internal static SearchQueryEvaluation Evaluate(SearchQuery query, PredictorContext context,
        PredictorState afterOpening, CancellationToken token, IReadOnlyList<ModelKey>? cardIdentities = null)
    {
        int count = BattleCount(query);
        if (count == 0) return SearchQueryEvaluation.Match();
        var battles = new Battle[count];
        var state = afterOpening;
        for (int index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            var tutorial = PredictorRun.IsTutorialIronclad(context) ? PredictorRun.TutorialMonsterPlans(index + 1) : null;
            var plans = tutorial?.ToList();
            if (plans == null)
            {
                plans = [context.Ascension >= 3 ? new(PredictorRewardKind.Gold, 7, 15) : new(PredictorRewardKind.Gold, 10, 20)];
                PredictorRewardGeneration.AddEncounterDrops(ref state, plans, PredictorCombatKind.Monster);
            }
            var generated = PredictorRewardGeneration.Generate(context, state, plans, PredictorCombatKind.Monster, token);
            state = generated.State;
            ModelKey[] Keys(PredictorRewardKind kind) => generated.Rewards.Where(r => r.Kind == kind).Select(r => r.Key).ToArray();
            battles[index] = new(generated.Rewards.Where(r => r.Kind == PredictorRewardKind.Card).SelectMany(r =>
                r.SearchFixedCardKeys.IsDefault ? r.Cards.Select(c => c.Key) : r.SearchFixedCardKeys).ToArray(), Keys(PredictorRewardKind.Potion), Keys(PredictorRewardKind.Relic),
                generated.Rewards.Sum(r => r.GoldAmount));
        }
        if (query.CombatCardRewards is { } cards && !MatchSlots(battles, cards.Count, cards.OrderMode,
            cards.Slots, key => key.HasValue, (key, b) => b.Cards.Contains(key!.Value)))
            return SearchQueryEvaluation.NoMatch("CombatCardRewardSequenceRejected");
        if (query.CombatRelicRewards is { } relics && !MatchSlots(battles, relics.Count, relics.OrderMode,
            relics.Slots, key => key.HasValue, (key, b) => b.Relics.Contains(key!.Value)))
            return SearchQueryEvaluation.NoMatch("CombatRelicRewardSequenceRejected");
        if (query.CombatPotionRewards is { } pots && !MatchSlots(battles, pots.Count, pots.OrderMode,
            pots.Slots, p => !p.IsNeutral, (p, b) => p.Requirement switch {
                CombatPotionSlotRequirement.NoDrop => b.Potions.Length == 0,
                CombatPotionSlotRequirement.DropAny => b.Potions.Length > 0,
                CombatPotionSlotRequirement.DropSpecific => p.PotionKey is { } k && b.Potions.Contains(k),
                _ => true }))
            return SearchQueryEvaluation.NoMatch("CombatPotionRewardSequenceRejected");
        if (query.CombatCardExclusion is { } excluded && battles.Take(excluded.BattleCount).SelectMany(b => b.Cards)
            .Any(key => excluded.CardKeys.Contains(key) == (excluded.Mode == CombatCardCollectionMode.Blacklist)))
            return SearchQueryEvaluation.NoMatch("CombatCardCollection.Rejected");
        foreach (var condition in query.LegacyCombatRewardConstraints)
        {
            var window = condition.BattleOrdinal == 0 ? battles.Take(3) : battles.Skip(condition.BattleOrdinal - 1).Take(1);
            if (!window.Any(b => Fits(condition.Cards, b.Cards) && Fits(condition.Potions, b.Potions) &&
                (condition.MinimumGold == null || b.Gold >= condition.MinimumGold) &&
                (condition.MaximumGold == null || b.Gold <= condition.MaximumGold) &&
                (condition.PotionRequirement != NormalCombatPotionRequirement.MustDrop || b.Potions.Length > 0) &&
                (condition.PotionRequirement != NormalCombatPotionRequirement.MustNotDrop || b.Potions.Length == 0)))
                return SearchQueryEvaluation.NoMatch("CustomRun.CombatRewardRejected");
        }
        if (query.CombatCardExclusion is { } collection && !context.Modifiers.Any(m => m.Key.Entry == "VINTAGE"))
        {
            if (cardIdentities == null) return SearchQueryEvaluation.Unknown("CombatCardExclusion.IdentityAuthorityUnavailable");
            if (collection.Mode == CombatCardCollectionMode.Blacklist && collection.CardKeys.Any(k => !cardIdentities.Contains(k)))
                return SearchQueryEvaluation.Unknown("CombatCardExclusion.MemberUnavailable");
        }
        return SearchQueryEvaluation.Match(battles.Select((b, i) => new SearchMatchEvidence("CustomRun.CombatReward",
            OrderedOptionKeys: [.. b.Cards, .. b.Potions, .. b.Relics], Ordinal: i + 1)).ToArray());
    }

    private static bool Fits(ModelKeySetFilter set, ModelKey[] keys) =>
        (set.Any.Count == 0 || set.Any.Any(keys.Contains)) && set.All.All(keys.Contains) && !set.Ban.Any(keys.Contains);

    private static bool MatchSlots<T>(Battle[] battles, int count, CombatRewardSequenceOrderMode mode,
        IReadOnlyList<T> slots, Func<T, bool> active, Func<T, Battle, bool> matches)
    {
        bool Assign(int slot, int used)
        {
            if (slot == count) return true;
            if (!active(slots[slot])) return Assign(slot + 1, used);
            if (mode == CombatRewardSequenceOrderMode.Ordered)
                return matches(slots[slot], battles[slot]) && Assign(slot + 1, used);
            for (int i = 0; i < count; i++)
                if ((used & (1 << i)) == 0 && matches(slots[slot], battles[i]) && Assign(slot + 1, used | (1 << i)))
                    return true;
            return false;
        }
        return Assign(0, 0);
    }
}
