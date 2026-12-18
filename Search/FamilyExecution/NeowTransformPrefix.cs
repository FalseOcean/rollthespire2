namespace RolltheSpire2.Search.FamilyExecution;

// Only a necessary count on a known stream. The next physical stage (or
// whole-query Exact) retains every transformation obligation.
internal static class NeowTransformPrefix
{
    internal const string Id = "NT.NeowTransformPrefix";
    // The wider first kernel costs more to compile. Amortize it on long
    // scans only. Verification can exercise the same kernel on a small range.
    internal const long MinimumSearch = 1L << 35;

    internal static FilterBodyDescription? Prepare(FilterBodyDescription n, FilterBodyDescription t)
    {
        if (n is not { FamilyId: "N.Neow", Coverage: ["N.Neow"], NeowFirstDrawSource: { } source } ||
            !source.Plan.UseDirectFirstDraw || source.Plan.EventFirstDraw is not null ||
            !source.Options.Applicable(source.Plan, false).FourSuffixTiles ||
            n.Survival.SurvivalProbability is not (> 0 and <= .15) ||
            t is not { FamilyId: TransformationAggregateFamily.Id, Coverage: [TransformationAggregateFamily.Id],
                TransformPrefixSource.RequiredDrawPrefix: { IntervalCount: 1 or 2 } first } ||
            t.RequiredPassedCoverage is not null || n.RequiredPassedCoverage is not null ||
            t.Preparation.HasConditionalProjections || n.Preparation.HasConditionalProjections ||
            t.Preparation.Remainders.Count != 0 || n.Preparation.Remainders.Count != 0 ||
            t.Preparation.Issues.Count != 0 || n.Preparation.Issues.Count != 0 ||
            t.InputIdentity != n.InputIdentity || t.ProfileId != n.ProfileId || t.PlayersCount != 1 || n.PlayersCount != 1 ||
            t.NumericRequirements != n.NumericRequirements || !t.CanBindPrivateSerial || !n.CanBindPrivateSerial)
            return null;

        // Compaction already paid for the independent stream. Extend within
        // that same block to avoid another submission on nearly empty batches.
        var prefix = first.ExtendToBlockLimit();
        if (prefix.EstimateReplayFraction() > 1e-6) return null;
        var combined = source.Plan with { TransformCountPrefix = prefix };
        string revision = n.PhysicalRevision + ".GroupTransformPrefix.20261213.v2";
        var prepared = new PreparedFilter(Id)
        {
            Coverage = n.Coverage, Obligations = [..n.Preparation.EffectiveObligations],
            Survival = FamilySurvivalProjection.Unresolved(Id, "FullTransformStillRequired")
        };
        return new(prepared, revision, n.ProfileId)
        {
            InputIdentity = n.InputIdentity, UsesGpu = true, InputModes = FilterInputModes.Dense,
            PlayersCount = 1, CpuWorkers = n.CpuWorkers, WindowCapacity = n.WindowCapacity,
            NumericRequirements = n.NumericRequirements, LargeWindowRole = n.LargeWindowRole & GpuLargeWindowRole.Dense,
            DensePrivateWordsAtBaseWindow = n.DensePrivateWordsAtBaseWindow,
            PrecheckedDraws = prefix, SmallTailCpuMatcher = n.SmallTailCpuMatcher,
            PerformanceProjection = _ => new(Id, revision, "SharedRoot.NeowBeforeTransform", 1, "RequiredDrawPrefix", true),
            BindPrivate = (rd, input, output) => NeowPrivateGpuBinding.Bind(combined, source.Options, rd, input, output),
            BindPrivateShared = (rd, input, output, scratch) =>
                NeowPrivateGpuBinding.Bind(combined, source.Options, rd, input, output, scratch),
            SupportsDenseBatchGrouping = n.SupportsDenseBatchGrouping
        };
    }
}
