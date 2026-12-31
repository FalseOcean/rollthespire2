using System.Diagnostics;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Ui.Pages.Search;

// Captured/compiled authority enters here on the main thread. Everything below
// is numerical: no model capture, Godot controls, GPU dispatch or live RunState.
internal sealed record WorkbenchProbabilityPreview(
    JointSelectivityResult Joint,
    SearchProbabilityQuickView? View,
    FamilySearchEtaProjectionV1? Eta,
    IReadOnlyDictionary<string, (double? Cpu, double? Gpu)> Costs,
    JointSelectivityResult? Map,
    IReadOnlyDictionary<EventResultSearchCondition, (SearchSelectivityEstimate Estimate, double? Cpu, double? Gpu)> Events,
    IReadOnlyList<string> Issues)
{
    internal IReadOnlyList<string> AutomaticFamilyOrder { get; init; } = [];
    internal IReadOnlyList<string> FamilyOrder { get; init; } = [];
    internal IReadOnlySet<string> DenseFirstOrderUnits { get; init; } = new HashSet<string>();
    internal (double Low, double High)? CrystalBranchRange { get; init; }
    internal string OrderIssue { get; init; } = "";
    internal bool VariantRestrictsActs { get; init; }
    internal bool VariantRestrictsEvents { get; init; }
    internal int VariantUnknownPrefix { get; init; }
    internal bool? TransformUsesGpu { get; init; }
    internal double? KnownConditionProbability { get; init; }

    internal static WorkbenchProbabilityPreview Compute(CompiledSearch compiled, int target, int workers, bool cpuOnly,
        IReadOnlyList<string>? manualFamilyOrder = null, MapLossyOptions? mapLossy = null, int gpuRootBatchSize = 0, bool useCompatibleSeedHash = false,
        (PreparedSearch Request, FamilySearchEtaProjectionV1 Eta)? run = null,
        SearchSeedRange seedRange = SearchSeedRange.Natural, bool allowMappedCandidates = false, bool showBlockedSeeds = false)
    {
        var input = SearchSelectivityInput.From(compiled);
        var joint = JointSelectivityEstimator.EstimateQuery(input);
        var costs = new Dictionary<string, (double? Cpu, double? Gpu)>();
        var events = new Dictionary<EventResultSearchCondition, (SearchSelectivityEstimate, double?, double?)>();
        var issues = new List<string>();
        // Party probability rows have their own presentation. Cost and ETA use
        // the same registered/selected unit consumers for both request kinds.
        var view = compiled.Context.Party is null ? SearchProbabilityPresentationBuilder.Build(compiled, joint) : null;
        var q = compiled.NormalizedQuery;
        FamilySearchEtaProjectionV1? eta = null;
        string[] automaticOrder = [], order = [], denseFirst = [];
        string orderIssue = "";
        bool orderResolved = false;
        bool variantRestrictsActs = false, variantRestrictsEvents = false;
        bool? transformUsesGpu = null;
        int variantUnknownPrefix = 0;
        try
        {
            var execution = run is { } frozen ? SearchPreparationResult.Accepted(frozen.Request) : SearchPreparationCompiler.Compile(compiled,
                new("000000000000", long.MaxValue, target, workers, ManualFamilyOrder: manualFamilyOrder, MapLossy: mapLossy,
                    GpuRootBatchSize: gpuRootBatchSize, UseCompatibleSeedHash: useCompatibleSeedHash,
                    SeedRange: seedRange, AllowMappedCandidates: allowMappedCandidates, ShowBlockedSeeds: showBlockedSeeds)
                { CpuOnly = cpuOnly });
            if (execution.Success && execution.Plan is { } request)
            {
                bool? gpu = cpuOnly ? false : null;
                var numerics = cpuOnly ? null : FamilyGpuNumerics.Preview();
                bool float64 = numerics?.Float64 ?? false, int64 = numerics?.Int64 ?? true;
                IReadOnlyList<FilterBodyDescription>? registered = null;
                var selected = run?.Eta.Plan ?? FamilyExecutionCoordinator.PlanWithRegisteredFamilies(
                    request, gpu, float64, int64, out registered);
                var transform = compiled.Context.Party is null ? selected.ExecutionOrderUnits.FirstOrDefault(unit =>
                    unit.FamilyId == TransformationAggregateFamily.Id) : null;
                transformUsesGpu = transform?.UsesGpu;
                order = selected.ExecutionOrderUnits.Select(FamilyExecutionCoordinator.FamilyOrderKey).ToArray();
                denseFirst = selected.ExecutionOrderUnits.Where(FamilyExecutionCoordinator.IsDenseOnlyFamilyOrderUnit)
                    .Select(FamilyExecutionCoordinator.FamilyOrderKey).ToArray();
                orderResolved = true;
                if (manualFamilyOrder is not { Count: > 0 }) automaticOrder = order;
                else if (run is null)
                {
                    try
                    {
                        var automatic = FamilyExecutionCoordinator.Plan(request with
                        { RunOptions = request.RunOptions with { ManualFamilyOrder = null } }, gpu, float64, int64);
                        automaticOrder = automatic.ExecutionOrderUnits.Select(FamilyExecutionCoordinator.FamilyOrderKey).ToArray();
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        RuntimeIssueLedger.Current.Record(error, "WorkbenchAutomaticOrderEstimateFailed", "WorkbenchProbabilityPreview", "FamilyOrder",
                            "runtime.issue.workbench_cost_failed", RuntimeIssueSeverity.Warning);
                        issues.Add("workbenchAutomaticOrderUnavailable=" + error.Message);
                    }
                }
                // The prepared model uses Exact fidelity. A partial or failed preview
                // keeps the ETA's independent opportunity to price the query.
                var etaProbability = input.ProjectionFidelity == ProjectionFidelity.Exact && joint.JointlyPriced
                    ? joint : null;
                eta = run?.Eta ?? FamilySearchEtaProjectorV1.Project(
                    SearchEstimationPreparation.ForRun(request, selected, etaProbability), selected);
                var variant = FamilySearchEtaProjectorV1.EstimationStages(eta.Plan)
                    .FirstOrDefault(stage => stage.Family.FamilyId == VariantOpeningFamily.Id)?.Family.Preparation;
                if (variant is not null)
                {
                    if (variant.Obligations.Any(obligation => obligation.Domain == VariantOpeningFamily.Id) &&
                        request.Model.VariantOpening is { } preparation)
                    {
                        variantRestrictsActs = preparation.Acts.Any(row => row.ExplicitAllowed.Count > 0);
                        variantRestrictsEvents = preparation.Acts.Any(row => row.Evidence.Any(evidence =>
                            evidence.Contains("PositiveEventMembershipImpossible", StringComparison.Ordinal)));
                    }
                    variantUnknownPrefix = variant.Obligations.Where(obligation => obligation.Domain == InitialRoomsInvocation.UnknownCoverage)
                        .Select(obligation => obligation.ThroughOrdinal ?? 0).DefaultIfEmpty(0).Max();
                }
                var calibration = GpuCostCalibration.Capture();
                var geometry = new FamilyPhysicalQuoteRequest(false, false, 1 << 20);
                registered ??= FamilyExecutionCoordinator.CreateRegisteredFamilies(request, gpu, float64, int64);
                foreach (var family in registered)
                {
                    costs[family.FamilyId] = FamilyAuxiliaryEvidence.Read<(double? Cpu, double? Gpu)>(
                        nameof(WorkbenchProbabilityPreview), "FamilyCost:" + family.FamilyId, () =>
                    {
                        if (family.FamilyId == TransformationAggregateFamily.Id && transform is not null)
                        {
                            var ns = FamilyPhysicalQuote.Computation(transform, geometry, calibration)?.NanosecondsPerInput;
                            return transform.UsesGpu ? (null, ns) : (ns, null);
                        }
                        var cpu = QuoteConfiguredCpu(family, workers, calibration);
                        var gpu = !cpuOnly && family.ConditionPerformance.UsesGpu
                            ? FamilyPhysicalQuote.Computation(family, geometry, calibration) : null;
                        return (cpu?.NanosecondsPerInput, gpu?.NanosecondsPerInput);
                    }, (null, null), compiled.SemanticFingerprint);
                }
            }
            else orderIssue = execution.Issue;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RuntimeIssueLedger.Current.Record(ex, "WorkbenchCostEstimateFailed", "WorkbenchProbabilityPreview", "FamilyCost",
                "runtime.issue.workbench_cost_failed", RuntimeIssueSeverity.Warning);
            issues.Add("workbenchCostUnavailable=" + ex.Message);
            if (!orderResolved) orderIssue = ex.Message;
        }
        JointSelectivityResult? map = q.StandardMaps.Count == 0 && q.StandardMapRoutes.Count == 0 && q.ElitePrefixResearch is null ? null :
            compiled.Context.Party is not null ? StandardMapProbabilityEstimator.EstimateParty(input) :
                JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(SearchCompiler.Compile(
                    SearchQuery.Empty with { StandardMaps = q.StandardMaps, StandardMapRoutes = q.StandardMapRoutes,
                        ElitePrefixResearch = q.ElitePrefixResearch }, compiled.Context)));
        foreach (var c in q.EventResultConditions)
        {
            var estimate = FamilyAuxiliaryEvidence.Read(nameof(WorkbenchProbabilityPreview), "EventProbability:" + c.Kind,
                () => EventResultProbabilityEstimator.EstimateSingle(input, c),
                SearchSelectivityEstimate.Unpriced("Probability.EventResult.EstimationFailed", "Event probability unavailable."),
                compiled.SemanticFingerprint);
            double? cpuNs = null, gpuNs = null;
            try
            {
                var single = SearchCompiler.Compile(q with { EventResultConditions = [c] }, compiled.Context);
                var request = SearchPreparationCompiler.Compile(single, new("000000000000", 1 << 20, 1, workers));
                if (request.Plan is { } plan && EventResultFamily.TryCreate(plan.Model, FilterExecutionPreferences.From(plan.RunOptions), out var family) && family is not null)
                {
                    var calibration = GpuCostCalibration.Capture();
                    var cpu = QuoteConfiguredCpu(family, workers, calibration);
                    var geometry = new FamilyPhysicalQuoteRequest(false, false, 1 << 20);
                    var gpu = !cpuOnly && family.ConditionPerformance.UsesGpu
                        ? FamilyPhysicalQuote.Computation(family, geometry, calibration) : null;
                    cpuNs = cpu?.NanosecondsPerInput; gpuNs = gpu?.NanosecondsPerInput;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                RuntimeIssueLedger.Current.Record(ex, "WorkbenchEventQuoteFailed", "WorkbenchProbabilityPreview", "EventQuote",
                    "runtime.issue.workbench_event_quote_failed", RuntimeIssueSeverity.Warning);
                issues.Add("workbenchEventQuoteUnavailable=" + ex.Message);
            }
            events[c] = (estimate, cpuNs, gpuNs);
        }
        (double Low, double High)? crystalRange = null;
        var crystalRows = q.EventResultConditions.Where(c => c.Kind == EventResultConditionKind.CrystalSphereRewards).ToArray();
        if (crystalRows.Length > 1)
            crystalRange = FamilyAuxiliaryEvidence.Read<(double Low, double High)?>(nameof(WorkbenchProbabilityPreview),
                "CrystalBranchProbabilityRange", () =>
                {
                    CrystalSphereProbability.Estimate(input, crystalRows, out var range);
                    return range;
                }, null, compiled.SemanticFingerprint);
        return new(joint, view, eta, costs, map, events, issues) {
            CrystalBranchRange = crystalRange,
            KnownConditionProbability = PartialQueryProbability.Estimate(compiled, joint),
            AutomaticFamilyOrder = automaticOrder, FamilyOrder = order,
            DenseFirstOrderUnits = denseFirst.ToHashSet(StringComparer.Ordinal), OrderIssue = orderIssue,
            VariantRestrictsActs = variantRestrictsActs, VariantRestrictsEvents = variantRestrictsEvents,
            VariantUnknownPrefix = variantUnknownPrefix, TransformUsesGpu = transformUsesGpu
        };
    }

    // Match the execution budget. A lower worker count's reference cannot
    // describe this configuration when its own applicable quote is missing.
    private static FamilyPhysicalQuote? QuoteConfiguredCpu(FilterBodyDescription family, int workers, GpuCostSnapshot costs)
    {
        IEnumerable<FilterBodyDescription> bodies = family.CpuAlternatives.Count > 0 ? family.CpuAlternatives :
            family.UsesGpu ? [] : [family];
        return bodies
            .Where(body => body.CpuWorkers == Math.Clamp(workers, 1, 32))
            .Select(f => FamilyPhysicalQuote.Computation(f, new(false, false, 1 << 20), costs))
            .Where(c => c is { NanosecondsPerInput: > 0 })
            .OrderBy(c => c!.NanosecondsPerInput).FirstOrDefault();
    }
}

