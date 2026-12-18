using System.Collections;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static class ThingsShop
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private static readonly Lazy<Type?> Config = new(() => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "STS2_Things")
        .Select(a => a.GetType("STS2_Things.Config.ThingsModConfig")).FirstOrDefault(t => t != null));
    private static bool BargainsEnabled => Config.Value?.GetProperty("MerchantBargainEnabled", Static)?.GetValue(null) is true;

    internal static bool? NextBargain(RunState run, Player player) => BargainsEnabled
        ? Won(player.PlayerRng.Seed, run.TotalFloor + 1, run.GetPlayerSlotIndex(player)) : null;

    // The two moves per round use a private floor/seat stream. Changing the
    // item or spending a shop roll cannot affect it. Ties draw another pair.
    internal static bool Won(ulong seed, int floor, int seat)
    {
        ulong mixed = seed ^ ((ulong)(Math.Max(0, floor) + 1) * 0x9E3779B97F4A7C15)
            ^ ((ulong)(Math.Max(0, seat) + 1) * 0xBF58476D1CE4E5B9);
        var rng = new Rng(mixed, "sts2_things_merchant_bargain");
        while (true)
        {
            int player = rng.NextInt(3), merchant = rng.NextInt(3);
            if (player != merchant) return player == (merchant + 1) % 3;
        }
    }

    private static bool Blitz(NMerchantSlot slot) =>
        slot.Entry?.GetType().FullName == "STS2_Things.Platform.Blitz.ThingsBlitzTriviaRelicEntry";

    internal static bool TryMatch(NMerchantSlot slot, out RunState? run, out ModelKey source, out long identity)
    {
        run = null; source = default; identity = 0;
        if (Config.Value == null) return false;
        if (Blitz(slot) && slot.Entry.IsStocked && NOverlayStack.Instance?.Peek() == null &&
            OperationSurfaceHoverCapture.CurrentRun() is { CurrentRoom: MerchantRoom room } current &&
            LocalContext.GetMe(current) is { } me && PredictorOperationCapture.ReadNullable(slot.Entry, "_player") == me &&
            OperationSurfaceHoverCapture.Ancestor<NMerchantInventory>(slot) is { IsOpen: true } inventory &&
            ReferenceEquals(inventory.Inventory, MerchantRuntimeBinding.LocalInventory(current, room)))
        {
            run = current;
            identity = Id(slot.Entry);
            return true;
        }
        // Keep existing Courier, use-after-purchase and forge forecasts.
        if (!BargainsEnabled || OperationSurfaceHoverCapture.CurrentRun()?.GameMode.ToString() == "Blitz" ||
            !int.TryParse(slot.GetNodeOrNull<Label>("%CostLabel")?.Text, out int price) ||
            OperationSurfaceHoverCapture.TryShop(slot, out _, out _, out _) ||
            !OperationSurfaceHoverCapture.TryShop(slot, out run, out identity, out source, includePlainStock: true) ||
            LocalContext.GetMe(run!) is not { } player || price - player.Gold is < 1 or > 20)
            return false;
        return Remaining(run!, slot.Entry) > 0;
    }

    private static int Remaining(RunState run, MerchantEntry entry)
    {
        // Never call RegisterAttempt or GetValue: looking at the shelf cannot
        // create a session, count as a click or use up the shop's one chance.
        var manager = Config.Value?.Assembly.GetType("STS2_Things.Features.MerchantBargain.MerchantBargainManager");
        var states = manager?.GetField("InventoryStates", Static)?.GetValue(null);
        if (states == null || run.CurrentRoom is not MerchantRoom room ||
            MerchantRuntimeBinding.LocalInventory(run, room) is not { } inventory) return 0;
        object?[] args = [inventory, null];
        if (states.GetType().GetMethod("TryGetValue")?.Invoke(states, args) is not true) return 5;
        var session = args[1]?.GetType().GetProperty("Session")?.GetValue(args[1]);
        if (session == null || session.GetType().GetProperty("Consumed")?.GetValue(session) is not false ||
            session.GetType().GetProperty("FightInProgress")?.GetValue(session) is not false ||
            session.GetType().GetProperty("WinningEntry")?.GetValue(session) != null) return 0;
        var counts = session.GetType().GetField("_eligibleAttemptCounts", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(session);
        return 5 - (counts is IDictionary dict && dict[entry] is int n ? n : 0);
    }

    internal static void Read(NMerchantSlot slot, RunState run, Player player, ThingsPreview preview)
    {
        if (!Blitz(slot))
        {
            preview.Note(Won(player.PlayerRng.Seed, run.TotalFloor, run.GetPlayerSlotIndex(player)) ? "win" : "loss",
                Remaining(run, slot.Entry));
            return;
        }
        if (BlitzChoices(player) is not { } options) return;
        var rng = new Rng(player.PlayerRng.Shops.ToSerializable());
        preview.Relic(options.Length > 0 ? rng.NextItem(options) :
            ThingsDraws.Pull(player, RelicFactory.RollRarity(rng).ToString(), false, true));
    }

    // The optional postfix runs after all six native entries. Only a
    // non-cursed service can be replaced. The actual purchase will draw
    // again from the THEN-current cursor and set of unowned relics.
    internal static void ProjectBlitz(Player player, Rng shops, List<string?> titles,
        List<(bool Relic, bool Rare)> regular)
    {
        if (BlitzChoices(player) is not { Length: > 0 } options || shops.NextFloat() >= .35f) return;
        int index = regular.FindIndex(k => k.Relic);
        if (index < 0)
        {
            var all = Enumerable.Range(0, regular.Count).ToArray();
            var common = all.Where(i => !regular[i].Rare).ToArray();
            index = shops.NextItem(common.Length == 0 ? all : common);
        }
        var reward = shops.NextItem(options);
        var title = new LocString("merchant_room", "MERCHANT.blitz.things_trivia_relic_entry.title");
        titles[index] = title.GetFormattedText() + " · " +
            ModelDb.GetById<RelicModel>(new(reward.Category, reward.Entry)).Title.GetFormattedText();
    }

    private static ModelKey[]? BlitzChoices(Player player)
    {
        var get = Config.Value?.GetMethod("IsEnabled", Static, [typeof(string)]);
        if (get == null || Config.Value?.Assembly.GetType("STS2_Things.Platform.Blitz.ThingsBlitzTriviaRelicEntry") == null)
            return null;
        (string Name, string Switch)[] candidates =
        [
            ("ALMOND_WATER", "EventBackroomsEnabled"), ("MEDUSA_HAIR", "EventMedusaEnabled"),
            ("AMBER_COMB_CORE", "EventWarmRoyalCellEnabled"), ("MAGIC_GLOVE", "NeowRelicMagicGloveEnabled"),
            ("WHITE_FLAG", "NeowRelicWhiteFlagEnabled"), ("CURSE_REMOVER", "NeowRelicCurseRemoverEnabled")
        ];
        return candidates.Where(c => get.Invoke(null, [c.Switch]) is true)
            .Select(c => new ModelKey("RELIC", "THINGS_" + c.Name)).Where(k => !player.Relics.Any(r => Key(r) == k))
            .OrderBy(k => k.Entry, StringComparer.Ordinal).ToArray();
    }
}
