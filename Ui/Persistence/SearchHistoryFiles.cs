using System.Buffers;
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
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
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
        "SemanticFingerprint" or "EnvironmentSignature" or "SearchSubmission";

    internal void Save(QueryHistoryEntry history, SearchRecordRun? run, int slot)
    {
        string folder = Folder(history.Id);
        var objects = new HashSet<string>(StringComparer.Ordinal);
        var locations = _locations.TryGetValue(history.Id, out var existing)
            ? new Dictionary<string, string>(existing, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        var added = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        HashSet<string>? receiptObjects = null;
        string Store(ReadOnlySpan<byte> bytes)
        {
            // The DateTimeOffset converter can emit a literal '+' where the
            // original JsonNode pass escaped it. Preserve existing content keys.
            if (bytes.Contains((byte)'+'))
                bytes = JsonSerializer.SerializeToUtf8Bytes(JsonSerializer.Deserialize<JsonElement>(bytes), json);
            string key = Hash(bytes);
            receiptObjects?.Add(key);
            if (objects.Add(key) && !locations.ContainsKey(key)) added.Add(key, bytes.ToArray());
            return key;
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
        // The serializer already produced validated UTF-8. Preserve every byte
        // outside shared fields and pack each field's children before its parent.
        ReadOnlyMemory<byte> Pack(ReadOnlyMemory<byte> source, bool submissionPacked = false)
        {
            var reader = new Utf8JsonReader(source.Span);
            ArrayBufferWriter<byte>? output = null;
            int copied = 0;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || !SharedField(reader.GetString()!)) continue;
                if (submissionPacked && reader.ValueTextEquals("SearchSubmission"u8)) continue;
                if (!reader.Read()) throw new InvalidDataException("IncompleteSearchField");
                if (reader.TokenType == JsonTokenType.Null) continue;
                int start = checked((int)reader.TokenStartIndex);
                reader.Skip();
                int end = checked((int)reader.BytesConsumed);
                string key = Store(Pack(source[start..end]).Span);
                output ??= new ArrayBufferWriter<byte>();
                output.Write(source.Span[copied..start]);
                output.Write("{\"$searchValue\":\""u8);
                output.Advance(Encoding.ASCII.GetBytes(key, output.GetSpan(key.Length)));
                output.Write("\"}"u8);
                copied = end;
            }
            if (output is null) return source;
            output.Write(source.Span[copied..]);
            return output.WrittenMemory;
        }

        var document = JsonSerializer.SerializeToUtf8Bytes(new SearchHistoryFile(history.WithoutResults(), run), json);
        var root = JsonNode.Parse(Pack(document).Span)!.AsObject();
        PublishValues();
        var rows = root["History"]!["Results"]!.AsArray();
        var submissions = new Dictionary<JsonElement, (JsonElement Reference, string[] Objects)>();
        foreach (var result in history.Results)
        {
            if (_receipts.TryGetValue(result, out var receipt) && receipt.HistoryId == history.Id &&
                ReferenceEquals(receipt.Association, result.SourceAssociation) && receipt.Objects.All(locations.ContainsKey))
            {
                rows.Add(new JsonObject { ["$searchValue"] = receipt.Key });
                objects.UnionWith(receipt.Objects);
                continue;
            }
            receiptObjects = new(StringComparer.Ordinal);
            // One immutable request can be much larger than the result itself.
            // Pack it once per batch in this commit, retaining the complete
            // dependency set on *each* row even if the first row is removed.
            var stored = result;
            if (result.Delivery is { SearchSubmission: { ValueKind: JsonValueKind.Object } request } delivery)
            {
                if (!submissions.TryGetValue(request, out var submission))
                {
                    string id = Store(Pack(JsonSerializer.SerializeToUtf8Bytes(request, json)).Span);
                    var reference = JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["$searchValue"] = id });
                    submissions.Add(request, submission = (reference, [.. receiptObjects]));
                }
                else receiptObjects.UnionWith(submission.Objects);
                stored = result.WithoutDelivery();
                stored.Delivery = delivery with { SearchSubmission = submission.Reference };
            }
            string key = Store(Pack(JsonSerializer.SerializeToUtf8Bytes(stored, json), !ReferenceEquals(stored, result)).Span);
            rows.Add(new JsonObject { ["$searchValue"] = key });
            _receipts.AddOrUpdate(result, new(history.Id, result.SourceAssociation, key, [.. receiptObjects]));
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
        using var document = JsonDocument.Parse(state);
        var root = document.RootElement;
        var locations = new Dictionary<string, string>(StringComparer.Ordinal);
        var packed = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in root.GetProperty("Objects").EnumerateArray())
        {
            string pack = item.GetString() ?? throw new InvalidDataException("InvalidSearchValueFile");
            if (pack.Length != 64 || !pack.All(char.IsAsciiHexDigit)) throw new InvalidDataException("InvalidSearchValueFile");
            byte[] bytes = PlayerDataFiles.ReadAllBytes(Path.Combine(folder, pack + ".json"));
            if (Hash(bytes) != pack) throw new InvalidDataException("DamagedSearchValue");
            foreach (var entry in JsonSerializer.Deserialize<JsonElement>(bytes).EnumerateObject())
            {
                string key = entry.Name;
                locations.Add(key, pack);
                packed.Add(key, entry.Value);
            }
        }
        // Mutable editor values still get independent instances per row.
        // The immutable delivery request can be shared by the entire batch.
        var cache = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        var submissions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var reading = new HashSet<string>(StringComparer.Ordinal);
        var names = new Stack<HashSet<string>>();
        JsonElement history = root.GetProperty("History");
        ReadOnlyMemory<byte> Encode(JsonElement node)
        {
            var bytes = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(bytes);
            Expand(writer, node);
            writer.Flush();
            return bytes.WrittenMemory;
        }

        void Expand(Utf8JsonWriter writer, JsonElement node, bool referenceField = false, bool resultRows = false,
            bool submission = false)
        {
            if (node.ValueKind == JsonValueKind.Object)
            {
                if (referenceField && node.TryGetProperty("$searchValue"u8, out var reference) &&
                    reference.ValueKind != JsonValueKind.Null && node.EnumerateObject().Count() == 1)
                {
                    string key = reference.GetString() ?? throw new InvalidDataException("InvalidSearchValueReference");
                    if (key.Length != 64 || !key.All(char.IsAsciiHexDigit) || !reading.Add(key))
                        throw new InvalidDataException("InvalidSearchValueReference");
                    if (!cache.TryGetValue(key, out var value))
                    {
                        var source = packed[key];
                        if (source.ValueKind == JsonValueKind.Null) throw new InvalidDataException("InvalidSearchValueReference");
                        cache[key] = value = Encode(source);
                    }
                    reading.Remove(key);
                    if (submission)
                    {
                        if (!submissions.ContainsKey(key))
                            submissions.Add(key, JsonSerializer.Deserialize<JsonElement>(value.Span));
                        writer.WriteStringValue(key);
                        return;
                    }
                    writer.WriteRawValue(value.Span, skipInputValidation: true);
                    return;
                }
                // Preserve the previous JsonObject reader's duplicate-name rejection.
                if (!names.TryPop(out var seen)) seen = new(StringComparer.Ordinal);
                writer.WriteStartObject();
                foreach (var property in node.EnumerateObject())
                {
                    string name = property.Name;
                    if (!seen.Add(name)) throw new InvalidDataException("DuplicateSearchProperty");
                    if (name == "Objects" && node.Equals(root)) continue;
                    writer.WritePropertyName(name);
                    Expand(writer, property.Value, SharedField(name), name == "Results" && node.Equals(history),
                        name == nameof(SearchRowReceipt.SearchSubmission) && node.TryGetProperty("RowId"u8, out _));
                }
                writer.WriteEndObject();
                seen.Clear();
                names.Push(seen);
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray();
                foreach (var child in node.EnumerateArray()) Expand(writer, child, resultRows);
                writer.WriteEndArray();
            }
            else node.WriteTo(writer);
        }

        var file = JsonSerializer.Deserialize<SearchHistoryFile>(Encode(root).Span, json) ??
            throw new InvalidDataException("UnreadableSearchRecord");
        if (file.History?.Id != id) throw new InvalidDataException("SearchRecordIdentityMismatch");
        if (submissions.Count > 0)
        {
            void Bind(PersistedSearchResult? row)
            {
                if (row?.Delivery is { SearchSubmission: { ValueKind: JsonValueKind.String } token } delivery &&
                    submissions.TryGetValue(token.GetString()!, out var request))
                    row.Delivery = delivery with { SearchSubmission = request };
            }
            foreach (var row in file.History.Results) Bind(row);
            foreach (var pending in file.History.ManualValidationCandidates) Bind(pending.Original);
        }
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
