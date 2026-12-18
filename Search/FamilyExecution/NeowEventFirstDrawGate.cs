using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// The event and optional variant use their own first draws from the same local
// root hash. Only ABI1 crosses the dispatch boundary.
internal sealed record NeowEventFirstDrawGate(FamilyFirstDraw Event, FamilyFirstDraw? Variant = null)
{
    internal const string FamilyPrefix = "NE.Neow";
    internal const string CompactSuffix = ".CompactAbi1.20261120.v1";
    internal const string VariantSuffix = ".VFirstDraw.20261120.v1";
    private const string TrackedPositiveSuffix = ".TrackedPositive.20261120.v1";
    internal sealed record PreparedSource(NeowFamilyGpuPlan Plan, NeowGpuOptimizations Options);
    internal sealed record OrderedFusion(FilterBodyDescription Body, string EventGroup, string RevisionSuffix, int FamilyCount, bool TracksPositive);
    internal static string Revision(string eventGroup) => $".SharedRoot{eventGroup}FirstDraw.20261213.v2";
    internal static bool AutoPriceEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("RT2_NE_AUTO_PRICE"), "off", StringComparison.OrdinalIgnoreCase);

    internal static OrderedFusion? TryFusePrefix(SearchModel model, FilterBodyDescription[] families)
    {
        if (!HasEventPair(model, families)) return null;
        return PrepareDensePair(model, families);
    }

    internal static OrderedFusion? TryFuseOrdered(SearchModel model, FilterBodyDescription[] families,
        OrderedFusion? preparedPair, bool compactInput, OrderedFusion? preparedVariant = null)
    {
        if (!HasEventPair(model, families)) return null;
        var n = families[0]; var e = families[1];
        if (compactInput)
            return FamilyAuxiliaryEvidence.Read<OrderedFusion?>(nameof(NeowEventFirstDrawGate), "OptionalCompactSharedRootPreparation",
                () => Prepare(n, e, families.Length > 2, true), null, model.SnapshotFingerprint);

        return TryPrepareVariant(model, families, true, preparedVariant) ?? preparedPair ?? PrepareDensePair(model, families);
    }

    internal static OrderedFusion? TryPrepareVariant(SearchModel model, FilterBodyDescription[] families,
        bool compareStandalone, OrderedFusion? preparedVariant = null)
    {
        if (!HasEventPair(model, families)) return null;
        var n = families[0]; var e = families[1];
        if (families.Length > 2 && families[2] is { FamilyId: VariantOpeningFamily.Id,
            Coverage: [VariantOpeningFamily.Id], FirstDraw: not null, UsesGpu: true, CanBindPrivateSerial: true,
            RequiredPassedCoverage: null } variant &&
            variant.Preparation.Issues.Count == 0 && variant.Preparation.Remainders.Count == 0 &&
            variant.Preparation.EffectiveObligations.ToArray() is [{ Domain: VariantOpeningFamily.Id, PlayerSlot: null, ThroughOrdinal: null }] &&
            EventPairSurvival(n, e) is double pass)
        {
            return FamilyAuxiliaryEvidence.Read<OrderedFusion?>(nameof(NeowEventFirstDrawGate), "OptionalVariantFirstDrawPreparation",
                () => !compareStandalone || VariantPaysForFirstDraw(n, e, variant, pass, families.Length > 3)
                    ? preparedVariant ?? Prepare(n, e, families.Length > 3, false, variant) : null,
                null, model.SnapshotFingerprint);
        }
        return null;
    }

    private static OrderedFusion? PrepareDensePair(SearchModel model, FilterBodyDescription[] families) =>
        FamilyAuxiliaryEvidence.Read<OrderedFusion?>(nameof(NeowEventFirstDrawGate), "OptionalSharedRootPreparation",
            () => Prepare(families[0], families[1], families.Length > 2, false), null, model.SnapshotFingerprint);

    private static bool HasEventPair(SearchModel model, FilterBodyDescription[] families)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("RT2_NE_SHARED_HASH"), "off", StringComparison.OrdinalIgnoreCase) ||
            families is not [{ FamilyId: "N.Neow", Coverage: ["N.Neow"] } n,
                { FamilyId: EventResultFamily.Id, Coverage: [EventResultFamily.Id], FirstDraw: not null } e, ..] ||
            n.PlayersCount != 1 || !n.UsesGpu || !e.UsesGpu ||
            n.NumericRequirements != (GpuNumericRequirements.Int64 | GpuNumericRequirements.Float64) ||
            e.NumericRequirements != (GpuNumericRequirements.Int64 | GpuNumericRequirements.Float64) ||
            model.Evaluation.EventResultConditions is not [var condition]) return false;
        return condition.Kind is EventResultConditionKind.TrashHeapDiveRelic or EventResultConditionKind.TrashHeapGrabCard ||
            !string.Equals(Environment.GetEnvironmentVariable("RT2_NE_EVENT_FIRST_DRAW"), "off", StringComparison.OrdinalIgnoreCase);
    }

    private static double? EventPairSurvival(FilterBodyDescription neow, FilterBodyDescription events) =>
        neow.Survival.SurvivalProbability is double n && events.Survival.SurvivalProbability is double e ? n * e : null;

    private static bool VariantPaysForFirstDraw(FilterBodyDescription neow, FilterBodyDescription events,
        FilterBodyDescription variant, double pass, bool hasFollowingStage)
    {
        if (pass is <= 0 or > 1) return false;
        var geometry = new FamilyPhysicalQuoteRequest(true, hasFollowingStage, PrivateOrdinalBuffer.Capacity * pass, PrivateInput: true);
        var costs = GpuCostCalibration.Capture();
        var passed = neow.Coverage.Concat(events.Coverage).ToHashSet(StringComparer.Ordinal);
        // Compare calculation under the existing first-draw and V reference prices.
        // Conservatively hold the pair's device output unchanged.
        return FamilyPhysicalQuote.Computation(variant, geometry, costs, passed) is { } next &&
            FirstDrawIncrement(pass, costs.GlobalRatio) < pass * next.NanosecondsPerInput;
    }

    private static OrderedFusion? Prepare(FilterBodyDescription n, FilterBodyDescription e,
        bool hasFollowingStage, bool compactInput, FilterBodyDescription? variant = null)
    {
        // Borrow the exact numerical plan and hash preference that N offered.
        if (n.NeowFirstDrawSource is not { } source) return null;
        var gpu = source.Plan;
        bool staged = !compactInput && gpu.UsesStagedDense && !gpu.IsMultiplayer &&
            gpu.DirectNestedMode == 0 && gpu.JointTransformMetaOffset < 0;
        bool trackedPositive = !staged && !gpu.TryCompileTerminalCurseGate(out _);
        // A staged dense call is always first. Any bag or transformation
        // conditioning still belongs to the later family consuming N coverage.
        if (trackedPositive && (n.Preparation.HasConditionalProjections || !gpu.CanShareTrackedPositive) ||
            (staged || trackedPositive) && (n.RequiredPassedCoverage is not null || e.RequiredPassedCoverage is not null))
            return null;
        var draw = e.FirstDraw!;
        var combined = gpu with { EventFirstDraw = new(draw, variant?.FirstDraw) };
        var options = source.Options;
        var applied = staged ? options.Applicable(combined, false) : default;
        double? earlyReach = applied.CurseFirst && !gpu.UseTerminalPair
            ? NeowWorkEstimate.FirstDrawReach(gpu, applied) ?? 1d / Math.Max(1u, gpu.Meta[39]) : null;
        string familyId = FamilyPrefix + draw.Group;
        string[] coverage = variant is null ? [..n.Coverage, ..e.Coverage] : [..n.Coverage, ..e.Coverage, ..variant.Coverage];
        var obligations = n.Preparation.EffectiveObligations.Concat(e.Preparation.EffectiveObligations);
        if (variant is not null) obligations = obligations.Concat(variant.Preparation.EffectiveObligations);
        double? pass = EventPairSurvival(n, e);
        if (variant is not null) pass *= variant.ResolveSurvival(n.Coverage.Concat(e.Coverage).ToHashSet(StringComparer.Ordinal)).SurvivalProbability;
        var prep = new PreparedFilter(familyId)
        {
            Coverage = coverage,
            Obligations = obligations.ToArray(),
            Remainders = [..n.Preparation.QualifiedRemainders, ..e.Preparation.QualifiedRemainders],
            Survival = pass is double rate
                ? FamilySurvivalProjection.Resolved(familyId, rate, variant is null ? "ExistingIndependentEventStreamEstimate" : "EventAndConditionalVariantEstimate")
                : FamilySurvivalProjection.Unresolved(familyId, "MissingComponentSurvival")
        };
        string revisionSuffix = Revision(draw.Group) + (compactInput ? CompactSuffix : variant is not null ? VariantSuffix : "") +
            (trackedPositive ? TrackedPositiveSuffix : earlyReach.HasValue ? ".BonesBeforePair.20261213.v1" :
                staged ? ".BonesCheckpoint.20261213.v1" : "");
        // Compact input decodes supplied ordinals and never pays for dense prefix tiles.
        string neowRevision = compactInput
            ? n.PhysicalRevision.Replace(NeowFamilyGpuPlan.DenseDirectPrefixRevision, "", StringComparison.Ordinal)
            : n.PhysicalRevision;
        string revision = neowRevision + revisionSuffix;
        var body = new FilterBodyDescription(prep, revision, n.ProfileId)
        {
            InputIdentity = n.InputIdentity, UsesGpu = true, InputModes = compactInput ? FilterInputModes.CompactAbi1 : FilterInputModes.Dense,
            PlayersCount = 1, CpuWorkers = n.CpuWorkers, WindowCapacity = n.WindowCapacity,
            MirrorsCpuTail = staged && !NeowFamilyGpuExecutor.SupportsSmallOutput(combined),
            NumericRequirements = n.NumericRequirements | e.NumericRequirements,
            Cost = new() {
                Quote = (_, geometry, passed) => compactInput || gpu.UseDirectFirstDraw || trackedPositive || staged
                    ? Quote(familyId, n, e, variant is not null, earlyReach, applied.FourSuffixTiles, compactInput, geometry, passed) : null
            },
            PerformanceProjection = _ => new(prep.FamilyId, revision,
                "SharedRoot.NeowThen" + draw.Group, 1, variant is null ? "CombinedDispatch" : "CombinedDispatchWithVariant", true),
            DenseGpuCheckpointBytesAtBaseWindow = n.DenseGpuCheckpointBytesAtBaseWindow,
            DensePrivateWordsAtBaseWindow = n.DensePrivateWordsAtBaseWindow,
            UsesSmallPrivateOutput = n.UsesSmallPrivateOutput,
            LargeWindowRole = n.LargeWindowRole & (compactInput ? GpuLargeWindowRole.Compact : GpuLargeWindowRole.Dense),
            BindPrivate = (rd, input, output) => NeowPrivateGpuBinding.Bind(combined, options, rd, input, output),
            BindPrivateShared = compactInput ? null :
                (rd, input, output, scratch) => NeowPrivateGpuBinding.Bind(combined, options, rd, input, output, scratch),
            SupportsDenseBatchGrouping = !compactInput && hasFollowingStage && n.SupportsDenseBatchGrouping
        };
        return new(body, draw.Group, revisionSuffix, variant is null ? 2 : 3, trackedPositive);
    }

    private static double Active32(double pass) => 1 - Math.Pow(1 - pass, 32);

    private static double FirstDrawIncrement(double pass, double gpuCostRatio) =>
        Active32(pass) * NeowWorkEstimate.DirectGpuDrawNanoseconds * gpuCostRatio;

    private static FamilyPhysicalQuote? Quote(string familyId, FilterBodyDescription neow, FilterBodyDescription events,
        bool withVariant, double? earlyReach, bool tiled, bool compactInput, FamilyPhysicalQuoteRequest geometry, IReadOnlySet<string> passedCoverage)
    {
        if (!FamilyPhysicalQuote.AdmittedRequest(geometry) || geometry.CompactInput != compactInput ||
            geometry.PrivateInput != compactInput || neow.ResolveSurvival(passedCoverage).SurvivalProbability is not double neowPass ||
            FamilyPhysicalQuote.Computation(neow, geometry, geometry.CostSnapshot, passedCoverage) is not { NanosecondsPerInput: > 0 } entry)
            return null;
        double? eventPass = events.ResolveSurvival(passedCoverage).SurvivalProbability;
        double? variantPass = withVariant ? neowPass * eventPass : null;
        if (withVariant && !variantPass.HasValue) return null;
        double eventNs = FirstDrawIncrement(neowPass, entry.GpuCostRatio);
        double variantNs = variantPass is double pass ? FirstDrawIncrement(pass, geometry.CostSnapshot?.GlobalRatio ?? 1) : 0;
        double savedNs = 0;
        string work = FormattableString.Invariant($"Active32={Active32(neowPass):G9}");
        if (earlyReach is double reach)
        {
            // The event runs on a compacted checkpoint. Charge every surviving
            // root and credit only half of the tiled recheck for rejected roots.
            // The other half covers compaction and the lanes still doing work.
            double passE = eventPass ?? 1;
            eventNs = reach * NeowWorkEstimate.DenseDirectDrawNanoseconds * entry.GpuCostRatio;
            if (withVariant) variantNs = reach * FirstDrawIncrement(passE, entry.GpuCostRatio);
            if (tiled)
                savedNs = .5 * NeowWorkEstimate.CompactRecheckNanoseconds * reach * (1 - passE) * entry.GpuCostRatio;
            work = FormattableString.Invariant($"BeforePairReach={reach:G9};EventPass={passE:G9};EstimatedRecheckSavingNs={savedNs:G9}");
        }
        var quote = FamilyCoarsePricing.Gpu(familyId, variantPass.HasValue ? "NEV.SharedRootFirstDraw" : "NE.SharedRootFirstDraw",
            entry.NanosecondsPerInput + eventNs + variantNs - savedNs,
            entry.WindowCapacity, geometry,
            FormattableString.Invariant($"OneRootDecodeAndHash;OneExtraIndependentFirstDraw;{work};EventArithmeticNs={eventNs:G9};") +
            (variantPass.HasValue ? FormattableString.Invariant($"VariantArithmeticNs={variantNs:G9};") : "") +
            $"SameRoleNReference;CompactInput={geometry.CompactInput};PrivateInput={geometry.PrivateInput};PrivateOutput={geometry.PrivateOutput};" +
            "DeviceEmissionOnce;NoNewMeasurement;NReference=" + entry.Evidence,
            entry.SetupMilliseconds, entry.OutputElementBytes, entry.OutputAlreadyOrdered, entry.PublicTransportClass);
        return quote is null ? null : quote with { LocalCostSource = "ComponentComposition", GpuCostRatio = entry.GpuCostRatio,
            LocalExecutorCostRatio = entry.LocalExecutorCostRatio };
    }

    internal uint[] AppendTo(uint[] header)
    {
        var data = Event.AppendTo(header);
        return Variant?.AppendTo(data) ?? data;
    }

    internal string Apply(string source, int metaWords)
    {
        const string marker = "/*__RT2_NE_SHARED_EVENT__*/";
        string helper = "#define RT2_NE_SHARED_EVENT\n#define RT2_DRAW_WORD(i) plan_value(i)\n" +
            FamilyGpuComputeUtility.LoadEmbeddedShader("FamilyFirstDraw.glsl") + "\n" +
            FormattableString.Invariant($"bool shared_event_matches(uint64_t root) {{ const uint at = {metaWords}u;\n") +
            "    if (!family_first_draw(root, at)) return false;\n" +
            (Variant is null ? "    return true;\n" :
                "    return family_first_draw(root, at + 3u + 4u * plan_value(at + 2u));\n") +
            "}\n#undef RT2_DRAW_WORD\n";
        return GpuIntegerNumerics.ReplaceUnique(source, marker, helper, "NE");
    }
}
