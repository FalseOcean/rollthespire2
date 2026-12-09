using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// Additional initial-room work only. The wrapper separately composes its owned
// ordinary calculation exactly once; this is not a cross-family chain quote.
internal static class InitialRoomsWorkEstimate
{
    internal static FamilyPhysicalQuote? Local(string familyId, InitialRoomsPlan plan,
        FamilyPhysicalQuoteRequest geometry, bool gpu, int workers)
    {
        var shape = plan.DescribePricingShape();
        double targets = shape.Targets.Count;
        double draws = shape.TreasureCovered ? shape.TreasureStart + shape.TreasureCount - 1 : 0;
        double updates = shape.SharedShuffleDraws * targets;
        double ns = gpu ? .12 + .04 * shape.UnknownPrefixCount : 30 + 12 * shape.UnknownPrefixCount;
        double? shuffleReach = !gpu && plan.UsesChildShuffle ? TreasureShuffleReach(shape) : null;
        if (shuffleReach is double reach)
            ns += 12 * draws + reach * (.93 * shape.SharedShuffleDraws + 1.31 * updates);
        else if (shape.TreasureCovered)
            ns += gpu ? .85 + .00254 * shape.SharedShuffleDraws + .0101 * updates + .025 * draws :
                120 + .93 * shape.SharedShuffleDraws + 1.31 * updates + 12 * draws;
        string basis = FormattableString.Invariant($"I.TrackedSharedFront.20261020;Coefficients=ExistingSRootAndRShuffleTrackedReferences;UnknownPrefix={shape.UnknownPrefixCount};DeclaredJuzu={shape.UnknownJuzuAcquired};TreasureDraws={draws:G9};SharedShuffle={shape.SharedShuffleDraws};TrackedUpdates={updates:G9};Targets={targets:G9};TreasureOrder={shape.TreasureOrder};RuntimeSharedBagCounts;DeclaredUnknownAndUncommittedTreasure;NumericalVariant={plan.NumericalVariant};NoNewMeasurement");
        if (plan.UnknownMonster) basis += ";UnknownRoomCategory=Monster";
        if (shuffleReach.HasValue) basis += FormattableString.Invariant($";CpuRarityGateShuffleReach={shuffleReach:R}");
        return gpu ? FamilyCoarsePricing.Gpu(familyId, "InitialRooms.Local", ns, InitialRoomsPlan.Capacity, geometry, basis) :
            FamilyCoarsePricing.Cpu(familyId, "InitialRooms.Local", ns, workers, geometry, basis);
    }

    // The CPU tests rarity membership before starting the shared shuffle.
    // Unrestricted lane weights apply when neither encounter can exhaust a
    // bag. Roll-over, an unknown position, and the exhausted Circlet retain
    // the conservative work envelope.
    internal static double? TreasureShuffleReach(InitialRoomsPricingShape shape)
    {
        int draws = shape.TreasureStart + shape.TreasureCount - 1;
        if (!shape.TreasureCovered || shape.Targets.Count is < 1 or > 2 ||
            shape.EffectiveRarityCounts.Any(count => count < draws) ||
            shape.Targets.Any(t => !t.PresentInSharedBag || t.MatchesExhaustedCirclet || t.RarityLane is < 0 or > 2))
            return null;
        ReadOnlySpan<double> weights = [.5, .33, .17];
        var first = shape.Targets[0];
        double p = weights[first.RarityLane];
        if (shape.TreasureCount == 1) return p;
        if (shape.TreasureOrder == TreasureRelicOrderMode.Ordered)
            return shape.Targets.Count == 1 ? p : p * weights[shape.Targets[1].RarityLane];
        // At this necessary gate either encounter can supply the lane for each
        // requested slot, even when two targets share it. Identity/rank follow.
        return shape.Targets.Count == 1 || first.RarityLane == shape.Targets[1].RarityLane
            ? 1 - (1 - p) * (1 - p) : 2 * p * weights[shape.Targets[1].RarityLane];
    }
}
