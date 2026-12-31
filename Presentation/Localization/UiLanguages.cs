using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace RolltheSpire2.Presentation.Localization;

public sealed record UiLanguage(string Code, string Locale, string Name, bool Compact = false)
{
    public string? GameCode { get; init; }
    internal CultureInfo Culture { get; } = ResolveCulture(Locale);

    private static CultureInfo ResolveCulture(string locale)
    {
        try { return CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }
}

public static class UiLanguages
{
    public static IReadOnlyList<UiLanguage> All { get; } = Load();

    private static IReadOnlyList<UiLanguage> Load()
    {
        using var stream = OpenText("RolltheSpire2.Texts.languages.json");
        var languages = JsonSerializer.Deserialize<UiLanguage[]>(stream!)!;
        return Array.AsReadOnly(languages);
    }

    // The caller owns the stream. Only the requested UI file, article or chapter is inflated.
    internal static Stream? OpenText(string resourceName)
    {
        var compressed = typeof(UiLanguages).Assembly.GetManifestResourceStream(resourceName + ".gz");
        return compressed is null ? null : new GZipStream(compressed, CompressionMode.Decompress);
    }

    // The build converts directory names to identifiers, e.g. es-419 -> es_419.
    // Loose files, saved preferences and public codes retain their hyphens.
    internal static string ResourcePrefix(string code) => "RolltheSpire2.Texts." + code.Replace('-', '_') + ".";

    private static readonly Dictionary<string, UiLanguage> Tags = BuildTags();

    private static Dictionary<string, UiLanguage> BuildTags()
    {
        var tags = new Dictionary<string, UiLanguage>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in All)
        {
            tags[entry.Code] = tags[entry.Locale] = entry;
            if (entry.GameCode is { } game) tags[game] = entry;
        }
        return tags;
    }

    public static UiLanguage? Find(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale)) return null;
        string tag = locale.Trim().Replace('_', '-');
        while (true)
        {
            if (Tags.TryGetValue(tag, out var match)) return match;
            string? alias = tag.ToLowerInvariant() switch
            {
                "zh-hk" or "zh-mo" or "zh-cht" => "zh-Hant",
                "es" => "es-ES",
                "es-latam" or "es-mx" or "es-ar" or "es-bo" or "es-cl" or "es-co" or "es-cr" or
                "es-cu" or "es-do" or "es-ec" or "es-gt" or "es-hn" or "es-ni" or "es-pa" or
                "es-pe" or "es-pr" or "es-py" or "es-sv" or "es-us" or "es-uy" or "es-ve" => "es-419",
                "pt" or "por" => "pt-BR",
                _ => null
            };
            if (alias is not null) return Tags.GetValueOrDefault(alias);
            int dash = tag.LastIndexOf('-');
            if (dash <= 0) return null;
            tag = tag[..dash];
        }
    }

    public static string Preference(string? value) => Find(value)?.Code ?? "";
    public static string Normalize(string? value) => Find(value)?.Code ?? "en";
    public static string Resolve(string? preference, string gameLocale) => Find(preference)?.Code ?? Normalize(gameLocale);
    public static CultureInfo Culture(string? language) => Find(language)?.Culture ?? CultureInfo.InvariantCulture;
    public static bool Compact(string? language) => Find(language)?.Compact == true;
}
