using static RolltheSpire2.Search.FamilyExecution.OpeningRewardDraws;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Seed;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// C-owned query-literal opening Rewards consumption. Reuses the established numeric
/// draws and pool rules; no complete Neow executor or route planner is constructed.
/// </summary>
internal static class CombatRewardOpeningReplay
{

    internal static bool TryReplayQueryLiteralRelicRewardsConsumption(
        byte relicId, Beta110FastEffectCatalog catalog, int ascension, bool usesDefectScrollBoxesRule,
        ref Beta110FastRng rewards, ref Beta110FastRng niche, bool requireAuthority = true, bool multiplayer = false,
        bool nicheKnown = true, RngSemanticProfileId semantics = RngSemanticProfileId.Modern110)
    {
        // Capsule nested identity is deliberately ignored here. The authored
        // Capsule itself consumes one Rewards rarity roll per contained relic;
        // nested relic semantics are supplied only by ExplicitRewardContext.
        if (relicId == Beta110FastRelicCatalog.LargeCapsule)
        {
            _ = rewards.NextFloat();
            _ = rewards.NextFloat();
            return true;
        }
        if (relicId == Beta110FastRelicCatalog.SmallCapsule)
        {
            _ = rewards.NextFloat();
            return true;
        }

        if (relicId == Beta110FastRelicCatalog.MassiveScroll && multiplayer)
        {
            Span<ushort> offer = stackalloc ushort[3];
            return GenerateNormalCardOffer(catalog.MultiplayerRewardPool, ascension, ref rewards, offer);
        }

        if (relicId == Beta110FastRelicCatalog.ArcaneScroll)
        {
            if (requireAuthority && !catalog.CharacterRewardAuthorityExact) return false;
            return SelectUnused(catalog.CharacterRewardPool.Rare, ReadOnlySpan<ushort>.Empty, ref rewards) !=
                   Beta110FastDenseId.Invalid;
        }
        if (relicId == Beta110FastRelicCatalog.HeftyTablet)
        {
            if ((requireAuthority && !catalog.CharacterRewardAuthorityExact) || catalog.CharacterRewardPool.Rare.Length < 3) return false;
            Span<ushort> offer = stackalloc ushort[3];
            return GenerateForcedRareOffer(catalog.CharacterRewardPool, ref rewards, offer);
        }
        if (relicId == Beta110FastRelicCatalog.LeadPaperweight)
        {
            if (requireAuthority && !catalog.ColorlessRewardAuthorityExact) return false;
            Span<ushort> offer = stackalloc ushort[2];
            return GenerateNormalCardOffer(catalog.ColorlessRewardPool, ascension, ref rewards, offer);
        }
        if (relicId == Beta110FastRelicCatalog.LostCoffer)
        {
            if (requireAuthority && (!catalog.CharacterRewardAuthorityExact || !catalog.PotionAuthorityExact)) return false;
            Span<ushort> cards = stackalloc ushort[3];
            if (!GenerateNormalCardOffer(catalog.CharacterRewardPool, ascension, ref rewards, cards))
                return false;
            return RollPotion(catalog.PotionPool, ReadOnlySpan<ushort>.Empty, ref rewards) !=
                   Beta110FastDenseId.Invalid;
        }
        if (relicId == Beta110FastRelicCatalog.Kaleidoscope)
        {
            if ((!requireAuthority || catalog.OtherCharacterCardAuthorityExact) && catalog.OtherCharacterPools.Length >= 3 &&
                catalog.OtherCharacterPools.All(p => p.TotalCount > 0))
            {
                // Each selected pool generates one card with a fresh exclusion set:
                // rarity + successful identity + upgrade, even with rarity fallback.
                // The six-card Rewards continuation is independent of the Niche permutation.
                for (int group = 0; group < 2; group++)
                {
                    if (nicheKnown) niche.ConsumeUnstableShuffle(catalog.OtherCharacterPools.Length, semantics);
                    for (int draw = 0; draw < 9; draw++) _ = rewards.NextDouble();
                }
                return true;
            }
            if (!nicheKnown) return false;
            Span<ushort> offers = stackalloc ushort[6];
            offers.Fill(Beta110FastDenseId.Invalid);
            return GenerateKaleidoscopeOffers(ascension, catalog, ref rewards, ref niche, offers,
                semanticProfile: semantics, requireAuthority: requireAuthority);
        }
        if (relicId == Beta110FastRelicCatalog.ScrollBoxes)
        {
            Span<ushort> cards = stackalloc ushort[6];
            Span<byte> bundleSizes = stackalloc byte[2];
            Span<byte> clawBundles = stackalloc byte[2];
            cards.Fill(Beta110FastDenseId.Invalid);
            bundleSizes.Clear();
            clawBundles.Clear();
            return GenerateScrollBoxes(
                catalog, usesDefectScrollBoxesRule, ref rewards, cards, bundleSizes, clawBundles, requireAuthority);
        }
        if (relicId == Beta110FastRelicCatalog.NewLeaf && nicheKnown && !RuntimeProfilePolicies.UsesChildStreamShuffle(semantics))
            _ = niche.NextDouble();

        // Relics whose opening behavior uses only other RNG streams, player choice,
        // deck mutation, or no RNG do not change the Rewards continuation consumed by C.
        return true;
    }
}
