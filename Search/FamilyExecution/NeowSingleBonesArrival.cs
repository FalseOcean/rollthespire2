namespace RolltheSpire2.Search.FamilyExecution;

// After the actual pair is drawn, the unobserved pickup matters only through
// the RNG arrival of the authored result. Pack a rule only if its ordinary
// operator cannot reject. All other captures retain the full route.
internal static class NeowSingleBonesArrival
{
    internal static bool TryPack(NeowReplayPlan plan, byte required, byte[] sources, out uint[] rules)
    {
        rules = [];
        if (plan.HasFinalCurseFastProjection || plan.HasCapsuleRarityGate || plan.ModernTransformGate is not null ||
            NeowSoloResultObservation.TryCompile(plan) is not { } observed ||
            observed.Source != required) return false;
        var table = new uint[32];
        foreach (byte partner in sources)
        {
            if (partner == required) continue;
            if (partner >= table.Length) return false;
            if (observed.UsesTransformations)
            {
                // The ordinary N route draws once for New Leaf and twice for
                // Leafy Poultice. Both source pools were checked by N admission.
                // Every other partner leaves this private stream at the root.
                table[partner] = partner switch
                {
                    Beta110FastRelicCatalog.NewLeaf => 1u,
                    Beta110FastRelicCatalog.LeafyPoultice => 2u,
                    _ => 0u
                };
                continue;
            }
            int draws = 0;
            if (observed.UsesRewards && !RelicOpeningPrefixPlan.TryProveCompanionRewardsDraws(plan, partner, out draws))
                return false;
            uint arrivals = 1;
            if (observed.UsesNonCombat)
            {
                if (partner == Beta110FastRelicCatalog.PhialHolster)
                {
                    if (!NeowSoloResultObservation.ValidPotions(plan.Authority.EffectCatalog.PotionPool, 2)) return false;
                    arrivals = 1u << 4;
                }
                else if (partner == Beta110FastRelicCatalog.Kaleidoscope) arrivals = 1u << 2;
                else if (partner is NeowCapsuleNonCombatContinuation.Small or NeowCapsuleNonCombatContinuation.Large)
                {
                    arrivals = NeowCapsuleNonCombatContinuation.AdvanceMask(plan, partner);
                    if (arrivals == 0) arrivals = 8; // The full route leaves this arrival to Exact.
                }
            }
            table[partner] = (arrivals << 8) | (draws == RelicOpeningPrefixPlan.DefectScrollBoxes ? 255u : (uint)draws);
        }
        rules = table;
        return true;
    }
}
