using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;

public partial class Runner
{
    // All modifications are confined to the detached generator process. Each
    // inventory receives a fresh run with its original player and shop RNG.
    static string? _excluded;
    static void VerifyNativeShop(string seed, ModelKey original, ModelKey modified, Action checkPack)
    {
        static ModelKey Stock(string seed)
        {
            var stateProperty = typeof(RunManager).GetProperty("State", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var ascension = typeof(RunManager).GetProperty("AscensionManager", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            var manager = RunManager.Instance;
            var oldState = stateProperty.GetValue(manager);
            var oldAscension = ascension.GetValue(manager);
            try
            {
                var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
                var run = RunState.CreateForTest([player], seed: seed, ascensionLevel: 0);
                stateProperty.SetValue(manager, run);
                ascension.SetValue(manager, new AscensionManager(GameMode.Standard, 0));
                run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(UnlockState.all), run.Rng.UpFront);
                player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
                var id = MerchantInventory.CreateForNormalMerchant(player).ColorlessCardEntries[0].CreationResult!.Card.Id;
                return new(id.Category, id.Entry);
            }
            finally { stateProperty.SetValue(manager, oldState); ascension.SetValue(manager, oldAscension); }
        }
        if (Stock(seed) != original) throw new InvalidDataException("Native ordinary first shop differs from projection");
        var hook = new Harmony("RT2.OrdinarySearchData.DetachedPoolControl");
        var method = typeof(CardPoolModel).GetMethod("GetUnlockedCards")!;
        _excluded = original.Entry;
        try
        {
            hook.Patch(method, postfix: new HarmonyMethod(typeof(Runner).GetMethod(nameof(FilterColorless), BindingFlags.NonPublic | BindingFlags.Static)!));
            var changed = Stock(seed);
            if (changed != modified) throw new InvalidDataException($"Native changed pool {changed} != {modified}");
            checkPack();
            Console.WriteLine($"NativeMerchantInventory ordinary={original} patched={changed} packagedAfterPatch={original}");
        }
        finally { hook.Unpatch(method, HarmonyPatchType.All, hook.Id); _excluded = null; }
    }
    static void FilterColorless(CardPoolModel __instance, ref IEnumerable<CardModel> __result)
    {
        if (__instance is ColorlessCardPool && _excluded is string remove)
            __result = __result.Where(card => card.Id.Entry != remove);
    }
}
