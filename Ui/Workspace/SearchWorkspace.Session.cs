using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    // Shells in the menu and a run must not overwrite one another's final cursor.
    // Access and polling are confined to the Godot main thread.
    private static readonly Dictionary<string, WeakReference<SearchWorkspace>> OpenStores =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static string StoreKey(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    private static SearchWorkspace? FindOpenStore(string key) =>
        OpenStores.TryGetValue(key, out var reference) && reference.TryGetTarget(out var store) ? store : null;

    internal static SearchWorkspace Open(string directory)
    {
        string key = StoreKey(directory);
        if (FindOpenStore(key) is { } existing) return existing;
        var store = new SearchWorkspace(directory, initializeSearchCursor: false);
        OpenStores[key] = new(store);
        return store;
    }

    // Attaching an entry only needs the launch settings. Opening the workspace
    // later owns any reads, normalization and recovery of its other documents.
    internal static InRunLauncherPreferences ReadInRunLauncherPreferences(string directory)
    {
        string key = StoreKey(directory);
        if (FindOpenStore(key) is { } store) return InRunLauncherPreferences.From(store.Preferences);

        var preferences = ReadFeaturePreferences(key);
        // Console styling may initialize the feature font on this same call.
        // Seed the directory's existing feature cache from the one cold read.
        InRunFeaturePreferences.Initialize(PlayerDataFiles.StateDirectory(key), preferences);
        return InRunLauncherPreferences.From(preferences);
    }

    private SearchWorkspaceRuntime? _runtime;
    internal SearchWorkspaceRuntime Runtime => _runtime ??= new(this);

    internal void SaveCheckpoint(SearchProgressSnapshot progress, SearchContinuationSnapshot? continuation,
        ulong? safeNext, bool wrap = false, QueryHistoryEntry? targetHistory = null,
        SearchResultBatch? targetBatch = null, double elapsedDelta = 0,
        ulong? scannedFrontier = null)
    {
        if (targetBatch is null) SaveResultProgress(progress);
        else
        {
            if (targetHistory is { } history)
            {
                _changedHistories.Add(history.Id);
                if (!_workspace.QueryHistory.Any(record => record.Id == history.Id)) { _workspace.QueryHistory.Add(history); MarkWorkspaceDirty(); }
                ObserveProgressChange(history.Progress, progress);
                history.ElapsedSeconds += elapsedDelta; history.Progress = progress;
                if (targetBatch.Start?.ScanStartOrdinal is { } start)
                {
                    var coverage = history.SeedCoverage ??= new();
                    if ((scannedFrontier ?? safeNext) is { } frontier) coverage.Add(start, frontier);
                }
            }
            if (ReferenceEquals(targetBatch, _resultBatch))
            {
                ObserveProgressChange(_workspace.ResultProgress, progress);
                _workspace.ResultProgress = progress;
                _coverageStart = targetBatch.Start?.ScanStartOrdinal;
                _scannedThrough = scannedFrontier ?? safeNext;
            }
            else MarkWorkspaceDirty();
        }
        if (continuation is not null) SetResultContinuation(continuation, targetHistory, targetBatch);
        if (targetBatch?.Start?.Plan is { IsMapped: true } mapped)
        {
            if (safeNext is { } cursor && (cursor < mapped.OrdinalLimit || wrap))
            {
                (_cursor.MappedCursors ??= new())[mapped.SourceIdentity] = wrap ? 0 : cursor;
                MarkCursorDirty();
            }
            return;
        }
        if (safeNext is { } next && next < Beta110SeedCodec.SpaceSize) ObserveSafeNextCursor(next);
        else if (wrap) CommitEndOfSpaceWrap();
    }

    internal void RecordCleanupFailure(string historyId, string batchId, SearchProgressSnapshot? previous, Exception exception)
    {
        RecordPresentationFailure(exception, "SessionDispose;history=" + historyId + ";batch=" + batchId);
        if (previous is null) { FlushWorkspace(); return; }
        var updated = previous with { CleanupIssue = previous.CleanupIssue + "\n" + exception };
        var history = _workspace.QueryHistory.FirstOrDefault(record => record.Id == historyId);
        if (history is not null && ReferenceEquals(history.Progress, previous)) { history.Progress = updated; _changedHistories.Add(history.Id); }
        if (ReferenceEquals(_workspace.ResultProgress, previous)) _workspace.ResultProgress = updated;
        MarkWorkspaceDirty(); FlushWorkspace();
    }

    private void SetResultContinuation(SearchContinuationSnapshot continuation, QueryHistoryEntry? targetHistory = null, SearchResultBatch? targetBatch = null)
    {
        var history = targetBatch is not null ? targetHistory : ActiveHistory;
        var previous = history?.Continuation ?? _workspace.ResultContinuation;
        if (targetBatch is null || ReferenceEquals(targetBatch, _resultBatch)) _workspace.ResultContinuation = continuation;
        if (history is not null)
        {
            _changedHistories.Add(history.Id);
            if (continuation.MapSearch is { } scan) StoreMapScan(history, scan);
            if (history.Continuation is { } old && !SearchContinuationIdentity.SameSource(old, continuation) &&
                (old.PendingCandidates.Count > 0 || old.PublishedOrdinals.Count > 0 || old.UnreceivedOrdinals?.Count > 0))
                history.RetainedContinuations.Add(old);
            history.RetainedContinuations.RemoveAll(old => SearchContinuationIdentity.SameSource(old, continuation));
            history.Continuation = continuation;
        }
        bool pendingChanged = previous is null || !SameItems(previous.PendingCandidates, continuation.PendingCandidates);
        if (pendingChanged) ResultsRevision++;
        if (previous is not null && (!SearchContinuationIdentity.SameSource(previous, continuation) ||
            previous.MapSearch?.AttemptFingerprint != continuation.MapSearch?.AttemptFingerprint))
            MarkWorkspaceDirty(); // The history may now own more than one saved attempt.
        else if (previous is null || pendingChanged || previous.SemanticFingerprint != continuation.SemanticFingerprint ||
            previous.SnapshotFingerprint != continuation.SnapshotFingerprint ||
            previous.ContinuationFingerprint != continuation.ContinuationFingerprint ||
            !SameItems(previous.PublishedOrdinals, continuation.PublishedOrdinals) ||
            !SameItems(previous.UnreceivedOrdinals, continuation.UnreceivedOrdinals) ||
            previous.ModeledNonHitSampleReceived != continuation.ModeledNonHitSampleReceived ||
            !SameMapRules(previous.MapSearch, continuation.MapSearch))
            _runDirty = true;
        if (previous?.NextOrdinal != continuation.NextOrdinal) MarkCursorDirty();
    }

    internal sealed record SearchStartResolution(PreparedSearch Plan,
        SearchContinuationSnapshot? Continuation, string ExplicitOriginChangeId,
        SearchContinuationSnapshot? InitialContinuation = null, string CursorGameVersion = "", string CursorRngRuleIdentity = "");

    internal SearchStartResolution ResolveSearchStart(WorkbenchSearchDraft draft, PreparedSearch plan) =>
        ResolveSearchStart(QueryHistoryKeys.For(draft, _environment), plan);

    private SearchStartResolution ResolveSearchStart(QueryHistoryKeys keys, PreparedSearch plan)
    {
        // The profile cursor is the only scan entrance. A record may supply individual
        // retries and delivery receipts, never a scan interval or credit toward the target.
        InitializeWorkbenchCursor();
        ulong entrance = CurrentNextCursorOrdinal;
        string start = CurrentNextCursorSeed;
        string explicitOrigin = _cursor.PendingOriginChangeId ?? "";
        var history = explicitOrigin.Length == 0 ? FindCurrentQuery(keys) : null;
        if (history is not null)
            plan = SearchContinuationIdentity.ForOutstandingWork(plan, Continuations(history));
        if (plan.IsMapped)
        {
            var cursors = _cursor.MappedCursors ??= new();
            entrance = cursors.TryGetValue(plan.SourceIdentity, out var stored) && stored < plan.OrdinalLimit
                ? stored : plan.MappedStartOrdinal;
            if (entrance != plan.MappedStartOrdinal)
            {
                var resumed = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch,
                    plan.RunOptions with { MappedStartOrdinal = entrance });
                if (resumed.Plan is not { } prepared || prepared.SourceIdentity != plan.SourceIdentity)
                    throw new InvalidOperationException("MappedCursorSourceMismatch:" + resumed.Issue);
                plan = prepared;
            }
        }
        else if (plan.CanonicalStartSeed != start)
        {
            var execution = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch,
                plan.RunOptions with { StartSeed = start });
            if (!execution.Success || execution.Plan is null) throw new InvalidOperationException(execution.Issue);
            plan = execution.Plan;
        }
        var saved = MatchingContinuation(history, plan);
        // A parallel worker can publish beyond the first unfinished ordinal.
        // Retain only receipts still ahead of this scan. Manual rescans start clean.
        var recovery = saved is null ? null : saved with
        {
            NextOrdinal = entrance,
            PublishedOrdinals = saved.PublishedOrdinals.Where(ordinal => ordinal >= entrance).ToArray(),
            ModeledNonHitSampleReceived = false,
            MapSearch = null
        };
        if (recovery is { PendingCandidates.Count: 0, PublishedOrdinals.Count: 0 } &&
            recovery.UnreceivedOrdinals?.Count is not > 0) recovery = null;
        var initial = recovery ?? new SearchContinuationSnapshot(plan.Model.CompiledSearch.SemanticFingerprint,
            plan.SnapshotFingerprint, entrance, [], [])
        {
            CandidateSourceIdentity = plan.SourceIdentity,
            ContinuationFingerprint = SearchContinuationIdentity.For(plan), UnreceivedOrdinals = []
        };
        var version = GameVersionIdentity.From(plan.Model.Detection.NormalizedVersion);
        return new(plan, recovery, explicitOrigin, initial, version.IsExact ? version.ExactVersion : "",
            SearchEnvironmentIdentity.RngRuleIdentity(plan.Model.Authority.VersionResolution));
    }

    internal SearchContinuationSnapshot? ContinuationFor(WorkbenchSearchDraft draft, PreparedSearch plan) =>
        MatchingContinuation(FindCurrentQuery(draft), plan);

    private static SearchContinuationSnapshot? MatchingContinuation(QueryHistoryEntry? history, PreparedSearch plan)
    {
        if (history is null) return null;
        string fingerprint = SearchContinuationIdentity.For(plan);
        return Continuations(history).FirstOrDefault(continuation => SearchContinuationIdentity.Matches(continuation, plan, fingerprint));
    }

    private static IEnumerable<SearchContinuationSnapshot> Continuations(QueryHistoryEntry history)
    {
        if (history.Continuation is { } current) yield return current;
        foreach (var scan in history.RetainedContinuations) yield return scan;
    }

    internal IReadOnlyList<SearchPendingCandidate> DisplayPendingCandidates => ActiveHistory is { } history
        ? (history.Continuation?.PendingCandidates ?? [])
            .Concat(history.ManualValidationCandidates.SelectMany(recovery => recovery.Continuation.PendingCandidates))
            .DistinctBy(pending => (pending.QueryFingerprint, pending.SnapshotFingerprint, pending.Seed)).ToArray()
        : _workspace.ResultContinuation?.PendingCandidates ?? [];
    internal IReadOnlyList<QueryHistoryEntry> PendingHistories => _workspace.QueryHistory
        .Where(history => PendingForHistory(history).Count > 0).OrderByDescending(history => history.LastUsedAtUtc).ToArray();
    internal static IReadOnlyList<SearchPendingCandidate> PendingForHistory(QueryHistoryEntry history) =>
        history.RetainedContinuations.Concat(history.Continuation is { } current ? [current] : [])
            .Concat(history.ManualValidationCandidates.Select(recovery => recovery.Continuation))
            .SelectMany(continuation => continuation.PendingCandidates)
            .DistinctBy(pending => (pending.QueryFingerprint, pending.SnapshotFingerprint, pending.Seed)).ToArray();

}
