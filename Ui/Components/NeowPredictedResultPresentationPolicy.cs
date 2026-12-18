using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.Ui1;

namespace RolltheSpire2.Ui.Components;

/// <summary>
/// Predictor-only presentation filter for Opening. It removes deterministic relic-
/// inherent facts from the ordinary Neow prediction surface while preserving the
/// immutable prediction model and all Advanced/diagnostic evidence. This is not a
/// Neow semantic or RNG authority.
/// </summary>
internal static class NeowPredictedResultPresentationPolicy
{
    // Equivalent outcomes share effect models, but the two numbered pickups
    // still have to follow the route the player selected.
    internal static BonesOutcomeGroupViewModel? SelectedBonesGroup(NeowChoiceViewModel choice, string routeId)
    {
        var group = choice.BonesOutcome?.OutcomeGroups.FirstOrDefault(g =>
            g.EquivalentRouteIds.Contains(routeId, StringComparer.Ordinal));
        if (group is not { RelicResults: [var first, var second] } || group.RepresentativeRouteId == routeId)
            return group;
        var selected = choice.OpeningRoutes.FirstOrDefault(route => route.RouteId == routeId);
        return selected?.AcquisitionOrder is [var a, var b] && a == second.SourceRelicKey && b == first.SourceRelicKey
            ? group with { RelicResults = [second, first] } : group;
    }

    private static readonly HashSet<ModelKey> IdentitySufficientRelics = new()
    {
        BaseGameModelKeys.Relics.CursedPearl,
        BaseGameModelKeys.Relics.DowsingRod,
        BaseGameModelKeys.Relics.GoldenPearl,
        BaseGameModelKeys.Relics.NeowsTorment,
        BaseGameModelKeys.Relics.NutritiousOyster,
        BaseGameModelKeys.Relics.NeowsSacrifice,
        BaseGameModelKeys.Relics.NeowsTalisman,
        BaseGameModelKeys.Relics.PreciseScissors,
        BaseGameModelKeys.Relics.PrecariousShears,
        BaseGameModelKeys.Relics.Pomander,
        BaseGameModelKeys.Relics.SilkenTress
    };

    public static IReadOnlyList<PredictedEffectGroupViewModel> Filter(
        ModelKey sourceRelicKey,
        IReadOnlyList<PredictedEffectGroupViewModel> groups)
    {
        if (IdentitySufficientRelics.Contains(sourceRelicKey))
        {
            return Array.Empty<PredictedEffectGroupViewModel>();
        }

        return groups
            .OrderBy(group => group.GroupOrder)
            .Where(group => !IsFixedInherentGroup(sourceRelicKey, group))
            .Select(group => group with
            {
                OrderedItems = group.OrderedItems
                    .Where(item => item.ShowInNormalMode)
                    .ToArray()
            })
            .Where(group => group.ShowInNormalMode && group.OrderedItems.Count > 0)
            .ToArray();
    }

    // A curse is a member of this run's offer pool, not necessarily the third button.
    internal static bool PreferForPreview(Core.Authority.RuntimeContextAuthoritySnapshot authority,
        NeowChoiceViewModel choice) =>
        authority.NeowPreparation.EligibleCurses.Contains(choice.RelicKey) &&
        (choice.BonesOutcome is { OutcomeGroups.Count: > 0 } ||
         Filter(choice.RelicKey, choice.EffectGroups).Count > 0);

    public static bool HasVisibleResults(NeowChoiceViewModel choice)
    {
        ArgumentNullException.ThrowIfNull(choice);

        if (choice.PredictionState == NeowPredictionPresentationState.PredictionUnavailable) return true;
        if (choice.BonesOutcome is { } bones)
        {
            if (bones.OutcomeGroups is not [var group] || bones.PlayerChoiceImpact is { RouteSets.Count: > 0 })
                return true;
            return group.RouteWarningLabels.Count > 0 ||
                group.FinalCurseDisplay is null && Filter(default, group.SharedContinuationGroups).Count > 0 ||
                group.RelicResults.Any(relic => NeedsPickupRow(bones, relic));
        }

        return Filter(choice.RelicKey, choice.EffectGroups).Count > 0;
    }

    // A fixed pickup can still alter the other roll or its continuation.
    // Only suppress it when the order comparison has ruled that out.
    internal static bool NeedsPickupRow(BonesOutcomeViewModel bones, BonesRelicScopedResultViewModel relic) =>
        bones.OutcomeGroups.Count != 1 || bones.OverallImpact != AcquisitionOrderImpact.ProvenIndependent ||
        Filter(relic.SourceRelicKey, relic.EffectGroups).Count > 0;

    private static bool IsFixedInherentGroup(
        ModelKey sourceRelicKey,
        PredictedEffectGroupViewModel group)
    {
        if (group.CompactSummaryKind is EffectCompactSummaryKind.FixedStarterPair or
            EffectCompactSummaryKind.PlayerChoiceDeckMutation)
        {
            return true;
        }

        // Hefty Tablet contains both a seed-dependent rare-card offer and a fixed
        // Injury obtain. Only the latter is inherent to the relic identity.
        bool heftyTabletSource = sourceRelicKey == BaseGameModelKeys.Relics.HeftyTablet ||
                                 group.SourceRelicKey == BaseGameModelKeys.Relics.HeftyTablet;
        return heftyTabletSource && IsCanonicalOrScopedGroup(group.GroupId, "hefty-tablet-fixed");
    }

    private static bool IsCanonicalOrScopedGroup(string groupId, string canonicalGroupId)
    {
        if (string.Equals(groupId, canonicalGroupId, StringComparison.Ordinal))
        {
            return true;
        }

        // Bones keeps the source effect semantics but namespaces the concrete scoped
        // GroupId as <routeId>.<sourceGroupId>. Match that provenance boundary rather
        // than hiding all Injury cards, so a genuinely predicted Final Curse Injury
        // remains visible.
        return groupId.EndsWith("." + canonicalGroupId, StringComparison.Ordinal);
    }
}
