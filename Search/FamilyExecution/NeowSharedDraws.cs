using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// Up to two additional first draws, one live root. No producer state
// crosses the dispatch boundary.
internal sealed record NeowSharedDraws(FamilyFirstDraw First, FamilyFirstDraw? Second = null)
{
    private const string CompactSuffix = ".CompactAbi1.20261120.v1";
    private const string TrackedPositiveSuffix = ".TrackedPositive.20261120.v1";
    internal sealed record PreparedSource(NeowFamilyGpuPlan Plan, NeowGpuOptimizations Options, SearchCandidateSource Candidates);
    internal sealed record OrderedFusion(FilterBodyDescription Body, string RevisionSuffix);
    private static string Revision(string group) => $".SharedRoot{group}FirstDraw.20261213.v2";
    internal static bool AutoPriceEnabled =>
        !string.Equals(Environment.GetEnvironmentVariable("RT2_NE_AUTO_PRICE"), "off", StringComparison.OrdinalIgnoreCase);

    // A diagnostic verification asks for the combined implementation
    // directly. Ordinary searches, including manual order, use the quote.
    internal static OrderedFusion? ForTrial(SearchModel model, FilterBodyDescription[] families, bool compact)
    {
        if (families is not [{ NeowFirstDrawSource: not null } n, { FirstDraw: not null } draw, ..]) return null;
        if (!compact && families.Length > 2 &&
            TryPrepare(model, n, draw, families.Length > 3, false, families[2]) is { } triple) return triple;
        return TryPrepare(model, n, draw, families.Length > 2, compact);
    }

    internal static OrderedFusion? TryPrepare(SearchModel model, FilterBodyDescription n,
        FilterBodyDescription first, bool hasFollowing, bool compact, FilterBodyDescription? second = null)
    {
        if (n is not { FamilyId: "N.Neow", Coverage: ["N.Neow"], NeowFirstDrawSource: { Candidates: var source } } ||
            !FamilyFirstDraw.CanFollow(source, n, first) ||
            second is not null && (compact || !FamilyFirstDraw.CanFollow(source, n, second)) ||
            string.Equals(Environment.GetEnvironmentVariable("RT2_NE_SHARED_HASH"), "off", StringComparison.OrdinalIgnoreCase) ||
            first.FirstDraw!.Group != "TrashHeap" &&
            string.Equals(Environment.GetEnvironmentVariable("RT2_NE_EVENT_FIRST_DRAW"), "off", StringComparison.OrdinalIgnoreCase))
            return null;
        return FamilyAuxiliaryEvidence.Read<OrderedFusion?>(nameof(NeowSharedDraws), "OptionalSharedRootPreparation",
            () => Prepare(n, first, hasFollowing, compact, second), null, model.SnapshotFingerprint);
    }

