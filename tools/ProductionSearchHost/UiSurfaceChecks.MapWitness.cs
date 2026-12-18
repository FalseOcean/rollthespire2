using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using GoldenPathActMap = MegaCrit.Sts2.Core.Map.GoldenPathActMap;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task RunMapWitnessChecksAsync(Node root, string output, ModRuntimeSnapshot runtime)
    {
        var args = OS.GetCmdlineUserArgs();
        int packFlag = Array.IndexOf(args, "--game-pck");
        if (packFlag >= 0)
        {
            var release = Path.Combine(Path.GetDirectoryName(args[packFlag + 1])!, "release_info.json");
            var detection = GameVersionDetector.DetectFromCandidates([release]);
            if (!detection.IsExact) throw new InvalidOperationException("MAP_WITNESS missing version for " + release);
            runtime = runtime with { Detection = detection, Profile = RuntimeProfileRegistry.Select(detection) };
        }
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        T Field<T>(object value, string name) => (T)value.GetType().GetField(name, flags)!.GetValue(value)!;
        void Set(object value, string name, object data) => value.GetType().GetField(name, flags)!.SetValue(value, data);
        void Call(object value, string name, params object?[] args) => value.GetType().GetMethod(name, flags)!.Invoke(value, args);
        int checks = 0;
        void Check(bool ok, string why) { checks++; if (!ok) throw new InvalidOperationException("MAP_WITNESS " + why); }
        async Task Frames(int count = 3)
        { for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Until(Func<bool> ready, string why)
        {
            for (int i = 0; i < 1200 && !ready(); i++) await Frames(1);
            Check(ready(), why);
        }
        async Task Click(Control control)
        {
            if (DisplayServer.GetName() == "headless" && control is BaseButton button)
            {
                Check(button.IsVisibleInTree() && !button.Disabled, "witness action is visible and enabled: " + button.Name);
                button.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames();
                return;
            }
            Check(control.IsVisibleInTree(), "native action visible " + control.Name);
            var position = control.GetGlobalRect().GetCenter();
            Input.ParseInputEvent(new InputEventMouseMotion { Position = position, GlobalPosition = position });
            Input.FlushBufferedEvents(); await Frames(1);
            Input.ParseInputEvent(new InputEventMouseButton { Position = position, GlobalPosition = position,
                ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left });
            Input.FlushBufferedEvents(); await Frames(1);
            Input.ParseInputEvent(new InputEventMouseButton { Position = position, GlobalPosition = position,
                ButtonIndex = MouseButton.Left, Pressed = false });
            Input.FlushBufferedEvents(); await Frames();
        }
        async Task Screenshot(string file)
        {
            if (DisplayServer.GetName() == "headless") return;
            await Frames();
            RenderingServer.ForceDraw();
            root.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(output, file));
        }
        IEnumerable<Node> Nodes(Node value)
        { yield return value; foreach (Node child in value.GetChildren()) foreach (Node descendant in Nodes(child)) yield return descendant; }
        // This scenario needs ordinary editable maps as well as the independent
        // witness view. An empty new-profile mock has no complete event-pool Act
        // rows, so establish a declared vanilla account before capturing any
        // original search authority/context. No predicted rows/maps are injected.
        var save = MegaCrit.Sts2.Core.Saves.SaveManager.Instance;
        var originalProgress = save.Progress;
        var fixtureProgress = originalProgress.ToSerializable();
        fixtureProgress.CharStats = [IroncladWithOneLoss()];
        fixtureProgress.Epochs = MegaCrit.Sts2.Core.Timeline.EpochModel.AllEpochIds.Select(id =>
            new MegaCrit.Sts2.Core.Saves.SerializableEpoch(id, MegaCrit.Sts2.Core.Saves.EpochState.Revealed)).ToList();
        fixtureProgress.DiscoveredActs = new[] { "OVERGROWTH", "UNDERDOCKS", "HIVE", "GLORY" }
            .Select(entry => new MegaCrit.Sts2.Core.Models.ModelId("ACT", entry)).ToList();
        var progressValidation = new MegaCrit.Sts2.Core.Saves.Validation.DeserializationContext();
        save.Progress = MegaCrit.Sts2.Core.Saves.ProgressState.FromSerializable(fixtureProgress, progressValidation);
        Check(!progressValidation.HasFatal && save.GenerateUnlockStateFromProgress().NumberOfRuns == 1, "declared vanilla progression captures one normal run");
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        var host = new Control { Size = new(1600, 900) }; root.AddChild(host);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, Path.Combine(output, "map-witness-state", Guid.NewGuid().ToString("N")));
        host.AddChild(shell);
        try
        {
            shell.Open(); await AwaitPageReady(root, shell); await Frames();
            await Frames();
            var frame = Field<QueryWorkbenchFrame>(shell, "_references");
            var store = Field<SearchWorkspace>(shell, "_persistence");
            const string seed = "000000000000";
            StandardMapRoomType[] RoomsFor(int act)
            {
                var generated = Beta111StandardMapGenerator.GenerateStandardMap(seed,
                    StandardMapFamily.Context(act, 1, RuntimeProfileRegistry.Resolve(runtime.Detection).SemanticProfileId));
                var path = new List<MapNode>();
                for (var node = generated.Start; ; node = node.Children.First())
                { path.Add(node); if (node == generated.Boss) break; }
                return path.Where(node => node.CanBeModified && node.PointType is MapPointType.Monster or MapPointType.Elite or
                    MapPointType.RestSite or MapPointType.Shop or MapPointType.Unknown).Take(3)
                    .Select(node => Enum.Parse<StandardMapRoomType>(node.PointType.ToString())).ToArray();
            }
            var initial = frame.CaptureDraft();
            var environment = OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out _)
                ? SeedSearchEnvironment.Ordinary : SeedSearchEnvironment.Compatible;
            var draft = new WorkbenchSearchDraft(initial.Character, 1, SearchQuery.Empty with
                { StandardMapRoutes = [new(1, [new(RoomsFor(1))]), new(2, [new(RoomsFor(2))])] }, initial.AncientPremises)
                { Environment = environment };
            async Task<SearchCandidate> ScanOne(PreparedSearch request)
            {
                var execution = FamilyPlanner.InOrder(
                    [StandardMapFamily.Prepare(request.Model, FilterExecutionPreferences.From(request.RunOptions))]);
                var eta = FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution);
                await using var session = new ProductionSearchSession(request, execution, eta, 1, 4, null, "");
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
                if (!session.TryReadCandidate(out var hit) || hit is null)
                    throw new InvalidOperationException("MAP_WITNESS production scan gave no candidate: " + session.GetProgress().State);
                session.AcknowledgeCandidate(hit.Seed);
                Check(hit.ValidationDisposition == SearchDisposition.Match && hit.Seed == seed,
                    "one-seed production CPU scan publishes the true Exact match");
                return hit;
            }
            var compiled = draft.Compile(runtime, out _);
            var plan = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1)).Plan!;
            var exact = ProductionExactSearchEvaluator.Evaluate(plan.Model, TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed));
            File.WriteAllText(Path.Combine(output, "map-witness-source-exact.json"), JsonSerializer.Serialize(new
            {
                seed, draft.Environment, draft.Character, draft.Ascension, Query = draft.Query, exact.Evaluation, exact.FailureCode,
                HasFacts = exact.Facts is not null, HasRequest = exact.Request is not null
            }, new JsonSerializerOptions { WriteIndented = true }));
            // Canonical map-only Exact owns the Match and route receipt directly;
            // it need not invoke Predictor or populate its optional Request/Facts.
            Check(exact.IsMatch, "bounded Production Exact fixture matches;disposition=" + exact.Evaluation.Disposition + ";failure=" + exact.FailureCode);
            var candidate = await ScanOne(plan);
            var prepared = store.PrepareSearchStart(draft, plan, SeedLibraryContextCapture.ForSearch(draft, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(candidate, compiled.SemanticFingerprint);
            var result = store.DisplayResults.Single();
            Check(result.MapRouteWitnesses.Select(row => row.Act).Order().SequenceEqual([1, 2]), "production result retains both Exact map receipts");
            var receipt = result.MapRouteWitnesses.Single(row => row.Act == 1);
            var second = result.MapRouteWitnesses.Single(row => row.Act == 2);
            var json = SeedLibraryStore.CreateJsonOptions();
            var saved = JsonSerializer.Deserialize<PersistedSearchResult>(JsonSerializer.Serialize(result, json), json)!;
            Check(saved.MapRouteWitnesses.SequenceEqual(result.MapRouteWitnesses), "persisted result retains both raw Act/RouteId/OutcomeId receipts");
            Check(JsonSerializer.Deserialize<PersistedSearchResult>("{\"Seed\":\"000000000000\"}", json)!.MapRouteWitnesses.Count == 0,
                "legacy results retain absent-witness state");
            // Deliberately change today's editor before invoking the original result action.
            frame.RestoreDraft(draft with { Query = SearchQuery.Empty with { StandardMapRoutes =
                [new(2, [new([StandardMapRoomType.Shop])])] } }, render: false);
            Set(frame, "_showResults", true); Call(frame, "RenderResults"); Call(frame, "LockForRun", false); await Frames();
            var analyze = Nodes(frame).OfType<Button>().Single(button => button.Text == JsonUiTextProvider.CreateUi13(store.Preferences.LanguageOverride).Get("integration.analyze"));
            if (args.Contains("--map-witness-combinations-only"))
            {
                // Restore a pre-fingerprint drawing from disk on the first visit to Analysis.
                var graph = MapRouteWitnessProjection.CreateMap(seed, 1, draft.Ascension, 1,
                    RuntimeProfileRegistry.Resolve(runtime.Detection).SemanticProfileId, CancellationToken.None);
                Check(MapRouteNotebook.Local().Edit(new RouteBookKey(seed, draft.Ascension, 1, ""), book =>
                {
                    book.Drawn["1"] = MapRouteWitnessProjection.Read(receipt, seed, graph);
                    book.MapShapes.Remove("1");
                }), "legacy route C is saved without a map fingerprint before opening Analysis");
            }
            await Click(analyze); await AwaitPageReady(root, shell);
            var page = Field<AnalysisPage>(shell, "_predictor");
            if (args.Contains("--map-witness-combinations-only"))
            {
                page.EnableDistributionFixture = true;
                Call(page, "RenderWorkbench");
                await Frames();
                await CheckMapWitnessCombinationsAsync(page, runtime, store, saved, output, Click, Until, Check);
                return;
            }
            var controller = Field<AnalysisPageController>(shell, "_predictorController");
            await Until(() => page.LastFacts?.CanonicalSeed == seed, "original result opens Analysis");
            var open = (Button)page.FindChild("OpenMapWitness1", true, false);
            Check(!open.Disabled, "original Act 1 receipt remains available after editor changed to Act 2");
            var tabs = Field<List<Button>>(page, "_wbTabs");
            await Click(tabs[2]);
            Check(!((Control)page.FindChild("MapWitnessEntry3", true, false)).Visible &&
                ((Label)page.FindChild("MapWitnessStatus3", true, false)).Text.Length == 0,
                "browsing an Act absent from the archived request does not generate a stale witness");
            await Screenshot("map-witness-other-act.png");
            await Click(tabs[0]);
            open = (Button)page.FindChild("OpenMapWitness1", true, false);
            Check(!open.Disabled, "returning to the receipt's Act retains its valid entry");
            await Click(open);
            var workspace = Field<MapWorkspace>(page, "_mapWorkspace");
            await Until(() => workspace.IsWitnessPreview || Field<bool>(workspace, "_witnessFailed"), "witness opens directly from original result");
            Check(workspace.IsWitnessPreview, "witness entry has no ordinary-overview prerequisite");
            workspace.Close(); await Frames();
            var overviewRoutes = Field<Dictionary<int, MapRouteCommitment>>(page, "_overviewRoutes");
            var eventDomain = Field<RolltheSpire2.Presentation.Ui1.SeedAnalysisViewModel>(page, "_viewModel").EventPoolSequenceDomain;
            Check(eventDomain.Items.Any(item => item.Act == 1), "declared account supplies ordinary Act map context;domain=" + eventDomain);
            await Until(() => page.FindChild("MapMaximumElite", true, false) is Button { Disabled: false }, "overview map ready");
            await Click((Button)page.FindChild("MapMaximumElite", true, false));
            var overviewCommitment = overviewRoutes[1];
            Check(overviewCommitment.Coordinates.Count > 0, "visible map selected the player's Act 1 route");
            await Click(open);
            await Until(() => workspace.IsWitnessPreview || Field<bool>(workspace, "_witnessFailed"), "receipt preview completed");
            Check(workspace.IsWitnessPreview, "Exact receipt previews without substitution");
            var displayedMap = Field<MapPrediction>(workspace, "_routeMap");
            Check(workspace.PreviewRoute!.SequenceEqual(MapRouteWitnessProjection.Read(receipt, seed, displayedMap)), "highlight is original full witness path");
            Check(displayedMap.Act.Entry == "OVERGROWTH" && displayedMap.Points.Count(point => point.Type == MapPointType.Boss) == 1,
                "witness graph uses Exact standard context");
            var variant = Beta111MapPredictor.Predict(seed, plan.Model.ProfileId, new("ACT", "UNDERDOCKS"), 0, plan.Model.Ascension, 1, true, default);
            bool variantRejected = false;
            try { MapRouteWitnessProjection.Read(receipt, seed, variant); }
            catch (InvalidOperationException exception) when (exception.Message == "MapWitness.NonStandardGraph") { variantRejected = true; }
            Check(variantRejected, "variant/extra-Boss graph cannot substitute for original Exact graph");
            Check(ReferenceEquals(overviewRoutes[1], overviewCommitment),
                "witness preview preserves the route selected in the seed-page overview");
            Check(Field<VerticalMapView>(workspace, "_map").ReadOnly, "the witness cannot author or commit a player route");
            foreach (string language in new[] { "zh", "en" })
            {
                store.SetLanguageOverride(language); Set(shell, "_languageCode", ""); Call(shell, "RefreshLanguage");
                workspace.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13(language));
                await Screenshot("map-witness-" + language + ".png");
                var localized = JsonUiTextProvider.CreatePredictorUi13(language);
                Check(Field<Label>(workspace, "_routeState").Text == localized.Get("ui1.map.witness.preview"),
                    "localized witness state " + language);
                var useRoute = (Button)workspace.FindChild("AdoptMapWitness", true, false);
                Check(useRoute.Visible && !useRoute.Disabled && useRoute.Text == localized.Get("ui1.map.witness.adopt") &&
                    !useRoute.Text.StartsWith("ui1.", StringComparison.Ordinal), "localized adoption action " + language);
            }
            var en = JsonUiTextProvider.CreatePredictorUi13("en");
            Button ActTab(int act) => (Button)workspace.FindChild("MapAct" + act, true, false);
            string WitnessStatus() => Field<Label>(workspace, "_routeState").Text;
            async Task SwitchTo(int act)
            {
                await Click(ActTab(act));
                await Until(() => Field<MapPrediction?>(workspace, "_routeMap")?.ActIndex == act - 1,
                    "selected Act reloads " + act);
            }
            bool Shows(PersistedMapRouteWitness expected) => workspace.IsWitnessPreview &&
                workspace.PreviewRoute!.SequenceEqual(MapRouteWitnessProjection.Read(expected, seed, Field<MapPrediction>(workspace, "_routeMap")));
            await SwitchTo(2);
            Check(Shows(second), "the tab displays the second Act's original receipt");
            await SwitchTo(3);
            Check(!workspace.IsWitnessPreview && WitnessStatus() == en.Get("ui1.map.witness.missing") &&
                !workspace.FindChild("AdoptMapWitness", true, false).Get("visible").AsBool(),
                "an absent Act has neither a receipt nor an adoption action");
            await SwitchTo(1);
            Check(Shows(receipt) && ReferenceEquals(overviewRoutes[1], overviewCommitment),
                "returning restores the original receipt and preserves the selected overview route");

            // Changing the actual source invalidates even a load that has just
            // been requested for the same seed and Act.
            ActTab(2).EmitSignal(Button.SignalName.Pressed);
            var one = SeedLibraryResultProvenance.From(saved, null) with { MapRouteWitnesses = [receipt], SourceQueryKey = "single-source" };
            page.SetSearchSource(one);
            await Frames();
            Check(!workspace.Visible && !workspace.IsWitnessPreview && Field<MapPrediction?>(workspace, "_routeMap") is null,
                "a late map result cannot republish after the saved source changes");
            await Click((Button)page.FindChild("OpenMapWitness1", true, false));
            await Until(() => Shows(receipt), "single-receipt source opens");
            await SwitchTo(2);
            Check(!workspace.IsWitnessPreview && WitnessStatus() == en.Get("ui1.map.witness.missing"),
                "single source says the other Act has no receipt");
            await SwitchTo(1);
            Check(Shows(receipt) && ReferenceEquals(overviewRoutes[1], overviewCommitment),
                "single source restores the receipt when returning");

            var conflicting = second with { OutcomeId = second.OutcomeId + "|[r1:c0]" };
            page.SetSearchSource(one with { MapRouteWitnesses = [receipt, receipt, second, conflicting] });
            await Click((Button)page.FindChild("OpenMapWitness1", true, false));
            await Until(() => Shows(receipt), "identical receipts remain one choice");
            await SwitchTo(2);
            Check(!workspace.IsWitnessPreview && WitnessStatus() == en.Get("ui1.map.witness.conflicting"),
                "different same-Act receipts stay conflicting and none is chosen");
            ActTab(1).EmitSignal(Button.SignalName.Pressed);
            ((Button)workspace.FindChild("BackToPrediction", true, false)).EmitSignal(Button.SignalName.Pressed);
            await Frames();
            Check(!workspace.Visible && !workspace.IsWitnessPreview && Field<MapPrediction?>(workspace, "_routeMap") is null,
                "closing the witness cancels the in-flight Act load");

            var malformed = receipt with { RouteId = "act-1:broken" };
            workspace.Close();
            page.SetSearchSource(SeedLibraryResultProvenance.From(saved, null) with { MapRouteWitnesses = [malformed, second] });
            await Frames();
            await Click((Button)page.FindChild("OpenMapWitness1", true, false));
            await Until(() => Field<bool>(workspace, "_witnessFailed"), "malformed receipt is explained on opening");
            Check(!workspace.IsWitnessPreview && WitnessStatus() == en.Get("ui1.map.witness.failed") &&
                RuntimeIssueLedger.Current.Snapshot().Any(issue => issue.Code == "MapWitnessPreviewFailed" &&
                    issue.CorrelationId == $"seed={seed};act=1" && issue.ExceptionDetail.Contains("MapWitness.CoordinateFormatInvalid", StringComparison.Ordinal)) &&
                malformed.RouteId == "act-1:broken" && ReferenceEquals(overviewRoutes[1], overviewCommitment), "parser failure preserves raw evidence/cause and commitment");
            await SwitchTo(2);
            Check(Shows(second) && !Field<bool>(workspace, "_witnessFailed"),
                "a bad coordinate in one Act leaves the other Act's receipt usable");
            workspace.Close();
            controller.OpenSavedSearchResult(saved); await Frames();
            open = (Button)page.FindChild("OpenMapWitness1", true, false);
            Check(!open.Disabled, "saved result reopens its own receipt/context");
            await Click(open); await Until(() => workspace.IsWitnessPreview, "saved result preview highlights");
            page.SetSeedText("000000000001", commit: true); controller.AnalyzeCurrentDraft(); await Frames();
            Check(!workspace.IsWitnessPreview && workspace.PreviewRoute is null, "seed/context replacement clears preview");
            page.SetSearchSource(SeedLibraryResultProvenance.From(saved, null) with { AppliesToCurrentContext = false });
            Check(((Button)page.FindChild("OpenMapWitness1", true, false)).Disabled &&
                ((Label)page.FindChild("MapWitnessStatus1", true, false)).Text.Contains(JsonUiTextProvider.CreatePredictorUi13("en").Get("ui1.map.witness.context")),
                "changed context exposes unavailable original witness");
            // Lack of observed merchant stock is independent of the generated map.
            var mixed = SearchCompiler.Compile(draft.Query with { RelicShopSequenceConditions = [new(1, CombatRewardSequenceOrderMode.Ordered, [new("RELIC", "CAULDRON")])] },
                compiled.Context with { Authority = compiled.Context.Authority.WithWorldAuthority(null) });
            var mixedModel = SearchPreparationCompiler.ForPlayer(plan.Model, mixed);
            var partial = ProductionExactSearchEvaluator.Evaluate(mixedModel, TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed));
            Check(partial.Evaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported,
                "missing merchant stock remains unresolved: " + partial.Evaluation.Disposition);
            var mixedPlan = SearchPreparationCompiler.Compile(mixed, new(seed, 1, 1, 1)).Plan!;
            var partialCandidate = partial.ToCandidate(mixedPlan, seed);
            var archivePath = Path.Combine(output, "partial-route-" + Guid.NewGuid().ToString("N"));
            var archive = new SearchWorkspace(archivePath, false);
            var originalDraft = draft with { Query = mixed.NormalizedQuery };
            archive.BindPreparedResultWorkspace(archive.PrepareSearchStart(originalDraft, mixedPlan, saved.Context));
            archive.AppendResult(partialCandidate, mixed.SemanticFingerprint);
            archive.FlushAll();
            var unknown = new SearchWorkspace(archivePath, false).RecentQueries.Single().Results.Single();
            Check(unknown.IsUnverified && unknown.ValidationIssue.Length > 0 && unknown.MapRouteWitnesses.SequenceEqual(saved.MapRouteWitnesses),
                "serialization preserves the unresolved cause and both independent paths");
            controller.OpenSavedSearchResult(unknown); await Frames();
            open = (Button)page.FindChild("OpenMapWitness1", true, false);
            Check(!open.Disabled, "unresolved seed opens its independently confirmed route");
            await Click(open); await Until(() => Shows(receipt), "partial result displays the original complete route");
            workspace.Close();
            var bookmarks = new SeedLibraryStore(archivePath, []);
            bookmarks.Save(seed, unknown.Context!, "", resultProvenance: SeedLibraryResultProvenance.From(unknown, null),
                queryIntent: originalDraft);
            controller.OpenSeedLibraryEntry(new SeedLibraryStore(archivePath, []).GetAll().Single()); await Frames();
            open = (Button)page.FindChild("OpenMapWitness1", true, false);
            await Click(open); await Until(() => Shows(receipt), "reloaded favorite opens the same partial route");
            workspace.Close();
            // An origin from ordinary/legacy results is not evidence that this
            // Act ever had a map receipt. Missing rows must remain absent even
            // after the retained origin becomes stale.
            var original = SeedLibraryResultProvenance.From(saved, null) with { SourceSeed = page.LastFacts!.CanonicalSeed };
            foreach (string language in new[] { "zh", "en" })
            {
                store.SetLanguageOverride(language); Set(shell, "_languageCode", ""); Call(shell, "RefreshLanguage");
                page.SetSearchSource(null);
                Check(!((Control)page.FindChild("MapWitnessEntry1", true, false)).Visible, "ordinary prediction has no witness entry " + language);
                page.SetSearchSource(original with { MapRouteWitnesses = [], AppliesToCurrentContext = false });
                var entry = (Control)page.FindChild("MapWitnessEntry1", true, false);
                Check(!entry.Visible && !((Label)page.FindChild("MapWitnessStatus1", true, false)).Visible &&
                    ((Label)page.FindChild("MapWitnessStatus1", true, false)).Text.Length == 0,
                    "missing legacy/ordinary witness never becomes a stale-context warning " + language);
                page.SetSearchSource(original with { MapRouteWitnesses = [receipt with { Act = 2 }], AppliesToCurrentContext = false });
                Check(!entry.Visible, "other Act's retained receipt creates no entry for this Act " + language);
                await Screenshot("map-witness-absent-" + language + ".png");
                page.SetSearchSource(original with { AppliesToCurrentContext = false });
                Check(entry.Visible && ((Button)page.FindChild("OpenMapWitness1", true, false)).Disabled &&
                    ((Label)page.FindChild("MapWitnessStatus1", true, false)).Text == JsonUiTextProvider.CreatePredictorUi13(language).Get("ui1.map.witness.context"),
                    "real stale witness remains visible and unavailable " + language);
                await Screenshot("map-witness-stale-" + language + ".png");
            }
            controller.OpenSavedSearchResult(saved);
            var bookKey = new RouteBookKey(seed, plan.Model.Ascension, 1, "");
            var notebook = MapRouteNotebook.Local();
            Button UseRoute() => (Button)workspace.FindChild("AdoptMapWitness", true, false);
            Button OpenWitness(int act) => (Button)page.FindChild("OpenMapWitness" + act, true, false);
            var maps = Field<Dictionary<int, Task<MapPrediction>>>(page, "_overviewMaps");

            bool NotebookPath(string key, IReadOnlyList<MapPosition> path) =>
                notebook.Read(bookKey).Drawn.TryGetValue(key, out var written) && written.SequenceEqual(path);

            await Frames();
            if (Field<int>(page, "_wbPage") != 0) await Click(tabs[0]);
            await Until(() => maps.TryGetValue(1, out var map) && map.IsCompletedSuccessfully, "first Act overview is loaded");
            var firstPlan = overviewRoutes.GetValueOrDefault(1)?.Coordinates;
            var firstOverview = maps[1].Result;
            var firstOverviewAct = firstOverview.Act.Entry;
            MapPrediction ReadNativeActMap(string id)
            {
                var act = ModelDb.GetById<ActModel>(new("ACT", id));
                var run = NativeGameFixture.CreateRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)], seed,
                    ascensionLevel: draft.Ascension, acts: [act]);
                var manager = RunManager.Instance;
                var state = typeof(RunManager).GetProperty("State", flags)!;
                var ascension = typeof(RunManager).GetProperty("AscensionManager", flags)!;
                var oldState = state.GetValue(manager);
                var oldAscension = ascension.GetValue(manager);
                try
                {
                    state.SetValue(manager, run);
                    ascension.SetValue(manager, NativeGameFixture.StandardAscension(draft.Ascension));
                    run.Map = run.Act.CreateMap(run, replaceTreasureWithElites: false);
                    return InRunMapSnapshot.Actual(run);
                }
                finally
                {
                    state.SetValue(manager, oldState);
                    ascension.SetValue(manager, oldAscension);
                }
            }

            static object DescribeGraph(MapPrediction map) => new
            {
                map.Seed, map.ActIndex, map.Columns,
                Points = map.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column).Select(p =>
                    new { p.Position, p.Type, p.CanBeModified, Children = p.Children.OrderBy(c => c.Row).ThenBy(c => c.Column) })
            };
            var nativeOvergrowth = ReadNativeActMap("OVERGROWTH");
            var nativeUnderdocks = ReadNativeActMap("UNDERDOCKS");
            string nativeGeometry = JsonSerializer.Serialize(DescribeGraph(nativeOvergrowth));
            var graphEvidence = new
            {
                Runtime = runtime.Detection.NormalizedVersion, draft.Ascension,
                SearchWitness = DescribeGraph(displayedMap), Analysis = DescribeGraph(firstOverview),
                NativeOvergrowth = DescribeGraph(nativeOvergrowth), NativeUnderdocks = DescribeGraph(nativeUnderdocks),
                NativeMapsEqual = nativeGeometry == JsonSerializer.Serialize(DescribeGraph(nativeUnderdocks)),
                AnalysisMatches = nativeGeometry == JsonSerializer.Serialize(DescribeGraph(firstOverview)),
                WitnessMatches = nativeGeometry == JsonSerializer.Serialize(DescribeGraph(displayedMap)),
                SourceAct = displayedMap.Act.Entry, TargetAct = firstOverviewAct
            };
            File.WriteAllText(Path.Combine(output, "act1-graph-parity.json"), JsonSerializer.Serialize(graphEvidence,
                new JsonSerializerOptions { WriteIndented = true }));
            Check(graphEvidence.NativeMapsEqual && graphEvidence.AnalysisMatches && graphEvidence.WitnessMatches,
                "standard first-Act map parity includes seed, index, dimensions, room types, endpoints and every edge");
            if (runtime.Detection.NormalizedVersion == "0.115.0")
                Check(environment == SeedSearchEnvironment.Ordinary && displayedMap.Act.Entry == "OVERGROWTH" &&
                    firstOverviewAct == "UNDERDOCKS", "ordinary search match uses Overgrowth while the same seed's Analysis Act is Underdocks");
            var firstFacts = page.LastFacts;
            await Click(OpenWitness(1));
            await Until(() => Shows(receipt), "the canonical first Act witness opens from the result");
            var firstWitnessPath = workspace.PreviewRoute!.ToArray();
            var beforeMismatch = notebook.Read(bookKey).MapShapes.GetValueOrDefault("1");
            var changedPoint = firstOverview.Points.First(point => !firstWitnessPath.Contains(point.Position));
            maps[1] = Task.FromResult(firstOverview with
            {
                Points = firstOverview.Points.Select(point => point == changedPoint
                    ? point with { Type = point.Type == MapPointType.Unknown ? MapPointType.Monster : MapPointType.Unknown }
                    : point).ToArray()
            });
            await Click(UseRoute());
            await Until(() => WitnessStatus() == en.Get("ui1.map.witness.different_map"),
                "a changed room outside the witness path still makes this a different graph");
            Check(Shows(receipt) && ReferenceEquals(overviewRoutes.GetValueOrDefault(1)?.Coordinates, firstPlan) &&
                notebook.Read(bookKey).MapShapes.GetValueOrDefault("1") == beforeMismatch,
                "rejecting a changed graph leaves the planning route and fingerprint alone");
            maps[1] = Task.FromResult(firstOverview);
            await Click(UseRoute());
            await Until(() => !workspace.Visible || !UseRoute().Disabled, "first Act adoption finishes");
            Check(!workspace.Visible && NotebookPath("1", firstWitnessPath), "matching first Act graphs permit adoption");
            Check(ReferenceEquals(page.LastFacts, firstFacts) && overviewRoutes[1].Map.Act.Entry == firstOverviewAct,
                "adopting coordinates retains the Analysis Act and its existing encounter and event facts");
            if (args.Contains("--analysis-route-in-run-ui"))
            {
                File.WriteAllText(Path.Combine(output, "analysis-route-source.json"), JsonSerializer.Serialize(new
                {
                    Passed = checks, seed, draft.Ascension, Witness = receipt, firstOverviewAct, firstWitnessPath,
                    SavedMapShape = notebook.Read(bookKey).MapShapes["1"],
                    GameVersion = runtime.Detection.NormalizedVersion
                }, new JsonSerializerOptions { WriteIndented = true }));
                return;
            }

            await Click(tabs[1]);
            await Until(() => maps.TryGetValue(2, out var map) && map.IsCompletedSuccessfully, "second Act overview is loaded");
            var secondGraph = maps[2].Result;
            var witnessPath = MapRouteWitnessProjection.Read(second, seed, secondGraph);
            var identicalGraph = new MapRouteSet(secondGraph);
            int witnessVisits = OrdinaryUnknownRoomPredictor.CountVisits(new(secondGraph, witnessPath));
            var priorPath = Enumerable.Range(0, (int)System.Numerics.BigInteger.Min(identicalGraph.Count, 100))
                .Select(rank => identicalGraph.At(rank))
                .First(path => OrdinaryUnknownRoomPredictor.CountVisits(new(secondGraph, path)) != witnessVisits);

            async Task DrawPriorRoute()
            {
                await Until(() => page.FindChild("Act2OverviewMap", true, false) is VerticalMapView map &&
                    map.Size.X > 0 && Field<MapPrediction?>(map, "_map") is not null, "the editable second Act map is ready");
                var surface = (VerticalMapView)page.FindChild("Act2OverviewMap", true, false);
                var local = priorPath.Select(point => surface.StrokePosition(new(point.Column, point.Row))).ToArray();
                var transform = surface.GetGlobalTransformWithCanvas();
                // Drive the same right-drag handlers without using the desktop pointer.
                surface._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = local[0] });
                foreach (var sample in local.Skip(1))
                    surface._Input(new InputEventMouseMotion { ButtonMask = MouseButtonMask.Right, Position = transform * sample });
                surface._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = transform * local[^1] });
                Check(overviewRoutes[2].Coordinates.SequenceEqual(priorPath), "a player can draw a distinct prior route");
            }

            await DrawPriorRoute();
            Check(NotebookPath("2", priorPath), "prior draw is stored before opening a witness");
            await Click(tabs[0]);
            Call(page, "InvalidateRouteMap", 2);
            await Click(OpenWitness(1));
            await Until(() => Shows(receipt), "adoption opens from the actual saved result");
            await SwitchTo(2);
            Check(Shows(second) && NotebookPath("2", priorPath), "viewing the second Act witness leaves the prior draw on disk");
            await Click(UseRoute());
            await Until(() => !workspace.Visible || !UseRoute().Disabled, "adoption finishes loading the editable map");
            Check(!workspace.Visible && Field<int>(page, "_wbPage") == 1,
                "explicit adoption returns to the Act chosen inside the witness panel: " + WitnessStatus());
            Check(overviewRoutes[2].Coordinates.SequenceEqual(witnessPath) && NotebookPath("2", witnessPath),
                "adoption copies the exact coordinates into the editable plan and the notebook");
            string expectedVisits = en.Format("predictor.unknown_series.route", witnessVisits);
            await Until(() => page.FindChild("UnknownCount2", true, false) is OptionButton count &&
                count.GetItemText(0) == expectedVisits, "adopted route recomputes the question-mark sequence count");
            await Click((Button)page.FindChild("UndoMapRoute", true, false));
            Check(overviewRoutes[2].Coordinates.SequenceEqual(priorPath) && NotebookPath("2", priorPath),
                "the normal Undo action restores the old draw on screen and disk even after opening from another Act");
            await Click(OpenWitness(2));
            await Until(() => Shows(second), "undo does not alter the saved witness");
            await Click(UseRoute());
            await Until(() => !workspace.Visible, "the same witness can be adopted after undo");
            Call(page, "InvalidateRouteMap", 2);
            Call(page, "RenderWorkbench");
            await Until(() => overviewRoutes.TryGetValue(2, out var route) && route.Coordinates.SequenceEqual(witnessPath),
                "recreating the analysis map loads the adopted route from the notebook");
            await DrawPriorRoute();
            Check(NotebookPath("2", priorPath), "a later right drag can edit the adopted route normally");

            ((CheckButton)page.FindChild("SpoilsMapToggle", true, false)).ButtonPressed = true;
            await Frames();
            await Click(OpenWitness(2));
            await Until(() => Shows(second), "the separate original witness still shows with Spoils Map enabled");
            await Click(UseRoute());
            await Until(() => WitnessStatus() == en.Get("ui1.map.witness.different_map"), "Spoils Map cannot adopt the standard route");
            var rejectedSpoils = notebook.Read(bookKey);
            Check(workspace.Visible && Shows(second) && NotebookPath("2", priorPath) &&
                rejectedSpoils.MapShapes["2"] == RouteBook.MapShape(secondGraph) &&
                !rejectedSpoils.Drawn.ContainsKey("2/spoils") && !rejectedSpoils.MapShapes.ContainsKey("2/spoils"),
                "rejecting a different map leaves both the original plan and the Spoils variant unchanged");
            workspace.Close();
            ((CheckButton)page.FindChild("SpoilsMapToggle", true, false)).ButtonPressed = false;
            await Frames();

            string Coordinate(MapPosition point) => $"r{point.Row}:c{point.Column}";
            var flightRoutes = new MapRouteSet(secondGraph, freeTravel: true);
            var jumpPath = witnessPath.SelectMany((point, index) => secondGraph.Points
                    .Where(node => node.Position.Row == point.Row && node.Position != point)
                    .Select(node => witnessPath.Select((current, at) => at == index ? node.Position : current).ToArray()))
                .First(path => flightRoutes.IsLegal(path) && !identicalGraph.IsLegal(path));
            var flight = second with { Flight = true, RouteId = "act-2:" + string.Join(">", jumpPath.Select(Coordinate)),
                OutcomeId = "[" + Coordinate(jumpPath[2]) + "]" };
            var source = SeedLibraryResultProvenance.From(saved, null);
            page.SetSearchSource(source with { MapRouteWitnesses = [receipt, flight] });
            await Click(OpenWitness(2));
            await Until(() => Shows(flight), "the controlled Flight receipt still has a readable original preview");
            await Click(UseRoute());
            await Until(() => WitnessStatus() == en.Get("ui1.map.witness.requires_travel"), "a Flight jump cannot be written as an ordinary route");
            Check(Shows(flight) && NotebookPath("2", priorPath), "Flight rejection preserves the existing route");
            workspace.Close();

            page.SetSearchSource(source with { MapRouteWitnesses = [receipt, second with { Flight = true }] });
            await Click(OpenWitness(2));
            await Until(() => workspace.IsWitnessPreview, "a Flight receipt can also follow the printed edges");
            var delayed = new TaskCompletionSource<MapPrediction>(TaskCreationOptions.RunContinuationsAsynchronously);
            maps[2] = delayed.Task;
            await Click(UseRoute());
            Check(UseRoute().Disabled, "the adoption action is disabled while the target map is loading");
            await SwitchTo(1);
            delayed.SetResult(secondGraph);
            await Frames();
            Check(Shows(receipt) && NotebookPath("2", priorPath), "changing Act cancels adoption even when its old target map later arrives");
            await SwitchTo(2);
            await Click(UseRoute());
            await Until(() => !workspace.Visible, "Flight receipt can be adopted if every edge is walkable");
            Check(NotebookPath("2", witnessPath), "the walkable Flight receipt writes the exact path");

            // Even a matching seed must not adopt through the observed live map.
            var nativeRun = NativeGameFixture.CreateRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)], seed, ascensionLevel: 1);
            var nativeMap = new GoldenPathActMap(nativeRun);
            nativeRun.Map = nativeMap;
            page.SetLiveRunPredictionPremises(LiveRunPredictionPremises.Capture(nativeRun));
            page.SyncLiveRoute(nativeRun);
            page.SetSearchSource(source);
            await Frames();
            if (Field<int>(page, "_wbPage") != 0) await Click(tabs[0]);
            string liveBookBefore = JsonSerializer.Serialize(notebook.Read(RouteBookKey.ForRun(nativeRun)));
            await Click(OpenWitness(1));
            await Until(() => Shows(receipt), "original witness remains readable alongside the controlled native run map");
            await Click(UseRoute());
            await Until(() => WitnessStatus() == en.Get("ui1.map.witness.no_editable_map"), "observed native map cannot adopt a search witness");
            Check(ReferenceEquals(nativeRun.Map, nativeMap) &&
                JsonSerializer.Serialize(notebook.Read(RouteBookKey.ForRun(nativeRun))) == liveBookBefore, "live map and both its editable route channels remain unchanged");
            workspace.Close();
            page.SetLiveRunPredictionPremises(null);

            // Validate a generated Hunter graph and the ordinary A10 second-Boss
            // mismatch through actual Exact results, using a fresh notebook key.
            var hunterDraft = draft with { Ascension = 10, Environment = SeedSearchEnvironment.Compatible,
                Query = SearchQuery.Empty with { CustomRun = new("Standard", [new("VINTAGE"), new("BIG_GAME_HUNTER")]),
                    StandardMapRoutes = [new(2, [new([StandardMapRoomType.Elite])]), new(3, [new([StandardMapRoomType.Elite])])] } };
            var hunterCompiled = hunterDraft.Compile(runtime, out _);
            var hunterRequest = SearchPreparationCompiler.Compile(hunterCompiled, new(seed, 1, 1, 1)).Plan!;
            var hunterHit = await ScanOne(hunterRequest);
            var hunterWorkspace = store.PrepareSearchStart(hunterDraft, hunterRequest, SeedLibraryContextCapture.ForSearch(hunterDraft, runtime));
            store.BindPreparedResultWorkspace(hunterWorkspace);
            store.AppendResult(hunterHit, hunterCompiled.SemanticFingerprint, hunterWorkspace.History, hunterWorkspace.Batch);
            var hunterRow = store.DisplayResults.Single();
            var hunterSecond = hunterRow.MapRouteWitnesses.Single(witness => witness.Act == 2);
            var hunterThird = hunterRow.MapRouteWitnesses.Single(witness => witness.Act == 3);
            Check(hunterSecond.BigGameHunter && hunterThird.BigGameHunter, "actual Hunter Exact emits both modified map receipts");
            controller.OpenSavedSearchResult(hunterRow, source: hunterDraft);
            await Frames();
            if (Field<int>(page, "_wbPage") != 1) await Click(tabs[1]);
            await Click(OpenWitness(2));
            await Until(() => Shows(hunterSecond), "Hunter map witness is readable");
            var hunterPath = workspace.PreviewRoute!.ToArray();
            await Click(UseRoute());
            await Until(() => !workspace.Visible || !UseRoute().Disabled, "Hunter adoption finishes");
            var hunterBook = new RouteBookKey(seed, hunterDraft.Ascension, 1, "");
            var adoptedHunter = notebook.Read(hunterBook);
            Check(!workspace.Visible && adoptedHunter.Drawn["2/hunter"].SequenceEqual(hunterPath) &&
                adoptedHunter.MapShapes["2/hunter"] == RouteBook.MapShape(overviewRoutes[2].Map) &&
                !adoptedHunter.MapShapes.ContainsKey("2"),
                "adopting on the same Hunter graph writes the Hunter variant only");
            await Click(OpenWitness(2));
            await SwitchTo(3);
            Check(Shows(hunterThird), "the A10 third Act receipt still shows its single terminal Boss");
            await Click(UseRoute());
            await Until(() => WitnessStatus() == en.Get("ui1.map.witness.different_map"), "analysis's second Boss prevents copying the single-Boss path");
            var rejectedBoss = notebook.Read(hunterBook);
            Check(!rejectedBoss.Drawn.ContainsKey("3/hunter") && !rejectedBoss.MapShapes.ContainsKey("3/hunter"),
                "the A10 rejection leaves the third Act plan and fingerprint empty");
            workspace.Close();

            File.WriteAllText(Path.Combine(output, "map-witness.json"), JsonSerializer.Serialize(new { Passed = checks, seed, receipt, Receipts = saved.MapRouteWitnesses,
                OriginalQuery = draft.Query, EditedQuery = frame.CaptureDraft().Query, PreviewDoesNotCommit = true,
                AdoptedCoordinates = witnessPath, PriorCoordinates = priorPath, WitnessVisits = witnessVisits,
                RejectedFlightCoordinates = jumpPath, FirstActWitness = displayedMap.Act.Entry, FirstActAnalysis = firstOverviewAct,
                MatchEnvironment = environment.ToString(), FirstActAdoptedCoordinates = firstWitnessPath, HunterCoordinates = hunterPath }, new JsonSerializerOptions { WriteIndented = true }));
            GD.Print("MAP_WITNESS_PASS checks=" + checks + ";original-result=true;persisted=true;multi-act=true;conflicts=true;act-seed-source-context-lifecycle=true;commitment-preserved=true;adopted=true;undo=true;reloaded=true;wrong-graph=true");
        }
        finally { host.QueueFree(); save.Progress = originalProgress; await Frames(); }
    }
}
