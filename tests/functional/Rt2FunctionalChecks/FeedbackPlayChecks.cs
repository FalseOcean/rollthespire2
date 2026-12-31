using System.Diagnostics;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.InRunOperations;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Detached native test run, never an installed game session. Compare the
// same add/remove operations before, during and after binding the observer.
internal static class FeedbackPlayChecks
{
    internal static async Task<int> RunAsync()
    {
        int checks = 0;
        void Check(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException("FeedbackPlay " + title);
            checks++;
        }
        const string seed = "SE1KRNPV2VRM";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("FeedbackPlay", "0.115.0");
        var tree = (SceneTree)Engine.GetMainLoop();
        var directory = OS.GetUserDataDir();
        if (!Path.GetFullPath(RuntimeLog.LogDirectory).StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Test log must be local");
        RuntimeLog.InitializeOnMainThread();
        var player = Player.CreateForNewRun<Silent>(UnlockState.all, 1);
        var native = NativeGameFixture.CreateRun([player], seed, ascensionLevel: 10);
        var picked = native.CreateCard<Footwork>(player);
        var other = native.CreateCard<Backstab>(player);
        var bar = new NTopBar();
        var list = new Control();
        var reward = new NRewardButton();
        list.AddChild(reward);
        var offer = NativeGameFixture.Reward<CardReward>(new CardModel[] { other, picked }, CardCreationSource.Encounter, player,
            CardCreationOptions.ForRoom(player, RoomType.Monster));
        AccessTools.PropertySetter(typeof(NRewardButton), "Reward").Invoke(reward, [offer]);
        void Offer() => AccessTools.Method(typeof(FeedbackPlayObservation), "RewardReady").Invoke(null, [reward]);
        void Cycle()
        {
            player.Deck.AddInternal(picked);
            player.Deck.RemoveInternal(picked);
        }
        long Bytes()
        {
            OperationalFileLog.Flush();
            return new FileInfo(RuntimeLog.CurrentLogPath).Length;
        }
        long HistoryBytes()
        {
            string history = Path.Combine(directory, "feedback-history");
            return Directory.Exists(history)
                ? new DirectoryInfo(history).EnumerateFiles("operations-*.jsonl").Sum(file =>
                {
                    // Directory enumeration on Windows can report the size
                    // from the last close, even when a reader sees all appends.
                    using var input = file.Open(FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    return input.Length;
                }) : 0;
        }
        void Measure(string label, int n)
        {
            for (int i = 0; i < 24; i++) Cycle();
            var values = new double[n];
            long size = Bytes(), journalBytes = HistoryBytes();
            int gc = GC.CollectionCount(0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Cycle();
                values[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / 2;
            }
            long allocation = GC.GetAllocatedBytesForCurrentThread() - before;
            long written = Bytes() - size;
            Array.Sort(values);
            Console.WriteLine($"FEEDBACK_COST case={label} events={2 * n} medianUs={values[n / 2]:F3} p95Us={values[95 * n / 100]:F3} " +
                $"p99Us={values[99 * n / 100]:F3} maxUs={values[^1]:F3} gen0Collections={GC.CollectionCount(0) - gc} " +
                $"meanUs={values.Average():F3} perEventAllocated={allocation / (2 * n)} perEventLogBytes={written / (2 * n)} " +
                $"perEventHistoryBytes={(HistoryBytes() - journalBytes) / (2 * n)}");
        }
        var startField = AccessTools.Field(typeof(RunManager), "_startTime");
        object? previousStart = startField.GetValue(RunManager.Instance);
        var previousRuntime = ModRuntime.Snapshot;
        try
        {
            Measure("unbound", 300);
            FeedbackPlayObservation.Bind(bar, native);
            Check(FeedbackPlayObservation.Capture(native).Records.Count == 0, "no replay of earlier actions");
            long bytes = Bytes();
            for (int i = 0; i < 240; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Check(Bytes() == bytes && FeedbackPlayObservation.Capture(native).Records.Count == 0, "idle no records");
            Console.WriteLine("FEEDBACK_COST idleFrames=240 extraLogBytes=0 extraObservations=0");
            Offer();
            Cycle();
            var first = FeedbackPlayObservation.Capture(native);
            Check(first.Records.Count == 3 && first.Records[0].Source == "NRewardButton._Ready.Cards" &&
                first.Records[0].Items.Count == 2 && first.Records[0].Items[0].Key == other.Id.ToString() &&
                first.Records[1].Source == "Deck.CardAdded" && first.Records[1].Items.Single().Key == picked.Id.ToString() &&
                first.Records[2].Source == "Deck.CardRemoved", "native offers, add and remove distinct and ordered");
            Check(offer.Cards.SequenceEqual([other, picked]) && !player.Deck.Cards.Contains(picked), "observer does not mutate rewards");
            native.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Monster, RoomType.Monster, null);
            reward.EmitSignal(NClickableControl.SignalName.Released, reward);
            offer.Reroll();
            var refreshed = FeedbackPlayObservation.Capture(native).Records;
            Check(refreshed.Count == 5 && refreshed[3].Source == "NRewardButton.Released.Cards" &&
                refreshed[4].Source == "CardReward.AfterGenerated.Cards" && refreshed[4].Sequence == 5 &&
                refreshed[0].ButtonId == refreshed[4].ButtonId && refreshed[0].OfferListId == refreshed[4].OfferListId &&
                refreshed[4].Items.Select(item => item.Key).SequenceEqual(offer.Cards.Select(c => c.Id.ToString())) &&
                !refreshed[4].Items.SequenceEqual(refreshed[0].Items),
                "generated, released and real rerolled offers retain group and order");
            reward.EmitSignal(Node.SignalName.TreeExiting);
            reward.EmitSignal(NClickableControl.SignalName.Released, reward);
            offer.Reroll();
            Check(FeedbackPlayObservation.Capture(native).Records.Count == 5, "no release or reroll after button exit");
            CheckPredictions(native, first.RunId!.Value, runtime.Detection.NormalizedVersion, Check);
            Measure("observed", 500);
            Check(FeedbackPlayObservation.Capture(native).Records.Count == 48, "bounded observations");
            bar.EmitSignal(Node.SignalName.TreeExiting);
            Measure("detached", 300);
            Check(FeedbackPlayObservation.Capture(native).Records.Count == 0, "teardown detached");
            var journal = new FeedbackJournal(directory, SearchFeedbackAttempt.Json);
            var setup = new FeedbackRunSetup(seed, runtime.Detection.NormalizedVersion, runtime.Profile.ProfileId.ToString(),
                10, ["CHARACTER:SILENT"], "Standard", [], false);
            var copied = new FeedbackRunLink(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), "LibraryHistory",
                DateTimeOffset.UtcNow.AddSeconds(-20), setup, journal);
            AccessTools.PropertySetter(typeof(ModRuntime), nameof(ModRuntime.Snapshot)).Invoke(null, [runtime]);
            startField.SetValue(RunManager.Instance, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 2);
            FeedbackPlayObservation.Copied(copied);
            FeedbackPlayObservation.Bind(bar, native);
            Offer();
            Cycle();
            var second = FeedbackPlayObservation.Capture(native);
            Check(second.Records.Count == 3 && second.RunId != first.RunId, "same-seed new binding");
            Check(NeowOperationHoverController.CaptureFeedback(second.RunId) is null, "previous views excluded from the next binding");
            var linked = journal.ForExport(new(directory, "search"), new(directory, "analysis"),
                new(copied.BatchId, null, copied.RowId), null, null)().CorrelatedPlay;
            Check(linked is not null &&
                  JsonSerializer.Deserialize<JsonElement>(linked).GetProperty("Records").GetArrayLength() == 3,
                "next matching start carries the row and native observations");
            Measure("observed-linked", 500);
            linked = journal.ForExport(new(directory, "search"), new(directory, "analysis"),
                new(copied.BatchId, null, copied.RowId), null, null)().CorrelatedPlay;
            Check(linked is not null &&
                JsonSerializer.Deserialize<JsonElement>(linked).GetProperty("Records").GetArrayLength() == 3 + 48 + 1000,
                "all linked records visible before detachment, independent of memory window");
            bar.EmitSignal(Node.SignalName.TreeExiting);
            FeedbackPlayObservation.Bind(bar, native);
            Cycle();
            Check(FeedbackPlayObservation.Capture(null).Records.Count == 2, "only last run outside gameplay");
            var latest = journal.ForExport(new(directory, "search"), new(directory, "analysis"),
                new(copied.BatchId, null, copied.RowId), null, null)().CorrelatedPlay;
            Check(latest == linked, "same copy not reused on next run");
            Console.WriteLine($"FEEDBACK_PLAY_PASS checks={checks} game={runtime.Detection.NormalizedVersion}");
            return 0;
        }
        finally
        {
            AccessTools.PropertySetter(typeof(ModRuntime), nameof(ModRuntime.Snapshot)).Invoke(null, [previousRuntime]);
            startField.SetValue(RunManager.Instance, previousStart);
            bar.EmitSignal(Node.SignalName.TreeExiting);
            list.Free();
            bar.Free();
        }
    }

    // Exercise the serialization boundary with a real seed projection and
    // detached UI fixtures. No native screen or input is synthesized on a save.
    private static void CheckPredictions(RunState native, Guid id, string version, Action<bool, string> check)
    {
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var baseline = PredictorSeedCapture.CreateFromSeedContext(native.Rng.StringSeed,
            data.Solo(BaseGameModelKeys.Characters.Silent, 10), UnlockState.all.ToSerializable());
        var operation = new NeowOperationHoverController();
        var panel = new InRunMapPredictionPanel();
        try
        {
            static void Put(object target, string field, object value) =>
                AccessTools.Field(target.GetType(), field).SetValue(target, value);
            static JsonElement Read(object? o) => JsonSerializer.SerializeToElement(o, SearchFeedbackAttempt.Json);
            var type = typeof(NeowOperationHoverController);
            var source = new ModelKey("POTION", "FRUIT_JUICE");
            const ulong account = 1029384756172;
            var potion = new PredictorOperationPotionSource(new(38, source), 1, null, new(native.Players[0].NetId, account));
            var requestType = AccessTools.Inner(type, "Request");
            object kind = Enum.Parse(AccessTools.Inner(type, "Kind"), "Potion");
            object request = Activator.CreateInstance(requestType,
                [kind, source, 38L, 1, "option", null, default(PredictorRestAction), potion, null])!;
            Put(operation, "_run", native);
            Put(operation, "_request", request);
            var scene = new PredictorOperationTreasurePartyScene([account, 21], account, [],
                [new(account, true, 0), new(21, false, null)], new(1, 2, 3, 4, 5), true);
            var snapshot = new PredictorOperationSnapshot("observed-test", baseline.Context with
                { Operation = new(account, 0, 2, []) }, baseline.Working, scene, 45, 70);
            Put(operation, "_snapshot", snapshot);
            var branch = new OperationPreviewBranch([source],
                [new(source, [new(OperationPreviewAction.AddCard, [], [baseline.Working.Cards[0]], false)], [])],
                [], 1, true) { Label = "first-order" };
            var preview = new OperationPreview(source, [], [], false, [branch], []);
            var record = AccessTools.Method(type, "RecordFeedback");
            record.Invoke(operation, ["Failed", null, new InvalidOperationException("first-hover-failed")]);
            for (int i = 0; i < 5; i++) record.Invoke(operation, ["Published", preview, null]);
            var views = Read(NeowOperationHoverController.CaptureFeedback(id));
            var recent = views.GetProperty("Recent");
            check(recent.GetArrayLength() == 4 && views.GetProperty("PriorProblem").GetRawText().Contains("first-hover-failed"),
                "limited hover window keeps earlier failure");
            check(!views.GetRawText().Contains(account.ToString()) &&
                  recent[0].GetProperty("Action").GetProperty("Potion").GetProperty("HolderSlot").GetInt32() == 0 &&
                  recent[0].GetProperty("Input").GetProperty("Offers").GetProperty("Votes")[1].GetProperty("Slot").GetInt32() == 1 &&
                  recent[0].GetProperty("Output").GetProperty("Branches")[0].GetProperty("Label").GetString() == "first-order",
                "seats, order and result without account ids");

            Put(panel, "_run", native);
            var map = baseline.RouteMap(1);
            var first = map.Points.First(p => p.Position.Row == 0);
            var draft = new PredictorMapRouteDraft(map);
            draft.ApplyNativeStroke([first.Position, first.Children[0]], PredictorMapStrokeMode.Draw);
            var drafts = (Dictionary<int, PredictorMapRouteDraft>)AccessTools.Field(panel.GetType(), "_drafts").GetValue(panel)!;
            drafts[0] = draft;
            baseline.RestoreRoutes([new(1, [first.Position, first.Children[0]])], allowSelectedPrefixes: true);
            var forecast = baseline.PreviewRouteContinuation([], scope: PredictorRoutePreviewScope.AllModeledNodes,
                allowSelectedPrefixes: true);
            var session = (InRunMapPredictionSession)AccessTools.Field(panel.GetType(), "_prediction").GetValue(panel)!;
            AccessTools.PropertySetter(session.GetType(), "Snapshot").Invoke(session,
                [new PredictorLiveRunSnapshot("map-input", baseline.Context, baseline.Working, 45, 70)]);
            AccessTools.PropertySetter(session.GetType(), "Forecast").Invoke(session, [forecast]);
            var edit = AccessTools.Method(panel.GetType(), "RecordMapEdit");
            for (int i = 0; i < 19; i++) edit.Invoke(panel, ["Stroke", new { Index = i, After = draft.Selected }]);
            var result = Read(panel.CaptureRunFeedback(native));
            check(result.GetProperty("Edits").GetArrayLength() == 16 &&
                  result.GetProperty("Edits")[0].GetProperty("Data").GetProperty("Index").GetInt32() == 3 &&
                  result.GetProperty("Drafts")[0].GetProperty("Selected").GetArrayLength() > 0 &&
                  result.GetProperty("Input").GetProperty("Fingerprint").GetString() == "map-input" &&
                  result.GetProperty("Forecast").GetProperty("Nodes").GetArrayLength() == forecast.Nodes.Length &&
                  forecast.Nodes.Length > 0, "map draft, prior edits, input and detached projected nodes");
            check(panel.CaptureRunFeedback(NativeGameFixture.CreateRun([Player.CreateForNewRun<Silent>(UnlockState.all, 1)],
                native.Rng.StringSeed)) is null, "same-seed second map is unrelated");
        }
        finally { operation.Free(); panel.Free(); }
    }
}
