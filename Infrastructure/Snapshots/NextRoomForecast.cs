using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Compatibility.ModPrediction.Things;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Lifetime is one native top bar. Idle refresh only reads the queues, bags
// and the few counters that can change their next result.
internal sealed partial class NextRoomForecast(RunState run, Player player, string version)
{
    private PredictorRelicBag? _personal, _shared;
    private PredictorContext? _previous;
    private NextRoomTables? _tables;
    private int? _stamp;
    internal ModelKey? Monster { get; private set; }
    internal ModelKey? Elite { get; private set; }
    // Read exactly the next elite's hover result, never the current fight's
    // relic. Each replacement snapshot owns its own completion and badge.
    internal ModelKey? EliteRelic => Elite != null && _tables?.Elite is { IsCompletedSuccessfully: true } job
        ? job.Result.FirstOrDefault(r => r.Kind == PredictorRewardKind.Relic && r.Key.IsValid)?.Key : null;
    internal NextRoomCombat Combat { get; private set; }
    internal bool CombatPhaseChanged => Combat != NextRoomCombat.Read(run, player);
    internal ModelKey? ShopRelic { get; private set; }
    internal List<ModelKey> Treasure { get; } = [];
    internal bool PartyChest => run.Players.Count > 1;
    internal bool ChestVoting { get; private set; }
    internal bool TreasureKnown { get; private set; }
    internal bool IsBlitz => run.GameMode.ToString() == "Blitz";
    internal int Gold => player.Gold;
    internal bool ExternalInventory => _tables?.Source.Context.NextRoom?.ExternalInventory.Count > 0;
    internal bool? NextBargain => IsBlitz ? null : ThingsShop.NextBargain(run, player);

    internal BlitzMerchantPreview? BlitzShop(Action<Exception> report) =>
        BlitzMerchantPreview.Read(run, run.Players.TakeWhile(p => p != player).Count(),
            InRunFeaturePreferences.GetOperationMode(ThingsPredictionModule.Shop) == OperationPredictionMode.Off
                ? null : (p, rng, titles, services) =>
                {
                    try { ThingsShop.ProjectBlitz(p, rng, titles, services); }
                    catch (Exception ex) { report(ex); }
                });

    private static bool Suppressed(Player owner) => owner.Relics.Any(r =>
        r is SilverCrucible { TreasureRoomsEntered: 0 } && !r.IsMelted && !r.HasBeenRemovedFromState);

    // Vanilla eligibility depends on the fixed roster, mode and floor.
    // Capture once per floor, without building the full shop or reward catalog.
    private NextRoomParty? _eligibility;
    private int _eligibilityFloor;
    private bool Allowed(ModelKey key) => AllowedAt(key, run.TotalFloor + 1);

    private bool AllowedAt(ModelKey key, int targetFloor)
    {
        int floor = run.TotalFloor;
        if (_eligibility is null || _eligibilityFloor != floor)
        {
            _eligibility = CaptureNextRoomParty(run);
            _eligibilityFloor = floor;
        }
        return PredictorRewardGeneration.RelicAllowedAtFloor(key, _eligibility, targetFloor);
    }

