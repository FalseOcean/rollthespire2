using RolltheSpire2.Infrastructure.Persistence;
using System.Reflection;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MapCoord = MegaCrit.Sts2.Core.Map.MapCoord;
using MegaCrit.Sts2.Core.Runs;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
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
internal sealed record SavedAnalysisDrawing(string Variant, MapPosition[] Coordinates, string? Shape, bool FromRun);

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

    // The game can draw a horizontal link or keep a link to a removed room.
    // Neither is a legal edge for the forward-only route solver.
    internal bool HasForwardEdgesOnly()
    {
        var positions = Points.Select(p => p.Position).ToHashSet();
        return Points.All(p => p.Children.All(c => c.Row > p.Position.Row && positions.Contains(c)));
    }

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

    // Read optional edit history independently so malformed fragments never hide saved coordinates.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement NativeDrawnFragments { get; set; }

    internal PredictorMapSavedFragment[]? ReadNativeDrawingFragments(int act)
    {
        if (NativeDrawnFragments.ValueKind != JsonValueKind.Object ||
            !NativeDrawnFragments.TryGetProperty(ActKey(act), out var fragments)) return null;
        try { return fragments.Deserialize<PredictorMapSavedFragment[]>(); }
        catch (JsonException) { return null; }
    }

    internal void StoreNativeDrawing(int act, PredictorMapRouteDraft draft)
    {
        if (draft.Selected.IsEmpty) { ClearNativeDrawing(act); return; }
        NativeDrawn[act] = draft.Selected.ToArray();
        var fragments = ReadFragmentEntries();
        fragments[ActKey(act)] = JsonSerializer.SerializeToElement(draft.CaptureFragments());
        NativeDrawnFragments = JsonSerializer.SerializeToElement(fragments);
    }

    internal void ClearNativeDrawing(int act)
    {
        NativeDrawn.Remove(act);
        var fragments = ReadFragmentEntries();
        fragments.Remove(ActKey(act));
        NativeDrawnFragments = fragments.Count == 0 ? default : JsonSerializer.SerializeToElement(fragments);
    }

    private Dictionary<string, JsonElement> ReadFragmentEntries()
    {
        var entries = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (NativeDrawnFragments.ValueKind == JsonValueKind.Object)
            foreach (var entry in NativeDrawnFragments.EnumerateObject()) entries[entry.Name] = entry.Value;
        return entries;
    }

    private static string ActKey(int act) => act.ToString(CultureInfo.InvariantCulture);

    internal static string MapShape(MapPrediction map)
    {
        // Keep the historical on-disk fingerprint, also used by the analysis planner.
        var ordered = map.Points.OrderBy(p => p.Position.Row).ThenBy(p => p.Position.Column).Select(p =>
            new { p.Position, p.Type, Children = p.Children.OrderBy(c => c.Row).ThenBy(c => c.Column) });
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered)));
    }
}

internal sealed class MapRouteNotebook(string path)
{
    internal const string FileName = "map-routes.json";
    internal static MapRouteNotebook Local() => new(Path.Combine(PlayerDataFiles.StateDirectory(OS.GetUserDataDir()), FileName));
    private List<RouteBook> Load() => PlayerDataFiles.Exists(path)
        ? JsonSerializer.Deserialize<List<RouteBook>>(PlayerDataFiles.ReadAllBytes(path)) ?? [] : [];

    private static RouteBook? FindPreviewSource(List<RouteBook> books, RouteBookKey key)
    {
        var previewKey = key with { Room = "" };
        return books.FirstOrDefault(book => book.Key == previewKey) ??
            books.FirstOrDefault(book => (book.Key with { Room = "" }) == previewKey);
    }

    private static bool Portable(string variant) => !variant.EndsWith("/played", StringComparison.Ordinal);

    private static RouteBook Find(List<RouteBook> books, RouteBookKey key)
    {
        if (books.FirstOrDefault(b => b.Key == key) is { } existing) return existing;
        if (FindPreviewSource(books, key) is not { } source) return new(key);
        // A different view inherits only portable analysis drawings.
        return new(key)
        {
            Spoils = source.Spoils,
            Drawn = source.Drawn.Where(pair => Portable(pair.Key)).ToDictionary(),
            MapShapes = source.MapShapes.Where(pair => Portable(pair.Key)).ToDictionary()
        };
    }

    internal RouteBook Read(RouteBookKey key)
    {
        try { return Find(Load(), key); }
        catch (Exception ex) { RuntimeLog.WarnException("mapRoutesReadFailed", ex); return new(key); }
    }

    internal SavedAnalysisDrawing[] ReadAnalysisDrawings(RouteBookKey run, int act)
    {
        try
        {
            var books = Load();
            var current = books.FirstOrDefault(book => book.Key == run);
            var preview = FindPreviewSource(books, run);
            // A new solo run inherits its preview book. Multiplayer can keep
            // the detached preview and the actual room in two notebook slots.
            var drawings = new List<SavedAnalysisDrawing>();
            void Add(RouteBook? book, bool fromRun, string key, string variant)
            {
                if (book?.Drawn.GetValueOrDefault(key) is { Length: > 0 } coords)
                    drawings.Add(new(variant, coords, book.MapShapes.GetValueOrDefault(key), fromRun));
            }
            void AddPreview(RouteBook? book, bool fromRun)
            {
                string key = act.ToString(CultureInfo.InvariantCulture);
                Add(book, fromRun, key, "standard");
                Add(book, fromRun, key + "/hunter", "hunter");
                if (act != 2) return;
                Add(book, fromRun, key + "/spoils", "spoils");
                Add(book, fromRun, key + "/spoils/hunter", "spoils_hunter");
            }
            Add(current, true, FormattableString.Invariant($"{act}/played"), "played");
            AddPreview(current, true);
            if (!ReferenceEquals(current, preview) && (current is null || run.Players > 1)) AddPreview(preview, false);
            return drawings.ToArray();
        }
        catch (Exception ex) { RuntimeLog.WarnException("mapRoutesReadFailed", ex); return []; }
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
                bool solo = key.Players == 1;
                // Same-seed solo menu edits share the matching run's slot.
                // The callback edits a detached view, and only its portable
                // fields go back to the saved run.
                if (solo && key.Room == "" &&
                    books.FirstOrDefault(b => b.Key.Room is { Length: > 0 } && (b.Key with { Room = "" }) == key) is { } live)
                {
                    books.Remove(live);
                    book = live with
                    {
                        Spoils = book.Spoils,
                        Drawn = ReplacePreviewEntries(live.Drawn, book.Drawn),
                        MapShapes = ReplacePreviewEntries(live.MapShapes, book.MapShapes)
                    };
                }
                books.Insert(0, book);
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

    private static Dictionary<string, T> ReplacePreviewEntries<T>(Dictionary<string, T> live, Dictionary<string, T> preview) =>
        live.Where(pair => !Portable(pair.Key)).Concat(preview.Where(pair => Portable(pair.Key))).ToDictionary();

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
