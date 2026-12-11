using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record FrondPotionForecast(int EmptySlots, ImmutableArray<ModelKey> Bottles, bool Blocked, Exception? Error)
{
    internal PotionRefillRoute? Route { get; init; }
    internal string Stamp => $"{EmptySlots}/{Blocked}/{string.Join(",", Bottles)}/{Error?.Message}/" +
        (Route == null ? "" : string.Join("|", Route.Steps.Select(s => $"{s.Drink}/{s.Retained}/{string.Join(",", s.Bottles)}")));

    internal static FrondPotionForecast Capture(RunState run, Player player, bool includeDiscards, bool refillRoute = false)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        int empty = player.PotionSlots.Count(potion => potion == null);
        int count = includeDiscards || refillRoute ? player.PotionSlots.Count : empty;
        if (BlockedBySozu(player)) return new(empty, [], true, null);
        var bottles = ImmutableArray.CreateBuilder<ModelKey>();
        if (count == 0) return new(empty, [], false, null);
        try
        {
            var personal = PredictorOperationCapture.TryNonCombatGeneration(player);
            var cursor = (personal ?? run.Rng.CombatPotionGeneration).ToSerializable();
            var rng = Xoshiro256StarStar.FromState(cursor.state0, cursor.state1, cursor.state2, cursor.state3, cursor.counter);
            // Before 0.113 the table shared this stream, and earlier seats refill first.
            if (personal == null)
                AdvancePeerRefills(run.Players.TakeWhile(seat => seat != player), rng);
            var pool = Pool(player);
            if (refillRoute)
            {
                // On shared-stream builds later seats refill before the first drink.
                void LaterSeats(Xoshiro256StarStar branch) =>
                    AdvancePeerRefills(run.Players.SkipWhile(seat => seat != player).Skip(1), branch);
                var route = PotionRefillRoute.Find(count, empty, player.Potions.Count(p => p.Id.Entry == "ENTROPIC_BREW"),
                    true, pool, rng, personal == null ? LaterSeats : null);
                return new(empty, [], false, route.Error) { Route = route };
            }
            // Each slot is a separate single-potion roll, so the same bottle may recur.
            for (int i = 0; i < count; i++) bottles.Add(PredictorRewardGeneration.RollPotion(pool, rng).Key);
        }
        catch (Exception error) { return new(empty, bottles.ToImmutable(), false, error); }
        return new(empty, bottles.ToImmutable(), false, null);
    }

    private static void AdvancePeerRefills(IEnumerable<Player> peers, Xoshiro256StarStar rng)
    {
        foreach (var peer in peers)
        {
            int slots = peer.PotionSlots.Count(potion => potion == null);
            if (slots == 0 || !peer.IsActiveForHooks || !peer.Relics.Any(r => r is DelicateFrond && !r.IsMelted)) continue;
            var pool = Pool(peer);
            int attempts = BlockedBySozu(peer) ? 1 : slots;
            for (int i = 0; i < attempts; i++) PredictorRewardGeneration.RollPotion(pool, rng);
        }
    }

    private static bool BlockedBySozu(Player player) => player.IsActiveForHooks && player.Relics.Any(r => r is Sozu && !r.IsMelted);
    private static PredictorPotionOption[] Pool(Player player) => PotionFactory.GetPotionOptions(player)
        .Select(p => new PredictorPotionOption(PredictorLiveRunCapture.Key(p), Enum.Parse<PredictorPotionRarity>(p.Rarity.ToString()))).ToArray();
}
