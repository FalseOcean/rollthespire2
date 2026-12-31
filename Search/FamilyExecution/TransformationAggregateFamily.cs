using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record TransformationAggregatePreparation(TransformationAggregateNumericalPlan Plan,
    TransformationAggregateGpuPlan GpuPlan, TransformationAggregateProbability Probability, FilterBodyDescription Body);

internal static class TransformationAggregateFamily
{
    internal const string Id = "T.TransformationAggregate";

    internal static void OfferDraws(SearchModel model, SearchCandidateSource.Draws draws)
    {
        if (model.Authority.EffectAuthority is not { TransformPoolsExact: true }) return;
        // Preserve the old row-by-row enumerations, including inputs outside
        // the bounded joint analysis. New proofs may narrow the same stream.
        if (model.Evaluation.TransformationAggregate!.IsAncientOnly)
        {
            if (TransformationAncientNumericalPlan.TryCreate(model) is not { } ancient) return;
            if (ancient.RequiredFirst() is { } first)
                draws.Require(first.Offset, first.Count, first.Accept, original: true);
            if (ancient.Counts() is { } counts)
                TransformationGate.OfferFirstDraws(counts, draws);
        }
        else if (ScopedTransformationGeneralPlan.TryCreate(model, out _, allowPartial: true) is { } scoped)
        {
            foreach (var draw in scoped.RequiredFirst())
                draws.Require(draw.Offset, draw.Count, draw.Accept, original: true);
            if (scoped.Counts() is { } counts)
                TransformationGate.OfferFirstDraws(counts, draws);
        }
    }
    internal const string CpuRevision = "T.Cpu.InitialBasicsAggregate.20261016.v4" + NeowIdentityOfferFacts.Revision;
    internal static bool TryCreate(SearchModel model, FilterExecutionPreferences preferences,
        out FilterBodyDescription? body, bool preferGpu = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        if (model.Evaluation.TransformationAggregate is { UsesExtendedRequirements: true })
        {
            body = PrepareScoped(model, preferences, preferGpu, numericalVariant);
            return true;
        }
        bool accepted = TryPrepareLegacy(model, preferences, out var prepared, preferGpu, numericalVariant,
            out var unavailable);
        body = prepared?.Body;
        if (preferGpu && !preferences.SkipExactValidation && body is not { UsesGpu: true } &&
            model.Evaluation.TransformationAggregate is not null)
        {
            // A single-row editor request can outgrow the legacy kernel's N identity
            // tables. Its numerical draws still use the same scoped evaluator.
            var scoped = PrepareScoped(model, preferences, preferGpu, numericalVariant);
            if (scoped.UsesGpu)
            {
                body = scoped;
                if (unavailable is not null)
                    RuntimeLog.TryBackgroundInfo("transformationLegacyGpuUnavailable=true;usingScopedGpu=true;exceptionJson=" +
                        RuntimeLog.SafeJson(unavailable.ToString()));
                return true;
            }
        }
        if (unavailable is not null) RecordUnavailable(preferences, unavailable);
        return accepted;
    }
    internal static bool TryPrepare(SearchModel model, FilterExecutionPreferences preferences,
        out TransformationAggregatePreparation? prepared, bool preferGpu = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        bool accepted = TryPrepareLegacy(model, preferences, out prepared, preferGpu, numericalVariant, out var unavailable);
        if (unavailable is not null) RecordUnavailable(preferences, unavailable);
        return accepted;
    }

    private static bool TryPrepareLegacy(SearchModel model, FilterExecutionPreferences preferences,
        out TransformationAggregatePreparation? prepared, bool preferGpu, GpuNumericalVariant numericalVariant,
        out Exception? unavailable)
    {
        prepared = null;
        unavailable = null;
        if (model.Evaluation.TransformationAggregate is null or { UsesExtendedRequirements: true }) return false;
        try { prepared = Prepare(model, preferences, preferGpu, numericalVariant); return true; }
        catch (InvalidOperationException error) when (error.Message is "NeowFamilyReplayAuthorityUnavailable" or "NeowFamilyUnmappedIdentity")
        {
            unavailable = error;
            return false;
        }
    }

    private static void RecordUnavailable(FilterExecutionPreferences preferences, Exception error)
    {
        RuntimeLog.TryBackgroundWarning("transformationFilterUnavailable=true;remainingQueryOwner=ProductionExact;replacementCompleteness=NotClaimed;exceptionJson=" + RuntimeLog.SafeJson(error.ToString()));
        FilterConstructionWarning.Report("TransformationFilterUnavailable", nameof(TransformationAggregateFamily), error, preferences.SkipExactValidation);
    }

