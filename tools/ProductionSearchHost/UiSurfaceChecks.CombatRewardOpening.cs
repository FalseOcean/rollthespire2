using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Semantics;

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
        ((Button)shell.FindChild("FilterPro", true, false)).EmitSignal(Button.SignalName.Pressed);
        ((Button)frame.FindChild("SearchCategory_combat", true, false)).EmitSignal(Button.SignalName.Pressed);
        await AwaitPageReady(root, shell);
        CheckButton Scope() => (CheckButton)frame.FindChild("SettingsAnyCombatRewardOpening", true, false);
        var originalDraft = frame.CaptureDraft();
        var neutral = originalDraft with { Character = BaseGameModelKeys.Characters.Silent, Ascension = 0, UseFullUnlocks = true,
            Query = RolltheSpire2.Search.Semantics.SearchQuery.Empty with
        {
            OpeningRoute = null,
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [new ModelKey("CARD", "ACCURACY"), null, null])
        } };
        bool originalPreference = store.Preferences.AllowAnyCombatRewardOpening;
        Check(!originalPreference && !Scope().ButtonPressed, "new queries default to neutral openings");
        frame.RestoreDraft(neutral);
        Scope().ButtonPressed = true;
        var expanded = frame.CaptureDraft();
        Check(!SearchWorkspace.ReadFeaturePreferences(state).AllowAnyCombatRewardOpening &&
            expanded.Query.AllowAnyCombatRewardOpening, "opening choice belongs to this draft without changing global defaults");
        frame.RestoreDraft(neutral);
        Check(!frame.CaptureDraft().Query.AllowAnyCombatRewardOpening, "restoring an older neutral reward query preserves its scope");
        frame.RestoreDraft(expanded);
        Check(frame.CaptureDraft().Query.AllowAnyCombatRewardOpening, "restoring a saved any-opening query preserves its scope");
        const string seed = "4CP88N3L2A5P";
        var restoredNeutral = await frame.CheckSavedSeeds(neutral, "old-neutral-query", [seed], CancellationToken.None);
        var restoredAny = await frame.CheckSavedSeeds(expanded, "any-opening-query", [seed], CancellationToken.None);
        var neutralResult = restoredNeutral[seed];
        var anyResult = restoredAny[seed];
        GD.Print($"SAVED_REWARD_SCOPE neutral={neutralResult.EffectiveValidationDisposition}:{neutralResult.ValidationIssue} any={anyResult.EffectiveValidationDisposition}:{anyResult.ValidationIssue}");
        Check(neutralResult.EffectiveValidationDisposition == SearchDisposition.NoMatch && neutralResult.ValidationIssue == "AllOpeningsChangeCombatRewards" &&
            neutralResult.RewardOpenings is null && anyResult.EffectiveValidationDisposition == SearchDisposition.Match &&
            anyResult.RewardOpenings is [{ Relic: "RELIC:SILKEN_TRESS" }],
            "library history and favorite rechecks evaluate the saved scope on the same Silent A0 seed");
        ((Button)typeof(WorkspaceShell).GetField("_search", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.GetValue(shell)!).EmitSignal(Button.SignalName.Pressed);
        await AwaitPageReady(root, shell);
        var cards = new ModelKey?[] { new("CARD", "AGGRESSION"), new("CARD", "ANGER"), new("CARD", "ASHEN_STRIKE") };
        var request = neutral with { Character = BaseGameModelKeys.Characters.Ironclad, Ascension = 10,
            Environment = SeedSearchEnvironment.Compatible, Query = SearchQuery.Empty with {
                CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, cards),
                EventSequenceConstraints = new[] { "DENSE_VEGETATION", "TABLET_OF_TRUTH" }.Select(key =>
                    new EventSequenceSearchCondition(1, null, SearchSequenceRangeMode.FirstN, 3, new([new("EVENT", key)], [], []))).ToArray()
            } };
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        store.SetSkipExactValidation(false);
        // The fixture checks a specific first result. Use one worker to keep
        // another simultaneous match from completing first.
        store.SetWorkbenchSearchMode("CPU");
        store.Preferences.SearchWorkerBudget = 1;
        frame.RestoreDraft(request);
        var old = await frame.CheckSavedSeeds(request, "neutral-card-rewards", ["EC8WNJ8LY0QE"], CancellationToken.None);
        Check(old.Values.Single() is { EffectiveValidationDisposition: SearchDisposition.NoMatch,
                ValidationIssue: "AllOpeningsChangeCombatRewards", RewardOpenings: null },
            "the original unconfirmed seed has three perturbing openings and no recommended choice");
        // The screenshot search from EC8WNJ8LXW9P found this seed. Start one
        // earlier here so the same native regression also fits a CPU-only host.
        Check(store.TrySetPersistentOrigin("EC8WNJA8TQA7", out _, out _), "set the reward search origin");
        ((SpinBox)typeof(QueryWorkbenchFrame).GetField("_targetCount", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!.GetValue(frame)!).Value = 1;
        ((Button)frame.FindChild("StartSearch", true, false)).EmitSignal(Button.SignalName.Pressed);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (store.Runtime.Receiving || store.Runtime.CleanupCount > 0)
        {
            if (watch.Elapsed.TotalSeconds > 75) { store.Runtime.Cancel(); throw new TimeoutException("Neutral reward search"); }
            await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        var progress = store.Runtime.SessionProgress ?? throw new InvalidOperationException("No completed search");
        Check(progress is { MatchCount: 1, TargetCandidateCount: 1, State: SearchRunState.Completed },
            "the real workbench search stops on a confirmed result");
        var hit = store.DisplayResults.Single(r => !r.IsUnverified);
        Check(hit.Seed == "EC8WNJA8TQA8" && hit.RewardOpenings is [{ Player: null, Relic: "RELIC:GOLDEN_PEARL" }],
            "confirmed seed records its real solo opening");
        frame.ShowCurrentSessionResults();
        await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        var chinese = SearchResultValidationDisplay.RewardOpeningText(hit.RewardOpenings, JsonUiTextProvider.CreateUi13("zh"));
        var seedLabel = Descendants(frame).OfType<Label>().Single(label =>
            label.Name == "ResultSeed" && label.IsVisibleInTree() && label.Text == hit.Seed);
        var row = seedLabel.GetParent();
        var more = row.GetNode<Button>("ResultMore");
        var details = row.GetParent().GetNode<Control>("ResultDetails");
        Check(more.IsVisibleInTree() && !more.Disabled && !details.Visible, "confirmed row starts compact with reachable details");
        more.ButtonPressed = true;
        await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        var choice = Descendants(details).OfType<Label>().Single(label => label.Name == "CombatRewardMatch");
        Check(chinese == "涅奥选「金色珍珠」" && choice.IsVisibleInTree() && choice.Text.Split('\n').Contains(chinese),
            "expanding the confirmed seed reveals the Chinese game name and choice in its own row");
        more.ButtonPressed = false;
        Check(!choice.IsVisibleInTree(), "closing details hides the opening again");
        var pick = hit.RewardOpenings!.Single();
        Check(ModelKey.TryParseExact(pick.Relic, out var relic), "the displayed relic has a stable identity");
        var pinned = request with { Query = request.Query with { OpeningRoute = new(relic) } };
        var pinnedResult = (await frame.CheckSavedSeeds(pinned, "pinned-confirmation", [hit.Seed], CancellationToken.None))[hit.Seed];
        Check(!pinnedResult.IsUnverified && pinnedResult.RewardOpenings?.Single().Relic == pick.Relic,
            "selecting the displayed opening really satisfies the cards and events on this seed");
        var stored = new SearchWorkspace(state).RecentQueries.SelectMany(q => q.Results).Single(r => r.Seed == hit.Seed);
        var favorite = SeedLibraryResultProvenance.From(stored, stored.SourceAssociation);
        Check(SearchResultValidationDisplay.RewardOpeningText(favorite.RewardOpenings, JsonUiTextProvider.CreateUi13("zh")) == chinese,
            "reloaded history and favorite provenance retain the same opening");
        GD.Print($"NEUTRAL_REWARD_HIT seed={hit.Seed};choice={chinese};confirmed={progress.MatchCount};unverified={progress.UnverifiedCandidateCount};scanned={progress.ScannedCount};old={old.Values.Single().ValidationIssue}");
        frame.RestoreDraft(originalDraft);
        GD.Print("COMBAT_REWARD_OPENING_SETTINGS_PASS");
    }
}
