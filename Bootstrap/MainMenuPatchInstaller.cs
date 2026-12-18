using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using RolltheSpire2.Ui;
using RolltheSpire2.Compatibility.ModPrediction;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Bootstrap;

internal static class MainMenuPatchInstaller
{
    private static readonly string[] MainMenuTypeNames =
    {
        "MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenu",
        "MegaCrit.Sts2.Core.Nodes.Screens.NMainMenu",
        "MegaCrit.Sts2.Core.Nodes.MainMenu.NMainMenu"
    };

    public static void Install(Harmony harmony, Func<Type, string, Type[], MethodInfo?>? mapTargetResolver = null)
    {
        Install("CrystalSphereClickObservation", RolltheSpire2.Infrastructure.Snapshots.CrystalSphereLiveCapture.Install);
        Install("CrystalSphereMaskAppearance", CrystalSphereMaskAppearance.Install);
        Install("InRunMapPrediction", group => InRunMapPredictionPatch.Install(group, mapTargetResolver));
        Install("InRunConsolePresence", InRunConsolePresencePatch.Install);
        Install("SearchFrameRateLimit", SearchFrameRateLimit.Install);
        Install("NativeCardPortraits", NativeCardPortraits.Install);
        Install("RunTopBar", group => group.Patch(
            StartupPatchInstallation.RequiredMethod(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NTopBar), "Initialize", [typeof(MegaCrit.Sts2.Core.Runs.IRunState)]),
            postfix: new HarmonyMethod(StartupPatchInstallation.RequiredMethod(typeof(MainMenuPatchInstaller), nameof(RunTopBarPostfix)))));
        Install("FeedbackPlayRewardObservation", FeedbackPlayObservation.InstallRewardObserver);
        Install("FeedbackPlayAncientObservation", FeedbackPlayObservation.InstallAncientObserver);
        Install("MainMenu", InstallMenu);

        void Install(string feature, Action<StartupPatchInstallation> install) =>
            StartupPatchInstallation.Install(harmony, feature, install);
    }

    private static void InstallMenu(StartupPatchInstallation group)
    {
        MethodInfo readyPostfix = StartupPatchInstallation.RequiredMethod(typeof(MainMenuPatchInstaller), nameof(Postfix));
        MethodInfo submenuPostfix = StartupPatchInstallation.RequiredMethod(typeof(MainMenuPatchInstaller), nameof(SubmenuStackChangedPostfix));

        foreach (string typeName in MainMenuTypeNames)
        {
            Type? type = AccessTools.TypeByName(typeName);
            if (type is null || !typeof(Control).IsAssignableFrom(type))
            {
                continue;
            }

            MethodInfo? ready = AccessTools.Method(type, "_Ready", Type.EmptyTypes);
            if (ready is null)
            {
                continue;
            }

            // Visibility synchronization is part of the menu launcher, so resolve
            // it before installing either consumer hook.
            MethodInfo submenuChanged = StartupPatchInstallation.RequiredMethod(type, "OnSubmenuStackChanged", Type.EmptyTypes);
            group.Patch(ready, postfix: new HarmonyMethod(readyPostfix));
            RuntimeLog.Info($"minimalUiPatchTarget={type.FullName}._Ready");

            group.Patch(submenuChanged, postfix: new HarmonyMethod(submenuPostfix));
            RuntimeLog.Info($"mainMenuVisibilityPatchTarget={type.FullName}.OnSubmenuStackChanged");
            return;
        }

        throw new MissingMethodException($"No supported main-menu _Ready() target was found: {string.Join(",", MainMenuTypeNames)}.");
    }

    private static void Postfix(object __instance)
    {
        if (__instance is NMainMenu mainMenu)
        {
            // Main-menu _Ready is the first source-audited Godot-main-thread boundary
            // where the log pump and launcher can be attached. The launcher owns
            // sliced candidate observation; actual entries establish fresh authority.
            try
            {
                RuntimeLog.BindMainThreadPump();
                // The launcher owns sliced menu preparation. Actual RT2/in-run
                // entry validates fresh native facts before any UI consumer.
            }
            catch (Exception ex)
            {
                RuntimeLog.WarnException("runtimeLogPumpBindFailed=true;failSoft=true", ex);
            }
            try
            {
                RolltheSpire2.Infrastructure.Snapshots.RuntimeSnapshotThreadGuard.BindCurrentThread();
                ModOperationSurfaceObservers.Attach(mainMenu.GetTree(), ModRuntime.Snapshot.Detection.NormalizedVersion);
            }
            catch (Exception ex) { RuntimeLog.Fault("operationUiFailed=true;stage=mod-surface-attach", ex); }
            MinimalPanelInjector.EnsureAttached(mainMenu, ModRuntime.Snapshot);
        }
    }

    private static void SubmenuStackChangedPostfix(object __instance)
    {
        if (__instance is NMainMenu mainMenu)
        {
            AppShellHost.SyncMainMenuSurfaceVisibility(mainMenu);
        }
    }

    private static void RunTopBarPostfix(MegaCrit.Sts2.Core.Nodes.CommonUi.NTopBar __instance,
        MegaCrit.Sts2.Core.Runs.IRunState runState)
    {
        try
        {
            RolltheSpire2.Infrastructure.Snapshots.RuntimeSnapshotThreadGuard.BindCurrentThread();
            ModOperationSurfaceObservers.Attach(__instance.GetTree(), ModRuntime.Snapshot.Detection.NormalizedVersion);
        }
        catch (Exception ex) { RuntimeLog.Fault("operationUiFailed=true;stage=mod-surface-attach", ex); }
        var preferences = InRunLauncherPreferences.Defaults;
        try { preferences = SearchWorkspace.ReadInRunLauncherPreferences(OS.GetUserDataDir()); }
        catch (Exception ex) { RuntimeLog.WarnException("inRunLauncherPreferencesUnavailable=true", ex); }
        try { InRunPredictionLauncher.EnsureAttached(__instance, runState, ModRuntime.Snapshot, preferences); }
        catch (Exception ex) { RuntimeLog.WarnException("runPredictionLauncherAttachFailed=true", ex); }
        try { RolltheSpire2.Ui.InRunConsole.InRunConsoleLauncher.EnsureAttached(__instance, runState, ModRuntime.Snapshot, preferences); }
        catch (Exception ex) { RuntimeLog.WarnException("inRunConsoleAttachFailed=true", ex); }
        try { RolltheSpire2.Ui.InRunOperations.NextRoomBar.EnsureAttached(__instance, runState, ModRuntime.Snapshot.Detection.NormalizedVersion); }
        catch (Exception ex) { RuntimeLog.WarnException("nextRoomBarAttachFailed=true", ex); }
        try { FeedbackPlayObservation.Bind(__instance, runState); }
        catch (Exception ex) { RuntimeLog.WarnException("feedbackPlayObservationAttachFailed=true", ex); }
    }
}
