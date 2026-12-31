using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private void ShowUncapturedResult(SearchResultAction action, SearchResultFeedback? feedback)
    {
        var live = action.Live!;
        var draft = action.Draft ?? live.Start.Draft;
        var result = action.Result;
        OpenRecordedPrediction(controller =>
        {
            controller.ClearSeedLibraryOverrides();
            if (draft.Players.Count == 0) controller.SetPartyDraft(null);
            var slot = controller.ImportUncapturedSearch(action, draft);
            if (draft.Players.Count > 0)
            {
                controller.SetPartyDraft(draft, result.Seed, result.IsUnverified ? null : result.Party, slot);
                return;
            }

            var pick = result.IsUnverified ? null : SeedLibraryContextCapture.SoloSelection(result.WitnessOpeningRouteId);
            _predictor!.SetPredictorContext(draft.Character, draft.Ascension, 1, 0, draft.AncientPremises,
                pick?.Route ?? "", pick?.ChoiceSlot, string.Empty, notify: false);
            _predictor.SetUnlockState(live.Candidate.Authority.AllCharacterCardPoolsUnlocked);
            _predictor.SetSeedText(result.Seed, commit: true);
            controller.AnalyzeCurrentDraft();
        }, draft.Environment, feedback);
    }
}
