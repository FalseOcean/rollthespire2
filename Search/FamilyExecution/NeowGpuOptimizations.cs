namespace RolltheSpire2.Search.FamilyExecution;

// Query-owned immutable options; explicit overrides support same-build comparisons.
// Independently adapted from the
// methods in shion0528 (Egoistic今宵) resource.17, commit da82f7f9023c3d3598d50b8642e93f2801c37ccc.
internal readonly record struct NeowGpuOptimizations(bool LeafyLazy = false, bool DrawIntervals = false,
    bool GpuPrefix = false, bool CurseFirst = false, bool LeafyLocalPrefix = false, bool SuffixProducts = false,
    bool LeafyStrikeCheckpoint = false, bool SuffixTiles = false, bool CompatibleSeedHash = false, bool FourSuffixTiles = false)
{
    // Owner's current local trial must be available through normal Steam launch.
    internal static NeowGpuOptimizations Production => new(true, true, true, true, LeafyLocalPrefix: true, SuffixProducts: true, LeafyStrikeCheckpoint: true, SuffixTiles: true, FourSuffixTiles: true);
    internal static NeowGpuOptimizations Capture() => Parse(Environment.GetEnvironmentVariable("RT2_SHION_GPU_TRIAL"));
    internal static NeowGpuOptimizations Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "on") return Production;
        var result = new NeowGpuOptimizations();
        foreach (string token in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            result = token switch {
                "off" => result,
                "on" => Production,
                "no-suffix-tiles" => result with { SuffixTiles = false },
                "no-four-suffix-tiles" => result with { FourSuffixTiles = false },
                "no-suffix-products" => result with { SuffixProducts = false },
                "no-leafy-strike-checkpoint" => result with { LeafyStrikeCheckpoint = false },
                "leafy-lazy" => result with { LeafyLazy = true },
                "draw-intervals" => result with { DrawIntervals = true },
                "gpu-prefix" => result with { GpuPrefix = true },
                "n-curse-first" => result with { CurseFirst = true },
                "leafy-local-prefix" => result with { LeafyLocalPrefix = true },
                _ => throw new InvalidOperationException("N.UnknownShionGpuTrial:" + token)
            };
        return result;
    }

    internal NeowGpuOptimizations Applicable(NeowFamilyGpuPlan plan, bool compact, bool ordinary = true)
    {
        if (!ordinary || plan.IsMultiplayer) return default;
        // Dense suffixes retain the same root for a compiled follow-up draw.
        bool direct = !compact && plan.UseDirectFirstDraw;
        bool gpuPrefix = GpuPrefix && !compact && (plan.UsesStagedDense || direct);
        bool suffixProducts = SuffixProducts && gpuPrefix && plan.UsesChildShuffle;
        bool curseFirst = CurseFirst && !compact && NeowInternalFilterOrder.Compile(plan).Enabled;
        bool offer = suffixProducts && plan.UsesStagedDense && plan.Meta[67] == 1 && DrawIntervals &&
            NeowFamilyGpuExecutor.CompileOfferInterval(plan) is not null;
        // A constructed first rank can fill the whole batch. Keep the
        // complete two-card predicate before the bounded checkpoint.
        bool firstDrawCheckpoint = !plan.TransformConditioned && LeafyStrikeCheckpoint && offer && LeafyLazy &&
            NeowFamilyGpuExecutor.CompileTransformFirstDraw(plan) is not null;
        bool offerOnly = offer && !plan.UsesLeafyPreGate && plan.JointTransformMetaOffset < 0 && plan.ModernTransformGate is null;
        bool tiles = SuffixTiles && !CompatibleSeedHash && (firstDrawCheckpoint || offerOnly || direct && suffixProducts);
        return this with {
            LeafyLazy = LeafyLazy && NeowFamilyGpuExecutor.SupportsLeafyLazy(plan),
            DrawIntervals = DrawIntervals && NeowFamilyGpuExecutor.SupportsDrawIntervals(plan, compact),
            GpuPrefix = gpuPrefix,
            SuffixProducts = suffixProducts,
            CurseFirst = curseFirst,
            LeafyStrikeCheckpoint = firstDrawCheckpoint,
            SuffixTiles = tiles,
            FourSuffixTiles = FourSuffixTiles && tiles,
            CompatibleSeedHash = CompatibleSeedHash && suffixProducts,
            LeafyLocalPrefix = LeafyLocalPrefix && !compact && plan.UsesLeafyPreGate && !plan.UsesStagedDense
        };
    }

    // Capsule pickups can change the final curse cursor. Keep that check
    // in the ordered local replay. The four-tile offer input is unchanged.
    internal NeowGpuOptimizations ForLocalCapsule(NeowFamilyGpuPlan plan) =>
        (this with { CurseFirst = false, LeafyStrikeCheckpoint = false }).Applicable(plan, false);

    internal NeowGpuOptimizations ForStagedSharedPhial(NeowFamilyGpuPlan plan, bool compact) =>
        compact || !plan.UsesStagedDense ? default : new(
            DrawIntervals: DrawIntervals && NeowFamilyGpuExecutor.SupportsDrawIntervals(plan, compact: false),
            GpuPrefix: GpuPrefix, SuffixProducts: SuffixProducts && GpuPrefix && plan.UsesChildShuffle,
            CompatibleSeedHash: CompatibleSeedHash && SuffixProducts && GpuPrefix && plan.UsesChildShuffle);
    // Dense roots always enter stage 0. The next compact stage owns the exact
    // recheck before its own predicate, for both public and private output.
    internal int? LeafyCheckpointStage => !LeafyStrikeCheckpoint ? null : CurseFirst ? 4 : 1;

    internal string Revision => (LeafyLazy ? ".ShionLeafyLazy.v1" : "") +
        (DrawIntervals ? ".ShionDrawIntervals53.v1" : "") + (GpuPrefix ? ".ShionGpuPrefix.v1" : "") +
        (CurseFirst ? ".ShionCurseFirst.v2" : "") + (SuffixProducts ? ".DenseSuffixProducts.20261207.v1" : "") +
        (SuffixTiles ? ".DenseTwoCharacterTiles.v1" : "") + (FourSuffixTiles ? ".FourSuffixTiles.v1" : "") +
        (CompatibleSeedHash ? ".CompatibleSeedHash.Rotate23Table.v1" : "") +
        (LeafyLocalPrefix ? ".LeafyDenseLocalPrefix.20261027.v1" : "") +
        (LeafyCheckpointStage switch {
            1 => ".LeafyStrikeAtPair.HighWord.20261208.v1",
            4 => ".LeafyStrikeCheckpoint.HighWord.20261208.v1",
            _ => ""
        });

    // Generated operation structure, not target IDs or bucket positions. Old
    // pool membership alone cannot distinguish one interval from two intervals.
    internal string DescribeWork(NeowFamilyGpuPlan plan, bool compact)
    {
        if (this == default) return "";
        static int[] Arity(NeowStaticDrawGateCompiler.Gate gate) => gate.Intervals.Select(i =>
            (i.LowerInclusive == 0 ? 0 : 1) + (i.UpperExclusive == NeowStaticDrawGateCompiler.MantissaSpace ? 0 : 1)).ToArray();
        int[]? curse = null;
        int[][]? leafy = null;
        if (DrawIntervals && !compact && plan.UsesStagedDense && plan.Meta[39] is > 0 and <= 10 &&
            NeowStaticDrawGateCompiler.TryCompileRanks((int)plan.Meta[39],
                i => (plan.Meta[69] & (1u << i)) == 0 && plan.Meta[71 + i] != uint.MaxValue, 2, out var c)) curse = Arity(c!);
        if (DrawIntervals && NeowFamilyGpuExecutor.CompileLeafyIntervals(plan) is { } pair)
            leafy = [Arity(pair.Strike0), Arity(pair.Strike1), Arity(pair.Defend0), Arity(pair.Defend1)];
        var finalCurse = CurseFirst ? NeowInternalFilterOrder.Compile(plan) : null;
        string work = ";N.GeneratedWork.20261027.v1:" + System.Text.Json.JsonSerializer.Serialize(new {
            CurseIntervalComparisons = curse, LeafyIntervalComparisons = leafy,
            FinalCurseAdvances = finalCurse?.StreamAdvances, FinalCurseAccepts = finalCurse?.HasAcceptedCurse,
            FinalCurseStream = finalCurse is null ? null : finalCurse.UsesNonCombat ? "NonCombatGeneration" : "Niche"
        });
        return DrawIntervals && NeowModernTransformGate.CompileIntervals(plan) is { } shared
            ? work + ";N.SharedTransformIntervalComparisons:" + System.Text.Json.JsonSerializer.Serialize(shared.Select(Arity))
            : work;
    }
}
