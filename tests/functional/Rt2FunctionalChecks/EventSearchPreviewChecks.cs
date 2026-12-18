using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class EventSearchPreviewChecks
{
    public static async Task<int> RunAsync()
    {
        const string seed = "KK17PUYN2ATH";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("EventSearchPreview", "0.115.0");
        string version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var known = (HashSet<ModelId>)SaveManager.Instance.Progress.DiscoveredActs;
        known.UnionWith(ModelDb.ActsByIndex.SelectMany(a => a).Select(a => a.Id));
        int checks = 0;
        void Check(bool success, string description)
        {
            checks++;
            if (!success) throw new InvalidOperationException($"EventSearchPreview {version}: " + description);
        }
        bool legacy = version.StartsWith("0.111.", StringComparison.Ordinal);
        int position = legacy ? 4 : 2;
        ModelKey first = new("EVENT", legacy ? "BUGSLAYER" : "DOLL_ROOM"), sphere = new("EVENT", "CRYSTAL_SPHERE"),
            trash = new("EVENT", "TRASH_HEAP"), offering = new("CARD", "OFFERING");
        EventSequenceSearchCondition First(int n, ModelKey key) =>
            new(2, null, SearchSequenceRangeMode.FirstN, n, new([key], [], []));
        var crystal = new EventResultSearchCondition(EventResultConditionKind.CrystalSphereRewards, sphere)
            { CrystalDivinations = 3, CrystalTargetCards = [offering] };
        var query = SearchQuery.Empty with
        {
            EventSequenceConstraints = [First(1, first), First(position, sphere)],
            EventResultConditions = [crystal]
        };
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 10, query,
            AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Environment = SeedSearchEnvironment.Ordinary,
            UseFullUnlocks = true, Profile = runtime.Profile.ProfileId
        };
        (PreparedSearch Plan, SearchCandidate Hit) Evaluate(WorkbenchSearchDraft source, string input = seed)
        {
            var prep = SearchPreparationCompiler.Compile(source.Compile(runtime, out _), new(input, 1, 1, 1));
            var plan = prep.Plan ?? throw new InvalidOperationException(prep.Issue);
            var result = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, input));
            return (plan, result.ToCandidate(plan, input));
        }
        var (plan, hit) = Evaluate(draft);
        Check(hit.ValidationDisposition == SearchDisposition.Match, "direct query " + hit.ValidationIssue);
        static SearchMatchEvidence[] Entries(SearchCandidate candidate) =>
            candidate.MatchEvidence.Where(e => e.Code == "EffectiveEventSequenceConditionMatched").ToArray();
        var proof = Entries(hit);
        string Describe(IEnumerable<SearchMatchEvidence> entries) =>
            string.Join(",", entries.Select(e => $"{e.ConditionId}={e.RelatedKey?.Entry}@{e.Ordinal}"));
        Check(proof.Length == 2 && proof.Any(p => p.RelatedKey == first && p.Ordinal == 1) &&
            proof.Any(p => p.RelatedKey == sphere && p.Ordinal == position), "effective prefix evidence " + Describe(proof));
        var queue = hit.Facts!.World!.EventPoolSequencePrediction!.Acts.Single(a => a.Act == 2).Entries;
        Check(queue[0].EventKey == first && queue[position - 1].EventKey == sphere, "fixture effective queue changed");
        SearchCandidate Only(EventSequenceSearchCondition condition) =>
            Evaluate(draft with { Query = SearchQuery.Empty with { EventSequenceConstraints = [condition] } }).Hit;
        var both = Only(First(position, first) with { Keys = new([], [first, sphere], []) });
        Check(Entries(both).Select(e => (e.Ordinal, e.RelatedKey)).SequenceEqual(
            new (int?, ModelKey?)[] { (1, first), (position, sphere) }), "all targets get distinct evidence " + Describe(Entries(both)));
        var one = Only(First(position, first) with { Keys = new([sphere, trash], [], []) });
        Check(Entries(one) is [var winner] && winner.Ordinal == position && winner.RelatedKey == sphere, "one of several alternatives");
        var ban = Only(First(1, first) with { Keys = new([], [], [sphere]) });
        Check(ban.ValidationDisposition == SearchDisposition.Match &&
            Entries(ban) is [{ RelatedKey: null, Ordinal: null }], "an excluded key cannot be witnessed by a different event");
        var exact = First(position, sphere) with { RangeMode = SearchSequenceRangeMode.ExactSlot, Source = queue[position - 1].Source };
        Check(Entries(Only(exact)) is [var single] && single.Ordinal == position && single.RelatedKey == sphere,
            "source filtering does not renumber effective slots");
        var other = exact.Source == EventPoolSourceKind.ActLocal ? EventPoolSourceKind.Shared : EventPoolSourceKind.ActLocal;
        Check(Only(exact with { Source = other }).ValidationDisposition == SearchDisposition.NoMatch &&
            Only(First(1, sphere)).ValidationDisposition == SearchDisposition.NoMatch, "wrong source and out-of-range stay rejected");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        async Task Settle()
        {
            for (int i = 0; i < 8; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Click(string name) => Named<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        SearchResultAction Save(WorkbenchSearchDraft source, PreparedSearch prepared, SearchCandidate candidate)
        {
            var start = store.PrepareSearchStart(source, prepared, SeedLibraryContextCapture.ForSearch(source, runtime));
            store.BindPreparedResultWorkspace(start);
            store.AppendResult(candidate, prepared.Model.CompiledSearch.SemanticFingerprint, start.History, start.Batch);
            return store.ResultAction(store.DisplayResults.Single(r => r.Seed == candidate.Seed));
        }
        async Task Open(SearchResultAction row)
        {
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [row]);
            await Settle();
        }
        try
        {
            var names = RuntimeGameContentNameResolver.Create("en");
            string eventName = names.Resolve(sphere, GameContentKind.Event);
            string cardName = names.Resolve(offering, GameContentKind.Card);
            var row = Save(draft, plan, hit);
            await Open(row);
            var page = Field<AnalysisPage>("_predictor");
            var controller = Field<AnalysisPageController>("_predictorController");
            var jump = Named<Button>("EventSearchPosition" + position);
            Check(jump.IsVisibleInTree() && jump.Text.Contains(position.ToString()) && jump.Text.Contains(eventName) &&
                Named<Label>("EventSearchOutcome2").Text.Contains(cardName), "Act 2 result target and effective position");
            Check(Named<Label>("EventSearchCondition1").Text.Contains(eventName) &&
                !Named<Label>("EventSearchCondition1").Text.Contains("ui1."), "localized queue condition");
            async Task<string> Reveal(int branch = 1)
            {
                var solve = Named<Button>("CrystalSearchSolve" + branch);
                solve.EmitSignal(BaseButton.SignalName.Pressed);
                for (int spin = 0; spin < 80 && solve.Disabled; spin++) await Settle();
                await Settle();
                var area = Named<VBoxContainer>("CrystalSearchPreview" + branch);
                var labels = string.Join(" · ", area.FindChildren("*", "Label", owned: false).Cast<Label>().Select(l => l.Text));
                Check(!solve.Disabled && area.IsVisibleInTree() &&
                    area.FindChild("CrystalSearchBoard", owned: false) is Control { Size.X: > 200 } &&
                    area.FindChild("CrystalSearchInstructions", owned: false) is Label, "new board and steps: " + labels);
                return ((Label)area.FindChild("CrystalSearchInstructions", owned: false)).Text;
            }
            Check(page.FindChild("CrystalSearchBoard", owned: false) is null, "no solver until requested");
            string moves = await Reveal();
            Check(moves.Contains("1. Big tool · row 11, column 5") && moves.Contains("2. Small tool · row 4, column 1") &&
                moves.Contains("3. Small tool · row 5, column 1") && moves.Contains("Card reward 1 · take " + cardName) &&
                hit.MatchEvidence.Any(e => e.OutcomeId == "4,10,Big>0,3,Small>0,4,Small;rerolls=;takes=6,0,CARD:OFFERING"),
                "one-based click centers follow the same three-step witness: " + moves);
            await NativeOffering(seed, [(5, 11, true), (1, 4, false), (1, 5, false)], [], Check);
            var board = Named<Control>("CrystalSearchBoard");
            Click("CrystalSearchSolve1");
            Check(!board.IsVisibleInTree(), "collapsible guide");
            Check(await Reveal() == moves && ReferenceEquals(board, Named<Control>("CrystalSearchBoard")),
                "reopening a visible result reuses its solution");
            Click("EventSearchPosition" + position);
            await Settle();
            var details = Named<Control>("EventDetails");
            Check(details.IsVisibleInTree() && details.FindChildren("*", "Label", owned: false).OfType<Label>()
                .Any(label => label.Text == eventName), "click opens the named event");
            Check(Named<ScrollContainer>("PredictorMainScroll").GetGlobalRect().Intersects(details.GetGlobalRect()),
                "event details reachable after layout");
            await Open(row with { Live = null });
            Check(Named<Button>("EventSearchPosition" + position).Text.Contains(eventName), "history keeps the event goal");
            Check(await Reveal() == moves, "history recalculates the same board without a live search candidate");
            var multi = draft with { Query = query with { EventResultConditions = [crystal, crystal with
                { CrystalDivinations = 6, CrystalTargetCards = null, CrystalCards = CrystalSphereSeedCards.Rare }] } };
            controller.OpenSavedSearchResult(new() { Seed = seed, Context = row.Context,
                ValidationDisposition = SearchDisposition.Unknown }, source: multi);
            await Settle();
            string six = await Reveal(2);
            Check(six.Contains("6. ") && six.Contains(names.Resolve(new("CARD", "DEBT"), GameContentKind.Card)) &&
                Named<VBoxContainer>("CrystalSearchPreview1").GetChildCount() == 0 &&
                Named<VBoxContainer>("EventSearchScope").GetChild<Label>(0).Text.Contains("Unverified"),
                "the independent six-click branch supplies no verdict for the entire query: " + six);
            Click("CrystalSearchSolve1");
            controller.OpenPredictionContext(seed, row.Context!);
            await Settle();
            Check(page.FindChild("CrystalSearchBoard", owned: false) is null,
                "late work cannot attach to a new analysis of the same seed");
            var wood = draft with { Query = SearchQuery.Empty with
            {
                EventResultConditions = [crystal with { CrystalRelics = CrystalSphereSearchRelics.Driftwood }]
            } };
            const string rerollSeed = "000000000552";
            var rolling = Evaluate(wood, rerollSeed);
            Check(rolling.Hit.ValidationDisposition == SearchDisposition.Match &&
                Evaluate(draft with { Query = SearchQuery.Empty with { EventResultConditions = [crystal] } },
                    rerollSeed).Hit.ValidationDisposition == SearchDisposition.NoMatch, "the second seed really needs Driftwood");
            await Open(Save(wood, rolling.Plan, rolling.Hit));
            string rolls = await Reveal();
            Check(rolls.Contains("row 8, column 2") && rolls.Contains("row 7, column 5") &&
                rolls.Contains("row 4, column 1") && rolls.Contains("2 → 1") &&
                rolls.Contains("Card reward 1 · take " + cardName), "ordered rerolls " + rolls);
            await NativeOffering(rerollSeed, [(2, 8, true), (5, 7, true), (1, 4, false)], [2, 1], Check);
            controller.OpenSavedSearchResult(new() { Seed = rerollSeed,
                Context = SeedLibraryContextCapture.ForSearch(wood, runtime), ValidationDisposition = SearchDisposition.NoMatch },
                source: wood with { Query = SearchQuery.Empty with { EventResultConditions = [crystal] } });
            await Settle();
            Click("CrystalSearchSolve1");
            for (int i = 0; i < 80 && Named<Button>("CrystalSearchSolve1").Disabled; i++) await Settle();
            Check(Named<VBoxContainer>("CrystalSearchPreview1").GetChild<Label>(0).Text.Contains("No single reveal") &&
                page.FindChild("CrystalSearchBoard", owned: false) is null, "removing Driftwood invalidates the proof");
            var later = queue.First(e => e.Ordinal > 8);
            var far = draft with { Query = SearchQuery.Empty with { EventSequenceConstraints = [
                First(later.Ordinal, later.EventKey) with { Source = later.Source, RangeMode = SearchSequenceRangeMode.ExactSlot }] } };
            var late = Evaluate(far);
            Check(late.Hit.ValidationDisposition == SearchDisposition.Match, "absolute later slot " + late.Hit.ValidationIssue);
            await Open(Save(far, late.Plan, late.Hit));
            Check(Named<GridContainer>("EventQueue").GetChildCount() == 8, "ordinary event list still starts collapsed");
            Click("EventSearchPosition" + later.Ordinal);
            await Settle();
            details = Named<Control>("EventDetails");
            Check(Named<GridContainer>("EventQueue").GetChildCount() >= later.Ordinal && details.IsVisibleInTree() &&
                Named<ScrollContainer>("PredictorMainScroll").GetGlobalRect().Intersects(details.GetGlobalRect()),
                "jump beyond the first eight expands the queue and reveals the result");
            controller.OpenPredictionContext(seed, row.Context!);
            await Settle();
            Check(page.FindChild("EventSearchScope", owned: false) is null, "unassociated prediction clears the filters");
            var party = draft with
            {
                Mode = WorldGameMode.Multiplayer,
                Players = new[] { draft.Character, BaseGameModelKeys.Characters.Silent }.Select((role, slot) =>
                    new WorkbenchPlayerDraft(slot, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray(),
                Query = query with { EventResultConditions = [], Players =
                    [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty) { Conditions =
                        SearchQuery.Empty with { EventResultConditions = [crystal] } }] }
            };
            var goals = AnalysisSearchTargets.From(seed, party, SearchDisposition.Unknown)!;
            Check(goals.FocusSlot(0) == 1 && goals.Events[0] is { Outcomes.Length: 0, Queue.Length: 2 } &&
                goals.Events[1] is { Outcomes.Length: 1, Queue.Length: 2, FocusAct: 2 },
                "the table shares the queue but not the second player's rewards");
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
        Console.WriteLine($"EVENT_SEARCH_PREVIEW_PASS checks={checks} game={version} proof={Describe(proof)}");
        return 0;
    }

    // Exercise the native minigame and reward menus in a disposable mock run.
    // This is an encounter replay, not an assertion that a route reaches it.
    private static async Task NativeOffering(string seed, (int Column, int Row, bool Big)[] centers,
        int[] rerolls, Action<bool, string> check)
    {
        var manager = RunManager.Instance;
        var state = AccessTools.Property(typeof(RunManager), "State");
        var ascension = AccessTools.Property(typeof(RunManager), "AscensionManager");
        var priorState = state.GetValue(manager);
        var priorAscension = ascension.GetValue(manager);
        var priorTest = TestMode.IsOn;
        TestMode.IsOn = true;
        try
        {
            var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
            var run = NativeGameFixture.CreateRun([player], seed, ascensionLevel: 10);
            run.CurrentActIndex = 1;
            state.SetValue(manager, run);
            ascension.SetValue(manager, NativeGameFixture.StandardAscension(10));
            var sphere = ModelDb.Event<CrystalSphere>().ToMutable();
            run.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Unknown, MegaCrit.Sts2.Core.Rooms.RoomType.Event, sphere.Id);
            player.Gold = 150;
            if (rerolls.Length > 0)
                player.AddRelicInternal(ModelDb.GetById<RelicModel>(new ModelId("RELIC", "DRIFTWOOD")).ToMutable(), silent: true);
            check(sphere.IsAllowed(run), "native Crystal Sphere entry");
            await sphere.BeginEvent(player, null, false);
            var game = new CrystalSphereMinigame(player, sphere.Rng, 3);
            foreach (var (column, row, big) in centers)
            {
                var cell = game.cells[column - 1, row - 1];
                check(cell.IsHidden, "native click center is still hidden");
                game.SetTool(big ? CrystalSphereMinigame.CrystalSphereToolType.Big : CrystalSphereMinigame.CrystalSphereToolType.Small);
                await game.CellClicked(cell);
            }
            var revealed = (List<CrystalSphereItem>)AccessTools.Field(typeof(CrystalSphereMinigame), "_revealed").GetValue(game)!;
            var rewards = new RewardsSet(player).WithCustomRewards(revealed.Select(item =>
                item.ToReward(player, sphere.Rng)).OfType<Reward>().ToList());
            await rewards.GenerateWithoutOffering();
            var cards = rewards.Rewards.OfType<CardReward>().ToArray();
            foreach (int index in rerolls)
            {
                check(cards[index - 1].CanReroll && cards[0].Cards.All(c => c.Id.Entry != "OFFERING"),
                    "the initial or intermediate menu does not supply the target");
                cards[index - 1].Reroll();
            }
            var menu = cards[0].Cards.Select(card => card.Id.Entry).ToArray();
            check(game.DivinationCount == 0 && menu.Contains("OFFERING"), "native target after all clicks");
            Console.WriteLine($"CRYSTAL_NATIVE_OFFERING seed={seed} rerolls={string.Join(',', rerolls)} menu={string.Join(',', menu)}");
            foreach (var card in cards) card.OnSkipped();
        }
        finally
        {
            state.SetValue(manager, priorState);
            ascension.SetValue(manager, priorAscension);
            TestMode.IsOn = priorTest;
        }
    }
}
