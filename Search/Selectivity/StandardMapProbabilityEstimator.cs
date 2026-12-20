using System.IO.Compression;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Search.Selectivity;

// Frozen observations per map law. Never learn from runtime search survivors.
internal static partial class StandardMapProbabilityEstimator
{
    private sealed record Histogram(ulong Count, Dictionary<uint, ulong>[] Families);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Histogram> Cache = new();
    // StandardMapExactEvaluator changes the graph for Hunter and its edges for Flight.
    // A stripped workbench subquery still carries the applied lobby on the context.
    internal static bool UsesStandardLayout(SearchContext context) =>
        context.ProfileId == RuntimeProfileId.Beta111 &&
        // Before hooks, map RNG depends on seed, Act law, player count and
        // ascension. A character's origin does not change this distribution.
        (context.Authority.WorldAuthority?.Beta109Generation is
            { DirectSourceAudited: true, ModeFactsExact: true, ActSelectionGroups.Count: > 0 } ||
            context.Authority.IsVanilla && (context.Party?.Players.All(p => p.IsVanilla) ?? true)) &&
        context.Authority.VersionResolution.SemanticProfileId is RngSemanticProfileId.Modern110 or RngSemanticProfileId.Modern113 &&
        (context.AppliedCustomRun is not { Modifiers.Length: > 0 } lobby ||
            CustomWorldRules.CanReuseVanillaFamilies(context) && !lobby.Has("BIG_GAME_HUNTER") && !lobby.Has("FLIGHT"));

