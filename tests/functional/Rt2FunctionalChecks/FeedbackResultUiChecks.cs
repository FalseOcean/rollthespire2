using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using System.IO.Compression;
using System.Text.Json;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Run the reopened variant in a second native process with the same test profile.
internal static class FeedbackResultUiChecks
{
    internal static async Task<int> RunAsync(bool reopened = false)
    {
        const string seed = "SE1KRNPV2VRM";
        const int ordinaryTarget = 30;
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("FeedbackResult", "0.115.0") with
        {
            AssemblyEvidence = AssemblyEvidence.Capture()
        };
        string version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var tree = (SceneTree)Engine.GetMainLoop();
        bool rendered = DisplayServer.GetName() != "headless";
        string language = System.Environment.GetEnvironmentVariable("RT2_FEEDBACK_CHECK_LANGUAGE") ?? "en";
        int width = System.Environment.GetEnvironmentVariable("RT2_FEEDBACK_CHECK_WIDTH") == "1280" ? 1280 : 1600;
        tree.Root.Size = new(width, width * 9 / 16);
        var scene = new Control { Size = tree.Root.Size };
        tree.CurrentScene.AddChild(scene);
        string directory = OS.GetUserDataDir();
        if (!Path.GetFullPath(RuntimeLog.LogDirectory).StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Test log must be local");
        RuntimeLog.InitializeOnMainThread();
        RuntimeLog.Info("feedbackFixture=true; NetId=71235461; Authorization: Bearer PRIVATE_FIXTURE_TOKEN");
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride(language);
        store.SetProfessionalInterface(true, fromIntro: true);
        store.SetSearchEnvironment(reopened ? SeedSearchEnvironment.Compatible : SeedSearchEnvironment.Ordinary);
        store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
        store.SetDisplayRange(RecordDisplayPage.History, RecordDisplayRange.All);
        store.SetWorkbenchSearchMode("CPU");
        store.SetSearchWorkerBudget(1);
        store.SetSkipExactValidation(false);
        var shell = new WorkspaceShell();
        shell.Initialize(runtime);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        if (!rendered)
            AccessTools.Field(typeof(WorkspaceShell), "_applyingPreparedPage").SetValue(shell, true);
        int checks = 0;
        void Check(bool test, string reason)
        {
            if (!test) throw new InvalidOperationException("FeedbackResult: " + reason);
            checks++;
        }
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => shell.FindChild(name, true, false) as T ?? throw new Exception("Missing " + name);
        void Press(Button button)
        {
            Check(button.IsVisibleInTree() && !button.Disabled, "not reachable " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        void Click(Control control)
        {
            Check(control.IsVisibleInTree(), "visible " + control.Name);
            var point = control.GetGlobalRect().GetCenter();
            var viewport = control.GetViewport();
            viewport.PushInput(new InputEventMouseMotion { Position = point }, true);
            foreach (bool down in new[] { true, false })
                viewport.PushInput(new InputEventMouseButton { Position = point, Pressed = down, ButtonIndex = MouseButton.Left }, true);
        }
        async Task Screenshot(string name)
        {
            if (!rendered || System.Environment.GetEnvironmentVariable("RT2_FEEDBACK_CHECK_IMAGES") != "1") return;
            await Settle(3);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = tree.Root.GetTexture().GetImage();
            Check(image.SavePng(Path.Combine(directory, "feedback-" + name + ".png")) == Error.Ok, "screenshot " + name);
        }
        async Task Settle(int frames = 6)
        {
            for (int i = 0; i < frames; i++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        async Task Until(Func<bool> ready, string stage)
        {
            var deadline = DateTime.UtcNow.AddSeconds(45);
            do
            {
                await Settle(3);
                if (DateTime.UtcNow > deadline || shell.HasCurrentPageFailure)
                    throw new InvalidOperationException("Cannot reach " + stage);
            } while (!ready());
        }
        async Task Search(SeedSearchEnvironment environment, int ascension, int target, bool resume = false)
        {
            store.SetSearchEnvironment(environment);
            var role = BaseGameModelKeys.Characters.Silent;
            var offers = new[] { seed, "SE1KRNPV2VRN" }.SelectMany(value =>
                ModernNeowIdentityPredictor.PredictModernCore(value, data.Solo(role, ascension), runtime.Profile, true).RelicKeys);
            var draft = new WorkbenchSearchDraft(role, ascension, SearchQuery.Empty with
                { NeowOfferWhitelist = new(offers.Distinct().ToArray()) }, AncientOptionConditionProfile.BroadDefault)
                { Environment = environment, UseFullUnlocks = true, GameVersion = version, Profile = runtime.Profile.ProfileId };
            if (!resume) Check(store.TrySetPersistentOrigin(seed, out _, out _), "set origin");
            using var scope = RuntimeLog.SearchScope(Guid.NewGuid().ToString("N"));
            var feasibility = await store.Runtime.StartAsync(draft, runtime, target, 1, tree);
            Check(!feasibility.IsImpossible, "feasible");
            await Until(() => !store.Runtime.Receiving && store.Runtime.CleanupCount == 0, "search completion");
            Check(store.DisplayResults.Any(r => r.Seed == seed && r.ValidationDisposition == SearchDisposition.Match),
                "known hit " + environment + " " + string.Join(",", store.DisplayResults.Select(r => r.Seed)));
            store.FlushAll();
        }
        async Task Report(string stage, PersistedSearchResult original, bool expectRecheck)
        {
            var page = Field<AnalysisPage>("_predictor");
            var req = page.LastRequest;
            var link = page.FeedbackSource;
            Check(link is not null && link.Row.Delivery?.RowId == original.Delivery?.RowId &&
                link.Row.Seed == original.Seed && link.VerifiedBatchId == original.Delivery?.BatchId, stage + " row binding");
            var button = Named<Button>("ReportSearchMismatch");
            Check(button.GetGlobalRect().End.Y <= scene.Size.Y && button.Size.X > 90, stage + " button on screen " + button.GetGlobalRect());
            await Screenshot(stage + "-analysis");
            Click(button);
            await Until(() => shell.IsCurrentPageReady && shell.FindChild("FeedbackDescription", true, false) is TextEdit { Visible: true },
                "same feedback page");
            var editor = Named<TextEdit>("FeedbackDescription");
            Check(editor.IsVisibleInTree() && Named<Label>("FeedbackSubject").Text.Contains(original.Seed), stage + " subject");
            string description = "only-in-zip-" + stage + " 种子结果";
            if (stage != "adjacent")
            {
                Click(editor);
                Check(editor.HasFocus(), stage + " focus description");
                if (stage == "expired")
                {
                    Check(editor.Text == "amended", "returning to the same row keeps an unsent amendment");
                    editor.Clear();
                }
                editor.InsertTextAtCaret(description);
                await Settle();
            }
            else Check(editor.Text.Length == 0, "other result did not inherit description");
            await Screenshot(stage + "-feedback");
            Click(Named<Button>("FeedbackExport"));
            var task = Field<Task<FeedbackBundleResult>>("_feedbackTask");
            var exported = await task.WaitAsync(TimeSpan.FromSeconds(60));
            await Settle();
            await Screenshot(stage + "-exported");
            using var zip = ZipFile.OpenRead(exported.Path);
            string Text(string path)
            {
                using var reader = new StreamReader((zip.GetEntry(path) ?? throw new InvalidDataException(path)).Open());
                return reader.ReadToEnd();
            }
            JsonElement Part(string name) => JsonSerializer.Deserialize<JsonElement>(Text(name + ".json"));
            var report = Part("report");
            var comparison = Part("result-comparison");
            var source = comparison.GetProperty("Source");
            var environment = Part("environment");
            // Godot can load assemblies from a stream. A disk file with
            // the same name alone does not establish its startup identity.
            Check(!string.IsNullOrWhiteSpace(runtime.AssemblyEvidence.Build) &&
                environment.GetProperty("Rt2Build").GetString() == runtime.AssemblyEvidence.Build &&
                environment.GetProperty("Rt2LoadedModuleId").GetGuid() == typeof(SearchWorkspace).Module.ModuleVersionId &&
                (runtime.AssemblyEvidence.HasStartupFileHash
                    ? environment.GetProperty("Rt2StartupFileSha256").GetString() == runtime.AssemblyEvidence.StartupFileSha256
                    : environment.GetProperty("Rt2StartupFileSha256").ValueKind == JsonValueKind.Null &&
                      !string.IsNullOrWhiteSpace(environment.GetProperty("Rt2HashIssue").GetString())),
                stage + " actual loaded build and verified file or explicit gap");
            Check(report.GetProperty("Kind").GetString() == "SearchResultMismatch" &&
                report.GetProperty("Description").GetString() == (stage == "adjacent" ? "" : description), stage + " private note");
            Check(source.GetProperty("Row").GetProperty("Seed").GetString() == original.Seed &&
                source.GetProperty("Row").GetProperty("ValidationDisposition").GetString() == "Match", stage + " original verdict");
            Check(!expectRecheck || source.GetProperty("OpenedWith").GetString() == "CurrentRecheck" &&
                source.GetProperty("Recheck").GetProperty("Context").GetProperty("SearchEnvironment").GetString() == "Compatible",
                stage + " disjoint current recheck");
            var analysis = Part("analysis-evidence");
            Check(analysis.GetProperty("RequestId").GetString() == req?.RequestId.Serialized &&
                  Part("prediction-inputs/analysis").GetProperty("CorrelationId").GetString() == req?.RequestId.Serialized &&
                  analysis.GetProperty("ResultDomains").GetProperty("Opening").GetArrayLength() > 0, stage + " analysis identity and predictions");
            if (stage == "expired")
            {
                var receipt = Part("manifest").GetProperty("PredictionInputs").GetProperty("prediction-inputs/search.json");
                Check(receipt.GetProperty("ExpectedId").GetString() == original.Delivery?.BatchId &&
                    receipt.GetProperty("Status").GetString() == "not-observed" &&
                    receipt.GetProperty("Reason").GetString() == "NoArchivedObservation" &&
                    zip.GetEntry("prediction-inputs/search.json") is null &&
                    (exported.Gaps & FeedbackBundleGaps.SearchInputs) != 0 &&
                    source.GetProperty("QueryEvidence").GetString() == "SubmittedRequest" &&
                    source.GetProperty("DecisionEvidence").GetString() == "OriginalEvaluation",
                    "expired raw input keeps the original query and verdict with a gap");
            }
            else if (original.Delivery is { } delivery)
            {
                var emitted = source.GetProperty("Row").GetProperty("Delivery");
                var input = Part("prediction-inputs/search");
                Check(input.GetProperty("InputSource").GetString() == "EmbeddedGameData" &&
                    input.GetProperty("EmbeddedGameAssemblySha256").GetString() == data.GameAssemblySha256 &&
                    Part("prediction-inputs/analysis").GetProperty("InputSource").GetString() ==
                        (expectRecheck ? "RuntimeCapture" : "EmbeddedGameData"), stage + " catalogs really used");
                Check(input.GetProperty("CorrelationId").GetString() == delivery.BatchId &&
                    emitted.GetProperty("RowId").GetString() == delivery.RowId &&
                    emitted.GetProperty("OriginalDecision").GetProperty("Seed").GetString() == original.Seed &&
                    emitted.GetProperty("SearchSubmission").GetProperty("AuthoredDraft").GetProperty("Ascension").GetInt32() == original.Ascension,
                    stage + " original inputs, proof and row");
                Check(Part("operations").GetProperty("Attempts").EnumerateArray().Any(a =>
                    a.TryGetProperty("InputId", out var id) && id.GetString() == delivery.BatchId), stage + " timeline");
                var final = Part("operations").GetProperty("Attempts").EnumerateArray().Single(a =>
                    a.GetProperty("Area").GetString() == "Search" && a.GetProperty("InputId").GetString() == delivery.BatchId)
                    .GetProperty("Events").EnumerateArray().Single(e => e.GetProperty("Step").GetString() == "ReceiverFinished");
                var received = final.GetProperty("Data").GetProperty("Received");
                if (stage == "party")
                {
                    var players = emitted.GetProperty("SearchSubmission").GetProperty("Players");
                    Check(players.GetArrayLength() == 2 && input.GetProperty("Seats").GetArrayLength() == 2 &&
                        analysis.GetProperty("PlayersCount").GetInt32() == 2 && analysis.GetProperty("PlayerSlotIndex").GetInt32() == 1 &&
                        analysis.GetProperty("Character").GetString() == players[1].GetProperty("Character").GetString(),
                        "ordered party search, changed analysis seat");
                    var requirement = emitted.GetProperty("SearchSubmission").GetProperty("Query")
                        .GetProperty("Players")[0].GetProperty("Conditions").GetProperty("OpeningRouteRelicRequirement");
                    var choices = requirement.GetProperty("RequiredRelicKeys");
                    var actual = source.GetProperty("Row").GetProperty("Party").GetProperty("Transactions")[0];
                    Check(requirement.GetProperty("OrderMode").GetString() == "ExactOrder" &&
                        choices[0].GetString() == BaseGameModelKeys.Relics.ArcaneScroll.Serialized &&
                        choices[1].GetString() == BaseGameModelKeys.Relics.GoldenPearl.Serialized &&
                        actual.GetProperty("Slot").GetInt32() == 0 &&
                        actual.GetProperty("OpeningRouteId").GetString()!.Contains("arcane_scroll.golden_pearl") &&
                        comparison.GetProperty("Changes").GetProperty("Fields").EnumerateArray()
                            .Any(e => e.GetProperty("Field").GetString() == "Context.SelectedSlot"),
                        "exact pickup order, party transaction, and selected seat change");
                }
                else Check(received.GetArrayLength() >= ordinaryTarget && received.EnumerateArray()
                    .Select(e => e.GetProperty("Receipt").GetProperty("Seed").GetString()).Distinct().Count() >= ordinaryTarget,
                    stage + " all 30 distinct delivered seeds survived");
            }
            else Check(zip.GetEntry("prediction-inputs/search.json") is null &&
                source.GetProperty("Link").GetString() == "NoRecordedBatchId", "legacy never borrows newest search");
            if (expectRecheck) Check(comparison.GetProperty("Changes").GetProperty("Fields").EnumerateArray()
                .Any(f => f.GetProperty("Field").GetString() == "Context.SearchEnvironment"), stage + " changed premises");
            if (stage is "history" or "restart" or "expired")
            {
                var play = Part("play-evidence");
                var start = play.GetProperty("Runs")[0].GetProperty("Start");
                if (typeof(IRunState).GetProperty("IsCustomGame") is not null)
                    Check(start.GetProperty("LobbyComparison").GetString() == "CustomLobbyWithoutModifiers" &&
                        !start.GetProperty("SearchSetup").GetProperty("Custom").GetBoolean() &&
                        start.GetProperty("Actual").GetProperty("Custom").GetBoolean(), stage + " vanilla seed entry uses custom lobby");
                Check(report.GetProperty("GameplayLink").GetString() == "NewRunAfterResultCopy" &&
                    play.GetProperty("RowId").GetString() == original.Delivery!.RowId &&
                    play.GetProperty("BatchId").GetString() == original.Delivery.BatchId &&
                    !play.GetProperty("ClipboardUseVerified").GetBoolean() &&
                    play.GetProperty("Records")[0].GetProperty("Items")[0].GetProperty("Key").GetString()!.Contains("FOOTWORK"),
                    stage + " copied row leads to the matching new native run even after restart");
            }
            else Check(zip.GetEntry("play-evidence.json") is null, stage + " no inferred game");
            Check(zip.GetEntry("current-editor.json") is null &&
                !Text("issue-en.md").Contains("only-in-zip") && !Text("issue-zh.md").Contains("only-in-zip"), stage + " isolation");
            var logs = string.Join("\n", zip.Entries.Where(e => e.FullName.EndsWith(".log")).Select(e => Text(e.FullName)));
            Check(logs.Contains("feedbackFixture=true") && !logs.Contains("71235461") && !logs.Contains("PRIVATE_FIXTURE_TOKEN") &&
                !logs.Contains("only-in-zip-"), stage + " scrubbed real RT2 log, private note excluded");
            Check(ReferenceEquals(req, page.LastRequest), stage + " export did not replace prediction");
            Console.WriteLine($"FEEDBACK_RESULT stage={stage} seed={original.Seed} batch={original.Delivery?.BatchId} request={req?.RequestId.Serialized} zip={exported.Path}");
            editor.Text = "amended"; await Settle();
            Check(Field<FeedbackBundleResult?>("_feedbackResult") is null, stage + " edited description invalidates previous selection");
        }
        async Task CheckParty()
        {
            store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
            var roles = new[] { BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad };
            var query = SearchQuery.Empty with
            {
                Players = [new(0, ModelKeySetFilter.Empty) { Conditions = SearchQuery.Empty with
                    { OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
                        OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones,
                            [BaseGameModelKeys.Relics.ArcaneScroll, BaseGameModelKeys.Relics.GoldenPearl], BonesRouteOrderMode.ExactOrder)
                    } }, new(1, ModelKeySetFilter.Empty)]
            };
            var draft = new WorkbenchSearchDraft(roles[0], 5, query, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
                Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
                Mode = WorldGameMode.Multiplayer,
                Players = roles.Select((role, slot) => new WorkbenchPlayerDraft(slot, role,
                    data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
            };
            using var scope = RuntimeLog.SearchScope(Guid.NewGuid().ToString("N"));
            Check(store.TrySetPersistentOrigin(seed, out _, out _), "party origin");
            Check(!(await store.Runtime.StartAsync(draft, runtime, 1, 1, tree)).IsImpossible, "party feasible");
            await Until(() => !store.Runtime.Receiving && store.Runtime.CleanupCount == 0, "party search completion");
            var row = store.Runtime.SessionResults.First(r => r.Ascension == 5 && r.ValidationDisposition == SearchDisposition.Match);
            var frame = Field<QueryWorkbenchFrame>("_references");
            frame.ShowCurrentSessionResults();
            await Settle();
            var entry = frame.FindChildren("*", "Label", owned: false).OfType<Label>()
                .First(l => l.Name == "ResultSeed" && l.Text.StartsWith(row.Seed) && l.IsVisibleInTree()).GetParent();
            Press(entry.GetChildren().OfType<Button>().Single(b => b.Text == JsonUiTextProvider.CreateUi13(language).Get("integration.analyze")));
            await Until(() => shell.IsCurrentPageReady && Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "party analysis");
            AccessTools.Method(typeof(AnalysisPageController), "SelectPartyPlayer")
                .Invoke(Field<AnalysisPageController>("_predictorController"), [1]);
            await Settle();
            await Report("party", row, false);
        }

        void PlayAfterCopy(PersistedSearchResult row)
        {
            // Enter below the clipboard write and use a synthetic time in
            // this isolated process. The real clipboard and saves stay untouched.
            SearchResultFeedback.SeedCopied(row.Seed, "CurrentSearch", store.Feedback, row);
            var copied = AccessTools.Field(typeof(FeedbackPlayObservation), "_copied").GetValue(null) as FeedbackRunLink;
            Check(copied?.RowId == row.Delivery!.RowId, "copy from actual result row");
            FeedbackPlayObservation.Copied(copied! with { CopiedUtc = DateTimeOffset.UtcNow.AddSeconds(-15) });
            var bar = new NTopBar();
            var start = AccessTools.Field(typeof(RunManager), "_startTime");
            object? old = start.GetValue(RunManager.Instance);
            var previous = ModRuntime.Snapshot;
            try
            {
                var player = Player.CreateForNewRun<Silent>(UnlockState.all, 71235461);
                var native = NativeGameFixture.CreateRun([player], row.Seed, ascensionLevel: row.Ascension, isCustomGame: true);
                AccessTools.PropertySetter(typeof(ModRuntime), nameof(ModRuntime.Snapshot)).Invoke(null, [runtime]);
                start.SetValue(RunManager.Instance, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1);
                FeedbackPlayObservation.Bind(bar, native);
                player.Deck.AddInternal(native.CreateCard<Footwork>(player));
                Check(FeedbackPlayObservation.Capture(native).Records.Count == 1, "actual deck addition");
            }
            finally
            {
                bar.EmitSignal(Node.SignalName.TreeExiting);
                bar.Free();
                start.SetValue(RunManager.Instance, old);
                AccessTools.PropertySetter(typeof(ModRuntime), nameof(ModRuntime.Snapshot)).Invoke(null, [previous]);
            }
        }
        async Task<string> FailMap()
        {
            // Substitute a pending map task only in the test page. Exercise
            // the actual asynchronous failure path and subsequent recovery.
            var page = Field<AnalysisPage>("_predictor");
            string request = page.LastRequest!.RequestId.Serialized;
            var maps = (Dictionary<int, Task<MapPrediction>>)AccessTools.Field(typeof(AnalysisPage), "_overviewMaps").GetValue(page)!;
            var fault = new TaskCompletionSource<MapPrediction>(TaskCreationOptions.RunContinuationsAsynchronously);
            maps[1] = fault.Task;
            AccessTools.Method(typeof(AnalysisPage), "RenderWorkbench").Invoke(page, []);
            await Settle(2);
            fault.SetException(new InvalidOperationException("SyntheticOverviewFailure"));
            await Until(() => Field<AnalysisPageController>("_predictorController").LastAnalysisOutcome == "Partial", "faulted overview");
            return request;
        }
        async Task CheckRecovery(string failed, string recovered)
        {
            var note = Named<TextEdit>("FeedbackDescription");
            Check(note.Text.Length == 0, "general description independent");
            note.Text = "first map blank then recovered";
            Click(Named<Button>("FeedbackExport"));
            var exported = await Field<Task<FeedbackBundleResult>>("_feedbackTask").WaitAsync(TimeSpan.FromSeconds(60));
            await Settle();
            using var archive = ZipFile.OpenRead(exported.Path);
            JsonElement Part(string path)
            {
                using var file = archive.GetEntry(path)!.Open();
                return JsonSerializer.Deserialize<JsonElement>(file);
            }
            var timeline = Part("operations.json").GetProperty("Attempts").EnumerateArray()
                .Where(a => a.GetProperty("Area").GetString() == "Analysis").ToArray();
            var error = timeline.Single(a => a.GetProperty("InputId").GetString() == failed);
            var ok = timeline.Single(a => a.GetProperty("InputId").GetString() == recovered);
            Check(error.GetProperty("Status").GetString() == "Partial" &&
                  error.GetRawText().Contains("SyntheticOverviewFailure") && ok.GetProperty("Status").GetString() == "Completed",
                "late success and earlier map error remain distinct");
            Check(Part(error.GetProperty("InputEntry").GetString()!).GetProperty("CorrelationId").GetString() == failed &&
                  Part("prediction-inputs/analysis.json").GetProperty("CorrelationId").GetString() == recovered &&
                  Part("report.json").GetProperty("Kind").GetString() == "General" &&
                  archive.GetEntry("result-comparison.json") is null, "earlier projection input linked separately");
            Console.WriteLine($"FEEDBACK_RESULT stage=recovered failed={failed} recovered={recovered} zip={exported.Path}");
        }
        async Task OpenHistory(QueryHistoryEntry history)
        {
            Press(Field<Button>("_seeds"));
            var library = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            await Until(() => library.IsPresentationReady, "history list");
            var item = library.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("entry_id").AsString() == history.Id);
            Press(item);
            await Until(() => library.IsPresentationReady, "selected history");
            var status = Named<Label>("HistorySeedStatus" + seed);
            await Until(() => !Named<Button>("AnalyzeHistorySeed" + seed).Disabled && !status.Text.Contains("Checking"), "current verdict");
            await Settle();
            Press(Named<Button>("AnalyzeHistorySeed" + seed));
            await Until(() => shell.IsCurrentPageReady && Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "history analysis");
            await Settle();
        }
        try
        {
            if (!reopened)
            {
                await Search(SeedSearchEnvironment.Ordinary, 10, ordinaryTarget);
                var frame = Field<QueryWorkbenchFrame>("_references");
                frame.ShowCurrentSessionResults();
                await Settle();
                var row = store.DisplayResults.Single(r => r.Seed == seed);
                var entry = frame.FindChildren("*", "Label", owned: false).OfType<Label>()
                    .Single(l => l.Name == "ResultSeed" && l.Text.StartsWith(seed)).GetParent();
                Press(entry.GetChildren().OfType<Button>().Single(b => b.Text == JsonUiTextProvider.CreateUi13(language).Get("integration.analyze")));
                await Until(() => shell.IsCurrentPageReady && Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "current analysis");
                await Settle();
                await Report("current", row, false);
                PlayAfterCopy(row);
                Press(Field<Button>("_analysis")); await Settle();
                string failed = await FailMap();
                var next = Named<Button>("NextSearchSeed");
                Press(next.Disabled ? Named<Button>("PreviousSearchSeed") : next);
                await Settle();
                string adjacent = Field<AnalysisPage>("_predictor").CurrentDraft.RawSeed;
                Check(adjacent != seed, "navigated to another result");
                await Report("adjacent", store.DisplayResults.Single(r => r.Seed == adjacent), false);
                Press(Field<Button>("_analysis")); await Settle();
                var page = Field<AnalysisPage>("_predictor");
                string recovered = page.LastRequest!.RequestId.Serialized;
                page.SetSeedText(seed, commit: true);
                Check(!Named<Button>("ReportSearchMismatch").Visible && page.FeedbackSource is null, "manual seed breaks origin");
                Press(Field<Button>("_feedback")); await Settle();
                await CheckRecovery(failed, recovered);
                Press(Field<Button>("_search"));
                await CheckParty();
                Press(Field<Button>("_search"));
                await Search(SeedSearchEnvironment.Compatible, 7, 1);
                await Search(SeedSearchEnvironment.Compatible, 7, 1, resume: true);
            }
            var old = store.Workspace.QueryHistory.Single(q => q.Draft.Ascension == 10 && q.Results.Any(r => r.Seed == seed));
            var original = old.Results.Single(r => r.Seed == seed);
            var continued = store.Workspace.QueryHistory.Single(q => q.Draft.Ascension == 7);
            Check(continued.Results.Select(r => r.Delivery?.BatchId).Distinct().Count() == 2 &&
                continued.Results.All(r => new SearchResultFeedback("LibraryHistory", "RecordedResult", 0, 1, continued.Id,
                    continued.Draft, continued.EnvironmentSignature, r, null, null).VerifiedBatchId == r.Delivery!.BatchId),
                "two executions under one history keep distinct input references");
            Check(old.Results.Count == ordinaryTarget && old.Results.Select(r => r.Delivery?.SearchSubmission).Distinct().Count() == 1 &&
                old.Results.Select(r => r.Delivery?.RowId).Distinct().Count() == ordinaryTarget,
                "one immutable request, 30 independent rows");
            if (reopened)
            {
                // Reuse saved row references, but remove the first writer of
                // the shared request. Only change the private file fixture.
                var copy = old.WithoutResults();
                copy.Results.AddRange(old.Results);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                options.Converters.Add(UserDocumentJson.ModelKeys);
                string scratch = Path.Combine(directory, "without-first-row");
                var files = new SearchHistoryFiles(scratch, options);
                files.Save(copy, null, 0);
                copy.Results.RemoveAt(0);
                files.Save(copy, null, 1);
                var rows = new SearchHistoryFiles(scratch, options).Read(copy.Id, 1).History.Results;
                Check(rows.Count == ordinaryTarget - 1 && rows.Zip(copy.Results).All(pair =>
                    pair.First.Delivery?.RowId == pair.Second.Delivery!.RowId &&
                    JsonElement.DeepEquals(pair.First.Delivery!.SearchSubmission!.Value, pair.Second.Delivery.SearchSubmission!.Value) &&
                    JsonElement.DeepEquals(pair.First.Delivery.OriginalDecision!.Value, pair.Second.Delivery.OriginalDecision!.Value)),
                    "every remaining row retains the complete shared query and its own decision");
            }
            Check(original.Delivery is not null && original.Delivery.BatchId != store.Workspace.LatestSearchFeedback?.BatchId &&
                store.Workspace.QueryHistory.Any(q => q.Draft.Ascension == 7 && q.Results.Any(r => r.Seed == seed)),
                "two runs share seed but not environment or identity");
            await OpenHistory(old);
            await Report(reopened ? "restart" : "history", original, true);
            if (reopened)
            {
                // An empty diagnostic cache must not change the recorded row.
                var inputs = store.SearchInputs;
                var field = AccessTools.Field(typeof(SearchWorkspace), "<SearchInputs>k__BackingField");
                field.SetValue(store, new FeedbackInputFile(Path.Combine(directory, "expired"), "search"));
                try { await OpenHistory(old); await Report("expired", original, true); }
                finally { field.SetValue(store, inputs); }
                // Only the temporary fixture loses its ID. Keep the newer input on disk.
                original.Delivery = null;
                await OpenHistory(old);
                await Report("legacy", original, true);
            }
            Console.WriteLine($"FEEDBACK_RESULT_UI_PASS checks={checks} reopened={reopened} game={version}");
            return 0;
        }
        finally
        {
            store.Runtime.Cancel();
            shell.CleanupForTopLevelClose();
            scene.QueueFree();
            await Settle();
        }
    }
}
