using Godot;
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
        string? Version, IReadOnlyList<PersistedSearchResult> Rows, bool Active, bool CurrentStart = false);
    private int _resultPage, _visibleResultCount;
    private HBoxContainer? _displayRangeControl;
    private RecordDisplayRange _renderedResultRange;
    private string? _resultRangeLanguage;

    private void ShowResultRangeControl()
    {
        var range = _persistence.GetDisplayRange(RecordDisplayPage.Results);
        if (!GodotObject.IsInstanceValid(_displayRangeControl) || _displayRangeControl!.GetParent() != _resultRows ||
            _renderedResultRange != range || _resultRangeLanguage != _language)
        {
            if (GodotObject.IsInstanceValid(_displayRangeControl) && _displayRangeControl!.GetParent() == _resultRows)
            {
                _resultRows!.RemoveChild(_displayRangeControl);
                _displayRangeControl.QueueFree();
            }
            _renderedResultRange = range;
            _resultRangeLanguage = _language;
            _displayRangeControl = RecordDisplayControls.Create(range, _language, selected =>
            {
                _persistence.SetDisplayRange(RecordDisplayPage.Results, selected);
                _resultPage = 0;
                RenderResults();
            });
            _resultRows!.AddChild(_displayRangeControl);
        }
        _resultRows!.MoveChild(_displayRangeControl, 1);
    }

    private List<ResultGroup> ResultGroups(WorkbenchSearchDraft? requested = null)
    {
        var workspace = _persistence.Workspace;
        var batch = _persistence.ResultBatch;
        var active = workspace.QueryHistory.FirstOrDefault(record => record.Id == workspace.ActiveHistoryId);
        var start = batch?.Start;
        var draft = batch?.Draft ?? workspace.ResultDraft;
        string? activeKey = start?.QueryKey ?? active?.QueryKey ?? (draft is null ? null : QueryHistoryIdentity.Key(draft));
        string? key = requested is null ? activeKey : QueryHistoryIdentity.Key(requested);
        var range = _persistence.GetDisplayRange(RecordDisplayPage.Results);
        var groups = new List<ResultGroup>();
        if (activeKey is not null) activeKey = _persistence.NormalizeQueryKey(activeKey);
        if (key is not null) key = _persistence.NormalizeQueryKey(key);
        if (activeKey == key && _persistence.DisplayResults.Count > 0)
        {
            var env = start?.Environment ?? active?.EnvironmentSignature;
            string? version = active?.Context?.GameVersion ?? batch?.Context?.GameVersion ?? workspace.ResultContext?.GameVersion ?? draft?.GameVersion;
            // Only an in-process start can identify its own rows when capture was unavailable.
            bool currentStart = start?.Environment.HasSameStoredContent(_persistence.Environment) == true;
            if (_persistence.InDisplayRange(range, env, version))
                groups.Add(new(active, env, version, _persistence.DisplayResults, true, currentStart));
            else if (currentStart && !SearchEnvironmentIdentity.IsComparable(env))
            {
                var observed = _persistence.DisplayResults.Where(IsCurrentBatchObservation).ToArray();
                if (observed.Length > 0) groups.Add(new(active, env, version, observed, true, true));
            }
        }
        if (string.IsNullOrEmpty(key)) return groups;
        foreach (var record in workspace.QueryHistory.Where(record => record.Id != active?.Id &&
                     _persistence.NormalizeQueryKey(record.QueryKey) == key && record.Results.Count > 0).OrderByDescending(record => record.LastUsedAtUtc))
        {
            string? version = record.Context?.GameVersion ?? record.Draft.GameVersion;
            if (_persistence.InDisplayRange(range, record.EnvironmentSignature, version))
                groups.Add(new(record, record.EnvironmentSignature, version, record.Results, false));
        }
        return groups;
    }

    private bool IsCurrentBatchObservation(PersistedSearchResult row) =>
        _persistence.ResultBatch is { Start: { } start } batch && batch.LiveResults.TryGetValue(row.Seed, out var live) &&
        live.Start.BatchId == start.BatchId && ReferenceEquals(live.Observation, row);

    private void RenderResultGroups(List<ResultGroup> groups)
    {
        const int pageSize = SearchWorkspace.ResultsPerQuery;
        int pages = Math.Max(1, (_visibleResultCount + pageSize - 1) / pageSize);
        _resultPage = Math.Clamp(_resultPage, 0, pages - 1);
        if (pages > 1)
        {
            var navigation = new HBoxContainer();
            var previous = _p.Button(_language == "zh" ? "上一页" : "Previous");
            previous.Disabled = _resultPage == 0;
            previous.Pressed += () => { _resultPage--; RenderResults(); };
            var next = _p.Button(_language == "zh" ? "下一页" : "Next");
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
            var group = sourceGroup with { Rows = sourceGroup.Rows.OrderBy(row => row.IsUnverified).ToArray() };
            var source = _p.Label(ResultSourceLabel(group), 16, true);
            source.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            source.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _resultRows!.AddChild(source);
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
        bool zh = _language == "zh";
        string version = group.Environment?.GameVersionIdentity is { Length: > 0 } known ? known : group.Version ?? "";
        if (version.Length == 0) version = zh ? "版本未知" : "Unknown version";
        string source = group.Active
            ? zh ? "当前查询记录" : "Selected search record"
            : zh ? "历史搜索记录" : "Saved search record";
        string data = RecordDisplayEnvironment.VanillaClass(group.Environment) switch
        {
            true => zh ? "原版数据" : "Vanilla data",
            false => zh ? "非原版数据" : "Modified data",
            null => zh ? "数据环境未记录" : "Data environment unrecorded"
        };
        string environment = (group.History?.Draft.Environment ?? group.Rows.FirstOrDefault()?.Context?.SearchEnvironment) switch
        {
            RolltheSpire2.Search.Contracts.SeedSearchEnvironment.Ordinary => zh ? "普通环境" : "Ordinary environment",
            RolltheSpire2.Search.Contracts.SeedSearchEnvironment.Compatible => zh ? "兼容环境" : "Compatible environment",
            _ => data
        };
        string label = $"{source} · {version} · {environment}";
        if (group.History is { } history && history.LastUsedAtUtc != default)
            label += $" · {history.LastUsedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
        string change = _persistence.DisplayContentChange(group.Environment, _language);
        if (change.Length > 0) label += " · " + change;
        if (!group.CurrentStart || group.Rows.Any(row => !IsCurrentBatchObservation(row)))
            label += zh ? " · 原记录判定" : " · Original verdicts";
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
        string verdict = _text.Get(RolltheSpire2.Ui.Components.SearchResultValidationDisplay.StatusKey(action.Provenance));
        var seedLabel = _p.Label(seed + " · " + verdict, 17);
        seedLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        seedLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(seedLabel);
        var copy = _p.Button(_text.Get("integration.copy"));
        copy.CustomMinimumSize = new Vector2(72, 32);
        copy.AddThemeFontSizeOverride("font_size", 14);
        copy.Pressed += () => { DisplayServer.ClipboardSet(seed); Receipt("integration.copied"); };
        row.AddChild(copy);
        row.AddChild(FavoriteResultButton(action));
        var analyze = _p.Button(_text.Get("integration.analyze"));
        analyze.CustomMinimumSize = new Vector2(72, 32);
        analyze.AddThemeFontSizeOverride("font_size", 14);
        analyze.Disabled = action.Live is null && action.Context is null;
        if (analyze.Disabled) SearchTooltip.Set(analyze, _text.Get("workflow.results.missing_context"));
        analyze.Pressed += () => OpenResultRequested?.Invoke(SearchResultBrowse.FromRows(action, saved, group.Rows));
        row.AddChild(analyze);
        if (saved.IsUnverified)
        {
            var validate = _p.Button(_text.Get("workflow.validate"));
            validate.CustomMinimumSize = new(72, 32); validate.AddThemeFontSizeOverride("font_size", 14);
            validate.Disabled = _persistence.Runtime.Receiving || _persistence.Runtime.HasManualCandidateValidation ||
                _persistence.Runtime.HasSearchInFlight || _persistence.Runtime.HasManualCandidateDelivery(seed) ||
                action.Live is null && (action.Draft is null || action.Context is null);
            if (action.Live is null && validate.Disabled) SearchTooltip.Set(validate, _text.Get("workflow.results.validation_unavailable"));
            validate.Pressed += () => ValidateCandidate(action); row.AddChild(validate);
        }
        var resultColumn = new VBoxContainer(); resultColumn.AddChild(row);
        if (!fromThisRun)
        {
            var current = _p.Label(CurrentCheckText(null), 14, true);
            current.Name = "CurrentSeedCheck";
            resultColumn.AddChild(current);
            if (group.History is { } history && EligibleForCurrentCheck(group, saved))
                checks.Add(new(seed, _persistence.NormalizeQueryKey(history.QueryKey), history.Draft, current,
                    SearchResultValidationDisplay.RewardOpeningText(saved.RewardOpenings, _text)));
        }
        foreach (var source in saved.TreasureSources)
        {
            if (!ModelKey.TryParseExact(source.RelicKey, out ModelKey relic) || !source.ObtainedAtOpening && source.EncounterOrdinal is null) continue;
            string name = RolltheSpire2.Infrastructure.ContentNames.RuntimeGameContentNameResolver.Create(_language)
                .Resolve(relic, RolltheSpire2.Presentation.ContentNames.GameContentKind.Relic);
            string origin = source.ObtainedAtOpening ? _text.Get("query.treasure.source.opening") :
                _text.Format("query.treasure.encounter", source.EncounterOrdinal);
            resultColumn.AddChild(_p.Label(_text.Format("query.treasure.source.result", source.TargetSlot, name, origin), 14, true));
        }
        RolltheSpire2.Ui.Components.SearchResultValidationDisplay.AddReason(resultColumn, saved, _p, _text);
        panel.AddChild(resultColumn);
        _resultRows!.AddChild(panel);
    }
}
