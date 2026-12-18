using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Search.FamilyExecution;

// Neow offers and a later combat reward replay must consume the same opening
// draws. Their callers determine the pool, effect, and required observation.
internal static class OpeningRewardDraws
{
    internal static bool GenerateForcedRareOffer(
        Beta110FastCardPool pool,
        ref Beta110FastRng rewards,
        Span<ushort> output)
    {
        if (pool.Rare.Length < output.Length) return false;
        Span<ushort> used = stackalloc ushort[output.Length];
        int usedCount = 0;
        for (int index = 0; index < output.Length; index++)
        {
            ushort selected = SelectUnused(pool.Rare, used[..usedCount], ref rewards);
            if (selected == Beta110FastDenseId.Invalid) return false;
            output[index] = selected;
            used[usedCount++] = selected;
        }
        return true;
    }

    internal static bool GenerateNormalCardOffer(
        Beta110FastCardPool pool,
        int ascension,
        ref Beta110FastRng rewards,
        Span<ushort> output)
    {
        Span<ushort> used = stackalloc ushort[output.Length];
        int usedCount = 0;
        for (int index = 0; index < output.Length; index++)
        {
            ushort selected = RollCard(pool, ascension, used[..usedCount], ref rewards);
            if (selected == Beta110FastDenseId.Invalid) return false;
            output[index] = selected;
            used[usedCount++] = selected;
        }
        return true;
    }

    internal static ushort RollPotion(
        Beta110FastPotionPool pool,
        ReadOnlySpan<ushort> used,
        ref Beta110FastRng rng)
    {
        ReadOnlySpan<ushort> requested = PotionRarityRules.Evaluate(rng.NextFloat()) switch
        {
            EffectPotionRarity.Rare => pool.Rare,
            EffectPotionRarity.Uncommon => pool.Uncommon,
            _ => pool.Common
        };
        return SelectUnused(requested, used, ref rng);
    }

    internal static ushort RollCard(
        Beta110FastCardPool pool,
        int ascension,
        ref Beta110FastRng rewards) =>
        RollCard(pool, ascension, ReadOnlySpan<ushort>.Empty, ref rewards);

    internal static ushort RollCard(
        Beta110FastCardPool pool,
        int ascension,
        ReadOnlySpan<ushort> used,
        ref Beta110FastRng rewards)
    {
        float rare = ascension >= 7 ? 0.0149f : 0.03f;
        float roll = rewards.NextFloat();
        byte requested = roll < rare ? (byte)3 : roll < rare + 0.37f ? (byte)2 : (byte)1;
        for (int fallbackIndex = 0; fallbackIndex < 3; fallbackIndex++)
        {
            ReadOnlySpan<ushort> candidates = SelectCardRarityPool(pool, requested, fallbackIndex);
            ushort selected = SelectUnused(candidates, used, ref rewards);
            if (selected == Beta110FastDenseId.Invalid) continue;
            _ = rewards.NextFloat(); // Game source consumes Rewards.NextFloat for the Neow upgrade roll.
            return selected;
        }
        return Beta110FastDenseId.Invalid;
    }

    private static ushort[] SelectCardRarityPool(Beta110FastCardPool pool, byte requested, int fallbackIndex)
    {
        byte rarity = requested switch
        {
            1 => fallbackIndex switch { 0 => (byte)1, 1 => (byte)2, _ => (byte)3 },
            2 => fallbackIndex switch { 0 => (byte)2, 1 => (byte)3, _ => (byte)1 },
            _ => fallbackIndex switch { 0 => (byte)3, 1 => (byte)1, _ => (byte)2 }
        };
        return rarity switch { 1 => pool.Common, 2 => pool.Uncommon, _ => pool.Rare };
    }

    internal static bool GenerateKaleidoscopeOffers(
        int ascension,
        Beta110FastEffectCatalog catalog,
        ref Beta110FastRng rewards,
        ref Beta110FastRng niche,
        Span<ushort> offers,
        int groups = 2,
        RngSemanticProfileId semanticProfile = RngSemanticProfileId.Modern110, bool requireAuthority = true)
    {
        int poolCount = catalog.OtherCharacterPools.Length;
        if ((requireAuthority && !catalog.OtherCharacterCardAuthorityExact) || poolCount < 3 || groups is < 1 or > 2 || offers.Length < 3 * groups) return false;
        Span<ushort> poolOrder = stackalloc ushort[poolCount];

        for (int group = 0; group < groups; group++)
        {
            for (ushort index = 0; index < poolOrder.Length; index++) poolOrder[index] = index;
            niche.UnstableShuffle(poolOrder, semanticProfile);
            for (int item = 0; item < 3; item++)
            {
                ushort poolIndex = poolOrder[item];
                if (poolIndex >= catalog.OtherCharacterPools.Length) return false;
                ushort card = RollCard(catalog.OtherCharacterPools[poolIndex], ascension, ref rewards);
                if (card == Beta110FastDenseId.Invalid) return false;
                offers[group * 3 + item] = card;
            }
        }
        return true;
    }

    internal static bool GenerateScrollBoxes(
        Beta110FastEffectCatalog catalog,
        bool usesDefectRule,
        ref Beta110FastRng rewards,
        Span<ushort> cards,
        Span<byte> bundleSizes,
        Span<byte> clawBundles, bool requireAuthority = true)
    {
        if (requireAuthority && !catalog.CharacterCardAuthorityExact) return false;
        Span<ushort> used = stackalloc ushort[6];
        used.Fill(Beta110FastDenseId.Invalid);
        int usedCount = 0;
        for (int bundle = 0; bundle < 2; bundle++)
        {
            if (!GenerateScrollBoxesBundle(catalog, usesDefectRule, ref rewards,
                    cards.Slice(bundle * 3, 3), used, ref usedCount, out bool claw)) return false;
            bundleSizes[bundle] = claw ? (byte)1 : (byte)3;
            if (claw) clawBundles[bundle] = 1;
        }
        return true;
    }

    internal static bool GenerateScrollBoxesBundle(Beta110FastEffectCatalog catalog, bool usesDefectRule,
        ref Beta110FastRng rewards, Span<ushort> cards, Span<ushort> used, ref int usedCount, out bool claw)
    {
        claw = usesDefectRule && rewards.NextInt(100) < 1;
        if (claw)
        {
            cards[0] = catalog.ClawId;
            return true;
        }
        for (int index = 0; index < 3; index++)
        {
            ushort[] pool = index == 2 ? catalog.CharacterRewardPool.Uncommon : catalog.CharacterRewardPool.Common;
            ushort selected = SelectUnused(pool, used[..usedCount], ref rewards);
            if (selected == Beta110FastDenseId.Invalid) return false;
            cards[index] = selected;
            used[usedCount++] = selected;
        }
        return true;
    }

    internal static ushort SelectUnused(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> used,
        ref Beta110FastRng rewards)
    {
        if (used.IsEmpty)
            return source.IsEmpty ? Beta110FastDenseId.Invalid : source[rewards.NextInt(source.Length)];

        int available = 0;
        foreach (ushort candidate in source)
        {
            if (!used.Contains(candidate)) available++;
        }
        if (available == 0) return Beta110FastDenseId.Invalid;
        int selectedIndex = rewards.NextInt(available);
        foreach (ushort candidate in source)
        {
            if (used.Contains(candidate)) continue;
            if (selectedIndex-- == 0) return candidate;
        }
        return Beta110FastDenseId.Invalid;
    }
}
