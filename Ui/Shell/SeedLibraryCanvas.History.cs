using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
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
    private CheckBox? _olderFavorites;
    private Button? _clearScope;
    internal LibrarySection Section => _section;
    internal Func<bool>? SearchBusy { get; set; }
    public event Action<QueryHistoryEntry, string>? QueryLoadRequested;
    public event Action<SearchResultBrowse<PersistedSearchResult>, WorkbenchSearchDraft, SearchEnvironmentSignature?>? HistoryResultsOpenRequested;

    internal WorkbenchSearchDraft? RecheckedQuery(PersistedSearchResult result) =>
        result.SourceAssociation is { QueryKey.Length: > 0 } link
            ? _favoriteDrafts.GetValueOrDefault(link.QueryKey) ?? FindLinkedDraft(link.QueryKey) : null;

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

    private HBoxContainer? _retention;
    private Label? _retentionTitle;
    private SpinBox? _historyLimit;

    private void BuildHistoryToolbar(VBoxContainer body)
    {
        var row = new HBoxContainer { Name = "SeedLibraryTabs" };
        row.AddThemeConstantOverride("separation", 12); body.AddChild(row);
        body.MoveChild(row, 0);
        _title.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(_title);
        row.AddChild(new Control { CustomMinimumSize = new(12, 0) });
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
        _viewModes.AddThemeConstantOverride("separation", 12); row.AddChild(_viewModes);
        if (_historyStore is not null)
        {
            _retention = new HBoxContainer { Visible = false, SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.End };
            _viewModes.AddChild(_retention);
            _retentionTitle = _palette.Label("", 16, true);
            _retention.AddThemeConstantOverride("separation", 10);
            _retention.AddChild(_retentionTitle);
            _historyLimit = new SpinBox { Name = "SettingsQueryHistoryLimit", MinValue = 1,
                MaxValue = RolltheSpire2.Ui.Workspace.SearchWorkspace.MaximumQueryHistoryLimit,
                Step = 1, CustomMinimumSize = new(106, 38) };
            _retention.AddChild(_historyLimit);
            _historyLimit.ValueChanged += value => _historyStore.SetQueryHistoryLimit((int)value);
        }
    }

    private bool ShowOlderFavorites =>
        _historyStore?.GetDisplayRange(RecordDisplayPage.Favorites) == RecordDisplayRange.All;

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
        _tabs[LibrarySection.Favorites].Text = _labels.Get("library.favorite_seeds");
        _tabs[LibrarySection.Presets].Text = _labels.Get("library.search_presets");
        _tabs[LibrarySection.History].Text = _labels.Get("library.search_history");
        _tabs[LibrarySection.CardCollections].Text = _labels.Get("library.card_collections");
        _viewModes.Visible = HasCurrentView;
        if (_retention is not null)
        {
            _retention.Visible = _section == LibrarySection.History;
            _retentionTitle!.Text = _labels.Get("library.recent_queries_to_keep");
            _historyLimit!.SetValueNoSignal(_historyStore!.Preferences.QueryHistoryLimit);
        }
        if (_historyStore is not null)
        {
            if (_olderFavorites is null)
            {
                _olderFavorites = new CheckBox { Name = "ShowOlderFavorites" };
                _olderFavorites.Toggled += show =>
                {
                    _historyStore.SetDisplayRange(RecordDisplayPage.Favorites,
                        show ? RecordDisplayRange.All : RecordDisplayRange.SameRules);
                    ResetChecks();
                    HideReceipt(); RefreshEntries();
                };
                _viewModes.AddChild(_olderFavorites);
                _viewModes.MoveChild(_olderFavorites, 0);
            }
            _olderFavorites.Visible = _section == LibrarySection.Favorites;
            _olderFavorites.Text = _labels.Get("library.show_older_favorites");
            _olderFavorites.SetPressedNoSignal(ShowOlderFavorites);
        }
        _importShare.Text = _labels.Get("library.import_from_clipboard");
        _importShare.Visible = _section == LibrarySection.Presets;
        _newCardCollection!.Text = _labels.Get("library.new_collection");
        _newCardCollection.Visible = _section == LibrarySection.CardCollections && _cardCollections is not null;
        _returnFromCollections!.Text = _labels.Get("library.back_to_search");
        _returnFromCollections.Visible = _section == LibrarySection.CardCollections && _collectionReturnToSearch;
        foreach (var (section, button) in _tabs) { button.Disabled = false; _palette.SetActive(button, section == _section); }
        _filter.PlaceholderText = _section switch
        {
            LibrarySection.CardCollections => _labels.Get("library.find_a_collection"),
            LibrarySection.Favorites => _labels.Get("library.favorite.placeholder"),
            LibrarySection.History => _labels.Get("library.history.placeholder"),
            _ => _labels.Get("library.find_a_name_or_character")
        };
        bool filtered = _section == LibrarySection.History && (_queryFilter is not null || _sourceHistoryId.Length > 0);
        _scope!.Visible = _clearScope!.Visible = filtered;
        _scope.Text = filtered ? _queryFilter?.TitleFor(_language) ?? _labels.Get("library.source_search") : "";
        _clearScope.Text = _labels.Get("library.all_history");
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
        return _labels.Get("library.legacy_search_conditions");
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
        string runs = query.RunCount == 1 ? _labels.Get("library.1_search") : _labels.Format("library.searches", query.RunCount);
        if (query.SeedCoverage is not { } coverage)
            return runs + _labels.Get("library.seed_coverage_unrecorded");
        ulong distinct = coverage.Count;
        string count = distinct.ToString("N0", UiLanguages.Culture(_language));
        return runs + (distinct == 1
            ? _labels.Format("library.history.coverage_one", count)
            : _labels.Format("library.history.coverage_many", count));
    }

    private SearchPresetDefinition? RenderQueryHistory(out bool showOriginal)
    {
        showOriginal = false;
        var selected = _visibleQueries.FirstOrDefault(q => q.Id == _selectedHistory);
        var old = _visibleLegacyQueries.FirstOrDefault(p => p.Id == _selectedHistory);
        if (selected is null && old is null)
        {
            EmptyDetail(_labels.Get("library.no_matching_search_history_yet"));
            return null;
        }
        string title = selected is null ? LegacyTitle(old!) : QueryTitle(selected);
        var definition = selected?.AsPreset(title) ?? old!;
        string heading = selected is not null && _historyStore!.PresetsForQuery(selected.QueryKey).Count == 0
            ? HistoryTime(selected) : title;
        var primary = DetailHeading(heading,
            selected is null ? SavedVersion(definition.Provenance.GameVersion) + " · " + PresetContext(definition) : QueryContext(selected));
        var load = AddAction(primary, _labels.Get("library.load_conditions"), () =>
        {
            if (selected is not null) QueryLoadRequested?.Invoke(selected, title);
            else PresetUseRequested?.Invoke(definition);
        }, true); load.Name = "ReloadHistory";
        bool canUse = CanUse(definition, out string issue, out var replacement); RequireIdle(load, !canUse);
        if (definition.QueryResolved)
            AddAction(primary, _labels.Get("library.history.copy_conditions"), () =>
                CopySharedPreset(definition, fromHistory: true)).Name = "CopyHistoryConditions";
        if (selected is not null || !canUse && definition.UnresolvedAsset is not null)
            showOriginal = AddOriginalRecordToggle(primary, selected?.Id ?? definition.Id);
        if (selected is null && !string.IsNullOrWhiteSpace(definition.DescriptionFor(_language)))
            _detail.AddChild(Text(definition.DescriptionFor(_language), 19));
        if (!canUse) AddLoadIssue(definition, issue, showOriginal, replacement);
        if (selected is not null && showOriginal)
        {
            if (HistoryStart(selected) is { } last && heading != HistoryTime(selected))
                _detail.AddChild(Text(_labels.Format("library.last_search", last.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")), 17, true));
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
        { _detail.AddChild(Text(_labels.Get("library.history.no_results"), 18, true)); yield break; }
        // Search can append while this view spans frames. Copy record references,
        // retaining their provenance; a changed revision schedules a fresh view.
        var results = query.Results.ToArray();
        bool showBatchTimes = results.Any(result => result.SearchStartedAtUtc != results[0].SearchStartedAtUtc) ||
            (results[0].SearchStartedAtUtc is { } first && first != HistoryStart(query));
        _detail.AddChild(Text(_labels.Format("library.results", results.Length), 19));
        for (int index = results.Length - 1; index >= 0; index--)
        {
            var archived = results[index];
            if (showBatchTimes && (index == results.Length - 1 ||
                results[index + 1].SearchStartedAtUtc != archived.SearchStartedAtUtc))
                _detail.AddChild(Text(archived.SearchStartedAtUtc is { } time && time != default
                    ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                    : _labels.Get("library.history.start_unknown"), 16, true));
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
        pending.AddChild(Text(_labels.Get("library.seeds_to_retry"), 19));
        if (scans.Length > 0)
        {
            pending.AddChild(Text(_labels.Get("library.history.resume_help"), 16, true));
            foreach (var candidates in scans)
            {
                if (scans.Length > 1)
                {
                    string firstFailure = candidates.Min(candidate => candidate.FirstFailedAtUtc).ToLocalTime().ToString("g");
                    pending.AddChild(Text(_labels.Format("library.first_failure", firstFailure), 16, true));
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
            pending.AddChild(Text(_labels.Get("library.history.manual_check_failed"), 16, true));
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
        bool Eligible() => window == SavedSeedCheckWindow.Recent ||
            (_selectedHistory == query.Id && _requestedHistorySeeds.Contains(saved.Seed));
        Button? check = null;
        if (window != SavedSeedCheckWindow.Recent)
        {
            check = AddAction(row, CheckSeedLabel(window), () =>
            {
                if (_section != LibrarySection.History || _selectedHistory != query.Id ||
                    !_requestedHistorySeeds.Add(saved.Seed)) return;
                _planNeeded = _verdictsChanged = true;
            });
            check.Name = "CheckHistorySeed" + saved.Seed;
        }
        row.AddChild(Text(GameSeedText.IsBlocked(saved.Seed)
            ? saved.Seed + " · " + _labels.Get("workflow.seed.blocked") : saved.Seed, 19));
        if (showOriginal)
            row.AddChild(Text(_labels.Format("library.originally", text.Get(SearchResultValidationDisplay.StatusKey(saved, historicalTrial))), 17, true));
        PersistedSearchResult? Current() => Eligible() ? _verdicts.GetValueOrDefault((key, saved.Seed)) : null;
        AddAction(row, _labels.Get("library.copy"), () => CopySeed(saved.Seed, saved, query.Id));
        if (showOriginal && SearchQueryProjection.CountConditions(query.Draft.Query) > 0)
            AddAction(row, text.Get("workflow.seed_check.copy_pair"), () =>
                CopySeedAndConditions(saved.Seed, query.Draft)).Name = "CopyHistoryExample" + saved.Seed;
        var predict = AddAction(row, _labels.Get("integration.analyze"), () =>
        {
            if (HistoryResultsOpenRequested is null) return;
            var selected = Current() is { Context: not null } fresh ? fresh :
                historicalTrial ? _historyStore.ResultAction(saved, query.Id).Result : saved;
            // A current recheck carries the authored query key but intentionally
            // has no old record id. Pass the row's actual query for display only.
            var recorded = query.EnvironmentSignature?.Snapshot();
            var checkedIn = _historyStore.Environment.Snapshot();
            HistoryResultsOpenRequested(SearchResultBrowse.FromRows(selected, saved, query.Results.AsEnumerable().Reverse(),
                (original, index, count) =>
                {
                    bool clicked = ReferenceEquals(saved, original);
                    var recent = clicked ? Current() : null;
                    return new("LibraryHistory", !clicked ? "AdjacentUsingCurrentConfiguration" :
                            ReferenceEquals(selected, recent) ? "CurrentRecheck" : "RecordedResult",
                        index, count, query.Id, query.Draft, recorded, original, recent,
                        recent is null ? null : checkedIn, clicked ? mark.Text : null, clicked ? mark.Visible : null);
                }), query.Draft, null);
        });
        predict.Name = "AnalyzeHistorySeed" + saved.Seed;
        var favorite = AddAction(row, _labels.Get("library.favorite"), () =>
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
        if (showOriginal) SearchResultValidationDisplay.AddReason(_detail, saved, _palette, text, includeOpening: false);
        var evidence = new VBoxContainer { Visible = false };
        _detail.AddChild(evidence);
        PersistedSearchResult? displayed = null;
        void Update()
        {
            var fresh = Current();
            bool eligible = Eligible();
            mark.Visible = eligible && (showOriginal || fresh?.EffectiveValidationDisposition != SearchDisposition.Match);
            if (check is not null) check.Visible = !eligible;
            mark.Text = !eligible ? "" : fresh?.EffectiveValidationDisposition switch
            {
                SearchDisposition.Match => _labels.Get("library.matches_now"),
                SearchDisposition.NoMatch => _labels.Get("library.no_longer_matches"),
                null => _labels.Get("library.history.verifying"),
                _ => IssueText("issues.history_check_unconfirmed")
            };
            mark.AddThemeColorOverride("font_color", fresh?.EffectiveValidationDisposition switch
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
            // This area belongs to the independent current check. The
            // original record above only renders its own saved observation.
            if (fresh?.EffectiveValidationDisposition == SearchDisposition.NoMatch)
            {
                evidence.AddChild(Text(text.Format("workflow.mismatch.current",
                    SearchMismatchText.Describe(text, fresh.ValidationIssue)), 16, true));
                if (showOriginal) SearchResultValidationDisplay.AddWarnings(evidence, fresh, _palette, text);
                evidence.Show();
            }
            else if (fresh is not null && (fresh.HasIncompleteValidation || fresh.ExecutionWarnings.Count > 0))
            {
                if (DescribeSavedIssue(fresh.ValidationIssue) is { } issue) evidence.AddChild(Text(issue, 16, true));
                else if (showOriginal) SearchResultValidationDisplay.AddReason(evidence, fresh, _palette, text, includeOpening: false);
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
        if (presets.Length > 0) _detail.AddChild(Text(_labels.Format("library.linked_presets", string.Join(" / ", presets.Select(p => p.TitleFor(_language)))), 17, true));
        var source = entry.ResultProvenance is { SearchRecordId.Length: > 0 } origin
            ? _historyStore.Workspace.QueryHistory.FirstOrDefault(q => q.Id == origin.SearchRecordId)
            : _historyStore.Workspace.QueryHistory.FirstOrDefault(q => entry.QueryAssociations.Any(a => a.SearchRecordId == q.Id));
        var receiptEnvironment = FavoriteEnvironment(entry);
        if (receiptEnvironment is not null)
            AddRecordedEnvironment(receiptEnvironment, entry.Context?.GameVersion);
        if (source is not null)
        {
            var go = AddAction(Actions(), _labels.Get("library.view_source_search"), () =>
            { ShowOriginalRecord(source); });
            go.Name = "ViewFavoriteSource";
        }
        else if (entry.ResultProvenance?.SearchRecordId.Length > 0 ||
            entry.QueryAssociations.Any(a => a.SearchRecordId.Length > 0))
        {
            _detail.AddChild(Text(_labels.Get("library.history.source_removed"), 16, true));
            if (receiptEnvironment is null) AddEnvironmentNotice(null);
        }
    }

    private void AddRecordedEnvironment(SearchEnvironmentSignature? environment, string? fallbackVersion)
    {
        string? version = string.IsNullOrWhiteSpace(environment?.GameVersionIdentity) ? fallbackVersion : environment.GameVersionIdentity;
        var parts = new List<string> { string.IsNullOrWhiteSpace(version) ? _labels.Get("library.version_unrecorded") : version };
        if (RecordDisplayEnvironment.VanillaClass(environment) is { } vanilla)
            parts.Add(vanilla ? _labels.Get("library.vanilla_data") : _labels.Get("library.modified_data"));
        _detail.AddChild(Text(_labels.Format("library.recorded_environment", string.Join(" · ", parts)), 16, true));
        if (_historyStore is { } workspace)
        {
            string change = workspace.DisplayContentChange(environment, _language);
            if (change.Length > 0) _detail.AddChild(Text(change, 16, true));
            if (!RecordDisplayEnvironment.HasAllDomains(environment))
                _detail.AddChild(Text(_labels.Get("library.history.record_missing_data"), 16, true));
            else if (!RecordDisplayEnvironment.HasAllDomains(workspace.Environment))
                _detail.AddChild(Text(_labels.Get("library.history.current_missing_data"), 16, true));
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
                    if (mods.GetArrayLength() == 0) parts.Add(_labels.Get("library.no_loaded_mods"));
                    foreach (var mod in mods.EnumerateArray())
                        if (mod.ValueKind == System.Text.Json.JsonValueKind.Object && mod.TryGetProperty("id", out var id))
                            parts.Add(id + (mod.TryGetProperty("version", out var v) ? " " + v : ""));
                }
                else parts.Add(_labels.Get("library.mod_list_unrecorded"));
            }
            catch (System.Text.Json.JsonException error)
            {
                RolltheSpire2.Bootstrap.RuntimeLog.WarnException("libraryHistoryModListUnreadable", error);
                parts.Add(IssueText("issues.history_mods_unreadable"));
            }
        }
        else parts.Add(_labels.Get("library.mod_list_unrecorded"));
        _detail.AddChild(Text(_labels.Format("library.recorded_mods", string.Join(" · ", parts)), 16, true));
    }

    private void AddEnvironmentNotice(QueryHistoryEntry? record)
    {
        AddRecordedEnvironment(record?.EnvironmentSignature, record?.Context?.GameVersion ?? record?.Draft.GameVersion);
        if (record is null || _historyStore is null) return;
        var reasons = _historyStore.EnvironmentComparison(record).Reasons;
        if (reasons.Contains(SearchEnvironmentIdentity.RngRulesChanged))
            _detail.AddChild(Text(_labels.Get("library.history.old_rng"), 16, true));
        if (reasons.Contains("TreasureClaimRuleChanged"))
            _detail.AddChild(Text(_labels.Get("library.history.old_treasure"), 16, true));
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
