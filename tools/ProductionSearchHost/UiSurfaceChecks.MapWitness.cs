using System.Reflection;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Prediction;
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
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task RunMapWitnessChecksAsync(Node root, string output, ModRuntimeSnapshot runtime)
    {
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
        fixtureProgress.CharStats = [new() { Id = new("CHARACTER", "IRONCLAD"), TotalLosses = 1 }];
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
            if (shell.FindChild("ConfirmSearchEnvironment", true, false) is Button confirm && confirm.IsVisibleInTree())
                confirm.EmitSignal(BaseButton.SignalName.Pressed);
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
            var draft = new WorkbenchSearchDraft(initial.Character, 1, SearchQuery.Empty with
            { StandardMapRoutes = [new(1, [new(RoomsFor(1))]), new(2, [new(RoomsFor(2))])] }, initial.AncientPremises);
            var compiled = draft.Compile(runtime, out _);
            var plan = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1)).Plan!;
            var exact = ProductionExactSearchEvaluator.Evaluate(plan.Model, TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed));
            File.WriteAllText(Path.Combine(output, "map-witness-source-exact.json"), JsonSerializer.Serialize(new
            {
                seed, Query = draft.Query, exact.Evaluation, exact.FailureCode,
                HasFacts = exact.Facts is not null, HasRequest = exact.Request is not null
            }, new JsonSerializerOptions { WriteIndented = true }));
            // Canonical map-only Exact owns the Match and route receipt directly;
            // it need not invoke Predictor or populate its optional Request/Facts.
            Check(exact.IsMatch, "bounded Production Exact fixture matches;disposition=" + exact.Evaluation.Disposition + ";failure=" + exact.FailureCode);
            var candidate = new SearchCandidate(seed, plan.Model.ProfileId, plan.Model.CharacterKey, plan.Model.Ascension, plan.SnapshotFingerprint,
                exact.Authority, exact.Evaluation) { Facts = exact.Facts };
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
            await Click(analyze); await AwaitPageReady(root, shell);
            var page = Field<AnalysisPage>(shell, "_predictor");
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
                Check(Field<Label>(workspace, "_routeState").Text == JsonUiTextProvider.CreatePredictorUi13(language).Get("ui1.map.witness.preview"),
                    "localized witness state " + language);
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
            Check(!workspace.IsWitnessPreview && WitnessStatus() == en.Get("ui1.map.witness.missing"),
                "the only absent Act says it has no receipt");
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
            File.WriteAllText(Path.Combine(output, "map-witness.json"), JsonSerializer.Serialize(new { Passed = checks, seed, receipt, Receipts = saved.MapRouteWitnesses,
                OriginalQuery = draft.Query, EditedQuery = frame.CaptureDraft().Query, PreviewDoesNotCommit = true }, new JsonSerializerOptions { WriteIndented = true }));
            GD.Print("MAP_WITNESS_PASS checks=" + checks + ";original-result=true;persisted=true;multi-act=true;conflicts=true;act-seed-source-context-lifecycle=true;commitment-preserved=true");
        }
        finally { host.QueueFree(); save.Progress = originalProgress; await Frames(); }
    }
}
