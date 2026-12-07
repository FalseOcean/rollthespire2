using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Persistence;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal sealed record FeedbackInputRead(string Status, string? CorrelationId, string? Json, string? Reason = null);
internal sealed record FeedbackInputAttachment(string Entry, string? ExpectedId, Func<FeedbackInputRead> Read);

// One atomic, replaceable file per evidence source. The feedback button retains the
// exact task it observed if another request starts while its ZIP is being written.
internal sealed class FeedbackInputFile(string directory, string source)
{
    private sealed record Pending(string Id, Task<FeedbackInputRead> Encoding);
    private static readonly ConcurrentDictionary<string, long> LatestWrite = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object WriteGate = new();
    private readonly string _path = Path.Combine(directory, "feedback-inputs", source + ".json");
    private Pending? _latest;

    internal void Record(string id, Func<byte[]> encode)
    {
        long generation = LatestWrite.AddOrUpdate(_path, 1, (_, previous) => previous + 1);
        var pending = Task.Run(() =>
        {
            byte[] bytes;
            FeedbackInputRead result;
            try
            {
                bytes = encode();
                result = Decode(bytes, id);
            }
            catch (Exception ex)
            {
                Report(ex, "Encode", id);
                bytes = JsonSerializer.SerializeToUtf8Bytes(new { SchemaVersion = 1, Source = source,
                    CorrelationId = id, Status = "capture-failed", Reason = ex.ToString() });
                result = Decode(bytes, id);
            }
            try
            {
                if (LatestWrite[_path] == generation)
                    lock (WriteGate)
                        if (LatestWrite[_path] == generation) AtomicFile.WriteAllBytes(_path, bytes);
            }
            catch (Exception ex)
            {
                Report(ex, "Persist", id);
                result = result with { Reason = "InputArchiveWriteFailed: " + ex };
            }
            return result;
        });
        Volatile.Write(ref _latest, new(id, pending));
    }

    internal FeedbackInputAttachment ForExport(string? expectedId)
    {
        var pending = Volatile.Read(ref _latest);
        string entry = "prediction-inputs/" + source + ".json";
        if (pending is not null && (expectedId is null || expectedId == pending.Id))
            return new(entry, expectedId, () => pending.Encoding.GetAwaiter().GetResult());
        // Pin the file before returning to the UI. A new search can replace this
        // path while the ZIP worker is reading the previous observation.
        try
        {
            var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var read = Task.Run(() =>
            {
                using (file)
                using (var buffer = new MemoryStream())
                {
                    try { file.CopyTo(buffer); return Decode(buffer.ToArray(), expectedId); }
                    catch (Exception ex) { return FailedRead(ex, expectedId); }
                }
            });
            return new(entry, expectedId, () => read.GetAwaiter().GetResult());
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

    private static FeedbackInputRead Decode(byte[] bytes, string? expected)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        string id = root.GetProperty("CorrelationId").GetString() ?? throw new InvalidDataException("MissingObservationId");
        if (expected is not null && expected != id)
            return new("not-observed", expected, null, "ArchivedObservationIdDoesNotMatch");
        string status = root.GetProperty("Status").GetString() ?? throw new InvalidDataException("MissingObservationStatus");
        return new(status, id, Encoding.UTF8.GetString(bytes),
            root.TryGetProperty("Reason", out var reason) ? reason.GetString() : null);
    }

    private static void Report(Exception ex, string stage, string id) =>
        RuntimeIssueLedger.Current.Record(ex, "FeedbackInputArchiveFailed", nameof(FeedbackInputFile), stage,
            "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning, correlationId: id);
}
