using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Ui.Persistence;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    private const string RunFileName = "search_run_update.json";
    private readonly List<PersistedSearchResult> _receivedSinceWorkspace = [];
    private bool _cursorBackedByCommit;
    private ulong? _coverageStart, _scannedThrough;

    private void RestoreSearchCheckpoint()
    {
        var bookmark = _cursor;
        var committed = _workspace.CommittedCursor;
        if (committed is null)
        {
            // Only the original standalone cursor predates an owning workspace.
            if (!string.IsNullOrEmpty(bookmark.CheckpointId)) _cursor = new();
            return;
        }
        if ((_workspace.HistoryFiles is null || _workspace.ActiveHistoryId.Length == 0) &&
            !string.IsNullOrEmpty(committed.CheckpointId) && Load(RunFileName, ReadRunUpdate) is { } run &&
            run.WorkspaceId == committed.CheckpointId && run.BatchId == _workspace.ResultBatchId &&
            run.HistoryId == _workspace.ActiveHistoryId && (run.HistoryId.Length == 0 || ActiveHistory is not null))
        {
            var history = ActiveHistory;
            var rows = history?.Results ?? _workspace.Results;
            foreach (var row in run.Received)
            {
                rows.RemoveAll(previous => previous.Seed == row.Seed);
                rows.Add(row);
            }
            if (rows.Count > ResultsPerQuery) rows.RemoveRange(0, rows.Count - ResultsPerQuery);
            _receivedSinceWorkspace.AddRange(run.Received);
            if (history is not null)
            {
                history.Continuation = run.Continuation;
                history.Progress = run.Progress;
                history.ElapsedSeconds = run.ElapsedSeconds;
                history.SeedCoverage = run.SeedCoverage;
                if (run.Continuation?.MapSearch is { } scan) StoreMapScan(history, scan);
            }
            _workspace.ResultContinuation = run.Continuation;
            _workspace.ResultProgress = run.Progress;
            _workspace.LatestSearchFeedback = run.Feedback;
            committed = run.Cursor;
        }
        // A bookmark from before a result, a new search, or an origin change
        // committed with that search cannot advance a different delivery ledger.
        if (string.IsNullOrEmpty(committed.CheckpointId) || bookmark.CheckpointId != committed.CheckpointId ||
            bookmark.NextCursor >= Beta110SeedCodec.SpaceSize || bookmark.Position?.NextOrdinal > Beta110SeedCodec.SpaceSize &&
            _workspace.ResultContinuation?.UsesMappedOrdinals != true)
        {
            _cursor = CopyCursor(committed);
            return;
        }
        if (bookmark.Position is not { } position) return;
        var active = ActiveHistory;
        if (_workspace.ResultContinuation is { } saved && position.NextOrdinal is { } next)
        {
            var map = saved.MapSearch;
            if (map is not null)
            {
                map = map with { EndOrdinalExclusive = next, ObservedProposalCalls = position.MapCalls,
                    ObservedProposalInputs = position.MapInputs };
                if (active is not null) StoreMapScan(active, map);
            }
            _workspace.ResultContinuation = saved with { NextOrdinal = next, MapSearch = map };
            if (active is not null) active.Continuation = _workspace.ResultContinuation;
        }
        if (_workspace.ResultProgress is { } progress)
        {
            _workspace.ResultProgress = progress with { ScannedCount = position.ScannedCount, ElapsedSeconds = position.ElapsedSeconds };
            if (active is not null) active.Progress = _workspace.ResultProgress;
            if (_workspace.LatestSearchFeedback is { } feedback && feedback.BatchId == _workspace.ResultBatchId)
                feedback.Checkpoint(_workspace.ResultProgress, _workspace.ResultContinuation, position.ScannedThrough, feedback.ExecutionPlanId);
        }
        _coverageStart = position.Start;
        _scannedThrough = position.ScannedThrough;
        if (active is not null)
        {
            _changedHistories.Add(active.Id); // Preserve this frontier when the global bookmark moves to another search.
            active.ElapsedSeconds = position.HistorySeconds;
            if (_coverageStart is { } start && _scannedThrough is { } end)
                (active.SeedCoverage ??= new()).Add(start, end);
        }
    }

    private SearchRunUpdate ReadRunUpdate(string path)
    {
        var run = ReadDocument<SearchRunUpdate>(path, _json);
        if (string.IsNullOrEmpty(run.WorkspaceId) || run.HistoryId is null || run.BatchId is null ||
            run.Cursor is not { CheckpointId.Length: > 0 } || run.Cursor.NextCursor >= Beta110SeedCodec.SpaceSize ||
            run.Received is null || run.Received.Any(row => string.IsNullOrEmpty(row?.Seed)) ||
            run.Continuation is { } saved && (saved.NextOrdinal > Beta110SeedCodec.SpaceSize && !saved.UsesMappedOrdinals ||
                saved.PendingCandidates is null || saved.PublishedOrdinals is null ||
                saved.PendingCandidates.Any(pending => pending is null)))
            throw new InvalidDataException("UnreadableSearchRunUpdate");
        return run;
    }

    private void FlushSearchCheckpoint(bool background)
    {
        _workspaceDirtyAge = 0;
        if (!_workspaceDirty && !_runDirty && !_cursorDirty) return;
        if (_unreadableDocuments.Contains(RunFileName) || _unreadableDocuments.Contains(WorkspaceFileName)) return;
        var owner = _lastSearch ?? _workspace;
        var active = owner.QueryHistory.FirstOrDefault(h => h.Id == owner.ActiveHistoryId);
        bool archive = _workspaceDirty || owner.HistoryFiles is null || string.IsNullOrEmpty(owner.CommittedCursor?.CheckpointId);
        if (archive || _runDirty)
        {
            var committed = CopyCursor(_cursor);
            committed.CheckpointId = Guid.NewGuid().ToString("N");
            if (archive)
            {
                _workspaceDirty = true;
                if (!TryWrite(WorkspaceFileName, background, () => _historyFiles.WithLock(() => WriteSearchIndex(owner, active, committed)))) return;
                _changedHistories.Clear();
                _receivedSinceWorkspace.Clear();
            }
            else if (active is not null)
            {
                int slot = owner.HistoryFiles![active.Id];
                if (!TryWrite(RunFileName, background, () => _historyFiles.WithLock(() =>
                {
                    _historyFiles.VerifyCurrent(Path.Combine(_directory, WorkspaceFileName));
                    _historyFiles.VerifyCurrent(_historyFiles.StateFile(active.Id, slot));
                    _historyFiles.Save(active, SavedRun(owner, committed), slot);
                    _historyFiles.RetireUnused(active.Id, slot);
                }))) return;
                _changedHistories.Remove(active.Id);
                _receivedSinceWorkspace.Clear();
            }
            else
            {
                var update = new SearchRunUpdate(owner.CommittedCursor!.CheckpointId, owner.ResultBatchId,
                    owner.ActiveHistoryId, committed, _receivedSinceWorkspace, owner.ResultContinuation,
                    owner.ResultProgress, null, 0, owner.LatestSearchFeedback);
                if (!WriteCheckpointValue(RunFileName, update, background, owner)) return;
            }
            _cursor.CheckpointId = committed.CheckpointId;
            _cursor.Position = null;
            _cursorBackedByCommit = true;
            _cursorDirty = true;
            _workspaceDirty = _runDirty = false;
            _documentFailures.Remove(RunFileName);
            RecoverCheckpointNotice();
        }
        else if (!_cursorBackedByCommit && owner.ResultProgress is { } progress)
        {
            var saved = owner.ResultContinuation;
            _cursor.Position = new(saved?.NextOrdinal, _coverageStart, _scannedThrough, progress.ScannedCount,
                progress.ElapsedSeconds, active?.ElapsedSeconds ?? 0,
                saved?.MapSearch?.ObservedProposalCalls ?? 0, saved?.MapSearch?.ObservedProposalInputs ?? 0);
        }
        if (_cursorDirty && WriteCheckpointValue(CursorMirrorFileName, _cursor, background, owner))
        {
            _cursorDirty = false;
            RecoverCheckpointNotice();
        }
    }

    private bool WriteCheckpointValue<T>(string fileName, T value, bool background, SearchWorkspaceDocument owner) =>
        TryWrite(fileName, background, () => _historyFiles.WithLock(() =>
        {
            _historyFiles.VerifyCurrent(Path.Combine(_directory, WorkspaceFileName));
            if (owner.HistoryFiles is { } files && files.TryGetValue(owner.ActiveHistoryId, out int slot))
                _historyFiles.VerifyCurrent(_historyFiles.StateFile(owner.ActiveHistoryId, slot));
            PlayerDataFiles.WriteAllBytes(Path.Combine(_directory, fileName), JsonSerializer.SerializeToUtf8Bytes(value, _checkpointJson));
        }));

    private static SearchRecordRun SavedRun(SearchWorkspaceDocument owner, SearchCursorDocument cursor) =>
        new(owner.ResultBatchId, owner.QueryFingerprint, owner.ResultDraft, owner.ResultContext, owner.LatestSearchFeedback, cursor);

    private void WriteSearchIndex(SearchWorkspaceDocument owner, QueryHistoryEntry? active, SearchCursorDocument committed)
    {
        var files = new Dictionary<string, int>(_unreadableHistories, StringComparer.Ordinal);
        var written = new List<string>();
        string path = Path.Combine(_directory, WorkspaceFileName);
        _historyFiles.VerifyCurrent(path);
        if (owner.HistoryFiles is { } before)
        {
            var retained = owner.QueryHistory.Select(history => history.Id).Concat(_unreadableHistories.Keys).ToHashSet(StringComparer.Ordinal);
            foreach (var (id, slot) in before)
                if (id == active?.Id || _changedHistories.Contains(id) || !retained.Contains(id))
                    _historyFiles.VerifyCurrent(_historyFiles.StateFile(id, slot));
        }
        foreach (var history in owner.QueryHistory)
        {
            int previous = owner.HistoryFiles?.GetValueOrDefault(history.Id, -1) ?? -1;
            if (previous >= 0 && history != active && !_changedHistories.Contains(history.Id))
            {
                files.Add(history.Id, previous);
                continue;
            }
            int slot = previous == 0 ? 1 : 0;
            _historyFiles.Save(history, history == active ? SavedRun(owner, committed) : null, slot);
            written.Add(history.Id);
            files.Add(history.Id, slot);
        }
        // A failed index replacement leaves every record in its previous slot.
        var index = owner.ForCheckpoint(IsWorkspaceWriteIssue);
        index.SchemaVersion = 2;
        index.HistoryFiles = files;
        index.QueryHistory = [];
        index.CommittedCursor = committed;
        if (active is not null)
        {
            index.ResultDraft = null; index.ResultContext = null; index.QueryFingerprint = "";
            index.Results = []; index.ResultContinuation = null; index.ResultProgress = null; index.LatestSearchFeedback = null;
        }
        byte[] indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, _checkpointJson);
        PlayerDataFiles.WriteAllBytes(path, indexBytes);
        _historyFiles.Observe(path, indexBytes);
        var previousFiles = owner.HistoryFiles;
        owner.HistoryFiles = _workspace.HistoryFiles = files;
        owner.CommittedCursor = _workspace.CommittedCursor = committed;
        foreach (var id in written) _historyFiles.RetireUnused(id, files[id]);
        if (previousFiles is not null)
            foreach (var id in previousFiles.Keys.Except(files.Keys)) _historyFiles.RetireUnused(id, null);
    }

    private void RecoverCheckpointNotice()
    {
        _checkpointNoticeDeferred = false;
        LastPersistenceFailure = _documentFailures.Values.LastOrDefault();
        ResolvePresentationFailure(WorkspaceWriteStage);
        ResolvePresentationFailure(WorkspacePersistenceStage, IsWorkspaceWriteIssue);
    }

    private void ObserveProgressChange(SearchProgressSnapshot? previous, SearchProgressSnapshot current)
    {
        if (previous is null || previous.State != current.State || previous.FailureCode != current.FailureCode ||
            previous.FailedFilter != current.FailedFilter || previous.GpuDeviceReleased != current.GpuDeviceReleased ||
            previous.CleanupIssue != current.CleanupIssue || previous.CancellationRequested != current.CancellationRequested ||
            !SameItems(previous.ExecutionWarnings, current.ExecutionWarnings))
            _runDirty = true;
    }

    private static bool SameItems<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right) =>
        ReferenceEquals(left, right) || left is not null && right is not null && left.SequenceEqual(right);

    private static bool SameMapRules(MapSearchProvenance? a, MapSearchProvenance? b) =>
        ReferenceEquals(a, b) || a is not null && b is not null && a.AttemptFingerprint == b.AttemptFingerprint &&
        a.RequestedOptions == b.RequestedOptions && a.StartOrdinal == b.StartOrdinal && a.Applied == b.Applied &&
        a.Backend == b.Backend && a.Strategy == b.Strategy && a.Reason == b.Reason && a.Scope == b.Scope &&
        SameItems(a.FullFinalRemainders, b.FullFinalRemainders);

    private static void StoreMapScan(QueryHistoryEntry history, MapSearchProvenance scan)
    {
        int index = history.MapScans.FindIndex(old => old.AttemptFingerprint == scan.AttemptFingerprint);
        if (index < 0) history.MapScans.Add(scan);
        else history.MapScans[index] = scan;
    }
}
