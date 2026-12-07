using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private void ShowOriginalRecord(QueryHistoryEntry history)
    {
        _queryFilter = null;
        _sourceHistoryId = history.Id;
        _sourceNeedsAll = !_historyStore!.InDisplayRange(_historyStore.GetDisplayRange(RecordDisplayPage.History),
            history.EnvironmentSignature, history.Context?.GameVersion ?? history.Draft.GameVersion);
        _section = LibrarySection.History; ResetChecks();
        _selectedHistory = history.Id; _expandedOriginal = null;
        ClearFilter(); RefreshEntries();
    }

    private void UpdateCheckStatus()
    {
        int pending = _totalChecks - _verdicts.Count;
        _checkStatus.Visible = _section == LibrarySection.Favorites && HasCurrentView && (pending > 0 || _planNeeded);
        if (_checkStatus.Visible)
            _checkStatus.Text = pending > 0 ? T($"正在核验 {pending}…", $"Checking {pending}…") : T("正在核验…", "Checking…");
    }

    private IEnumerable<(string Key, PersistedSearchResult? Result)> FavoriteChecks(SeedLibraryEntry entry)
    {
        if (!_favoriteKeys.TryGetValue(entry.Id, out var keys)) yield break;
        foreach (var key in keys) yield return (key, _verdicts.GetValueOrDefault((key, entry.Seed)));
    }

    private PersistedSearchResult? FavoriteMatch(SeedLibraryEntry entry) => FavoriteChecks(entry)
        .Select(c => c.Result).FirstOrDefault(result => result?.ValidationDisposition == SearchDisposition.Match);

    private SearchEnvironmentSignature? FavoriteEnvironment(SeedLibraryEntry entry)
    {
        if (entry.ManualSaveEnvironment is { } manual) return manual;
        if (entry.ResultProvenance is { } origin)
        {
            if (!origin.AppliesToCurrentContext) return null;
            if (origin.RecordedEnvironment is { } saved) return saved;
            if (FindRecordedEnvironment(origin.SearchRecordId, origin.SourceQueryKey, origin.SourceEnvironmentFingerprint) is { } recorded)
                return recorded;
        }
        // Older favorites and favorites re-saved from a recheck can retain the
        // original link even when the receipt has no environment stamp.
        var links = entry.QueryAssociations.Where(link => link.Kind != SeedQueryAssociationKind.UserAssigned)
            .Select(link => (link.SearchRecordId, link.QueryKey, link.EnvironmentFingerprint)).Distinct().Take(2).ToArray();
        return links.Length == 1 ? FindRecordedEnvironment(links[0].SearchRecordId, links[0].QueryKey, links[0].EnvironmentFingerprint) : null;
    }

    private SearchEnvironmentSignature? FindRecordedEnvironment(string recordId, string queryKey, string environment) =>
        string.IsNullOrEmpty(recordId) || string.IsNullOrEmpty(queryKey) || string.IsNullOrEmpty(environment) ? null :
        _historyStore?.Workspace.QueryHistory.FirstOrDefault(history => history.Id == recordId &&
            history.QueryKey == queryKey && history.EnvironmentFingerprint == environment)?.EnvironmentSignature;

    private bool FavoriteInRange(SeedLibraryEntry entry) => _historyStore is null ||
        _historyStore.InDisplayRange(DisplayRange, FavoriteEnvironment(entry), entry.Context?.GameVersion);

    private bool HistoryInRange(QueryHistoryEntry entry) => _historyStore!.InDisplayRange(DisplayRange,
        entry.EnvironmentSignature, entry.Context?.GameVersion ?? entry.Draft.GameVersion);

    private enum FavoriteGroup { Match, Manual, Pending, Unknown, Miss, Developer }

    private FavoriteGroup CurrentFavoriteGroup(SeedLibraryEntry entry)
    {
        if (entry.Source == SeedLibrarySource.Developer) return FavoriteGroup.Developer;
        if (!_favoriteKeys.TryGetValue(entry.Id, out var keys)) return FavoriteGroup.Pending;
        if (keys.Length == 0) return FavoriteGroup.Manual;
        var checks = FavoriteChecks(entry).ToArray();
        if (checks.Any(c => c.Result?.ValidationDisposition == SearchDisposition.Match)) return FavoriteGroup.Match;
        if (checks.Any(c => c.Result is null)) return FavoriteGroup.Pending;
        if (checks.Any(c => c.Result is not null && c.Result.ValidationDisposition != SearchDisposition.NoMatch))
            return FavoriteGroup.Unknown;
        return FavoriteGroup.Miss;
    }

    private string GroupTitle(FavoriteGroup group) => group switch
    {
        FavoriteGroup.Match => T("当前命中", "Current matches"),
        FavoriteGroup.Manual => T("手动收藏", "Manual favorites"),
        FavoriteGroup.Unknown => IssueText("issues.library_check_unconfirmed"),
        FavoriteGroup.Pending => T("正在核验", "Checking"),
        FavoriteGroup.Miss => T("当前不符", "Ruled out now"),
        _ => T("开发者推荐", "Developer picks")
    };

    private void AddFavoriteChecks(SeedLibraryEntry entry)
    {
        var checks = FavoriteChecks(entry).ToArray();
        if (checks.Length == 0) return;
        string Status(PersistedSearchResult? result) => result is null ? T("正在核验…", "Checking…") : CurrentCheckStatus(result);
        if (checks.Select(check => Status(check.Result)).Distinct().Count() == 1)
        {
            _detail.AddChild(Text(Status(checks[0].Result), 18));
            return;
        }
        foreach (var (key, result) in checks)
        {
            string? title = _historyStore!.PresetsForQuery(key).FirstOrDefault()?.TitleFor(_language);
            if (title is null && _historyStore.Workspace.QueryHistory.FirstOrDefault(h => HistoryKey(h) == key) is { } query)
                title = QueryTitle(query);
            string status = Status(result);
            _detail.AddChild(Text(string.IsNullOrWhiteSpace(title) ? status : title + " · " + status, 18));
        }
    }

    private void AddFavoriteCheckIssues(SeedLibraryEntry entry)
    {
        foreach (var issue in FavoriteChecks(entry).Select(check => check.Result?.ValidationIssue)
            .Where(issue => !string.IsNullOrWhiteSpace(issue)).Distinct())
            _detail.AddChild(Text(DescribeSavedIssue(issue!) ?? IssueText("workflow.incomplete_detail"), 16, true));
    }

    private string? DescribeSavedIssue(string issue)
    {
        if (issue == "query.environment.requires_compatible")
            return T("这组条件需要兼容环境。", "These conditions require the compatible environment.");
        if (issue == "query.environment.ordinary_data_unavailable")
            return T("当前版本缺少普通环境数据。", "Ordinary environment data is unavailable for this version.");
        string? key = issue.Split(':', 2)[0] switch
        {
            "SavedQueryUnavailable" => "issues.saved_query_missing",
            "SavedQueryUnreadable" or "PresetWorkbenchShapeUnresolved" => "issues.saved_query_read_failed",
            "SavedRequiredCardMissing" => "issues.saved_query_card_missing",
            "PresetWorkbenchReferencesUnavailable" => "issues.saved_query_content_missing",
            "CurrentSemanticAuthorityIncomplete" => "issues.saved_query_catalog_incomplete",
            _ => null
        };
        return key is null ? null : IssueText(key);
    }
}
