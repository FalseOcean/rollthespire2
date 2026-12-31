using Godot;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class NeowFamilyGpuExecutor
{
    private Rid _prefixHashTable;
    private readonly NeowInternalFilterOrderPlan _curseFirstPlan;
    private bool CurseFirstEnabled => _optimizations.CurseFirst && !_privateInput;
    private readonly int[] _stageOrder;
    private int StagedDispatchCount => _stageOrder.Length;
    internal string OptimizationRevisionFor(bool compact) => (_plan.DirectNestedMode == 103
        ? _optimizations.ForStagedSharedPhial(_plan, compact || _privateInput)
        : _optimizations.Applicable(_plan, compact || _privateInput)).Revision + _plan.ModernTransformGateRevision +
        _plan.EntryIdentityRevision + NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision + _plan.CurseFirstDrawRevision +
        (!compact && _directFirstDrawGate is not null ? NeowFamilyGpuPlan.DirectFirstDrawRevision : "") +
        (!compact && _densePrefixTable ? NeowFamilyGpuPlan.DenseDirectPrefixRevision : "");

    private static string DecideFirstDraw(NeowStaticDrawGateCompiler.Gate gate)
    {
        if (gate.Intervals is not [var interval] || XoshiroDrawHighWord.DecisionRange(interval) is not { } range)
            return "";
        // Use unsigned wraparound for intervals that start at rank zero.
        // A disagreement leaves the entire 53-bit comparison below intact.
        return FormattableString.Invariant($$"""
            uint distance = uint(s1 >> 32u) * 5760u - {{range.Start}}u;
            bool possible = distance < {{range.Possible}}u;
            if (possible == (distance - {{XoshiroDrawHighWord.Margin}}u < {{range.Certain}}u)) return possible;
            """);
    }

    internal static string TerminalCurseGateShader(NeowFamilyGpuPlan plan, NeowStaticDrawGateCompiler.Gate gate) =>
        FormattableString.Invariant($$"""
            bool direct_first_draw_matches(uint64_t root) {
                // The first xoshiro output reads only the second SplitMix word.
                uint64_t state = root + make_u64(0x{{plan.Meta[31]:x8}}u,0x{{plan.Meta[32]:x8}}u) + make_u64(0x7f4a7c15u,0x9e3779b9u);
                uint64_t s1 = splitmix_next(state);
                {{DecideFirstDraw(gate)}}
                uint64_t mantissa = (rotl64(s1 * uint64_t(5u), 7u) * uint64_t(9u)) >> 11u;
                return {{gate.GlslExpression("mantissa")}};
            }
            """);

    private static string ApplyTerminalCurseGate(string source, NeowFamilyGpuPlan plan, NeowStaticDrawGateCompiler.Gate gate)
    {
        const string flag = "#define N_DIRECT_FIRST_DRAW 0";
        const string helper = "/*__RT2_N_DIRECT_FIRST_DRAW__*/";
        if (!source.Contains(flag, StringComparison.Ordinal) || !source.Contains(helper, StringComparison.Ordinal))
            throw new InvalidOperationException("N.DirectFirstDrawShaderSeam");
        return source.Replace(flag, "#define N_DIRECT_FIRST_DRAW 1", StringComparison.Ordinal)
            .Replace(helper, TerminalCurseGateShader(plan, gate), StringComparison.Ordinal);
    }

    internal static bool SupportsDrawIntervals(NeowFamilyGpuPlan plan, bool compact)
    {
        if (plan.IsMultiplayer) return false;
        if (!compact && plan.UsesStagedDense && CompileOfferInterval(plan) is not null) return true;
        if (plan.ModernTransformGate is not null)
            return NeowModernTransformGate.CompileIntervals(plan) is not null;
        return CompileLeafyIntervals(plan) is not null;
    }

    internal static NeowStaticDrawGateCompiler.Gate? CompileOfferInterval(NeowFamilyGpuPlan plan) =>
        plan.Meta[39] is > 0 and <= 10 && NeowStaticDrawGateCompiler.TryCompileRanks((int)plan.Meta[39],
            i => (plan.Meta[69] & (1u << i)) == 0 && plan.Meta[71 + i] != uint.MaxValue, 2, out var gate) ? gate : null;

    internal sealed record LeafyIntervals(NeowStaticDrawGateCompiler.Gate Strike0, NeowStaticDrawGateCompiler.Gate Strike1,
        NeowStaticDrawGateCompiler.Gate Defend0, NeowStaticDrawGateCompiler.Gate Defend1)
    {
        internal IEnumerable<NeowStaticDrawGateCompiler.Interval> StrikeIntervals =>
            Strike0.Intervals.Concat(Strike1.Intervals);
    }

    internal static NeowTransformFirstDraw? CompileTransformFirstDraw(NeowFamilyGpuPlan plan)
    {
        var ranges = plan.ModernTransformGate is { } shared
            ? shared.RequiredFirstDrawIntervals(plan) : CompileLeafyIntervals(plan)?.StrikeIntervals;
        return ranges is null ? null : NeowTransformFirstDraw.TryCreate(ranges);
    }

    internal static LeafyIntervals? CompileLeafyIntervals(NeowFamilyGpuPlan plan) =>
        plan.UsesLeafyPreGate && plan.Conditions[20] == 2 &&
        NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[21]], 2, out var s0) &&
        NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[22]], 2, out var s1) &&
        NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[21]], 2, out var d0) &&
        NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[22]], 2, out var d1)
            ? new(s0!, s1!, d0!, d1!) : null;

    private string ApplyOptimizations(string source, int stage, bool directSuffix)
    {
        if (_plan.IsMultiplayer) return source;
        if (stage is 2 or 3 && _plan.LocalObservationRevision.Length != 0)
            source = source.Replace("#define N_LOCAL_OBSERVATIONS 0", FormattableString.Invariant(
                $"#define N_LOCAL_OBSERVATIONS {_plan.Meta[NeowLocalObservationPacking.UniquePools]}"), StringComparison.Ordinal);
        if (_optimizations.GpuPrefix && (stage == 0 || directSuffix))
            source = source.Replace("#define RT2_PREFIX_HASH_CACHE 0", "#define RT2_PREFIX_HASH_CACHE 1", StringComparison.Ordinal);
        if (_optimizations.SuffixProducts && (stage == 0 || directSuffix))
        {
            const string entry = "#else\nvoid main() {\n    uint first=gl_GlobalInvocationID.x*8u;";
            source = source.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!source.Contains(entry, StringComparison.Ordinal)) throw new InvalidOperationException("N.DenseSuffixProductsEntryMissing");
            string body;
            string root;
            if (_optimizations.CompatibleSeedHash)
            {
                body = FamilyGpuComputeUtility.LoadEmbeddedShader("NeowCompatibleSuffixProducts.glsl");
                root = "        uint64_t root = prefix ^ suffix_product(suffix);\n        root = root * prime2() + prime3();";
            }
            else
            {
                string traversal = FamilyGpuComputeUtility.LoadEmbeddedShader(_optimizations.SuffixTiles ? "NeowSuffixTiles.glsl" : "NeowSuffixStride.glsl");
                string predicate = directSuffix ? "direct_first_draw_matches" :
                    _optimizations.LeafyStrikeCheckpoint ? "rt2_interval_leafy" : "rt2_interval_curse";
                string helpers = _optimizations.FourSuffixTiles ? FamilyGpuComputeUtility.LoadEmbeddedShader("NeowFourSuffixTiles.glsl")
                    .Replace("__RT2_SUFFIX_PREDICATE__", predicate, StringComparison.Ordinal) : "";
                string fourTiles = _optimizations.FourSuffixTiles ? "    if (check_four_suffix_tiles(group, offset, count, firstLowPair, prefix)) return;\n" : "";
                body = FamilyGpuComputeUtility.LoadEmbeddedShader("NeowDenseSuffixProducts.glsl")
                    .Replace("__RT2_SUFFIX_ENUMERATION__", traversal.TrimEnd('\r', '\n'), StringComparison.Ordinal)
                    .Replace("__RT2_SUFFIX_TILE_HELPERS__", helpers, StringComparison.Ordinal)
                    .Replace("__RT2_CHECK_FOUR_TILES__", fourTiles, StringComparison.Ordinal);
                root = "        uint64_t root = prefix ^ (upperProduct + (suffix_product(lowPair) << 16u));\n        root = rotl64(root, 23u) * prime2() + prime3();";
            }
            if (directSuffix && _plan.TransformCountPrefix is { } prefix)
                body = "#define N_TRANSFORM_COUNT_PREFIX\n#define N_DENSE_FOLLOW_UP may_supply_prefix\n" +
                    prefix.Shader(_plan.Meta.Length, "plan_meta.values") + "\n" + body;
            else if (directSuffix && _plan.SharedDraws is not null)
                body = "#define N_DENSE_FOLLOW_UP shared_event_matches\n" + body;
            string candidate = FamilyGpuComputeUtility.LoadEmbeddedShader("NeowSuffixCandidate.glsl")
                .Replace("__RT2_SUFFIX_ROOT__", root, StringComparison.Ordinal);
            body = body
                .Replace("__RT2_SUFFIX_CANDIDATE__", candidate.TrimEnd('\r', '\n'), StringComparison.Ordinal)
                .Replace("__RT2_SUFFIX_AVALANCHE__", FamilyGpuComputeUtility.LoadEmbeddedShader("NeowSuffixAvalanche.glsl").TrimEnd('\r', '\n'), StringComparison.Ordinal)
                .Replace("__RT2_SUFFIX_WRITE__", FamilyGpuComputeUtility.LoadEmbeddedShader(directSuffix ? "NeowDirectSuffixWrite.glsl" : "NeowSuffixWrite.glsl").TrimEnd('\r', '\n'), StringComparison.Ordinal)
                .Replace("__RT2_SUFFIX_TABLE_OFFSET__", NeowPrefixHashCache.SuffixProducts.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            string selector = directSuffix ? "#elif N_DIRECT_FIRST_DRAW\n" : "#elif N_STAGE == 0\n";
            source = source.Replace(entry, selector + body + "\n" + entry, StringComparison.Ordinal);
        }
        if (CurseFirstEnabled)
            source = source.Replace("#define N_INTERNAL_ORDER 0", "#define N_INTERNAL_ORDER 1", StringComparison.Ordinal);
        source = source.Replace("/*__RT2_N_INTERNAL_FILTER_ORDER__*/", _curseFirstPlan.Source, StringComparison.Ordinal);
        if ((stage is 0 or 3 || !_privateInput && stage == _optimizations.LeafyCheckpointStage) && _plan.ModernTransformGate is { } gate)
            source = ApplyModernTransformGate(source, gate.ShaderSource(_plan, UsesLeafyLazy, _optimizations.DrawIntervals));
        return _optimizations.DrawIntervals && (_plan.DirectNestedMode != 103 || stage == 0)
            ? ApplyDrawIntervals(source, stage, _plan,
                _privateInput ? null : _optimizations.LeafyCheckpointStage) : source;
    }

    private static string ApplyModernTransformGate(string source, string helperSource)
    {
        const string flag = "#define N_MODERN_TRANSFORM_GATE 0";
        const string helper = "/*__RT2_N_MODERN_TRANSFORM_GATE__*/";
        if (!source.Contains(flag, StringComparison.Ordinal) || !source.Contains(helper, StringComparison.Ordinal))
            throw new InvalidOperationException("N.ModernTransformGateShaderSeam");
        return source.Replace(flag, "#define N_MODERN_TRANSFORM_GATE 1", StringComparison.Ordinal)
            .Replace(helper, helperSource, StringComparison.Ordinal);
    }

    // Compile the same rank boundaries as the corresponding replay.
    internal static string ApplyDrawIntervals(string source, int stage, NeowFamilyGpuPlan plan, int? leafyCheckpointStage = null)
    {
        if (plan.IsMultiplayer || stage is not (0 or 3) && stage != leafyCheckpointStage) return source;
        source = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var helpers = new System.Text.StringBuilder();
        if ((stage == 0 || stage == leafyCheckpointStage) && CompileOfferInterval(plan) is { } curse)
        {
            helpers.Append("bool rt2_interval_curse(uint64_t root) {\n")
                .Append(" uint64_t s=root+plan_u64(31u)+make_u64(0x7f4a7c15u,0x9e3779b9u);\n")
                .Append(" uint64_t s1=splitmix_next(s); uint64_t m=(rotl64(s1*uint64_t(5u),7u)*uint64_t(9u))>>11u;\n")
                .Append(" return ").Append(curse!.GlslExpression("m")).Append(";\n}\n");
            const string predicate = "draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u";
            if (!source.Contains(predicate, StringComparison.Ordinal)) throw new InvalidOperationException("N.IntervalCurseSeamChanged");
            source = source.Replace(predicate, "rt2_interval_curse(root)", StringComparison.Ordinal);
        }
        var pair = CompileLeafyIntervals(plan);
        bool checkpoint = leafyCheckpointStage.HasValue;
        const string leafyHeader = "bool rt2_interval_leafy(uint64_t root) {\n uint64_t seed=root+plan_u64(37u);\n";
        if (checkpoint && stage == 0)
        {
            var firstDraw = CompileTransformFirstDraw(plan) ?? throw new InvalidOperationException("N.TransformFirstDrawUnavailable");
            helpers.Append(leafyHeader)
                .Append(" uint64_t mix=seed+make_u64(0x7f4a7c15u,0x9e3779b9u);\n")
                .Append(" uint approx=uint(splitmix_next(mix)>>32u)*5760u;\n return ")
                .Append(firstDraw.MayMatchExpression()).Append(";\n}\n");
        }
        else if (pair is not null)
        {
            // The mapping already decoded the Transformations output and s1.
            // Consume them here, before either the staged offer or the full N
            // predicate. A checkpoint still gets the root-only entry below.
            if (plan.TransformConditioned && !checkpoint && plan.JointTransformMetaOffset < 0)
                helpers.AppendLine("#if defined(RT2_INPUT_HAS_FIRST) && RT2_N_LEAFY_LAZY\n#define RT2_N_INPUT_LEAFY\n#endif");
            helpers.AppendLine($$"""
                #ifdef RT2_N_INPUT_LEAFY
                bool rt2_interval_input(uint64_t i, out uint64_t root) {
                    uint64_t word, initial_s1;
                    root = rt2_input(i, word, initial_s1);
                    uint64_t seed = root + plan_u64(37u);
                    uint64_t first = word >> 11u;
                #else
                bool rt2_interval_leafy(uint64_t root) {
                    uint64_t seed = root + plan_u64(37u);
                #if RT2_N_LEAFY_LAZY
                    uint64_t mix = seed + make_u64(0x7f4a7c15u,0x9e3779b9u);
                    uint64_t initial_s1 = splitmix_next(mix);
                    uint64_t first = (rotl64(initial_s1*uint64_t(5u),7u)*uint64_t(9u)) >> 11u;
                #else
                    RngState r = rng_initialize(seed);
                    uint64_t first = next_u64(r) >> 11u;
                #endif
                #endif
                    bool a = {{pair.Strike0.GlslExpression("first")}}, b = {{pair.Strike1.GlslExpression("first")}};
                    if (!a && !b) return false;
                #if RT2_N_LEAFY_LAZY
                    uint64_t second = rt2_second_word(seed, initial_s1) >> 11u;
                #else
                    uint64_t second = next_u64(r) >> 11u;
                #endif
                    return (a && ({{pair.Defend1.GlslExpression("second")}})) ||
                           (b && ({{pair.Defend0.GlslExpression("second")}}));
                }
                """);
        }
        if (checkpoint || pair is not null)
        {
            string exact = plan.ModernTransformGate is null ? "rt2_interval_leafy(root)" : "modern_transform_pre_gate(root)";
            if (checkpoint && stage == 0)
            {
                // Every feasible pickup order needs one of the compiled first-draw intervals.
                const string dense = "leafy_pre_gate(root) && rt2_interval_curse(root)";
                if (!source.Contains(dense, StringComparison.Ordinal)) throw new InvalidOperationException("N.LeafyStrikeCheckpointDenseSeam");
                source = source.Replace(dense, "rt2_interval_leafy(root)", StringComparison.Ordinal);
            }
            else if (stage == 4 && stage == leafyCheckpointStage)
            {
                // Recheck both transformations and the offer on the compacted root before
                // applying the original final-curse predicate and passing it to the pair.
                const string compact = "if(!internal_final_curse_gate(root)) continue;";
                if (!source.Contains(compact, StringComparison.Ordinal)) throw new InvalidOperationException("N.LeafyStrikeCheckpointCompactSeam");
                source = source.Replace(compact,
                    $"if(!{exact} || !rt2_interval_curse(root) || !internal_final_curse_gate(root)) continue;",
                    StringComparison.Ordinal);
            }
            else if (stage == 1 && stage == leafyCheckpointStage)
            {
                // Stage 1 reads the original dense checkpoint directly when stage 4
                // is absent. Restore its exact predicates before the pair shuffle.
                const string root = "uint64_t root=make_u64(curse_survivors.values[src+1u],curse_survivors.values[src+2u]);";
                if (!source.Contains(root, StringComparison.Ordinal)) throw new InvalidOperationException("N.LeafyStrikeCheckpointCompactSeam");
                source = source.Replace(root, root + $"\n        if (!{exact} || !rt2_interval_curse(root)) continue;",
                    StringComparison.Ordinal);
            }
            else if (stage == 0 && pair is not null)
                source = source.Replace("if (leafy_pre_gate(root) &&", "if (rt2_interval_leafy(root) &&", StringComparison.Ordinal);
            else if (pair is not null)
                source = source.Replace("if (!leafy_pre_gate(root)) return false;", "if (!rt2_interval_leafy(root)) return false;", StringComparison.Ordinal);
        }
        const string anchor = "#if N_DIRECT_NESTED == 101";
        int insert = source.IndexOf(anchor, StringComparison.Ordinal);
        if (insert < 0) throw new InvalidOperationException("N.IntervalHelperSeamChanged");
        return source.Insert(insert, helpers.ToString());
    }
}
