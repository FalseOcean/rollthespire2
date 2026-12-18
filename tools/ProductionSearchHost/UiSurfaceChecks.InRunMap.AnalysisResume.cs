using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckAnalysisRouteResume(Node root, string output, RunState run, NMapScreen screen,
        InRunMapPredictionPanel panel, MapPosition[] route, Func<Task> settle, Action<bool, string> check, Func<int> count)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var runtime = (ModRuntimeSnapshot)DiagnosticField(panel, "_runtime");
        var notebook = MapRouteNotebook.Local();
        var key = RouteBookKey.ForRun(run);
        var previewKey = key with { Room = "" };
        var path = Path.Combine(PlayerDataFiles.StateDirectory(OS.GetUserDataDir()), MapRouteNotebook.FileName);
        var nativeDraft = panel.DisplayedDraft!;
        var selected = nativeDraft.Selected;
        static string FragmentSignature(PredictorMapRouteDraft draft)
        {
            var strokes = draft.CaptureFragments();
            var revisions = strokes.Select(stroke => stroke.Revision).Distinct().Order().ToArray();
            return JsonSerializer.Serialize(strokes.Select(stroke => new
                { stroke.Points, stroke.StartRow, Order = Array.IndexOf(revisions, stroke.Revision) }));
        }
        string fragments = FragmentSignature(nativeDraft);
        string storedFragments = JsonSerializer.Serialize(notebook.Read(key).ReadNativeDrawingFragments(0));
        var manager = RunManager.Instance;
        var saved = manager.ToSave(null);
        saved.MapDrawings = screen.Drawings.GetSerializableMapDrawings();
        string ink = JsonSerializer.Serialize(saved.MapDrawings, MapSignatureOptions);
        check(saved.MapDrawings.drawings.Any(drawing => drawing.lines.Count > 0), "paused run carries real native ink");
        var edited = route.ToArray();
        edited[12] = new(1, 12);
        check(new MapRouteSet(nativeDraft.Map).IsLegal(edited) && !edited.SequenceEqual(route), "fixture has an alternative printed route");
        byte[] fileBefore = File.ReadAllBytes(path);

        screen.Close(false);
        await settle();
        var host = new Control { Size = new(1680, 1080) };
        root.AddChild(host);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, Path.Combine(output, "resume-menu"));
        host.AddChild(shell);
        try
        {
            shell.Open();
            await AwaitPageReady(root, shell);
            ((Button)DiagnosticField(shell, "_analysis")).EmitSignal(BaseButton.SignalName.Pressed);
            await AwaitPageReady(root, shell);
            var page = (AnalysisPage)DiagnosticField(shell, "_predictor");
            var controller = (AnalysisPageController)DiagnosticField(shell, "_predictorController");
            var context = WorkspaceShell.CaptureRunPredictionContext(run, runtime.Detection.NormalizedVersion,
                runtime.Profile.ProfileId, LocalContext.NetId, new());
            controller.OpenPredictionContext(key.Seed, context);
            await settle();
            var view = page.FindChild("Act1OverviewMap", true, false) as VerticalMapView;
            check(view is { Visible: true } && !controller.HasLiveRunPredictionBinding,
                "ordinary menu analysis opens the same seed without binding to the placed run");
            check(File.ReadAllBytes(path).SequenceEqual(fileBefore) && notebook.Read(previewKey).Drawn["1"].SequenceEqual(route) &&
                notebook.Read(key).NativeDrawn[0].SequenceEqual(selected), "only reading menu analysis leaves the ongoing plan and file intact");

            var gesture = edited.Select(point => view!.StrokePosition(new(point.Column, point.Row))).ToArray();
            var transform = view!.GetGlobalTransformWithCanvas();
            view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = gesture[0] });
            foreach (var sample in gesture.Skip(1))
                view._Input(new InputEventMouseMotion { ButtonMask = MouseButtonMask.Right, Position = transform * sample });
            view._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = transform * gesture[^1] });
            await settle();
            check(notebook.Read(previewKey).Drawn["1"].SequenceEqual(edited) && !File.ReadAllBytes(path).SequenceEqual(fileBefore),
                "ordinary analysis gesture persists a distinct route for the same seed and ascension");
        }
        finally
        {
            host.QueueFree();
            await settle();
        }

        var reloaded = RunState.FromSerializable(saved);
        reloaded.Map = new SavedActMap(saved.Acts[saved.CurrentActIndex].SavedMap!);
        var state = typeof(RunManager).GetProperty("State", members)!;
        var votes = typeof(RunManager).GetProperty(nameof(RunManager.MapSelectionSynchronizer))!;
        var screenState = typeof(NMapScreen).GetField("_runState", members)!;
        var originalVotes = manager.MapSelectionSynchronizer;
        panel.GetParent().RemoveChild(panel);
        panel.QueueFree();
        state.SetValue(manager, reloaded);
        votes.SetValue(manager, new MapSelectionSynchronizer(manager.NetService, manager.ActionQueueSynchronizer, reloaded));
        screenState.SetValue(screen, reloaded);
        try
        {
            check(RouteBookKey.ForRun(reloaded) == key && reloaded.CurrentMapCoord == run.CurrentMapCoord,
                "cold continuation uses the same native run key and factual map boundary");
            screen.SetMap(reloaded.Map, reloaded.Rng.Seed, true);
            screen.Drawings.LoadDrawings(saved.MapDrawings);
            InRunMapPredictionPanel.EnsureAttached(screen, reloaded, runtime);
            screen.Open(true);
            screen.SetTravelEnabled(true);
            await settle();
            var resumedPanel = screen.GetNode<InRunMapPredictionPanel>(InRunMapPredictionPanel.NodeName);
            var resumed = resumedPanel.DisplayedDraft!;
            bool nativeInk = JsonSerializer.Serialize(screen.Drawings.GetSerializableMapDrawings(), MapSignatureOptions) == ink;
            bool restored = resumed.Selected.SequenceEqual(selected) && FragmentSignature(resumed) == fragments &&
                JsonSerializer.Serialize(notebook.Read(key).ReadNativeDrawingFragments(0)) == storedFragments;
            File.WriteAllText(Path.Combine(output, "analysis-route-resume.json"), JsonSerializer.Serialize(new
            {
                Passed = restored && nativeInk, Checks = count(), GameVersion = runtime.Detection.NormalizedVersion,
                key.Seed, key.Ascension, Original = selected, MenuEdit = edited, Resumed = resumed.Selected, NativeInkPreserved = nativeInk,
                StoredRooms = JsonSerializer.Deserialize<RouteBook[]>(File.ReadAllBytes(path))!.Select(book => book.Key.Room)
            }, new JsonSerializerOptions { WriteIndented = true }));
            check(nativeInk, "native ink is restored from the ordinary game save");
            check(restored, "cold continuation restores the current run's independent forecast coordinates and fragments");
            check(notebook.Read(previewKey).Drawn["1"].SequenceEqual(edited), "menu analysis still reads its newer independent plan after continuation");
            var saveManager = SaveManager.Instance;
            // The isolated host has no profile menu. Use the same mock account
            // field as PresetWorkbenchChecks without asking the game to load a save.
            var profileField = typeof(SaveManager).GetField("_currentProfileId", members)!;
            int profile = saveManager.CurrentProfileId;
            var startTime = typeof(RunManager).GetField("_startTime", members)!;
            try
            {
                profileField.SetValue(saveManager, profile == 1 ? 2 : 1);
                startTime.SetValue(manager, saved.StartTime + 1);
                var otherKey = RouteBookKey.ForRun(reloaded);
                var other = notebook.Read(otherKey);
                check(otherKey != key && other.Drawn["1"].SequenceEqual(edited) &&
                    other.NativeDrawn.Count == 0 && other.ReadNativeDrawingFragments(0) == null && other.Seen.Count == 0,
                    "another singleplayer profile's same-seed run inherits the portable plan without taking the old run's data");
            }
            finally
            {
                startTime.SetValue(manager, saved.StartTime);
                profileField.SetValue(saveManager, profile);
            }
            check(RouteBookKey.ForRun(reloaded) == key && notebook.Read(key).NativeDrawn[0].SequenceEqual(selected),
                "returning to the original profile and native run identity still finds its own drawing");
            CheckSoloNotebookSlots(output, key, route, edited, nativeDraft.Map, SeenAct.Capture(reloaded), check);
            GD.Print($"ANALYSIS_ROUTE_RESUME_PASS checks={count()};seed={key.Seed}");
        }
        finally
        {
            screen.Close(false);
            screenState.SetValue(screen, run);
            votes.SetValue(manager, originalVotes);
            state.SetValue(manager, run);
        }
    }

    private static void CheckSoloNotebookSlots(string output, RouteBookKey runKey, MapPosition[] original, MapPosition[] edited,
        MapPrediction graph, SeenAct seen, Action<bool, string> check)
    {
        string path = Path.Combine(output, "legacy-notebook-slot.json");
        var notebook = new MapRouteNotebook(path);
        var menuKey = runKey with { Room = "" };
        var legacy = new RouteBook(runKey) { Spoils = true };
        legacy.Drawn["1/played"] = original;
        legacy.MapShapes["1/played"] = RouteBook.MapShape(graph);
        legacy.NativeDrawn[0] = original[1..];
        legacy.Seen[1] = seen;
        // Account migration can leave a detached record beside its real run.
        var preview = new RouteBook(menuKey) { Spoils = true };
        preview.Drawn["1"] = original;
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new[] { preview, legacy }));
        check(notebook.Edit(menuKey, book =>
        {
            book.Drawn["1"] = edited;
            book.MapShapes["1"] = RouteBook.MapShape(graph);
            book.Spoils = false;
        }), "the original menu transaction can save into a split legacy notebook");
        var read = notebook.Read(runKey);
        check(JsonSerializer.Deserialize<RouteBook[]>(File.ReadAllBytes(path)) is [{ Key: var retained }] && retained == runKey &&
            read.Drawn["1"].SequenceEqual(edited) && read.Drawn["1/played"].SequenceEqual(original) &&
            read.NativeDrawn[0].SequenceEqual(original[1..]) && read.ReadNativeDrawingFragments(0) == null &&
            read.MapShapes.Count == 2 && read.Seen[1].Walked.SequenceEqual(seen.Walked) && read.Spoils == false,
            "legacy records collapse to the same single slot, keeping run history and old coordinates without optional fragments");
        notebook.Edit(menuKey, book => { book.Drawn.Remove("1"); book.MapShapes.Remove("1"); });
        read = notebook.Read(runKey);
        check(!read.Drawn.ContainsKey("1") && !read.MapShapes.ContainsKey("1") && read.MapShapes.ContainsKey("1/played") &&
            read.NativeDrawn[0].SequenceEqual(original[1..]), "clearing seed analysis removes the portable drawing and leaves the run drawing");
        check(notebook.ReadAnalysisDrawings(runKey with { Room = "another-room" }, 1).Length == 0,
            "a previous room's observed analysis plan cannot be adopted in a new room with the same seed");
        var newSeed = menuKey with { Seed = "000000000006" };
        notebook.Edit(newSeed, book => book.Drawn["1"] = edited);
        check(JsonSerializer.Deserialize<RouteBook[]>(File.ReadAllBytes(path)) is [{ Key: var replacement }] &&
            replacement == newSeed && notebook.Read(runKey).NativeDrawn.Count == 0 &&
            notebook.Read(runKey).Drawn.Count == 0 && notebook.Read(newSeed).Drawn["1"].SequenceEqual(edited),
            "a different seed uses the existing single-slot retention and never acquires stale run data");
    }
}
