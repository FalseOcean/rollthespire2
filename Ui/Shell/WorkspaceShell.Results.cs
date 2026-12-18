using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private void InitializeResultsEntry()
    {
        _references!.OpenResultRequested += browse =>
            OpenResultList(browse, OpenSearchResult);
    }

    private void OpenResultList<T>(SearchResultBrowse<T> browse, Action<T> open)
    {
        try
        {
            open(browse.Selected);
            BindResultNavigation(browse.Seeds, browse.Index);
        }
        catch (Exception error)
        {
            string message = SeedLibraryIssue(error);
            if (_workspace == Workspace.Seeds) _seedLibrary?.ShowIssue(message);
            else _references?.ShowLibraryReceipt(message);
        }
    }

    private void BindResultNavigation(IReadOnlyList<string> seeds, int index)
    {
        _predictor!.SetResultNavigation(index, seeds.Count, next =>
        {
            _predictor.ShowLibraryReceipt("");
            _predictorController!.AnalyzeAdjacentSeed(seeds[next]);
            BindResultNavigation(seeds, next);
        });
    }

    private void OpenSearchResult(SearchResultAction action)
    {
        // A live row already carries the same detached selection and receipt as
        // history. The live candidate is needed only if context capture failed.
        if (action.Result.Context is null && action.Live is not null) ShowUncapturedResult(action);
        else OpenSavedSearchResult(action.Result, null, action.Draft ?? action.Live?.Start.Draft, action.Provenance);
    }

    private void OpenSavedSearchResult(PersistedSearchResult result, SeedLibraryEntry? favorite,
        WorkbenchSearchDraft? source, SeedLibraryResultProvenance? provenance = null)
    {
        OpenRecordedPrediction(controller => controller.OpenSavedSearchResult(result, favorite, source, provenance),
            result.Context?.SearchEnvironment ?? source?.Environment);
    }

    private string UnavailableOpeningNotice() => JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.opening_unavailable");
}
