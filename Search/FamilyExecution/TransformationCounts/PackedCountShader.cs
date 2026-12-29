using System.Text;
using RolltheSpire2.Search.FamilyExecution.TransformationCounts;
namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record PackedCountShader(Pack Layers, int Base, uint[] Words)
{
    // Use one bounded sum for broad masks or multiple counters. Keep a
    // narrow existing gate when it already rejects almost all candidates.
    internal static PackedCountShader? Select(uint[][] prior, Model m, TransformationCountPrefix? gate)
    {
        if (m.Hidden) return null;
        // When a prefix already reads most of a long repeated block,
        // count the other requested ranks in the same pass.
        bool longCount = gate is { Draws: >= 7 } && m.Bounds.Length >= 2 &&
            gate.Draws + 1 >= m.Blocks.Sum(b => b.Count);
        if (gate != null && !longCount && (!gate.UsesMask || gate.EstimateReplayFraction() < .002)) return null;
        var pack = MakePack.Compile(m, 10, NeowStaticDrawGateCompiler.Binary64Boundary);
        if (pack == null) return null;
        var names = pack.Views.Select(x => x.Stream).Distinct().ToArray();
        uint[] payload = [.. pack.Data, .. names.SelectMany(v => new uint[] { (uint)v, (uint)(v >> 32) })];
        return new(pack, prior[0].Length, payload);
    }
    private string Program()
    {
        var code = new StringBuilder();
        void Add(FormattableString s) => code.Append("    ").Append(FormattableString.Invariant(s)).Append('\n');

        var p = Layers;
        // At this point the complete T conjunction follows. Preserve the
        // operator in TE for the independent downstream projection.
        code.AppendLine("bool may_supply_prefix(uint64_t root) { return true; }");
        code.AppendLine("bool matches(uint64_t root) {");
        Add($"uint boundsTotal=0u;");
        int named = Base + p.Data.Length;
        foreach (var obs in p.Views.GroupBy(v => v.Stream))
        {
            Add($"{{");
            Add($"uint64_t countStream=root+make_u64(plan.v[{named}u],plan.v[{named + 1}u]);");
            named += 2;
            Add($"uint64_t wa=splitmix_next(countStream); uint64_t wb=splitmix_next(countStream);");
            Add($"uint64_t wc=splitmix_next(countStream); uint64_t wd=splitmix_next(countStream);");
            foreach (var t in "abcd") Add($"uvec2 {t}=uvec2(uint(w{t}),uint(w{t}>>32u));");
            Add($"uvec2 f=a^d; c=c^a^b;");
            var view = obs.ToDictionary(x => x.Cursor);
            int used = view.Keys.Max() + 1;
            for (int j = 0; j < used; j++)
            {
                Add($"{{");
                if (view.TryGetValue(j, out var v))
                {
                    Add($"uint z=b.y*5760u;");
                    Add($"boundsTotal+=plan.v[{Base + v.Table}u+(z>>{32 - p.Log}u)];");
                }
                if (j + 1 < used)
                {
                    if (j + 2 == used) Add($"b=c;");
                    else
                    {
                        Add($"uvec2 y=f^uvec2(b.x<<17u,(b.y<<17u)|(b.x>>15u));");
                        if (j + 3 < used) Add($"uvec2 t=d^b;d=(t.yx<<13u)|(t>>19u);f^=b^d;");
                        Add($"b=c;c=y;");
                    }
                }
                Add($"}}");
            }
            Add($"}}");
        }
        if (named != Base + Words.Length) throw new InvalidDataException();
        string Constraints(bool certain)
        {
            List<string> list = [];
            foreach (var c in p.Columns)
            {
                int min = c.Shift + (certain ? 0 : 16), max = c.Shift + (certain ? 16 : 0);
                if (c.Min > 0) list.Add(FormattableString.Invariant($"((boundsTotal>>{min}u)&{c.Mask}u)>={c.Min}u"));
                if (c.Max < c.Cap) list.Add(FormattableString.Invariant($"((boundsTotal>>{max}u)&{c.Mask}u)<={c.Max}u"));
            }
            return string.Join(" && ", list);
        }
        Add($"if(!({Constraints(false)}))return false;");
        Add($"if({Constraints(true)})return true;");
        Add($"return matchesOriginal(root);");
        return code.Append("}\n").ToString();
    }
    internal string Splice(string src)
    {
        const string hook = "bool matches(uint64_t root) {";
        if (!src.Contains(hook, StringComparison.Ordinal)) throw new InvalidDataException();
        src = src.Replace(hook, "bool matchesOriginal(uint64_t root) {", StringComparison.Ordinal);
        src = GpuIntegerNumerics.ReplaceUnique(src, "void main() {", Program() + "\nvoid main() {", "PackedCountShader");
        return GpuIntegerNumerics.ReplaceUnique(src, "if (matches(root))", "if (may_supply_prefix(root) && matches(root))", "PackedCountShader");
    }
}
