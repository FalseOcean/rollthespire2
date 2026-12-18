using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal static class WorldRoomPatchObservation
{
    // Harmony keeps a target after its last patch has been removed. Only
    // inspect relevant targets here, not the entire installed patch catalog.
    internal static HashSet<MethodBase> ActiveTargets()
    {
        var targets = Harmony.GetAllPatchedMethods().ToHashSet();
        targets.RemoveWhere(method =>
            (method.DeclaringType == typeof(MegaCrit.Sts2.Core.Map.StandardActMap) ||
             typeof(ActModel).IsAssignableFrom(method.DeclaringType)) &&
            !Active(Harmony.GetPatchInfo(method)));
        return targets;
    }

    internal static bool Active(Patches? info) => info is not null &&
        (info.Prefixes.Count != 0 || info.InnerPrefixes.Count != 0 ||
         info.Postfixes.Count != 0 || info.InnerPostfixes.Count != 0 ||
         info.Transpilers.Count != 0 || info.Finalizers.Count != 0);

    // This projection consumes the already composed ActsByIndex catalog.
    // Entry/exit control or a rewritten selector can skip, replace or
    // conditionally recover the original selection. The group count then
    // cannot stand in for the number of shared Ancient splits.
    internal static bool SelectorControlled(IReadOnlySet<MethodBase> targets)
    {
        foreach (var target in targets)
        {
            if (target.DeclaringType != typeof(ActModel) || target.Name != nameof(ActModel.GetRandomList)) continue;
            if (Harmony.GetPatchInfo(target) is not { } info) continue;
            if (info.Prefixes.Count != 0 || info.InnerPrefixes.Count != 0 ||
                info.Transpilers.Count != 0 || info.Finalizers.Count != 0)
                return true;
        }
        return false;
    }

    // Resolve the actual implementation of this member. An external subtype
    // can inherit a game method. Never dispatch an unknown virtual override.
    internal static bool Trusted(MemberInfo? member, IReadOnlySet<MethodBase> targets)
    {
        MethodInfo? method = member is PropertyInfo prop ? prop.GetMethod : member as MethodInfo;
        return method?.DeclaringType?.Assembly == typeof(ActModel).Assembly &&
            !targets.Contains(method) && !targets.Contains(method.GetBaseDefinition());
    }

    // A pure literal contains no calls, fields, dispatch or input reads.
    // Accept only the entire C# return-constant body (Release or Debug).
    // Even a constant body is not evidence for an intercepted method.
    internal static bool? Literal(MethodInfo? method, IReadOnlySet<MethodBase> targets)
    {
        if (method is null || method.ReturnType != typeof(bool) || method.IsAbstract ||
            targets.Contains(method) || targets.Contains(method.GetBaseDefinition())) return null;
        try
        {
            var body = method.GetMethodBody();
            if (body is null || body.ExceptionHandlingClauses.Count != 0) return null;
            return body.GetILAsByteArray() switch
            {
                [0x16, 0x2a] or [0x00, 0x16, 0x0a, 0x2b, 0x00, 0x06, 0x2a] => false,
                [0x17, 0x2a] or [0x00, 0x17, 0x0a, 0x2b, 0x00, 0x06, 0x2a] => true,
                _ => null
            };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            RecordFailure(e, "ActSelectionConstant." + method.Name);
            return null;
        }
    }

    internal static bool Intercepts(Type owner, IReadOnlySet<MethodBase> patched, params string[] names) =>
        patched.Any(method => method.DeclaringType?.IsAssignableFrom(owner) == true &&
            names.Contains(method.Name, StringComparer.Ordinal));

    internal static bool MapRuleIntercepted(Type act, IReadOnlySet<MethodBase> patched) =>
        Intercepts(act, patched, "CreateMap", "GetNumberOfRooms", "get_BaseNumberOfRooms", "GetMapPointTypes") ||
        patched.Any(m => m.DeclaringType == typeof(MegaCrit.Sts2.Core.Map.StandardActMap) &&
            m.Name is ".ctor" or "CreateFor");

    internal static ActBossDiscovery ReadBossOrder(object model, IReadOnlySet<ModelKey>? seen, IReadOnlySet<MethodBase> patched, ThingsWorldObservation? things = null)
    {
        // Do not invoke an external act's getter, or an intercepted getter,
        // merely to predict a run. An empty official list is an exact answer.
        if (seen is null || model is not ActModel act || act.GetType().Assembly != typeof(ActModel).Assembly && things?.IsAct(act.GetType()) != true ||
            act.GetType().GetProperty(nameof(ActModel.BossDiscoveryOrder))?.GetMethod is not { } read ||
            patched.Contains(read) || Intercepts(act.GetType(), patched, nameof(ActModel.ApplyDiscoveryOrderModifications)))
            return new(null, null);
        try
        {
            var order = act.BossDiscoveryOrder.Select(e => new ModelKey(e.Id.Category, e.Id.Entry)).ToArray();
            return new(Array.AsReadOnly(order), ActBossDiscovery.FirstUnseen(order, seen));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RecordFailure(ex, "BossDiscoveryOrder." + act.GetType().Name);
            return new(null, null);
        }
    }

    private const string EventFilter = "STS2RitsuLib.Unlocks.Patches.GeneratedRoomEventUnlockFilterPatch";
    private const string UnlockRegistry = "STS2RitsuLib.Unlocks.ModUnlockRegistry";
    private const BindingFlags StaticFields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    // Native filtering occurs after the RNG shuffle. Evaluate only registered event
    // IDs against the supplied run unlock state. The audited predicate only performs
    // locked registry lookups and reads the serialized revealed epoch IDs.
    internal static IReadOnlyList<ModelKey>? CaptureLockedEvents(IReadOnlySet<MethodBase> patched, UnlockState? unlock,
        IReadOnlySet<ModelKey> eventCandidates)
    {
        try
        {
            var methods = new LoadedPatchMethods();
            var hooks = patched.Where(m => m.DeclaringType == typeof(ActModel) && m.Name == "GenerateRooms")
                .SelectMany(m => Harmony.GetPatchInfo(m)?.Postfixes.AsEnumerable() ?? []).Select(methods.Find).ToArray();
            var method = hooks.FirstOrDefault(m => m != null && RitsuLibObservation.IsAuditedRuntime(m.Module) &&
                m.DeclaringType?.FullName == EventFilter && m.Name == "Postfix");
            if (method == null) return hooks.Any(m => m == null) ? null : [];
            var type = method.Module.Assembly.GetType(UnlockRegistry);
            if (type?.GetField("<IsFrozen>k__BackingField", StaticFields)?.GetValue(null) is not true ||
                type.GetField("SyncRoot", StaticFields)?.GetValue(null) is not System.Threading.Lock sync ||
                type.GetField("RequiredEpochsByModelId", StaticFields)?.GetValue(null) is not Dictionary<ModelId,string> rules)
                return null;
            lock (sync)
            {
                var ids = rules.Keys.Where(id => eventCandidates.Contains(new ModelKey(id.Category, id.Entry))).ToArray();
                if (ids.Length == 0) return [];
                var check = type.GetMethod("IsUnlocked", BindingFlags.Static | BindingFlags.NonPublic);
                if (check == null || unlock == null) return null;
                var locked = new List<ModelKey>();
                foreach (var id in ids)
                {
                    var model = ModelDb.GetByIdOrNull<EventModel>(id);
                    // An event supplied by an external pool can be absent from the
                    // canonical catalog. Its type matters for mod-owned epoch overrides.
                    if (model == null || check.Invoke(null, [model, unlock]) is not bool allowed) return null;
                    if (!allowed) locked.Add(new(id.Category, id.Entry));
                }
                return locked.OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray();
            }
        }
        catch (Exception ex)
        {
            RecordFailure(ex, UnlockRegistry + ".IsUnlocked");
            return null;
        }
    }

    private static void RecordFailure(Exception error, string stage) =>
        RuntimeIssueLedger.Current.Record(error, "WorldRoomPatchObservationFailed",
            nameof(WorldRoomPatchObservation), stage, "issues.capture_failed");
}
