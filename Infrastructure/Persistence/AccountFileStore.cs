using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RolltheSpire2.Infrastructure.Persistence;

// The account API accepts relative names up to 72 characters. Keep common files
// human-readable. Long history and collection names retain their full logical
// identity in a separate small entry so listing never has to read result packs.
internal sealed class AccountFileStore
{
    private readonly Func<string, byte[]?> _read;
    private readonly Func<string, byte[], bool> _write;
    private readonly Func<string, bool> _exists;
    private readonly Func<string, bool> _delete;
    private readonly Func<string, IReadOnlyList<string>> _list;
    internal Action ShowFolder { get; }

    internal AccountFileStore(object storage)
    {
        // Only public methods shipped by the running game are bound. Older
        // game assemblies never have to resolve a ModStorage type reference.
        T Bind<T>(string name, params Type[] args) where T : Delegate =>
            (storage.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance, args)
                ?? throw new MissingMethodException(storage.GetType().FullName, name)).CreateDelegate<T>(storage);
        _read = Bind<Func<string, byte[]?>>("ReadBytes", typeof(string));
        _write = Bind<Func<string, byte[], bool>>("WriteBytes", typeof(string), typeof(byte[]));
        _exists = Bind<Func<string, bool>>("Exists", typeof(string));
        _delete = Bind<Func<string, bool>>("Delete", typeof(string));
        _list = Bind<Func<string, IReadOnlyList<string>>>("List", typeof(string));
        ShowFolder = Bind<Action>("ShowFolder");
    }

    private static string Key(string value) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Parent(string path)
    {
        int separator = path.LastIndexOf('/');
        return separator < 0 ? "" : path[..separator];
    }
    private static readonly Regex ReservedDevice = new(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])($|\.)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static bool Direct(string path) => path.Length <= 72 && path.Split('/').All(segment =>
        segment.Length > 0 && segment[0] != '.' && segment[^1] is not (' ' or '.') &&
        !segment.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)) && !ReservedDevice.IsMatch(segment));
    private static string DirectoryKey(string parent) => Key(parent)[..22];
    private static (string Data, string Name) Physical(string path)
    {
        string suffix = DirectoryKey(Parent(path)) + "/" + Key(path);
        return ("files/" + suffix, "names/" + suffix);
    }

    internal bool Exists(string path) => _exists(Direct(path) ? path : Physical(path).Data);
    internal byte[] Read(string path)
    {
        string key = Direct(path) ? path : Physical(path).Data;
        return _read(key) ?? throw (_exists(key) ? new IOException("Cannot read account file " + path)
            : new FileNotFoundException("Missing account file", path));
    }
    private void Put(string name, byte[] bytes)
    {
        if (!_write(name, bytes)) throw new IOException("Game storage refused to write " + name);
    }
    internal void Write(string path, byte[] bytes)
    {
        if (Direct(path)) { Put(path, bytes); return; }
        var (data, name) = Physical(path);
        byte[] label = Encoding.UTF8.GetBytes(path);
        if (_exists(name))
        {
            if (_read(name) is not { } previous || !previous.AsSpan().SequenceEqual(label))
                throw new InvalidDataException("Account storage name conflict: " + path);
        }
        else Put(name, label);
        Put(data, bytes);
    }
    internal void Delete(string path)
    {
        void Remove(string key) { if (!_delete(key)) throw new IOException("Game storage refused to delete " + key); }
        if (Direct(path)) { Remove(path); return; }
        var (data, name) = Physical(path);
        Remove(data);
        Remove(name);
    }

    internal IEnumerable<string> Files(string folder)
    {
        if (Direct(folder))
            foreach (string path in _list(folder))
                if (Parent(path) == folder) yield return path;
        string names = "names/" + DirectoryKey(folder);
        foreach (string key in _list(names))
        {
            if (_read(key) is not { } bytes) throw new IOException("Cannot list account entry " + key);
            string logical = Encoding.UTF8.GetString(bytes);
            var (data, name) = Physical(logical);
            if (Parent(logical) == folder && name == key && _exists(data)) yield return logical;
        }
    }
}
