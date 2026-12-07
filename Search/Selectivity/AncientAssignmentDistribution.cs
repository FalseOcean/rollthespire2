using System.Numerics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Search.Selectivity;

// Act-local variants select the local Ancient pool. Shared Ancients are distributed
// once across Acts before either the identity or its parent-conditioned options are tested.
internal sealed class AncientAssignmentDistribution(
    int[] acts, ModelKey[] shared, IReadOnlyList<int>? referenceIds, bool referencesKnown,
    Beta109ActSelectionGroupSnapshot[] orderedGroups,
    Dictionary<int, (Beta109ActGenerationSnapshot Snapshot, double Weight)[]> localByAct)
{
    internal int SharedCount => shared.Length;
    internal sealed record Failure(string Code, string Explanation, IReadOnlyList<string> Requirements, int? Act = null);

    internal static AncientAssignmentDistribution? Capture(SearchSelectivityInput plan, int[] acts, out Failure? failure)
    {
        var generation = plan.Authority.WorldAuthority?.Beta109Generation;
        if (generation is null || !generation.ActSelectionAuthorityExact || !generation.SharedAncientCatalogExact ||
            !generation.AllSharedAncientCatalogExact || !generation.UnlockFactsExact || !generation.DirectSourceAudited ||
            (!generation.NoUnknownHooksOrModifiers && !plan.Authority.UsesBestEffortModel))
        {
            failure = new("AuthorityMissing", "Exact Ancient pricing requires captured unlock-filtered local and shared catalogs and Act-selection authority.",
                ["RuntimeEligibleAncientCatalog", "SharedAncientAssignment"]);
            return null;
        }

        var localByAct = new Dictionary<int, (Beta109ActGenerationSnapshot Snapshot, double Weight)[]>();
        foreach (int act in acts)
        {
            if (SearchSelectivityEstimator.TryResolveActAuthorityForSelectivity(generation, act, out var single, out _) && single is not null)
            {
                localByAct[act] = [(single, 1d)];
                continue;
            }
            var groups = generation.ActSelectionGroups.Where(g => g.Act == act).ToArray();
            if (groups.Length != 1 || !groups[0].EligibilityAndOrderExact || groups[0].EligibleActsInSourceOrder.Count == 0)
            {
                failure = new("ActVariantAuthorityMissing", $"Act {act} has no exact eligible variant group.", ["ActVariantPrior"], act);
                return null;
            }
            var priors = WorldProbabilityEstimator.ResolveVariantPriors(generation, groups[0]);
            if (priors.Count == 0)
            {
                failure = new("ActVariantAuthorityMissing", $"Act {act} variant priors are unavailable.", ["ActVariantPrior"], act);
                return null;
            }
            var variants = new List<(Beta109ActGenerationSnapshot, double)>(priors.Count);
            foreach (var (key, weight) in priors)
            {
                var snapshot = generation.OrderedActCatalog.FirstOrDefault(candidate => candidate.Act == act && candidate.ActKey == key);
                if (snapshot is not { HasExactGenerationInputs: true })
                {
                    failure = new("ActVariantCatalogMissing", $"Act {act} eligible variant {key.Serialized} lacks its pool.", ["ActVariantCatalog"], act);
                    return null;
                }
                variants.Add((snapshot, weight));
            }
            localByAct[act] = variants.ToArray();
        }
        var shared = generation.SharedAncients.ToArray();
        var orderedGroups = generation.ActSelectionGroups.OrderBy(group => group.Act).ToArray();
        failure = null;
        return new(acts, shared, generation.SharedAncientReferenceIds, generation.HasUnambiguousSharedAncientAllocation, orderedGroups, localByAct);
    }

    internal bool CanDraw(int act, ModelKey candidate) => shared.Contains(candidate) ||
        localByAct[act].Any(variant => variant.Weight > 0 && variant.Snapshot.OrderedAncients.Contains(candidate));

    internal bool HasImpossibleAct(Func<int, ModelKey, bool> accepts) => acts.Any(act =>
        !shared.Any(key => accepts(act, key)) && !localByAct[act].Any(variant =>
            variant.Weight > 0 && variant.Snapshot.OrderedAncients.Any(key => accepts(act, key))));

    internal Failure? EnumerationIssue()
    {
        if (shared.Length > 12)
            return new("SharedPoolTooLargeForExactEnumeration", $"The shared Ancient pool has {shared.Length} entries and exceeds the exact subset limit of 12.",
                ["SharedAncientSubsetEnumeration"]);
        if (orderedGroups.Length < 2 || orderedGroups.Any(group => !group.EligibilityAndOrderExact || group.EligibleActsInSourceOrder.Count == 0))
            return new("AssignmentActGroupsMissing", "Shared Ancient prefix assignment requires exact ordered Act-selection groups.",
                ["SharedAncientAssignmentActGroups"]);
        if (!referencesKnown && acts.Any(act => act != orderedGroups[1].Act))
            return new("SharedAncientReferenceIdentityMissing",
                "A later Act depends on which repeated shared Ancient entries refer to the same object.", ["SharedAncientReferenceIdentity"]);
        return null;
    }

    internal double Probability(Func<int, ModelKey, double> acceptance)
    {
        ulong initialMask = (1UL << shared.Length) - 1UL;
        // Each bit is a source pool entry. Only Except after the first prefix collapses
        // references; two objects with the same ModelKey remain independently assignable.
        ulong[]? repeatedReferences = null;
        if (referencesKnown && referenceIds is not null && referenceIds.Distinct().Count() != shared.Length)
            repeatedReferences = referenceIds.Select(id => referenceIds.Select((other, i) => other == id ? 1UL << i : 0UL)
                .Aggregate(0UL, (mask, bit) => mask | bit)).ToArray();
        int lastAct = acts.Max();
        var assignedByAct = new Dictionary<int, ulong>();
        return Math.Clamp(EnumerateAssignments(stepIndex: 1, remainingMask: initialMask, weight: 1d), 0d, 1d);

        double EnumerateAssignments(int stepIndex, ulong remainingMask, double weight)
        {
            if (stepIndex >= orderedGroups.Length || orderedGroups[stepIndex].Act > lastAct)
                return weight * ConditionalIdentityProbability();

            int act = orderedGroups[stepIndex].Act;
            double subtotal = 0d;
            foreach (var (subset, probability) in Prefixes(remainingMask, stepIndex == 1 ? null : repeatedReferences))
            {
                assignedByAct[act] = subset;
                ulong next = remainingMask & ~subset;
                if (stepIndex == 1 && repeatedReferences is not null)
                {
                    // Except removes every reference in the prefix and emits each survivor once,
                    // including for an empty prefix. Equal-reference copies have the same key.
                    next = 0;
                    foreach (ulong group in repeatedReferences)
                        if ((group & subset) == 0) next |= group & (0UL - group);
                }
                subtotal += EnumerateAssignments(stepIndex + 1, next, weight * probability);
            }
            assignedByAct.Remove(act);
            return subtotal;
        }

        double ConditionalIdentityProbability()
        {
            double p = 1d;
            foreach (int act in acts)
            {
                double actAcceptance = 0;
                foreach (var (snapshot, weight) in localByAct[act])
                {
                    var pool = snapshot.OrderedAncients.Where(key => key.IsValid).ToList();
                    if (assignedByAct.TryGetValue(act, out ulong subset))
                        for (int index = 0; index < shared.Length; index++)
                            if ((subset & (1UL << index)) != 0UL) pool.Add(shared[index]);
                    if (pool.Count == 0) continue;
                    actAcceptance += weight * pool.Sum(candidate => acceptance(act, candidate)) / pool.Count;
                }
                p *= actAcceptance;
                if (p == 0d) return 0d;
            }
            return p;
        }
    }

    private static IEnumerable<(ulong Mask, double Probability)> Prefixes(ulong mask, ulong[]? repeatedReferences)
    {
        int count = BitOperations.PopCount(mask);
        double countWeight = 1d / (count + 1);
        if (repeatedReferences is null)
        {
            for (int take = 0; take <= count; take++)
            {
                double weight = countWeight / Binomial(count, take);
                foreach (ulong subset in EnumerateSubsetsOfSize(mask, take)) yield return (subset, weight);
            }
            yield break;
        }

        // The first surviving reference in the shuffled suffix is drawn in proportion
        // to its original multiplicity. Given that first reference, the order of
        // the remaining objects is still a uniform shuffle of their own copies.
        var layer = new Dictionary<ulong, double> { [0] = 1d };
        for (int take = 0; take <= count; take++)
        {
            var next = new Dictionary<ulong, double>();
            foreach (var (chosen, weight) in layer)
            {
                yield return (chosen, weight * countWeight);
                ulong available = mask & ~chosen;
                int copies = 0;
                for (ulong bits = available; bits != 0; bits &= bits - 1)
                    copies += BitOperations.PopCount(repeatedReferences[BitOperations.TrailingZeroCount(bits)]);
                for (ulong bits = available; bits != 0; bits &= bits - 1)
                {
                    ulong bit = bits & (0UL - bits);
                    ulong prefix = chosen | bit;
                    int multiplicity = BitOperations.PopCount(repeatedReferences[BitOperations.TrailingZeroCount(bit)]);
                    next[prefix] = next.GetValueOrDefault(prefix) + weight * multiplicity / copies;
                }
            }
            layer = next;
        }
    }

    private static IEnumerable<ulong> EnumerateSubsetsOfSize(ulong mask, int size)
    {
        if (size == 0)
        {
            yield return 0UL;
            yield break;
        }
        int[] bits = Enumerable.Range(0, 64).Where(index => (mask & (1UL << index)) != 0UL).ToArray();
        if (size > bits.Length) yield break;
        foreach (ulong subset in Choose(0, size, 0UL)) yield return subset;

        IEnumerable<ulong> Choose(int start, int remaining, ulong current)
        {
            if (remaining == 0)
            {
                yield return current;
                yield break;
            }
            for (int index = start; index <= bits.Length - remaining; index++)
            {
                foreach (ulong subset in Choose(index + 1, remaining - 1, current | (1UL << bits[index])))
                    yield return subset;
            }
        }
    }

    private static long Binomial(int n, int k)
    {
        if (k < 0 || k > n) return 0;
        k = Math.Min(k, n - k);
        long value = 1;
        for (int i = 1; i <= k; i++) value = checked(value * (n - k + i) / i);
        return value;
    }
}
