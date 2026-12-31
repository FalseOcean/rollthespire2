using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private sealed record ResultGroup(QueryHistoryEntry? History, SearchEnvironmentSignature? Environment,
        string? Version, IReadOnlyList<PersistedSearchResult> Rows, bool Active, bool CurrentStart = false,
        DateTimeOffset? StartedAt = null, bool CanRecheck = true);
    private int _resultPage, _visibleResultCount;

    private List<ResultGroup> ResultGroups(WorkbenchSearchDraft? requested = null)
    {
        var workspace = _persistence.Workspace;
        var batch = _persistence.ResultBatch;
        var active = _persistence.ActiveHistory;
        var draft = batch?.Draft ?? workspace.ResultDraft ?? active?.Draft;
        var selected = requested ?? draft;
        if (selected is null) return [];
        string key = _persistence.BrowseKey(selected);
        string executionKey = requested is null && active is not null ? active.QueryKey : QueryHistoryIdentity.Key(selected);
        var groups = new List<ResultGroup>();
        void Add(QueryHistoryEntry? record, IReadOnlyList<PersistedSearchResult> rows, bool activeRecord)
        {
            var start = activeRecord ? batch?.Start : null;
            var environment = record?.EnvironmentSignature ?? start?.Environment;
            string? version = record?.Context?.GameVersion ?? record?.Draft.GameVersion ?? draft?.GameVersion;
            bool canRecheck = record is not null && _persistence.NormalizeQueryKey(record.QueryKey) ==
                _persistence.NormalizeQueryKey(executionKey);
            foreach (var run in rows.GroupBy(row => row.SearchStartedAtUtc))
            {
                bool current = activeRecord && _persistence.Runtime.ShowingLatestBatch && (start is null ? _persistence.Runtime.Receiving :
                    start.Environment.HasSameStoredContent(_persistence.Environment) && run.Key == start.StartedAtUtc);
                groups.Add(new(record, environment, version, run.ToArray(), current, current && start is not null,
                    run.Key, canRecheck));
            }
        }
        if (draft is not null && _persistence.BrowseKey(draft) == key)
            Add(active, _persistence.DisplayResults, true);
        foreach (var record in workspace.QueryHistory)
            if (record.Id != active?.Id && record.Results.Count > 0 && _persistence.BrowseKey(record.Draft) == key)
                Add(record, record.Results, false);
        return groups.OrderByDescending(group => group.Active)
            .ThenByDescending(group => group.StartedAt).ThenByDescending(group => group.History?.LastUsedAtUtc).ToList();
    }

    private bool IsCurrentBatchObservation(PersistedSearchResult row) =>
        _persistence.ResultBatch is { Start: { } start } batch && batch.LiveResults.TryGetValue(row.Seed, out var live) &&
        live.Start.BatchId == start.BatchId && ReferenceEquals(live.Observation, row);

    private string ResultCounts(IReadOnlyList<PersistedSearchResult> rows, QueryHistoryEntry? history, bool skippedExact)
    {
        int rejectedCount = rows.Count(row => row.EffectiveValidationDisposition == SearchDisposition.NoMatch);
        int historicalCount = rows.Count(row => _persistence.IsHistoricalTrialMatch(row, history));
        int confirmedCount = rows.Count(row => row.EffectiveValidationDisposition == SearchDisposition.Match) - historicalCount;
        int unverifiedCount = rows.Count - confirmedCount - historicalCount - rejectedCount;
        string counts = historicalCount > 0
            ? _text.Format("workflow.trial_history_results_count", confirmedCount, unverifiedCount, historicalCount)
            : skippedExact || unverifiedCount > 0 || rejectedCount > 0
            ? _text.Format("workflow.mixed_results_count", confirmedCount, unverifiedCount)
            : _text.Format("workflow.results_count", rows.Count);
        if (rejectedCount > 0)
            counts += "　" + _text.Format("workflow.rejected_results_count", rejectedCount);
        return counts;
    }

    private void RenderResultGroups(List<ResultGroup> groups)
    {
        const int pageSize = SearchWorkspace.ResultsPerQuery;
        int pages = Math.Max(1, (_visibleResultCount + pageSize - 1) / pageSize);
        _resultPage = Math.Clamp(_resultPage, 0, pages - 1);
        if (pages > 1)
        {
            var navigation = new HBoxContainer();
            var previous = _p.Button(_text.Get("workbench.previous"));
            previous.Disabled = _resultPage == 0;
            previous.Pressed += () => { _resultPage--; RenderResults(); };
            var next = _p.Button(_text.Get("workbench.next"));
            next.Disabled = _resultPage + 1 == pages;
            next.Pressed += () => { _resultPage++; RenderResults(); };
            navigation.AddChild(previous);
            navigation.AddChild(_p.Label($"{_resultPage + 1} / {pages}", 16));
            navigation.AddChild(next);
            _resultRows!.AddChild(navigation);
        }
        var checks = new List<ResultCheckRow>();
        int skip = _resultPage * pageSize, remaining = pageSize;
        foreach (var sourceGroup in groups)
        {
            if (skip >= sourceGroup.Rows.Count) { skip -= sourceGroup.Rows.Count; continue; }
            var group = sourceGroup with { Rows = SearchResultBrowse.InDisplayOrder(sourceGroup.Rows) };
            var source = _p.Label(ResultSourceLabel(group), 16, true);
            source.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            source.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _resultRows!.AddChild(source);
            if (!group.Active && group.Rows.Any(row => row.EffectiveValidationDisposition != SearchDisposition.Match))
            {
                var summary = _p.Label(ResultCounts(group.Rows, group.History, false), 16);
                summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _resultRows.AddChild(summary);
                if (group.Rows.Any(row => row.IsUnfiltered))
                {
                    var warning = _p.Label(_text.Get("workflow.unfiltered_warning"), 16, true);
                    warning.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    _resultRows.AddChild(warning);
                }
            }
            int count = Math.Min(remaining, group.Rows.Count - skip);
            for (int i = 0; i < count; i++)
                AddResultRow(group, group.Rows[i + skip], checks);
            remaining -= count;
            if (remaining == 0) break;
            skip = 0;
        }
        SetVisibleResultChecks(checks);
    }

    private string ResultSourceLabel(ResultGroup group)
    {
        string version = group.Environment?.GameVersionIdentity is { Length: > 0 } known ? known : group.Version ?? "";
        if (version.Length == 0) version = _text.Get("workbench.unknown_version");
        string source = group.Active
            ? _text.Get("workbench.selected_search_record")
            : _text.Get("workbench.saved_search_record");
        string data = RecordDisplayEnvironment.VanillaClass(group.Environment) switch
        {
            true => _text.Get("workbench.vanilla_data"),
            false => _text.Get("workbench.modified_data"),
            null => _text.Get("workbench.data_environment_unrecorded")
        };
        string environment = (group.History?.Draft.Environment ?? group.Rows.FirstOrDefault()?.Context?.SearchEnvironment) switch
        {
            RolltheSpire2.Search.Contracts.SeedSearchEnvironment.Ordinary => _text.Get("workbench.vanilla_fully_unlocked"),
            RolltheSpire2.Search.Contracts.SeedSearchEnvironment.Compatible => _text.Get("workbench.live_content"),
            _ => data
        };
        string label = $"{source} · {version} · {environment}";
        if (group.StartedAt is { } time)
            label += $" · {time.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        string change = _persistence.DisplayContentChange(group.Environment, _language);
        if (change.Length > 0) label += " · " + change;
        if (!group.CurrentStart || group.Rows.Any(row => !IsCurrentBatchObservation(row)))
            label += _text.Get("workbench.original_verdicts");
        return label;
    }

    private void AddResultRow(ResultGroup group, PersistedSearchResult saved, List<ResultCheckRow> checks)
    {
        var action = _persistence.ResultAction(saved, group.History?.Id);
        if (action.Context is null && group.History?.Context is { } sourceContext &&
            (saved.SourceAssociation?.SearchRecordId is not { Length: > 0 } id || id == group.History.Id))
        {
            // ResultAction froze this row. Legacy rows can borrow only their own record's captured context.
            action.Result.Context = SeedLibraryStore.CloneContext(sourceContext);
            action = action with { Context = action.Result.Context, Provenance = SeedLibraryResultProvenance.From(action.Result, action.Association) };
        }
        if (group.Environment is not null)
            action = action with { Provenance = action.Provenance with { RecordedEnvironment = group.Environment.Snapshot() } };
        string seed = saved.Seed;
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(0, 42) };
        var panelStyle = _p.ContentBox(0);
        panelStyle.ContentMarginLeft = panelStyle.ContentMarginRight = 12;
        panelStyle.ContentMarginTop = panelStyle.ContentMarginBottom = 3;
        panel.AddThemeStyleboxOverride("panel", panelStyle);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        bool fromThisRun = group.CurrentStart && IsCurrentBatchObservation(saved);
        string status = SearchResultValidationDisplay.StatusKey(action.Provenance);
        bool confirmed = status == "workflow.verified" && saved.EffectiveValidationDisposition == SearchDisposition.Match;
        var seedLabel = _p.Label(confirmed ? seed : seed + " · " + _text.Get(status), 18);
        seedLabel.Name = "ResultSeed";
        seedLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        seedLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        seedLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(seedLabel);
        if (GameSeedText.IsBlocked(seed))
        {
            var warning = _p.Label(_text.Get("workflow.seed.blocked"), 15, true);
            warning.Name = "BlockedSeedNotice";
            warning.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            warning.CustomMinimumSize = new(180, 0);
            warning.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(warning);
        }
        var copy = _p.Button(_text.Get("integration.copy"));
        copy.CustomMinimumSize = new Vector2(72, 32);
        copy.AddThemeFontSizeOverride("font_size", 14);
        copy.Pressed += () =>
        {
            DisplayServer.ClipboardSet(seed);
            SearchResultFeedback.SeedCopied(seed, "SearchResults", _persistence.Feedback, saved, group.History?.Id ?? action.HistoryId);
            Receipt("integration.copied");
        };
        row.AddChild(copy);
        var analyze = _p.Button(_text.Get("integration.analyze"));
        analyze.CustomMinimumSize = new Vector2(72, 32);
        analyze.AddThemeFontSizeOverride("font_size", 16);
        _p.ApplyCandidateSurface(analyze);
        analyze.Disabled = action.Live is null && action.Context is null;
        if (analyze.Disabled) seedLabel.Text += " · " + _text.Get("hint.results.missing");
        analyze.Pressed += () =>
        {
            if (OpenResultRequested is null) return;
            var recorded = group.Environment?.Snapshot();
            var checkedIn = _checkedEnvironment?.Snapshot();
            OpenResultRequested(SearchResultBrowse.FromRows(action, saved, group.Rows, (original, index, count) =>
            {
                var check = _visibleChecks.FirstOrDefault(item => ReferenceEquals(item.Row, original));
                var verdict = check is null ? null : _currentVerdicts?.GetValueOrDefault(original.Seed);
                bool clicked = ReferenceEquals(original, saved);
                return new("SearchResults", !clicked ? "AdjacentUsingCurrentConfiguration" :
                        action.Result.Context is null ? "LiveCandidate" : "RecordedResult",
                    index, count, group.History?.Id ?? action.HistoryId, group.History?.Draft ?? action.Draft, recorded,
                    original, verdict, verdict is null ? null : checkedIn, clicked ? status : null, check?.Label.Visible);
            }));
        };
        row.AddChild(analyze);
        if (saved.IsUnverified && saved.EffectiveValidationDisposition != SearchDisposition.NoMatch)
        {
            var validate = _p.Button(_text.Get("workflow.validate"));
            validate.CustomMinimumSize = new(72, 32); validate.AddThemeFontSizeOverride("font_size", 14);
            validate.Disabled = _persistence.Runtime.Receiving || _persistence.Runtime.HasManualCandidateValidation ||
                _persistence.Runtime.HasSearchInFlight || _persistence.Runtime.HasManualCandidateDelivery(action.HistoryId, seed) ||
                action.Live is null && (action.Draft is null || action.Context is null);
            if (action.Live is null && validate.Disabled) UiTooltip.Set(validate, _text.Get("workflow.results.validation_unavailable"));
            validate.Pressed += () => ValidateCandidate(action); row.AddChild(validate);
        }
        var more = _p.CompactButton("▾", 32, 16);
        more.Name = "ResultMore";
        more.AccessibilityName = _text.Get("workflow.result_more");
        more.ToggleMode = true;
        more.CustomMinimumSize = new(40, 32);
        row.AddChild(more);
        var resultColumn = new VBoxContainer();
        resultColumn.AddChild(row);
        Label? order = null;
        if (SearchResultValidationDisplay.PickupOrder(saved, _text) is { Length: > 0 } pickup)
        {
            order = _p.Label(pickup, 15);
            order.Name = "ResultPickupOrder";
            order.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            resultColumn.AddChild(order);
        }
        var details = new VBoxContainer { Name = "ResultDetails", Visible = false };
        more.Toggled += open =>
        {
            more.Text = open ? "▴" : "▾";
            details.Visible = open;
            if (order is not null) order.Visible = !open;
            if (!open || details.GetChildCount() > 0) return;
            if (analyze.Disabled)
            {
                var recovery = _p.Label(_text.Get("workflow.results.missing_context"), 15, true);
                recovery.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                details.AddChild(recovery);
            }
            SearchResultValidationDisplay.AddResultDetails(details, saved, _p, _text);
            foreach (var source in saved.TreasureSources)
            {
                if (!ModelKey.TryParseExact(source.RelicKey, out ModelKey relic) || !source.ObtainedAtOpening && source.EncounterOrdinal is null) continue;
                string name = RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language)
                    .Resolve(relic, RolltheSpire2.Presentation.ContentNames.GameContentKind.Relic);
                string origin = source.ObtainedAtOpening ? _text.Get("query.treasure.source.opening") :
                    _text.Format("query.treasure.encounter", source.EncounterOrdinal);
                details.AddChild(_p.Label(_text.Format("query.treasure.source.result", source.TargetSlot, name, origin), 14, true));
            }
            var extras = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
            if (action.Draft is not null && SearchQueryProjection.CountConditions(action.Draft.Query) > 0)
            {
                var pair = CopyExampleButton(action, "CopyResultExample");
                pair.Pressed += () => CopyExample(action);
                extras.AddChild(pair);
            }
            extras.AddChild(FavoriteResultButton(action));
            details.AddChild(extras);
            if (saved.MapSearch is { RequestedOptions.Enabled: false } scan)
                MapSearchProvenanceDisplay.Add(details, scan, _p, _text);
        };
        if (!fromThisRun)
        {
            var current = _p.Label(CurrentCheckText(null), 14, true);
            current.Name = "CurrentSeedCheck";
            resultColumn.AddChild(current);
            if (group.CanRecheck && group.History is { } history && EligibleForCurrentCheck(group, saved))
            {
                // The source header already identifies the original verdict. Don't allocate a
                // transient status line for each confirmed row while its automatic check runs.
                current.Visible = !confirmed;
                checks.Add(new(seed, _persistence.NormalizeQueryKey(history.QueryKey), history.Draft, current,
                    SearchResultValidationDisplay.RewardText(saved, _text), confirmed, saved));
            }
        }
        // A restricted scan changes coverage and stays visible. Full-scan ordinals are diagnostic.
        SearchResultValidationDisplay.AddReason(resultColumn, saved, _p, _text, includeOpening: false, includeFullScan: false);
        resultColumn.AddChild(details);
        panel.AddChild(resultColumn);
        _resultRows!.AddChild(panel);
    }

    private Button CopyExampleButton(SearchResultAction action, string name)
    {
        var copy = _p.CompactButton(_text.Get("workflow.seed_check.copy_pair"), 32, 14);
        copy.ClipText = false;
        copy.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        copy.Name = name;
        copy.Disabled = action.Draft is null;
        return copy;
    }

    private void CopyExample(SearchResultAction action)
    {
        try
        {
            if (action.Draft is null) return;
            DisplayServer.ClipboardSet(SearchPresetShare.WithSeed(action.Result.Seed, action.Draft));
            Receipt("workflow.seed_check.shared");
        }
        catch (Exception exception)
        {
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "CopySeedAndConditions",
                nameof(QueryWorkbenchFrame), "CopySeedAndConditions", "issues.preset_share_copy_failed",
                correlationId: $"seed={action.Result.Seed}");
            Receipt("issues.preset_share_copy_failed");
        }
    }
}
