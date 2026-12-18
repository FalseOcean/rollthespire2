using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.Prediction.Maps;

internal readonly record struct MapPosition(int Column, int Row);
internal sealed record MapPredictionPoint(MapPosition Position, MapPointType Type, bool CanBeModified,
    IReadOnlyList<MapPosition> Children);
internal sealed record MapPrediction(string Seed, ModelKey Act, int ActIndex, int Columns,
    IReadOnlyList<MapPredictionPoint> Points, int RngCalls)
{
    public string ObservationLayer => "StandardActMap/pre-hook";

    // RunManager.GenerateMap changes only the first point after constructing
    // the graph. Starting rooms never participate in a route condition.
    internal MapPrediction WithStartingRoom(bool startedWithNeow) => startedWithNeow || ActIndex != 0 ? this :
        this with { Points = Points.Select(p => p.Position.Row == 0 && p.Type == MapPointType.Ancient
            ? p with { Type = MapPointType.Monster } : p).ToArray() };
}

/// <summary>On-demand standard map domain. No live RunState, Search or UI dependencies.</summary>
internal static class Beta111MapPredictor
{
    internal static MapPrediction Predict(string seed, RuntimeProfileId profile, ModelKey act,
        int actIndex, int ascension, int players, bool secondBoss, CancellationToken token,
        RngSemanticProfileId rngSemantics = RngSemanticProfileId.Modern110)
    {
        if (profile != RuntimeProfileId.Beta111 || players < 1)
            throw new NotSupportedException("Map preview requires Beta111 standard maps and a valid party size.");
        if (ascension is < 0 or > 10) throw new ArgumentOutOfRangeException(nameof(ascension));
        var kind = StandardMapLayout.Kind(act, actIndex + 1) ??
            throw new NotSupportedException("Unsupported standard Act: " + act);
        var context = new ActContext(kind, actIndex, IsMultiplayer: players > 1, HasSwarmingElites: ascension >= 1,
            HasSecondBoss: secondBoss, RngSemantics: rngSemantics);
        var generated = Beta111StandardMapGenerator.GenerateStandardMap(seed, context, token);
        MapPosition Position(MapNode n) => new(n.FinalCol, n.FinalRow);
        var nodes = generated.AllNodes().Select(n => new MapPredictionPoint(Position(n), n.PointType, n.CanBeModified,
            Array.AsReadOnly(n.Children.Select(Position).ToArray()))).ToArray();
        return new(generated.Seed, act, actIndex, 7, Array.AsReadOnly(nodes), generated.MapRngCalls);
    }
}
