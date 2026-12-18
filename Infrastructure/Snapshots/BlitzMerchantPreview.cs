using System.Collections;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record BlitzMerchantPreview(int? Act, IReadOnlyList<string?> Services, bool UnverifiedEnchantment = false)
{
    // One shop per Blitz act. Entering the room already generated every seat's
    // inventory, even before the local player picked their first service.
    internal delegate void AfterRoll(Player player, Rng shops, List<string?> titles, List<(bool Relic, bool Rare)> regular);

    internal static BlitzMerchantPreview? Read(IRunState run, int seat, AfterRoll? afterRoll = null)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (run.GameMode.ToString() != "Blitz" || run.Players.ElementAtOrDefault(seat) is not { } player) return null;
        int act = run.CurrentActIndex + (HasShopAhead(run) ? 1 : 2);
        if (act > run.Acts.Count) return new(null, []);

        // Mirror GetBlitzEntries without constructing a live inventory. The
        // enchantment and other-character choices happen between service rolls.
        var shops = new Rng(player.PlayerRng.Shops.ToSerializable());
        var pool = Native.Regular.ToList();
        var titles = new List<string?>(6);
        var regular = afterRoll == null ? null : new List<(bool Relic, bool Rare)>(5);
        for (int i = 0; i < 5; i++)
        {
            object kind = shops.WeightedNextItem(pool, e => Native.Rare.Contains(e!) ? .5f : 1f)!;
            pool.Remove(kind);
            regular?.Add((kind.ToString() == "Relic", Native.Rare.Contains(kind)));
            ModelId? id = null;
            switch (kind.ToString())
            {
                case "CardEnchant":
                    if (!TryEnchantment(player, shops, out id)) return new(act, titles, UnverifiedEnchantment: true);
                    // With no eligible card, vanilla has no title for this slot,
                    // but NextItem(empty) consumes nothing and later rolls are known.
                    if (id is null) { titles.Add(null); continue; }
                    break;
                case "PrismaticCardReward":
                    var character = shops.NextItem(player.UnlockState.Characters.Where(c => c != player.Character));
                    id = (character ?? ModelDb.Character<Ironclad>()).Id;
                    break;
            }
            titles.Add(Native.Title(kind, id));
        }
        titles.Add(Native.Title(shops.NextItem(Native.Cursed)!, null));
        afterRoll?.Invoke(player, shops, titles, regular!);
        return new(act, titles);
    }

    private static bool HasShopAhead(IRunState run)
    {
        if (run.CurrentMapPoint is not { } current)
            return run.CurrentRoom is not MerchantRoom &&
                run.MapPointHistory.ElementAtOrDefault(run.CurrentActIndex)?.Any(p => p.MapPointType == MapPointType.Shop) != true;
        // BlitzActMap.GetMapPoints follows the saved chain, including older maps.
        for (var next = current.Children.FirstOrDefault(); next != null; next = next.Children.FirstOrDefault())
            if (next.PointType == MapPointType.Shop) return true;
        return false;
    }

    private static bool TryEnchantment(Player player, Rng shops, out ModelId? id)
    {
        id = null;
        var deck = player.Deck.Cards;
        if (deck.Count == 0) return true;
        var cards = deck.Where(c => c.GetType().Assembly == Native.Game).ToArray();
        var eligible = new List<EnchantmentModel>();
        foreach (var (model, _) in Native.Enchantments)
        {
            // Do not invoke external predicates on a live deck. An external
            // card cannot change eligibility already proven by a vanilla card.
            if (model.GetType().Assembly != Native.Game) return false;
            if (cards.Any(model.CanEnchant)) eligible.Add(model);
            else if (deck.Count != cards.Length) return false;
        }
        id = shops.NextItem(eligible)?.Id;
        return true;
    }

    // Blitz is absent from the 0.111 reference assembly. Bind its public ordered
    // pools and history formatter only for live Blitz runs on newer versions.
    private static class Native
    {
        internal static readonly Assembly Game = typeof(MerchantInventory).Assembly;
        private static readonly Type Entry = Game.GetType("MegaCrit.Sts2.Core.Entities.Merchant.BlitzMerchantEntry", true)!;
        private static readonly MethodInfo Format = Entry.GetMethod("GetTitleForHistory")!;
        private static readonly Type History = Format.GetParameters()[0].ParameterType;
        private static readonly Type Kind = History.GetProperty("Type")!.PropertyType;
        private static readonly ConstructorInfo Create = History.GetConstructor([Kind, typeof(bool)])!;
        private static readonly FieldInfo Model = History.GetField("modelId")!;
        private static readonly object[] All = Enum.GetValues(Kind).Cast<object>().ToArray();
        internal static readonly object[] Regular = All.TakeWhile(e => e.ToString() != "Glam").ToArray();
        internal static readonly object[] Cursed = All.Skip(Regular.Length).ToArray();
        internal static readonly HashSet<object> Rare =
            ((IEnumerable)Entry.GetProperty("RareBlitzEntries")!.GetValue(null)!).Cast<object>().ToHashSet();
        private static readonly FieldInfo Options = Game.GetType("MegaCrit.Sts2.Core.Models.Blitz.BlitzRunModel", true)!
            .GetField("shopEnchantmentOptions")!;
        internal static IEnumerable<(EnchantmentModel Model, int Amount)> Enchantments =>
            (IEnumerable<(EnchantmentModel, int)>)Options.GetValue(null)!;

        internal static string Title(object kind, ModelId? id)
        {
            object entry = Create.Invoke([kind, false]);
            if (id is not null) Model.SetValue(entry, id);
            return ((LocString)Format.Invoke(null, [entry])!).GetFormattedText();
        }
    }
}
