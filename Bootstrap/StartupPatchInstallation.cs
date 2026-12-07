using System.Reflection;
using HarmonyLib;

namespace RolltheSpire2.Bootstrap;

internal sealed class StartupPatchInstallation
{
    private readonly Harmony _harmony;
    private readonly HashSet<(MethodBase Target, HarmonyPatchType Kind)> _slots = [];
    private readonly List<string> _registrations = [];

    private StartupPatchInstallation(Harmony harmony) => _harmony = harmony;

    internal static bool Install(Harmony harmony, string feature, Action<StartupPatchInstallation> install)
    {
        var group = new StartupPatchInstallation(harmony);
        try
        {
            install(group);
            RuntimeLog.Info($"startupPatchInstalled=true;feature={feature};owner={harmony.Id};targetsJson={RuntimeLog.SafeJson(group._registrations)}");
            return true;
        }
        catch (Exception error)
        {
            RuntimeLog.Fault($"startupFault=true;phase=PatchInstallation;feature={feature};owner={harmony.Id}", error);
            bool rollbackComplete = group.RollBack(feature);
            RuntimeLog.Info($"startupPatchUnavailable=true;feature={feature};owner={harmony.Id};rollbackComplete={rollbackComplete.ToString().ToLowerInvariant()}");
            return false;
        }
    }

    internal static MethodInfo RequiredMethod(Type type, string name, Type[]? parameters = null) =>
        AccessTools.Method(type, name, parameters) ?? throw new MissingMethodException(type.FullName,
            parameters is null ? name : $"{name}({string.Join(",", parameters.Select(t => t.FullName))})");

    internal void Patch(MethodBase target, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null,
        HarmonyMethod? transpiler = null, HarmonyMethod? finalizer = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var patches = new[]
        {
            (Kind: HarmonyPatchType.Prefix, Callback: prefix),
            (Kind: HarmonyPatchType.Postfix, Callback: postfix),
            (Kind: HarmonyPatchType.Finalizer, Callback: finalizer),
            (Kind: HarmonyPatchType.Transpiler, Callback: transpiler)
        };
        var info = Harmony.GetPatchInfo(target);
        // Harmony removes by owner and kind, or by callback across all owners.
        // Reserve only vacant slots for this owner, so rollback can leave earlier
        // groups and other owners intact without removing and reordering them.
        foreach (var (kind, callback) in patches)
            if (callback != null && !_slots.Contains((target, kind)) && HasOwnedPatch(info, kind))
                throw new InvalidOperationException($"Startup patch slot already belongs to an installed group: {_harmony.Id} {kind} {target.DeclaringType?.FullName}.{target}");

        foreach (var (kind, callback) in patches)
            if (callback != null) _slots.Add((target, kind));
        _harmony.Patch(target, prefix, postfix, transpiler, finalizer);

        foreach (var (kind, callback) in patches)
            if (callback?.method is { } method)
                _registrations.Add($"{target.DeclaringType?.FullName}.{target} [{kind}] <- {method.DeclaringType?.FullName}.{method}");
    }

    private bool RollBack(string feature)
    {
        bool complete = true;
        // Remove transpilers first so a failed transpiler is not invoked again
        // while Harmony rebuilds this target for another removal.
        foreach (var (target, kind) in _slots.OrderByDescending(slot => slot.Kind == HarmonyPatchType.Transpiler))
        {
            try
            {
                if (HasOwnedPatch(Harmony.GetPatchInfo(target), kind))
                    _harmony.Unpatch(target, kind, _harmony.Id);
            }
            catch (Exception cleanupError)
            {
                complete = false;
                RuntimeLog.Fault($"startupPatchRollbackFailed=true;feature={feature};owner={_harmony.Id};target={target};kind={kind}", cleanupError);
            }
        }
        return complete;
    }

    private bool HasOwnedPatch(Patches? patches, HarmonyPatchType kind) => patches != null && (kind switch
    {
        HarmonyPatchType.Prefix => patches.Prefixes,
        HarmonyPatchType.Postfix => patches.Postfixes,
        HarmonyPatchType.Transpiler => patches.Transpilers,
        HarmonyPatchType.Finalizer => patches.Finalizers,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    }).Any(patch => patch.owner == _harmony.Id);
}
