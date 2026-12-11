using System.Diagnostics;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

internal sealed record SearchWorkspaceRuntimeSnapshot(bool Receiving, bool ManualExecuting, bool ManualDeliveryPending,
    int CleanupCount, long RunRevision, SearchProgressSnapshot? Progress, FamilySearchEtaProjectionV1? Eta,
    SearchDiagnosticSummarySnapshot? Diagnostics, long ReceiptRevision, ManualValidationReceipt? Receipt);

internal sealed record ManualValidationReceipt(string Seed, bool ObservationReceived, bool Accepted,
    bool IsMatch, SearchDisposition? Disposition, string FailureCode, string FailureMessage, bool SaveOnly = false);

// One main-thread owner survives views. Open/construction is passive; only work
// attaches the shared SceneTree receiver, which also coordinates storage ticks.
internal sealed partial class SearchWorkspaceRuntime(SearchWorkspace store)
{
    private sealed class Execution(IProductionSearchSession session, string fingerprint, SearchResultBatch? batch, QueryHistoryEntry? history)
    {
        internal IProductionSearchSession Session { get; } = session;
        internal string Fingerprint { get; } = fingerprint;
        internal SearchResultBatch? Batch { get; } = batch;
        internal QueryHistoryEntry? History { get; } = history;
        internal SearchProgressSnapshot? Progress;
        internal double ElapsedSeconds;
        internal Queue<SearchCandidate> Inbox { get; } = new();
        internal bool Wrapped;
        internal long ProgressRequestedAt;
        internal long LastOperationalCheckpoint = System.Environment.TickCount64;
        internal string StartupSessionId = "";
        internal SearchFeedbackAttempt? Feedback;
    }
    private sealed record Cleanup(Task Task, string HistoryId, string BatchId, SearchProgressSnapshot? Progress);
    private Execution? _execution;
    private CancellationTokenSource? _startupCancellation;
    private Task<ProductionSearchSession>? _startupTask;
    private bool _startupPlayingBudget, _exiting;
    private readonly List<Cleanup> _cleanup = [];
    private SceneTree? _tree;
    private long _lastFrame;
    private bool _ticking;
    private readonly SearchFrameRateLimit _frameRate = new();
    private Control? _visibleMenuPanel;
    internal bool SearchFrameRateLimited => _frameRate.Applied;
    internal void SetFrameRatePanelVisible(Control panel, bool visible)
    {
        if (visible) _visibleMenuPanel = panel;
        else if (ReferenceEquals(panel, _visibleMenuPanel)) _visibleMenuPanel = null;
        else return;
        RefreshSearchFrameRate();
    }

