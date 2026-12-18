using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RolltheSpire2.Infrastructure.Diagnostics;

internal enum FeedbackBundleRecoveryStatus { NotFound, Unavailable, Recovered }

internal sealed record RecoveredFeedbackBundle(string Path, long Bytes, DateTimeOffset ExportedUtc,
    string ChineseBody, string EnglishBody)
{
    internal FeedbackAttachmentIdentity? Attachment { get; init; }
    internal bool Oversized => Bytes > FeedbackBundle.AttachmentLimit;
    internal string Body(string language) => language == "zh" ? ChineseBody : EnglishBody;
}

internal sealed record FeedbackBundleRecoveryResult(FeedbackBundleRecoveryStatus Status,
    RecoveredFeedbackBundle? Bundle = null);

/// <summary>Reads a previous export from the game's resolved RT2 data root. Safe to run on a worker.</summary>
internal static partial class FeedbackBundleRecovery
{
    private const int MaximumIssueBytes = 64 * 1024;
    private const int MaximumManifestBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    [GeneratedRegex(@"\ART2-feedback-(\d{8}-\d{6})-(?:[0-9a-f]{20}|[0-9a-f]{32})\.zip\z", RegexOptions.CultureInvariant)]
    private static partial Regex ArchiveName();

    internal static FeedbackBundleRecoveryResult ReadLatest(string accountDataRoot)
    {
        string stage = "FindArchive";
        try
        {
            string root = Path.GetFullPath(accountDataRoot);
            FeedbackAttachmentIdentity.RequireOrdinaryPath(root);
            string directory = Path.Combine(root, "feedback");
            FeedbackAttachmentIdentity.RequireOrdinaryPath(directory);

            var candidates = new DirectoryInfo(directory).EnumerateFiles("RT2-feedback-*.zip")
                .Select(file => (File: file, Name: ArchiveName().Match(file.Name)))
                .Where(item => item.Name.Success && DateTime.TryParseExact(item.Name.Groups[1].Value,
                    "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .OrderByDescending(item => item.Name.Groups[1].Value, StringComparer.Ordinal)
                .ThenByDescending(item => item.File.LastWriteTimeUtc)
                .Take(2).ToArray();
            if (candidates.Length == 0) return new(FeedbackBundleRecoveryStatus.NotFound);

            FileInfo latest = candidates[0].File;
            if (candidates.Length == 2 && candidates[0].Name.Groups[1].Value == candidates[1].Name.Groups[1].Value &&
                latest.LastWriteTimeUtc == candidates[1].File.LastWriteTimeUtc)
                throw new InvalidDataException("The latest feedback archives share the same timestamps.");

            // A corrupt newest archive must not silently select an older report.
            stage = "ReadArchive";
            FeedbackAttachmentIdentity.RequireOrdinaryPath(latest.FullName);
            using var file = new FileStream(latest.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            using var manifest = JsonDocument.Parse(ReadEntry(archive, "manifest.json", MaximumManifestBytes));
            JsonElement metadata = manifest.RootElement;
            if (metadata.ValueKind != JsonValueKind.Object ||
                !metadata.TryGetProperty("SchemaVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var schema) || schema is not (1 or 2) ||
                !metadata.TryGetProperty("ExportedUtc", out var exported) || exported.ValueKind != JsonValueKind.String ||
                !exported.TryGetDateTimeOffset(out var exportedUtc))
                throw new InvalidDataException("Invalid feedback export manifest.");

            string chinese = ReadBody(archive, "issue-zh.md", "- 反馈包：" + latest.Name);
            string english = ReadBody(archive, "issue-en.md", "- Bundle: " + latest.Name);
            var attachment = FeedbackAttachmentIdentity.Read(file);
            return new(FeedbackBundleRecoveryStatus.Recovered,
                new(latest.FullName, attachment.Bytes, exportedUtc.ToUniversalTime(), chinese, english) { Attachment = attachment });
        }
        catch (Exception ex) when (stage == "FindArchive" && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(FeedbackBundleRecoveryStatus.NotFound);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
        {
            RuntimeIssueLedger.Current.Record(ex, "FeedbackArchiveRecoveryFailed", nameof(FeedbackBundleRecovery),
                stage, "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
            return new(FeedbackBundleRecoveryStatus.Unavailable);
        }
    }

    private static string ReadBody(ZipArchive archive, string entryName, string bundleLine)
    {
        string body = Utf8.GetString(ReadEntry(archive, entryName, MaximumIssueBytes));
        using var lines = new StringReader(body);
        while (lines.ReadLine() is { } line)
            if (line == bundleLine) return body;
        throw new InvalidDataException($"The archived feedback body '{entryName}' does not identify its ZIP.");
    }

    private static byte[] ReadEntry(ZipArchive archive, string entryName, int maximumBytes)
    {
        var matches = archive.Entries.Where(entry => entry.FullName == entryName).Take(2).ToArray();
        if (matches.Length != 1 || matches[0].Length is <= 0 || matches[0].Length > maximumBytes)
            throw new InvalidDataException($"Invalid feedback archive entry '{entryName}'.");

        ZipArchiveEntry entry = matches[0];
        using Stream contents = entry.Open();
        var bytes = new byte[(int)entry.Length];
        contents.ReadExactly(bytes);
        if (contents.ReadByte() != -1 || Crc32(bytes) != entry.Crc32)
            throw new InvalidDataException($"Corrupt feedback archive entry '{entryName}'.");
        return bytes;
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
        }
        return ~crc;
    }
}
