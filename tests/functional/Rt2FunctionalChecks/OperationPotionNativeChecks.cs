using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Tests.FastSearch;

internal static class OperationPotionNativeChecks
{
    private const string Seed = "000000000424";

    internal static int Run()
    {
        var version = NativeGameFixture.GameVersionOr("0.115.0");
        NativeWorkbenchCheckEnvironment.Initialize("OperationPotionNative", version);
        TestMode.IsOn = true;
        var standard = Colorless(GameMode.Standard, version);
        if (Enum.TryParse<GameMode>("Blitz", out var blitz))
        {
            var restricted = Colorless(blitz, version);
            Require(standard.Contains("MY_SHINIES") && !restricted.Contains("MY_SHINIES"),
                "Blitz removed a card from the ordinary pool or retained it in Blitz");
        }
        CheckThrow(version);
        Console.WriteLine($"OPERATION_POTION_NATIVE_PASS version={version}");
        return 0;
    }

    // RunState and CombatState gained optional parameters after 0.111.
    private static RunState Fixture(GameMode mode, params Player[] players)
    {
        var run = NativeGameFixture.CreateRun(players, Seed, mode);
        var ctor = typeof(CombatState).GetConstructors().Single(c => c.GetParameters().Any(p => p.Name == "runState"));
        var combat = (CombatState)ctor.Invoke(ctor.GetParameters().Select(p => p.Name == "runState" ? run : p.DefaultValue).ToArray());
        foreach (var player in players) combat.AddPlayer(player);
        return run;
    }

    private static string[] Colorless(GameMode mode, string version)
    {
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = Fixture(mode, player);
        var before = State(run);
        var context = PredictorOperationPotionTargetCapture.Capture(run, player.NetId, version);
        var fullPools = PredictorOperationCapture.CapturePotionPools(run, player, context.Catalog!);
        var projected = context.Operation!.CombatCardPools!.ColorlessCards.Select(c => c.Card.Key.Entry).ToArray();
        Require(projected.SequenceEqual(fullPools.ColorlessCards.Select(c => c.Card.Key.Entry)), "Full capture differs from hover");
        Require(State(run) == before, "Capture changed native state");
        var options = ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(player.UnlockState, ((IRunState)run).CardMultiplayerConstraint);
        var rng = new Rng(run.Rng.CombatCardGeneration.ToSerializable());
        var expected = CardFactory.GetDistinctForCombat(player, options, 3, rng).Select(c => c.Id.Entry).ToArray();
        var after = rng.ToSerializable();
        foreach (var key in new[] { "COLORLESS_POTION", "COSMIC_CONCOCTION" })
        {
            var result = PredictorOperationPotionQueries.Query(context, new("POTION", key));
            var actual = result.Cards.Select(c => c.Card.Key.Entry).ToArray();
            Console.WriteLine($"{mode}/{key} native={string.Join(',', expected)} predicted={string.Join(',', actual)}");
            Require(actual.SequenceEqual(expected) && result.RngAfter == new PredictorOperationEventRng(
                after.state0, after.state1, after.state2, after.state3, after.counter), $"{mode}/{key} factory mismatch");
            Require(result.Cards.All(c => c.Card.UpgradeLevel == (key == "COSMIC_CONCOCTION" ? c.Card.MaxUpgradeLevel : 0)),
                $"{mode}/{key} upgrades");
        }
        return projected;
    }

