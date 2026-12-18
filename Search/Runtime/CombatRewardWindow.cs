using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

// One selected opening and one seat. Keep the drop gate, identity and complete
// absence separate. Missing fights occupy their original positions.
internal readonly record struct CombatRewardOffer(
    ModelKey[]? Cards, bool CardsComplete, bool? Dropped, ModelKey[]? Potions, ModelKey[]? Relics, int? Gold, bool Custom = false)
{
    // Generated cards are complete, but flattening multiple rewards loses
    // their visible group boundaries. Retain only the sizes in that case.
    internal int[]? CardGroupSizes { get; private init; }

    internal static CombatRewardOffer From(NormalCombatRewardBattleResult battle)
    {
        if (battle.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported) return default;
        var cards = battle.CardRewards.Count > 0 ? battle.CardRewards.SelectMany(r => r.Cards) : battle.Cards;
        bool complete = battle.CardRewardsComplete && !battle.CardRewards.Any(r => r.Cards.Count == 0);
        var known = new List<ModelKey>();
        foreach (var card in cards)
            if (card.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported || !card.CardKey.IsValid)
                complete = false;
            else known.Add(card.CardKey);

        var potion = battle.Potion;
        bool? dropped = potion.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported ? null : potion.Generated;
        int? gold = battle.GoldStatus == NormalCombatGoldProjectionStatus.ConditionalDefaultMonsterFullKill &&
            battle.Gold.HasValue ? battle.GoldRewards.Count > 0 ? battle.GoldRewards.Sum(r => r.Amount) : battle.Gold : null;
        return new(known.ToArray(), complete && known.Count > 0, dropped,
            dropped == false ? [] : dropped == true && potion.PotionKey is { IsValid: true } key ? [key] : null, null, gold);
    }

    internal static CombatRewardOffer From(IReadOnlyList<PredictorReward> generated)
    {
        ModelKey[] Keys(PredictorRewardKind kind) => generated.Where(r => r.Kind == kind).Select(r => r.Key).ToArray();
        var potions = Keys(PredictorRewardKind.Potion);
        int groups = 0;
        for (int i = 0; i < generated.Count; i++)
            if (generated[i].Kind == PredictorRewardKind.Card) groups++;
        var cards = generated.Where(r => r.Kind == PredictorRewardKind.Card);
        return new(cards.SelectMany(r =>
                r.SearchFixedCardKeys.IsDefault ? r.Cards.Select(c => c.Key) : r.SearchFixedCardKeys).ToArray(),
            true, potions.Length > 0, potions, Keys(PredictorRewardKind.Relic), generated.Sum(r => r.GoldAmount), Custom: true)
        {
            CardGroupSizes = groups <= 1 ? null : cards.Select(r =>
                r.SearchFixedCardKeys.IsDefault ? r.Cards.Length : r.SearchFixedCardKeys.Length).ToArray()
        };
    }

    internal SearchDisposition Card(ModelKey key) => Cards?.Contains(key) == true ? SearchDisposition.Match :
        CardsComplete ? SearchDisposition.NoMatch : SearchDisposition.Unknown;

    internal SearchDisposition Relic(ModelKey key) => Compare(Relics?.Contains(key));

    internal SearchDisposition Potion(CombatPotionRewardSlotSearchCondition slot) => slot.Requirement switch
    {
        CombatPotionSlotRequirement.NoDrop => Compare(!Dropped),
        CombatPotionSlotRequirement.DropAny => Compare(Dropped),
        CombatPotionSlotRequirement.DropSpecific when slot.PotionKey is { } key => Compare(Potions?.Contains(key)),
        CombatPotionSlotRequirement.Neutral => SearchDisposition.Match,
        _ => SearchDisposition.Unknown
    };

    private static SearchDisposition Compare(bool? value) => value switch
    {
        true => SearchDisposition.Match, false => SearchDisposition.NoMatch, null => SearchDisposition.Unknown
    };

    // An imported legacy row binds all its requirements to one fight.
    internal SearchDisposition Test(NormalCombatRewardSearchCondition row)
    {
        bool unknown = false;
        if (!row.Cards.IsEmpty)
        {
            var known = Cards ?? [];
            if (row.Cards.Ban.Any(known.Contains)) return SearchDisposition.NoMatch;
            bool present = row.Cards.All.All(known.Contains) &&
                (row.Cards.Any.Count == 0 || row.Cards.Any.Any(known.Contains));
            if (CardsComplete && !present) return SearchDisposition.NoMatch;
            if (!present || !CardsComplete && row.Cards.Ban.Count > 0) unknown = true;
        }
        if (row.PotionRequirement != NormalCombatPotionRequirement.Any)
        {
            if (Dropped is null) unknown = true;
            else if (Dropped != (row.PotionRequirement == NormalCombatPotionRequirement.MustDrop))
                return SearchDisposition.NoMatch;
        }
        if (!row.Potions.IsEmpty)
        {
            // Preserve the legacy distinction. Ordinary identity predicates
            // require a drop. Custom runs test the entire generated set.
            if (Potions is null) unknown = true;
            else if ((!Custom && Dropped == false) || !QueryKeySetPredicate.MatchesKeySet(Potions, row.Potions))
                return SearchDisposition.NoMatch;
        }
        if (row.MinimumGold.HasValue || row.MaximumGold.HasValue)
        {
            if (!Gold.HasValue) unknown = true;
            else if (Gold < row.MinimumGold || Gold > row.MaximumGold) return SearchDisposition.NoMatch;
        }
        return unknown ? SearchDisposition.Unknown : SearchDisposition.Match;
    }
}

