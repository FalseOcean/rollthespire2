using System.IO.Compression;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class FeedbackInputUiChecks
{
    public static Task<int> RunAsync() => RunInLoadedGame(
        NativeWorkbenchCheckEnvironment.Initialize("FeedbackInputs", NativeGameFixture.GameVersionOr("0.111.0")));

    internal static async Task<int> RunInLoadedGame(ModRuntimeSnapshot runtime)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        var store = SearchWorkspace.Open(OS.GetUserDataDir());
        // This scenario checks live capture provenance, including a modded fourth seat.
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        var shell = new WorkspaceShell();
        shell.Initialize(runtime);
        scene.AddChild(shell);
        shell.Open();
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        var catalog = RuntimeCharacterCatalogCapture.Capture().CharactersInSourceOrder;
        var roster = catalog.Where(k => CharacterIdentity.FromKey(k).IsKnownVanilla).Take(4).ToArray();
        Require(roster.Length == 4, "native roster");
        var modded = catalog.Where(k => !CharacterIdentity.FromKey(k).IsKnownVanilla).ToArray();
        if (modded.Length > 0) roster[3] = modded[^1];
        if (modded.Length > 1) roster[0] = modded[0];
        var solo = new WorkbenchSearchDraft(roster[0], 10, SearchQuery.Empty with {
            OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones) }, AncientOptionConditionProfile.BroadDefault);
        store.Preferences.SearchMode = "CPU";
        using (RuntimeLog.SearchScope("feedback-inputs-native-search"))
            await store.Runtime.StartAsync(solo, runtime, 1, 1, shell.GetTree());
        var start = store.ResultBatch!.Start!;
        try
        {
            AccessTools.Field(typeof(WorkspaceShell), "_applyingPreparedPage").SetValue(shell, true);
            AccessTools.Method(typeof(WorkspaceShell), "OpenEncyclopediaSeed").Invoke(shell, ["000000000010"]);
            var controller = Field<AnalysisPageController>("_predictorController");
            var page = Field<AnalysisPage>("_predictor");
            var players = roster.Select((key, slot) =>
            {
                var unlocks = UnlockState.all.ToSerializable();
                unlocks.NumberOfRuns = slot + 2;
                return new WorkbenchPlayerDraft(slot, key, unlocks, "CapturedProfile");
            }).ToArray();
            var partyDraft = new WorkbenchSearchDraft(roster[0], 10, SearchQuery.Empty with
            { Players = players.Select(p => new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty)).ToArray() },
                AncientOptionConditionProfile.BroadDefault)
            { Players = players, Mode = WorldGameMode.Multiplayer, GameVersion = runtime.Detection.NormalizedVersion,
                Profile = runtime.Profile.ProfileId };
            controller.SetPartyDraft(partyDraft, "000000000011");
            AccessTools.Method(typeof(AnalysisPageController), "SelectPartyPlayer").Invoke(controller, [3]);
            var viewed = page.LastRequest!;
            Require(viewed.PlayerSlotIndex == 3 && viewed.OriginalSeed == "000000000011", "fourth seat actually displayed");
            var searchAuthority = start.Plan.Model.CompiledSearch.Context.Authority;
            Require(PredictionInputObservations.Contexts.TryGetValue(searchAuthority.CaptureOrigin, out var searchRaw),
                "actual search observed the selected character");
            Require(PredictionInputObservations.Contexts.TryGetValue(viewed.Authority.CaptureOrigin, out var viewedRaw),
                "actual prediction observed the fourth seat");
            Field<Button>("_feedback").EmitSignal(BaseButton.SignalName.Pressed);
            var button = (Button)shell.FindChild("FeedbackExport", true, false);
            button.EmitSignal(BaseButton.SignalName.Pressed);
            shell.SetProcess(false);
            var result = await Field<Task<FeedbackBundleResult>>("_feedbackTask").WaitAsync(TimeSpan.FromSeconds(60));
            using var zip = ZipFile.OpenRead(result.Path);
            string Read(string name)
            {
                using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException(name)).Open();
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            using var search = JsonDocument.Parse(Read("prediction-inputs/search.json"));
            using var analysis = JsonDocument.Parse(Read("prediction-inputs/analysis.json"));
            using var searchEvidence = JsonDocument.Parse(Read("search-evidence.json"));
            using var view = JsonDocument.Parse(Read("analysis-evidence.json"));
            using var manifest = JsonDocument.Parse(Read("manifest.json"));
            var s = search.RootElement; var a = analysis.RootElement;
            Require(s.GetProperty("CorrelationId").GetString() == start.BatchId &&
                searchEvidence.RootElement.GetProperty("LatestAttempt").GetProperty("BatchId").GetString() == start.BatchId &&
                s.GetProperty("Request").GetProperty("LogSessionId").GetString() == "feedback-inputs-native-search", "search batch and session");
            Require(a.GetProperty("CorrelationId").GetString() == viewed.RequestId.Serialized &&
                view.RootElement.GetProperty("RequestId").GetString() == viewed.RequestId.Serialized, "same displayed prediction request");
            Require(s.GetProperty("Seats").GetArrayLength() == 1 && a.GetProperty("Seats").GetArrayLength() == 4,
                "independent search and analysis rosters");
            CheckSeat(s.GetProperty("Seats")[0], searchRaw!);
            CheckSeat(a.GetProperty("Seats")[3], viewedRaw!);
            for (int slot = 0; slot < 4; slot++)
            {
                var seat = a.GetProperty("Seats")[slot];
                Require(seat.GetProperty("Slot").GetInt32() == slot && seat.GetProperty("Character").GetString() == roster[slot].Serialized,
                    "ordered character roster");
                Require(seat.GetProperty("Observed").GetProperty("SupportEvidence").GetProperty("Unlock")
                    .GetProperty("NumberOfRuns").GetInt32() == slot + 2, "seat-specific native unlocks");
            }
            Require(a.GetProperty("SharedWorld").GetProperty("Observed").ValueKind == JsonValueKind.Object &&
                a.GetProperty("RuntimeObserved").GetProperty("SemanticUniverse").GetArrayLength() > 0, "shared union and global source");
            foreach (string name in new[] { "search", "analysis" })
            {
                string path = "prediction-inputs/" + name + ".json";
                string id = name == "search" ? start.BatchId : viewed.RequestId.Serialized;
                string? stored = new FeedbackInputFile(Path.Combine(OS.GetUserDataDir(), "RolltheSpire2", "state"), name)
                    .ForExport(id).Read().Json;
                Require(stored == Read(path), "ZIP round trip for " + name);
                Require(manifest.RootElement.GetProperty("PredictionInputs").GetProperty(path).GetProperty("Status").GetString()
                    is "observed" or "partial", "manifest for " + name);
            }
            Require(zip.Entries.All(x => !x.FullName.EndsWith(".pck") && !x.FullName.EndsWith(".dll") &&
                !x.FullName.EndsWith(".png")), "structured input archive");
            Console.WriteLine($"FEEDBACK_INPUTS_UI_PASS game={runtime.Detection.NormalizedVersion} search={start.BatchId} prediction={viewed.RequestId.Serialized} seats=1+4 modCharacters={string.Join(",", modded)} zip={result.Path} bytes={result.Bytes}");
            return 0;
        }
        finally
        {
            store.Runtime.Cancel();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (store.Runtime.Receiving || store.Runtime.CleanupCount > 0)
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Native feedback search cleanup");
                store.Runtime.Tick();
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
            shell.CleanupForTopLevelClose();
            scene.QueueFree();
            for (int i = 0; i < 4; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void CheckSeat(JsonElement seat, RuntimeContextObservedInputs raw)
    {
        var observed = seat.GetProperty("Observed");
        var effect = observed.GetProperty("Effect");
        Require(effect.GetProperty("SelectedCards").GetProperty("Items").EnumerateArray()
            .Select(c => c.GetProperty("CardKey").GetString()).SequenceEqual(raw.Effect.SelectedCards.Cards!.Select(c => c.CardKey.Serialized)),
            "ordered eligible cards");
        var deck = raw.Effect.Deck!.Select(c => c.CardKey.Serialized).ToArray();
        Require(deck.Distinct().Count() < deck.Length && effect.GetProperty("Deck").EnumerateArray()
            .Select(c => c.GetProperty("CardKey").GetString()).SequenceEqual(deck), "duplicate starting cards");
        var world = observed.GetProperty("World").GetProperty("ModernAuthority");
        var original = raw.World.ModernAuthority!;
        Require(world.GetProperty("AllCharactersInSourceOrder").EnumerateArray().Select(k => k.GetString())
            .SequenceEqual(original.AllCharactersInSourceOrder.Select(k => k.Serialized)), "native character catalog order");
        Require(world.GetProperty("SharedEvents").EnumerateArray().Select(k => k.GetString())
            .SequenceEqual(original.SharedEvents.Select(k => k.Serialized)), "shared event order");
        var encounters = world.GetProperty("OrderedActs").EnumerateArray()
            .SelectMany(act => act.GetProperty("OrderedGenerateAllEncounters").EnumerateArray()).ToArray();
        var expected = original.OrderedActs.SelectMany(act => act.OrderedGenerateAllEncounters).ToArray();
        Require(encounters.Length == expected.Length && encounters.Length > 0, "native encounter catalog");
        for (int i = 0; i < expected.Length; i++)
        {
            var entry = encounters[i];
            var comparisons = entry.GetProperty("SharesTagsWithSourceOrdinals");
            Require(entry.GetProperty("EncounterKey").GetString() == expected[i].EncounterKey.Serialized &&
                entry.GetProperty("SourceOrdinal").GetInt32() == expected[i].SourceOrdinal &&
                (expected[i].SharesTagsWithSourceOrdinals is { } ordinals
                    ? comparisons.EnumerateArray().Select(n => n.GetInt32()).SequenceEqual(ordinals)
                    : comparisons.ValueKind == JsonValueKind.Null), "native encounter order and comparison matrix");
        }
        Require((observed.GetProperty("CapturedNeowOffers").ValueKind == JsonValueKind.Null) == (raw.CapturedNeowOffers is null),
            "nullable native observation");
        if (raw.Effect.KaleidoscopePools is { } pools)
        {
            var savedPools = effect.GetProperty("KaleidoscopePools").EnumerateArray().ToArray();
            Require(savedPools.Length == pools.Count, "all character and mod pools");
            for (int i = 0; i < pools.Count; i++)
                Require(savedPools[i].GetProperty("CharacterKey").GetString() == pools[i].CharacterKey.Serialized &&
                    savedPools[i].GetProperty("Cards").EnumerateArray().Select(c => c.GetProperty("CardKey").GetString())
                        .SequenceEqual(pools[i].Cards.Select(c => c.CardKey.Serialized)), "native per-pool card sequence");
        }
    }

    private static void Require(bool condition, string reason)
    { if (!condition) throw new InvalidDataException("Feedback input readback: " + reason); }
}
