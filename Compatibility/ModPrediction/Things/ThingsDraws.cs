using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunOperations;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static class ThingsDraws
{
    internal static ModelKey Forge(Player owner)
    {
        ModelKey[] pool = [new("RELIC", "THINGS_STAR_BLADE"), new("RELIC", "THINGS_STAR_AEGIS"), new("RELIC", "THINGS_STAR_MIRROR")];
        var unowned = pool.Where(key => !owner.Relics.Any(r => Key(r) == key)).ToArray();
        return new Rng(owner.PlayerRng.Rewards.ToSerializable()).NextItem(unowned.Length > 0 ? unowned : pool);
    }

    internal static ModelKey Pull(Player owner, string rarity, bool excludeOwned = true, bool fromBack = false)
    {
        var run = (RunState)owner.RunState;
        var party = CaptureNextRoomParty(run);
        var draw = Bag(owner.RelicGrabBag).Pull(rarity, fromBack,
            key => PredictorRewardGeneration.RelicAllowedAtFloor(key, party, run.TotalFloor),
            key => !excludeOwned || !owner.Relics.Any(r => Key(r) == key));
        return draw.Key ?? new ModelKey("RELIC", "CIRCLET");
    }

    internal static bool Available(Player owner, string rarity)
    {
        var run = (RunState)owner.RunState;
        var party = CaptureNextRoomParty(run);
        return Bag(owner.RelicGrabBag).Buckets.Any(b => b.Rarity == rarity && b.Entries.Any(key =>
            PredictorRewardGeneration.RelicAllowedAtFloor(key, party, run.TotalFloor) && !owner.Relics.Any(r => Key(r) == key)));
    }

    // PotionFactory's out-of-combat choice first rolls rarity, then an item
    // from the filtered live pool. Empty modded buckets must not erase a prefix.
    internal static PotionModel? Potion(Player owner, Rng rng, IEnumerable<PotionModel>? blacklist = null)
    {
        var options = PotionFactory.GetPotionOptions(owner);
        if (blacklist != null) options = options.Except(blacklist);
        float roll = rng.NextFloat();
        var rarity = roll <= .1f ? PotionRarity.Rare : roll <= .35f ? PotionRarity.Uncommon : PotionRarity.Common;
        return rng.NextItem(options.Where(p => p.Rarity == rarity));
    }

    internal static IEnumerable<PotionModel> Repack(Player player, Rng rng)
    {
        var pool = PotionFactory.GetPotionOptions(player).OrderBy(p => p.Id.Entry, StringComparer.Ordinal).ToList();
        var found = new List<PotionModel>();
        var rare = pool.Where(p => p.Rarity == PotionRarity.Rare).ToList();
        if (rare.Count > 0 && player.MaxPotionCount > 0) found.Add(rng.NextItem(rare)!);
        for (int i = found.Count; i < player.MaxPotionCount; i++)
        {
            var next = Potion(player, rng, found) ?? Potion(player, rng) ?? rng.NextItem(pool);
            if (next != null) found.Add(next);
        }
        return found;
    }

    // Mirrors the selection part of CardFactory.GetForCombat only. Calling it
    // directly would register new cards in the live combat state.
    internal static void Negentropy(RunState run, Player target, ThingsPreview result)
    {
        var originals = PileType.Hand.GetPile(target).Cards.Where(c => c.IsTransformable &&
            c.Affliction?.GetType().FullName != "STS2_Things.Afflictions.ThingsDeconstructed").ToArray();
        if (originals.Length == 0) return;
        var all = target.UnlockState.CharacterCardPools.SelectMany(pool =>
            pool.GetUnlockedCards(target.UnlockState, target.RunState.CardMultiplayerConstraint));
        var pool = CardFactory.FilterForCombat(all.ToList()).ToList();
        var rng = new Rng(run.Rng.CombatCardGeneration.ToSerializable());
        var output = new List<PredictorCard>();
        foreach (var original in originals)
        {
            var eligible = pool.Where(c => c.Id != original.Id).ToList();
            var options = CardFactoryPools.ForRun(run, eligible.Count == 0 ? pool : eligible).ToList();
            if (rng.NextItem(options) is not { } replacement) break;
            output.Add(ThingsPreview.Describe(replacement, rng.NextBool()) with { Id = Id(original) });
        }
        if (output.Count == 0) return;
        result.Cards(OperationPreviewAction.TransformCard, output);
        result.Note("handOrder");
    }

    internal static List<CardModel> UpgradePair(Player owner, Rng rng, bool fill)
    {
        var pool = owner.Deck.Cards.Where(c => c.IsUpgradable).ToList();
        var chosen = new List<CardModel>();
        foreach (var type in new[] { CardType.Attack, CardType.Skill })
        {
            var candidates = pool.Where(c => c.Type == type).ToList();
            if (candidates.Count > 0) chosen.Add(rng.NextItem(candidates)!);
        }
        // Star Blank only falls back when neither type exists. The threshold
        // in Dawn/Dusk fills either missing slot from the remaining cards.
        if (fill || chosen.Count == 0)
        {
            pool.RemoveAll(chosen.Contains);
            while (chosen.Count < 2 && pool.Count > 0)
            {
                int index = fill ? rng.NextInt(0, pool.Count) : rng.NextInt(pool.Count);
                chosen.Add(pool[index]);
                pool.RemoveAt(index);
            }
        }
        return chosen;
    }
}
