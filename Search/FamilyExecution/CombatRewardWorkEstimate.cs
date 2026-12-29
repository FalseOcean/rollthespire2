using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// The invocation already owns its opening, routes and reward generator. Estimate
// their work, not the spelling/rarity of a requested card or a different Family.
internal static class CombatRewardWorkEstimate
{
    internal readonly record struct PoolWork(double ScanEntries, double AnchorScanEntries);

    internal static PoolWork DescribePoolWork(CombatRewardReplay replay, CombatRewardGpuPlan plan)
    {
        if (replay.ConservativelyKeeps || plan.UsesHotLoop && plan.HotLoop.DirectCardOrdinalSelectionEligible)
            return default;
        var p = replay.Plan;
        var c = replay.Catalog;
        double battles = Math.Max(1, p.MaximumBattleOrdinal) * Math.Max(1, replay.RouteCount);
        double groups = 1 + p.ExplicitContext.AdditionalCardRewardCount;
        // Count + selection are at most two traversals. Sum the rarity pools as
        // a fallback envelope, without guessing rarity probabilities or early exits.
        // Generic's first draw is direct; the non-direct HotLoop scans all three.
        double scansPerGroup = plan.UsesHotLoop ? 6 : plan.UsesGenericDirectCardPool ? 0 : 4;
        double scans = battles * groups * scansPerGroup * c.CombatRewardCardPool.TotalCount;
        // The Generic horizon anchors generated one ordinary 20/35/25 group.
        // Subtract that group's scans once. The .5 extra-group term below is
        // generator overhead; extra groups pay their actual scans in full.
        double included = plan.UsesHotLoop ? 0 : battles * 4 * 80;
        if ((p.ExplicitContext.InfluenceFlags & Beta110CombatRewardInfluenceFlags.LastingCandyPowerCard) != 0)
            scans += Math.Max(1, replay.RouteCount) * (p.MaximumBattleOrdinal / 2) *
                3d * c.CombatRewardPowerPool.TotalCount; // full availability + count/select

        // Authored opening uses cr_select_unused even for its first draw.
        // Capsule rarity burns and count-only Kaleidoscope never read card IDs.
        double opening = 0;
        foreach (byte relic in p.OpeningConsumption.OrderedRelicIds)
            opening += relic switch
            {
                Beta110FastRelicCatalog.ArcaneScroll => 2d * c.CharacterRewardPool.Rare.Length,
                Beta110FastRelicCatalog.HeftyTablet => 6d * c.CharacterRewardPool.Rare.Length,
                Beta110FastRelicCatalog.LeadPaperweight => 4d * c.ColorlessRewardPool.TotalCount,
                Beta110FastRelicCatalog.LostCoffer => 6d * c.CharacterRewardPool.TotalCount + 2d * c.PotionPool.TotalCount,
                Beta110FastRelicCatalog.ScrollBoxes => 6d * c.CharacterRewardPool.Common.Length + 4d * c.CharacterRewardPool.Uncommon.Length,
                Beta110FastRelicCatalog.MassiveScroll when plan.Meta[3] > 1 => 6d * c.MultiplayerRewardPool.TotalCount,
                Beta110FastRelicCatalog.Kaleidoscope when !replay.KaleidoscopeCountOnly => 4d * c.OtherCharacterPools.Sum(pool => pool.TotalCount),
                _ => 0
            };
        return new(scans + Math.Max(1, replay.RouteCount) * opening, included);
    }

    private static (int Horizon, int Routes, int Comparisons, int Assignment, int ExtraGroups, int Prefix) Work(CombatRewardReplay replay)
    {
        var p = replay.Plan;
        return (Math.Max(1, p.MaximumBattleOrdinal), Math.Max(1, replay.RouteCount),
            p.Predicates.Sum(row => row.CardAny.Length + row.CardAll.Length + row.CardBan.Length +
                row.PotionAny.Length + row.PotionAll.Length + row.PotionBan.Length + 1),
            p.CardAssignmentTargets.Length * p.CardAssignmentWindow +
                p.PotionAssignmentTargets.Length * p.PotionAssignmentWindow,
            p.ExplicitContext.AdditionalCardRewardCount,
            Math.Max(0, replay.PrecedingNicheDraws ?? 0) + (p.OpeningConsumption.HasReplay ? 1 : 0));
    }

