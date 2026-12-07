using System.Reflection;
using System.Runtime.CompilerServices;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Infrastructure.ContentNames;

/// <summary>Immutable CLR bindings shared by presentation adapters for one loaded game assembly.
/// Model registrations, localized values and Godot resources are read by the caller at display time.</summary>
internal sealed class RuntimeContentModels
{
    private static readonly ConditionalWeakTable<Assembly, RuntimeContentModels> Bindings = new();
    private readonly Dictionary<GameContentKind, MethodInfo> _byId = new();
    private readonly ConstructorInfo? _modelId;
    private Type[]? _types;

    internal Assembly Game { get; }
    internal Type? Database { get; }

    internal static RuntimeContentModels? FindLoaded() => For(AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, "sts2", StringComparison.OrdinalIgnoreCase)));

    internal static RuntimeContentModels? For(Assembly? game) => game is null ? null :
        Bindings.GetValue(game, static assembly => new RuntimeContentModels(assembly));

    private RuntimeContentModels(Assembly game)
    {
        Game = game;
        Database = game.GetType("MegaCrit.Sts2.Core.Models.ModelDb");
        Type? id = game.GetType("MegaCrit.Sts2.Core.Models.ModelId");
        _modelId = id?.GetConstructor([typeof(string), typeof(string)]);
        if (Database is null || _modelId is null) return;

        var methods = Database.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.Name == "GetByIdOrNull" && method.IsGenericMethodDefinition &&
                method.GetGenericArguments().Length == 1 &&
                method.GetParameters() is [var parameter] && parameter.ParameterType == id).ToArray();
        if (methods.Length != 1) return;
        foreach (var kind in Enum.GetValues<GameContentKind>())
        {
            if (ModelType(kind) is not { } type) continue;
            try { _byId[kind] = methods[0].MakeGenericMethod(type); }
            catch (ArgumentException) { /* This version does not accept that model kind. */ }
        }
    }

    internal Type? ModelType(GameContentKind kind) =>
        Game.GetType("MegaCrit.Sts2.Core.Models." + (kind == GameContentKind.Ancient ? "AncientEvent" : kind.ToString()) + "Model");

    internal bool CanLookUp(GameContentKind kind) => _byId.ContainsKey(kind);

    // Tooltip adapters retain invocation failures as part of their evidence.
    internal object? GetById(ModelKey key, GameContentKind kind) => _byId.TryGetValue(kind, out var method)
        ? method.Invoke(null, [_modelId!.Invoke([key.Category, key.Entry])]) : null;

    // Name and texture adapters can still resolve through an older catalog or CLR type.
    internal object? TryGetById(ModelKey key, GameContentKind kind)
    {
        try { return GetById(key, kind); }
        catch (Exception) { return null; }
    }

    internal IReadOnlyList<Type> LoadableTypes()
    {
        if (_types is not null) return _types;
        try { return _types = Game.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return ex.Types.OfType<Type>().ToArray(); }
    }

    internal Type[] FindModelTypes(ModelKey key, GameContentKind kind)
    {
        string normalized = NormalizeIdentityToken(key.Entry);
        return LoadableTypes().Where(type => !type.IsAbstract &&
            type.FullName?.Contains(".Models.", StringComparison.Ordinal) == true &&
            ModelTypeMatches(type.Name, normalized, kind)).ToArray();
    }

    internal object? ResolveByType(Type modelType, GameContentKind kind)
    {
        string preferredMethod = kind switch
        {
            GameContentKind.Relic => "Relic",
            GameContentKind.Character => "Character",
            GameContentKind.Potion => "Potion",
            GameContentKind.Card => "Card",
            GameContentKind.Event => "Event",
            GameContentKind.Ancient => "AncientEvent",
            GameContentKind.Encounter => "Encounter",
            GameContentKind.Act => "Act",
            GameContentKind.Enchantment => "Enchantment",
            GameContentKind.Modifier => "Modifier",
            _ => string.Empty
        };
        MethodInfo[] candidates = Database!.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.IsGenericMethodDefinition && method.GetParameters().Length == 0)
            .OrderByDescending(method => string.Equals(method.Name, preferredMethod, StringComparison.Ordinal))
            .ThenBy(method => method.Name, StringComparer.Ordinal)
            .ToArray();
        foreach (MethodInfo method in candidates)
        {
            try
            {
                object? model = method.MakeGenericMethod(modelType).Invoke(null, null);
                if (modelType.IsInstanceOfType(model)) return model;
            }
            catch (Exception) { /* Other generic accessors can reject this model category. */ }
        }
        return null;
    }

    private static bool ModelTypeMatches(string typeName, string normalizedEntry, GameContentKind kind)
    {
        string normalizedType = NormalizeIdentityToken(typeName);
        if (string.Equals(normalizedType, normalizedEntry, StringComparison.Ordinal))
        {
            return true;
        }
        string[] suffixes = kind switch
        {
            GameContentKind.Character => new[] { "CHARACTER", "CHARACTERMODEL", "MODEL" },
            GameContentKind.Relic => new[] { "RELIC", "RELICMODEL", "MODEL" },
            GameContentKind.Card => new[] { "CARD", "CARDMODEL", "MODEL" },
            GameContentKind.Potion => new[] { "POTION", "POTIONMODEL", "MODEL" },
            GameContentKind.Event => new[] { "EVENT", "EVENTMODEL", "MODEL" },
            GameContentKind.Act => new[] { "ACT", "ACTMODEL", "MODEL" },
            _ => new[] { "MODEL" }
        };
        return suffixes.Any(suffix =>
            string.Equals(normalizedType, normalizedEntry + suffix, StringComparison.Ordinal));
    }

    internal static string NormalizeIdentityToken(string value)
    {
        Span<char> buffer = stackalloc char[value.Length];
        int length = 0;
        foreach (char character in value)
        {
            if (!char.IsLetterOrDigit(character))
            {
                continue;
            }
            buffer[length++] = char.ToUpperInvariant(character);
        }
        return new string(buffer[..length]);
    }
}
