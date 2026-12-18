using MapPointTypeCounts = MegaCrit.Sts2.Core.Map.MapPointTypeCounts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Ui.InRunMap;

namespace RolltheSpire2.Infrastructure.Snapshots;

// The nine-column map has horizontal edges and two independent exits. Use it
// for display only. Never feed this graph to the single-terminal route solver.
internal static class ThingsJourneyMap
{
    private const string Owner = "RolltheSpire2.ThingsJourneyPreview";
    [ThreadStatic] private static Rng? _preview;
    [ThreadStatic] private static int _elites;

    // Things reads the active run's ascension during construction. Only the
    // RNG allocated below can select our detached map's elite count. Keep
    // Things' own draws for rests and unknowns at their original stream offset.
    private static void Counts(Rng __0, MapPointTypeCounts __result)
    {
        if (_preview == null || !ReferenceEquals(_preview, __0)) return;
        typeof(MapPointTypeCounts).GetProperty(nameof(MapPointTypeCounts.NumOfElites))!.SetValue(__result, _elites);
        _preview = null;
    }

    internal static MapPrediction Preview(string seed, ModelKey key, ActModel model, int ascension, bool multiplayer)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var type = model.GetType();
        if (type.Module.ModuleVersionId != ThingsWorldObservation.Implementation || type.FullName != "STS2_Things.Acts.ThingsJourney")
            throw new NotSupportedException("Unknown Journey generator");
        var ctor = type.Assembly.GetType("STS2_Things.Map.Journey.ThingsJourneyActMap", true)!
            .GetConstructor([typeof(Rng), typeof(ActModel), typeof(bool), typeof(bool), typeof(MapPointTypeCounts)])!;
        var counts = type.GetMethod(nameof(ActModel.GetMapPointTypes), [typeof(Rng)])!;
        var patches = Harmony.GetPatchInfo(counts);
        if (patches?.Owners.Any(id => id != Owner) == true || Harmony.GetPatchInfo(ctor) is { } hooks && WorldRoomPatchObservation.Active(hooks))
            throw new NotSupportedException("Modified Journey generator");
        if (patches?.Owners.Contains(Owner) != true)
            new Harmony(Owner).Patch(counts, postfix: new HarmonyMethod(typeof(ThingsJourneyMap), nameof(Counts)));

        var rng = new Rng(new RunRngSet(seed).Seed, "act_3_map");
        _elites = ascension >= 1 ? 10 : 6;
        _preview = rng;
        try
        {
            var map = (ActMap)ctor.Invoke([rng, model, multiplayer, false, null]);
            if (_preview != null) throw new InvalidOperationException("Journey map counts were not observed");
            return InRunMapSnapshot.Freeze(map, seed, key, 2);
        }
        finally { _preview = null; }
    }
}
