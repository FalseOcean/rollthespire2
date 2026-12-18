using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Runtime;

/// <summary>Pure per-continuation predicate over all initial reward options, never chosen cards.</summary>
internal static class CombatCardExclusionMatcher
{
    internal static SearchQueryEvaluation Evaluate(CombatCardExclusionSearchCondition condition,
        NormalCombatRewardRoutePredictionResult route, IReadOnlyList<ModelKey>? availableCardIdentities,
        Action<ModelKey, int>? onDecisiveOffer = null)
    {
        var members = condition.CardKeys.ToHashSet(ModelKeyComparer.Instance);
        bool unknown = false;
        for (int ordinal = 1; ordinal <= condition.BattleCount; ordinal++)
        {
            var battles = route.Battles.Where(b => b.BattleOrdinal == ordinal).ToArray();
            if (battles.Length != 1) { unknown = true; continue; }
            var battle = battles[0];
            var cards = battle.CardRewards.Count > 0
                ? battle.CardRewards.SelectMany(reward => reward.Cards).ToArray() : battle.Cards;
            // This search model always produces a nonempty initial CardReward
            // (three standard options, plus modeled additions). No source contract
            // represents a proven zero-card reward. Empty DTOs are missing evidence.
            if (!battle.CardRewardsComplete || cards.Count == 0 || battle.CardRewards.Any(reward => reward.Cards.Count == 0)) unknown = true;
            // A single known offer can settle a condition even if other
            // members or battles are unavailable. Absence needs complete data.
            foreach (var card in cards)
            {
                if (card.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported || !card.CardKey.IsValid)
                    unknown = true;
                else if (Observe(condition.Mode, members.Contains(card.CardKey), card.CardKey, ordinal) is { } result)
                {
                    onDecisiveOffer?.Invoke(card.CardKey, ordinal);
                    return result;
                }
            }
            // Known potion/gold limitations stay in their own precision/status
            // fields; the current producer emits evaluated battles as Partial.
            // Unknown at battle level does not certify the initial reward topology
            // as complete, even when individual observed identities are known.
            if (battle.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported) unknown = true;
        }
        return Finish(condition, availableCardIdentities, unknown);
    }

    internal static SearchQueryEvaluation EvaluateGenerated(CombatCardExclusionSearchCondition condition,
        IEnumerable<ModelKey[]> battles, IReadOnlyList<ModelKey>? availableCardIdentities, bool vintage,
        Action<ModelKey, int>? onDecisiveOffer = null)
    {
        // Vintage replaces every visible card reward, including extra groups.
        if (vintage) return WithoutMember(condition.Mode);
        var members = condition.CardKeys.ToHashSet(ModelKeyComparer.Instance);
        bool unknown = false;
        int ordinal = 0;
        foreach (var cards in battles.Take(condition.BattleCount))
        {
            ordinal++;
            if (cards.Length == 0) unknown = true;
            foreach (var key in cards)
                if (!key.IsValid) unknown = true;
                else if (Observe(condition.Mode, members.Contains(key), key, ordinal) is { } result)
                {
                    onDecisiveOffer?.Invoke(key, ordinal);
                    return result;
                }
        }
        return Finish(condition, availableCardIdentities, unknown || ordinal < condition.BattleCount);
    }

    private static SearchQueryEvaluation? Observe(CombatCardCollectionMode mode, bool member, ModelKey key, int ordinal) =>
        mode switch
        {
            CombatCardCollectionMode.AnyOffered when member =>
                SearchQueryEvaluation.Match([new("CombatCardCollection.AnyOffered", key, Ordinal: ordinal)]),
            CombatCardCollectionMode.Blacklist when member =>
                SearchQueryEvaluation.NoMatch("CombatCardExclusion.Hit:Battle" + ordinal + ":" + key.Serialized),
            CombatCardCollectionMode.Whitelist when !member =>
                SearchQueryEvaluation.NoMatch("CombatCardCollection.OutsideWhitelist:Battle" + ordinal + ":" + key.Serialized),
            _ => null
        };

    private static SearchQueryEvaluation Finish(CombatCardExclusionSearchCondition condition,
        IReadOnlyList<ModelKey>? availableCardIdentities, bool unknown)
    {
        if (unknown) return SearchQueryEvaluation.Unknown("CombatCardExclusion.RewardsIncomplete");
        if (availableCardIdentities is null)
            return SearchQueryEvaluation.Unknown("CombatCardExclusion.IdentityAuthorityUnavailable");
        if (condition.HasUnresolvedMembers(availableCardIdentities))
            return SearchQueryEvaluation.Unknown("CombatCardExclusion.MemberUnavailable");
        return WithoutMember(condition.Mode);
    }

    private static SearchQueryEvaluation WithoutMember(CombatCardCollectionMode mode) =>
        mode == CombatCardCollectionMode.AnyOffered
            ? SearchQueryEvaluation.NoMatch("CombatCardCollection.NoMemberOffered") : SearchQueryEvaluation.Match();
}
