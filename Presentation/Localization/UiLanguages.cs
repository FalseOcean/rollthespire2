using System.Globalization;
using System.Text.Json;

namespace RolltheSpire2.Presentation.Localization;

public sealed record UiLanguage(string Code, string Locale, string Name, bool Compact = false)
{
    internal CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(Locale);
}

public static class UiLanguages
{
    public static IReadOnlyList<UiLanguage> All { get; } = Load();

    private static IReadOnlyList<UiLanguage> Load()
    {
        using var stream = typeof(UiLanguages).Assembly.GetManifestResourceStream("RolltheSpire2.Texts.languages.json");
        var languages = JsonSerializer.Deserialize<UiLanguage[]>(stream!)!;
        return Array.AsReadOnly(languages);
    }

    public static UiLanguage? Find(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale)) return null;
        string tag = locale.Trim().Replace('_', '-');
        for (int i = 0; i < All.Count; i++)
        {
            var entry = All[i];
            if (tag.Equals(entry.Code, StringComparison.OrdinalIgnoreCase) ||
                tag.Equals(entry.Locale, StringComparison.OrdinalIgnoreCase)) return entry;
        }
        int dash = tag.LastIndexOf('-');
        return dash > 0 ? Find(tag[..dash]) : null;
    }

    public static string Preference(string? value) => Find(value)?.Code ?? "";
    public static string Normalize(string? value) => Find(value)?.Code ?? "en";
    public static string Resolve(string? preference, string gameLocale) => Find(preference)?.Code ?? Normalize(gameLocale);
    public static CultureInfo Culture(string? language) => Find(language)?.Culture ?? CultureInfo.InvariantCulture;
    public static bool Compact(string? language) => Find(language)?.Compact == true;
}
