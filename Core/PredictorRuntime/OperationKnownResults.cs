using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.PredictorRuntime;

// Lives only for one detached forecast input. A failed input can publish these
// observations, but cannot supply a continuation state or an accepted receipt.
internal sealed class OperationKnownResults
{
    internal List<OperationOutcomeSource> Sections { get; } = [];
    internal List<Func<ImmutableArray<OperationOutcomeSource>>> CompletedObtains { get; } = [];
    internal Dictionary<long, PredictorCard> Transformations { get; } = [];

    internal void RecordModel(ModelKey source, OperationOutcomeAction action, ModelKey model) =>
        Sections.Add(new(source, [new(action, [model], [], false)], []));

    internal void RecordRestReward(PredictorReward reward)
    {
        if (reward.Kind == PredictorRewardKind.Potion)
        {
            int mailbox = Sections.FindIndex(section => section.FeatureId == "relic:TINY_MAILBOX");
            if (mailbox < 0)
                Sections.Add(new(new("RELIC", "TINY_MAILBOX"), [new(OperationOutcomeAction.GeneratePotion, [reward.Key], [], false)], [])
                    { FeatureId = "relic:TINY_MAILBOX" });
            else
            {
                var section = Sections[mailbox];
                var row = section.Rows[0];
                Sections[mailbox] = section with { Rows = [row with { Models = row.Models.Add(reward.Key) }] };
            }
        }
        else if (reward.Kind == PredictorRewardKind.Card)
            Sections.Add(new(new("RELIC", "DREAM_CATCHER"), [],
                [new(-1 - Sections.Count, reward.Cards, 1, 1, reward.CanSkip, false)]) { FeatureId = "relic:DREAM_CATCHER" });
    }

    internal OperationForecastInterrupted Interrupt(Exception cause)
    {
        var results = Sections.ToImmutableArray().ToBuilder();
        var errors = new List<Exception> { cause };
        foreach (var project in CompletedObtains)
        {
            ImmutableArray<OperationOutcomeSource> completed;
            try { completed = project(); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                errors.Add(error);
                continue;
            }
            foreach (var section in completed)
            {
                // Random-upgrade receipts are captured immediately and include
                // the exact card state before later removals or transformations.
                var rows = section.Rows.Where(row => row.Action != OperationOutcomeAction.UpgradeCard ||
                    !Sections.Any(known => known.Source == section.Source &&
                        known.Rows.Any(existing => existing.Action == row.Action && existing.Cards.SequenceEqual(row.Cards)))).ToImmutableArray();
                if (!rows.IsEmpty || !section.CardGroups.IsEmpty) results.Add(section with { Rows = rows });
            }
        }
        return new(errors.Count == 1 ? cause : new AggregateException(errors), results.ToImmutable(),
            Transformations.ToImmutableDictionary());
    }

    internal static OperationForecast Failure(ModelKey source, ImmutableArray<PredictorInput> path, Exception error,
        string stage)
    {
        var known = error is OperationForecastInterrupted interruption ? interruption.Sections : [];
        return new(source, [], [], false, [new([], known, [], 1, false) { Faulted = true }], [])
            { Faults = [new(stage, path, error)] };
    }
}

internal sealed class OperationForecastInterrupted(Exception cause, ImmutableArray<OperationOutcomeSource> sections,
    ImmutableDictionary<long, PredictorCard> transformations) : InvalidOperationException(cause.Message, cause)
{
    internal ImmutableArray<OperationOutcomeSource> Sections { get; } = sections;
    internal ImmutableDictionary<long, PredictorCard> Transformations { get; } = transformations;
}
