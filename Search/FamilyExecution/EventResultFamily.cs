using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record EventResultPreparation(EventResultFamilyPlan Plan, FilterBodyDescription Body);

// Root-local event facts and immutable numerical preparation, independent of a
// search lifetime. World occurrence and final full-request judgment stay separate.
internal static partial class EventResultFamily
{
    internal const string Id = "E.EventResult";
    internal static bool TryCreate(SearchModel model, FilterExecutionPreferences preferences,
        out FilterBodyDescription? body, bool preferGpu = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        bool accepted = TryPrepare(model, preferences, out var preparation, preferGpu, numericalVariant);
        body = preparation?.Body;
        return accepted;
    }

    internal static bool TryPrepare(SearchModel model, FilterExecutionPreferences preferences,
        out EventResultPreparation? result, bool preferGpu = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        result = null;
        if (model.Evaluation.EventResultConditions.Count == 0) return false;
        var plan = new EventResultFamilyPlan(model, preferGpu, numericalVariant)
        {
            RequiredPair = preferences.Source.EventPair
        };
        var firstDraw = FamilyAuxiliaryEvidence.Read<FamilyFirstDraw?>(Id, "FirstDraw",
            plan.CompileFirstDraw, null, model.SnapshotFingerprint);
        bool supplied = preferences.Source.Supplies(firstDraw) && plan.RequiredPair is null;
        var crystal = (!plan.GpuSupported || supplied) && model.Evaluation.EventResultConditions.Any(c =>
            c.Kind == EventResultConditionKind.CrystalSphereRewards)
            ? FamilyAuxiliaryEvidence.Read<CrystalCardWindow?>(Id, "CardOffsetWindow",
                () => CrystalCardWindow.Prepare(model), null, model.SnapshotFingerprint) : null;
        if (plan.Conditions.Length == 0 && crystal is null) return false;
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        var authority = FilterPricingAuthority.From(model);
        string identity = model.SnapshotFingerprint;
        var preparation = new PreparedFilter(Id) {
            AnalyticalCost = new(Id, plan.Capacity, [], "EventLocalExpectedWorkUnavailable"),
            Survival = plan.Survival,
            Obligations = [new(Id, model.Authority.PlayerSlotIndex)],
            Remainders = Semantics.CustomWorldRules.ClearsDeck(model.CompiledSearch.Context.AppliedCustomRun) &&
                model.Evaluation.EventResultConditions.Any(c => Semantics.EventResultTransformSemantics.IsTransform(c.Kind))
                ? [Id + ":CustomRun.EventInitialBasicsRemoved"] : [],
            Issues = plan.GpuPreparationFailureDetail.Length == 0 ? [] :
                [new("GpuPreparation", "GpuPlanConstructionFailed", plan.GpuPreparationFailureDetail)]
        };
        var compiled = EventResultCpuPlan.TryCompile(model, plan);
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        if (crystal is not null && supplied)
        {
            result = new(plan, PrepareCpu(preparation, plan, null, authority, profile, identity, workers, crystal,
                suppliedDensity: preferences.Source.Covers([Id]) ? preferences.Source.Density : 1));
            return true;
        }
        var ordinary = PrepareCpu(preparation, plan, null, authority, profile, identity, workers, crystal, firstDraw);
        var cpu = compiled is null ? ordinary : PrepareCpu(preparation, plan, compiled, authority, profile, identity, workers, crystal);
        if (!plan.GpuSupported) { result = new(plan, cpu); return true; }
        bool finalHeader = plan.NumericalVariant == GpuNumericalVariant.NativeFloat64;
        string ruleRevision = plan.Authority.UsesChildShuffle ? ".Modern113" : "";
        if (plan.HasLocalOpportunities) ruleRevision += ".EventLocalRewards.v1";
        if (plan.RequiredPair is not null) ruleRevision += ".RequiredPair.v1";
        ruleRevision += ".OrdinalPrefix.v1";
        if (plan.UsesTransformIntervals) ruleRevision += ".TransformIntervals.20261213.v2";
        var body = new FilterBodyDescription(preparation, "E.EventResult.Gpu.Whitelist" + ruleRevision, model.ProfileId) {
            UsesGpu = true, InputIdentity = identity, PlayersCount = model.Authority.PlayersCount,
            CpuWorkers = preferences.WorkerCount, WindowCapacity = plan.Capacity,
            NumericRequirements = plan.GpuNumericRequirements,
            MirrorsCpuTail = finalHeader,
            EventTransformSource = finalHeader && plan.UsesTransformIntervals ? plan : null,
            FirstDraw = firstDraw,
            SmallTailCpuMatcher = cpu.SmallTailCpuMatcher,
            CpuAlternatives = compiled is null ? [ordinary] : [cpu, ordinary],
            PerformanceProjection = compact => new(Id,
                $"E.EventResult.Gpu.Whitelist.{(compact ? "CompactAbi1" : "Dense")}.CanonicalAbi1Ready.20260919.v1" +
                    (plan.NumericalVariant == GpuNumericalVariant.IntegerRne ? ".IntegerRne.20261025.v1" : "") +
                    (plan.UsesTransformIntervals ? "" : ".RequestMasks.20261231.v2") + ruleRevision +
                    (!compact && plan.UsesTransformIntervals ? ".PairedSuffixTiles.20261213.v2" : "") + GpuRngRotation.Revision,
                "E.EventResult.Neutral.20260907.v1", 1, plan.NumericalVariant == GpuNumericalVariant.IntegerRne
                    ? "NoAcceptedWithinPathCurve;CanonicalAbi1Ready;PhysicalQuoteUnavailable=UnmeasuredIntegerRneVariant"
                    : "NoAcceptedWithinPathCurve;CanonicalAbi1Ready", true),
            Cost = new() {
                MinimumComparableInput = compactInput => plan.Capacity,
                PartyChild = new(Math.Max(1, plan.Conditions.Sum(c => c.Kind is EventResultConditionKind.MorphicGroveGroupInitialBasicsContains ? 5 : c.Kind > EventResultConditionKind.MorphicGroveGroupInitialBasicsContains ? 3 : 1)),
                    !plan.HasLocalOpportunities && !plan.Authority.UsesChildShuffle && plan.NumericalVariant != GpuNumericalVariant.IntegerRne,
                    plan.NumericalVariant == GpuNumericalVariant.IntegerRne ? ".IntegerRne.20261025.v1" : ""),
                CanonicalScope = authority.PlayersCount == 1 && !plan.HasLocalOpportunities && !plan.Authority.UsesChildShuffle,
                CanonicalWorkShape = _ => FamilyCanonicalCostShape.DescribeEvent(plan),
                PrivateOutputRevision = finalHeader ? EventResultFamilyGpuExecutor.FinalPrivateHeaderRevision : "",
                PrivateOutputPathSuffix = finalHeader ? ".PrivateFinalHeaderReadback" : "",
                Quote = (selected, geometry, _) => {
                    var quote = FamilyCanonicalMeasuredCost.TryDenseQuote(selected, geometry) ??
                        (plan.Authority.UsesChildShuffle || plan.HasLocalOpportunities || plan.UsesTransformIntervals &&
                            plan.NumericalVariant == GpuNumericalVariant.NativeFloat64 ? null : EventResultPhysicalPricing.Quote(plan, geometry)) ??
                        EventResultWorkEstimate.Gpu(plan, geometry);
                    if (!plan.UsesTransformIntervals && quote is not null)
                        quote = quote with { Evidence = quote.Evidence + ";RequestMasksRetainedNumericalReference;NoNewBodyMeasurement" };
                    return FamilyGpuReadback.Reference(selected, geometry.PrivateOutput && finalHeader && quote is not null
                        ? quote with { Evidence = quote.Evidence + ";RetainedNumericalEstimate;PrivateFinalHeaderTransportUnmeasured" } : quote);
                }
            },
            CreateExecution = (selected, _) => new GpuFilterExecution<EventResultFamilyGpuExecutor>(selected,
                device => new(device, plan), (resource, input, token) => {
                    var output = resource.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs, metrics.ReadbackMs, metrics.ReadbackBytes);
                }, resource => resource.Dispose(), plan.WithPair(plan.Reference), profile, resource => (resource.Device, resource.SetupMs)),
            LargeWindowRole = GpuLargeWindowRole.Dense | GpuLargeWindowRole.Compact,
            SupportsStandaloneLargeWindow = true,
            BindPrivate = !finalHeader ? null : (device, input, output) => BindPrivate(plan, device, input, output)
        };
        result = new(plan, body);
        return true;
    }

    private static FamilyPrivateGpuExecution BindPrivate(EventResultFamilyPlan plan, Godot.RenderingDevice device,
        PrivateOrdinalBuffer? input, PrivateOrdinalBuffer? output, TransformationCountPrefix? precheck = null)
    {
        var resource = new EventResultFamilyGpuExecutor(device, plan, input, output, precheck);
        return new(resource, resource.Device, resource.SetupMs, input, output, (batch, count, token) =>
        {
            FamilyCandidateSet? filtered = null; EventResultFamilyGpuMetrics metrics;
            if (output is not null) resource.ExecutePrivateStage(batch, count, token, out metrics);
            else filtered = input is null ? resource.Execute(FamilyCandidateSet.Dense(batch), token, out metrics) :
                resource.ExecutePrivate(batch, count, token, out metrics);
            return new(metrics.Output, filtered, metrics.DispatchSyncMs, metrics.ReadbackMs,
                metrics.ReadbackBytes, metrics.CanonicalMs, metrics.Dispatches) { SmallOutput = metrics.SmallOutput };
        });
    }

    // A required pair leaves few lanes active. Test the same necessary draw
    // count as the next transformation before emitting each ordinal. The next
    // stage retains the entire transformation obligation and its own replay.
    internal static FilterBodyDescription? TryPrecheckTransform(FilterBodyDescription e, TransformationCountPrefix prefix)
    {
        if (e is not { Coverage: [Id], EventTransformSource: { } plan } ||
            e.Survival.SurvivalProbability is not (> 0 and <= .0005)) return null;

        const string id = "ET.EventTransformPrefix";
        string revision = e.PhysicalRevision + ".RequiredDrawPrefix.20261213.v1" + GpuRngRotation.Revision;
        var prepared = new PreparedFilter(id)
        {
            Coverage = e.Coverage, Obligations = [.. e.Preparation.EffectiveObligations],
            Remainders = e.Preparation.Remainders, Issues = e.Preparation.Issues,
            Survival = FamilySurvivalProjection.Unresolved(id, "FullTransformStillRequired")
        };
        return new(prepared, revision, e.ProfileId)
        {
            UsesGpu = true, InputModes = FilterInputModes.Dense, InputIdentity = e.InputIdentity,
            PlayersCount = 1, CpuWorkers = e.CpuWorkers,
            NumericRequirements = e.NumericRequirements, WindowCapacity = e.WindowCapacity,
            LargeWindowRole = e.LargeWindowRole & GpuLargeWindowRole.Dense,
            PrecheckedDraws = prefix, MirrorsCpuTail = true, SmallTailCpuMatcher = e.SmallTailCpuMatcher,
            PerformanceProjection = _ => new(id, revision, "SharedRoot.EventBeforeTransform", 1, "RequiredDrawPrefix", true),
            BindPrivate = (device, input, output) => BindPrivate(plan, device, input, output, prefix)
        };
    }

    private static Func<ulong, bool> CreateMatcher(EventResultFamilyPlan plan)
    {
        var reported = new System.Collections.Concurrent.ConcurrentDictionary<EventResultConditionKind, byte>();
        return root => plan.MatchesObserved(root, (kind, cause) => {
            if (reported.TryAdd(kind, 0))
                RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation(
                    "EventResultFilterIncomplete", nameof(EventResultFamilyPlan), "Filter." + kind,
                    "issues.filter_incomplete", $"condition={kind};cause=E.ReferenceAuthorityUnavailable:{cause};retained=true;filterDecision=Unknown;matchClaimed=false");
        });
    }
}