    // GPU bodies here evaluate only their seed-local numerical obligation.
    private static FilterBodyDescription PrepareScoped(SearchModel model, FilterExecutionPreferences preferences,
        bool preferGpu, GpuNumericalVariant numericalVariant)
    {
        var numerical = TransformationAncientNumericalPlan.TryCreate(model);
        var openingUnion = TransformationAncientNumericalPlan.TryCreateOpeningUnion(model);
        TransformationAggregateGpuPlan? gpu = null;
        FilterPreparationIssue[] issues = [];
        // Capture the scoped draws once. The GPU and the CPU fallback may
        // choose different prefixes over the very same observations.
        var scopedCount = FamilyAuxiliaryEvidence.Read<ScopedTransformationCountPlan?>(Id, "ScopedCount",
            () => ScopedTransformationCountPlan.TryCreate(model), null, model.SnapshotFingerprint);
        var interval = FamilyAuxiliaryEvidence.Read<ScopedTransformationCountPlan.DrawInterval?>(Id, "SinglePoolInterval",
            () => scopedCount?.CompileDrawInterval(), null, model.SnapshotFingerprint);
        if (numerical is not null && interval is null &&
            (model.Evaluation.NeowRoute is null || scopedCount is not { RequiresRareRemainder: false }))
            scopedCount = null;
        string gpuCoverageReason = "";
        bool fixedOpening = model.Evaluation.TransformationAggregate?.AnyBonesCompanion != true;
        var joint = fixedOpening && numerical is null && openingUnion is null && scopedCount is null
            ? FamilyAuxiliaryEvidence.Read<ScopedTransformationGeneralPlan?>(Id, "ScopedJoint",
                () => ScopedTransformationGeneralPlan.TryCreate(model, out gpuCoverageReason,
                    allowPartial: !preferences.SkipExactValidation), null, model.SnapshotFingerprint)
            : null;
        var gate = FamilyAuxiliaryEvidence.Read(Id, "CountGate", () =>
        {
            if (scopedCount is not null)
                return TransformationGate.Select(interval is null ? scopedCount.Counts() : null,
                    scopedCount.CompileRequiredDrawPrefix(), preferences.Source);
            if (numerical is not null)
                return TransformationGate.Select(numerical.Counts(), numerical.CompileRequiredDrawPrefix(), preferences.Source);
            return TransformationGate.Select(joint?.Counts(), joint?.CompileRequiredDrawPrefix(), preferences.Source);
        }, new TransformationGate(null, null, null), model.SnapshotFingerprint);
        if (preferGpu && fixedOpening)
        {
            try
            {
                if (scopedCount is not null) gpu = new(scopedCount, numericalVariant, interval, gate);
                else if (numerical is not null) gpu = new(numerical, numericalVariant, gate);
                else if (joint is not null) gpu = new(joint, numericalVariant, gate);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                gpuCoverageReason = "T.GpuPlanConstructionFailed:" + error.GetType().Name;
                issues = [new("GpuPreparation", "GpuPlanConstructionFailed", error.ToString())];
            }
        }
        string revision = numerical is null ? "T.Cpu.ScopedTransformations.20261124.v2" :
            "T.Cpu.AncientInitialBasics.20261117.v1";
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        int window = numerical is null && openingUnion is null ? 1024 : 65536;
        var eventCheck = numerical is null ? Runtime.TransformationAggregateValidator.PrepareIndependentEventCheck(model) : null;
        if (eventCheck is not null) revision += ".EventScopeFirst.20261121.v1";
        if (openingUnion is not null) revision += model.Evaluation.TransformationAggregate?.IsAutomaticPandora == true
            ? ".RewardOpeningPandoraCounts.v1" : ".RewardOpeningOffsets.v1";
        Func<ulong, bool> matches = openingUnion ?? (numerical is null ? root => MatchesScoped(model, root, eventCheck) : numerical.Matches);
        // One numerical rejection per root, usable by the ordinary CPU path
        // and after any compact handoff. The latter has full Exact on success.
        Func<ulong, bool>? check = numerical is null ? null : numerical.Matches;
        var scopedWork = scopedCount is null ? null : FamilyAuxiliaryEvidence.Read<ScopedTransformationCountPlan.WorkEstimate?>(
            Id, "ScopedStreamCountEstimate", scopedCount.EstimateWork, null, model.SnapshotFingerprint);
        var jointCounts = joint is null ? null : gate.Counts;
        var jointEstimate = joint is null || joint.PartialCoverage is not null ? null : FamilyAuxiliaryEvidence.Read(nameof(TransformationAggregateFamily),
            "ScopedJointProbability", () => Selectivity.ScopedTransformationDistribution.For(model, model.Evaluation.TransformationAggregate!),
            new Selectivity.ScopedTransformationDistribution.Estimate(null, "T.ScopedJointEstimateUnavailable"), model.SnapshotFingerprint);
        double? supplyRate = numerical is not null || openingUnion is not null ? null :
            scopedWork?.Survival ?? (jointCounts is { Hidden: false } ? jointEstimate?.Probability : null);
        double? replay = supplyRate is >= 0 and <= 1
            ? Math.Min(1, supplyRate.Value /
                (preferences.Source.Family == Id ? preferences.Source.Density : 1)) : null;
        if (interval is { } exactInterval)
        {
            revision += ".SinglePoolInterval.v1";
            check = exactInterval.Matches;
        }
        else if (numerical?.CompileDistinctCardMatcher() is { } distinctCards)
        {
            revision += ".DistinctCards.v1";
            check = distinctCards;
        }
        else if (numerical?.CompileRepeatedCardMatcher() is { } repeatedCards)
        {
            revision += ".RepeatedCards.v1";
            check = repeatedCards;
        }
        else if (jointCounts is not null)
        {
            revision += ".JointCounts.v1";
            check = root => TransformationGate.MayMatch(jointCounts, root);
        }
        else if (numerical is null && (scopedCount ?? FamilyAuxiliaryEvidence.Read<ScopedTransformationCountPlan?>(Id, "CpuNecessaryCountRow",
                     () => ScopedTransformationCountPlan.TryCreateNecessaryRow(model), null, model.SnapshotFingerprint)) is { } supplyPlan)
        {
            check = supplyPlan.CompileSupplyCheck();
            revision += ".ScopedSupply.v2";
        }
        if (replay is <= (1024d / 65536)) window = 65536;
        // Scoped validation also checks the event and opening witnesses. A
        // fixed Ancient numerical plan is already the full local obligation.
        Func<ulong, bool> cpuMatches = check is null ? matches :
            numerical is not null ? check : root => check(root) && matches(root);
        if (gate.Cpu is { } cpuPrefix)
        {
            revision += ".CountPrefix.v1";
            cpuMatches = cpuPrefix.Before(cpuMatches);
        }
        if (gate.RejectBlockedFirst(preferences.Source) is { } rankAllowed)
        {
            var original = cpuMatches;
            cpuMatches = root => rankAllowed(root) && original(root);
            revision += ".AllowedRank.v1";
        }
        var estimate = numerical is null ? null : FamilyAuxiliaryEvidence.Read<TransformationAncientNumericalPlan.WorkEstimate?>(
            Id, "AncientFixedPoolEstimate", () => numerical.EstimateWork(), null, model.SnapshotFingerprint);
        bool priceCounts = replay.HasValue;
        var costs = estimate.HasValue || priceCounts ? FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(
            Id, "CpuCostSnapshot", CpuCostCalibration.Capture, null) : null;
        FamilyPhysicalQuote? CpuRaw(FamilyPhysicalQuoteRequest geometry)
        {
            if (replay is double p)
            {
                // The survivor still receives the original per-root projection.
                double streams = scopedWork?.Streams ?? joint!.StreamCount;
                double draws = scopedWork?.Draws ?? joint!.Draws;
                double ns = 4 * streams + 8 * draws;
                if (!geometry.CompactInput && gate.Cpu is { } prefix) ns = prefix.DenseNanoseconds(ns);
                return FamilyCoarsePricing.Cpu(Id, "T.ScopedCounts", ns + 10000 * p, workers, geometry,
                    FormattableString.Invariant($"ScopedCounts;Streams={streams:G9};Draws={draws:G9};EstimatedReplay={p:G9};NoHostTransport"), window);
            }
            if (estimate is not { } work) return null;
            double replayNs = 4 + 8 * work.ExpectedDraws;
            if (!geometry.CompactInput && gate.Cpu is { } front) replayNs = front.DenseNanoseconds(replayNs);
            return FamilyCoarsePricing.Cpu(Id, "T.AncientFixedPool", replayNs, workers, geometry,
                FormattableString.Invariant($"{work.Evidence};ExpectedDraws={work.ExpectedDraws:G9};P1PrehashedNumericAnchor.20261121;NoHostTransport"),
                measuredWorkerScale: TransformationAncientNumericalPlan.WorkerScale(workers, geometry.MeanInputPopulation));
        }
        var prepared = new PreparedFilter(Id) {
            AnalyticalCost = new(Id, window, [], "ScopedTransformations.Unmeasured"),
            Survival = priceCounts && supplyRate is double p
                ? FamilySurvivalProjection.Resolved(Id, p, scopedWork.HasValue
                    ? ScopedTransformationCountPlan.WorkEstimate.Evidence : jointEstimate!.Evidence)
                : estimate is { Survival: { } pass } estimated
                ? FamilySurvivalProjection.Resolved(Id, pass, estimated.Evidence)
                : FamilySurvivalProjection.Unresolved(Id, estimate?.Evidence ?? "ScopedTransformations.JointProbabilityUnavailable"),
            Obligations = [new(Id, model.Authority.PlayerSlotIndex)], Issues = issues
        };
        var cpu = new FilterBodyDescription(prepared, revision, profile.ProfileId) {
            InputIdentity = model.SnapshotFingerprint, PlayersCount = model.Authority.PlayersCount,
            SmallTailCpuMatcher = check ?? openingUnion,
            CpuWorkers = workers, WindowCapacity = window, MaximumEntryRootWindowSize = window,
            CpuChunkCapacity = numerical is null ? window : CpuFilterExecution.Capacity,
            PerformanceProjection = compact => CpuFilterExecution.Describe(Id, revision, workers, window, profile.ProfileId, compact),
            Cost = new() {
                CanonicalScope = false, CalibrationQuote = CpuRaw, UsesBoundedPrefixPopulation = estimate.HasValue || priceCounts,
                Quote = (selected, geometry, _) => CpuRaw(geometry) is { } raw
                    ? costs?.Local(raw, selected.ResolveConditionPerformance(geometry.CompactInput).PhysicalImplementationRevision,
                        workers, geometry.CompactInput) ?? raw : null
            },
            CreateExecution = (selected, _) => new CpuFilterExecution(selected, profile, cpuMatches,
                minimumPartitionInputs: numerical is null ? 32 : 1024)
        };
        if (gpu is not { Supported: true } gpuPlan)
        {
            if (preferGpu) RuntimeLog.TryBackgroundInfo($"transformationGpuCoverage=CpuReplay;reason={gpuCoverageReason};fingerprint={model.SnapshotFingerprint}");
            return cpu;
        }
        Func<ulong, bool> gpuReference = joint is not null ? joint.Matches : scopedCount is not null ? scopedCount.Matches : matches;
        if (joint?.PartialCoverage is { } coverage)
            RuntimeLog.TryBackgroundInfo($"transformationGpuCoverage=PartialRows;{coverage};remainingQueryOwner=ProductionExact;fingerprint={model.SnapshotFingerprint}");
        var gpuPreparation = joint?.PartialCoverage is { } partial ? prepared with
        {
            Survival = FamilySurvivalProjection.Unresolved(Id, "T.PartialRows;" + partial)
        } : jointEstimate is { Probability: { } rate } ? prepared with
        {
            Survival = FamilySurvivalProjection.Resolved(Id, rate, jointEstimate.Evidence)
        } : scopedWork is { } scoped ? prepared with
        {
            Survival = FamilySurvivalProjection.Resolved(Id, scoped.Survival, ScopedTransformationCountPlan.WorkEstimate.Evidence)
        } : prepared;
        return new(gpuPreparation, gpuPlan.Revision(false), profile.ProfileId) {
            UsesGpu = true, NumericRequirements = gpuPlan.NumericRequirements,
            InputIdentity = model.SnapshotFingerprint, PlayersCount = model.Authority.PlayersCount, CpuWorkers = workers,
            SmallTailCpuMatcher = check ?? gpuReference, MirrorsCpuTail = true,
            TransformSource = gpuPlan,
            WindowCapacity = gpuPlan.Capacity, CpuAlternatives = [cpu],
            PerformanceProjection = compact => new(Id, gpuPlan.Revision(compact), (gpuPlan.ScopedJoint ? "T.Gpu.ScopedJoint" : gpuPlan.ScopedCount ? "T.Gpu.ScopedStreamCount" : "T.Gpu.AncientFixedPool") + gpuPlan.NumericalRevision,
                1, joint?.PartialCoverage is { } partialRows ? "NecessaryRowsOnly;ExactChecksAllRows;" + partialRows :
                    gpuPlan.ScopedJoint ? "OrderedSourceStreams;JointScopedCounters;ExactOwnsJointRoute" :
                    gpuPlan.ScopedCount ? "OrderedSourceStreams;ScopedCount;ExactOwnsJointRoute" :
                    "FamilyOwned;OneAncientFixedPool;ExactOwnsAncientOfferAndFinalDisposition", true),
            Cost = new() {
                CanonicalScope = false, PrivateCanonicalScope = false,
                MinimumComparableInput = _ => gpuPlan.Capacity,
                Quote = (_, geometry, _) => TransformationAncientGpuQuote(gpuPlan, estimate, geometry, scopedWork, joint, jointEstimate?.Probability)
            },
            CreateExecution = (selected, _) => CreateGpuExecution(selected, gpuPlan, gpuReference, profile),
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense | GpuLargeWindowRole.Compact,
            BindPrivate = gpuPlan.NumericalVariant == GpuNumericalVariant.NativeFloat64
                ? (device, input, output) => BindPrivateGpu(gpuPlan, device, input, output) : null
        };
    }

