using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Core.Authority;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.CombatReward;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Workspace;

/// <summary>
/// Shared workspace state and commands. Runtime owns execution; document and file
/// partials own compatible reads, atomic commits, preferences and saved UI context.
/// Live plans, authority and witnesses stay in process-only batches.
/// </summary>
internal sealed partial class SearchWorkspace
{
    internal const int SchemaVersion = 1;
    internal const double WorkspaceDebounceSeconds = 0.60;
    internal const double SearchCheckpointSeconds = 1.0;

    private readonly SearchPresetCatalog _presets;
    private readonly SearchHistoryFiles _historyFiles;
    private readonly Dictionary<string, int> _unreadableHistories = new(StringComparer.Ordinal);
    private SearchWorkspaceDocument _workspace;
    private SearchWorkspaceDocument? _lastSearch;
    internal string? PreferredHistoryId { get; set; }
    private readonly HashSet<string> _changedHistories = new(StringComparer.Ordinal);
    private SearchCursorDocument _cursor;
    private SearchEnvironmentSignature _environment;
    private bool _environmentDirty;
    private bool _workspaceDirty;
    private bool _runDirty;
    private bool _cursorDirty;
    private double _workspaceDirtyAge;
    internal bool HasPendingWorkspaceCommit => (_workspaceDirty || _runDirty ||
        (_cursorDirty && !_unreadableDocuments.Contains(CursorMirrorFileName))) &&
        !_unreadableDocuments.Contains(WorkspaceFileName) && !_unreadableDocuments.Contains(RunFileName);
    internal bool HasUnsavedSearchState => ((_workspaceDirty || _runDirty) &&
        (_documentFailures.ContainsKey(WorkspaceFileName) || _documentFailures.ContainsKey(RunFileName))) ||
        (_cursorDirty && _documentFailures.ContainsKey(CursorMirrorFileName) && !_cursorBackedByCommit);

    public SearchWorkspace(string userDataDirectory, bool initializeSearchCursor = true)
        : this(initializeSearchCursor, PlayerDataFiles.StateDirectory(userDataDirectory)) { }

    private SearchWorkspace(bool initializeSearchCursor, string stateDirectory, bool importing = false)
    {
        _directory = stateDirectory;
        Feedback = new(_directory, SearchFeedbackAttempt.Json);
        SearchInputs = new(_directory, "search");
        AnalysisInputs = new(_directory, "analysis");
        _json = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
        _json.Converters.Add(UserDocumentJson.ModelKeys);
        _checkpointJson = new(_json) { WriteIndented = false };
        _historyFiles = new(_directory, _checkpointJson);
        _presets = new SearchPresetCatalog(_directory);
        _preferences = Load<UserPreferencesDocument>("user_preferences.json") ?? new UserPreferencesDocument();
        _workspace = Load(WorkspaceFileName, ReadWorkspaceDocument) ?? new SearchWorkspaceDocument();
        _predictorContext = Load<PredictorContextsDocument>("predictor_context.json") ?? new PredictorContextsDocument();
        _cursor = Load<SearchCursorDocument>(CursorMirrorFileName) ?? new SearchCursorDocument();
        _environment = Load<SearchEnvironmentSignature>("search_environment.json") ?? new SearchEnvironmentSignature();
        RestoreSearchCheckpoint();
        if (_cursor.Initialized && !GameVersionIdentity.From(_cursor.GameVersionIdentity).IsExact)
        {
            // Pre-versioned cursor files were paired with the saved environment.
            // Bind that evidence before a Workbench refresh replaces it.
            var saved = GameVersionIdentity.From(_environment.GameVersionIdentity);
            if (saved.IsExact)
            {
                _cursor.GameVersionIdentity = saved.ExactVersion;
                MarkCursorDirty();
            }
        }
        NormalizeDocuments();
        ClearLegacyAppearance();
        InitializeFeaturePreferences();
        LoadQueryHistory(importing);
        if (initializeSearchCursor)
            EnsureCursorInitialized();
    }

    public SearchPresetCatalog Presets => _presets;
    public SearchWorkspaceDocument Workspace => _workspace;
    public SearchCursorDocument Cursor => _cursor;
    public SearchEnvironmentSignature Environment => _environment;
    public bool EnvironmentResetOccurred { get; private set; }
    public string EnvironmentResetReason { get; private set; } = string.Empty;

