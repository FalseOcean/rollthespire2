using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Persistence;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal sealed record FeedbackInputRead(string Status, string? CorrelationId, string? Json, string? Reason = null);
internal sealed record FeedbackInputAttachment(string Entry, string? ExpectedId, Func<FeedbackInputRead> Read)
{
    // A pinned latest file is still *not* a claim that it belongs to the
    // current request. Its verified id lets history avoid copying it twice.
    internal string? PinnedId { get; init; } = ExpectedId;
}

// Keep a bounded set of immutable, request-addressed inputs. The common path
// neither parses a second JSON tree nor retains a UTF-16 copy. Only an export
// decodes them. A rapid sequence of edits cannot start N concurrent encoders.
internal sealed class FeedbackInputFile(string directory, string source)
{
    private const int QueueLimit = 3;
    private const long ArchiveLimit = 32L * 1024 * 1024; // per source, compressed
    private const int ReadLimit = 128 * 1024 * 1024;
    private sealed record Encoded(byte[]? Compressed, string? Issue = null);
    private sealed class Pending(string id, long generation)
    {
        internal readonly string Id = id;
        internal readonly long Generation = generation;
        internal readonly TaskCompletionSource<Encoded> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Keep;
    }
    private static readonly ConcurrentDictionary<string, long> LatestWrite = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object WriteGate = new();
    private readonly string _legacy = Path.Combine(directory, "feedback-inputs", source + ".json");
    private readonly string _pointer = Path.Combine(directory, "feedback-inputs", source + ".latest");
    private readonly string _archive = Path.Combine(directory, "feedback-inputs", source);
    private readonly List<(Pending Work, Func<byte[]> Encode)> _queue = [];
    private Pending? _active, _latest;
    private string PathFor(string id) => Path.Combine(_archive, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))) + ".br");

    private void CheckArchive()
    {
        FeedbackRetention.CheckLocal(Path.GetDirectoryName(_archive)!);
        FeedbackRetention.CheckLocal(_archive);
    }

    internal void Record(string id, Func<byte[]> encode)
    {
        var pending = new Pending(id, LatestWrite.AddOrUpdate(_pointer, 1, (_, previous) => previous + 1));
        lock (_queue)
        {
            _latest = pending;
            if (_queue.Count >= QueueLimit)
            {
                int drop = _queue.FindIndex(item => !item.Work.Keep);
                if (drop >= 0)
                {
                    _queue[drop].Work.Completion.SetResult(new(null, "SupersededBeforeEncoding"));
                    _queue.RemoveAt(drop);
                }
                else if (_queue.Count >= QueueLimit * 2)
                {
                    pending.Completion.SetResult(new(null, "InputQueueFull"));
                    return;
                }
            }
            _queue.Add((pending, encode));
            if (_active is null && _queue.Count == 1) _ = Task.Run(Drain);
        }
    }

    internal void Preserve(string? id)
    {
        lock (_queue)
            if (id is not null && Find(id) is { } work) work.Keep = true;
    }

    private Pending? Find(string? id) => id is null || id == _latest?.Id ? _latest :
        _active?.Id == id ? _active : _queue.FirstOrDefault(item => item.Work.Id == id).Work;

    private void Drain()
    {
        while (true)
        {
            (Pending Work, Func<byte[]> Encode) item;
            lock (_queue)
            {
                if (_queue.Count == 0) { _active = null; return; }
                item = _queue[0];
                _queue.RemoveAt(0);
                _active = item.Work;
            }
            try { item.Work.Completion.TrySetResult(Store(item.Work, item.Encode)); }
            catch (Exception error)
            {
                item.Work.Completion.TrySetResult(new(null, error.ToString()));
                Report(error, "Archive", item.Work.Id);
            }
        }
    }

    private Encoded Store(Pending work, Func<byte[]> encode)
    {
        byte[] raw;
        try { raw = encode(); }
        catch (Exception ex)
        {
            Report(ex, "Encode", work.Id);
            raw = JsonSerializer.SerializeToUtf8Bytes(new { SchemaVersion = 1, Source = source,
                CorrelationId = work.Id, Status = "capture-failed", Reason = ex.ToString() });
        }
        using var buffer = new MemoryStream();
        using (var writer = new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true)) writer.Write(raw);
        byte[] packed = buffer.ToArray();
        try
        {
            // The diagnostic cache does not need a disk barrier on every edit.
            CheckArchive();
            string path = PathFor(work.Id);
            AtomicFile.WriteAllBytes(path, packed, flushToDisk: false);
            lock (WriteGate)
            {
                if (LatestWrite[_pointer] == work.Generation)
                    AtomicFile.WriteAllBytes(_pointer, Encoding.UTF8.GetBytes(work.Id), flushToDisk: false);
            }
            FeedbackRetention.Trim(_archive, "*.br", path, ArchiveLimit, 128,
                name => name.Length == 67 && name.AsSpan(0, 64).IndexOfAnyExcept("0123456789ABCDEF") < 0);
        }
        catch (Exception ex)
        {
            Report(ex, "Persist", work.Id);
            return new(packed, "InputArchiveWriteFailed: " + ex);
        }
        return new(packed);
    }

    private string? LatestId()
    {
        if (!File.Exists(_pointer)) return null;
        FeedbackRetention.CheckLocal(_pointer);
        using var stream = new FileStream(_pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is < 1 or > 4096) throw new InvalidDataException("InvalidInputReferenceLength");
        var id = new byte[stream.Length];
        stream.ReadExactly(id);
        return Encoding.UTF8.GetString(id);
    }

    // Prior files are opened on the ZIP worker, one at a time. In particular
    // don't allocate eight decompressed copies while compressing the first.
    internal FeedbackInputRead ReadPrior(string id) => ForExport(id, inline: true).Read();

    internal FeedbackInputAttachment ForExport(string? expectedId, bool inline = false)
    {
        string entry = "prediction-inputs/" + source + ".json";
        lock (_queue)
        {
            if (Find(expectedId) is { } work)
            {
                work.Keep = true;
                return new(entry, expectedId, () =>
                {
                    try
                    {
                        var value = work.Completion.Task.GetAwaiter().GetResult();
                        if (value.Compressed is null) return new("capture-failed", work.Id, null, value.Issue);
                        using var bytes = new MemoryStream(value.Compressed, writable: false);
                        var result = DecodePacked(bytes, work.Id);
                        return value.Issue is null ? result : result with { Reason = value.Issue };
                    }
                    catch (Exception ex) { return FailedRead(ex, work.Id); }
                }) { PinnedId = work.Id };
            }
        }
        try
        {
            CheckArchive();
            string? id = expectedId ?? LatestId();
            string? path = id is null ? null : PathFor(id);
            bool archived = path is not null && File.Exists(path);
            // Pre-1.7.0 inputs are still useful, subject to the same ID check.
            string selected = archived ? path! : _legacy;
            FeedbackRetention.CheckLocal(selected);
            if (expectedId is null && File.Exists(selected) && File.GetLastWriteTimeUtc(selected) < DateTime.UtcNow.AddDays(-14))
                return new(entry, null, () => new("not-observed", null, null, "PreviousObservationExpired"));
            var file = new FileStream(selected, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            FeedbackInputRead Read()
            {
                using (file)
                {
                    try { return archived ? DecodePacked(file, id!) : Decode(file, id); }
                    catch (Exception ex) { return FailedRead(ex, id); }
                }
            }
            if (inline) return new(entry, expectedId, Read);
            var read = Task.Run(Read);
            return new(entry, expectedId, () => read.GetAwaiter().GetResult()) { PinnedId = id };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        { return new(entry, expectedId, () => new("not-observed", expectedId, null, "NoArchivedObservation")); }
        catch (Exception ex)
        {
            var failure = FailedRead(ex, expectedId);
            return new(entry, expectedId, () => failure);
        }
    }

    private static FeedbackInputRead FailedRead(Exception ex, string? id)
    {
        Report(ex, "Read", id ?? "");
        return new("capture-failed", id, null, ex.ToString());
    }

    private static FeedbackInputRead DecodePacked(Stream bytes, string expected)
    {
        using var reader = new BrotliStream(bytes, CompressionMode.Decompress);
        return Decode(reader, expected);
    }

    private static FeedbackInputRead Decode(Stream data, string? expected)
    {
        using var buffer = new MemoryStream();
        var block = new byte[64 * 1024];
        int length;
        while ((length = data.Read(block)) > 0)
        {
            if (buffer.Length + length > ReadLimit) throw new InvalidDataException("InputReadLimitExceeded");
            buffer.Write(block, 0, length);
        }
        var bytes = buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length));
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        string id = root.GetProperty("CorrelationId").GetString() ?? throw new InvalidDataException("MissingObservationId");
        if (expected is not null && expected != id)
            return new("not-observed", expected, null, "ArchivedObservationIdDoesNotMatch");
        string status = root.GetProperty("Status").GetString() ?? throw new InvalidDataException("MissingObservationStatus");
        return new(status, id, Encoding.UTF8.GetString(bytes.Span),
            root.TryGetProperty("Reason", out var reason) ? reason.GetString() : null);
    }

    private static void Report(Exception ex, string stage, string id) =>
        RuntimeIssueLedger.Current.Record(ex, "FeedbackInputArchiveFailed", nameof(FeedbackInputFile), stage,
            "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning, correlationId: id);
}

// Only diagnostic files in the caller's own account and format are eligible.
// This never touches manually exported bundles, workspaces or game saves.
internal static class FeedbackRetention
{
    internal static void CheckLocal(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("DiagnosticLinkNotAllowed");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    internal static void Trim(string directory, string pattern, string keep, long bytes, int count, Func<string, bool> owned)
    {
        CheckLocal(directory);
        var expiry = DateTime.UtcNow.AddDays(-14);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles(pattern)
                     .Where(file => owned(file.Name) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                     .OrderByDescending(file => file.FullName == keep).ThenByDescending(file => file.LastWriteTimeUtc))
        {
            if (count-- > 0 && (bytes -= file.Length) >= 0 && file.LastWriteTimeUtc >= expiry || file.FullName == keep) continue;
            try { file.Delete(); } catch (IOException) { /* A concurrent reader can pin an older file. */ }
        }
    }
}
