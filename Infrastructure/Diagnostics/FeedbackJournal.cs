using System.Text.Json;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal sealed record FeedbackHistory(string Json, IReadOnlyList<FeedbackInputAttachment> Inputs,
    string? CorrelatedPlay = null);
internal sealed record FeedbackFocus(string? BatchId, string? RequestId, string? RowId, string? AnalysisAttemptId = null);

// Small, account-local operation records. Flush each event to the OS before
// returning. This survives a killed process, not power loss.
// The game loop, candidate loop and UI text edits never write this journal.
internal sealed class FeedbackJournal(string stateDirectory, JsonSerializerOptions json)
{
    private const int SegmentBytes = 2 * 1024 * 1024;
    private static readonly string Launch = Guid.NewGuid().ToString("N");
    private static long _sequence;
    private readonly string _directory = Path.Combine(stateDirectory, "feedback-history");
    private readonly object _gate = new();
    private string? _segment;
    private FileStream? _linkedPlayFile;
    private int _bytes;
    private bool _reported;
    private sealed record Entry(string LaunchId, long Sequence, DateTimeOffset TimeUtc, string Area, string AttemptId,
        string Step, string? InputId, string? Outcome, string? RowId, JsonElement Data);
    private sealed record Attempt(string LaunchId, string Area, string AttemptId, DateTimeOffset StartedUtc,
        string? InputId, string? RowId, string Status, Entry[] Events)
    {
        internal bool AuxiliaryFailure => Events.Any(e => e.Step is "AuxiliaryFailed" or "CleanupFailed");
        internal bool NeedsAttention => AuxiliaryFailure || Status is "Failed" or "Partial" or "NoMatches" or "Rejected" or
            "NoTerminalBeforeRestart" or "Cancelled" or "Pending" or "Unknown" or "Unsupported";
    }