    internal long ResultsRevision { get; private set; }

    internal sealed record PreparedSearchResultWorkspace(SearchWorkspaceDocument Workspace,
        QueryHistoryEntry? History, SearchResultBatch Batch, DateTimeOffset StartedAtUtc);

    internal PreparedSearchResultWorkspace PrepareResultWorkspace(string queryFingerprint,
        WorkbenchSearchDraft? draft = null, SeedLibraryContext? context = null, bool skipExactValidation = false) =>
        PrepareResultRecord(queryFingerprint, draft is null ? null : FreezeDraft(draft), context, skipExactValidation, newOrigin: false);

    private PreparedSearchResultWorkspace PrepareResultRecord(string queryFingerprint,
        WorkbenchSearchDraft? savedDraft, SeedLibraryContext? context, bool skipExactValidation, bool newOrigin,
        QueryHistoryKeys? preparedKeys = null)
    {
        // Establish frozen request identity and all receiving storage before a
        // session exists. A structural/identity error cannot leave half a new run
        // installed or silently continue with an editor-owned mutable draft.
        SeedLibraryContext? savedContext = null;
        if (context is not null)
        {
            try { savedContext = JsonSerializer.Deserialize<SeedLibraryContext>(JsonSerializer.Serialize(context, _json), _json); }
            catch (Exception exception) { RecordPresentationFailure(exception, "ResultContextCopy"); }
        }
        string batchId = Guid.NewGuid().ToString("N");
        DateTimeOffset started = DateTimeOffset.UtcNow;
        var histories = _workspace.QueryHistory.ToList();
        QueryHistoryEntry? history = null;
        if (savedDraft is not null)
        {
            var keys = preparedKeys ?? QueryHistoryKeys.For(savedDraft, _environment);
            if (!newOrigin)
                history = SearchQueryProjection.Find(histories, keys.QueryKey, keys.EnvironmentFor(batchId),
                    _environment, keys.KnownEnvironment is not null, PreferredHistoryId);
            if (history is null)
            {
                // A pruned search can still be referenced by a favorite or an open results panel.
                history = SearchQueryProjection.Create(savedDraft, savedContext, _environment, batchId, histories, recordId: batchId, keys);
                histories.Add(history);
            }
        }
        var workspace = new SearchWorkspaceDocument
        {
            CharacterKey = _workspace.CharacterKey, Ascension = _workspace.Ascension,
            Draft = _workspace.Draft, RunDraft = _workspace.RunDraft,
            LegacyPresetQueryKeys = _workspace.LegacyPresetQueryKeys, LegacyQueryAliases = _workspace.LegacyQueryAliases,
            CommittedCursor = (_lastSearch ?? _workspace).CommittedCursor, AuxiliaryIssues = _workspace.AuxiliaryIssues,
            HistoryFiles = (_lastSearch ?? _workspace).HistoryFiles,
            QueryFingerprint = queryFingerprint ?? string.Empty, QueryHistory = histories,
            ResultBatchId = batchId, ResultsStartedAtUtc = started,
            LatestSearchFeedback = _workspace.LatestSearchFeedback,
            ResultDraft = savedDraft, ResultContext = savedContext, ResultsSkipExactValidation = skipExactValidation
        };
        ProjectActiveHistory(workspace, history, newExecution: true);
        return new(workspace, history, PrepareBatch(batchId, history, savedDraft, savedContext, workspace.Results), started);
    }

