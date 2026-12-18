using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    internal const int ResultsPerQuery = 30;
    internal const int MaximumQueryHistoryLimit = 999;
    // Current-process display may exceed the disk quota when the search target does.
    private double _historyRunElapsed;
    internal bool CanSaveQueryHistory => !_unreadableDocuments.Contains(WorkspaceFileName);
    internal string QueryHistoryIssue { get; private set; } = "";
    internal IReadOnlyList<PersistedSearchResult> DisplayResults => _resultBatch?.Results ?? _workspace.Results;
    internal string CurrentEnvironmentFingerprint => SearchEnvironmentIdentity.IsComparable(_environment) ? _environment.Fingerprint : "";
    internal SearchEnvironmentComparison EnvironmentComparison(QueryHistoryEntry? record, SearchEnvironmentSignature? current = null)
    {
        var comparison = SearchEnvironmentIdentity.Compare(record?.EnvironmentSignature ?? (record is null ? null :
            new SearchEnvironmentSignature(0) { GameVersionIdentity = record.Context?.GameVersion ?? record.Draft.GameVersion }), current ?? _environment);
        return record is not null && QueryHistoryIdentity.UsesPreviousTreasureRules(record)
            ? comparison with { Status = SearchEnvironmentComparisonStatus.Changed, Reasons = [.. comparison.Reasons, "TreasureClaimRuleChanged"] }
            : comparison;
    }
    internal SeedQueryAssociation? ResultAssociation(string seed, QueryHistoryEntry? record = null)
    {
        record ??= ActiveHistory;
        if (record is null) return null;
        var result = record.Results.FirstOrDefault(r => r.Seed == seed) ??
            (record == ActiveHistory ? DisplayResults.FirstOrDefault(r => r.Seed == seed) : null);
        if (result is null) return null;
        return PresentedAssociation(record, result, AssociationFor(record, result));
    }
    internal bool IsHistoricalTrialMatch(PersistedSearchResult result, QueryHistoryEntry? record = null)
    {
        record ??= result.SourceAssociation?.SearchRecordId is { Length: > 0 } id
            ? _workspace.QueryHistory.FirstOrDefault(history => history.Id == id)
            : ActiveHistory;
        return PreviousTrialCaseMismatch(record, result);
    }

    private static bool PreviousTrialCaseMismatch(QueryHistoryEntry? record, PersistedSearchResult result)
    {
        // The persisted draft keeps the authored Trial requirement. A verified
        // row for the wrong case is stale even when the old pool itself was not saved.
        return result.EffectiveValidationDisposition == SearchDisposition.Match &&
            record?.Draft is { Mode: WorldGameMode.Singleplayer, Players.Count: 0, Query.Players.Count: 0,
                Query.TransformationAggregate.TrialNondescript: true } &&
            PersistedSearchResult.HasUnrevisedTrialAggregate(result.QueryFingerprint) == true &&
            ProfileSeedRules.TryCanonicalizePredictionSeed(Beta111Profile.Instance, result.Seed, out string seed, out _) &&
            EventResultTransformSemantics.RejectsTrialCase(Beta111Profile.Instance.ComputeRootSeed(seed),
                EventResultConditionKind.TrialNondescriptInitialBasicsContains, playerSlot: 0);
    }

    private static SeedQueryAssociation? PresentedAssociation(QueryHistoryEntry? record, PersistedSearchResult result,
        SeedQueryAssociation? association) =>
        association is not null && PreviousTrialCaseMismatch(record, result)
            ? association with { Kind = SeedQueryAssociationKind.HistoricalFromSearch }
            : association;

    internal SeedLibraryEntry PresentFavorite(SeedLibraryEntry entry)
    {
        if (entry.ResultProvenance is not { ValidationDisposition: SearchDisposition.Match } origin) return entry;
        if (!origin.IsHistoricalTrialMatch && origin.TrialEvidence != FavoriteTrialEvidence.ConflictingCase)
        {
            // One record can merge attempts from either side of the rule change.
            // Its last 30 rows need not contain the attempt that was bookmarked.
            var source = string.IsNullOrEmpty(origin.SearchRecordId) || string.IsNullOrEmpty(origin.SourceQueryKey) ||
                string.IsNullOrEmpty(origin.SourceEnvironmentFingerprint) ? null :
                _workspace.QueryHistory.FirstOrDefault(record => record.Id == origin.SearchRecordId &&
                record.QueryKey == origin.SourceQueryKey && record.EnvironmentFingerprint == origin.SourceEnvironmentFingerprint);
            var evidence = OriginalTrialEvidence(source, origin, entry);
            if (evidence == origin.TrialEvidence) return entry;
            origin = origin with { TrialEvidence = evidence };
            if (evidence != FavoriteTrialEvidence.ConflictingCase) return entry with { ResultProvenance = origin };
        }
        return entry with
        {
            ResultProvenance = origin,
            QueryAssociations = entry.QueryAssociations.Select(association => association.QueryKey == origin.SourceQueryKey &&
                association.SearchRecordId == origin.SearchRecordId && association.EnvironmentFingerprint == origin.SourceEnvironmentFingerprint &&
                association.Kind == SeedQueryAssociationKind.VerifiedFromSearch
                ? association with { Kind = SeedQueryAssociationKind.HistoricalFromSearch } : association).Distinct().ToArray()
        };
    }

    private static FavoriteTrialEvidence OriginalTrialEvidence(QueryHistoryEntry? source, SeedLibraryResultProvenance origin,
        SeedLibraryEntry entry)
    {
        // An independent recheck with no association stored the row's semantic
        // fingerprint as its source key. Ordinary linked favorites stored a hash.
        var fallback = origin.TrialEvidence == FavoriteTrialEvidence.Unaffected ||
            string.IsNullOrEmpty(origin.SearchRecordId) && PersistedSearchResult.HasUnrevisedTrialAggregate(origin.SourceQueryKey) == false
            ? FavoriteTrialEvidence.Unaffected : FavoriteTrialEvidence.SourceMatchOnly;
        if (source is null) return fallback;
        if (source.Draft.Query.TransformationAggregate?.TrialNondescript != true) return FavoriteTrialEvidence.Unaffected;
        if (source.Draft is not { Mode: WorldGameMode.Singleplayer, Players.Count: 0, Query.Players.Count: 0 } ||
            !ProfileSeedRules.TryCanonicalizePredictionSeed(Beta111Profile.Instance, origin.SourceSeed, out var seed, out _)) return fallback;
        var context = source.Context;
        if (context is null && entry.Context is { } saved && entry.Seed == seed && !string.IsNullOrEmpty(origin.SourceContextIdentity) &&
            origin.SourceContextIdentity == SeedLibraryStore.ContextIdentity(seed, saved)) context = saved;
        if (context is not { Mode: WorldGameMode.Singleplayer, Profile: RuntimeProfileId.Beta111, Players.Count: 1 } ||
            context.Players[0].Slot != 0) return fallback;
        return EventResultTransformSemantics.RejectsTrialCase(Beta111Profile.Instance.ComputeRootSeed(seed),
            EventResultConditionKind.TrialNondescriptInitialBasicsContains, playerSlot: 0)
            ? FavoriteTrialEvidence.ConflictingCase : FavoriteTrialEvidence.Unaffected;
    }

    private static SeedQueryAssociation AssociationFor(QueryHistoryEntry record, PersistedSearchResult result) =>
        new(record.QueryKey, result.IsUnverified || result.EffectiveValidationDisposition != SearchDisposition.Match
            ? SeedQueryAssociationKind.UnverifiedFromSearch
            : record.IdentityVersion == 2 && record.EnvironmentKnown
                ? SeedQueryAssociationKind.VerifiedFromSearch : SeedQueryAssociationKind.LegacyUnspecified,
            record.EnvironmentFingerprint, record.Id);
    internal QueryHistoryEntry? ActiveHistory => _workspace.QueryHistory?.FirstOrDefault(q => q.Id == _workspace.ActiveHistoryId);
    internal bool DisplaysPreviousRngRules => ActiveHistory is { } history &&
        EnvironmentComparison(history).Reasons.Contains(SearchEnvironmentIdentity.RngRulesChanged);
    internal bool DisplaysPreviousTreasureRules => ActiveHistory is { } history && QueryHistoryIdentity.UsesPreviousTreasureRules(history);

    internal IReadOnlyList<QueryHistoryEntry> RecentQueries => _workspace.QueryHistory.Where(q => q.RunCount > 0)
        .OrderByDescending(q => q.LastUsedAtUtc).Take(_preferences.QueryHistoryLimit).ToArray();
    // Preset stores freeze intent and replace definitions on edit. Share identity
    // by that frozen Workbench instance, so metadata/environment edits retain it.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkbenchSearchDraft, PresetQueryIdentity> _presetKeys = new();
    private sealed record PresetQueryIdentity(string Key);
    private IReadOnlyList<SearchPresetDefinition>? _indexedPresets;
    private Dictionary<string, IReadOnlyList<SearchPresetDefinition>> _presetsByQuery = new(StringComparer.Ordinal);
    internal string QueryKeyForPreset(SearchPresetDefinition preset) => preset.Workbench is { } draft
        ? _presetKeys.GetValue(draft, value => new(QueryHistoryIdentity.Key(value))).Key : "";
    internal string NormalizeQueryKey(string key) => _workspace.LegacyQueryAliases.GetValueOrDefault(key, key);
    // Browsing compares authored conditions across environments. Execution, retries,
    // automatic validation and favorite associations still require their original keys.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkbenchSearchDraft, PresetQueryIdentity> _browseKeys = new();
    internal string BrowseKey(WorkbenchSearchDraft draft) => _browseKeys.GetValue(draft, value =>
        new(QueryHistoryIdentity.Key(value with { UseFullUnlocks = true }))).Key;

    internal IReadOnlyList<QueryHistoryEntry> QueriesForPreset(SearchPresetDefinition preset)
    {
        if (preset.Workbench is not { } draft) return [];
        string key = BrowseKey(draft.ForNewSearch());
        return _workspace.QueryHistory.Where(record => BrowseKey(record.Draft) == key)
            .OrderByDescending(record => record.LastUsedAtUtc).ToArray();
    }
    internal IReadOnlyList<SearchPresetDefinition> PresetsForQuery(string key)
    {
        var all = _presets.GetAll();
        if (!ReferenceEquals(_indexedPresets, all))
        {
            _presetsByQuery = all.Where(p => p.Source == SearchPresetSource.User)
                .GroupBy(QueryKeyForPreset, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<SearchPresetDefinition>)Array.AsReadOnly(g.ToArray()), StringComparer.Ordinal);
            _indexedPresets = all;
        }
        return _presetsByQuery.GetValueOrDefault(NormalizeQueryKey(key)) ?? [];
    }

    internal void SetQueryHistoryLimit(int count)
    {
        _preferences.QueryHistoryLimit = Math.Clamp(count, 1, MaximumQueryHistoryLimit);
        TrimQueryHistory(); MarkPreferencesDirty(); FlushPreferences(); FlushWorkspace();
    }

    internal QueryHistoryEntry EnsureQuery(WorkbenchSearchDraft draft, SeedLibraryContext? context)
    {
        string key = QueryHistoryIdentity.Key(draft);
        bool known = SearchEnvironmentIdentity.IsComparable(_environment);
        string environment = known
            ? QueryHistoryIdentity.EnvironmentKey(draft, _environment)
            : "unknown:" + _workspace.ResultBatchId;
        var record = SearchQueryProjection.Find(_workspace.QueryHistory, key, environment, _environment, known);
        if (record is not null) return record;
        record = SearchQueryProjection.Create(FreezeDraft(draft), context is null ? null : SeedLibraryStore.CloneContext(context),
            _environment, _workspace.ResultBatchId, _workspace.QueryHistory);
        if (_unreadableHistories.ContainsKey(record.Id)) record.Id += ":" + Guid.NewGuid().ToString("N");
        _workspace.QueryHistory.Add(record); MarkWorkspaceDirty();
        return record;
    }

    internal void PruneAndFlushQueryHistory()
    {
        TrimQueryHistory(); FlushWorkspace();
    }

    private QueryHistoryEntry? FindCurrentQuery(WorkbenchSearchDraft draft)
    {
        if (!SearchEnvironmentIdentity.IsComparable(_environment)) return null;
        return FindCurrentQuery(QueryHistoryKeys.For(draft, _environment));
    }

    private QueryHistoryEntry? FindCurrentQuery(QueryHistoryKeys keys) => keys.KnownEnvironment is { } environment
        ? SearchQueryProjection.Find(_workspace.QueryHistory.Where(record => record.IdentityVersion == 2),
            keys.QueryKey, environment, _environment, known: true, PreferredHistoryId)
        : null;

    internal int ResultCountForQuery(WorkbenchSearchDraft draft)
    {
        var record = FindCurrentQuery(draft);
        return record is null ? 0 : _processBatches.TryGetValue(record.Id, out var batch) ? batch.Results.Count : record.Results.Count;
    }

    internal void ActivateQueryResults(WorkbenchSearchDraft draft)
    {
        if (Runtime.HasSearchInFlight) return;
        var record = FindCurrentQuery(draft);
        string selection = record?.Id ?? "empty:" + QueryHistoryIdentity.RecordId(QueryHistoryIdentity.Key(draft),
            QueryHistoryIdentity.EnvironmentKey(draft, _environment));
        if (_workspace.ResultBatchId == selection || record is not null && record.Id == _workspace.ActiveHistoryId) return;
        if (_lastSearch is null)
        {
            _lastSearch = _workspace;
            _workspace = _workspace.ForDisplay();
        }
        ProjectActiveHistory(_workspace, record);
        _workspace.ResultBatchId = selection;
        if (record is not null && _processBatches.TryGetValue(record.Id, out var batch)) InstallBatch(batch);
        else InstallBatch(new(selection, record?.Id ?? "", record?.Draft ?? draft.ToPresetIntent(), record?.Context, _workspace.Results));
        _workspace.ResultDraft = record?.Draft ?? draft.ToPresetIntent();
        _workspace.ResultContext = record?.Context;
        _workspace.ResultsSkipExactValidation = _workspace.Results.Any(r => r.IsUnverified);
        ResultsRevision++;
    }

    internal void TrimQueryHistory()
    {
        var userPresets = _presets.GetAll().Where(p => p.Source == SearchPresetSource.User).ToArray();
        var pinned = userPresets.Select(QueryKeyForPreset).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        // Historical preset links remain archived data, not current intent proof.
        var recent = RecentQueries.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);
        int removed = _workspace.QueryHistory.RemoveAll(q => !recent.Contains(q.Id) && !pinned.Contains(q.QueryKey) &&
            q.Id != _workspace.ActiveHistoryId && q.Id != _lastSearch?.ActiveHistoryId &&
            q.Continuation?.PendingCandidates.Count is not > 0 && !q.RetainedContinuations.Any(c => c.PendingCandidates.Count > 0) &&
            !q.ManualValidationCandidates.Any(c => c.Continuation.PendingCandidates.Count > 0) &&
            q.Continuation?.UnreceivedOrdinals?.Count is not > 0 && !q.RetainedContinuations.Any(c => c.UnreceivedOrdinals?.Count > 0));
        foreach (var query in _workspace.QueryHistory)
            if (query.Results.Count > ResultsPerQuery)
            {
                query.Results.RemoveRange(0, query.Results.Count - ResultsPerQuery);
                _changedHistories.Add(query.Id);
                MarkWorkspaceDirty();
            }
        if (removed != 0) MarkWorkspaceDirty();
    }

    private void RecordHistoryResult(PersistedSearchResult result, QueryHistoryEntry? targetHistory = null, SearchResultBatch? targetBatch = null)
    {
        var history = targetBatch is not null ? targetHistory : ActiveHistory;
        if (history is { } record)
        {
            _changedHistories.Add(record.Id);
            if (!_workspace.QueryHistory.Any(entry => entry.Id == record.Id))
            {
                _workspace.QueryHistory.Add(record);
                MarkWorkspaceDirty();
            }
            result.SourceAssociation = AssociationFor(record, result);
            Accumulate(record.Results, result);
            if (record.Results.Count > ResultsPerQuery) record.Results.RemoveAt(0);
            if (ActiveHistory?.Id == record.Id) _workspace.Results = record.Results.ToList();
        }
        else if (targetBatch is null || ReferenceEquals(targetBatch, _resultBatch))
        {
            Accumulate(_workspace.Results, result);
            if (_workspace.Results.Count > ResultsPerQuery) _workspace.Results.RemoveAt(0);
        }
        if (_resultBatch is null) InstallBatch(new(_workspace.ResultBatchId, _workspace.ActiveHistoryId,
            _workspace.ResultDraft, _workspace.ResultContext, _workspace.Results));
        (targetBatch ?? _resultBatch)!.Accumulate(result);
        ResultsRevision++;
        if ((targetBatch is null || ReferenceEquals(targetBatch, _resultBatch)) && (history?.Id ?? "") == _workspace.ActiveHistoryId)
        {
            if (history is null)
            {
                _receivedSinceWorkspace.RemoveAll(previous => previous.Seed == result.Seed);
                _receivedSinceWorkspace.Add(_workspace.Results[^1]);
                if (_receivedSinceWorkspace.Count > ResultsPerQuery) _receivedSinceWorkspace.RemoveAt(0);
            }
            if (_lastSearch is null) _runDirty = true;
            else MarkWorkspaceDirty();
        }
        else MarkWorkspaceDirty();
    }

    internal static void Accumulate(List<PersistedSearchResult> rows, PersistedSearchResult result)
    {
        var previous = rows.FirstOrDefault(r => r.Seed == result.Seed);
        if (previous is not null)
        {
            rows.Remove(previous);
            // A later unchecked candidate cannot downgrade an already verified seed.
            if (!previous.IsUnverified && result.IsUnverified) result = previous;
        }
        rows.Add(result);
    }

    private static void NormalizeHistoryEntry(QueryHistoryEntry record)
    {
        if (record?.Draft is null || record.Draft.Version is not (1 or 2 or 3 or 4 or 5) || string.IsNullOrWhiteSpace(record.Id) || record.QueryKey is null || record.IdentityVersion > 2)
            throw new InvalidDataException("QueryHistory.UnsupportedRecord");
        SearchPresetCompatibilityResolver.ValidateWorkbenchShape(record.Draft);
        record.Results ??= [];
        record.MapScans ??= [];
        record.RetainedContinuations ??= [];
        record.ManualValidationSources ??= [];
        record.ManualValidationCandidates ??= [];
        // Trim and resume both dereference these obligations. An incomplete
        // snapshot belongs with its original row, never with another query.
        static bool Usable(SearchContinuationSnapshot? saved) =>
            saved?.PendingCandidates is not null && saved.PublishedOrdinals is not null &&
            saved.PendingCandidates.All(candidate => candidate is not null);
        if ((record.Continuation is not null && !Usable(record.Continuation)) ||
            record.RetainedContinuations.Any(c => !Usable(c)) ||
            record.ManualValidationCandidates.Any(c => c?.Original is null || !Usable(c.Continuation)))
            throw new InvalidDataException("QueryHistory.UnreadableContinuation");
        if (record.IdentityVersion < 2)
        {
            // Historical environment evidence is retained, never assigned today's authority.
            string intentKey = QueryHistoryIdentity.Key(record.Draft);
            record.QueryKey = intentKey;
            record.IdentityVersion = 1;
        }
        // Older rows can inherit only their actual containing record's
        // provenance, never whichever query happens to be active now.
        foreach (var result in record.Results)
            result.SourceAssociation ??= AssociationFor(record, result);
    }

    private void NormalizeQueryHistory(bool importing)
    {
        _preferences.QueryHistoryLimit = Math.Clamp(_preferences.QueryHistoryLimit, 1, MaximumQueryHistoryLimit);
        _workspace.QueryHistory ??= [];
        _workspace.LegacyPresetQueryKeys ??= [];
        _workspace.LegacyQueryAliases ??= [];
        if (_workspace.QueryHistory.Count == 0 && _workspace.ResultDraft is { Version: < 5 } draft &&
            !_workspace.ResultBatchId.StartsWith("empty:", StringComparison.Ordinal) &&
            (_workspace.ResultsStartedAtUtc is not null || _workspace.Results.Count > 0))
        {
            var migrated = EnsureQuery(draft, _workspace.ResultContext);
            migrated.IdentityVersion = 1;
            migrated.EnvironmentKnown = false;
            migrated.EnvironmentFingerprint = "";
            migrated.RuntimeEnvironmentFingerprint = "";
            migrated.EnvironmentSignature = null;
            migrated.Id = "legacy:" + migrated.Id;
            migrated.RunCount = 1;
            migrated.LastUsedAtUtc = _workspace.ResultsStartedAtUtc ?? DateTimeOffset.UtcNow;
            migrated.ElapsedSeconds = _workspace.ResultProgress?.ElapsedSeconds ?? 0;
            migrated.Progress = _workspace.ResultProgress;
            migrated.Continuation = _workspace.ResultContinuation;
            foreach (var result in _workspace.Results) Accumulate(migrated.Results, result);
            _workspace.ActiveHistoryId = migrated.Id;
        }
        if (!importing) TrimQueryHistory();
        if (ActiveHistory is { } active) ProjectActiveHistory(_workspace, active);
        else if (_workspace.Results.Count > ResultsPerQuery)
            _workspace.Results = _workspace.Results.TakeLast(ResultsPerQuery).ToList();
    }

    private void LoadQueryHistory(bool importing)
    {
        try { NormalizeQueryHistory(importing); }
        catch (Exception ex)
        {
            // Protect the original file just like unreadable workbench/preset
            // documents. Current-process edits must not overwrite unknown intent.
            QueryHistoryIssue = ex.Message;
            _unreadableDocuments.Add("search_workspace.json");
            _workspace.QueryHistory = [];
            _workspace.ActiveHistoryId = "";
            RecordPresentationFailure(ex, "QueryHistoryReadProtected");
        }
    }
}
