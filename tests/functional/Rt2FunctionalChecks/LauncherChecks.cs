using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class LauncherChecks
{
    internal static void Run(Control scene, Control standard, StartRunLobby solo, StartRunLobby party,
        PartySearchNetProxy net, ModRuntimeSnapshot runtime, Action<bool, string> check)
    {
        // Even a custom Dread lobby bound to the ordinary selection screen
        // must remain readable without turning that screen into an entry.
        check(!LobbyUnlockReadout.HasLauncher(standard) &&
            LobbyUnlockReadout.SearchEntryLobby(standard) == party, "selection readout without launcher");
        var custom = new LauncherCustomScreen();
        var host = new AppShellHostRoot();
        host.Initialize(runtime);
        var button = (Button)AccessTools.Field(typeof(AppShellHostRoot), "_launcher").GetValue(host)!;
        var store = (SearchWorkspace)AccessTools.Field(typeof(AppShellHostRoot), "_menuWorkspace").GetValue(host)!;
        scene.AddChild(custom);
        scene.AddChild(host);
        var field = AccessTools.Field(typeof(NCustomRunScreen), "_lobby");
        void Show(Control? screen)
        {
            bool allowed = screen != null && LobbyUnlockReadout.HasLauncher(screen);
            host.SetLauncherParent(allowed ? screen : null);
            host.SetMainMenuSurfaceVisible(screen == null || allowed, "test");
        }
        var saved = store.Preferences.MainMenuLauncherHidden;
        var role = net.Type;
        try
        {
            store.SetMainMenuLauncherHidden(true);
            Show(null);
            check(!button.Visible, "hidden on main menu");
            field.SetValue(custom, solo);
            Show(custom);
            check(button.IsVisibleInTree() && !button.Disabled &&
                LobbyUnlockReadout.SearchEntryLobby(custom) == solo, "custom solo ignores main-menu hide");
            field.SetValue(custom, party);
            foreach (var type in new[] { NetGameType.Host, NetGameType.Client })
            {
                net.Type = type;
                Show(standard);
                check(!button.Visible && button.Disabled, "ordinary selection " + type);
                Show(custom);
                check(button.IsVisibleInTree() && !button.Disabled &&
                    LobbyUnlockReadout.SearchEntryLobby(custom) == party &&
                    LobbyUnlockReadout.SearchConfiguration(party) != null, "custom lobby " + type);
            }
            store.SetMainMenuLauncherHidden(false);
            Show(null);
            check(button.IsVisibleInTree() && button.GetParent() == host, "return to main menu");
        }
        finally
        {
            net.Type = role;
            store.SetMainMenuLauncherHidden(saved);
            field.SetValue(custom, null);
            custom.Free();
            host.Free();
        }

        using var entry = new InRunPredictionLauncher();
        AccessTools.Field(typeof(InRunPredictionLauncher), "_run").SetValue(entry,
            DispatchProxy.Create<IRunState, PartySearchNetProxy>());
        var preference = AccessTools.Field(typeof(InRunPredictionLauncher), "_enabledByPreference");
        preference.SetValue(entry, true);
        entry.RefreshEntry(0, false);
        check(entry.Visible, "prediction enabled");
        entry.RefreshEntry(.001, true);
        check(!entry.Visible && entry.Disabled, "open map inside poll interval");
        entry.RefreshEntry(.001, false);
        check(entry.Visible, "close map inside poll interval");
        entry.RefreshEntry(.001, true);
        preference.SetValue(entry, false);
        entry.RefreshEntry(.001, false);
        check(!entry.Visible, "map close respects disabled prediction");
    }
}

internal partial class LauncherCustomScreen : NCustomRunScreen
{
    public override void _Ready() { }
}
