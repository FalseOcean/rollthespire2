using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using NativePointType = MegaCrit.Sts2.Core.Map.MapPointType;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckAnalysisLiveTravel(Node root, Control host, ModRuntimeSnapshot runtime, string output)
    {
        var args = OS.GetCmdlineUserArgs();
        string pack = args[Array.IndexOf(args, "--game-pck") + 1];
        var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(pack)!, "release_info.json")]);
        if (!detection.IsExact) throw new InvalidOperationException("Analysis travel needs a matching game release");
        var nativeRuntime = runtime with { Detection = detection, Profile = RuntimeProfileRegistry.Select(detection) };
        root.GetWindow().Size = new(1280, 720);
        host.Size = new(1280, 720);

        async Task Frames(int count = 5)
        {
            for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        async Task OpenOverview(RunState run, WorkspaceShell shell)
        {
            shell.InitializeRunScene(nativeRuntime, run);
            host.AddChild(shell);
            shell.Open();
            await AwaitPageReady(root, shell);
            await Frames();
            if (shell.FindChild("EventQueue", true, false) is null) throw new Exception("Missing Act 1 event queue");
            await Frames();
        }
        async Task DrawRoute(WorkspaceShell shell)
        {
            var map = (VerticalMapView)shell.FindChild("Act1OverviewMap", true, false);
            var from = map.StrokePosition(new(1, 2));
            var to = map.GetGlobalTransformWithCanvas() * map.StrokePosition(new(5, 3));
            map._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = from });
            map._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = to });
            await Frames();
        }
        static void Visit(RunState run, MapPoint point, RoomType room)
        {
            if (!run.AddVisitedMapCoord(point.coord)) throw new InvalidOperationException("Repeated travel fixture coordinate");
            run.AppendToMapPointHistory(point.PointType, room, null);
        }
        static MapPosition[] ReadRoute(RunState run) => MapRouteNotebook.Local().Read(RouteBookKey.ForRun(run)).Drawn["1/played"];
        static void Require(bool condition, string action)
        {
            if (!condition) throw new InvalidOperationException("ANALYSIS_TRAVEL " + action);
        }

        foreach (bool flight in new[] { false, true })
        {
            var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, flight ? 2UL : 1UL);
            var run = RunState.CreateForTest([player], modifiers: flight ? [ModelDb.Modifier<Flight>().ToMutable()] : [], seed: "P7QQ83J42QLZ");
            run.ExtraFields.StartedWithNeow = true;
            var map = new AnalysisTravelMap();
            run.Map = map;
            Visit(run, map.StartingMapPoint, RoomType.Event);
            Visit(run, map.GetPoint(1, 1)!, RoomType.Monster);
            Visit(run, map.GetPoint(1, 2)!, RoomType.Event);
            var shell = new WorkspaceShell();
            await OpenOverview(run, shell);
            var page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
            WingedBoots? boots = null;
            if (!flight)
            {
                await DrawRoute(shell);
                Require(ReadRoute(run)[3] == new MapPosition(1, 3), "ordinary right-drag respects the printed edge");
                boots = (WingedBoots)ModelDb.Relic<WingedBoots>().ToMutable();
                boots.TimesUsed = 2;
                player.AddRelicInternal(boots, silent: true);
                page.SyncLiveRoute(run);
                await Frames();
            }

            await DrawRoute(shell);
            MapPosition[] planned = [new(3, 0), new(1, 1), new(1, 2), new(5, 3), new(3, 4)];
            Require(ReadRoute(run).SequenceEqual(planned), "right-drag saves a real prefix and a legal jump");
            Require(shell.FindChild("Unknown1_2", true, false) is Button { Visible: true } &&
                ((VerticalMapView)shell.FindChild("Act1OverviewMap", true, false)).ResolvedUnknownCount == 1,
                "the planned jump adds a second question mark above the printed-route maximum of one");
            var maximum = (Label)shell.FindChild("MapMaximumUnknown", true, false).FindChild("MaximumValue", true, false);
            Require(maximum.Text == "1", "the whole-Act maximum still refers to the printed map");
            Require(!map.GetPoint(1, 2)!.Children.Contains(map.GetPoint(5, 3)!), "predicted jump leaves native map edges intact");
            var mapControls = (ScrollContainer)shell.FindChild("PredictorMapControlsScroll", true, false);
            var status = (Label)shell.FindChild("MapRouteStatus", true, false);
            Require(flight || status.Text.Contains("1 → 0") && boots!.TimesUsed == 2,
                "the projected change is visible without spending the real charge");
            mapControls.ScrollVertical = 0;
            mapControls.ScrollHorizontal = 0;
            await Frames();
            Rect2 controlsRect = mapControls.GetGlobalRect(), statusRect = status.GetGlobalRect();
            if (!controlsRect.Grow(1).Encloses(statusRect))
            {
                RenderingServer.ForceDraw();
                using var screenshot = root.GetViewport().GetTexture().GetImage();
                screenshot.SavePng(Path.Combine(output, "analysis-travel-status.png"));
            }
            Require(controlsRect.Grow(1).Encloses(statusRect),
                $"travel status fits in the narrow map controls;controls={controlsRect};status={statusRect};scroll={mapControls.ScrollHorizontal},{mapControls.ScrollVertical};lines={status.GetLineCount()};flight={flight}");
            ((Button)shell.FindChild("UndoMapRoute", true, false)).EmitSignal(Button.SignalName.Pressed);
            Require(flight ? !MapRouteNotebook.Local().Read(RouteBookKey.ForRun(run)).Drawn["1/played"].Any() :
                ReadRoute(run)[3] == new MapPosition(1, 3), "undo restores the prior route");
            await DrawRoute(shell);
            host.RemoveChild(shell);
            shell.QueueFree();
            await Frames();
            shell = new WorkspaceShell();
            await OpenOverview(run, shell);
            Require(((VerticalMapView)shell.FindChild("Act1OverviewMap", true, false)).ResolvedUnknownCount == 1,
                "reopening restores the saved jump with current travel facts");
            page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
            if (boots is not null)
            {
                boots.TimesUsed = 3;
                page.SyncLiveRoute(run);
                await Frames();
                status = (Label)shell.FindChild("MapRouteStatus", true, false);
                string unavailable = page.Text("predictor.map.travel_route_unavailable");
                Require(status.Text.Contains(unavailable) && ReadRoute(run).SequenceEqual(planned),
                    "a newly exhausted budget suppresses the untraveled jump without erasing the saved plan");
                var clear = (Button)shell.FindChild("ClearMapRoute", true, false);
                var undo = (Button)shell.FindChild("UndoMapRoute", true, false);
                var key = RouteBookKey.ForRun(run);
                var beforeClear = MapRouteNotebook.Local().Read(key);
                Require(!clear.Disabled, "a saved but unavailable plan can be cleared");
                clear.EmitSignal(Button.SignalName.Pressed);
                Require(ReadRoute(run).Length == 0 && clear.Disabled && !undo.Disabled && !status.Text.Contains(unavailable),
                    "clear removes the unavailable plan and keeps an undo entry");
                undo.EmitSignal(Button.SignalName.Pressed);
                var restored = MapRouteNotebook.Local().Read(key);
                Require(status.Text.Contains(unavailable) && !clear.Disabled && undo.Disabled &&
                    ReadRoute(run).SequenceEqual(planned) && restored.MapShapes["1/played"] == beforeClear.MapShapes["1/played"] &&
                    restored.Seen[1].Walked.SequenceEqual(beforeClear.Seen[1].Walked),
                    "undo restores the unresolved plan and its shape, with the already walked coordinates intact");
            }
            Visit(run, map.GetPoint(5, 3)!, RoomType.Event);
            page.SyncLiveRoute(run);
            await Frames();
            Require(!((Button)shell.FindChild("ClearMapRoute", true, false)).Disabled && ReadRoute(run).SequenceEqual(planned) &&
                ((VerticalMapView)shell.FindChild("Act1OverviewMap", true, false)).ResolvedUnknownCount == 0,
                "the traveled jump is retained after entry without spending another charge");
            host.RemoveChild(shell);
            shell.QueueFree();
            await Frames();
        }
        string receipt = $"ANALYSIS_LIVE_TRAVEL_PASS version={detection.NormalizedVersion};boots=true;flight=true;nativeEdgesPreserved=true";
        File.WriteAllText(Path.Combine(output, "analysis-live-travel.txt"), receipt);
        GD.Print(receipt);
    }

    private sealed class AnalysisTravelMap : ActMap
    {
        protected override MapPoint?[,] Grid { get; } = new MapPoint?[7, 4];
        public override MapPoint StartingMapPoint { get; } = new(3, 0) { PointType = NativePointType.Ancient };
        public override MapPoint BossMapPoint { get; } = new(3, 4) { PointType = NativePointType.Boss };

        public AnalysisTravelMap()
        {
            foreach (int column in new[] { 1, 5 })
            {
                var prior = StartingMapPoint;
                for (int row = 1; row < 4; row++)
                {
                    var point = new MapPoint(column, row)
                    { PointType = (column == 1 && row == 2 || column == 5 && row == 3) ? NativePointType.Unknown : NativePointType.Monster };
                    Grid[column, row] = point;
                    prior.AddChildPoint(point);
                    prior = point;
                }
                prior.AddChildPoint(BossMapPoint);
            }
        }
    }
}