    internal static FamilyPhysicalQuote? Gpu(CombatRewardReplay replay, CombatRewardGpuPlan plan, FamilyPhysicalQuoteRequest g)
    {
        var w = Work(replay);
        var p = replay.Plan;
        if (g.CompactInput && g.PrivateInput && g.MeanInputPopulation >= 1 << 20 &&
            plan.NumericalVariant == GpuNumericalVariant.NativeFloat64 && plan.HasPlainPotionAssignmentBody &&
            !replay.IsMultiplayer && w.Routes == 1 && p.ExplicitContext.IsEmpty && replay.PrecedingNicheDraws == 0 &&
            w.Horizon is 3 or 4 && p.PotionAssignmentWindow == w.Horizon && replay.Catalog.CombatRewardPotionPool.HasAtLeastPerRarity(16) &&
            p.PotionAssignmentTargets.Length == w.Horizon && p.PotionAssignmentRequirements.All(
                requirement => (CombatPotionSlotRequirement)requirement == CombatPotionSlotRequirement.DropSpecific) &&
            p.Predicates.Length == w.Horizon && p.Predicates.All(row => row.IsAnyBattle && !row.HasGoldPredicate &&
                row.PotionAny.Length == 1 && row.PotionAll.Length == 0 && row.PotionBan.Length == 0))
        {
            // Each battle has to advance the assignment. Most inputs stop at
            // the first battle, which compares its potion to every requested slot.
            return FamilyCoarsePricing.Gpu("C.CombatReward", "C.ResidentFullPotionAssignment", .10 + .15 * w.Horizon,
                CombatRewardGpuExecutor.Capacity, g, $"C.ResidentFullPotionAssignment.20261209;Slots={w.Horizon};OneRoute;NoObservedCards;FullWindowFeasibility;BulkPrivateInput", 120);
        }
        var pools = DescribePoolWork(replay, plan);
        // Existing HotLoop H1=.8/H3=1.0 and Generic H1/H2/H3=4.5/7.2/11.8
        // (two routes, shared root=1.6). Extend generation, not target identities.
        double route = w.Horizon switch { 1 => (4.5 - 1.6) / 2, 2 => (7.2 - 1.6) / 2,
            3 => (11.8 - 1.6) / 2, _ => (11.8 - 1.6) / 2 * w.Horizon / 3 };
        double ns = plan.UsesHotLoop ? .8 + .1 * (w.Horizon - 1) : 1.6 + w.Routes * route;
        ns += .04 * Math.Max(0, w.Comparisons - w.Horizon) + .04 * w.Assignment +
            .15 * w.Prefix + .5 * w.ExtraGroups * w.Horizon * w.Routes;
        // Small reusable scan term, not a newly measured curve. Preserve the
        // existing anchors and avoid adding their reference-pool work twice.
        ns += .0025 * (pools.ScanEntries - pools.AnchorScanEntries);
        // Reuse the existing per-entry work coefficient as a coarse shuffle
        // envelope, never a measurement of the new opening body.
        int openingDraws = replay.ConservativelyKeeps ? 0 : replay.ObservedOpening?.BagShuffleDrawBound ?? 0;
        int validationEntries = replay.ConservativelyKeeps ? 0 : replay.ObservedOpening?.BagValidationEntries ?? 0;
        ns += .0025 * w.Routes * (openingDraws + validationEntries);
        if (replay.UsesNeutralWitness) ns += .15 * CombatRewardNeutralWitness.MaximumIdentityDraws;
        return FamilyCoarsePricing.Gpu("C.CombatReward", (plan.UsesHotLoop ? "C.HotLoop" : "C.Generic") +
            (replay.UsesNeutralWitness ? CombatRewardNeutralWitness.Revision : ""),
            ns, CombatRewardGpuExecutor.Capacity, g,
            $"C.NeutralHorizonAndGenericStreamingAnchors;H={w.Horizon};Routes={w.Routes};" +
            $"Comparisons={w.Comparisons};Assignment={w.Assignment};ExtraGroups={w.ExtraGroups};Prefix={w.Prefix};" +
            $"PoolScanEntries={pools.ScanEntries};AnchorPoolScanEntries={pools.AnchorScanEntries};PoolScanEnvelopeDelta;DirectOrdinaryCardRanks={plan.UsesGenericDirectCardPool};" +
            (replay.UsesObservedOpening ? $"ObservedOpeningShuffleDraws={openingDraws};BagShuffleDrawBound;BagValidationEntries={validationEntries};ObservedOpeningNotMeasured;" : "") +
            (replay.UsesNeutralWitness ? $"RealNeutralWitnessIdentityDrawEnvelope={CombatRewardNeutralWitness.MaximumIdentityDraws};OnFailureReachNotMeasured;NewBodyNotMeasured;" : "") +
            "NoTargetOrUnusedPoolKey;FullGenerationEnvelope;NoEarlyRejectDiscount", 120);
    }

