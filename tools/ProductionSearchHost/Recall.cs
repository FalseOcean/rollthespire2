using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;

// An exhaustive control for a short, fully decidable interval. Never infer recall
// from agreement between two filters that may both have discarded the same seed.
internal static class Recall
{
    public static void CheckRange(PreparedSearch plan)
    {
        if (plan.ScanCount is <= 0 or > 8192 || plan.TargetMatchCount < plan.ScanCount ||
            plan.RunOptions.SkipExactValidation)
            throw new ArgumentException("Use 1..8192 roots, a target >= scan count and full validation");
    }

    public static void Compare(PreparedSearch plan, ulong start, List<string> confirmed,
        SearchProgressSnapshot progress, ulong next)
    {
        var profile = RuntimeProfileRegistry.Select(plan.Model.Detection);
        var expected = new HashSet<string>(StringComparer.Ordinal);
        for (long i = 0; i < plan.ScanCount; i++)
        {
            string seed = VisibleSeedCandidateCodec.FormatOrdinal(profile, start + (ulong)i);
            var truth = ProductionExactSearchEvaluator.Evaluate(plan.Model, TrustedRootHashInput.FromCanonicalSeed(profile, seed));
            if (truth.IsMatch) expected.Add(seed);
            else if (truth.Evaluation.Disposition != SearchDisposition.NoMatch)
                throw new InvalidDataException($"Inconclusive reference at {seed}: {truth.Evaluation.Disposition} {truth.FailureCode}");
        }
        if (progress.State != SearchRunState.Completed || progress.ScannedCount != plan.ScanCount ||
            progress.PendingCandidateCount != 0 || progress.UnverifiedCandidateCount != 0 ||
            next != start + (ulong)plan.ScanCount || progress.MatchCount != expected.Count ||
            confirmed.Count != expected.Count || !expected.SetEquals(confirmed))
            throw new InvalidDataException($"Recall mismatch. Expected {expected.Count}, delivered {confirmed.Count}, " +
                $"first missing {expected.Except(confirmed).FirstOrDefault()}, extra {confirmed.Except(expected).FirstOrDefault()}, " +
                $"cursor {next}, progress {progress}");
        Console.WriteLine($"Recall checked {plan.ScanCount} consecutive seeds, matches {confirmed.Count}");
    }
}
