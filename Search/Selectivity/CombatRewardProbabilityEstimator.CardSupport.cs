using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Search.Selectivity;

internal static partial class CombatRewardProbabilityEstimator
{
    // The picker asks whether a sequence is possible. No mass from this
    // calculation enters the probability, price, search plan or Exact result.
    internal static bool CanAuthorCards(int ascension,
        IReadOnlyList<(ModelKey Key, EffectCardRarity Rarity, EffectCardType Type)> candidates,
        IReadOnlyList<ModelKey?> slots, bool unordered, bool wheel, bool candy)
    {
        if (slots.Count is < 1 or > BattleCount) throw new ArgumentOutOfRangeException(nameof(slots));
        if (slots.All(k => !k.HasValue)) return true;
        int common = 0, uncommon = 0;
        foreach (var card in candidates)
        {
            if (card.Rarity == EffectCardRarity.Common) common++;
            if (card.Rarity == EffectCardRarity.Uncommon) uncommon++;
        }
        if (common < CardsPerReward || uncommon < CardsPerReward)
            return CanAuthorCardsByEnumeration(ascension, candidates, slots, unordered, wheel, candy);

        // One target per battle. With both non-rare pools large enough to
        // fill a fresh group, any non-rare target can be chosen without a
        // pity reset. A Rare Power can also come from Candy at base odds.
        int rare = 0, powers = 0, required = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { } key) continue;
            var card = candidates.FirstOrDefault(c => c.Key == key);
            if (card.Key != key || RarityIndex(card.Rarity) < 0) return false;
            required |= 1 << i;
            if (card.Rarity != EffectCardRarity.Rare) continue;
            rare |= 1 << i;
            if (card.Type == EffectCardType.Power) powers |= 1 << i;
        }
        if (rare == 0) return true;

        var profile = new RewardInfluenceProfile(wheel, false, candy, false);
        int draws = (1 + profile.AdditionalCardRewardCount) * CardsPerReward;
        int firstRare = 0;
        while (firstRare < draws * slots.Count &&
            !RarityBranches(ascension, firstRare).Any(b => b.Rarity == EffectCardRarity.Rare)) firstRare++;

        // For each assignment keep only the largest reachable pity streak.
        // Throughout this window both non-rare rolls stay possible, and a
        // higher streak can only add Rare. Take a required Rare as early as
        // possible; all later draws can then advance pity for the next target.
        Span<int> best = stackalloc int[1 << BattleCount];
        best.Fill(-1);
        best[0] = 0;
        for (int battle = 0; battle < slots.Count; battle++)
        {
            bool extraPower = candy && CardRewardRelicRules.CandyExtraCardCount(
                LastingCandyCounterPolicy.RewardOfferingOdd, battle, true, true, true) > 0;
            // Descending masks prevent a second assignment to the same battle.
            for (int assigned = required; assigned >= 0; assigned--)
            {
                int pity = best[assigned];
                if (pity < 0) continue;
                int free = pity + draws;
                int afterRare = Math.Min(draws - 1, free - firstRare - 1);
                int available = (required & ~assigned) & (unordered ? required : 1 << battle);
                best[assigned] = unordered || available == 0 ? free : -1;
                for (int remaining = available; remaining != 0; remaining &= remaining - 1)
                {
                    int bit = remaining & -remaining;
                    bool reset = (rare & bit) != 0 && !(extraPower && (powers & bit) != 0);
                    best[assigned | bit] = Math.Max(best[assigned | bit], reset ? afterRare : free);
                }
            }
        }
        return best[required] >= 0;
    }
}
