using RolltheSpire2.Presentation.Localization;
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
    private SeedLibraryStore? _seedLibraryStore;
    private SeedLibraryStore LibraryStore => _seedLibraryStore ??= new(PlayerDataFiles.StateDirectory(_persistenceDirectory));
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
                    JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.collection_open_failed")));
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
                    JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.presets_open_failed")));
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
        _seedLibrary = new(LibraryStore, _references is null ? null : _persistence, _languageCode, CardCollections,
            _runtime.Detection.NormalizedVersion) { Visible = false };
        // The in-run prediction page can save a favorite without opening Search.
        _seedLibrary.CaptureManualEnvironment = mode => SearchEnvironmentSignatureBuilder.Capture(_runtime, mode);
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
                foreach (var button in new[] { _search, _analysis, _currentPrediction, _seeds, _encyclopedia, _status, _notes, _settings, _feedback, _close, _simpleMode, _professionalMode })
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
                OpenRecordedPrediction(controller => controller.OpenSeedLibraryEntry(entry), entry.Context?.SearchEnvironment);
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
                        JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.preset_load_failed")), ex.ToString());
                }
            };
            _seedLibrary.QueryLoadRequested += (record, title) =>
            {
                try { _references.LoadQueryHistory(record, title); SelectTask(Workspace.Search); }
                catch (Exception ex)
                {
                    string message = LibraryActionIssue(ex, "LoadSearchHistory",
                        JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.history_load_failed"));
                    _seedLibrary.ShowIssue(message, ex.ToString());
                }
            };
            _seedLibrary.PresetHistoryRequested += preset =>
            {
                try { _seedLibrary.ShowPresetResults(preset); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "OpenPresetHistory",
                        JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.preset_history_failed")), ex.ToString());
                }
            };
            _seedLibrary.PresetEditRequested += (preset, metadata) =>
            {
                try { _references.EditLibraryPreset(preset, metadata); }
                catch (Exception ex)
                {
                    _seedLibrary.ShowIssue(LibraryActionIssue(ex, "EditPreset",
                        JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.preset_edit_failed")), ex.ToString());
                }
            };
        }
        _seedLibrary.HistoryResultsOpenRequested += (browse, source, checkedEnvironment) =>
            OpenResultList(browse, (result, feedback) => OpenSavedSearchResult(result, null, source,
                checkedEnvironment is null ? null : SeedLibraryResultProvenance.From(result, result.SourceAssociation)
                    with { RecordedEnvironment = checkedEnvironment }, feedback));
        _seedLibrary.OpenRecheckedFavoriteRequested += (entry, result) =>
        {
            try { OpenSavedSearchResult(result, entry, _seedLibrary.RecheckedQuery(result)); }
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
                JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.favorite_edit_failed")));
        }
    }

    private void FavoriteCurrentPrediction()
    {
        try
        {
            var context = _predictorController!.CaptureSeedLibraryContext();
            var origin = _predictorController.CaptureResultOrigin(context);
            FavoriteSeed(_predictor!.LastFacts!.CanonicalSeed, origin.Context, origin.Association, origin.Provenance, origin.Draft);
        }
        catch (Exception ex)
        {
            ShowSeedLibraryReceipt(LibraryActionIssue(ex, "CaptureFavorite",
                JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.favorite_capture_failed")));
        }
    }

    private void ShowSeedLibraryReceipt(string message)
    {
        if (_workspace == Workspace.Search) _references?.ShowLibraryReceipt(message);
        else if (_workspace == Workspace.Analysis) _predictor?.ShowLibraryReceipt(message);
    }

    private string LibraryActionIssue(Exception error, string stage, string message)
    {
        RecordLibraryActionIssue(error, stage);
        return message;
    }

    private string SeedLibraryIssue(Exception error)
    {
        if (error.Message is "query.environment.ordinary_data_unavailable" or "predictor.environment.unavailable")
            return Presentation.Localization.JsonUiTextProvider.CreateUi13(_languageCode).Get("query.environment.ordinary_data_unavailable");
        RecordLibraryActionIssue(error, "OpenSavedSeed");
        return RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13(_languageCode)
            .Get("issues.saved_seed_context_unavailable");
    }

    private static void RecordLibraryActionIssue(Exception error, string stage) =>
        Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(error, "LibraryOperationFailed",
            nameof(WorkspaceShell), stage, "issues.library_failed");
}