    private static bool MatchesScoped(SearchModel model, ulong root,
        Func<ulong, List<Runtime.TransformationAggregateValidator.Output>?>? eventCheck)
    {
        var events = eventCheck?.Invoke(root);
        if (eventCheck is not null && events is null) return false;
        // A captured bag belongs to its capture seed. Replay the same copied
        // per-root authority boundary used by final validation before pruning.
        if (!Runtime.SearchAuthorityProjector.TryProjectForRootHash(model, root, $"root:{root:X16}",
                out var authority, out _, out _)) return true;
        return Runtime.TransformationAggregateValidator.Evaluate(model, root, authority, events).Disposition != SearchDisposition.NoMatch;
    }
    private static TransformationAggregatePreparation Prepare(SearchModel model, FilterExecutionPreferences preferences,
        bool preferGpu, GpuNumericalVariant numericalVariant)
    {
        var plan = new TransformationAggregateNumericalPlan(model);
        var work = TransformationAggregateWorkEstimate.Describe(plan);
        var probability = FamilyAuxiliaryEvidence.Read(Id, "InitialProbability", () => TransformationAggregateProbability.Build(plan),
            new TransformationAggregateProbability(null, null, double.NaN, double.NaN, [], "AuxiliaryProbabilityFailed"), model.SnapshotFingerprint);
        bool sharedNeow = TransformationAggregateCondition.HasSharedNeow(model.Evaluation);
        bool identityOnly = TransformationAggregateCondition.SharedNeowIdentityOnly(model.Evaluation);
        double? givenNeow = ResolveConditionalProbability(model, plan, sharedNeow);
        var gpu = new TransformationAggregateGpuPlan();
        string failure = "";
        if (preferGpu)
        {
            try { gpu = new(plan, numericalVariant); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { failure = error.ToString(); }
        }
        var survival = probability.StageSurvival is { } p
            ? FamilySurvivalProjection.Resolved(Id, p, probability.Evidence) : FamilySurvivalProjection.Unresolved(Id, probability.Evidence);
        FamilySurvivalProjection Resolve(IReadOnlySet<string> passed) => !sharedNeow || !passed.Contains("N.Neow") ? survival :
            identityOnly && probability.StageSurvival is { } stageProbability
                ? FamilySurvivalProjection.Resolved(Id, probability.IdentityProbability > 0 ? stageProbability / probability.IdentityProbability : 0,
                    "T.GivenSharedNIdentity;CountOpeningOnce")
                : givenNeow is { } conditional ? FamilySurvivalProjection.Resolved(Id, conditional, "T.GivenN;ExistingSameDrawJointOverNMarginal")
                : FamilySurvivalProjection.Unresolved(Id, "T+N.AdditionalPredicateJointUnknown");
        var preparation = new PreparedFilter(Id) {
            AnalyticalCost = new(Id, gpu.Capacity, [], "T.OwnedNumericalWork"), Survival = survival,
            HasConditionalProjections = sharedNeow, SurvivalResolver = Resolve,
            Obligations = [new(Id, model.Authority.PlayerSlotIndex)],
            Issues = failure.Length == 0 ? [] : [new("GpuPreparation", "GpuPlanConstructionFailed", failure)]
        };
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        int players = model.Authority.PlayersCount;
        string identity = model.SnapshotFingerprint;
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        var costs = FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(Id, "CpuCostSnapshot", CpuCostCalibration.Capture, null);
        FamilyPhysicalQuote? CpuRaw(FamilyPhysicalQuoteRequest geometry) => TransformationAggregateWorkEstimate.Cpu(plan, probability, work, geometry, workers);
        string cpuRevision = CpuRevision + plan.RuleRevision;
        var cpu = new FilterBodyDescription(preparation, cpuRevision, profile.ProfileId) {
            InputIdentity = identity, PlayersCount = players, CpuWorkers = workers, SmallTailCpuMatcher = plan.Matches,
            WindowCapacity = 65536, MaximumEntryRootWindowSize = 65536, CpuChunkCapacity = CpuFilterExecution.Capacity,
            PerformanceProjection = compact => CpuFilterExecution.Describe(Id, cpuRevision, workers, 65536, profile.ProfileId, compact),
            Cost = new() {
                CanonicalScope = players == 1 && !plan.UsesModern113, CanonicalWorkShape = _ => FamilyCanonicalCostShape.DescribeTransform(plan, null),
                CalibrationQuote = CpuRaw,
                Quote = (selected, geometry, _) => FamilyCanonicalMeasuredCost.TryDenseQuote(selected, geometry) ??
                    (CpuRaw(geometry) is { } raw ? costs?.Local(raw,
                        selected.ResolveConditionPerformance(geometry.CompactInput).PhysicalImplementationRevision, workers, geometry.CompactInput) ?? raw : null)
            },
            CreateExecution = (selected, _) => new CpuFilterExecution(selected, profile, plan.Matches)
        };
        if (!gpu.Supported) return new(plan, gpu, probability, cpu);
        var gpuPlan = gpu;
        var body = new FilterBodyDescription(preparation, gpuPlan.Revision(false), profile.ProfileId) {
            UsesGpu = true, NumericRequirements = gpuPlan.NumericRequirements,
            InputIdentity = identity, PlayersCount = players, CpuWorkers = preferences.WorkerCount, SmallTailCpuMatcher = plan.Matches,
            WindowCapacity = gpuPlan.Capacity, CpuAlternatives = [cpu],
            PerformanceProjection = compact => new(Id, gpuPlan.Revision(compact), "T.Gpu.Neutral.20260914.v1" + gpuPlan.NumericalRevision,
                1, "FamilyOwned;LocalAggregate;NoLeafPredicate" +
                (gpuPlan.NumericalVariant == GpuNumericalVariant.IntegerRne ? ";IntegerRne;NoNativeFloat64PriceReuse" : ""), true),
            Cost = new() {
                CanonicalScope = players == 1 && !plan.UsesModern113, CanonicalWorkShape = _ => FamilyCanonicalCostShape.DescribeTransform(plan, gpuPlan),
                MinimumComparableInput = _ => gpuPlan.Capacity,
                ObservationRevision = geometry => !geometry.PrivateInput && !geometry.PrivateOutput ? FamilyGpuReadback.TransformationPublicBoundaryRevision : "",
                PublicBoundaryToken = "MeasuredTransformationPublicBoundaryRevision=" + FamilyGpuReadback.TransformationPublicBoundaryRevision,
                PublicBoundaryMeasuredMarker = "CurrentTransformationPublicInvokeHostTransportMeasured",
                Quote = (selected, geometry, _) => {
                    var quote = FamilyCanonicalMeasuredCost.TryDenseQuote(selected, geometry) ??
                        TransformationAggregateWorkEstimate.Gpu(plan, probability, gpuPlan, work, geometry);
                    if (gpuPlan.EntryIdentityTracked && quote is not null)
                        quote = quote with { Evidence = quote.Evidence + ";EntryIdentityRetainedNumericalReference;NoNewEntryBodyMeasurement;NoAssumedIdentitySpeedRatio" };
                    return FamilyGpuReadback.Reference(selected, quote);
                }
            },
            CreateExecution = (selected, _) => CreateGpuExecution(selected, gpuPlan, plan.Matches, profile),
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense | GpuLargeWindowRole.Compact,
            BindPrivate = gpuPlan.NumericalVariant == GpuNumericalVariant.NativeFloat64
                ? (device, input, output) => BindPrivateGpu(gpuPlan, device, input, output) : null
        };
        return new(plan, gpuPlan, probability, body);
    }

    private static IFilterExecution CreateGpuExecution(FilterBodyDescription selected, TransformationAggregateGpuPlan gpuPlan,
        Func<ulong, bool> matches, IRuntimeProfile profile) => new GpuFilterExecution<TransformationAggregateGpuExecutor>(selected,
        device => new(device, gpuPlan), (resource, input, token) => {
            var output = resource.Execute(input, token, out var metrics);
            return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs, metrics.ReadbackMs, metrics.ReadbackBytes);
        }, resource => resource.Dispose(), matches, profile, resource => (resource.Device, resource.SetupMs));