    private static void CheckThrow(string version)
    {
        var holder = Player.CreateForNewRun<Silent>(UnlockState.all, 1);
        var ally = Player.CreateForNewRun<Ironclad>(UnlockState.all, 2);
        var run = Fixture(GameMode.Standard, holder, ally);
        var attack = ModelDb.Potion<AttackPotion>().ToMutable();
        var brew = ModelDb.Potion<EntropicBrew>().ToMutable();
        holder.AddPotionInternal(attack, 0, true);
        holder.AddPotionInternal(brew, 1, true);
        ally.AddPotionInternal(ModelDb.Potion<AttackPotion>().ToMutable(), 0, true);
        var turn = typeof(CombatManager).GetField("_turnState", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!;
        object? previous = turn.GetValue(CombatManager.Instance);
        ulong? priorId = LocalContext.NetId;
        try
        {
            LocalContext.NetId = holder.NetId;
            var state = Activator.CreateInstance(turn.FieldType, holder.Creature.CombatState)!;
            turn.FieldType.GetProperty("IsInProgress")!.SetValue(state, true);
            turn.SetValue(CombatManager.Instance, state);
            PredictorOperationPotionSource Source(PotionModel bottle, int slot, Player target) =>
                new(new(PredictorLiveRunCapture.Id(bottle), PredictorLiveRunCapture.Key(bottle)), slot,
                    Aim: new(holder.NetId, target.NetId));
            OperationForecast Forecast(PotionModel bottle, int slot, Player target)
            {
                string before = State(run);
                var source = Source(bottle, slot, target);
                var observation = PredictorOperationPotionTargetCapture.CaptureLive(run, target.NetId, version, source);
                var result = PotionOperationForecast.Build(observation);
                Require(observation.Stamp == PredictorOperationPotionTargetCapture.ObservationStamp(run, target.NetId, source) &&
                    result.Faults.IsEmpty && before == State(run), "Throw changed either player's state or RNG");
                return result;
            }
            foreach (var target in new[] { holder, ally })
            {
                var predicted = Forecast(attack, 0, target).Branches.Single().Sections.Single().CardGroups.Single().Cards;
                var pool = target.Character.CardPool.GetUnlockedCards(target.UnlockState, ((IRunState)run).CardMultiplayerConstraint);
                var expected = CardFactory.GetDistinctForCombat(target, pool.Where(c => c.Type == CardType.Attack), 3,
                    new Rng(run.Rng.CombatCardGeneration.ToSerializable())).Select(c => c.Id.Entry).ToArray();
                Require(predicted.Select(c => c.Key.Entry).SequenceEqual(expected), "Wrong seat for a thrown attack potion");
                Console.WriteLine($"Throw {holder.NetId}->{target.NetId} attack={string.Join(',', expected)}");
            }
            while (ally.PotionSlots.Count(p => p == null) > 1)
                ally.AddPotionInternal(ModelDb.Potion<AttackPotion>().ToMutable(), silent: true);
            var thrown = Source(brew, 1, ally);
            var stamp = PredictorOperationPotionTargetCapture.ObservationStamp(run, ally.NetId, thrown);
            var stream = PredictorOperationCapture.TryNonCombatGeneration(ally) ?? run.Rng.CombatPotionGeneration;
            stream.NextInt(10);
            Require(stamp != PredictorOperationPotionTargetCapture.ObservationStamp(run, ally.NetId, thrown),
                "Recipient generation did not invalidate preview");
            foreach (var target in new[] { ally, holder })
            {
                var generated = Forecast(brew, 1, target).Branches.Single().Sections.Single().Rows.Single().Models;
                var cursor = PredictorOperationCapture.TryNonCombatGeneration(target) ?? run.Rng.CombatPotionGeneration;
                var copy = new Rng(cursor.ToSerializable());
                int count = target.PotionSlots.Count(p => p == null) + (target == holder ? 1 : 0);
                var expected = Enumerable.Range(0, count)
                    .Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(target, copy).Id.Entry).ToArray();
                Require(generated.Select(k => k.Entry).SequenceEqual(expected), "Brew used the wrong inventory or cursor");
                Console.WriteLine($"Throw {holder.NetId}->{target.NetId} brew={string.Join(',', expected)}");
            }
            ally.AddPotionInternal(ModelDb.Potion<AttackPotion>().ToMutable(), silent: true);
            Require(Forecast(brew, 1, ally).Notices.Contains("UiText:operation.potionSlotsFull"),
                "Giving Brew to a full ally must not free a target slot");
            holder.DiscardPotionInternal(attack, silent: true);
            holder.AddPotionInternal(ModelDb.Potion<AttackPotion>().ToMutable(), 0, true);
            bool stale = false;
            try { PredictorOperationPotionTargetCapture.CaptureLive(run, ally.NetId, version, Source(attack, 0, ally)); }
            catch (ArgumentException) { stale = true; }
            Require(stale, "Replacement bottle with the same ID retained a stale throw");
        }
        finally
        {
            turn.SetValue(CombatManager.Instance, previous);
            LocalContext.NetId = priorId;
        }
    }

    private static string State(RunState run) => JsonSerializer.Serialize(new
    {
        Players = run.Players.Select(p => p.ToSerializable()), Rng = run.Rng.ToSerializable()
    }, new JsonSerializerOptions { IncludeFields = true });

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("OPERATION_POTION_NATIVE " + message);
    }
}
