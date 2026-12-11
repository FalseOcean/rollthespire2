using System.IO.Enumeration;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Saves;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Infrastructure.Persistence;

internal static class PlayerDataFiles
{
    private static readonly object Gate = new();
    private static string? _gameDirectory;
    private static MethodInfo? _getStorage;
    private static volatile AccountFileStore? _account;
    private static string? _accountRoot;
    private static bool _imported;
    private static Action<string, string, AccountFileStore>? _import;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // The game selects its platform account before invoking mod initializers.
    // Preview tools that pass an explicit sandbox directory keep using that directory.
    internal static void Initialize(Action<string, string, AccountFileStore> import)
    {
        _import = import;
        _gameDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(OS.GetUserDataDir()));
        Type? type = typeof(ModManager).Assembly.GetType("MegaCrit.Sts2.Core.Modding.ModStorage");
        _getStorage = type?.GetMethod("For", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
    }

    private static AccountFileStore BindAccount()
    {
        lock (Gate)
        {
            if (_account is not null) return _account;
            string accountPath = UserDataPathProvider.GetAccountScopedBasePath("mod_data");
            if (!ulong.TryParse(accountPath.Split('/')[^2], out ulong id) || id == 0)
                throw new IOException("The game has not selected its storage account yet.");
            object storage = _getStorage!.Invoke(null, [ModEntry.ModId]) ?? throw new IOException("Mod storage unavailable.");
            // The API opens its root in the OS but does not return a path for
            // the clipboard. Its per-mod folder is the normalized id plus the
            // first eight bytes of the original id digest.
            string suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ModEntry.ModId)), 0, 8);
            string root = Path.Combine(ProjectSettings.GlobalizePath(accountPath), ModEntry.ModId.ToLowerInvariant() + "-" + suffix, "data");
            var bound = new AccountFileStore(storage);
            _accountRoot = Path.GetFullPath(root);
            _account = bound;
            return bound;
        }
    }

    internal static string DataRoot
    {
        get
        {
            if (_getStorage is null) return Path.Combine(_gameDirectory ?? OS.GetUserDataDir(), ModEntry.ModId);
            BindAccount();
            return _accountRoot!;
        }
    }
    internal static bool CanShowFolder => _getStorage is not null;
    internal static bool TryShowFolder()
    {
        if (!CanShowFolder) return false;
        try { BindAccount().ShowFolder(); return true; }
        catch (Exception error)
        {
            RuntimeLog.WarnException("accountStorageShowFolderFailed=true", error);
            return false;
        }
    }

    internal static string StateDirectory(string userDirectory)
    {
        string userRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(userDirectory));
        string legacy = Path.Combine(userRoot, ModEntry.ModId);
        if (_getStorage is null || !string.Equals(userRoot, _gameDirectory, PathComparison))
            return Path.Combine(legacy, "state");
        lock (Gate)
        {
            var account = BindAccount();
            if (!_imported)
            {
                _import!(legacy, _accountRoot!, account);
                _imported = true;
            }
            return Path.Combine(_accountRoot!, "state");
        }
    }

    private static bool Relative(string path, out string name)
    {
        name = "";
        if (_account is null) return false;
        string root = _accountRoot!;
        string absolute = Path.GetFullPath(path);
        if (!absolute.StartsWith(root + Path.DirectorySeparatorChar, PathComparison)) return false;
        name = absolute[(root.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/');
        return true;
    }

    internal static bool IsAccountFile(string path) => Relative(path, out _);
    internal static bool Exists(string path) => Relative(path, out string name) ? _account!.Exists(name) : File.Exists(path);
    internal static byte[] ReadAllBytes(string path) => Relative(path, out string name) ? _account!.Read(name) : AtomicFile.ReadAllBytes(path);
    internal static Stream OpenRead(string path) => Relative(path, out string name) ? new MemoryStream(_account!.Read(name), writable: false)
        : new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
    internal static string ReadAllText(string path)
    {
        using var reader = new StreamReader(OpenRead(path), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
    internal static void WriteAllBytes(string path, byte[] bytes, bool flushToDisk = true)
    {
        if (Relative(path, out string name)) _account!.Write(name, bytes);
        else AtomicFile.WriteAllBytes(path, bytes, flushToDisk);
    }
    internal static void Delete(string path)
    {
        if (Relative(path, out string name)) _account!.Delete(name);
        else File.Delete(path);
    }
    internal static void Move(string from, string to)
    {
        if (!Relative(from, out string source)) { File.Move(from, to, overwrite: false); return; }
        if (!Relative(to, out string target) || _account!.Exists(target))
            throw new IOException("Cannot preserve account file at " + to);
        _account.Write(target, _account.Read(source));
        _account.Delete(source);
    }
    internal static string[] GetFiles(string directory, string pattern)
    {
        if (!Relative(directory, out string name)) return Directory.GetFiles(directory, pattern);
        return _account!.Files(name).Where(entry => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(entry),
            ignoreCase: OperatingSystem.IsWindows())).Select(entry => Path.Combine(_accountRoot!, entry.Replace('/', Path.DirectorySeparatorChar))).ToArray();
    }
    internal static bool DirectoryExists(string directory) => Relative(directory, out string name)
        ? _account!.Files(name).Any() : Directory.Exists(directory);

    internal static void RemoveEmptyDirectory(string directory)
    {
        // Account storage ignores empty folders when listing, including the name
        // index for a long history. Native DeleteFolder would delete descendants.
        if (!Relative(directory, out _) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
    }
}
