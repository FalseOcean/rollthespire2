using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckCombatRewardOpeningSettings(Node root, WorkspaceShell shell,
        SearchWorkspace store, QueryWorkbenchFrame frame, string state)
    {
        static void Check(bool ok, string cause)
        {
            if (!ok) throw new InvalidOperationException(cause);
        }
        shell.Open();
        await AwaitPageReady(root, shell);
        ((Button)typeof(WorkspaceShell).GetField("_settings", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.GetValue(shell)!).EmitSignal(Button.SignalName.Pressed);
        await AwaitPageReady(root, shell);
        ((Button)shell.FindChild("SettingsCategory2", true, false)).EmitSignal(Button.SignalName.Pressed);
        await AwaitPageReady(root, shell);
        var rewardScope = (CheckButton)shell.FindChild("SettingsAnyCombatRewardOpening", true, false);
        var originalDraft = frame.CaptureDraft();
        var neutral = originalDraft with { Character = BaseGameModelKeys.Characters.Silent, Ascension = 0, UseFullUnlocks = true,
            Query = RolltheSpire2.Search.Semantics.SearchQuery.Empty with
        {
            OpeningRoute = null,
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [new ModelKey("CARD", "ACCURACY"), null, null])
        } };
        bool originalPreference = store.Preferences.AllowAnyCombatRewardOpening;
        Check(!originalPreference && !rewardScope.ButtonPressed, "new settings default to neutral openings");
        frame.RestoreDraft(neutral);
        rewardScope.ButtonPressed = false;
        rewardScope.ButtonPressed = true;
        var expanded = frame.CaptureDraft();
        Check(new SearchWorkspace(state).Preferences.AllowAnyCombatRewardOpening, "reward opening preference survives reload");
        Check(store.Preferences.AllowAnyCombatRewardOpening && expanded.Query.AllowAnyCombatRewardOpening,
            "selecting any actual opening changes the current reward query");
        frame.RestoreDraft(neutral);
        Check(!frame.CaptureDraft().Query.AllowAnyCombatRewardOpening, "restoring an older neutral reward query preserves its scope");
        rewardScope.ButtonPressed = false;
        frame.RestoreDraft(expanded);
        Check(frame.CaptureDraft().Query.AllowAnyCombatRewardOpening, "restoring a saved any-opening query preserves its scope");
        const string seed = "4CP88N3L2A5P";
        var restoredNeutral = await frame.CheckSavedSeeds(neutral, "old-neutral-query", [seed], CancellationToken.None);
        var restoredAny = await frame.CheckSavedSeeds(expanded, "any-opening-query", [seed], CancellationToken.None);
        var neutralResult = restoredNeutral[seed];
        var anyResult = restoredAny[seed];
        GD.Print($"SAVED_REWARD_SCOPE neutral={neutralResult.EffectiveValidationDisposition}:{neutralResult.ValidationIssue} any={anyResult.EffectiveValidationDisposition}:{anyResult.ValidationIssue}");
        Check(neutralResult.EffectiveValidationDisposition == SearchDisposition.Unknown &&
            anyResult.EffectiveValidationDisposition == SearchDisposition.Match,
            "library history and favorite rechecks evaluate the saved scope on the same Silent A0 seed");
        rewardScope.ButtonPressed = originalPreference;
        frame.RestoreDraft(originalDraft);
        GD.Print("COMBAT_REWARD_OPENING_SETTINGS_PASS");
    }
}
