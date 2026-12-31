using Godot;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private VBoxContainer? _runSearchPage;
    private Label _runSearchStatus = null!;
    private SearchMissNote? _runMissNote;
    private Button _runSearchStop = null!;
    private Button _runSearchRetrySave = null!;
    private VBoxContainer _runSearchRows = null!;
    private IUiTextProvider? _runSearchText;
    private string? _runSearchLanguage;
    private long _runSearchRevision = -1;
    private IReadOnlyList<PersistedSearchResult>? _runSearchResultSource;
    private string[] _runSearchStatusKeys = [];
    private bool _runSearchHasHistoricalTrialMatch;

    private void RefreshRunSearch()
    {
        var store = _persistence!;
        if (_runSearchPage is null)
        {
            _runSearchPage = new VBoxContainer { Name = "RunSearchMonitor" };
            _content.AddChild(_runSearchPage);
            _runSearchPage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _runSearchPage.AddThemeConstantOverride("separation", 12);
            var header = new HBoxContainer();
            _runSearchPage.AddChild(header);
            _runMissNote = new SearchMissNote(_palette.Label("", 16, true), _runSearchPage);
            _runSearchStatus = _palette.Label("", 20);
            _runSearchStatus.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _runSearchStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            header.AddChild(_runSearchStatus);
            _runSearchStop = _palette.Button("");
            _runSearchStop.Pressed += () => store.Runtime.Cancel();
            header.AddChild(_runSearchStop);
            _runSearchRetrySave = _palette.Button("");
            _runSearchRetrySave.Pressed += () => { store.FlushAll(); RefreshRunSearch(); };
            header.AddChild(_runSearchRetrySave);
            var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            _runSearchPage.AddChild(scroll);
            _runSearchRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            scroll.AddChild(_runSearchRows);
        }

        bool languageChanged = _runSearchLanguage != _languageCode;
        if (languageChanged)
        {
            _runSearchText = JsonUiTextProvider.CreateUi13(_languageCode);
            _runSearchLanguage = _languageCode;
        }
        var text = _runSearchText!;
        var runtime = store.Runtime;
        runtime.MarkBackgroundResultsViewed();
        var progress = runtime.SessionProgress;
        string state = runtime.Receiving ? "workflow.run_search.running" : progress?.State switch
        {
            SearchRunState.Completed => "integration.completed",
            null or SearchRunState.Idle => "workflow.run_search.empty",
            _ => "integration.stopped"
        };
        var rows = runtime.SessionResults;
        long revision = store.ResultsRevision;
        bool rowsChanged = revision != _runSearchRevision || !ReferenceEquals(rows, _runSearchResultSource);
        if (rowsChanged)
        {
            var statusKeys = new string[rows.Count];
            bool hasHistoricalTrialMatch = false;
            for (int index = 0; index < rows.Count; index++)
            {
                var result = rows[index];
                bool historical = store.IsHistoricalTrialMatch(result);
                hasHistoricalTrialMatch |= historical;
                statusKeys[index] = SearchResultValidationDisplay.StatusKey(result, historical);
            }
            _runSearchResultSource = rows;
            _runSearchStatusKeys = statusKeys;
            _runSearchHasHistoricalTrialMatch = hasHistoricalTrialMatch;
            _runSearchRevision = revision;
        }

        _runSearchStatus.Text = progress?.State == SearchRunState.Faulted
            ? PlayerIssueText.SearchStopped(text, progress) : text.Get(state);
        if (progress?.State == SearchRunState.Faulted && _runSearchPage.IsVisibleInTree()) runtime.MarkSearchFailureViewed();
        if (progress is not null)
        {
            double scale = store.ResultBatch?.Start?.Plan.EquivalentScanFactor ?? runtime.Snapshot.Eta?.EquivalentScanFactor ?? 1d;
            _runSearchStatus.Text += $"   {text.Get("workflow.scanned")} {progress.ScannedCount * scale:N0}";
            if (runtime.Receiving || !_runSearchHasHistoricalTrialMatch)
                _runSearchStatus.Text += "   " + text.Format("workflow.mixed_results_count", progress.MatchCount, progress.UnverifiedCandidateCount);
        }
        string? saveIssue = store.UnsavedSearchMessageKey;
        if (saveIssue is not null) _runSearchStatus.Text += "\n" + text.Get(saveIssue);
        _runSearchRetrySave.Text = text.Get("issues.retry_save");
        _runSearchRetrySave.Visible = saveIssue is not null && saveIssue != "issues.history_write_protected";
        _runSearchStop.Text = text.Get("integration.stop");
        _runSearchStop.Visible = runtime.Receiving;
        _runSearchStop.Disabled = progress?.CancellationRequested == true;
        _runMissNote?.Update(runtime, text, Professional && rows.Count == 0);
        if (!languageChanged && !rowsChanged) return;
        foreach (var child in _runSearchRows.GetChildren())
        {
            _runSearchRows.RemoveChild(child);
            child.QueueFree();
        }
        // This monitor renders the whole batch. Reuse resolved names for
        // this redraw only, including repeated targets across many seeds.
        var names = RuntimeGameContentNameResolver.Create(text.LanguageCode);
        for (int index = 0; index < rows.Count; index++)
        {
            var row = new HBoxContainer();
            var seed = rows[index].Seed;
            var label = _palette.Label(seed + " · " + text.Get(_runSearchStatusKeys[index]), 18);
            if (SearchResultValidationDisplay.RewardText(rows[index], text, names) is { Length: > 0 } pick)
            {
                label.Text += "\n" + pick;
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
            var copy = _palette.Button(text.Get("integration.copy"));
            var copiedRow = rows[index];
            copy.Pressed += () =>
            {
                DisplayServer.ClipboardSet(seed);
                Ui.Workspace.SearchResultFeedback.SeedCopied(seed, "InRunResults", _persistence?.Feedback, copiedRow);
            };
            row.AddChild(copy);
            _runSearchRows.AddChild(row);
        }
    }
}
