using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static class ReplayEvidence
{

    // Diagnostic receipts are not imported replay DTOs. Do not send anonymous
    // evidence through ProductionSearchReplay.Write's strict DTO roundtrip.
    internal static void WriteEvidence(string path, object? value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, ProductionSearchReplay.JsonOptions));

    internal static void FlushReceipt(StreamWriter writer)
    {
        writer.Flush();
        if (writer.BaseStream is FileStream file) file.Flush(flushToDisk: true);
    }

    internal sealed record Invocation(string FamilyId, string Type, string[] Coverage, bool UsesGpu,
        string PhysicalRevision, string NumericRequirements, int? Batches, long? Inputs, long? Outputs,
        bool? Faulted, Invocation[] Children)
    { public string ObservationScope { get; init; } = ""; }

    private static Invocation Describe(FilterBodyDescription body, ProductionSearchSession? session)
    {
        var observation = session?.CaptureFilterObservation(body);
        return new(body.FamilyId, body.GetType().FullName!, body.Coverage.ToArray(),
            body.UsesGpu, observation?.Condition.PhysicalImplementationRevision ?? body.ConditionPerformance.PhysicalImplementationRevision,
            body.GpuNumericRequirements.ToString(), observation?.PhysicalBatchCount,
            observation?.InputCandidates, observation?.OutputCandidates, session?.IsFilterExecutionFaulted(body),
            body.PhysicalBodies.Select(child => Describe(child, session)).ToArray())
        {
            ObservationScope = session is null ? "PreparedBodyDeclaration;NoExecutionObserved" :
                "SessionCompletedWorkObserver;NullFaultStateMeansNoDirectRuntimeHandle"
        };
    }

    private static IEnumerable<Invocation> Flatten(IEnumerable<Invocation> rows) =>
        rows.SelectMany(row => new[] { row }.Concat(Flatten(row.Children)));

    internal static Invocation[] WriteInvocationReceipt(ProductionSearchSession session, string output,
        string label, bool compatNoFp64, FamilyGpuInitializationSnapshot? ownerInitialization = null)
    {
        var plan = session.ExecutionPlan;
        var rows = plan.OrderedFamilies.Select(body => Describe(body, session)).ToArray();
        var actualDevice = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        WriteEvidence(Path.Combine(output, label + ".invocations.json"), new
        {
            ForceNoFp64 = compatNoFp64, ActualDevice = actualDevice,
            DeviceInitialization = ownerInitialization ?? FamilyDeviceProfileFoundation.Initialization.Capture(),
            plan.PlanId, RankingAuthority = plan.RankingAuthority.ToString(), plan.DecisionEvidence, plan.MissingEvidence,
            plan.FilterRemainders, plan.FinalValidationSkipped, plan.ExpectedFamilyPipelineMsPerRoot,
            // Already selected public units, including those later bound into
            // private transport. This receipt performs no quoting or execution.
            PublicUnitReferences = FamilySearchEtaProjectorV1.EstimationStages(plan).Select(stage => new {
                stage.Family.FamilyId, stage.Coverage, stage.CompactAbi1Input,
                ExpectedInputFraction = double.IsFinite(stage.ExpectedInputFraction) ? (double?)stage.ExpectedInputFraction : null,
                Survival = stage.Survival is { } survival && double.IsFinite(survival) ? (double?)survival : null,
                PerInputTimeMs = stage.PerInputTimeMs is { } time && double.IsFinite(time) ? (double?)time : null,
                PhysicalRevision = stage.Performance.PhysicalImplementationRevision,
                PerformanceEvidence = stage.Performance.Evidence,
                Scope = "SelectedPublicUnitReference;NotPrivateTransportMeasurement",
                NonFiniteValuesReportedAsNull = true
            }).ToArray(),
            Invocations = rows, RequirementEvidence = "Declared requirements of actual selected bodies; assembled-source and SPIR-V hashes recorded separately by CompileShader; no bytecode capability inspection",
            TargetMetalExecutionClaimed = false, ThroughputClaimed = false
        });
        if (compatNoFp64 && Flatten(rows).Any(row => row.UsesGpu &&
            (row.NumericRequirements.Contains("Float64", StringComparison.Ordinal) ||
             row.NumericRequirements.Contains("Unspecified", StringComparison.Ordinal))))
            throw new InvalidDataException("CompatibilityHost.SelectedGpuRequiresFloat64OrUnspecified");
        return rows;
    }
}