    internal void RefreshSearchFrameRate() => _frameRate.Update(_visibleMenuPanel is not null &&
        store.Preferences.LowerSearchFrameRate &&
        _execution?.Progress is { State: SearchRunState.Running, ActiveGpuRootBatchSize: > 0, CancellationRequested: false } &&
        !MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsInProgress);
    private long _runRevision, _receiptRevision;
    private SearchResultBatch? _lastBatch;
    private FamilySearchEtaProjectionV1? _eta;
    private SearchDiagnosticSummarySnapshot? _diagnostics;
    private ManualValidationReceipt? _receipt;
    internal IReadOnlyList<PersistedSearchResult> SessionResults => _lastBatch?.Results ?? store.DisplayResults;
    internal SearchProgressSnapshot? SessionProgress => _execution?.Progress ?? _terminalProgress ?? store.Workspace.ResultProgress;
    private SearchProgressSnapshot? _terminalProgress;
    private long _viewedFailureRevision = -1;
    internal bool HasCurrentSearchFailure => !Receiving && _viewedFailureRevision != _runRevision && _terminalProgress?.State == SearchRunState.Faulted &&
        ReferenceEquals(_lastBatch, store.ResultBatch);
    internal void MarkSearchFailureViewed()
    {
        if (HasCurrentSearchFailure) _viewedFailureRevision = _runRevision;
    }
    // The weak workspace cache can release a finished session between scenes.
    // Keep only the ID needed to return to an unattended result in this game process.
    private static string? _unseenBackgroundBatchId;
    internal bool HasUnseenBackgroundResults => _unseenBackgroundBatchId is { } id &&
        id == (_lastBatch?.Id ?? store.Workspace.ResultBatchId);
    internal void MarkBackgroundResultsViewed()
    {
        if (HasUnseenBackgroundResults) _unseenBackgroundBatchId = null;
    }
    internal void SetPlayingBudget(bool enabled)
    {
        if (_startupCancellation is not null) _startupPlayingBudget = enabled;
        if (_execution?.Session is ProductionSearchSession production) production.PlayingBudget = enabled;
    }
    internal bool Receiving => _execution is not null || _startupCancellation is not null;
    internal bool IsReceivingSearchFeedback(SearchFeedbackAttempt attempt) => ReferenceEquals(_execution?.Feedback, attempt);
    internal bool HasSearchInFlight => Receiving || HasManualCandidateValidation;
    internal bool IsPolling => _tree is not null;
    internal int CleanupCount => _cleanup.Count;
    private bool HasWork => Receiving || _manualCandidateValidations.Count > 0 || _cleanup.Count > 0 || store.HasPendingWorkspaceCommit;
    internal SearchWorkspaceRuntimeSnapshot Snapshot => new(Receiving, HasManualCandidateValidation,
        _manualCandidateValidations.Any(operation => operation.Task.IsCompleted), _cleanup.Count, _runRevision,
        _execution?.Progress ?? store.Workspace.ResultProgress, ReferenceEquals(_lastBatch, store.ResultBatch) ? _eta : null,
        ReferenceEquals(_lastBatch, store.ResultBatch) ? _diagnostics : null, _receiptRevision, _receipt);

