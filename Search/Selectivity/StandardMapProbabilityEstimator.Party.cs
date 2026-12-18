using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal static partial class StandardMapProbabilityEstimator
{
    internal static bool CanCompareThresholds(CompiledSearch compiled, bool projected) =>
        projected && StandardMapFamily.SupportsRequest(compiled) && compiled.NormalizedQuery.ElitePrefixResearch is null &&
        compiled.NormalizedQuery.StandardMaps.Any(PairedMapCorpus.CanRelax) &&
        UsesStandardLayout(compiled.Context) && compiled.Context.Authority.PlayersCount is >= 1 and <= 4 &&
        (compiled.Context.Authority.PlayersCount > 1 ||
            compiled.Context.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113);

    internal static MapThresholdComparison? CompareThresholds(CompiledSearch compiled)
    {
        var query = compiled.NormalizedQuery;
        bool projected = MapSampleBound.TryProjectDrawings(compiled.Context, query.StandardMapRoutes, out var drawings);
        if (!CanCompareThresholds(compiled, projected))
            return null;
        var input = SearchSelectivityInput.From(compiled);
        return ReadPairedSample(input, PairedLaw(input))?.CompareThresholds(query.StandardMaps, drawings);
    }

    internal static JointSelectivityResult EstimateParty(SearchSelectivityInput input)
    {
        if (!StandardMapFamily.SupportsRequest(input.CompiledSearch))
            return JointSelectivityResult.Unpriced("Probability.StandardMap.ActLayoutUnknown",
                "The requested Act has no verified standard layout.", "No substitution by Act number.");
        var conditions = UnresolvedCounts(input, out bool impossible, out bool projected);
        if (impossible) return ImpossibleCounts();
        if (input.CompiledSearch.NormalizedQuery.ElitePrefixResearch is not null)
            return JointSelectivityResult.Unpriced("Probability.ElitePrefixResearch.Unmodeled",
                "No probability model is provided for the universal first-Elite research predicate.",
                "The research predicate remains a Production Exact obligation.", ["ElitePrefixResearch:AllPathsPrefixJointMissing"]);
        if (projected && conditions.Length == 0) return JointSelectivityResult.Exact(1,
            JointSelectivityCombinationMethod.SingleAuthorityTerm, "Probability.StandardMap.Party.Empty", "No map predicates.", "1");
        if (!UsesStandardLayout(input.CompiledSearch.Context) || input.Authority.PlayersCount is < 2 or > 4)
            return JointSelectivityResult.Unpriced("Probability.StandardMap.Party.CorpusContextMismatch",
                "Paired corpus requires standard multiplayer maps.", "No solo corpus substitution.");
        if (!projected)
            return JointSelectivityResult.Unpriced("Probability.StandardMap.Party.RouteSequenceJointMissing",
                "The paired scalar corpus does not observe mixed route groups.",
                "No scalar frequency substituted for the route predicate.", ["M.StandardMap:RouteSequenceJointMissing"]);

        return EstimatePaired(input, conditions);
    }

    private static JointSelectivityResult EstimatePaired(SearchSelectivityInput input,
        MapSampleBound[] conditions, JointSelectivityResult? baseline = null)
    {
        bool party = input.Authority.PlayersCount > 1;
        string law = PairedLaw(input);
        string code = party ? "Probability.StandardMap.Party." : "Probability.StandardMap.";
        var sample = ReadPairedSample(input, law);
        JointSelectivityResult Missing(string reason, string note, IReadOnlyList<string> assumptions) =>
            JointSelectivityResult.Partial(code + reason, note, "No empirical zero is an impossibility proof.",
                baseline?.KnownComponents ?? [], [..baseline?.UnknownComponents ?? [], "M.StandardMap:" + reason],
                assumptions: assumptions);
        if (sample is null)
            return Missing("CorpusUnavailable", "Paired map evidence unavailable.", baseline?.Assumptions ?? []);

        int hits = sample.CountMatches(conditions), count = sample.Count;
        string evidence = $"Map.PairedFinal.{law};begin={sample.Begin};samples={count};hits={hits}";
        string[] facts = [evidence, "ContiguousCanonicalOrdinals;NoOutcomeSelection;NotUnbiasedGlobalSample",
            "AllMapPredicates=SameSeedJointCount;SharedMapPaidOnce;SeparateExtremaMayUseDifferentPaths",
            "EmpiricalFrequencyNotFiniteSeedProof;ZeroHitsNotImpossibility", "StandardPreHookMap;MP2To4ShareLaw"];
        string[] assumptions = [..baseline?.Assumptions ?? [], ..facts, "MapAndOtherFamilies=AssumedIndependent"];
        if (hits == 0)
            return Missing("NoObservedHits", evidence, assumptions) with { MapSample = (0, count) };

        double probability = (double)hits / count;
        var component = new JointSelectivityComponent("M.StandardMap", party ? "Shared map query" : "Map query",
            "QueryRoot", probability, evidence, JointSelectivityCombinationMethod.SingleAuthorityTerm,
            SearchSelectivityDependencyClass.StructuralDependence, true, true,
            "Same-Act and cross-Act predicates share one paired sample.", facts);
        JointSelectivityComponent[] known = [..baseline?.KnownComponents ?? [], component];
        if (baseline is { Probability: null })
            return JointSelectivityResult.Partial(code + "RemainderUnknown", evidence,
                "Other predicates remain unresolved.", known, baseline.UnknownComponents, assumptions: assumptions)
                with { MapSample = (hits, count) };
        bool mapOnly = baseline is null or { EvidenceCode: "Joint.NoPredicates" };
        return JointSelectivityResult.Exact(probability * (baseline?.Probability ?? 1),
            mapOnly ? JointSelectivityCombinationMethod.SingleAuthorityTerm : JointSelectivityCombinationMethod.IndependentProduct,
            code + "PairedEmpirical", evidence, mapOnly ? "Joint hits / paired seeds." :
                "Joint hits / paired seeds × non-map probability, assuming independence.",
            components: known, assumptions: assumptions, dependencyCoverage: "PairedMapsAcrossActs")
            with { Confidence = SearchSelectivityConfidence.Low, ExactlyImpossible = false, MapSample = (hits, count) };
    }

    private static string PairedLaw(SearchSelectivityInput input) =>
        (input.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 ? "113-" : "110-") +
        (input.Authority.PlayersCount > 1 ? "mp-" : "sp-") + (input.Ascension > 0 ? "swarming" : "a0");

    private static PairedMapCorpus? ReadPairedSample(SearchSelectivityInput input, string law) =>
        FamilyAuxiliaryEvidence.Read<PairedMapCorpus?>(nameof(StandardMapProbabilityEstimator),
            "PairedSample:" + law, () => PairedMapCorpus.Load(law), null, input.CompiledSearch.SemanticFingerprint);
}