    internal static JointSelectivityResult Compose(SearchSelectivityInput input, Func<SearchSelectivityInput, JointSelectivityResult> estimate)
    {
        var query = input.CompiledSearch.NormalizedQuery;
        var baseline = estimate(SearchSelectivityInput.From(SearchCompiler.Compile(query with { StandardMaps = [], StandardMapRoutes = [] }, input.CompiledSearch.Context)));
        if (baseline.ExactlyImpossible) return baseline;
        JointSelectivityResult Unknown(string why) => JointSelectivityResult.Partial("Probability.StandardMap." + why,
            "The available empirical joint projection cannot price this map query.", "No product of same-map marginals.",
            baseline.KnownComponents, baseline.UnknownComponents.Append("M.StandardMap:" + why).ToArray(), assumptions: baseline.Assumptions);
        if (!StandardMapFamily.SupportsRequest(input.CompiledSearch)) return Unknown("ActLayoutUnknown");
        var conditions = UnresolvedCounts(input, out bool impossible, out bool projected);
        if (impossible) return ImpossibleCounts();
        if (!projected) return Unknown(UsesStandardLayout(input.CompiledSearch.Context)
            ? "RouteSequenceJointMissing" : "CorpusContextMismatch");
        if (conditions.Length == 0) return baseline.EvidenceCode == "Joint.NoPredicates"
            ? baseline with { EvidenceCode = "Probability.StandardMap.CountBounds" } : baseline;
        if (!UsesStandardLayout(input.CompiledSearch.Context) || input.Authority.PlayersCount != 1)
            return Unknown("CorpusContextMismatch");
        if (input.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113)
            return EstimatePaired(input, conditions, baseline);
        // The earlier solo study retains only per-Act marginals. Never pair
        // different ordinals or substitute these for the changed rest-site law.
        var totals = conditions.Where(c => c.Scope == 0).ToArray();
        var totalDimensions = totals.Select(c => c.MaximumDimension).Distinct().ToArray();
        if (totalDimensions.Length > 1 || totalDimensions.Any(d => d < 0)) return Unknown("MultipleTotalMetricsJointMissing");
        var acts = totals.Length == 0 ? conditions.Select(c => c.Scope).Distinct().ToArray() : new[] {1,2,3};
        var evidence = new List<string>(); double mapProbability = 1;
        (int Hits, int Seeds)? singleAct = null;
        var sumDistribution = new Dictionary<int,double> { [0] = 1 };
        foreach (int act in acts)
        {
            var local = conditions.Where(c => c.Scope == act).ToArray();
            var maxima = local.Select(c => c.MaximumDimension).Where(d => d >= 0).Concat(totalDimensions).Distinct().ToArray();
            if (maxima.Length > 1) return Unknown("MultipleMaximaJointMissing");
            int family = maxima.Length == 0 ? 0 : maxima[0] + 1;
            string name = (act switch { 1 => "Overgrowth", 2 => "Hive", 3 => "Glory", _ => throw new ArgumentException("MapAct") }) +
                (input.Ascension == 0 ? "-A0" : "-A1plus");
            var histogram = FamilyAuxiliaryEvidence.Read<Histogram?>(nameof(StandardMapProbabilityEstimator),
                "LoadCorpus:" + name, () => Cache.GetOrAdd(name, Load), null, input.CompiledSearch.SemanticFingerprint);
            if (histogram is null) return Unknown("CorpusUnavailable:" + name);
            ulong hits = 0; var distribution = new Dictionary<int,double>();
            foreach (var (key, count) in histogram.Families[family])
            {
                int maximum = family == 0 ? 0 : (int)(key >> 24 & 15);
                if (!local.All(c => c.Accepts(c.MaximumDimension >= 0 ? maximum : (int)(key >> (4 * c.Dimension) & 15)))) continue;
                hits = checked(hits + count);
                distribution[maximum] = distribution.GetValueOrDefault(maximum) + (double)count/histogram.Count;
            }
            evidence.Add($"{name}:localHits={hits};samples={histogram.Count};Final;Phase5.UnbiasedCanonical;Beta111");
            if (acts.Length == 1 && query.StandardMapRoutes.Count > 0)
                singleAct = (checked((int)hits), checked((int)histogram.Count));
            if (hits == 0) return Unknown("NoObservedHits:" + string.Join("|", evidence)) with { MapSample = singleAct };
            mapProbability *= (double)hits / histogram.Count;
            if (totals.Length > 0)
            {
                var next = new Dictionary<int,double>();
                foreach(var (sum, sumProbability) in sumDistribution) foreach(var (value,q) in distribution)
                    next[sum+value] = next.GetValueOrDefault(sum+value) + sumProbability*q;
                sumDistribution = next;
            }
        }
        if (totals.Length > 0)
        {
            mapProbability = sumDistribution.Where(x => totals.All(c => c.Accepts(x.Key))).Sum(x => x.Value);
            if(mapProbability == 0) return Unknown("NoObservedSumSupport");
            evidence.Add("TotalMap=ConvolutionOfActHistogramsUnderAssumedIndependence;NotPairedSeedJointData");
        }
        var assumptions = baseline.Assumptions.Concat(evidence).Concat(new[] {
            "MapProbability=EmpiricalNotAnalytical", "SameActConditions=JointHistogram",
            "CrossActAndOtherFamilies=AssumedIndependent;NotMeasuredJoint", "NoZeroCountImpossibilityProof" }).ToArray();
        var component = new JointSelectivityComponent("M.StandardMap", "Map query", "QueryRoot", mapProbability,
            "Map.Phase5.FinalEmpirical", JointSelectivityCombinationMethod.IndependentProduct, SearchSelectivityDependencyClass.AssumedIndependent,
            true, true, "Joint empirical count within each Act", assumptions);
        var components = baseline.KnownComponents.Append(component).ToArray();
        if (baseline.Probability is not { } baselineProbability) return JointSelectivityResult.Partial("Probability.StandardMap.RemainderUnknown",
            "Map count known; other predicates unresolved.", "No missing factor substituted.", components, baseline.UnknownComponents, assumptions: assumptions);
        return JointSelectivityResult.Exact(baselineProbability * mapProbability, JointSelectivityCombinationMethod.IndependentProduct,
            "Probability.StandardMap.Empirical", "Versioned empirical map frequency, not a finite-seed proof.",
            "Joint map histograms × other query under stated independence assumption.", components: components, assumptions: assumptions,
            dependencyCoverage: "EmpiricalSameActJoint;ModeledCrossAct") with
            { Confidence = SearchSelectivityConfidence.Low, ExactlyImpossible = baseline.ExactlyImpossible, MapSample = singleAct };
    }
    private static JointSelectivityResult ImpossibleCounts() => JointSelectivityResult.Exact(0,
        JointSelectivityCombinationMethod.ExactImpossible, "Probability.StandardMap.CountBounds",
        "No route counts can satisfy these bounds.", "Route counts obey the fixed rooms, available rows and explicit ceilings.");

