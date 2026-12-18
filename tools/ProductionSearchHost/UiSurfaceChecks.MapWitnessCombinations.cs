using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckMapWitnessCombinationsAsync(AnalysisPage page, ModRuntimeSnapshot runtime,
        SearchWorkspace store, PersistedSearchResult saved, string output, Func<Control, Task> click,
        Func<Func<bool>, string, Task> until, Action<bool, string> check)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, flags)!.GetValue(owner)!;
        T Find<T>(Node owner, string name) where T : Node => (T)owner.FindChild(name, true, false);
        Button Action(string name) => Find<Button>(page, name);

        var request = page.LastRequest!;
        var seed = page.LastFacts!.CanonicalSeed;
        var workspace = Field<MapWorkspace>(page, "_mapWorkspace");
        var plans = Field<Dictionary<int, MapRouteCommitment>>(page, "_overviewRoutes");
        var receipt = saved.MapRouteWitnesses.Single(witness => witness.Act == 1);
        var sourceFacts = page.LastFacts;
        var source = Field<SeedLibraryResultProvenance>(page, "_resultOrigin");
        var key = new RouteBookKey(seed, request.Ascension, request.PlayersCount, "");
        var notebook = MapRouteNotebook.Local();

        VerticalMapView Surface() => Find<VerticalMapView>(page, "Act1OverviewMap");
        Task WaitForMap() => until(() => page.FindChild("Act1OverviewMap", true, false) is VerticalMapView surface &&
            surface.IsVisibleInTree() && surface.Size.X > 0 && Field<MapPrediction?>(surface, "_map") is not null,
            "editable first Act map is visible and bound");

        await WaitForMap();
        var map = Field<MapPrediction>(Surface(), "_map");
        var witnessMap = MapRouteWitnessProjection.CreateMap(seed, 1, request.Ascension, request.PlayersCount,
            request.Authority.VersionResolution.SemanticProfileId, CancellationToken.None);
        var c = MapRouteWitnessProjection.Read(receipt, seed, witnessMap);
        check(map.Act.Entry == "UNDERDOCKS" && witnessMap.Act.Entry == "OVERGROWTH",
            "ordinary result uses Overgrowth as the witness reference and Underdocks for planning");

        var routes = new MapRouteSet(map);
        var combinations = new MapRouteSet.EliteRestRoutes(routes);
        var other = combinations.Cells.Keys.OrderByDescending(cell => cell.Elites).ThenBy(cell => cell.Rests)
            .Select(cell => (Cell: cell, Path: combinations.At(cell, 0)))
            .First(choice => !choice.Path.SequenceEqual(c));
        var b = other.Path;
        int cVisits = OrdinaryUnknownRoomPredictor.CountVisits(new(map, c));
        var a = Enumerable.Range(0, (int)BigInteger.Min(routes.Count, 200)).Select(rank => routes.At(rank))
            .First(path => !path.SequenceEqual(b) &&
                OrdinaryUnknownRoomPredictor.CountVisits(new(map, path)) != cVisits);
        check(routes.IsLegal(a) && routes.IsLegal(b) && routes.IsLegal(c),
            "the three distinct paths are reachable on the ordinary first Act map");

        bool Highlighted(IReadOnlyList<MapPosition> path, bool committed) =>
            Field<MapPosition[]>(Surface(), "_highlight").SequenceEqual(path) && Field<bool>(Surface(), "_committed") == committed;
        bool PanelOpen() => Find<Control>(page, "MapCombinationPanel").Visible;
        bool Stored(IReadOnlyList<MapPosition> path) => plans.TryGetValue(1, out var plan) && plan.Coordinates.SequenceEqual(path) &&
            notebook.Read(key).Drawn.TryGetValue("1", out var written) && written.SequenceEqual(path);
        bool OriginalEvidence()
        {
            var current = Field<SeedLibraryResultProvenance>(page, "_resultOrigin");
            var result = store.DisplayResults.Single();
            return ReferenceEquals(sourceFacts, page.LastFacts) && current.ValidationDisposition == source.ValidationDisposition &&
                current.MapRouteWitnesses.SequenceEqual(source.MapRouteWitnesses) &&
                result.EffectiveValidationDisposition == saved.EffectiveValidationDisposition &&
                result.MapRouteWitnesses.SequenceEqual(saved.MapRouteWitnesses);
        }

        async Task PreviewB()
        {
            await click(Action("MapRouteCombinations"));
            await click(Action($"MapPair{other.Cell.Elites}x{other.Cell.Rests}"));
            check(PanelOpen() && Highlighted(b, committed: false), "the real combination controls preview B");
        }
        async Task OpenC()
        {
            await click(Action("OpenMapWitness1"));
            await until(() => workspace.IsVisibleInTree() && workspace.PreviewRoute is { } preview && preview.SequenceEqual(c),
                "the witness panel shows the original path C");
            check(!PanelOpen() && OriginalEvidence(), "opening the witness dismisses the combination and keeps the original result");
        }
        async Task AdoptC()
        {
            await click(Find<Button>(workspace, "AdoptMapWitness"));
            await until(() => !workspace.Visible, "adoption returns to the editable map");
            await WaitForMap();
            check(!PanelOpen() && Highlighted(c, committed: true) && Stored(c) && OriginalEvidence(),
                "adoption shows C and only C is written to the route notebook");
        }
        async Task UndoToA()
        {
            await click(Action("UndoMapRoute"));
            check(!PanelOpen() && Highlighted(a, committed: true) && Stored(a) && OriginalEvidence() && UndoDisabled(),
                "ordinary undo restores the original A on the map and in the notebook");
        }

        var shape = RouteBook.MapShape(map);
        bool UndoDisabled() => Action("UndoMapRoute").Disabled;
        string? SavedShape() => notebook.Read(key).MapShapes.GetValueOrDefault("1");

        check(Highlighted(c, committed: true) && Stored(c) && SavedShape() is null && UndoDisabled(),
            "a legal legacy C opens without certifying its graph or inventing undo");
        await OpenC();
        check(SavedShape() is null, "previewing C does not certify the legacy drawing");
        await AdoptC();
        GD.Print($"MAP_WITNESS_LEGACY seed={seed} points={c.Length} shape={SavedShape() ?? "absent"} expected={shape} undoDisabled={UndoDisabled()}");
        check(SavedShape() == shape && UndoDisabled(),
            "explicitly adopting the same C saves the verified planning graph without an undo step");

        var surface = Surface();
        var points = a.Select(point => surface.StrokePosition(new(point.Column, point.Row))).ToArray();
        var transform = surface.GetGlobalTransformWithCanvas();
        // Dispatch the same right-drag handlers without touching the system pointer.
        surface._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = points[0] });
        foreach (var point in points.Skip(1))
            surface._Input(new InputEventMouseMotion { ButtonMask = MouseButtonMask.Right, Position = transform * point });
        surface._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = transform * points[^1] });
        check(Highlighted(a, committed: true) && Stored(a), "right drag creates the initial editable path A");

        await PreviewB();
        check(Stored(a), "preview B keeps A committed");
        await OpenC();
        check(Stored(a), "opening C from B keeps A committed");
        await AdoptC();
        await OpenC();
        await AdoptC();
        check(SavedShape() == shape, "repeating C keeps the verified graph and the previous undo target");
        await UndoToA();

        await OpenC();
        await AdoptC();
        await PreviewB();
        check(Stored(c), "preview B keeps adopted C committed");
        await click(Action("CloseMapCombinations"));
        check(!PanelOpen() && Highlighted(c, committed: true) && Stored(c) && OriginalEvidence(),
            "closing B restores the visible C and keeps C in the notebook");
        await UndoToA();

        await PreviewB();
        await click(Action("UseMapCombination"));
        check(!PanelOpen() && Highlighted(b, committed: true) && Stored(b) && OriginalEvidence(),
            "explicitly adopting the combination commits B");
        check(notebook.Edit(key, book => book.MapShapes.Remove("1")), "remove the saved fingerprint while keeping B");
        await PreviewB();
        check(Stored(b) && SavedShape() is null, "previewing the same B does not certify it");
        await click(Action("UseMapCombination"));
        check(Highlighted(b, committed: true) && Stored(b) && SavedShape() == shape,
            "explicitly adopting the same B saves the current graph");
        await UndoToA();
        await OpenC();
        await click(Find<Button>(workspace, "BackToPrediction"));
        check(!workspace.Visible && Highlighted(a, committed: true) && Stored(a) && OriginalEvidence(),
            "a final visit to the original C witness leaves the restored A visible");

        File.WriteAllText(Path.Combine(output, "map-witness-combinations.json"), JsonSerializer.Serialize(new
        {
            Game = runtime.Detection.NormalizedVersion,
            Seed = seed,
            Ascension = request.Ascension,
            PlanningAct = map.Act.Entry,
            WitnessAct = witnessMap.Act.Entry,
            A = a,
            PreviewAndAdoptedB = b,
            AdoptedC = c,
            Combination = new { other.Cell.Elites, other.Cell.Rests },
            OriginalReceipt = receipt,
            Shape = shape,
            Passed = new[] { "legacy-C-adoptC-noUndo", "A-previewB-adoptC-twice-undoA", "C-previewB-closeToC-undoA", "A-adoptB-twice-undoA-and-inspect-original-C" }
        }, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print("MAP_WITNESS_COMBINATIONS_PASS seed=" + seed + ";planning=" + map.Act + ";three-distinct-routes=true;sequences=4");
    }
}
