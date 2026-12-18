using System.Security.Cryptography;

namespace RolltheSpire2.Infrastructure.Diagnostics;

// The fingerprint belongs to the exact ZIP whose path and issue text were selected.
internal sealed record FeedbackAttachmentIdentity(long Bytes, string Sha256)
{
    internal static FeedbackAttachmentIdentity Read(FileStream file)
    {
        file.Position = 0;
        return new(file.Length, Convert.ToHexStringLower(SHA256.HashData(file)));
    }

    internal FileStream? OpenMatching(string path)
    {
        FileStream? file = null;
        try
        {
            string directory = Path.GetDirectoryName(path)!;
            RequireOrdinaryPath(Path.GetDirectoryName(directory)!);
            RequireOrdinaryPath(directory);
            RequireOrdinaryPath(path);
            file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
            if (file.Length != Bytes || Read(file) != this) return null;

            // Hold the verified file open until the requested action has run.
            var verified = file;
            file = null;
            return verified;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
        finally { file?.Dispose(); }
    }

    internal static void RequireOrdinaryPath(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Feedback attachments do not follow filesystem links.");
    }
}
