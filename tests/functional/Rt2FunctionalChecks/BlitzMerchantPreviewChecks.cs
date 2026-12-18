using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Infrastructure.Snapshots;

internal static class BlitzMerchantPreviewChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("BLITZ_SHOP " + why);
    }

    internal static void Run(GameMode mode, Action<RunState> bind)
    {
        var create = typeof(MerchantInventory).GetMethod("CreateForBlitzMerchant")!;
        string[] Compare(RunState run, int seat, int act, bool noEnchant = false)
        {
            var player = run.Players[seat];
            var before = player.PlayerRng.Shops.ToSerializable();
            var preview = BlitzMerchantPreview.Read(run, seat);
            var after = player.PlayerRng.Shops.ToSerializable();
            Check((before.state0, before.state1, before.state2, before.state3, before.counter) ==
                (after.state0, after.state1, after.state2, after.state3, after.counter), "live Shops advanced");
            var inventory = (MerchantInventory)create.Invoke(null, [player])!;
            var entries = MerchantRuntimeBinding.Entries(inventory).ToArray();
            var types = entries.Select(e => e.GetType().GetProperty("MerchantEntryType")!.GetValue(e)!.ToString()!).ToArray();
            // Vanilla dereferences a missing enchantment when reading its title.
            var titles = entries.Select((e, i) => noEnchant && types[i] == "CardEnchant" ? null :
                ((LocString)e.GetType().GetProperty("Title")!.GetValue(e)!).GetFormattedText()).ToArray();
            Check(preview?.Act == act && preview.Services.Count == 6 && preview.Services.SequenceEqual(titles),
                $"{run.Rng.StringSeed} seat {seat} act {act} {string.Join("/", titles)}");
            return types;
        }

        RunState New(string seed, params Player[] players)
        {
            var run = PredictorShopChecks.CreateNativeRun(seed, players, mode: mode);
            bind(run);
            return run;
        }

        var first = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var second = Player.CreateForNewRun<Silent>(UnlockState.all, 2);
        var party = New("000000000001", first, second);
        var encounter = ModelDb.GetById<EncounterModel>(new("ENCOUNTER", "SLIMES_WEAK"));
        party.PushRoom(new CombatRoom(encounter.ToMutable(), party));
        Compare(party, 0, 1);
        Compare(party, 1, 1);
        party.PopCurrentRoom();
        party.PushRoom(new MerchantRoom());
        Compare(party, 1, 2);
        party.PopCurrentRoom();
        party.AppendToMapPointHistory(MapPointType.Shop, RoomType.Shop, null);
        Compare(party, 0, 2);
        party.CurrentActIndex = party.Acts.Count - 1;
        party.PushRoom(new MerchantRoom());
        Check(BlitzMerchantPreview.Read(party, 0) is { Act: null, Services.Count: 0 }, "invented shop after final act");

        var enchanted = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var fullDeck = New("000000000001", enchanted);
        foreach (var card in enchanted.Deck.Cards) CardCmd.Enchant(ModelDb.Enchantment<Steady>().ToMutable(), card, 1);
        Check(Compare(fullDeck, 0, 1, noEnchant: true).Contains("CardEnchant"), "missing empty enchantment case");
        var both = Compare(New("000000001234", Player.CreateForNewRun<Regent>(UnlockState.all, 1)), 0, 1);
        Check(both.Contains("CardEnchant") && both.Contains("PrismaticCardReward"), "missing both extra draws");

        foreach (var unlocks in new[] { UnlockState.none, UnlockState.all })
        {
            var player = Player.CreateForNewRun<Ironclad>(unlocks, 1);
            var run = New("P7QQ83J42QLZ", player);
            var services = Compare(run, 0, 1);
            Check(services.Contains("Potions") && services.Contains("PrismaticCardReward"), "missing prismatic and potions");
            run.PushRoom(new MerchantRoom());
            // Picking Potions rolls two rewards on Shops before the next merchant.
            for (int i = 0; i < 2; i++) new PotionReward(player).SetRng(player.PlayerRng.Shops).Populate();
            Compare(run, 0, 2);
        }
        Console.WriteLine("MERCHANT_BLITZ_PASS native titles, seats, enchantment, unlocks, potions and act boundaries");
    }
}
