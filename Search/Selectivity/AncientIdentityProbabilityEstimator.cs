using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Search.Selectivity;

/// <summary>
/// Exact current-runtime Ancient identity probability for the Search UI's Act2/Act3
/// Any branches. Shared Ancients are modeled as the source-audited shuffle + uniform
/// prefix assignment chain, not as independent Act marginals. Runtime unlock filtering
/// is inherited from the immutable World snapshot.
/// </summary>
internal static class AncientIdentityProbabilityEstimator
{
    public static SearchSelectivityEstimate Estimate(SearchSelectivityInput plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var filter = ProbabilitySemanticProjection.From(plan).NumericalFilter;
        int[] acts = filter.AncientBranchConditions.Where(branch => branch.IsValid).Select(branch => branch.Act)
            .Concat(filter.AncientIdentityFilters.Where(item => !item.IsEmpty).Select(item => item.Act))
            .Distinct().OrderBy(act => act).ToArray();
        if (acts.Length == 0)
            return SearchSelectivityEstimate.Unpriced("Probability.AncientIdentity.NoPredicate", "No Ancient identity predicate to price.");
        if (acts.Any(act => act is not (2 or 3)))
            return SearchSelectivityEstimate.Unpriced("Probability.AncientIdentity.UnsupportedAct", "Current Ancient identity authority covers Act2/Act3.");

        var assignment = AncientAssignmentDistribution.Capture(plan, acts, out var failure);
        var branchKeysByAct = acts.ToDictionary(
            act => act,
            act => filter.AncientBranchConditions
                .Where(branch => branch.IsValid && branch.Act == act)
                .Select(branch => branch.AncientKey)
                .Where(key => key.IsValid)
                .Distinct(ModelKeyComparer.Instance)
                .ToArray());
        var legacyByAct = acts.ToDictionary(
            act => act,
            act => filter.AncientIdentityFilters.Where(item => !item.IsEmpty && item.Act == act).ToArray());

        bool Accepts(int act, ModelKey candidate) =>
            (branchKeysByAct[act].Length == 0 || branchKeysByAct[act].Contains(candidate, ModelKeyComparer.Instance)) &&
            legacyByAct[act].All(row => QueryKeySetPredicate.MatchesKeySet([candidate], row.Keys));

        bool impossible = assignment?.HasImpossibleAct(Accepts) == true;
        if (!impossible) failure ??= assignment?.EnumerationIssue();
        if (failure is not null)
        {
            var code = failure.Act is int act ? "ActVariantUnresolved:" + act : failure.Code;
            return SearchSelectivityEstimate.Unpriced("Probability.AncientIdentity." + code, failure.Explanation,
                SearchSelectivityConfidence.Low, SearchSelectivityMethod.StructuralAssignment,
                SearchSelectivityCoverage.PartialRequestedConjunction, SearchSelectivityDependencyClass.StructuralDependence);
        }
        double probability = impossible ? 0d : assignment!.Probability((act, candidate) => Accepts(act, candidate) ? 1d : 0d);

        return SearchSelectivityEstimate.Exact(
            probability,
            SearchSelectivityMethod.StructuralAssignment,
            SearchSelectivityCoverage.ExactRequestedConjunction,
            SearchSelectivityDependencyClass.StructuralDependence,
            "Probability.Authority.AncientSharedAssignmentJoint",
            $"Exact Ancient identity joint over runtime local pools plus {assignment!.SharedCount} unlocked shared Ancient(s); shared assignment is enumerated as shuffled pool entries and reference-preserving remainders before each Act identity draw.",
            new[]
            {
                "Ancient branch identities use Any semantics within each Act.",
                "Shared Ancient assignment is one latent state, so Act2/Act3 marginals are not blindly multiplied.",
                "Unlock state comes from the immutable runtime World authority."
            });
    }
}
