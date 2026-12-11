using RolltheSpire2.Infrastructure.Persistence;
using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private Button _seeds = null!;
    private SeedLibraryCanvas? _seedLibrary;
    private readonly Dictionary<BaseButton, bool> _seedModalBlocked = [];
    private CardCollectionStore? _cardCollections;

    private CardCollectionStore CardCollections => _cardCollections ??= new(
        PlayerDataFiles.StateDirectory(_persistenceDirectory));

    private void InitializeLibraryNavigation()
    {
        _seeds.Pressed += () => SelectTask(Workspace.Seeds);
        if (_references is null) return;
        _references.ConfigureCardCollections(CardCollections);
        _references.CardCollectionEditRequested += id =>
        {
            try
            {
                EnsureSeedLibrary();
                SelectTask(Workspace.Seeds);
                _seedLibrary!.OpenCardCollection(id, returnToSearch: true);
            }
            catch (Exception ex)
            {
                _references.ShowLibraryReceipt(LibraryActionIssue(ex, "OpenCollection",
                    "无法打开牌集编辑器。请重试。", "Could not open the collection editor. Try again."));
            }
        };
        _references.PresetsRequested += () =>
        {
            try
            {
                EnsureSeedLibrary();
                SelectTask(Workspace.Seeds);
                _seedLibrary!.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            }
            catch (Exception ex)
            {
                _references.ShowLibraryReceipt(LibraryActionIssue(ex, "OpenPresets",
                    "无法打开预设。请重试。", "Could not open search presets. Try again."));
            }
        };
        _references.FavoriteSeedRequested += action =>
            FavoriteSeed(action.Result.Seed, action.Context!, action.Association, action.Provenance, action.Draft);
        _references.PresetsChanged += () => _seedLibrary?.RefreshEntries();
        _references.PresetIssueReported += message =>
        {
            if (_workspace == Workspace.Seeds) _seedLibrary?.ShowIssue(message);
            else _references.ShowLibraryReceipt(message);
        };
    }

    private void EnsureSeedLibrary()
    {
        if (_seedLibrary is not null) return;
        PrepareDeferredPage();
        InitializeSeedLibrary(_persistenceDirectory);
    }

    private void InitializeSeedLibrary(string userDataDirectory)
    {
        var store = new SeedLibraryStore(PlayerDataFiles.StateDirectory(userDataDirectory));
        _seedLibrary = new(store, _references is null ? null : _persistence, _languageCode, CardCollections,
            _runtime.Detection.NormalizedVersion) { Visible = false };
        // The in-run prediction page can save a favorite without opening Search.
        _seedLibrary.CaptureManualEnvironment = () => SearchEnvironmentSignatureBuilder.Capture(_runtime);
        _content.AddChild(_seedLibrary); _seedLibrary.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _seedLibrary.AttachOverlay(this);
        _seedLibrary.CardCollectionReturnRequested += () => SelectTask(Workspace.Search);
        _seedLibrary.ModalChanged += open =>
        {
            if (open)
            {
                // The overlay owns pointer input and a closed keyboard-focus loop.
                // Search may finish behind it, so do not snapshot/restore mutable
                // content-button states over the session's newer state.
                foreach (var button in new[] { _search, _analysis, _currentPrediction, _seeds, _encyclopedia, _status, _notes, _settings, _feedback, _close })
                { _seedModalBlocked.TryAdd(button, button.Disabled); button.Disabled = true; }
            }
            else
            {
                foreach (var (button, disabled) in _seedModalBlocked)
                    if (IsInstanceValid(button)) button.Disabled = disabled;
                _seedModalBlocked.Clear();
            }
        };
        _seedLibrary.ReceiptShown += ShowSeedLibraryReceipt;
        _seedLibrary.OpenRequested += entry =>
        {
            try
            {
                if (_predictor is null) CreatePredictor();
                _predictorController!.OpenSeedLibraryEntry(entry);
                SelectTask(Workspace.Analysis);
                _predictor!.ShowLibraryReceipt(_predictorController.ReopenedWithoutHistoricalOpening ? HistoricalOpeningNotice() : "");
            }
            catch (Exception ex) { _seedLibrary.ShowIssue(SeedLibraryIssue(ex), ex.ToString()); }
        };
        if (_references is not null)
        {
            _seedLibrary.SearchBusy = () => _references.HasActiveSearch;
            _seedLibrary.CheckSavedSeeds = _references.CheckSavedSeeds;
            _seedLibrary.PresetUseRequested += preset =>
            {
                try { _references.ApplyPreset(preset); SelectTask(Workspace.Search); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "ApplyPreset",
                        "未能载入预设。请检查所需的模组和角色。", "Could not load the preset. Check that its required mods and characters are available."), ex.ToString());
                }
            };
            _seedLibrary.QueryLoadRequested += (record, title) =>
            {
                var previousEnvironment = _persistence!.SearchEnvironment;
                try { _references.LoadQueryHistory(record, title); SelectTask(Workspace.Search); }
                catch (Exception ex)
                {
                    string message = LibraryActionIssue(ex, "LoadSearchHistory",
                        "未能载入这条历史的筛种条件。仍可查看已保存的结果。", "Could not load this search's conditions. You can still view its saved results.");
                    var currentEnvironment = _persistence.SearchEnvironment;
                    if (previousEnvironment != currentEnvironment)
                        message += currentEnvironment == SeedSearchEnvironment.Ordinary
                            ? (_languageCode == "zh" ? "筛种已切换到普通环境。" : " Search switched to the ordinary environment.")
                            : (_languageCode == "zh" ? "筛种已切换到兼容环境。" : " Search switched to the compatible environment.");
                    _seedLibrary.ShowIssue(message, ex.ToString());
                }
            };
            _seedLibrary.PresetHistoryRequested += preset =>
            {
                try { _seedLibrary.ShowPresetResults(preset); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "OpenPresetHistory",
                        "无法打开此预设的历史结果。请重试。", "Could not open this preset's search history. Try again."), ex.ToString());
                }
            };
            _seedLibrary.PresetEditRequested += (preset, metadata) =>
            {
                try { _references.EditLibraryPreset(preset, metadata); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "EditPreset",
                        "无法打开预设编辑器。请重试。", "Could not open the preset editor. Try again."), ex.ToString());
                }
            };
            _seedLibrary.PresetEnvironmentRequested += preset =>
            {
                try { _references.RefreshPresetEnvironment(preset); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "RefreshPresetEnvironment",
                        "未能更新预设的环境。请重试。", "Could not update the preset's environment. Try again."), ex.ToString());
                }
            };
        }
        _seedLibrary.HistoryResultsOpenRequested += browse =>
            OpenResultList(browse, OpenSavedSearchResult);
        _seedLibrary.OpenRecheckedFavoriteRequested += (entry, result) =>
        {
            try { OpenSavedSearchResult(result, entry); }
            catch (Exception ex) { _seedLibrary.ShowIssue(SeedLibraryIssue(ex), ex.ToString()); }
        };
    }

    private void FavoriteSeed(string seed, SeedLibraryContext context, SeedQueryAssociation? association = null,
        SeedLibraryResultProvenance? provenance = null, WorkbenchSearchDraft? query = null)
    {
        try
        {
            EnsureSeedLibrary();
            var key = association?.QueryKey ?? (query is null ? null : QueryHistoryIdentity.Key(query));
            _seedLibrary!.OpenSave(seed, context, queryKey: key, association: association,
                resultProvenance: provenance, queryIntent: query);
        }
        catch (Exception ex)
        {
            ShowSeedLibraryReceipt(LibraryActionIssue(ex, "OpenFavoriteEditor",
                "无法打开收藏编辑器。请重试。", "Could not open the favorite editor. Try again."));
        }
    }

    private void FavoriteCurrentPrediction()
    {
        try
        {
            var context = _predictorController!.CaptureSeedLibraryContext();
            var origin = _predictorController.CaptureResultOrigin(context);
            FavoriteSeed(_predictor!.LastFacts!.CanonicalSeed, context, origin.Association, origin.Provenance);
        }
        catch (Exception ex)
        {
            ShowSeedLibraryReceipt(LibraryActionIssue(ex, "CaptureFavorite",
                "无法读取这次预测的设置，种子还没收藏。请重试。", "Could not read the prediction settings. The seed was not saved. Try again."));
        }
    }

    private void ShowSeedLibraryReceipt(string message)
    {
        if (_workspace == Workspace.Search) _references?.ShowLibraryReceipt(message);
        else if (_workspace == Workspace.Analysis) _predictor?.ShowLibraryReceipt(message);
    }

    private string LibraryActionIssue(Exception error, string stage, string zh, string en)
    {
        RecordLibraryActionIssue(error, stage);
        return _languageCode == "zh" ? zh : en;
    }

    private string SeedLibraryIssue(Exception error)
    {
        RecordLibraryActionIssue(error, "OpenSavedSeed");
        return RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_languageCode)
            .Get("issues.saved_seed_context_unavailable");
    }

    private static void RecordLibraryActionIssue(Exception error, string stage) =>
        Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(error, "LibraryOperationFailed",
            nameof(WorkspaceShell), stage, "issues.library_failed");
}
