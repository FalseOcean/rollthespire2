using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Infrastructure.Snapshots;

using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private Button _importShare = null!;
    private SearchPresetDefinition? _sharePreview;
    private string? _sharedSeed;
    private bool _checkSharedSeed;
    private bool _awaitingSharedCheckReceipt;

    internal void PreviewSharedPreset(string? code = null)
    {
        try
        {
            var (preview, seed) = SearchPresetShare.ReadClipboard(code ?? DisplayServer.ClipboardGet(), _language);
            ResetChecks();
            _sharePreview = preview;
            _sharedSeed = seed;
            _selectedPreset = preview.Id;
            ClearFilter(); HideReceipt(); RefreshEntries();
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "ReadPresetShare");
            ShowIssue(IssueText("issues.preset_share_read_failed"), error.ToString());
        }
    }

    private void CopySeedAndConditions(string seed, WorkbenchSearchDraft draft)
    {
        try
        {
            DisplayServer.ClipboardSet(SearchPresetShare.WithSeed(seed, draft));
            ShowReceipt(IssueText("workflow.seed_check.shared"));
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "CopySeedAndConditions");
            ShowIssue(IssueText("issues.preset_share_copy_failed"), error.ToString());
        }
    }

    // A shared example can be checked and opened without installing a preset
    // or replacing the recipient's workbench. Only a deliberate save persists it.
    private void ShowSharedSeed(SearchPresetDefinition selected, string seed, WorkbenchSearchDraft intent)
    {
        string key = QueryHistoryIdentity.Key(intent);
        var result = _checkSharedSeed ? _verdicts.GetValueOrDefault((key, seed)) : null;
        var status = Text(seed + " · " + (result is not null ? CurrentCheckStatus(result) :
            _checkSharedSeed ? _labels.Get("library.verifying") : _labels.Get("library.check_with_full_unlocks")), 18, true);
        status.Name = "SharedSeedStatus";
        _detail.AddChild(status);
        var actions = Actions();
        AddAction(actions, _labels.Get("library.copy_seed"), () => CopySeed(seed)).Name = "CopySharedSeed";
        if (!_checkSharedSeed || result is not null)
        {
            var check = AddAction(actions, _labels.Get("library.check_this_seed"), () =>
            {
                if (_selectedPreset != selected.Id || !ReferenceEquals(_sharePreview, selected)) return;
                ResetChecks();
                _checkSharedSeed = true;
                _awaitingSharedCheckReceipt = true;
                _verdictsChanged = true;
            });
            check.Name = "CheckSharedSeed";
            check.Disabled = CheckSavedSeeds is null || SearchQueryProjection.CountConditions(intent.Query) == 0;
        }
        if (result is null) return;
        var text = JsonUiTextProvider.CreateUi13(_language);
        if (result.Context is { } context)
        {
            bool Current() => _section == LibrarySection.Presets && _checkSharedSeed &&
                ReferenceEquals(_sharePreview, selected) && _selectedPreset == selected.Id &&
                _checkEnvironment == CheckEnvironment() && ReferenceEquals(_verdicts.GetValueOrDefault((key, seed)), result);
            AddAction(actions, text.Get("integration.analyze"), () =>
            {
                if (Current()) HistoryResultsOpenRequested?.Invoke(new(result, 0, [seed]), intent, _historyStore?.Environment.Snapshot());
            }).Name = "AnalyzeSharedSeed";
            AddAction(actions, _labels.Get("library.favorite_seed"), () =>
            {
                if (!Current()) return;
                var association = result.SourceAssociation;
                OpenSave(seed, context, queryKey: key, association: association,
                    resultProvenance: SeedLibraryResultProvenance.From(result, association) with
                        { RecordedEnvironment = _historyStore?.Environment.Snapshot() }, queryIntent: intent);
            }).Name = "FavoriteSharedSeed";
        }
        if (result.HasIncompleteValidation && DescribeSavedIssue(result.ValidationIssue) is { } issue)
            _detail.AddChild(Text(issue, 16, true));
        else SearchResultValidationDisplay.AddReason(_detail, result, _palette, text);
        // A redraw, history recheck or automatic favorite check is not a new request.
        if (_awaitingSharedCheckReceipt && _checkEnvironment == CheckEnvironment() && IsVisibleInTree())
        {
            _awaitingSharedCheckReceipt = false;
            _historyStore?.RecordSeedCheck("SharePreview", intent, result);
        }
    }

    private void CopySharedPreset(SearchPresetDefinition preset, bool fromHistory = false)
    {
        try
        {
            DisplayServer.ClipboardSet(SearchPresetShare.Encode(preset));
            ShowReceipt(fromHistory
                ? _labels.Get("library.share.original_copied")
                : _labels.Get("library.share.copied"));
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "CopyPresetShare");
            ShowIssue(IssueText("issues.preset_share_copy_failed"), error.ToString());
        }
    }

    private void SaveSharedPreset(SearchPresetDefinition preview)
    {
        if (_selectedPreset != preview.Id || !ReferenceEquals(_sharePreview, preview)) return;
        try
        {
            var presets = _historyStore!.Presets;
            string title = preview.Title;
            for (int copy = 2; presets.TryGetUserByName(title, out _); copy++)
                title = $"{preview.Title} ({copy})";
            var saved = presets.SaveUserPresetFromExisting(title, preview.Description, preview.VisualIcons, preview);
            bool example = _sharedSeed is not null;
            ResetChecks();
            if (!example) _sharePreview = null;
            _selectedPreset = saved.Id;
            ClearFilter(); RefreshEntries();
            ShowReceipt(example ? _labels.Get("library.share.filters_saved") :
                _labels.Get("library.saved_to_my_presets"));
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "SaveSharedPreset");
            ShowIssue(_labels.Get("library.share.save_failed"), error.ToString());
        }
    }

    private string _selectedPreset = "";
    private SearchPresetDefinition[] _visiblePresets = [];
    private readonly IGameIconResolver _presetIcons = new ReflectionGameIconResolver("seed-library-presets");
    public event Action<SearchPresetDefinition>? PresetUseRequested;
    public event Action<SearchPresetDefinition>? PresetHistoryRequested;
    public event Action<SearchPresetDefinition?, bool>? PresetEditRequested;


    private string PresetContext(SearchPresetDefinition preset)
    {
        string roster = preset.Workbench is { Players.Count: > 0 } workbench
            ? string.Join(" / ", workbench.Players.Select(p => $"P{p.Slot + 1} {_names.Resolve(p.Character, GameContentKind.Character)}"))
            : _names.Resolve(preset.CharacterKey, GameContentKind.Character);
        string mode = preset.IsMultiplayer ? _labels.Format("library.players", preset.Workbench!.Players.Count) : _labels.Get("library.solo");
        string context = $"{mode} · A{preset.Ascension} · {roster}";
        return preset.Workbench?.UseFullUnlocks == true ? context + _labels.Get("library.full_unlocks") : context;
    }

    private bool CanUse(SearchPresetDefinition preset, out string issue, out SearchPresetReplacement? replacement)
    {
        replacement = null;
        OrdinarySearchData? ordinary = null;
        if (_historyStore?.SearchEnvironment == RolltheSpire2.Search.Contracts.SeedSearchEnvironment.Ordinary)
        {
            if (preset.Workbench?.Query.CustomRun is { ChangesRules: true } ||
                !OrdinarySearchData.TryGet(_currentGameVersion?.ToString() ?? "", out ordinary))
            {
                issue = DescribeSavedIssue(preset.Workbench?.Query.CustomRun is { ChangesRules: true }
                    ? "query.environment.requires_compatible" : "query.environment.ordinary_data_unavailable")!;
                return false;
            }
        }
        var authority = ordinary?.RuntimeAuthority ?? RuntimeAuthorityEnvironment.Current.Authority;
        var encounters = ordinary?.Encounters ?? RuntimeEncounterCatalogCapture.Capture();
        var resolution = SearchPresetCompatibilityResolver.ResolveWorkbench(preset, authority, encounters);
        if (!resolution.CanLoad && _currentGameVersion >= new Version(0, 114) &&
            !(RecordDisplayEnvironment.ParseVersion(preset.Provenance.GameVersion) >= new Version(0, 114)))
        {
            try { replacement = SearchPresetReplacement.ForEditor(preset, resolution, authority, encounters); }
            catch (Exception ex) { RecordLibraryIssue(ex, "PreparePresetReplacement"); }
        }
        var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreatePredictorUi13(_language);
        issue = resolution.CanLoad ? "" : DescribeSavedIssue(resolution.Issue) ?? text.Get("ui1.preset.intent_unresolved");
        if (resolution.Unresolved.Count > 0)
            issue += "\n" + text.Get("ui1.preset.references_unavailable") + " " +
                string.Join("、", resolution.Unresolved.Select(r => r.StableIdentity).Distinct());
        return resolution.CanLoad;
    }

    private void AddLoadIssue(SearchPresetDefinition preset, string issue, bool showOriginal, SearchPresetReplacement? replacement)
    {
        if (replacement is { } change)
        {
            string card = _names.Resolve(change.NewCard, GameContentKind.Card);
            _detail.AddChild(Text(_labels.Format("library.preset.reworked_card", change.OldCard.Entry, card), 17, true));
            var copy = AddAction(Actions(), _labels.Format("library.load_copy_with", card),
                () => PresetUseRequested?.Invoke(change.Copy));
            copy.Name = "LoadReplacementPreset";
            RequireIdle(copy);
            return;
        }
        string message = issue;
        if (showOriginal && preset.UnresolvedAsset?.Issue is { Length: > 0 } raw && !message.Contains(raw, StringComparison.Ordinal))
            message += "\n" + raw;
        _detail.AddChild(Text(message, 17, true));
    }

    private SearchPresetDefinition? RenderPresets()
    {
        var selected = _visiblePresets.FirstOrDefault(p => p.Id == _selectedPreset);
        if (selected is null)
        {
            EmptyDetail(_labels.Get("library.preset.empty"));
            return null;
        }
        var primary = DetailHeading(selected.TitleFor(_language),
            SavedVersion(selected.Provenance.GameVersion) + " · " + PresetContext(selected), selected.VisualIcons);
        bool canUse = CanUse(selected, out string issue, out var replacement);
        bool preview = ReferenceEquals(selected, _sharePreview);
        if (preview && _sharedSeed is { } seed && selected.Workbench is { } intent)
            ShowSharedSeed(selected, seed, intent);
        if (preview)
            AddAction(primary, _labels.Get("library.save_to_my_presets"), () => SaveSharedPreset(selected)).Name = "SaveSharedPreset";
        else
            AddAction(primary, _labels.Get("library.preset.history_short"), () => PresetHistoryRequested?.Invoke(selected)).Name = "ViewPresetHistory";
        var use = AddAction(primary, _labels.Get("library.preset.use_short"), () => PresetUseRequested?.Invoke(selected), true);
        use.Name = "UseLibraryPreset"; RequireIdle(use, !canUse);
        if (!preview && selected.QueryResolved)
            AddAction(primary, _labels.Get("library.copy_share_code"), () => CopySharedPreset(selected)).Name = "CopySharedPreset";
        bool showOriginal = false;
        if (selected.Source == SearchPresetSource.User)
        {
            var management = ManagementActions();
            if (!canUse && selected.UnresolvedAsset is not null)
                showOriginal = AddOriginalRecordToggle(management, selected.Id);
            var edit = AddAction(management, _labels.Get("library.preset.edit_information"), () => PresetEditRequested?.Invoke(selected, true)); edit.Name = "EditLibraryPreset"; RequireIdle(edit);
            AddDeleteAction(management, () => ConfirmDeletePreset(selected)).Name = "DeleteLibraryPreset";
        }
        else if (!canUse && selected.UnresolvedAsset is not null)
            showOriginal = AddOriginalRecordToggle(primary, selected.Id);
        string description = selected.DescriptionFor(_language);
        if (!string.IsNullOrWhiteSpace(description) && description != selected.TitleFor(_language)) _detail.AddChild(Text(description, 19));
        if (!canUse) AddLoadIssue(selected, issue, showOriginal, replacement);
        return selected;
    }

    private void AddPresetIcons(Control parent, IReadOnlyList<SearchPresetVisualIconRef> icons, int size)
    {
        foreach (var icon in icons.Take(3))
        {
            if (!icon.TryGetModelKey(out var key)) continue;
            var descriptor = _presetIcons.Resolve(key, GameContentKind.Relic, IconVariant.Small);
            if (descriptor.Texture is null || descriptor.IsMissing) continue;
            parent.AddChild(new TextureRect { Name = "PresetRelicIcon" + parent.GetChildCount(), Texture = descriptor.Texture,
                CustomMinimumSize = new(size, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
        }
    }

    private void ConfirmDeletePreset(SearchPresetDefinition preset)
    {
        if (_confirmation is null) return;
        _confirmed = () =>
        {
            try
            {
                if (!_historyStore!.Presets.DeleteUserPreset(preset.Id)) throw new IOException("PresetMissing");
            }
            catch (Exception error)
            {
                RecordLibraryIssue(error, "DeletePreset");
                ShowIssue(_labels.Get("library.preset.delete_failed"), error.ToString());
                return;
            }
            // Removing a preset does not delete its searches. Normal retention applies at the next search.
            HideReceipt(); RefreshEntries();
        };
        BeginModal();
        _confirmation.Open(_labels.Get("library.delete_preset"), preset.Title, _labels.Get("library.delete"), _labels.Get("library.cancel"));
    }
}
