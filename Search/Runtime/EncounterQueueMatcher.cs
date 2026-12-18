using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Runtime;

internal static class EncounterQueueMatcher
{
    internal static SearchQueryEvaluation Evaluate(IReadOnlyList<EncounterQueueSearchCondition> conditions,
        WorldPredictionResult? world, WorldAuthoritySnapshot? authority)
    {
        string? unknown = null;
        var evidence = new List<SearchMatchEvidence>();
        foreach (var condition in conditions)
        {
            var window = Compare(condition, world, authority);
            if (window.Disposition == SearchDisposition.NoMatch) return SearchQueryEvaluation.NoMatch(window.Issue);
            if (window.Disposition == SearchDisposition.Unknown) { unknown ??= window.Issue; continue; }
            evidence.AddRange(window.Entries.Select(entry => new SearchMatchEvidence("EncounterQueueMatched", entry.EncounterKey,
                $"encounter:act{condition.Act}:{condition.Kind}:{condition.RangeMode}{condition.RangeValue}", Act: condition.Act,
                Ordinal: entry.Ordinal, AuthorityFingerprint: authority?.SnapshotFingerprint ?? "",
                ConditionId: $"encounter-{condition.Act}-{condition.Kind}-{condition.RangeMode}-{condition.RangeValue}")));
        }
        return unknown is not null ? SearchQueryEvaluation.Unknown(unknown) : SearchQueryEvaluation.Match(evidence);
    }

    internal readonly record struct Window(SearchDisposition Disposition, string Issue, IReadOnlyList<EncounterSequenceEntryResult> Entries);

    // Strong #1 follows the weak segment in the displayed normal queue.
    // Retain those original ordinals when comparing even a rejected window.
    internal static Window Compare(EncounterQueueSearchCondition condition, WorldPredictionResult? world,
        WorldAuthoritySnapshot? authority)
    {
        var generation = authority?.Beta109Generation;
        if (generation is { SelectedActsExact: true } && condition.Act > 0 && condition.Act <= generation.SelectedActs.Count)
        {
            ModelKey selected = generation.SelectedActs[condition.Act - 1];
            if (selected.IsValid && condition.VariantKey is { } required && selected != required)
                return new(SearchDisposition.NoMatch, "EncounterQueue.VariantMismatch", []);
            var shape = generation.OrderedActCatalog.FirstOrDefault(a => a.ActKey == selected);
            if (condition.Kind == EncounterQueueKind.Elite && generation.WorldGenerationHooksExact &&
                shape is { EncounterRetryShapeExact: true, EliteEncounterSlots: 15 } && condition.RangeValue > 15)
                return new(SearchDisposition.NoMatch, "EncounterQueue.PositionAbsent", []);
        }
        if (condition.IsTrain)
        {
            if (world is not { SelectedActs.Count: >= 3, TrainSeed: { } root })
                return new(SearchDisposition.Unknown, "EncounterQueue.ObservationMissing:Act3", []);
            var selectedAct = world.SelectedActs[2];
            if (selectedAct.Entry != "THINGS_JOURNEY")
                return new(SearchDisposition.NoMatch, "EncounterQueue.VariantMismatch", []);
            var catalog = generation?.OrderedActCatalog.FirstOrDefault(a => a.ActKey == selectedAct)?.Train;
            // Even the entire 9 x 15 grid cannot supply more distinct stops.
            // Never expand an arbitrary imported integer into an unbounded cycle.
            if (catalog == null || condition.RangeValue > 135)
                return new(SearchDisposition.Unknown, "EncounterQueue.TrainUnavailable", []);
            var stream = condition.Kind == EncounterQueueKind.TrainEvent ? catalog.EventOrder(root)
                : catalog.Encounters(root, condition.Kind == EncounterQueueKind.TrainElite);
            var window = stream.Take(condition.RangeValue).Select((key, i) => new EncounterSequenceEntryResult(i + 1, key))
                .Skip(condition.RangeMode == SearchSequenceRangeMode.FirstN ? 0 : condition.RangeValue - 1).ToArray();
            if (window.Length == 0 || window[^1].Ordinal != condition.RangeValue)
                return new(SearchDisposition.NoMatch, "EncounterQueue.PositionAbsent", []);
            return window.All(row => condition.AllowedKeys.Contains(row.EncounterKey))
                ? new(SearchDisposition.Match, "", window)
                : new(SearchDisposition.NoMatch, "EncounterQueue.OutsideAllowedSet", window);
        }
        var sequence = world?.EncounterSequences.SingleOrDefault(s => s.Act == condition.Act);
        if (sequence is null || sequence.Precision != PredictionPrecision.Exact)
            return new(SearchDisposition.Unknown, sequence is null ? "EncounterQueue.ObservationMissing:Act" + condition.Act :
                string.IsNullOrEmpty(sequence.IssueCode) ? "EncounterQueue.Precision:" + sequence.Precision : sequence.IssueCode, []);
        if (condition.VariantKey is { } variant && sequence.ActKey != variant)
            return new(SearchDisposition.NoMatch, "EncounterQueue.VariantMismatch", []);
        var act = generation?.OrderedActCatalog.FirstOrDefault(a => a.Act == condition.Act && a.ActKey == sequence.ActKey);
        if (condition.Kind != EncounterQueueKind.Elite && act is null)
            return new(SearchDisposition.Unknown, "EncounterQueue.ActShapeMissing:Act" + condition.Act, []);
        int weakCount = act is not null && act.WeakEncounters.Count != 0 ? Math.Max(0, act.WeakEncounterSlots) : 0;
        var queue = condition.Kind == EncounterQueueKind.Elite ? sequence.Elite : sequence.Normal;
        int start = condition.Kind == EncounterQueueKind.Strong ? weakCount : 0;
        int end = condition.Kind == EncounterQueueKind.Weak ? Math.Min(weakCount, queue.Count) : queue.Count;
        if (end - start < condition.RangeValue) return new(SearchDisposition.NoMatch, "EncounterQueue.PositionAbsent", []);

        bool prefix = condition.RangeMode == SearchSequenceRangeMode.FirstN;
        var entries = new EncounterSequenceEntryResult[prefix ? condition.RangeValue : 1];
        int first = prefix ? start : start + condition.RangeValue - 1;
        for (int i = 0; i < entries.Length; i++) entries[i] = queue[first + i];
        var allowed = condition.AllowedKeys.ToHashSet(ModelKeyComparer.Instance);
        return entries.Any(entry => !allowed.Contains(entry.EncounterKey))
            ? new(SearchDisposition.NoMatch, "EncounterQueue.OutsideAllowedSet", entries)
            : new(SearchDisposition.Match, "", entries);
    }
}