    // If each battle must supply a distinct specific-potion slot, all past battles
    // on a surviving history dropped a potion. Pity and the remaining multiset
    // therefore determine the work for the next battle without using card odds.
    internal static (double Entered, double CardGroups)? PotionAssignmentWork(CombatRewardReplay replay)
    {
        var p = replay.Plan;
        var targets = p.PotionAssignmentTargets;
        if (!replay.UsesCpuAssignmentEarly || replay.ConservativelyKeeps || replay.UsesObservedOpening ||
            replay.UsesNeutralWitness || replay.RouteCount != 1 || targets.Length is < 1 or > 6 ||
            targets.Length != p.PotionAssignmentWindow || targets.Length != p.MaximumBattleOrdinal ||
            p.PotionAssignmentRequirements.Any(r => (CombatPotionSlotRequirement)r != CombatPotionSlotRequirement.DropSpecific) ||
            p.ExplicitContext.AdditionalCardRewardCount != 0 ||
            (p.ExplicitContext.InfluenceFlags & ~Beta110CombatRewardFastStage.OrdinaryThreeCardFlags) != 0) return null;

        var pool = replay.Catalog.CombatRewardPotionPool;
        targets = targets.Order().ToArray();
        var weights = targets.Select(id => .65 * pool.Common.Count(x => x == id) / pool.Common.Length +
            .25 * pool.Uncommon.Count(x => x == id) / pool.Uncommon.Length + .10 * pool.Rare.Count(x => x == id) / pool.Rare.Length).ToArray();
        var reach = new double[1 << targets.Length];
        reach[0] = 1;
        double entered = 0, groups = 0;
        bool forced = (p.ExplicitContext.InfluenceFlags & Beta110CombatRewardInfluenceFlags.ForcePotionReward) != 0;
        Span<double> dropByBattle = stackalloc double[targets.Length];
        float odds = .4f;
        for (int i = 0; i < targets.Length; i++, odds -= .1f)
            dropByBattle[i] = forced ? 1 : Math.Clamp(odds, 0, 1);
        for (int filled = 0; filled < reach.Length - 1; filled++)
        {
            entered += reach[filled];
            double drop = dropByBattle[System.Numerics.BitOperations.PopCount((uint)filled)];
            for (int i = 0; i < targets.Length; i++)
            {
                if ((filled & (1 << i)) != 0) continue;
                // Assign each identity to its first remaining copy. Duplicate
                // targets represent capacity, not disjoint random outcomes.
                if (i > 0 && targets[i - 1] == targets[i] && (filled & (1 << (i - 1))) == 0) continue;
                double pass = reach[filled] * drop * weights[i];
                reach[filled | (1 << i)] += pass;
                groups += pass;
            }
        }
        return (entered, groups);
    }

