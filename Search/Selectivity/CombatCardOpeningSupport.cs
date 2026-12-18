using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Search.Selectivity;

internal static class CombatCardOpeningSupport
{
    internal static readonly ModelKey PrayerWheel = new(BaseGameModelKeys.Categories.Relic, "PRAYER_WHEEL");

    [Flags]
    internal enum CardOpeningProfiles
    {
        Unknown = 0,
        Standard = 1,
        Wheel = 2,
        Candy = 4,
        WheelAndCandy = 8
    }

    internal static CardOpeningProfiles Profile(bool wheel, bool candy) => (wheel, candy) switch
    {
        (false, false) => CardOpeningProfiles.Standard,
        (true, false) => CardOpeningProfiles.Wheel,
        (false, true) => CardOpeningProfiles.Candy,
        _ => CardOpeningProfiles.WheelAndCandy
    };

    // Possible opening profiles constrain the picker and rule out false zeroes.
    // They carry no probability weights and never certify a seed.
    // Vanilla Neow never offers Wheel or Candy directly. Each needs a slot
    // in a capsule, including one acquired through Bones.
    internal static CardOpeningProfiles ResolveCardOpenings(RuntimeProfileId profile, SearchQuery query, RuntimeContextAuthoritySnapshot? authority)
    {
        var held = StartingCombatRewardRules.Capture(authority?.EffectAuthority);
        bool wheel = held.Contains(PrayerWheel), candy = held.Any(key => key.Entry == "LASTING_CANDY");
        int free = 0, missingBones = 0;
        ModelKey[] grants = [];
        if (query.OpeningRoute is { } route)
        {
            if (!route.IsValid) return CardOpeningProfiles.Unknown;
            grants = ExplicitOpeningRelicFacts.EnumerateGuaranteedRouteGrants(query);
            var contents = ExplicitOpeningRelicFacts.DeclaredCapsuleContents(query);
            if (!TryClassifyKnownEffects(profile, grants.Concat(contents).Concat(held), out wheel, out candy))
                return CardOpeningProfiles.Unknown;

            if (route.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones) missingBones = 2 - grants.Length;
            free = grants.Where(IsCapsule).Sum(CapsuleSize) - contents.Length;
            if (free == 0 && missingBones == 0) return Profile(wheel, candy);
        }
        else if (!query.AllowAnyCombatRewardOpening) return Profile(wheel, candy);

        // Missing or modded opening inputs cannot prove a negative.
        if (authority?.EffectAuthority is not { } effects || authority.UsesBestEffortModel ||
            authority.CapturedNeowOffers is { } offers && !offers.MatchesDefaultInputs)
            return CardOpeningProfiles.Unknown;

        if (query.OpeningRoute is null)
        {
            if (!TryGetMenuCapacity(query, authority, effects, out free)) return CardOpeningProfiles.Unknown;
        }
        else if (missingBones > 0)
            free += BonesCapacity(effects, grants, missingBones);

        if (free < 0 || missingBones < 0) return CardOpeningProfiles.Unknown;
        var profiles = Profile(wheel, candy);
        if (free == 0) return profiles;
        if (!effects.HasExactRelicBag) return CardOpeningProfiles.Unknown;
        bool wheelAvailable = false, candyAvailable = false;
        foreach (var relic in effects.OrderedRelicBag!)
        {
            if (relic.Rarity is not (EffectRelicRarity.Common or EffectRelicRarity.Uncommon or EffectRelicRarity.Rare)) continue;
            if (!string.IsNullOrWhiteSpace(relic.SourceModId) ||
                !string.IsNullOrWhiteSpace(relic.SourceAssembly) && !string.Equals(relic.SourceAssembly, "sts2", StringComparison.OrdinalIgnoreCase))
                return CardOpeningProfiles.Unknown;
            if (relic.RelicKey == PrayerWheel) wheelAvailable = true;
            if (relic.RelicKey == StandardOpeningRelicEligibility.LastingCandy &&
                (!RuntimeProfilePolicies.UsesChildStreamShuffle(authority.VersionResolution.SemanticProfileId) ||
                 StandardOpeningRelicEligibility.AllowsCapsuleDrop(relic, authority) != false)) candyAvailable = true;
        }

        if (wheelAvailable) profiles |= Profile(true, candy);
        if (candyAvailable) profiles |= Profile(wheel, true);
        if (free >= 2 && wheelAvailable && candyAvailable) profiles |= CardOpeningProfiles.WheelAndCandy;
        return profiles;
    }

