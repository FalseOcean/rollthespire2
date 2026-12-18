using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace RolltheSpire2.Bootstrap;

internal enum AssemblyFileRelation { Unknown, SameModule, DifferentModule }

internal readonly record struct AssemblyFileComparison(AssemblyFileRelation Relation, Guid DiskModuleId);

internal sealed record AssemblyEvidence(
    string AssemblyPath,
    string Build,
    Guid LoadedModuleId,
    string StartupFileSha256,
    string FailureReason)
{
    internal static AssemblyEvidence NotInitialized { get; } = new("", "", Guid.Empty, "", "Not initialized.");
    internal bool HasStartupFileHash => StartupFileSha256.Length > 0;
    // Historical isolated loader and replay evidence readers use these property names.
    public string Sha256 => StartupFileSha256;
    public bool IsExact => HasStartupFileHash;

    public static AssemblyEvidence Capture()
    {
        var loaded = typeof(AssemblyEvidence).Assembly;
        string build = loaded.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? loaded.GetName().Version?.ToString() ?? string.Empty;
        return Capture(loaded.Location, build, loaded.ManifestModule.ModuleVersionId);
    }

    internal static AssemblyEvidence Capture(string path, string build, Guid loadedModuleId)
    {
        var evidence = new AssemblyEvidence(path, build, loadedModuleId, "", "");
        if (path.Length == 0 || loadedModuleId == Guid.Empty)
            return evidence with { FailureReason = "Loaded module identity or origin is unavailable." };
        try
        {
            using var stream = OpenDll(path);
            var comparison = CompareModule(stream, loadedModuleId);
            if (comparison.Relation != AssemblyFileRelation.SameModule)
                return evidence with
                {
                    FailureReason = comparison.Relation == AssemblyFileRelation.DifferentModule
                        ? "Startup file module differs from the loaded module."
                        : "Startup file module identity is unavailable."
                };

            // Hash the same file handle that supplied the matching MVID.
            // This is startup file evidence, never a fresh hash of the loaded image.
            stream.Position = 0;
            return evidence with { StartupFileSha256 = Convert.ToHexStringLower(SHA256.HashData(stream)) };
        }
        catch (Exception ex) when (FileEvidenceUnavailable(ex))
        {
            return evidence with { FailureReason = ex.GetType().Name };
        }
    }

    internal AssemblyFileComparison CompareCurrentFile()
    {
        if (AssemblyPath.Length == 0 || LoadedModuleId == Guid.Empty) return default;
        try
        {
            using var stream = OpenDll(AssemblyPath);
            return CompareModule(stream, LoadedModuleId);
        }
        catch (Exception ex) when (FileEvidenceUnavailable(ex))
        {
            return default;
        }
    }

    private static FileStream OpenDll(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static AssemblyFileComparison CompareModule(Stream stream, Guid loadedModuleId)
    {
        using var pe = new PEReader(stream, PEStreamOptions.PrefetchMetadata | PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata) return default;
        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly) return default;
        Guid diskModuleId = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        if (diskModuleId == Guid.Empty) return default;
        return new(diskModuleId == loadedModuleId ? AssemblyFileRelation.SameModule :
            AssemblyFileRelation.DifferentModule, diskModuleId);
    }

    private static bool FileEvidenceUnavailable(Exception ex) => ex is IOException or UnauthorizedAccessException
        or BadImageFormatException or InvalidOperationException or ArgumentException or NotSupportedException
        or CryptographicException;
}
