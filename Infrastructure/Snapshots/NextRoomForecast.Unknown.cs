using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Compatibility.ModPrediction.Things;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record UnknownRoomPreview(UnknownRoomStep Step, ModelKey? Item, UnknownEventOffer? Offer = null);

internal sealed partial class NextRoomForecast
{
    internal IReadOnlyList<UnknownRoomPreview> UnknownRooms { get; private set; } = [];
    internal UnknownRoomPreview? BlockedShop { get; private set; }
    private Task<NextRoomVictory>? _waitingForUnknown;
    internal bool UnknownReady => _waitingForUnknown?.IsCompleted == true;

    private void RefreshUnknown(PredictorActState act, Action<Exception> report)
    {
        UnknownRooms = [];
        BlockedShop = null;
        _waitingForUnknown = null;
        try
        {
            var cursor = UnknownCursor(run);
            var semantics = RuntimeVersionCompatibility.Resolve(version).SemanticProfileId;
            var active = run.Players.Where(p => p.IsActiveForHooks).ToArray();
            var relics = active.SelectMany(p => p.Relics).Where(r => !r.IsMelted && !r.HasBeenRemovedFromState).ToArray();
            bool compass = relics.Any(r => r is GoldenCompass c && c.GoldenPathAct == run.CurrentActIndex);
            bool bracelet = relics.Any(r => r is JuzuBracelet);
            bool lantern = false;
            int dowsingMask = 0;
            foreach (var card in active.SelectMany(p => p.Deck.Cards))
            {
                if (run.CurrentActIndex == 2 && card.Id.Entry == "LANTERN_KEY") lantern = true;
                if (semantics == RngSemanticProfileId.Modern113 && card is Dowsing dowsing)
                    dowsingMask |= 1 << Math.Max(0, 3 - dowsing.RoomsEntered);
            }

            bool? CanEnter(ModelKey key, int offset)
            {
                try { return Eligible(key, offset); }
                catch (Exception ex) { report(ex); return null; }
            }
            UnknownRoomStep[] Sequence(bool blocked) => NextUnknownRooms.Project(run.Rng.StringSeed, cursor, act,
                run.VisitedEventIds.Select(Key), CanEnter, semantics, blocked, bracelet, compass, lantern, dowsingMask);
            var steps = Sequence(run.CurrentMapPointHistoryEntry?.HasRoomOfType(RoomType.Shop) == true);
            UnknownRoomStep? alternate = null;
            if (steps[0].Room == UnknownRoomCategory.Shop)
            {
                var exits = run.CurrentMapPoint?.Children.Where(p => p.PointType == MapPointType.Unknown).ToArray() ?? [];
                static bool Blocked(MapPoint point) => point.Children.Count > 0 && point.Children.All(c => c.PointType == MapPointType.Shop);
                if (exits.Length > 0 && exits.All(Blocked)) steps = Sequence(true);
                else if (exits.Length == 0 || exits.Any(Blocked)) alternate = Sequence(true)[0];
            }

            var laterChest = _nextChest;
            PredictorPotionOption[]? eventPotions = null;
            var results = new UnknownRoomPreview[steps.Length];
            for (int i = 0; i < steps.Length; i++) results[i] = Preview(steps[i], i);
            UnknownRooms = results;
            if (alternate is { } other) BlockedShop = Preview(other, 0);

            UnknownRoomPreview Preview(UnknownRoomStep step, int offset)
            {
                bool AllowedHere(ModelKey key) => AllowedAt(key, run.TotalFloor + offset + 1);
                try
                {
                    switch (step.Room)
                    {
                        case UnknownRoomCategory.Event when step.Content is { } ev:
                            var offer = NextUnknownRooms.Offer(ev.Entry, run.Rng.Seed, run.GetPlayerSlotIndex(player),
                                Personal, AllowedHere, () => eventPotions ??= PotionFactory.GetPotionOptions(player)
                                    .Select(PotionOption).ToArray(), Rewards);
                            if (ev.Entry.StartsWith("THINGS_", StringComparison.Ordinal) &&
                                InRunFeaturePreferences.GetOperationMode(ThingsPredictionModule.Events) != OperationPredictionMode.Off)
                                offer = ThingsUpcoming.Offer(ev, run, player, Personal, AllowedHere);
                            return new(step, offer?.Item, offer);
                        case UnknownRoomCategory.Treasure when TreasureKnown:
                            if (step.Occurrence == 0) return new(step, Treasure.Count == 1 ? Treasure[0] : null);
                            if (laterChest is { } chest && Treasure.Count == 1)
                            {
                                var bag = chest.Bag;
                                var rng = new Rng(chest.Rng.ToSerializable());
                                var items = new List<ModelKey>();
                                if (!DrawTreasure(items, rng, ref bag, null, AllowedHere))
                                {
                                    laterChest = null;
                                    break;
                                }
                                laterChest = (bag, rng);
                                return new(step, items.Single());
                            }
                            break;
                        case UnknownRoomCategory.Shop when !IsBlitz:
                            var key = ShopQueue(_personal!, AllowedHere)
                                .Skip(step.Occurrence).Select(k => (ModelKey?)k).FirstOrDefault();
                            return new(step, key);
                    }
                }
                catch (Exception ex) { report(ex); }
                return new(step, null);
            }
        }
        catch (Exception ex) { report(ex); }
    }

    private bool? Eligible(ModelKey key, int offset)
    {
        var candidate = ModelDb.GetById<EventModel>(new(key.Category, key.Entry));
        // Base IsAllowed always returns true. Do not invoke arbitrary mod
        // predicates on the live run just to draw a preview.
        if (candidate.GetType().Assembly != typeof(EventModel).Assembly)
            return candidate.GetType().GetMethod(nameof(EventModel.IsAllowed), [typeof(IRunState)])
                ?.DeclaringType == typeof(EventModel) ? true : ThingsUpcoming.Eligible(candidate, run, offset);
        // Room creation precedes appending history. LuminousChoir.IsAllowed
        // calls HasAvailableRelics, which prunes the live bag even on a read.
        int floor = run.TotalFloor + offset;
        return key.Entry switch
        {
            "PUNCH_OFF" => floor >= 6,
            "SLIPPERY_BRIDGE" => floor > 6 && run.Players.All(p => p.Deck.Cards.Any(c => c.IsRemovable)),
            "LUMINOUS_CHOIR" => run.Players.All(p =>
            {
                if (p.Gold < 149) return false;
                var bag = p == player ? _personal! : Bag(p.RelicGrabBag);
                return bag.Buckets.SelectMany(b => b.Entries).Concat(bag.MultiplayerFallback)
                    .Any(k => AllowedAt(k, floor));
            }),
            _ => candidate.IsAllowed(run)
        };
    }

    private PredictorState? AfterCurrentVictory()
    {
        var current = Details().Current!;
        if (current.IsCompleted) return current.GetAwaiter().GetResult().After;
        _waitingForUnknown = current;
        return null;
    }

    private PredictorRelicBag? Personal()
    {
        if (Combat.Waiting) return null;
        return Combat.Room is { } room && VictoryCanChangeBag(room, player)
            ? AfterCurrentVictory()?.PersonalBag : _personal;
    }

    private Xoshiro256StarStar? Rewards()
    {
        if (Combat.Waiting) return null;
        if (Combat.Room != null)
            return AfterCurrentVictory()?.Streams.Single(s => s.Stream == PredictorStream.Rewards).Restore();
        var rng = player.PlayerRng.Rewards.ToSerializable();
        return Xoshiro256StarStar.FromState(rng.state0, rng.state1, rng.state2, rng.state3, rng.counter);
    }
}
