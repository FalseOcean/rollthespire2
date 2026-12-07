using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class MerchantShopColorlessWorkEstimate
{
    internal static FamilyPhysicalQuote? QuoteCpuPrepared(MerchantShopColorlessCpuPlan.PreparedWork work,
        FamilyPhysicalQuoteRequest geometry, int workers, bool singlePlayer)
    {
        double ns = 40 + .85 * work.Calls + 4 * work.Observations + 1.5 * work.Probes;
        string basis = FormattableString.Invariant(
            $"S.PreparedCpuObservations.20261207.v1;Calls={work.Calls:G9};Observations={work.Observations:G9};Probes={work.Probes:G9};NoObservedSurvival") +
            (work.FullUnorderedWork ? ";MultiRowUnorderedReachUpperBound" : ";PoolMultiplicityPrefixReach");
        if (singlePlayer && work.FixedPositionsOnly && !geometry.CompactInput && work.Calls is >= 35 and <= 206 &&
            FamilyPhysicalQuote.AdmittedRequest(geometry) && workers is >= 1 and <= 32)
            return QuoteCpuDenseFixed(work, geometry, workers, ns, basis);
        return FamilyCoarsePricing.Cpu(MerchantShopColorlessFamily.Id, "S.PreparedObservations", ns, workers, geometry,
            basis + ";ExistingCpuCoefficients");
    }

    private static FamilyPhysicalQuote? QuoteCpuDenseFixed(MerchantShopColorlessCpuPlan.PreparedWork work,
        FamilyPhysicalQuoteRequest geometry, int workers, double coarseSingleNs, string basis)
    {
        // Rounded complete CPU FilterAsync slopes from 65,536-root windows.
        // Interpolate first/fifth absolute calls; the rare draw is three calls
        // later. Extra observed slots/probes use the existing coarse work term.
        double position = (work.Calls - 35) / (203 - 35);
        double extra = 4 * Math.Max(0, work.Observations - 1) + 1.5 * Math.Max(0, work.Probes - 1);
        double anchorSingleNs = 66 + (240 - 66) * position + extra;
        double parallelNs = 7.5 + (20.5 - 7.5) * position;
        double inputs = Math.Min(geometry.MeanInputPopulation, MerchantShopColorlessFamily.CpuWindowCapacity);
        int partitions = Math.Min(workers, Math.Max(1, (int)(inputs / MerchantShopColorlessFamily.CpuMinimumPartitionInputs)));
        double coarseRatio = FamilyCanonicalMeasuredCost.CpuWorkerRatio(MerchantShopColorlessFamily.Id, partitions, false).Ratio;
        double fraction = partitions >= 16 ? 1 : 0;
        if (partitions is > 1 and < 16)
        {
            double lastRatio = FamilyCanonicalMeasuredCost.CpuWorkerRatio(MerchantShopColorlessFamily.Id, 16, false).Ratio;
            if (lastRatio < 1) fraction = Math.Clamp((1 - coarseRatio) / (1 - lastRatio), 0, 1);
        }
        double anchorRatio = 1 + (parallelNs / (anchorSingleNs - extra) - 1) * fraction;
        // The measured window already includes CPU dispatch. Smaller windows
        // blend with the earlier conservative quote, at their reachable workers.
        double weight = inputs / MerchantShopColorlessFamily.CpuWindowCapacity;
        double singleNs = (1 - weight) * coarseSingleNs + weight * anchorSingleNs;
        double workerRatio = ((1 - weight) * coarseSingleNs * coarseRatio +
            weight * anchorSingleNs * anchorRatio) / singleNs;
        return FamilyCoarsePricing.Cpu(MerchantShopColorlessFamily.Id, "S.PreparedDenseFixed", singleNs, workers, geometry,
            basis + FormattableString.Invariant($";DenseFixedCpu20261207;Calls35..203;P1=66..240;P16=7.5..20.5;ReferenceWindowWeight={weight:G9};EstimatedPartitions={partitions};") +
            "FirstAndFifthShopWindow65536;ExtraObservationUsesCoarseCpuTerm;OrdinaryRareDrawPlus3",
            measuredWorkerScale: (workerRatio, "WorkerScale=ShopDenseFixedP1P16Anchors;SameFamilyHistoricalInterpolation;Above16Capped"));
    }

    internal static FamilyPhysicalQuote? Quote(MerchantShopColorlessPreparation request,
        MerchantShopColorlessCompactionDecision decision, FamilyExpectedFilteringCostProjection expected,
        FamilyPhysicalQuoteRequest geometry, bool cpu, int workers = 1, bool compiledMatcher = true)
    {
        var e = request.Evaluation;
        int horizon = e.MerchantColorlessConditions.Select(c => c.MerchantOrdinal)
            .Concat(e.MerchantColorlessSequenceConditions.Select(c => c.Count)).DefaultIfEmpty(0).Max();
        double calls = horizon * request.Authority.Calls.Total;
        double observations = horizon * 2d;
        double probes = e.MerchantColorlessConditions.Count + e.MerchantColorlessSequenceConditions.Sum(c =>
            c.OrderMode == CombatRewardSequenceOrderMode.Ordered ? (double)c.Count : c.Count * (double)c.Slots.Count(k => k.HasValue));
        double visits = horizon;
        if (expected.IsResolved)
        {
            calls = expected.Segments.Where(s => s.Operation is FamilyAnalyticalOperation.RngAdvance or FamilyAnalyticalOperation.HistoricalNextInt).Sum(s => s.ExpectedContribution);
            observations = expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.ObservationWrite).Sum(s => s.ExpectedContribution);
            probes = expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.PredicateProbe).Sum(s => s.ExpectedContribution);
            visits = expected.Segments.Where(s => s.Operation == FamilyAnalyticalOperation.RngAdvance && s.Name.StartsWith("S.MerchantReplay[", StringComparison.Ordinal))
                .Sum(s => 1 - Math.Pow(1 - s.ReachProbability, 32));
        }
        bool stable = !geometry.CompactInput && !geometry.PrivateInput && !geometry.PrivateOutput &&
            decision.Path == MerchantShopColorlessCompactionPath.StableOrderedCompaction;
        double ns = cpu ? 40 + .85 * calls + 4 * observations + 1.5 * probes :
            .1 + .12 * visits + (geometry.CompactInput ? .3 : 0) + (stable ? .06 : 0) + .003 * probes;
        if (!compiledMatcher) ns *= 4;
        string basis = FormattableString.Invariant($"S.FamilyCostClosure.20260913;Calls={calls:G9};Observations={observations:G9};Probes={probes:G9};GroupVisits32={visits:G9};Horizon={horizon};RuntimePoolMembershipViaExistingProjection;SharedMerchantTraversal;CompiledMatcher={compiledMatcher};NoObservedSurvival;NoFixedPoolCountAdmission");
        if (cpu) return FamilyCoarsePricing.Cpu("S.MerchantShopColorless", e.MerchantColorlessSequenceConditions.Count == 0 ? "S.Slots" : "S.Sequences", ns, workers, geometry, basis);
        int capacity = !geometry.PrivateInput && !geometry.PrivateOutput ? MerchantShopColorlessGpuExecutor.SurvivorCapacity : MerchantShopColorlessGpuExecutor.Capacity;
        return FamilyCoarsePricing.Gpu("S.MerchantShopColorless", stable ? "S.Stable" : "S.Atomic", ns, capacity, geometry, basis,
            100, geometry.PrivateOutput ? 4 : 8, stable);
    }
}