    internal async Task<SearchFeasibilityResult> StartAsync(WorkbenchSearchDraft draft, ModRuntimeSnapshot runtime,
        int target, int workers, SceneTree? tree, long requestedAt = 0)
    {
        if (HasSearchInFlight) throw new InvalidOperationException("SearchAlreadyRunning");
        var editable = draft;
        draft = editable.ForNewSearch();
        if (editable.Query.Players.Select(p => p.Conditions).Prepend(editable.Query)
            .Any(q => q.CustomOpeningCardGoals?.Any(g => g.Source is null) == true) &&
            SearchQueryProjection.CountConditions(draft.Query) == 0)
            throw new InvalidOperationException("query.custom.legacy_combined_paused");
        if (draft.Query.CustomRun?.PausesCombatRewardFilters == true && SearchQueryProjection.CountConditions(draft.Query) == 0 &&
            SearchQueryProjection.CountConditions(editable.Query) > 0)
            throw new InvalidOperationException("query.combat.paused_only");
        if (SearchQueryProjection.CountConditions(draft.Query) == 0 && (SearchQueryProjection.CountConditions(editable.Query) > 0 ||
            editable.Query.CustomRun?.ClearsStarterDeck == true &&
            (editable.TransformationEditor?.TakenOver.Count > 0 ||
             editable.TransformationEditor?.AdditionalGroups?.Any(g => g.TakenOver.Count > 0) == true ||
             editable.AncientEditor?.Transformations?.Any(t => t.Cards.Count > 0) == true)))
            throw new InvalidOperationException("query.custom.paused_only");
        var compiled = draft.Compile(runtime, out _);
        var feasibility = SearchFeasibilityAnalyzer.Analyze(compiled);
        if (feasibility.IsImpossible) return feasibility;
        store.InitializeWorkbenchCursor();
        var execution = SearchPreparationCompiler.Compile(compiled,
            new(store.CurrentNextCursorSeed, long.MaxValue, target, workers, SkipExactValidation: store.Preferences.SkipExactValidation,
                ManualFamilyOrder: draft.ManualFamilyOrder, MapLossy: store.MapLossyPreferences,
                GpuRootBatchSize: store.Preferences.GpuRootBatchSize, UseCompatibleSeedHash: store.Preferences.UseCompatibleSeedHash), feasibility);
        if (!execution.Success || execution.Plan is null) throw new InvalidOperationException(execution.Issue);
        Auxiliary(() => store.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(runtime, draft.Environment)), "EnvironmentSave");
        Auxiliary(() => store.SaveWorkbench(editable), "DraftSave");
        SeedLibraryContext? context = null;
        Auxiliary(() => context = SeedLibraryContextCapture.ForSearch(draft, runtime), "ResultContext");
        var prepared = store.PrepareSearchStart(draft, execution.Plan, context);
        var start = prepared.Batch.Start!;
        RuntimeLog.TryBackgroundInfo($"searchBackendPreference={store.Preferences.SearchMode};requestedWorkers={start.Plan.WorkerCount}");
        bool? gpuAvailable = store.Preferences.SearchMode == "CPU" ? false : null;
        ProductionSearchSession session;
        bool playingAtStart;
        using var cancellation = new CancellationTokenSource();
        _startupCancellation = cancellation;
        _startupPlayingBudget = false;
        try
        {
            _startupTask = FamilyExecutionCoordinator.StartVerifiedAsync(start.Plan, cancellation.Token,
                gpuAvailable: gpuAvailable, continuation: start.Resolution.Continuation);
            Auxiliary(() => Bind(tree), "StartFrameBinding");
            session = await _startupTask;
            if (cancellation.IsCancellationRequested)
            {
                if (!_exiting) await session.DisposeAsync();
                cancellation.Token.ThrowIfCancellationRequested();
            }
            playingAtStart = _startupPlayingBudget;
        }
        finally { _startupCancellation = null; _startupTask = null; }
        // The session belongs to this owner before any optional publication,
        // diagnostics, save or frame binding can fail.
        InstallStartedSession(session, start.Plan.Model.CompiledSearch.SemanticFingerprint, prepared, tree, requestedAt);
        if (playingAtStart)
        {
            if (store.Preferences.PersistentSearch && _execution?.Batch is { } batch) _unseenBackgroundBatchId = batch.Id;
            SetPlayingBudget(true);
        }
        store.ResolvePresentationFailure("QueryAdmission");
        return feasibility;
    }

    internal void InstallStartedSession(IProductionSearchSession session, string fingerprint,
        SearchWorkspace.PreparedSearchResultWorkspace? prepared = null, SceneTree? tree = null, long requestedAt = 0)
    {
        if (HasSearchInFlight) throw new InvalidOperationException("SearchAlreadyRunning");
        _execution = new(session, fingerprint, prepared?.Batch ?? store.ResultBatch,
            prepared?.History ?? store.Workspace.QueryHistory.FirstOrDefault(history => history.Id == store.Workspace.ActiveHistoryId))
        { ProgressRequestedAt = requestedAt, StartupSessionId = RuntimeLog.SessionId };
        _runRevision++; _diagnostics = null; _eta = null;
        _terminalProgress = null;
        _lastBatch = _execution.Batch;
        if (prepared is not null) Auxiliary(() => store.BindPreparedResultWorkspace(prepared), "StartReceiverInstall");
        if (_execution.Batch?.Start is { } source)
        {
            Auxiliary(() =>
            {
                var attempt = SearchFeedbackAttempt.Start(source, _execution.StartupSessionId);
                store.InstallSearchFeedback(attempt);
                _execution.Feedback = attempt;
            }, "SearchFeedbackStart");
            Auxiliary(() => store.RecordSearchInputs(source, _execution.StartupSessionId), "SearchFeedbackInputs");
        }
        if (session is ProductionSearchSession production) _eta = production.EtaProjection;
        Auxiliary(() => _execution.Progress = session.GetProgress(), "StartProgress");
        RefreshSearchFrameRate();
        ObserveFirstScan(_execution);
        Auxiliary(() => Bind(tree), "StartFrameBinding");
    }

    internal SearchDiagnosticSummarySnapshot? CaptureDiagnostics()
    {
        if (_execution is { } active) Auxiliary(() => _diagnostics = active.Session.GetDiagnosticSummary(), "SearchDiagnostics");
        return Snapshot.Diagnostics;
    }

    internal void Cancel(bool flush = true)
    {
        if (_startupCancellation is { } startup) Auxiliary(startup.Cancel, "CancelSearchStartup");
        if (_execution is not { } active) return;
        Auxiliary(active.Session.Cancel, "CancelRequest");
        _frameRate.Release();
        Auxiliary(() => Checkpoint(active, complete: false), "ClosingCheckpoint");
        if (flush) Auxiliary(store.FlushAll, "ClosingSave");
    }

    internal void Close(SceneTree? tree)
    {
        if (store.Preferences.PersistentSearch)
        {
            if (_execution?.Batch is { } batch) _unseenBackgroundBatchId = batch.Id;
            SetPlayingBudget(true);
        }
        else Cancel(flush: false);
        Auxiliary(store.FlushAll, "ClosingSave");
        Auxiliary(() => Bind(tree), "ClosingFrameBinding");
    }

    private void Bind(SceneTree? tree)
    {
        if (tree is null || _tree is not null || !HasWork) return;
        _tree = tree; _lastFrame = Stopwatch.GetTimestamp();
        tree.ProcessFrame += ProcessFrame;
        tree.Root.TreeExiting += FinishOnGameExit;
    }

    private void Unbind(SceneTree tree)
    {
        tree.ProcessFrame -= ProcessFrame;
        tree.Root.TreeExiting -= FinishOnGameExit;
        _tree = null;
    }

    private void FinishOnGameExit()
    {
        if (_tree is { } tree) Unbind(tree);
        _exiting = true;
        if (_startupTask is { } startup)
        {
            Cancel(flush: false);
            Auxiliary(() =>
            {
                try { startup.GetAwaiter().GetResult().DisposeAsync().AsTask().GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
            }, "SearchStartupExitCompletion");
        }
        if (_execution is { } active)
        {
            // The worker releases its local RenderingDevice before Completion.
            // No more frames are guaranteed once the root leaves the tree.
            if (!active.Session.Completion.IsCompleted) Cancel(flush: false);
            Auxiliary(() => active.Session.Completion.GetAwaiter().GetResult(), "SearchExitCompletion");
            Auxiliary(() => Receive(active, exiting: true), "ResultHandoff");
        }
        CollectCleanup(exiting: true);
        Auxiliary(store.FlushAll, "ClosingSave");
    }
    private void ProcessFrame()
    {
        long now = Stopwatch.GetTimestamp();
        double delta = Math.Max(0, (now - _lastFrame) / (double)Stopwatch.Frequency);
        _lastFrame = now;
        Tick(delta, now);
        RefreshSearchFrameRate();
    }
    internal void Tick(double delta = 0, long? now = null)
    {
        if (_ticking) return;
        _ticking = true;
        try
        {
            if (_execution is { } active) Auxiliary(() => Receive(active), "ResultHandoff");
            PollManualCandidateValidations(now ?? Stopwatch.GetTimestamp());
            CollectCleanup();
            Auxiliary(() => store.Tick(Math.Max(0, delta)), "WorkspaceTick");
        }
        finally
        {
            _ticking = false;
            if (!HasWork && _tree is { } tree)
                Unbind(tree);
        }
    }

    private void CollectCleanup(bool exiting = false)
    {
        foreach (var cleanup in _cleanup.ToArray())
        {
            if (!exiting && !cleanup.Task.IsCompleted) continue;
            try { cleanup.Task.GetAwaiter().GetResult(); }
            catch (Exception exception) { store.RecordCleanupFailure(cleanup.HistoryId, cleanup.BatchId, cleanup.Progress, exception); }
            _cleanup.Remove(cleanup);
        }
    }

    private void Receive(Execution active, bool exiting = false)
    {
        // A device-creation recovery publishes a new actual CPU plan and an
        // unpriced ETA. Refresh on the existing main-thread receive boundary.
        if (active.Session is ProductionSearchSession production) _eta = production.EtaProjection;
        var session = active.Session;
        // Let the bounded channel apply backpressure while the player is in a run.
        // A row stays in the inbox until storage and acknowledgement both succeed.
        int deliveriesLeft = !exiting && session is ProductionSearchSession { PlayingBudget: true } ? 2 : int.MaxValue;
        bool Drain()
        {
            while (deliveriesLeft > 0)
            {
                if (!active.Inbox.TryPeek(out var candidate))
                {
                    if (!session.TryReadCandidate(out candidate)) return true;
                    if (candidate is null) continue;
                    active.Inbox.Enqueue(candidate);
                }
                store.AppendResult(candidate, active.Fingerprint, active.History, active.Batch);
                session.AcknowledgeCandidate(candidate.Seed);
                active.Inbox.Dequeue();
                deliveriesLeft--;
                if (active.Feedback is { } feedback)
                    Auxiliary(() => feedback.Receive(candidate), "SearchFeedbackCandidate", candidate.Seed);
            }
            return false;
        }
        Drain();
        bool complete = session.Completion.IsCompleted && Drain();
        Checkpoint(active, complete);
        ObserveFirstScan(active);
        if (complete) Auxiliary(() => _diagnostics = session.GetDiagnosticSummary(), "FinalDiagnostics");
        if (!complete) return;
        _terminalProgress = active.Progress;
        _execution = null;
        Auxiliary(store.FlushAll, "TerminalSave");
        Task disposal;
        try { disposal = session.DisposeAsync().AsTask(); }
        catch (Exception exception) { disposal = Task.FromException(exception); }
        _cleanup.Add(new(disposal, active.Batch?.HistoryId ?? store.Workspace.ActiveHistoryId,
            active.Batch?.Id ?? store.Workspace.ResultBatchId, active.Progress));
    }

    private static void ObserveFirstScan(Execution active)
    {
        if (active.ProgressRequestedAt == 0 || active.Progress is not { ScannedCount: > 0 } progress) return;
        using var startupLog = RuntimeLog.SearchScope(active.StartupSessionId);
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=FirstWorkbenchScanReceived;elapsedMs={Stopwatch.GetElapsedTime(active.ProgressRequestedAt).TotalMilliseconds:F4};scanned={progress.ScannedCount}");
        active.ProgressRequestedAt = 0;
    }

    private void Checkpoint(Execution active, bool complete)
    {
        var session = active.Session;
        var continuation = session.CaptureContinuation();
        // An outstanding delivery may hold back the durable continuation even
        // after its batch was scanned. Seed coverage does not move that cursor.
        ulong? scannedFrontier = session.TryGetSafeNextOrdinal(out ulong scanned) ? scanned : null;
        ulong? next = continuation?.NextOrdinal ?? scannedFrontier;
        bool wrap = next == Beta110SeedCodec.SpaceSize && complete && !active.Wrapped;
        var progress = session.GetProgress();
        long now = System.Environment.TickCount64;
        if (!complete && now - active.LastOperationalCheckpoint >= 30_000)
        {
            active.LastOperationalCheckpoint = now;
            using var scope = RuntimeLog.SearchScope(active.StartupSessionId);
            RuntimeLog.TryBackgroundInfo(
                FormattableString.Invariant($"searchWorkbenchCheckpoint=true;elapsedSeconds={progress.ElapsedSeconds:F1};") +
                $"state={progress.State};scanned={progress.ScannedCount};confirmed={progress.MatchCount};" +
                $"unverified={progress.UnverifiedCandidateCount};pending={progress.PendingCandidateCount};" +
                $"cancelRequested={progress.CancellationRequested};inbox={active.Inbox.Count};" +
                $"plan={(session as ProductionSearchSession)?.ExecutionPlan.PlanId}");
            OperationalFileLog.Flush();
        }
        store.SaveCheckpoint(progress, continuation, next <= Beta110SeedCodec.SpaceSize ? next : null, wrap, active.History, active.Batch,
            Math.Max(0, progress.ElapsedSeconds - active.ElapsedSeconds), scannedFrontier);
        active.ElapsedSeconds = progress.ElapsedSeconds;
        active.Progress = progress;
        if (active.Feedback is { } feedback)
            Auxiliary(() => feedback.Checkpoint(progress, continuation, scannedFrontier,
                (session as ProductionSearchSession)?.ExecutionPlan.PlanId), "SearchFeedbackCheckpoint");
        if (wrap) active.Wrapped = true;
    }

    private void Auxiliary(Action action, string stage, string? seed = null)
    { try { action(); store.ResolvePresentationFailure(stage); } catch (Exception exception) { store.RecordPresentationFailure(exception, stage, seed); } }
}
