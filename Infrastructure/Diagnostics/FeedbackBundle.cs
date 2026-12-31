using RolltheSpire2.Presentation.Localization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace RolltheSpire2.Infrastructure.Diagnostics;

// All game/Godot values are captured by the caller on the main thread.
internal sealed record FeedbackBundleRequest(string OutputDirectory, string Rt2Directory,
    string CurrentRt2Log, string GodotLog, string EnvironmentJson, string? EditorJson,
    IReadOnlyDictionary<string, string> PrivatePaths, IReadOnlyList<string> CaptureWarnings)
{
    internal string? SearchEvidenceJson { get; init; }
    internal string? SeedCheckEvidenceJson { get; init; }
    internal string? AnalysisEvidenceJson { get; init; }
    internal string? PlayEvidenceJson { get; init; }
    internal bool UsesGameLogApi { get; init; }
    internal string? GameLogText { get; init; }
    internal bool? GodotFileLoggingEnabled { get; init; }
    internal IReadOnlyList<FeedbackInputAttachment> PredictionInputs { get; init; } = [];
    internal string Description { get; init; } = "";
    internal FeedbackFocus? Focus { get; init; }
    internal string? ComparisonJson { get; init; }
    internal Func<FeedbackHistory>? History { get; init; }
}
internal sealed record FeedbackBundleResult(string Path, long Bytes, int Logs, int Warnings, bool Oversized,
    FeedbackIssueText ChineseIssue, FeedbackIssueText EnglishIssue)
{
    internal IReadOnlyDictionary<string, FeedbackIssueText>? AdditionalIssues { get; init; }
    internal FeedbackIssueText Issue(string language) => language == "zh" ? ChineseIssue :
        AdditionalIssues?.GetValueOrDefault(language) ?? EnglishIssue;
    internal FeedbackBundleGaps Gaps { get; init; }
    internal FeedbackAttachmentIdentity? Attachment { get; init; }
}

[Flags]
internal enum FeedbackBundleGaps { None = 0, SearchInputs = 1, AnalysisInputs = 2, Rt2Log = 4, GodotLog = 8 }

/// <summary>Local, bounded-at-open log snapshots. No network, save files or game state access.</summary>
internal static class FeedbackBundle
{
    internal const long AttachmentLimit = 25_000_000;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private sealed record LogSource(string Kind, string Path, bool Current);
    private sealed record Receipt(string Entry, bool Current, long SnapshotBytes, long ReadBytes,
        DateTime? LastWriteUtc, string Status);

