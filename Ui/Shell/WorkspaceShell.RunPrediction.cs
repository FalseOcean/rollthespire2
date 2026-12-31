using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private string? _livePredictionBinding;
    internal void OpenRunPrediction(IRunState run, SeedLibraryContext? observedContext = null, LiveRunPredictionPremises? premises = null)
    {
        var context = observedContext ?? CaptureRunPredictionContext(run, _runtime.Detection.NormalizedVersion, _runtime.Profile.ProfileId,
            LocalContext.NetId, _persistence!.PredictorContext, _predictorController?.CurrentRunPredictionContext);
        if (_predictor is null) CreatePredictor();
        _predictorController!.OpenRunPredictionContext(run.Rng.StringSeed, context, premises ?? LiveRunPredictionPremises.Capture(run));
        _predictor!.ShowLibraryReceipt("");
        SelectTask(Workspace.Analysis);
    }

    // Copy context only. Never use or advance the real run's RNG, deck or reward state.
    internal static SeedLibraryContext CaptureRunPredictionContext(IRunState run, string version,
        Compatibility.RuntimeProfileId profile, ulong? localPlayer, PredictorContextDocument saved,
        (string Seed, SeedLibraryContext Context)? liveSelections = null)
    {
        var mode = run.Players.Count > 1 ? WorldGameMode.Multiplayer : WorldGameMode.Singleplayer;
        var players = run.Players.Select((p, slot) => new SeedLibraryPlayer(slot,
            new ModelKey(p.Character.Id.Category, p.Character.Id.Entry), LobbyUnlockReadout.Copy(p.UnlockState.ToSerializable()),
            "CapturedRunSlot", AncientOptionConditionProfile.BroadDefault, SearchQuery.Empty, null)).ToArray();
        int selected = Math.Max(0, run.Players.ToList().FindIndex(p => p.NetId == localPlayer));
        string baseMode = run.GameMode.ToString();
        // Dread changes world generation even with the normal Neow menu.
        CustomRunSearchConfig? config = baseMode == "Dread" ||
            run.Modifiers.Any(m => Core.PredictorRuntime.OpeningCardAction.For(m.Id.Entry) != null)
                ? new(baseMode == "Custom" ? "Standard" : baseMode,
                    run.Modifiers.Select(LobbyUnlockReadout.SearchModifier).ToArray()) : null;
        // Preserve intentional opening selections only for this exact seed/roster/unlock context.
        // A prediction left open for another seed must never overwrite the live run's context.
        var previous = liveSelections?.Context ?? saved.Party;
        string previousSeed = liveSelections?.Seed ?? saved.PartySeed;
        if (mode == WorldGameMode.Multiplayer && previousSeed == run.Rng.StringSeed && previous is not null &&
            previous.Mode == mode && previous.GameVersion == version && previous.Profile == profile &&
            previous.CustomRun?.BaseMode == config?.BaseMode &&
            (config is null || previous.CustomRun!.Modifiers.SequenceEqual(config.Modifiers)) &&
            previous.Ascension == run.AscensionLevel && previous.Players.Count == players.Length &&
            previous.Players.Where((p, i) => p.Slot != i || p.Character != players[i].Character ||
                System.Text.Json.JsonSerializer.Serialize(p.Unlocks) != System.Text.Json.JsonSerializer.Serialize(players[i].Unlocks)).Any() == false)
        {
            players = players.Select((p,i) => p with { AncientPremises = previous.Players[i].AncientPremises,
                OpeningPremise = previous.Players[i].OpeningPremise, Selection = previous.Players[i].Selection }).ToArray();
            if (liveSelections is not null) selected = previous.SelectedSlot;
        }
        else if (mode == WorldGameMode.Singleplayer && saved.PlayersCount == 1 && saved.Seed == run.Rng.StringSeed &&
            saved.CharacterKey == players[0].Character.Serialized && saved.Ascension == run.AscensionLevel)
            // A detached preview may have used different unlocks or a different content source.
            // Restore a matching tab as a preference, never as a required library route.
            players[0] = players[0] with { AncientPremises = saved.AncientOptionConditions,
                Selection = new(saved.PreferredOpeningChoiceSlotIndex >= 0 ? saved.PreferredOpeningChoiceSlotIndex : null,
                    saved.PreferredOpeningRouteId, false) };
        return new(version, profile, mode, run.AscensionLevel, players, selected) { CustomRun = config };
    }
}
