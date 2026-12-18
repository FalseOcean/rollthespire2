using Godot;
using HarmonyLib;
using System.Text.Json;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class OpeningRewardPreviewChecks
{
    public static async Task<int> RunAsync()
    {
        const string version = "0.115.0", oyster = "000000000111", capsule = "000000000000";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("OpeningRewardPreview", version);
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Ordinary data missing");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
        store.SetDisplayRange(RecordDisplayPage.History, RecordDisplayRange.All);
        store.SetDisplayRange(RecordDisplayPage.Favorites, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        int checks = 0;
        void Check(bool success, string reason)
        {
            checks++;
            if (!success) throw new InvalidOperationException("OpeningRewardPreview: " + reason);
        }
        async Task Settle()
        {
            for (int frame = 0; frame < 8; frame++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Click(string name) => Named<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        void Navigate(string field) => Field<Button>(field).EmitSignal(BaseButton.SignalName.Pressed);
        async Task SelectLibraryRow(SeedLibraryCanvas.LibrarySection section, string id, bool returning = false)
        {
            Navigate("_seeds");
            var canvas = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            canvas.ShowSection(section);
            Button? Row() => canvas.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .FirstOrDefault(b => b.GetMeta("entry_id").AsString() == id);
            await Settle();
            for (int step = 0; step < 80 && !canvas.IsPresentationReady; step++) await Settle();
            var row = Row() ?? throw new InvalidOperationException("Library row missing " + id);
            if (returning) Check(row.GetMeta("selected").AsBool(), "return preserves selection in " + section);
            else row.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            for (int step = 0; step < 80 && !canvas.IsPresentationReady; step++) await Settle();
        }
        void Seat(int slot) => Named<OptionButton>("PredictorPlayer").EmitSignal(OptionButton.SignalName.ItemSelected, (long)slot);
        async Task Open(SearchResultAction row)
        {
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [row]);
            await Settle();
        }
        var roles = new[] { BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad };
        WorkbenchSearchDraft Party(SearchQuery condition) => new(roles[0], 0, SearchQuery.Empty with
        {
            Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty) { Conditions = condition }]
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId, Mode = WorldGameMode.Multiplayer,
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
            Players = roles.Select((role, slot) => new WorkbenchPlayerDraft(slot, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
        };
        static CombatPotionRewardSequenceSearchCondition Pots(int count, CombatPotionSlotRequirement drop, ModelKey? key = null) =>
            new(count, CombatRewardSequenceOrderMode.Ordered, Enumerable.Range(1, count)
                .Select(i => new CombatPotionRewardSlotSearchCondition(i == count ? drop : CombatPotionSlotRequirement.Neutral,
                    i == count ? key : null)).ToArray());
        static SearchQuery Sixth(string card, string? potion) => SearchQuery.Empty with
        {
            CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, new("CARD", card)]),
            CombatPotionRewards = potion is null ? Pots(6, CombatPotionSlotRequirement.NoDrop)
                : Pots(6, CombatPotionSlotRequirement.DropSpecific, new("POTION", potion))
        };
        (PreparedSearch Plan, SearchCandidate Hit) Evaluate(string seed, WorkbenchSearchDraft draft)
        {
            var compiled = draft.Compile(runtime, out _);
            var search = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1));
            var plan = search.Plan ?? throw new InvalidOperationException(search.Issue);
            var result = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed));
            return (plan, result.ToCandidate(plan, seed));
        }
        SearchResultAction Row(string seed, WorkbenchSearchDraft draft, bool unverified = false)
        {
            var (plan, hit) = Evaluate(seed, draft);
            Check(!hit.IsUnverified, seed + " Exact rejected " + hit.ValidationIssue);
            if (unverified) hit = hit with { Evaluation = SearchQueryEvaluation.Unknown("RewardPreview.Unverified"), Facts = null };
            var prepared = store.PrepareSearchStart(draft, plan, SeedLibraryContextCapture.ForSearch(draft, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(hit, plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            var row = store.ResultAction(store.DisplayResults.Single(r => r.Seed == seed));
            Check(row.Live is not null && row.Association is not null, "frozen search row with its source");
            return row;
        }
        try
        {
            var condition = Sixth("BODY_SLAM", "SWIFT_POTION") with { OpeningRoute = new(new("RELIC", "NUTRITIOUS_OYSTER")) };
            foreach (var goal in new[] { condition, condition with { CombatCardRewards = null }, condition with { CombatPotionRewards = null } })
            {
                var evidence = Evaluate(oyster, Party(goal)).Hit.MatchEvidence.Where(e => e.ConditionId == "normal-combat-reward");
                Check(evidence.Select(e => e.Ordinal).SequenceEqual([6]), "wildcards in battles 1–5 cannot witness battle 6");
            }
            var first = Row(oyster, Party(condition));
            var english = JsonUiTextProvider.CreateUi13("en");
            var chinese = JsonUiTextProvider.CreateUi13("zh");
            var playerHits = first.Result.RewardHits;
            Check(playerHits is [
                { Player: 2, Battle: 6, Position: 1, Group: 0, Entry: "BODY_SLAM", Kind: CombatRewardHitKind.Card },
                { Player: 2, Battle: 6, Entry: "SWIFT_POTION", Kind: CombatRewardHitKind.Potion }] &&
                first.Provenance?.RewardHits?.SequenceEqual(playerHits) == true,
                "P2 carries the joint Exact proof through the row and its source");
            string matched = SearchResultValidationDisplay.RewardText(first.Result, english);
            Check(matched.Contains("P2 · Battle 6 · Card 1 ") && matched.Contains(" + ") &&
                matched.Count(c => c == '\n') == 1 && SearchResultValidationDisplay.RewardText(first.Result, chinese)
                    .Contains("P2 · 第 6 战 · 第 1 张 "), "joint card and potion on one line in both languages " + matched);
            Console.WriteLine($"REWARD_RECEIPT seed={oyster} text={matched.Replace('\n', '|')}");
            var json = SeedLibraryStore.CreateJsonOptions();
            var restored = JsonSerializer.Deserialize<PersistedSearchResult>(JsonSerializer.Serialize(first.Result, json), json)!;
            Check(SearchResultValidationDisplay.RewardText(restored, english) == matched, "reload the original receipt");
            restored.RewardHits = null;
            var old = JsonSerializer.Serialize(restored, json);
            Check(!old.Contains("RewardHits") && !SearchResultValidationDisplay.RewardText(
                JsonSerializer.Deserialize<PersistedSearchResult>(old, json)!, english).Contains("Battle"),
                "legacy results retain only the original Neow pick");
            var compact = new JsonSerializerOptions(json) { WriteIndented = false };
            int withoutHits = JsonSerializer.SerializeToUtf8Bytes(restored, compact).Length;
            restored.RewardHits = playerHits;
            int delta = JsonSerializer.SerializeToUtf8Bytes(restored, compact).Length - withoutHits;
            Console.WriteLine($"REWARD_STORAGE entryBytes={System.Runtime.CompilerServices.Unsafe.SizeOf<CombatRewardHit>()} pairJsonBytes={delta}");
            Check(delta is > 0 and <= 200, "history carries the two hits without retaining the battle offers");
            var search = Field<QueryWorkbenchFrame>("_references");
            search.ShowCurrentSessionResults();
            await Settle();
            var hitRow = search.FindChildren("*", "Label", owned: false).Cast<Label>().Single(l => l.Name == "ResultSeed" && (l.Text == oyster || l.Text.StartsWith(oyster + " · "))).GetParent();
            Check(hitRow.GetParent().FindChild("CombatRewardMatch", owned: false) is null &&
                hitRow.GetParent().FindChild("ResultPickupOrder", owned: false) is null,
                "ordinary collapsed match does not repeat positions or a single relic");
            var more = hitRow.GetNode<Button>("ResultMore");
            Check(!hitRow.GetParent().GetNode<Control>("ResultDetails").Visible &&
                hitRow.GetNode<Label>("ResultSeed").Text == oyster, "confirmed rows omit repeated checks and secondary actions");
            more.ButtonPressed = true;
            await Settle();
            Check(hitRow.GetParent().GetNode<Label>("ResultDetails/CombatRewardMatch").Text == matched,
                "expanded row preserves the confirmed positions");
            var pair = (Button)hitRow.GetParent().FindChild("CopyResultExample", owned: false);
            Check(pair.IsVisibleInTree(), "secondary actions can be reached from the seed row");
            Check(pair.Size.X > pair.GetThemeFont("font").GetStringSize(pair.Text, fontSize: pair.GetThemeFontSize("font_size")).X &&
                pair.GetGlobalRect().End.X <= search.GetGlobalRect().End.X, "copy both seed and filters from a result row");
            var analyze = hitRow.GetChildren().OfType<Button>().Single(b => b.Text == JsonUiTextProvider.CreateUi13("en").Get("integration.analyze"));
            Check(analyze.IsVisibleInTree() && !analyze.Disabled, "fresh search row offers analysis");
            analyze.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var page = Field<AnalysisPage>("_predictor");
            var controller = Field<AnalysisPageController>("_predictorController");
            NormalCombatRewardRoutePredictionResult Route() =>
                page.LastFacts!.CombatRewards!.Routes.Single(r => r.RouteGroupId == page.PreferredRewardRouteGroupId);
            int Visible(string list = "OpeningBattleRewards") =>
                Named<GridContainer>(list).GetChildren().OfType<Control>().Count(c => c.IsVisibleInTree());
            string[] Labels(int ordinal) => ((HFlowContainer)Named<Control>($"Battle{ordinal}Outcome").FindChild("CardReward1", owned: false))
                .GetChildren().OfType<Control>().Select(c => c.GetChild<Label>(1).Text).ToArray();
            void CheckOyster(string entry)
            {
                Check(page.LastRequest is { PlayerSlotIndex: 1, CombatRewardProjectionRequest.BattleCount: 6 } &&
                    page.LastFacts!.CanonicalSeed == oyster && Visible() == 6, entry + " seat and requested range");
                var battle = Route().Battles[5];
                Check(Route().RepresentativeContinuation.Route.RootRelicKey.Entry == "NUTRITIOUS_OYSTER" &&
                    battle.Cards.Select(c => c.CardKey.Entry).SequenceEqual(["BODY_SLAM", "PERFECTED_STRIKE", "SETUP_STRIKE"]) &&
                    battle.Potion.PotionKey?.Entry == "SWIFT_POTION" && battle.Precision == PredictionPrecision.Partial,
                    entry + " sixth fight and conditional precision");
                var names = RuntimeGameContentNameResolver.Create("en");
                Check(Labels(6).SequenceEqual(battle.Cards.Select(c => names.Resolve(c.CardKey, GameContentKind.Card) +
                    (c.UpgradeState == NormalCombatCardUpgradeState.Upgraded ? "+" : ""))), entry + " visible card order");
                var goal = Named<Label>("Battle6Goals");
                Check(goal.IsVisibleInTree() && goal.Text.Contains(names.Resolve(battle.Cards[0].CardKey, GameContentKind.Card) + " → Card 1") &&
                    goal.Text.Contains(names.Resolve(battle.Potion.PotionKey!.Value, GameContentKind.Potion) + " → Met") &&
                    page.FindChild("Battle1Goals", owned: false) is null, entry + " sixth fight comparison · " + goal.Text);
                var scroll = Named<ScrollContainer>("PredictorMainScroll");
                var row = Named<Control>("Battle6Outcome");
                var assumptions = Named<Button>("RewardAssumptionsToggle");
                Check(assumptions.GetGlobalRect().Position.Y >= scroll.GetGlobalRect().Position.Y &&
                    assumptions.GetParent().GetChild<Label>(0).Text.Contains(names.Resolve(new("RELIC", "NUTRITIOUS_OYSTER"), GameContentKind.Relic)),
                    entry + " opening and premises remain visible " + assumptions.GetGlobalRect());
                Check(row.GetGlobalRect().End.Y <= scroll.GetGlobalRect().End.Y + 1 && row.GetGlobalRect().Position.Y >= scroll.GetGlobalRect().Position.Y &&
                    !scroll.GetHScrollBar().Visible, entry + " target visible without clipping " + row.GetGlobalRect() + " in " + scroll.GetGlobalRect());
            }
            CheckOyster("live");
            var rewardHint = Named<Control>("Hint_hint_analysis_rewards");
            Check(rewardHint.IsVisibleInTree(), "first use includes concise reward assumptions");
            rewardHint.GetNode<Button>("DismissHint").EmitSignal(BaseButton.SignalName.Pressed);
            Check(!rewardHint.Visible && store.ShowsHint("hint.analysis.map"), "reward hint is independent of map help");
            Click("RewardAssumptionsToggle");
            Check(Named<Control>("RewardAssumptionsText").IsVisibleInTree(), "full rules remain available after dismissal");
            Click("RewardAssumptionsToggle");
            Check(!rewardHint.Visible, "temporary reading does not restore a dismissed hint");
            store.ShowHints(false);
            Check(!Named<Control>("Hint_hint_analysis_map").Visible && Named<Label>("Battle6Goals").IsVisibleInTree(),
                "hiding tutorials keeps the actual reward comparison");
            store.ShowHints(true);
            Check(controller.CaptureSeedLibraryContext().SearchEnvironment == SeedSearchEnvironment.Ordinary &&
                page.FindChild("RewardSearchScope", owned: false) is null,
                "matching opening keeps provenance without repeating it below the opening");
            Navigate("_search");
            Check(search.IsVisibleInTree() && analyze.IsVisibleInTree(), "back to original result list");
            Navigate("_analysis");
            await Settle();
            CheckOyster("back to analysis");
            var immutable = page.LastFacts;
            Click("OpeningBattleRange");
            Check(Visible() == 3, "collapse to three");
            Click("OpeningBattleRange");
            Check(Visible() == 6 && ReferenceEquals(immutable, page.LastFacts), "reopen without observing again");
            Seat(0);
            Check(page.LastRequest!.PlayerSlotIndex == 0 && Visible() == 3 && Route().Battles.Count == 3 &&
                page.FindChild("Battle6Goals", owned: false) is null, "other seat retains default and has no borrowed goal");
            Seat(1);
            await Settle();
            CheckOyster("seat restored");
            CheckRewardAssignments(Route(), Check);
            var twin = new ModelKey("CARD", "TWIN_STRIKE");
            var repeat = condition with { CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Unordered,
                [twin, null, twin, null, null, null]) };
            var duplicate = SearchResultProjection.FromCandidate(Evaluate(oyster, Party(repeat)).Hit, "");
            Check(duplicate.RewardHits is [{ Player: 2, Battle: 2, Position: 2, Entry: "TWIN_STRIKE" },
                { Player: 2, Battle: 5, Position: 1, Entry: "TWIN_STRIKE" }, { Battle: 6, Entry: "SWIFT_POTION" }] &&
                Route().Battles[1].Cards[1].CardKey == twin && Route().Battles[4].Cards[0].CardKey == twin,
                "same card in two real fights");
            Console.WriteLine($"REWARD_REPEAT {oyster} " + SearchResultValidationDisplay.RewardText(duplicate, english).Replace('\n', '|'));
            var twoSeats = Party(condition);
            var p1 = SearchQuery.Empty with { CombatPotionRewards = Pots(1, CombatPotionSlotRequirement.NoDrop) };
            twoSeats = twoSeats with { Query = twoSeats.Query with { Players = [
                twoSeats.Query.Players[0] with { Conditions = p1 }, twoSeats.Query.Players[1]] } };
            var joint = Evaluate(oyster, twoSeats).Hit;
            var jointResult = SearchResultProjection.FromCandidate(joint, "");
            Check(jointResult.RewardOpenings is [{ Player: 1, Relic: "RELIC:GOLDEN_PEARL" }, { Player: 2, Relic: "RELIC:NUTRITIOUS_OYSTER" }] &&
                jointResult.RewardHits is [{ Player: 1, Battle: 1, Kind: CombatRewardHitKind.NoDrop }, { Player: 2, Battle: 6 },
                    { Player: 2, Battle: 6, Entry: "SWIFT_POTION" }], "one joint transaction across both seats");
            Console.WriteLine("REWARD_BOTH " + SearchResultValidationDisplay.RewardText(jointResult, english).Replace('\n', '|'));
            var wrongRoute = joint with { Evaluation = joint.Evaluation with { Evidence = joint.MatchEvidence.Select(e =>
                e.RewardHits is [{ Player: 2 }, ..] ? e with { RouteId = "choice.1.other" } : e).ToArray() } };
            Check(SearchResultProjection.FromCandidate(wrongRoute, "").RewardHits is [{ Player: 1 }], "another opening cannot lend a receipt to P2");
            var mixedSeats = joint with { Evaluation = joint.Evaluation with { Evidence = joint.MatchEvidence.Select(e =>
                e.RewardHits is [var card, { Player: 2 } potion] ? e with { RewardHits = [card, potion with { Player = 1 }] } : e).ToArray() } };
            Check(SearchResultProjection.FromCandidate(mixedSeats, "").RewardHits is [{ Player: 1, Kind: CombatRewardHitKind.NoDrop }],
                "a mixed card and potion allocation cannot lend one seat another seat's hit");
            var wrongOwner = joint with { Evaluation = joint.Evaluation with { Evidence = joint.MatchEvidence.Select(e =>
                e.RewardHits is [{ Player: 2 }, ..] ? e with { Code = "P1.NormalCombatRewardRouteMatched" } : e).ToArray() } };
            Check(SearchResultProjection.FromCandidate(wrongOwner, "").RewardHits is [{ Player: 1, Kind: CombatRewardHitKind.NoDrop }],
                "the enclosing transaction and the allocation must agree on their seat");

            var either = Sixth("SPITE", null) with { AllowAnyCombatRewardOpening = true };
            Check(Evaluate(capsule, Party(either with { AllowAnyCombatRewardOpening = false })).Hit.ValidationDisposition == SearchDisposition.NoMatch,
                "neutral opening cannot realize the same sixth reward");
            var unknown = Row(capsule, Party(either), unverified: true);
            var second = Row(capsule, Party(either));
            Check(unknown.Result.RewardHits is null && unknown.Provenance?.RewardHits is null &&
                SearchResultValidationDisplay.RewardText(unknown.Result, english) == "", "no observations for an unverified row");
            var secondText = SearchResultValidationDisplay.RewardText(second.Result, english);
            Check(second.Result.RewardOpenings is [{ Player: 2, Relic: "RELIC:LARGE_CAPSULE" }] &&
                second.Result.RewardHits is [{ Player: 2, Battle: 6, Position: 3, Entry: "SPITE" },
                    { Player: 2, Battle: 6, Kind: CombatRewardHitKind.NoDrop }] &&
                secondText.Contains("Card 3 ") && secondText.Contains("+ No potion") &&
                JsonSerializer.Deserialize<SeedLibraryResultProvenance>(JsonSerializer.Serialize(second.Provenance, json), json)!
                    .RewardHits!.SequenceEqual(second.Result.RewardHits), "Capsule branch and absence survive strict favorite JSON " + secondText);
            Console.WriteLine($"REWARD_RECEIPT seed={capsule} text={secondText.Replace('\n', '|')}");
            await Open(second);
            Check(Route().RepresentativeContinuation.Route.RootRelicKey.Entry == "LARGE_CAPSULE" &&
                Route().Battles[5].Cards.Select(c => c.CardKey.Entry).SequenceEqual(["DRUM_OF_BATTLE", "PILLAGE", "SPITE"]) &&
                !Route().Battles[5].Potion.Generated, "actual eligible Capsule witness, not the first offer");
            Check(Named<Label>("Battle6Goals").Text.Contains("→ Card 3") && Named<Label>("Battle6Goals").Text.Contains("No potion → Met"),
                "same opening shows the third card and absence of a potion");
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("zh"), RuntimeGameContentNameResolver.Create("zh"));
            Check(Named<Label>("Battle6Goals").Text.Contains("第 3 张") && Named<Label>("Battle6Goals").Text.Contains("不掉落药水 → 符合"),
                "relocalize the comparison without losing the chosen opening");
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), RuntimeGameContentNameResolver.Create("en"));
            Check(!Named<Control>("Hint_hint_analysis_rewards").Visible,
                "dismissal survives seed and language changes");
            store.ShowHints(true, restore: true);
            Check(Named<Control>("Hint_hint_analysis_rewards").Visible, "restore on the current seed");
            var strip = (NeowChoiceStrip)AccessTools.Field(typeof(AnalysisPage), "_neowChoiceStrip").GetValue(page)!;
            strip.GetChild(0).GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed);
            Check(Route().Battles[5].Potion.PotionKey?.Entry == "BEETLE_JUICE" && Visible() == 6, "new opening changes the sixth reward");
            Check(Named<Label>("Battle6Goals").Text.Contains("No potion → Not met") &&
                Named<Label>("RewardSearchScope").Text.Contains("Original opening"), "compare the new roll against the original choice");
            await Open(second with { Draft = null });
            Check(Route().RepresentativeContinuation.Route.RootRelicKey.Entry == "LARGE_CAPSULE",
                "live start retains the frozen party even if the displayed draft is absent");
            await Open(unknown);
            // Capsule happens to be both the curse preview and a match on this seed.
            // It must remain an automatic preview, without an inherited witness.
            Check(Route().RepresentativeContinuation.Route.RootRelicKey.Entry == "LARGE_CAPSULE" && Visible() == 6 &&
                Named<Label>("RewardSearchScope").Text.Contains("unverified") && unknown.Result.IsUnverified &&
                controller.CaptureSeedLibraryContext().Players[1].Selection?.Explicit != true &&
                Named<Label>("Battle6Goals").Text.Contains("No potion → Met") &&
                !Named<Label>("RewardSearchScope").Text.Contains("Original opening") &&
                controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext()).Provenance?.ValidationDisposition == SearchDisposition.Unknown,
                "an unverified result does not inherit a witness or become confirmed " + Named<Label>("RewardSearchScope").Text);
            await Open(first with { Live = null });
            CheckOyster("retained history action");
            var library = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            var bookmark = library.Save(first.Result.Seed, first.Context!, "", association: first.Association,
                resultProvenance: first.Provenance, queryIntent: first.Draft);
            Check(new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []).GetAll()
                .Single(e => e.Id == bookmark.Id).ResultProvenance!.RewardHits!.SequenceEqual(playerHits!),
                "actual favorite file carries the same player and positions");
            await SelectLibraryRow(SeedLibraryCanvas.LibrarySection.History, first.HistoryId);
            var mark = Named<Label>("HistorySeedStatus" + oyster);
            for (int step = 0; step < 80 && mark.Text.Contains("Checking"); step++) await Settle();
            Check(mark.Text == "Matches now" && !mark.Visible, "history hides a successful recheck " + mark.Text);
            var historyRow = Named<HBoxContainer>("HistoryResultRow" + oyster);
            Check(historyRow.GetChildren().OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == oyster) &&
                !Named<SeedLibraryCanvas>("SeedLibraryCanvas").FindChildren("*", "Label", owned: false).Cast<Label>()
                    .Any(l => l.IsVisibleInTree() && l.Text == matched), "history shows the seed and leaves reward details to Analysis");
            Click("AnalyzeHistorySeed" + oyster);
            await Settle();
            CheckOyster("library history");
            await SelectLibraryRow(SeedLibraryCanvas.LibrarySection.History, first.HistoryId, returning: true);
            Check(Named<HBoxContainer>("HistoryResultRow" + oyster).IsVisibleInTree(), "returned history row remains available");
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == first.HistoryId);
            await SelectLibraryRow(SeedLibraryCanvas.LibrarySection.Favorites, bookmark.Id);
            Click("PredictFavorite");
            await Settle();
            CheckOyster("saved favorite after history removal");
            await SelectLibraryRow(SeedLibraryCanvas.LibrarySection.Favorites, bookmark.Id, returning: true);
            Check(Named<Button>("PredictFavorite").IsVisibleInTree(), "returned favorite remains available");
            Click("PredictFavorite");
            await Settle();
            CheckOyster("reopened favorite");
            controller.OpenSavedSearchResult(new() { Seed = oyster, Context = first.Context, ValidationDisposition = SearchDisposition.NoMatch },
                source: first.Draft);
            Check(Named<Label>("RewardSearchScope").Text.Contains("no longer meets"), "a known mismatch is distinguished from an unknown");
            controller.OpenPredictionContext(oyster, first.Context! with { SelectedSlot = 1 });
            Check(Visible() == 3 && Route().Battles.Count == 3, "unassociated selection does not precompute battles 4–6");
            string[] prefix = Enumerable.Range(1, 3).SelectMany(Labels).ToArray();
            var request = page.LastRequest;
            Click("OpeningBattleRange");
            await Settle();
            Check(Visible() == 6 && prefix.SequenceEqual(Enumerable.Range(1, 3).SelectMany(Labels)) &&
                Labels(6).Length == 3 && ReferenceEquals(request, page.LastRequest), "manual extension retains seat, prefix and request");
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("zh"), RuntimeGameContentNameResolver.Create("zh"));
            Check(Visible() == 6 && Named<Button>("OpeningBattleRange").Text == "只看前 3 战", "locale switch retains expanded rows");
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), RuntimeGameContentNameResolver.Create("en"));
            controller.AnalyzeAdjacentSeed("000000000112");
            Check(Visible() == 3 && page.LastFacts!.CanonicalSeed == "000000000112" && page.FindChild("RewardSearchScope", owned: false) is null,
                "adjacent seed does not retain source evidence");
            page.SetSeedText(oyster, commit: true);
            controller.AnalyzeCurrentDraft();
            Check(Visible() == 3 && Route().Battles.Count == 3, "typing a previous hit uses the normal preview");
            Click("OpeningBattleRange");
            Check(Visible() == 6 && Labels(6).Length == 3, "typed seed expands without history");

            var solo = new WorkbenchSearchDraft(roles[0], 0, SearchQuery.Empty, AncientOptionConditionProfile.BroadDefault)
                { UseFullUnlocks = true };
            var overviewDraft = solo with { Character = roles[1], Ascension = 10 };
            float[] Positions() => new[] { "BattleRewardSection", "UnknownSequenceCard", "EventSection", "CombatDetails" }
                .Select(name => Named<Control>(name).GlobalPosition.Y).ToArray();
            await Open(Row("00000000826V", overviewDraft));
            Click("NeowOption2");
            await Settle();
            HFlowContainer Reward(int battle, int group) =>
                (HFlowContainer)Named<Control>($"Battle{battle}Outcome").FindChild($"CardReward{group}", owned: false);
            Check(Reward(2, 1).GetChildCount() == 3 && Reward(2, 2).GetChildCount() == 3 &&
                Reward(2, 2).GlobalPosition.Y >= Reward(2, 1).GetGlobalRect().End.Y &&
                Reward(2, 2).GetChild<Control>(1).GetChild<Label>(1).Text.Contains("Feed"),
                "826V keeps Feed in the second of two separate groups");
            // A card title can be identical to its internal entry. Only trust it
            // when backed by the game's actual localized title.
            var namesForCards = RuntimeGameContentNameResolver.Create("en");
            Check(new[] { "TURBO", "FTL" }.All(id =>
                    namesForCards.Resolve(new("CARD", id), GameContentKind.Card) == id) &&
                namesForCards.Resolve(new("CARD", "RT2_MISSING_TITLE"), GameContentKind.Card) == "CARD:RT2_MISSING_TITLE" &&
                !GameContentNameResolutionPolicy.IsUsefulRuntimeName("TURBO", new("CARD", "TURBO")),
                "real capitalized titles are kept while unverified tokens and missing names still fall back");
            void CheckCoffer(Control owner)
            {
                var effectSource = (Control)owner.FindChild("EffectSource", owned: false);
                var potion = (Control)owner.FindChild("OpeningRewardPotion", owned: false);
                var cards = owner.FindChildren("*", "HFlowContainer", owned: false).OfType<HFlowContainer>().Single();
                Check(effectSource.FindChildren("*", "Label", owned: false).OfType<Label>().Any(l => l.Text == (owner.Name == "OpeningRelicResult" ? "Offers" : "Lost Coffer")) &&
                    cards.GetChildCount() == 3 && cards.GetGlobalRect().End.X <= potion.GlobalPosition.X &&
                    potion.GetGlobalRect().Intersects(new Rect2(potion.GlobalPosition.X, cards.GlobalPosition.Y, 1, cards.Size.Y)),
                    "Coffer shows source, three cards and the separate potion together");
            }
            await Open(Row("YDNNU41ZX454", overviewDraft));
            Check(Named<Control>("OpeningPredictionDetails").FindChildren("*", "Label", owned: false)
                    .OfType<Label>().Any(l => l.Text == "TURBO") &&
                page.FindChild("OpeningRelicResult", owned: false) is null,
                "Bones starts at its contained relics and shows the game's TURBO title");
            Click("NeowOption1");
            await Settle();
            CheckCoffer(Named<Control>("OpeningRelicResult"));
            await Open(Row("000000000023", overviewDraft));
            CheckCoffer(Named<Control>("BonesPickup2"));
            Check(page.FindChild("BonesPickup1", owned: false) is null, "the fixed companion needs no row");

            await Open(Row("YDNNU41EA20C", overviewDraft));
            Check(Reward(2, 1).GetChildCount() == 4 && Reward(2, 2).GetChildCount() == 3 &&
                Reward(2, 2).GlobalPosition.Y >= Reward(2, 1).GetGlobalRect().End.Y &&
                Reward(2, 1).GetChildren().OfType<Control>().All(c => !c.GetChild<Label>(1).ClipText),
                "Candy and Prayer Wheel preserve four plus three complete names");
            await Open(Row("000000000068", overviewDraft));
            Check(Named<Control>("BonesFinalCurse").IsVisibleInTree() &&
                !Named<Control>("OpeningPredictionDetails").IsVisibleInTree() &&
                Named<Control>("NeowOption3").FindChild("Disclosure", owned: false) is null,
                "fixed Scissors and Pearl keep their icons and curse without a blank disclosure");
            await Open(Row("000000000012", overviewDraft));
            Check(Named<Control>("BonesPickup1").IsVisibleInTree() && page.FindChild("BonesPickup2", owned: false) is null,
                "Tablet offers remain without a row for Cursed Pearl");
            await Open(Row("000000000066", overviewDraft));
            var positions = Positions();
            var tileHeight = Named<Control>("NeowOption3").Size.Y;
            var shortRow = Reward(1, 1);
            Check(shortRow.GetChild<Control>(0).Position.X > 0 &&
                shortRow.GetChild<Control>(2).GetRect().End.X > shortRow.Size.X * .75f,
                "short cards share the available space without crowding the left edge");
            Check(!Named<ScrollContainer>("PredictorMainScroll").GetVScrollBar().Visible,
                "two Bones pickups with Scroll Boxes fit without a tiny scroll range");
            Check(Named<Control>("NeowOption3").IsAncestorOf(Named<Control>("BonesIdentity")) &&
                Named<Control>("NeowOption3").IsAncestorOf(Named<Control>("BonesFinalCurse")) &&
                Named<Control>("BonesPickup2").IsAncestorOf(Named<Button>("PickFirst_SCROLL_BOXES")),
                "the tile owns the identities and curse, the pickup row owns order selection");
            Click("NeowOption3");
            await Settle();
            Check(tileHeight <= 76 && Named<Control>("NeowOption3").Size.Y == tileHeight &&
                Positions()[0] < positions[0] && Named<Control>("BonesFinalCurse").IsVisibleInTree(),
                "folding removes the result rows without inflating Neow choices");
            // One seed, two different reasons to inspect it. A requested transform
            // wins over the random curse, including a previously saved result.
            var leafRequest = solo with { Character = roles[1], Ascension = 10, Query = SearchQuery.Empty with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.NewLeaf),
                StructuredOpeningEffects = [new(BaseGameModelKeys.Relics.NewLeaf,
                    NeowStructuredConditionKind.ExactSingle, NeowStructuredEffectScope.TransformResults,
                    NeowStructuredOutputKind.Card, [new("CARD", "BULLY")])]
            } };
            var leafRow = Row("000000001VBA", leafRequest);
            await Open(leafRow);
            void CheckLeaf(string source)
            {
                Check(page.PreferredOpeningChoiceSlotIndex == 1 && Named<Control>("OpeningPredictionDetails").IsVisibleInTree() &&
                    Named<Control>("BonesFinalCurse").IsVisibleInTree() &&
                    Named<Control>("OpeningPredictionDetails").FindChildren("*", "Label", owned: false).OfType<Label>()
                        .Any(label => label.Text.Contains("Bully")), source + " selects New Leaf over Bones");
            }
            CheckLeaf("search");
            Click("NeowOption3");
            Check(page.PreferredOpeningChoiceSlotIndex == 3 && Named<Control>("BonesFinalCurse").IsVisibleInTree(), "manual Bones overrides the search");
            string previewRoute = page.PreferredOpeningRouteId;
            Click("NeowOption3");
            Check(!Named<Control>("OpeningPredictionDetails").IsVisibleInTree() && page.PreferredOpeningRouteId == previewRoute,
                "folding keeps the active opening");
            await Open(leafRow with { Live = null });
            CheckLeaf("history");

            var reverseBones = Row("000000000066", solo with { Character = roles[1], Ascension = 10,
                Query = SearchQuery.Empty with
                {
                    OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
                    OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones,
                        [BaseGameModelKeys.Relics.ScrollBoxes, BaseGameModelKeys.Relics.LeadPaperweight], BonesRouteOrderMode.ExactOrder)
                } });
            await Open(reverseBones);
            var boxes = RuntimeGameContentNameResolver.Create("en").Resolve(BaseGameModelKeys.Relics.ScrollBoxes, GameContentKind.Relic);
            bool BoxesFirst() => Named<Control>("BonesPickup1").FindChildren("*", "Label", owned: false)
                .OfType<Label>().Any(label => label.Text == boxes);
            Check(Named<Control>("PickFirst_SCROLL_BOXES").IsVisibleInTree() && BoxesFirst(),
                "requested reverse pickup precedes the default");
            var requestedOrder = page.PreferredOpeningRouteId;
            var beforeSwap = Positions();
            Click("PickFirst_LEAD_PAPERWEIGHT");
            await Settle();
            Check(!BoxesFirst() && page.PreferredOpeningRouteId != requestedOrder && Positions().SequenceEqual(beforeSwap),
                "changing the first pickup changes the route without shifting the reward and event sections");
            await Open(reverseBones with { Live = null });
            Check(BoxesFirst() && page.PreferredOpeningRouteId == requestedOrder, "history restores both pickups in order");

            var empty = new CombatCardRewardSequenceSearchCondition(6, CombatRewardSequenceOrderMode.Ordered, new ModelKey?[6]);
            Check(AnalysisSearchTargets.From(oyster, solo with { Query = SearchQuery.Empty with { CombatCardRewards = empty } },
                SearchDisposition.Match) is null, "blank archived slots do not extend a prediction");
            var collection = solo with { Query = SearchQuery.Empty with { AllowAnyCombatRewardOpening = true,
                CombatCardRewards = empty, CombatCardExclusion = new(4, [new("CARD", "BODY_SLAM")]) } };
            var excluded = Row(oyster, collection);
            Check(excluded.Result.RewardHits is null, "a blacklist has no offered card to point to");
            await Open(excluded);
            Check(Visible() == 4 && Route().Battles.Count == 4, "four-fight collection ignores an empty six-slot picker");
            Check(Named<Label>("Battle4Goals").Text.Contains("Blacklist") && Named<Label>("Battle4Goals").Text.Contains("→ Met") &&
                page.FindChild("Battle6Goals", owned: false) is null, "compare the actual collection window");
            var initial = Route().Battles;
            var requested = new ModelKey?[] { initial[3].Cards[1].CardKey, null, initial[0].Cards[0].CardKey, null };
            var members = initial.SelectMany(b => b.Cards).Select(c => c.CardKey).Distinct().ToArray();
            var grouped = solo with { Query = SearchQuery.Empty with
            {
                AllowAnyCombatRewardOpening = true,
                CombatCardRewards = new(4, CombatRewardSequenceOrderMode.Unordered, requested),
                CombatCardExclusion = new(4, members) { Mode = CombatCardCollectionMode.AnyOffered }
            } };
            var groupedRow = Row(oyster, grouped);
            Console.WriteLine("REWARD_UNORDERED " + SearchResultValidationDisplay.RewardText(groupedRow.Result, english).Replace('\n', '|'));
            await Open(groupedRow);
            Check(groupedRow.Result.RewardHits is { Length: > 0 } selected &&
                selected.Select(h => h.Battle).Distinct().Count() >= 2 &&
                selected.Any(h => h.Entry == initial[0].Cards[0].CardKey.Entry && h.Battle == 1 && h.Position == 1) &&
                selected.Distinct().Count() == selected.Length &&
                selected.All(h => h.Player == 0 && Route().Battles[h.Battle - 1].Cards[h.Position - 1].CardKey.Entry == h.Entry),
                "the selected opening supplies the unordered receipt and overlapping collection target");
            var groupedText = Named<Label>("Battle4Goals").Text;
            Check(groupedText.Contains("Separate battles") && groupedText.Contains("Battle 1") &&
                groupedText.Contains("Offer at least one") && groupedText.Contains("→ Met") &&
                !Named<Label>("RewardCollectionNames").IsVisibleInTree(), "unordered witnesses and decisive offer · " + groupedText);
            Click("RewardCollectionToggle");
            Check(Named<Label>("RewardCollectionNames").IsVisibleInTree() &&
                Named<Label>("RewardCollectionNames").Text.Split(" / ").Length == members.Length,
                "the complete original collection can be inspected without changing the query");
            foreach (var config in new CustomRunSearchConfig?[] { null, new("Standard", [new("VINTAGE")]),
                new("Standard", [new("CHARACTER_CARDS", "DEFECT")]),
                new("Standard", [new("DRAFT"), new("CHARACTER_CARDS", "DEFECT")]) })
            {
                bool party = config?.Has("CHARACTER_CARDS") == true && !config.Has("DRAFT");
                int horizon = config is null ? 5 : 6;
                WorkbenchSearchDraft Draft(CombatPotionSlotRequirement drop)
                {
                    var rewards = SearchQuery.Empty with { AllowAnyCombatRewardOpening = config is null, CombatPotionRewards = Pots(horizon, drop) };
                    var source = party ? Party(rewards) with { Environment = SeedSearchEnvironment.Compatible } : solo with { Query = rewards };
                    return source with { Query = source.Query with { CustomRun = config } };
                }
                var draft = Draft(CombatPotionSlotRequirement.DropAny);
                if (Evaluate(oyster, draft).Hit.ValidationDisposition == SearchDisposition.NoMatch)
                    draft = Draft(CombatPotionSlotRequirement.NoDrop);
                if (config?.Has("VINTAGE") == true)
                {
                    var relic = Evaluate(oyster, draft).Hit.MatchEvidence.Single(e => e.Code == "CustomRun.CombatReward" && e.Ordinal == 6)
                        .OrderedOptionKeys!.Single(k => k.Category == "RELIC");
                    draft = draft with { Query = draft.Query with { CombatPotionRewards = null,
                        CombatRelicRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, relic]) } };
                }
                var row = Row(oyster, draft);
                Check(row.Result.RewardHits is [{ } observation] && observation.Battle == horizon &&
                    observation.Player == (party ? 2 : 0) && (config == null || row.Result.RewardOpenings is null) &&
                    SearchResultValidationDisplay.RewardText(row.Result, english).Contains("Battle " + horizon),
                    "custom and ordinary reward receipts retain the actual seat without inventing Neow");
                if (config?.Has("DRAFT") == true)
                {
                    var customCard = draft with { Query = draft.Query with { CombatCardRewards = new(6,
                        CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, new("CARD", "DEADLY_POISON")]) } };
                    var customHit = SearchResultProjection.FromCandidate(Evaluate(oyster, customCard).Hit, "");
                    Check(customHit.RewardOpenings is null && customHit.RewardHits is [
                        { Battle: 6, Entry: "DEADLY_POISON", Position: 3 }, { Battle: 6, Kind: CombatRewardHitKind.NoDrop }],
                        "custom draft uses its own generated positions");
                }
                await Open(row);
                Check(page.LastRequest?.AncientOptionConditions.DarvAllowPandorasBoxRelicSet == (config?.Has("DRAFT") != true),
                    "analysis follows deck replacement, not custom mode");
                if (config is null)
                {
                    Check(Visible() == 5 && Route().Battles.Count == 5, "solo potion-only window");
                    Click("OpeningBattleRange");
                    Check(Visible() == 6 && Labels(6).Length == 3, "five can extend to six");
                    continue;
                }
                Check(page.LastRequest?.PlayerSlotIndex == (party ? 1 : 0) && Visible("CustomBattleRewards") == 6 &&
                    page.FindChild("OpeningBattleRewards", owned: false) is null,
                    "custom setup does not reuse an ordinary Neow branch");
                var sixth = row.Live!.Candidate.MatchEvidence.Single(e => e.Code == "CustomRun.CombatReward" && e.Ordinal == 6);
                var labels = Named<Control>("Battle6Outcome").FindChildren("*", "Label", owned: false).OfType<Label>().Select(l => l.Text).ToArray();
                var names = RuntimeGameContentNameResolver.Create("en");
                var expected = sixth.OrderedOptionKeys!.Where(k => k.Category is "CARD" or "RELIC").ToArray();
                var goal = Named<Label>("Battle6Goals").Text;
                Check(goal.Contains("→ Met") && (!config.Has("VINTAGE") || goal.Contains(names.Resolve(expected.Single(), GameContentKind.Relic))),
                    "comparison uses the actual custom potion gate or replacement relic · " + goal);
                Check(expected.Length == (config.Has("VINTAGE") ? 1 : 3) && expected.All(k => labels.Any(label =>
                    label.TrimEnd('+') == names.Resolve(k, k.Category == "CARD" ? GameContentKind.Card : GameContentKind.Relic))),
                    "custom rewards follow the actual opening and replacement rule");
            }
            var top = new ModelKey("RELIC", "UNCEASING_TOP");
            var relicDraft = Party(SearchQuery.Empty with { MerchantRelicConditions = [new(1, 1, top)] });
            var shopRow = Row(oyster, relicDraft);
            void CheckShop(string step, string node, ModelKey key, GameContentKind kind)
            {
                var note = Named<Label>(node);
                Check(page.LastRequest?.PlayerSlotIndex == 1 && note.IsVisibleInTree() &&
                    note.Text.StartsWith(english.Get("settings.search_environment.ordinary") + " · " +
                        english.Get("predictor.shop_search.request") + "\n", StringComparison.Ordinal) &&
                    note.Text.Contains(RuntimeGameContentNameResolver.Create("en").Resolve(key, kind)) &&
                    note.Text.Contains("→ Shop 1"), step + ": " + note.Text);
            }
            await Open(shopRow);
            CheckShop("party result", "ShopSearchScope", top, GameContentKind.Relic);
            Seat(0);
            await Settle();
            Check(page.FindChild("ShopSearchScope", owned: false) is null, "no other seat inherits the target");
            await Open(shopRow with { Live = null });
            CheckShop("retained history", "ShopSearchScope", top, GameContentKind.Relic);
            var canvas = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            var activeLibrary = (SeedLibraryStore)AccessTools.Field(typeof(SeedLibraryCanvas), "_store").GetValue(canvas)!;
            var shopFavorite = activeLibrary.Save(oyster, shopRow.Context!, "", association: shopRow.Association,
                resultProvenance: shopRow.Provenance, queryIntent: shopRow.Draft);
            canvas.RefreshEntries();
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == shopRow.HistoryId);
            await SelectLibraryRow(SeedLibraryCanvas.LibrarySection.Favorites, shopFavorite.Id);
            Click("PredictFavorite");
            await Settle();
            CheckShop("favorite without history", "ShopSearchScope", top, GameContentKind.Relic);
            controller.OpenSavedSearchResult(new() { Seed = oyster, Context = shopRow.Context, ValidationDisposition = SearchDisposition.NoMatch },
                source: Party(SearchQuery.Empty with { MerchantRelicConditions = [new(1, 1, new("RELIC", "STRIKE_DUMMY"))] }));
            await Settle();
            var wrongWindow = Named<Label>("ShopSearchScope").Text;
            Check(wrongWindow.Contains("conditions unmet") && wrongWindow.Contains("not met in range"),
                "a second-shop offer cannot satisfy a first-shop request: " + wrongWindow);
            controller.OpenPredictionContext(capsule, shopRow.Context! with { SelectedSlot = 1 });
            await Settle();
            Check(page.FindChild("ShopSearchScope", owned: false) is null, "unassociated analysis clears the old target");

            var potionKey = new ModelKey("POTION", "DEXTERITY_POTION");
            var potionDraft = Party(SearchQuery.Empty with { MerchantPotionConditions = [new(1, 1, potionKey)] });
            potionDraft = potionDraft with { Character = roles[1],
                Players = potionDraft.Players.Select((p, i) => p with { Character = roles[1 - i] }).ToArray() };
            await Open(Row("000000000001", potionDraft));
            CheckShop("potion-only result", "ShopSearchScope", potionKey, GameContentKind.Potion);
            var repeated = ShopSearchGoals.From(SearchQuery.Empty with { RelicShopSequenceConditions =
                [new(3, CombatRewardSequenceOrderMode.Unordered, [top, null, top])] },
                SeedSearchEnvironment.Compatible, SearchDisposition.Unknown)!.Goals.Single();
            Check(repeated.Copies == 2 && repeated.Compare((_, i) => i == 1 ? true : i == 2 ? null : false).Pending &&
                !repeated.Compare((_, i) => i == 2 ? null : false).Pending &&
                repeated.Compare((_, i) => i == 2 ? null : true).Found.SequenceEqual([1, 3]),
                "unordered slots require distinct copies and respect missing observations");
            static SearchQuery Darv(int act, string relic, string targets, string? battle = null, bool remainingRare = false)
            {
                var cards = targets.Split(' ').Select(id => new ModelKey("CARD", id)).ToArray();
                var predicate = remainingRare ? TransformationAggregatePredicate.ContainsMultisetAndRemainingRare :
                    TransformationAggregatePredicate.ContainsMultiset;
                bool box = relic == "PANDORAS_BOX";
                return SearchQuery.Empty with
                {
                    AncientBranches = [new(act, new("EVENT", "DARV"), [new("RELIC", relic)], [])],
                    TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any, false,
                        false, false, predicate, 0, cards)
                    {
                        AncientSource = box ? TransformationAncientSource.PandorasBox : TransformationAncientSource.Astrolabe,
                        AncientAct = act, PandoraAutomaticCount = box ? 9 : 0,
                        ResultRequirements = [new(["A." + relic], predicate, 0, cards)]
                    },
                    CombatCardRewards = battle is null ? null : new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", battle)]),
                    AllowAnyCombatRewardOpening = battle is not null
                };
            }
            var gameNames = RuntimeGameContentNameResolver.Create("en");
            string CardName(string id) => gameNames.Resolve(new("CARD", id), GameContentKind.Card);
            string CurrentOffers() => Named<Label>("AncientOfferSearchScope").Text;
            var glass = new ModelKey("RELIC", "SEA_GLASS");
            var regent = new ModelKey("CHARACTER", "REGENT");
            var orobas = new ModelKey("EVENT", "OROBAS");
            var glassQuery = SearchQuery.Empty with { AncientBranches = [new(2, orobas, [glass], [regent])] };
            var glassRow = Row("000000000032", Party(glassQuery));
            await Open(glassRow with { Live = null });
            Check(page.LastRequest?.PlayerSlotIndex == 1 && CurrentOffers().Contains("Sea Glass") &&
                CurrentOffers().Contains("Regent") && CurrentOffers().EndsWith("→ Met"),
                "the saved second seat asked for Orobas and its own Sea Glass target");
            var glassLabel = Named<Control>("AncientIdentity_SEA_GLASS");
            var glassTarget = Named<Control>("AncientTarget");
            Check(glassLabel is not Button && glassLabel.GetParent() == glassTarget.GetParent() &&
                glassLabel.GetGlobalRect().End.X <= glassTarget.GlobalPosition.X,
                "Sea Glass is read-only with the target on the same line");
            Click("AncientConditionsToggle");
            await Settle();
            Check(Named<CheckButton>("AncientPremiseARCHAIC_TOOTH").ButtonPressed &&
                page.FindChild("AncientPremiseTOUCH_OF_OROBAS", owned: false) is null,
                "vanilla Orobas only asks about the removable card");
            var touch = new ModelKey("RELIC", "TOUCH_OF_OROBAS");
            var defaults = AncientOptionConditionProfile.BroadDefault;
            Check(defaults.ShowArrivalOption(touch, false) && !defaults.ShowArrivalOption(touch, true) &&
                defaults.WithOptionEligibility(touch, false).ShowArrivalOption(touch, true),
                "modded and previously disabled starter relic assumptions remain editable");
            foreach (string modifier in new[] { "DRAFT", "SEALED_DECK", "INSANITY", "VINTAGE" })
            {
                page.SetSearchRunConfiguration(new("Standard", [new(modifier)]));
                Check(page.ResolveAncientPremises(defaults).DarvAllowPandorasBoxRelicSet == (modifier == "VINTAGE"),
                    "Darv follows deck replacement: " + modifier);
            }
            page.SetSearchRunConfiguration(null);
            Check(page.ResolveAncientPremises(defaults with { DarvAllowPandorasBoxRelicSet = false }).DarvAllowPandorasBoxRelicSet,
                "an obsolete off switch cannot remove Pandora on return to normal play");
            var tip = Named<Control>("Hint_predictor_design_conditions_hint");
            Check(tip.IsVisibleInTree(), "first use includes the eligibility instruction");
            tip.GetNode<Button>("DismissHint").EmitSignal(BaseButton.SignalName.Pressed);
            Check(!tip.Visible && !store.ShowsHint("predictor.design.conditions_hint") &&
                store.ShowsHint("workflow.result_history_limit"), "dismiss only the specific instruction");
            store.ShowHints(false);
            store.ShowHints(true);
            Check(!tip.Visible, "global toggle preserves individual dismissals");
            store.ShowHints(true, restore: true);
            Check(tip.Visible, "restore updates the open page");
            Click("AncientConditionsToggle");
            await Settle();
            var expectedGlass = AncientOfferGoals.From(glassQuery, 1)[0]!.Focus;
            Seat(0);
            await Settle();
            Check(CurrentOffers().Contains("Orobas") && !CurrentOffers().Contains("Regent") &&
                expectedGlass.Compare(page.LastFacts!) == SearchDisposition.NoMatch,
                "the first seat shares Orobas but its Sea Glass points to the Necrobinder");
            var bothGifts = SearchQuery.Empty with
            {
                AncientBranches = [new(2, new("EVENT", "DARV"), [], [])],
                LegacyWorld = SearchQuery.Empty.LegacyWorld with { AncientOptionFilters =
                    [new(2, new([], [new("RELIC", "PANDORAS_BOX"), new("RELIC", "ASTROLABE")], []))] }
            };
            await Open(Row(oyster, Party(bothGifts), unverified: true));
            Check(page.LastRequest?.PlayerSlotIndex == 1 && CurrentOffers().Contains("Unverified") &&
                CurrentOffers().Contains("All: Pandora's Box, Astrolabe") && CurrentOffers().EndsWith("→ Met"),
                "both options are offered here while the original result remains unverified");
            var allow = new NeowOfferWhitelistSearchCondition([new("RELIC", "NUTRITIOUS_OYSTER"),
                new("RELIC", "NEOWS_TALISMAN"), new("RELIC", "CURSED_PEARL")]);
            await Open(Row(oyster, Party(SearchQuery.Empty with { NeowOfferWhitelist = allow })));
            Check(page.LastRequest?.PlayerSlotIndex == 1 && CurrentOffers().Contains("Nutritious Oyster") &&
                CurrentOffers().EndsWith("→ Met"), "Neow menu without a selected opening returns to Act 1");
            Seat(0);
            await Settle();
            Check(page.FindChild("AncientOfferSearchScope", owned: false) is null, "the whitelist belongs to P2");
            string[] Draws() => Named<GridContainer>("AncientTransformCards").GetChildren().OfType<Control>()
                .Select(row => row.GetChild<Label>(1).Text).ToArray();
            await Open(Row(oyster, Party(Darv(2, "ASTROLABE", "TREMBLE"))));
            Check(page.LastRequest is { PlayerSlotIndex: 1 } &&
                Named<Label>("AncientTransformSearchScope").Text.Contains(CardName("TREMBLE")),
                "a standalone Darv condition selects its own seat and act");
            var telescope = Named<Button>("AncientTransformToggle_ASTROLABE");
            Check(!telescope.ButtonPressed && telescope.GetThemeStylebox("normal") is StyleBoxFlat bg &&
                bg.BgColor.A > .9f && bg.BorderWidthBottom == 0,
                "the transform disclosure is a visible candidate before expanding");
            Check(page.FindChild("AncientConditionsToggle", owned: false) is null &&
                page.FindChild("AncientPremisePANDORAS_BOX", owned: false) is null,
                "Darv has no manual Pandora switch, but its transforms are still accessible");
            telescope = Named<Button>("AncientTransformToggle_ASTROLABE");
            telescope.ButtonPressed = true;
            await Settle();
            if (Named<Button>("AncientTransformSearchPreview").IsVisibleInTree())
                Click("AncientTransformSearchPreview");
            Check(Draws() is [_, _, var last] && last == "3. " + CardName("TREMBLE") + "+",
                "seat two sees the same upgraded third card");
            Seat(0);
            await Settle();
            Check(page.FindChild("AncientTransformSearchScope", owned: false) is null,
                "seat two's Darv target must not apply to seat one");

            async Task OpenBox(SearchResultAction row)
            {
                await Open(row);
                Check(page.LastRequest is { PlayerSlotIndex: 1 } && Named<Control>("OpeningBattleRewards").IsVisibleInTree(),
                    "a joint request still opens its battle rewards first");
                Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
                await Settle();
                Named<Button>("AncientTransformToggle_PANDORAS_BOX").ButtonPressed = true;
                await Settle();
            }
            const string targetCards = "PYRE IMPERVIOUS DISMANTLE TANK BREAKTHROUGH SECOND_WIND CINDER";
            // Without the rare remainder the unshifted nine also contain these seven.
            var seven = Row("000000000552", Party(Darv(3, "PANDORAS_BOX", targetCards, "SWORD_BOOMERANG", remainingRare: true)));
            await OpenBox(seven);
            var scope = Named<Label>("AncientTransformSearchScope").Text;
            Check(scope.Contains("7 cards") && scope.Contains(CardName("CINDER")) && Draws().Length == 10,
                "Leafy advances two draws but the standard preview still starts at ten: " + scope);
            var quantity = Named<MapQuantityInput>("PandoraCount");
            quantity.GetNode<Button>("Minus").EmitSignal(BaseButton.SignalName.Pressed);
            Check(quantity.Value == 9 && Draws().Length == 9, "manual count is independent");
            Click("AncientTransformSearchPreview");
            Check(!quantity.IsVisibleInTree(), "manual controls are hidden while comparing");
            Check(Named<Label>("AncientTransformSearchWindow").Text.Contains("#3") &&
                Draws().SequenceEqual(targetCards.Split(' ').Select((id, i) => $"{i + 1}. {CardName(id)}")),
                "the seven actual replacements after Leafy: " + string.Join(", ", Draws()));
            Click("AncientTransformSearchPreview");
            Check(quantity.IsVisibleInTree() && quantity.Value == 9 && Draws().Length == 9,
                "back restores the player's previous count");
            Click("PandoraAuto");
            await Settle();
            var eleven = Row("000000000046", Party(Darv(3, "PANDORAS_BOX", "EXPECT_A_FIGHT", "ANGER")));
            await OpenBox(eleven with { Live = null });
            scope = Named<Label>("AncientTransformSearchScope").Text;
            Check(scope.Contains("11 cards") && Draws().Length == 10,
                "saved Large Capsule receipt still supplies both extra Basics: " + scope);
            Click("AncientTransformSearchPreview");
            Check(Draws().Length == 11 && Draws().Contains("11. " + CardName("EXPECT_A_FIGHT")),
                "a card beyond the normal ten is inspectable: " + string.Join(", ", Draws()));
            var savedBox = library.Save(eleven.Result.Seed, eleven.Context!, "", association: eleven.Association,
                resultProvenance: eleven.Provenance, queryIntent: eleven.Draft);
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == eleven.HistoryId);
            controller.OpenSeedLibraryEntry(savedBox);
            await Settle();
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Check(Named<Label>("AncientTransformSearchScope").Text.Contains("11 cards"),
                "favorite remembers the selected opening after history removal");
            controller.OpenSavedSearchResult(new() { Seed = eleven.Result.Seed, Context = eleven.Context,
                ValidationDisposition = SearchDisposition.Match }, favorite: savedBox, source: eleven.Draft);
            await Settle();
            Check(Named<Label>("RewardSearchScope").Text.Contains("original opening is incomplete"),
                "the current preview is not presented as the missing original pickup");
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Named<Button>("AncientTransformToggle_PANDORAS_BOX").ButtonPressed = true;
            Check(Named<Label>("AncientTransformSearchScope").Text.Contains("depends") &&
                Named<Label>("AncientTransformSearchScope").Text.Contains("original opening is incomplete") &&
                page.FindChild("AncientTransformSearchPreview", owned: false) is null && Draws().Length == 10,
                "a missing receipt cannot borrow a previous opening or change the ordinary preview");
            var soloGoal = Darv(3, "ASTROLABE", "TEAR_ASUNDER", "THUNDERCLAP");
            var soloHit = Row("000000000046", solo with { Character = roles[1], Query = soloGoal,
                Version = 4, Environment = SeedSearchEnvironment.Ordinary, GameVersion = version, Profile = runtime.Profile.ProfileId });
            Check(AnalysisSearchTargets.From(soloHit.Result.Seed, soloHit.Draft, SearchDisposition.Match,
                soloHit.Result.RewardOpenings)?.Transforms is [{ Count: 3, PriorDraws: 2 }],
                "a solo match uses its own two opening draws, too");
            // The fixture's local save has not discovered all acts. The ordinary
            // search has. They generate different first acts and third Ancients.
            await Open(soloHit);
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Check(page.LastFacts!.World!.Ancients.Single(a => a.Act == 3).AncientKey.Entry == "DARV" &&
                !Named<Label>("AncientTransformSearchScope").Text.Contains("missing from the current preview") &&
                Named<Button>("AncientTransformToggle_ASTROLABE").IsVisibleInTree(),
                "the fully unlocked search opens Darv even on a new profile");
            Named<OptionButton>("PredictorEnvironment").EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            await Settle();
            // This uses the actual mock profile, without the ordinary search's
            // injected unlocks. The old mixture of both sources produced TANX.
            Check(page.LastFacts!.World!.Ancients.Single(a => a.Act == 3).AncientKey.Entry == "NONUPEIPE" &&
                page.FindChild("AncientTransformToggle_ASTROLABE", owned: false) is null &&
                page.FindChild("AncientTransformSearchScope", owned: false) is null,
                "switching to this save recomputes the third Ancient without the original receipt: " +
                $"{page.EnvironmentMode}/{page.LastFacts.World.Ancients.Single(a => a.Act == 3).AncientKey.Entry}/" +
                $"{page.FindChild("AncientTransformToggle_ASTROLABE", owned: false)}/{page.FindChild("AncientTransformSearchScope", owned: false)}");
            Named<OptionButton>("PredictorEnvironment").EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
            await Settle();

            await CheckOpeningChoices();
            async Task CheckOpeningChoices()
            {
                var iron = solo with { Character = roles[1], Ascension = 10, Environment = SeedSearchEnvironment.Ordinary,
                    GameVersion = version, Version = 4, Profile = runtime.Profile.ProfileId };
                var tablet = BaseGameModelKeys.Relics.HeftyTablet;
                var anger = SearchQuery.Empty with
                {
                    CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", "ANGER")])
                };
                var pinned = iron with { Query = anger with { OpeningRoute = new(tablet) } };
                var neutral = iron with { Query = anger };
                var any = iron with { Query = anger with { AllowAnyCombatRewardOpening = true } };
                Check(Evaluate("000000000016", pinned).Hit.ValidationDisposition == SearchDisposition.Match &&
                    Evaluate("000000000016", neutral).Hit.ValidationDisposition == SearchDisposition.NoMatch &&
                    Evaluate("000000000028", neutral).Hit.ValidationDisposition == SearchDisposition.Match &&
                    Evaluate("000000000028", pinned).Hit.ValidationDisposition == SearchDisposition.NoMatch,
                    "a pinned pickup can change the first offer in either direction");
                Check(Evaluate("000000000034", neutral).Hit.ValidationDisposition == SearchDisposition.NoMatch &&
                    Evaluate("000000000034", any).Hit.ValidationDisposition == SearchDisposition.Match,
                    "no neutral pickup cannot be bypassed by borrowing any-opening evidence");
                const string shared = "0000000000EM";
                var chosen = Row(shared, pinned);
                var automatic = Row(shared, neutral);
                var either = Row(shared, any);
                foreach (var row in new[] { chosen, automatic, either, chosen with { Live = null } })
                {
                    await Open(row);
                    var expected = row.HistoryId == chosen.HistoryId ? tablet : BaseGameModelKeys.Relics.NeowsTorment;
                    var goals = Named<Label>("Battle1Goals").Text;
                    Console.WriteLine($"OPENING_POLICY seed={shared} chosen={page.PreferredOpeningRouteId} goals={goals.Replace('\n', '|')}");
                    Check(row.Result.RewardOpenings is [{ Player: null } pick] && pick.Relic == expected.Serialized &&
                        row.Context!.Players[0].Selection?.Route == page.PreferredOpeningRouteId &&
                        page.PreferredOpeningRouteId.EndsWith(expected.Serialized) && goals.Contains(CardName("ANGER")) &&
                        Route().Battles[0].Cards.Any(c => c.CardKey.Entry == "ANGER"),
                        "one seed retains its own pinned, neutral or any opening " + expected);
                }

                const string seed = "000000001VBA";
                var bones = BaseGameModelKeys.Relics.NeowsBones;
                var leaf = BaseGameModelKeys.Relics.LeafyPoultice;
                var favorites = new SeedLibraryStore(Path.Combine(directory, "ordered-bones"), []);
                foreach (var order in new[] { new[] { leaf, tablet }, new[] { tablet, leaf } })
                {
                    var request = iron with { Query = SearchQuery.Empty with
                    {
                        OpeningRoute = new(bones),
                        OpeningRouteRelicRequirement = new(bones, order, BonesRouteOrderMode.ExactOrder),
                        StructuredOpeningEffects = [new(leaf, NeowStructuredConditionKind.ExactUnorderedPair,
                            NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [new("CARD", "BLUDGEON")])],
                        CombatPotionRewards = Pots(1, CombatPotionSlotRequirement.NoDrop)
                    } };
                    if (order[0] == leaf)
                    {
                        const string drops = "000000000236";
                        var unordered = request with { Query = request.Query with
                            { OpeningRouteRelicRequirement = new(bones, order) } };
                        var requirePotion = unordered with { Query = unordered.Query with
                            { CombatPotionRewards = Pots(1, CombatPotionSlotRequirement.DropAny) } };
                        Check(Evaluate(drops, unordered).Hit.ValidationDisposition == SearchDisposition.NoMatch &&
                            Evaluate(seed, requirePotion).Hit.ValidationDisposition == SearchDisposition.NoMatch,
                            "reversing the potion requirement also reverses each negative control");
                        var yes = Row(drops, requirePotion);
                        await Open(yes);
                        var details = Named<Control>("OpeningPredictionDetails");
                        var lines = details.FindChildren("*", "Label", owned: false).OfType<Label>()
                            .Select(label => label.Text).ToArray();
                        Check(Named<Control>("BonesFinalCurse").IsVisibleInTree() &&
                            Named<Control>("BonesIdentity").FindChildren("*", "Label", owned: false).OfType<Label>()
                                .Any(label => label.Text == CardName("CLUMSY")) &&
                            lines.Any(line => line.Contains(CardName("BLUDGEON"))) &&
                            !lines.Any(line => line.Contains(CardName("INJURY")) || line.Contains("-12")),
                            "0236 shows the rolled Bones curse and transforms without fixed Injury or max HP cost");
                        Check(new[] { "NeowSection", "BattleRewardSection", "EventSection", "CombatDetails" }
                                .All(name => Named<Control>(name).GetParent() is PanelContainer) &&
                            Named<Control>("NeowSection").IsAncestorOf(details) &&
                            Named<Control>("BattleRewardSection").IsAncestorOf(Named<Control>("OpeningBattleRewards")),
                            "the opening, reward sequence, events and encounters each have one module frame");
                        var potion = Route().Battles[0].Potion;
                        var goal = Named<Label>("Battle1Goals").Text;
                        Check(potion.Generated && goal.Contains("Potion drop → Met") &&
                            yes.Result.RewardHits is [{ Battle: 1 } hit] && (potion.PotionKey is { } key
                                ? hit.Kind == CombatRewardHitKind.Potion && hit.Entry == key.Entry : hit.Kind == CombatRewardHitKind.Drop),
                            "0236 records a real potion on the same opening " + goal + " " + SearchResultValidationDisplay.RewardText(yes.Result, english));
                        var no = Row(seed, unordered);
                        await Open(no);
                        Check(no.Result.RewardHits is [{ Battle: 1, Kind: CombatRewardHitKind.NoDrop }] &&
                            !Route().Battles[0].Potion.Generated && no.Context!.Players[0].Selection!.Route == page.PreferredOpeningRouteId,
                            "1VBA retains one complete witness when both orders qualify");
                        Console.WriteLine($"OPENING_POTION unordered=true 0236=Drop/{potion.PotionKey} 1VBA=NoDrop positives=2 negatives=2");
                    }
                    var row = Row(seed, request);
                    var saved = favorites.Save(seed, row.Context!, "", association: row.Association,
                        resultProvenance: row.Provenance, queryIntent: request);
                    Check(row.Result.RewardOpenings is [{ Order: var actual }] && actual.SequenceEqual(order.Select(k => k.Serialized)) &&
                        row.Result.RewardHits is [{ Battle: 1, Kind: CombatRewardHitKind.NoDrop }], "one ordered Bones receipt");
                    string compactOrder = SearchResultValidationDisplay.PickupOrder(row.Result, english);
                    Check(compactOrder == english.Format("workflow.reward_opening_order",
                        string.Join(" → ", order.Select(k => gameNames.Resolve(k, GameContentKind.Relic)))),
                        "compact result keeps just the actual Bones order");
                    void CheckOrder()
                    {
                        string Relic(ModelKey key) => gameNames.Resolve(key, GameContentKind.Relic);
                        string[] Detail(int position) => Named<Control>("BonesPickup" + position)
                            .FindChildren("*", "Label", owned: false).OfType<Label>().Select(l => l.Text).ToArray();
                        Check(page.FindChild("RewardSearchScope", owned: false) is null &&
                            Named<Label>("Battle1Goals").Text.Contains("No potion → Met") &&
                            page.PreferredOpeningRouteId == row.Context!.Players[0].Selection!.Route,
                            "the displayed opening and first battle keep the selected order");
                        Check(Detail(1).Contains(Relic(order[0])) && Detail(2).Contains(Relic(order[1])) &&
                            Detail(order[0] == leaf ? 1 : 2).Any(t => t.Contains(CardName("BLUDGEON"))),
                            "numbered Bones pickups and their own effects " + string.Join("|", Detail(1)) + " / " + string.Join("|", Detail(2)));
                    }
                    await Open(row);
                    CheckOrder();
                    await Open(row with { Live = null });
                    CheckOrder();
                    store.Workspace.QueryHistory.RemoveAll(h => h.Id == row.HistoryId);
                    controller.OpenSeedLibraryEntry(saved);
                    await Settle();
                    CheckOrder();
                    Console.WriteLine($"OPENING_ORDER seed={seed} first={order[0].Entry} second={order[1].Entry} leafy=BLUDGEON battle=NoDrop");
                }
                Check(favorites.GetAll().Count == 2, "opposite explicit Bones orders are distinct favorites");
            }

            await CheckOpeningSources();
            async Task CheckOpeningSources()
            {
                const string seed = "000000000552";
                var a = Party(Darv(3, "ASTROLABE", "DEMON_FORM", "SWORD_BOOMERANG"));
                var b = Party(Darv(3, "ASTROLABE", "DISMANTLE", "SWORD_BOOMERANG"));
                var original = Row(seed, a);
                Check(AnalysisSearchTargets.From(seed, a, SearchDisposition.Match, null)!.Transforms[1] is { Count: 3, PriorDraws: null } &&
                    AnalysisSearchTargets.From(seed, a, SearchDisposition.Unknown, original.Result.RewardOpenings)!.Transforms[1] is
                        { Count: 3, PriorDraws: null } &&
                    AnalysisSearchTargets.From(seed, a, SearchDisposition.Match,
                        [new(1, BaseGameModelKeys.Relics.LeafyPoultice.Serialized, [])])!.Transforms[1] is { Count: 3, PriorDraws: null },
                    "an independent Astrolabe count survives without inventing an offset from missing, stale or P1 evidence");
                var location = Path.Combine(directory, "same-seed");
                var favorites = new SeedLibraryStore(location, []);
                var saved = favorites.Save(seed, original.Context!, "A", association: original.Association,
                    resultProvenance: original.Provenance, queryIntent: a);
                var fresh = (await search.CheckSavedSeeds(b, QueryHistoryIdentity.Key(b), [seed], CancellationToken.None))[seed];
                var fromCheck = SeedLibraryResultProvenance.From(fresh, fresh.SourceAssociation);
                var pendingStore = new SeedLibraryStore(Path.Combine(directory, "pending-before-recheck"), []);
                var unverified = original.Provenance with { IsUnverified = true, ValidationDisposition = SearchDisposition.Unknown,
                    RewardHits = null, RewardOpenings = null };
                pendingStore.Save(seed, SeedLibraryContextCapture.ForSearch(a, runtime), "pending",
                    association: original.Association, resultProvenance: unverified, queryIntent: a);
                var stillPending = pendingStore.Save(seed, fresh.Context!, "B", association: fresh.SourceAssociation,
                    resultProvenance: fromCheck, queryIntent: b);
                Check(stillPending.ResultProvenance?.ValidationDisposition == SearchDisposition.Unknown &&
                    stillPending.Context!.Players[1].Selection is null && stillPending.SavedQueries.Count == 2,
                    "a confirmed recheck cannot fill an unverified original's missing pickup");
                Check(original.Result.RewardOpenings is [{ Player: 2, Relic: "RELIC:NUTRITIOUS_OYSTER" }] &&
                    fresh.RewardOpenings is [{ Player: 2, Relic: "RELIC:LEAFY_POULTICE" }] &&
                    original.Result.RewardHits is [{ Player: 2, Battle: 1, Entry: "SWORD_BOOMERANG" }] &&
                    original.Result.RewardHits.SequenceEqual(fresh.RewardHits!), "same fight, two different Exact opening witnesses");
                var merged = favorites.Save(seed, fresh.Context!, "B", association: fresh.SourceAssociation,
                    resultProvenance: fromCheck, queryIntent: b);
                Check(merged.Id == saved.Id && merged.SavedQueries.Count == 2 &&
                    merged.ResultProvenance!.SourceQueryKey == original.Association!.QueryKey &&
                    merged.Context!.Players[1].Selection == saved.Context!.Players[1].Selection,
                    "adding a second automatic selection keeps the original source and its own seat pick");
                var reopened = new SeedLibraryStore(location, []).GetAll().Single();
                var before = JsonSerializer.Serialize(reopened, json);
                async Task ExpectThird(string opening, string third)
                {
                    await Settle();
                    Check(page.LastRequest!.PlayerSlotIndex == 1 && page.PreferredOpeningRouteId.EndsWith(opening) &&
                        Named<Label>("Battle1Goals").Text.Contains(CardName("SWORD_BOOMERANG")),
                        "second seat has its original opening and fight " + opening);
                    Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
                    await Settle();
                    Named<Button>("AncientTransformToggle_ASTROLABE").ButtonPressed = true;
                    await Settle();
                    Check(Draws() is [_, _, var draw] && draw == "3. " + CardName(third) + "+",
                        opening + " actual third transform " + string.Join(", ", Draws()));
                }
                await Open(original);
                await ExpectThird("NUTRITIOUS_OYSTER", "PYRE");
                controller.OpenSavedSearchResult(fresh, reopened, source: b);
                await ExpectThird("LEAFY_POULTICE", "DISMANTLE");
                var resave = controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext());
                Check(resave.Provenance?.SourceQueryKey == original.Association!.QueryKey &&
                    resave.Context.Players[1].Selection == saved.Context!.Players[1].Selection &&
                    controller.CaptureSeedLibraryContext().Players[1].Selection == fresh.Context!.Players[1].Selection,
                    "saving from the comparison keeps A's receipt together without changing the visible preview of B");
                Seat(0); await Settle();
                Check(page.FindChild("AncientTransformSearchScope", owned: false) is null, "P1 has no P2 search goal");
                Seat(1); await Settle();
                Check(page.PreferredOpeningRouteId.EndsWith("LEAFY_POULTICE"), "returning to P2 retains the fresh opening");
                await Open(original with { Live = null });
                await ExpectThird("NUTRITIOUS_OYSTER", "PYRE");
                store.Workspace.QueryHistory.RemoveAll(h => h.Id == original.HistoryId);
                // A legacy merged item can have B's automatic pick beside A's receipt.
                var legacy = reopened with { Context = fresh.Context };
                controller.OpenSeedLibraryEntry(legacy);
                await ExpectThird("NUTRITIOUS_OYSTER", "PYRE");
                Check(legacy.Context!.Players[1].Selection!.ChoiceSlot == 3, "repair on the analysis copy only");
                const string oldKey = "older-automatic-favorite";
                store.Workspace.LegacyQueryAliases[oldKey] = original.Association!.QueryKey;
                controller.OpenSeedLibraryEntry(legacy with
                    { ResultProvenance = legacy.ResultProvenance! with { SourceQueryKey = oldKey } });
                await ExpectThird("NUTRITIOUS_OYSTER", "PYRE");
                var pending = new PersistedSearchResult { Seed = seed, Context = SeedLibraryContextCapture.ForSearch(b, runtime),
                    SourceAssociation = fresh.SourceAssociation, IsUnverified = true, ValidationDisposition = SearchDisposition.Unknown };
                controller.OpenSavedSearchResult(pending, reopened, source: b);
                await Settle();
                Check(Named<Label>("RewardSearchScope").Text.Contains("unverified") &&
                    !Named<Label>("RewardSearchScope").Text.Contains("Original opening"), "a pending check cannot borrow A's witness");
                controller.OpenSeedLibraryEntry(reopened);
                await ExpectThird("NUTRITIOUS_OYSTER", "PYRE");
                Check(JsonSerializer.Serialize(reopened, json) == before, "fresh check and history deletion leave the favorite intact");
                Console.WriteLine("OPENING_SOURCES seed=" + seed + " seat=2 oyster=PYRE+ leafy=DISMANTLE+ links=2 legacy=true pending=true");
            }

            // The other Bones pickup is unknown at authoring time. Here it
            // actually grants Bag of Preparation before the next Common draw.
            var bagTarget = new ModelKey("RELIC", "PENDULUM");
            var dummy = new ModelKey("RELIC", "STRIKE_DUMMY");
            var routeBag = solo with { Character = roles[1], Environment = SeedSearchEnvironment.Ordinary,
                Query = SearchQuery.Empty with
                {
                    OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
                    OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones, [BaseGameModelKeys.Relics.LeafyPoultice]),
                    TransformationAggregate = new(TransformationOpening.BonesLeafyAnyCompanion, TransformationPickupOrder.Any,
                        false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0,
                        [new("CARD", "JUGGLING"), new("CARD", "HOWL_FROM_BEYOND")]),
                    RelicSequenceConstraints =
                    [
                        new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1, new([bagTarget], [], [])),
                        new(RelicSequenceKind.Common, SearchSequenceRangeMode.FirstN, 3, new([dummy], [], [])),
                        new(RelicSequenceKind.Common, SearchSequenceRangeMode.FirstN, 3, new([], [], [new("RELIC", "BAG_OF_PREPARATION")]))
                    ]
                } };
            var bagRow = Row("000000000468", routeBag);
            var receipts = bagRow.Live!.Candidate.MatchEvidence.Where(e => e.Code == "RelicSequenceConditionMatched").ToArray();
            Check(receipts.Any(e => e.RelatedKey == dummy && e.Ordinal == 2) &&
                receipts.Any(e => e.RelatedKey == bagTarget && e.Ordinal == 1) &&
                receipts.Any(e => e.RelatedKey is null && e.Ordinal is null), "a prefix cites its target, an exclusion cites no item");
            await Open(bagRow with { Live = null });
            var queue = Named<Label>("RelicSearchScope");
            Check(queue.IsVisibleInTree() && queue.Text.Contains("#1 Pendulum") && queue.Text.Contains("#2 Strike Dummy") &&
                !queue.Text.Contains("Not met") && Named<LineEdit>("RelicQueueSearch").IsVisibleInTree(),
                "post-capsule queue and matching locations " + queue.Text);
            Click("ShopPreviewTab");
            await Settle();
            Check(Named<Label>("RelicPreviewSearchScope").Text == queue.Text &&
                Named<Control>("PlayerRelicBagPreview").FindChildren("*", "Label", owned: false).OfType<Label>()
                    .Any(l => l.Text.Contains("Pendulum")), "the short and full lists use the same remaining queue");
            Check(Named<Control>("InitialTreasureRelicEntries").GetChildCount() == 9,
                "the nine initial chest references remain distinct from the player's opening");
            controller.AnalyzeAdjacentSeed("000000000469");
            await Settle();
            Check(page.FindChild("RelicPreviewSearchScope", owned: false) is null,
                "no former bag goals or capsule deduction on an adjacent seed");
            // These are claims in encounter order, not indices into the
            // independent nine-item reference drawn from the initial bag.
            var puzzle = new ModelKey("RELIC", "CENTENNIAL_PUZZLE");
            var silver = routeBag with { Query = SearchQuery.Empty with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.SilverCrucible),
                TreasureRelics = new(2, 1, TreasureRelicOrderMode.Ordered, [puzzle])
            }};
            const string silverSeed = "000000000049";
            var silverRow = Row(silverSeed, silver);
            await Open(silverRow with { Live = null });
            Label ChestScope() => Named<Label>("RelicPreviewSearchScopeChest");
            Check(ChestScope().IsVisibleInTree() && ChestScope().Text.Contains("Chest #1 has no relic") &&
                ChestScope().Text.Contains("Chest #2 · Centennial Puzzle → Met") &&
                Named<Control>("InitialTreasureRelicEntries").GetChildCount() == 9,
                "a suppressed first chest does not advance rarity or change the nine-slot reference " + ChestScope().Text);
            var unordered = silver with { Query = silver.Query with
                { TreasureRelics = new(1, 2, TreasureRelicOrderMode.Unordered, [puzzle, null]) } };
            await Open(Row(silverSeed, unordered));
            Check(ChestScope().Text.Contains("Centennial Puzzle → Chest #2"), "locate the unordered goal in its actual chest");
            var initialChest = silver with { Query = SearchQuery.Empty with
                { TreasureRelics = new(1, 1, TreasureRelicOrderMode.Ordered, [puzzle]) } };
            await Open(Row(silverSeed, initialChest, unverified: true));
            Check(ChestScope().Text.Contains("Unverified") && ChestScope().Text.Contains("Initial bag") &&
                ChestScope().Text.Contains("Chest #1 · Centennial Puzzle → Met"), "unverified row with no declared pickup");
            var early = silver with { Query = SearchQuery.Empty with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
                TreasureRelics = new(1, 2, TreasureRelicOrderMode.Unordered,
                    [new("RELIC", "BAG_OF_PREPARATION"), new("RELIC", "NUNCHAKU")])
            }};
            await Open(Row("000000000468", early) with { Live = null });
            Check(ChestScope().Text.Contains("Bag of Preparation → Acquired at opening") &&
                ChestScope().Text.Contains("Nunchaku → Chest #1"),
                "actual nested pickup and a distinct shared draw " + ChestScope().Text);
            var bracelet = routeBag with { Query = SearchQuery.Empty with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.LargeCapsule),
                StructuredOpeningEffects = [new(BaseGameModelKeys.Relics.LargeCapsule, NeowStructuredConditionKind.ExactSingle,
                    NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [new("RELIC", "JUZU_BRACELET")])],
                FirstActUnknownEventPrefixCount = 3
            }};
            async Task WaitForRooms()
            {
                for (int step = 0; step < 30 && page.FindChild("Unknown1_3", owned: false) is null; step++) await Settle();
                await Settle();
            }
            string RoomAt(int index) => Named<Button>("Unknown1_" + index).AccessibilityName;
            var juzuRow = Row("000000000689", bracelet);
            await Open(juzuRow with { Live = null });
            await WaitForRooms();
            var assumption = Named<CheckButton>("UnknownJuzuToggle");
            var asked = Named<Label>("UnknownSearchScope");
            Check(assumption.ButtonPressed && asked.Text.Contains("First 3 are events") &&
                Enumerable.Range(1, 3).All(i => RoomAt(i).Contains("Event")), "declared acquisition restores the shared Juzu premise");
            Check(Named<ScrollContainer>("PredictorMainScroll").GetGlobalRect().Intersects(asked.GetGlobalRect()),
                "opening a room-only request brings its comparison into view");
            assumption.ButtonPressed = false;
            Check(RoomAt(2).Contains("Monster") && asked.Text.Contains("assumed Juzu Bracelet"),
                "changing a preview does not rewrite the original request");
            await Open(juzuRow with { Live = null });
            await WaitForRooms();
            Check(Named<CheckButton>("UnknownJuzuToggle").ButtonPressed && RoomAt(2).Contains("Event"),
                "reopening a search restores its premise");
            controller.AnalyzeAdjacentSeed("000000000690");
            await WaitForRooms();
            Check(page.FindChild("UnknownSearchScope", owned: false) is null &&
                !Named<CheckButton>("UnknownJuzuToggle").ButtonPressed, "the prior seed's acquired bracelet is not a manual assumption");
            var deadly = routeBag with { Environment = SeedSearchEnvironment.Compatible, Query = SearchQuery.Empty with
                { CustomRun = new("Standard", [new("DEADLY_EVENTS")]), FirstActUnknownEventPrefixCount = 1 } };
            await Open(Row("000000000020", deadly) with { Live = null });
            await WaitForRooms();
            Check(!Named<CheckButton>("UnknownJuzuToggle").ButtonPressed && RoomAt(2).Contains("Elite"),
                "the active modifier changes the second room from a shop to an elite " + RoomAt(2));
            var sharedRoom = UnknownSearchGoal.From(Party(bracelet.Query).Query, SearchDisposition.Match);
            Check(sharedRoom is { Events: 3, Monsters: 0, Juzu: true }, "a second player's bracelet applies to both seats");
            // A Strong slot is relative to its own segment, while the game
            // lists Weak and Strong encounters together. Elite #6 is normally
            // outside the preview. It is not the sixth map node.
            static ModelKey Encounter(string key) => new("ENCOUNTER", key);
            var combatGoals = routeBag with { Ascension = 10, Query = SearchQuery.Empty with
            {
                EncounterQueues = [
                    new(1, EncounterQueueKind.Strong, SearchSequenceRangeMode.ExactSlot, 1, [Encounter("TWO_TAILED_RATS_NORMAL")]),
                    new(1, EncounterQueueKind.Elite, SearchSequenceRangeMode.ExactSlot, 6, [Encounter("SKULKING_COLONY_ELITE")]),
                    new(2, EncounterQueueKind.Strong, SearchSequenceRangeMode.ExactSlot, 1, [Encounter("HUNTER_KILLER_NORMAL")])],
                VariantBossBranches = [new(3, new("ACT", "GLORY"), new([Encounter("AEONGLASS_BOSS")], [], []),
                    new([Encounter("QUEEN_BOSS")], [], []), true)]
            }};
            async Task<string> WorldSummary()
            {
                for (int step = 0; step < 30 && page.FindChild("WorldSearchScope", owned: false) is null; step++) await Settle();
                await Settle();
                return Named<Label>("WorldSearchScope").Text;
            }
            await Open(Row(capsule, combatGoals) with { Live = null });
            string firstWorld = await WorldSummary();
            Check(firstWorld.Contains("Combat Sequence #4 Two-Tailed Rats") &&
                firstWorld.Contains("Elite Sequence #6 Skulking Colony") && !firstWorld.Contains("Not met"),
                "strong and elite targets in the actual room sets " + firstWorld);
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(1).EmitSignal(BaseButton.SignalName.Pressed);
            Check((await WorldSummary()).Contains("Combat Sequence #3 Hunter Killer"), "Act 2 has two weak encounters");
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
            string doubleBoss = await WorldSummary();
            Check(doubleBoss.Contains("#1 Any: Aeonglass") && doubleBoss.Contains("#2 Any: Queen → Met"),
                "both bosses belong to the selected variant " + doubleBoss);
            var otherWorld = combatGoals with { Query = SearchQuery.Empty with { EncounterQueues =
                [new(1, EncounterQueueKind.Strong, SearchSequenceRangeMode.ExactSlot, 1, [Encounter("NIBBITS_NORMAL")])
                    { VariantKey = new("ACT", "OVERGROWTH") }] } };
            await Open(Row(silverSeed, otherWorld));
            string otherWorldSummary = await WorldSummary();
            Check(!otherWorldSummary.Contains("Underdocks") && otherWorldSummary.Contains("Overgrowth") &&
                otherWorldSummary.Contains("Combat Sequence #4 A Pair of Nibbits · Met"),
                "the full-unlock search retains its first act " + otherWorldSummary);
            Console.WriteLine($"OPENING_REWARD_PREVIEW_PASS checks={checks} game={version} solo=true party=true history=true favorite=true custom=true shops=true darv=true queue=true");
            return 0;
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
    }

    private static void CheckRewardAssignments(NormalCombatRewardRoutePredictionResult source, Action<bool, string> check)
    {
        // Force backtracking. Card A occurs in fights 1 and 2, B in 1 and
        // 3. Asking for A, B, B leaves only fight 2 for A. Its first group
        // contains an unknown, and its second group has an unknown neighbour.
        var sample = source.Battles[5];
        var a = sample.Cards[0];
        var b = sample.Cards[1];
        var missing = a with { Precision = PredictionPrecision.Unknown };
        var route = source with { Battles = [
            sample with { BattleOrdinal = 1, CardRewards = [new(1, true, [a, b], default)] },
            sample with { BattleOrdinal = 2, CardRewards = [new(1, true, [missing], default), new(2, true, [missing, a], default)],
                Potion = sample.Potion with { PotionKey = null } },
            sample with { BattleOrdinal = 3, CardRewards = [new(1, true, [b], default)],
                Potion = sample.Potion with { Generated = false, PotionKey = null } }
        ] };
        var window = CombatRewardWindow.From(route);
        var targets = new CombatCardRewardSequenceSearchCondition(3, CombatRewardSequenceOrderMode.Unordered,
            [a.CardKey, b.CardKey, b.CardKey]);
        var pots = new CombatPotionRewardSequenceSearchCondition(3, CombatRewardSequenceOrderMode.Unordered,
            [new(CombatPotionSlotRequirement.DropAny, null), new(CombatPotionSlotRequirement.DropSpecific, sample.Potion.PotionKey),
                new(CombatPotionSlotRequirement.NoDrop, null)]);
        var receipts = new CombatRewardHitBuilder(2, route);
        receipts.Cards(targets, window.Cards(targets), window);
        receipts.Potions(pots, window.Potions(pots), window);
        var hits = receipts.Finish()!;
        check(hits is [
            { Battle: 2, Group: 2, Position: 2, Entry: "BODY_SLAM" },
            { Battle: 1, Position: 2, Entry: "PERFECTED_STRIKE" },
            { Battle: 3, Position: 1, Entry: "PERFECTED_STRIKE" },
            { Battle: 2, Kind: CombatRewardHitKind.Drop, Entry: null },
            { Battle: 1, Kind: CombatRewardHitKind.Potion, Entry: "SWIFT_POTION" },
            { Battle: 3, Kind: CombatRewardHitKind.NoDrop }], "repeated cards, dependent targets and independent potion allocation");
        var legacy = new NormalCombatRewardSearchCondition(0, new([], [a.CardKey, b.CardKey], []),
            NormalCombatPotionRequirement.MustDrop, ModelKeySetFilter.Empty, null, null);
        check(window.Legacy(legacy, out int battle) == SearchDisposition.Match && battle == 1, "legacy joint battle");
        receipts.Legacy(legacy, battle, window[battle]);
        check(receipts.Finish() is [.., { Battle: 1, Position: 1, Entry: "BODY_SLAM" }] more && more.Length == 7,
            "legacy proof adds only the other requested card without repeating the same potion or card");
    }
}