    internal void BindPreparedResultWorkspace(PreparedSearchResultWorkspace prepared, SearchStartResolution? start = null)
    {
        // No serialization, identity calculation, filesystem work or UI callback
        // occurs before the complete receiving workspace is installed.
        _lastSearch = null;
        PreferredHistoryId = prepared.History?.Id;
        _workspace = prepared.Workspace;
        _coverageStart = _scannedThrough = null;
        InstallBatch(prepared.Batch);
        start ??= prepared.Batch.Start?.Resolution;
        if (start is { CursorGameVersion.Length: > 0 } && (_cursor.GameVersionIdentity != start.CursorGameVersion ||
            SearchEnvironmentIdentity.RngRulesDiffer(_cursor.RngRuleIdentity, start.CursorRngRuleIdentity)))
        {
            if (GameVersionIdentity.From(_cursor.GameVersionIdentity).IsExact)
                _cursor.WrapCount = 0;
            _cursor.GameVersionIdentity = start.CursorGameVersion;
            _cursor.RngRuleIdentity = start.CursorRngRuleIdentity;
            MarkCursorDirty();
        }
        if (start is { InitialContinuation: { } initial } &&
            (start.ExplicitOriginChangeId.Length == 0 || _cursor.PendingOriginChangeId == start.ExplicitOriginChangeId))
        {
            SetResultContinuation(initial);
            if (start.ExplicitOriginChangeId.Length > 0)
            {
                // Consume only the origin change frozen by this successfully started run.
                _cursor.PendingOriginChangeId = "";
                MarkCursorDirty();
            }
        }
        _historyRunElapsed = 0;
        if (prepared.History is { } history)
        {
            _changedHistories.Add(history.Id);
            history.RunCount++;
            history.LastUsedAtUtc = prepared.StartedAtUtc;
            if (history.EnvironmentSignature is { SemanticSchemaVersion: 0 } recorded &&
                _environment.SemanticSchemaVersion > 0 && SearchEnvironmentIdentity.IsComparable(recorded) &&
                SearchEnvironmentIdentity.IsComparable(_environment) && recorded.Fingerprint == _environment.Fingerprint)
            {
                recorded.SemanticSchemaVersion = _environment.SemanticSchemaVersion;
                recorded.SemanticDomains = new(_environment.SemanticDomains, StringComparer.Ordinal);
                recorded.SemanticOverallHash = _environment.SemanticOverallHash;
                recorded.VanillaData = _environment.VanillaData;
            }
        }
        ResultsRevision++; MarkWorkspaceDirty();
        try { TrimQueryHistory(); }
        catch (Exception exception) { RecordPresentationFailure(exception, "QueryHistoryPruning"); }
    }

    internal void SaveResultProgress(SearchProgressSnapshot progress)
    {
        if (ActiveHistory is { } changed) _changedHistories.Add(changed.Id);
        ObserveProgressChange(_workspace.ResultProgress, progress);
        if (ActiveHistory is { } history)
            history.ElapsedSeconds += Math.Max(0, progress.ElapsedSeconds - _historyRunElapsed);
        _historyRunElapsed = progress.ElapsedSeconds;
        _workspace.ResultProgress = progress;
        if (ActiveHistory is { } record) record.Progress = progress;
    }

    public void AppendResult(SearchCandidate candidate, string queryFingerprint, QueryHistoryEntry? targetHistory = null,
        SearchResultBatch? targetBatch = null, SearchFeedbackAttempt? attempt = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var result = SearchResultProjection.FromCandidate(candidate, queryFingerprint ?? string.Empty,
            targetBatch is not null ? targetBatch.Context : _workspace.ResultContext,
            exception => RecordPresentationFailure(exception, "ResultContext", candidate.Seed));
        result.SearchStartedAtUtc = (targetBatch ?? _resultBatch)?.Start?.StartedAtUtc ?? _workspace.ResultsStartedAtUtc;
        if ((targetBatch ?? _resultBatch)?.Start is { } origin)
            result.Delivery = SearchRowReceipt.Delivered(origin, attempt, candidate);
        RecordHistoryResult(result, targetHistory, targetBatch);
        RecordLiveResult(candidate, targetBatch);
    }

    public ulong CurrentNextCursorOrdinal => _cursor.NextCursor;
    public ulong CurrentPersistentOriginOrdinal => _cursor.PersistentOrigin;
    public string CurrentNextCursorSeed => Beta110SeedCodec.FormatOrdinal(Math.Min(_cursor.NextCursor, Beta110SeedCodec.SpaceSize - 1UL));
    public string CurrentPersistentOriginSeed => Beta110SeedCodec.FormatOrdinal(Math.Min(_cursor.PersistentOrigin, Beta110SeedCodec.SpaceSize - 1UL));

    public bool TrySetPersistentOrigin(string rawSeed, out string canonicalSeed, out string issue)
    {
        canonicalSeed = string.Empty;
        if (!Beta110SeedCodec.TryParseOrdinal(rawSeed?.Trim() ?? string.Empty, out ulong ordinal, out canonicalSeed, out issue))
            return false;
        if (ordinal >= Beta110SeedCodec.SpaceSize)
        {
            issue = "PersistentOriginOutsideVisibleSeedSpace";
            return false;
        }
        SetPersistentOriginOrdinal(ordinal, "Manual");
        return true;
    }

