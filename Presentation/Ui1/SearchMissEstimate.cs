using System.Globalization;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Predictability;

namespace RolltheSpire2.Presentation.Ui1;

// A comparison with independent trials of the same size. Enumeration itself is
// deterministic. Never use this value to update the per-seed probability or ETA.
internal readonly record struct SearchMissEstimate(long Count, double Probability)
{
    internal static SearchMissEstimate? From(double probability, ulong start,
        SearchContinuationSnapshot checkpoint, SearchProgressSnapshot progress)
    {
        // Parallel completion can raise ScannedCount beyond a gap. A checkpoint
        // can also advance past a retained fault or an outstanding delivery.
        if (!(probability > 0 && probability < 1) ||
            progress.State is not (SearchRunState.Running or SearchRunState.Completed or SearchRunState.Cancelled) ||
            progress.LastDisposition != SearchDisposition.NoMatch || progress.MatchCount != 0 ||
            progress.UnverifiedCandidateCount != 0 || progress.PendingCandidateCount != 0 ||
            progress.TargetCandidateCount != 0 || progress.ModeledNonHitCount != 0 ||
            progress.ModeledNonHitSampleReceived || checkpoint.ModeledNonHitSampleReceived ||
            !string.IsNullOrEmpty(progress.FailureCode) ||
            checkpoint.PendingCandidates.Count != 0 || checkpoint.PublishedOrdinals.Count != 0 ||
            checkpoint.UnreceivedOrdinals is not { Count: 0 } || checkpoint.MapSearch?.Applied == true ||
            checkpoint.NextOrdinal <= start || progress.ScannedCount <= 0) return null;

        ulong count = checkpoint.NextOrdinal - start;
        if (count > (ulong)progress.ScannedCount || progress.ScannedCount > progress.RequestedScanCount) return null;
        return new((long)count, Math.Exp(count * SearchPredictabilityMath.LogMissProbability(probability)));
    }

    internal string Describe(IUiTextProvider text, double equivalentScanFactor = 1d)
    {
        // Neither rounding nor floating-point underflow establishes certainty.
        string chance = Probability switch
        {
            < .001 => "<0.1%",
            > .999 => ">99.9%",
            _ => (100 * Probability).ToString("0.0", CultureInfo.InvariantCulture) + "%"
        };
        return text.Format("workflow.results.miss_estimate", (Count * equivalentScanFactor).ToString("N0", UiLanguages.Culture(text.LanguageCode)), chance);
    }
}
