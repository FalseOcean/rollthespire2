using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Search.Contracts;
using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    internal enum LibrarySection { Favorites, Presets, History, CardCollections }
    private readonly SearchWorkspace? _historyStore;
    private LibrarySection _section;
    private SearchPresetDefinition? _queryFilter;
    private string _sourceHistoryId = "";
    private string _selectedHistory = "";
    private readonly List<Action> _historyRowUpdates = [];
    private double _historyRefreshAge;
    private long _historyRevision = -1;
    private QueryHistoryEntry[] _visibleQueries = [];
    private SearchPresetDefinition[] _visibleLegacyQueries = [];
    private readonly Dictionary<LibrarySection, Button> _tabs = [];
    private Label? _scope;
    private HBoxContainer _viewModes = null!;
    private HBoxContainer? _rangeControls;
    private (RecordDisplayPage Page, RecordDisplayRange Range, string Language)? _rangeState;
    private Button? _clearScope;
    internal LibrarySection Section => _section;
    internal Func<bool>? SearchBusy { get; set; }
    public event Action<QueryHistoryEntry, string>? QueryLoadRequested;
    public event Action<SearchResultBrowse<PersistedSearchResult>>? HistoryResultsOpenRequested;

    public override void _Process(double delta)
    {
        if (_retired || !IsVisibleInTree() || _note?.IsOpen == true || _confirmation?.IsOpen == true || _collectionEditor?.IsOpen == true) return;
        PollRecheck(delta);
        TickPresentation();
        if (_historyStore is null) return;
        _historyRefreshAge += delta;
        if (_historyRefreshAge < 1) return;
        _historyRefreshAge = 0;
        bool busy = SearchBusy?.Invoke() == true;
        foreach (var button in _idleActions)
            button.Disabled = busy || button.GetMeta("unavailable").AsBool();
        if (!IsPresentationReady || !HasCurrentView) return;
        if (_historyRevision != _historyStore.ResultsRevision) RefreshEntries();
        else if (_detail.GetNodeOrNull<Label>("HistorySeedCoverage") is { } label &&
            _visibleQueries.FirstOrDefault(record => record.Id == _selectedHistory) is { } query)
            label.Text = HistoryCoverageText(query);
    }

    private void BuildHistoryToolbar(VBoxContainer body)
    {
        var row = new HBoxContainer { Name = "SeedLibraryTabs" };
        row.AddThemeConstantOverride("separation", 12); body.AddChild(row);
        foreach (var section in Enum.GetValues<LibrarySection>())
        {
            var button = AddAction(row, "", () => ShowSection(section));
            button.Name = "SeedLibrary" + section;
            button.Visible = section == LibrarySection.CardCollections ? _cardCollections is not null
                : section == LibrarySection.Favorites || _historyStore is not null;
            _tabs[section] = button;
        }
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _scope = Text("", 16, true);
        _scope.AutowrapMode = TextServer.AutowrapMode.Off; _scope.MaxLinesVisible = 1;
        _scope.ClipText = true; _scope.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        row.AddChild(_scope);
        _clearScope = AddAction(row, "", () => { _queryFilter = null; _sourceHistoryId = ""; _selectedHistory = ""; RefreshEntries(); });
        _clearScope.Name = "ClearHistoryFilter";
        _importShare = AddAction(row, "", () => PreviewSharedPreset());
        _importShare.Name = "ImportSharedPreset";
        _newCardCollection = AddAction(row, "", () => EditCardCollection(null), true);
        _newCardCollection.Name = "NewCardCollection";
        _returnFromCollections = AddAction(row, "", () => { _collectionReturnToSearch = false; CardCollectionReturnRequested?.Invoke(); });
        _returnFromCollections.Name = "ReturnToSearchFromCollections";
        _viewModes = new HBoxContainer { Name = "LibraryViewModes" };
        _viewModes.AddThemeConstantOverride("separation", 12); body.AddChild(_viewModes);
    }

    private RecordDisplayPage DisplayPage => _section == LibrarySection.History ? RecordDisplayPage.History : RecordDisplayPage.Favorites;
    // Following a specific source may temporarily show an archived record.
    // The page preference still belongs to the unscoped history list.
    private RecordDisplayRange DisplayRange => _sourceHistoryId.Length > 0 && _sourceNeedsAll
        ? RecordDisplayRange.All : _historyStore?.GetDisplayRange(DisplayPage) ?? RecordDisplayRange.All;
    private bool _sourceNeedsAll;

    private void SwitchRange(RecordDisplayRange range)
    {
        _sourceHistoryId = "";
        _historyStore!.SetDisplayRange(DisplayPage, range);
        ResetChecks();
        HideReceipt(); RefreshEntries();
    }

    internal void OpenLibraryView()
    {
        if (HasCurrentView) { _queryFilter = null; _sourceHistoryId = ""; ClearFilter(); }
        ResetChecks(); RefreshEntries();
    }

    internal void LeaveLibraryView()
    {
        ResetChecks();
        HideReceipt();
    }

    internal void ShowSection(LibrarySection section)
    {
        if (_section == section) return;
        _section = section; ResetChecks(); ClearFilter();
        if (section != LibrarySection.History) { _queryFilter = null; _sourceHistoryId = ""; }
        _detailScroll.ScrollVertical = 0; HideReceipt(); RefreshEntries();
    }

    private void RefreshHistoryToolbar()
    {
        _tabs[LibrarySection.Favorites].Text = T("种子收藏", "Favorite seeds");
        _tabs[LibrarySection.Presets].Text = T("预设搜索", "Search presets");
        _tabs[LibrarySection.History].Text = T("历史搜索", "Search history");
        _tabs[LibrarySection.CardCollections].Text = T("牌集", "Card collections");
        _viewModes.Visible = HasCurrentView;
        if (HasCurrentView && _rangeState != (DisplayPage, DisplayRange, _language))
        {
            if (_rangeControls is not null) { _viewModes.RemoveChild(_rangeControls); _rangeControls.QueueFree(); }
            _rangeControls = RecordDisplayControls.Create(DisplayRange, _language, SwitchRange);
            _viewModes.AddChild(_rangeControls);
            _viewModes.MoveChild(_rangeControls, 0);
            _rangeState = (DisplayPage, DisplayRange, _language);
        }
        _importShare.Text = T("从剪贴板导入", "Import from clipboard");
        _importShare.Visible = _section == LibrarySection.Presets;
        _newCardCollection!.Text = T("新建牌集", "New collection");
        _newCardCollection.Visible = _section == LibrarySection.CardCollections && _cardCollections is not null;
        _returnFromCollections!.Text = T("返回筛种", "Back to Search");
        _returnFromCollections.Visible = _section == LibrarySection.CardCollections && _collectionReturnToSearch;
        foreach (var (section, button) in _tabs) { button.Disabled = false; _palette.SetActive(button, section == _section); }
        _filter.PlaceholderText = _section switch
        {
            LibrarySection.CardCollections => T("查找牌集名称", "Find a collection"),
            LibrarySection.Favorites => T("查找标题、种子或备注", "Find a title, seed or note"),
            LibrarySection.History => T("查找种子、名称或角色", "Find a seed, name or character"),
            _ => T("查找名称或角色", "Find a name or character")
        };
        bool filtered = _section == LibrarySection.History && (_queryFilter is not null || _sourceHistoryId.Length > 0);
        _scope!.Visible = _clearScope!.Visible = filtered;
        _scope.Text = filtered ? _queryFilter?.TitleFor(_language) ?? T("来源记录", "Source search") : "";
        _clearScope.Text = T("全部历史", "All history");
    }

    internal void ShowPresetResults(SearchPresetDefinition preset)
    {
        _section = LibrarySection.History; ResetChecks(); _queryFilter = preset; _sourceHistoryId = "";
        _selectedHistory = ""; ClearFilter(); HideReceipt(); RefreshEntries();
    }

    private string QueryTitle(QueryHistoryEntry query)
    {
        var presets = _historyStore!.PresetsForQuery(query.QueryKey);
        if (presets.Count > 0) return string.Join(" / ", presets.Select(p => p.TitleFor(_language)));
        string conditions = SearchConditionSummary.HistoryTitle(query.Draft, _language, _names);
        if (conditions.Length > 0) return conditions;
        return query.Draft.Players.Count > 0
            ? string.Join(" / ", query.Draft.Players.Select(p => _names.Resolve(p.Character, GameContentKind.Character)))
            : _names.Resolve(query.Draft.Character, GameContentKind.Character);
    }
    private string LegacyTitle(SearchPresetDefinition preset)
    {
        string title = preset.TitleFor(_language);
        if (!string.IsNullOrWhiteSpace(title)) return title;
        if (preset.Workbench is { } draft && SearchConditionSummary.HistoryTitle(draft, _language, _names) is { Length: > 0 } summary)
            return summary;
        return T("旧版搜索条件", "Legacy search conditions");
    }

    private string QueryContext(QueryHistoryEntry query)
    {
        string? version = query.EnvironmentSignature?.GameVersionIdentity;
        if (string.IsNullOrWhiteSpace(version)) version = query.Context?.GameVersion;
        if (string.IsNullOrWhiteSpace(version)) version = query.Draft.GameVersion;
        string roster = query.Draft.Players.Count > 0
            ? string.Join(" / ", query.Draft.Players.Select(player => _names.Resolve(player.Character, GameContentKind.Character)))
            : _names.Resolve(query.Draft.Character, GameContentKind.Character);
        return $"{SavedVersion(version)} · {roster} · A{query.Draft.Ascension}" + SearchEnvironmentSuffix(query.Draft.Environment);
    }

    private string HistoryCoverageText(QueryHistoryEntry query)
    {
        string runs = T($"已搜索 {query.RunCount} 次", query.RunCount == 1 ? "1 search" : $"{query.RunCount} searches");
        if (query.SeedCoverage is not { } coverage)
            return runs + T(" · 尚无种子覆盖记录", " · Seed coverage unrecorded");
        ulong distinct = coverage.Count;
        string count = distinct.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        return runs + T($" · 自启用统计以来，已完成的扫描区间覆盖 {count} 个不同种子",
            $" · Completed scan ranges since tracking began cover {count} distinct " + (distinct == 1 ? "seed" : "seeds"));
    }

    private SearchPresetDefinition? RenderQueryHistory(out bool showOriginal)
    {
        showOriginal = false;
        var selected = _visibleQueries.FirstOrDefault(q => q.Id == _selectedHistory);
        var old = _visibleLegacyQueries.FirstOrDefault(p => p.Id == _selectedHistory);
        if (selected is null && old is null)
        {
            bool hasOlder = DisplayRange != RecordDisplayRange.All &&
                HistoriesInScope().Any(q => (q.RunCount > 0 || q.Results.Count > 0) && !HistoryInRange(q));
            EmptyDetail(hasOlder
                ? T("此范围内没有搜索记录。选择「全部记录」可查看旧搜索。", "No searches in this range. Choose All records to see older searches.")
                : T("尚无对应的搜索记录。", "No matching search history yet."));
            return null;
        }
        string title = selected is null ? LegacyTitle(old!) : QueryTitle(selected);
        var definition = selected?.AsPreset(title) ?? old!;
        var primary = DetailHeading(title,
            selected is null ? SavedVersion(definition.Provenance.GameVersion) + " · " + PresetContext(definition) : QueryContext(selected));
        var load = AddAction(primary, T("重载条件", "Load conditions"), () =>
        {
            if (selected is not null) QueryLoadRequested?.Invoke(selected, title);
            else PresetUseRequested?.Invoke(definition);
        }, true); load.Name = "ReloadHistory";
        bool canUse = CanUse(definition, out string issue); RequireIdle(load, !canUse);
        if (selected is not null || !canUse && (definition.UnresolvedAsset is not null || issue.Contains('\n')))
            showOriginal = AddOriginalRecordToggle(primary, selected?.Id ?? definition.Id);
        if (selected is null && !string.IsNullOrWhiteSpace(definition.DescriptionFor(_language)))
            _detail.AddChild(Text(definition.DescriptionFor(_language), 19));
        if (!canUse) AddLoadIssue(definition, issue, showOriginal);
        if (selected is not null && showOriginal)
        {
            _detail.AddChild(Text(T("最近搜索 · ", "Last search · ") + selected.LastUsedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), 17, true));
            var coverage = Text(HistoryCoverageText(selected), 17, true);
            coverage.Name = "HistorySeedCoverage"; _detail.AddChild(coverage);
            AddEnvironmentNotice(selected);
            if (selected.Results.Any(row => _historyStore!.IsHistoricalTrialMatch(row, selected)))
                _detail.AddChild(Text(RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_language)
                    .Get("workflow.trial_history_warning"), 16, true));
            foreach (var scan in selected.MapScans)
                MapSearchProvenanceDisplay.Add(_detail, scan, _palette,
                    RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_language));
        }
        return definition;
    }

    private IEnumerable<bool> RenderHistoryResults(QueryHistoryEntry? query, bool showOriginal)
    {
        if (showOriginal && query is not null)
            foreach (bool step in RenderHistoryPending(query)) yield return step;
        if (query is null || query.Results.Count == 0)
        { _detail.AddChild(Text(T("这条记录没有保存的结果。", "This record has no saved results."), 18, true)); yield break; }
        // Search can append while this view spans frames. Copy record references,
        // retaining their provenance; a changed revision schedules a fresh view.
        var results = query.Results.ToArray();
        _detail.AddChild(Text(T($"结果（{results.Length}）", $"Results ({results.Length})"), 19));
        for (int index = results.Length - 1; index >= 0; index--)
        {
            var archived = results[index];
            RenderHistoryResult(query, archived, showOriginal);
            yield return true;
        }
    }

    private IEnumerable<bool> RenderHistoryPending(QueryHistoryEntry query)
    {
        var scans = query.RetainedContinuations
            .Concat(query.Continuation is { } current ? [current] : [])
            .Select(scan => scan.PendingCandidates.Where(candidate => candidate.Stage != "ManualCandidateCheck").ToArray())
            .Where(candidates => candidates.Length > 0).ToArray();
        var manual = SearchWorkspace.PendingForHistory(query).Where(candidate => candidate.Stage == "ManualCandidateCheck")
            .Select(candidate => candidate.Seed).Distinct(StringComparer.Ordinal).ToArray();
        if (scans.Length == 0 && manual.Length == 0) yield break;

        var pending = new VBoxContainer { Name = "HistoryPendingSeeds" };
        _detail.AddChild(pending);
        pending.AddChild(Text(T("待重试的种子", "Seeds to retry"), 19));
        if (scans.Length > 0)
        {
            pending.AddChild(Text(T("重载条件后，使用原来的设置从上次位置继续。每次续搜只重试与当时设置一致的记录。",
                "Load the conditions, then resume from the last position with the original settings. Each resume retries only the records with matching settings."), 16, true));
            foreach (var candidates in scans)
            {
                if (scans.Length > 1)
                {
                    string firstFailure = candidates.Min(candidate => candidate.FirstFailedAtUtc).ToLocalTime().ToString("g");
                    pending.AddChild(Text(T("首次失败 · ", "First failure · ") + firstFailure, 16, true));
                    yield return true;
                }
                foreach (var candidate in candidates)
                {
                    pending.AddChild(Text(candidate.Seed, 17));
                    yield return true;
                }
            }
        }
        if (manual.Length > 0)
        {
            pending.AddChild(Text(T("手动核验未完成。重载条件后，可从筛种结果的待重试列表再次核验。",
                "Manual validation did not finish. Load the conditions and retry from the pending list in Search results."), 16, true));
            foreach (var seed in manual)
            {
                pending.AddChild(Text(seed, 17));
                yield return true;
            }
        }
    }

    private void RenderHistoryResult(QueryHistoryEntry query, PersistedSearchResult saved, bool showOriginal)
    {
        var row = new HBoxContainer { Name = "HistoryResultRow" + saved.Seed };
        row.AddThemeConstantOverride("separation", 10); _detail.AddChild(row);
        var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_language);
        string key = HistoryKey(query);
        var window = HistoryWindow(query, saved);
        var origin = _historyStore!.ResultAssociation(saved.Seed, query);
        bool historicalTrial = origin?.Kind == SeedQueryAssociationKind.HistoricalFromSearch;
        var mark = _palette.Label("", 17);
        mark.Name = "HistorySeedStatus" + saved.Seed; row.AddChild(mark);
        row.AddChild(Text(saved.Seed, 19));
        if (showOriginal)
            row.AddChild(Text(T("当时", "Originally ") + text.Get(SearchResultValidationDisplay.StatusKey(saved, historicalTrial)), 17, true));
        PersistedSearchResult? Current() => window == SavedSeedCheckWindow.Recent ? _verdicts.GetValueOrDefault((key, saved.Seed)) : null;
        AddAction(row, T("复制", "Copy"), () => CopySeed(saved.Seed));
        var predict = AddAction(row, T("按当前规则预测", "Predict with current rules"), () =>
        {
            if (HistoryResultsOpenRequested is null) return;
            var selected = Current() is { Context: not null } fresh ? fresh :
                historicalTrial ? _historyStore.ResultAction(saved, query.Id).Result : saved;
            HistoryResultsOpenRequested(SearchResultBrowse.FromRows(selected, saved, query.Results.AsEnumerable().Reverse()));
        });
        var favorite = AddAction(row, T("收藏", "Favorite"), () =>
        {
            var fresh = Current();
            bool useCurrent = fresh is { ValidationDisposition: SearchDisposition.Match, Context: not null };
            var result = useCurrent ? fresh! : saved;
            var association = useCurrent ? new SeedQueryAssociation(key, SeedQueryAssociationKind.UserAssigned,
                _historyStore.CurrentEnvironmentFingerprint, query.Id) : origin;
            OpenSave(result.Seed, result.Context!, queryKey: key, association: association,
                resultProvenance: SeedLibraryResultProvenance.From(result, association) with
                    { RecordedEnvironment = (useCurrent ? _historyStore.Environment : query.EnvironmentSignature)?.Snapshot() },
                queryIntent: query.Draft);
        });
        if (showOriginal) SearchResultValidationDisplay.AddReason(_detail, saved, _palette, text);
        var evidence = new VBoxContainer { Visible = false };
        _detail.AddChild(evidence);
        PersistedSearchResult? displayed = null;
        void Update()
        {
            var fresh = Current();
            mark.Text = window != SavedSeedCheckWindow.Recent ? UncheckedLabel(window) : fresh?.ValidationDisposition switch
            {
                SearchDisposition.Match => T("仍符合", "Matches now"),
                SearchDisposition.NoMatch => T("不符合", "No longer matches"),
                null => T("核验中…", "Checking…"),
                _ => IssueText("issues.history_check_unconfirmed")
            };
            mark.AddThemeColorOverride("font_color", fresh?.ValidationDisposition switch
            {
                SearchDisposition.Match => _palette.Confirmed,
                SearchDisposition.NoMatch => _palette.Warning,
                _ => _palette.Color(_palette.Secondary)
            });
            predict.Disabled = saved.Context is null && fresh?.Context is null;
            favorite.Disabled = saved.Context is null && !(fresh is { ValidationDisposition: SearchDisposition.Match, Context: not null });
            if (ReferenceEquals(displayed, fresh)) return;
            displayed = fresh;
            foreach (var child in evidence.GetChildren()) { evidence.RemoveChild(child); child.QueueFree(); }
            evidence.Hide();
            if (fresh is not null && (fresh.HasIncompleteValidation || fresh.ExecutionWarnings.Count > 0))
            {
                if (DescribeSavedIssue(fresh.ValidationIssue) is { } issue) evidence.AddChild(Text(issue, 16, true));
                else if (showOriginal) SearchResultValidationDisplay.AddReason(evidence, fresh, _palette, text);
                else if (fresh.HasIncompleteValidation) evidence.AddChild(Text(IssueText("workflow.incomplete_detail"), 16, true));
                evidence.Visible = evidence.GetChildCount() > 0;
            }
        }
        Update();
        _historyRowUpdates.Add(Update);
    }

    private void AddBookmarkSource(SeedLibraryEntry entry)
    {
        if (_historyStore is null) return;
        var presets = entry.QueryKeys.SelectMany(_historyStore.PresetsForQuery).DistinctBy(p => p.Id).ToArray();
        if (presets.Length > 0) _detail.AddChild(Text(T("关联预设 · ", "Linked presets · ") + string.Join(" / ", presets.Select(p => p.TitleFor(_language))), 17, true));
        var source = entry.ResultProvenance is { SearchRecordId.Length: > 0 } origin
            ? _historyStore.Workspace.QueryHistory.FirstOrDefault(q => q.Id == origin.SearchRecordId)
            : _historyStore.Workspace.QueryHistory.FirstOrDefault(q => entry.QueryAssociations.Any(a => a.SearchRecordId == q.Id));
        var receiptEnvironment = FavoriteEnvironment(entry);
        if (receiptEnvironment is not null)
            AddRecordedEnvironment(receiptEnvironment, entry.Context?.GameVersion);
        if (source is not null)
        {
            var go = AddAction(Actions(), T("查看来源记录", "View source search"), () =>
            { ShowOriginalRecord(source); });
            go.Name = "ViewFavoriteSource";
        }
        else if (entry.ResultProvenance?.SearchRecordId.Length > 0 ||
            entry.QueryAssociations.Any(a => a.SearchRecordId.Length > 0))
        {
            _detail.AddChild(Text(T("原搜索记录已不在近期历史中，收藏仍然保留。", "The original search is no longer in recent history. This favorite is retained."), 16, true));
            if (receiptEnvironment is null) AddEnvironmentNotice(null);
        }
    }

    private void AddRecordedEnvironment(SearchEnvironmentSignature? environment, string? fallbackVersion)
    {
        string? version = string.IsNullOrWhiteSpace(environment?.GameVersionIdentity) ? fallbackVersion : environment.GameVersionIdentity;
        var parts = new List<string> { string.IsNullOrWhiteSpace(version) ? T("版本未记录", "Version unrecorded") : version };
        if (RecordDisplayEnvironment.VanillaClass(environment) is { } vanilla)
            parts.Add(vanilla ? T("原版数据", "Vanilla data") : T("非原版数据", "Modified data"));
        _detail.AddChild(Text(T("记录时的环境 · ", "Recorded environment · ") + string.Join(" · ", parts), 16, true));
        if (_historyStore is { } workspace)
        {
            string change = workspace.DisplayContentChange(environment, _language);
            if (change.Length > 0) _detail.AddChild(Text(change, 16, true));
            if (!RecordDisplayEnvironment.HasAllDomains(environment))
                _detail.AddChild(Text(T("原记录的七类内容数据不完整。", "The record has incomplete data for the seven content categories."), 16, true));
            else if (!RecordDisplayEnvironment.HasAllDomains(workspace.Environment))
                _detail.AddChild(Text(T("当前七类内容数据读取不完整。", "Current data for the seven content categories is incomplete."), 16, true));
            else if (!RecordDisplayEnvironment.SameContentSchema(environment, workspace.Environment))
                _detail.AddChild(Text(IssueText("issues.history_format_mismatch"), 16, true));
        }
        parts.Clear();
        if (environment?.RuntimeModuleDiagnostics is { Length: > 0 } modules)
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(modules);
                if (json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    json.RootElement.TryGetProperty("Mods", out var mods) && mods.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    if (mods.GetArrayLength() == 0) parts.Add(T("无已加载模组", "No loaded mods"));
                    foreach (var mod in mods.EnumerateArray())
                        if (mod.ValueKind == System.Text.Json.JsonValueKind.Object && mod.TryGetProperty("id", out var id))
                            parts.Add(id + (mod.TryGetProperty("version", out var v) ? " " + v : ""));
                }
                else parts.Add(T("模组清单未记录", "Mod list unrecorded"));
            }
            catch (System.Text.Json.JsonException error)
            {
                RolltheSpire2.Bootstrap.RuntimeLog.WarnException("libraryHistoryModListUnreadable", error);
                parts.Add(IssueText("issues.history_mods_unreadable"));
            }
        }
        else parts.Add(T("模组清单未记录", "Mod list unrecorded"));
        _detail.AddChild(Text(T("记录时的模组 · ", "Recorded mods · ") + string.Join(" · ", parts), 16, true));
    }

    private void AddEnvironmentNotice(QueryHistoryEntry? record)
    {
        AddRecordedEnvironment(record?.EnvironmentSignature, record?.Context?.GameVersion ?? record?.Draft.GameVersion);
        if (record is null || _historyStore is null) return;
        var reasons = _historyStore.EnvironmentComparison(record).Reasons;
        if (reasons.Contains(SearchEnvironmentIdentity.RngRulesChanged))
            _detail.AddChild(Text(T("原记录使用旧随机规则。", "The record used earlier RNG rules."), 16, true));
        if (reasons.Contains("TreasureClaimRuleChanged"))
            _detail.AddChild(Text(T("原记录使用旧宝箱领取规则。", "The record used earlier treasure claim rules."), 16, true));
    }

    private void RequireIdle(Button button, bool unavailable = false)
    {
        _idleActions.Add(button);
        button.SetMeta("requires_idle", true); button.SetMeta("unavailable", unavailable);
        button.Disabled = unavailable || SearchBusy?.Invoke() == true;
    }
    private IEnumerable<bool> AddConditions(SearchPresetDefinition preset)
    {
        // For an unreadable legacy draft the detail already presents its load issue.
        if (preset.Workbench is null) yield break;
        var summary = new SearchConditionSummary { Name = "LibraryConditionSummary" };
        _detail.AddChild(summary);
        yield return true;
        foreach (bool step in summary.BindPresentation(preset, _language, _names)) yield return step;
    }
}
