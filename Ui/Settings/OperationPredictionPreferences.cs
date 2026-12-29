using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace RolltheSpire2.Ui.Settings;

internal enum OperationTier { Off, Fair, Full }

internal enum OperationPredictionCategory
{
    RewardReroll,
    RewardSacrifice,
    ShopRestock,
    CardTransform,
    RelicEffect,
    EventOption,
    PotionResult,
    TopBar
}

[JsonConverter(typeof(JsonStringEnumConverter<OperationPredictionMode>))]
internal enum OperationPredictionMode { Auto, On, Off }

internal sealed record OperationPredictionPreferences
{
    // Stored independently of UI density. Old enabled profiles keep their explicit exclusions
    // until a tier is chosen. A fresh tier always starts with automatic RF de-duplication.
    public bool FairOnly { get; init; }

    // Categories are batch commands over leaves, never inherited defaults.
    public ImmutableDictionary<string, OperationPredictionMode> Entries { get; init; } =
        ImmutableDictionary.Create<string, OperationPredictionMode>(StringComparer.Ordinal);

    internal OperationPredictionMode Get(string id)
    {
        // These observations require entering a different room, winning a fight
        // (which creates a new checkpoint), or spending resources in a later room.
        if (FairOnly && id.StartsWith("extra:next-", StringComparison.Ordinal)) return OperationPredictionMode.Off;
        if (FairOnly && id is "extra:combat-potion-drop" or "extra:event-combat" or
            "extra:frond-belt" or "extra:brew-route") return OperationPredictionMode.Off;
        return Entries.TryGetValue(id, out var mode) ? mode : OperationPredictionMode.Auto;
    }

    internal OperationPredictionMode? GetAllMode()
    {
        var modes = OperationPredictionCatalog.Entries.Select(entry => Get(entry.Id)).Distinct().Take(2).ToArray();
        return modes.Length == 1 ? modes[0] : null;
    }

    internal OperationPredictionPreferences WithAll(OperationPredictionMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var updated = this;
        foreach (var entry in OperationPredictionCatalog.Entries) updated = updated.With(entry.Id, mode);
        return updated;
    }

    internal OperationPredictionMode Get(OperationPredictionCategory category)
    {
        var modes = OperationPredictionCatalog.ForCategory(category).Select(entry => Get(entry.Id)).Distinct().Take(2).ToArray();
        return modes.Length == 1 ? modes[0] : OperationPredictionMode.Auto;
    }

    internal OperationPredictionPreferences With(string id, OperationPredictionMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        return this with { Entries = mode == OperationPredictionMode.Auto ? Entries.Remove(id) : Entries.SetItem(id, mode) };
    }

    internal OperationPredictionPreferences With(OperationPredictionCategory category, OperationPredictionMode mode)
    {
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var updated = this;
        foreach (var entry in OperationPredictionCatalog.ForCategory(category)) updated = updated.With(entry.Id, mode);
        return updated;
    }

    internal OperationPredictionPreferences Normalize() => this with
    {
        Entries = (Entries ?? ImmutableDictionary<string, OperationPredictionMode>.Empty)
            .Remove("extra:philosopher-order")
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && Enum.IsDefined(pair.Value) && pair.Value != OperationPredictionMode.Auto)
            .ToImmutableDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
    };
}