    internal bool Refresh(Action<Exception> report)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var hash = new HashCode();
        Combat = NextRoomCombat.Read(run, player);
        hash.Add(Combat);
        if (Combat.Room != null)
            foreach (var seat in Combat.Room.CombatState.Players) hash.Add(seat);
        hash.Add(run.CurrentActIndex); hash.Add(run.TotalFloor); hash.Add(run.CurrentRoom);
        hash.Add(run.VisitedEventIds.Count); hash.Add(player.Gold); hash.Add(player.ExtraFields.CardShopRemovalsUsed);
        hash.Add(InRunFeaturePreferences.GetOperationMode(ThingsPredictionModule.Events));
        hash.Add(InRunFeaturePreferences.GetOperationMode(ThingsPredictionModule.Shop));
        // Voting can finish without advancing the stream (no contest).
        ChestVoting = PartyChest && RunManager.Instance is { } manager &&
            ReferenceEquals(manager.DebugOnlyGetState(), run) && manager.TreasureRoomRelicSynchronizer?.CurrentRelics != null;
        hash.Add(ChestVoting);
        hash.Add(run.Rng.TreasureRoomRelics.ToSerializable().counter);
        hash.Add(UnknownCursor(run));
        var rooms = PredictorOperationCapture.Read<RoomSet>(run.Act, "_rooms");
        hash.Add(rooms.eventsVisited); hash.Add(rooms.normalEncountersVisited); hash.Add(rooms.eliteEncountersVisited);
        // Mods can replace or reorder the queue without moving the cursor.
        foreach (var entry in rooms.events) hash.Add(entry);
        foreach (var entry in rooms.normalEncounters) hash.Add(entry);
        foreach (var entry in rooms.eliteEncounters) hash.Add(entry);
        hash.Add(run.CurrentMapPoint);
        hash.Add(player.PlayerRng.Shops.ToSerializable().counter);
        foreach (var seat in run.Players)
        {
            hash.Add(seat.Creature.CurrentHp); hash.Add(seat.Creature.MaxHp);
            hash.Add(seat.Potions.Any());
            hash.Add(seat.Gold); hash.Add(seat.IsActiveForHooks);
            foreach (var potion in seat.PotionSlots) hash.Add(potion);
            if (seat == player || Combat.Room != null)
            {
                Combat.AddRewardFacts(ref hash, seat);
                hash.Add(seat.PlayerRng.Rewards.ToSerializable().counter);
                hash.Add(PredictorOperationCapture.TryNonCombatGeneration(seat)?.ToSerializable().counter);
                var odds = seat.PlayerOdds.ToSerializable();
                hash.Add(odds.CardRarityOddsValue); hash.Add(odds.PotionRewardOddsValue);
            }
            foreach (var relic in seat.Relics)
            {
                hash.Add(relic); hash.Add(relic.IsMelted);
                if (relic is SilverCrucible crucible) hash.Add(crucible.TreasureRoomsEntered);
                if (relic is WongosMysteryTicket ticket) { hash.Add(ticket.CombatsFinished); hash.Add(ticket.GaveRelic); }
                if (relic is ToyBox box) hash.Add(box.CombatsSeen);
            }
            foreach (var card in seat.Deck.Cards)
            {
                hash.Add(card); hash.Add(card.CurrentUpgradeLevel); hash.Add(card.Enchantment);
                if (card is Dowsing dowsing) hash.Add(dowsing.RoomsEntered);
            }
        }
        hash.Add(run.Rng.Niche.ToSerializable().counter);
        hash.Add(run.Rng.CombatPotionGeneration.ToSerializable().counter);
        int stamp = hash.ToHashCode();
        if (_stamp == stamp && _personal != null && _shared != null &&
            MatchesPersonalBag(player.RelicGrabBag, _personal) && MatchesPersonalBag(run.SharedRelicGrabBag, _shared) &&
            _otherBags.All(b => MatchesPersonalBag(b.Owner.RelicGrabBag, b.Bag)))
        {
            bool changed = FinishTreasure(report);
            if (!changed && !UnknownReady) return false;
            RefreshUnknown(Act(run.Act, run.CurrentActIndex + 1), report);
            return true;
        }
        _stamp = stamp;
        _shared = Bag(run.SharedRelicGrabBag);
        _personal = Bag(player.RelicGrabBag);
        _tables = null;
        var queue = Act(run.Act, run.CurrentActIndex + 1);
        Monster = queue.NormalEncounters.IsEmpty ? null : queue.NormalEncounters[queue.NormalCursor % queue.NormalEncounters.Length];
        Elite = queue.EliteEncounters.IsEmpty ? null : queue.EliteEncounters[queue.EliteCursor % queue.EliteEncounters.Length];
        // A depleted Shop bucket can fall back to the same buckets used by
        // the other two slots. In that case only a complete shelf can tell.
        ShopRelic = null;
        try
        {
            if (!IsBlitz)
                ShopRelic = ShopQueue(_personal, Allowed).Select(k => (ModelKey?)k).FirstOrDefault();
        }
        catch (Exception ex) { report(ex); }
        try { StartTreasure(report); }
        catch (Exception ex) { report(ex); }
        RefreshUnknown(queue, report);
        return true;
    }

    private void ReadTreasure(PredictorRelicBag personal, PredictorRelicBag shared, Func<ModelKey, bool> eligible)
    {
        _beforeChest = shared;
        var rng = new Rng(run.Rng.TreasureRoomRelics.ToSerializable());
        if (!DrawTreasure(Treasure, rng, ref shared, personal, eligible)) return;
        // Guessing and redistribution draw from this same stream. Even one
        // eligible seat (Silver Crucible) must not enable a second party chest.
        if (!PartyChest) _nextChest = (shared, rng);
        TreasureKnown = true;
    }

    private (PredictorRelicBag Bag, Rng Rng)? _nextChest;

    private bool DrawTreasure(List<ModelKey> result, Rng rng, ref PredictorRelicBag shared,
        PredictorRelicBag? firstPersonal, Func<ModelKey, bool> eligible)
    {
        var gorget = new ModelKey("RELIC", "GORGET");
        int count = run.Players.Count(p => !Suppressed(p)) + (IsBlitz ? run.Players.Count : 0);
        for (int i = 0; i < count; i++)
        {
            string rarity = RelicFactory.RollRarity(rng).ToString();
            if (firstPersonal != null && i == 0 && run.Players.Count == 1 && player.UnlockState.NumberOfRuns == 0 &&
                !run.MapPointHistory.SelectMany(h => h).Any(e => e.HasRoomOfType(RoomType.Treasure)) &&
                firstPersonal.Buckets.Any(b => b.Entries.Contains(gorget)))
            {
                result.Add(gorget);
                shared = shared.Remove(gorget);
                continue;
            }
            var pulled = shared.Pull(rarity, false, eligible, _ => true);
            // Pull kept every potentially allowed item. An unknown rule can
            // affect the row only once that physical item is reached.
            if (pulled.Key is { } key && RelicEligibilityObservation.AtFloor(key, true, false) is null) return false;
            result.Add(pulled.Key ?? new("RELIC", "CIRCLET"));
            shared = pulled.Bag;
        }
        return true;
    }

    internal NextRoomTables Details() => _tables ??= CaptureTables(player);

    private NextRoomTables CaptureTables(Player owner)
    {
        // CatalogLevels reuses only canonical card metadata. Each seat
        // supplies its own pools, odds, streams, reward hooks and bags.
        var snapshot = CaptureNextRoom(run, owner, version, _previous, Combat);
        _previous = snapshot.Context;
        return new(snapshot);
    }

    internal ModelKey? Potion(bool elite, bool current, bool boss = false)
    {
        // Never attach an unspent current draw to the next encounter.
        if (Combat.Waiting || current != (Combat.Room != null)) return null;
        var drops = CombatPotionDropForecast.Capture(run, player, Combat.Room);
        return (boss ? drops.Boss : elite ? drops.Elite : drops.Monster) is { } p ? Key(p) : null;
    }

    internal static UnknownRoomCursor UnknownCursor(IRunState run)
    {
        var rng = run.Rng.UnknownMapPoint.ToSerializable();
        var odds = run.Odds.UnknownMapPoint;
        int tutorial = run.UnlockState.NumberOfRuns == 0
            ? Math.Max(0, OrdinaryUnknownRoomPredictor.TutorialCount - run.MapPointHistory.Sum(history =>
                history.Count(entry => entry.MapPointType == MapPointType.Unknown))) : 0;
        return new(0, new(rng.state0, rng.state1, rng.state2, rng.state3, rng.counter),
            new(odds.MonsterOdds, odds.EliteOdds, odds.TreasureOdds, odds.ShopOdds),
            run.Modifiers.Any(m => m is DeadlyEvents), tutorial);
    }
}
