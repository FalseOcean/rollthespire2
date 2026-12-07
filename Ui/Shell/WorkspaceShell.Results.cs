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
        if (action.Live is null) { OpenSavedSearchResult(action.Result); return; }
        if (action.Draft is { Players.Count: > 0 }) ShowPartyResult(action);
        else ShowSingleResult(action);
    }

    private void OpenSavedSearchResult(PersistedSearchResult result) => OpenSavedSearchResult(result, null);

    private void OpenSavedSearchResult(PersistedSearchResult result, SeedLibraryEntry? favorite)
    {
        if (_predictor is null) CreatePredictor();
        _predictorController!.OpenSavedSearchResult(result, favorite);
        SelectTask(Workspace.Analysis);
        _predictor!.ShowLibraryReceipt(_predictorController.ReopenedWithoutHistoricalOpening ? HistoricalOpeningNotice() : "");
    }

    private string HistoricalOpeningNotice() => _languageCode == "zh"
        ? "旧记录的开局选择在当前规则下不可用。相关席位已显示当前开局选项。"
        : "The saved opening is unavailable under current rules. Showing current offers for the affected seats.";
}
