using System.Text;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class SearchCandidateSource
{
    internal static string Word(ulong value) => $"((uint64_t(0x{value >> 32:x8}u)<<32u)|uint64_t(0x{(uint)value:x8}u))";

    // Emit constants from the frozen CPU layout, not from player text or a
    // query-global switch. The resulting source participates in both caches.
    internal string Specialize(string shader)
    {
        int offset = shader.IndexOf("layout(", StringComparison.Ordinal);
        if (offset < 0) throw new InvalidOperationException("CandidateShaderLayoutMissing");
        string body = Kind == SearchCandidateKind.Direct
            ? "uint64_t rt2_root(uint64_t i) { return i; }"
            : FirstDrawShader();
        return shader.Insert(offset, "\n#define RT2_MAPPED_SOURCE 1\n" + body + "\n");
    }

    private string FirstDrawShader()
    {
        var s = new StringBuilder("#define RT2_INPUT_HAS_FIRST 1\nuint64_t rt2_output(uint64_t i) {\n");
        ulong count = (ulong)_ranges.Length, common = _striped / count;
        if (count > 1)
        {
            s.AppendLine($" if (i >= {Word(_striped)}) {{");
            ulong cursor = _striped;
            foreach (var r in _ranges)
            {
                ulong extra = ((r.UpperExclusive - r.LowerInclusive) << 11) - common;
                if (extra == 0) continue;
                s.AppendLine($"  if (i < {Word(cursor + extra)}) return {Word((r.LowerInclusive << 11) + common)} + (i - {Word(cursor)});");
                cursor += extra;
            }
            s.AppendLine(" }");
        }
        if (count == 1) s.AppendLine($" return {Word(_ranges[0].LowerInclusive << 11)} + i;");
        else
        {
            s.AppendLine(count == 2 ? " uint rank = uint(i) & 1u; i >>= 1u;" :
                FormattableString.Invariant($" uint rank = uint(i % uint64_t({count}u)); i /= uint64_t({count}u);"));
            for (int k = 0; k < _ranges.Length; k++)
            {
                if (k != _ranges.Length - 1) s.Append(FormattableString.Invariant($" if (rank == {k}u)"));
                s.AppendLine($" return {Word(_ranges[k].LowerInclusive << 11)} + i;");
            }
        }
        s.AppendLine($$"""
            }
            uint64_t rt2_input(uint64_t i, out uint64_t first, out uint64_t b) {
                first=rt2_output(i);
                uint64_t t=first*{{Word(0x8e38e38e38e38e39UL)}};
                b=((t>>7u)|(t<<57u))*{{Word(0xcccccccccccccccdUL)}};
                uint64_t w=(b^(b>>31u)^(b>>62u))*{{Word(0x319642b2d24d8ec3UL)}};
                uint64_t u=(w^(w>>27u)^(w>>54u))*{{Word(0x96de1b173f119089UL)}};
                return (u^(u>>30u)^(u>>60u))-{{Word(_bias)}};
            }
            uint64_t rt2_root(uint64_t i) {
                uint64_t first, b;
                return rt2_input(i, first, b);
            }
            """);
        return s.ToString();
    }
}
