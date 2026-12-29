using RolltheSpire2.Search.FamilyExecution.TransformationCounts;

namespace RolltheSpire2.Search.FamilyExecution;

// Does not consume an RNG word. The observed program is only a necessary
// predicate. The caller still executes its original complete matcher.
internal static class TransformationGate
{
    private sealed record Pick(TransformationCountPrefix Gate, double Fee);
    private static double Fee(TransformationCountPrefix q)
    {
        double u = 1 - Math.Pow(1 - q.EstimateReplayFraction(), 32);
        return .66 * q.Skip + (q.UsesMask ? 1.5 : q.IntervalCount == 2 ? 1.18 : 1) * q.Draws + 24 * u;
    }
    private static Pick? Best(Model model)
    {
        if (!CountProjection.Valid(model)) return null;
        Pick? best = null;
        int cap = CountProjection.Limit, spent = 0;
        for (int b = 0; b < model.Blocks.Length; b++)
        {
            var block = model.Blocks[b];
            if (block.Count is < 2 or > CountProjection.Depth || block.Skip > 4) continue;
            var proof = CountProjection.Infer(model, b, cap);
            if (proof == null) continue;
            cap -= (int)proof.Effort;
            foreach (var u in proof.Gates)
            {
                if (u.Lower < 2 || block.Count - u.Lower > 10) continue;
                if (++spent > 384) return best;
                var gate = TransformationCountPrefix.TryCompile(block.Stream, block.Count, block.Count, u.Lower, block.Rank.Length,
                    j => proof.Marked(u.Subset, j), block.Skip);
                if (gate == null) continue;
                double fee = Fee(gate);
                if (best == null || fee < best.Fee - 1e-8) best = new(gate, fee);
            }
        }
        return best;
    }

    // A lower bound on the number of required hits in one fixed draw block.
    // Keep the existing prefix unless the estimated work drops by at least 6%.
    internal static TransformationCountPrefix? Select(Model model, TransformationCountPrefix? original)
    {
        var best = Best(model);
        return best != null && (original == null || best.Fee < .94 * Fee(original)) ? best.Gate : original;
    }
}
