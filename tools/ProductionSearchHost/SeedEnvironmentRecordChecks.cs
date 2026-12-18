using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static class SeedEnvironmentRecordChecks
{
    internal static async Task QuitDuringNeowSearch(Node host, string output)
    {
        var runtime = ModRuntimeSnapshot.NotInitialized with { Profile = Beta111Profile.Instance,
            Detection = new("0.114.0", "0.114.0", "beta", "SearchGameExit", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        var tree = host.GetTree();
        string profile = Path.Combine(output, "profile-" + System.Environment.ProcessId);
        string receipt = Path.Combine(output, "exit.json");
        File.WriteAllText(receipt, """{"passed":false}""");
        var store = new SearchWorkspace(profile, false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
        store.SetPersistentSearch(true);
        var args = OS.GetCmdlineUserArgs();
        int workloadArg = Array.IndexOf(args, "--workload");
        var workload = workloadArg >= 0 ? ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(args[workloadArg + 1]) : null;
        var query = workload?.Query ?? (SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones) });
        if (!store.TrySetPersistentOrigin(workload?.Options.StartSeed ?? "000000000179", out _, out string issue))
            throw new InvalidOperationException(issue);
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10, query,
            AncientOptionConditionProfile.BroadDefault) { UseFullUnlocks = true, Environment = SeedSearchEnvironment.Ordinary };
        if ((await store.Runtime.StartAsync(draft, runtime, workload?.Options.TargetMatchCount ?? 1000000,
            workload?.Options.WorkerCount ?? 2, tree)).IsImpossible)
            throw new InvalidOperationException("Neow search was rejected");
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (store.Runtime.SessionProgress is not { ScannedCount: > 0, ActiveGpuRootBatchSize: > 0 } ||
               (workload is null ? store.DisplayResults.Count == 0 : started.Elapsed.TotalSeconds < 30))
        {
            if (!store.Runtime.Receiving || started.Elapsed.TotalSeconds > 45)
                throw new InvalidOperationException("Did not observe active GPU search with a delivered result");
            await host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        store.Runtime.Close(tree);
        if (!store.Runtime.Receiving) throw new InvalidOperationException("Persistent search stopped on closing the workbench");
        string history = store.Workspace.ActiveHistoryId;
        tree.Root.TreeExiting += () =>
        {
            var reopened = new SearchWorkspace(profile, false);
            var progress = reopened.Workspace.ResultProgress;
            var expected = store.Workspace.QueryHistory.Single(h => h.Id == history);
            bool passed = !store.Runtime.Receiving && progress?.State == SearchRunState.Cancelled &&
                reopened.Workspace.ActiveHistoryId == history && (workload is not null || reopened.DisplayResults.Count > 0) &&
                reopened.DisplayResults.Select(r => r.Seed).SequenceEqual(expected.Results.Select(r => r.Seed)) &&
                reopened.Workspace.ResultContinuation?.NextOrdinal == store.Workspace.ResultContinuation?.NextOrdinal &&
                reopened.Workspace.ResultContinuation is not null;
            File.WriteAllText(receipt, JsonSerializer.Serialize(new {
                passed, store.Runtime.Receiving, state = progress?.State.ToString(), seeds = reopened.DisplayResults.Count,
                scanned = progress?.ScannedCount, next = reopened.Workspace.ResultContinuation?.NextOrdinal }));
            if (!passed) tree.Quit(1);
        };
        // Main quits the real SceneTree once this check returns.
    }

    internal static async Task Run(Node host, string output, string phase, string workload)
    {
        var runtime = ModRuntimeSnapshot.NotInitialized with { Profile = Beta111Profile.Instance,
            Detection = new("0.114.0", "0.114.0", "beta", "EnvironmentRecordCheck", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        string directory = Path.Combine(output, "profile");
        var store = SearchWorkspace.Open(directory);
        var library = new SeedLibraryStore(directory, []);
        var modes = new[] { SeedSearchEnvironment.Ordinary, SeedSearchEnvironment.Compatible };
        var receipts = new List<object>();
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        if (phase is "library-create" or "library-reopen")
        {
            store.SetWorkbenchSearchMode("CPU");
            store.Preferences.SearchWorkerBudget = 1;
            store.Preferences.PersistentSearch = true;
            store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
            var frame = new QueryWorkbenchFrame(runtime, store);
            host.AddChild(frame);
            var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13("en");
            frame.Refresh("en", text);
            var a = frame.CaptureDraft().WithoutEditorSnapshots() with { Ascension = 0, UseFullUnlocks = true,
                Query = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones) } };
            T Control<T>(string name) where T : Node => (T)typeof(QueryWorkbenchFrame)
                .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(frame)!;
            LineEdit OpenSettings()
            {
                ((Button)frame.FindChild("OpenSearchSettings", true, false)).ButtonPressed = true;
                return (LineEdit)frame.FindChild("RunOrigin", true, false);
            }
            void SetOrigin()
            {
                var input = OpenSettings();
                input.Text = "000000000179";
                input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
                var apply = (Button)frame.FindChild("RunOriginApply", true, false);
                Require(!apply.Disabled, "Manual seed is applicable");
                apply.EmitSignal(BaseButton.SignalName.Pressed);
                Require(store.CurrentNextCursorSeed == input.Text, "Manual seed applied");
            }
            async Task Search(int count, ulong expected)
            {
                string displayedSeed = OpenSettings().Text;
                Require(displayedSeed == Beta110SeedCodec.FormatOrdinal(expected), "Settings show the actual next seed");
                Control<SpinBox>("_targetCount").Value = count;
                string previous = store.Workspace.ResultBatchId;
                var start = Control<Button>("_start");
                Require(!start.Disabled, "Start button disabled");
                start.EmitSignal(BaseButton.SignalName.Pressed);
                frame.Visible = false;
                await Finish();
                frame.Visible = true;
                var request = store.ResultBatch?.Start;
                var history = store.ActiveHistory;
                Require(request is not null && previous != request.BatchId && request.ScanStartOrdinal == expected &&
                    store.Runtime.SessionResults.Count == count && history?.Progress?.MatchCount == count && history.Results.Count(r => r.SearchStartedAtUtc == request.StartedAtUtc &&
                    r.EffectiveValidationDisposition == SearchDisposition.Match) == count,
                    $"Expected {count} new matches at {expected}, got {request?.ScanStartOrdinal}, {history?.Progress?.MatchCount}: {Control<Label>("_status").Text}");
                receipts.Add(new { expected, displayedSeed, request!.ScanStartOrdinal, store.CurrentNextCursorOrdinal, count, history!.Id,
                    seeds = history.Results.Select(r => r.Seed).ToArray() });
            }
            try
            {
                if (phase == "library-create")
                {
                    Require(store.RecentQueries.Count == 0, "Fresh profile");
                    frame.RestoreDraft(a, true);
                    SetOrigin();
                    store.Presets.SaveUserPreset("A", "", [], frame.CapturePreset());
                    await Search(10, store.CurrentNextCursorOrdinal);
                    frame.RestoreDraft(a with { Ascension = 1 }, true);
                    await Search(3, store.CurrentNextCursorOrdinal);
                }
                else
                {
                    var first = store.RecentQueries.Single(h => h.Draft.Ascension == 0);
                    var second = store.RecentQueries.Single(h => h.Draft.Ascension == 1);
                    ulong next = second.Continuation!.NextOrdinal;
                    Require(next == store.CurrentNextCursorOrdinal && next != first.Continuation!.NextOrdinal, "B owns global position");
                    frame.LoadQueryHistory(first, "A");
                    await Search(10, next);
                    Require(first.Results.Select(r => r.Seed).Distinct().Count() == 20 && second.Results.Count == 3,
                        "A has 20 unique seeds and B has three");
                    frame.ShowCurrentSessionResults();
                    var rows = Control<VBoxContainer>("_resultRows");
                    var labels = rows.FindChildren("ResultSeed", "Label", true, false).OfType<Label>().Select(label => label.Text);
                    Require(labels.SequenceEqual(first.Results.Skip(10).Concat(first.Results.Take(10)).Select(row => row.Seed)),
                        "Results show all 20 seeds with the newest batch first");
                    var preset = store.Presets.GetAll().Single(p => p.Source == SearchPresetSource.User);
                    Require(store.QueriesForPreset(preset).Single().Results.Count == 20, "Preset sees both batches");
                    frame.ApplyPreset(preset);
                    await Search(1, store.CurrentNextCursorOrdinal);
                    frame.RestoreDraft(a, true);
                    await Search(1, store.CurrentNextCursorOrdinal);
                    Require(first.Results.Count == 22, "Recreated conditions resolve to A");
                    store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                    frame.LoadQueryHistory(first, "A");
                    Require(frame.CaptureDraft().Environment == SeedSearchEnvironment.Compatible &&
                        store.SearchEnvironment == SeedSearchEnvironment.Compatible &&
                        first.Draft.Environment == SeedSearchEnvironment.Ordinary && store.CurrentNextCursorOrdinal == store.Workspace.ResultContinuation!.NextOrdinal,
                        "Reloading conditions respects the selected environment and original receipt");
                    frame.ShowLastResults();
                    Require(Control<VBoxContainer>("_resultRows").FindChildren("ResultSeed", "Label", true, false).Count == 22,
                        "The same conditions can browse original results across environments");
                    store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                    frame.RestoreDraft(a, true);
                    SetOrigin();
                    await Search(1, store.CurrentNextCursorOrdinal);
                    Require(store.ActiveHistory!.Results.Single().Seed == first.Results.First().Seed, "Explicit rescan");
                    var origin = OpenSettings();
                    ((Button)frame.FindChild("RunOriginRandom", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                    Require(store.Cursor.PendingOriginChangeId.Length > 0 && origin.Text == store.CurrentNextCursorSeed,
                        "Random reset applies a new shared position");
                    next = store.CurrentNextCursorOrdinal;
                    var saved = store.ResultAction(first.Results.First(), first.Id);
                    library.Save(saved.Result.Seed, saved.Context!, "A", association: saved.Association,
                        resultProvenance: saved.Provenance, queryIntent: saved.Draft);
                    store.Presets.DeleteUserPreset(preset.Id);
                    Require(store.RecentQueries.Contains(first), "Preset deletion leaves history");
                    store.SetQueryHistoryLimit(1);
                    var reopened = new SearchWorkspace(directory, false);
                    Require(reopened.Workspace.QueryHistory.Count == 1 && reopened.CurrentNextCursorOrdinal == next &&
                        new SeedLibraryStore(directory, []).GetAll().Single().ResultProvenance?.SearchRecordId == first.Id,
                        "Pruning history preserves the next seed and the favorite");
                }
            }
            finally { frame.Free(); }
        }
        else if (phase == "create")
        {
            Require(!store.HasChosenSearchEnvironment, "Expected a fresh profile.");
            store.SetWorkbenchSearchMode("CPU");
            foreach (var mode in modes)
            {
                store.SetSearchEnvironment(mode);
                var shelf = SearchQuery.Empty with { RelicShopSequenceConditions =
                    [new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("RELIC", "BELT_BUCKLE")])] };
                var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 0, shelf,
                    AncientOptionConditionProfile.BroadDefault) { Environment = mode, UseFullUnlocks = true };
                Require(store.TrySetPersistentOrigin("000000000179", out _, out _), "Could not set search origin.");
                var feasibility = await store.Runtime.StartAsync(draft, runtime, 1, 2, host.GetTree());
                Require(!feasibility.IsImpossible, "Search rejected a valid shop filter.");
                await Finish();
                var history = store.Workspace.QueryHistory.Single(h => h.Draft.Environment == mode);
                var row = history.Results.First(r => r.EffectiveValidationDisposition == SearchDisposition.Match);
                var action = store.ResultAction(row, history.Id);
                Require(action.Context?.SearchEnvironment == mode && action.Draft?.Environment == mode &&
                    action.Provenance.SearchRecordId == history.Id, "Wrong source on the visible result action.");
                library.Save(row.Seed, action.Context!, "", association: action.Association,
                    resultProvenance: action.Provenance, queryIntent: action.Draft);
                receipts.Add(new { mode, row.Seed, history.Id, history.EnvironmentKnown, next = history.Continuation?.NextOrdinal });
            }
        }
        else if (phase == "reopen")
        {
            Require(store.SearchEnvironment == SeedSearchEnvironment.Compatible, "Preference did not survive restart.");
            foreach (var mode in modes)
            {
                var draft = store.LoadWorkbench(mode);
                var history = store.Workspace.QueryHistory.Single(h => h.Draft.Environment == mode);
                var favorite = library.GetAll().Single(f => f.Context?.SearchEnvironment == mode);
                Require(draft?.Environment == mode && history.AsPreset("Shop").Workbench?.Environment == mode &&
                    history.Context?.SearchEnvironment == mode && favorite.ResultProvenance?.SearchRecordId == history.Id &&
                    history.Continuation is not null, "Missing draft, preset, saved result, favorite or continuation source.");
                ulong next = store.CurrentNextCursorOrdinal;
                string id = history.Id;
                store.SetSearchEnvironment(mode);
                var frame = new QueryWorkbenchFrame(runtime, store);
                try
                {
                    frame.ApplyPreset(history.AsPreset("First shop"), render: false);
                    draft = frame.CaptureDraft();
                    Require(draft.Environment == mode && QueryHistoryIdentity.Key(draft) == history.QueryKey,
                        "The workbench loaded a different condition or environment from the saved preset.");
                }
                finally { frame.Free(); }
                var feasibility = await store.Runtime.StartAsync(draft, runtime, 1, 2, host.GetTree());
                var start = store.ResultBatch?.Start;
                Require(!feasibility.IsImpossible && start?.HistoryId == id &&
                    start.ScanStartOrdinal == next, "Search resumed the wrong source or cursor.");
                await Finish();
                receipts.Add(new { mode, id, favorite.Seed, resumedAt = next,
                    next = store.Workspace.QueryHistory.Single(h => h.Id == id).Continuation?.NextOrdinal });
            }
            if (workload.Length > 0)
            {
                var ownerQuery = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(workload).Query;
                var ownerDraft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10, ownerQuery,
                    AncientOptionConditionProfile.BroadDefault) { UseFullUnlocks = true, Environment = SeedSearchEnvironment.Ordinary };
                string? previousDirectory = System.Environment.GetEnvironmentVariable("RT2_PRODUCTION_REPLAY_EXPORT_DIR");
                System.Environment.SetEnvironmentVariable("RT2_PRODUCTION_REPLAY_EXPORT_DIR", Path.Combine(output, "ordinary-113"));
                try { _ = ownerDraft.Compile(runtime, out _); }
                finally { System.Environment.SetEnvironmentVariable("RT2_PRODUCTION_REPLAY_EXPORT_DIR", previousDirectory); }
            }
        }
        else throw new ArgumentException("Expected create or reopen.");
        File.WriteAllText(Path.Combine(output, phase + ".json"), JsonSerializer.Serialize(new {
            process = System.Environment.ProcessId, module = typeof(WorkbenchSearchDraft).Module.ModuleVersionId, receipts }));

        async Task Finish()
        {
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (store.Runtime.HasSearchInFlight)
            {
                if (DateTime.UtcNow >= deadline) throw new TimeoutException("Seed environment search did not finish.");
                store.Runtime.Tick(.016);
                await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            store.FlushWorkspace();
        }
    }
}
