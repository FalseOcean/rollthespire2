using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using MapType = RolltheSpire2.Core.Prediction.Maps.MapPointType;

namespace RolltheSpire2.Ui.InRunMap;

// Freeze graph values only. No native MapPoint, ActMap or RNG reference escapes
// into the draft, and no game hooks execute during capture or future projection.
internal static class InRunMapSnapshot
{
    internal static MapPrediction Actual(IRunState run) =>
        Freeze(run.Map, run.Rng.StringSeed, Key(run.Act.Id), run.CurrentActIndex);

    internal static MapPrediction Freeze(ActMap map, string seed, ModelKey key, int index)
    {
        var points = map.GetAllMapPoints().Append(map.StartingMapPoint).Append(map.BossMapPoint);
        if (map.SecondBossMapPoint is { } second) points = points.Append(second);
        return new(seed, key, index, map.GetColumnCount(),
            Array.AsReadOnly(points.DistinctBy(p => p.coord).Select(p => new MapPredictionPoint(Position(p.coord),
                (MapType)(int)p.PointType, p.CanBeModified,
                Array.AsReadOnly(p.Children.Select(c => Position(c.coord)).ToArray()))).ToArray()), 0);
    }

    internal static MapPrediction Projected(IRunState run, int actIndex, RngSemanticProfileId semantics)
    {
        var act = run.Acts[actIndex];
        bool golden = run.Players.SelectMany(p => p.Relics).OfType<GoldenCompass>()
            .Any(r => !r.IsMelted && r.GoldenPathAct == actIndex);
        bool spoils = run.Players.SelectMany(p => p.Deck.Cards).OfType<SpoilsMap>()
            .Any(c => c.SpoilsActIndex == actIndex);
        bool bigGame = run.Modifiers.Any(m => m is BigGameHunter);
        var map = PredictorMapProjection.Generate(run.Rng.StringSeed, Key(act.Id), actIndex,
            run.AscensionLevel, run.Players.Count, act.HasSecondBoss, golden, spoils, bigGame, CancellationToken.None, semantics);
        // Without Neow, the native first map starts in a Monster room.
        return actIndex == 0 && !run.ExtraFields.StartedWithNeow
            ? map with { Points = map.Points.Select(p => p.Type == MapType.Ancient ? p with { Type = MapType.Monster } : p).ToArray() }
            : map;
    }

    internal static PredictorMapTravelAllowance Travel(IRunState run)
    {
        var left = run.Players.SelectMany(p => p.Relics).OfType<WingedBoots>()
            .Where(r => !r.IsMelted).Select(r => Math.Clamp(3 - r.TimesUsed, 0, 3)).DefaultIfEmpty(-1).Max();
        return new(Math.Max(0, left), run.Modifiers.Any(m => m is Flight), WingedBootsExhausted: left == 0);
    }
    internal static MapPosition Position(MapCoord coord) => new(coord.col, coord.row);
    private static ModelKey Key(MegaCrit.Sts2.Core.Models.ModelId id) => new(id.Category, id.Entry);
    internal static bool SameMap(MapPrediction a, MapPrediction b) => a.Act == b.Act && a.ActIndex == b.ActIndex &&
        a.Columns == b.Columns && a.Points.Count == b.Points.Count && a.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column)
            .Zip(b.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column))
            .All(pair => pair.First.Position == pair.Second.Position && pair.First.Type == pair.Second.Type &&
                pair.First.Children.SequenceEqual(pair.Second.Children));
}
