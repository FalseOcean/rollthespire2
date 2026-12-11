using System.Security.Cryptography;
using System.Text;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Persistence;

namespace RolltheSpire2.Search.FamilyExecution;

// Only immutable driver bytecode crosses search/device lifetimes. Each owner
// still creates and frees its own RIDs. The pipeline UUID includes device and
// driver compatibility. A disk entry also identifies the engine build and source digest.
internal static class FamilyShaderBinaryCache
{
    private const int ProcessEntryLimit = 32;
    // A single set of solo and party filters can use dozens of small modules.
    // Retain more variants across launches without increasing the RAM or byte budget.
    private const int DiskEntryLimit = 512;
    private const long MaximumBytes = 32L * 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, LinkedListNode<Entry>> Entries = [];
    private static readonly LinkedList<Entry> Recent = [];
    private static long _bytes;
    private const int DigestBytes = 32;
    private static readonly Lazy<string> DirectoryPath = new(() =>
        Path.Combine(PlayerDataFiles.DataRoot, "cache", "gpu-modules-v1"));
    private static readonly Lazy<string> EngineBuild = new(() =>
    {
        using var info = Engine.GetVersionInfo();
        return info["string"].AsString() + "/" + info["hash"].AsString();
    });
    internal readonly record struct Key(string Driver, string Device, string PipelineUuid, string SourceHash);
    private sealed record Entry(Key Key, byte[] Binary, long Bytes);

    internal static Key? Identity(RenderingDevice device, string sourceHash)
    {
        if (string.Equals(System.Environment.GetEnvironmentVariable("RT2_SHADER_BINARY_CACHE"), "off", StringComparison.OrdinalIgnoreCase))
            return null;
        string uuid = device.GetDevicePipelineCacheUuid();
        // Without a compatibility identity, keep normal engine creation.
        if (string.IsNullOrWhiteSpace(uuid)) return null;
        return new(RenderingServer.GetCurrentRenderingDriverName(), device.GetDeviceName(), uuid, sourceHash);
    }

    internal static bool TryGet(Key key, bool persistent, out byte[] binary, out string origin)
    {
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out var node))
            {
                Recent.Remove(node);
                Recent.AddLast(node);
                binary = node.Value.Binary;
                origin = "ProcessDriverBinary";
                return true;
            }
        }
        origin = "DiskDriverBinary";
        binary = [];
        if (!persistent) return false;
        try
        {
            string path = DiskPath(key);
            if (!File.Exists(path)) return false;
            using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
            long length = stream.Length - DigestBytes;
            if (length <= 0 || length > MaximumBytes) throw new InvalidDataException("Invalid shader binary length");
            Span<byte> digest = stackalloc byte[DigestBytes];
            stream.ReadExactly(digest);
            byte[] payload = new byte[(int)length];
            stream.ReadExactly(payload);
            if (!digest.SequenceEqual(Checksum(path, payload))) throw new InvalidDataException("Shader binary checksum mismatch");
            binary = payload;
            Remember(key, payload);
            return true;
        }
        catch (Exception ex)
        {
            // Overwriting this entry on a successful recompile repairs partial or stale data.
            Warn("read", ex);
            return false;
        }
    }

    internal static void Add(Key key, byte[] binary, bool persistent)
    {
        if (binary.Length == 0 || binary.LongLength > MaximumBytes) return;
        Remember(key, binary);
        if (!persistent) return;
        string? temporary = null;
        try
        {
            string path = DiskPath(key);
            var directory = Directory.CreateDirectory(DirectoryPath.Value);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = File.Open(temporary, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            {
                stream.Write(Checksum(path, binary));
                stream.Write(binary);
            }
            File.Move(temporary, path, overwrite: true);
            temporary = null;
            // Trim on a successful cold compile only. File replacement and read sharing
            // also allow independent game processes to compile the same module.
            long total = 0;
            int count = 0;
            foreach (var file in directory.EnumerateFiles("*.bin").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                total += file.Length;
                if (++count > DiskEntryLimit || total > MaximumBytes) file.Delete();
            }
            foreach (var file in directory.EnumerateFiles("*.tmp"))
                if (file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)) file.Delete();
        }
        catch (Exception ex) { Warn("write", ex); }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception ex) { Warn("cleanup", ex); }
        }
    }

    private static string DiskPath(Key key)
    {
        string identity = string.Join('\0', EngineBuild.Value, key.Driver, key.Device, key.PipelineUuid, key.SourceHash);
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(DirectoryPath.Value, name + ".bin");
    }

    // Bind the payload to its identity too, so swapped files fail before module creation.
    private static byte[] Checksum(string path, byte[] payload)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Convert.FromHexString(Path.GetFileNameWithoutExtension(path)));
        hash.AppendData(payload);
        return hash.GetHashAndReset();
    }

    internal static void Remove(Key key, bool persistent)
    {
        lock (Gate) RemoveCore(key);
        if (!persistent) return;
        try { File.Delete(DiskPath(key)); } catch (Exception ex) { Warn("remove", ex); }
    }

    private static void Warn(string operation, Exception ex) =>
        RuntimeLog.TryBackgroundWarning($"shaderBinaryDiskCache={operation};exceptionJson={RuntimeLog.SafeJson(ex.ToString())}");

    private static void Remember(Key key, byte[] binary)
    {
        lock (Gate)
        {
            RemoveCore(key);
            while (Entries.Count >= ProcessEntryLimit || _bytes + binary.LongLength > MaximumBytes)
                RemoveCore(Recent.First!.Value.Key);
            Entries.Add(key, Recent.AddLast(new Entry(key, binary, binary.LongLength)));
            _bytes += binary.LongLength;
        }
    }

    private static void RemoveCore(Key key)
    {
        if (!Entries.Remove(key, out var node)) return;
        Recent.Remove(node); _bytes -= node.Value.Bytes;
    }
}
