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
            OpenResultList(browse, (action, source) => OpenSearchResult(action with { Feedback = source }));
    }

    private void OpenResultList<T>(SearchResultBrowse<T> browse, Action<T, SearchResultFeedback?> open)
    {
        try
        {
            open(browse.Selected, browse.Sources?[browse.Index]);
            BindResultNavigation(browse.Seeds, browse.Index, browse.Sources);
        }
        catch (Exception error)
        {
            string message = SeedLibraryIssue(error);
            if (_workspace == Workspace.Seeds) _seedLibrary?.ShowIssue(message);
            else _references?.ShowLibraryReceipt(message);
        }
    }

    private void BindResultNavigation(IReadOnlyList<string> seeds, int index, IReadOnlyList<SearchResultFeedback>? sources)
    {
        _predictor!.SetResultNavigation(index, seeds.Count, next =>
        {
            _predictor.ShowLibraryReceipt("");
            var source = sources is null ? null : sources[next] with { OpenedWith = "AdjacentUsingCurrentConfiguration" };
            _predictor.WithResultSource(source, () => _predictorController!.AnalyzeAdjacentSeed(seeds[next]));
            BindResultNavigation(seeds, next, sources);
        });
    }

    private void OpenSearchResult(SearchResultAction action)
    {
        // A live row already carries the same detached selection and receipt as
        // history. The live candidate is needed only if context capture failed.
        if (action.Result.Context is null && action.Live is not null) ShowUncapturedResult(action, action.Feedback);
        else OpenSavedSearchResult(action.Result, null, action.Draft ?? action.Live?.Start.Draft, action.Provenance, action.Feedback);
    }

    private void OpenSavedSearchResult(PersistedSearchResult result, SeedLibraryEntry? favorite,
        WorkbenchSearchDraft? source, SeedLibraryResultProvenance? provenance = null, SearchResultFeedback? feedback = null)
    {
        OpenRecordedPrediction(controller => controller.OpenSavedSearchResult(result, favorite, source, provenance),
            result.Context?.SearchEnvironment ?? source?.Environment, feedback);
    }

    private string UnavailableOpeningNotice() => JsonUiTextProvider.CreateUi13(_languageCode).Get("shell.library.opening_unavailable");
}
