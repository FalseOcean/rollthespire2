using System.Reflection;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    // Called by an initialized native UI host; no alternate off-tree execution
    // path, real search, or production-state write is involved.
    internal static async Task RunLibraryLifecycleChecksAsync(Node host, string output)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, flags)!.GetValue(instance)!;
        int checks = 0;
        void Check(bool condition, string message)
        { checks++; if (!condition) throw new InvalidOperationException("LIBRARY_LIFECYCLE " + message); }
        async Task Frames(int count)
        { for (int i = 0; i < count; i++) await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Ready(SeedLibraryCanvas library)
        {
            for (int i = 0; i < 1200 && !library.IsPresentationReady; i++) await Frames(1);
            Check(library.IsPresentationReady, "view reaches terminal presentation over actual frames");
            Check(!library.HasPresentationFailure, "completed view did not fail during presentation");
        }

        string state = Path.Combine(output, "library-lifecycle-state", Guid.NewGuid().ToString("N"));
        var persistence = new SearchWorkspace(state, false);
        // This fixture includes undated records from before environment tracking.
        persistence.SetDisplayRange(RecordDisplayPage.Favorites, RecordDisplayRange.All);
        persistence.SetDisplayRange(RecordDisplayPage.History, RecordDisplayRange.All);
        var entries = Enumerable.Range(0, 96).Select(i => new SeedLibraryEntry("lifecycle:" + i.ToString("D3"),
            SeedLibrarySource.Developer, "LIFECYCLE" + i.ToString("D3"), "", null, DateTimeOffset.UtcNow.AddSeconds(-i))
            { Title = "Lifecycle " + i.ToString("D3") }).ToArray();
        var store = new SeedLibraryStore(state, entries);
        var library = new SeedLibraryCanvas(store, persistence);
        Button[] Rows() => library.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(button => button.HasMeta("entry_id")).ToArray();
        var surface = new Control { Size = new Vector2(1500, 800) };
        host.AddChild(surface);
        try
        {
            Check(Rows().Length == 0 && !library.IsPresentationReady, "constructor queues first list rather than building rows off-tree");
            surface.AddChild(library); library.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            library.AttachOverlay(surface);
            await Frames(3);
            Check(Rows().Length < entries.Length && !library.IsPresentationReady, "initial list is bounded across real frames");
            library.Hide();
            int pausedRows = Rows().Length;
            await Frames(4);
            Check(Rows().Length == pausedRows && !library.IsPresentationReady, "hidden view pauses unfinished work");
            var filter = Field<LineEdit>(library, "_filter");
            filter.Text = "Lifecycle 095";
            filter.EmitSignal(LineEdit.SignalName.TextChanged, filter.Text);
            filter.Text = "Lifecycle 094";
            filter.EmitSignal(LineEdit.SignalName.TextChanged, filter.Text);
            library.Show(); await Ready(library);
            Check(Rows().Length == 1 && Rows()[0].GetMeta("entry_id").AsString() == "lifecycle:094",
                "superseded filter work never appends stale rows");
            filter.Text = ""; filter.EmitSignal(LineEdit.SignalName.TextChanged, filter.Text); await Ready(library);
            var rowIds = Rows().Select(row => row.GetInstanceId()).ToArray();
            Rows().Single(row => row.GetMeta("entry_id").AsString() == "lifecycle:090").EmitSignal(BaseButton.SignalName.Pressed);
            await Ready(library);
            Check(Rows().Select(row => row.GetInstanceId()).SequenceEqual(rowIds) &&
                Rows().Single(row => row.GetMeta("selected").AsBool()).GetMeta("entry_id").AsString() == "lifecycle:090",
                "detail selection retains every row instance and selected identity");

            var context = new SeedLibraryContext("0.111.0", Beta111Profile.Instance.ProfileId,
                WorldGameMode.Singleplayer, 0, []);
            library.OpenSave("LIFECYCLE094", context, "authored note", initialTitle: "authored title");
            var note = Field<SeedLibraryNoteOverlay>(library, "_note");
            Field<LineEdit>(note, "_titleInput").Text = "uncommitted title";
            Field<TextEdit>(note, "_note").Text = "uncommitted note";
            library.Refresh("en");
            await Frames(4);
            Check(note.IsOpen && Field<LineEdit>(note, "_titleInput").Text == "uncommitted title" &&
                Field<TextEdit>(note, "_note").Text == "uncommitted note" && !library.IsPresentationReady,
                "refresh preserves modal draft and pauses its presentation");
            library.CloseModal(); await Ready(library);
            Check(filter.Text.Length == 0 && Rows().Single(row => row.GetMeta("selected").AsBool())
                .GetMeta("entry_id").AsString() == "lifecycle:090", "language refresh preserves filter and selection");

            var conditions = SearchQuery.Empty with { RelicSequenceConstraints = Enumerable.Range(1, 40)
                .Select(i => new RelicSequenceSearchCondition(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, i,
                    new([BaseGameModelKeys.Relics.GoldenPearl], [], []))).ToArray() };
            var darv = new ModelKey("EVENT", "DARV");
            var preview = conditions with
            {
                LegacyNeow = conditions.LegacyNeow with { RequireNeowsBones = true },
                AncientBranches = [new(2, darv, [], [])]
            };
            Check(SeedLibraryCanvas.HistoryCandidates(preview).Select(pair => pair.Key).Take(3)
                .SequenceEqual([BaseGameModelKeys.Relics.NeowsBones, darv, BaseGameModelKeys.Relics.GoldenPearl]),
                "history icons follow opening, ancient and relic category order");
            var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 0,
                conditions, AncientOptionConditionProfile.BroadDefault);
            var query = new QueryHistoryEntry { Id = "lifecycle-history", QueryKey = "lifecycle-query", Draft = draft,
                RunCount = 1, LastUsedAtUtc = DateTimeOffset.UtcNow,
                Results = Enumerable.Range(0, 80).Select(i => new PersistedSearchResult { Seed = "HISTORY" + i.ToString("D3") }).ToList() };
            var imported = new QueryHistoryEntry { Id = "legacy:sample", Draft = draft,
                RunCount = 1, LastUsedAtUtc = query.LastUsedAtUtc };
            Check(SeedLibraryCanvas.HistoryStart(imported) is null, "migration time is not a search start");
            var earlier = query.LastUsedAtUtc.AddHours(-1);
            imported.Results.Add(new PersistedSearchResult { SearchStartedAtUtc = earlier });
            Check(SeedLibraryCanvas.HistoryStart(imported) == earlier &&
                SeedLibraryCanvas.HistoryStart(query) == query.LastUsedAtUtc, "imported and current search start sources");
            persistence.Workspace.QueryHistory.Add(query);
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            ShowAllLibraryRecords(library);
            for (int i = 0; i < 400 && library.FindChild("LibraryConditionSummary", true, false) is null; i++) await Frames(1);
            var summary = library.FindChild("LibraryConditionSummary", true, false);
            Check(summary is not null && !library.IsPresentationReady &&
                summary.FindChildren("*", "Label", true, false).Count < 40, "large authored condition summary is also bounded across frames");
            for (int i = 0; i < 400 && library.FindChild("HistoryResultRowHISTORY079", true, false) is null; i++) await Frames(1);
            Check(!library.IsPresentationReady && library.FindChildren("HistoryResultRow*", "HBoxContainer", true, false).Count < query.Results.Count,
                "history result controls are consumed in bounded batches after the default conditions");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Favorites); await Ready(library);
            Check(Rows().Length == entries.Length && library.FindChildren("HistoryResultRow*", "HBoxContainer", true, false).Count == 0,
                "section switch cancels pending detail rows without losing favorites");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            await Ready(library);
            var resultRows = library.FindChildren("HistoryResultRow*", "HBoxContainer", true, false);
            Check(resultRows.Count == query.Results.Count && resultRows[0].Name == "HistoryResultRowHISTORY079" &&
                resultRows[resultRows.Count - 1].Name == "HistoryResultRowHISTORY000", "all saved result identities arrive in original newest-first order");
            Check(library.FindChild("LibraryConditionSummary", true, false)!
                .FindChildren("*", "Label", true, false).OfType<Label>().Count(label => label.Text.StartsWith("R · ", StringComparison.Ordinal)) == 40,
                "resumable presentation preserves every authored condition alongside the results");

            library.RefreshEntries();
            surface.RemoveChild(library);
            Check(Field<object?>(library, "_presentation") is null && !library.IsPresentationReady &&
                Field<object?>(library, "_saveInformation") is null && Field<object?>(library, "_note") is null,
                "ExitTree releases queued data and modal references");
            library.QueueFree(); await Frames(3);
            Check(!GodotObject.IsInstanceValid(note), "view retirement releases owned sibling overlay");
            Console.WriteLine($"LibraryLifecycle checks={checks};PASS;deferredConstructor;boundedFrames;supersession;hide;selection;modalDraft;history;retirement");
        }
        finally
        {
            if (GodotObject.IsInstanceValid(library)) library.QueueFree();
            surface.QueueFree();
        }
    }

    // The same optional archived sample as --archived-history, rendered through the normal player entry.
    internal static async Task CheckArchivedHistoryLayoutAsync(Node host, string output, ModRuntimeSnapshot runtime, string sample)
    {
        string root = Path.Combine(output, "archived-layout-state", Guid.NewGuid().ToString("N"));
        string state = Path.Combine(root, "RolltheSpire2", "state");
        Directory.CreateDirectory(state);
        string sourceState = Path.Combine(sample, "RolltheSpire2", "state");
        foreach (string file in new[] { "search_workspace.json", "search_run_update.json", "search_cursor.json", "user_preferences.json" })
        {
            string source = Path.Combine(sourceState, file);
            if (File.Exists(source)) File.Copy(source, Path.Combine(state, file));
        }
        string records = Path.Combine(sourceState, "search_records");
        if (Directory.Exists(records))
            foreach (string file in Directory.EnumerateFiles(records, "*.json", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(state, Path.GetRelativePath(sourceState, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        var workspace = SearchWorkspace.Open(root);
        workspace.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        workspace.SetLanguageOverride("zh");
        MegaCrit.Sts2.Core.Localization.LocManager.Instance.SetLanguage("zhs");
        WorkspaceShell.InitializeSearchEvidenceOnMainThread();
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        var surface = new Control { Size = host.GetViewport().GetVisibleRect().Size };
        host.AddChild(surface);
        var shell = new WorkspaceShell();
        try
        {
            shell.InitializeWithPersistence(runtime, root); surface.AddChild(shell); shell.Open();
            var navigation = (Button)typeof(WorkspaceShell).GetField("_seeds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
            navigation.EmitSignal(BaseButton.SignalName.Pressed);
            var library = (SeedLibraryCanvas)shell.FindChild("SeedLibraryCanvas", true, false);
            ((Button)library.FindChild("SeedLibraryHistory", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            ShowAllLibraryRecords(library);
            async Task Until(Func<bool> ready, string step)
            {
                for (int i = 0; i < 1800 && !ready(); i++) await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!ready() || library.HasPresentationFailure) throw new InvalidOperationException("Archived history layout: " + step);
            }
            await Until(() => library.IsVisibleInTree() && library.IsPresentationReady, "open history");
            var rows = library.FindChildren("LibraryItem*", "Button", true, false).OfType<Button>()
                .ToDictionary(b => b.GetMeta("entry_id").AsString());
            if (workspace.Workspace.QueryHistory.Any(h => (h.RunCount > 0 || h.Results.Count > 0) && !rows.ContainsKey(h.Id)))
                throw new InvalidOperationException("History records are missing");
            var ids = File.ReadAllLines(Path.Combine(sample, "history-samples.txt"));
            var checker = library.CheckSavedSeeds!;
            foreach (var (id, expected, name) in new[] { (ids[0], "仍符合", "match"), (ids[1], "不符合", "miss") })
            {
                var record = workspace.Workspace.QueryHistory.Single(h => h.Id == id);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                library.CheckSavedSeeds = async (draft, key, seeds, cancel) =>
                {
                    var result = await checker(draft, key, seeds, cancel).ConfigureAwait(false);
                    await release.Task.WaitAsync(cancel).ConfigureAwait(false);
                    return result;
                };
                var selected = rows[id];
                foreach (var scroll in library.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>())
                    if (scroll.IsAncestorOf(selected)) scroll.EnsureControlVisible(selected);
                selected.EmitSignal(BaseButton.SignalName.Pressed);
                Label? Mark(string seed) => library.FindChild("HistorySeedStatus" + seed, true, false) as Label;
                await Until(() => library.IsPresentationReady && Mark(record.Results[^1].Seed) is not null, "show original rows");
                var mark = Mark(record.Results[^1].Seed)!;
                release.SetResult();
                await Until(() => library.IsPresentationReady && record.Results.All(r => Mark(r.Seed)?.Text == expected), id);
                if (!ReferenceEquals(mark, Mark(record.Results[^1].Seed))) throw new InvalidOperationException("Checking rebuilt the original row");
                var detail = (ScrollContainer)library.FindChild("LibraryDetailScroll", true, false);
                detail.EnsureControlVisible(mark);
                await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!mark.IsVisibleInTree() || !mark.GetGlobalRect().Intersects(detail.GetGlobalRect()) ||
                    !host.GetViewport().GetVisibleRect().Encloses(mark.GetGlobalRect()) || !selected.GetMeta("selected").AsBool())
                    throw new InvalidOperationException("History mark or selection is not visible: " + id);
                RenderingServer.ForceDraw();
                using var image = host.GetViewport().GetTexture().GetImage();
                if (image.SavePng(Path.Combine(output, $"history-{name}.png")) != Error.Ok) throw new IOException("Save history screenshot");
            }
            Console.WriteLine($"ArchivedHistoryLayout PASS;records={rows.Count};capture=match,miss");
        }
        finally { shell.CleanupForTopLevelClose(); surface.QueueFree(); }
    }
}
