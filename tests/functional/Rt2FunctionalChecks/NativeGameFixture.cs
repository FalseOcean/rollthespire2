using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using RolltheSpire2.Compatibility;

// The supported game builds expose different setup and test-support APIs.
// Keep the fixtures running the native implementation belonging to the loaded game.
internal static class NativeGameFixture
{
    public static string GameVersionOr(string fixtureVersion)
    {
        if (Environment.GetEnvironmentVariable("RT2_NATIVE_GAME_PCK") is not { Length: > 0 } pack)
            return fixtureVersion;
        string releaseInfo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pack))!, "release_info.json");
        var detected = GameVersionDetector.DetectFromCandidates([releaseInfo]);
        return detected.IsExact ? detected.NormalizedVersion : fixtureVersion;
    }

    public static AscensionManager StandardAscension(int level)
    {
        var current = typeof(AscensionManager).GetConstructor([typeof(GameMode), typeof(int)]);
        return (AscensionManager)(current != null ? current.Invoke([GameMode.Standard, level])
            : Activator.CreateInstance(typeof(AscensionManager), level)!);
    }

    public static RunState CreateRun(IReadOnlyList<Player> players, string seed, GameMode gameMode = GameMode.Standard,
        int ascensionLevel = 0, IReadOnlyList<ActModel>? acts = null, bool isCustomGame = false)
    {
        var create = typeof(RunState).GetMethod(nameof(RunState.CreateForTest))!;
        return (RunState)create.Invoke(null, BindingFlags.DoNotWrapExceptions, null,
            create.GetParameters().Select(p => p.Name switch
            {
                "players" => players, "seed" => seed, "gameMode" => gameMode, "ascensionLevel" => ascensionLevel,
                "acts" => acts, "isCustomGame" => isCustomGame, _ => p.DefaultValue
            }).ToArray(), null)!;
    }

    // CardSelectorStack and RelicReward's rngOverride are optional trailing
    // parameters absent from 0.111. Invoke the native overload of this game.
    public static T Reward<T>(params object[] input) where T : MegaCrit.Sts2.Core.Rewards.Reward
    {
        var ctor = typeof(T).GetConstructors().Single(c =>
        {
            var args = c.GetParameters();
            return args.Length >= input.Length &&
                !input.Where((item, i) => !args[i].ParameterType.IsInstanceOfType(item)).Any() &&
                args.Skip(input.Length).All(p => p.HasDefaultValue);
        });
        return (T)ctor.Invoke([.. input, .. ctor.GetParameters().Skip(input.Length).Select(p => p.DefaultValue)]);
    }

    public static IDisposable UseSelector(ICardSelector selector)
    {
        var stack = typeof(CardSelectCmd).Assembly.GetType("MegaCrit.Sts2.Core.CardSelection.CardSelectorStack");
        var method = stack?.GetMethod("SetTestSelector", [typeof(ICardSelector)])
            ?? typeof(CardSelectCmd).GetMethod("UseSelector", [typeof(ICardSelector)])
            ?? typeof(CardSelectCmd).GetMethod("UseSelector", [typeof(ICardSelector), typeof(bool)])
            ?? throw new MissingMethodException("Native card selector fixture binding");
        return (IDisposable)method.Invoke(null, BindingFlags.DoNotWrapExceptions, null,
            method.GetParameters().Length == 1 ? [selector] : [selector, false], null)!;
    }

    public static MerchantCardEntry MerchantCard(Player player, MerchantInventory inventory,
        IEnumerable<CardModel> pool, CardType type)
    {
        var current = typeof(MerchantCardEntry).GetConstructor([typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardType)]);
        return (MerchantCardEntry)(current != null ? current.Invoke([player, pool, type])
            : Activator.CreateInstance(typeof(MerchantCardEntry), player, inventory, pool, type)!);
    }

    private sealed class Restore(Action restore) : IDisposable { public void Dispose() => restore(); }

    // Since 0.115 each slot also remembers the previous option task. Preserve
    // these native objects when a scene temporarily runs another event.
    private static FieldInfo EventSlots()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        return typeof(EventSynchronizer).GetField("_playerEvents", flags) ??
            typeof(EventSynchronizer).GetField("_events", flags) ??
            throw new MissingFieldException(nameof(EventSynchronizer), "_playerEvents / _events");
    }

    public static IDisposable PreserveEvents(EventSynchronizer sync)
    {
        var slots = (System.Collections.IList)EventSlots().GetValue(sync)!;
        var previous = slots.Cast<object>().ToArray();
        return new Restore(() =>
        {
            slots.Clear();
            foreach (var entry in previous) slots.Add(entry);
        });
    }

    public static void SetEvents(EventSynchronizer sync, params EventModel[] events)
    {
        var field = EventSlots();
        if (field.GetValue(sync) is not System.Collections.IList slots)
        {
            slots = (System.Collections.IList)Activator.CreateInstance(field.FieldType)!;
            field.SetValue(sync, slots);
        }
        var entryType = field.FieldType.GetGenericArguments().Single();
        slots.Clear();
        foreach (var model in events)
        {
            if (entryType == typeof(EventModel)) slots.Add(model);
            else
            {
                var entry = Activator.CreateInstance(entryType)!;
                entryType.GetField("eventModel")!.SetValue(entry, model);
                slots.Add(entry);
            }
        }
    }

    public static IDisposable UseRoomInventory(RunState run, MerchantRoom room, MerchantInventory inventory)
    {
        var property = typeof(RunManager).GetProperty("MerchantSynchronizer");
        if (property == null)
        {
            var inventories = (List<MerchantInventory>)typeof(MerchantRoom).GetProperty("Inventories")!.GetValue(room)!;
            var state = typeof(MerchantRoom).GetField("_runState", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object? previousRun = state.GetValue(room);
            state.SetValue(room, run);
            inventories.Add(inventory);
            return new Restore(() => { inventories.Remove(inventory); state.SetValue(room, previousRun); });
        }
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var inventoriesField = property.PropertyType.GetField("_inventories", fields)!;
        object? previousOwner = property.GetValue(RunManager.Instance);
        if (previousOwner != null && ReferenceEquals(property.PropertyType.GetField("_runState", fields)!.GetValue(previousOwner), run))
        {
            var previousInventories = inventoriesField.GetValue(previousOwner);
            inventoriesField.SetValue(previousOwner, new List<MerchantInventory> { inventory });
            return new Restore(() => inventoriesField.SetValue(previousOwner, previousInventories));
        }
        var synchronizer = RuntimeHelpers.GetUninitializedObject(property.PropertyType);
        property.PropertyType.GetField("_runState", fields)!.SetValue(synchronizer, run);
        inventoriesField.SetValue(synchronizer, new List<MerchantInventory> { inventory });
        property.SetValue(RunManager.Instance, synchronizer);
        return new Restore(() => property.SetValue(RunManager.Instance, previousOwner));
    }

    public static RelicModel PullRewardRelic(Player player)
    {
        var method = typeof(RelicFactory).GetMethod("PullNextRelicForRewardFromFront", [typeof(Player)])
            ?? typeof(RelicFactory).GetMethod("PullNextRelicFromFront", [typeof(Player)])
            ?? throw new MissingMethodException(typeof(RelicFactory).FullName, "PullNextRelicForRewardFromFront");
        return (RelicModel)method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [player], null)!;
    }
}