// One-based witness for each non-empty authored slot. Ordered wildcards must
// never become evidence. Unordered slots each consume a distinct battle,
// independently for cards, potions and custom relics.
internal readonly record struct CombatRewardAssignment(SearchDisposition Disposition, int[] Battles);

internal sealed class CombatRewardWindow(CombatRewardOffer[] offers)
{
    internal static CombatRewardWindow From(NormalCombatRewardRoutePredictionResult route)
    {
        var offers = new CombatRewardOffer[6];
        int seen = 0;
        foreach (var battle in route.Battles)
        {
            if (battle.BattleOrdinal is < 1 or > 6) continue;
            int index = battle.BattleOrdinal - 1;
            offers[index] = (seen & (1 << index)) != 0 ? default : CombatRewardOffer.From(battle);
            seen |= 1 << index;
        }
        return new(offers);
    }

    internal CombatRewardOffer this[int ordinal] =>
        ordinal > 0 && ordinal <= offers.Length ? offers[ordinal - 1] : default;

    internal CombatRewardAssignment Cards(CombatCardRewardSequenceSearchCondition row) =>
        Assign(row.Count, row.OrderMode, row.Slots, static k => k.HasValue, static (k, b) => b.Card(k!.Value));

    internal CombatRewardAssignment Potions(CombatPotionRewardSequenceSearchCondition row) =>
        Assign(row.Count, row.OrderMode, row.Slots, static p => !p.IsNeutral, static (p, b) => b.Potion(p));

    internal CombatRewardAssignment Relics(CombatRelicRewardSequence row) =>
        Assign(row.Count, row.OrderMode, row.Slots, static k => k.HasValue, static (k, b) => b.Relic(k!.Value));

    internal SearchDisposition Legacy(NormalCombatRewardSearchCondition row, out int battle)
    {
        battle = row.BattleOrdinal;
        if (battle != 0) return this[battle].Test(row);
        var result = SearchDisposition.NoMatch;
        for (int i = 1; i <= 3; i++)
        {
            var status = this[i].Test(row);
            if (status == SearchDisposition.Match) { battle = i; return status; }
            if (status == SearchDisposition.Unknown) result = status;
        }
        return result;
    }

    private CombatRewardAssignment Assign<T>(int count, CombatRewardSequenceOrderMode mode, IReadOnlyList<T> slots,
        Func<T, bool> active, Func<T, CombatRewardOffer, SearchDisposition> test)
    {
        if (count < 1 || slots.Count < count) return new(SearchDisposition.Unknown, []);
        // Only unordered matching needs bounded subset search. An ordered
        // replay can span the seven fixed tutorial panels and the first
        // ordinary one. An absent earlier panel never hides a later mismatch.
        if (mode == CombatRewardSequenceOrderMode.Ordered)
        {
            int requested = 0;
            bool pending = false;
            for (int i = 0; i < count; i++)
            {
                if (!active(slots[i])) continue;
                requested++;
                var result = test(slots[i], this[i + 1]);
                if (result == SearchDisposition.NoMatch) return new(result, []);
                pending |= result != SearchDisposition.Match;
            }
            if (pending) return new(SearchDisposition.Unknown, []);
            var matched = new int[requested];
            for (int i = 0, at = 0; i < count; i++)
                if (active(slots[i])) matched[at++] = i + 1;
            return new(SearchDisposition.Match, matched);
        }
        if (count > 6 || mode != CombatRewardSequenceOrderMode.Unordered)
            return new(SearchDisposition.Unknown, []);
        Span<int> known = stackalloc int[count], possible = stackalloc int[count];
        int targets = 0;
        bool uncertain = false;
        for (int slot = 0; slot < count; slot++)
        {
            var value = slots[slot];
            if (!active(value)) continue;
            int yes = 0, maybe = 0;
            for (int i = 0; i < count; i++)
            {
                switch (test(value, this[i + 1]))
                {
                    case SearchDisposition.Match: yes |= 1 << i; break;
                    case SearchDisposition.NoMatch: break;
                    default: maybe |= 1 << i; break;
                }
            }
            if ((yes | maybe) == 0) return new(SearchDisposition.NoMatch, []);
            known[targets] = yes;
            possible[targets++] = yes | maybe;
            uncertain |= maybe != 0;
        }
        var chosen = new int[targets];
        if (Place(known[..targets], chosen, 0, 0)) return new(SearchDisposition.Match, chosen);
        return new(uncertain && Place(possible[..targets], chosen, 0, 0)
            ? SearchDisposition.Unknown : SearchDisposition.NoMatch, []);

        static bool Place(ReadOnlySpan<int> masks, int[] chosen, int goal, int used)
        {
            if (goal == masks.Length) return true;
            for (int options = masks[goal] & ~used; options != 0; options &= options - 1)
            {
                int index = System.Numerics.BitOperations.TrailingZeroCount((uint)options);
                chosen[goal] = index + 1;
                if (Place(masks, chosen, goal + 1, used | (1 << index))) return true;
            }
            return false;
        }
    }
}
