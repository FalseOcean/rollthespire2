using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Compatibility.ModPrediction;
using RolltheSpire2.Compatibility.ModPrediction.Things;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World.Beta109;

internal static class ThingsPredictionChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
            checks++;
        }
        void Unsupported(Action action)
        {
            try { action(); }
            catch (NotImplementedException) { checks++; return; }
            throw new InvalidOperationException("A local inventory observation escaped its scope");
        }

        // Recorded in a 3.3.0 game. Continuation starts after the rival's
        // opening raise, with the current bid already advanced twice.
        const string seed = "P7QQ83J42QLZ";
        ulong root = new RunRngSet(seed).Seed;
        // 3.3.2 native JourneyEncounterRouter and EventSelectionPolicy, same seed.
        TrainMember Event(string name) => new(new("EVENT", "THINGS_" + name), 1);
        TrainMember Enemy(string name) => new(new("ENCOUNTER", "THINGS_" + name + "_ENCOUNTER"), 1);
        var train = new ThingsTrain(
            [Enemy("DINING_CAR_WAITER"), Enemy("FOGHORN_SIGNALMAN"), Enemy("TEAPOT_CRAB_SEAGULL"), Enemy("TICKET_INSPECTOR")],
            [Enemy("BRAKE_FIEND"), Enemy("COALBELLY_FURNACE"), Enemy("CORSAIR_GALLEON")],
            [Event("AFTER_HOURS_GALLEY"), Event("COAL_TENDER"), Event("LUGGAGE_RACK"), Event("OPEN_SEA_WINDOW"),
             Event("REGISTERED_MAIL"), Event("SEA_SIGNAL_SWITCHBOX"), Event("STARLIGHT_BAR_CAR"), Event("SUNKEN_POSTBOX"),
             Event("TRAIN_AUCTION"), Event("UNCLAIMED_FREIGHT")]);
        Check(train.EventOrder(root).Take(2).SequenceEqual(new[] { train.Events[0].Key, train.Events[5].Key }),
            "train must reseed after excluding visited events");
        Check(train.EventOrder(root, k => k != train.Events[0].Key).First() == train.Events[5].Key, "visited train event");
        Check(train.Encounters(root, false).Take(5).SequenceEqual(new[] { 2, 0, 1, 3, 0 }.Select(i => train.Normal[i].Key)),
            "train normal cycle boundary");
        Check(train.Encounters(root, true).Take(4).SequenceEqual(new[] { 0, 2, 1, 0 }.Select(i => train.Elite[i].Key)),
            "train elite counter");
        var rail = new EncounterQueueSearchCondition(3, EncounterQueueKind.TrainEvent, SearchSequenceRangeMode.ExactSlot,
            1, [train.Events[0].Key]) { VariantKey = new("ACT", "THINGS_JOURNEY") };
        Check(rail.IsValid && !(rail with { Act = 1 }).IsValid && !(rail with { VariantKey = new("ACT", "GLORY") }).IsValid &&
            !(rail with { AllowedKeys = [train.Normal[0].Key] }).IsValid, "train queue identity or variant lost");
        var custom = train with
        {
            Events = train.Events.Where(m => m != train.Events[2]).Select(m => m == train.Events[8] ? m with { Weight = 5 } : m).ToArray(),
            Elite = [train.Elite[0] with { Weight = 5 }, train.Elite[1], train.Elite[2]]
        };
        Check(custom.EventOrder(root).Take(2).SequenceEqual(new[] { train.Events[5].Key, train.Events[4].Key }),
            "train event disabled or custom weight ignored");
        Check(custom.Encounters(root, true).Take(5).SequenceEqual(new[] { 0, 1, 0, 1, 0 }.Select(i => train.Elite[i].Key)),
            "weighted train elite repeat exclusion");
        Check(!ThingsTrain.Same(train, custom), "train settings not included in observation equality");
        var rng = new Rng(Beta109WorldRng.DeriveEventLocalSeed(root, 0, false, "THINGS_CORRIDOR_AUCTION"));
        var saved = rng.ToSerializable();
        Check(ThingsEvents.WinningPrice(new Rng(saved), 0, 15) == 185, "opening auction");
        Check(rng.ToSerializable().counter == saved.counter && rng.NextInt(100) < 88, "local copy moved native cursor");
        Check(ThingsEvents.WinningPrice(new Rng(rng.ToSerializable()), 1, 45) == 185, "continuation restarted");
        Check(ThingsEvents.WinningPrice(new Rng(saved), 6, 285) == 285, "last round");
        Check(!ThingsShop.Won(root, 2, 0), "first shop tie resolution");
        Check(Enumerable.Range(1, 12).Any(floor => ThingsShop.Won(root, floor, 0) != ThingsShop.Won(root, floor, 1)),
            "shop seat ignored");
        Check(ThingsEncounters.InitialCount("ThingsCorsairGalleonEncounter", 1) == 3 &&
              ThingsEncounters.InitialCount("ThingsChromaticSlimeWeak", 1) == 1, "summon slots counted");
        foreach (int n in new[] { 1, 2, 4, 5 })
            Check(ThingsEncounters.InitialCount("ThingsVakuuRemnantElite", n) == Math.Min(n, 4), "multiplayer count");
        Check(ThingsEncounters.InitialCount("NewEncounter", 1) == null, "unknown encounter guessed");

        var whistle = new ModelKey("RELIC", "THINGS_WHISTLE_BRASS");
        var bag = new PredictorRelicBag(false, [], [], []);
        var state = new PredictorState(2, new(1, 2, "test"), 99, [], [], [new(1, whistle, 1)], [], [], new(0, .4f), bag, bag);
        var context = new PredictorContext(seed, "0.115.0", new("CHARACTER", "IRONCLAD"), 10, "", "", [], [], [], 1);
        var local = context with { NextRoom = new(1, [], null) { ExternalInventory = [whistle] } };
        PredictorSettlementEffects.RequireImplementedInventory(state, context: local);
        Unsupported(() => PredictorSettlementEffects.RequireImplementedInventory(state, context: context));
        Unsupported(() => PredictorSettlementEffects.RequireImplementedRelic(whistle, context: local));
        Unsupported(() => PredictorSettlementEffects.RequireImplementedInventory(
            state with { Relics = [new(1, new("RELIC", "THINGS_OTHER"), 1)] }, context: local));
        // 3.3.2. Even in solo the four party events are present when the
        // Ancient consumes a slot. They are not valid effective targets.
        var solo = new EventImmutableEligibilityContext(WorldGameMode.Singleplayer, true, 1, true, 5, true)
            { ThingsRules = true };
        var party = solo with { GameMode = WorldGameMode.Multiplayer, PlayerCount = 2 };
        foreach (string name in new[] { "BRONZE_CAULDRON", "SPIKED_DOOR", "SILENT_BANQUET", "VOLUNTEERS_BURDEN" })
        {
            bool Excluded(EventImmutableEligibilityContext facts) => EventStaticEligibilityCatalog.Evaluate(
                new("EVENT", "THINGS_" + name), 2, RuntimeProfileId.Beta111, EventPoolSourceKind.ActLocal, facts).ShouldReject;
            Check(Excluded(solo) && !Excluded(party) && !Excluded(solo with { ThingsRules = false }) &&
                !Excluded(solo with { PlayerCountExact = false }), "party eligibility " + name);
        }
        ModelKey native = new("EVENT", "CRYSTAL_SPHERE"), mod = new("EVENT", "THINGS_DIVING_BELL");
        var catalog = new Beta109EventCatalogAuthoritySnapshot([native], true,
            Enumerable.Range(1,3).Select(i => new Beta109EventEpochSnapshot(i.ToString(), [], true, true, true)).ToArray(),
            true, "fixture") { ThingsRemovedEvents = [native], JourneyRemovedEvents = [] };
        foreach (string id in new[] { "THINGS_DEPTHS", "THINGS_JOURNEY", "HIVE" })
        {
            Check(EventPoolSequenceProjector.TryPrepare(id == "THINGS_JOURNEY" ? 3 : 2, new("ACT", id), true,
                [mod], [native], catalog, [mod, native], out var prepared, out _) &&
                prepared!.Candidates.Count == 2 && prepared.GeneratedQueue.Count == (id == "THINGS_DEPTHS" ? 1 : 2),
                "post-shuffle isolation " + id);
        }
        Beta109EncounterEntrySnapshot Boss(string name) =>
            new(new("ENCOUNTER", "THINGS_" + name + "_BOSS_ENCOUNTER"), Beta109RoomType.Boss, false, []);
        var journey = new Beta109ActGenerationSnapshot(3, new("ACT", "THINGS_JOURNEY"), 2, 14, [],
            [Boss("IMAGINATION_BEAST"), Boss("SUN_AND_MOON")], [], true, true, true) { ThingsAct = true };
        Check(journey.JourneyPair && !(journey with { ThingsAct = false }).JourneyPair &&
            !(journey with { OrderedGenerateAllEncounters = [Boss("SUN_AND_MOON")] }).JourneyPair, "unaudited boss pair");
        var entries = ModOperationPredictions.Settings.Select(e => e.Id).ToArray();
        foreach (var feature in new[] { "event:things", "rest:things", "potion:things", "shop:things", "shop:hextech-forge" })
            Check(entries.Count(id => id == feature) == 1, "missing or duplicate entry " + feature);
        Console.WriteLine($"Things prediction checks passed ({checks}).");
        return 0;
    }
}
