using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class CombatRewardReplay
{
    private readonly NeowReplayPlan? _neutralMenu;
    private readonly uint _possiblyNeutral;
    internal string NeutralMenuRevision => _neutralMenu is null ? "" : ".NeutralMenuOnHit.20261222.v2";
    private static uint MayRemainNeutral(SearchModel request, NeowReplayPlan menu)
    {
        uint result = 0;
        for (byte id = 0; id < 30; id++)
        {
            // A nonzero count (including the variable Defect Scroll Boxes
            // rule) always advances Rewards. Active listeners exclude even
            // zero-draw upgrades under OpeningRewardNeutralityClassifier.
            if (id == Beta110FastRelicCatalog.NeowsBones || menu.UnobservedRewardsDraws[id] != 0) continue;
            if (!VanillaRelicRewardEffects.TryGet(request.ProfileId, Beta110FastRelicCatalog.KeyOf(id),
                out var effect, menu.Authority.RngSemantics) || effect.IsHeldNeutralForNormalCombatReward)
                result |= 1u << id;
        }
        return result;
    }

    private bool HasPossibleNeutralOffer(ulong root)
    {
        // Only reached on a numerical hit. The two mandatory Bones pickups
        // must *both* be candidates for leaving the stream unchanged.
        var o = NeowFamilyReplay.Observe(root, _neutralMenu!);
        if (o.First >= 30 || o.Second >= 30 || o.Curse >= 30) return true;
        if ((((1u << o.First) | (1u << o.Second) | (1u << o.Curse)) & _possiblyNeutral) != 0) return true;
        if (o.Curse != Beta110FastRelicCatalog.NeowsBones) return false;
        return o.BonesFirst >= 30 || o.BonesSecond >= 30 ||
            ((_possiblyNeutral >> o.BonesFirst) & (_possiblyNeutral >> o.BonesSecond) & 1u) != 0;
    }

    // The normal reward predictor requires these even when an unconditional
    // neutral offer exists. A missing input is not a negative reward sequence.
    internal static bool HasPartyRewardInputs(SearchModel model)
    {
        var a = model.Authority;
        if (a.WorldAuthority is not { Beta109Generation: { IsMultiplayerExact: true } g } world || !g.IsMultiplayer ||
            g.Profile != model.ProfileId || world.CapturedProfileId != model.ProfileId ||
            a.EffectAuthority is not { HasExactFoundation: true, HasExactCharacterRewardPool: true, HasExactPotions: true } e ||
            e.CapturedProfileId != model.ProfileId) return false;
        if (model.RewardPoolPreparation?.Pools is { } prepared && prepared.IsCompatible(model.ProfileId, e, world)) return true;
        var pools = NormalCombatRewardSequencePredictor.BuildPoolInputs(e, world);
        return NormalCombatRewardSequencePredictor.ValidatePools(model.ProfileId, pools.Item1, pools.Item2) is null;
    }

    // Compile a sufficient proof, once per request. The menu contains two
    // positives, one curse and at most two acquisition orders for Neow's Bones.
    // Exact may otherwise report NoEligibleUnpinnedRewardRoute for unresolved
    // Colorless/other-character draws, Bones or Capsule state even on a miss.
    private static NeowReplayPlan? CompletePartyMenu(SearchModel model,
        Beta110FastEffectCatalog catalog, Beta110CombatRewardFastPlan plan)
    {
        var a = model.Authority;
        var context = model.CompiledSearch.Context;
        if (model.Evaluation.HasNeowConstraints || model.CompiledSearch.RequiresComplexBonesDeckInteractionEvaluation ||
            context.Party is not null || context.AppliedCustomRun is not null || model.CompiledSearch.NormalizedQuery.CustomRun is not null ||
            plan.OpeningConsumption.HasReplay || !plan.ExplicitContext.IsEmpty || !plan.CardPoolAuthorityExact ||
            !plan.PotionPoolAuthorityExact || plan.CollectionFilterRequested && !plan.CollectionFilterCovered ||
            a is not { NoRunModifiers: true, IsVanilla: true, UsesBestEffortModel: false,
                UsesStandardOpeningAssumption: false, IsBeta111NeowIdentityAuthorityExact: true,
                VersionResolution.SemanticProfileId: RngSemanticProfileId.Modern113,
                WorldAuthority.Beta109Generation: { CanReplayInitialRelicDraws: true, RngSemantics: RngSemanticProfileId.Modern113 } } ||
            a.CapturedNeowOffers is { MatchesDefaultInputs: false } ||
            a.EffectAuthority is not { Completeness: SnapshotCompleteness.Complete, UsesBestEffortModel: false,
                HasExactCharacterRewardPool: true, HasExactPotions: true, HasExactBonesPools: true,
                HasExactRelicBagSourcePools: true, CardRewardHooksNoOpExact: true, PotionProcurementHooksNoOpExact: true,
                NestedRelicHooksExact: true, BranchBudget: >= 2 } e || e.CapturedProfileId != model.ProfileId ||
            !SourceAuthorityRules.SupportsExactIdentity(e.SourceAuthority) || !HasPartyRewardInputs(model) ||
            !catalog.CharacterCardAuthorityExact || catalog.CharacterRewardPool.Rare.Length < 3 ||
            !catalog.PotionPool.HasEveryRarity || !catalog.CursePoolAuthorityExact) return null;
        var identity = NeowNumericCompilation.BuildAuthority(context, catalog, true);
        if (!identity.IdentityAuthorityExact || !identity.BonesAuthorityExact) return null;
        // A complete identity list alone says nothing about held reward hooks.
        // Use the current profile, including the modern child-shuffle rule.
        var menu = new NeowReplayPlan(identity, NeowSearchFilter.Empty, Beta110FastDomain.None, [], [], [],
            0, 0, 0, 0, 0, 0, 255, 255, 255, false, false, false, []);
        var draws = new int[30];
        for (byte id = 0; id < 30; id++)
        {
            if (id == Beta110FastRelicCatalog.NeowsBones) continue;
            if (!Known(Beta110FastRelicCatalog.KeyOf(id), false)) return null;
            if (!RelicOpeningPrefixPlan.TryProveCompanionRewardsDraws(menu, id, out draws[id]))
            {
                if (id is not (Beta110FastRelicCatalog.LeadPaperweight or
                    Beta110FastRelicCatalog.MassiveScroll or Beta110FastRelicCatalog.Kaleidoscope)) return null;
                draws[id] = UnprovenDraw;
            }
        }
        foreach (var relic in e.SharedRelicPoolSource!.Concat(e.CharacterRelicPoolSource!))
            if (relic.Rarity is EffectRelicRarity.Common or EffectRelicRarity.Uncommon or EffectRelicRarity.Rare &&
                !Known(relic.RelicKey, true)) return null;
        return menu with { UnobservedRewardsDraws = draws };
        bool Known(ModelKey key, bool nested) =>
            Beta110FastEffectCatalogCompiler.BuildRewardRelicCapability(model.ProfileId, key, nested, identity.RngSemantics).Exact;
    }
}
