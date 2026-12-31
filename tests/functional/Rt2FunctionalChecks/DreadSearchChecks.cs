using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class DreadSearchChecks
{
    public static async Task<int> RunAsync()
    {
        const string seed = "000000000001";
        string version = NativeGameFixture.GameVersionOr("0.115.0");
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("DreadSearch", version);
        if (!Enum.TryParse<GameMode>("Dread", out var mode)) throw new NotSupportedException("Dread not installed");
        int checks = 0;
        void Check(bool ok, string detail)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("DreadSearch: " + detail);
        }
        var characters = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
        var known = (HashSet<ModelId>)SaveManager.Instance.Progress.DiscoveredActs;
        known.UnionWith(ModelDb.ActsByIndex.SelectMany(a => a).Select(a => a.Id));
        WorkbenchSearchDraft Draft(bool party, string second) => new(characters[0], 10, SearchQuery.Empty with
        {
            CustomRun = new("Dread", []),
            VariantBossBranches = [new(3, new("ACT", "GLORY"), ModelKeySetFilter.Empty,
                new([new("ENCOUNTER", second)], [], []), true)],
            StandardMapRoutes = [new(1, [new([StandardMapRoomType.Elite])])],
            LegacyNeow = party ? LegacyNeowSemanticConstraints.Empty : LegacyNeowSemanticConstraints.Empty with
                { NeowRelics = new([new("RELIC", "GOLDEN_PEARL")], [], []) },
            Players = party ? [new(0, ModelKeySetFilter.Empty), new(1, new([new("RELIC", "PHIAL_HOLSTER")], [], []))] : []
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
            Mode = party ? WorldGameMode.Multiplayer : WorldGameMode.Singleplayer,
            Environment = SeedSearchEnvironment.Compatible, UseFullUnlocks = true,
            Players = party ? characters.Select((c, i) => new WorkbenchPlayerDraft(i, c,
                UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")).ToArray() : []
        };
        var solo = Draft(false, "QUEEN_BOSS");
        var duo = Draft(true, "AEONGLASS_BOSS");
        SearchPreparationResult Prepare(WorkbenchSearchDraft request) =>
            SearchPreparationCompiler.Compile(request.Compile(runtime, out _), new(seed, 1, 1, 1));
        (PreparedSearch Plan, SearchCandidate Hit) Evaluate(WorkbenchSearchDraft request, bool match)
        {
            var preparation = Prepare(request);
            var plan = preparation.Plan ?? throw new InvalidOperationException(preparation.Issue);
            var hit = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed)).ToCandidate(plan, seed);
            Check(hit.ValidationDisposition == (match ? SearchDisposition.Match : SearchDisposition.NoMatch),
                $"seats={request.Players.Count} expected match={match} actual={hit.ValidationDisposition}");
            return (plan, hit);
        }
        static string Graph(MapPrediction map) => string.Join("|", map.Points.OrderBy(p => p.Position.Row)
            .ThenBy(p => p.Position.Column).Select(p => $"{p.Position},{p.Type},{p.CanBeModified}>" +
                string.Join(",", p.Children.OrderBy(c => c.Row).ThenBy(c => c.Column))));
        string firstWeak = "", firstEvent = "";
        var liveCases = new List<(SeedLibraryContext Context, LiveRunPredictionPremises Premises)>();
        async Task<string> Native(bool party, bool hunter = false)
        {
            var roster = characters.Take(party ? 2 : 1).Select((key, i) => Player.CreateForNewRun(
                ModelDb.AllCharacters.Single(c => c.Id.Entry == key.Entry), UnlockState.all, (ulong)(i + 1))).ToArray();
            var acts = ActModel.GetRandomList(new Rng(StringHelper.GetDeterministicHashCode(seed), "act_selection"),
                new UnlockState(roster.Select(p => p.UnlockState)), party).Select(a => a.ToMutable()).ToArray();
            ModifierModel[] modifiers = hunter
                ? [ModelDb.Modifier<MegaCrit.Sts2.Core.Models.Modifiers.Flight>().ToMutable(),
                   ModelDb.Modifier<MegaCrit.Sts2.Core.Models.Modifiers.BigGameHunter>().ToMutable()] : [];
            var run = (RunState)typeof(RunState).GetMethod(nameof(RunState.CreateForNewRun))!.Invoke(null,
                [roster, acts, modifiers, mode, hunter, 10, seed])!;
            var manager = RunManager.Instance;
            TestMode.IsOn = true;
            manager.SetUpTest(run, new NetSingleplayerGameService(), shouldSave: false);
            try
            {
                TestMode.IsOn = false;
                Check(!manager.ShouldApplyTutorialModifications(), "Dread custom skips tutorial room substitutions");
                manager.GenerateRooms();
                var context = WorkspaceShell.CaptureRunPredictionContext(run, version, runtime.Profile.ProfileId,
                    roster[^1].NetId, new PredictorContextDocument());
                liveCases.Add((context, LiveRunPredictionPremises.Capture(run)));
                TestMode.IsOn = true;
                if (!party && !hunter)
                {
                    firstWeak = run.Acts[0].GetRoomsDebug().normalEncounters[0].Id.Entry;
                    // WarHistorianRepy.IsAllowed is always false. The query
                    // addresses the eligible sequence, not the raw shuffled list.
                    firstEvent = run.Acts[1].GetRoomsDebug().events.First(e => e.Id.Entry != "WAR_HISTORIAN_REPY").Id.Entry;
                }
                Check(run.Acts[2].BossEncounter.Id.Entry == "TEST_SUBJECT_BOSS" &&
                    run.Acts[2].SecondBossEncounter!.Id.Entry == (party ? "AEONGLASS_BOSS" : "QUEEN_BOSS"), "native bosses");
                var owner = roster[^1];
                var neow = ModelDb.Event<Neow>().ToMutable();
                await neow.BeginEvent(owner, null, false);
                Check(hunter ? neow.CurrentOptions.All(o => o.Relic is null) :
                    neow.CurrentOptions.Any(o => o.Relic!.Id.Entry == (party ? "PHIAL_HOLSTER" : "GOLDEN_PEARL")), "native offers");
                run.CurrentActIndex = 2;
                await manager.GenerateMap();
                var map = InRunMapSnapshot.Actual(run);
                // 0.113 sets Dominion after entering the act. Newer versions moved it before entry.
                if (typeof(Hook).GetMethod("BeforeActEntered") is { } before)
                    await (Task)before.Invoke(null, [run])!;
                int[] banes = roster.Select(p => p.Deck.Cards.Count(c => c.Id.Entry == "ASCENDERS_BANE")).ToArray();
                await Hook.AfterActEntered(run);
                Check(roster.Select(p => p.Deck.Cards.Count(c => c.Id.Entry == "ASCENDERS_BANE"))
                    .SequenceEqual(banes.Select(n => n + 1)), "Dread adds one Bane per seat on later act entry");
                AbstractModel? Dominion() => (AbstractModel?)typeof(RunState).GetProperty("Dominion")!.GetValue(run);
                Check(Dominion()?.Id.Entry == (party ? "AEONGLASS_DOMINION" : "QUEEN_DOMINION"), "second boss supplies Dominion");
                await Hook.BeforeRoomEntered(run, new CombatRoom(run.Act.BossEncounter.ToMutable(), run));
                Check(Dominion() == null, "Dominion ends at first boss");
                return Graph(map);
            }
            finally { manager.CleanUp(); TestMode.IsOn = false; }
        }
        var soloMap = await Native(false);
        var duoMap = await Native(true);
        var (soloPlan, _) = Evaluate(solo, true);
        Check(DreadSearchRules.CheckSetup(solo.Query.CustomRun!,
            RuntimeVersionCompatibility.Resolve("0.111.1").SemanticProfileId, 10, [soloPlan.Model.Authority])
            ?.FailureCode == "query.dread.version", "legacy games cannot confirm Dread");
        // Only the detected version changes. The same seed, roster and predicates still need a full match.
        const string provisional = "0.115.1";
        var fallback = runtime with
        {
            Detection = runtime.Detection with { RawVersion = provisional, NormalizedVersion = provisional },
            Compatibility = RuntimeVersionCompatibility.Resolve(provisional)
        };
        foreach (var draft in new[] { solo, duo })
        {
            var compiled = (draft with { GameVersion = provisional }).Compile(fallback, out _);
            var prepared = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1));
            Check(prepared.Plan is { } plan && DreadSearchRules.IsDread(compiled.NormalizedQuery.CustomRun) &&
                ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                    TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed)).Evaluation.Disposition == SearchDisposition.Match,
                $"provisional Dread {draft.Mode} {prepared.Issue}");
        }
        Evaluate(duo, true);
        Evaluate(Draft(true, "QUEEN_BOSS"), false);
        Evaluate(Draft(false, "AEONGLASS_BOSS"), false);
        var standard = solo with { Query = solo.Query with { CustomRun = new("Standard", []) } };
        Check(Evaluate(standard, true).Plan.Model.CompiledSearch.SemanticFingerprint !=
            soloPlan.Model.CompiledSearch.SemanticFingerprint, "custom mode identity");
        var oldLevel = solo with { Ascension = 7, Query = solo.Query with { VariantBossBranches = [] } };
        Check(Prepare(oldLevel).Issue == "query.dread.ascension", "do not upgrade old requests silently");
        Check(Prepare(solo with { Query = solo.Query with { CustomRun = new("Dread", [new("VINTAGE")]) } }).Issue ==
            "CustomRun.OrdinaryOpeningUnavailable", "a modifier still replaces the regular opening");
        Check(Prepare(solo with { Query = solo.Query with { CustomRun = new("Dread", [new("UNKNOWN_RULE")]) } }).Issue ==
            "CustomRun.UnsupportedModifier:UNKNOWN_RULE", "unknown modifier cannot fall back to Standard");
        Check(Prepare(solo with { Query = solo.Query with { OpeningRoute = new(new("RELIC", "GOLDEN_PEARL")) } }).Plan != null,
            "pure opening identity supported");
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed);
        SearchDisposition Compare(WorkbenchSearchDraft draft, string label)
        {
            var dread = Prepare(draft);
            var control = Prepare(draft with { Query = draft.Query with
                { CustomRun = draft.Query.CustomRun! with { BaseMode = "Standard" } } });
            if (dread.Plan is null || control.Plan is null)
                throw new InvalidOperationException(label + " admission " + dread.Issue + "/" + control.Issue);
            var actual = ProductionExactSearchEvaluator.EvaluateCandidate(dread.Plan.Model, input);
            var expected = ProductionExactSearchEvaluator.EvaluateCandidate(control.Plan.Model, input);
            var disposition = actual.Evaluation.Disposition;
            Check(disposition is SearchDisposition.Match or SearchDisposition.NoMatch &&
                disposition == expected.Evaluation.Disposition,
                label + " " + disposition + "/" + actual.FailureCode + " vs " + expected.Evaluation.Disposition + "/" + expected.FailureCode);
            Console.WriteLine($"DREAD_COMPARE {label} seed={seed} seats={Math.Max(1, draft.Players.Count)} result={disposition} {actual.FailureCode}");
            return disposition;
        }
        var hunter = solo with { Query = solo.Query with { LegacyNeow = LegacyNeowSemanticConstraints.Empty,
            CustomRun = new("Dread", [new("FLIGHT"), new("BIG_GAME_HUNTER")]) } };
        string hunterMap = await Native(false, hunter: true);
        Check(hunterMap != soloMap && Compare(hunter, "hunter-flight") == SearchDisposition.Match, "native hunter graph differs");
        var hunterHit = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(hunter).Plan!.Model, input);
        Check(hunterHit.Evaluation.Evidence.Any(e => e.EvidenceCode.Value == "search.map.big-game-hunter" &&
            e.ChoicePolicyId == StandardMapExactEvaluator.FlightTravelPolicy), "both map rules on one witness");
        Compare(solo with { Query = solo.Query with { FirstActUnknownEventPrefixCount = 1 } }, "question-room");
        Compare(solo with { Query = solo.Query with
            { TreasureRelics = new(1, 1, TreasureRelicOrderMode.Ordered, [new("RELIC", "SHURIKEN"), null]) } }, "treasure");
        var duoParty = Prepare(duo).Plan!.Model.CompiledSearch.Context.Party!;
        var chest = PartyFirstChest.Predict(duoParty, input.RootHash, []);
        Check(chest.Offers.Length == 2, "duo chest available");
        var duoChest = duo with { Query = duo.Query with
            { TreasureRelics = TreasureRelicSearchCondition.SharedRow(chest.Offers.Select(k => (ModelKey?)k)) } };
        Check(Compare(duoChest, "shared-chest") == SearchDisposition.Match, "both identities from the same row");
        Console.WriteLine($"DREAD_CHEST seed={seed} shared={string.Join(",", chest.Offers.Select(k => k.Entry))}");
        Compare(duo with { Query = duo.Query with { Players = duo.Query.Players.Select(p => p with
            { Conditions = SearchQuery.Empty with { FirstActUnknownEventPrefixCount = p.Slot + 1 } }).ToArray() } },
            "party-question-rooms");
        var potions = new[] { CombatPotionSlotRequirement.DropAny, CombatPotionSlotRequirement.NoDrop }
            .Select(requirement => solo with { Query = solo.Query with { OpeningRoute = new(new("RELIC", "GOLDEN_PEARL")),
                CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new(requirement, null)]) } }).ToArray();
        var rolls = potions.Select(d => Compare(d, "pinned-potion")).ToArray();
        Check(rolls.Distinct().Count() == 2, "pinned opening cannot satisfy opposite potion requirements");
        var rewardHit = potions[Array.IndexOf(rolls, SearchDisposition.Match)];
        var queue = solo with { Query = solo.Query with
        {
            EncounterQueues = [new(1, EncounterQueueKind.Weak, SearchSequenceRangeMode.ExactSlot, 1, [new("ENCOUNTER", firstWeak)])],
            EventSequenceConstraints = [new(2, null, SearchSequenceRangeMode.FirstN, 1, new([new("EVENT", firstEvent)], [], []))]
        } };
        Check(Compare(queue, "native-encounter-event") == SearchDisposition.Match, firstWeak + "/" + firstEvent);
        Compare(solo with { Query = solo.Query with
            { AncientBranches = [new(2, new("EVENT", "TEZCATARA"), [new("RELIC", "TOASTY_MITTENS")], [])] } }, "ancient");
        Compare(solo with { Query = solo.Query with { EventResultConditions = [new(EventResultConditionKind.TrashHeapGrabCard,
            Core.Events.Beta111EventResultCatalog.TrashHeapGrabCards[0])] } }, "event-result");
        Compare(solo with { Query = solo.Query with { RelicShopSequenceConditions =
            [new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("RELIC", "BELT_BUCKLE")])] } }, "shop-exclusive");
        Compare(solo with { Query = solo.Query with { MerchantColorlessConditions =
            [new(1, MerchantColorlessSlot.Uncommon, Beta111MerchantColorlessAuthority.From(soloPlan.Model.Authority).UncommonPool[0])] } }, "shop-card");
        if (version is "0.114.0" or "0.115.0")
        {
            var vintage = potions.Select(d => d with { Query = SearchQuery.Empty with
                { CustomRun = new("Dread", [new("VINTAGE")]), CombatPotionRewards = d.Query.CombatPotionRewards } }).ToArray();
            var outcomes = vintage.Select(d => Compare(d, "vintage-potion")).ToArray();
            Check(outcomes.Distinct().Count() == 2, "Vintage still checks potion requirements");
            var positive = vintage[Array.IndexOf(outcomes, SearchDisposition.Match)];
            var reward = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(positive).Plan!.Model, input)
                .Evaluation.Evidence.Single(e => e.Code == "CustomRun.CombatReward" && e.Ordinal == 1);
            var relic = reward.OrderedOptionKeys!.Single(k => k.Category == "RELIC");
            Check(Compare(positive with { Query = positive.Query with
                { CombatRelicRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [relic]) } },
                "vintage-relic-potion") == SearchDisposition.Match, "relic and potion share the same fight");
            var bottles = NormalMerchantPotionProjector.Project(input.RootHash, soloPlan.Model.Authority).Merchants[0].Slots;
            Check(Compare(solo with { Query = solo.Query with { MerchantPotionConditions =
                [new(1, 1, bottles[0].Key)] } }, "shop-potion") == SearchDisposition.Match, "first shop potion");
            var modified = solo with { Query = SearchQuery.Empty with
            {
                CustomRun = new("Dread", [new("DEADLY_EVENTS")]),
                MerchantRelicConditions = [new(2, 2, new("RELIC", "BOOK_OF_FIVE_RINGS")), new(2, 2, new("RELIC", "CAPTAINS_WHEEL"))]
            } };
            var shopInput = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, "000000000020");
            Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(modified).Plan!.Model, shopInput).IsMatch &&
                ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(modified with { Query = modified.Query with
                    { CustomRun = new("Dread", []) } }).Plan!.Model, shopInput).Evaluation.Disposition == SearchDisposition.NoMatch,
                "Deadly Events still changes Dread's second merchant");
            Console.WriteLine("DREAD_SHOP seed=000000000020 deadly=Match plain=NoMatch");
            var openingInput = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, "4CP88N3L2EHD");
            var mixed = duo with { Query = SearchQuery.Empty with
            {
                CustomRun = new("Dread", [new("DRAFT"), new("HOARDER"), new("SPECIALIZED"), new("ALL_STAR"),
                    new("CHARACTER_CARDS", "DEFECT")]),
                Players = duo.Query.Players.Select(p => new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty)
                {
                    Conditions = SearchQuery.Empty with
                    {
                        CustomOpeningCardGoals = [new("SPECIALIZED", false,
                            [new(new("CARD", p.Slot == 0 ? "FIGHT_ME" : "SNAKEBITE"), 15)])],
                        CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered,
                            [new ModelKey("CARD", p.Slot == 0 ? "BREAKTHROUGH" : "ACROBATICS")])
                    }
                }).ToArray()
            } };
            var partyOpening = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(mixed).Plan!.Model, openingInput);
            Check(partyOpening.IsMatch, "ordered party opening and first rewards " + partyOpening.FailureCode);
            var swapped = mixed with { Query = mixed.Query with { Players = mixed.Query.Players
                .Select(p => p with { Conditions = mixed.Query.Players[1 - p.Slot].Conditions }).ToArray() } };
            Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(swapped).Plan!.Model, openingInput)
                .Evaluation.Disposition == SearchDisposition.NoMatch, "swapped seats cannot pass");
            Console.WriteLine("DREAD_OPENING seed=4CP88N3L2EHD P1=FIGHT_ME+BREAKTHROUGH P2=SNAKEBITE+ACROBATICS swapped=NoMatch");
        }
        var locked = UnlockState.all.ToSerializable();
        locked.UnlockedEpochs.Remove("DREAD_EPOCH");
        var missing = duo with { UseFullUnlocks = false, Players = [duo.Players[0],
            duo.Players[1] with { Unlocks = locked, UnlockSource = "CapturedLobbySlot" }] };
        Check(Prepare(missing).Issue == "query.dread.locked:P2", "an unlocked host does not unlock another seat");
        Check(DreadSearchRules.CheckUnlocks([RequestUnlockEvidence.Unknown]) is
            { Disposition: SearchDisposition.Unknown, FailureCode: "query.dread.unread:P1" }, "unread is not locked");
        var unseen = UnlockState.all.ToSerializable();
        unseen.EncountersSeen.Clear();
        Evaluate(solo with { UseFullUnlocks = false, SoloLobbyUnlocks = unseen }, true);
        if (OrdinarySearchData.TryGet(version, out _))
        {
            Evaluate(solo with { Environment = SeedSearchEnvironment.Ordinary }, true);
            Evaluate(duoChest with { Environment = SeedSearchEnvironment.Ordinary }, true);
            Evaluate(hunter with { Environment = SeedSearchEnvironment.Ordinary }, true);
        }
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        // The one-result target below is a Pro control in 1.7.
        store.SetProfessionalInterface(true);
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        store.SetWorkbenchSearchMode("CPU");
        store.SetSearchWorkerBudget(1);
        store.SetSkipExactValidation(false);
        foreach (var section in new[] { RecordDisplayPage.Results, RecordDisplayPage.History, RecordDisplayPage.Favorites })
            store.SetDisplayRange(section, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Press(string name) => Named<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        void Navigate(string name) => Field<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        void Select(string name, int index)
        {
            var control = Named<OptionButton>(name);
            control.Select(index);
            control.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        }
        async Task Settle()
        {
            for (int n = 0; n < 8; n++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        async Task Library(SeedLibraryCanvas.LibrarySection section, string id, bool returning = false)
        {
            Navigate("_seeds");
            var canvas = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            canvas.ShowSection(section);
            await Settle();
            for (int i = 0; i < 80 && !canvas.IsPresentationReady; i++) await Settle();
            var item = canvas.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("entry_id").AsString() == id);
            if (returning) Check(item.GetMeta("selected").AsBool(), "retained row " + section);
            else item.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            for (int i = 0; i < 80 && !canvas.IsPresentationReady; i++) await Settle();
        }
        SearchResultAction Row(WorkbenchSearchDraft request)
        {
            var (plan, hit) = Evaluate(request, true);
            var prepared = store.PrepareSearchStart(request, plan, SeedLibraryContextCapture.ForSearch(request, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(hit, plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            return store.ResultAction(store.DisplayResults.Single(r => r.Seed == seed));
        }
        async Task Overview(bool party, string origin, string? modifiedMap = null)
        {
            var page = Field<AnalysisPage>("_predictor");
            var scope = Named<Label>("LiveRunPredictionScope");
            Check(scope.IsVisibleInTree() && (modifiedMap is null ? scope.Text == "Dread" :
                scope.Text.StartsWith("Dread · ") && !scope.Text.Contains("Dominion")) &&
                page.OpeningConfiguration is { BaseMode: "Dread" } config &&
                (modifiedMap is null ? config.Modifiers.Length == 0 : config.Has("BIG_GAME_HUNTER") && config.Has("FLIGHT")),
                origin + " scope " + scope.Text);
            Check(page.LastRequest?.Ascension == 10 && page.LastRequest.PlayersCount == (party ? 2 : 1) &&
                page.LastFacts!.World!.Bosses.Single(b => b.Ordinal == 2).BossKey.Entry ==
                    (party ? "AEONGLASS_BOSS" : "QUEEN_BOSS"), origin + " native last boss");
            Named<HBoxContainer>("PredictorPages").GetChild<Button>(2).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var graph = Named<VerticalMapView>("Act3OverviewMap");
            Check(graph.IsVisibleInTree() && Graph((MapPrediction)AccessTools.Field(typeof(VerticalMapView), "_map")
                .GetValue(graph)!) == (modifiedMap ?? (party ? duoMap : soloMap)), origin + " map");
            var rows = Named<HBoxContainer>("BossIdentities").GetChildren().OfType<HBoxContainer>().ToArray();
            bool Dominion(Node node) => node.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.Contains("(Dominion)"));
            Check(rows.Length == 2 && !Dominion(rows[0]) && Dominion(rows[1]), origin + " only second boss marked");
        }
        try
        {
            var frame = Field<QueryWorkbenchFrame>("_references");
            var text = JsonUiTextProvider.CreateUi13("en");
            void Restore(WorkbenchSearchDraft draft)
            {
                frame.RestoreDraft(draft);
                frame.Refresh("en", text);
            }
            string SearchStatus() => ((Label)AccessTools.Field(typeof(QueryWorkbenchFrame), "_status").GetValue(frame)!).Text;
            async Task ExpectBlocked(string key)
            {
                Press("StartSearch");
                await Settle();
                Check(!store.Runtime.Receiving && SearchStatus().Contains(text.Get(key)), key + " display " + SearchStatus());
            }
            async Task<SearchResultAction> RunSearch()
            {
                Check(store.TrySetPersistentOrigin(seed, out _, out _), "known native seed as origin");
                ((SpinBox)AccessTools.Field(typeof(QueryWorkbenchFrame), "_targetCount").GetValue(frame)!).Value = 1;
                Check(Named<Button>("StartSearch") is { Disabled: false } start && start.IsVisibleInTree(), "start available");
                Press("StartSearch");
                await Settle();
                for (int i = 0; i < 150 && store.Runtime.Receiving; i++) await Settle();
                await Settle();
                Check(!store.Runtime.Receiving && store.DisplayResults.Any(r => r.Seed == seed &&
                    r.ValidationDisposition == SearchDisposition.Match), "workbench CPU result " + SearchStatus());
                return store.ResultAction(store.DisplayResults.Single(r => r.Seed == seed));
            }
            Restore(oldLevel with { Query = oldLevel.Query with { CustomRun = new("Standard", []) } });
            Press("SearchRunConfigurationEntry");
            var modeChoice = Named<OptionButton>("SearchCustomBaseMode");
            Select("SearchCustomBaseMode", Enumerable.Range(0, modeChoice.ItemCount).Single(i => modeChoice.GetItemText(i) == "Dread"));
            Check(frame.CaptureDraft() is { Ascension: 10, Query.CustomRun.BaseMode: "Dread" } &&
                Named<OptionButton>("SearchAscension").Disabled, "manual Dread selects fixed A10");
            Check(shell.FindChild("DreadSearchScope", true, false) is null, "no repeated Dread explanation");
            Press("CloseSearchRunConfiguration");
            var freeOpening = SearchQuery.Empty with
            { CombatPotionRewards = rewardHit.Query.CombatPotionRewards, AllowAnyCombatRewardOpening = true };
            foreach (var draft in new[] { standard, solo, duo })
            {
                bool party = draft.Players.Count > 0;
                var query = party ? SearchQuery.Empty with
                { Players = draft.Query.Players.Select(p => new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty)
                    { Conditions = p.Slot == 1 ? freeOpening : SearchQuery.Empty }).ToArray() } : freeOpening;
                Restore(draft with { Query = query with { CustomRun = draft.Query.CustomRun } });
                var opening = (PandoraRewardOpening)AccessTools.Method(typeof(QueryWorkbenchFrame), "PandoraOpeningForSeat")
                    .Invoke(frame, [party ? 1 : 0])!;
                Check(opening.Varies && opening.Capacity(9) == 11, "Large Capsule remains available for " +
                    draft.Query.CustomRun!.BaseMode + (party ? " P2" : " solo"));
            }
            Restore(oldLevel);
            Check(frame.CaptureDraft().Ascension == 7 && !Named<OptionButton>("SearchAscension").Disabled, "old level kept");
            var stale = store.Presets.SaveUserPreset("Dread at wrong level", "", [], frame.CapturePreset(frame.CaptureDraft()));
            var oldShared = SearchPresetShare.Decode(SearchPresetShare.Encode(stale), "en");
            frame.ApplyPreset(oldShared); await Settle();
            Check(frame.CaptureDraft().Ascension == 7 && Prepare(frame.CaptureDraft()).Issue == "query.dread.ascension",
                "shared old request still needs an explicit A10 selection");
            var oldResult = (await frame.CheckSavedSeeds(frame.CaptureDraft(), "old-level", [seed], default))[seed];
            Check(oldResult.ValidationDisposition == SearchDisposition.Unsupported && oldResult.Ascension == 7 &&
                oldResult.ValidationIssue == "query.dread.ascension", "current validation keeps old level");
            await ExpectBlocked("query.dread.ascension");
            Select("SearchAscension", 10);
            Check(frame.CaptureDraft().Ascension == 10 && Named<OptionButton>("SearchAscension").Disabled, "explicit resolution");
            Restore(rewardHit);
            await RunSearch();
            Check(frame.CaptureDraft().Query.CombatPotionRewards is { Count: 1 }, "reward requirement retained");
            Restore(solo);
            var preset = store.Presets.SaveUserPreset("Dread solo", "", [], frame.CapturePreset(frame.CaptureDraft()));
            var shared = SearchPresetShare.Decode(SearchPresetShare.Encode(preset), "en");
            Restore(standard);
            frame.ApplyPreset(shared); await Settle();
            var captured = frame.CaptureDraft();
            Check(captured is { Ascension: 10, Query.CustomRun.BaseMode: "Dread" }, "saved Dread context restored");
            var row = await RunSearch();
            var hit = frame.FindChildren("*", "Label", owned: false).OfType<Label>().Single(l => l.Name == "ResultSeed" && (l.Text == seed || l.Text.StartsWith(seed + " · "))).GetParent();
            var analyze = hit.GetChildren().OfType<Button>().Single(b => b.Text == text.Get("integration.analyze"));
            analyze.EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            await Overview(false, "result");
            var delivered = Field<AnalysisPage>("_predictor").FeedbackSource;
            Check(delivered is { EntryPoint: "SearchResults", VerifiedBatchId: not null } &&
                delivered.Row.Delivery?.RowId == row.Result.Delivery?.RowId &&
                Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "Dread result retains its delivered row");
            Navigate("_search");
            Check(frame.IsVisibleInTree() && analyze.IsVisibleInTree(), "back to search");
            var library = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            var bookmark = library.Save(seed, row.Context!, "", association: row.Association,
                resultProvenance: row.Provenance, queryIntent: row.Draft);
            await Library(SeedLibraryCanvas.LibrarySection.History, row.HistoryId);
            var status = Named<Label>("HistorySeedStatus" + seed);
            for (int i = 0; i < 80 && status.Text.Contains("Checking"); i++) await Settle();
            Check(status.Text == "Matches now" && !status.Visible, "compact history validation " + status.Text);
            Named<HBoxContainer>("HistoryResultRow" + seed).GetChildren().OfType<Button>()
                .Single(b => b.Name == "AnalyzeHistorySeed" + seed && !b.Disabled).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            await Overview(false, "history");
            var historic = Field<AnalysisPage>("_predictor").FeedbackSource;
            Check(historic is { EntryPoint: "LibraryHistory", VerifiedBatchId: not null } &&
                historic.Row.Delivery?.RowId == delivered!.Row.Delivery?.RowId &&
                Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "same Dread row in history");
            await Library(SeedLibraryCanvas.LibrarySection.History, row.HistoryId, true);
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == row.HistoryId);
            await Library(SeedLibraryCanvas.LibrarySection.Favorites, bookmark.Id);
            Press("PredictFavorite"); await Settle();
            await Overview(false, "favorite");
            Check(Field<AnalysisPage>("_predictor").FeedbackSource is null &&
                !Named<Button>("ReportSearchMismatch").IsVisibleInTree(), "equal favorite seed does not inherit the result");
            await Library(SeedLibraryCanvas.LibrarySection.Favorites, bookmark.Id, true);
            Navigate("_search"); await Settle();
            Restore(duo);
            var partyRow = await RunSearch();
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [partyRow]);
            await Settle();
            Select("PredictorPlayer", 1); await Settle();
            await Overview(true, "second seat");
            var page = Field<AnalysisPage>("_predictor");
            Check(page.LastRequest?.PlayerSlotIndex == 1 && page.LastFacts!.Neow!.Choices
                .Any(c => c.RelicKey.Entry == "PHIAL_HOLSTER"), "native P2 offers");
            var controller = Field<AnalysisPageController>("_predictorController");
            var service = DispatchProxy.Create<INetHostGameService, PartySearchNetProxy>();
            var lobby = (StartRunLobby)Activator.CreateInstance(typeof(StartRunLobby), mode, true,
                service, DispatchProxy.Create<IStartRunLobbyListener, PartySearchNetProxy>(), 4)!;
            AccessTools.Property(typeof(StartRunLobby), nameof(StartRunLobby.Ascension)).SetValue(lobby, 3);
            for (int i = 0; i < 2; i++)
                lobby.Players.Add(new() { id = (ulong)(101 - i), slotId = i,
                    character = ModelDb.AllCharacters.Single(c => c.Id.Entry == characters[i].Entry),
                    unlockState = UnlockState.all.ToSerializable() });
            Check(controller.ReadCustomOpeningLobby(lobby), "native Dread lobby");
            await Settle();
            await Overview(true, "lobby");
            Check(page.LastRequest?.PlayerSlotIndex == 1 &&
                controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "CapturedLobbySlot"),
                "lobby progress and local seat");
            Check(controller.ReadCustomOpeningLobby(null), "leave lobby");
            await Settle();
            Check(page.OpeningConfiguration?.BaseMode == "Dread" && page.LastRequest?.PlayerSlotIndex == 1 &&
                controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "AssumedFullyUnlocked"), "previous saved party restored");
            var ordinary = solo with { Ascension = 4, Query = SearchQuery.Empty with { StandardMapRoutes = solo.Query.StandardMapRoutes } };
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [Row(ordinary)]);
            await Settle();
            void CheckOrdinary(string origin) => Check(page.LastRequest is { PlayersCount: 1, Ascension: 4, PlayerSlotIndex: 0 } &&
                page.LastRequest.Character.CharacterKey == characters[0] && page.OpeningConfiguration == null &&
                !Named<Label>("LiveRunPredictionScope").Text.Contains("Dread"),
                $"{origin}, seats={page.LastRequest?.PlayersCount} A{page.LastRequest?.Ascension} mode={page.OpeningConfiguration?.BaseMode}");
            CheckOrdinary("ordinary result after Dread");
            Check(controller.ReadCustomOpeningLobby(lobby), "enter lobby again");
            await Settle();
            Check(controller.ReadCustomOpeningLobby(null), "leave lobby again");
            await Settle();
            CheckOrdinary("ordinary context restored on lobby exit");
            Check(controller.ReadCustomOpeningLobby(lobby), "enter lobby before switching modes");
            await Settle();
            Named<HBoxContainer>("PredictorModeTabs").GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            CheckOrdinary("ordinary context restored on mode switch");
            var ordinaryParty = duo with { Ascension = 6, Query = ordinary.Query with
            {
                Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty)]
            } };
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [Row(ordinaryParty)]);
            await Settle();
            Select("PredictorPlayer", 1); await Settle();
            var local = new NetSingleplayerGameService();
            var single = (StartRunLobby)Activator.CreateInstance(typeof(StartRunLobby), mode, true,
                local, DispatchProxy.Create<IStartRunLobbyListener, PartySearchNetProxy>(), 1)!;
            single.Players.Add(new() { id = local.NetId, slotId = 0, character = lobby.Players[0].character,
                unlockState = UnlockState.all.ToSerializable() });
            Check(controller.ReadCustomOpeningLobby(single), "singleplayer lobby");
            await Settle();
            await Overview(false, "local lobby");
            Named<HBoxContainer>("PredictorModeTabs").GetChild<Button>(1).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Check(page.LastRequest is { PlayersCount: 2, Ascension: 6, PlayerSlotIndex: 1 } && page.OpeningConfiguration == null &&
                controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "AssumedFullyUnlocked"),
                "restored ordinary party uses its previous level, seat and progress");
            void RemoteProgress(SerializableUnlockState? progress)
            {
                var remote = lobby.Players[0];
                remote.unlockState = progress!;
                lobby.Players[0] = remote;
            }
            Restore(duo with { UseFullUnlocks = false });
            RemoteProgress(null);
            var screen = new PartySearchLobbyScreen();
            scene.AddChild(screen);
            AccessTools.Field(typeof(NCharacterSelectScreen), "_lobby").SetValue(screen, lobby);
            LauncherChecks.Run(scene, screen, single, lobby, (PartySearchNetProxy)service, runtime, Check);
            shell.BindSearchLobby(lobby, null);
            await Settle();
            var assumedRequest = page.LastRequest;
            var partial = frame.CaptureDraft();
            Check(assumedRequest?.PlayerSlotIndex == 1 && Named<Label>("LiveRunPredictionScope").Text.Contains("P1 unread") &&
                controller.CaptureSeedLibraryContext().Players.Select(p => p.UnlockSource)
                    .SequenceEqual([LobbyUnlockReadout.AssumedUnreadSlot, "CapturedLobbySlot"]), "missing teammate preserves local P2");
            Check(Named<Label>("SearchCurrentUnlockStatus").Text.Contains("P1 unread") &&
                partial.Players.Select(p => p.UnlockSource).SequenceEqual([LobbyUnlockReadout.AssumedUnreadSlot, "CapturedLobbySlot"]),
                "same partial progress shown in search");
            shell._Process(.5);
            Check(ReferenceEquals(assumedRequest, page.LastRequest), "no full recompute while still waiting");
            RemoteProgress(locked);
            shell._Process(.5);
            await Settle();
            Check(Named<Label>("LiveRunPredictionScope").Text.Contains("P1 has not unlocked Dread") &&
                controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "CapturedLobbySlot"),
                "a locked teammate replaces the assumption");
            Navigate("_search");
            frame._Process(1);
            await Settle();
            Check(Prepare(frame.CaptureDraft()).Issue == "query.dread.locked:P1" &&
                !Named<Label>("SearchCurrentUnlockStatus").Text.Contains("unread"), "locked P1 is not an unread seat");
            var current = (await frame.CheckSavedSeeds(partial, "partial", [seed], default))[seed];
            Check(current.ValidationIssue == "query.dread.locked:P1" &&
                current.Context?.Players[0].UnlockSource == "CapturedLobbySlot" && Prepare(partial).Plan != null,
                "a new check rebinds the missing seat, preserving the original conditional snapshot");
            var full = (await frame.CheckSavedSeeds(duo, "explicit-full", [seed], default))[seed];
            Check(full.ValidationDisposition == SearchDisposition.Match &&
                full.Context?.Players.All(p => p.UnlockSource == "AssumedFullyUnlocked") == true,
                "explicit full unlocks are independent of lobby progress");
            RemoteProgress(UnlockState.all.ToSerializable());
            shell.BindSearchLobby(lobby, null);
            Navigate("_analysis");
            await Settle();
            Check(Prepare(frame.CaptureDraft()).Plan != null && Named<Label>("LiveRunPredictionScope").Text == "Dread",
                "lobby refresh uses current progress");
            RemoteProgress(null);
            shell.BindSearchLobby(lobby, null);
            Named<HBoxContainer>("PredictorModeTabs").GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed);
            RemoteProgress(UnlockState.all.ToSerializable());
            shell._Process(.5);
            await Settle();
            Check(page.LastRequest?.PlayersCount == 1 && page.OpeningConfiguration == null,
                "a late retry cannot take over manual solo analysis");
            Navigate("_search");
            frame.BindSearchLobby(lobby);
            Check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun.BaseMode: "Dread", Ascension: 10 },
                "native search lobby enforces A10");
            if (OrdinarySearchData.TryGet(version, out _))
            {
                store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                Check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun.BaseMode: "Dread", Ascension: 10, UseFullUnlocks: true } &&
                    Named<OptionButton>("SearchAscension").Disabled, "ordinary environment retains Dread and its A10");
                store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                Check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun.BaseMode: "Dread", Ascension: 10 },
                    "return to compatible search restores Dread");
            }
            frame.BindSearchLobby(null);
            Check(frame.CaptureDraft().Query.CustomRun == null, "leaving search lobby drops mode");
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [Row(hunter)]);
            await Settle();
            await Overview(false, "hunter + flight result", hunterMap);
            var live = LiveRunPredictionPremises.FromSearch(hunter.Query.CustomRun!);
            page.SetLiveRunPredictionPremises(live with { GameMode = "Standard" });
            page.SetLiveRunPredictionPremises(live);
            await Settle();
            await Overview(false, "live Dread rules", hunterMap);
            page.SetLiveRunPredictionPremises(null);
            foreach (var (context, premises) in liveCases)
            {
                controller.OpenRunPredictionContext(seed, context, premises);
                await Settle();
                var favorite = Named<Button>("FavoritePredictionSeed");
                Check(favorite.IsVisibleInTree() && !favorite.Disabled && favorite.Text == text.Get("predictor.favorite_seed"),
                    "live Dread favorite is available");
                Press("FavoritePredictionSeed");
                var editor = Named<SeedLibraryNoteOverlay>("SeedLibraryNoteOverlay");
                Check(editor.IsOpen, "favorite editor opened");
                editor.FindChildren("*", "Button", true, false).OfType<Button>()
                    .Single(b => b.Text == text.Get("library.note.save")).EmitSignal(BaseButton.SignalName.Pressed);
                await Settle();
                var saved = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
                Check(saved.TryFind(seed, controller.CaptureSeedLibraryContext(), out var entry) &&
                    entry.Context?.CustomRun is { BaseMode: "Dread" } rules &&
                    rules.Modifiers.Select(m => m.Id).SequenceEqual(premises.Modifiers.Select(m => m.Key.Entry)),
                    "live Dread favorite keeps its mode and ordered modifiers");
                controller.OpenSeedLibraryEntry(entry);
                await Settle();
                Check(page.LastRequest?.PlayerSlotIndex == context.Players.Count - 1, "favorite preserves local seat");
                await Overview(context.Players.Count > 1, "reopened live favorite", premises.Modifiers.IsEmpty ? null : hunterMap);
            }
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
        Console.WriteLine($"DREAD_SEARCH_PASS checks={checks} game={version}");
        return 0;
    }
}

internal partial class PartySearchLobbyScreen : NCharacterSelectScreen
{
    public override void _Ready() { }
    public override void _Process(double delta) { }
    public override void _Input(InputEvent input) { }
}

public class PartySearchNetProxy : DispatchProxy
{
    internal bool Connected = true;
    internal NetGameType Type = NetGameType.Host;
    internal ulong LocalId = 100;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
    {
        "get_Type" => Type, "get_IsConnected" => Connected, "get_NetId" => LocalId,
        _ => method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType)
    };
}
