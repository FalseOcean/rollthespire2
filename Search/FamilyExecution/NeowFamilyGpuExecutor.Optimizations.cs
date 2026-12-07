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

    internal static string TerminalCurseGateShader(NeowFamilyGpuPlan plan, NeowStaticDrawGateCompiler.Gate gate) =>
        FormattableString.Invariant($$"""
            bool direct_first_draw_matches(uint64_t root) {
                // The first xoshiro output reads only the second SplitMix word.
                uint64_t state = root + make_u64(0x{{plan.Meta[31]:x8}}u,0x{{plan.Meta[32]:x8}}u) + make_u64(0x7f4a7c15u,0x9e3779b9u);
                uint64_t s1 = splitmix_next(state);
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
        if (!compact && plan.UsesStagedDense && plan.Meta[39] is > 0 and <= 10 &&
            NeowStaticDrawGateCompiler.TryCompileRanks((int)plan.Meta[39],
                i => (plan.Meta[69] & (1u << i)) == 0 && plan.Meta[71 + i] != uint.MaxValue, 2, out _,
                binary64: plan.UsesChildShuffle)) return true;
        if (plan.ModernTransformGate is not null)
            return NeowModernTransformGate.CompileIntervals(plan) is not null;
        return plan.UsesLeafyPreGate && plan.Conditions[20] == 2 &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[21]], 2, out _) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[22]], 2, out _) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[21]], 2, out _) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[22]], 2, out _);
    }

    private string ApplyOptimizations(string source, int stage)
    {
        if (_plan.IsMultiplayer) return source;
        if (stage is 2 or 3 && _plan.LocalObservationRevision.Length != 0)
            source = source.Replace("#define N_LOCAL_OBSERVATIONS 0", FormattableString.Invariant(
                $"#define N_LOCAL_OBSERVATIONS {_plan.Meta[NeowLocalObservationPacking.UniquePools]}"), StringComparison.Ordinal);
        if (_optimizations.GpuPrefix && stage == 0)
            source = source.Replace("#define RT2_PREFIX_HASH_CACHE 0", "#define RT2_PREFIX_HASH_CACHE 1", StringComparison.Ordinal);
        if (_optimizations.SuffixProducts && stage == 0)
        {
            const string entry = "#else\nvoid main() {\n    uint first=gl_GlobalInvocationID.x*8u;";
            source = source.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!source.Contains(entry, StringComparison.Ordinal)) throw new InvalidOperationException("N.DenseSuffixProductsEntryMissing");
            string body = FamilyGpuComputeUtility.LoadEmbeddedShader("NeowDenseSuffixProducts.glsl")
                .Replace("__RT2_SUFFIX_TABLE_OFFSET__", NeowPrefixHashCache.SuffixProducts.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            source = source.Replace(entry, "#elif N_STAGE == 0\n" + body + "\n" + entry, StringComparison.Ordinal);
        }
        if (CurseFirstEnabled)
            source = source.Replace("#define N_INTERNAL_ORDER 0", "#define N_INTERNAL_ORDER 1", StringComparison.Ordinal);
        source = source.Replace("/*__RT2_N_INTERNAL_FILTER_ORDER__*/", _curseFirstPlan.Source, StringComparison.Ordinal);
        if (stage is 0 or 3 && _plan.ModernTransformGate is { } gate)
            source = ApplyModernTransformGate(source, gate.ShaderSource(_plan, UsesLeafyLazy, _optimizations.DrawIntervals));
        return _optimizations.DrawIntervals && (_plan.DirectNestedMode != 103 || stage == 0)
            ? ApplyDrawIntervals(source, stage, _plan) : source;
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

    // Modern solo curse draws use game binary64. Leafy and historical curse
    // draws retain the integer map consumed by their corresponding replay.
    internal static string ApplyDrawIntervals(string source, int stage, NeowFamilyGpuPlan plan)
    {
        if (plan.IsMultiplayer || stage is not (0 or 3)) return source;
        source = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var helpers = new System.Text.StringBuilder();
        if (stage == 0 && plan.Meta[39] is > 0 and <= 10 &&
            NeowStaticDrawGateCompiler.TryCompileRanks((int)plan.Meta[39],
                i => (plan.Meta[69] & (1u << i)) == 0 && plan.Meta[71 + i] != uint.MaxValue, 2, out var curse,
                binary64: plan.UsesChildShuffle))
        {
            helpers.Append("bool rt2_interval_curse(uint64_t root) {\n")
                .Append(" uint64_t s=root+plan_u64(31u)+make_u64(0x7f4a7c15u,0x9e3779b9u);\n")
                .Append(" uint64_t s1=splitmix_next(s); uint64_t m=(rotl64(s1*uint64_t(5u),7u)*uint64_t(9u))>>11u;\n")
                .Append(" return ").Append(curse!.GlslExpression("m")).Append(";\n}\n");
            const string predicate = "draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u";
            if (!source.Contains(predicate, StringComparison.Ordinal)) throw new InvalidOperationException("N.IntervalCurseSeamChanged");
            source = source.Replace(predicate, "rt2_interval_curse(root)", StringComparison.Ordinal);
        }
        if (plan.UsesLeafyPreGate && plan.Conditions[20] == 2 &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[21]], 2, out var s0) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Strike, (int)plan.Meta[58], [plan.Conditions[22]], 2, out var s1) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[21]], 2, out var d0) &&
            NeowStaticDrawGateCompiler.TryCompilePool(plan.Defend, (int)plan.Meta[59], [plan.Conditions[22]], 2, out var d1))
        {
            // Overrides can isolate lazy initialization. Intervals alone
            // initialize the same four words as the original Leafy gate.
            helpers.Append("bool rt2_interval_leafy(uint64_t root) {\n uint64_t seed=root+plan_u64(37u);\n uint64_t first,second;\n")
                .Append("#if RT2_N_LEAFY_LAZY\n uint64_t mix=seed+make_u64(0x7f4a7c15u,0x9e3779b9u); uint64_t initial_s1=splitmix_next(mix);\n")
                .Append(" first=(rotl64(initial_s1*uint64_t(5u),7u)*uint64_t(9u))>>11u;\n#else\n RngState r=rng_initialize(seed); first=next_u64(r)>>11u;\n#endif\n")
                .Append(" bool a=").Append(s0!.GlslExpression("first")).Append(", b=").Append(s1!.GlslExpression("first")).Append("; if(!a&&!b)return false;\n")
                .Append("#if RT2_N_LEAFY_LAZY\n mix=seed; uint64_t initial_s0=splitmix_next(mix); mix+=make_u64(0x7f4a7c15u,0x9e3779b9u); uint64_t initial_s2=splitmix_next(mix);\n")
                .Append(" second=(rotl64((initial_s1^initial_s2^initial_s0)*uint64_t(5u),7u)*uint64_t(9u))>>11u;\n#else\n second=next_u64(r)>>11u;\n#endif\n")
                .Append(" return (a&&(").Append(d1!.GlslExpression("second")).Append("))||(b&&(").Append(d0!.GlslExpression("second")).Append("));\n}\n");
            const string call = "if (leafy_pre_gate(root) &&";
            if (stage == 0) source = source.Replace(call, "if (rt2_interval_leafy(root) &&", StringComparison.Ordinal);
            else source = source.Replace("if (!leafy_pre_gate(root)) return false;", "if (!rt2_interval_leafy(root)) return false;", StringComparison.Ordinal);
        }
        const string anchor = "#if N_DIRECT_NESTED == 101";
        int insert = source.IndexOf(anchor, StringComparison.Ordinal);
        if (insert < 0) throw new InvalidOperationException("N.IntervalHelperSeamChanged");
        return source.Insert(insert, helpers.ToString());
    }
}
