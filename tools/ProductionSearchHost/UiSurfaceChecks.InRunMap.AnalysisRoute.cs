using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Settings;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckAnalysisRouteInRun(Node root, string output, RunState run, NMapScreen screen,
        InRunMapPredictionPanel panel, Func<string> signature, Func<MapPosition[], MouseButton, Task> draw, Func<Task> settle,
        Action<bool, string> check, Func<int> count)
    {
        var notebook = MapRouteNotebook.Local();
        var key = RouteBookKey.ForRun(run);
        var stored = notebook.Read(key with { Room = "" });
        var route = stored.Drawn["1"];
        string shape = stored.MapShapes["1"];
        var map = InRunMapSnapshot.Actual(run);
        var points = map.Points.ToDictionary(p => p.Position);
        var menu = (MenuButton)DiagnosticField(panel, "_analysisRouteMenu");
        var popup = menu.GetPopup();
        var comparison = (MenuButton)DiagnosticField(panel, "_comparisonMenu");
        var pin = (Button)DiagnosticField(panel, "_pinCards");
        var session = (InRunMapPredictionSession)DiagnosticField(panel, "_prediction");
        var tested = new List<string>();
        var layouts = new List<object>();
        string stateDirectory = Path.Combine(OS.GetUserDataDir(), "RolltheSpire2", "state");
        string priorLanguage = InRunFeaturePreferences.LanguageOverride;
        IUiTextProvider text = JsonUiTextProvider.CreatePredictorUi13("zh");
        PredictorMapRouteDraft Draft() => panel.DisplayedDraft!;
        void Require(bool valid, string why) { check(valid, why); tested.Add(why); }
        string T(string term, params object[] args) => text.Format("predictor.map.analysis_route." + term, args);
        string SourceValue(RouteBook book) => JsonSerializer.Serialize(new { book.Drawn, book.MapShapes });
        string NativeInk() => JsonSerializer.Serialize(screen.Drawings.GetSerializableMapDrawings(), MapSignatureOptions);
        string source = SourceValue(stored);
        var searchFiles = Directory.GetFiles(Path.Combine(output, "map-witness-state"), "*", SearchOption.AllDirectories);
        string Digest(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        var searchEvidence = searchFiles.ToDictionary(file => file, Digest);
        var detached = new PredictorMapRouteDraft(map);
        Require(shape == RouteBook.MapShape(map) && new MapRouteSet(map).IsLegal(route) && route[1] == new MapPosition(2, 1),
            "the actual same-seed Underdocks graph matches the recorded ordinary search analysis plan");
        Require(detached.CanAdopt(route.ToImmutableArray(), default),
            "the full route starts at the factual start if no rooms have been entered");
        var crossEdge = route.ToArray();
        crossEdge[1] = points[route[0]].Children.Single(p => p.Column == 5);
        int crossings = crossEdge.Skip(1).Where((point, i) => !points[crossEdge[i]].Children.Contains(point)).Count();
        Require(crossings is > 0 and <= 2, "the test route takes an adjacent row without a printed edge");
        var available = new PredictorMapRouteDraft(map, route[0], new(WingedBootsUsesLeft: crossings));
        var jump = crossEdge.Skip(1).ToImmutableArray();
        Require(!available.CanAdopt(jump, default) &&
            !available.CanAdopt(jump, new(WingedBootsUsesLeft: crossings - 1, WingedBootsExhausted: crossings == 1)) &&
            available.CanAdopt(jump, new(WingedBootsUsesLeft: crossings)) && available.CanAdopt(jump, new(Flight: true)),
            "only actually available Boots uses or Flight admit a crossing, independent of the drawing forecast's allowance");
        Require(notebook.ReadAnalysisDrawings(key with { Ascension = 2 }, 1).Length == 0 &&
            notebook.ReadAnalysisDrawings(key with { Players = 2 }, 1).Length == 0 &&
            notebook.ReadAnalysisDrawings(key with { Seed = "000000000006" }, 1).Length == 0 &&
            notebook.ReadAnalysisDrawings(key, 2).Length == 0, "other seeds, ascensions, party sizes and Acts use their own analysis records");
        async Task OpenMenu()
        {
            Require(menu.IsVisibleInTree(), "analysis plans are discoverable in the current native map");
            bool signaled = false;
            void ObserveOpening() => signaled = true;
            menu.AboutToPopup += ObserveOpening;
            menu.ShowPopup();
            menu.AboutToPopup -= ObserveOpening;
            // The stock headless display does not show embedded popups. Run
            // the native MenuButton's signal with its real options and handlers.
            if (DisplayServer.GetName() == "headless" && !signaled)
                menu.EmitSignal(MenuButton.SignalName.AboutToPopup);
            await DiagnosticFrame(root);
            Require((popup.Visible || DisplayServer.GetName() == "headless") && popup.ItemCount != 0 &&
                DiagnosticField(panel, "_analysisMenuBoundary") != null,
                $"native popup populates analysis route choices: visible={popup.Visible}; items={popup.ItemCount}");
        }
        async Task Choose(string label)
        {
            int index = Enumerable.Range(0, popup.ItemCount).FirstOrDefault(i => popup.GetItemText(i) == label, -1);
            Require(index >= 0 && !popup.IsItemDisabled(index),
                $"explicit menu action is enabled: {label}; actual: {string.Join("/", Enumerable.Range(0, popup.ItemCount).Select(popup.GetItemText))}");
            popup.EmitSignal(PopupMenu.SignalName.IndexPressed, index);
            popup.Hide();
            await settle();
        }
        void Blocked(string reason)
        {
            Require(popup.ItemCount > 0 && popup.IsItemDisabled(0) && popup.GetItemText(0) == T(reason),
                $"the menu explains {reason}: {popup.GetItemText(0)}");
            popup.Hide();
        }
        async Task ShowMap()
        {
            screen.Open(true);
            screen.SetTravelEnabled(true);
            await settle();
        }
        try
        {
            InRunFeaturePreferences.SetLanguage(stateDirectory, "zh");
            await ShowMap();
            string nativeBefore = signature();
            var alternateFirst = points[route[0]].Children.Single(p => p.Column == 5);
            var nativeStroke = new[] { alternateFirst, points[alternateFirst].Children[0] };
            await draw(nativeStroke, MouseButton.Right);
            Require(Draft().Selected.SequenceEqual(nativeStroke), "the native drawing gesture creates a different live plan");
            string fragments = JsonSerializer.Serialize(Draft().CaptureFragments());
            var card = session.Nodes[(0, alternateFirst)].Rewards.Where(r => r.IsKnown && r.Value != null)
                .SelectMany(r => r.Value!.Cards).First();
            panel.UseOverviewCardCollection(new("test:analysis-route", "Tracked", 1, [card.Key]));
            await settle();
            Require(pin.IsVisibleInTree(), "the original live route has a pinnable actual forecast");
            pin.EmitSignal(BaseButton.SignalName.Pressed);
            var baseline = DiagnosticField(panel, "_pinnedCards");
            Require(baseline != null && comparison.IsVisibleInTree(), "pinning the original live route shows the comparison baseline");
            string nativeInk = NativeInk();
            Require(screen.Drawings.GetSerializableMapDrawings().drawings.Any(drawing => drawing.lines.Count != 0),
                "the native drawing fixture includes real ink as well as the forecast draft");

            foreach (var (language, width, height) in new[] { ("zh", 1680, 1080), ("zh", 800, 720), ("en", 1680, 1080), ("en", 800, 720) })
            {
                InRunFeaturePreferences.SetLanguage(stateDirectory, language);
                text = JsonUiTextProvider.CreatePredictorUi13(language);
                root.GetWindow().Size = new(width, height);
                await settle();
                await OpenMenu();
                var box = menu.GetGlobalRect();
                var bounds = screen.GetGlobalRect().Intersection(panel.GetCanvasTransform().AffineInverse() * panel.GetViewportRect());
                var adjacent = new Control[] { comparison, (Control)DiagnosticField(panel, "_collectionPicker"),
                    (Control)DiagnosticField(panel, "_cardLocations"), screen.GetNode<Control>("%DrawingTools"), screen.GetNode<Control>("%ShareButton") };
                Require(menu.Text == T("menu") && popup.GetItemText(0) == T("adopt", route.Length - 1) &&
                    bounds.Grow(1).Encloses(box) && adjacent.All(control => !control.IsVisibleInTree() || !box.Intersects(control.GetGlobalRect())) &&
                    (!popup.Visible || !popup.IsEmbedded() || popup.Position.Y + popup.Size.Y <= menu.GetGlobalTransformWithCanvas().Origin.Y),
                    $"localized menu and popup fit at {language} {width}×{height}: button={box}, canvas={bounds}, popup={popup.Position}/{popup.Size}");
                layouts.Add(new { language, width, height, button = box.ToString(), canvas = bounds.ToString(),
                    popup = popup.Size.ToString(), popup.Visible });
                popup.Hide();
                Require(!panel.AllowsNativeDrawing(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true,
                    GlobalPosition = box.GetCenter(), Position = box.GetCenter() }), "analysis menu excludes native drawing input");
                Require(Draft().Selected.SequenceEqual(nativeStroke), "opening and closing the analysis menu preserves the current plan");
            }
            await OpenMenu();
            var originalBoundary = session.Snapshot!;
            var originalNext = session.Nodes[(0, alternateFirst)];
            await Choose(T("adopt", route.Length - 1));
            Require(Draft().Selected.SequenceEqual(route[1..]) && Draft().CanUndoAdoption &&
                notebook.Read(key).NativeDrawn[0].SequenceEqual(route[1..]), "adoption excludes the already visited Ancient and saves only the live suffix");
            Require(ReferenceEquals(session.Snapshot, originalBoundary) && session.Nodes.ContainsKey((0, route[1])) &&
                !session.Nodes.ContainsKey((0, alternateFirst)) && session.Forecast != null,
                "the adopted route is simulated from the detached actual run, replacing the old next-room forecast");
            Require(ReferenceEquals(DiagnosticField(panel, "_pinnedCards"), baseline) && comparison.IsVisibleInTree(),
                "adoption preserves the pinned comparison and projects the newly selected route");
            var menuAnalysisBook = notebook.Read(key with { Room = "" });
            Require(signature() == nativeBefore && nativeInk == NativeInk() && SourceValue(notebook.Read(key)) == source,
                "adoption leaves native RunState, RNG, map, original ink, analysis drawing and graph metadata intact");
            Require(SourceValue(menuAnalysisBook) == source && menuAnalysisBook.NativeDrawn.Count == 0 && menuAnalysisBook.Seen.Count == 0,
                "the original offline analysis still reads the same plan after sole solo entry retention moves to the live run");

            if (OS.GetCmdlineUserArgs().Contains("--analysis-route-resume-only"))
            {
                await CheckAnalysisRouteResume(root, output, run, screen, panel, route, settle, Require, count);
                return;
            }

            await draw([route[1]], MouseButton.Middle);
            Require(!Draft().Selected.Contains(route[1]) && Draft().CanUndoAdoption,
                "the adoption is editable with regular native tools and still offers restoration");
            string editedInk = NativeInk();
            Require(editedInk != nativeInk, "the native ink signature detects the eraser stroke");

            screen.Close(false);
            await settle();
            await ShowMap();
            await OpenMenu();
            await Choose(T("undo"));
            Require(Draft().Selected.SequenceEqual(nativeStroke) && !Draft().CanUndoAdoption &&
                JsonSerializer.Serialize(Draft().CaptureFragments()) == fragments &&
                JsonSerializer.Serialize(notebook.Read(key).ReadNativeDrawingFragments(0)) == fragments,
                "reopening the same factual map preserves undo and restores the exact prior native drawing fragments on disk");
            Require(session.Nodes[(0, alternateFirst)].Position == originalNext.Position &&
                ReferenceEquals(DiagnosticField(panel, "_pinnedCards"), baseline) &&
                signature() == nativeBefore && NativeInk() == editedInk && SourceValue(notebook.Read(key)) == source,
                "undo recomputes the prior route and preserves the pin, source analysis and native facts");

            notebook.Edit(key, book => book.MapShapes.Remove("1"));
            await OpenMenu();
            Blocked("unverified_map");
            var golden = new MegaCrit.Sts2.Core.Map.GoldenPathActMap(run);
            var actualNativeMap = run.Map;
            run.Map = golden;
            string different = RouteBook.MapShape(InRunMapSnapshot.Actual(run));
            run.Map = actualNativeMap;
            Require(different != shape, "the native Golden Compass topology has a different fingerprint");
            notebook.Edit(key, book => book.MapShapes["1"] = different);
            await OpenMenu();
            Blocked("different_map");
            notebook.Edit(key, book => book.MapShapes["1"] = shape);
            Require(Draft().Selected.SequenceEqual(nativeStroke), "legacy and wrong-map checks make no edits to the local plan");

            var bypass = Enumerable.Range(1, route.Length - 3)
                .SelectMany(i => points[route[i - 1]].Children.Where(next => next != route[i] &&
                    points[next].Children.Contains(route[i + 1])).Select(next => (i, next))).First();
            void Enter(MapPosition position)
            {
                var point = run.Map.GetPoint(new(position.Column, position.Row));
                Require(point != null && run.CurrentMapPoint!.Children.Contains(point), "fixture follows one printed edge to " + position);
                run.AddVisitedMapCoord(point!.coord);
                var room = Enum.TryParse<RoomType>(point.PointType.ToString(), out var known) ? known : RoomType.Event;
                run.AppendToMapPointHistory(point.PointType, room, null);
            }
            async Task ReopenAfterTravel()
            {
                screen.Close(false);
                await settle();
                screen.SetMap(run.Map, run.Rng.Seed, true);
                await ShowMap();
            }
            foreach (var point in route[1..bypass.i]) Enter(point);
            Enter(bypass.next);
            await ReopenAfterTravel();
            await OpenMenu();
            Blocked("off_route");
            Require(Draft().Previous == bypass.next && !Draft().CanUndoAdoption,
                "standing on a different branch cannot borrow a route, even with a reachable future intersection");

            Enter(route[bypass.i + 1]);
            run.Players[0].Gold = 777;
            await ReopenAfterTravel();
            var remaining = route[(bypass.i + 2)..];
            await OpenMenu();
            string afterTravel = signature();
            await Choose(T("adopt", remaining.Length));
            var live = session.Snapshot!;
            Require(Draft().Selected.SequenceEqual(remaining) && Draft().ReadyPrefix.SequenceEqual(remaining) &&
                run.VisitedMapCoords[bypass.i] == new MegaCrit.Sts2.Core.Map.MapCoord(bypass.next.Column, bypass.next.Row),
                "taking a different legal route and then rejoining adopts only the remaining suffix");
            Require(live.State.Position.Floor == run.TotalFloor &&
                live.Fingerprint == PredictorLiveRunCapture.Fingerprint(run, true) &&
                session.Nodes.ContainsKey((0, remaining[0])) && signature() == afterTravel,
                "rejoined forecast is based on the current real floor, gold, inventory and RNG rather than the original search");
            Require(SourceValue(notebook.Read(key)) == source && searchEvidence.Count > 0 &&
                searchEvidence.All(file => Digest(file.Key) == file.Value), "the original analysis drawing and persisted search evidence survive");

            foreach (var point in remaining) Enter(point);
            await ReopenAfterTravel();
            await OpenMenu();
            Blocked("complete");
            Require(!Draft().CanUndoAdoption && Draft().Selected.IsEmpty, "terminal room does not create a new plan");
            File.WriteAllText(Path.Combine(output, "analysis-route-in-run.json"), JsonSerializer.Serialize(new
            {
                Passed = count(), run.Rng.StringSeed, run.AscensionLevel, Act = run.Act.Id.Entry, shape, route, nativeStroke, bypass, remaining,
                SearchArtifacts = searchEvidence.Count, Layouts = layouts, Checks = tested
            }, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
            GD.Print($"ANALYSIS_ROUTE_IN_RUN_PASS checks={count()};seed={run.Rng.StringSeed};nativeGraph={run.Act.Id.Entry}");
        }
        finally { InRunFeaturePreferences.SetLanguage(stateDirectory, priorLanguage); }
    }
}
