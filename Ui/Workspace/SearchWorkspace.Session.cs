using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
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
        SearchContinuationSnapshot? InitialContinuation = null, string CursorGameVersion = "", string CursorRngRuleIdentity = "",
        ulong? CursorEntrance = null);

    internal SearchStartResolution ResolveSearchStart(global::RolltheSpire2.Ui.Workspace.WorkbenchSearchDraft draft, PreparedSearch plan)
    {
        var continuation = ContinuationFor(draft, plan);
        var version = GameVersionIdentity.From(plan.Model.Detection.NormalizedVersion);
        var cursorVersion = GameVersionIdentity.From(_cursor.GameVersionIdentity);
        string rngRuleIdentity = SearchEnvironmentIdentity.RngRuleIdentity(plan.Model.Authority.VersionResolution);
        bool cursorRngRulesChanged = _cursor.Initialized && SearchEnvironmentIdentity.RngRulesDiffer(_cursor.RngRuleIdentity, rngRuleIdentity);
        bool cursorVersionChanged = _cursor.Initialized && version.IsExact && cursorVersion.IsExact && version != cursorVersion;
        bool bindCursorIdentity = version.IsExact && (version != cursorVersion || cursorRngRulesChanged);
        string explicitOrigin = _cursor.PendingOriginChangeId ?? "";
        if (explicitOrigin.Length > 0 && continuation?.NextOrdinal != _cursor.PersistentOrigin)
            continuation = null; // An independent start keeps the previous search's outstanding deliveries in its own history.
        var compiled = plan.Model.CompiledSearch;
        bool restartForRngRules = continuation is null && (cursorRngRulesChanged || HasPreviousScan(draft, record =>
            record.EnvironmentSignature is { IdentityVersion: SearchEnvironmentIdentity.CurrentVersion } previous &&
            GameVersionIdentity.From(previous.GameVersionIdentity) == version &&
            SearchEnvironmentIdentity.RngRulesDiffer(previous.RngRuleIdentity, rngRuleIdentity)));
        bool restartForTreasure = continuation is null && SearchCompiler.UsesRevisedTreasureClaims(compiled.Context, compiled.NormalizedQuery) &&
            HasPreviousScan(draft, QueryHistoryIdentity.UsesPreviousTreasureRules);
        var scanRestart = continuation is null && FindCurrentQuery(draft) is { } history
            ? PreviousRuleScan(history, plan)
            : default;
        bool restartForRules = restartForRngRules || restartForTreasure || scanRestart.Restart;
        ulong restartOrdinal = explicitOrigin.Length > 0 ? _cursor.PersistentOrigin : scanRestart.Origin ?? _cursor.PersistentOrigin;
        string start = continuation is not null && continuation.NextOrdinal < Beta110SeedCodec.SpaceSize && explicitOrigin.Length == 0
            ? Beta110SeedCodec.FormatOrdinal(continuation.NextOrdinal)
            : explicitOrigin.Length > 0 || cursorVersionChanged || restartForRules
                ? Beta110SeedCodec.FormatOrdinal(Math.Min(restartOrdinal, Beta110SeedCodec.SpaceSize - 1))
                : plan.CanonicalStartSeed;
        if (plan.CanonicalStartSeed != start)
        {
            // A query resumes its own durable frontier unless the player has
            // explicitly requested a new start. Its pending/delivery ledger is
            // still passed to the session independently of ordinary scanning.
            var execution = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch,
                plan.RunOptions with { StartSeed = start });
            if (!execution.Success || execution.Plan is null) throw new InvalidOperationException(execution.Issue);
            plan = execution.Plan;
        }
        SearchContinuationSnapshot? initial = null;
        if (explicitOrigin.Length > 0 || restartForRules)
        {
            // Persist the new scan's entrance together with consuming the setting,
            // even if the worker has not produced its first checkpoint yet.
            initial = new(plan.Model.CompiledSearch.SemanticFingerprint, plan.SnapshotFingerprint,
                restartOrdinal, continuation?.PendingCandidates ?? [], continuation?.PublishedOrdinals ?? [])
            {
                ContinuationFingerprint = SearchContinuationIdentity.For(plan),
                ModeledNonHitSampleReceived = continuation?.ModeledNonHitSampleReceived ?? false,
                UnreceivedOrdinals = continuation?.UnreceivedOrdinals ?? []
            };
        }
        ulong? entrance = bindCursorIdentity && Beta110SeedCodec.TryParseOrdinal(start, out ulong ordinal, out _, out _) ? ordinal : null;
        return new(plan, continuation, explicitOrigin, initial, version.ExactVersion, rngRuleIdentity, entrance);
    }

    private static (bool Restart, ulong? Origin) PreviousRuleScan(QueryHistoryEntry history, PreparedSearch plan)
    {
        var previous = (history.Continuation is { } current ? new[] { current } : [])
            .Concat(history.RetainedContinuations)
            .Where(old => SearchContinuationIdentity.UsesPreviousScanRules(old, plan))
            .ToArray();
        if (previous.Length == 0) return default;

        var mapScans = history.MapScans.Concat(previous.Select(old => old.MapSearch).OfType<MapSearchProvenance>())
            .Where(scan => scan?.RequestedOptions is not null).ToArray();
        // Coverage is the union for this query and environment. Its first
        // ordinal belongs to a full scan if no lossy attempt covered it.
        // Search saves provenance even for opt-in attempts that run Full Final.
        if (!plan.MapLossy.Enabled && history.SeedCoverage?.Ranges is { Count: > 0 } ranges &&
            !mapScans.Any(scan => scan.Applied && scan.StartOrdinal <= ranges[0].Start && ranges[0].Start < scan.EndOrdinalExclusive))
            return (true, ranges[0].Start);

        // Map provenance keeps the actual attempted range for each scope. A
        // resumed scan can start beyond the first affected attempt.
        ulong? origin = mapScans.Where(scan => SearchContinuationIdentity.MatchesMapScope(scan, plan.MapLossy) &&
                scan.StartOrdinal < scan.EndOrdinalExclusive && scan.EndOrdinalExclusive <= Beta110SeedCodec.SpaceSize)
            .Select(scan => (ulong?)scan.StartOrdinal).Min();
        return (true, origin);
    }

    private bool HasPreviousScan(WorkbenchSearchDraft draft, Func<QueryHistoryEntry, bool> usesPreviousRules)
    {
        string key = QueryHistoryIdentity.Key(draft);
        return _workspace.QueryHistory.Any(record => record.QueryKey == key &&
            (record.RunCount > 0 || record.Continuation is not null || record.Results.Count > 0) &&
            usesPreviousRules(record));
    }

    internal SearchContinuationSnapshot? ContinuationFor(global::RolltheSpire2.Ui.Workspace.WorkbenchSearchDraft draft,
        PreparedSearch plan)
    {
        if (!_environment.CaptureComplete) return null;
        var history = FindCurrentQuery(draft);
        if (history is null) return null;
        string fingerprint = SearchContinuationIdentity.For(plan);
        return (history.Continuation is { } current ? new[] { current } : [])
            .Concat(history.RetainedContinuations)
            .FirstOrDefault(continuation => SearchContinuationIdentity.Matches(continuation, plan, fingerprint));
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
