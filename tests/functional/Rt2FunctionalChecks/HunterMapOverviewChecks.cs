using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class HunterMapOverviewChecks
{
    public static async Task<int> RunAsync()
    {
        const string version = "0.115.0", seed = "4CP88N3L2EHD";
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("HunterMapOverview", version);
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        foreach (var section in new[] { RecordDisplayPage.Results, RecordDisplayPage.History, RecordDisplayPage.Favorites })
            store.SetDisplayRange(section, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        int checks = 0;
        void Check(bool ok, string detail)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("HunterMapOverview: " + detail);
        }
        static T Field<T>(object obj, string name) => (T)AccessTools.Field(obj.GetType(), name).GetValue(obj)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Press(string name) => Named<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        async Task Settle()
        {
            for (int frame = 0; frame < 8; frame++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        AnalysisPage page = null!;
        var hunter = new CustomRunSearchConfig("Standard", [new("VINTAGE"), new("BIG_GAME_HUNTER")]);
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Silent, 0, SearchQuery.Empty with
        {
            CustomRun = hunter,
            StandardMapRoutes = [new(1, [new([StandardMapRoomType.Elite])])]
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
            Environment = SeedSearchEnvironment.Compatible, UseFullUnlocks = true
        };
        SearchResultAction Row(WorkbenchSearchDraft request, string input = seed)
        {
            var compiled = request.Compile(runtime, out _);
            var search = SearchPreparationCompiler.Compile(compiled, new(input, 1, 1, 1));
            var plan = search.Plan ?? throw new InvalidOperationException(search.Issue);
            var hit = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, input)).ToCandidate(plan, input);
            Check(hit.ValidationDisposition == SearchDisposition.Match, input + " Exact " + hit.ValidationDisposition);
            var prepared = store.PrepareSearchStart(request, plan, SeedLibraryContextCapture.ForSearch(request, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(hit, plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            return store.ResultAction(store.DisplayResults.Single(r => r.Seed == input));
        }
        async Task Open(SearchResultAction row)
        {
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [row]);
            await Settle();
        }
        async Task Library(SeedLibraryCanvas.LibrarySection section, string id)
        {
            Field<Button>(shell, "_seeds").EmitSignal(BaseButton.SignalName.Pressed);
            var canvas = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            canvas.ShowSection(section);
            await Settle();
            for (int i = 0; i < 80 && !canvas.IsPresentationReady; i++) await Settle();
            canvas.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("entry_id").AsString() == id).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            for (int i = 0; i < 80 && !canvas.IsPresentationReady; i++) await Settle();
        }
        async Task<MapPrediction> Displayed(VerticalMapView view)
        {
            for (int i = 0; i < 80 && Field<MapPrediction?>(view, "_map") is null; i++) await Settle();
            Check(view.IsVisibleInTree() && view.GetParent() is PanelContainer, "visible fixed map panel " + view.Name);
            return Field<MapPrediction?>(view, "_map") ?? throw new Exception("No map " + view.Name);
        }
        async Task<MapPrediction> Overview(int act, bool bigGame, bool startedWithNeow = true)
        {
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(act - 1).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var map = await Displayed(Named<VerticalMapView>($"Act{act}OverviewMap"));
            var request = page.LastRequest!;
            var expected = MapRouteWitnessProjection.CreateMap(page.LastFacts!.CanonicalSeed, act, request.Ascension,
                request.PlayersCount, request.Authority.VersionResolution.SemanticProfileId, default, bigGame)
                .WithStartingRoom(startedWithNeow);
            var comparable = map;
            if (act == 3 && request.Ascension >= 10)
            {
                // Witnesses stop at the first boss. The overview keeps the actual second boss.
                var bosses = map.Points.Where(p => p.Type == MapPointType.Boss).OrderBy(p => p.Position.Row).ToArray();
                Check(bosses.Length == 2 && bosses[0].Children.SequenceEqual([bosses[1].Position]), "A10 second boss");
                comparable = map with { Points = map.Points.Where(p => p != bosses[1])
                    .Select(p => p == bosses[0] ? p with { Children = [] } : p).ToArray() };
            }
            Check(Graph(comparable) == Graph(expected), $"Act {act} matches Exact, hunter={bigGame}");
            Check(Named<HBoxContainer>("PredictorMapHeader").GetChild<Label>(0).Text.Contains("Big Game Hunter") == bigGame,
                "map title");
            var button = Named<Button>("MapMaximumElite");
            Check(((Label)button.FindChild("MaximumValue", true, false)).Text == new MapRouteSet(expected, MapPointType.Elite).Value.ToString(),
                "elite maximum uses the displayed graph");
            return map;
        }
        async Task VerifyWitness(string origin, bool bigGame = true, bool flight = false)
        {
            var map = await Overview(1, bigGame);
            var button = Named<Button>("OpenMapWitness1");
            Check(button.IsVisibleInTree() && !button.Disabled, origin + " witness available");
            Press("OpenMapWitness1");
            await Settle();
            var workspace = Named<MapWorkspace>("MapWorkspace");
            var graph = await Displayed(Field<VerticalMapView>(workspace, "_map"));
            Check(Graph(map) == Graph(graph) && workspace.PreviewRoute is { Count: > 0 } path &&
                new MapRouteSet(map, freeTravel: flight).IsLegal(path), origin + " same map and valid witness");
            if (flight) Check(!new MapRouteSet(map).IsLegal(workspace.PreviewRoute!), "witness requires Flight");
            Press("BackToPrediction");
            await Settle();
            Check(Named<VerticalMapView>("Act1OverviewMap").IsVisibleInTree(), origin + " return to overview");
        }
        try
        {
            var vanillaHunter = draft with { Environment = SeedSearchEnvironment.Ordinary };
            vanillaHunter.Compile(runtime, out var fullAuthority);
            Check(fullAuthority.IsVanilla && fullAuthority.SupportEvidence.Unlock.RevealedEpochs.Contains("DREAD_EPOCH") &&
                fullAuthority.EffectAuthority?.OtherCharacterPools?.Any(p => p.CharacterKey.Entry == "FOOL") == true,
                "0.115 hunter compiles with vanilla Dread progress and the Fool card pool");
            Check(hunter.PausesCombatRewardFilters, "Big Game Hunter combat filters stay paused");
            var nativePoint = ResourceLoader.Load<PackedScene>("res://scenes/ui/normal_map_point.tscn");
            var borrowed = nativePoint.GetState();
            using (var white = VerticalMapView.CreateIconMaterial(Colors.White))
            using (var black = VerticalMapView.CreateIconMaterial(Colors.Black))
                Check(GodotObject.IsInstanceValid(borrowed) && ReferenceEquals(borrowed, nativePoint.GetState()) &&
                    white.GetShaderParameter("map_color").AsColor() == Colors.White.Lerp(Colors.Gray, .5f) &&
                    black.GetShaderParameter("map_color").AsColor() == Colors.Black.Lerp(Colors.Gray, .5f),
                    "reading one map must not dispose the shared scene state or recolor a second map");
            var shared = vanillaHunter with { Query = draft.Query with
                { CustomRun = new("Standard", [new("VINTAGE"), new("CHARACTER_CARDS", "DEFECT"), new("BIG_GAME_HUNTER")]) } };
            var code = SearchPresetShare.Encode(new QueryHistoryEntry { Id = "hunter", Draft = shared }.AsPreset("Hunter"));
            var decoded = SearchPresetShare.Decode(code).Workbench!;
            Check(decoded.Query.CustomRun!.Modifiers.SequenceEqual(shared.Query.CustomRun!.Modifiers),
                "sharing preserves modifier order and the named character");
            var row = Row(vanillaHunter);
            var frame = Field<QueryWorkbenchFrame>(shell, "_references");
            frame.ShowCurrentSessionResults();
            await Settle();
            var hitRow = frame.FindChildren("*", "Label", owned: false).Cast<Label>()
                .Single(l => l.Name == "ResultSeed" && (l.Text == seed || l.Text.StartsWith(seed + " · "))).GetParent();
            hitRow.GetChildren().OfType<Button>().Single(b => b.Text == JsonUiTextProvider.CreateUi13("en").Get("integration.analyze"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            page = Field<AnalysisPage>(shell, "_predictor");
            page.EnableDistributionFixture = true;
            AccessTools.Method(typeof(AnalysisPage), "RenderWorkbench").Invoke(page, null);
            await Settle();
            await VerifyWitness("result");
            Check(page.UsesOrdinaryEnvironment && page.OpeningConfiguration!.Modifiers.SequenceEqual(hunter.Modifiers),
                "vanilla hunter keeps ordered rules");
            store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
            await Settle();
            await Overview(1, true);
            store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
            await Settle();
            await Overview(1, true);
            var selectedMap = Named<VerticalMapView>("Act1OverviewMap");
            var originalRooms = selectedMap.GetChildren().OfType<TextureRect>().Select(r => r.GetInstanceId()).ToArray();
            Press("MapMaximumElite");
            var chosen = Field<MapPosition[]>(selectedMap, "_highlight");
            var after = selectedMap.GetChildren().OfType<TextureRect>().ToArray();
            Check(originalRooms.Length > 0 && after.Select(r => r.GetInstanceId()).SequenceEqual(originalRooms) &&
                after.Count(r => r.Modulate.A == 1) == chosen.Length && after.Length > chosen.Length,
                "the same rooms show the chosen route without carrying over the previous emphasis");
            Check(chosen.Length > 0, "hunter route saved");
            Press("MapRouteCombinations");
            Named<Control>("MapCombinationPanel").FindChildren("MapPair*", "Button", owned: false)
                .OfType<Button>().Last().EmitSignal(BaseButton.SignalName.Pressed);
            Check(!Field<bool>(selectedMap, "_committed"), "preview before inspecting the witness");
            Press("OpenMapWitness1");
            await Settle();
            Press("BackToPrediction");
            await Settle();
            selectedMap = Named<VerticalMapView>("Act1OverviewMap");
            Check(!Named<Control>("MapCombinationPanel").Visible && Field<bool>(selectedMap, "_committed")
                && Field<MapPosition[]>(selectedMap, "_highlight").SequenceEqual(chosen),
                "a trip to the read-only witness discards only the combination preview");
            var library = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            var bookmark = library.Save(seed, row.Context!, "", association: row.Association,
                resultProvenance: row.Provenance, queryIntent: row.Draft);
            await Library(SeedLibraryCanvas.LibrarySection.History, row.HistoryId);
            var status = Named<Label>("HistorySeedStatus" + seed);
            for (int i = 0; i < 80 && status.Text.Contains("Checking"); i++) await Settle();
            Check(status.Text == "Matches now" && !status.Visible, "compact history validation " + status.Text);
            Named<HBoxContainer>("HistoryResultRow" + seed).GetChildren().OfType<Button>()
                .Single(b => b.Name == "AnalyzeHistorySeed" + seed && !b.Disabled).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            await VerifyWitness("history");
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == row.HistoryId);
            await Library(SeedLibraryCanvas.LibrarySection.Favorites, bookmark.Id);
            Press("PredictFavorite");
            await Settle();
            await VerifyWitness("favorite without source history");
            var ordinary = draft with { Query = draft.Query with { CustomRun = null }, Environment = SeedSearchEnvironment.Ordinary };
            await Open(Row(ordinary));
            await VerifyWitness("ordinary result", false);
            var standard = await Overview(1, false);
            Console.WriteLine($"STANDARD_SAMPLE seed={seed} act={standard.Act.Entry} elites={standard.Points.Count(p => p.Type == MapPointType.Elite)} max={new MapRouteSet(standard, MapPointType.Elite).Value}");
            Check(Field<MapPosition[]>(Named<VerticalMapView>("Act1OverviewMap"), "_highlight").Length == 0,
                "ordinary map does not inherit hunter planning");
            Press("MapMaximumUnknown");
            await Open(row);
            var firstMap = await Overview(1, true);
            Check(firstMap.Act.Entry == "UNDERDOCKS" && Graph(firstMap) != Graph(standard), "real first Act and changed graph");
            Check(Field<MapPosition[]>(Named<VerticalMapView>("Act1OverviewMap"), "_highlight").SequenceEqual(chosen),
                "ordinary edits preserve the custom route");
            Console.WriteLine($"HUNTER_SAMPLE seed={seed} act={firstMap.Act.Entry} elites={firstMap.Points.Count(p => p.Type == MapPointType.Elite)} max={new MapRouteSet(firstMap, MapPointType.Elite).Value}");
            Check(firstMap.Points.Count(p => p.Type == MapPointType.Elite) == 12 &&
                new MapRouteSet(firstMap, MapPointType.Elite).Value == 5 &&
                standard.Points.Count(p => p.Type == MapPointType.Elite) == 5 &&
                new MapRouteSet(standard, MapPointType.Elite).Value == 2, "hunter and unmodified native route counts");
            var second = await Overview(2, true);
            Named<CheckButton>("SpoilsMapToggle").ButtonPressed = true;
            await Settle();
            var spoils = await Displayed(Named<VerticalMapView>("Act2OverviewMap"));
            var plainSpoils = Beta111StandardMapGenerator.GenerateSpoilsMap(seed, second.Act, 0,
                semantics: page.LastRequest!.Authority.VersionResolution.SemanticProfileId);
            Check(Graph(second) != Graph(spoils) && Graph(plainSpoils) != Graph(spoils) &&
                Named<HBoxContainer>("PredictorMapHeader").GetChild<Label>(0).Text.Contains("Big Game Hunter"),
                "hunter retained on Spoils map");
            Named<CheckButton>("SpoilsMapToggle").ButtonPressed = false;
            await Overview(2, true);
            await Overview(3, true);
            var deadly = vanillaHunter with
            {
                Character = BaseGameModelKeys.Characters.Ironclad, Ascension = 10,
                Query = SearchQuery.Empty with
                {
                    CustomRun = new("Standard", [new("DEADLY_EVENTS")]),
                    MerchantRelicConditions = [new(2, 2, new("RELIC", "BOOK_OF_FIVE_RINGS")),
                        new(2, 2, new("RELIC", "CAPTAINS_WHEEL"))],
                    RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Ordered,
                        [null, new ModelKey("RELIC", "SCREAMING_FLAGON"), null])]
                }
            };
            await Open(Row(deadly, "000000000020"));
            Check(page.LastRequest!.Authority.WorldAuthority?.Beta109Generation?.RemovedOpeningBagRelics?
                .Any(key => key.Entry == "JUZU_BRACELET") == true,
                "Deadly Events removes Juzu Bracelet from the analysis relic bag");
            var shopRoot = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, "000000000020").RootHash;
            var stock = NormalMerchantRelicProjector.ProjectForSeat(shopRoot, page.LastRequest.Authority,
                page.LastFacts!.Relics!, 2, null).Merchants[1];
            Check(new[] { stock.Left.RelicKey?.Entry, stock.Middle.RelicKey?.Entry }.ToHashSet()
                .SetEquals(["BOOK_OF_FIVE_RINGS", "CAPTAINS_WHEEL"]) &&
                NormalMerchantRelicProjector.KnownExclusiveSlot(page.LastFacts.Relics, 2)?.Entry == "SCREAMING_FLAGON",
                "Deadly Events analysis reproduces all three slots of the second merchant");
            var flight = vanillaHunter with { Query = draft.Query with
            {
                CustomRun = new("Standard", [new("BIG_GAME_HUNTER"), new("FLIGHT")]),
                StandardMapRoutes = [new(1, [new([StandardMapRoomType.Elite]), new([StandardMapRoomType.Shop]), new([StandardMapRoomType.Elite])])]
            } };
            await Open(Row(flight, "000000000000"));
            await VerifyWitness("flight", flight: true);
            Check(Named<Label>("MapRouteStatus").Text.Contains("Maxima use printed paths"), "physical maximum explained");
            var flightMap = await Displayed(Named<VerticalMapView>("Act1OverviewMap"));
            Press("MapRouteCombinations");
            var printed = new MapRouteSet(flightMap).Count;
            Check(new MapRouteSet(flightMap, freeTravel: true).Count > printed &&
                Named<Control>("MapCombinationPanel").FindChildren("MapPair*", "Button", owned: false)
                    .OfType<Button>().Sum(b => int.Parse(b.Text)) == printed, "Flight does not multiply printed combinations");
            Press("CloseMapCombinations");
            var thirdAct = draft with { Query = SearchQuery.Empty with
            {
                CustomRun = new("Standard", [new("FLIGHT")]),
                StandardMaps = [new(3, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 4),
                    new(0, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 11, RouteObjective: true)],
                StandardMapRoutes = [new(3, [new([]), new([StandardMapRoomType.Elite]), new([])])]
            } };
            var savedRoute = Row(thirdAct);
            await Open(savedRoute with { Live = null });
            var third = await Displayed(Named<VerticalMapView>("Act3OverviewMap"));
            var comparison = Named<Label>("MapSearchScope");
            for (int i = 0; i < 80 && !comparison.Text.Contains("With Flight"); i++) await Settle();
            Check(comparison.Text.Contains("3 + 4 + 4 = 11") && comparison.Text.Contains("Floors in this Act 9") &&
                new MapRouteSet(third, MapPointType.Elite).Value == 2 &&
                new MapRouteSet(third, MapPointType.Elite, freeTravel: true).Value == 4,
                "Act 3 and all-Act Flight totals remain distinct from printed paths: " + comparison.Text);
            Press("OpenMapWitness3");
            await Settle();
            var preview = Named<MapWorkspace>("MapWorkspace");
            var previewMap = await Displayed(Field<VerticalMapView>(preview, "_map"));
            Check(preview.PreviewRoute is { Count: > 0 } full && new MapRouteSet(previewMap, freeTravel: true).IsLegal(full),
                "preserved empty groups around an active Elite restore the complete route");
            foreach (string bad in new[] { "[]", "[]|[]", "[]|[bad]", "[r8:c6]|[]|[r8:c6]" })
            {
                var invalid = savedRoute.Result.MapRouteWitnesses.Single() with { OutcomeId = bad };
                try
                {
                    MapRouteWitnessProjection.Read(invalid, seed, previewMap);
                    throw new InvalidOperationException("Accepted invalid groups " + bad);
                }
                catch (FormatException) { checks++; }
            }
            Press("BackToPrediction");
            await Settle();
            Check(Named<VerticalMapView>("Act3OverviewMap").IsVisibleInTree(), "return to the requested Act");
            var party = vanillaHunter with
            {
                Mode = WorldGameMode.Multiplayer, Ascension = 10,
                Players = [new(0, draft.Character, UnlockState.all.ToSerializable(), "AssumedFullyUnlocked"),
                    new(1, BaseGameModelKeys.Characters.Ironclad, UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")],
                Query = draft.Query with { Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty)] }
            };
            await Open(Row(party));
            await VerifyWitness("two players A10");
            Check(page.UsesOrdinaryEnvironment, "two player hunter uses the original source");
            await Overview(3, true);
            await Open(Row(ordinary with { Ascension = 10, Environment = SeedSearchEnvironment.Compatible }));
            await Overview(1, false);
            await Overview(3, false);
            // Printed paths, including the fixed last camp. The two displayed
            // maxima are incompatible on this seed. Inspecting either tied 4/2
            // route must not replace the plan or consume its undo.
            const string pairsSeed = "2HK5A62DC77P";
            await Open(Row(ordinary with { Ascension = 10 }, pairsSeed));
            await Overview(2, false);
            Named<CheckButton>("SpoilsMapToggle").ButtonPressed = true;
            await Settle();
            var pairsView = Named<VerticalMapView>("Act2OverviewMap");
            var pairsMap = await Displayed(pairsView);
            var bookKey = new RouteBookKey(pairsSeed, 10, 1, "");
            MapPosition[] Saved() => MapRouteNotebook.Local().Read(bookKey).Drawn["2/spoils"];
            MapPosition[] Highlight() => Field<MapPosition[]>(pairsView, "_highlight");
            Press("MapMaximumRestSite");
            var plan = Saved();
            Check(new MapRouteSet(pairsMap, MapPointType.RestSite).IsLegal(plan), "initial three-rest route");
            Press("MapRouteCombinations");
            Check(Named<Button>("MapPair4x2").Text == "2" && page.FindChild("MapPair4x3", true, false) is null,
                "only real elite/rest combinations can be chosen");
            Press("MapPair4x2");
            var first = Highlight();
            Press("NextMapCombination");
            var chosenPair = Highlight();
            await Settle();
            void CheckPairLayout(string language)
            {
                var scroll = Named<ScrollContainer>("PredictorMainScroll");
                var panel = Named<Control>("MapCombinationPanel");
                var action = Named<Button>("UseMapCombination");
                Check(panel.IsVisibleInTree() && action.IsVisibleInTree() && !scroll.GetHScrollBar().Visible &&
                      scroll.GetGlobalRect().Grow(1).Encloses(action.GetGlobalRect()) &&
                      panel.GetGlobalRect().End.X <= pairsView.GetGlobalRect().Position.X &&
                      Named<Label>("MapCombinationDetails").Text.Contains("1.56%") &&
                      Named<Label>("MapCombinationIndex").Text.Contains("2 / 2"),
                    language + " pair count, separate fork odds, and adoption fit beside the map");
                Console.WriteLine($"PAIR_LAYOUT {language} size={scene.Size} panel={panel.GetGlobalRect()} button={action.GetGlobalRect()}");
            }
            CheckPairLayout("en");
            async Task CheckChoices(string language)
            {
                var comparison = Named<Control>("MapChoiceComparison");
                Check(!comparison.Visible && comparison.GetChildCount() == 0, "comparison starts folded");
                Press("CompareMapChoices");
                await Settle();
                CheckPairLayout(language + "-expanded");
                string Value(string id) => Named<Label>(id).Text;
                Check(comparison.IsVisibleInTree() && Named<ScrollContainer>("PredictorMainScroll")
                    .GetGlobalRect().Grow(1).Encloses(comparison.GetGlobalRect()) &&
                    Value("MapRandomOdds") == "1.56%" && Value("MapEliteFirstOdds") == "9.38%" && Value("MapRestFirstOdds") == "0%" &&
                    Value("MapRandomMeanElite") == "1.96" && Value("MapRandomMeanRest") == "2.23" &&
                    Value("MapEliteFirstMeanElite") == "2.88" && Value("MapEliteFirstMeanRest") == "1.56" &&
                    Value("MapRestFirstMeanElite") == "1.42" && Value("MapRestFirstMeanRest") == "2.77",
                    language + " expected counts, exact zero and conditional weights");
                Check(Highlight().SequenceEqual(chosenPair) && Saved().SequenceEqual(plan) &&
                    !Named<Button>("UseMapCombination").Disabled, "zero for one rule never discards an available plan");
                Press("MapPair3x3");
                Check(Value("MapEliteFirstOdds") == "0%" && Value("MapRestFirstOdds") == "3.13%" &&
                    Value("MapRandomOdds") == "1.56%" && Named<Button>("MapPair3x3").Text == "2",
                    "comparison follows the pair while printed route counts stay fixed");
                Press("MapPair4x2");
                Press("NextMapCombination");
                Press("CompareMapChoices");
                Check(!comparison.Visible && Saved().SequenceEqual(plan) &&
                    Highlight().SequenceEqual(chosenPair), "collapsing keeps the preview without writing the plan");
            }
            await CheckChoices("en");
            var types = pairsMap.Points.ToDictionary(p => p.Position, p => p.Type);
            Check(!first.SequenceEqual(chosenPair) && !Field<bool>(pairsView, "_committed") &&
                new[] { first, chosenPair }.All(path => new MapRouteSet(pairsMap).IsLegal(path) &&
                    path.Count(p => types[p] == MapPointType.Elite) == 4 && path.Count(p => types[p] == MapPointType.RestSite) == 2)
                && Saved().SequenceEqual(plan), "both previews follow the map without saving");
            Press("CloseMapCombinations");
            Check(Highlight().SequenceEqual(plan) && Named<HBoxContainer>("MapRouteBrowser").Visible,
                "closing previews restores the previous maximum and its browser");
            Press("MapRouteCombinations");
            Press("MapPair4x2");
            Press("PreviousMapCombination");
            Press("CompareMapChoices");
            Press("UseMapCombination");
            Check(Saved().SequenceEqual(chosenPair) && Field<bool>(pairsView, "_committed"),
                "explicit adoption saves exactly the preview");
            await Overview(3, false);
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(1).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            pairsView = Named<VerticalMapView>("Act2OverviewMap");
            await Displayed(pairsView);
            Check(Highlight().SequenceEqual(chosenPair), "adoption survives act changes");
            Press("MapRouteCombinations");
            Press("MapPair4x2");
            Press("UndoMapRoute");
            Check(!Named<Control>("MapCombinationPanel").Visible && Highlight().SequenceEqual(plan) &&
                Saved().SequenceEqual(plan) && Named<HBoxContainer>("MapRouteBrowser").Visible,
                "undo during a preview returns to the original saved route and selection");
            Press("MapRouteCombinations");
            Press("MapPair4x2");
            Vector2 LocalPoint(MapPosition p) => pairsView.StrokePosition(new(p.Column, p.Row));
            var transform = pairsView.GetGlobalTransformWithCanvas();
            pairsView._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = LocalPoint(chosenPair[0]) });
            foreach (var point in chosenPair[1..^1])
                pairsView._Input(new InputEventMouseMotion { Position = transform * LocalPoint(point) });
            pairsView._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Position = transform * LocalPoint(chosenPair[^1]) });
            Check(!Named<Control>("MapCombinationPanel").Visible && Saved().SequenceEqual(chosenPair),
                "right-drawing over a preview saves the stroke, not the preview");
            Press("MapRouteCombinations");
            Press("MapPair4x2");
            Press("CloseMapCombinations");
            Check(Highlight().SequenceEqual(chosenPair) && Saved().SequenceEqual(chosenPair) && !Named<HBoxContainer>("MapRouteBrowser").Visible,
                "preview never replaces a hand-drawn plan");
            Press("UndoMapRoute");
            Check(Highlight().SequenceEqual(plan) && Saved().SequenceEqual(plan), "preview never consumes the stroke undo");
            scene.Size = new(1280, 720);
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("zh"),
                RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create("zh"));
            await Settle();
            pairsView = Named<VerticalMapView>("Act2OverviewMap");
            await Displayed(pairsView);
            Press("MapRouteCombinations");
            Press("MapPair4x2");
            Press("NextMapCombination");
            await Settle();
            CheckPairLayout("zh");
            await CheckChoices("zh");
            Check(Named<Button>("UseMapCombination").Text == "采用此路线", "localized pair action");
            scene.Size = new(1600, 900);
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"),
                RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create("en"));
            await Settle();
            Named<CheckButton>("SpoilsMapToggle").ButtonPressed = false;
            await Overview(2, false);
            await Open(row);
            await Overview(1, true);
            var native = RunState.CreateForTest([Player.CreateForNewRun<Silent>(UnlockState.all, 1)],
                modifiers: [ModelDb.Modifier<BigGameHunter>().ToMutable()], seed: seed);
            native.Map = new MegaCrit.Sts2.Core.Map.GoldenPathActMap(native);
            var observed = InRunMapSnapshot.Actual(native);
            var live = LiveRunPredictionPremises.Capture(native);
            page.SetLiveRunPredictionPremises(live with { GameMode = "Blitz" });
            await Overview(2, false);
            page.SetLiveRunPredictionPremises(live with { GameMode = "Custom" });
            await Overview(3, true);
            var reference = live with { Modifiers = live.Modifiers.Add(new(new("MODIFIER", "OTHER_MOD"), null)) };
            page.SetLiveRunPredictionPremises(reference with { StartedWithNeow = false });
            // Unrelated additional rules cannot erase the observed Hunter modifier.
            var monster = await Overview(1, true, startedWithNeow: false);
            Check(monster.Points.Single(p => p.Position.Row == 0).Type == MapPointType.Monster, "no Neow starts at Monster");
            page.SetLiveRunPredictionPremises(reference with { StartedWithNeow = true });
            var ancient = await Overview(1, true);
            Check(ancient.Points.Single(p => p.Position.Row == 0).Type == MapPointType.Ancient, "Neow invalidates starting room");
            page.SetLiveRunPredictionPremises(live);
            page.SyncLiveRoute(native);
            await Settle();
            Check(Graph(await Displayed(Named<VerticalMapView>("Act1OverviewMap"))) == Graph(observed) &&
                Named<HBoxContainer>("PredictorMapHeader").GetChild<Label>(0).Text.Contains("Run Map"), "seen map outranks generation");
            Press("MapRouteCombinations");
            Press("CompareMapChoices");
            Check(Named<Label>("MapRandomOdds").Text == "—" && Named<Label>("MapEliteFirstMeanElite").Text == "2" &&
                Named<Label>("MapRestFirstMeanRest").Text == "4", "means do not need a selected pair");
            Press("MapPair2x4");
            Check(Named<Button>("MapPair2x4").Text == "1" && Named<Button>("NextMapCombination").Disabled &&
                Named<Button>("PreviousMapCombination").Disabled &&
                Named<Label>("MapEliteFirstOdds").Text == "100%" && Named<Label>("MapRestFirstOdds").Text == "100%" &&
                Named<Label>("MapCombinationDetails").Text.Contains("100%"), "actual Golden Path has one printed route including the final rest");
            await Overview(2, true);
            page.SetLiveRunPredictionPremises(null);
            await Overview(1, true);
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
        Console.WriteLine($"HUNTER_MAP_OVERVIEW_PASS checks={checks} game={version}");
        return 0;
    }

    private static string Graph(MapPrediction map) => string.Join("|", map.Points.OrderBy(p => p.Position.Row)
        .ThenBy(p => p.Position.Column).Select(p => $"{p.Position},{p.Type},{p.CanBeModified}>" +
            string.Join(",", p.Children.OrderBy(c => c.Row).ThenBy(c => c.Column))));
}
