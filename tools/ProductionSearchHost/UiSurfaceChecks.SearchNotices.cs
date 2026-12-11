using System.Reflection;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckSearchNotices(Node root, string output, ModRuntimeSnapshot runtime)
    {
        runtime = runtime with { Detection = new("0.114.0", "0.114.0", "beta", "SearchNotices", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        int checks = 0;
        foreach (var language in new[] { "zh", "en" })
        {
            var path = Path.Combine(output, "state-" + language);
            var store = new SearchWorkspace(path, false);
            var frame = new QueryWorkbenchFrame(runtime, store);
            root.AddChild(frame);
            var text = JsonUiTextProvider.CreateUi13(language);
            void Check(bool ok, string reason)
            {
                if (!ok) throw new InvalidDataException(language + ": " + reason);
                checks++;
            }
            async Task Frames()
            {
                for (int i = 0; i < 3; i++)
                    await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            async Task Shot(string name)
            {
                await Frames();
                using var image = root.GetViewport().GetTexture().GetImage();
                Check(image.SavePng(Path.Combine(output, name + "-" + language + ".png")) == Error.Ok, "screenshot");
            }
            try
            {
                frame.Refresh(language, text);
                frame.ShowLastResults();
                var draft = frame.CaptureDraft();
                var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
                var first = store.PrepareResultWorkspace("A", draft, context);
                store.BindPreparedResultWorkspace(first);
                var receive = typeof(SearchWorkspace).GetMethod("RecordHistoryResult", flags)!;
                void Row(int index, SearchDisposition verdict) => receive.Invoke(store,
                    [new PersistedSearchResult { Seed = index.ToString("D12"), Context = context, ValidationDisposition = verdict,
                        ExecutionWarnings = verdict == SearchDisposition.Match ? ["GpuInitializationUnavailable;stage=fixture"] : [] },
                        first.History, first.Batch]);
                Row(1, SearchDisposition.Match);
                var finished = new SearchProgressSnapshot(SearchRunState.Completed, 20, 1, 20, 1, 1, 20,
                    SearchDisposition.Match, "", false) { CleanupIssue = "fixture-cleanup" };
                store.SaveCheckpoint(finished, null, 20, targetHistory: first.History, targetBatch: first.Batch);
                store.FlushWorkspace();
                frame.ShowCurrentSessionResults();
                var footer = (Label)typeof(QueryWorkbenchFrame).GetField("_status", flags)!.GetValue(frame)!;
                var rows = (VBoxContainer)typeof(QueryWorkbenchFrame).GetField("_resultRows", flags)!.GetValue(frame)!;
                bool LabelWith(string s) => rows.FindChildren("*", "Label", true, false).OfType<Label>()
                    .Any(label => label.IsVisibleInTree() && label.Text.Contains(s, StringComparison.Ordinal));
                bool ButtonWith(string s) => rows.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Any(button => button.IsVisibleInTree() && button.Text.Contains(s, StringComparison.Ordinal));
                await Shot("finished");
                var explain = (Button)frame.FindChild("ExplainSearchIssue", true, false);
                var explanation = (Label)frame.FindChild("SearchIssueExplanation", true, false);
                Check(!explain.IsVisibleInTree() && !explanation.IsVisibleInTree(), "no explanation on normal completion");
                Check(footer.Text.Length == 0 && LabelWith("000000000001") && ButtonWith(text.Get("integration.copy")) &&
                    !ButtonWith(text.Get("workflow.execution_warning")) && !LabelWith(text.Format("workflow.result_history_limit", 30)),
                    "normal completion shows the seed and its actions without maintenance messages");
                for (int index = 2; index <= 31; index++) Row(index, index == 2 ? SearchDisposition.Unknown : SearchDisposition.Match);
                var pending = new SearchPendingCandidate(87, "000000000087", "CandidateCheck", "fixture", "fixture-original-cause",
                    "A", "snapshot-A", DateTimeOffset.UtcNow);
                var continuation = new SearchContinuationSnapshot("A", "snapshot-A", 88, [pending], []);
                store.SaveCheckpoint(finished, continuation, 88, targetHistory: first.History, targetBatch: first.Batch);
                frame.ShowCurrentSessionResults();
                await Frames();
                Check(LabelWith(text.Format("workflow.result_history_limit", 30)) && ButtonWith(pending.Seed), "history limit and pending seed");
                Check(!LabelWith(text.Get("workflow.validation_unknown")), "thirty confirmed results fill the first page");
                var nextPage = rows.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Single(button => button.IsVisibleInTree() && button.Text == (language == "zh" ? "下一页" : "Next"));
                nextPage.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames();
                Check(LabelWith(text.Get("workflow.validation_unknown")) && !LabelWith(text.Get("workflow.incomplete_warning")),
                    "the unverified seed remains accessible on the next page");
                store.FlushWorkspace();
                var other = draft with { Ascension = draft.Ascension == 0 ? 1 : 0 };
                var second = store.PrepareResultWorkspace("B", other, context);
                store.BindPreparedResultWorkspace(second);
                frame.ShowCurrentSessionResults();
                Check(!ButtonWith(pending.Seed) && !LabelWith(text.Format("workflow.pending_count", 1)), "next search has no old pending row");
                store.ActivateQueryResults(draft);
                frame.ShowCurrentSessionResults();
                Check(ButtonWith(pending.Seed), "original record restores pending seed");
                var details = rows.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains(pending.Seed));
                details.EmitSignal(BaseButton.SignalName.Pressed);
                Check(LabelWith(text.Get("issues.candidate_resume")), "expanded seed explains how to retry");
                store.ReturnToLastSearchResults();
                frame.ShowCurrentSessionResults();
                Check(store.ActiveHistory?.Id == second.History?.Id && !ButtonWith(pending.Seed),
                    "returning from a browsed record opens the original execution's results");
                first = store.PrepareResultWorkspace("A", draft, context);
                store.BindPreparedResultWorkspace(first);
                store.SaveCheckpoint(finished with { State = SearchRunState.Faulted, FailedFilter = "N.Neow" },
                    continuation, 88, targetHistory: first.History, targetBatch: first.Batch);
                store.FlushWorkspace();
                frame.ShowCurrentSessionResults();
                await Shot("stopped");
                Check(footer.Text == text.Format("issues.search_filter_stopped", text.Get("query.domain.neow")),
                    "a stopped filter has one localized cause");
                explain.EmitSignal(BaseButton.SignalName.Pressed);
                Check(explanation.IsVisibleInTree() &&
                    explanation.Text == text.Format("issues.search_filter_stopped.detail", text.Get("query.domain.neow")),
                    "unknown root cause is not attributed to the GPU");
                store.SaveCheckpoint(finished with { State = SearchRunState.Faulted, FailedFilter = "N.Neow", GpuDeviceReleased = true,
                    FailureCode = "FamilyExecutionFault:ObjectDisposedException:fixture" },
                    continuation, 88, targetHistory: first.History, targetBatch: first.Batch);
                frame.ShowCurrentSessionResults();
                await Frames();
                Check(!explanation.IsVisibleInTree(), "a changed cause starts collapsed");
                explain.EmitSignal(BaseButton.SignalName.Pressed);
                await Shot("gpu-explanation");
                Check(explanation.IsVisibleInTree() && explanation.Text == text.Get("issues.gpu_device_released.detail"),
                    "confirmed GPU device release explains effect and recovery");
                var records = new SearchHistoryFiles(Path.Combine(path, "RolltheSpire2", "state"), new());
                var recordId = first.History!.Id;
                var recordPath = records.StateFile(recordId, store.Workspace.HistoryFiles![recordId]);
                using (var locked = new FileStream(recordPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
                {
                    Row(32, SearchDisposition.Match);
                    store.SaveCheckpoint(finished, continuation, 88, targetHistory: first.History, targetBatch: first.Batch);
                    store.FlushWorkspace();
                    await Shot("save-risk");
                    var retry = (Button)frame.FindChild("RetrySearchSave", true, false);
                    var dock = (Control)frame.FindChild("SearchStatus", true, false);
                    explain.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(explanation.IsVisibleInTree() && explanation.Text == text.Get("issues.progress_save_failed.detail"),
                        "save risk explains what survives a restart");
                    Check(footer.Text.Contains(text.Get("issues.progress_save_failed")) && retry.IsVisibleInTree() &&
                        retry.Size.X >= retry.GetThemeFont("font").GetStringSize(retry.Text, fontSize: retry.GetThemeFontSize("font_size")).X + 16 &&
                        dock.GetGlobalRect().Encloses(retry.GetGlobalRect()) &&
                        !new SearchWorkspace(path, false).DisplayResults.Any(r => r.Seed == "000000000032"),
                        "new seed is at risk and the retry button fits in the visible dock");
                }
                ((Button)frame.FindChild("RetrySearchSave", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                Check(store.UnsavedSearchMessageKey is null && !footer.Text.Contains(text.Get("issues.progress_save_failed")),
                    "retry clears the save warning immediately");
                Check(!explain.IsVisibleInTree() && !explanation.IsVisibleInTree(), "recovery also clears the explanation");
                Check(new SearchWorkspace(path, false).DisplayResults.Any(r => r.Seed == "000000000032"),
                    "new seed reopens from disk after clicking retry");
            }
            finally { frame.Free(); }
        }
        Console.WriteLine($"SEARCH_NOTICES_PASS checks={checks}");
    }
}
