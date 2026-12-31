using System.Text.RegularExpressions;

namespace RolltheSpire2.Search.FamilyExecution;

internal enum GpuNumericalVariant { NativeFloat64, IntegerRne }

// The shared primitives do not own RNG advancement. Each donor consumes its
// original raw draw once, then passes its words to the selected conversion.
internal static class GpuIntegerNumerics
{
    internal static string NextIntSource => FamilyGpuComputeUtility.LoadEmbeddedShader("NextIntIntegerRne.glsl");
    internal static string UnitFloatSource => FamilyGpuComputeUtility.LoadEmbeddedShader("NextFloatIntegerUnit.glsl");
    internal static GpuNumericRequirements Requirements(GpuNumericalVariant variant) => variant switch
    {
        GpuNumericalVariant.NativeFloat64 => GpuNumericRequirements.Int64 | GpuNumericRequirements.Float64,
        GpuNumericalVariant.IntegerRne => GpuNumericRequirements.Int64,
        _ => GpuNumericRequirements.Unspecified
    };

    // Owner-approved R/S GPU Fast only. Floor can lose a boundary candidate
    // when the game's binary64 product rounds up. Keep compiled intervals
    // and Production Exact on game rounding.
    internal static string BindHistoricalRootDraws(string source, string owner) =>
        BindRootShader(source, owner, """
            uint rt2_rank(uint64_t raw, uint bound) {
                uint64_t mantissa = raw >> 11u;
                uint mantissa_low = uint(mantissa);
                uint mantissa_high = uint(mantissa >> 32u);
                uint64_t low_product = uint64_t(mantissa_low) * uint64_t(bound);
                uint64_t upper_limb = uint64_t(mantissa_high) * uint64_t(bound) + (low_product >> 32u);
                return uint(upper_limb >> 21u);
            }
            """, integerOnly: true);

    // T, V, E and the public ordinal kernels use the same scalar xoshiro
    // state and visible-seed codec. Select the conversion before assembly.
    // No donor has to recognize another family's function body.
    internal static string BindRootDraws(string source, GpuNumericalVariant variant, string owner, bool unitFloat = false)
    {
        string conversion;
        if (variant == GpuNumericalVariant.NativeFloat64)
        {
            conversion = """
                uint rt2_rank(uint64_t raw, uint bound) {
                    const double unit = 1.1102230246251565e-16lf;
                    double unit_sample = double(raw >> 11u) * unit;
                    return uint(unit_sample * double(bound));
                }
                """;
            if (unitFloat) conversion += "\nfloat next_float(){return float(double(next_u64()>>11u)*1.1102230246251565e-16lf);}";
        }
        else if (variant == GpuNumericalVariant.IntegerRne)
        {
            conversion = NextIntSource + "\n" + """
                uint rt2_rank(uint64_t raw, uint bound) {
                    return rt2_next_int_rne_raw32(uint(raw), uint(raw >> 32u), bound);
                }
                """;
            if (unitFloat) conversion += "\n" + UnitFloatSource +
                "\nfloat next_float(){uint64_t raw=next_u64();return rt2_next_float_from_words_u32(uvec2(uint(raw),uint(raw>>32u)));}";
        }
        else throw new ArgumentOutOfRangeException(nameof(variant));
        return BindRootShader(source, owner, conversion, integerOnly: variant == GpuNumericalVariant.IntegerRne);
    }

    private static string BindRootShader(string source, string owner, string conversion, bool integerOnly)
    {
        string rng = FamilyGpuComputeUtility.LoadFamilyShaderWithVisibleSeedRootHash("RootDraws.glsl") + conversion;
        rng += "\nuint next_int(uint bound) { return rt2_rank(next_u64(), bound); }";
        source = ReplaceUnique(source, "/*__RNG__*/", rng + "\n", owner);
        if (!integerOnly) return source;
        source = NormalizeLines(source);
        // R and S are integer-only from the start. Dual templates also
        // declare the extension needed by their native variant.
        if (source.Contains("#extension GL_EXT_shader_explicit_arithmetic_types_float64", StringComparison.Ordinal))
            source = RemoveFloat64Extension(source, owner);
        return RequireNoFloat64(source, owner);
    }

    internal static string NormalizeLines(string source) => source.Replace("\r\n", "\n", StringComparison.Ordinal);

    internal static string ReplaceUnique(string source, string before, string after, string owner)
    {
        int first = source.IndexOf(before, StringComparison.Ordinal);
        if (first < 0 || first != source.LastIndexOf(before, StringComparison.Ordinal))
            throw new InvalidOperationException(owner + ".IntegerRne.SourceSeamChanged");
        return source.Replace(before, after, StringComparison.Ordinal);
    }

    internal static string RemoveFloat64Extension(string source, string owner) => ReplaceUnique(source,
        "#extension GL_EXT_shader_explicit_arithmetic_types_float64 : require\n", "", owner);

    internal static string RequireNoFloat64(string source, string owner)
    {
        string code = Regex.Replace(source, @"/\*.*?\*/|//[^\r\n]*", "", RegexOptions.Singleline);
        if (Regex.IsMatch(code, @"\b(?:double|dvec[234]|dmat[234](?:x[234])?|\w*float64\w*)\b|\b\d[\w.+-]*lf\b"))
            throw new InvalidOperationException(owner + ".IntegerRne.UnconvertedFloat64Source");
        return source;
    }
}
