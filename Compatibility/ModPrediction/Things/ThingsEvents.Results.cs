using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using static RolltheSpire2.Compatibility.ModPrediction.Things.ThingsDraws;
using static RolltheSpire2.Ui.InRunOperations.OperationPreviewAction;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static partial class ThingsEvents
{
    private static void Search(EventModel ev, Rng rng, ThingsPreview result)
    {
        int chance = ev.DynamicVars["SearchChance"].IntValue;
        int damage = ev.DynamicVars.HpLoss.IntValue;
        int total = 0;
        for (int attempt = 1; ; attempt++, chance += 20, damage += 2)
        {
            total += damage;
            if (rng.NextInt(100) >= chance) continue;
            result.Note(attempt == 1 ? "exitNow" : "exitLater", attempt, total);
            if (ev.Owner!.Creature.CurrentHp <= total) result.Note("survive");
            return;
        }
    }

    private static void Reach(EventModel ev, Rng rng, bool first, ThingsPreview result)
    {
        var p = ev.Owner!;
        if (!first || rng.NextInt(2) != 0)
        {
            if (first) result.Note("bite");
            if (first && p.Creature.CurrentHp <= ev.DynamicVars["BiteDamage"].IntValue) result.Note("survive");
            if (rng.NextInt(100) >= 75)
            {
                result.Note(first ? "retryCurse" : "curse");
                return;
            }
            if (!Available(p, "Rare")) return;
            if (first) result.Note("retry");
        }
        result.Relic(Pull(p, "Rare"));
    }

    private static void Bowl(Player p, Array? bowls, string option, ThingsPreview result)
    {
        int index = option switch { "LIFT_GOLD" => 0, "LIFT_SILVER" => 1, _ => 2 };
        switch (bowls?.GetValue(index)?.ToString())
        {
            case "Relic":
                var prize = Pull(p, "Rare");
                if (prize.Entry == "CIRCLET") result.Note("gold", 150);
                else result.Relic(prize);
                break;
            case "Gold": result.Note("gold", 110); break;
            case "Trap": result.Note("trap"); break;
        }
    }

    internal static int WinningPrice(Rng copy, int round, int bid)
    {
        ReadOnlySpan<int> chance = [88, 85, 80, 72, 56, 30];
        ReadOnlySpan<int> increment = [15, 20, 25, 25, 25, 25];
        while (round < chance.Length && copy.NextInt(100) < chance[round])
            bid += 2 * increment[round++];
        return bid;
    }

    private static void Auction(EventModel ev, Rng rng, ThingsPreview result)
    {
        int price = PredictorOperationCapture.Read<int>(ev, "_currentBid");
        int round = PredictorOperationCapture.Read<int>(ev, "_round");
        int end = WinningPrice(rng, round, price);
        if (end <= ev.Owner!.Gold && PredictorOperationCapture.ReadNullable(ev, "_auctionRelic") is RelicModel lot)
            result.Relic(lot);
        result.Note(end == price ? "sold" : end <= ev.Owner!.Gold ? "raise" : "tooHigh", end);
    }

    private static bool Ambush(RunState run)
    {
        var pos = run.CurrentMapCoord;
        return new Rng(run.Rng.Seed, $"bitter_quarrel_slip_{run.CurrentActIndex}_{run.TotalFloor}_{pos?.row ?? 0}_{pos?.col ?? 0}")
            .NextInt(100) < 30;
    }

    private static IEnumerable<ModelKey> Counterfeits(RunState run, Player player, int count)
    {
        // This event uses its own seat/floor mixer, independent of EventModel.Rng.
        const ulong a = 0x9E3779B97F4A7C15, b = 0xBF58476D1CE4E5B9;
        ulong z = run.Rng.Seed ^ ((ulong)(run.GetPlayerSlotIndex(player) + 1) * a)
            ^ ((ulong)(run.TotalFloor + 1) * b) ^ 1075056667905UL;
        z = (z ^ (z >> 30)) * b;
        z = (z ^ (z >> 27)) * a;
        z ^= z >> 31;
        var rng = new Rng((uint)(z ^ (z >> 32)));
        string[] pool = ["FAKE_ANCHOR", "FAKE_BLOOD_VIAL", "FAKE_HAPPY_FLOWER", "FAKE_LEES_WAFFLE", "FAKE_MANGO",
            "FAKE_ORICHALCUM", "FAKE_SNECKO_EYE", "FAKE_STRIKE_DUMMY", "FAKE_VENERABLE_TEA_SET"];
        return pool.Where(k => !player.Relics.Any(r => r.Id.Entry == k)).ToList().UnstableShuffle(rng)
            .Concat(Enumerable.Repeat("CIRCLET", count)).Take(count).Select(id => new ModelKey("RELIC", id));
    }

    private static void Lots(RunState run, Player player, Rng rng, ThingsPreview result)
    {
        var active = run.Players.Where(p => !p.Creature.IsDead).OrderBy(p => p.NetId).ToList();
        if (active.Count == 0) return;
        uint hash = 2166136261;
        foreach (char c in run.Rng.StringSeed) hash = (hash ^ c) * 16777619;
        hash ^= (uint)(run.TotalFloor * 65521 + run.CurrentActIndex * 409 + active.Count * 29);
        hash = (hash ^ (hash >> 16)) * 2246822507;
        hash ^= hash >> 13;
        var victim = active[(int)(hash % active.Count)];
        result.Note("drawLots", run.GetPlayerSlotIndex(victim) + 1);
        if (victim == player)
        {
            if (Available(player, "Rare")) result.Relic(Pull(player, "Rare"));
            else result.Note("gold", 150);
        }
        else if (player.HasOpenPotionSlots) result.Potions([Potion(player, rng)]);
    }

    private static void Reforge(Player p, Rng rng, ThingsPreview result)
    {
        var basics = p.Deck.Cards.Where(c => c.IsTransformable && c.Rarity == CardRarity.Basic &&
            (c.Tags.Contains(CardTag.Strike) || c.Tags.Contains(CardTag.Defend))).ToList().StableShuffle(rng).Take(2);
        var pool = p.Character.CardPool.GetUnlockedCards(p.UnlockState, p.RunState.CardMultiplayerConstraint)
            .Where(c => c.Rarity == CardRarity.Common && c.IsRemovable).ToArray();
        foreach (var original in basics)
            if (rng.NextItem(pool.Where(c => c.Id != original.Id)) is { } next)
                result.Cards(TransformCard, [ThingsPreview.Describe(next) with { Id = PredictorLiveRunCapture.Id(original) }],
                    original.Title + " →");
    }

    private static void Parcel(Player p, List<CardModel>? rolled, Rng rng, bool downgrade, ThingsPreview result)
    {
        var cards = rolled ?? ModelDb.AllCharacters.Where(ch => ch.Id != p.Character.Id)
            .SelectMany(ch => ch.CardPool.GetUnlockedCards(p.UnlockState, p.RunState.CardMultiplayerConstraint))
            .Where(c => c.Rarity is CardRarity.Uncommon or CardRarity.Rare && c.CanBeGeneratedByModifiers)
            .DistinctBy(c => c.Id).OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToList().StableShuffle(rng).Take(3).ToList();
        result.Cards(Choose, cards, rolled == null);
        if (downgrade && rng.NextItem(p.Deck.Cards.Where(c => c.IsUpgraded)) is { } cost)
            result.Cards(DowngradeCard, [cost]);
    }

    private static void Freight(Player p, RelicModel? offered, Rng rng, ThingsPreview result)
    {
        if (offered?.Id.Entry == "THINGS_ONE_WAY_TICKET" && !p.Relics.Any(r => r.Id == offered.Id))
        {
            var rewards = new Rng(p.PlayerRng.Rewards.ToSerializable());
            var eligible = p.Deck.Cards.Where(c => c.Type is not (CardType.Curse or CardType.Quest)).ToArray();
            var cards = eligible.Where(c => c.Rarity != CardRarity.Basic).ToList();
            var chosen = cards.Count >= 2 ? cards.StableShuffle(rewards).Take(2) :
                cards.Concat(eligible.Where(c => c.Rarity == CardRarity.Basic).ToList().StableShuffle(rewards).Take(2 - cards.Count));
            result.Cards(AddCard, chosen);
        }
        var curses = ModelDb.CardPool<CurseCardPool>().GetUnlockedCards(p.UnlockState, p.RunState.CardMultiplayerConstraint)
            .Where(c => c.CanBeGeneratedByModifiers).OrderBy(c => c.Id.Entry, StringComparer.Ordinal);
        if (rng.NextItem(curses) is { } curse) result.Cards(AddCard, [curse]);
    }
}
