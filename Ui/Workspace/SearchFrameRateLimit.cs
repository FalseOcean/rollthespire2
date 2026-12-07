using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Ui.Workspace;

// Engine.MaxFps is shared with the game's foreground/background limiter.
internal sealed class SearchFrameRateLimit
{
    internal const int Limit = 24;
    private static SearchFrameRateLimit? _active;
    private static bool _installed;
    private int? _previous;

    internal static void Install(StartupPatchInstallation group)
    {
        group.Patch(StartupPatchInstallation.RequiredMethod(typeof(NBackgroundModeHandler), "_Notification", [typeof(int)]),
            prefix: new HarmonyMethod(typeof(SearchFrameRateLimit), nameof(BeforeFocusChange)),
            postfix: new HarmonyMethod(typeof(SearchFrameRateLimit), nameof(AfterFocusChange)));
        group.Patch(StartupPatchInstallation.RequiredMethod(typeof(NFpsPaginator), "OnIndexChanged", [typeof(int)]),
            prefix: new HarmonyMethod(typeof(SearchFrameRateLimit), nameof(BeforeGameLimitChange)),
            postfix: new HarmonyMethod(typeof(SearchFrameRateLimit), nameof(AfterGameLimitChange)));
        _installed = true;
    }

    private static void BeforeFocusChange(int __0, out bool __state)
    {
        // NBackgroundModeHandler saves/restores on window focus (1005/1004).
        __state = __0 is (int)Node.NotificationWMWindowFocusOut or (int)Node.NotificationWMWindowFocusIn;
        if (__state) BeforeGameLimitChange();
    }

    private static void AfterFocusChange(bool __state)
    {
        if (__state) AfterGameLimitChange();
    }

    private static void BeforeGameLimitChange() => _active?.Restore();
    private static void AfterGameLimitChange() => _active?.Apply();

    internal bool Applied => _previous.HasValue;

    internal void Update(bool requested)
    {
        if (!requested || !_installed) { Release(); return; }
        if (_active is not null && !ReferenceEquals(_active, this)) return;
        _active = this;
        Apply();
    }

    private void Apply()
    {
        int current = Engine.MaxFps;
        if (current == Limit && Applied) return;
        _previous = null;
        if (current is > 0 and <= Limit) return;
        _previous = current;
        Engine.MaxFps = Limit;
    }

    internal void Release()
    {
        if (!ReferenceEquals(_active, this)) return;
        Restore();
        _active = null;
    }

    private void Restore()
    {
        if (_previous is int previous && Engine.MaxFps == Limit) Engine.MaxFps = previous;
        _previous = null;
    }
}