    private static OrderedFusion? Prepare(FilterBodyDescription n, FilterBodyDescription first,
        bool hasFollowingStage, bool compactInput, FilterBodyDescription? second = null)
    {
        // Borrow the exact numerical plan and hash preference that N offered.
        if (n.NeowFirstDrawSource is not { } source) return null;
        var gpu = source.Plan;
        bool staged = !compactInput && gpu.UsesStagedDense && !gpu.IsMultiplayer &&
            gpu.DirectNestedMode == 0 && gpu.JointTransformMetaOffset < 0;
        bool direct = gpu.TryCompileTerminalCurseGate(out _);
        bool trackedPositive = !staged && !direct && gpu.CanShareTrackedPositive;
        // The ordinary single-pass shader also reaches the same append
        // after a full menu replay. Preserve nested and rare-capsule entries
        // whose distinct replay cost cannot be inferred from a single draw.
        if (!staged && !direct && !trackedPositive &&
            (gpu.DirectNestedMode != 0 || gpu.DenseRareCapsule || gpu.JointTransformMetaOffset >= 0 ||
             gpu.UsesStagedDense && compactInput)) return null;
        var draw = first.FirstDraw!;
        var combined = gpu with { SharedDraws = new(draw, second?.FirstDraw) };
        var options = source.Options;
        var applied = staged ? options.Applicable(combined, false) : default;
        double? earlyReach = applied.CurseFirst && !gpu.UseTerminalPair
            ? NeowWorkEstimate.FirstDrawReach(gpu, applied) ?? 1d / Math.Max(1u, gpu.Meta[39]) : null;
        string familyId = $"N{first.FamilyId[0]}.Neow" + draw.Group;
        var prep = PreparedFilter.Together(familyId, second is null ? [n, first] : [n, first, second]);
        string extra = second?.FamilyId switch
        {
            null => compactInput ? CompactSuffix : "",
            VariantOpeningFamily.Id => ".VFirstDraw.20261120.v1",
            _ => Revision(second.FirstDraw!.Group)
        };
        string revisionSuffix = Revision(draw.Group) + extra +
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
            NumericRequirements = n.NumericRequirements | first.NumericRequirements | (second?.NumericRequirements ?? GpuNumericRequirements.None),
            Cost = new() {
                Quote = (_, geometry, passed) => Quote(source.Candidates, familyId, n, first, second is not null, earlyReach,
                    applied.FourSuffixTiles, compactInput, geometry, passed)
            },
            PerformanceProjection = _ => new(prep.FamilyId, revision,
                "SharedRoot.NeowThen" + draw.Group, 1, second is null ? "CombinedDispatch" : "CombinedDispatchWithTwoDraws", true),
            DenseGpuCheckpointBytesAtBaseWindow = n.DenseGpuCheckpointBytesAtBaseWindow,
            DensePrivateWordsAtBaseWindow = n.DensePrivateWordsAtBaseWindow,
            UsesSmallPrivateOutput = n.UsesSmallPrivateOutput,
            LargeWindowRole = n.LargeWindowRole & (compactInput ? GpuLargeWindowRole.Compact : GpuLargeWindowRole.Dense),
            BindPrivate = (rd, input, output) => NeowPrivateGpuBinding.Bind(combined, options, rd, input, output),
            BindPrivateShared = compactInput ? null :
                (rd, input, output, scratch) => NeowPrivateGpuBinding.Bind(combined, options, rd, input, output, scratch),
            SupportsDenseBatchGrouping = !compactInput && hasFollowingStage && n.SupportsDenseBatchGrouping
        };
        return new(body, revisionSuffix);
    }

    private static double Active32(double pass) => 1 - Math.Pow(1 - pass, 32);

    // The root is already in a register. Charge the dense one-draw
    // envelope on active waves, without a second compact decode/hash.
    private static double FirstDrawIncrement(double pass, double gpuCostRatio) =>
        Active32(pass) * NeowWorkEstimate.DenseDirectDrawNanoseconds * gpuCostRatio;

    private static FamilyPhysicalQuote? Quote(SearchCandidateSource source, string familyId, FilterBodyDescription neow, FilterBodyDescription first,
        bool withSecond, double? earlyReach, bool tiled, bool compactInput, FamilyPhysicalQuoteRequest geometry, IReadOnlySet<string> passedCoverage)
    {
        if (!FamilyPhysicalQuote.AdmittedRequest(geometry) || geometry.CompactInput != compactInput ||
            geometry.PrivateInput != compactInput ||
            source.Conditional(neow.Coverage, neow.ResolveSurvival(passedCoverage).SurvivalProbability, passedCoverage) is not double neowPass ||
            FamilyPhysicalQuote.Computation(neow, geometry, geometry.CostSnapshot, passedCoverage) is not { NanosecondsPerInput: > 0 } entry)
            return null;
        var afterNeow = new HashSet<string>(passedCoverage, StringComparer.Ordinal) { neow.FamilyId };
        double? firstPass = source.Conditional(first.Coverage, first.ResolveSurvival(afterNeow).SurvivalProbability, afterNeow);
        double? secondReach = withSecond ? neowPass * firstPass : null;
        if (withSecond && !secondReach.HasValue) return null;
        double firstNs = FirstDrawIncrement(neowPass, entry.GpuCostRatio);
        double secondNs = secondReach is double pass ? FirstDrawIncrement(pass, geometry.CostSnapshot?.GlobalRatio ?? 1) : 0;
        double savedNs = 0;
        string work = FormattableString.Invariant($"Active32={Active32(neowPass):G9}");
        if (earlyReach is double reach)
        {
            // The first check runs on a compacted checkpoint. Charge every surviving
            // root and credit only half of the tiled recheck for rejected roots.
            // The other half covers compaction and the lanes still doing work.
            double passFirst = firstPass ?? 1;
            firstNs = reach * NeowWorkEstimate.DenseDirectDrawNanoseconds * entry.GpuCostRatio;
            if (withSecond) secondNs = reach * FirstDrawIncrement(passFirst, entry.GpuCostRatio);
            if (tiled)
                savedNs = .5 * NeowWorkEstimate.CompactRecheckNanoseconds * reach * (1 - passFirst) * entry.GpuCostRatio;
            work = FormattableString.Invariant($"BeforePairReach={reach:G9};FirstPass={passFirst:G9};EstimatedRecheckSavingNs={savedNs:G9}");
        }
        var quote = FamilyCoarsePricing.Gpu(familyId, familyId + ".SharedRootFirstDraw",
            entry.NanosecondsPerInput + firstNs + secondNs - savedNs,
            entry.WindowCapacity, geometry,
            FormattableString.Invariant($"OneRootDecodeAndHash;FirstDrawArithmetic;{work};FirstArithmeticNs={firstNs:G9};") +
            (secondReach.HasValue ? FormattableString.Invariant($"SecondArithmeticNs={secondNs:G9};") : "") +
            $"SameRoleNReference;CompactInput={geometry.CompactInput};PrivateInput={geometry.PrivateInput};PrivateOutput={geometry.PrivateOutput};" +
            "DeviceEmissionOnce;NoNewMeasurement;NReference=" + entry.Evidence,
            entry.SetupMilliseconds, entry.OutputElementBytes, entry.OutputAlreadyOrdered, entry.PublicTransportClass);
        return quote is null ? null : quote with { LocalCostSource = "ComponentComposition", GpuCostRatio = entry.GpuCostRatio,
            LocalExecutorCostRatio = entry.LocalExecutorCostRatio };
    }

    internal uint[] AppendTo(uint[] header)
    {
        var data = First.AppendTo(header);
        return Second?.AppendTo(data) ?? data;
    }

    internal string Apply(string source, int metaWords)
    {
        const string marker = "/*__RT2_NE_SHARED_EVENT__*/";
        string helper = "#define RT2_NE_SHARED_EVENT\n#define RT2_DRAW_WORD(i) plan_value(i)\n" +
            FamilyGpuComputeUtility.LoadEmbeddedShader("FamilyFirstDraw.glsl") + "\n" +
            FormattableString.Invariant($"bool shared_event_matches(uint64_t root) {{ const uint at = {metaWords}u;\n") +
            "    if (!family_first_draw(root, at)) return false;\n" +
            (Second is null ? "    return true;\n" :
                "    return family_first_draw(root, at + 3u + 4u * plan_value(at + 2u));\n") +
            "}\n#undef RT2_DRAW_WORD\n";
        return GpuIntegerNumerics.ReplaceUnique(source, marker, helper, "NE");
    }
}
