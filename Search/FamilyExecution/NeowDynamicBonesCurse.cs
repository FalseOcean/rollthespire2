namespace RolltheSpire2.Search.FamilyExecution;

// Both orders draw the final curse from one captured pool after the same total
// NonCombat consumption. No local result may constrain one particular order.
internal static class NeowDynamicBonesCurse
{
    internal static NeowFamilyGpuPlan Apply(NeowReplayPlan plan, NeowFamilyGpuPlan gpu)
    {
        if (!plan.Bones || !plan.VanillaBonesOrderAuthority || !gpu.UsesChildShuffle ||
            plan.Authority.EffectCatalog.GeneratedCurseIds.Length == 0 ||
            plan.EnabledDomains != Beta110FastDomain.FinalCurse || plan.StructuredConditions.Length != 0 ||
            plan.ExactOnly.Any(cause => cause is not (NeowCapsuleNonCombatContinuation.Remainder or
                NeowCapsuleNonCombatContinuation.BoundedRemainder)) || plan.HasCapsuleRarityGate || gpu.HasAuthoredUpgrades ||
            gpu.ModernTransformGate is not null || gpu.JointTransformMetaOffset >= 0 ||
            gpu.Meta[67] == 1 || gpu.DirectNestedMode != 0) return gpu;

        var masks = new uint[32];
        foreach (byte relic in plan.Authority.BonesEligibleRelicIds)
        {
            if (relic >= masks.Length) return gpu;
            if (relic == Beta110FastRelicCatalog.PhialHolster &&
                !NeowSoloResultObservation.ValidPotions(plan.Authority.EffectCatalog.PotionPool, 2)) return gpu;
            if (NeowInternalFilterOrder.TryFootprint(gpu, relic, out var steps))
            {
                foreach (uint step in steps) masks[relic] |= 1u << (int)step;
            }
            else if (relic is NeowCapsuleNonCombatContinuation.Small or NeowCapsuleNonCombatContinuation.Large)
                masks[relic] = 0; // Unobserved nested pickup, retained for Exact.
            else return gpu;
        }
        return gpu with { FinalCurseFootprintsOffset = gpu.Conditions.Length, Conditions = [..gpu.Conditions, ..masks] };
    }

    internal static string Terminal(int offset) => $$"""
        uint first = conditions.values[{{offset}}u + a], second = conditions.values[{{offset}}u + b];
        uint totals = 0u;
        if (((a == 3u && b == 28u) || (b == 3u && a == 28u)) && plan_value(2u) != 0u)
            totals = plan_value(2u); // Joint Capsule bits already encode total advances.
        else {
            if (first == 0u || second == 0u) return true;
            for (; first != 0u; first &= first-1u) totals |= second << uint(findLSB(first));
        }
        RngState arrival = non_combat_rng(root);
        next_u64(arrival); // Bones forked the child shuffle before either grant.
        for (; totals != 0u; totals >>= 1u) {
            if ((totals & 1u) != 0u) {
                uint rank = next_int(arrival,n1c_meta(13u));
                if (final_curse_matches(other_card_ids.ids[n1c_meta(12u)+rank])) return true;
            } else next_u64(arrival);
        }
        return false;
        """;
}
