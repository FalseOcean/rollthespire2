using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

// The solver returns battles in active target order, including repeated
// targets. Never find a new battle by scanning for the first offer of a key.
internal struct CombatRewardHitBuilder(int player, NormalCombatRewardRoutePredictionResult? route = null)
{
    private CombatRewardHit _first;
    private List<CombatRewardHit>? _multiple;

    internal readonly CombatRewardHit[]? Finish() =>
        _first.Battle == 0 ? null : _multiple?.ToArray() ?? [_first];

    private void Add(CombatRewardHit hit)
    {
        // A collection, an imported row and a sequence can use the same offer.
        if (_first.Battle == 0) _first = hit;
        else if (_first != hit)
        {
            _multiple ??= [_first];
            if (!_multiple.Contains(hit)) _multiple.Add(hit);
        }
    }

    internal void Cards(CombatCardRewardSequenceSearchCondition row, CombatRewardAssignment assigned,
        CombatRewardWindow window)
    {
        int target = 0;
        for (int i = 0; i < row.Count; i++)
            if (row.Slots[i] is { } key)
            {
                int battle = assigned.Battles[target++];
                Card(battle, key, window[battle]);
            }
    }

    internal void Potions(CombatPotionRewardSequenceSearchCondition row, CombatRewardAssignment assigned,
        CombatRewardWindow window)
    {
        int target = 0;
        for (int i = 0; i < row.Count; i++)
        {
            var slot = row.Slots[i];
            if (slot.IsNeutral) continue;
            int battle = assigned.Battles[target++];
            Potion(battle, slot.PotionKey, window[battle]);
        }
    }

    internal void Relics(CombatRelicRewardSequence row, CombatRewardAssignment assigned)
    {
        int target = 0;
        for (int i = 0; i < row.Count; i++)
            if (row.Slots[i] is { } key)
                Add(new(assigned.Battles[target++], key.Entry, Player: player, Kind: CombatRewardHitKind.Relic));
    }

    internal void Legacy(NormalCombatRewardSearchCondition row, int battle, CombatRewardOffer offer)
    {
        foreach (var key in row.Cards.All) Card(battle, key, offer);
        foreach (var key in row.Cards.Any)
            if (offer.Cards?.Contains(key) == true) { Card(battle, key, offer); break; }
        foreach (var key in row.Potions.All) Potion(battle, key, offer);
        foreach (var key in row.Potions.Any)
            if (offer.Potions?.Contains(key) == true) { Potion(battle, key, offer); break; }
        if (row.PotionRequirement != NormalCombatPotionRequirement.Any &&
            row.Potions.All.Count == 0 && row.Potions.Any.Count == 0)
            Potion(battle, null, offer);
    }

    private void Potion(int battle, ModelKey? requested, CombatRewardOffer offer)
    {
        if (offer.Dropped is not { } drop) return;
        ModelKey? key = requested ?? (offer.Potions is [{ IsValid: true } only] ? only : null);
        if (drop && key is { IsValid: true } potion)
            Add(new(battle, potion.Entry, Player: player, Kind: CombatRewardHitKind.Potion));
        else
            Add(new(battle, null, Player: player, Kind: drop ? CombatRewardHitKind.Drop : CombatRewardHitKind.NoDrop));
    }

    internal void Card(int battle, ModelKey key, CombatRewardOffer offer)
    {
        if (route is null)
        {
            if (offer.Cards is not { } cards) return;
            int index = Array.IndexOf(cards, key);
            if (index < 0) return;
            if (offer.CardGroupSizes is not { } sizes)
                Add(new(battle, key.Entry, index + 1, Player: player));
            else
                for (int i = 0; i < sizes.Length; i++)
                {
                    if (index < sizes[i]) { Add(new(battle, key.Entry, index + 1, i + 1, player)); break; }
                    index -= sizes[i];
                }
            return;
        }

        // The ordinary offer filters unknown cards for matching. Count all
        // original slots (including unknown neighbours) for player positions.
        foreach (var original in route.Battles)
        {
            if (original.BattleOrdinal != battle) continue;
            int groups = original.CardRewards.Count;
            if (groups == 0 && !original.CardRewardsComplete) return;
            for (int i = 0; i < Math.Max(1, groups); i++)
            {
                var cards = groups == 0 ? original.Cards : original.CardRewards[i].Cards;
                for (int j = 0; j < cards.Count; j++)
                {
                    var card = cards[j];
                    if (card.CardKey != key || card.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
                        continue;
                    Add(new(battle, key.Entry, j + 1, groups > 1 ? i + 1 : 0, player));
                    return;
                }
            }
        }
    }
}
