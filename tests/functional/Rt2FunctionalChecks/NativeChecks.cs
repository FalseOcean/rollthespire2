namespace RolltheSpire2.Tests.FastSearch;

// One scene tree and one mock profile per process. Do not batch native game
// initialisation or patch registrations from different scenarios.
public static class NativeChecks
{
    public static async Task<int> Run(string check) => check switch
    {
        "--next-room-victory" => NextRoomVictoryChecks.Run(),
        "--player-choices" => PlayerChoices.Run(),
        "--operation-potion-native" => OperationPotionNativeChecks.Run(),
        "--event-operation-authority" => EventOperationAuthorityChecks.Run(),
        "--crystal-seed-cards" => CrystalSeedCardChecks.Run(),
        "--crystal-native-pools" => CrystalNativePoolChecks.Run(),
        "--workbench-drafts" => await WorkbenchDraftChecks.RunAsync(),
        "--analysis-environment" => await AnalysisEnvironmentChecks.RunAsync(),
        "--dread-search" => await DreadSearchChecks.RunAsync(),
        "--paired-map-workbench" => await PairedMapWorkbenchChecks.RunAsync(),
        "--feedback-inputs-ui" => await FeedbackInputUiChecks.RunAsync(),
        "--feedback-play-ui" => await FeedbackPlayChecks.RunAsync(),
        "--feedback-result-ui" => await FeedbackResultUiChecks.RunAsync(),
        "--feedback-reopened-ui" => await FeedbackResultUiChecks.RunAsync(reopened: true),
        _ => throw new ArgumentException($"Unknown native case {check}. See BUILDING.md for active checks.")
    };
}