// One running estimate plus the newest requested snapshot. Rapid edits replace
// the pending request; an old completion can never overwrite the current query.
internal sealed class WorkbenchProbabilityPreviewQueue
{
    internal sealed record Request(string Key, CompiledSearch Compiled, int Target, int Workers, bool CpuOnly,
        IReadOnlyList<string>? ManualFamilyOrder = null, MapLossyOptions? MapLossy = null, int GpuRootBatchSize = 0, bool UseCompatibleSeedHash = false,
        (PreparedSearch Request, FamilySearchEtaProjectionV1 Eta)? Run = null,
        SearchSeedRange SeedRange = SearchSeedRange.Natural, bool AllowMappedCandidates = false, bool ShowBlockedSeeds = false);
    internal sealed record Completion(Request Request, WorkbenchProbabilityPreview? Preview, Exception? Error, double Milliseconds);
    private readonly Func<Request, WorkbenchProbabilityPreview> _compute;
    private Request? _latest;
    private Task<Completion>? _running;

    internal WorkbenchProbabilityPreviewQueue(Func<Request, WorkbenchProbabilityPreview>? compute = null) =>
        _compute = compute ?? (r => WorkbenchProbabilityPreview.Compute(r.Compiled, r.Target, r.Workers, r.CpuOnly,
            r.ManualFamilyOrder, r.MapLossy, r.GpuRootBatchSize, r.UseCompatibleSeedHash, r.Run,
            r.SeedRange, r.AllowMappedCandidates, r.ShowBlockedSeeds));

    internal void Submit(Request request)
    {
        _latest = request;
        if (_running is null) Start(request);
    }

    internal bool HasCompletion => _running is { IsCompleted: true };

    internal void Invalidate() => _latest = null;

    internal bool TryTake(out Completion? completion)
    {
        completion = null;
        if (_running is not { IsCompleted: true }) return false;
        var finished = _running.GetAwaiter().GetResult();
        _running = null;
        if (ReferenceEquals(finished.Request, _latest)) completion = finished;
        else if (_latest is { } next) Start(next);
        return completion is not null;
    }

    private void Start(Request request)
    {
        _running = Task.Run(() =>
        {
            long start = Stopwatch.GetTimestamp();
            try { return new Completion(request, _compute(request), null, Stopwatch.GetElapsedTime(start).TotalMilliseconds); }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException)
                    RuntimeIssueLedger.Current.Record(ex, "WorkbenchProbabilityPreviewFailed", "WorkbenchProbabilityPreviewQueue", "Worker",
                        "runtime.issue.workbench_probability_failed", correlationId: request.Key);
                return new Completion(request, null, ex, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        });
    }
}
