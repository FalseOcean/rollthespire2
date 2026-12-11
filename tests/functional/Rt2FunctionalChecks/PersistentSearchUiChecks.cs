using Godot;
using System.Diagnostics;
using RolltheSpire2.Ui.Persistence;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class PersistentSearchUiChecks
{
    public static async Task<int> RunAsync()
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("PersistentSearch");
        var scene = new Control { Size = new(1600, 900) };
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(scene);
        var store = SearchWorkspace.Open(OS.GetUserDataDir());
        var menu = new WorkspaceShell();
        menu.Initialize(runtime);
        scene.AddChild(menu);
        menu.Open();
        AccessTools.Field(typeof(WorkspaceShell), "_applyingPreparedPage").SetValue(menu, true);
        ((Button)AccessTools.Field(typeof(WorkspaceShell), "_settings").GetValue(menu)!).EmitSignal(Button.SignalName.Pressed);
        ((Button)menu.FindChild("SettingsCategory2", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
        var toggle = (CheckButton)menu.FindChild("SettingsPersistentSearch", owned: false);
        toggle.ButtonPressed = true;
        if (!store.Preferences.PersistentSearch) throw new Exception("Settings toggle did not enable persistent search");
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = RunState.CreateForTest([player], seed: "000000000000");
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10,
            SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones) },
            AncientOptionConditionProfile.BroadDefault);
        bool checkGpu = System.Environment.GetEnvironmentVariable("RT2_PERSISTENT_SEARCH_GPU_CHECK") == "1";
        store.Preferences.SearchMode = checkGpu ? "AUTO" : "CPU";
        RolltheSpire2.Search.Runtime.ProductionSearchSession Session()
        {
            var active = AccessTools.Field(store.Runtime.GetType(), "_execution").GetValue(store.Runtime)!;
            return (RolltheSpire2.Search.Runtime.ProductionSearchSession)AccessTools.Property(active.GetType(), "Session").GetValue(active)!;
        }
        void WaitFor(Func<bool> condition)
        {
            var wait = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && wait.Elapsed.TotalSeconds < 35)
            {
                store.Runtime.Tick(.01);
                Thread.Sleep(10);
            }
            if (!condition()) throw new Exception("Search timed out: " + store.Runtime.SessionProgress);
        }
        WorkspaceShell OpenRunSearch()
        {
            var shell = new WorkspaceShell();
            shell.InitializeRunScene(runtime, run);
            scene.AddChild(shell);
            shell.Open();
            if (shell.FindChild("RunSearchMonitor", owned: false) is not Control page || !page.IsVisibleInTree())
                throw new Exception("Icon entry did not return to the background search");
            return shell;
        }
        try
        {
            await store.Runtime.StartAsync(draft, runtime, 100000, 2, menu.GetTree());
            menu.CleanupForTopLevelClose();
            var session = Session();
            if (!session.PlayingBudget) throw new Exception("Closing the menu did not reduce the search budget");
            var overlay = OpenRunSearch();
            WaitFor(() => store.Runtime.SessionProgress?.ScannedCount > 0);
            if (checkGpu && !session.ExecutionPlan.ExecutionOrderUnits.Any(body => body.UsesGpu))
                throw new Exception("GPU check selected a CPU plan: " + session.ExecutionPlan.PlanId);
            overlay.CleanupForTopLevelClose();
            overlay.Free();
            menu.Open();
            if (session.PlayingBudget || !ReferenceEquals(session, Session()) || !store.Runtime.Receiving || menu.FindChild("SearchRuntime", owned: false) is not Control view || !view.IsVisibleInTree())
                throw new Exception("Menu failed to reconnect to the live results view");
            menu.CleanupForTopLevelClose();
            overlay = OpenRunSearch();
            var stop = (Button)AccessTools.Field(typeof(WorkspaceShell), "_runSearchStop").GetValue(overlay)!;
            stop.EmitSignal(Button.SignalName.Pressed);
            WaitFor(() => !store.Runtime.Receiving);
            if (store.Runtime.SessionProgress?.State != SearchRunState.Cancelled) throw new Exception("In-run stop failed");
            overlay.Free();

            await store.Runtime.StartAsync(draft, runtime, 1, 1, menu.GetTree());
            menu.CleanupForTopLevelClose();
            WaitFor(() => !store.Runtime.Receiving);
            overlay = OpenRunSearch();
            var rows = (VBoxContainer)AccessTools.Field(typeof(WorkspaceShell), "_runSearchRows").GetValue(overlay)!;
            if (store.Runtime.SessionProgress?.State != SearchRunState.Completed || store.Runtime.SessionResults.Count == 0 ||
                rows.GetChildCount() != store.Runtime.SessionResults.Count) throw new Exception("Unattended results missing");
            CheckRunSearchHistoryRefresh(overlay, store, draft);
            overlay.Free();
            Console.WriteLine("PERSISTENT_SEARCH_UI_PASS settings, closed-panel progress, menu reattach, room reattach, stop, unattended result rows");
        }
        finally
        {
            store.Runtime.Cancel();
            store.SetPersistentSearch(false);
            scene.Free();
        }
        return 0;
    }
    private static long _trialReads;
    private static long _trialTicks;
    private static void BeginTrialRead(out long __state) => __state = Stopwatch.GetTimestamp();
    private static void FinishTrialRead(long __state)
    {
        _trialReads++;
        _trialTicks += Stopwatch.GetTimestamp() - __state;
    }

    private static void CheckRunSearchHistoryRefresh(WorkspaceShell shell, SearchWorkspace store, WorkbenchSearchDraft draft)
    {
        var harmony = new Harmony("rt2.check.run-search-history-refresh");
        var measure = AccessTools.Method(typeof(SearchWorkspace), nameof(SearchWorkspace.IsHistoricalTrialMatch));
        harmony.Patch(measure, new HarmonyMethod(typeof(PersistentSearchUiChecks), nameof(BeginTrialRead)),
            new HarmonyMethod(typeof(PersistentSearchUiChecks), nameof(FinishTrialRead)));
        try
        {
            var rows = (VBoxContainer)AccessTools.Field(typeof(WorkspaceShell), "_runSearchRows").GetValue(shell)!;
            var status = (Label)AccessTools.Field(typeof(WorkspaceShell), "_runSearchStatus").GetValue(shell)!;
            string[] Labels() => rows.GetChildren().OfType<HBoxContainer>().Select(row => row.GetChild<Label>(0).Text).ToArray();
            if (Labels().Length == 0) throw new Exception("Live session result was not displayed");

            // Reopen the persisted side of the monitor after a completed session.
            // This retains the real shell and _Process entry while replacing its source.
            AccessTools.Field(store.Runtime.GetType(), "_lastBatch").SetValue(store.Runtime, null);
            var trial = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
                false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [new("CARD", "PERFECTED_STRIKE")])
                { TrialNondescript = true };
            var historical = store.PrepareResultWorkspace("trial-history-fixture", draft with
                { Query = SearchQuery.Empty with { TransformationAggregate = trial } });
            store.BindPreparedResultWorkspace(historical);
            var recordResult = AccessTools.Method(typeof(SearchWorkspace), "RecordHistoryResult");
            void Add(string seed, string fingerprint)
            {
                recordResult.Invoke(store, [new PersistedSearchResult { Seed = seed, QueryFingerprint = fingerprint,
                    ValidationDisposition = SearchDisposition.Match }, historical.History, historical.Batch]);
            }

            for (ulong ordinal = 0; ordinal < 29; ordinal++) Add(Beta110SeedCodec.FormatOrdinal(ordinal), "ordinary");
            const string wrong = "0000000000E2";
            Add(wrong, "profile=Beta111|game=0.111.0|transformationAggregate=archive");
            var filler = Enumerable.Range(0, 128).Select(i => new QueryHistoryEntry { Id = "history-benchmark-" + i, Draft = draft });
            store.Workspace.QueryHistory.InsertRange(0, filler);
            store.FlushAll();
            store.SetLanguageOverride("en");
            shell._Process(.30);
            if (!Labels().Any(label => label == wrong + " · Confirmed under previous rules") ||
                !Labels().Any(label => label.EndsWith(" · Model-confirmed", StringComparison.Ordinal)) ||
                status.Text.Contains("Model-confirmed", StringComparison.Ordinal))
                throw new Exception("Historical and ordinary monitor verdicts were mixed");

            _trialReads = _trialTicks = 0;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 120; i++) shell._Process(.30);
            Console.WriteLine($"RUN_SEARCH_STEADY reads={_trialReads};classifyMs={_trialTicks * 1000d / Stopwatch.Frequency:F3};" +
                $"monitorMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3};ticks=120;rows={Labels().Length};history={store.Workspace.QueryHistory.Count}");
            if (_trialReads != 0) throw new Exception("Unchanged result rows were reclassified on the monitor timer");

            store.SetLanguageOverride("zh");
            shell._Process(.30);
            if (_trialReads != 0 || !Labels().Any(label => label == wrong + " · 旧规则确认"))
                throw new Exception("Changing language must relabel the rows without rereading history");

            var search = (Button)AccessTools.Field(typeof(WorkspaceShell), "_search").GetValue(shell)!;
            ((Button)AccessTools.Field(typeof(WorkspaceShell), "_notes").GetValue(shell)!).EmitSignal(Button.SignalName.Pressed);
            search.EmitSignal(Button.SignalName.Pressed);
            if (_trialReads != 0 || !Labels().Any(label => label == wrong + " · 旧规则确认"))
                throw new Exception("Returning to the page changed the same result projection");

            Add(Beta110SeedCodec.FormatOrdinal(100), "ordinary");
            shell._Process(.30);
            if (_trialReads == 0 || !Labels().Any(label => label.EndsWith(" · 模型已确认", StringComparison.Ordinal) &&
                label.StartsWith(Beta110SeedCodec.FormatOrdinal(100), StringComparison.Ordinal)))
                throw new Exception("A newly received row did not update the visible revision and current verdict");

            var soloDraft = historical.History!.Draft;
            historical.History.Draft = soloDraft with { Mode = WorldGameMode.Multiplayer };
            if (store.IsHistoricalTrialMatch(historical.Batch.Results.Single(row => row.Seed == wrong), historical.History))
                throw new Exception("An invalid party archive borrowed a solo Trial verdict");
            historical.History.Draft = soloDraft;
        }
        finally { harmony.Unpatch(measure, HarmonyPatchType.All, harmony.Id); }
    }
}
