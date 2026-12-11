using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.PredictorRuntime;

// Round -1 is a brew already in the belt. Nonnegative rounds identify drawn bottles.
internal readonly record struct BrewOrigin(int Round, int Bottle);
internal sealed record PotionRefillStep(BrewOrigin? Drink, int Retained, int FreeSlots, ImmutableArray<ModelKey> Bottles);
internal sealed record PotionRefillRoute(ImmutableArray<PotionRefillStep> Steps, Exception? Error)
{
    internal static PotionRefillRoute Find(int capacity, int emptySlots, int heldBrews, bool frond, IReadOnlyList<PredictorPotionOption> pool,
        Xoshiro256StarStar start, Action<Xoshiro256StarStar>? afterFrond = null, CancellationToken token = default)
    {
        const int rounds = 5;
        var path = new List<PotionRefillStep>(rounds);
        ImmutableArray<PotionRefillStep> best = [];
        int bestCount = -1, fewestDiscards = int.MaxValue;
        Exception? failure = null;
        var held = Enumerable.Range(0, heldBrews).Select(i => new BrewOrigin(-1, i)).ToArray();
        Explore(held, start, 0, 0);
        return new(best, failure);

        void Explore(BrewOrigin[] stock, Xoshiro256StarStar cursor, int seen, int originalDiscarded)
        {
            token.ThrowIfCancellationRequested();
            int round = path.Count;
            bool openWithFrond = frond && round == 0;
            if (!openWithFrond && stock.Length == 0) return;
            BrewOrigin? drink = openWithFrond ? null : stock[0];
            var spare = openWithFrond ? stock : stock[1..];
            // One saved brew can fund one later action. Keeping more than the remaining
            // number of actions only loses openings, even if every later draw misses.
            for (int keep = Math.Min(spare.Length, rounds - round - 1); keep >= 0; keep--)
            {
                var rng = cursor.Clone();
                var bottles = ImmutableArray.CreateBuilder<ModelKey>(capacity - keep);
                var next = spare.Take(keep).ToList(); // Prefer the originals when identical.
                int discarded = originalDiscarded + spare.Skip(keep).Count(p => p.Round == -1);
                try
                {
                    while (bottles.Count < capacity - keep)
                    {
                        var bottle = PredictorRewardGeneration.RollPotion(pool, rng).Key;
                        if (bottle.Entry == "ENTROPIC_BREW") next.Add(new(round, bottles.Count));
                        bottles.Add(bottle);
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException) { failure ??= error; }

                // A completed refill leaves a full belt. Drinking opens its own slot.
                int freeSlots = (round == 0 ? emptySlots : 0) + (openWithFrond ? 0 : 1);
                path.Add(new(drink, keep, freeSlots, bottles.ToImmutable()));
                int total = seen + bottles.Count;
                if (total > bestCount || total == bestCount && discarded < fewestDiscards)
                {
                    bestCount = total;
                    fewestDiscards = discarded;
                    best = path.ToImmutableArray();
                }
                if (path.Count < rounds && next.Count > 0 && bottles.Count == capacity - keep)
                {
                    try
                    {
                        if (openWithFrond) afterFrond?.Invoke(rng);
                        Explore(next.ToArray(), rng, total, discarded);
                    }
                    catch (Exception error) when (error is not OperationCanceledException) { failure ??= error; }
                }
                path.RemoveAt(path.Count - 1);
            }
        }
    }
}
