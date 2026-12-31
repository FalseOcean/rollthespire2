using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RolltheSpire2.Infrastructure.Diagnostics;

// Log messages are untrusted text. Keep the typed seed/ordinal/model values
// intact in structured evidence, even when a number resembles a Steam ID.
internal sealed class FeedbackPrivacy
{
    private static readonly Regex SteamAccount = new(@"(?<!\d)7656119\d{10}(?!\d)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex LoggedAccount = new(
        """(?i)(?<prefix>\b(?:steam|account|net)_?id\b["']?\s*[:=]\s*["']?)\d+""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex Secret = new(
        """(?i)(?<prefix>(?:[?&]|\\u0026)(?:[\w.-]*token|api[_-]?key|secret|signature|password|auth|session_?id)=|\b(?:authorization["']?\s*[:=]\s*["']?(?:(?:bearer|basic|token)\s+)?|bearer\s+)|\b(?:password|(?:access|refresh)_?token|token|api[_-]?key)\b["']?\s*[:=]\s*["']?)[^\s&"'<>\]\\]+""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex Cookie = new(@"(?im)(?<prefix>\b(?:cookie|set-cookie)\s*:\s*)[^\r\n]+",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex SensitiveField = new(
        """(?i)"(?:authorization|cookie|set-cookie|token|access_?token|refresh_?token|session_?id|api[_-]?key|password|steam_?id|account_?id|net_?id)"\s*:""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private readonly KeyValuePair<string, string>[] _paths;

    internal FeedbackPrivacy(IReadOnlyDictionary<string, string> paths)
    {
        _paths = paths.Where(pair => !string.IsNullOrWhiteSpace(pair.Key))
            .SelectMany(pair => new[] { pair, new(pair.Key.Replace('\\', '/'), pair.Value),
                new(JsonSerializer.Serialize(pair.Key)[1..^1], pair.Value) })
            .Distinct().OrderByDescending(pair => pair.Key.Length).ToArray();
    }

    private string Paths(string text)
    {
        foreach (var pair in _paths) text = text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
        return text;
    }

    private string Sanitize(string value) => Cookie.Replace(Secret.Replace(Paths(value), "${prefix}<redacted>"), "${prefix}<redacted>");

    internal string Text(string value) => LoggedAccount.Replace(SteamAccount.Replace(Sanitize(value), "0"), "${prefix}0");

    internal string Json(string value, bool input = false)
    {
        // Most multi-megabyte observations need no edits. Do not reformat them.
        string paths = Paths(value);
        if (ReferenceEquals(value, paths) && !Secret.IsMatch(value) && !Cookie.IsMatch(value) &&
            !SensitiveField.IsMatch(value) && !value.Contains("7656119", StringComparison.Ordinal) &&
            !LoggedAccount.IsMatch(value)) return value;
        using var doc = JsonDocument.Parse(value);
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        Write(doc.RootElement, "");
        writer.Flush();
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);

        void Write(JsonElement element, string field)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (var property in element.EnumerateObject())
                    {
                        writer.WritePropertyName(Text(property.Name));
                        if (property.Name.ToLowerInvariant() is "password" or "token" or "access_token" or "refresh_token" or
                            "accesstoken" or "refreshtoken" or "session_id" or "sessionid" or
                            "authorization" or "api_key" or "api-key" or "apikey" or "cookie" or "set-cookie")
                            writer.WriteStringValue("<redacted>");
                        else Write(property.Value, property.Name);
                    }
                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in element.EnumerateArray()) Write(item, field);
                    writer.WriteEndArray();
                    break;
                case JsonValueKind.String:
                    string text = element.GetString()!;
                    bool identity = field.EndsWith("Seed", StringComparison.OrdinalIgnoreCase) ||
                        field.EndsWith("Ordinal", StringComparison.OrdinalIgnoreCase) ||
                        field.EndsWith("Key", StringComparison.OrdinalIgnoreCase) || field is "Seed" or "Id" or "Character";
                    bool diagnostic = field.Contains("Issue", StringComparison.OrdinalIgnoreCase) ||
                        field.Contains("Error", StringComparison.OrdinalIgnoreCase) || field is "Reason" or "Missing" or "Message";
                    writer.WriteStringValue(AccountField(field) ? "0" :
                        identity || input && !diagnostic ? Sanitize(text) : Text(text));
                    break;
                case JsonValueKind.Number when AccountField(field):
                    writer.WriteNumberValue(0);
                    break;
                default:
                    element.WriteTo(writer);
                    break;
            }
        }

        static bool AccountField(string field) => field.ToLowerInvariant() is
            "steamid" or "steam_id" or "accountid" or "account_id" or "netid" or "net_id";
    }
}