    internal static FamilyPhysicalQuote? Cpu(CombatRewardReplay replay, int workers, FamilyPhysicalQuoteRequest g,
        bool potionPrefix = false, int capacity = 65536)
    {
        var w = Work(replay);
        double ns;
        if (replay.ConservativelyKeeps) ns = 30;
        else if (potionPrefix)
        {
            int first = replay.Plan.Predicates.Select(p => (int)p.BattleOrdinal).DefaultIfEmpty(1).Min();
            bool identities = replay.Plan.Predicates.Any(p => p.HasPotionIdentityPredicate);
            // Specific first-battle=60, prior full battles=330; scalar H2/H3
            // slow-side anchors are190/360. Retain pity work without a target grid.
            ns = identities ? 60 + 330 * Math.Max(0, first - 1) : 60 + 150 * (w.Horizon - 1);
        }
        else if (replay.CpuPotionAssignmentWork is { } potions)
            ns = 60 + 60 * potions.Entered + (w.Horizon > 3 ? 850 : 505) * potions.CardGroups +
                8 * (Math.Max(0, w.Comparisons - w.Horizon) + w.Assignment) * potions.Entered / w.Horizon + 18 * w.Prefix;
        else ns = 60 + (w.Horizon > 3 ? 850 : 505) * w.Horizon * w.Routes * (1 + w.ExtraGroups) +
            8 * Math.Max(0, w.Comparisons - w.Horizon) + 8 * w.Assignment + 18 * w.Prefix;
        if (g.CompactInput) ns += 17; // Existing compact root-decoding envelope.
        int openingDraws = replay.ConservativelyKeeps ? 0 : replay.ObservedOpening?.BagShuffleDrawBound ?? 0;
        ns += 8 * w.Routes * openingDraws;
        if (replay.UsesOfferedMenu) ns += 8 * (CombatRewardNeutralWitness.MaximumIdentityDraws +
            w.Routes * (replay.ObservedOpening!.BonesIds.Length + 2 * 18));
        if (replay.UsesNeutralWitness) ns += 8 * CombatRewardNeutralWitness.MaximumIdentityDraws;
        string workBasis = !potionPrefix && replay.CpuPotionAssignmentWork is { } work
            ? FormattableString.Invariant($"SpecificPotionAssignment;ExpectedBattlesEntered={work.Entered:G9};ExpectedCardGroups={work.CardGroups:G9};CapturedRarityAndPoolPositions;IndependentDrawApproximation;OtherPredicateSavingsExcluded")
            : "FullGenerationEnvelope";
        return FamilyCoarsePricing.Cpu("C.CombatReward", (potionPrefix ? "C.PotionPrefix" : "C.FullReward") + (replay.UsesOfferedMenu ? ".OfferedMenu" : "") +
            (replay.UsesNeutralWitness ? CombatRewardNeutralWitness.Revision : ""),
            ns, workers, g, $"C.CpuHorizon505AndH4To6_850;PotionPrefix60_330_360;" +
            $"H={w.Horizon};Routes={w.Routes};Comparisons={w.Comparisons};Assignment={w.Assignment};" +
            $"Prefix={w.Prefix};" + (replay.UsesObservedOpening ? $"ObservedOpeningShuffleDraws={openingDraws};BagShuffleDrawBound;ObservedOpeningNotMeasured;" : "") +
            (replay.UsesNeutralWitness ? $"RealNeutralWitnessIdentityDrawEnvelope={CombatRewardNeutralWitness.MaximumIdentityDraws};OnFailureReachNotMeasured;NewBodyNotMeasured;" : "") +
            (replay.UsesOfferedMenu ? "CompleteMenuFourRouteEnvelope;UnmeasuredOpeningAndImpactMix;" : "") +
            "NoTargetOrPoolFingerprintKey;" + workBasis, capacity);
    }
}
