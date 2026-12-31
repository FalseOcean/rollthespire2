using RolltheSpire2.Bootstrap;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
    internal static FamilyExecutionPlan PlanSimpleSingleplayer(PreparedSearch request,
        IReadOnlyList<FilterBodyDescription> registered, NeowReplayPlan? replay, bool gpuAvailable, bool allowFloat64Units)
    {
        var model = request.Model;
        var preferences = FilterExecutionPreferences.From(request);
        IReadOnlyList<FilterBodyDescription> bodies = gpuAvailable ? registered : CpuAllocation(registered);
        FilterBodyDescription? denseEntry = null;
        var fused = new List<FilterBodyDescription>(2);
        if (gpuAvailable && allowFloat64Units)
        {
            // A coupled Dense-only accelerator stays one whole numerical unit.
            // Its local choice never prices the independent Search suffix.
            denseEntry = FamilyAuxiliaryEvidence.Read<FilterBodyDescription?>(nameof(FamilyExecutionCoordinator),
                "DenseEntryUnit", () =>
                    BonesCapsuleAllocation.TryCreateDefaultUnit(model, preferences, bodies, out var bones, replay) ? bones :
                    DirectCapsuleAllocation.TryCreateDefaultUnit(model, preferences, bodies, out var direct, replay) ? direct : null,
                null, request.SnapshotFingerprint);
        }
        // Reuse the existing whole numerical bodies. Their complete logical
        // Coverage competes in the same greedy walk as the independent units.
        // Restricted/integer registration must never reconstruct a native body.
        if (denseEntry is null && gpuAvailable && bodies.Any(body => body.FamilyId == "N.Neow" && body.UsesGpu) &&
            bodies.Any(body => body.FamilyId is TransformationAggregateFamily.Id or RelicFamily.Id))
        {
            void AddUnit(string stage, Func<FilterBodyDescription?> create)
            {
                if (FamilyAuxiliaryEvidence.Read<FilterBodyDescription?>(nameof(FamilyExecutionCoordinator), stage,
                    create, null, request.SnapshotFingerprint) is { } unit)
                    fused.Add(unit);
            }
            if (replay is not null && bodies.Any(family => family.FamilyId == TransformationAggregateFamily.Id))
                AddUnit("SimpleNeowTransformationUnit", () =>
                    NeowTransformationComposite.TryCreate(model, replay, out var composite,
                        allowFloat64Units ? NeowGpuNumericalVariant.NativeFloat64 : NeowGpuNumericalVariant.IntegerUnitFloat) && composite is not null
                        ? new NeowFamily(model, replay, transformations: composite).Describe(preferences) : null);
            if (replay is not null && bodies.FirstOrDefault(family => family.FamilyId == "N.Neow") is { } nBody &&
                bodies.FirstOrDefault(family => family.FamilyId == RelicFamily.Id) is { } rBody)
            {
                AddUnit("SimpleModernNeowCapsuleLocalUnit", () =>
                    ModernNeowCapsuleComposite.TryCreate(model, replay, nBody, rBody, allowFloat64Units,
                        out var unit, preferences.UseCompatibleSeedHash) ? unit : null);
                AddUnit("SimpleModernNeowCapsuleIdentityUnit", () =>
                    ModernCapsuleRelicFamily.TryCreateIdentityComposite(model, replay, nBody, rBody, out var composite)
                        ? composite : null);
            }
            if (allowFloat64Units && replay is not null && bodies.Any(family => family.FamilyId == "R.Relic") && NeowReplayPlan.HasCapsule(model))
                AddUnit("SimpleNeowCapsuleUnit", () =>
                    NeowCapsuleComposite.TryCreate(model, replay, out var composite) && composite is not null
                        ? new NeowFamily(model, replay, composite: composite).Describe(preferences) : null);
        }
        FamilyExecutionPlan selected = request.RunOptions.ManualFamilyOrder is { Count: > 0 } manual
            ? FamilyPlanner.InManualOrder(denseEntry is null ? [..fused, ..bodies] : [denseEntry, ..fused, ..bodies],
                bodies, manual, denseEntry)
            : FamilyPlanner.PlanSimple(bodies, fused, includeCpuAlternatives: gpuAvailable, denseEntry: denseEntry, source: request.CandidateSource);
        // This diagnostic control disables only the new partial-prefix transport;
        // the existing complete-order default remains unchanged.
        bool prefixTransportEnabled = !string.Equals(Environment.GetEnvironmentVariable("RT2_GPU_PREFIX_TRANSPORT"),
            "off", StringComparison.OrdinalIgnoreCase);
        NeowSharedDraws.OrderedFusion? sharedPrefix = null;
        if (denseEntry is null && gpuAvailable && allowFloat64Units && NeowSharedDraws.AutoPriceEnabled &&
            FamilyAuxiliaryEvidence.Read<(FamilyExecutionPlan Plan, NeowSharedDraws.OrderedFusion? Entry)?>(
                nameof(FamilyExecutionCoordinator), "SharedFirstDrawAlternatives",
                () => PriceSharedFirstDrawEntries(request, selected, prefixTransportEnabled),
                null, request.SnapshotFingerprint) is { } priced)
            (selected, sharedPrefix) = priced;
        var order = selected.OrderedFamilies;
        int privatePrefixCount = order.TakeWhile(AutomaticPrivateSerialInvocation.CanBindWholeFamily).Count();
        bool completePrivateOrder = privatePrefixCount == order.Count;
        bool privateSerial = BindsPrivatePrefix(order, privatePrefixCount, prefixTransportEnabled);
        if (privateSerial)
        {
            // Transport follows the already selected order. Missing sparse
            // prices cannot remove a filter or promote a different whole chain.
            var invocation = AutomaticPrivateSerialInvocation.Prepare(model, preferences, order.Take(privatePrefixCount).ToArray(),
                enableSmallCandidateExact: !request.RunOptions.SkipExactValidation,
                estimationStages: selected.Stages.Take(privatePrefixCount).ToArray(),
                preparedSharedRoot: sharedPrefix,
                longTransformSearch: request.ScanCount >= NeowTransformPrefix.MinimumSearch,
                followingCoverage: order.Skip(privatePrefixCount).SelectMany(family => family.Coverage).ToArray());
            var wrapped = FamilyPlanner.InOrder([invocation]);
            selected = selected with
            {
                PlanId = selected.PlanId + (completePrivateOrder ? ".PrivateOrdinal" : ".PrivateOrdinalPrefix"),
                // The boundary returns ordered ABI1. Keep every public tail
                // projection, conditional cost and obligation exactly as selected.
                Stages = [..wrapped.Stages, ..selected.Stages.Skip(privatePrefixCount)],
                DecisionEvidence = [..selected.DecisionEvidence,
                    completePrivateOrder
                        ? "PrivateOrdinalTransportForSelectedWholeFamilyOrder;NoCompleteChainPromotionQuote;LazyStageCreation"
                        : "PrivateOrdinalTransportForSelectedDensePrefix;PublicOrderedAbi1BeforeUnbindableTail;NoReordering;LazyStageCreation",
                    "EtaUsesFamilyComputationAndSeparateTransportEnvelope;PrivateTransportOverheadNotMeasured"]
            };
        }
        else selected = selected with { DecisionEvidence = [..selected.DecisionEvidence,
            !prefixTransportEnabled && !completePrivateOrder && privatePrefixCount is >= 2 and <= 8
                ? "PublicOrderedAbi1Retained;DensePrefixTransportDisabledByDiagnosticControl"
                : "PublicOrderedAbi1Retained;SelectedUnitsNotOneBindableIndependentChain"] };
        RuntimeLog.TryBackgroundInfo($"simpleFamilyPlanning=true;selectionPolicy={selected.SelectionPolicyId};" +
            $"logicalOrder={string.Join('>', order.Select(family => string.Join('+', family.Coverage)))};" +
            $"privateOrdinalTransport={privateSerial};fusedCandidates={fused.Count};permutationEnumeration=false;" +
            $"privateOrdinalTransportScope={(privateSerial ? completePrivateOrder ? "WholeOrder" : "DensePrefix" : "None")};" +
            $"privateOrdinalFamilyCount={(privateSerial ? privatePrefixCount : 0)};publicTailFamilyCount={(privateSerial ? order.Count - privatePrefixCount : order.Count)};" +
            $"gpuPrefixTransportEnabled={prefixTransportEnabled};" +
            "sparseSuffixQuoteRequired=false;targetKRootHorizonRequired=false;exactTailPriceRequired=false");
        return selected;
    }

    private static bool BindsPrivatePrefix(IReadOnlyList<FilterBodyDescription> order, int length, bool allowPartial) =>
        length is >= 2 and <= 8 && (length == order.Count || allowPartial) &&
        order.Take(length).Select(family => family.FamilyId).Distinct(StringComparer.Ordinal).Count() == length;
}
