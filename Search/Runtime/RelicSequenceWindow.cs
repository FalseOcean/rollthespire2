using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

// Positions belong to the remaining lane. Its original size distinguishes a
// consumed slot from a position the model could never observe.
internal readonly record struct RelicSequenceWindow(
    SearchDisposition Disposition, RelicSequenceEntryResult[] Observed, string Issue = "")
{
    internal static RelicSequenceWindow Compare(RelicSequencePredictionResult prediction,
        RelicSequenceSearchCondition condition, IReadOnlyList<ModelKey> removed, int index)
    {
        var lane = prediction.GetPlayerLane(condition.Lane, removed);
        bool complete = lane?.Precision == PredictionPrecision.Exact;
        var entries = lane?.Entries ?? [];
        int known = 0;
        while (known < entries.Count && entries[known].Precision == PredictionPrecision.Exact) known++;
        var range = entries.Take(known).Where(item => condition.RangeMode == SearchSequenceRangeMode.FirstN
            ? item.Position <= condition.RangeValue : item.Position == condition.RangeValue).ToArray();

        if (complete && condition.RangeMode == SearchSequenceRangeMode.ExactSlot && condition.RangeValue > lane!.TotalCount)
        {
            if (condition.RangeValue <= prediction.GetPlayerLane(condition.Lane)!.TotalCount)
                return new(SearchDisposition.NoMatch, range, $"RelicSequenceSlotConsumed:{condition.Lane}:{condition.RangeValue}");
            return new(SearchDisposition.Unknown, range, $"RelicSequenceSlotUnavailable:{condition.Lane}:{condition.RangeValue}");
        }
        if (complete && known < Math.Min(condition.RangeValue, lane!.TotalCount))
            return new(SearchDisposition.Unknown, range, $"RelicSequenceRangeNotExact:{condition.Lane}:{condition.RangeValue}");

        bool matches = QueryKeySetPredicate.MatchesKeySet(range.Select(e => e.RelicKey), condition.Keys);
        if (!complete && known < condition.RangeValue)
        {
            bool banned = range.Any(entry => condition.Keys.Ban.Contains(entry.RelicKey));
            if (!banned && (range.Length == 0 || condition.Keys.Ban.Count > 0 || !matches))
                return new(SearchDisposition.Unknown, range, $"RelicSequenceRangeNotExact:{condition.Lane}:{condition.RangeValue}:{lane?.IssueCode}");
        }
        return matches ? new(SearchDisposition.Match, range) :
            new(SearchDisposition.NoMatch, range, $"RelicSequenceConditionRejected:{condition.Lane}:{index}");
    }

    // A positive target in a prefix may occur after position one. A pure
    // exclusion is supported by the range, with no positive item to identify.
    internal SearchMatchEvidence Evidence(RelicSequenceSearchCondition condition, int index, EvidenceCode source)
    {
        var hit = Observed.FirstOrDefault(entry =>
            condition.Keys.Any.Contains(entry.RelicKey) || condition.Keys.All.Contains(entry.RelicKey));
        return new("RelicSequenceConditionMatched", hit?.RelicKey, $"relic-sequence:{condition.Lane}",
            EvidenceCode: source, Ordinal: hit?.Position ??
                (condition.RangeMode == SearchSequenceRangeMode.ExactSlot ? condition.RangeValue : null),
            ConditionId: "relic-sequence-" + index);
    }
}
