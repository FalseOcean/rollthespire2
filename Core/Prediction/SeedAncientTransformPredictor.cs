using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Transformation;

namespace RolltheSpire2.Core.Prediction;

internal enum SeedAncientTransformStatus
{
    Ready, UnsupportedVersion, UnsupportedParty, ContextUnavailable, OpeningUnavailable,
    StreamUnknown, PoolUnknown, DrawBudgetExceeded
}

internal sealed record SeedAncientTransformResult(SeedAncientTransformStatus Status,
    IReadOnlyList<TransformationRelicCard> Cards, int? PreviewCount = null, bool SupportsManualCount = false);

/// <summary>Previews consecutive replacements of same-character Basic cards from the selected opening cursor.</summary>
internal static class SeedAncientTransformPredictor
{
    internal const int DefaultPandoraPreviewCount = 10;

    internal static SeedAncientTransformResult Project(ulong root, SeedPredictionRequest request, SeedPredictionFacts facts,
        ModelKey relic, int? openingChoiceSlot, string openingRouteId, int? pandoraCount = null)
    {
        bool astrolabe = relic switch
        {
            { Category: "RELIC", Entry: "ASTROLABE" } => true,
            { Category: "RELIC", Entry: "PANDORAS_BOX" } => false,
            _ => throw new ArgumentOutOfRangeException(nameof(relic))
        };
        if (pandoraCount < 0 || astrolabe && pandoraCount.HasValue)
            throw new ArgumentOutOfRangeException(nameof(pandoraCount));

        var authority = request.Authority;
        var semantics = authority.VersionResolution.SemanticProfileId;
        if (authority.ProfileId != RuntimeProfileId.Beta111 ||
            semantics is not (RngSemanticProfileId.Modern113 or RngSemanticProfileId.Modern110))
            return new(SeedAncientTransformStatus.UnsupportedVersion, []);
        if (request.PlayersCount != 1) return new(SeedAncientTransformStatus.UnsupportedParty, []);
        if (facts.Context.RequestId != request.RequestId || facts.InputStatus != SeedPredictionInputStatus.Ready)
            return new(SeedAncientTransformStatus.ContextUnavailable, []);

        if (pandoraCount == 0) return new(SeedAncientTransformStatus.Ready, [], 0, SupportsManualCount: true);
        var opening = ResolveOpening(request, facts, openingChoiceSlot, openingRouteId);
        int? count = astrolabe ? TransformationRelicProjector.AstrolabeTargetCount : pandoraCount ??
            (semantics == RngSemanticProfileId.Modern113 ? DefaultPandoraPreviewCount : opening?.BasicStrikeDefendCount);
        SeedAncientTransformResult Unavailable(SeedAncientTransformStatus status) => new(status, [], count, !astrolabe);
        if (opening is null) return Unavailable(SeedAncientTransformStatus.OpeningUnavailable);
        if (semantics != RngSemanticProfileId.Modern113)
        {
            // Legacy uses the shared Niche stream. Only an empty box is settled without that cursor.
            return count == 0 ? new(SeedAncientTransformStatus.Ready, [], 0, true)
                : Unavailable(SeedAncientTransformStatus.UnsupportedVersion);
        }

        int draws = count!.Value;
        if (draws > TransformationRelicProjector.ProjectionDrawBudget)
            return Unavailable(SeedAncientTransformStatus.DrawBudgetExceeded);
        if (opening.StreamOffset is not { } offset) return Unavailable(SeedAncientTransformStatus.StreamUnknown);
        var projector = TransformationRelicProjector.Capture(authority.EffectAuthority);
        if (projector is null) return Unavailable(SeedAncientTransformStatus.PoolUnknown);
        return new(SeedAncientTransformStatus.Ready, projector.Project(Beta111Profile.Instance, root, request.PlayerSlotIndex,
            semantics, offset, draws, upgrade: astrolabe), draws, !astrolabe);
    }

    private static OpeningTransformationContinuation? ResolveOpening(SeedPredictionRequest request, SeedPredictionFacts facts,
        int? choiceSlot, string routeId)
    {
        if (choiceSlot is null && string.IsNullOrEmpty(routeId))
            return OpeningTransformationContinuation.Initial(request.Authority.EffectAuthority);
        var choice = facts.Neow?.Choices.FirstOrDefault(candidate => candidate.SlotIndex == choiceSlot);
        if (choice is null) return null;
        if (choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones)
            return choice.BonesOutcome?.OriginalRoutes.FirstOrDefault(route => route.RouteId == routeId)?.TransformationContinuation;
        if (!string.IsNullOrEmpty(routeId) && choice.OpeningRewardContinuations?.Routes.Any(route => route.Route.RouteId == routeId) != true)
            return null;
        return choice.TransformationContinuation;
    }
}