    public string RandomizePersistentOrigin()
    {
        ulong ordinal = RandomVisibleOrdinal();
        SetPersistentOriginOrdinal(ordinal, "SystemRandom");
        return Beta110SeedCodec.FormatOrdinal(ordinal);
    }

    public void ObserveSafeNextCursor(ulong nextOrdinal)
    {
        if (nextOrdinal >= Beta110SeedCodec.SpaceSize)
            return;
        if (_cursor.NextCursor == nextOrdinal)
            return;
        _cursor.NextCursor = nextOrdinal;
        MarkCursorDirty();
    }

    public void CommitEndOfSpaceWrap()
    {
        _cursor.NextCursor = 0UL;
        _cursor.WrapCount++;
        MarkCursorDirty();
        PersistenceNotice(() => RuntimeLog.Info($"persistentSearchCursorWrap=true;nextCursor=0;wrapCount={_cursor.WrapCount}"));
    }

    public void EnsureEnvironment(SearchEnvironmentSignature current)
    {
        ArgumentNullException.ThrowIfNull(current);
        EnvironmentResetOccurred = false;
        EnvironmentResetReason = string.Empty;
        if (!SearchEnvironmentIdentity.IsComparable(current))
        {
            PersistenceNotice(() => RuntimeLog.Warn($"searchWorkspaceEnvironmentCheckDeferred=true;reason=CurrentSignatureUnavailable;issue={current.CaptureIssue};workspacePreserved=true"));
            // An old successful capture is not evidence about this process.
            SetEnvironment(current);
            return;
        }
        // An unknown historical signature establishes the current capture without
        // invalidating saved state. Only known differences trigger a reset.
        var comparison = SearchEnvironmentIdentity.Compare(_environment, current);
        if (!string.IsNullOrWhiteSpace(_environment.Fingerprint) &&
            comparison.Status == SearchEnvironmentComparisonStatus.Changed && comparison.Reasons.Count > 0)
        {
            EnvironmentResetOccurred = true;
            EnvironmentResetReason = string.Join(",", comparison.Reasons);
            PersistenceNotice(() => RuntimeLog.Warn(
                "searchWorkspaceEnvironmentReset=true;" +
                $"reasons={EnvironmentResetReason};" +
                $"oldGameVersion={_environment.GameVersionIdentity};newGameVersion={current.GameVersionIdentity};" +
                $"oldCatalog={_environment.CatalogFingerprint};newCatalog={current.CatalogFingerprint};" +
                $"oldUnlock={_environment.UnlockFingerprint};newUnlock={current.UnlockFingerprint}"));
            // Reuse is keyed by the new signature. Keep saved requests, including
            // embedded drafts from versions before the separate workbench files.
            ResultsRevision++;
        }
        SetEnvironment(current);
        if (EnvironmentResetOccurred) FlushWorkspace();
        FlushEnvironment();
    }

    public void Tick(double deltaSeconds)
    {
        double delta = Math.Max(0d, deltaSeconds);
        if (_preferencesDirty && (_preferencesDirtyAge += delta) >= PreferenceDebounceSeconds)
            FlushPreferences();
        if (HasPendingWorkspaceCommit && (_workspaceDirtyAge += delta) >= SearchCheckpointSeconds)
            FlushSearchCheckpoint(background: true);
        if (_predictorContextDirty && (_predictorContextDirtyAge += delta) >= WorkspaceDebounceSeconds)
            FlushPredictorContext();
    }

    public void FlushAll()
    {
        FlushPreferences();
        FlushCursor();
        FlushPredictorContext();
        FlushEnvironment();
    }

    private void SetEnvironment(SearchEnvironmentSignature current)
    {
        if (_environment.HasSameStoredContent(current)) return;
        _environment = current.Snapshot();
        _environmentDirty = true;
    }

    private void FlushEnvironment()
    {
        if (_environmentDirty && WriteNow("search_environment.json", _environment))
            _environmentDirty = false;
    }

    public void FlushCursor() => FlushSearchCheckpoint(background: false);

