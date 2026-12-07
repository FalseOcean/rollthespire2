using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Compilation;

internal static class CapsuleContinuationRevision
{
    internal static string For(SearchModel model)
    {
        if (model.CompiledSearch.Status == QueryNormalizationStatus.Impossible ||
            model.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113) return "";

        var party = model.CompiledSearch.Context.Party;
        IEnumerable<SearchModel> models = party is null ? [model] : model.CompiledSearch.PlayerSearches.Take(party.Players.Count)
            .Select(player => SearchPreparationCompiler.ForPlayer(model, player));
        var stamps = models.Select(SeatRevision).Where(stamp => stamp.Length > 0).ToArray();
        return stamps.Length == 0 ? "" : OrderedPartyAuthority.Hash(string.Join("|", stamps));
    }

    private static string SeatRevision(SearchModel model)
    {
        var owner = model.Authority;
        var e = model.Evaluation;
        if (!e.RequiresEffectColdPath ||
            owner.EffectAuthority is not { HasExactRelicBagSourcePools: true } effects) return "";
        var selected = e.NeowRoute?.RouteRelicKey;
        bool permitsBones = (selected is null || selected == BaseGameModelKeys.Relics.NeowsBones) &&
            effects.HasExactBonesOffer && effects.BonesEligibleRelics!.Any(NeowReplayPlan.IsCapsule);
        bool permitsDirectCapsule = selected is null || NeowReplayPlan.IsCapsule(selected.Value);
        if (!permitsBones && !permitsDirectCapsule) return "";

        bool ReadsPlayerStream(ModelKey key) => key == BaseGameModelKeys.Relics.Kaleidoscope ||
            key == BaseGameModelKeys.Relics.PhialHolster;
        bool readsAfterCapsule = e.RequiredFinalCurse.HasValue || e.BannedFinalCurses.Count > 0 ||
            e.StructuredNeowEffects.Any(row => !row.IsEmpty &&
                (row.Scope == NeowStructuredEffectScope.FinalCurse || ReadsPlayerStream(row.SourceRelicKey))) ||
            e.EffectOutputConditions.Any(row => !row.IsEmpty && ReadsPlayerStream(row.SourceRelicKey)) ||
            e.Preset == NeowSearchPreset.BonesCapsuleAutomaticUpgradeAfterDeckChange;
        bool observesCapsule = NeowReplayPlan.HasCapsule(model) || permitsBones && readsAfterCapsule ||
            selected is not null && (e.RequiresNormalCombatRewardDomain || ProductionQueryValidator.HasOpeningInitialRoomConditions(e));
        if (!observesCapsule) return "";

        var source = effects.SharedRelicPoolSource!.Concat(effects.CharacterRelicPoolSource!);
        if (owner.PlayersCount > 1)
        {
            if (owner.WorldAuthority?.Beta109Generation is not { HasExactPartyRelicBags: true } party ||
                party.PersonalPlayerSlot != owner.PlayerSlotIndex) return "";
            var catalog = source.DistinctBy(relic => relic.RelicKey).ToDictionary(relic => relic.RelicKey);
            source = party.PartyRelicBuckets[owner.PlayerSlotIndex].SelectMany(bucket => bucket.OrderedRelics)
                .Where(catalog.ContainsKey).Select(key => catalog[key]);
        }
        var bag = source.Where(relic => relic.Rarity is EffectRelicRarity.Common or EffectRelicRarity.Uncommon or EffectRelicRarity.Rare)
            .ToLookup(relic => relic.RelicKey);
        bool oldWrongStream = owner.PlayersCount > 1 && permitsBones && readsAfterCapsule &&
            bag.Any(copies => IsTrackedUpgrade(copies.Key));
        // A non-target at the front of a lane can change a subsequent draw.
        var facts = new List<string>();
        foreach (var copies in bag.OrderBy(copies => copies.Key.Serialized, StringComparer.Ordinal))
        {
            if (copies.Any(relic => relic.UsesDefaultDropEligibility == true)) facts.Add($"D:{copies.Key.Serialized}");
            if (!copies.Skip(1).Any()) continue;
            // Modern solo used to discard duplicates before shuffling. Party
            // already used the captured buckets, but now respects removal on obtain.
            if (owner.PlayersCount == 1 || IsTrackedUpgrade(copies.Key))
                facts.Add($"R:{copies.Key.Serialized}");
            if (copies.First().ModStackable is bool stackable)
                facts.Add($"S:{copies.Key.Serialized}:{stackable}");
        }
        return !oldWrongStream && facts.Count == 0 ? "" :
            $"{owner.PlayerSlotIndex}:{oldWrongStream}:" + string.Join(",", facts);
    }

    private static bool IsTrackedUpgrade(ModelKey key) => NeowEffectProjectionEngine.CapsuleNonCombatAdvance(key) > 0;
}
