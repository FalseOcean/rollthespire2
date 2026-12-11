using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Ui.InRunOperations;

internal static class RefillRoutePreview
{
    internal static OperationPreview Build(ModelKey source, PotionRefillRoute route)
    {
        var sections = route.Steps.Select(step => new OperationPreviewSection(
            step.Drink == null ? source : new("POTION", "ENTROPIC_BREW"),
            [new(OperationPreviewAction.GeneratePotion, step.Bottles, [], false)], [])
        {
            Refill = step, FeatureId = "extra:brew-route",
            EmptyReason = step.Bottles.IsEmpty ? (route.Error == null ? "UiText:operation.brewRoute.full" : "UiText:operation.frond.unknown") : null
        }).ToImmutableArray();
        return new(source, [], [], false, [new([], sections, [], 1, route.Error == null)], [])
        {
            Style = new(OperationTextMode.GroupRows, OperationCardLayout.Parallel),
            Notices = source.Entry == "DELICATE_FROND" ? ["UiText:operation.frond.toggle"] : [],
            Faults = route.Error is { } error ? [new("PotionRefillRoute", [], error)] : []
        };
    }
}
