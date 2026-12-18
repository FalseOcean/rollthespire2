using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal static partial class PredictorLiveRunCapture
{
    // A hypothetical shelf / victory needs neither a reachable map edge nor a
    // replay of the current room. Include a teammate only if their pending
    // victory can change the shared chest.
    internal static PredictorNextRoom CaptureNextRoom(RunState run, Player player, string version,
        PredictorContext? previous, NextRoomCombat combat)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var unlocks = player.UnlockState.ToSerializable();
        var resolution = RuntimeVersionCompatibility.Resolve(version);
        var pools = new CrystalSphereCatalogCapture.CapturePools(run, player);
        var levels = new CatalogLevels(previous);
        var (catalog, _) = CrystalSphereCatalogCapture.Capture(run, player, pools, levels.Capture);
        catalog = CompleteCatalog(catalog, run, player, RuntimeProfilePolicies.EffectCatalogRules(resolution.ProfileId), pools);
        bool blitz = run.GameMode.ToString() == "Blitz";
        if (blitz)
        {
            // Unlocked pools can contain cards excluded by the run, e.g.
            // Royalties in Blitz. Apply the factory filter before any roll.
            var allowed = CardFactoryPools.ForRun(run, ModelDb.AllCards).Select(Key).ToHashSet();
            catalog = catalog with
            {
                CharacterCards = catalog.CharacterCards.Where(c => allowed.Contains(c.CardKey)).ToImmutableArray(),
                AllCharacterCards = catalog.AllCharacterCards.Where(c => allowed.Contains(c.CardKey)).ToImmutableArray(),
                ColorlessCards = catalog.ColorlessCards.Where(c => allowed.Contains(c.CardKey)).ToImmutableArray(),
                CharacterPools = catalog.CharacterPools.Select(p => p with
                { Cards = p.Cards.Where(allowed.Contains).ToImmutableArray() }).ToImmutableArray()
            };
        }
        int act = run.CurrentActIndex + 1;
        var history = run.MapPointHistory.SelectMany((entries, index) =>
            entries.Where(e => e.Rooms.Count != 0).Select(e => VisitFact(e, index))).ToImmutableArray();
        // Gold spent during the hypothetical fight is outside the reward list.
        var context = new PredictorContext(run.Rng.StringSeed, version, Key(player.Character), run.AscensionLevel,
            "next-room:" + Id(run), Hash(unlocks), unlocks.UnlockedEpochs.ToImmutableArray(),
            unlocks.EncountersSeen.Select(Key).ToImmutableArray(), [], unlocks.NumberOfRuns, SealOfGoldFixedDeduction: 0)
        {
            Catalog = catalog, Live = new(act, false, []) { PreviousVisits = history },
            NextRoom = CaptureNextRoomParty(run) with
            {
                InitialEnemies = Compatibility.ModPrediction.Things.ThingsEncounters.Observe(catalog.Encounters, run.Players.Count),
                ExternalInventory = player.Relics.Where(r => !r.IsMelted).Cast<AbstractModel>()
                    .Concat(player.Deck.Cards).Concat(player.Deck.Cards.Select(c => c.Enchantment).OfType<AbstractModel>())
                    .Where(m => m.GetType().Assembly != typeof(CardModel).Assembly).Select(Key).ToImmutableHashSet()
            },
            Modifiers = run.Modifiers.Select(m => new PredictorRunModifier(Key(m),
                m is CharacterCards cc ? Key(cc.CharacterModel) : null)).ToImmutableArray(),
            PotionPool = PotionFactory.GetPotionOptions(player).Select(PotionOption).ToImmutableArray()
        };
        levels.Remember(context);
        var cards = player.Deck.Cards.Select(c => Card(c, catalog, context.UsesNonCombatGeneration)).ToImmutableArray();
        var extras = new List<PredictorCard>();
        long CardId(CardModel card)
        {
            long id = Id(card);
            if (!cards.Any(c => c.Id == id) && !extras.Any(c => c.Id == id))
                extras.Add(Card(card, catalog) with { Removed = true });
            return id;
        }
        var relics = player.Relics.Select(r => Relic(r, catalog, CardId)).ToImmutableArray();
        long ReturnedCard(CardModel card)
        {
            long id = CardId(card);
            int index = extras.FindIndex(c => c.Id == id);
            if (index >= 0) extras[index] = extras[index] with { Removed = false };
            return id;
        }
        var current = combat.Capture(player, ReturnedCard, blitz, act);
        var potions = player.PotionSlots.Select(p => p == null ? null : new PredictorPotion(Id(p), Key(p))).ToImmutableArray();
        var odds = player.PlayerOdds.ToSerializable();
        var state = new PredictorState(NextInstanceId, new(act, run.TotalFloor, "next-room"), player.Gold,
            cards.AddRange(extras), cards.Select(c => c.Id).ToImmutableArray(), relics, potions,
            PredictorOperationCapture.CaptureStreams(run, player, context),
            new(odds.CardRarityOddsValue, odds.PotionRewardOddsValue), Bag(player.RelicGrabBag), Bag(run.SharedRelicGrabBag))
        {
            Acts = [Act(run.Act, act)], OpeningCompleted = true, StartedWithNeow = run.ExtraFields.StartedWithNeow,
            CombatCount = history.Sum(h => h.CombatKinds.Length),
            CardShopRemovalsUsed = player.ExtraFields.CardShopRemovalsUsed, WongoPoints = player.ExtraFields.WongoPoints
        };
        var queue = state.Acts[0];
        bool weak = false;
        if (blitz && !queue.NormalEncounters.IsEmpty)
        {
            var key = queue.NormalEncounters[queue.NormalCursor % queue.NormalEncounters.Length];
            weak = ModelDb.GetById<EncounterModel>(new(key.Category, key.Entry)).IsWeak;
        }
        return new(context, state, new(Math.Max(1, player.Creature.CurrentHp), player.Creature.MaxHp))
        { Current = current, WaitingForRewards = combat.Waiting, Blitz = blitz, NextMonsterWeak = weak };
    }

    // Native IsAllowed sees the whole roster, including a first-run Ironclad
    // on another seat. No player objects or game callbacks escape the capture.
    internal static NextRoomParty CaptureNextRoomParty(RunState run)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        // Leave unobserved keys in the physical bag. The queue and chest
        // consumers check the candidate before exposing an identity.
        return new(run.Players.Count, ModelDb.AllRelics.Where(r =>
                RelicEligibilityObservation.KnownRunRule(r.GetType()) && !r.IsAllowed(run))
            .Select(Key).ToImmutableHashSet(), run.GameMode.ToString() == "Blitz" ? BlitzLateFloor() : null);
    }

    // RelicModel.IsLateInAct3 uses the native Blitz layout, even for a
    // resumed map. Older supported assemblies have no BlitzActMap type.
    private static int BlitzLateFloor()
    {
        var map = typeof(MapPoint).Assembly.GetType("MegaCrit.Sts2.Core.Map.BlitzActMap", true)!;
        var points = (MapPointType[])map.GetField("pointTypes")!.GetValue(null)!;
        return (points.Length + 2) * 2 + Array.IndexOf(points, MapPointType.Elite) + 2;
    }
}
