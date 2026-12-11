using System.Text;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;

internal static class AccountStorageChecks
{
    // Native API refusals are boolean, including an interrupted atomic replace.
    // Real game runs exercise the actual storage provider and workspace readers.
    private sealed class Storage
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        internal int StopAt, Writes;
        public bool WriteBytes(string path, byte[] bytes)
        {
            if (path.Length > 72 || path.Split('/').Any(s => s.Length == 0 || s.StartsWith('.')))
                throw new InvalidOperationException("Invalid native name: " + path);
            if (++Writes == StopAt) return false;
            _files[path] = bytes.ToArray();
            return true;
        }
        public byte[]? ReadBytes(string path) => _files.GetValueOrDefault(path);
        public bool Exists(string path) => _files.ContainsKey(path);
        public bool Delete(string path) { _files.Remove(path); return true; }
        public IReadOnlyList<string> List(string folder) => _files.Keys.Where(path =>
            path.StartsWith(folder + "/", StringComparison.Ordinal)).ToArray();
        public void ShowFolder() { }
    }

    internal static int Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "RT2.AccountStorage." + Guid.NewGuid().ToString("N"));
        string legacy = Path.Combine(root, "RolltheSpire2"), first = Path.Combine(root, "A", "data"), other = Path.Combine(root, "B", "data");
        string folder = "state/search_records/" + new string('a', 64);
        string longName = folder + "/" + new string('1', 64) + ".json";
        string draft = "state/query_workbench.ordinary.json", pref = "state/user_preferences.json";
        string oldZip = "feedback/RT2-feedback-" + new string('7', 66) + ".zip";
        const string routes = "state/" + MapRouteNotebook.FileName;
        var solo = new RouteBookKey("SOLO", 10, 1, "");
        var party = new RouteBookKey("PARTY", 4, 2, "room");
        byte[] currentRoutes = JsonSerializer.SerializeToUtf8Bytes(new[] { new { Key = solo, Note = "current" } });
        string legacyRoutes = JsonSerializer.Serialize(new[] { new { Key = solo, Note = "older" }, new { Key = party, Note = "party route" } });
        int checks = 0;
        void Expect(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); checks++; }
        void Seed(string name, string contents) => AtomicFile.WriteAllBytes(Path.Combine(legacy, name), Encoding.UTF8.GetBytes(contents));
        try
        {
            Seed(draft, "draft"); Seed(pref, "older"); Seed(longName, "pack");
            Seed(routes, legacyRoutes);
            Seed("state/search_workspace.json", "{\"SchemaVersion\":1}");
            Seed("state/search_cursor.json", "{\"NextCursor\":143}");
            Seed(oldZip, "export"); Seed("logs/log.txt", "log"); Seed("cache/gpu.bin", "rebuilt");
            int last = 0;
            // First count the native writes, then interrupt each possible write.
            for (int stop = 0; stop <= last; stop++)
            {
                var native = new Storage(); var account = new AccountFileStore(native);
                account.Write(pref, "newer"u8.ToArray());
                account.Write(routes, currentRoutes);
                native.Writes = 0; native.StopAt = stop;
                try { LegacyPlayerData.Import(legacy, first, account); }
                catch (IOException) when (stop > 0) { }
                if (stop == 0) last = native.Writes;
                native.StopAt = 0;
                LegacyPlayerData.Import(legacy, first, new AccountFileStore(native));
                Expect(account.Exists("migration/v1-complete.json") && account.Exists("migration/v1-outputs.json"), "Incomplete restart.");
                Expect(account.Read(pref).AsSpan().SequenceEqual("newer"u8) && account.Read("migration/legacy/" + pref).AsSpan().SequenceEqual("older"u8), "Preference conflict lost.");
                var books = JsonSerializer.Deserialize<JsonElement[]>(account.Read(routes))!;
                Expect(books.Select(b => b.GetProperty("Note").GetString()).SequenceEqual(["current", "party route"]),
                    "The active route version and the other multiplayer room must both be readable after restart.");
                Expect(Encoding.UTF8.GetString(account.Read("migration/legacy/" + routes)) == legacyRoutes, "Original route notebook was lost.");
                Expect(account.Files(folder).Single() == longName && account.Read(longName).AsSpan().SequenceEqual("pack"u8), "Nested record failed to round trip.");
                Expect(account.Read(draft).AsSpan().SequenceEqual("draft"u8) && account.Read("state/search_cursor.json").AsSpan().SequenceEqual("{\"NextCursor\":143}"u8), "Checkpoint or draft missing.");
                Expect(!account.Exists("cache/gpu.bin") && account.Read(account.Files("feedback").Single()).AsSpan().SequenceEqual("export"u8), "Cache or feedback migration.");
                account.Write(draft, "updated"u8.ToArray());
                int before = native.Writes;
                LegacyPlayerData.Import(legacy, first, account);
                Expect(native.Writes == before && account.Read(draft).AsSpan().SequenceEqual("updated"u8), "Restart overwrote current state.");
                var nextAccount = new AccountFileStore(new Storage());
                LegacyPlayerData.Import(legacy, other, nextAccount);
                Expect(!nextAccount.Exists(pref) && !nextAccount.Exists(longName), "Legacy state crossed accounts.");
                Expect(File.ReadAllText(Path.Combine(legacy, draft)) == "draft" && File.ReadAllText(Path.Combine(legacy, pref)) == "older", "Legacy game bytes changed.");
                account.Delete(longName);
                Expect(!account.Files(folder).Any() && !account.Exists(longName), "Long-name deletion.");
            }
            // A lost power event before the data file is published can leave a
            // name descriptor. Listings expose only fully committed payloads.
            var interrupted = new Storage { StopAt = 2 }; var interruptedStore = new AccountFileStore(interrupted);
            try { interruptedStore.Write(longName, "a"u8.ToArray()); }
            catch (IOException) { }
            Expect(!interruptedStore.Files(folder).Any(), "Uncommitted name appeared as a file.");
            interruptedStore.Write(longName, "b"u8.ToArray());
            Expect(interruptedStore.Files(folder).Single() == longName, "Name descriptor did not recover.");
            Console.WriteLine($"Account storage: {checks} checks, {last} interrupted write positions.");
            return 0;
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
