using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Persistence;

internal sealed record SearchRecordRun(string BatchId, string QueryFingerprint, WorkbenchSearchDraft? ResultDraft,
    SeedLibraryContext? ResultContext, SearchFeedbackAttempt? Feedback, SearchCursorDocument Cursor);
internal sealed record SearchHistoryFile(QueryHistoryEntry History, SearchRecordRun? Run);

// Each history owns its request data and seed receipts. Only its small state file is replaced
// on a hit. Identical values keep their file even across attempts or differing seed witnesses.
internal sealed class SearchHistoryFiles(string stateDirectory, JsonSerializerOptions json)
{
    private sealed record Receipt(string HistoryId, SeedQueryAssociation? Association, string Key, string[] Objects);
    private readonly ConditionalWeakTable<PersistedSearchResult, Receipt> _receipts = new();
    // A commit groups its new values into immutable files. Thousands of small synchronous
    // writes during legacy import would otherwise stall the first player search.
    private readonly Dictionary<string, Dictionary<string, string>> _locations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTime Stamp, long Length, string Hash)> _observed = new(StringComparer.Ordinal);
    private readonly string _lockName = "RT2.SearchRecords." + Hash(Encoding.UTF8.GetBytes(
        OperatingSystem.IsWindows() ? Path.GetFullPath(stateDirectory).ToUpperInvariant() : Path.GetFullPath(stateDirectory)));
    internal T WithLock<T>(Func<T> action)
    {
        using var gate = new Mutex(false, _lockName);
        try { gate.WaitOne(); } catch (AbandonedMutexException) { /* The previous index still selects the committed slots. */ }
        try { return action(); } finally { gate.ReleaseMutex(); }
    }
    internal void WithLock(Action action) => WithLock(() => { action(); return true; });
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal void Observe(string path, byte[] bytes) => _observed[path] =
        (PlayerDataFiles.IsAccountFile(path) ? default : File.GetLastWriteTimeUtc(path), bytes.LongLength, Hash(bytes));
    internal void Forget(string path) => _observed.Remove(path);
    // A second process can open the same directory before this one publishes. Check the
    // original version under the writer lock before overwriting it or retiring its files.
    internal void VerifyCurrent(string path)
    {
        if (PlayerDataFiles.IsAccountFile(path))
        {
            bool observed = _observed.TryGetValue(path, out var opened);
            if (!PlayerDataFiles.Exists(path))
            {
                if (!observed) return;
            }
            else if (observed && Hash(PlayerDataFiles.ReadAllBytes(path)) == opened.Hash) return;
            throw new IOException("Search record changed in another session: " + path);
        }
        var file = new FileInfo(path);
        if (_observed.TryGetValue(path, out var old))
        {
            if (file.Exists && file.Length == old.Length)
            {
                if (file.LastWriteTimeUtc == old.Stamp) return;
                if (Hash(PlayerDataFiles.ReadAllBytes(path)) == old.Hash)
                {
                    _observed[path] = (file.LastWriteTimeUtc, old.Length, old.Hash);
                    return;
                }
            }
        }
        else if (!file.Exists) return;
        throw new IOException("Search record changed in another session: " + path);
    }
    internal string Folder(string id) => Path.Combine(stateDirectory, "search_records", Hash(Encoding.UTF8.GetBytes(id)));
    internal string StateFile(string id, int slot) => Path.Combine(Folder(id), slot switch
        { 0 => "record-0.json", 1 => "record-1.json", _ => throw new InvalidDataException("InvalidSearchRecordSlot") });

    private static bool SharedField(string name) => name is "Unlocks" or "SoloLobbyUnlocks" or "Query" or "Conditions" or
        "Draft" or "ResultDraft" or "Context" or "ResultContext" or "SupportScope" or "QueryFingerprint" or
        "SemanticFingerprint" or "EnvironmentSignature";

    internal void Save(QueryHistoryEntry history, SearchRecordRun? run, int slot)
    {
        string folder = Folder(history.Id);
        var root = JsonSerializer.SerializeToNode(new SearchHistoryFile(history.WithoutResults(), run), json)!.AsObject();
        var objects = new HashSet<string>(StringComparer.Ordinal);
        var locations = _locations.TryGetValue(history.Id, out var existing)
            ? new Dictionary<string, string>(existing, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        var added = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        HashSet<string>? receiptObjects = null;
        JsonObject Store(JsonNode node)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(node, json);
            string key = Hash(bytes);
            receiptObjects?.Add(key);
            if (objects.Add(key) && !locations.ContainsKey(key)) added.Add(key, bytes);
            return new JsonObject { ["$searchValue"] = key };
        }
        void PublishValues()
        {
            if (added.Count == 0) return;
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var (key, value) in added)
                {
                    writer.WritePropertyName(key);
                    writer.WriteRawValue(value, skipInputValidation: true);
                }
                writer.WriteEndObject();
            }
            byte[] bytes = stream.ToArray();
            string pack = Hash(bytes);
            PlayerDataFiles.WriteAllBytes(Path.Combine(folder, pack + ".json"), bytes);
            foreach (string key in added.Keys) locations.Add(key, pack);
            added.Clear();
        }
        void Pack(JsonNode? node)
        {
            if (node is JsonArray array)
            {
                foreach (var item in array) Pack(item);
            }
            else if (node is JsonObject obj)
            {
                foreach (var (name, value) in obj.ToArray())
                {
                    if (value is null) continue;
                    Pack(value);
                    if (SharedField(name)) obj[name] = Store(value);
                }
            }
        }
        Pack(root);
        PublishValues();
        var rows = root["History"]!["Results"]!.AsArray();
        foreach (var result in history.Results)
        {
            if (_receipts.TryGetValue(result, out var receipt) && receipt.HistoryId == history.Id &&
                ReferenceEquals(receipt.Association, result.SourceAssociation) && receipt.Objects.All(locations.ContainsKey))
            {
                rows.Add(new JsonObject { ["$searchValue"] = receipt.Key });
                objects.UnionWith(receipt.Objects);
                continue;
            }
            var row = JsonSerializer.SerializeToNode(result, json)!;
            receiptObjects = new(StringComparer.Ordinal);
            Pack(row);
            var reference = Store(row);
            rows.Add(reference);
            _receipts.AddOrUpdate(result, new(history.Id, result.SourceAssociation, reference["$searchValue"]!.GetValue<string>(), [.. receiptObjects]));
            receiptObjects = null;
        }
        PublishValues();
        var packs = objects.Select(key => locations[key]).ToHashSet(StringComparer.Ordinal);
        root["Objects"] = JsonSerializer.SerializeToNode(packs, json);
        byte[] state = JsonSerializer.SerializeToUtf8Bytes(root, json);
        string path = StateFile(history.Id, slot);
        PlayerDataFiles.WriteAllBytes(path, state);
        Observe(path, state);
        _locations[history.Id] = locations.Where(entry => packs.Contains(entry.Value)).ToDictionary(StringComparer.Ordinal);
    }

    internal SearchHistoryFile Read(string id, int slot)
    {
        string folder = Folder(id);
        string path = StateFile(id, slot);
        byte[] state = PlayerDataFiles.ReadAllBytes(path);
        Observe(path, state);
        var root = JsonNode.Parse(state)!.AsObject();
        var locations = new Dictionary<string, string>(StringComparer.Ordinal);
        var packed = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var item in root["Objects"]!.AsArray())
        {
            string pack = item!.GetValue<string>();
            if (pack.Length != 64 || !pack.All(char.IsAsciiHexDigit)) throw new InvalidDataException("InvalidSearchValueFile");
            byte[] bytes = PlayerDataFiles.ReadAllBytes(Path.Combine(folder, pack + ".json"));
            if (Hash(bytes) != pack) throw new InvalidDataException("DamagedSearchValue");
            foreach (var (key, value) in JsonNode.Parse(bytes)!.AsObject())
            {
                locations.Add(key, pack);
                packed.Add(key, value!);
            }
        }
        root.Remove("Objects");
        var cache = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var reading = new HashSet<string>(StringComparer.Ordinal);
        JsonNode Expand(JsonNode node, bool referenceField = false, bool resultRows = false)
        {
            if (node is JsonObject obj)
            {
                if (referenceField && obj.Count == 1 && obj["$searchValue"] is { } reference)
                {
                    string key = reference.GetValue<string>();
                    if (key.Length != 64 || !key.All(char.IsAsciiHexDigit) || !reading.Add(key))
                        throw new InvalidDataException("InvalidSearchValueReference");
                    if (!cache.TryGetValue(key, out var value))
                    {
                        cache[key] = value = Expand(packed[key]);
                    }
                    reading.Remove(key);
                    return value.DeepClone();
                }
                foreach (var (name, child) in obj.ToArray())
                {
                    if (child is null) continue;
                    var expanded = Expand(child, SharedField(name), name == "Results" && ReferenceEquals(obj, root["History"]));
                    if (!ReferenceEquals(child, expanded)) obj[name] = expanded;
                }
            }
            else if (node is JsonArray array)
                for (int i = 0; i < array.Count; i++)
                {
                    if (array[i] is not { } child) continue;
                    var expanded = Expand(child, resultRows);
                    if (!ReferenceEquals(child, expanded)) array[i] = expanded;
                }
            return node;
        }
        var file = Expand(root).Deserialize<SearchHistoryFile>(json) ?? throw new InvalidDataException("UnreadableSearchRecord");
        if (file.History?.Id != id) throw new InvalidDataException("SearchRecordIdentityMismatch");
        _locations[id] = locations;
        return file;
    }

    // Called under the same store lock as readers, only after the new state or index committed.
    internal void RetireUnused(string id, int? slot)
    {
        try
        {
            string folder = Folder(id);
            if (!PlayerDataFiles.DirectoryExists(folder)) return;
            var keep = new HashSet<string>(StringComparer.Ordinal);
            if (slot is { } selected)
            {
                string path = StateFile(id, selected);
                using var state = JsonDocument.Parse(PlayerDataFiles.ReadAllBytes(path));
                foreach (var key in state.RootElement.GetProperty("Objects").EnumerateArray()) keep.Add(key.GetString() + ".json");
                keep.Add(Path.GetFileName(path));
            }
            foreach (string path in PlayerDataFiles.GetFiles(folder, "*.json"))
            {
                string name = Path.GetFileName(path);
                if (!keep.Contains(name) && (name is "record-0.json" or "record-1.json" ||
                    name.Length == 69 && name[..64].All(char.IsAsciiHexDigit))) PlayerDataFiles.Delete(path);
            }
            if (slot is null)
            {
                _locations.Remove(id);
                PlayerDataFiles.RemoveEmptyDirectory(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { RuntimeLog.TryBackgroundWarning("searchRecordCleanupDeferred=true;exception=" + ex); }
    }
}