    private static FamilyPrivateGpuExecution BindPrivateGpu(TransformationAggregateGpuPlan gpuPlan, Godot.RenderingDevice device,
        PrivateOrdinalBuffer? input, PrivateOrdinalBuffer? output, FamilyFirstDraw? following = null)
    {
        var resource = new TransformationAggregateGpuExecutor(device, gpuPlan, input, output, following);
        return new(resource, resource.Device, resource.SetupMs, input, output, (batch, count, token) => {
            FamilyCandidateSet? filtered = null;
            TransformationAggregateGpuMetrics metrics;
            if (output is not null) resource.ExecutePrivateStage(batch, count, token, out metrics);
            else filtered = input is null ? resource.Execute(FamilyCandidateSet.Dense(batch), token, out metrics) :
                resource.ExecutePrivate(batch, count, token, out metrics);
            return new(metrics.Output, filtered, metrics.DispatchSyncMs, metrics.ReadbackMs,
                metrics.ReadbackBytes, metrics.CanonicalMs, metrics.Dispatches) { SmallOutput = metrics.SmallOutput };
        });
    }

    internal static FilterBodyDescription? TryCombineDraw(SearchCandidateSource source, FilterBodyDescription t, FilterBodyDescription next)
    {
        if (t.TransformSource is not { AncientFixedPool: true } plan || t.Coverage is not [Id] ||
            !FamilyFirstDraw.CanFollow(source, t, next) || t.HasConditionalProjections ||
            source.Conditional(t.Coverage, t.Survival.SurvivalProbability) is not double rate ||
            !(rate is >= 0 and <= .01)) return null;
        var draw = next.FirstDraw!;
        string id = $"T{next.FamilyId[0]}.Transform" + draw.Group;
        string revision = plan.Revision(true) + ".Shared" + draw.Group + ".v2";
        var prepared = PreparedFilter.Together(id, t, next);
        return new(prepared, revision, t.ProfileId)
        {
            UsesGpu = true, InputModes = FilterInputModes.CompactAbi1, InputIdentity = t.InputIdentity,
            PlayersCount = 1, CpuWorkers = t.CpuWorkers,
            NumericRequirements = t.NumericRequirements, WindowCapacity = t.WindowCapacity,
            LargeWindowRole = t.LargeWindowRole & GpuLargeWindowRole.Compact, MirrorsCpuTail = true,
            SmallTailCpuMatcher = t.SmallTailCpuMatcher is { } tm && next.SmallTailCpuMatcher is { } em
                ? root => tm(root) && em(root) : null,
            PerformanceProjection = _ => new(id, revision, "SharedRoot.TransformAndDraw", 1, "CombinedDispatch", true),
            Cost = new() {
                CanonicalScope = false, PrivateCanonicalScope = false,
                MinimumComparableInput = _ => plan.Capacity,
                Quote = (_, geometry, passed) =>
                {
                    if (!geometry.CompactInput || !geometry.PrivateInput ||
                        FamilyPhysicalQuote.Computation(t, geometry, geometry.CostSnapshot, passed) is not { } entry)
                        return null;
                    // Only a separate count prefix runs before the extra draw.
                    // Otherwise the full T predicate (including packed bounds) runs first.
                    double reach = plan.LocalPrefix?.EstimateReplayFraction() ?? rate;
                    double active = 1 - Math.Pow(1 - reach, 32);
                    double extra = active * NeowWorkEstimate.DirectGpuDrawNanoseconds * entry.GpuCostRatio;
                    return entry with
                    {
                        FamilyId = id, Shape = "T.CompactTransformAndDraw",
                        NanosecondsPerInput = entry.NanosecondsPerInput + extra,
                        Evidence = FormattableString.Invariant($"T.SharedFirstDraw;Active32={active:G9};Reference=") + entry.Evidence,
                        LocalCostSource = "ComponentComposition"
                    };
                }
            },
            BindPrivate = (device, input, output) => BindPrivateGpu(plan, device, input, output, draw)
        };
    }