    internal void Write(string area, string attemptId, string step, object? data = null, string? inputId = null,
        string? outcome = null, string? rowId = null)
    {
        try
        {
            lock (_gate)
            {
                long sequence = Interlocked.Increment(ref _sequence);
                byte[] line = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    LaunchId = Launch, Sequence = sequence, TimeUtc = DateTimeOffset.UtcNow,
                    Area = area, AttemptId = attemptId, Step = step, InputId = inputId,
                    Outcome = outcome, RowId = rowId, Data = data is Func<object> capture ? capture() : data ?? new { }
                }, json);
                bool newSegment = _segment is null || _bytes + line.Length >= SegmentBytes;
                bool observed = area == "Play" && step == "GameObservation";
                if (!observed || newSegment) ClosePlayFile();
                if (newSegment)
                {
                    FeedbackRetention.CheckLocal(_directory);
                    Directory.CreateDirectory(_directory);
                    _segment = Path.Combine(_directory, $"operations-{Launch}-{sequence:D12}.jsonl");
                    _bytes = 0;
                }
                // One effect can add/remove a whole deck at once. Reuse the
                // handle only during a linked run. Never queue an observation
                // in a managed buffer beyond the call or wait for a disk barrier.
                if (observed)
                {
                    var file = _linkedPlayFile ??= Open();
                    Append(file);
                    file.Flush(flushToDisk: false);
                }
                else
                {
                    using var file = Open();
                    Append(file);
                }
                FileStream Open() => new(_segment!, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete);
                void Append(FileStream file) { file.Write(line); file.WriteByte((byte)'\n'); }
                _bytes += line.Length + 1;
                if (newSegment)
                    FeedbackRetention.Trim(_directory, "operations-*.jsonl", _segment!, 12L * 1024 * 1024, 8, Owned);
            }
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                _segment = null;
                try { ClosePlayFile(); } catch (Exception) { /* report the first failure below */ }
            }
            if (_reported) return;
            _reported = true;
            RuntimeIssueLedger.Current.Record(error, "FeedbackJournalFailed", nameof(FeedbackJournal), step,
                "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning, correlationId: attemptId);
        }
    }

    private void ClosePlayFile()
    {
        var open = _linkedPlayFile;
        _linkedPlayFile = null;
        open?.Dispose();
    }

    private static bool Owned(string name) => name.Length == 62 && name.StartsWith("operations-", StringComparison.Ordinal)
        && Guid.TryParseExact(name.AsSpan(11, 32), "N", out _) && name[43] == '-' &&
        name.AsSpan(44, 12).IndexOfAnyExcept("0123456789") < 0 && name.EndsWith(".jsonl", StringComparison.Ordinal);

    // Pin the operation boundary on the UI thread. Parse and select on the ZIP
    // worker. A later launch, completed search or edit cannot replace this view.
    internal Func<FeedbackHistory> ForExport(FeedbackInputFile search, FeedbackInputFile analysis, FeedbackFocus? focus,
        string? primarySearch, string? primaryAnalysis)
    {
        long through = Interlocked.Read(ref _sequence);
        DateTimeOffset captured = DateTimeOffset.UtcNow;
        return () => Read(search, analysis, focus, primarySearch, primaryAnalysis, through, captured);
    }

    private FeedbackHistory Read(FeedbackInputFile search, FeedbackInputFile analysis, FeedbackFocus? focus,
        string? primarySearch, string? primaryAnalysis, long through, DateTimeOffset captured)
    {
        var records = new List<Entry>();
        var gaps = new List<string>();
        if (Directory.Exists(_directory))
        {
            FeedbackRetention.CheckLocal(_directory);
            foreach (var file in new DirectoryInfo(_directory).EnumerateFiles("operations-*.jsonl")
                         .Where(file => Owned(file.Name) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                         .OrderByDescending(file => file.LastWriteTimeUtc).Take(8))
            {
                try
                {
                    if (file.LastWriteTimeUtc < captured.UtcDateTime.AddDays(-14)) continue;
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > 16L * 1024 * 1024) { gaps.Add("OversizeSegment"); continue; }
                    using var reader = new StreamReader(new FeedbackBundle.SnapshotStream(stream, stream.Length));
                    while (reader.ReadLine() is { } line)
                    {
                        try
                        {
                            if (JsonSerializer.Deserialize<Entry>(line) is not { } entry ||
                                entry.LaunchId is null || entry.AttemptId is null || entry.Step is null || entry.Area is null ||
                                entry.Data.ValueKind == JsonValueKind.Undefined)
                            { gaps.Add("IncompleteRecord"); continue; }
                            if (entry.LaunchId == Launch ? entry.Sequence <= through : entry.TimeUtc <= captured)
                                records.Add(entry);
                        }
                        catch (JsonException) { gaps.Add("InterruptedOrMalformedRecord"); }
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { gaps.Add(error.GetType().Name); }
            }
        }
        var attempts = records.GroupBy(row => (row.LaunchId, row.Area, row.AttemptId)).Select(group =>
        {
            var events = group.OrderBy(row => row.Sequence).ToArray();
            return new Attempt(group.Key.LaunchId, group.Key.Area, group.Key.AttemptId, events[0].TimeUtc,
                events.LastOrDefault(e => e.InputId is not null)?.InputId, events.FirstOrDefault(e => e.RowId is not null)?.RowId,
                events.LastOrDefault(e => e.Outcome is not null)?.Outcome ??
                    (group.Key.LaunchId == Launch ? "OpenAtCapture" : "NoTerminalBeforeRestart"), events);
        }).OrderBy(a => a.StartedUtc).ThenBy(a => a.Events[0].Sequence).ToArray();

        // Keep the selected row separate from unrelated results, even if the
        // seed is identical. For general reports explicitly retain problems
        // and their neighbours, including across restarts and later successes.
        var chosen = new HashSet<Attempt>();
        var important = new List<Attempt>();
        string? play = null;
        if (focus is not null)
        {
            // The original search and the selected attempt are anchors. A
            // long sequence of seat changes must never push either of them out.
            chosen.UnionWith(attempts.Where(a =>
                a.Area == "Search" && a.InputId is not null && a.InputId == focus.BatchId ||
                a.Area == "Analysis" && (a.InputId is not null && a.InputId == focus.RequestId ||
                    a.AttemptId == focus.AnalysisAttemptId)));
            var related = attempts.Where(a => a.Area == "Analysis" && a.RowId is not null && a.RowId == focus.RowId);
            chosen.UnionWith(related.TakeLast(24));
            chosen.UnionWith(related.Where(a => a.NeedsAttention).TakeLast(6));
            important.AddRange(chosen);
            bool Linked(Attempt a) => focus.RowId is not null && focus.BatchId is not null &&
                a.RowId == focus.RowId && a.Events[0].Data.ValueKind == JsonValueKind.Object &&
                a.Events[0].Data.TryGetProperty("BatchId", out var batch) && batch.ValueKind == JsonValueKind.String &&
                batch.GetString() == focus.BatchId;
            chosen.UnionWith(attempts.Where(a => a.Area == "ResultAction" && Linked(a)).TakeLast(8));
            var runs = attempts.Where(a => a.Area == "Play" && Linked(a) && a.Events[0].Step == "MatchingStartAfterCopy")
                .TakeLast(3).ToArray();
            chosen.UnionWith(runs);
            if (runs.Length > 0)
                play = JsonSerializer.Serialize(new
                {
                    Status = "Observed", Selection = "NewRunAfterResultCopy", ClipboardUseVerified = false,
                    focus.RowId, focus.BatchId, Runs = runs.Select(r => new { RunId = r.AttemptId, Start = r.Events[0].Data }),
                    Records = runs.SelectMany(r => r.Events.Where(e => e.Step == "GameObservation").Select(e => e.Data))
                }, json);
        }
        else
        {
            foreach (var domain in attempts.GroupBy(a => a.Area))
            {
                var same = domain.ToArray();
                chosen.UnionWith(same.TakeLast(domain.Key == "Play" ? 1 : 10));
                var problems = same.Where(a => a.NeedsAttention).ToArray();
                foreach (var problem in problems.GroupBy(a => a.Status).Select(g => g.Last())
                             .Union(problems.TakeLast(6)))
                {
                    important.Add(problem);
                    int i = Array.IndexOf(same, problem);
                    chosen.Add(problem);
                    if (i > 0) chosen.Add(same[i - 1]);
                    if (i + 1 < same.Length) chosen.Add(same[i + 1]);
                }
                var prior = same.LastOrDefault(a => a.LaunchId != Launch);
                if (prior is not null) chosen.Add(prior);
            }
        }

        var extra = new List<FeedbackInputAttachment>();
        var links = new List<object>();
        var included = new Dictionary<(string Area, string Id), string>();
        if (primarySearch is not null) included[("Search", primarySearch)] = "prediction-inputs/search.json";
        if (primaryAnalysis is not null) included[("Analysis", primaryAnalysis)] = "prediction-inputs/analysis.json";
        var problemsByTime = important.Where(a => a.NeedsAttention).OrderByDescending(a => a.StartedUtc);
        var priorities = problemsByTime.DistinctBy(a => (a.Area, a.Status))
            .OrderByDescending(a => a.Status is "Failed" or "NoTerminalBeforeRestart" or "Partial")
            .Concat(problemsByTime)
            .Concat(chosen.OrderByDescending(a => a.StartedUtc));
        foreach (var item in priorities)
        {
            if (item.InputId is not { Length: > 0 } id || item.Area is not ("Search" or "Analysis") ||
                included.ContainsKey((item.Area, id)) || extra.Count >= 8) continue;
            string path = $"prediction-inputs/prior-{extra.Count + 1:D2}.json";
            var archive = item.Area == "Search" ? search : analysis;
            extra.Add(new(path, id, () => archive.ReadPrior(id)));
            included[(item.Area, id)] = path;
        }
        foreach (var item in attempts.Where(chosen.Contains))
            links.Add(new
            {
                item.LaunchId, item.AttemptId, item.Area, item.Status, item.AuxiliaryFailure, item.StartedUtc, item.InputId, item.RowId,
                InputEntry = item.InputId is null ? null : included.GetValueOrDefault((item.Area, item.InputId)),
                InputOmission = item.InputId is not null && !included.ContainsKey((item.Area, item.InputId))
                    ? "PriorAttachmentLimit" : null,
                item.Events
            });
        return new(JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, CapturedUtc = captured, CurrentLaunch = Launch,
            Selection = focus is null ? "RecentAndProblemNeighbours" : "SelectedRowAndRequests",
            Gaps = gaps.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count()), Attempts = links
        }, json), extra, play);
    }
}
