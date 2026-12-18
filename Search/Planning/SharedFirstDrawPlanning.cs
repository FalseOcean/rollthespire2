using System.Globalization;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
    // Move only the selected first-draw obligations. Every other body keeps its
    // relative order, CPU/GPU realization and public/private boundary.
    private static (FamilyExecutionPlan Plan, NeowEventFirstDrawGate.OrderedFusion? Entry)? PriceSharedFirstDrawEntries(
        PreparedSearch request, FamilyExecutionPlan incumbent, NeowEventFirstDrawGate.OrderedFusion? prepared, bool allowPartial)
    {
        var order = incumbent.OrderedFamilies.ToArray();
        int count = order.TakeWhile(AutomaticPrivateSerialInvocation.CanBindWholeFamily).Count();
        if (!BindsPrivatePrefix(order, count, allowPartial) || count < 4) return null;
        var prefix = order[..count];
        if (!prefix.Any(f => f.FamilyId == CombatRewardFamily.Id) ||
            prefix.FirstOrDefault(f => f.FamilyId == "N.Neow") is not { } n ||
            prefix.FirstOrDefault(f => f.FamilyId == EventResultFamily.Id && f.FirstDraw is not null) is not { } e ||
            prefix.FirstOrDefault(f => f.FamilyId == VariantOpeningFamily.Id && f.FirstDraw is not null) is not { } v)
            return null;

        int window = ResolveExecutionWindowSize(request, order);
        long rootPopulation = Math.Min(window, request.ScanCount);
        int quoteTile = (int)Math.Min(PrivateOrdinalBuffer.Capacity, rootPopulation);
        if (rootPopulation <= SmallCandidateExactPolicy.MaximumCandidates) return null;
        var costs = GpuCostCalibration.Capture();
        var evidence = new List<string>();
        bool earlyExact = incumbent.AllowSmallCandidateExact && !request.RunOptions.SkipExactValidation;
        bool allowCpuTail = earlyExact && count == order.Length && request.Model.Authority.PlayersCount == 1;
        double bestSavings = 0;
        NeowEventFirstDrawGate.OrderedFusion? best = null;
        FilterBodyDescription[]? bestOrder = null;
        var pairOrder = new[] { n, e }.Concat(prefix.Where(f => !ReferenceEquals(f, n) && !ReferenceEquals(f, e))).ToArray();
        var tripleOrder = new[] { n, e, v }.Concat(prefix.Where(f => !ReferenceEquals(f, n) && !ReferenceEquals(f, e) && !ReferenceEquals(f, v))).ToArray();
        var pair = prepared ?? NeowEventFirstDrawGate.TryFusePrefix(request.Model, pairOrder);
        if (pair is null) return null;
        var triple = NeowEventFirstDrawGate.TryPrepareVariant(request.Model, tripleOrder,
            compareStandalone: false);
        int neowIndex = Array.IndexOf(prefix, n);
        var originalFusion = NeowEventFirstDrawGate.TryFuseOrdered(request.Model, prefix[neowIndex..], pair, neowIndex != 0, triple);
        FilterBodyDescription[] original = originalFusion is null ? prefix :
            [..prefix[..neowIndex], originalFusion.Body, ..prefix[(neowIndex + originalFusion.FamilyCount)..]];
        Consider(pair, pairOrder);
        // Compare the standalone variant before/after the first remaining filter.
        // For example, EVCN can now price [NE]->C->V as well as [NE]->V->C.
        if (pairOrder.Length >= 4 && ReferenceEquals(pairOrder[2], v))
            Consider(pair, [n, e, pairOrder[3], v, ..pairOrder[4..]]);

        Consider(triple, tripleOrder);
        if (evidence.Count == 0) return null;
        var plan = bestOrder is null ? incumbent :
            FamilyPlanner.InOrder([..bestOrder, ..order[count..]], resolveInputReferences: true) with {
                SelectionPolicyId = incumbent.SelectionPolicyId,
                AllowSmallCandidateExact = incumbent.AllowSmallCandidateExact, RankingAuthority = incumbent.RankingAuthority
            };
        return (plan with { EstimatedTerminalSurvival = plan.Stages.All(s => s.Survival.HasValue)
                ? plan.Stages.Aggregate(1d, (p, s) => p * s.Survival!.Value) : null,
            DecisionEvidence = [..incumbent.DecisionEvidence, ..evidence,
                "SharedFirstDrawWinner=" + (best is null ? "ExistingOrder" : string.Join('+', best.Body.Coverage))]
        }, best ?? originalFusion);

        void Consider(NeowEventFirstDrawGate.OrderedFusion? entry, FilterBodyDescription[] logical)
        {
            if (entry is null || !RetainsPrerequisites(logical) || ResolveExecutionWindowSize(request, [..logical, ..order[count..]]) != window) return;
            FilterBodyDescription[] proposed = [entry.Body, ..logical[entry.FamilyCount..]];
            int a = original.Length, b = proposed.Length;
            while (a > 0 && b > 0 && original[a - 1].PhysicalRevision == proposed[b - 1].PhysicalRevision &&
                original[a - 1].Coverage.SequenceEqual(proposed[b - 1].Coverage))
            {
                a--;
                b--;
            }
            if (a == 0 || b == 0) return;
            var before = Price(original, a, incumbentLowerBound: true);
            var after = Price(proposed, b, incumbentLowerBound: false);
            string shape = string.Concat(logical.Select(f => f.FamilyId[0])) + "/" + string.Join('+', entry.Body.Coverage);
            if (before is null || after is null)
            {
                evidence.Add("SharedFirstDrawUnpriced=" + shape);
                return;
            }
            // An earlier handoff can send additional work to whole-query Exact.
            // Its CPU time is not priced here; never buy savings by deferring it.
            bool moreExact = after.Value.EarlyCandidates > before.Value.EarlyCandidates;
            double savings = before.Value.Nanoseconds - after.Value.Nanoseconds;
            evidence.Add(string.Create(CultureInfo.InvariantCulture,
                $"SharedFirstDrawAlternative={shape};incumbentLowerNsPerRoot={before.Value.Nanoseconds:G7};candidateNsPerRoot={after.Value.Nanoseconds:G7};rootWindow={rootPopulation};quoteTile={quoteTile};earlierExactPopulationIncreased={moreExact};ComputationOnly"));
            if (moreExact || savings <= bestSavings) return;
            bestSavings = savings;
            best = entry;
            bestOrder = logical;
        }

        static bool RetainsPrerequisites(FilterBodyDescription[] logical)
        {
            var passed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var family in logical)
            {
                if (family.RequiredPassedCoverage is { } required && !required.SetEquals(passed)) return false;
                passed.UnionWith(family.Coverage);
            }
            return true;
        }

        (double Nanoseconds, double EarlyCandidates)? Price(FilterBodyDescription[] physical, int through, bool incumbentLowerBound)
        {
            double reach = 1, total = 0;
            bool cpuTail = false;
            var passed = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < through; i++)
            {
                var body = physical[i];
                double population = rootPopulation * reach;
                if (!cpuTail && earlyExact && population <= SmallCandidateExactPolicy.MaximumCandidates)
                    return (total, population);
                var geometry = new FamilyPhysicalQuoteRequest(i > 0, i < physical.Length - 1,
                    quoteTile * reach, PrivateInput: i > 0);
                // Once the remaining obligations move to a CPU loop, it finishes
                // all of them, including those below the eight-candidate cutoff.
                if (allowCpuTail && !cpuTail)
                    cpuTail = SmallCandidateExactPolicy.EstimateCpuTail(prefix, physical, i, population);
                double ns;
                if (cpuTail)
                {
                    if (SmallCandidateExactPolicy.CpuNanoseconds(prefix, body.Coverage, population)
                        is not double cpuNs) return null;
                    ns = cpuNs;
                }
                else
                {
                    var quote = FamilyPhysicalQuote.Computation(body, geometry, costs, passed);
                    if (quote is null || !double.IsFinite(quote.NanosecondsPerInput)) return null;
                    ns = quote.NanosecondsPerInput;
                }
                if (i == 0 && geometry.PrivateOutput && e.FirstDraw!.AcceptedRanks.Intervals.Count == 1)
                {
                    // Published E transform-interval body, 34.36B roots on 4060:
                    // two draws cost .065/.066 ns per input. Compare one draw using
                    // the older .10 ns arithmetic allowance, including its dense entry.
                    if (ReferenceEquals(body, e) && e.FirstDraw.UsesStandaloneTransformInterval)
                        ns = Math.Min(ns, NeowWorkEstimate.DirectGpuDrawNanoseconds * costs.GlobalRatio);
                    // Prior single-positive tracker at a full private-output window
                    // timed .413/.423 alone and .422/.429 with an event interval.
                    // The rounded .43 includes sync and is only a coarse upper reference.
                    const double trackedNs = .43;
                    if (ReferenceEquals(body, n) && pair.TracksPositive)
                        ns = Math.Min(ns, trackedNs * costs.GlobalRatio);
                    // Staged Bones already quotes its actual checkpoint and retained pair work.
                    if (body.DenseGpuCheckpointBytesAtBaseWindow == 0 &&
                        (ReferenceEquals(body, pair.Body) || ReferenceEquals(body, triple?.Body)))
                    {
                        if (FamilyPhysicalQuote.Computation(n, geometry, costs, passed) is not { } nQuote ||
                            n.Survival.SurvivalProbability is not double nPass) return null;
                        // A direct single-interval N including decoding and emission
                        // measured .034 to .040 ns. The shared draw only adds arithmetic.
                        double drawNs = NeowWorkEstimate.DenseDirectDrawNanoseconds * costs.GlobalRatio;
                        ns = pair.TracksPositive ? trackedNs * costs.GlobalRatio :
                            nQuote.NanosecondsPerInput + (1 - Math.Pow(1 - nPass, 32)) * drawNs;
                        if (ReferenceEquals(body, triple?.Body))
                        {
                            if (pair.Body.Survival.SurvivalProbability is not double pairPass) return null;
                            double variantNs = v.FirstDraw!.AcceptedRanks.Intervals.Count == 1 ? drawNs :
                                NeowWorkEstimate.DirectGpuDrawNanoseconds * costs.GlobalRatio;
                            ns += (1 - Math.Pow(1 - pairPass, 32)) * variantNs;
                        }
                    }
                }
                total += reach * ns;
                if (i + 1 == through) break;
                if (body.ResolveSurvival(passed).SurvivalProbability is not double survival ||
                    !double.IsFinite(survival) || survival is < 0 or > 1)
                {
                    // The incumbent gets all its remaining work free. A proposed
                    // entry needs a known population for every stage we charge.
                    if (incumbentLowerBound) return (total, 0);
                    return null;
                }
                reach *= survival;
                passed.UnionWith(body.Coverage);
            }
            return (total, 0);
        }
    }
}