    public void FlushWorkspace() => FlushSearchCheckpoint(background: false);
    private static SearchCursorDocument CopyCursor(SearchCursorDocument cursor) => new()
    { Initialized = cursor.Initialized, PersistentOrigin = cursor.PersistentOrigin,
        NextCursor = cursor.NextCursor, WrapCount = cursor.WrapCount, MappedCursors = new(cursor.MappedCursors ?? new()),
        PendingOriginChangeId = cursor.PendingOriginChangeId, GameVersionIdentity = cursor.GameVersionIdentity,
        RngRuleIdentity = cursor.RngRuleIdentity, CheckpointId = cursor.CheckpointId };

    private void SetPersistentOriginOrdinal(ulong ordinal, string source)
    {
        _cursor.Initialized = true;
        _cursor.PersistentOrigin = ordinal;
        _cursor.NextCursor = ordinal;
        _cursor.PendingOriginChangeId = Guid.NewGuid().ToString("N");
        MarkCursorDirty();
        FlushCursor();
        PersistenceNotice(() => RuntimeLog.Info(
            $"persistentSearchOriginChanged=true;source={source};origin={ordinal};seed={Beta110SeedCodec.FormatOrdinal(ordinal)};nextCursor={ordinal}"));
    }

    private void EnsureCursorInitialized()
    {
        if (_cursor.Initialized && _cursor.NextCursor < Beta110SeedCodec.SpaceSize)
            return;
        ulong ordinal = RandomVisibleOrdinal();
        _cursor = new SearchCursorDocument
        {
            Initialized = true,
            PersistentOrigin = ordinal,
            NextCursor = ordinal,
            WrapCount = 0
        };
        MarkCursorDirty();
        FlushCursor();
        PersistenceNotice(() => RuntimeLog.Info($"persistentSearchCursorInitialized=true;origin={ordinal};seed={Beta110SeedCodec.FormatOrdinal(ordinal)};randomSource=SystemCryptographicRandom"));
    }

    private static ulong RandomVisibleOrdinal()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        ulong value = BitConverter.ToUInt64(bytes);
        return value % Beta110SeedCodec.SpaceSize;
    }

    private void NormalizeDocuments()
    {
        NormalizePreferences();
        _workspace.SchemaVersion = SchemaVersion;
        _workspace.Results ??= new List<PersistedSearchResult>();
        _workspace.AuxiliaryIssues ??= [];
        foreach (string detail in _auxiliaryFailures)
            if (!_workspace.AuxiliaryIssues.Contains(detail, StringComparer.Ordinal)) _workspace.AuxiliaryIssues.Add(detail);
        if (_workspace.AuxiliaryIssues.Exists(IsWorkspaceWriteIssue)) MarkWorkspaceDirty();
        NormalizePredictorContext();
        // Pre-cutover SearchDraft embedded run/session controls. They are deliberately
        // no longer semantic draft state. Existing persistent cursor and runtime settings
        // remain authoritative; the UI-local run draft is repopulated on the next save.
        if (_workspace.Draft is not null && _workspace.RunDraft is null)
        {
            PersistenceNotice(() => RuntimeLog.Info("searchWorkspaceRunDraftMigrated=true;legacyEmbeddedRunOptionsDropped=true"));
        }
        // Beta 19.x stored Combat Reward as battle-bound rows. The current Draft
        // owns independent Card/Potion sequences. System.Text.Json can deserialize
        // the old object with null constructor-backed members, so normalize only
        // that local Draft block to Empty instead of letting UI restore fail later.
        if (_workspace.Draft?.CombatRewardDraft is { } rewardDraft &&
            (rewardDraft.Cards is null || rewardDraft.Potions is null))
        {
            _workspace.Draft = _workspace.Draft with { CombatRewardDraft = CombatRewardSearchDraft.Empty };
            PersistenceNotice(() => RuntimeLog.Info("searchWorkspaceCombatRewardDraftMigrated=true;legacyBattleBundleDropped=true"));
        }
        _cursor.SchemaVersion = SchemaVersion;
        _environment.SchemaVersion = SchemaVersion;
    }

    private void MarkWorkspaceDirty() => _workspaceDirty = true;
    private void MarkHistoryDirty(QueryHistoryEntry history)
    {
        _changedHistories.Add(history.Id);
        MarkWorkspaceDirty();
    }
    private void MarkCursorDirty() { _cursorDirty = true; _cursorBackedByCommit = false; }
}
