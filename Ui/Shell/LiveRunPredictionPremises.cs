using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Ui.Shell;

// Session-only native facts. A Standard seed reference keeps its existing seed-library context.
internal sealed record LiveRunPredictionPremises(
    string GameMode, bool IsCustomGame, bool StartedWithNeow, ImmutableArray<PredictorRunModifier> Modifiers)
{
    // Included in the shell binding key, never in a library or search context.
    public ImmutableArray<PredictorActState> Rooms { get; init; } = [];
    public ImmutableArray<Core.World.ObservedAncientMenu> Menus { get; init; } = [];

    // On 0.111, Custom was a GameMode. On 0.113 it is a separate native flag.
    private static readonly Func<IRunState, bool>? ReadIsCustom = typeof(IRunState).GetProperty("IsCustomGame")
        ?.GetMethod?.CreateDelegate<Func<IRunState, bool>>();

    // This also labels maps and saved contexts, which still use Standard's
    // discovery ordering. Shared RNG initialization alone does not change that.
    internal bool IsStandardReference =>
        GameMode != "Standard" || IsCustomGame || !StartedWithNeow || !Modifiers.IsEmpty;

    internal bool IsOrdinaryDreadOpening =>
        GameMode == "Dread" && !IsCustomGame && StartedWithNeow && Modifiers.IsEmpty;

    internal static LiveRunPredictionPremises FromSearch(Search.Semantics.CustomRunSearchConfig config) =>
        new(config.BaseMode, true, true, config.Modifiers.Select(modifier => new PredictorRunModifier(
            new ModelKey("MODIFIER", modifier.Id), modifier.Character is { } character ? new ModelKey("CHARACTER", character) : null))
            .ToImmutableArray());

    internal static LiveRunPredictionPremises Capture(IRunState run)
    {
        string mode = run.GameMode.ToString();
        var rooms = ImmutableArray.CreateBuilder<PredictorActState>();
        for (int i = 0; i < run.Acts.Count; i++)
        {
            try
            {
                var act = PredictorLiveRunCapture.Act(run.Acts[i], i + 1);
                rooms.Add(act with { NormalCursor = 0, EliteCursor = 0, EventCursor = 0, BossCursor = 0 });
            }
            catch (Exception error)
            {
                RuntimeIssueLedger.Current.Record(error, "LiveRoomCaptureFailed", nameof(LiveRunPredictionPremises),
                    $"Act{i + 1}", "issues.capture_failed", RuntimeIssueSeverity.Warning);
            }
        }
        return new(mode, ReadIsCustom?.Invoke(run) ?? mode == "Custom", run.ExtraFields.StartedWithNeow,
            run.Modifiers.Select(modifier => new PredictorRunModifier(
                new ModelKey(modifier.Id.Category, modifier.Id.Entry),
                modifier is CharacterCards cards
                    ? new ModelKey(cards.CharacterModel.Category, cards.CharacterModel.Entry)
                    : null)).ToImmutableArray()) { Rooms = rooms.ToImmutable(), Menus = FeedbackPlayObservation.Menus(run) };
    }
}
