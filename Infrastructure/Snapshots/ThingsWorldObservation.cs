using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Only the audited 3.3.2 v115 implementation, never its loader or an arbitrary
// class with the same name. All reads happen during native observation.
internal sealed class ThingsWorldObservation
{
    internal static readonly Guid Implementation = new("d47e38dd-070f-4b72-9dab-14c0573d2139");
    private readonly Assembly _assembly;
    private ThingsWorldObservation(Assembly assembly) => _assembly = assembly;
    internal static ThingsWorldObservation? Capture(HashSet<MethodBase> targets)
    {
        var methods = new LoadedPatchMethods();
        ThingsWorldObservation? found = null;
        foreach (var target in targets.ToArray())
        {
            if (!typeof(ActModel).IsAssignableFrom(target.DeclaringType)) continue;
            string? expected = target.Name switch
            {
                "CreateMap" => "STS2_Things.Map.Journey.JourneyActCreateMapPatch",
                "get_AllEvents" => $"STS2_Things.Hooks.{target.DeclaringType!.Name}AllEventsPatch",
                "get_BossDiscoveryOrder" => $"STS2_Things.Hooks.{target.DeclaringType!.Name}BossDiscoveryPatch",
                "GetRandomList" => "STS2_Things.Hooks.DepthsGuaranteedActPatch",
                _ => null
            };
            if (expected == null || Harmony.GetPatchInfo(target) is not { } info) continue;
            var hooks = info.Prefixes.Concat(info.Postfixes).Concat(info.InnerPrefixes).Concat(info.InnerPostfixes)
                .Concat(info.Transpilers).Concat(info.Finalizers).Select(methods.Find).ToArray();
            bool Known(MethodInfo? hook) => hook?.Module.ModuleVersionId == Implementation && hook.DeclaringType?.FullName == expected;
            if (hooks.FirstOrDefault(Known) is not { } own) continue;
            found ??= new(own.Module.Assembly);
            // The map prefix continues vanilla for every non-Journey act.
            // The two list postfixes are read through their composed getters.
            if (target.Name != "GetRandomList" && hooks.All(Known)) targets.Remove(target);
        }
        return found;
    }

    internal static bool PartyPotion(Type type) => type.Module.ModuleVersionId == Implementation &&
        type.Name is "ThingsHearthsideBrew" or "ThingsSharedKettle";

    internal bool IsAct(Type type) => type.Module.ModuleVersionId == Implementation &&
        type.FullName is "STS2_Things.Acts.ThingsDepths" or "STS2_Things.Acts.ThingsJourney";

    private T Call<T>(string type, string name, params object[] args) =>
        (T)_assembly.GetType("STS2_Things." + type, true)!.GetMethod(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)!;

    internal static ThingsTrain? ReadTrain(Type type)
    {
        if (type.Module.ModuleVersionId != Implementation || type.FullName != "STS2_Things.Acts.ThingsJourney") return null;
        var source = new ThingsWorldObservation(type.Assembly);
        TrainMember[] Read(string method, string policy) =>
            source.Call<IEnumerable<AbstractModel>>("Acts.ThingsJourney", method)
                .OrderBy(m => m.Id.Entry, StringComparer.Ordinal)
                .Select(m => new TrainMember(new(m.Id.Category, m.Id.Entry), source.Call<double>(policy, "GetWeight", m)))
                .Where(item => item.Weight > 0).ToArray();
        return new(Read("GetEnabledTrainRegularEncounters", "Hooks.EncounterSelectionPolicy"),
            Read("GetEnabledTrainEliteEncounters", "Hooks.EncounterSelectionPolicy"),
            Read("GetEnabledTrainEvents", "Hooks.EventSelectionPolicy"));
    }

    internal bool RailOnly(object encounter) =>
        Call<bool>("Acts.ThingsJourney", "IsTrainExclusiveNonBossEncounter", encounter);
    internal bool StandardWeight(object encounter) =>
        Call<double>("Hooks.EncounterSelectionPolicy", "GetWeight", encounter) == 1;

    internal bool StandardEvents(IReadOnlyList<ModelKey> events)
    {
        foreach (var key in events)
            if (ModelDb.GetByIdOrNull<EventModel>(new(key.Category, key.Entry)) is { } model &&
                Call<double>("Hooks.EventSelectionPolicy", "GetWeight", model) != 1) return false;
        return true;
    }

    internal ModelKey[] RemovedAfterShuffle(IReadOnlyList<Beta109ActGenerationSnapshot> acts, int depth, bool multiplayer, IReadOnlyList<ModelKey>? locked)
    {
        var removed = new HashSet<ModelKey>();
        foreach (var act in acts.Where(a => a.ThingsAct && a.Act == depth))
        {
            var originals = new List<ModelKey>();
            bool keepMod = false;
            foreach (var key in act.OrderedEligibleEvents)
            {
                if (locked?.Contains(key) == true) continue;
                var type = ModelDb.GetByIdOrNull<EventModel>(new(key.Category, key.Entry))?.GetType();
                if (type == null) continue;
                if (type.Assembly == typeof(EventModel).Assembly) originals.Add(key);
                else if (multiplayer || type.Module.ModuleVersionId != Implementation ||
                    type.Name is not ("ThingsBronzeCauldron" or "ThingsSpikedDoor" or "ThingsSilentBanquet" or "ThingsVolunteersBurden"))
                    keepMod = true;
            }
            if (keepMod) removed.UnionWith(originals);
        }
        return removed.OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray();
    }

    internal bool Forced(int act, bool multiplayer) => act switch
    {
        2 => Call<bool>("Config.ThingsModConfig", "IsEnabled", "FeatureGuaranteedDepthsEnabled") ||
            Call<bool>("Hooks.DepthsActPityTracker", "ShouldForceDepthsInActRoll", multiplayer),
        3 => Call<bool>("Config.ThingsModConfig", "IsEnabled", "FeatureGuaranteedJourneyEnabled"),
        _ => false
    };
}
