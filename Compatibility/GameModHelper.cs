using System.Reflection;
using MegaCrit.Sts2.Core.Modding;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Compatibility;

internal static class GameModHelper
{
    private static readonly Type? Helper = typeof(ModManager).Assembly.GetType("MegaCrit.Sts2.Core.Modding.ModHelper");
    private static readonly Func<string, bool>? OpenLinkMethod = Bind<Func<string, bool>>("OpenLink", typeof(bool), typeof(string));
    private static readonly Func<string?>? GetLogTextMethod = Bind<Func<string?>>("GetLogText", typeof(string));

    internal static bool CanOpenLink => OpenLinkMethod is not null;
    internal static bool CanReadGameLog => GetLogTextMethod is not null;

    internal static string? GetLogText() => GetLogTextMethod?.Invoke();

    internal static bool TryOpenLink(string url, string stage)
    {
        if (OpenLinkMethod is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? target) || target.Scheme != Uri.UriSchemeHttps)
            return false;
        try { return OpenLinkMethod(url); }
        catch (Exception ex)
        {
            RuntimeLog.WarnException($"externalUrlOpenFailed=true;stage={stage}", ex);
            return false;
        }
    }

    private static T? Bind<T>(string name, Type result, params Type[] parameters) where T : Delegate
    {
        MethodInfo? method = Helper?.GetMethod(name, BindingFlags.Static | BindingFlags.Public, parameters);
        return method?.ReturnType == result ? method.CreateDelegate<T>() : null;
    }
}
