using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Runs;

internal static class NativeRunFixture
{
    // Custom was a mode in the earlier ABI. In newer releases it is a separate
    // flag on the selected mode, including for custom Standard runs.
    public static StartRunLobby Lobby(bool custom, INetGameService service, IStartRunLobbyListener listener, int capacity)
    {
        var current = typeof(StartRunLobby).GetConstructor([typeof(GameMode), typeof(bool), typeof(INetGameService),
            typeof(IStartRunLobbyListener), typeof(int)]);
        if (current != null) return (StartRunLobby)current.Invoke([GameMode.Standard, custom, service, listener, capacity]);
        var mode = custom ? Enum.Parse<GameMode>("Custom") : GameMode.Standard;
        return (StartRunLobby)Activator.CreateInstance(typeof(StartRunLobby), mode, service, listener, capacity)!;
    }

    public static RunState CustomRun(IReadOnlyList<Player> players, int ascension, string seed)
    {
        var method = typeof(RunState).GetMethod(nameof(RunState.CreateForTest))!;
        object?[] args = method.GetParameters().Any(p => p.ParameterType == typeof(bool))
            ? [players, null, null, GameMode.Standard, true, ascension, seed]
            : [players, null, null, Enum.Parse<GameMode>("Custom"), ascension, seed];
        return (RunState)method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, args, null)!;
    }

    public static RunState StandardRun(IReadOnlyList<Player> players, IReadOnlyList<ActModel> acts, int ascension, string seed)
    {
        var method = typeof(RunState).GetMethod(nameof(RunState.CreateForNewRun))!;
        var modifiers = Array.Empty<ModifierModel>();
        object?[] args = method.GetParameters().Any(p => p.ParameterType == typeof(bool))
            ? [players, acts, modifiers, GameMode.Standard, false, ascension, seed]
            : [players, acts, modifiers, GameMode.Standard, ascension, seed];
        return (RunState)method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, args, null)!;
    }

    public static Task<bool> Purchase(MerchantEntry entry, MerchantInventory inventory)
    {
        Type[] parameters = [typeof(MerchantInventory), typeof(bool)];
        var method = typeof(MerchantEntry).GetMethod("OnTryPurchaseUnsynchronized", parameters)
            ?? typeof(MerchantEntry).GetMethod("OnTryPurchaseWrapper", parameters)
            ?? throw new MissingMethodException(typeof(MerchantEntry).FullName, "native purchase");
        return (Task<bool>)method.Invoke(entry, BindingFlags.DoNotWrapExceptions, null, [inventory, false], null)!;
    }
}
