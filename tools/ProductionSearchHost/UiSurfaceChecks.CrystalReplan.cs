using System.Collections.Immutable;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.PredictionSessions;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckCrystalReplan(Node root, ModRuntimeSnapshot runtime)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        int checks = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Crystal replan: " + message);
            checks++;
        }
        var previousTest = TestMode.IsOn;
        var previousLocal = LocalContext.NetId;
        var syncProperty = typeof(RunManager).GetProperty(nameof(RunManager.EventSynchronizer))!;
        var previousSync = syncProperty.GetValue(RunManager.Instance);
        try
        {
            TestMode.IsOn = true;
            await Exercise(false, blankFinish:true);
            await Exercise(true, blankFinish:true);
            await Exercise(false, blankFinish:true, wrongLast:true);
            await Exercise(false);
            await Exercise(true);
            await CheckCrystalEntryTerms(root, runtime, Check);
            GD.Print($"CRYSTAL_REPLAN_PASS version={runtime.Detection.DisplayVersion} checks={checks}");
        }
        finally
        {
            syncProperty.SetValue(RunManager.Instance, previousSync);
            LocalContext.NetId = previousLocal;
            TestMode.IsOn = previousTest;
        }

        async Task Exercise(bool six, bool blankFinish = false, bool wrongLast = false)
        {
            var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
            var run = RunState.CreateForTest([player], seed: "000000000000", ascensionLevel: 10);
            run.CurrentActIndex = 1;
            if (!six)
            {
                player.AddRelicInternal(ModelDb.Relic<Driftwood>().ToMutable(), silent: true);
                player.AddRelicInternal(ModelDb.Relic<SilverCrucible>().ToMutable(), silent: true);
                player.AddRelicInternal(ModelDb.Relic<FresnelLens>().ToMutable(), silent: true);
            }
            player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            LocalContext.NetId = player.NetId;
            var ev = (CrystalSphere)ModelDb.Event<CrystalSphere>().ToMutable();
            await ev.BeginEvent(player, null, false);
            var net = new NetSingleplayerGameService();
            using var sync = new EventSynchronizer(new RunLocationTargetedMessageBuffer(net), net, run, run, player.NetId, run.Rng.Seed);
            NativeGameFixture.SetEvents(sync, ev);
            syncProperty.SetValue(RunManager.Instance, sync);
            run.PushRoom(new EventRoom(ModelDb.Event<CrystalSphere>()));
            var panel = new CrystalSphereAssistantPanel { Size = new(1600, 900) };
            var screen = new ReplanBoardScreen();
            var guide = new CrystalSphereGuidance();
            var session = panel.Calculation;
            T Field<T>(string name) => (T)typeof(CrystalSphereAssistantPanel).GetField(name, fields)!.GetValue(panel)!;
            var liveRoot = root.GetTree().Root;
            CrystalSphereLiveSnapshot Capture() => CrystalSphereLiveCapture.Capture(run, liveRoot, runtime.Detection.DisplayVersion);
            async Task Until(Func<bool> done)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!done())
                {
                    if (session.Fault != null) throw session.Fault;
                    if (session.Comparison?.Fault is { } error) throw error;
                    if (watch.Elapsed.TotalSeconds > 10)
                        throw new TimeoutException($"Crystal replan: {session.StopReason}/{session.Progress}/{session.GoldProgress}");
                    await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }
            try
            {
                panel.Initialize(run, runtime);
                root.AddChild(panel);
                Field<CheckButton>("_includeEnchantments").SetPressedNoSignal(!six);
                Field<CheckButton>("_includeDriftwood").SetPressedNoSignal(!six);
                var preview = Capture();
                var branch = preview.Branches[six ? 1 : 0];
                panel.ShowSnapshot(preview with { Branches = [branch] }, startDiscovery: false);
                panel.OpenSession();
                var source = session.Source;
                var box = source.Items.Single(i => i.Kind == "RELIC");
                var card = source.Items.First(i => i.Kind.StartsWith("CARD_") &&
                    (i.X + 2 < box.X || i.X > box.X + 4 || i.Y + 2 < box.Y || i.Y > box.Y + 4));
                var empty = Enumerable.Range(0, 121).Where(i => source.Hidden[i] && source.Occupancy[i] == -1 &&
                    (Math.Abs(i / 11 - card.X) > 1 || Math.Abs(i % 11 - card.Y) > 1) &&
                    (i / 11 < box.X - 1 || i / 11 > box.X + 4 || i % 11 < box.Y - 1 || i % 11 > box.Y + 4))
                    .Select(i => new PredictorCrystalStep(i / 11, i % 11, PredictorCrystalTool.Small)).Take(2).ToArray();
                var reveal = new PredictorCrystalStep(card.X, card.Y, PredictorCrystalTool.Big);
                var corners = (from dx in new[] { 0, 3 } from dy in new[] { 0, 3 }
                    select new PredictorCrystalStep(box.X + dx, box.Y + dy, PredictorCrystalTool.Big)).ToArray();
                ImmutableArray<PredictorCrystalStep> steps = six ? [reveal, .. corners, empty[0]] : [reveal, .. empty];
                var played = PredictorCrystalExplorer.Replay(source, steps);
                var row = new CrystalRewardRoute(steps, played.Rewards);
                if (!six) row = PredictorCrystalExplorer.WithRerolls(row, played);
                var offers = PredictorCrystalExplorer.Options(row).ToArray();
                var deal = offers.First(o => o.Kind == PredictorRewardKind.Card &&
                    (six || o.UpgradeLevel > 0 && o.Enchantment != null && !played.Rewards.SelectMany(r => r.Cards).Any(o.MatchesCard)));
                ImmutableArray<CrystalRewardOption> targets = six
                    ? [deal, offers.Single(o => o.Kind == PredictorRewardKind.Relic && o.Key.IsValid)] : [deal];
                CrystalPredictionSession.Checkpoint? oppositePreview = null;
                if (blankFinish)
                {
                    // Force a real all-blank endpoint even if worker scheduling
                    // would otherwise discover a better path and prune it.
                    var blank = Enumerable.Range(0, 121).Where(i => source.Hidden[i] && source.Occupancy[i] < 0)
                        .Take(source.Remaining).Select(i => new PredictorCrystalStep(i / 11, i % 11, PredictorCrystalTool.Small)).ToImmutableArray();
                    var offered = new CrystalOptionProjection(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty,
                        new("Found", 0, blank, []), 0);
                    var verified = new PredictorCrystalGoldSearch(source, [], true, true).Advance(TimeSpan.Zero, offered);
                    Check(verified.SelectedPlan != null &&
                        new PredictorCrystalGoldSearch(source, targets, true, true).Advance(TimeSpan.Zero, offered).SelectedPlan == null,
                        "a blank finish is valid only without targets and has no Driftwood picker");
                    panel.ApplyUpdate(new([], Projection:verified));
                    targets = [];
                    Check(!Field<Button>("_use").Disabled && session.Selected.IsEmpty, "verified blank witness enables the real guide button");
                    GD.Print($"CRYSTAL_BLANK_READY mode={branch.Mode} path={string.Join(' ', blank.Select(s => $"({s.X},{s.Y})"))}");
                }
                else
                {
                    oppositePreview = await CheckCrystalEntryPreview(panel, preview, targets, row, Capture, Until, Check);
                    panel.ShowSnapshot(preview with { Branches = [branch] }, startDiscovery: false);
                    panel.OpenSession();
                    if (!six)
                        RunCrystalLifecycleChecks(root, run, runtime, preview, PredictorCrystalExplorer.Project(source, [row], []), Check);
                }
                var requested = new List<PredictorCrystalSolution>();
                panel.GuideRequested += (snapshot, mode, solution) =>
                {
                    if (requested.Count == 0) guide.Initialize(run, runtime, snapshot, mode, solution);
                    requested.Add(solution);
                };
                // Present real verified offers without waiting for an exhaustive six-move index.
                foreach (var target in targets)
                {
                    var proof = PredictorCrystalExplorer.VerifySelection(source, row, session.Selected.Add(target))!;
                    Check(proof != null, "initial joint witness");
                    panel.ApplyUpdate(new([], Projection: new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty.Add(target, proof!), null, 0)));
                    panel.SelectOption(target);
                }
                var use = Field<Button>("_use");
                var summary = Field<Label>("_summary");
                use.EmitSignal(Button.SignalName.Pressed);
                Check(requested.Count == 1 && session.Selected.SequenceEqual(targets),
                    blankFinish ? "guide starts from a verified rewardless witness" : "guide starts with selected ordered goals");
                root.AddChild(guide);
                guide.SetProcess(false);
                session.Suspend();
                panel.Hide();
                var oldQueue = session.Updates;
                var oldSearch = session.Reachability;
                if (six) await CardPileCmd.AddCurseToDeck<Debt>(player);
                else await PlayerCmd.LoseGold(ev.DynamicVars["UncoverFutureCost"].BaseValue, player, GoldLossType.Spent);
                var game = new CrystalSphereMinigame(player, ev.Rng, six ? 6 : 3);
                typeof(NCrystalSphereScreen).GetField("_entity", fields)!.SetValue(screen, game);
                root.AddChild(screen);
                var observe = typeof(CrystalSphereLiveCapture).GetMethod("ObserveClick", BindingFlags.NonPublic | BindingFlags.Static)!;
                async Task Dig(PredictorCrystalStep step, CrystalSphereMinigame? board = null)
                {
                    board ??= game;
                    var cell = board.cells[step.X, step.Y];
                    Check(cell.IsHidden, "all simulated player clicks have legal centers");
                    board.SetTool(step.Tool == PredictorCrystalTool.Big ? CrystalSphereMinigame.CrystalSphereToolType.Big :
                        CrystalSphereMinigame.CrystalSphereToolType.Small);
                    var task = board.CellClicked(cell);
                    observe.Invoke(null, [board, task]); // host does not attach Harmony
                    await task;
                }
                if (blankFinish)
                {
                    T GuideField<T>(string name) => (T)typeof(CrystalSphereGuidance).GetField(name, fields)!.GetValue(guide)!;
                    var plan = requested.Single();
                    for (int i = 0; i < plan.Steps.Length; i++)
                    {
                        guide._Process(1);
                        Check(GuideField<string>("_messageKey") == "guide_step" && GuideField<int>("_progress") == i,
                            "rewardless guide shows each real step");
                        var step = plan.Steps[i];
                        if (wrongLast && i == plan.Steps.Length - 1)
                        {
                            int otherCell = Enumerable.Range(0, 121).Last(c => source.Hidden[c] && source.Occupancy[c] < 0);
                            step = new(otherCell / 11, otherCell % 11, PredictorCrystalTool.Small);
                            Check(!plan.Steps.Contains(step), "different empty cell for the last move");
                        }
                        await Dig(step);
                    }
                    guide._Process(1);
                    Check(game.DivinationCount == 0 && GuideField<bool>("_stopped") == wrongLast &&
                        GuideField<string>("_messageKey") == (wrongLast ? "guide_stale" : "guide_done"),
                        "the last blank still requires the expected reveal and no reward picker");
                    GD.Print($"CRYSTAL_BLANK_FINISH mode={branch.Mode} wrongLast={wrongLast} state={GuideField<string>("_messageKey")}");
                    return;
                }
                if (!six)
                {
                    panel.OpenSession();
                    Check(!session.Stale && ReferenceEquals(session.Reachability, oldSearch) && session.Snapshot!.BoardId != null,
                        "normal entry reuses the untouched preview and binds the native board");
                }
                else CheckCrystalActualEntry(root, run, runtime, oppositePreview!, 6, 6, Check);
                await Dig(empty[0]);
                if (!six) CheckCrystalActualEntry(root, run, runtime, oppositePreview!, 3, 2, Check);
                guide._Process(1);
                Check((bool)typeof(CrystalSphereGuidance).GetField("_stopped", fields)!.GetValue(guide)!, "old guidance stops on deviation");
                if (six) { await Dig(reveal); await Dig(corners[0]); }
                var changed = Capture();
                var origin = changed.Origin!;
                Check(preview.CanContinueBoard(six ? 1 : 0, changed) && !preview.CanContinueBoard(six ? 0 : 1, changed),
                    "same layout cannot substitute another payment branch");
                foreach (var foreign in new[] { origin with { Run = -1 }, origin with { Event = -1 }, origin with { Player = -1 }, null })
                    Check(!session.TryReplan(changed with { Origin = foreign }, true), "no foreign or unbound continuation");
                var actual = changed.Branches.Single().Snapshot;
                var seat = actual.Context.Crystal!;
                foreach (var other in new[] { seat with { PlayerSlot = seat.PlayerSlot + 1 }, seat with { PlayerNetId = seat.PlayerNetId + 1 } })
                    Check(!session.TryReplan(changed with { Branches = [("Remaining", actual with { Context = actual.Context with { Crystal = other } })] }, true),
                        "slot and network identity are both required");
                using (var uncertain = new CrystalPredictionSession())
                {
                    uncertain.RestoreSession(panel.SuspendSession()! with { Selected = targets.Add(CrystalRewardOption.AnyRelic),
                        Worker = null, Updates = new(), Projection = new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty, null, 0) });
                    Check(!uncertain.TryReplan(changed, true), "an unspecified reward cannot silently relax the request");
                    uncertain.ApplyUpdate(new([], CrystalPredictionSession.DiscoveryStop.UserPaused, CandidatesComplete: true));
                    Check(!uncertain.SelectionUnreachable, "paused search and completed candidate list alone never prove absence");
                }
                var otherEvent = (CrystalSphere)ModelDb.Event<CrystalSphere>().ToMutable();
                await otherEvent.BeginEvent(player, null, false);
                var duplicate = new CrystalSphereMinigame(player, otherEvent.Rng, six ? 6 : 3);
                await Dig(empty[0], duplicate);
                if (six) { await Dig(reveal, duplicate); await Dig(corners[0], duplicate); }
                var duplicateCapture = CrystalSphereLiveCapture.CaptureScene(run, player, otherEvent, duplicate, runtime.Detection.DisplayVersion);
                Check(CrystalSphereGuidance.Matches(actual, duplicateCapture.Branches[0].Snapshot, false) &&
                    !session.TryReplan(duplicateCapture, true), "another native occurrence with indistinguishable progress cannot inherit");
                Check(!session.TryReplan(CrystalSphereLiveCapture.CaptureScene(run, player, ev, duplicate, runtime.Detection.DisplayVersion), true),
                    "a screen owned by the same player but bound to another event cannot supply progress");
                var pending = new TaskCompletionSource();
                observe.Invoke(null, [game, pending.Task]);
                panel.OpenSession();
                panel.Refresh();
                Check(!session.Stale && ReferenceEquals(oldSearch, session.Reachability) && use.Disabled, "wait for a pending native reveal");
                pending.SetResult();
                panel.OpenSession();
                panel.Show();
                Check(!session.Stale && session.Selected.SequenceEqual(targets) && session.Source.Remaining == game.DivinationCount &&
                    !ReferenceEquals(session.Updates, oldQueue) && !ReferenceEquals(session.Reachability, oldSearch) &&
                    session.Projection.SelectedPlan == null && use.Disabled, "fresh search has targets but no previous guidance or cache");
                oldQueue.Enqueue(new([], Projection: new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty, requested[0], 999)));
                await Until(() => session.Projection.SelectedPlan != null && panel.IsPresentationReady);
                var rescued = session.Projection.SelectedPlan!;
                Check(rescued.Steps.Length == game.DivinationCount && !use.Disabled && session.Projection.Gold != 999 &&
                    CrystalSphereLiveCapture.Fingerprint(run, liveRoot) == changed.Fingerprint, "recovered plan is current and read-only");
                Check(!session.TryReplan(changed with { BoardId = -1 }, true), "same seed and layout in another native board");
                var replay = PredictorCrystalExplorer.Replay(session.Source, rescued.Steps);
                var replayRow = new CrystalRewardRoute(rescued.Steps, replay.Rewards);
                if (!six) replayRow = PredictorCrystalExplorer.WithRerolls(replayRow, replay);
                Check(PredictorCrystalExplorer.VerifySelection(session.Source, replayRow, targets) != null, "replay delivers exact selection");
                foreach (var step in rescued.Steps) await Dig(step, duplicate);
                Check(CrystalSphereGuidance.Matches(replay.ExportCrystal(),
                    CrystalSphereLiveCapture.CaptureBoard(actual.Context, actual.State, duplicate), true),
                    "native replay agrees on final cells and revealed reward order");
                use.EmitSignal(Button.SignalName.Pressed);
                Check(requested.Count == 2 && ReferenceEquals(requested[1], rescued), "only new witness starts guidance");
                GD.Print($"CRYSTAL_RECOVERED six={six} targets={string.Join(',', targets.Select(t => t.CacheKey))} remaining={rescued.Steps.Length} rerolls={rescued.RerollRewardIndices.Length}");
                if (!six)
                {
                    Check(rescued.RerollRewardIndices.Length > 0 && session.IncludeEnchantments && session.IncludeDriftwood,
                        "reroll, upgrade and enchantment constraints survive");
                    panel.Refresh();
                    Check(session.Selected.SequenceEqual(targets) && session.Projection.SelectedPlan == null, "manual re-read on same board");
                    return;
                }
                // The player loses another move immediately before pressing Start.
                // Three box corners are still hidden and two moves cannot cover them.
                await Dig(empty[1]);
                use.EmitSignal(Button.SignalName.Pressed);
                Check(requested.Count == 2 && session.Projection.SelectedPlan == null && use.Disabled, "no cross-revision callback");
                Check(!preview.CanContinueBoard(0, Capture()), "two remaining moves on the six-move board cannot identify a paid three-move entry");
                await Until(() => session.Projection.GoldComplete && panel.IsPresentationReady);
                Check(session.Selected.SequenceEqual(targets) && session.Projection.SelectedPlan == null && use.Disabled,
                    "unreachable combination stays selected without advertising the old plan");
                foreach (var language in new[] { "en", "zh" })
                {
                    panel.ApplyLanguage(language);
                    await Until(() => panel.IsPresentationReady);
                    var text = JsonUiTextProvider.CreatePredictorUi13(language);
                    var emptyState = Field<Label>("_emptyState");
                    Check(summary.Text == text.Get("predictor.crystal.joint_unreachable") && emptyState.IsVisibleInTree() &&
                        emptyState.Text == text.Get("predictor.crystal.joint_adjust"), "unreachable summary and actionable hint " + language);
                }
                var remove = Field<VBoxContainer>("_targetRow").GetChildren().OfType<Button>().Last();
                Check(remove.IsVisibleInTree() && !remove.Disabled, "unreachable target is removable");
                remove.EmitSignal(Button.SignalName.Pressed);
                await Until(() => session.Projection.SelectedPlan != null && panel.IsPresentationReady);
                Check(session.Selected.SequenceEqual([deal]) && !use.Disabled, "already revealed card is retained after removing the box");
                foreach (var step in session.Projection.SelectedPlan!.Steps) await Dig(step);
                Check(game.DivinationCount == 0, "native board accepts the repaired suffix");
                GD.Print("CRYSTAL_UNREACHABLE remaining=2 retained=2 removed=1 nativeFinish=true");
            }
            finally
            {
                var worker = session.Worker;
                panel.Free(); guide.Free(); screen.Free();
                if (worker != null) await worker;
            }
        }
    }
}

// Supply the live entity to the normal capture path without a running NGame.
internal partial class ReplanBoardScreen : NCrystalSphereScreen
{
    public override void _Ready() { }
    public override void _EnterTree() { }
    public override void _ExitTree() { }
}
