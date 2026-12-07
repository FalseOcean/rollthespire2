using System.Text.Json;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Infrastructure.Diagnostics;

string root = Path.Combine(Path.GetTempPath(), "rt2-diagnostic-fixtures-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string disabledDir = Path.Combine(root, "disabled");
    await using (var logger = new RuntimePredictionDiagnosticLogger(disabledDir, enabled: false))
    {
        bool accepted = logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Info));
        Check("diagnosticDisabledRejectsNormalEvent", !accepted);
    }
    Check("diagnosticDisabledCreatesNoFile", !Directory.Exists(disabledDir) || !Directory.EnumerateFiles(disabledDir).Any());

    string forceDir = Path.Combine(root, "force");
    string forcedPath;
    await using (var logger = new RuntimePredictionDiagnosticLogger(forceDir, enabled: false))
    {
        bool accepted = logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Trace), force: true);
        await WaitUntilAsync(() => !string.IsNullOrWhiteSpace(logger.LatestLogPath));
        forcedPath = logger.LatestLogPath;
        Check("diagnosticForcedTraceAccepted", accepted);
    }
    string[] lines = File.ReadAllLines(forcedPath);
    using JsonDocument parsed = JsonDocument.Parse(lines.Single());
    Check("diagnosticJsonLineValid", parsed.RootElement.GetProperty("component").GetString() == "Fixture");

    string infoDir = Path.Combine(root, "info");
    await using (var logger = new RuntimePredictionDiagnosticLogger(infoDir, enabled: true, RuntimePredictionDiagnosticLevel.Info))
    {
        bool infoAccepted = logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Info));
        bool traceAccepted = logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Trace));
        await WaitUntilAsync(() => !string.IsNullOrWhiteSpace(logger.LatestLogPath));
        Check("diagnosticInfoAccepted", infoAccepted);
        Check("diagnosticTraceFilteredAtInfo", !traceAccepted);
    }

    string rotationDir = Path.Combine(root, "rotation");
    Directory.CreateDirectory(rotationDir);
    for (int i = 0; i < 10; i++)
    {
        string oldLog = Path.Combine(rotationDir, $"rt2_diagnostic_old_{i}.jsonl");
        File.WriteAllText(oldLog, "old");
        File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.Date.AddDays(-10 + i));
    }
    var largeEvent = Event(RuntimePredictionDiagnosticLevel.Info) with
    {
        Details = new Dictionary<string, object?> { ["value"] = new string('a', 1_100_000) }
    };
    await using (var logger = new RuntimePredictionDiagnosticLogger(rotationDir, enabled: true))
    {
        for (int i = 0; i < 5; i++)
            Check("diagnosticRotationEventAccepted", logger.TryWrite(largeEvent));
    }
    var retained = Directory.GetFiles(rotationDir, "rt2_diagnostic_*.jsonl");
    Check("diagnosticRotationAndRetention", retained.Length == 10 &&
        retained.Count(path => !Path.GetFileName(path).Contains("_old_")) == 2 &&
        retained.All(path => new FileInfo(path).Length <= 5L * 1024 * 1024) &&
        !File.Exists(Path.Combine(rotationDir, "rt2_diagnostic_old_1.jsonl")));

    if (OperatingSystem.IsWindows())
    {
        var directory = Path.Combine(root, "locked-write");
        var logger = new RuntimePredictionDiagnosticLogger(directory, enabled: true);
        string path;
        await using (logger)
        {
            logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Info));
            await WaitUntilAsync(() => File.Exists(logger.LatestLogPath) && new FileInfo(logger.LatestLogPath).Length > 0);
            path = logger.LatestLogPath;
            using var locker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long offset = locker.Length;
            locker.Lock(offset, 2_000_000);
            try
            {
                logger.TryWrite(largeEvent);
                await WaitUntilAsync(() => logger.LastFailureCode.StartsWith("DiagnosticWriterFailed:", StringComparison.Ordinal));
                await logger.DisposeAsync();
            }
            finally { locker.Unlock(offset, 2_000_000); }
        }
        using var reopened = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Check("diagnosticFailedActiveFileReleased", reopened.Length > 0);
    }

    string blocker = Path.Combine(root, "not-a-directory");
    File.WriteAllText(blocker, "block");
    await using (var logger = new RuntimePredictionDiagnosticLogger(blocker, enabled: true))
    {
        bool callReturned = logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Info));
        await WaitUntilAsync(() => !string.IsNullOrWhiteSpace(logger.LastFailureCode));
        Check("diagnosticWriteFailureDoesNotThrow", callReturned);
        string failure = logger.LastFailureCode;
        Check("diagnosticWriteFailureRecorded", failure.StartsWith("DiagnosticWriterFailed:", StringComparison.Ordinal));
        Check("diagnosticStoppedWriterRejectsTrace", !logger.TryWrite(Event(RuntimePredictionDiagnosticLevel.Trace), force: true));
        Check("diagnosticStoppedWriterRetainsCause", logger.LastFailureCode == failure);
        await logger.DisposeAsync(); // The enclosing lifetime can still shut down after an observed failure.
    }
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}

static void Check(string name, bool passed)
{
    Console.WriteLine($"{name}={passed}");
    if (!passed) throw new InvalidOperationException(name);
}

static RuntimePredictionDiagnosticEvent Event(RuntimePredictionDiagnosticLevel level) =>
    RuntimePredictionDiagnosticEvent.Create(
        "fixture-request",
        "Beta109",
        "65E17ZMFQVRF",
        level,
        "Fixture",
        "Writer",
        RuntimePredictionDiagnosticStatus.Succeeded,
        details: new Dictionary<string, object?> { ["value"] = 1 });

static async Task WaitUntilAsync(Func<bool> predicate)
{
    DateTime deadline = DateTime.UtcNow.AddSeconds(3);
    while (!predicate() && DateTime.UtcNow < deadline)
    {
        await Task.Delay(25);
    }
    if (!predicate()) throw new TimeoutException("Diagnostic fixture timed out.");
}
