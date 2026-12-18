using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Helpers;
using NativeRng = MegaCrit.Sts2.Core.Random.Rng;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.World.Snapshots;

public sealed record TrainMember(ModelKey Key, double Weight);

// No native model references escape the capture. The three seeds are independent
// of UpFront, the corridor cursors and one another.
public sealed record ThingsTrain(TrainMember[] Normal, TrainMember[] Elite, TrainMember[] Events)
{
    internal static bool Same(ThingsTrain? a, ThingsTrain? b) => ReferenceEquals(a, b) ||
        a != null && b != null && a.Normal.SequenceEqual(b.Normal) && a.Elite.SequenceEqual(b.Elite) &&
        a.Events.SequenceEqual(b.Events);

    internal IEnumerable<ModelKey> Encounters(ulong seed, bool elite)
    {
        var pool = elite ? Elite : Normal;
        if (pool.Length == 0) yield break;
        if (pool.Length == 1) { while (true) yield return pool[0].Key; }
        var rng = new NativeRng(seed, elite ? "act_3_journey_train_elite" : "act_3_journey_train_normal");
        ModelKey? last = null;
        if (pool.Any(item => item.Weight != 1))
        {
            var bag = new GrabBag<TrainMember>();
            foreach (var item in pool) bag.Add(item, item.Weight);
            while (true)
            {
                var drawn = last == null ? bag.Grab(rng) : bag.Grab(rng, item => item.Key != last);
                if (drawn == null) yield break;
                yield return drawn.Key;
                last = drawn.Key;
            }
        }
        while (true)
        {
            var cycle = pool.ToList().UnstableShuffle(rng);
            if (cycle[0].Key == last) (cycle[0], cycle[1]) = (cycle[1], cycle[0]);
            foreach (var item in cycle) yield return item.Key;
            last = cycle[^1].Key;
        }
    }

    // TrySelectTrainEvent rebuilds the sorted list and reseeds at each stop.
    // Before play the explicit scenario assumes every enabled option qualifies.
    internal IEnumerable<ModelKey> EventOrder(ulong seed, Func<ModelKey, bool>? allowed = null)
    {
        var remaining = Events.Where(item => allowed == null || allowed(item.Key)).ToList();
        while (remaining.Count > 0)
        {
            var rng = new NativeRng(seed, "act_3_journey_train_event");
            TrainMember chosen;
            if (remaining.Count == 1 || remaining.All(item => item.Weight == 1))
                chosen = remaining.ToList().UnstableShuffle(rng)[0];
            else
            {
                var bag = new GrabBag<TrainMember>();
                foreach (var item in remaining) bag.Add(item, Math.Round(item.Weight * 100));
                chosen = bag.Grab(new NativeRng(rng.NextUnsignedLong()))!;
            }
            yield return chosen.Key;
            remaining.Remove(chosen);
        }
    }
}
