using System.IO.Compression;
using System.Text.Json;
using Godot;
using HarmonyLib;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class WorkbenchSeedVerificationChecks
{
    public static async Task<int> RunAsync()
    {
        const string hit = "000000000111";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("WorkbenchSeed", "0.115.0");
        var version = runtime.Detection.NormalizedVersion;
        string opening = version.StartsWith("0.111.", StringComparison.Ordinal) ? "CURSED_PEARL" : "NUTRITIOUS_OYSTER";
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Missing ordinary data");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
        store.SetSkipExactValidation(true);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        int checks = 0;
        var text = JsonUiTextProvider.CreateUi13("en");
        void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException("WorkbenchSeed: " + reason);
            checks++;
        }
        string OpenReason(Node root)
        {
            var button = root.FindChildren("*", "Button", owned: false).OfType<Button>()
                .Single(b => b.Text == text.Get("workflow.validation_reason") && b.IsVisibleInTree());
            button.EmitSignal(BaseButton.SignalName.Pressed);
            var label = (Label)button.GetParent().GetChild(button.GetIndex() + 1);
            Check(label.IsVisibleInTree() && label.Text.Length > 0 && !label.Text.Contains(text.Get("workflow.incomplete_detail")) &&
                !label.Text.Contains(text.Get("workflow.mismatch.unknown")), "specific mismatch reason: " + label.Text);
            return label.Text;
        }
        foreach (var locale in new[] { text, JsonUiTextProvider.CreateUi13("zh") })
        {
            string Why(string issue) => SearchMismatchText.Describe(locale, issue);
            Check(Why("") == locale.Get("workflow.mismatch.unknown") && Why("FutureReason") == Why("") &&
                Why("Validation.NoMatch") != locale.Get("workflow.incomplete_detail"), "legacy miss without recorded details");
            foreach (var (verdict, reasonCode, expected) in new[]
            {
                (SearchDisposition.NoMatch, "", Why("")),
                (SearchDisposition.Unknown, "Party.NoJointOpeningWitness", locale.Get("workflow.incomplete_detail")),
                (SearchDisposition.Unknown, "NoEligibleUnpinnedRewardRoute", locale.Get("workflow.reward_opening_unverified")),
                (SearchDisposition.Unknown, "NeutralRewardOpeningImpactUnknown", locale.Get("workflow.reward_opening_impact_unknown")),
                (SearchDisposition.NoMatch, "AllOpeningsChangeCombatRewards", locale.Get("workflow.reward_opening_all_changed")),
                (SearchDisposition.NoMatch, "NoEligiblePinnedRewardRoute", locale.Get("workflow.mismatch.eligible"))
            })
            {
                var row = new VBoxContainer();
                try
                {
                    SearchResultValidationDisplay.AddReason(row, new PersistedSearchResult { ValidationDisposition = verdict,
                        ValidationIssue = reasonCode, RewardOpenings = [new(null, "RELIC:LARGE_CAPSULE", [])] },
                        WorkspacePalette.Canonical, locale);
                    row.GetChildren().OfType<Button>().Single(b => b.Text == locale.Get("workflow.validation_reason"))
                        .EmitSignal(BaseButton.SignalName.Pressed);
                    Check(row.GetChildren().OfType<Label>().Single().Text == expected,
                        "a rejected or unconfirmed result explains its own status without recommending an opening: " + reasonCode);
                }
                finally { row.Free(); }
            }
            Check(Why("Party.NoJointOpeningWitness").Contains(locale.Get("workflow.mismatch.no_samples")),
                "old joint rejection has no branch-specific proof");
            // 0.115.0, 000000000000, Silent + Ironclad, P2 wants Body Slam
            // and Swift Potion in fight six. Only one sample changes rewards.
            const string split = "Party.NoJointOpeningWitness\n" +
                "route=P2/reward.route.bc51958f8ef233b8;disposition=NoMatch;reason=CombatCardRewardSequenceRejected\n" +
                "route=P2/RELIC:LARGE_CAPSULE;disposition=NoMatch;reason=AllOpeningsChangeCombatRewards";
            Check(Why(split) == locale.Get("workflow.mismatch.joint") + "\n" +
                locale.Format("workflow.mismatch.branch", "P2 · " + locale.Get("workflow.mismatch.cards")) + "\n" +
                locale.Format("workflow.mismatch.branch", "P2 · " + locale.Get("workflow.mismatch.changes_rewards")) &&
                Why("AllOpeningsChangeCombatRewards") == locale.Get("workflow.reward_opening_all_changed"),
                "a party branch cannot reject every opening on the seed");
            foreach (string reason in new[] { "NoOpeningRouteMatched", "NoNormalCombatRewardRouteMatched" })
                Check(Why("Party.NoJointOpeningWitness\nroute=P1/A;disposition=NoMatch;reason=" + reason) ==
                    locale.Get("workflow.mismatch.joint") + "\n" + locale.Format("workflow.mismatch.branch",
                        "P1 · " + locale.Get("workflow.mismatch.branch_rejected")), "keep a nested rejection local");
            const string branches = "NoOpeningRouteMatched\r\nroute=A;disposition=NoMatch;reason=BonesAcquisitionOrderMismatch\r\n" +
                "route=B;disposition=Unknown;reason=BannedFinalCurse\nroute=C;disposition=NoMatch;reason=GroupedCapsuleMultisetMismatch";
            string mixed = Why(branches);
            Check(mixed == locale.Get("workflow.mismatch.opening") + "\n" +
                locale.Format("workflow.mismatch.branch", locale.Get("workflow.mismatch.order")) + "\n" +
                locale.Format("workflow.mismatch.branch", locale.Get("workflow.mismatch.contents")),
                "opening samples must stay local and skip unresolved observations: " + mixed);
            Check(Why("EventSequenceSlotRejected:Act2:3") == locale.Format("workflow.mismatch.act", 2,
                    locale.Format("workflow.mismatch.position", 3)) &&
                Why("EventSequenceConditionRejected:Act2:3") == locale.Format("workflow.mismatch.act", 2,
                    locale.Get("workflow.mismatch.event")) &&
                Why("Party.InitialOffers:P2") == "P2 · " + locale.Get("workflow.mismatch.offers") &&
                Why("MerchantPotion.Rejected:0\nsource=P2;character=CHARACTER:IRONCLAD") ==
                    "P2 · " + locale.Get("workflow.mismatch.shop_potion"), "only display recorded seat and ordinal");
        }
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        string? LastCheck() => store.CaptureSeedCheckFeedbackJson([]);
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Click(string name)
        {
            var button = Named<Button>(name);
            Check(!button.Disabled && button.IsVisibleInTree(), "action available " + name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        async Task Settle(int frames = 6)
        {
            for (int i = 0; i < frames; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        async Task Navigate(string field)
        {
            Field<Button>(field).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
        }
        var roles = new[] { BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad };
        var fight = SearchQuery.Empty with
        {
            OpeningRoute = new(new("RELIC", opening)),
            CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, new("CARD", "BODY_SLAM")]),
            CombatPotionRewards = new(6, CombatRewardSequenceOrderMode.Ordered, Enumerable.Range(1, 6)
                .Select(i => new CombatPotionRewardSlotSearchCondition(i == 6 ? CombatPotionSlotRequirement.DropSpecific :
                    CombatPotionSlotRequirement.Neutral, i == 6 ? new("POTION", "SWIFT_POTION") : null)).ToArray())
        };
        var draft = new WorkbenchSearchDraft(roles[0], 0, SearchQuery.Empty with
        {
            Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty) { Conditions = fight }]
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId, Mode = WorldGameMode.Multiplayer,
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
            Players = roles.Select((role, slot) => new WorkbenchPlayerDraft(slot, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
        };
        string Code(WorkbenchSearchDraft request)
        {
            var now = DateTimeOffset.UnixEpoch;
            return SearchPresetShare.Encode(new("test", SearchPresetSource.Temporary, "test", "", request.Character, 0,
                request, SearchQueryProjection.CountConditions(request.Query), [], SearchPresetProbabilitySnapshot.Unavailable(now),
                SearchPresetProvenance.Unknown(version, now), now));
        }
        try
        {
            await Navigate("_search");
            var frame = Field<QueryWorkbenchFrame>("_references");
            string State() => JsonSerializer.Serialize(new { store.Cursor, store.Workspace.QueryHistory, store.Workspace.Results,
                store.Workspace.ResultProgress, store.Preferences.SkipExactValidation });
            string saved = State();
            Check(frame.FindChild("SeedCheckInput", owned: false) is null, "no standalone checker");
            await Navigate("_seeds");
            var library = Field<SeedLibraryCanvas>("_seedLibrary");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            string code = Code(draft);
            string pair = SearchPresetShare.WithSeed(hit, draft);
            Check(pair == hit + "\n" + code && SearchPresetShare.ReadClipboard(code, "en").Seed is null &&
                SearchPresetShare.ReadClipboard("12_12_2026\r\n" + code, "en").Seed == "12_12_2026" &&
                SearchPresetShare.ReadClipboard("RT2P2-X\n" + code, "en").Seed == "RT2P2-X" &&
                SearchPresetShare.ReadClipboard(code.Insert(30, "\n"), "en").Seed is null &&
                SearchPresetShare.ReadClipboard("oix\n" + code, "en").Seed == "01X",
                "an example leaves the original share code independent and preserves daily and short seeds");
            async Task Preview(string example, string seed)
            {
                library.PreviewSharedPreset(example);
                await Settle(18);
                for (int i = 0; i < 150 && !library.IsPresentationReady; i++) await Settle(1);
                Check(Named<Label>("SharedSeedStatus").Text.StartsWith(seed + " · ") &&
                    library.FindChild("AnalyzeSharedSeed", owned: false) is null, "fresh example awaits a check");
            }
            async Task CheckPreview(string expected)
            {
                Click("CheckSharedSeed");
                await Settle(8);
                for (int i = 0; i < 300 && (!library.IsPresentationReady ||
                    library.FindChild("AnalyzeSharedSeed", owned: false) is not Button); i++) await Settle(1);
                Check(Named<Label>("SharedSeedStatus").Text.Contains(expected), "example verdict " + Named<Label>("SharedSeedStatus").Text);
            }
            var previous = JsonSerializer.Serialize(frame.CaptureDraft().WithoutCapturedAuthority());
            var legacyParty = draft with { Query = draft.Query with { Players = [draft.Query.Players[0],
                new(1, ModelKeySetFilter.Empty) { SelectedOption = new(new("RELIC", opening),
                    Core.Effects.PartyNeowIntent.PremiseOnly, []) }] }, ObservationVersion = Core.Effects.PartyNeowAdmission.ObservationVersion };
            await Preview(SearchPresetShare.WithSeed(hit, legacyParty), hit);
            await CheckPreview("Matches now");
            // A completed check can lack a verdict for this seed. The library then
            // shows Unknown without a seat snapshot, even after a previous Match.
            var originalCheck = library.CheckSavedSeeds;
            try
            {
                library.CheckSavedSeeds = (_, _, _, _) => Task.FromResult(new Dictionary<string, PersistedSearchResult>());
                string? previousReceipt = LastCheck();
                Click("CheckSharedSeed");
                for (int i = 0; i < 180 && LastCheck() == previousReceipt; i++) await Settle(1);
                using var unknown = JsonDocument.Parse(LastCheck()!);
                var row = unknown.RootElement;
                Check(row.GetProperty("ValidationDisposition").GetString() == "Unknown" &&
                    row.GetProperty("ValidationIssue").GetString() == "SavedSeedResultMissing" &&
                    !row.GetProperty("ContextAvailable").GetBoolean() && !row.TryGetProperty("Context", out _),
                    "missing check keeps its cause without borrowing the prior seat snapshot");
            }
            finally { library.CheckSavedSeeds = originalCheck; }
            Check(SearchQueryProjection.CountConditions(SearchQuery.Empty with
            {
                CombatCardRewards = new(2, CombatRewardSequenceOrderMode.Ordered, [null, null]),
                CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new(CombatPotionSlotRequirement.Neutral, null)])
            }) == 0 && SearchQueryProjection.CountConditions(SearchQuery.Empty with
            {
                LegacyCombatRewardConstraints = [new(1, ModelKeySetFilter.Empty,
                    NormalCombatPotionRequirement.Any, ModelKeySetFilter.Empty, 10, null)]
            }) > 0, "empty reward slots and a legacy gold-only condition differ");
            await Preview(pair, hit);
            Click("CheckSharedSeed");
            await Settle(1);
            await Preview("000000000000\r\n" + code, "000000000000");
            await CheckPreview("Ruled out now");
            using (var rejected = JsonDocument.Parse(LastCheck()!))
            {
                var row = rejected.RootElement;
                string issue = row.GetProperty("ValidationIssue").GetString()!;
                string detail = OpenReason(library.FindChild("LibraryDetailPanel", owned: false));
                Check(detail == SearchMismatchText.Describe(text, issue) && detail.Contains("P2"),
                    "shared verdict explains the rejected seat: " + issue + " / " + detail);
                Console.WriteLine("SHARED_MISMATCH " + detail.Replace('\n', ' '));
                Check(row.GetProperty("Source").GetString() == "SharePreview" &&
                    row.GetProperty("Seed").GetString() == "000000000000" &&
                    row.GetProperty("ValidationDisposition").GetString() == "NoMatch" &&
                    row.GetProperty("ValidationIssue").GetString()!.Length > 0, "current shared rejection and reason");
            }
            await Preview(pair, hit);
            await CheckPreview("Matches now");
            string? sharedReceipt = (library.FindChild("CombatRewardMatch", owned: false) as Label)?.Text;
            Check(sharedReceipt is { } && sharedReceipt.Contains("P2 · Battle 6 · Card 1 ") &&
                sharedReceipt.Contains(" + "), "the checked share shows the original card position and potion");
            Click("AnalyzeSharedSeed");
            await Settle(10);
            var shared = Field<AnalysisPage>("_predictor");
            Check(shared.IsVisibleInTree() && shared.LastFacts?.CanonicalSeed == hit &&
                shared.LastRequest is { PlayerSlotIndex: 1, CombatRewardProjectionRequest.BattleCount: 6 } &&
                Named<Label>("Battle6Goals").Text.Contains("→ Card 1") && State() == saved &&
                JsonSerializer.Serialize(frame.CaptureDraft().WithoutCapturedAuthority()) == previous,
                "check and analyze a received example without replacing the receiver's draft, cursor or history");
            string checkedHit = LastCheck()!;
            var page = Field<AnalysisPage>("_predictor");
            var controller = Field<AnalysisPageController>("_predictorController");
            Check(page.LastRequest is { PlayerSlotIndex: 1, CombatRewardProjectionRequest.BattleCount: 6 } &&
                page.LastFacts?.CanonicalSeed == hit && Named<Control>("Battle6Outcome").IsVisibleInTree(), "P2 preview and battle range");
            var route = page.LastFacts!.CombatRewards!.Routes.Single(r => r.RouteGroupId == page.PreferredRewardRouteGroupId);
            Check(route.RepresentativeContinuation.Route.RootRelicKey.Entry == opening &&
                route.Battles[5].Cards[0].CardKey.Entry == "BODY_SLAM", "same opening and sixth reward");
            string notOffered = new[] { "NUTRITIOUS_OYSTER", "CURSED_PEARL", "ARCANE_SCROLL", "KALEIDOSCOPE", "LEAFY_POULTICE" }
                .First(key => !page.LastFacts.Neow!.Choices.Any(c => c.RelicKey.Entry == key));
            var origin = controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext());
            Check(origin.Provenance is { ValidationDisposition: SearchDisposition.Match, RecordedEnvironment: not null } &&
                origin.Draft != null && origin.Association?.QueryKey == QueryHistoryIdentity.Key(origin.Draft), "attached conditions");
            Click("FavoritePredictionSeed");
            var note = (SeedLibraryNoteOverlay)AccessTools.Field(library.GetType(), "_note").GetValue(library)!;
            ((Button)AccessTools.Field(note.GetType(), "_save").GetValue(note)!).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var entry = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []).GetAll().Single(e => e.Seed == hit);
            Check(entry.SavedQueries.Count == 1 && entry.ResultProvenance?.RecordedEnvironment is not null &&
                entry.ResultProvenance.RewardHits is [{ Battle: 6, Player: 2, Position: 1 }, { Entry: "SWIFT_POTION" }] &&
                Code(SeedLibraryStore.ReadSavedQuery(entry.SavedQueries.Single().Value)) == code, "favorite preserves shareable conditions without history");
            await Navigate("_seeds");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Favorites);
            await Settle(20);
            for (int i = 0; i < 180 && !library.IsPresentationReady; i++) await Settle(1);
            Click("LibraryOriginalRecord");
            await Settle(12);
            Check(LastCheck() == checkedHit, "automatic recheck of a single favorite leaves the manual receipt intact");
            Check(library.FindChild("CombatRewardMatch", owned: false) is Label savedReceipt &&
                savedReceipt.Text == sharedReceipt, "original favorite displays the saved check even without search history");
            Check(Named<Button>("CopyFavoriteConditions1").IsVisibleInTree() && Named<Button>("CopyFavoriteExample1").IsVisibleInTree() &&
                library.FindChild("CopyFavoriteExample2", owned: false) is null, "one standalone favorite still exposes its own conditions");
            Click("LoadFavoriteConditions1");
            await Settle();
            Check(frame.IsVisibleInTree() && Code(frame.CaptureDraft().ForExecution()) == code,
                "reuse those conditions after the original search is gone");
            await Navigate("_seeds");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            library.PreviewSharedPreset(code);
            await Settle(20);
            Check(library.FindChild("SharedSeedStatus", owned: false) is null, "a standalone preset never inherits a seed");
            Click("UseLibraryPreset");
            await Settle();
            Check(frame.CaptureDraft() is { Players.Count: 2, UseFullUnlocks: true }, "shared roster");
            var missing = fight with { OpeningRoute = new(new("RELIC", notOffered)) };
            await Navigate("_seeds");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            const string miss = "000000000000";
            await Preview(miss + "\n" + code, miss);
            var previewRow = library.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("selected").AsBool()).GetMeta("entry_id").AsString();
            Click("SaveSharedPreset");
            await Settle(20);
            for (int i = 0; i < 150 && !library.IsPresentationReady; i++) await Settle(1);
            Check(!new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []).GetAll().Any(e => e.Seed == miss),
                "saving just the filters doesn't save the seed");
            library.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("entry_id").AsString() == previewRow).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            for (int i = 0; i < 150 && !library.IsPresentationReady; i++) await Settle(1);
            await CheckPreview("Ruled out now");
            Click("FavoriteSharedSeed");
            ((Button)AccessTools.Field(note.GetType(), "_save").GetValue(note)!).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var received = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []).GetAll().Single(e => e.Seed == miss);
            Check(received.ResultProvenance is { ValidationDisposition: SearchDisposition.NoMatch, RecordedEnvironment: not null } &&
                Code(SeedLibraryStore.ReadSavedQuery(received.SavedQueries.Single().Value)) == code,
                "saving the received example preserves its filters and mismatch without installing a search result");
            Check(State() == saved && !store.Runtime.HasSearchInFlight, "checks never start or replace a search");
            // One seed can be checked from the library even when its conditions
            // cannot be reconstructed by the editor. Exercise both paths.
            if (version is "0.114.0" or "0.115.0")
            {
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                const string seed = "000000000552";
                var cards = "PYRE IMPERVIOUS DISMANTLE TANK BREAKTHROUGH SECOND_WIND CINDER".Split(' ')
                    .Select(id => new ModelKey("CARD", id)).ToArray();
                const TransformationAggregatePredicate remaining = TransformationAggregatePredicate.ContainsMultisetAndRemainingRare;
                var requirement = SearchQuery.Empty with
                {
                    AllowAnyCombatRewardOpening = true,
                    CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new("CARD", "SWORD_BOOMERANG")]),
                    AncientBranches = [new(3, new("EVENT", "DARV"), [new("RELIC", "PANDORAS_BOX")], [])],
                    TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any, false, false,
                        false, remaining, 0, cards)
                    {
                        AncientAct = 3, AncientSource = TransformationAncientSource.PandorasBox, PandoraAutomaticCount = 9,
                        ResultRequirements = [new(["A.PANDORAS_BOX"], remaining, 0, cards)]
                    }
                };
                var box = draft with { Query = draft.Query with
                    { Players = [draft.Query.Players[0], draft.Query.Players[1] with { Conditions = requirement }] } };
                await Preview(SearchPresetShare.WithSeed(seed, box), seed);
                await CheckPreview("Matches now");
                Click("UseLibraryPreset");
                await Settle();
                Check(frame.IsVisibleInTree(), "load the same party request in Search");
                async Task Select(string name)
                {
                    Click(name);
                    await Settle();
                }
                await Select("SearchPlayer1");
                await Select("SearchCategory_transform");
                var panel = Named<Control>("PartyTransformationEditor");
                T Inside<T>(string name) where T : Node => panel.FindChild(name, owned: false) as T
                    ?? throw new InvalidOperationException(name);
                async Task Choose(string name)
                {
                    var button = Inside<Button>(name);
                    Check(button.IsVisibleInTree() && !button.Disabled, name);
                    button.EmitSignal(BaseButton.SignalName.Pressed);
                    await Settle();
                }
                TransformationAggregateCondition? Target() => frame.CaptureDraft().Query.Players[1].Conditions.TransformationAggregate;
                bool Original() => Target() is { Predicate: remaining, PandoraAutomaticCount: 9, PandoraCountOverride: null } t &&
                    t.TargetMultiset.SequenceEqual(cards);
                Check(Original() && Inside<Button>("TransformationObjective2").IsVisibleInTree() &&
                    !panel.FindChildren("TransformationSourceToggle_*", "Button", owned: false)
                        .Any(node => node.Name.ToString() != "TransformationSourceToggle_A_PANDORAS_BOX"),
                    "a named multiset with a rare remainder belongs to the selected gift in Combinations");
                async Task CheckCurrent(SearchDisposition expected)
                {
                    var request = frame.CaptureDraft().ForExecution();
                    var result = await frame.CheckSavedSeeds(request, QueryHistoryIdentity.Key(request), [seed], CancellationToken.None);
                    Check(result[seed].ValidationDisposition == expected, "saved party conditions " + expected);
                }
                await CheckCurrent(SearchDisposition.Match);
                await Select("SearchPlayer0");
                Check(Original() && panel.FindChild("TransformationObjective2", owned: false) is null,
                    "P1 cannot edit P2's target");
                await Select("SearchPlayer1");
                await Choose("TransformationObjective0");
                Inside<MapQuantityInput>("TransformationRareCount").Value = 5;
                Check(Target() is { Predicate: TransformationAggregatePredicate.RareCountAtLeast, MinimumRareCount: 5 },
                    "a minimum applies only to the active source");
                await CheckCurrent(SearchDisposition.NoMatch);
                await Choose("TransformationObjective1");
                Inside<MapQuantityInput>("TransformationCardsRareCount").Value = 2;
                Check(Target() is { Predicate: TransformationAggregatePredicate.ContainsMultisetAndRareCount,
                    MinimumRareCount: 2, TargetMultiset.Count: 7 }, "named copies and total rare count are independent");
                await Choose("TransformationObjective2");
                var snapshot = frame.CaptureDraft();
                frame.ApplyPreset(SearchPresetShare.Decode(Code(snapshot)) with { Workbench = snapshot.ToPresetIntent() });
                await Settle();
                await Select("SearchPlayer1");
                await Select("SearchCategory_transform");
                Check(Original(), "restore with an editor snapshot");
                await Select("ClearCategoryConditions");
                Check(Target() is null && frame.CaptureDraft().Query.Players[1].Conditions.AncientBranches
                    .Any(branch => branch.Act == 3 && branch.OptionAny.Any(key => key.Entry == "PANDORAS_BOX")),
                    "clearing the combination keeps the relic selection");
                frame.UndoClearConditions(); await Settle();
                Check(Original(), "undo restores the same seven targets");
                await Choose("TransformationSourceToggle_A_PANDORAS_BOX");
                Check(Target() is null, "release suspends the combined goal");
                await Choose("TransformationSourceToggle_A_PANDORAS_BOX");
                Check(Original(), "taking over again recovers the last goal");
                frame.ClearAllConditions(); await Settle();
                Check(Target() is null, "clear all also clears the party combination");
                frame.UndoClearConditions(); await Settle();
                Check(Original(), "undo all also restores the combination");
            }
            // A batch, a shared check and a later editor draft have three distinct owners.
            await Navigate("_search");
            store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
            store.Preferences.SearchMode = "CPU";
            var batchDraft = new WorkbenchSearchDraft(roles[1], 10, SearchQuery.Empty with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones)
            }, AncientOptionConditionProfile.BroadDefault)
            {
                Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
                GameVersion = version, Profile = runtime.Profile.ProfileId
            };
            await store.Runtime.StartAsync(batchDraft, runtime, 1, 1, tree);
            string batchId = store.ResultBatch!.Start!.BatchId;
            for (int i = 0; i < 500 && store.Runtime.HasSearchInFlight; i++) await Settle(1);
            Check(!store.Runtime.HasSearchInFlight, "CPU batch completed");
            await Navigate("_seeds");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            await Preview(pair, hit);
            await CheckPreview("Matches now");
            string receipt = LastCheck()!;
            await Navigate("_search");
            frame.ApplyPreset(SearchPresetShare.Decode(Code(draft with { Query = draft.Query with
            {
                Players = [draft.Query.Players[0], draft.Query.Players[1] with { Conditions = missing }]
            } })));
            await Settle();
            string beforeExport = State();
            var capture = (FeedbackBundleRequest)AccessTools.Method(typeof(WorkspaceShell), "CaptureFeedbackRequest").Invoke(shell, null)!;
            var bundle = await Task.Run(() => FeedbackBundle.Export(capture with { OutputDirectory = Path.Combine(directory, "feedback") }));
            using var zip = ZipFile.OpenRead(bundle.Path);
            JsonElement Read(string file)
            {
                using var stream = zip.GetEntry(file)!.Open();
                return JsonSerializer.Deserialize<JsonElement>(stream);
            }
            var batch = Read("search-evidence.json").GetProperty("LatestAttempt");
            var check = Read("seed-check-evidence.json");
            var editor = Read("current-editor.json");
            Check(batch.GetProperty("BatchId").GetString() == batchId && batch.GetProperty("Request").GetProperty("Ascension").GetInt32() == 10 &&
                Read("prediction-inputs/search.json").GetProperty("CorrelationId").GetString() == batchId, "original batch and its inputs");
            var players = check.GetProperty("Context").GetProperty("Players");
            Check(check.GetProperty("Source").GetString() == "SharePreview" && check.GetProperty("Seed").GetString() == hit &&
                check.GetProperty("ValidationDisposition").GetString() == "Match" && check.GetProperty("PublishedUtc").GetDateTimeOffset() <= DateTimeOffset.UtcNow &&
                players.GetArrayLength() == 2 && players[1].GetProperty("UnlockSource").GetString() == "AssumedFullyUnlocked" &&
                players[1].GetProperty("UnlockedEpochs").GetArrayLength() > 0 &&
                players[1].GetProperty("EncountersSeen").EnumerateArray().Select(id => id.GetString()).SequenceEqual(
                    data.FullUnlocks().EncountersSeen.Select(id => new ModelKey(id.Category, id.Entry).Serialized)) &&
                check.GetProperty("Request").GetProperty("Query").Deserialize<SearchQuery>(SearchFeedbackAttempt.Json)!
                    .Players[1].Conditions.OpeningRoute?.RouteRelicKey.Entry == opening, "checked share with its opening and actual seats");
            Check(editor.GetProperty("Query").GetProperty("Players")[1].GetProperty("Conditions")
                .GetProperty("OpeningRoute").GetProperty("RouteRelicKey").GetProperty("Entry").GetString() == notOffered,
                "later editor uses its own opening");
            Check(State() == beforeExport && LastCheck() == receipt, "export leaves the check and search progress untouched");
            Console.WriteLine($"SEED_CHECK_FEEDBACK_PASS batch={batchId} share={hit} B={opening} C={notOffered} zip={bundle.Path}");
            Console.WriteLine($"WORKBENCH_SEED_PASS checks={checks} game={version} P2={hit} opening={opening} absent={notOffered} favorite=true cursor=unchanged");
            return 0;
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
    }
}
