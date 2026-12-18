using System.Collections.Immutable;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.PredictionSessions;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;

internal static partial class UiSurfaceChecks
{
    private static async Task<CrystalPredictionSession.Checkpoint> CheckCrystalEntryPreview(CrystalSphereAssistantPanel panel, CrystalSphereLiveSnapshot preview,
        ImmutableArray<CrystalRewardOption> goals, CrystalRewardRoute witness, Func<CrystalSphereLiveSnapshot> capture,
        Func<Func<bool>, Task> until, Action<bool, string> check)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(string name) => (T)typeof(CrystalSphereAssistantPanel).GetField(name, fields)!.GetValue(panel)!;
        var session = panel.Calculation;
        var compare = Field<Button>("_compareEntries");
        var switchEntry = Field<Button>("_switchEntry");
        var pause = Field<Button>("_pauseComparison");
        var outcomes = Field<Label[]>("_entryOutcome");
        var use = Field<Button>("_use");
        var branch = Field<OptionButton>("_branch");
        var comparison = Field<Control>("_entryComparison");
        var tree = panel.GetTree();
        var requests = new List<(string Mode, PredictorCrystalSolution Plan)>();
        void Requested(CrystalSphereLiveSnapshot snapshot, string mode, PredictorCrystalSolution plan) => requests.Add((mode, plan));
        panel.GuideRequested += Requested;
        try
        {
            panel.ShowSnapshot(preview);
            panel.OpenSession();
            check(preview.Entry is { CanPay: true, CanBorrow: true } && compare.IsVisibleInTree() && !compare.Disabled,
                $"two live payment choices allow opt-in comparison ({preview.Entry})");
            await until(() => session.Projection.Available.ContainsKey(goals[0]) && panel.IsPresentationReady);
            var tiles = Field<Dictionary<CrystalRewardOption,Control>>("_optionTiles");
            tiles[goals[0]].GetChild<Button>(0).EmitSignal(Button.SignalName.Pressed);
            var original = session.Reachability;
            var originalQueue = session.Updates;
            check(session.Selected.SequenceEqual([goals[0]]) && session.Projection.SelectedPlan != null && !use.Disabled,
                "a native candidate tile starts a real three-move request");
            compare.EmitSignal(Button.SignalName.Pressed);
            var other = session.Comparison!;
            check(other is { Branch: 1 } && comparison.IsVisibleInTree() && switchEntry.Disabled && !use.Disabled &&
                ReferenceEquals(original, session.Reachability) && ReferenceEquals(originalQueue, session.Updates),
                "pending comparison does not replace current proof or candidate search");
            pause.EmitSignal(Button.SignalName.Pressed);
            check(other!.Paused && !other.Projection.GoldComplete && !session.Stale, "a comparison can pause independently");
            pause.EmitSignal(Button.SignalName.Pressed);
            await until(() => other.Projection.SelectedPlan != null);
            var paid = session.Projection.SelectedPlan!;
            var debt = other.Projection.SelectedPlan!;
            check(paid.Steps.Length == 3 && debt.Steps.Length == 6 && !switchEntry.Disabled && !use.Disabled,
                "each option has its own legal witness for the same target");
            for (int i = 0; i < 2; i++)
            {
                var plan = i == 0 ? paid : debt;
                var board = preview.Branches[i].Snapshot;
                var replay = PredictorCrystalExplorer.Replay(board, plan.Steps);
                var row = new CrystalRewardRoute(plan.Steps, replay.Rewards);
                if (session.IncludeDriftwood) row = PredictorCrystalExplorer.WithRerolls(row, replay);
                check(PredictorCrystalExplorer.VerifySelection(board, row, session.Selected) is { } verified &&
                    plan.RerollRewardIndices.SequenceEqual(verified.RerollRewardIndices) &&
                    plan.Takes.SequenceEqual(verified.Takes) && !plan.BoardOutcome.RevealedCurse && plan.BoardOutcome.Offered ==
                        replay.Rewards.Where(r => r.Kind == PredictorRewardKind.Gold).Sum(r => r.GoldAmount),
                    "each payment branch verifies its own reroll and take order");
            }
            GD.Print($"CRYSTAL_ENTRY_BOTH target={goals[0].CacheKey} paid={preview.Entry!.Paid} board3={paid.BoardOutcome} board6={debt.BoardOutcome}");
            foreach (string lang in new[] { "zh", "en" })
            {
                panel.ApplyLanguage(lang);
                var text = JsonUiTextProvider.CreatePredictorUi13(lang);
                for (int i = 0; i < 2; i++)
                {
                    var result = i == 0 ? session.Projection : other.Projection;
                    var plan = result.SelectedPlan!;
                    var board = plan.BoardOutcome;
                    int net = board.Collected + (i == 0 ? -preview.Entry.Paid : preview.Entry.DebtGold);
                    check(outcomes[i].Text.Contains(string.Format(text.Get("predictor.crystal.entry_income"),
                            board.Offered, board.Collected, net)) &&
                        (plan.RerollRewardIndices.IsEmpty || outcomes[i].Text.Contains(
                            string.Format(text.Get("predictor.crystal.reroll_count"), plan.RerollRewardIndices.Length))) &&
                        outcomes[i].Text.Contains(text.Get("predictor.crystal.entry_optimal")) == result.GoldComplete,
                        $"correct branch, net, rerolls and optimality in {lang}");
                }
                foreach (float scale in new[] { 1f, .8f })
                {
                    panel.Scale = Vector2.One * scale;
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    var bounds = panel.GetGlobalRect();
                    check(comparison.IsVisibleInTree() && bounds.Encloses(comparison.GetGlobalRect()) &&
                        outcomes.All(o => o.Size.Y >= o.GetMinimumSize().Y && bounds.Encloses(o.GetGlobalRect())) &&
                        !outcomes[0].GetGlobalRect().Intersects(outcomes[1].GetGlobalRect()) &&
                        bounds.Encloses(switchEntry.GetGlobalRect()) && bounds.Encloses(use.GetGlobalRect()),
                        $"entry outcomes and controls fit {lang} at {scale}");
                }
            }
            panel.Scale = Vector2.One;
            var checkpoint = panel.SuspendSession()!;
            panel.RestoreSession(checkpoint);
            panel.OpenSession();
            check(session.Comparison?.Projection.SelectedPlan != null && session.Selected.SequenceEqual([goals[0]]),
                "close and reopen retains both proofs");
            switchEntry.EmitSignal(Button.SignalName.Pressed);
            check(branch.Selected == 1 && session.Branch == 1 && session.Selected.SequenceEqual([goals[0]]) &&
                session.Projection is { SelectedPlan.Steps.Length: 6, Available.Count: 0 } && !use.Disabled && requests.Count == 0,
                "switch preserves request without publishing other branch candidates, starting guidance or paying");
            use.EmitSignal(Button.SignalName.Pressed);
            check(requests.Count == 1 && requests[0].Mode == "Six" && requests[0].Plan.Steps.Length == 6,
                "only explicit guidance starts the selected six-move witness");
            if (goals.Length == 2)
            {
                // A real six-reveal witness supplies the second tile without a
                // requirement to enumerate the entire candidate list first.
                var joint = PredictorCrystalExplorer.VerifySelection(session.Source, witness, goals)!;
                panel.ApplyUpdate(new([], Projection: new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty.Add(goals[1], joint), null, 0)));
                var previous = session.Comparison;
                panel.SelectOption(goals[1]);
                check(!ReferenceEquals(previous, session.Comparison) && session.Comparison!.Projection.SelectedPlan == null &&
                    switchEntry.Disabled && session.Selected.SequenceEqual(goals), "retargeting immediately drops the previous paid answer");
                await until(() => session.Comparison!.Projection.GoldComplete);
                var text = JsonUiTextProvider.CreatePredictorUi13("en");
                check(session.Comparison!.Projection.SelectedPlan == null &&
                    outcomes[0].Text.Contains(text.Get("predictor.crystal.entry_impossible")) && switchEntry.Disabled && !use.Disabled,
                    "the normal box cannot be opened with three reveals and the six-reveal proof stays usable");
                GD.Print($"CRYSTAL_ENTRY_ONLY_SIX targets={string.Join(',',goals.Select(g => g.CacheKey))} paid={outcomes[0].Text.Replace('\n',' ')}");
                panel.SelectOption(goals[1]);
                await until(() => session.Comparison!.Projection.SelectedPlan != null);
            }
            var oppositePreview = goals.Length == 1 ? panel.SuspendSession() : null;
            branch.Select(0); branch.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
            check(session.Branch == 0 && session.Selected.SequenceEqual([goals[0]]) &&
                session.Projection.SelectedPlan!.Steps.Length == 3, "dropdown keeps compared targets and the paid proof");
            use.EmitSignal(Button.SignalName.Pressed);
            check(requests.Count == 2 && requests[1].Mode == "Three" && requests[1].Plan.Steps.Length == 3 &&
                capture().Fingerprint == preview.Fingerprint, "guidance requests and comparison never mutate native state");
            oppositePreview ??= panel.SuspendSession()!;
            panel.Refresh();
            check(session.Comparison == null && session.Selected.IsEmpty && !comparison.Visible, "refresh retires both preview revisions");
            return oppositePreview;
        }
        finally { panel.GuideRequested -= Requested; }
    }

    private static void CheckCrystalActualEntry(Node root, RunState run, ModRuntimeSnapshot runtime,
        CrystalPredictionSession.Checkpoint checkpoint, int opening, int remaining, Action<bool,string> check)
    {
        var panel = new CrystalSphereAssistantPanel { Size = new(1600, 900) };
        try
        {
            var other = checkpoint.Comparison!;
            var proof = other.Projection.SelectedPlan;
            check(other.Source.Remaining == opening && proof?.Steps.Length == opening &&
                checkpoint.Snapshot.Branches[checkpoint.Branch].Snapshot.Remaining != opening,
                "the player left the panel looking at the opposite entry");
            panel.Initialize(run, runtime);
            root.AddChild(panel);
            panel.RestoreSession(checkpoint);
            panel.OpenSession();
            var session = panel.Calculation;
            check(!session.Stale && !session.CanCompare && session.Comparison == null &&
                session.Source.Remaining == remaining && session.Selected.SequenceEqual(checkpoint.Selected) &&
                session.Snapshot!.BoardId != null, "native entry keeps the compared targets on the actual board");
            check(remaining == opening ? ReferenceEquals(proof, session.Projection.SelectedPlan) :
                session.Projection.SelectedPlan == null && session.Running,
                "only the untouched actual branch may adopt its own proof");
            GD.Print($"CRYSTAL_ENTRY_ACTUAL opening={opening} remaining={remaining} reused={remaining == opening}");
        }
        finally { panel.Free(); }
    }

    private static async Task CheckCrystalEntryTerms(Node root, ModRuntimeSnapshot runtime, Action<bool,string> check)
    {
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = RunState.CreateForTest([player], seed: "000000000000", ascensionLevel: 10);
        run.CurrentActIndex = 1;
        LocalContext.NetId = player.NetId;
        player.AddRelicInternal(ModelDb.Relic<LuckyFysh>().ToMutable(), silent: true);
        player.AddRelicInternal(ModelDb.Relic<BowlerHat>().ToMutable(), silent: true);
        player.AddRelicInternal(ModelDb.Relic<DarkstonePeriapt>().ToMutable(), silent: true);
        player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
        var ev = (CrystalSphere)ModelDb.Event<CrystalSphere>().ToMutable();
        await ev.BeginEvent(player, null, false);
        player.Gold = 7;
        CrystalSphereLiveSnapshot Capture() => CrystalSphereLiveCapture.CaptureScene(run, player, ev, null, runtime.Detection.DisplayVersion);
        var preview = Capture();
        check(preview.Entry is { CanPay: true, Paid: 7, Price: > 7, DebtCards: 1, DebtGold: 18, DebtMaxHp: 6 },
            "payment clamps to zero and Debt triggers Lucky Fysh, Bowler Hat and Darkstone Periapt");
        var paid = preview.Branches[0].Snapshot;
        var curse = paid.Items.First(i => i.Kind == "CURSE" && i.X >= 0);
        var curseSteps = Enumerable.Range(0, 121).Where(i => paid.Hidden[i] && paid.Occupancy[i] < 0)
            .Take(2).Select(i => new PredictorCrystalStep(i / 11, i % 11, PredictorCrystalTool.Small))
            .Append(new(curse.X, curse.Y, PredictorCrystalTool.Big)).ToImmutableArray();
        var curseWitness = new CrystalOptionProjection(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty,
            new("Found", 0, curseSteps, []), 0);
        var permitted = new PredictorCrystalGoldSearch(paid, [], false).Advance(TimeSpan.Zero, curseWitness);
        check(permitted.SelectedPlan?.BoardOutcome.RevealedCurse == true &&
            new PredictorCrystalGoldSearch(paid, [], true).Advance(TimeSpan.Zero, curseWitness).SelectedPlan == null,
            "a revealed board curse is separate from Debt, including on a rewardless path");
        var options = (List<EventOption>)typeof(EventModel).GetField("_currentOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ev)!;
        var original = options[0];
        options[0] = new EventOption(ev, null, original.TextKey);
        var locked = Capture();
        check(locked.Fingerprint != preview.Fingerprint && locked.Entry is { CanPay: false, CanBorrow: true }, "native lock affects only its own entry");
        var panel = new CrystalSphereAssistantPanel();
        try
        {
            panel.Initialize(run, runtime);
            root.AddChild(panel);
            panel.ShowSnapshot(locked, startDiscovery: false);
            panel.Calculation.CompareEntries();
            check(panel.Calculation.Branch == 1 && panel.Calculation.Comparison is { Branch: 0, Available: false, Worker: null } &&
                !panel.Calculation.SelectionUnreachable, "unavailable entry is distinct from an impossible objective");
        }
        finally { panel.Free(); options[0] = original; }
        await PlayerCmd.LoseGold(ev.DynamicVars["UncoverFutureCost"].BaseValue, player, GoldLossType.Spent);
        check(player.Gold == preview.Branches[0].Snapshot.State.GoldBudget, "native clamped payment matches preview");
        player.Gold = 7;
        int life = player.Creature.MaxHp;
        await CardPileCmd.AddCurseToDeck<Debt>(player);
        check(player.Gold == preview.Branches[1].Snapshot.State.GoldBudget && player.Creature.MaxHp - life == preview.Entry!.DebtMaxHp,
            "native Debt entry gold and max HP agree with prepayment terms");
        GD.Print($"CRYSTAL_ENTRY_COSTS {preview.Entry} locked=Three");

        // The four corners rule only excludes a board chest. A three-move
        // branch can still earn a relic through a real Pael's Wing sacrifice.
        var wing = (PaelsWing)ModelDb.Relic<PaelsWing>().ToMutable();
        wing.RewardsSacrificed = 1;
        player.AddRelicInternal(wing, silent:true);
        var withWing = Capture();
        var source = withWing.Branches[1].Snapshot;
        var card = source.Items.First(i => i.Kind.StartsWith("CARD_"));
        var steps = Enumerable.Range(0, 121)
            .Where(i => source.Hidden[i] && source.Occupancy[i] < 0)
            .Take(5).Select(i => new PredictorCrystalStep(i / 11, i % 11, PredictorCrystalTool.Small))
            .Append(new(card.X, card.Y, PredictorCrystalTool.Big)).ToImmutableArray();
        var played = PredictorCrystalExplorer.Replay(source, steps);
        var row = new CrystalRewardRoute(steps, played.Rewards) { WingOptions = PredictorCrystalWing.Options(played, false) };
        var gift = row.WingOptions.Where(o => o.Kind == PredictorRewardKind.Relic && o.Key.IsValid)
            .Select(o => (Target: o, Proof: PredictorCrystalExplorer.VerifySelection(source, row, [o])))
            .First(p => p.Proof?.SacrificeRelics.Contains(p.Target.Key) == true);
        using var session = new CrystalPredictionSession();
        session.Begin(withWing, 1, true, false, false, start:false);
        session.ApplyUpdate(new([], Projection:new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty
            .Add(gift.Target, gift.Proof!), null, 0)));
        session.SelectOption(gift.Target);
        session.Pause();
        session.CompareEntries();
        var other = session.Comparison!;
        await other.Worker!.WaitAsync(TimeSpan.FromSeconds(8));
        session.Advance(0, true, 8, 2);
        if (other.Fault != null) throw other.Fault;
        check(other.Projection.SelectedPlan is { Steps.Length: 3 } solution &&
            solution.SacrificeRelics.Contains(gift.Target.Key) && solution.RewardActions.Any(a => a.Kind == CrystalRewardActionKind.Sacrifice),
            "the same relic is reachable on three moves through Pael's Wing");
        var plan = other.Projection.SelectedPlan!;
        var payout = PredictorCrystalExplorer.Replay(other.Source, plan.Steps);
        int before = player.Gold;
        foreach (var reward in payout.Rewards.Where(r => r.Kind == PredictorRewardKind.Gold))
            await PlayerCmd.GainGold(reward.GoldAmount, player);
        check(player.Gold - before == plan.BoardOutcome.Collected && plan.BoardOutcome.Collected < (int)(plan.BoardOutcome.Offered * 1.25m),
            "native per-pile Bowler Hat rounding differs from multiplying the combined total");
        GD.Print($"CRYSTAL_ENTRY_WING target={gift.Target.CacheKey} sacrifice=Three gold={plan.BoardOutcome} native={player.Gold - before}");

        player.AddRelicInternal(ModelDb.Relic<Ectoplasm>().ToMutable(), silent:true);
        using var moneyOnly = new CrystalPredictionSession();
        var blockedGold = Capture();
        moneyOnly.Begin(blockedGold, 0, true, false, false, start:false);
        moneyOnly.CompareEntries();
        var otherMoney = moneyOnly.Comparison!;
        await otherMoney.Worker!.WaitAsync(TimeSpan.FromSeconds(8));
        moneyOnly.Advance(0, true, 8, 2);
        if (otherMoney.Fault != null) throw otherMoney.Fault;
        check(blockedGold.Entry is { DebtGold: 0, DebtCards: 1 } && otherMoney.Projection is
            { GoldComplete:true, SelectedPlan.BoardOutcome: { Offered: > 0, Collected: 0, RevealedCurse: false } },
            "gold-only proof distinguishes board gold from collectible gold with Ectoplasm");
        GD.Print($"CRYSTAL_ENTRY_GOLD_ONLY ectoplasm={otherMoney.Projection.SelectedPlan!.BoardOutcome}");
    }
}
