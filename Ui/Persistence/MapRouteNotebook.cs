using RolltheSpire2.Infrastructure.Persistence;
using System.Reflection;
using System.Text.Json;
using MapCoord = MegaCrit.Sts2.Core.Map.MapCoord;
using MegaCrit.Sts2.Core.Runs;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Bootstrap;
using RoomType = MegaCrit.Sts2.Core.Rooms.RoomType;

namespace RolltheSpire2.Ui.Persistence;

internal sealed record RouteBookKey(string Seed, int Ascension, int Players, string Room)
{
    private static readonly FieldInfo? StartTime = typeof(RunManager).GetField("_startTime", BindingFlags.Instance | BindingFlags.NonPublic);
    internal static RouteBookKey ForRun(IRunState run)
    {
        var started = StartTime?.GetValue(RunManager.Instance);
        var members = string.Join(",", run.Players.Select(p => $"{p.NetId}/{p.Character.Id.Entry}"));
        return new(run.Rng.StringSeed, run.AscensionLevel, run.Players.Count, $"{started}:{members}");
    }
}

internal sealed record SeenRoom(MapPosition Position, RoomType Type);
internal sealed record SeenAct(string Act, int Columns, IReadOnlyList<MapPredictionPoint> Points,
    MapPosition[] Walked, SeenRoom[] Rooms)
{
    private static readonly Func<IRunState, IReadOnlyList<MapCoord>>? InterfaceVisited =
        typeof(IRunState).GetProperty(nameof(RunState.VisitedMapCoords))?.GetMethod?
            .CreateDelegate<Func<IRunState, IReadOnlyList<MapCoord>>>();

    internal static IReadOnlyList<MapCoord> VisitedCoords(IRunState run) => run is RunState native
        ? native.VisitedMapCoords
        : InterfaceVisited?.Invoke(run) ?? throw new NotSupportedException("VisitedMapCoordsUnavailable");

    internal MapPrediction Map(string seed, int act) => new(seed,
        ModelKey.TryParseExact(Act, out var key) ? key : default, act - 1, Columns, Points, 0);

    internal static SeenAct Capture(IRunState run)
    {
        var map = InRunMapSnapshot.Actual(run);
        var visited = VisitedCoords(run).Select(InRunMapSnapshot.Position).ToArray();
        var history = run.MapPointHistory.ElementAtOrDefault(run.CurrentActIndex);
        var rooms = new List<SeenRoom>();
        if (history is not null)
        {
            // Debug travel or a replaced map can truncate the coordinates independently of history.
            var pairs = history.Count == visited.Length ? history.Zip(visited) :
                history.TakeLast(1).Zip(visited.TakeLast(1));
            foreach (var (entry, coord) in pairs)
                if (entry.MapPointType == MegaCrit.Sts2.Core.Map.MapPointType.Unknown && entry.Rooms.FirstOrDefault() is { } room)
                    rooms.Add(new(coord, room.RoomType));
        }
        return new(map.Act.Serialized, map.Columns, map.Points, visited, rooms.ToArray());
    }
}

internal sealed record RouteBook(RouteBookKey Key)
{
    public bool? Spoils { get; set; }
    public Dictionary<int, SeenAct> Seen { get; init; } = [];
    public Dictionary<string, MapPosition[]> Drawn { get; init; } = [];
    public Dictionary<string, string> MapShapes { get; init; } = [];
    public Dictionary<int, MapPosition[]> NativeDrawn { get; init; } = [];
}

internal sealed class MapRouteNotebook(string path)
{
    internal const string FileName = "map-routes.json";
    internal static MapRouteNotebook Local() => new(Path.Combine(PlayerDataFiles.StateDirectory(OS.GetUserDataDir()), FileName));
    private List<RouteBook> Load() => PlayerDataFiles.Exists(path)
        ? JsonSerializer.Deserialize<List<RouteBook>>(PlayerDataFiles.ReadAllBytes(path)) ?? [] : [];

    private static RouteBook Find(List<RouteBook> books, RouteBookKey key)
    {
        if (books.FirstOrDefault(b => b.Key == key) is { } existing) return existing;
        if (key.Room.Length > 0 && books.FirstOrDefault(b => b.Key == (key with { Room = "" })) is { } preview)
            return new(key) { Spoils = preview.Spoils, Drawn = new(preview.Drawn), MapShapes = new(preview.MapShapes) };
        return new(key);
    }

    internal RouteBook Read(RouteBookKey key)
    {
        try { return Find(Load(), key); }
        catch (Exception ex) { RuntimeLog.WarnException("mapRoutesReadFailed", ex); return new(key); }
    }

    internal bool Edit(RouteBookKey key, Action<RouteBook> change)
    {
        try
        {
            WithWriteLock(() =>
            {
                var books = Load();
                var book = Find(books, key);
                books.Remove(book);
                change(book);
                books.Insert(0, book);
                bool solo = key.Players == 1;
                foreach (var expired in books.Where(b => (b.Key.Players == 1) == solo).Skip(solo ? 1 : 3).ToArray())
                    books.Remove(expired);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(books);
                if (!PlayerDataFiles.Exists(path) || !PlayerDataFiles.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                    PlayerDataFiles.WriteAllBytes(path, bytes);
            });
            return true;
        }
        catch (Exception ex) { RuntimeLog.WarnException($"mapRoutesSaveFailed;seed={key.Seed}", ex); return false; }
    }

    internal static void WithWriteLock(Action update)
    {
        // Game processes and the account importer share this read-modify-write lock.
        using var mutex = new System.Threading.Mutex(false, "RolltheSpire2.MapRouteNotebook");
        try { if (!mutex.WaitOne(1000)) throw new IOException("Map route notebook is busy"); }
        catch (AbandonedMutexException) { }
        try { update(); } finally { mutex.ReleaseMutex(); }
    }

    internal static byte[]? MergeMissingRoutes(byte[] current, byte[] legacy)
    {
        // Preserve the full document of each run, including fields from newer versions.
        JsonElement[] Read(byte[] bytes) => JsonSerializer.Deserialize<JsonElement[]>(bytes)
            ?? throw new JsonException("Missing route notebook.");
        static RouteBookKey Key(JsonElement entry) =>
            entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(nameof(RouteBook.Key), out var key)
                && key.Deserialize<RouteBookKey>() is { } id ? id : throw new JsonException("Missing route identity.");

        var target = Read(current);
        var keys = target.Select(Key).ToHashSet();
        var additional = Read(legacy).Where(entry => keys.Add(Key(entry))).ToArray();
        return additional.Length == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(target.Concat(additional));
    }
}
