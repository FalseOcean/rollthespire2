using System.Reflection;
using HarmonyLib;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Patch.PatchMethod can trigger Harmony's parallel module lookup and wait on
// multiple handles on a single-threaded apartment. Read its stored identity
// from the loaded process instead. Never run a patch or load a file by path.
internal sealed class LoadedPatchMethods
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly FieldInfo? Cached = typeof(Patch).GetField("patchMethod", Fields);
    private static readonly FieldInfo? Token = typeof(Patch).GetField("methodToken", Fields);
    private static readonly FieldInfo? ModuleId = typeof(Patch).GetField("moduleGUID", Fields);
    private Dictionary<Guid, Module>? _modules;

    internal MethodInfo? Find(Patch patch)
    {
        if (Cached?.GetValue(patch) is MethodInfo cached) return cached;
        if (ModuleId?.GetValue(patch) is not string value || !Guid.TryParse(value, out var id) ||
            Token?.GetValue(patch) is not int token || token == 0) return null;
        _modules ??= Loaded();
        return _modules.TryGetValue(id, out var module) ? module.ResolveMethod(token) as MethodInfo : null;
    }

    private static Dictionary<Guid, Module> Loaded()
    {
        var modules = new Dictionary<Guid, Module>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) continue;
            foreach (var module in assembly.GetLoadedModules())
                modules.TryAdd(module.ModuleVersionId, module);
        }
        return modules;
    }
}
