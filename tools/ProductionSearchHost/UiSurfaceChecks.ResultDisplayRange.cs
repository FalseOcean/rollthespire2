using System.Reflection;
using System.Text.Json;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckResultDisplayRanges(Node root, string output, ModRuntimeSnapshot runtime)
    {
        runtime = runtime with { Detection = new("0.114.0", "0.114.0", "beta", "ResultDisplayRange", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        string path = Path.Combine(output, "range-store");
        var store = new SearchWorkspace(path, false);
        var frame = new QueryWorkbenchFrame(runtime, store);
        var text = JsonUiTextProvider.CreateUi13("en");
        root.AddChild(frame);
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidDataException("Result range: " + message);
        }
        VBoxContainer Rows() => (VBoxContainer)typeof(QueryWorkbenchFrame).GetField("_resultRows",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(frame)!;
        IEnumerable<PanelContainer> Panels() => Rows().GetChildren().OfType<PanelContainer>();
        OptionButton Range() => (OptionButton)Rows().FindChild("RecordDisplayRange", true, false);
        void Select(RecordDisplayRange range)
        {
            var option = Range();
            int index = option.GetItemIndex((int)range);
            option.Select(index);
            option.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        }
        Button ButtonWith(Node owner, string caption) => owner.FindChildren("*", "Button", true, false)
            .OfType<Button>().Single(button => button.Text == caption);
        string State() => JsonSerializer.Serialize(new {store.Workspace,store.Cursor}, ProductionSearchReplay.JsonOptions);
        try
        {
            frame.Refresh("en", text);
            frame.ShowLastResults();
            var request = frame.CaptureDraft().WithoutEditorSnapshots();
            frame.RestoreDraft(request with { UseFullUnlocks = true, Query = request.Query with {
                OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones) } }, render: false);
            frame.ShowLastResults();
            var draft = frame.CaptureDraft();
            var captured = SeedLibraryContextCapture.ForSearch(draft, runtime);
            var env = store.Environment;
            Check(Range().GetSelectedId() == (int)RecordDisplayRange.SameRules && !Panels().Any(), "empty current-rules range opens the selector");
            SearchEnvironmentSignature Older(string version)
            {
                var older = env.Snapshot();
                older.GameVersionIdentity = version;
                older.Fingerprint = version;
                return older;
            }
            var samples = Enumerable.Range(0, 64).Select(index => index.ToString("D12")).ToArray();
            var reference = await frame.CheckSavedSeeds(draft, QueryHistoryIdentity.Key(draft), samples, CancellationToken.None);
            string seed = reference.First(pair => pair.Value.ValidationDisposition == SearchDisposition.Match).Key;
            string rejected = reference.First(pair => pair.Value.ValidationDisposition == SearchDisposition.NoMatch).Key;
            QueryHistoryEntry Archive(string version, SearchDisposition verdict, WorkbenchSearchDraft intent)
            {
                var archiveDraft = intent with { GameVersion = version };
                store.EnsureEnvironment(Older(version));
                // Register the fixture through the workspace so the history
                // checkpoint sees a new record, just as it does for a saved search.
                var record = store.EnsureQuery(archiveDraft, captured with { GameVersion = version });
                record.RunCount = 1;
                record.LastUsedAtUtc = DateTimeOffset.UtcNow;
                record.Results.Add(new() { Seed = seed, ValidationDisposition = verdict, QueryFingerprint = "fixture-" + version });
                return record;
            }
            var same = Archive("0.113.0", SearchDisposition.Unknown, draft);
            same.Results.Add(new() { Seed = rejected, ValidationDisposition = SearchDisposition.Unknown });
            var other = Archive("0.107.0", SearchDisposition.Match, draft);
            Archive("0.108.0", SearchDisposition.Match, draft with { Ascension = draft.Ascension == 0 ? 1 : 0 });
            store.EnsureEnvironment(env);
            store.PruneAndFlushQueryHistory();
            frame.ShowLastResults();
            string before = State();
            Check(Range().GetSelectedId() == (int)RecordDisplayRange.SameRules, "results default to current rules");
            Check(Panels().Count() == 2 && Panels().First().FindChildren("*", "Label", true, false).OfType<Label>().Any(
                label => label.Text.Contains(text.Get("workflow.validation_unknown"))), "same-rules includes its saved unverified seed");
            SearchResultAction? favorite = null, analyze = null;
            frame.FavoriteSeedRequested += action => favorite = action;
            frame.OpenResultRequested += browse => analyze = browse.Selected;
            void Inspect(PanelContainer panel, QueryHistoryEntry source)
            {
                ButtonWith(panel,"Favorite").EmitSignal(BaseButton.SignalName.Pressed);
                ButtonWith(panel,text.Get("integration.analyze")).EmitSignal(BaseButton.SignalName.Pressed);
                Check(favorite is not null && ReferenceEquals(favorite, analyze) && favorite.HistoryId == source.Id &&
                    favorite.Context?.GameVersion == source.Context!.GameVersion && favorite.Result.Context == favorite.Context &&
                    favorite.Provenance.RecordedEnvironment?.Fingerprint == source.EnvironmentSignature!.Fingerprint &&
                    favorite.Result.EffectiveValidationDisposition == source.Results[0].EffectiveValidationDisposition &&
                    favorite.Provenance.ValidationDisposition == source.Results[0].EffectiveValidationDisposition &&
                    favorite.Draft?.GameVersion == source.Draft.GameVersion, "actions retain original verdict and environment even with no per-row context");
            }
            async Task CheckCurrentVerdicts()
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(15))
                {
                    var labels = Panels().Select(panel => panel.FindChild("CurrentSeedCheck", true, false) as Label)
                        .Select(label => label?.Text).ToArray();
                    if (labels.Contains("Matches now") && labels.Contains("Ruled out now")) return;
                    await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                throw new InvalidDataException("Result range: visible current verdicts did not match the reference Exact outcomes");
            }
            await CheckCurrentVerdicts();
            foreach (var panel in Panels()) Inspect(panel, same);
            Select(RecordDisplayRange.All);
            Check(Panels().Count() == 3, "same seed has two original records; unrelated query stays out");
            foreach (var panel in Panels()) {
                ButtonWith(panel,"Favorite").EmitSignal(BaseButton.SignalName.Pressed);
                Inspect(panel, favorite!.HistoryId == same.Id ? same : other);
            }
            Check(State() == before && store.GetDisplayRange(RecordDisplayPage.History) == RecordDisplayRange.SameRules &&
                store.GetDisplayRange(RecordDisplayPage.Favorites) == RecordDisplayRange.SameRules,
                "scope and opening actions preserve original drafts, results, cursor and independent ranges");
            frame.Free();
            store = new SearchWorkspace(path, false);
            frame = new QueryWorkbenchFrame(runtime, store);
            root.AddChild(frame); frame.Refresh("en", text); frame.RestoreDraft(draft, render: false); frame.ShowLastResults();
            Check(Range().GetSelectedId() == (int)RecordDisplayRange.All && Panels().Count() == 3,
                "results range and both archive verdicts survive reopening with no current run");

            var prepared = store.PrepareResultWorkspace("live-range", draft, captured);
            var running = new UiPendingSession();
            store.Runtime.InstallStartedSession(running, "live-range", prepared);
            var receive = typeof(SearchWorkspace).GetMethod("RecordHistoryResult", BindingFlags.Instance | BindingFlags.NonPublic)!;
            for (int i = 0; i < 31; i++)
                receive.Invoke(store, [new PersistedSearchResult { Seed = i.ToString("D12"), Context = captured,
                    ValidationDisposition = SearchDisposition.Match }, prepared.History, prepared.Batch]);
            frame.ShowCurrentSessionResults();
            before = State();
            var progress = store.Runtime.Snapshot.Progress;
            Select(RecordDisplayRange.Current);
            Check(store.Runtime.Receiving && store.DisplayResults.Count == 31 && Panels().Count() == 30 && !Range().Disabled,
                "running session keeps all 31 results and exposes its range selector");
            ButtonWith(Rows(), "Next").EmitSignal(BaseButton.SignalName.Pressed);
            Check(Panels().Count() == 1, "active result beyond the disk limit is available on the next page");
            Select(RecordDisplayRange.All);
            ButtonWith(Rows(), "Next").EmitSignal(BaseButton.SignalName.Pressed);
            Check(Panels().Count() == 4 && store.DisplayResults.Count == 31 && before == State() && progress == store.Runtime.Snapshot.Progress,
                "archived rows stay outside active counters, saves, and cursor during a run");
            running.Finish();
            await CheckRecordDomainNotices(root, output, runtime, draft, captured, env);
            Console.WriteLine($"RESULT_DISPLAY_RANGE_PASS checks={checks};duplicateSeed=true;originalActions=true;running=true;persisted=true;currentMatch={seed};currentNoMatch={rejected}");
        }
        finally { if (GodotObject.IsInstanceValid(frame)) frame.Free(); }
    }
}
