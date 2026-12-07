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
    private readonly Dictionary<string, string[]> _favoriteKeys = new(StringComparer.Ordinal);
    private readonly Queue<CheckGroup> _waiting = new();
    private Task<Dictionary<string, PersistedSearchResult>>? _checking;
    private CheckGroup? _running;
    private CancellationTokenSource _checkCancel = new();
    private readonly SavedSeedLobbyWatch _checkLobby = new();
    private readonly HashSet<string> _lobbyQueryKeys = new(StringComparer.Ordinal);
    private string _checkEnvironment = "";
    private long _plannedRevision = -1;
    private bool _planNeeded = true, _verdictsChanged;
    private int _totalChecks;
    private readonly Version? _currentGameVersion;
    private SavedSeedCheckWindow HistoryWindow(QueryHistoryEntry history, PersistedSearchResult result)
    {
        var saved = RecordDisplayEnvironment.ParseVersion(history.EnvironmentSignature?.GameVersionIdentity) ??
            RecordDisplayEnvironment.ParseVersion(history.Context?.GameVersion) ??
            RecordDisplayEnvironment.ParseVersion(result.Context?.GameVersion) ??
            RecordDisplayEnvironment.ParseVersion(history.Draft.GameVersion);
        return RecordDisplayEnvironment.CheckWindow(saved, _currentGameVersion);
    }

    private string UncheckedLabel(SavedSeedCheckWindow window) => window switch
    {
        SavedSeedCheckWindow.Older => T("旧版本 · 未核验", "Older version · Not checked"),
        SavedSeedCheckWindow.Newer => T("较新版本 · 未核验", "Newer version · Not checked"),
        _ => T("版本未知 · 未核验", "Version unknown · Not checked")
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
        StopChecking(); _verdicts.Clear(); _favoriteKeys.Clear(); _lobbyQueryKeys.Clear();
        _planNeeded = true; _verdictsChanged = false; _totalChecks = 0; _plannedRevision = -1;
        _checkEnvironment = CheckEnvironment();
    }

    private string CheckEnvironment() => _historyStore is null ? "" :
        $"{_historyStore.SearchEnvironment}/{_historyStore.CurrentEnvironmentFingerprint}";

    private void StopChecking()
    {
        _checkCancel.Cancel(); _checkCancel.Dispose(); _checkCancel = new();
        _checking = null; _running = null; _waiting.Clear();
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
            if (HistoriesInScope().FirstOrDefault(q => q.Id == _selectedHistory && HistoryInRange(q)) is { } record)
            {
                string key = HistoryKey(record);
                foreach (var result in record.Results)
                    if (HistoryWindow(record, result) == SavedSeedCheckWindow.Recent) Add(key, result.Seed, record.Draft);
            }
        }
        else
        {
            _favoriteKeys.Clear();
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
                    Add(key, entry.Seed, draft, issue);
                }
            }
        }
        _waiting.Clear();
        foreach (var group in groups.Values) _waiting.Enqueue(group);
        if (_section == LibrarySection.Favorites)
            foreach (var old in _verdicts.Keys.Where(k => !wanted.Contains(k)).ToArray()) _verdicts.Remove(old);
        _totalChecks = wanted.Count;
        _plannedRevision = _historyStore!.ResultsRevision;
        _planNeeded = false;
        _verdictsChanged = true;
        UpdateCheckStatus();
    }

    private void PollRecheck(double delta)
    {
        if (!HasCurrentView) return;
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
            RequestPresentation(refreshList: true);
        }
    }

    private void FailGroup(CheckGroup group, Exception ex)
    {
        RuntimeIssueLedger.Current.Record(ex, "SavedSeedQueryCheckFailed", nameof(SeedLibraryCanvas),
            "CheckSavedQuery", "runtime.issue.manual_validation_failed", correlationId: group.Key);
        FinishGroup(group, null, ex.Message);
    }

    private void FinishGroup(CheckGroup group, Dictionary<string, PersistedSearchResult>? results, string issue)
    {
        foreach (var seed in group.Seeds)
            _verdicts[(group.Key, seed)] = results?.GetValueOrDefault(seed) ?? new PersistedSearchResult
                { Seed = seed, ValidationDisposition = SearchDisposition.Unknown, ValidationIssue = issue };
        _verdictsChanged = true;
        UpdateCheckStatus();
    }

    private string CurrentCheckStatus(PersistedSearchResult result) => result.ValidationDisposition switch
    {
        SearchDisposition.Match => T("当前命中", "Matches now"),
        SearchDisposition.NoMatch => T("当前不符", "Ruled out now"),
        _ => IssueText("issues.library_check_unconfirmed")
    };
}
