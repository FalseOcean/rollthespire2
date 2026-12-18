using System.Runtime.CompilerServices;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.Transformation;

// Seed searches assume the authored pickup has its transformation opportunities.
// Source card types identify output pools independently of material availability.
internal static class SearchOpeningTransformations
{
    // A direct opening or two distinct Bones pickups can include New Leaf
    // and Leafy Poultice at most once each.
    internal const int MaximumOpeningDraws = 3;

    private sealed class Pools(NeowEffectAuthoritySnapshot effects)
    {
        internal readonly Lazy<NeowEffectCardSnapshot[][]?> Leafy = new(() => Build(effects, 2));
        internal readonly Lazy<NeowEffectCardSnapshot[][]?> NewLeaf = new(() => Build(effects, 1));
    }
    private static readonly ConditionalWeakTable<NeowEffectAuthoritySnapshot, Pools> Captures = new();

    internal static int DrawCount(ModelKey relic) => relic == BaseGameModelKeys.Relics.LeafyPoultice ? 2 :
        relic == BaseGameModelKeys.Relics.NewLeaf ? 1 : 0;

    // The seed-search premise spends a Strike or Defend for each declared
    // transform. Large Capsule adds one of each without advancing this stream.
    internal static int RemainingStrikeDefendCount(int baseline, int consumed, bool largeCapsule) =>
        (int)Math.Clamp((long)baseline - consumed + (largeCapsule ? 2 : 0), 0, int.MaxValue);

    internal static NeowEffectCardSnapshot[][]? CapturePools(NeowEffectAuthoritySnapshot? effects, ModelKey relic)
    {
        int count = DrawCount(relic);
        if (count == 0) return [];
        if (effects?.HasExactTransformPool != true) return null;
        var capture = Captures.GetValue(effects, static value => new(value));
        return count == 1 ? capture.NewLeaf.Value : capture.Leafy.Value;
    }

    private static NeowEffectCardSnapshot[][]? Build(NeowEffectAuthoritySnapshot effects, int count)
    {
        var pool = effects.TransformPool!;
        var result = new NeowEffectCardSnapshot[count][];
        for (int i = 0; i < count; i++)
        {
            bool strike = i == 0;
            var key = strike ? effects.CharacterStrikeKey : effects.CharacterDefendKey;
            var deck = effects.OrderedDeck ?? [];
            var source = count == 1 ? NewLeafNormalizedSourcePolicy.Select(deck, key) :
                deck.FirstOrDefault(card => card.IsBasic && (strike ? card.IsStrike : card.IsDefend));
            // A captured Basic describes its source type even if another pickup
            // consumed its last instance. An empty deck can still name the type.
            if (source is null && key is { } k)
                source = pool.FirstOrDefault(card => card.CardKey == k)
                    ?? effects.CharacterRewardPool?.FirstOrDefault(card => card.CardKey == k);
            string? poolId = source?.PoolId;
            if (poolId is null)
            {
                var unique = pool.Where(card => card.Rarity is not (EffectCardRarity.Basic or EffectCardRarity.Ancient))
                    .Select(card => card.PoolId).Distinct().Take(2).ToArray();
                if (unique.Length != 1) return null;
                poolId = unique[0];
            }
            var candidates = pool.Where(card => card.PoolId == poolId && card.CardKey != (source?.CardKey ?? key) &&
                card.Rarity is not (EffectCardRarity.Basic or EffectCardRarity.Ancient)).OrderBy(card => card.PoolOrder);
            result[i] = (count == 1 ? candidates.ThenBy(card => card.CardKey.Serialized, StringComparer.Ordinal) : candidates).ToArray();
            if (result[i].Length == 0) return null;
        }
        return result;
    }
}
