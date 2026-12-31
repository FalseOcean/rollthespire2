using RolltheSpire2.Search.FamilyExecution.TransformationCounts;

namespace RolltheSpire2.Search.FamilyExecution;

// Does not consume an RNG word. The observed program is only a necessary
// predicate. The caller still executes its original complete matcher.
internal sealed record TransformationGate(Model? Counts, TransformationCountPrefix? Gpu, CpuCountPrefix? Cpu)
{
    // If every feasible histogram uses a subset for every draw of a
    // block, its first word must also belong to that subset. Other blocks
    // have already been credited. A consumed prefix still disqualifies it.
    internal static void OfferFirstDraws(Model model, SearchCandidateSource.Draws draws)
    {
        int budget = CountProjection.Limit;
        for (int b = 0; b < model.Blocks.Length; b++)
        {
            var block = model.Blocks[b];
            if (block.Skip != 0 || CountProjection.Infer(model, b, budget) is not { } proof) continue;
            budget -= (int)proof.Effort;
            uint necessary = uint.MaxValue;
            foreach (var gate in proof.Gates)
                if (gate.Lower == block.Count) necessary &= gate.Subset;
            if (proof.Symbol.All(s => s >= 0 && ((necessary >> s) & 1) != 0)) continue;
            // After one miss, a set required in all but one draw has
            // become mandatory. This argument applies within the same
            // fixed pool, never across a gap or a subsequent pickup.
            Func<int, bool> After(int first)
            {
                uint next = necessary;
                foreach (var gate in proof.Gates)
                    if (gate.Lower == block.Count - 1 && !proof.Marked(gate.Subset, first))
                        next &= gate.Subset;
                return rank => proof.Marked(next, rank);
            }
            draws.Require(block.Stream, block.Rank.Length, rank => proof.Marked(necessary, rank),
                afterFirst: block.Count >= 2 ? After : null);
        }
    }

    // Many ranks may be individually legal targets while the rest are
    // forbidden (e.g. all remaining cards must be rare). One output can
    // reject before a high copy-count scan on this or another stream.
    internal Func<ulong, bool>? RejectBlockedFirst(SearchCandidateSource source)
    {
        if (Counts is null) return null;
        foreach (var block in Counts.Blocks)
        {
            if (block.Skip != 0 || source.ConditionsStream(block.Stream) ||
                block.Rank.Count(x => x == CountProjection.Blocked) * 2 < block.Rank.Length) continue;
            var ranks = block.Rank;
            ulong stream = block.Stream;
            return root => ranks[Beta110FastRng.Rank(Beta110FastRng.FirstOutput(unchecked(root + stream)) >> 11, ranks.Length)] != CountProjection.Blocked;
        }
        return null;
    }

    // Each row occupies a byte. A draw adds at most one to any row and
    // CountProjection.Valid limits the total to 96, so addition cannot carry.
    // A hit may advance several rows. Preserve all gaps, including Trial
    // and unobserved pickups. Original scoped replay checks the survivors.
    internal static bool MayMatch(Model counts, ulong root)
    {
        ulong sum = 0, stream = 0;
        int next = -1;
        Beta110FastRng rng = default;
        foreach (var block in counts.Blocks)
        {
            if (next < 0 || stream != block.Stream || next > block.Skip)
            {
                stream = block.Stream;
                rng = new(unchecked(root + stream));
                next = 0;
            }
            for (; next < block.Skip; next++) rng.NextUnit53();
            var rank = block.Rank;
            for (int j = 0; j < block.Count; j++)
            {
                ulong effects = rank[rng.NextInt(rank.Length)];
                if (effects == CountProjection.Blocked) return false;
                sum += effects;
            }
            next += block.Count;
        }
        for (int i = 0; i < counts.Bounds.Length; i++)
        {
            var row = counts.Bounds[i];
            int value = CountProjection.Get(sum, i);
            if (value < row.Min || value > row.Max) return false;
        }
        return true;
    }

    private static double Fee(TransformationCountPrefix q)
    {
        double u = 1 - Math.Pow(1 - q.EstimateReplayFraction(), 32);
        return .66 * q.Skip + (q.UsesMask ? 1.5 : q.IntervalCount == 2 ? 1.18 : 1) * q.Draws + 24 * u;
    }

    private static IEnumerable<TransformationCountPrefix> Alternatives(Model model)
    {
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
                if (++spent > 384) yield break;
                var gate = TransformationCountPrefix.TryCompile(block.Stream, block.Count, block.Count, u.Lower, block.Rank.Length,
                    j => proof.Marked(u.Subset, j), block.Skip);
                if (gate is not null) yield return gate;
            }
        }
    }

    // Both devices see the same necessary predicates. Keep the tuned GPU
    // prefix unless its estimated work drops by at least 6%. No corresponding
    // constraint on CPU selection or dependence on a GPU being present.
    internal static TransformationGate Select(Model? model, TransformationCountPrefix? original, SearchCandidateSource source)
    {
        var cpu = CpuCountPrefix.TryCreate(original, source);
        var gpu = original;
        double best = original is null ? double.PositiveInfinity : .94 * Fee(original);
        if (model is not null)
        {
            foreach (var gate in Alternatives(model))
            {
                double fee = Fee(gate);
                if (fee < best - 1e-8) { best = fee; gpu = gate; }
                var candidate = CpuCountPrefix.TryCreate(gate, source);
                if (candidate is not null && (cpu is null || candidate.Cost < cpu.Cost)) cpu = candidate;
            }
        }
        return new(model, gpu, cpu);
    }
}
