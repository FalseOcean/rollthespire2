using System.Diagnostics;
using Godot;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    // The view owns only pending presentation. Selection, filters and modal
    // transactions outlive each list/detail incarnation in their existing fields.
    private IEnumerator<bool>? _presentation;
    private readonly List<Button> _idleActions = [];
    private readonly Dictionary<string, Button> _listButtons = new(StringComparer.Ordinal);
    private Button? _activeListButton;
    private bool _refreshPending;
    private bool _buildingList;
    private bool _retired;
    internal bool HasPresentationFailure { get; private set; }
    private long _listVersion;
    private long _presentationVersion;
    private ulong _readyFrame;

    internal bool IsPresentationReady => !_retired && _presentation is null &&
        _readyFrame > 0 && Engine.GetProcessFrames() >= _readyFrame;

    private void RequestPresentation(bool refreshList)
    {
        if (_retired) return;
        refreshList |= _refreshPending || _buildingList;
        _presentation?.Dispose();
        _historyRowUpdates.Clear();
        _presentationVersion++;
        if (HasPresentationFailure) HideReceipt();
        HasPresentationFailure = false;
        _readyFrame = 0;
        _refreshPending = refreshList;
        _buildingList = false;
        if (refreshList)
        {
            _listVersion++;
            _entries.Hide();
        }
        _detailHeader.Hide(); _detailScroll.Hide(); _detailFooter.Hide();
        _presentation = Present(refreshList).GetEnumerator();
    }

    private void TickPresentation()
    {
        if (_presentation is null) return;
        // Both an item ceiling and a soft CPU budget limit each actual frame.
        // A row/summary is an indivisible existing widget; subsequent layout is
        // allowed to run before the next batch and before readiness is reported.
        long started = Stopwatch.GetTimestamp();
        try
        {
            for (int count = 0, controls = 0; count < 128 && controls < 4; count++)
            {
                if (!_presentation.MoveNext())
                {
                    _presentation.Dispose(); _presentation = null;
                    _readyFrame = Engine.GetProcessFrames() + 2;
                    return;
                }
                if (_presentation.Current) controls++;
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 3) return;
            }
        }
        catch (Exception ex)
        {
            _presentation?.Dispose(); _presentation = null;
            _refreshPending = _buildingList = false;
            HasPresentationFailure = true;
            RuntimeIssueLedger.Current.Record(ex, "SeedLibraryPresentationFailed", nameof(SeedLibraryCanvas),
                "Present:" + _section, "issues.library_failed", correlationId: _presentationVersion.ToString());
            ShowIssue(IssueText("issues.library_failed") + "\n" + IssueText("issues.library_failed.detail"), ex.ToString());
            // A failed view is terminal and exposes its real error; it must not
            // leave Shell's navigation waiting forever behind a loading layer.
            _entries.Show(); _detailHeader.Show(); _detailScroll.Show();
            _readyFrame = Engine.GetProcessFrames() + 2;
        }
    }

    private IEnumerable<bool> Present(bool refreshList)
    {
        _refreshPending = false;
        if (refreshList) ShowLoadNotice("");
        _buildingList = refreshList;
        if (refreshList)
        {
            _activeListButton = null;
            _listButtons.Clear();
            while (_entries.GetChildCount() > 0)
            {
                Node child = _entries.GetChild(0);
                _entries.RemoveChild(child); child.QueueFree();
                yield return true;
            }
            _entries.Show();
        }
        _idleActions.Clear();
        foreach (var container in new[] { _detail, _detailHeader, _detailFooter })
            while (container.GetChildCount() > 0)
            {
                Node child = container.GetChild(0);
                if (child is SearchConditionSummary summary)
                    foreach (bool step in summary.ClearPresentation()) yield return step;
                container.RemoveChild(child); child.QueueFree();
                yield return true;
            }
        _detailFooter.Hide();
        if (_section == LibrarySection.History && _historyStore is not null)
        {
            if (refreshList)
            {
                _historyRevision = _historyStore.ResultsRevision;
                foreach (bool step in CollectHistories()) yield return step;
            }
            ShowLoadNotice(_historyStore.QueryHistoryIssue.Length == 0 ? "" :
                _historyStore.CanSaveQueryHistory
                    ? T("部分历史无法读取。原始数据已保留，可以继续保存新进度。", "Some search history could not be read. The original data is preserved, and new progress can be saved.")
                    : IssueText("issues.history_write_protected"));
            _detailHeader.Show(); _detailScroll.Show();
            var conditions = RenderQueryHistory(out bool showOriginal);
            yield return true;
            if (conditions is not null)
                foreach (bool step in AddConditions(conditions)) yield return step;
            if (_selectedHistory.Length > 0)
                foreach (bool step in RenderHistoryResults(_visibleQueries.FirstOrDefault(q => q.Id == _selectedHistory), showOriginal))
                    yield return step;
            if (refreshList)
                foreach (bool step in PresentHistoryList()) yield return step;
            _buildingList = false;
            UpdateSelectedRow();
            yield break;
        }
        if (refreshList)
        {
            if (_historyStore is not null) _historyRevision = _historyStore.ResultsRevision;
            IEnumerable<bool> rows = _section switch
            {
                LibrarySection.Presets when _historyStore is not null => PresentPresetList(),
                LibrarySection.CardCollections => PresentCardCollectionList(),
                _ => PresentBookmarkList()
            };
            foreach (bool step in rows) yield return step;
        }
        _buildingList = false;
        UpdateSelectedRow();
        _detailHeader.Show(); _detailScroll.Show();
        if (_section == LibrarySection.Presets && _historyStore is not null)
        {
            var conditions = RenderPresets();
            yield return true;
            if (conditions is not null)
                foreach (bool step in AddConditions(conditions)) yield return step;
        }
        else if (_section == LibrarySection.CardCollections)
        {
            foreach (bool step in PresentCardCollectionDetail()) yield return step;
        }
        else RenderBookmarks(_visibleBookmarks);
    }

    private IEnumerable<bool> PresentBookmarkList()
    {
        bool current = HasCurrentView;
        var entries = new List<(SeedLibraryEntry Entry, FavoriteGroup Group)>();
        foreach (var entry in _store.GetAll())
        {
            if (!FavoriteInRange(entry)) continue;
            var group = current ? CurrentFavoriteGroup(entry) :
                entry.Source == SeedLibrarySource.User ? FavoriteGroup.Manual : FavoriteGroup.Developer;
            if (Matches(entry.TitleFor(_language) + " " + entry.Seed + " " + entry.NoteFor(_language) + " " +
                (entry.DeveloperDetails?.Instructions.Resolve(_language) ?? "") + " " +
                (entry.Context is null ? "" : FormatContext(entry.Context)))) entries.Add((entry, group));
            yield return false;
        }
        _visibleBookmarks = entries.OrderBy(item => item.Group).Select(item => item.Entry).ToList();
        if (!_visibleBookmarks.Any(e => e.Id == _selectedSeed))
            _selectedSeed = _visibleBookmarks.FirstOrDefault(entry => entry.Source == SeedLibrarySource.User)?.Id ?? "";
        var issues = _store.LoadIssues;
        ShowLoadNotice(issues.Count > 0 ? IssueText("issues.library_load_failed") : "", issues);
        foreach (var group in entries.GroupBy(item => item.Group).OrderBy(g => g.Key))
        {
            _entries.AddChild(Text(!current && group.Key == FavoriteGroup.Manual ? T("我的收藏", "My favorites") : GroupTitle(group.Key), 16, true));
            yield return true;
            foreach (var (entry, _) in group)
            {
                string title = entry.TitleFor(_language);
                string version = FavoriteVersion(entry);
                string subtitle = title == entry.Seed ? version : entry.Seed + " · " + version;
                AddListItem(entry.Id, title, subtitle, _selectedSeed == entry.Id,
                    () => { _selectedSeed = entry.Id; SelectDetail(); }, entry.DeveloperDetails?.Icons);
                yield return true;
            }
        }
    }

    private IEnumerable<bool> PresentPresetList()
    {
        var presets = new List<SearchPresetDefinition>();
        foreach (var preset in _historyStore!.Presets.GetAll())
        {
            if (preset.Source != SearchPresetSource.Temporary && Matches(preset.SearchText + " " + PresetContext(preset))) presets.Add(preset);
            yield return false;
        }
        if (_sharePreview is { } preview && Matches(preview.SearchText + " " + PresetContext(preview)))
        {
            presets.Insert(0, preview);
            _entries.AddChild(Text(T("分享预览", "Shared preset preview"), 16, true));
            AddListItem(preview.Id, preview.Title, PresetContext(preview), _selectedPreset == preview.Id,
                () => { _selectedPreset = preview.Id; SelectDetail(); }, preview.VisualIcons);
            yield return true;
        }
        _visiblePresets = presets.ToArray();
        if (!presets.Any(p => p.Id == _selectedPreset))
            _selectedPreset = presets.FirstOrDefault(p => p.Source == SearchPresetSource.User)?.Id ?? presets.FirstOrDefault()?.Id ?? "";
        foreach (var source in new[] { SearchPresetSource.User, SearchPresetSource.BuiltIn })
        {
            bool heading = false;
            foreach (var preset in presets)
            {
                if (preset.Source != source) continue;
                if (!heading)
                {
                    _entries.AddChild(Text(source == SearchPresetSource.User ? T("我的预设", "My presets") : T("开发者预设", "Developer presets"), 16, true));
                    heading = true;
                    yield return true;
                }
                AddListItem(preset.Id, preset.TitleFor(_language), PresetContext(preset), _selectedPreset == preset.Id,
                    () => { _selectedPreset = preset.Id; SelectDetail(); }, preset.VisualIcons);
                yield return true;
            }
        }
        var issues = _historyStore.Presets.LoadIssues;
        ShowLoadNotice(issues.Count > 0 ? IssueText("issues.preset_load_failed") : "", issues);
    }

    private IEnumerable<bool> CollectHistories()
    {
        var store = _historyStore!;
        var records = HistoriesInScope().Where(q => (q.RunCount > 0 || q.Results.Count > 0) && HistoryInRange(q))
            .OrderByDescending(q => q.LastUsedAtUtc).ToArray();
        var queries = new List<QueryHistoryEntry>();
        foreach (var query in records)
        {
            if (string.IsNullOrWhiteSpace(_filter.Text) || Matches(QueryTitle(query) + " " + QueryContext(query) + " " +
                string.Join(" ", store.PresetsForQuery(query.QueryKey).Select(p => p.SearchText))) ||
                query.Results.Any(r => Matches(r.Seed)) ||
                SearchWorkspace.PendingForHistory(query).Any(candidate => Matches(candidate.Seed))) queries.Add(query);
            yield return false;
        }
        var legacy = new List<SearchPresetDefinition>();
        if (_queryFilter is null && _sourceHistoryId.Length == 0)
            foreach (var preset in store.Presets.GetAll())
            {
                if (preset.Source == SearchPresetSource.Temporary &&
                    store.InDisplayRange(DisplayRange, null, preset.Provenance.GameVersion) &&
                    (string.IsNullOrWhiteSpace(_filter.Text) || Matches(LegacyTitle(preset) + " " + PresetContext(preset)))) legacy.Add(preset);
                yield return false;
            }
        _visibleQueries = queries.ToArray(); _visibleLegacyQueries = legacy.ToArray();
        if (!queries.Any(q => q.Id == _selectedHistory) && !legacy.Any(p => p.Id == _selectedHistory))
            SelectHistory(queries.FirstOrDefault()?.Id ?? legacy.FirstOrDefault()?.Id ?? "");
    }

    private IEnumerable<bool> PresentHistoryList()
    {
        foreach (var query in _visibleQueries)
        {
            AddListItem(query.Id, QueryTitle(query), QueryContext(query) +
                T($" · {query.Results.Count} 个结果", $" · {query.Results.Count} results"), _selectedHistory == query.Id,
                () => { SelectHistory(query.Id); SelectDetail(); });
            yield return true;
        }
        if (_visibleLegacyQueries.Length > 0)
        {
            _entries.AddChild(Text(T("旧版记录", "Legacy records"), 16, true));
            yield return true;
            foreach (var preset in _visibleLegacyQueries)
            {
                AddListItem(preset.Id, LegacyTitle(preset),
                    SavedVersion(preset.Provenance.GameVersion) + " · " + _names.Resolve(preset.CharacterKey, GameContentKind.Character), _selectedHistory == preset.Id,
                    () => { SelectHistory(preset.Id); SelectDetail(); });
                yield return true;
            }
        }
    }

    private void UpdateSelectedRow()
    {
        string selected = _section switch { LibrarySection.History => _selectedHistory,
            LibrarySection.Presets => _selectedPreset, LibrarySection.CardCollections => _selectedCollection, _ => _selectedSeed };
        if (_activeListButton is { } previous && IsInstanceValid(previous))
        { previous.SetMeta("selected", false); ApplyListItemState(previous, false); }
        // Detail changes keep list instances and touch only old/new selection.
        _activeListButton = _listButtons.GetValueOrDefault(selected);
        if (_activeListButton is { } current)
        { current.SetMeta("selected", true); ApplyListItemState(current, true); }
    }

    public override void _ExitTree()
    {
        _retired = true;
        _historyRowUpdates.Clear();
        _checkCancel.Cancel(); _checkCancel.Dispose(); CheckSavedSeeds = null;
        _presentation?.Dispose(); _presentation = null;
        _idleActions.Clear(); _listButtons.Clear(); _activeListButton = null;
        _visibleBookmarks = []; _visiblePresets = []; _visibleQueries = []; _visibleLegacyQueries = [];
        _saveInformation = null; _confirmed = null; _returnFocus = null; _queryFilter = null;
        SearchBusy = null;
        // These are siblings in Shell so that they cover the whole workspace,
        // but their transaction and event ownership belongs to this view.
        if (_note is { } note && IsInstanceValid(note)) note.QueueFree();
        if (_confirmation is { } confirmation && IsInstanceValid(confirmation)) confirmation.QueueFree();
        if (_collectionEditor is { } editor && IsInstanceValid(editor)) editor.QueueFree();
        _collectionEditor = null;
        CardCollectionReturnRequested = null;
        _note = null; _confirmation = null;
        OpenRequested = null; OpenRecheckedFavoriteRequested = null; ModalChanged = null; ReceiptShown = null;
        PresetUseRequested = null; PresetHistoryRequested = null; PresetEditRequested = null; PresetEnvironmentRequested = null;
        QueryLoadRequested = null; HistoryResultsOpenRequested = null;
    }
}
