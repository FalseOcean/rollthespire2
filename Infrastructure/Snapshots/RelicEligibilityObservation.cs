using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Observe the actual virtual slot, without probing an unknown rule on a real run.
// Through 0.111 IsAllowed itself is virtual. Later builds call IsAllowedInternal.
internal static class RelicEligibilityObservation
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type[] Run = [typeof(IRunState)];
    private static readonly string Method = typeof(RelicModel).GetMethod("IsAllowedInternal", Instance, Run) != null
        ? "IsAllowedInternal" : "IsAllowed";

    private static readonly MethodInfo? Outer = typeof(RelicModel).GetMethod("IsAllowed", Instance, Run);

    private static bool Patched(MethodInfo? method) =>
        method == null || Harmony.GetPatchInfo(method)?.Owners.Count > 0;

    internal static bool InheritsDefault(Type type)
    {
        var rule = type.GetMethod(Method, Instance, Run);
        return rule?.DeclaringType == typeof(RelicModel) && !Patched(rule) && (rule == Outer || !Patched(Outer));
    }

    internal static bool KnownRunRule(Type type)
    {
        if (type.Assembly != typeof(RelicModel).Assembly) return InheritsDefault(type);
        var rule = type.GetMethod(Method, Instance, Run);
        return !Patched(rule) && (Method == "IsAllowed" || !Patched(Outer));
    }

    internal static bool? ShopFlag(RelicModel model)
    {
        var type = model.GetType();
        var getter = type.GetMethod("get_IsAllowedInShops", Instance, Type.EmptyTypes);
        if (getter?.DeclaringType?.Assembly != typeof(RelicModel).Assembly || Patched(getter))
            return null;
        return model.IsAllowedInShops;
    }

    internal static bool? AtFloor(ModelKey key, bool allowedByModeAndFloor, bool shop)
    {
        if (!allowedByModeAndFloor) return false;
        var model = ModelDb.GetByIdOrNull<RelicModel>(new(key.Category, key.Entry));
        if (model == null) return null;
        bool? run = KnownRunRule(model.GetType()) ? true : null;
        return shop ? run & ShopFlag(model) : run;
    }
}
