using RolltheSpire2.Presentation.Localization;
using System.Reflection;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Infrastructure.ContentNames;

/// <summary>
/// Main-thread presentation adapter for game-localized content names. The live
/// game's localized model text is preferred; an unavailable name is displayed as
/// its full stable ID. No game model or localization object is retained.
/// </summary>
internal sealed class RuntimeGameContentNameResolver : IGameContentNameResolver
{
    private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);
    private readonly RuntimeContentModels? _models = RuntimeContentModels.FindLoaded();

    private RuntimeGameContentNameResolver(string languageCode)
    {
        LanguageCode = UiLanguages.Normalize(languageCode);
    }

    public string LanguageCode { get; }

    public static IGameContentNameResolver Create(string languageCode) =>
        new RuntimeGameContentNameResolver(languageCode);

    public string Resolve(ModelKey key, GameContentKind kind)
    {
        string cacheKey = LanguageCode + "|" + key.Serialized + "|" + kind;
        if (_cache.TryGetValue(cacheKey, out string? cached))
        {
            return cached;
        }

        string? runtimeName = null;
        string evidence = key.IsValid
            ? "content-name-runtime-not-resolved"
            : "content-name-invalid-model-key";
        bool runtimeResolved = key.IsValid &&
            TryResolveRuntimeName(key, kind, out runtimeName, out evidence);
        // TryReadLocalizedName already validated the origin of the text. Rechecking
        // its spelling alone would discard real localized titles such as TURBO.
        string resolved = runtimeResolved ? runtimeName! : key.Serialized;

        _cache[cacheKey] = resolved;
        if (!runtimeResolved || SearchOperationalLogPolicy.VerboseTraceEnabled)
        {
            RuntimeLog.Info(
                $"ui1ContentNameResolved={key.Serialized};kind={kind};source={(runtimeResolved ? "game-runtime" : "id-fallback")};evidence={evidence}");
        }
        return resolved;
    }

    private bool TryResolveRuntimeName(
        ModelKey key,
        GameContentKind kind,
        out string? displayName,
        out string evidence)
    {
        displayName = null;
        evidence = "content-name-runtime-unavailable";
        try
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (!CategoryMatches(key.Category, kind))
            {
                evidence = "content-name-category-mismatch";
                return false;
            }
            if (_models?.Database is not { } modelDb)
            {
                evidence = "content-name-modeldb-unavailable";
                return false;
            }

            object? runtimeModel = _models.TryGetById(key, kind);
            if (runtimeModel is not null &&
                ModelMatches(runtimeModel, key, kind) &&
                TryReadLocalizedName(runtimeModel, key, out string? byIdName, out string byIdSource))
            {
                displayName = byIdName;
                evidence = "runtime-model-id:" + runtimeModel.GetType().FullName + "." + byIdSource;
                return true;
            }

            if (kind == GameContentKind.Event &&
                TryResolveCatalogModel(modelDb, "AllEvents", key, kind, out object? catalogEvent) &&
                catalogEvent is not null &&
                TryReadLocalizedName(catalogEvent, key, out string? catalogName, out string catalogSource))
            {
                displayName = catalogName;
                evidence = "catalog:ModelDb.AllEvents:" + catalogEvent.GetType().FullName + "." + catalogSource;
                return true;
            }

            Type[] modelTypes = _models.FindModelTypes(key, kind);
            if (modelTypes.Length == 0)
            {
                evidence = "content-name-model-type-not-found";
                return false;
            }

            var names = new List<(string Name, string Source)>();
            foreach (Type modelType in modelTypes)
            {
                object? model = _models.ResolveByType(modelType, kind);
                if (model is null || !ModelMatches(model, key, kind))
                {
                    continue;
                }

                if (TryReadLocalizedName(model, key, out string? name, out string source))
                {
                    names.Add((name!, model.GetType().FullName + "." + source));
                }
            }

            string[] distinct = names
                .Select(candidate => candidate.Name)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (distinct.Length != 1)
            {
                evidence = distinct.Length == 0
                    ? "content-name-property-not-found"
                    : "content-name-model-ambiguous";
                return false;
            }

            string resolvedDisplayName = distinct[0];
            displayName = resolvedDisplayName;
            evidence = "reflection:" + names.First(candidate =>
                string.Equals(candidate.Name, resolvedDisplayName, StringComparison.Ordinal)).Source;
            return true;
        }
        catch (Exception ex)
        {
            evidence = "content-name-reflection-failed:" + ex.GetType().Name;
            return false;
        }
    }

    private static bool TryReadLocalizedName(
        object model,
        ModelKey key,
        out string? displayName,
        out string source)
    {
        string[] names =
        {
            "Title", "DisplayName", "Name", "CardName", "RelicName", "PotionName", "CharacterName"
        };
        Type type = model.GetType();
        foreach (string name in names)
        {
            PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is not null && property.GetIndexParameters().Length == 0)
            {
                object? value = SafeGet(() => property.GetValue(model));
                if (name == "Title" && value is string title && title == key.Entry &&
                    model is MegaCrit.Sts2.Core.Models.CardModel card &&
                    SafeGet(() => card.TitleLocString.Exists() && card.TitleLocString.GetFormattedText() == title))
                {
                    displayName = title;
                    source = "property:Title:confirmed-card-localization";
                    return true;
                }
                if (TryConvertLocalizedValue(value, key, out displayName))
                {
                    source = "property:" + name;
                    return true;
                }
            }

            FieldInfo? field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field is not null)
            {
                object? value = SafeGet(() => field.GetValue(model));
                if (TryConvertLocalizedValue(value, key, out displayName))
                {
                    source = "field:" + name;
                    return true;
                }
            }
        }

        displayName = null;
        source = string.Empty;
        return false;
    }

    private static bool TryConvertLocalizedValue(object? value, ModelKey key, out string? displayName)
    {
        if (value is string direct && GameContentNameResolutionPolicy.IsUsefulRuntimeName(direct, key))
        {
            displayName = direct.Trim();
            return true;
        }
        if (value is null)
        {
            displayName = null;
            return false;
        }

        string[] methods = { "GetFormattedText", "GetText", "GetLocalizedText", "Localize" };
        foreach (string methodName in methods)
        {
            MethodInfo? method = value.GetType().GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (method is null || method.ReturnType != typeof(string))
            {
                continue;
            }

            object? result = SafeGet(() => method.Invoke(value, null));
            if (result is string text && GameContentNameResolutionPolicy.IsUsefulRuntimeName(text, key))
            {
                displayName = text.Trim();
                return true;
            }
        }

        displayName = null;
        return false;
    }

    private bool TryResolveCatalogModel(
        Type modelDb,
        string catalogPropertyName,
        ModelKey key,
        GameContentKind kind,
        out object? model)
    {
        model = null;
        PropertyInfo? property = modelDb.GetProperty(
            catalogPropertyName,
            BindingFlags.Public | BindingFlags.Static);
        if (property is null)
        {
            return false;
        }

        try
        {
            if (property.GetValue(null) is not System.Collections.IEnumerable models)
            {
                return false;
            }

            foreach (object? candidate in models)
            {
                if (candidate is not null && ModelMatches(candidate, key, kind))
                {
                    model = candidate;
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static bool CategoryMatches(string category, GameContentKind kind) => kind switch
    {
        GameContentKind.Relic => category == BaseGameModelKeys.Categories.Relic,
        GameContentKind.Card => category == BaseGameModelKeys.Categories.Card,
        GameContentKind.Potion => category == BaseGameModelKeys.Categories.Potion,
        GameContentKind.Character => category == BaseGameModelKeys.Categories.Character,
        GameContentKind.Event => category == BaseGameModelKeys.Categories.Event,
        GameContentKind.Ancient => category == BaseGameModelKeys.Categories.Event || category == BaseGameModelKeys.Categories.Ancient,
        GameContentKind.Encounter => category == BaseGameModelKeys.Categories.Encounter,
        GameContentKind.Act => category == BaseGameModelKeys.Categories.Act,
        GameContentKind.Enchantment => category == "ENCHANTMENT",
        GameContentKind.Modifier => category == "MODIFIER",
        _ => false
    };

    private bool ModelMatches(object model, ModelKey key, GameContentKind kind)
    {
        // Type-name matching only locates compatibility candidates; it must not
        // turn a similar spelling or a different category into the requested ID.
        Type? expected = _models?.ModelType(kind);
        if (expected is null || !expected.IsInstanceOfType(model)) return false;
        object? id = SafeGet(() => model.GetType().GetProperty("Id")?.GetValue(model));
        if (id is null) return false;
        string? category = SafeGet(() => id.GetType().GetProperty("Category")?.GetValue(id) as string);
        string? entry = SafeGet(() => id.GetType().GetProperty("Entry")?.GetValue(id) as string);
        return string.Equals(category, key.Category, StringComparison.Ordinal) &&
            string.Equals(entry, key.Entry, StringComparison.Ordinal);
    }

    private static T? SafeGet<T>(Func<T?> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return default;
        }
    }
}
