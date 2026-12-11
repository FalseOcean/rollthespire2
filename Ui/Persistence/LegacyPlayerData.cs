using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Persistence;

internal static class LegacyPlayerData
{
    private const string Done = "migration/v1-complete.json";
    private const string OutputsDone = "migration/v1-outputs.json";
    private const string Plan = "migration/v1-plan.json";
    private const string Snapshot = "migration/legacy/";
    private sealed record ImportPlan(bool MergeHistory);
    private sealed class Receipt
    {
        public int Copied { get; set; }
        public int Identical { get; set; }
        public List<string> PreservedBoth { get; } = [];
        public int HistoriesImported { get; set; }
    }

    internal static void Import(string legacy, string target, AccountFileStore store)
    {
        if (store.Exists(Done) && store.Exists(OutputsDone) || !ExistsDirectory(legacy)) return;
        string scope = Path.GetRelativePath(Path.GetDirectoryName(legacy)!, target).Replace('\\', '/');
        string identity = Hash(scope);
        string storeKey = OperatingSystem.IsWindows() ? legacy.ToUpperInvariant() : legacy;
        using var mutex = new Mutex(false, "RT2.LegacyImport." + Hash(storeKey));
        try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            string claim = Path.Combine(legacy, "account-import-v1.txt");
            if (File.Exists(claim))
            {
                RejectLink(claim);
                if (File.ReadAllText(claim) != identity) return;
            }
            else
            {
                if (!new[] { "state", "feedback", "logs" }.Any(part => ExistsDirectory(Path.Combine(legacy, part)))) return;
                AtomicFile.WriteAllBytes(claim, Encoding.UTF8.GetBytes(identity));
            }

            if (!store.Exists(Done))
            {
                // Acquire the pre-upgrade writer lock before taking a snapshot.
                // Publish the index after its packs and complete the import last.
                new SearchHistoryFiles(Path.Combine(legacy, "state"), new()).WithLock(() => ImportState(legacy, target, store));
            }
            if (!store.Exists(OutputsDone))
            {
                // A locked diagnostic export cannot prevent restoring a valid search.
                try
                {
                    var receipt = new Receipt();
                    foreach (string part in new[] { "feedback", "logs" })
                        foreach (string path in SourceFiles(Path.Combine(legacy, part)))
                            CopyFile(legacy, Relative(legacy, path), store, receipt);
                    WriteVerified(store, OutputsDone, JsonSerializer.SerializeToUtf8Bytes(receipt));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { RuntimeLog.TryBackgroundWarning("legacyDiagnosticsImportDeferred=true;exception=" + error); }
            }
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static void ImportState(string legacy, string target, AccountFileStore store)
    {
        string[] names = SourceFiles(Path.Combine(legacy, "state")).Select(path => Relative(legacy, path))
            .OrderBy(name => name == "state/search_workspace.json" ? 1 : 0).ThenBy(name => name, StringComparer.Ordinal).ToArray();
        bool Differs(string name) => store.Exists(name) && !store.Read(name).AsSpan().SequenceEqual(ReadLegacy(legacy, name));
        var plan = store.Exists(Plan) ? JsonSerializer.Deserialize<ImportPlan>(store.Read(Plan)) ?? throw new InvalidDataException(Plan)
            : new ImportPlan(store.Exists("state/search_workspace.json") && names.Any(n => IsLedger(n) && Differs(n)));
        WriteVerified(store, Plan, JsonSerializer.SerializeToUtf8Bytes(plan));
        var receipt = new Receipt();
        foreach (string name in names)
        {
            if (plan.MergeHistory && IsLedger(name))
                WriteVerified(store, Snapshot + name, ReadLegacy(legacy, name));
            else if (name == "state/" + MapRouteNotebook.FileName)
                MapRouteNotebook.WithWriteLock(() => CopyFile(legacy, name, store, receipt));
            else
                CopyFile(legacy, name, store, receipt);
        }
        if (plan.MergeHistory)
            receipt.HistoriesImported = SearchWorkspace.ImportHistoricalRecords(Path.Combine(target, "migration", "legacy", "state"),
                Path.Combine(target, "state"));
        WriteVerified(store, Done, JsonSerializer.SerializeToUtf8Bytes(receipt));
    }

    private static void CopyFile(string legacy, string name, AccountFileStore store, Receipt receipt)
    {
        byte[] bytes = ReadLegacy(legacy, name);
        string destination = name;
        // Keep older exported ZIPs directly visible inside the ShowFolder root.
        if (name.StartsWith("feedback/", StringComparison.Ordinal) && name.Length > 72 && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            destination = "feedback/RT2-" + Hash(name)[..32] + ".zip";
        if (!store.Exists(destination))
        {
            WriteVerified(store, destination, bytes);
            receipt.Copied++;
        }
        else if (store.Read(destination).AsSpan().SequenceEqual(bytes)) receipt.Identical++;
        else
        {
            WriteVerified(store, Snapshot + name, bytes);
            receipt.PreservedBoth.Add(name);
            if (name == "state/" + MapRouteNotebook.FileName)
            {
                byte[]? merged;
                try { merged = MapRouteNotebook.MergeMissingRoutes(store.Read(destination), bytes); }
                catch (JsonException error)
                {
                    RuntimeLog.TryBackgroundWarning("legacyMapRoutesArchived=true;unreadableNotebook=" + error);
                    return;
                }
                if (merged is not null) WriteVerified(store, destination, merged);
            }
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
    private static byte[] ReadLegacy(string root, string name)
    {
        using var input = new FileStream(Path.Combine(root, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        return bytes;
    }
    private static bool IsLedger(string name) => name is "state/search_workspace.json" or "state/search_cursor.json" or
        "state/search_run_update.json" || name.StartsWith("state/search_records/", StringComparison.Ordinal);

    private static void WriteVerified(AccountFileStore store, string name, byte[] bytes)
    {
        if (store.Exists(name) && store.Read(name).AsSpan().SequenceEqual(bytes)) return;
        store.Write(name, bytes);
        if (!store.Read(name).AsSpan().SequenceEqual(bytes)) throw new IOException("Account import verification failed: " + name);
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        if (!ExistsDirectory(directory)) yield break;
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (Path.GetFileName(entry).StartsWith(".rt2.tmp-", StringComparison.Ordinal)) continue;
            var attributes = RejectLink(entry);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                foreach (string path in SourceFiles(entry)) yield return path;
            }
            else yield return entry;
        }
    }

    private static bool ExistsDirectory(string path)
    {
        try { return (RejectLink(path) & FileAttributes.Directory) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }
    private static FileAttributes RejectLink(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Legacy data contains a linked path: " + path);
        return attributes;
    }
}