    private static MapSampleBound[] UnresolvedCounts(SearchSelectivityInput input, out bool impossible, out bool projected)
    {
        var query = input.CompiledSearch.NormalizedQuery;
        var rows = query.StandardMaps;
        bool standard = UsesStandardLayout(input.CompiledSearch.Context);
        int RoomLimit(int act) => standard ? Beta111StandardMapGenerator.GetNumberOfRooms(
            StandardMapFamily.Context(act, input.Ascension).Act, input.Authority.PlayersCount > 1) : int.MaxValue;
        var unresolved = new List<MapSampleBound>();
        impossible = false;
        foreach (var row in rows)
        {
            bool fixedRoom = row.Metric is StandardMapMetric.GuaranteedMonster or StandardMapMetric.ReachableMaxMonster or
                StandardMapMetric.ForcedMonsterPrefix or StandardMapMetric.GuaranteedRest or StandardMapMetric.ReachableMaxRest;
            int lower = standard && fixedRoom ? (row.Scope == 0 ? 3 : 1) : 0;
            long upper = row.Scope > 0 ? RoomLimit(row.Scope) : Enumerable.Range(1, 3).Sum(act =>
                (long)rows.Where(r => r.Scope == act && r.Metric == row.Metric && r.Comparison == StandardMapComparison.AtMost)
                    .Select(r => r.Value).Append(RoomLimit(act)).Min());
            if (row.Comparison == StandardMapComparison.AtLeast ? row.Value > upper : row.Value < lower) impossible = true;
            if (row.Comparison == StandardMapComparison.AtLeast ? row.Value > lower : row.Value < upper)
                unresolved.Add(MapSampleBound.From(row));
        }
        foreach (var act in rows.GroupBy(r => r.Scope))
        {
            // A required opening monster prefix contributes to every route's monster count.
            foreach (var ceiling in act.Where(r => r.Comparison == StandardMapComparison.AtMost))
                if (act.Any(r => r.Comparison == StandardMapComparison.AtLeast && r.Value > ceiling.Value &&
                    (r.Metric == ceiling.Metric ||
                     r.Metric == StandardMapMetric.ForcedMonsterPrefix && ceiling.Metric is StandardMapMetric.GuaranteedMonster or StandardMapMetric.ReachableMaxMonster ||
                     ReachableMaximum(r.Metric) == ceiling.Metric)))
                    impossible = true;
        }
        projected = MapSampleBound.TryProjectDrawings(input.CompiledSearch.Context, query.StandardMapRoutes, out var drawings);
        if (standard && !impossible)
        {
            // The compiler admits one drawing per Act. Ordered groups cannot reuse nodes.
            // Only the remaining rows can pay drawn occurrences, after the three fixed rooms.
            var required = projected ? drawings : query.StandardMapRoutes.SelectMany(MapSampleBound.RequiredDrawingRooms);
            foreach (var act in required.GroupBy(bound => bound.Scope))
                if (act.Sum(bound => (long)bound.Value - bound.FixedOccurrences) > RoomLimit(act.Key) - 3 ||
                    act.Any(bound => unresolved.Any(c => c.Scope == bound.Scope && c.Dimension == bound.Dimension &&
                        c.Comparison == StandardMapComparison.AtMost && c.Value < bound.Value)))
                    impossible = true;
        }
        // The necessary bounds above only prove contradictions. Sample pricing needs all drawings equivalent.
        unresolved.AddRange(drawings);
        return unresolved.ToArray();
    }

    private static StandardMapMetric? ReachableMaximum(StandardMapMetric metric) => metric switch
    {
        StandardMapMetric.GuaranteedMonster => StandardMapMetric.ReachableMaxMonster,
        StandardMapMetric.GuaranteedRest => StandardMapMetric.ReachableMaxRest,
        StandardMapMetric.GuaranteedElite => StandardMapMetric.ReachableMaxElite,
        StandardMapMetric.GuaranteedUnknown => StandardMapMetric.ReachableMaxUnknown,
        _ => null
    };

    private static Histogram Load(string name)
    {
        using var stream = typeof(StandardMapProbabilityEstimator).Assembly.GetManifestResourceStream("RolltheSpire2.MapEvidence." + name + ".hist.gz")
            ?? throw new InvalidDataException("Map probability corpus missing: " + name);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip);
        if (reader.ReadUInt32() != 0x4d354831) throw new InvalidDataException("MapCorpusMagic");
        ulong count = reader.ReadUInt64();
        if (count == 0) throw new InvalidDataException("MapCorpusEmpty");
        var families = new Dictionary<uint, ulong>[6];
        for (int i = 0; i < 6; i++)
        {
            int size = reader.ReadInt32(); if (size < 0 || size > 1000000) throw new InvalidDataException("MapCorpusSize");
            families[i] = new(); ulong total = 0;
            for (int j = 0; j < size; j++) { uint key = reader.ReadUInt32(); ulong n = reader.ReadUInt64();
                if (n == 0 || key >= (1U << (i == 0 ? 24 : 28))) throw new InvalidDataException("MapCorpusEntry");
                families[i].Add(key,n); total = checked(total+n); }
            if (total != count) throw new InvalidDataException("MapCorpusCount");
        }
        return new(count, families);
    }
}