    private static FamilyPhysicalQuote? TransformationAncientGpuQuote(TransformationAggregateGpuPlan gpuPlan,
        TransformationAncientNumericalPlan.WorkEstimate? estimate, FamilyPhysicalQuoteRequest geometry,
        ScopedTransformationCountPlan.WorkEstimate? scoped = null, ScopedTransformationGeneralPlan? joint = null,
        double? jointSurvival = null)
    {
        if (gpuPlan.NumericalVariant == GpuNumericalVariant.IntegerRne && (geometry.PrivateInput || geometry.PrivateOutput)) return null;
        if (gpuPlan.Frame is { } packed)
        {
            // Same high-word recurrence as the interval kernel. The table
            // also reads every observed slot, even with a cheap exportable
            // prefix. Use the mask slope and charge an original replay on
            // the ambiguous fraction. This is an estimate on both variants.
            int reads = packed.Layers.Views.Length;
            double packedEmission = scoped?.Survival ?? estimate?.Survival ?? jointSurvival ?? 1;
            double ns = (geometry.CompactInput ? .100 : .030) * packed.Streams +
                .004 * (packed.Steps - reads) + .009 * reads +
                packed.ReplayEnvelope * (.12 * packed.Streams + .065 * packed.Steps) + .22 * packedEmission;
            return FamilyCoarsePricing.Gpu(Id, "T.PackedCount", ns, gpuPlan.Capacity, geometry,
                FormattableString.Invariant($"T.PackedCount;Streams={packed.Streams};ReadSlots={reads};Steps={packed.Steps};ReplayEnvelope={packed.ReplayEnvelope:G9};Emission={packedEmission:G9};Reference=RequiredDrawPrefix.Mask;EstimatedNotMeasured"));
        }
        if (gpuPlan.NumericalVariant == GpuNumericalVariant.NativeFloat64 && gpuPlan.LocalPrefix is { } prefix &&
            (scoped?.Survival ?? estimate?.Survival ?? jointSurvival) is { } emissionRate)
        {
            // RTX 4060 Laptop/D3D12. Three interval draws measured .048 ns
            // per dense root and .12 ns after compaction (lookup and decode).
            double replay = prefix.EstimateReplayFraction();
            double fullDraws = scoped?.Draws ?? estimate?.ExpectedDraws ?? joint!.Draws;
            double start = geometry.CompactInput ? .100 : .030;
            double draw = prefix.UsesMask ? .009 : .006;
            double ns = start + .004 * prefix.Skip + draw * prefix.Draws +
                replay * (.12 + .065 * fullDraws) + .22 * emissionRate;
            return FamilyCoarsePricing.Gpu(Id, geometry.CompactInput ? "T.CompactRequiredDrawPrefix" : "T.DenseRequiredDrawPrefix",
                ns, gpuPlan.Capacity, geometry, FormattableString.Invariant($"T.RequiredDrawPrefix.20261212;Skip={prefix.Skip};PrefixDraws={prefix.Draws};Minimum={prefix.Minimum};Mask={prefix.UsesMask};ApproximateReplayFraction={replay:G9};BaseNs={start};PrefixDrawNs={draw};FullDrawEnvelope={fullDraws:G9};Emission={emissionRate:G9};NoPayloadTransport"));
        }
        // Rounded coefficients from independent fixed-pool Dense dispatch
        // slopes. Constant per-dispatch header work cancels at the two input
        // populations. Compact input has no fitted coefficients of its own.
        var (fixedWork, drawWork, emitWork) = gpuPlan.NumericalVariant == GpuNumericalVariant.IntegerRne
            ? (0.09, 0.035, 0.45) : (0.12, 0.06, 0.22);
        if (joint is not null)
        {
            // Existing numerical anchors, with a full-draw upper work estimate
            // until the generic kernel has its own stopping-time calibration.
            double ns = fixedWork * joint.StreamCount + drawWork * (joint.Draws + joint.CounterUpdates) + emitWork * (jointSurvival ?? 1);
            return FamilyCoarsePricing.Gpu(Id, "T.ScopedJoint", ns, gpuPlan.Capacity, geometry,
                FormattableString.Invariant($"FullDraws={joint.Draws};Streams={joint.StreamCount};MeanFullDrawCounterUpdates={joint.CounterUpdates:G9};UncalibratedJointKernel;Reference=T.AncientFixedPool.DenseDispatchSlope.20261121;NoPayloadTransport"));
        }
        if (scoped is { } count)
        {
            if (gpuPlan.ScopedCountInterval && gpuPlan.NumericalVariant == GpuNumericalVariant.NativeFloat64 &&
                !geometry.CompactInput)
            {
                // One counted interval in one stream. Its dispatch slope was
                // measured separately from sparse ordinal lookup and host costs.
                double intervalNs = .08 + .01 * count.Draws + emitWork * count.Survival;
                return FamilyCoarsePricing.Gpu(Id, "T.ScopedCountInterval", intervalNs, gpuPlan.Capacity, geometry,
                    FormattableString.Invariant($"T.DenseCountInterval.20261207;ExpectedDraws={count.Draws:G9};ExpectedEmission={count.Survival:G9};SingleStream;NoSlotLookup;DenseDispatchSlope;NoPayloadTransport"));
            }
            // Rounded dense D3D12 dispatch slopes for scoped draw blocks.
            // FP64 retains the single-pool emission anchor because the new
            // samples cannot isolate that term from the number of draws.
            var (streamNs, drawNs, emitNs) = gpuPlan.NumericalVariant == GpuNumericalVariant.IntegerRne
                ? (0.08, 0.028, 0.16) : (0.04, 0.065, emitWork);
            double ns = streamNs * Math.Max(1, count.Streams) + drawNs * count.Draws + emitNs * count.Survival;
            return FamilyCoarsePricing.Gpu(Id, "T.ScopedStreamCount", ns, gpuPlan.Capacity, geometry,
                FormattableString.Invariant($"{ScopedTransformationCountPlan.WorkEstimate.Evidence};ExpectedDraws={count.Draws:G9};ExpectedStreamStarts={count.Streams:G9};ExpectedEmission={count.Survival:G9};NumericalVariant={gpuPlan.NumericalVariant};Reference=T.ScopedStreamCount.DenseDispatchSlope.20261124;InputAnchor=196608..1048576;StreamStartNs={streamNs:G3};DrawNs={drawNs:G3};EmitNs={emitNs:G3};NoPayloadTransport") +
                (geometry.CompactInput ? ";CompactUsesDenseReference" : ""));
        }
        if (estimate is not { } work) return null;
        double emission = work.Survival ?? 1;
        double nanoseconds = fixedWork + drawWork * work.ExpectedDraws + emitWork * emission;
        return FamilyCoarsePricing.Gpu(Id, "T.AncientFixedPool", nanoseconds, gpuPlan.Capacity, geometry,
            FormattableString.Invariant($"{work.Evidence};ExpectedDraws={work.ExpectedDraws:G9};ExpectedEmission={emission:G9};NumericalVariant={gpuPlan.NumericalVariant};Anchor=T.AncientFixedPool.DenseDispatchSlope.20261121;InputAnchor=196608..1048576;EightIndependentShapes;NoPayloadTransport") +
            (geometry.CompactInput ? ";CompactUsesDenseReference;CompactNumericSlopeUnmeasured" : ""));
    }

    // Keep model-only preparation delegates outside the body factory's closure.
    private static double? ResolveConditionalProbability(SearchModel model, TransformationAggregateNumericalPlan plan, bool sharedNeow) =>
        plan.Closed && plan.Neow is not null && sharedNeow
            ? FamilyAuxiliaryEvidence.Read<double?>(Id, "ConditionalProbability", () => TransformationAggregateProbability.Conditional(
                TransformationAggregateProbability.SharedNeowJoint(model, plan),
                new NeowFamilyProjections(model, NeowReplayPlan.Compile(model, false), false, null).Survival(new HashSet<string>()).SurvivalProbability),
                null, model.SnapshotFingerprint) : null;
}
