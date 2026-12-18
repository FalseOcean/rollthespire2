using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Core.Effects;

internal sealed record GeneratedCard(NeowEffectCardSnapshot Card, bool Upgraded);

internal static class NeowRewardGenerator
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        Core.Authority.RuntimeContextAuthoritySnapshot, NeowRelicBagSource> SearchBagSources = new();

    // This key is the complete copied authority, including the actual party
    // seat, source order and rules. Every root still gets its own permutation.
    internal static IReadOnlyList<NeowEffectRelicSnapshot> BuildSearchRelicBag(
        IRuntimeProfile profile, ulong rootHash, Core.Authority.RuntimeContextAuthoritySnapshot owner) =>
        SearchBagSources.GetValue(owner, NeowRelicBagSource.Capture).Shuffle(profile, rootHash);

    internal static IReadOnlyList<NeowEffectRelicSnapshot> BuildOrderedRelicBag(
        IRuntimeProfile profile, ulong rootHash, Core.Authority.RuntimeContextAuthoritySnapshot owner) =>
        NeowRelicBagSource.Capture(owner).Shuffle(profile, rootHash);

    internal static IReadOnlyList<NeowEffectRelicSnapshot> BuildOrderedRelicBag(
        IRuntimeProfile profile, ulong rootHash, IReadOnlyList<NeowEffectRelicSnapshot> shared,
        IReadOnlyList<NeowEffectRelicSnapshot> character, RngSemanticProfileId semanticProfile = RngSemanticProfileId.Modern110) =>
        NeowRelicBagSource.CaptureSolo(shared, character, semanticProfile).Shuffle(profile, rootHash);

    public static GeneratedCard? CreateCard(
        Xoshiro256StarStar rng,
        IReadOnlyList<NeowEffectCardSnapshot> source,
        int ascension,
        HashSet<string> excludedInstanceIds,
        EffectCardRarity? forcedRarity,
        bool consumeUpgradeRoll,
        CardBaseOddsPolicy baseOddsPolicy,
        string? poolId = null)
    {
        List<NeowEffectCardSnapshot> pool = source
            .Where(card => card.Rarity is not EffectCardRarity.Basic and not EffectCardRarity.Ancient)
            .Where(card => poolId is null || string.Equals(card.PoolId, poolId, StringComparison.Ordinal))
            .Where(card => !excludedInstanceIds.Contains(card.InstanceId))
            .OrderBy(card => card.PoolOrder)
            .ToList();
        if (pool.Count == 0)
        {
            return null;
        }

        EffectCardRarity rarity = forcedRarity ?? CardBaseOddsPolicyEvaluator.Roll(
            rng,
            CardBaseOddsType.Regular,
            ascension,
            baseOddsPolicy);
        IReadOnlyList<EffectCardRarity> fallback = CardRarityFallback(rarity);
        List<NeowEffectCardSnapshot>? candidates = null;
        foreach (EffectCardRarity candidateRarity in fallback)
        {
            candidates = pool.Where(card => card.Rarity == candidateRarity).ToList();
            if (candidates.Count > 0)
            {
                break;
            }
        }

        if (candidates is null || candidates.Count == 0)
        {
            return null;
        }

        NeowEffectCardSnapshot selected = candidates[rng.NextInt(candidates.Count)];
        excludedInstanceIds.Add(selected.InstanceId);
        bool upgraded = false;
        if (consumeUpgradeRoll)
        {
            // Neow starts at zero upgrade odds, but CardFactory uses an inclusive
            // comparison. Preserve its zero-roll boundary and consume the draw
            // even for a card that cannot upgrade; ordinary combat odds do not apply.
            float upgradeRoll = rng.NextFloat();
            upgraded = selected.CanUpgrade && upgradeRoll <= 0f;
        }

        return new GeneratedCard(selected, upgraded);
    }

    public static NeowEffectPotionSnapshot? CreatePotion(
        Xoshiro256StarStar rng,
        IReadOnlyList<NeowEffectPotionSnapshot> source,
        HashSet<int> removedPositions)
    {
        EffectPotionRarity rarity = PotionRarityRules.Evaluate(rng.NextFloat());
        List<NeowEffectPotionSnapshot> candidates = source
            .Where(potion => potion.Rarity == rarity && !removedPositions.Contains(potion.PoolOrder))
            .OrderBy(potion => potion.PoolOrder)
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        NeowEffectPotionSnapshot selected = candidates[rng.NextInt(candidates.Count)];
        // PotionFactory calls List.Remove on the canonical model, which
        // removes its first remaining occurrence even if drawn from the last.
        removedPositions.Add(candidates.First(p => p.PotionKey == selected.PotionKey).PoolOrder);
        return selected;
    }

    public static EffectRelicRarity RollRelicRarity(Xoshiro256StarStar rng)
    {
        float roll = rng.NextFloat();
        return roll < 0.5f
            ? EffectRelicRarity.Common
            : roll < 0.83f
                ? EffectRelicRarity.Uncommon
                : EffectRelicRarity.Rare;
    }

    public static NeowEffectRelicSnapshot? PullRelicWithFallback(
        List<NeowEffectRelicSnapshot> bag,
        EffectRelicRarity rarity,
        Func<NeowEffectRelicSnapshot, bool?>? isEligible = null)
    {
        EffectRelicRarity[] order = rarity switch
        {
            EffectRelicRarity.Common => new[] { EffectRelicRarity.Common, EffectRelicRarity.Uncommon, EffectRelicRarity.Rare },
            EffectRelicRarity.Uncommon => new[] { EffectRelicRarity.Uncommon, EffectRelicRarity.Rare },
            _ => new[] { EffectRelicRarity.Rare }
        };

        foreach (EffectRelicRarity candidate in order)
        {
            int index = bag.FindIndex(item => item.Rarity == candidate);
            while (index >= 0)
            {
                NeowEffectRelicSnapshot result = bag[index];
                bool? eligible = isEligible is null ? true : isEligible(result);
                if (!eligible.HasValue) return null;
                bag.RemoveAt(index);
                if (eligible.Value)
                {
                    if (isEligible is not null)
                    {
                        if (result.PendingDuplicateObtain) return null;
                        // Obtain removes all remaining copies of a non-stackable model after the draw.
                        bool? stackable = result.ModStackable;
                        if (stackable is null && string.IsNullOrWhiteSpace(result.SourceModId) &&
                            string.Equals(result.SourceAssembly, "sts2", StringComparison.OrdinalIgnoreCase) &&
                            (result.RelicKey == BaseGameModelKeys.OrdinaryRelics.Whetstone ||
                            result.RelicKey == BaseGameModelKeys.OrdinaryRelics.WarPaint)) stackable = false;
                        if (stackable != true)
                            for (int i = bag.Count - 1; i >= 0; i--)
                            {
                                if (bag[i].RelicKey != result.RelicKey) continue;
                                if (stackable == false) bag.RemoveAt(i);
                                else bag[i] = bag[i] with { PendingDuplicateObtain = true };
                            }
                    }
                    return result;
                }
                index = bag.FindIndex(index, item => item.Rarity == candidate);
            }
        }

        // RelicFactory falls back to Circlet only after exhausting the permitted
        // rarity chain. Circlet is not inserted into or removed from the shuffled bag.
        return new NeowEffectRelicSnapshot(
            RelicKey: BaseGameModelKeys.OrdinaryRelics.Circlet,
            BagOrder: -1,
            Rarity: EffectRelicRarity.Other,
            NestedEffectKind: NestedRelicEffectKind.NoTrackedImmediateEffect,
            NestedClassificationExact: true,
            SourceAssembly: "sts2",
            RarityCode: "Special");
    }

    private static IReadOnlyList<EffectCardRarity> CardRarityFallback(EffectCardRarity rarity) => rarity switch
    {
        EffectCardRarity.Common => new[] { EffectCardRarity.Common, EffectCardRarity.Uncommon, EffectCardRarity.Rare },
        EffectCardRarity.Uncommon => new[] { EffectCardRarity.Uncommon, EffectCardRarity.Rare, EffectCardRarity.Common },
        _ => new[] { EffectCardRarity.Rare, EffectCardRarity.Common, EffectCardRarity.Uncommon }
    };
}
