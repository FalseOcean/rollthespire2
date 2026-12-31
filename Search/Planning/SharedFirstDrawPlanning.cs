using System.Globalization;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
    // Move only the selected first-draw obligations. Every other body keeps its
    // relative order, CPU/GPU realization and public/private boundary.
    private static (FamilyExecutionPlan Plan, NeowSharedDraws.OrderedFusion? Entry)? PriceSharedFirstDrawEntries(
        PreparedSearch request, FamilyExecutionPlan incumbent, bool allowPartial)
    {
        var order = incumbent.OrderedFamilies.ToArray();
        int count = order.TakeWhile(AutomaticPrivateSerialInvocation.CanBindWholeFamily).Count();
        if (!BindsPrivatePrefix(order, count, allowPartial)) return null;
        var prefix = order[..count];
        if (prefix.FirstOrDefault(f => f.NeowFirstDrawSource is not null) is not { } n ||
            !prefix.Any(f => FamilyFirstDraw.CanFollow(request.CandidateSource, n, f))) return null;

        int window = ResolveExecutionWindowSize(request, order);
        long rootPopulation = Math.Min(window, request.ScanCount);
        int quoteTile = (int)Math.Min(PrivateOrdinalBuffer.Capacity, rootPopulation);
        if (rootPopulation <= SmallCandidateExactPolicy.MaximumCandidates) return null;
        var costs = GpuCostCalibration.Capture();
        var evidence = new List<string>();
        bool earlyExact = incumbent.AllowSmallCandidateExact && !request.RunOptions.SkipExactValidation;
        bool allowCpuTail = earlyExact && count == order.Length && request.Model.Authority.PlayersCount == 1;
        double bestSavings = 0;
        NeowSharedDraws.OrderedFusion? best = null;
        FilterBodyDescription[]? bestOrder = null;
        var triedSeparate = new HashSet<string>(StringComparer.Ordinal);
        var original = AutomaticPrivateSerialInvocation.WithSharedDraws(request.Model, request.CandidateSource, prefix, null, out _);
        // An authored order fixes the logical sequence, not the number
        // of dispatches. Compare adjacent draws on the same terms as Auto.
        bool fixedOrder = request.RunOptions.ManualFamilyOrder is { Count: > 0 };
        int position = Array.IndexOf(prefix, n);
        if (position > 0 && position + 1 < count)
            Consider(NeowSharedDraws.TryPrepare(request.Model, n, prefix[position + 1], position + 2 < count, true), prefix);
        foreach (var draw in prefix)
        {
            if (draw.FirstDraw is null || fixedOrder && (position != 0 || draw != prefix[1])) continue;
            var rest = prefix.Where(f => !ReferenceEquals(f, n) && !ReferenceEquals(f, draw)).ToArray();
            var pair = NeowSharedDraws.TryPrepare(request.Model, n, draw, rest.Length != 0, false);
            if (pair is null) continue;
            Consider(pair, [n, draw, ..rest]);
            // The producer accepts a second header. Compare against leaving
            // that draw standalone, before or after the next operation.
            foreach (var other in rest)
            {
                if (other.FirstDraw is null || fixedOrder && other != rest[0]) continue;
                var tail = rest.Where(f => !ReferenceEquals(f, other)).ToArray();
                if (!fixedOrder && rest[0] == other && tail.Length > 0)
                    Consider(pair, [n, draw, tail[0], other, ..tail[1..]]);
                var triple = NeowSharedDraws.TryPrepare(request.Model, n, draw, tail.Length != 0, false, other);
                Consider(triple, [n, draw, other, ..tail]);
            }
        }
        if (evidence.Count == 0) return null;
        var plan = bestOrder is null || prefix.SequenceEqual(bestOrder) ? incumbent :
            FamilyPlanner.InOrder([..bestOrder, ..order[count..]], resolveInputReferences: true) with {
                SelectionPolicyId = incumbent.SelectionPolicyId,
                AllowSmallCandidateExact = incumbent.AllowSmallCandidateExact, RankingAuthority = incumbent.RankingAuthority
            };
        return (plan with { EstimatedTerminalSurvival = plan.Stages.All(s => s.Survival.HasValue)
                ? plan.Stages.Aggregate(1d, (p, s) => p * s.Survival!.Value) : null,
            DecisionEvidence = [..incumbent.DecisionEvidence, ..evidence,
                "SharedFirstDrawWinner=" + (best is not null ? string.Join('+', best.Body.Coverage) :
                    bestOrder is null ? "ExistingOrder" : "SeparateDraws")]
        }, best);

        void Consider(NeowSharedDraws.OrderedFusion? entry, FilterBodyDescription[] logical)
        {
            if (entry is null || !RetainsPrerequisites(logical) || ResolveExecutionWindowSize(request, [..logical, ..order[count..]]) != window) return;
            // A better order can win even if sharing makes that order
            // more expensive. Give its independent execution the same bid.
            if (!fixedOrder && !prefix.SequenceEqual(logical) &&
                triedSeparate.Add(string.Join('>', logical.Select(f => f.FamilyId))))
                Compare(logical, null);
            Compare(logical, entry);
        }

        void Compare(FilterBodyDescription[] logical, NeowSharedDraws.OrderedFusion? entry)
        {
            var proposed = AutomaticPrivateSerialInvocation.WithSharedDraws(request.Model, request.CandidateSource, logical, entry, out _);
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
            string shape = string.Concat(logical.Select(f => f.FamilyId[0])) + "/" +
                (entry is null ? "Separate" : string.Join('+', entry.Body.Coverage));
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
                // A single dense transform interval has a dedicated E
                // implementation. Do not overcharge its independent price.
                if (i == 0 && geometry.PrivateOutput && body.FirstDraw is { UsesStandaloneTransformInterval: true })
                    ns = Math.Min(ns, NeowWorkEstimate.DirectGpuDrawNanoseconds * costs.GlobalRatio);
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
                reach *= request.CandidateSource.Conditional(body.Coverage, survival, passed)!.Value;
                passed.UnionWith(body.Coverage);
            }
            return (total, 0);
        }
    }
}
