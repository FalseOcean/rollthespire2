namespace RolltheSpire2.Search.FamilyExecution;

// Scheduling evidence only. Missing cost or probability remains Unknown and
// never removes an obligation; stable registration order resolves missing data.
internal static class GreedyUnitOrder
{
    internal static double? Score(double? cost, double? survival) =>
        cost is >= 0d && double.IsFinite(cost.Value) && survival is >= 0d and <= 1d && double.IsFinite(survival.Value)
            ? survival == 1d ? double.PositiveInfinity : cost.Value / (1d - survival.Value) : null;

    internal static T Select<T>(IReadOnlyList<T> available, Func<T, double?> hardwareCost,
        Func<T, double?> survival, Func<T, double?> analyticalCost)
    {
        if (available.Count == 0) throw new ArgumentException("At least one scheduling unit is required.", nameof(available));
        foreach (var cost in new[] { hardwareCost, analyticalCost })
        {
            int best = -1;
            double bestScore = double.PositiveInfinity;
            double? earlierUnknownFloor = null;
            bool hasResolvedScore = false;
            for (int index = 0; index < available.Count; index++)
            {
                var item = available[index];
                double? perInput = cost(item);
                double? score = Score(perInput, survival(item));
                if (score is null)
                {
                    // Even 100% rejection costs at least the quoted work per input.
                    // A missing price has no positive lower bound.
                    double floor = perInput is >= 0d && double.IsFinite(perInput.Value) ? perInput.Value : 0d;
                    earlierUnknownFloor = Math.Min(earlierUnknownFloor ?? double.PositiveInfinity, floor);
                    continue;
                }
                hasResolvedScore = true;
                if ((earlierUnknownFloor is null || score.Value < earlierUnknownFloor.Value) &&
                    (best < 0 || score.Value < bestScore))
                {
                    best = index;
                    bestScore = score.Value;
                }
            }
            if (hasResolvedScore) return available[best >= 0 ? best : 0];
        }
        return available[0];
    }
}
