namespace RolltheSpire2.Search.FamilyExecution;

internal static class WorldWorkEstimate
{
    private static (bool Variant, double Work, int Comparisons) Work(WorldFamilyReplay replay, WorldFamilyGpuPlan? gpu = null)
    {
        var p = replay.Plan;
        if (p.MaxRequiredAct == 0)
            return (true, p.ActSelectionGroups.Count(g => g.EligibleActIds.Length > 1), p.PredicateCount);
        double work = (p.UsesChildShuffle ? replay.BucketLengths.Length : replay.BucketLengths.Sum(n => Math.Max(0, (double)n - 1))) +
            (gpu?.UsesSharedAncientCountOnly == true ? 0 : Math.Max(0, p.SharedAncients.Length - 1)) + (p.UsesChildShuffle ? 5 : 0);
        double entryReach = 1;
        // One selected variant per Act, not the sum of every possible variant.
        var acts = p.Acts.Select((act, index) => (Act: act, Prefix: p.FamilyEventPrefixes?[index], Index: index));
        foreach (var group in acts.Where(item => item.Act.Act <= p.MaxRequiredAct)
                     .GroupBy(item => item.Act.Act).OrderBy(group => group.Key))
        {
            double nextReach = 0;
            double actWork = 0;
            foreach (var (a, prefix, index) in group)
            {
                // Materialized predicates shuffle candidates; other observations
                // still advance the same stream through the eligible event pool.
                int eventCount = a.HasEventPredicate ? a.EventCandidates.Length : a.EligibleEventCount;
                double events = p.UsesChildShuffle
                    ? a.HasEventPredicate ? 5 + Math.Max(0, eventCount - 1) : 1
                    : Math.Max(0, eventCount - 1);
                bool stopsAtEvents = a.Act == p.MaxRequiredAct && !p.RequiresSecondBoss &&
                    !a.HasBossPredicate && !a.HasAncientIdentityPredicate && !a.HasEncounterPredicate;
                // A prepared CPU bitset needs no per-seed bag initialization.
                // The conflict term remains a rough allowance for retry draws.
                int bagEntries = gpu is null && replay.UsesCompactEncounterReplay(index) ? 0 :
                    a.WeakEncounters.Length + a.RegularEncounters.Length + a.EliteEncounters.Length;
                double queues = stopsAtEvents ? 0 : a.WeakEncounterSlots + a.RegularEncounterSlots + a.EliteEncounterSlots +
                    bagEntries + .25 * a.EncounterConflictSourceOrdinals.Length;
                if (a.HasEncounterPredicate && a.Act == p.MaxRequiredAct && !p.RequiresSecondBoss && !a.HasBossPredicate && !a.HasAncientPredicate)
                {
                    int Horizon(Contracts.EncounterQueueKind kind) => a.EncounterPredicates.Where(c => c.Kind == kind).Select(c => c.RangeValue).DefaultIfEmpty(0).Max();
                    int weak = Horizon(Contracts.EncounterQueueKind.Weak), strong = Horizon(Contracts.EncounterQueueKind.Strong), elite = Horizon(Contracts.EncounterQueueKind.Elite);
                    if (elite > 0 || a.EncounterDiscoveryMode != 0 && weak + strong > 0) { weak = a.WeakEncounterSlots; strong = a.RegularEncounterSlots; }
                    else if (strong > 0) weak = a.WeakEncounterSlots;
                    if (a.EncounterDiscoveryMode != 0 && elite > 0) elite = a.EliteEncounterSlots;
                    queues = weak + strong + elite + (weak > 0 ? a.WeakEncounters.Length : 0) +
                        (strong > 0 ? a.RegularEncounters.Length : 0) + (elite > 0 ? a.EliteEncounters.Length : 0) + .25 * a.EncounterConflictSourceOrdinals.Length;
                }
                // Only packed event predicates are priced as early gates. A generic
                // variant keeps full reach. The union bound also holds for
                // correlated lanes and successive acts.
                double? eventPass = gpu is null ? prefix?.PassBound : gpu.PackedEventPassBound(a);
                int lanes = gpu is null ? 1 : 32;
                double queueReach = Math.Min(entryReach, Math.Min(1, lanes * (eventPass ?? 1)));
                nextReach = Math.Max(nextReach, queueReach);
                if (eventPass == 0) events = 5; // Fork and restore; neither shuffle nor queue runs.
                actWork = Math.Max(actWork, entryReach * events + queueReach * queues);
            }
            work += actWork;
            entryReach = nextReach;
        }
        return (false, work, p.PredicateCount);
    }

    internal static FamilyPhysicalQuote? Gpu(WorldFamilyReplay replay, WorldFamilyGpuPlan plan, FamilyPhysicalQuoteRequest g)
    {
        var w = Work(replay, plan);
        double ns = w.Variant ? .62 + .08 * Math.Max(0, w.Work - 1) : 1.6 + .025 * w.Work + .04 * w.Comparisons;
        return FamilyCoarsePricing.Gpu("W.World", w.Variant ? "W.VariantChoice" : "W.ProgressionQueues",
            ns, checked(plan.Capacity * plan.GroupingK), g,
            $"W.Variant_062AndProgression7To12nsEnvelopes;OwnedLoopWork={w.Work:G17};Comparisons={w.Comparisons};" +
            $"SharedAncientsCountOnly={plan.UsesSharedAncientCountOnly};PackedEventPrefixUses32LanePassBound;" +
            "ActualShuffleAndQueueLengths;OneVariantPerAct;EventStopPreserved;NoTargetOrScratchExactKey", 190);
    }

    internal static FamilyPhysicalQuote? Cpu(WorldFamilyReplay replay, int workers, FamilyPhysicalQuoteRequest g,
        int capacity = 65536)
    {
        var w = Work(replay);
        double ns = w.Variant ? 55 + 8 * Math.Max(0, w.Work - 1) : 80 + 8 * w.Work + 8 * w.Comparisons;
        if (g.CompactInput) ns += 17;
        return FamilyCoarsePricing.Cpu("W.World", w.Variant ? "W.VariantChoice" : "W.ProgressionQueues",
            ns, workers, g, $"W.CpuVariant55AndProgression2700_3750Envelopes;OwnedLoopWork={w.Work:G17};" +
            $"Comparisons={w.Comparisons};PackedEventPrefixUsesScalarPassBound;ActualShuffleAndQueueLengths;OneVariantPerAct;EventStopPreserved", capacity);
    }
}