    internal static FeedbackBundleResult Export(FeedbackBundleRequest request)
    {
        Directory.CreateDirectory(request.OutputDirectory);
        string token = Guid.NewGuid().ToString("N")[..20];
        string path = Path.Combine(request.OutputDirectory,
            $"RT2-feedback-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{token}.zip");
        string pending = path + ".partial";
        var warnings = request.CaptureWarnings.ToList();
        var receipts = new List<Receipt>();
        var sources = new List<LogSource>();
        Dictionary<string, FeedbackIssueText>? additional = null;
        FeedbackIssueText chineseIssue = null!, englishIssue = null!;
        string? currentLogSeed = null;
        var gaps = FeedbackBundleGaps.None;
        SelectLogs("rt2", request.Rt2Directory, "rt2_", ".log", request.CurrentRt2Log);
        if (!request.UsesGameLogApi)
        {
            if (!string.IsNullOrWhiteSpace(request.GodotLog))
                SelectLogs("godot", Path.GetDirectoryName(request.GodotLog)!,
                    Path.GetFileNameWithoutExtension(request.GodotLog), Path.GetExtension(request.GodotLog), request.GodotLog);
            else warnings.Add("Godot log path unavailable.");
        }
        var privacy = new FeedbackPrivacy(request.PrivatePaths);
        string Redact(string value) => privacy.Text(value);
        FeedbackHistory? history = null;
        try { history = request.History?.Invoke(); }
        catch (Exception error) { warnings.Add("OperationHistory: " + error); }
        string kind = request.Focus is null ? "General" : "SearchResultMismatch";
        string? play = request.Focus is null ? request.PlayEvidenceJson : history?.CorrelatedPlay;
        try
        {
            using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                string Write(string name, string text, bool predictionInput = false)
                {
                    var safe = name.EndsWith(".json", StringComparison.Ordinal)
                        ? privacy.Json(text, predictionInput) : Redact(text);
                    using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                    writer.Write(safe);
                    return safe;
                }
                Write("report.json", JsonSerializer.Serialize(new
                {
                    SchemaVersion = 1, ReportId = token, Kind = kind, request.Description, request.Focus,
                    Comparison = request.ComparisonJson is null ? null : "result-comparison.json",
                    GameplayLink = request.Focus is null ? null : play is null
                        ? "NoCorrelatedRunObservation" : "NewRunAfterResultCopy",
                    Operations = history is null ? null : "operations.json"
                }, Json));
                if (request.ComparisonJson is not null) Write("result-comparison.json", request.ComparisonJson);
                if (history is not null) Write("operations.json", history.Json);
                string environment = Write("environment.json", request.EnvironmentJson);
                string? editor = request.EditorJson is not null ? Write("current-editor.json", request.EditorJson) : null;
                if (request.SearchEvidenceJson is not null) Write("search-evidence.json", request.SearchEvidenceJson);
                if (request.SeedCheckEvidenceJson is not null) Write("seed-check-evidence.json", request.SeedCheckEvidenceJson);
                if (request.AnalysisEvidenceJson is not null) Write("analysis-evidence.json", request.AnalysisEvidenceJson);
                if (play is not null) Write("play-evidence.json", play);
                if (request.UsesGameLogApi)
                {
                    const string entry = "godot/current.log";
                    if (request.GameLogText is { Length: > 0 } gameLog)
                    {
                        Write(entry, gameLog);
                        long captured = Encoding.UTF8.GetByteCount(gameLog);
                        receipts.Add(new(entry, true, captured, captured, null, "complete"));
                    }
                    else
                    {
                        warnings.Add("ModHelper.GetLogText: current game log unavailable.");
                        receipts.Add(new(entry, true, 0, 0, null, "unavailable"));
                    }
                }
                var inputReceipts = new Dictionary<string, object>();
                foreach (FeedbackInputAttachment attachment in request.PredictionInputs.Concat(history?.Inputs ?? []))
                {
                    FeedbackInputRead input;
                    try { input = attachment.Read(); }
                    catch (Exception ex)
                    {
                        RuntimeIssueLedger.Current.Record(ex, "FeedbackInputReadFailed", nameof(FeedbackBundle),
                            attachment.Entry, "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
                        input = new("capture-failed", attachment.ExpectedId, null, ex.ToString());
                    }
                    if (input.Json is not null) Write(attachment.Entry, input.Json, predictionInput: true);
                    bool inputMissing = input.Status is "capture-failed" or "partial" ||
                        attachment.ExpectedId is not null && input.Status == "not-observed";
                    if (inputMissing)
                        gaps |= attachment.Entry switch
                        {
                            "prediction-inputs/search.json" => FeedbackBundleGaps.SearchInputs,
                            "prediction-inputs/analysis.json" => FeedbackBundleGaps.AnalysisInputs,
                            _ => FeedbackBundleGaps.None
                        };
                    if (inputMissing || input.Json is not null && input.Reason is not null)
                        warnings.Add(attachment.Entry + ": " + (input.Reason ?? input.Status));
                    inputReceipts[attachment.Entry] = new { input.Status, input.CorrelationId, input.Reason,
                        attachment.ExpectedId, Selection = attachment.ExpectedId is not null ? "matching-request" :
                            request.Focus is not null || input.Reason == "NoInputsForAttempt" ? "unlinked" : "last-recorded" };
                }
                foreach (LogSource source in sources)
                {
                    string entryName = source.Kind + "/" + Path.GetFileName(source.Path);
                    long captured = 0, read = 0;
                    DateTime? modified = null;
                    string status = "complete", latestWorkload = "", provenance = "";
                    FileStream file;
                    try
                    {
                        FeedbackRetention.CheckLocal(source.Path);
                        file = new FileStream(source.Path, FileMode.Open, FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add(entryName + ": " + ex.GetType().Name);
                        receipts.Add(new(entryName, source.Current, 0, 0, null, "unavailable"));
                        continue;
                    }
                    using (file)
                    {
                        captured = file.Length; modified = File.GetLastWriteTimeUtc(source.Path);
                        using var snapshot = new SnapshotStream(file, captured);
                        using var reader = new StreamReader(snapshot, Encoding.UTF8, true);
                        using var writer = new StreamWriter(zip.CreateEntry(entryName, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                        try
                        {
                            while (true)
                            {
                                string? line;
                                try { line = reader.ReadLine(); }
                                catch (IOException ex)
                                { status = "partial"; warnings.Add(entryName + ": " + ex.GetType().Name); break; }
                                if (line is null) break;
                                writer.WriteLine(Redact(line));
                                const string marker = ";workloadJson=";
                                int at = source.Kind == "rt2" && line.Contains("productionSearchWorkload=true", StringComparison.Ordinal)
                                    ? line.IndexOf(marker, StringComparison.Ordinal) : -1;
                                if (at >= 0) { latestWorkload = line[(at + marker.Length)..]; provenance = line[..at]; }
                            }
                        }
                        finally { read = snapshot.ReadBytes; }
                        if (read < captured) { status = "partial"; warnings.Add(entryName + ": file shrank while being read."); }
                    }
                    receipts.Add(new(entryName, source.Current, captured, read, modified, status));
                    if (latestWorkload.Length > 0)
                    {
                        try
                        {
                            using var document = JsonDocument.Parse(latestWorkload);
                            if (source.Current && document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("Options", out var options) &&
                                options.ValueKind == JsonValueKind.Object && options.TryGetProperty("StartSeed", out var seed) && seed.ValueKind == JsonValueKind.String)
                                currentLogSeed = seed.GetString();
                            string stem = "searches/" + Path.GetFileNameWithoutExtension(source.Path);
                            Write(stem + "-latest-workload.json", document.RootElement.GetRawText());
                            Write(stem + "-provenance.txt", provenance);
                        }
                        catch (JsonException) { warnings.Add(entryName + ": latest workload JSON incomplete; inspect the log."); }
                    }
                }
                int rt2Logs = receipts.Count(r => r.Status == "complete" && r.Entry.StartsWith("rt2/", StringComparison.Ordinal));
                int godotLogs = receipts.Count(r => r.Status == "complete" && r.Entry.StartsWith("godot/", StringComparison.Ordinal));
                FeedbackIssueText Template(string language) => FeedbackIssueTemplate.Create(language, environment, editor,
                    Path.GetFileName(path), rt2Logs, godotLogs, warnings.Count,
                    request.Focus is null && currentLogSeed is not null ? Redact(currentLogSeed) : null);
                chineseIssue = Template("zh");
                englishIssue = Template("en");
                // Keep the portable ZIP contract. Additional languages are for the current copy action only.
                foreach (var language in UiLanguages.All)
                    if (language.Code is not ("en" or "zh"))
                        (additional ??= new())[language.Code] = Template(language.Code);
                Write("issue-zh.md", chineseIssue.Body);
                Write("issue-en.md", englishIssue.Body);
                Write("README.txt", """
                    RT2 feedback bundle / 问题反馈包

                    This bundle was exported locally. Nothing has been uploaded.
                    该压缩包仅保存在本地，尚未上传。含私人描述和诊断资料，建议用邮件私下发送。
                    This ZIP may include a private description. Prefer sending it privately by email.

                    Start at report.json. The player's optional description is only in this file.
                    result-comparison.json separates the delivered row, any present-day recheck and the selected analysis.
                    operations.json groups attempts by launch and action. NoTerminalBeforeRestart is not proof of a crash.
                    An input link targets a request ID, never a seed alone. Read the manifest for missing or partial inputs.
                    先看 report.json。专用反馈按结果行、复核和分析分别保留证据，缺失的批次不能用同种子补配。
                    operations.json 含前后操作和早先的问题。重启前未看到结束记录不能证明闪退。

                    environment.json: environment at export time; RT2 hash captured when the mod loaded.
                    search-evidence.json: bounded search results actually received by RT2, with their query and session.
                    seed-check-evidence.json contains the latest manual verdict shown in this session from Search or a shared example.
                    Its request, available seat context and reason belong to that check. Batch inputs and later edits are independent.
                    seed-check-evidence.json 记录本次使用中最近一次在工作台或分享预览显示的单颗核验，含当时条件、可用的各席进度与判定依据。
                    批量搜索的输入和导出时的编辑内容可能与这次核验不同。
                    analysis-evidence.json: the seed, route selection and model outputs in the analysis view.
                    prediction-inputs/search.json and analysis.json contain the archived inputs for the indicated batch or prediction request.
                    Match CorrelationId to BatchId or RequestId. Each seat keeps its observed and derived data, including ordered pools.
                    筛种按批次、分析按预测请求关联实际输入。各席的原始卡池保留顺序和重复项，缺失原因见 Missing 和原始捕获状态。
                    play-evidence.json: observed facts of a run. Equal seeds alone do not link it to a result.
                    NewRunAfterResultCopy compares a new game after RT2 copied that row. Check SearchSetup and Actual.
                    CustomLobbyWithoutModifiers allows the game's seed field in a custom lobby with the same base mode.
                    Clipboard use, player intent and equivalent unlocks are not established. Compare each RunId and seat separately.
                    复制该行后新开的局仅供对照。游戏的种子输入框在自定义模式，同基础模式无修改器也会记录此差异。
                    无法确认玩家粘贴、解锁相同或手动选择，按局、席位和领取顺序分别查看。
                    可用时分别保存搜索实收候选、种子分析的预测、游戏里观察到的选项与奖励；请按种子、幕和座位对照。
                    未观察到的现场不会补算。相应文件的收集状态见 manifest.json。
                    current-editor.json: editor at export time, NOT necessarily the failed search.
                    searches/: latest logged workload per included RT2 log, with its session/start provenance.
                    These workloads are NOT automatically classified as the failing search. Earlier searches
                    and errors remain in the logs; match session IDs before drawing conclusions.
                    当前编辑条件不等于出错时的查询。每份日志的最近搜索也不一定是出错搜索，请按会话 ID 核对。
                    manifest.json: log selection, snapshot lengths, timestamps and missing/partial evidence.
                    issue-zh.md / issue-en.md: prefilled Chinese/English report bodies for this bundle.
                    RT2 is flushed before capture. Current RT2 logs are included first, then up to four recent logs.
                    On newer game versions, the game supplies a sanitized current log tail of up to 8 MiB.
                    On older game versions, up to five game logs are read from disk, starting with the current one.
                    Logs read from disk stop at the length observed on open. They may cover other runs.
                    新版游戏提供已脱敏的本次游戏日志末尾，最多 8 MiB。旧版从磁盘收集最近最多 5 份。日志可能涉及其他局。

                    No save files are collected. Known local paths and account identifiers are masked where recognized.
                    Third-party logs may still contain personal information. Public GitHub issues are visible to everyone.
                    不收集存档。会遮盖已知用户路径和能识别的账号数字。第三方日志仍可能含有个人信息，请私下发送。
                    ZIPs over 25 MB are kept intact. Use a private channel that can handle the file size.
                    """);
                string Availability(string name, string? payload) => payload is not null ? "included" :
                    warnings.Any(w => w.StartsWith(name + ": ", StringComparison.Ordinal)) ? "capture-failed" : "not-observed";
                Write("manifest.json", JsonSerializer.Serialize(new { SchemaVersion = 2, ExportedUtc = DateTime.UtcNow,
                    Report = new { Entry = "report.json", SchemaVersion = 1, ReportId = token, Kind = kind,
                        Comparison = Availability("ResultComparison", request.ComparisonJson),
                        Operations = Availability("OperationHistory", history?.Json) },
                    Evidence = new Dictionary<string,string>
                    {
                        ["search-evidence.json"] = Availability("SearchEvidence", request.SearchEvidenceJson),
                        ["seed-check-evidence.json"] = Availability("SeedCheckEvidence", request.SeedCheckEvidenceJson),
                        ["analysis-evidence.json"] = Availability("AnalysisEvidence", request.AnalysisEvidenceJson),
                        ["play-evidence.json"] = Availability("PlayEvidence", play)
                    },
                    Selection = request.UsesGameLogApi ? "At most 5 RT2 logs and the sanitized current game log tail from ModHelper.GetLogText"
                        : "Current log first, then newest; at most 5 RT2 + 5 Godot logs",
                    PredictionInputs = inputReceipts, Logs = receipts, Warnings = warnings }, Json));
            }
            FeedbackAttachmentIdentity archiveIdentity;
            using (var finished = new FileStream(pending, FileMode.Open, FileAccess.Read, FileShare.Read))
                archiveIdentity = FeedbackAttachmentIdentity.Read(finished);
            File.Move(pending, path);
            long size = archiveIdentity.Bytes;
            if (!HasCompleteCurrentLog("rt2/")) gaps |= FeedbackBundleGaps.Rt2Log;
            if ((!request.UsesGameLogApi && request.GodotFileLoggingEnabled == false) || !HasCompleteCurrentLog("godot/"))
                gaps |= FeedbackBundleGaps.GodotLog;
            return new(path, size, receipts.Count(x => x.Status == "complete"), warnings.Count, size > AttachmentLimit,
                chineseIssue, englishIssue) { Gaps = gaps, Attachment = archiveIdentity, AdditionalIssues = additional };
        }
        catch
        {
            try { File.Delete(pending); } catch { /* Preserve the original export failure. */ }
            throw;
        }

        bool HasCompleteCurrentLog(string prefix) =>
            receipts.Any(receipt => receipt.Current && receipt.Status == "complete" &&
                receipt.Entry.StartsWith(prefix, StringComparison.Ordinal));

        void SelectLogs(string kind, string directory, string prefix, string extension, string current)
        {
            try
            {
                // Godot uses '/', while FileInfo.FullName uses native separators on Windows.
                string currentFull = string.IsNullOrWhiteSpace(current) ? "" : Path.GetFullPath(current);
                FeedbackRetention.CheckLocal(directory);
                var files = Directory.EnumerateFiles(directory).Select(p => new FileInfo(p))
                    .Where(f => f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                        f.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
                        !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).Select(f => f.FullName).ToList();
                if (currentFull.Length > 0)
                {
                    files.RemoveAll(p => string.Equals(p, currentFull, StringComparison.OrdinalIgnoreCase));
                    files.Insert(0, currentFull); // Keep a missing current log in the manifest as missing evidence.
                }
                if (files.Count == 0) warnings.Add(kind + ": no log files found.");
                sources.AddRange(files.Take(5).Select(p => new LogSource(kind, p,
                    string.Equals(p, currentFull, StringComparison.OrdinalIgnoreCase))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warnings.Add(kind + ": log directory unavailable (" + ex.GetType().Name + ")."); }
        }
    }

    // StreamReader cannot consume records appended after this snapshot was opened.
    internal sealed class SnapshotStream(Stream source, long length) : Stream
    {
        internal long ReadBytes { get; private set; }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int count = source.Read(buffer[..(int)Math.Min(buffer.Length, Math.Max(0, length - ReadBytes))]);
            ReadBytes += count; return count;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => ReadBytes; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
