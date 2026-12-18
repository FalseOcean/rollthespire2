using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Ui.Persistence;

// Curated descriptions are presentation, never a claim of Search/Exact validation.
internal sealed record DeveloperSeedText
{
    public string Zh { get; init; } = "";
    public string En { get; init; } = "";
    // The original fields belong to the persistent DTO. Additional translations
    // are assembly resources and must never enter a saved query or share code.
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<string, string>? Translations { get; init; }

    internal DeveloperSeedText WithTranslations(string group, string id, string field)
    {
        Dictionary<string, string>? values = null;
        foreach (var language in UiLanguages.All)
        {
            if (language.Code is "zh" or "en") continue;
            if (JsonLocalizationCatalog.Entry(group, language.Code, id, field) is { } value)
                (values ??= new())[language.Code] = value.Trim();
        }
        return values is null ? this : this with { Translations = values };
    }

    public string Resolve(string language)
    {
        var code = UiLanguages.Normalize(language);
        if (Translations?.TryGetValue(code, out var value) == true) return value;
        if (code == "zh" && !string.IsNullOrWhiteSpace(Zh)) return Zh.Trim();
        return (string.IsNullOrWhiteSpace(En) ? Zh : En)?.Trim() ?? "";
    }
}

internal sealed record DeveloperSeedDetails
{
    public DeveloperSeedText Title { get; init; } = new();
    public DeveloperSeedText Description { get; init; } = new();
    public DeveloperSeedText Instructions { get; init; } = new();
    public IReadOnlyList<SearchPresetVisualIconRef> Icons { get; init; } = [];

    internal void Validate()
    {
        if (Title is null || Description is null || Instructions is null || Icons is null)
            throw new InvalidDataException("SeedLibraryDeveloperDetailsInvalid");
        if (Icons.Any(icon => icon is null || icon.Kind != SearchPresetVisualIconRef.RelicKind || !icon.TryGetModelKey(out _)))
            throw new InvalidDataException("SeedLibraryDeveloperIconInvalid");
    }
}
