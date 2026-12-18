using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private void ShowOriginalRecord(QueryHistoryEntry history)
    {
        _queryFilter = null;
        _sourceHistoryId = history.Id;
        _section = LibrarySection.History; ResetChecks();
        _selectedHistory = history.Id; _expandedOriginal = null;
        ClearFilter(); HideReceipt(); RefreshEntries();
    }

    private IEnumerable<(string Key, PersistedSearchResult? Result)> FavoriteChecks(SeedLibraryEntry entry)
    {
        if (!_favoriteKeys.TryGetValue(entry.Id, out var keys)) yield break;
        foreach (var key in keys) yield return (key, _verdicts.GetValueOrDefault((key, entry.Seed)));
    }

    private PersistedSearchResult? FavoriteMatch(SeedLibraryEntry entry)
    {
        // Re-saving a seed updates its source but retains earlier links in insertion
        // order. The source can prioritize a fresh match, never supply its context.
        string? preferred = _favoriteKeys.GetValueOrDefault(entry.Id) is { Length: > 1 } &&
            entry.Context is { } context && entry.ResultProvenance is { SourceQueryKey.Length: > 0 } origin &&
            origin.ForContext(entry.Seed, context).AppliesToCurrentContext
                ? _historyStore!.NormalizeQueryKey(origin.SourceQueryKey) : null;
        PersistedSearchResult? fallback = null;
        foreach (var (key, result) in FavoriteChecks(entry))
        {
            if (result?.ValidationDisposition != SearchDisposition.Match) continue;
            if (result.Context is not null && key == preferred) return result;
            if (fallback?.Context is null) fallback = result;
        }
        return fallback;
    }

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
        ShowOlderFavorites || _historyStore.InDisplayRange(RecordDisplayRange.SameRules, FavoriteEnvironment(entry), entry.Context?.GameVersion);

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
        FavoriteGroup.Match => _labels.Get("library.current_matches"),
        FavoriteGroup.Manual => _labels.Get("library.manual_favorites"),
        FavoriteGroup.Unknown => IssueText("issues.library_check_unconfirmed"),
        FavoriteGroup.Pending => _labels.Get("library.checking"),
        FavoriteGroup.Miss => _labels.Get("library.ruled_out_now"),
        _ => _labels.Get("library.developer_picks")
    };

    private void AddFavoriteChecks(SeedLibraryEntry entry, PersistedSearchResult? preferred)
    {
        var checks = FavoriteChecks(entry).ToArray();
        if (checks.Length == 0) return;
        bool expanded = _expandedOriginal == (_section, entry.Id);
        string Status(PersistedSearchResult? result) => result is null ? _labels.Get("library.verifying") : CurrentCheckStatus(result);
        var text = JsonUiTextProvider.CreateUi13(_language);
        string? Reason(PersistedSearchResult? result) => result?.EffectiveValidationDisposition switch
        {
            SearchDisposition.NoMatch => SearchMismatchText.Describe(text, result.ValidationIssue),
            SearchDisposition.Unknown or SearchDisposition.Unsupported =>
                DescribeSavedIssue(result.ValidationIssue) ?? IssueText("workflow.incomplete_detail"),
            _ => null
        };
        bool sharedStatus = !expanded && checks.Select(check => (Status(check.Result), Reason(check.Result))).Distinct().Count() == 1;
        int index = 0;
        foreach (var (key, result) in sharedStatus ? checks.Take(1) : checks)
        {
            index++;
            string? title = null;
            if (!sharedStatus)
            {
                title = _historyStore!.PresetsForQuery(key).FirstOrDefault()?.TitleFor(_language);
                if (title is null && _historyStore.Workspace.QueryHistory.FirstOrDefault(h => HistoryKey(h) == key) is { } query)
                    title = QueryTitle(query);
                title ??= _labels.Format("library.linked_conditions", index);
            }
            string status = Status(result);
            string label = string.IsNullOrWhiteSpace(title) ? status : title + " · " + status;
            if (expanded && checks.Length > 1 && result is { ValidationDisposition: SearchDisposition.Match, Context: not null })
            {
                string pick = Opening(result);
                AddPrediction(result, pick.Length > 0 ? label + "\n" + pick : label, index);
            }
            else
            {
                _detail.AddChild(Text(label, 18));
                if (expanded && result is { RewardHits.Length: > 0 } &&
                    Opening(result) is { Length: > 0 } matched)
                    _detail.AddChild(Text(matched, 16));
            }
            if (Reason(result) is { } reason) _detail.AddChild(Text(reason, 16, true));
            if (expanded) AddLinkedConditions(entry, key, index);
        }
        if (expanded || checks.Length < 2) return;

        // Only distinct, witnessed opening choices need separate actions in
        // the compact view. Different goals using the same pick stay folded.
        var choices = checks.Select(c => c.Result).OfType<PersistedSearchResult>()
            .Where(r => r is { ValidationDisposition: SearchDisposition.Match, Context: not null, RewardOpenings.Length: > 0 }
                && r.Context.Players.Any(p => p.Selection is not null))
            .OrderByDescending(r => ReferenceEquals(preferred, r))
            .DistinctBy(r => string.Join("|", r.Context!.Players.Select(p =>
                p.Selection is { Route.Length: > 0 } selection ? selection.Route : p.Selection?.ChoiceSlot.ToString()))).ToArray();
        if (choices.Length > 1)
            for (int i = 0; i < choices.Length; i++)
                AddPrediction(choices[i], SearchResultValidationDisplay.RewardOpeningText(
                    choices[i].RewardOpenings, JsonUiTextProvider.CreateUi13(_language)), i + 1);

        string Opening(PersistedSearchResult result) => SearchResultValidationDisplay.RewardText(
            result, JsonUiTextProvider.CreateUi13(_language));

        void AddPrediction(PersistedSearchResult result, string label, int ordinal)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            _detail.AddChild(row);
            row.AddChild(Text(label, 18));
            var predict = AddAction(row, _labels.Get("library.predict"), () => OpenRecheckedFavoriteRequested?.Invoke(entry, result));
            predict.Name = "PredictFavoriteMatch" + ordinal;
            predict.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        }
    }

    private void AddLinkedConditions(SeedLibraryEntry entry, string key, int index)
    {
        if (!_favoriteDrafts.TryGetValue(key, out var draft)) return;
        string conditions;
        try { conditions = SearchConditionSummary.LinkedConditions(draft, _language, _names); }
        catch (Exception error)
        {
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(error, "LibraryOperationFailed",
                nameof(SeedLibraryCanvas), "DescribeFavoriteConditions", "issues.saved_query_read_failed", correlationId: key);
            conditions = IssueText("issues.saved_query_read_failed");
        }
        if (conditions.Length > 0) _detail.AddChild(Text(conditions, 16, true));
        try
        {
            var original = QueryHistoryEntry.SavedConditions("favorite:" + entry.Id + ":" + index,
                _labels.Format("library.linked_conditions", index), draft, entry.SavedAtUtc);
            var actions = Actions();
            var load = AddAction(actions, _labels.Get("library.load_conditions"), () => PresetUseRequested?.Invoke(original));
            load.Name = "LoadFavoriteConditions" + index;
            var canUse = CanUse(original, out string issue, out var replacement);
            RequireIdle(load, !canUse);
            AddAction(actions, _labels.Get("library.copy_condition_code"), () =>
                CopySharedPreset(original, fromHistory: true)).Name = "CopyFavoriteConditions" + index;
            AddAction(actions, IssueText("workflow.seed_check.copy_pair"), () =>
                CopySeedAndConditions(entry.Seed, draft)).Name = "CopyFavoriteExample" + index;
            if (!canUse) AddLoadIssue(original, issue, true, replacement);
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "ReadFavoriteConditions");
            _detail.AddChild(Text(IssueText("issues.saved_query_read_failed"), 16, true));
        }
    }

    private string? DescribeSavedIssue(string issue)
    {
        if (DreadSearchText.Issue(JsonUiTextProvider.CreateUi13(_language), issue) is { } dreadIssue) return dreadIssue;
        if (issue == "query.environment.requires_compatible")
            return _labels.Get("library.these_conditions_require_live_content");
        if (issue == "query.environment.ordinary_data_unavailable")
            return _labels.Get("library.vanilla_unavailable");
        if (issue == "SavedSeedRecheckFailed")
            return _labels.Get("library.verification_failed");
        string? key = issue.Split(':', 2)[0] switch
        {
            "SavedQueryUnavailable" => "issues.saved_query_missing",
            "SavedQueryUnreadable" or "PresetWorkbenchShapeUnresolved" => "issues.saved_query_read_failed",
            "SavedRequiredCardMissing" => "issues.saved_query_card_missing",
            "SavedRequiredContentMissing" or "PresetWorkbenchReferencesUnavailable" => "issues.saved_query_content_missing",
            "CurrentSemanticAuthorityIncomplete" => "issues.saved_query_catalog_incomplete",
            _ => null
        };
        return key is null ? null : IssueText(key);
    }
}
