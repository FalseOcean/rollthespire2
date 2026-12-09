using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    private Button _importShare = null!;
    private SearchPresetDefinition? _sharePreview;

    internal void PreviewSharedPreset(string? code = null)
    {
        try
        {
            var preview = SearchPresetShare.Decode(code ?? DisplayServer.ClipboardGet(), _language);
            _sharePreview = preview;
            _selectedPreset = preview.Id;
            ClearFilter(); HideReceipt(); RefreshEntries();
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "ReadPresetShare");
            ShowIssue(IssueText("issues.preset_share_read_failed"), error.ToString());
        }
    }

    private void CopySharedPreset(SearchPresetDefinition preset)
    {
        try
        {
            DisplayServer.ClipboardSet(SearchPresetShare.Encode(preset));
            ShowReceipt(T("已复制分享码，分享副本按全解锁搜索。", "Share code copied with full unlocks."));
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "CopyPresetShare");
            ShowIssue(IssueText("issues.preset_share_copy_failed"), error.ToString());
        }
    }

    private void SaveSharedPreset(SearchPresetDefinition preview)
    {
        try
        {
            var presets = _historyStore!.Presets;
            string title = preview.Title;
            for (int copy = 2; presets.TryGetUserByName(title, out _); copy++)
                title = $"{preview.Title} ({copy})";
            var saved = presets.SaveUserPresetFromExisting(title, preview.Description, preview.VisualIcons, preview);
            _sharePreview = null; _selectedPreset = saved.Id;
            ClearFilter(); RefreshEntries();
            ShowReceipt(T("已保存到我的预设。", "Saved to My presets."));
        }
        catch (Exception error)
        {
            RecordLibraryIssue(error, "SaveSharedPreset");
            ShowIssue(T("未能保存预设。可在分享预览中重试。", "Preset not saved. You can retry from the share preview."), error.ToString());
        }
    }

    private string _selectedPreset = "";
    private SearchPresetDefinition[] _visiblePresets = [];
    private readonly IGameIconResolver _presetIcons = new ReflectionGameIconResolver("seed-library-presets");
    public event Action<SearchPresetDefinition>? PresetUseRequested;
    public event Action<SearchPresetDefinition>? PresetHistoryRequested;
    public event Action<SearchPresetDefinition?, bool>? PresetEditRequested;
    public event Action<SearchPresetDefinition>? PresetEnvironmentRequested;

    private string PresetContext(SearchPresetDefinition preset)
    {
        string roster = preset.Workbench is { Players.Count: > 0 } workbench
            ? string.Join(" / ", workbench.Players.Select(p => $"P{p.Slot + 1} {_names.Resolve(p.Character, GameContentKind.Character)}"))
            : _names.Resolve(preset.CharacterKey, GameContentKind.Character);
        string mode = preset.IsMultiplayer ? T($"{preset.Workbench!.Players.Count} 人", $"{preset.Workbench!.Players.Count} players") : T("单人", "Solo");
        string context = $"{mode} · A{preset.Ascension} · {roster}";
        return preset.Workbench?.UseFullUnlocks == true ? context + T(" · 全解锁", " · Full unlocks") : context;
    }

    private bool CanUse(SearchPresetDefinition preset, out string issue)
    {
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
        var resolution = SearchPresetCompatibilityResolver.ResolveWorkbench(preset, ordinary?.RuntimeAuthority ??
            RuntimeAuthorityEnvironment.Current.Authority, ordinary?.Encounters ?? RuntimeEncounterCatalogCapture.Capture());
        if (!resolution.CanLoad &&
            DescribeSavedIssue(resolution.Issue) is { } reason)
        {
            issue = reason;
            return false;
        }
        var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreatePredictorUi13(_language);
        issue = resolution.CanLoad ? "" : text.Get("ui1.preset.intent_unresolved");
        if (resolution.Unresolved.Count > 0)
            issue += "\n" + text.Get("ui1.preset.references_unavailable") + " " +
                string.Join("、", resolution.Unresolved.Select(r => r.StableIdentity).Distinct());
        return resolution.CanLoad;
    }

    private void AddLoadIssue(SearchPresetDefinition preset, string issue, bool showOriginal)
    {
        string message = showOriginal ? issue : issue.Split('\n', 2)[0];
        if (showOriginal && preset.UnresolvedAsset?.Issue is { Length: > 0 } raw && !message.Contains(raw, StringComparison.Ordinal))
            message += "\n" + raw;
        _detail.AddChild(Text(message, 17, true));
    }

    private SearchPresetDefinition? RenderPresets()
    {
        var selected = _visiblePresets.FirstOrDefault(p => p.Id == _selectedPreset);
        if (selected is null)
        {
            EmptyDetail(T("可以在筛种页保存当前条件，或从开发者预设开始。", "Save conditions from Search, or start with a developer preset."));
            return null;
        }
        var primary = DetailHeading(selected.TitleFor(_language),
            SavedVersion(selected.Provenance.GameVersion) + " · " + PresetContext(selected), selected.VisualIcons);
        bool canUse = CanUse(selected, out string issue);
        bool preview = ReferenceEquals(selected, _sharePreview);
        if (preview)
            AddAction(primary, T("保存到我的预设", "Save to My presets"), () => SaveSharedPreset(selected)).Name = "SaveSharedPreset";
        else
            AddAction(primary, T("查看历史结果", "View search history"), () => PresetHistoryRequested?.Invoke(selected)).Name = "ViewPresetHistory";
        var use = AddAction(primary, T("使用这组预设", "Use this preset"), () => PresetUseRequested?.Invoke(selected), true);
        use.Name = "UseLibraryPreset"; RequireIdle(use, !canUse);
        if (!preview && selected.QueryResolved)
            AddAction(primary, T("复制分享码", "Copy share code"), () => CopySharedPreset(selected)).Name = "CopySharedPreset";
        bool showOriginal = false;
        if (selected.Source == SearchPresetSource.User)
        {
            var management = ManagementActions();
            showOriginal = AddOriginalRecordToggle(management, selected.Id);
            var edit = AddAction(management, T("修改信息", "Edit information"), () => PresetEditRequested?.Invoke(selected, true)); edit.Name = "EditLibraryPreset"; RequireIdle(edit);
            AddDeleteAction(management, () => ConfirmDeletePreset(selected)).Name = "DeleteLibraryPreset";
        }
        else if (!canUse && (selected.UnresolvedAsset is not null || issue.Contains('\n')))
            showOriginal = AddOriginalRecordToggle(primary, selected.Id);
        string description = selected.DescriptionFor(_language);
        if (!string.IsNullOrWhiteSpace(description)) _detail.AddChild(Text(description, 19));
        if (!canUse) AddLoadIssue(selected, issue, showOriginal);
        if (showOriginal && selected.Source == SearchPresetSource.User)
        {
            // Saved marker applicability is independent of historical executions.
            var current = _historyStore!.Environment;
            string key = SearchEnvironmentIdentity.PresetMarkerNoticeKey(selected, current, out var marked);
            var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_language);
            string message = key == "ui1.library.environment.preset_marker_different"
                ? text.Format(key, RecordDisplayEnvironment.ChangeLabel(marked, current, _language))
                : text.Get(key);
            var notice = Text(message, 16, true);
            notice.Name = "LibraryEnvironmentNotice"; _detail.AddChild(notice);
            var update = AddAction(Actions(), T("用当前环境更新", "Update environment"), () => PresetEnvironmentRequested?.Invoke(selected));
            update.Name = "UpdatePresetEnvironment"; RequireIdle(update);
            update.TooltipText = T("更新环境标记，保留原有条件和历史结果。", "Update the environment marker while retaining the conditions and historical results.");
        }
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
                ShowIssue(T("未能删除预设。请重试。", "Could not delete the preset. Try again."), error.ToString());
                return;
            }
            _historyStore.TrimQueryHistory(); _historyStore.FlushWorkspace();
            HideReceipt(); RefreshEntries();
        };
        BeginModal();
        _confirmation.Open(T("删除预设", "Delete preset"), preset.Title, T("删除", "Delete"), T("取消", "Cancel"));
    }
}
