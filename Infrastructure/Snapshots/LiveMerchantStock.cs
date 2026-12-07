using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record LiveMerchantStock(int Seat, int Floor, Beta109RngStateSnapshot Shops, PredictorRelicBag Bag)
{
    internal static LiveMerchantStock? Read(IRunState run, int seat)
    {
        var player = run.Players.ElementAtOrDefault(seat);
        if (player is null) return null;
        var rng = player.PlayerRng.Shops.ToSerializable();
        return new(seat, run.TotalFloor, new(rng.state0, rng.state1, rng.state2, rng.state3, rng.counter),
            PredictorLiveRunCapture.Bag(player.RelicGrabBag));
    }

    internal bool IsCurrent(IRunState run, int seat)
    {
        if (Seat != seat || Floor != run.TotalFloor || run.Players.ElementAtOrDefault(seat) is not { } player) return false;
        var rng = player.PlayerRng.Shops.ToSerializable();
        return rng.counter == Shops.CallCount && rng.state0 == Shops.S0 && rng.state1 == Shops.S1 &&
            rng.state2 == Shops.S2 && rng.state3 == Shops.S3 && PredictorLiveRunCapture.MatchesPersonalBag(player.RelicGrabBag, Bag);
    }

    private static bool? Eligible(ModelKey key, IRunState run)
    {
        var model = ModelDb.GetById<RelicModel>(new(key.Category, key.Entry));
        if (!model.IsAllowedInShops) return false;
        // Avoid executing an external run-dependent predicate against the live game.
        var type = model.GetType();
        if (type.Assembly != typeof(RelicModel).Assembly &&
            type.GetMethod("IsAllowedInternal", BindingFlags.Instance | BindingFlags.NonPublic)?.DeclaringType?.Assembly != typeof(RelicModel).Assembly)
            return null;
        return model.IsAllowed(run);
    }

    internal NormalMerchantRelicProjection Project(IRunState run, RuntimeContextAuthoritySnapshot authority, Func<ModelKey, int?> cost)
    {
        if (Bag.Buckets.IsEmpty && Bag.MultiplayerFallback.IsEmpty && !Bag.HasOriginalCatalog)
            return new([], "NormalMerchantRelicsMissingBagEligibility");
        var eligibility = Bag.Buckets.SelectMany(b => b.Entries).Concat(Bag.MultiplayerFallback)
            .Distinct().ToDictionary(k => k, k => Eligible(k, run));
        var possible = Bag;
        var certain = Bag;
        bool uncertain = eligibility.Values.Any(v => !v.HasValue);
        ModelKey? Pull(RelicSequenceKind kind, int ordinal)
        {
            (var first, possible) = possible.Pull(kind.ToString(), true, _ => true, key => eligibility[key] != false);
            if (uncertain)
            {
                (var last, certain) = certain.Pull(kind.ToString(), true, _ => true, key => eligibility[key] == true);
                if (first != last) return null;
            }
            return first ?? new ModelKey("RELIC", "CIRCLET");
        }
        var shops = Xoshiro256StarStar.FromState(Shops.S0, Shops.S1, Shops.S2, Shops.S3, Shops.CallCount);
        return NormalMerchantRelicProjector.ProjectShelves(authority, shops, NormalMerchantRelicProjector.MerchantCount, Pull, cost, "");
    }

    // On 0.111 ordinary rarities also consume Rewards. Only the dedicated Shop prefix is independent.
    internal IReadOnlyList<ModelKey> ExclusivePrefix(IRunState run) =>
        Bag.Buckets.FirstOrDefault(b => b.Rarity == "Shop")?.Entries.Reverse()
            .Select(k => (Key: k, Allowed: Eligible(k, run))).TakeWhile(e => e.Allowed.HasValue)
            .Where(e => e.Allowed == true).Take(NormalMerchantRelicProjector.MerchantCount).Select(e => e.Key).ToArray() ?? [];
}
