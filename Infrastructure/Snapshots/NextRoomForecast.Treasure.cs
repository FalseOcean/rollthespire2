using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed partial class NextRoomForecast
{
    private readonly List<(Player Owner, PredictorRelicBag Bag)> _otherBags = [];
    private readonly List<NextRoomTables> _treasureSeats = [];
    private PredictorRelicBag? _beforeChest;
    internal bool TreasureComputing => _treasureSeats.Count != 0;
    internal bool TreasureReady => TreasureComputing && _treasureSeats.All(t => t.Current!.IsCompleted);
    internal bool TreasurePaysGold => !IsBlitz && !Suppressed(player);

    // Peek within one rarity only. Pull would remove entries and could
    // silently borrow from a different queue when there are fewer than three.
    internal ModelKey[]? RelicQueue(bool shared, string rarity)
    {
        // The active chest already drew its offers. Peek at the remaining bag without rolling another chest.
        var bag = shared ? (ChestVoting ? _shared : _beforeChest) : Personal();
        if (bag == null) return null;
        if (rarity == "Shop" && (shared || IsBlitz)) return [];
        return ReadQueue(bag, rarity, Allowed, 3);
    }

    private static IEnumerable<ModelKey> ShopQueue(PredictorRelicBag bag, Func<ModelKey, bool> allowed) =>
        ReadQueue(bag, "Shop", allowed, int.MaxValue) ?? [];

    private static ModelKey[]? ReadQueue(PredictorRelicBag bag, string rarity, Func<ModelKey, bool> allowed, int count)
    {
        var bucket = bag.Buckets.FirstOrDefault(b => b.Rarity == rarity);
        if (bucket == null) return [];
        bool shop = rarity == "Shop";
        var result = new List<ModelKey>();
        foreach (var key in shop ? bucket.Entries.Reverse() : bucket.Entries.AsEnumerable())
        {
            bool? visible = RelicEligibilityObservation.AtFloor(key, allowed(key), shop);
            if (!visible.HasValue) return result.Count == 0 ? null : result.ToArray();
            if (!visible.Value) continue;
            result.Add(key);
            if (result.Count == count) break;
        }
        return result.ToArray();
    }

    // OneOffSynchronizer takes this draw from the opener, independently of
    // the shared candidate roll. Never fall back to the pre-victory cursor.
    internal int? TreasureGold
    {
        get
        {
            if (Combat.Waiting || !TreasurePaysGold) return null;
            int amount;
            if (Combat.Room == null)
                amount = new Rng(player.PlayerRng.Rewards.ToSerializable()).NextInt(42, 53);
            else if (_tables?.Current is { IsCompleted: true } current &&
                current.GetAwaiter().GetResult().After is { } after)
                amount = after.Draw(PredictorStream.Rewards, 42, 53).Value;
            else return null;
            return run.AscensionLevel >= 3 ? (int)(amount * .75m) : amount;
        }
    }

    private void StartTreasure(Action<Exception> report)
    {
        _treasureSeats.Clear();
        _otherBags.Clear();
        Treasure.Clear();
        _nextChest = null;
        _beforeChest = null;
        TreasureKnown = false;
        if (Combat.Waiting || ChestVoting) return;
        if (Combat.Room is { } room)
        {
            // CombatRoom fills an initially empty roster in run order. Once
            // populated, its own order controls GenerateForRoomEnd.
            var seats = room.CombatState.Players;
            if (seats.Count == 0) seats = run.Players;
            foreach (var seat in seats)
            {
                if (!VictoryCanChangeBag(room, seat)) continue;
                try
                {
                    var tables = seat == player ? Details() : CaptureTables(seat);
                    if (seat != player) _otherBags.Add((seat, tables.Source.State.PersonalBag));
                    _treasureSeats.Add(tables);
                }
                catch (Exception ex)
                {
                    _treasureSeats.Clear();
                    report(ex);
                    return;
                }
            }
        }
        if (!TreasureComputing) ReadTreasure(_personal!, _shared!, Allowed);
        else FinishTreasure(report);
    }

    // Ordinary victories normally cannot affect the badge. Leave their
    // personal gold projection for hover. An opaque extra has no such proof.
    private bool VictoryCanChangeBag(CombatRoom room, Player seat) =>
        room.RoomType == RoomType.Elite || run.Modifiers.Any(m => m is Vintage) ||
        seat.Relics.Any(r => r is WongosMysteryTicket ticket && !r.IsMelted && !r.HasBeenRemovedFromState &&
            CombatRewardRelicRules.Wongo(CombatRewardRoomKind.Monster, ticket.CombatsFinished + 1, ticket.GaveRelic).RelicCount > 0) ||
        room.ExtraRewards.TryGetValue(seat, out var extras) &&
            extras.Any(r => r is RelicReward || r.GetType().Assembly != typeof(Reward).Assembly);

    // Only called on the main thread with the same stamp and bags. Replacing
    // a snapshot drops its pending list, so an old job cannot restore a badge.
    private bool FinishTreasure(Action<Exception> report)
    {
        if (!TreasureReady) return false;
        try
        {
            var personal = _personal!;
            var shared = _shared!;
            var reference = _treasureSeats.FirstOrDefault(t => t == _tables) ?? _treasureSeats[0];
            foreach (var seat in _treasureSeats)
            {
                var after = seat.Current!.GetAwaiter().GetResult().After;
                if (after == null) return true;
                if (seat == _tables) personal = after.PersonalBag;
                // Each reward draws from that seat's personal bag. The only
                // shared operation is Remove. Replay actual removals in offer
                // order, never a fixed tutorial reward or a fallback refill.
                if (seat == _treasureSeats[0]) shared = after.SharedBag;
                else
                {
                    var remaining = after.SharedBag.Buckets.SelectMany(b => b.Entries).ToHashSet();
                    foreach (var key in shared.Buckets.SelectMany(b => b.Entries).Where(k => !remaining.Contains(k)))
                        shared = shared.Remove(key);
                }
            }
            var victory = reference.Current!.GetAwaiter().GetResult().After!;
            var chest = victory with { Position = victory.Position with { Floor = victory.Position.Floor + 1 },
                PersonalBag = personal, SharedBag = shared };
            ReadTreasure(personal, shared, key => PredictorRewardGeneration.RelicAllowed(reference.Source.Context, chest, key));
        }
        catch (Exception ex) { report(ex); }
        finally { _treasureSeats.Clear(); }
        return true;
    }
}
