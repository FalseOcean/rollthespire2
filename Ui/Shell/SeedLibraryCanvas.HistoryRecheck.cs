using Godot;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    internal Func<WorkbenchSearchDraft, string, IReadOnlyList<string>, CancellationToken,
        Task<Dictionary<string, PersistedSearchResult>>>? CheckSavedSeeds { get; set; }
    private sealed class CheckGroup(string key, WorkbenchSearchDraft? draft)
    {
        internal readonly string Key = key;
        internal WorkbenchSearchDraft? Draft = draft;
        internal string UnavailableReason = "SavedQueryUnavailable";
        internal readonly HashSet<string> Seeds = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<(string Key, string Seed), PersistedSearchResult> _verdicts = new();
    // An explicit check belongs to one seed in the selected history. It must
    // not enroll an old search, its siblings or a different lobby in auto-checks.
    private readonly HashSet<string> _requestedHistorySeeds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _favoriteKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WorkbenchSearchDraft> _favoriteDrafts = new(StringComparer.Ordinal);
    private readonly Queue<CheckGroup> _waiting = new();
    private Task<Dictionary<string, PersistedSearchResult>>? _checking;
    private CheckGroup? _running;
    private CancellationTokenSource _checkCancel = new();
    private readonly SavedSeedLobbyWatch _checkLobby = new();
    private readonly HashSet<string> _lobbyQueryKeys = new(StringComparer.Ordinal);
    private string _checkEnvironment = "";
    private long _plannedRevision = -1;
    private bool _planNeeded = true, _verdictsChanged;
    private readonly Version? _currentGameVersion;
    private SavedSeedCheckWindow HistoryWindow(QueryHistoryEntry history, PersistedSearchResult result)
    {
        var saved = RecordDisplayEnvironment.ParseVersion(history.EnvironmentSignature?.GameVersionIdentity) ??
            RecordDisplayEnvironment.ParseVersion(history.Context?.GameVersion) ??
            RecordDisplayEnvironment.ParseVersion(result.Context?.GameVersion) ??
            RecordDisplayEnvironment.ParseVersion(history.Draft.GameVersion);
        return RecordDisplayEnvironment.CheckWindow(saved, _currentGameVersion);
    }

    private string CheckSeedLabel(SavedSeedCheckWindow window) => window switch
    {
        SavedSeedCheckWindow.Older => _labels.Get("library.older_version_check_now"),
        SavedSeedCheckWindow.Newer => _labels.Get("library.newer_version_check_now"),
        _ => _labels.Get("library.version_unknown_check_now")
    };

    private void SelectHistory(string id)
    {
        if (_selectedHistory == id) return;
        _selectedHistory = id;
        StopChecking();
        _planNeeded = true;
    }
    private bool HasCurrentView => _historyStore is not null && _section is LibrarySection.History or LibrarySection.Favorites;

    private string HistoryKey(QueryHistoryEntry history) => history.QueryKey.Length > 0
        ? _historyStore!.NormalizeQueryKey(history.QueryKey) : QueryHistoryIdentity.Key(history.Draft);

    private IEnumerable<QueryHistoryEntry> HistoriesInScope() => _sourceHistoryId.Length > 0
        ? _historyStore!.Workspace.QueryHistory.Where(record => record.Id == _sourceHistoryId)
        : _queryFilter is null ? _historyStore!.Workspace.QueryHistory : _historyStore!.QueriesForPreset(_queryFilter);

    private IEnumerable<string> LinkedKeys(SeedLibraryEntry entry)
    {
        var keys = entry.QueryKeys.Concat(entry.QueryAssociations.Select(link => link.QueryKey));
        if (entry.ResultProvenance is { AppliesToCurrentContext: true } origin)
        {
            var source = _historyStore!.Workspace.QueryHistory.FirstOrDefault(q => q.Id == origin.SearchRecordId);
            if (source is not null) keys = keys.Append(HistoryKey(source));
            else if (origin.SourceQueryKey.Length > 0) keys = keys.Append(origin.SourceQueryKey);
            else if (!origin.IsUnfiltered && !keys.Any())
                keys = keys.Append("missing-source:" + (origin.SearchRecordId.Length > 0 ? origin.SearchRecordId : entry.Id));
        }
        return keys.Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => _historyStore!.NormalizeQueryKey(key)).Distinct(StringComparer.Ordinal);
    }

    private WorkbenchSearchDraft? FindLinkedDraft(string key) =>
        _historyStore?.Workspace.QueryHistory.FirstOrDefault(q => HistoryKey(q) == key)?.Draft ??
        _historyStore?.PresetsForQuery(key).FirstOrDefault(p => p.Workbench is not null)?.Workbench ??
        _historyStore?.Presets.GetAll().FirstOrDefault(p => p.Source == SearchPresetSource.BuiltIn &&
            p.Workbench is not null && _historyStore.QueryKeyForPreset(p) == key)?.Workbench;

    private void ResetChecks()
    {
        StopChecking(); _verdicts.Clear(); _favoriteKeys.Clear(); _favoriteDrafts.Clear(); _lobbyQueryKeys.Clear();
        _planNeeded = true; _verdictsChanged = false; _plannedRevision = -1;
        _checkEnvironment = CheckEnvironment();
    }

    private string CheckEnvironment() => _historyStore is null ? "" :
        $"{_historyStore.SearchEnvironment}/{_historyStore.CurrentEnvironmentFingerprint}";

    private void StopChecking()
    {
        _checkCancel.Cancel(); _checkCancel.Dispose(); _checkCancel = new();
        _checking = null; _running = null; _waiting.Clear();
        _requestedHistorySeeds.Clear();
        _checkSharedSeed = false;
    }

    private void PlanChecks()
    {
        var groups = new Dictionary<string, CheckGroup>(StringComparer.Ordinal);
        var wanted = new HashSet<(string Key, string Seed)>();
        void Add(string key, string seed, WorkbenchSearchDraft? draft, string? issue = null)
        {
            if (draft is not null && SavedSeedLobbyWatch.UsesLiveSeats(draft))
            {
                if (_lobbyQueryKeys.Count == 0) _checkLobby.Changed(this, 0, finishing: true);
                _lobbyQueryKeys.Add(key);
            }
            wanted.Add((key, seed));
            if (_verdicts.ContainsKey((key, seed))) return;
            if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = new(key, draft));
            group.Draft ??= draft;
            if (issue is not null) group.UnavailableReason = issue;
            group.Seeds.Add(seed);
        }
        if (_section == LibrarySection.History)
        {
            if (HistoriesInScope().FirstOrDefault(q => q.Id == _selectedHistory) is { } record)
            {
                string key = HistoryKey(record);
                foreach (var result in record.Results)
                    if (HistoryWindow(record, result) == SavedSeedCheckWindow.Recent || _requestedHistorySeeds.Contains(result.Seed))
                        Add(key, result.Seed, record.Draft);
            }
        }
        else if (_section == LibrarySection.Presets)
        {
            if (_checkSharedSeed && _sharedSeed is { } seed && _sharePreview?.Workbench is { } intent)
                Add(QueryHistoryIdentity.Key(intent), seed, intent);
        }
        else
        {
            _favoriteKeys.Clear();
            _favoriteDrafts.Clear();
            var sources = new Dictionary<string, WorkbenchSearchDraft?>(StringComparer.Ordinal);
            foreach (var entry in _store.GetAll().Where(e => e.Source == SeedLibrarySource.User && FavoriteInRange(e)))
            {
                var keys = LinkedKeys(entry).ToArray();
                _favoriteKeys[entry.Id] = keys;
                foreach (var key in keys)
                {
                    if (!sources.TryGetValue(key, out var draft)) sources[key] = draft = FindLinkedDraft(key);
                    string? issue = null;
                    if (draft is null && entry.SavedQueries.FirstOrDefault(p =>
                        _historyStore!.NormalizeQueryKey(p.Key) == key).Value is { ValueKind: not JsonValueKind.Undefined } raw)
                    {
                        try { sources[key] = draft = SeedLibraryStore.ReadSavedQuery(raw); }
                        catch (JsonException ex)
                        {
                            issue = "SavedQueryUnreadable";
                            RuntimeIssueLedger.Current.Record(ex, issue, nameof(SeedLibraryStore),
                                "ReadSavedQuery", "runtime.issue.manual_validation_failed", correlationId: entry.Id + "/" + key);
                        }
                    }
                    if (draft is not null) _favoriteDrafts[key] = draft;
                    Add(key, entry.Seed, draft, issue);
                }
            }
        }
        _waiting.Clear();
        foreach (var group in groups.Values) _waiting.Enqueue(group);
        if (_section == LibrarySection.Favorites)
            foreach (var old in _verdicts.Keys.Where(k => !wanted.Contains(k)).ToArray()) _verdicts.Remove(old);
        _plannedRevision = _historyStore!.ResultsRevision;
        _planNeeded = false;
        _verdictsChanged = true;
    }

    private void PollRecheck(double delta)
    {
        if (!HasCurrentView)
        {
            if (_section != LibrarySection.Presets || _sharedSeed is null || _selectedPreset != _sharePreview?.Id)
            {
                if (_checkSharedSeed) StopChecking();
                return;
            }
        }
        if (_checkEnvironment != CheckEnvironment()) { ResetChecks(); _verdictsChanged = true; }
        if (_lobbyQueryKeys.Count > 0 && _checkLobby.Changed(this, delta, _checking?.IsCompleted == true))
        {
            StopChecking();
            foreach (var key in _verdicts.Keys.Where(k => _lobbyQueryKeys.Contains(k.Key)).ToArray())
                _verdicts.Remove(key);
            _planNeeded = _verdictsChanged = true;
        }
        if (_checking is { IsCompleted: true } completed)
        {
            var group = _running!;
            try { FinishGroup(group, completed.GetAwaiter().GetResult(), "SavedSeedResultMissing"); }
            catch (Exception ex) { FailGroup(group, ex); }
            _checking = null; _running = null;
        }
        if (_checking is null)
        {
            if (_planNeeded || _plannedRevision != _historyStore!.ResultsRevision) PlanChecks();
            if (_waiting.TryDequeue(out var group))
            {
                if (group.Draft is null || CheckSavedSeeds is null)
                    FinishGroup(group, null, group.Draft is null ? group.UnavailableReason : "CurrentCheckUnavailable");
                else try
                {
                    _running = group;
                    _checking = CheckSavedSeeds(group.Draft, group.Key, group.Seeds.ToArray(), _checkCancel.Token);
                    // A navigation can retire the task before its next UI poll.
                    _ = _checking.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
                catch (Exception ex) { _running = null; FailGroup(group, ex); }
            }
        }
        if (_verdictsChanged && _section == LibrarySection.History)
        {
            _verdictsChanged = false;
            foreach (var update in _historyRowUpdates) update();
        }
        else if (_verdictsChanged && _presentation is null)
        {
            _verdictsChanged = false;
            RequestPresentation(refreshList: _section != LibrarySection.Presets);
        }
    }

    private void FailGroup(CheckGroup group, Exception ex)
    {
        RuntimeIssueLedger.Current.Record(ex, "SavedSeedQueryCheckFailed", nameof(SeedLibraryCanvas),
            "CheckSavedQuery", "runtime.issue.manual_validation_failed", correlationId: group.Key);
        FinishGroup(group, null, "SavedSeedRecheckFailed");
    }

    private void FinishGroup(CheckGroup group, Dictionary<string, PersistedSearchResult>? results, string issue)
    {
        foreach (var seed in group.Seeds)
            _verdicts[(group.Key, seed)] = results?.GetValueOrDefault(seed) ?? new PersistedSearchResult
                { Seed = seed, ValidationDisposition = SearchDisposition.Unknown, ValidationIssue = issue };
        _verdictsChanged = true;
    }

    private string CurrentCheckStatus(PersistedSearchResult result) => result.ValidationDisposition switch
    {
        SearchDisposition.Match => _labels.Get("library.history.still_matches"),
        SearchDisposition.NoMatch => _labels.Get("library.ruled_out_now"),
        _ => IssueText("issues.library_check_unconfirmed")
    };
}