    private static int BonesCapacity(NeowEffectAuthoritySnapshot effects, ModelKey[] chosen, int remaining)
    {
        // The two children are distinct. If eligibility is incomplete, retain
        // the vanilla upper bound rather than rule out an unseen capsule.
        int capacity = 0;
        foreach (var key in new[] { BaseGameModelKeys.Relics.LargeCapsule, BaseGameModelKeys.Relics.SmallCapsule })
        {
            if (chosen.Contains(key) || effects.HasExactBonesOffer && !effects.BonesEligibleRelics!.Contains(key)) continue;
            capacity += CapsuleSize(key);
            if (--remaining == 0) break;
        }
        return capacity;
    }

    private static bool TryGetMenuCapacity(SearchQuery query, RuntimeContextAuthoritySnapshot authority,
        NeowEffectAuthoritySnapshot effects, out int capacity)
    {
        capacity = 0;
        if (!ModernNeowIdentityRules.TryGetEligibleCursePool(authority, out var curses)) return false;
        var filter = query.LegacyNeow.NeowRelics;
        if (filter.IsEmpty && query.NeowOfferWhitelist is null && curses.Contains(BaseGameModelKeys.Relics.LargeCapsule))
        {
            capacity = 2;
            return true;
        }

        // Only one of the three offers may be chosen. With no pinned
        // contents, a second draw already covers both distinct modifiers.
        int bones = BonesCapacity(effects, [], 2), best = 0;
        int Draws(ModelKey key) => key == BaseGameModelKeys.Relics.NeowsBones ? bones : IsCapsule(key) ? CapsuleSize(key) : 0;
        bool complete = ModernNeowIdentityRules.TryVisitOfferSpace(authority, (a, b, c, _) =>
        {
            if (best >= 2) return;
            bool Has(ModelKey key) => a == key || b == key || c == key;
            if (filter.Any.Count > 0 && !filter.Any.Any(Has) || !filter.All.All(Has) || filter.Ban.Any(Has) ||
                !NeowOfferWhitelist.Matches(query.NeowOfferWhitelist, a, b, c)) return;
            best = Math.Max(best, Math.Max(Draws(a), Math.Max(Draws(b), Draws(c))));
        });
        capacity = best;
        return complete;
    }

    private static bool TryClassifyKnownEffects(RuntimeProfileId profile, IEnumerable<ModelKey> sources, out bool wheel, out bool candy)
    {
        wheel = candy = false;
        foreach (ModelKey source in sources.Distinct(ModelKeyComparer.Instance))
        {
            if (!VanillaRelicRewardEffects.TryGet(profile, source, out var effect)) return false;
            if ((effect.OnObtainCapabilities & (RelicOnObtainRewardEffects.ChangesCardRewardPool | RelicOnObtainRewardEffects.Unknown)) != 0)
                return false;
            if ((effect.OnObtainCapabilities & RelicOnObtainRewardEffects.NestedRelicObtain) != 0 && !IsCapsule(source))
                return false;
            if (OpeningCombatRewardImpactAdapterRegistry.TryResolve(profile, source, out var adapter))
            {
                wheel |= adapter.Operations.Any(o => o.Kind == OpeningCombatRewardImpactOperationKind.AddCardReward);
                candy |= adapter.Operations.Any(o => o.Kind == OpeningCombatRewardImpactOperationKind.AddPowerCardEveryOtherCombat);
                continue;
            }
            const HeldNormalCombatRewardEffects relevant = HeldNormalCombatRewardEffects.ChangesCardRewardPool |
                HeldNormalCombatRewardEffects.ChangesCardRewardCount | HeldNormalCombatRewardEffects.ChangesCardRewardOptions |
                HeldNormalCombatRewardEffects.AddsRewardEntries | HeldNormalCombatRewardEffects.RemovesRewardEntries |
                HeldNormalCombatRewardEffects.ReplacesRewardEntries | HeldNormalCombatRewardEffects.AddsCardRewardAlternative |
                HeldNormalCombatRewardEffects.UnknownModHook;
            if ((effect.HeldCapabilities & relevant) != 0) return false;
        }
        return true;
    }

    private static bool IsCapsule(ModelKey key) => key == BaseGameModelKeys.Relics.SmallCapsule || key == BaseGameModelKeys.Relics.LargeCapsule;
    private static int CapsuleSize(ModelKey key) => key == BaseGameModelKeys.Relics.SmallCapsule ? 1 : 2;
}
