using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Beta109;

namespace RolltheSpire2.Core.PredictorRuntime;

internal readonly record struct UnknownRoomStep(UnknownRoomCategory Room, ModelKey? Content, int Occurrence,
    bool AssumesEligibility = false);
internal readonly record struct UnknownEventOffer(ModelKey? Item);

// Continue room and encounter cursors. Each optional event reward is a separate
// "what if I choose this now?" and never spends a previous row's reward.
internal static class NextUnknownRooms
{
    internal const int Count = 5;

    internal static UnknownRoomStep[] Project(string seed, UnknownRoomCursor cursor, PredictorActState act,
        IEnumerable<ModelKey> visited, Func<ModelKey, int, bool?> allowed, RngSemanticProfileId semantics,
        bool blockFirstShop, bool bracelet, bool compass, bool lantern, int dowsingMask)
    {
        var replay = new OrdinaryUnknownRoomPredictor.Replay(seed, cursor);
        var seen = new HashSet<ModelKey>(visited);
        int normal = act.NormalCursor, elite = act.EliteCursor, events = act.EventCursor;
        int shops = 0, chests = 0;
        bool blocked = blockFirstShop, conditional = false;
        var rows = new UnknownRoomStep[Count];
        for (int i = 0; i < Count; i++)
        {
            bool exclude = bracelet || (dowsingMask & (1 << i)) != 0;
            var room = replay.Roll(i + 1, null, blocked, OrdinaryUnknownRoomPredictor.JuzuRule(exclude, semantics),
                lantern || compass).Room;
            blocked = room == UnknownRoomCategory.Shop;
            rows[i] = room switch
            {
                UnknownRoomCategory.Monster when !act.NormalEncounters.IsEmpty =>
                    new(room, act.NormalEncounters[normal++ % act.NormalEncounters.Length], 0),
                UnknownRoomCategory.Elite when !act.EliteEncounters.IsEmpty =>
                    new(room, act.EliteEncounters[elite++ % act.EliteEncounters.Length], 0),
                UnknownRoomCategory.Shop => new(room, null, shops++),
                UnknownRoomCategory.Treasure => new(room, null, chests++),
                UnknownRoomCategory.Event => NextEvent(i),
                _ => new(room, null, 0)
            };
        }
        return rows;

        UnknownRoomStep NextEvent(int offset)
        {
            // EnsureNextEventIsValid runs before ModifyNextEvent. A key
            // replaces the selected event, but still spends that queue slot.
            ModelKey? key = null;
            if (!act.RawEvents.IsEmpty)
            {
                for (int j = 0; j < act.RawEvents.Length; j++)
                {
                    var candidate = act.RawEvents[events % act.RawEvents.Length];
                    if (!seen.Contains(candidate))
                    {
                        var valid = allowed(candidate, offset);
                        // Keep the candidate in queue order when its mod-specific
                        // gate is opaque. Only subsequent event identities depend on it.
                        if (valid is null) conditional = true;
                        if (valid != false) break;
                    }
                    events++;
                }
                key = act.RawEvents[events++ % act.RawEvents.Length];
            }
            bool assumed = conditional && !lantern;
            if (lantern)
            {
                key = new("EVENT", "WAR_HISTORIAN_REPY");
                lantern = false;
            }
            if (key is { } actual) seen.Add(actual);
            return new(UnknownRoomCategory.Event, key, 0, assumed);
        }
    }

    internal static UnknownEventOffer? Offer(string entry, ulong root, int seat,
        Func<PredictorRelicBag?> bag, Func<ModelKey, bool> allowed,
        Func<IReadOnlyList<PredictorPotionOption>> potions, Func<Xoshiro256StarStar?> rewards)
    {
        // Even when prices are hidden, the gold draw precedes the rarity roll.
        Xoshiro256StarStar Local() => new(Beta109WorldRng.DeriveEventLocalSeed(root, seat, false, entry));

        UnknownEventOffer Relic()
        {
            var rng = Local();
            if (entry == "LUMINOUS_CHOIR") Beta111EventRules.LuminousChoirGold(rng);
            if (entry == "THIS_OR_THAT") Beta111EventRules.ThisOrThatGold(rng);
            var rarity = NeowRewardGenerator.RollRelicRarity(rng).ToString();
            if (bag() is not { } personal) return new(null);
            var pull = personal.Pull(rarity, false, allowed, _ => true);
            return new(pull.Key ?? new ModelKey("RELIC", "CIRCLET"));
        }

        UnknownEventOffer Potion()
        {
            if (rewards() is not { } rng) return new(null);
            var pool = potions();
            if (entry == "POTION_COURIER")
                pool = pool.Where(p => p.Rarity == PredictorPotionRarity.Uncommon).ToArray();
            return new(pool.Count == 0 ? null : pool[rng.NextInt(pool.Count)].Key);
        }

        return entry switch
        {
            "MUSEUM_OF_TORTURE" => new(Beta111EventRules.MuseumOfferedRelic(Local())),
            "THERMAE_NONUPEIPE" => new(Beta111EventRules.ThermaeDrinkRelic(Local())),
            "DOLL_ROOM" => new(Beta111EventRules.RandomDoll(Local())),
            "TRASH_HEAP" => new(Beta111EventRules.TrashHeapDive(Local())),
            "LUMINOUS_CHOIR" or "UNREST_SITE" or "ROUND_TEA_PARTY" or "THIS_OR_THAT" => Relic(),
            "WELLSPRING" or "POTION_COURIER" or "WUPPY_IN_TROUBLE" or "THE_LEGENDS_WERE_TRUE" => Potion(),
            _ => null
        };
    }
}
