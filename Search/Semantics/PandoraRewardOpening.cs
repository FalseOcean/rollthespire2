using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

// Only an opening left to the reward search is missing from the editor's
// automatic estimate. Earlier event transforms are already in that estimate.
internal readonly record struct PandoraRewardOpening(bool CanRemoveBasics, bool CanAddBasics)
{
    internal bool Varies => CanRemoveBasics || CanAddBasics;

    internal static PandoraRewardOpening For(SearchQuery query, RuntimeContextAuthoritySnapshot? authority,
        CustomRunSearchConfig? customRun, bool anyRealByPolicy = false) =>
        authority?.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 && customRun?.ChangesRules != true
            ? ForDraft(query, anyRealByPolicy, authority.VanillaNeowCatalogExact == true && authority.CapturedNeowOffers is null)
            : default;

    // Saved conditions are also displayed and checked for editor shape before
    // an authority is captured. The compiler checks the actual profile above.
    internal static PandoraRewardOpening ForDraft(SearchQuery query, bool anyRealByPolicy = false, bool vanillaMenu = false)
    {
        if (query.CustomRun?.ChangesRules == true ||
            query.OpeningRoute is not null || query.TransformationAggregate?.UsesNeow == true ||
            !query.HasCombatRewardConstraints) return default;
        var offers = query.LegacyNeow.NeowRelics;
        bool checkMenu = vanillaMenu && (offers.Any.Count > 0 || offers.All.Count > 0) &&
            offers.Any.Concat(offers.All).All(BaseGameModelKeys.Relics.AllNeow.Contains);
        bool Allowed(ModelKey relic)
        {
            if (offers.Ban.Contains(relic) || query.NeowOfferWhitelist is { } only && !only.AllowedKeys.Contains(relic))
                return false;
            // A required curse (e.g. Leafy Poultice) occupies the one slot
            // that could otherwise supply Large Capsule or Neow's Bones.
            if (!checkMenu) return true;
            var required = offers.All.Append(relic);
            return offers.Any.Count == 0 ? ModernNeowIdentityRules.CanCoOffer(required) :
                offers.Any.Any(key => ModernNeowIdentityRules.CanCoOffer(required.Append(key)));
        }
        bool bones = Allowed(BaseGameModelKeys.Relics.NeowsBones);
        // Large Capsule rolls two relic rarities on Rewards. A reward-neutral
        // opening can still consume Strikes/Defends, but cannot add that pair.
        return new(bones || Allowed(BaseGameModelKeys.Relics.NewLeaf) || Allowed(BaseGameModelKeys.Relics.LeafyPoultice),
            (query.AllowAnyCombatRewardOpening || anyRealByPolicy) && (bones || Allowed(BaseGameModelKeys.Relics.LargeCapsule)));
    }

    internal int Capacity(int baseline) => SearchOpeningTransformations.RemainingStrikeDefendCount(baseline, 0, CanAddBasics);

    internal static int DrawCount(TransformationAggregateCondition condition, int offset, bool largeCapsule) =>
        condition.IsAutomaticPandora
            ? SearchOpeningTransformations.RemainingStrikeDefendCount(condition.PandoraAutomaticCount, offset, largeCapsule)
            : condition.AncientOpportunityCount;

    // Before an opening is observed, a rejection must hold for every possible
    // offset AND quantity. Zero to three consumed cards cover both Bones orders.
    // Large Capsule takes one pickup slot, so it cannot accompany both transforms.
    internal static IEnumerable<(int Offset, int Count)> PossibleWindows(SearchModel model)
    {
        var condition = model.Evaluation.TransformationAggregate!;
        var compiled = model.CompiledSearch;
        bool canAdd = condition.IsAutomaticPandora &&
            compiled.ResolvedRouteSemantics.CombatReward.Kind == ResolvedCombatRewardRouteKind.AnyRealOpeningRoute &&
            For(compiled.NormalizedQuery, model.Authority, compiled.Context.AppliedCustomRun, anyRealByPolicy: true).CanAddBasics;
        for (int offset = 0; offset <= SearchOpeningTransformations.MaximumOpeningDraws; offset++)
        {
            yield return (offset, DrawCount(condition, offset, false));
            if (canAdd && offset < SearchOpeningTransformations.MaximumOpeningDraws)
                yield return (offset, DrawCount(condition, offset, true));
        }
    }
}
