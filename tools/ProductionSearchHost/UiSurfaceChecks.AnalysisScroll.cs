using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckAnalysisScroll(Node root, Control host, WorkspaceShell shell, ModRuntimeSnapshot runtime, string output)
    {
        async Task Frames(int count = 5)
        {
            for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await AwaitPageReady(root, shell);
        var page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
        page.EnableDistributionFixture = true;
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).Assembly);
        if (OS.GetCmdlineUserArgs().Contains("--analysis-live-travel-only"))
        {
            shell.Hide();
            await CheckAnalysisLiveTravel(root, host, runtime, output);
            return;
        }
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(ProjectSettings.GlobalizePath("res://Corpus/v1/context.json")).Context;
        var authority = context.Authority.WithWorldAuthority(context.Authority.WorldAuthority! with { EncounterNumberOfRuns = 1 });
        if (!SeedPredictionRequest.TryCreate("0C0F777W17AK", authority.Character, 10, 1, 0, authority,
                context.EvaluationAssumptions.AncientEligibilityAssumptions, SeedPredictionDomainSelection.All,
                SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false, out var request, out var issue))
            throw new InvalidOperationException(issue.ToString());
        page.ShowFacts(request!, RuntimeProfileRegistry.Observe(runtime.Detection, request!), null);
        if (OS.GetCmdlineUserArgs().Contains("--route-save-notices-only"))
        {
            var workspace = (SearchWorkspace)AccessTools.Field(typeof(WorkspaceShell), "_persistence").GetValue(shell)!;
            var path = Path.Combine(OS.GetUserDataDir(), "RolltheSpire2", "state", "map-routes.json");
            var messages = new List<string>();
            foreach (string language in new[] { "en", "zh" })
            {
                MegaCrit.Sts2.Core.Localization.LocManager.Instance.SetLanguage(language == "zh" ? "zhs" : "eng");
                workspace.SetLanguageOverride(language);
                AccessTools.Method(typeof(WorkspaceShell), "RefreshLanguage").Invoke(shell, null);
                var text = JsonUiTextProvider.CreatePredictorUi13(language);
                page.ApplyLocalization(text, RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(language));
                for (int i = 0; i < 240 && page.FindChild("MapMaximumRestSite", true, false) is null; i++) await Frames(1);
                Button ButtonNamed(string name) => (Button)page.FindChild(name, true, false);
                var clear = ButtonNamed("ClearMapRoute");
                var undo = ButtonNamed("UndoMapRoute");
                var metric = ButtonNamed("MapMaximumRestSite");
                var notice = (Label)page.FindChild("MapRouteSaveNotice", true, false);
                if (Descendants(page).OfType<Label>().Any(label => label.IsVisibleInTree() && label.Text == text.Get("predictor.model_scope")) ||
                    notice.Visible || undo.Text != text.Get("workflow.conditions.undo")) throw new Exception(language + " unexpected route controls or redundant seed page notice");
                await Frames();
                RenderingServer.ForceDraw();
                using (var normal = root.GetViewport().GetTexture().GetImage())
                    if (normal.SavePng(Path.Combine(output, "seed-ready-" + language + ".png")) != Error.Ok)
                        throw new Exception("Failed to save seed preview");
                metric.EmitSignal(Button.SignalName.Pressed);
                var previous = File.ReadAllBytes(path);
                var routeKey = new RouteBookKey(page.LastFacts!.CanonicalSeed, request!.Ascension, request.PlayersCount, "");
                var before = MapRouteNotebook.Local().Read(routeKey).Drawn["1"];
                using (var locked = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                {
                    clear.EmitSignal(Button.SignalName.Pressed);
                    if (!notice.IsVisibleInTree() || notice.Text != text.Get("predictor.map.clear_unsaved") || clear.Disabled)
                        throw new Exception(language + " route clear did not leave a retry");
                    messages.Add(notice.Text);
                    metric.EmitSignal(Button.SignalName.Pressed);
                    if (!notice.IsVisibleInTree() || notice.Text != text.Get("predictor.map.route_unsaved"))
                        throw new Exception(language + " redraw failure was hidden");
                    messages.Add(notice.Text);
                    clear.EmitSignal(Button.SignalName.Pressed);
                    await Frames();
                    RenderingServer.ForceDraw();
                    using var image = root.GetViewport().GetTexture().GetImage();
                    if (image.SavePng(Path.Combine(output, "route-clear-" + language + ".png")) != Error.Ok)
                        throw new Exception("Failed to save route screenshot");
                }
                if (!previous.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("Prior route changed while locked");
                clear.EmitSignal(Button.SignalName.Pressed);
                if (notice.Visible || !clear.Disabled || previous.SequenceEqual(File.ReadAllBytes(path)))
                    throw new Exception(language + " successful retry did not persist the clear");
                if (undo.Disabled) throw new Exception(language + " clear should be reversible after its save retry");
                using (var locked = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                {
                    undo.EmitSignal(Button.SignalName.Pressed);
                    if (!notice.IsVisibleInTree() || notice.Text != text.Get("predictor.map.route_unsaved") || undo.Disabled || clear.Disabled)
                        throw new Exception(language + " undo should show the restored route and allow retry after a save failure");
                }
                undo.EmitSignal(Button.SignalName.Pressed);
                if (notice.Visible || !undo.Disabled || clear.Disabled ||
                    !MapRouteNotebook.Local().Read(routeKey).Drawn["1"].SequenceEqual(before) ||
                    page.FindChild("MapRouteBrowser", true, false) is not Control { Visible: true })
                    throw new Exception(language + " successful undo retry did not restore the route and browse state");
                clear.EmitSignal(Button.SignalName.Pressed);
            }
            var mapView = (RolltheSpire2.Ui.Components.VerticalMapView)page.FindChild("Act1OverviewMap", true, false);
            void Redraw()
            {
                var from = mapView.StrokePosition(new(2, 3));
                var to = mapView.GetGlobalTransformWithCanvas() * mapView.StrokePosition(new(3, 8));
                mapView._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = from });
                mapView._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = to });
            }
            var beforeRedraw = File.ReadAllBytes(path);
            var saveNotice = (Label)page.FindChild("MapRouteSaveNotice", true, false);
            using (var locked = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            {
                Redraw();
                if (!saveNotice.IsVisibleInTree()) throw new Exception("Hand-drawn route save failure hidden");
            }
            Redraw();
            if (saveNotice.Visible || beforeRedraw.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("Same right drag did not write its route after unlock");
            using (var locked = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            {
                ((Button)page.FindChild("ClearMapRoute", true, false)).EmitSignal(Button.SignalName.Pressed);
                if (!saveNotice.IsVisibleInTree()) throw new Exception("First seed has no clear failure to isolate");
            }
            if (!SeedPredictionRequest.TryCreate("K5ET15V6EN5C", authority.Character, 10, 1, 0, authority,
                context.EvaluationAssumptions.AncientEligibilityAssumptions, SeedPredictionDomainSelection.All,
                SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false, out var other, out _))
                throw new Exception("Second seed setup failed");
            page.ShowFacts(other!, RuntimeProfileRegistry.Observe(runtime.Detection, other!), null);
            for (int i = 0; i < 240 && page.FindChild("MapMaximumRestSite", true, false) is null; i++) await Frames(1);
            if (((Label)page.FindChild("MapRouteSaveNotice", true, false)).Visible ||
                !((Button)page.FindChild("ClearMapRoute", true, false)).Disabled ||
                !((Button)page.FindChild("UndoMapRoute", true, false)).Disabled)
                throw new Exception("Previous seed's risk, drawing or undo leaked into a different seed");
            var bar = AccessTools.Field(typeof(AnalysisPage), "_requestBar").GetValue(page)!;
            var input = (LineEdit)AccessTools.Field(bar.GetType(), "_seedInput").GetValue(bar)!;
            string savedSeed = input.Text;
            input.Text = "";
            input.EmitSignal(LineEdit.SignalName.TextChanged, "");
            page.SetPredictorContext(request!.Character.CharacterKey, 5, 1, 0, request.AncientOptionConditions, "", null, "", notify: true);
            if (page.LastDocument is not null || page.FindChild("OpeningBattleRewards", true, false) is not null ||
                Descendants(page).OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == page.Text("predictor.invalid_seed")))
                throw new Exception("Empty field and new ascension retained the old result or an invalid-seed warning");
            int restoredAscension = -1;
            page.AnalyzeRequested += draft => restoredAscension = draft.Ascension;
            input.Text = savedSeed; input.EmitSignal(LineEdit.SignalName.TextChanged, savedSeed);
            if (restoredAscension != 5) throw new Exception("Re-entering the seed did not use the changed ascension");
            page.ShowAnalysisFailure("predictor.crystal.context_failed");
            if (page.LastFacts is not null || page.CanFavoriteVisibleSeed ||
                !Descendants(page).OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == page.Text("predictor.crystal.context_failed")))
                throw new Exception("Failed live capture retained a usable previous result or hid its retry message");
            File.WriteAllText(Path.Combine(output, "route-save-notices.json"), JsonSerializer.Serialize(new { passed = true, messages, restoredAscension, identicalStrokeSaved = true, undoRetrySaved = true, nextSeedClean = true }));
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--analysis-transform-fault-only"))
        {
            CheckAnalysisTransformFault(page, output);
            return;
        }
        root.GetViewport().NotifyMouseEntered();
        foreach (var size in new[] { new Vector2I(1600, 900), new Vector2I(1280, 720) })
        {
            root.GetWindow().Size = size;
            host.Size = size;
            if (size.X == 1280)
            {
                shell.Hide();
                var players = new[] { Player.CreateForNewRun<Ironclad>(UnlockState.all, 1), Player.CreateForNewRun<Ironclad>(UnlockState.all, 2) };
                var run = DetachedStandardRunBinding.Create(players, 0, "0C0F777W17AK");
                run.ExtraFields.StartedWithNeow = true;
                players[1].AddRelicInternal(ModelDb.Relic<JuzuBracelet>().ToMutable(), silent: true);
                var args = OS.GetCmdlineUserArgs();
                string pack = args[Array.IndexOf(args, "--game-pck") + 1];
                var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(pack)!, "release_info.json")]);
                if (!detection.IsExact) throw new Exception("Missing native version for live prediction");
                SearchWorkspace.Open(OS.GetUserDataDir()).SetLanguageOverride("zh");
                shell = new WorkspaceShell();
                shell.InitializeRunScene(runtime with { Detection = detection, Profile = RuntimeProfileRegistry.Select(detection) }, run);
                host.AddChild(shell);
                shell.Open(); await AwaitPageReady(root, shell); await Frames();
                page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
                page.EnableDistributionFixture = true;
            }
            shell.Hide(); await Frames();
            shell.Open(); await Frames();
            var tabs = (HBoxContainer)page.FindChild("PredictorPages", true, false);
            var scroll = (ScrollContainer)page.FindChild("PredictorMainScroll", true, false);
            var bar = scroll.GetVScrollBar();
            foreach (int tab in new[] { 1, 2, 3, 0, 2, 1 })
                tabs.GetChild<Button>(tab).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(16);
            await DragToBottom("rapid act switches");
            // A long localized list of modifiers can also shrink between two reports.
            var scope = (Label)page.FindChild("LiveRunPredictionScope", true, false);
            string oldText = scope.Text;
            bool wasVisible = scope.Visible;
            scope.Text = string.Join("\n", Enumerable.Repeat("自定义模式 · Custom modifiers", 40));
            scope.Show();
            await Frames();
            GD.Print($"ANALYSIS_SCOPE viewport={scroll.GetGlobalRect()};range={bar.MaxValue - bar.Page}");
            bool scopeReachable = scroll.Size.Y > 32 && shell.GetGlobalRect().Encloses(bar.GetGlobalRect());
            if (scopeReachable) await DragToBottom("long scope");
            scope.Text = oldText;
            scope.Visible = wasVisible;
            await Frames();
            GD.Print($"ANALYSIS_SCOPE_RESTORED viewport={scroll.GetGlobalRect()};range={bar.MaxValue - bar.Page}");
            await DragToBottom("scope restored");
            if (!scopeReachable) throw new Exception("Long scope left no usable prediction viewport");
            float? previousRoomSize = null;
            var checkedChoices = new HashSet<int>();
            foreach (int tab in new[] { 3, 1, 2, 0, 2, 1 })
            {
                Click(tabs.GetChild<Button>(tab));
                await Frames(16);
                if (scroll.ScrollVertical != 0)
                    throw new Exception($"Opened report {tab} at the previous report's offset {scroll.ScrollVertical}");
                if (tab == 3)
                {
                    foreach (string name in new[] { "FullRelicQueueTab", "ShopPreviewTab" })
                    {
                        var button = (Button)page.FindChild(name, true, false);
                        if (page.FindChild("ShopToolbar", true, false) is not Control toolbar ||
                            !toolbar.GetGlobalRect().Encloses(button.GetGlobalRect()) ||
                            !page.GetGlobalRect().Grow(1).Encloses(button.GetGlobalRect()))
                            throw new Exception($"Shop tab outside the report on entry: {name}");
                        Click(button);
                        await Frames();
                        string pane = name == "FullRelicQueueTab" ? "RelicQueueResults" : "ShopPreviews";
                        if (page.FindChild(pane, owned: false) is not Control displayed || !displayed.IsVisibleInTree() ||
                            scroll.ScrollVertical != 0 || scroll.ScrollHorizontal != 0)
                            throw new Exception($"Cannot reach the start of the shop section: {name}");
                    }
                    continue;
                }
                var map = (RolltheSpire2.Ui.Components.VerticalMapView)page.FindChild($"Act{tab + 1}OverviewMap", true, false);
                for (int i = 0; i < 180 && !map.GetChildren().OfType<TextureRect>().Any(); i++) await Frames(1);
                var rooms = map.GetChildren().OfType<TextureRect>().ToArray();
                var step = map.StrokePosition(new(1, 1)) - map.StrokePosition(new(0, 0));
                float roomSize = rooms.Max(icon => icon.Size.X);
                GD.Print($"ANALYSIS_MAP_GEOMETRY act={tab + 1};surface={map.Size};cell={step};roomSize={roomSize};bar={bar.GetGlobalRect()}");
                if (rooms.Any(icon => icon.Size.X > Math.Min(step.X, Math.Abs(step.Y)) + 0.1f ||
                        !new Rect2(Vector2.Zero, map.Size).Encloses(icon.GetRect())))
                    throw new Exception($"Overlapping or clipped map icons in Act {tab + 1}");
                if (previousRoomSize is float prior && !Mathf.IsEqualApprox(roomSize, prior))
                    throw new Exception($"Ordinary map nodes changed size with the act: {prior} -> {roomSize}");
                previousRoomSize = roomSize;
                var mapBounds = map.GetGlobalRect();
                var roomBounds = rooms[0].GetGlobalRect();
                var wheelPoint = mapBounds.GetCenter();
                root.GetViewport().PushInput(new InputEventMouseMotion { Position = wheelPoint }, true);
                foreach (bool pressed in new[] { true, false })
                    root.GetViewport().PushInput(new InputEventMouseButton { Position = wheelPoint,
                        ButtonIndex = MouseButton.WheelDown, Pressed = pressed, Factor = 1 }, true);
                await Frames();
                if (!mapBounds.IsEqualApprox(map.GetGlobalRect()) || !roomBounds.IsEqualApprox(rooms[0].GetGlobalRect()) ||
                    scroll.ScrollVertical != 0)
                    throw new Exception($"Wheel over Act {tab + 1} map moved the map or report");
                if (checkedChoices.Add(tab))
                {
                    var positions = rooms.Select(icon => (Icon: icon, Bounds: icon.GetGlobalRect())).ToArray();
                    async Task Wheel(Vector2 point, MouseButton direction)
                    {
                        var viewport = root.GetViewport();
                        viewport.PushInput(new InputEventMouseMotion { Position = point }, true);
                        foreach (bool down in new[] { true, false })
                            viewport.PushInput(new InputEventMouseButton { Position = point,
                                ButtonIndex = direction, Pressed = down, Factor = 1 }, true);
                        await Frames(3);
                        if (!map.IsVisibleInTree() || !mapBounds.IsEqualApprox(map.GetGlobalRect()) ||
                            positions.Any(room => !room.Bounds.IsEqualApprox(room.Icon.GetGlobalRect())))
                            throw new Exception($"Act {tab + 1} map or room moved while comparing choices");
                    }
                    Click((Button)page.FindChild("MapRouteCombinations", true, false));
                    await Frames();
                    Click(page.FindChildren("MapPair*", "Button", owned: false).OfType<Button>().First());
                    await Frames();
                    foreach (bool expanded in new[] { true, false })
                    {
                        Click((Button)page.FindChild("CompareMapChoices", true, false));
                        await Frames();
                        if (((Control)page.FindChild("MapChoiceComparison", true, false)).IsVisibleInTree() != expanded)
                            throw new Exception("Comparison did not toggle");
                        var item = (Control)page.FindChild(expanded ? "MapRandomMeanElite" : "MapCombinationDetails", true, false);
                        var before = item.GetGlobalRect();
                        if (!scroll.GetGlobalRect().Encloses(before)) throw new Exception("Choice row outside the report");
                        await Wheel(wheelPoint, MouseButton.WheelDown);
                        if (scroll.ScrollVertical != 0) throw new Exception("Map wheel moved the comparison");
                        await Wheel(before.GetCenter(), MouseButton.WheelDown);
                        int offset = scroll.ScrollVertical;
                        if (offset <= 0 || item.GetGlobalRect().Position.Y >= before.Position.Y)
                            throw new Exception("Choice report did not scroll");
                        await Wheel(positions[0].Bounds.GetCenter(), MouseButton.WheelUp);
                        if (scroll.ScrollVertical != offset) throw new Exception("Wheel over a map room moved the report");
                        await Wheel(before.GetCenter(), MouseButton.WheelUp);
                        if (scroll.ScrollVertical != 0) throw new Exception("Choice report did not return to the top");
                        GD.Print($"MAP_CHOICE_WHEEL size={size} act={tab + 1} expanded={expanded} fixed={mapBounds} rooms={rooms.Length} report=0/{offset}/0");
                    }
                    Click((Button)page.FindChild("CloseMapCombinations", true, false));
                    await Frames();
                }
                if (tab == 0)
                {
                    var viewport = root.GetViewport();
                    var transform = map.GetGlobalTransformWithCanvas();
                    var origin = map.Size * .5f;
                    viewport.PushInput(new InputEventMouseButton { Position = transform * origin,
                        ButtonIndex = MouseButton.Right, Pressed = true }, true);
                    using var motion = new InputEventMouseMotion { ButtonMask = MouseButtonMask.Right };
                    for (int i = 1; i <= 90; i++)
                    {
                        motion.Position = transform * (origin + new Vector2(30 * Mathf.Sin(i * .12f), i * 2.25f));
                        viewport.PushInput(motion, true);
                    }
                    var line = map.GetNode<Line2D>("RouteStroke");
                    if (!map.IsDrawing || line.GetPointCount() != 91 ||
                        line.GetPointPosition(0).DistanceTo(origin) > .01f ||
                        (transform * line.GetPointPosition(90)).DistanceTo(motion.Position) > .01f)
                        throw new Exception("Right-drag lost part of the drawn route");
                    viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
                    viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
                    viewport.PushInput(new InputEventMouseButton { Position = motion.Position,
                        ButtonIndex = MouseButton.Right, Pressed = false }, true);
                    if (map.IsDrawing || line.GetPointCount() != 0 || !map.IsVisibleInTree())
                        throw new Exception("Cancelling the stroke left a line or closed the analysis");
                }
                if (tab == 2)
                {
                    await EnsureScrollableDetails();
                    var point = scroll.GetGlobalRect().GetCenter();
                    point.X = bar.GetGlobalRect().Position.X - 6 * shell.Scale.X;
                    var viewport = root.GetViewport();
                    viewport.PushInput(new InputEventMouseMotion { Position = point }, true);
                    viewport.PushInput(new InputEventMouseButton { Position = point, ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 1 }, true);
                    viewport.PushInput(new InputEventMouseButton { Position = point, ButtonIndex = MouseButton.WheelDown, Pressed = false }, true);
                    await Frames();
                    if (scroll.ScrollVertical == 0 || bar.MaxValue <= bar.Page)
                        throw new Exception("The first wheel step on the third act lost the report's scroll range");
                }
                await DragToBottom("act " + (tab + 1));
            }
            if (size.X == 1280 && page.FindChild("UnknownJuzuToggle", true, false) is not CheckButton { Visible: true, ButtonPressed: true })
                throw new Exception("Reopened run prediction did not detect the remote player's bracelet");
            await DragToBottom("overview");
            // A mod can supply an unbroken result name wider than the report column.
            var rows = (VBoxContainer)page.FindChild("UnknownSequenceCard", true, false).GetParent().GetParent();
            var wide = new Label { Text = new string('W', 180) };
            rows.AddChild(wide); await Frames();
            await DragToBottom("wide result");
            rows.RemoveChild(wide); wide.Free(); await Frames();
            await DragToBottom("after removal");
            var controlsScroll = (ScrollContainer)page.FindChild("PredictorMapControlsScroll", true, false);
            var mapRail = (Control)page.FindChild("PredictorAuxiliaryRail", true, false);
            var crowdedMap = (Control)page.FindChild("Act2OverviewMap", true, false);
            var paper = crowdedMap.GetGlobalRect();
            var undoRoute = (Button)page.FindChild("UndoMapRoute", true, false);
            var clearRoute = (Button)page.FindChild("ClearMapRoute", true, false);
            var mapControls = controlsScroll.GetGlobalRect();
            if (!mapControls.Encloses(undoRoute.GetGlobalRect()) || !mapControls.Encloses(clearRoute.GetGlobalRect()))
                throw new Exception("Route undo and clear should both fit at the top of map controls: " + size);
            var status = page.FindChild("Hint_hint_analysis_map", true, false).GetChild<Label>(0);
            string originalStatus = status.Text;
            status.Text = string.Join("\n", Enumerable.Repeat(originalStatus, 12));
            await Frames();
            if (controlsScroll.GetVScrollBar().MaxValue <= controlsScroll.GetVScrollBar().Page ||
                !Mathf.IsEqualApprox(crowdedMap.GetChildren().OfType<TextureRect>().Max(icon => icon.Size.X), previousRoomSize!.Value))
                throw new Exception("Long map instructions need an independent scroll area and readable nodes");
            controlsScroll.ScrollVertical = (int)controlsScroll.GetVScrollBar().MaxValue;
            await Frames();
            var instructions = controlsScroll.GetGlobalRect();
            float lastLine = status.GetGlobalRect().End.Y;
            if (lastLine < instructions.Position.Y || lastLine > instructions.End.Y + 1 ||
                !paper.IsEqualApprox(crowdedMap.GetGlobalRect()) || !mapRail.GetGlobalRect().Encloses(paper))
                throw new Exception("Reading the end of the instructions moved or clipped the map");
            GD.Print($"ANALYSIS_MAP_INSTRUCTIONS window={size};range={controlsScroll.ScrollVertical};lastLine={lastLine};view={instructions};paper={paper}");
            status.Text = originalStatus;
            await Frames();
            if (size.X == 1600)
            {
                page.ShowEmpty();
                await Frames();
                if (bar.IsVisibleInTree() || bar.MaxValue > bar.Page + 1)
                    throw new Exception("Short page showed a nonfunctional vertical thumb");
                page.ShowFacts(request!, RuntimeProfileRegistry.Observe(runtime.Detection, request!), null);
                await Frames(16);
                await DragToBottom("new prediction after short page");
            }
            void Click(Button button)
            {
                var position = button.GetGlobalRect().GetCenter();
                var viewport = root.GetViewport();
                viewport.PushInput(new InputEventMouseMotion { Position = position }, true);
                viewport.PushInput(new InputEventMouseButton { Position = position, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left }, true);
                viewport.PushInput(new InputEventMouseButton { Position = position, ButtonIndex = MouseButton.Left, Pressed = false }, true);
            }
            async Task EnsureScrollableDetails()
            {
                // A compact act can fit entirely. Exercise the real detail
                // controls before requiring a working thumb and wheel range.
                if (bar.MaxValue > bar.Page + 1) return;
                if (bar.IsVisibleInTree() || scroll.ScrollVertical != 0)
                    throw new Exception("One-screen report has a stale thumb or scroll offset");
                if (page.FindChild("UnknownSequenceToggle", owned: false) is Button rooms &&
                    rooms.Text == page.Text("predictor.unknown_series.details"))
                {
                    rooms.EmitSignal(Button.SignalName.Pressed);
                    await Frames(12);
                }
                if (bar.MaxValue <= bar.Page + 1 && page.FindChild("EventQueueExpand", owned: false) is Button events &&
                    events.IsVisibleInTree() && events.Text == page.Text("predictor.design.show_all"))
                {
                    events.EmitSignal(Button.SignalName.Pressed);
                    await Frames();
                }
            }
            async Task DragToBottom(string stage)
            {
                scroll.ScrollVertical = 0; await Frames();
                await EnsureScrollableDetails();
                Rect2 track = bar.GetGlobalRect();
                var aux = (Control)page.FindChild("PredictorAuxiliaryInset", true, false);
                if (track.End.X > aux.GetGlobalRect().Position.X || !shell.GetGlobalRect().Encloses(track))
                    throw new Exception($"Scroll track outside prediction column at {stage}: track={track}, map={aux.GetGlobalRect()}");
                if (!bar.IsVisibleInTree() || bar.MaxValue <= bar.Page + 1) throw new Exception("Missing vertical range: " + stage);
                var viewport = root.GetViewport();
                var grab = track.Position + new Vector2(track.Size.X / 2, 9 * shell.Scale.Y);
                var end = new Vector2(grab.X, track.End.Y - 1);
                viewport.PushInput(new InputEventMouseMotion { Position = grab }, true);
                viewport.PushInput(new InputEventMouseButton { Position = grab, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left }, true);
                viewport.PushInput(new InputEventMouseMotion { Position = end, Relative = end - grab, ButtonMask = MouseButtonMask.Left }, true);
                viewport.PushInput(new InputEventMouseButton { Position = end, ButtonIndex = MouseButton.Left, Pressed = false }, true);
                await Frames();
                var last = (Control)page.FindChild("UnknownSequenceCard", true, false).GetParent();
                if (bar.Value < bar.MaxValue - bar.Page - 1 || last.GetGlobalRect().End.Y > scroll.GetGlobalRect().End.Y + 1)
                    throw new Exception($"Drag failed at {stage}: value={bar.Value}/{bar.MaxValue - bar.Page}, last={last.GetGlobalRect()}, scroll={scroll.GetGlobalRect()}");
                GD.Print($"ANALYSIS_SCROLL_DRAG {size} {stage}: {bar.Value}/{bar.MaxValue - bar.Page} track={track}");
            }
        }
        await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        root.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, "prediction-bottom.png"));
        GD.Print("ANALYSIS_SCROLL_PASS");
    }

    private static ModelKey _analysisTransformFailure;
    private static int _analysisTransformFaultCount;
    private static void FailAnalysisTransform(ModelKey relic)
    {
        if (relic != _analysisTransformFailure) return;
        _analysisTransformFailure = default;
        _analysisTransformFaultCount++;
        throw new InvalidOperationException("FixtureAnalysisTransformProjectionFailure");
    }

    private static void CheckAnalysisTransformFault(AnalysisPage page, string output)
    {
        void Check(bool condition, string reason)
        { if (!condition) throw new InvalidOperationException("AnalysisTransformFault: " + reason); }
        var methods = BindingFlags.Instance | BindingFlags.NonPublic;
        var toggleFactory = typeof(AnalysisPage).GetMethod("AncientTransformToggle", methods)!;
        var initialFacts = page.LastFacts;
        var holder = new VBoxContainer();
        page.AddChild(holder);
        var astro = new ModelKey("RELIC", "ASTROLABE");
        var box = new ModelKey("RELIC", "PANDORAS_BOX");
        var text = JsonUiTextProvider.CreateUi13(RolltheSpire2.Ui.Settings.UiLanguagePreferences.LanguageCode);
        var projection = new Harmony("rt2.analysis-transform-failure.fixture");
        projection.Patch(AccessTools.Method(typeof(SeedAncientTransformPredictor), "Project"),
            prefix: new HarmonyMethod(typeof(UiSurfaceChecks), nameof(FailAnalysisTransform)));
        try
        {
            (VBoxContainer Results, Button Button) Add(ModelKey relic)
            {
                var results = new VBoxContainer();
                holder.AddChild(results);
                var button = (Button)toggleFactory.Invoke(page, [2, relic, relic.Entry, results])!;
                holder.AddChild(button);
                return (results, button);
            }
            bool Shows(Node parent, string key) => Descendants(parent).OfType<Label>().Any(label => label.Text == text.Get(key));
            Button Retry(Node parent) => Descendants(parent).OfType<Button>().Single(button => button.Name == "AncientTransformRetry");
            var astrolabe = Add(astro);
            var pandora = Add(box);

            _analysisTransformFaultCount = 0;
            _analysisTransformFailure = astro;
            astrolabe.Button.ButtonPressed = true;
            pandora.Button.ButtonPressed = true;
            bool astrolabeFailure = Shows(astrolabe.Results, "predictor.analysis.domain_failed");
            bool independentBox = pandora.Results.FindChild("PandoraCount", true, false) is MapQuantityInput;
            File.WriteAllText(Path.Combine(output, "analysis-transform-fault.json"),
                JsonSerializer.Serialize(new { astrolabeFailure, independentBox, attempts = _analysisTransformFaultCount }));
            Check(astrolabeFailure && independentBox && _analysisTransformFaultCount == 1,
                "Astrolabe shows its actual calculation failure; Pandora controls remain available");
            Retry(astrolabe.Results).EmitSignal(Button.SignalName.Pressed);
            Check(!Shows(astrolabe.Results, "predictor.analysis.domain_failed"),
                "retry reruns only the failing Astrolabe panel");

            var count = (MapQuantityInput)pandora.Results.FindChild("PandoraCount", true, false);
            count.Value = 0;
            Check(Shows(pandora.Results, "predictor.ancient.transform.empty") &&
                !Shows(pandora.Results, "predictor.analysis.domain_failed"), "explicit zero is a known empty result");
            _analysisTransformFailure = box;
            count.Value = 1;
            Check(Shows(pandora.Results, "predictor.analysis.domain_failed") &&
                !Shows(pandora.Results, "predictor.ancient.transform.empty") && _analysisTransformFaultCount == 2,
                "a later Pandora failure replaces the stale zero result without losing the quantity control");
            Retry(pandora.Results).EmitSignal(Button.SignalName.Pressed);
            Check(!Shows(pandora.Results, "predictor.analysis.domain_failed") && count.Value == 1 &&
                ReferenceEquals(page.LastFacts, initialFacts), "retry keeps current quantity and independent seeded facts");
            GD.Print("ANALYSIS_TRANSFORM_FAULT_PASS independent=true;retry=true;zero=true");
        }
        finally { _analysisTransformFailure = default; projection.UnpatchAll(projection.Id); holder.QueueFree(); }
    }

}
