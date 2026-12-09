namespace RolltheSpire2.Infrastructure.Persistence;

internal static class AtomicFile
{
    // Pin the version that was opened, while allowing another RT2 writer to
    // atomically install the next one on Windows.
    internal static byte[] ReadAllBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // Readers only open the destination. Each writer stages its complete payload
    // beside that file, even when two game processes share a data directory.
    internal static void WriteAllBytes(string path, byte[] payload, bool flushToDisk = true)
    {
        string destination = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, ".rt2.tmp-" + Guid.NewGuid().ToString("N"));
        var options = flushToDisk ? FileOptions.WriteThrough : FileOptions.None;
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, options);
        try
        {
            using (stream)
            {
                stream.Write(payload);
                if (flushToDisk) stream.Flush(flushToDisk: true);
            }
            File.Move(temp, destination, overwrite: true);
        }
        catch
        {
            // Only this writer's staging file is ours. Preserve the write failure.
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
