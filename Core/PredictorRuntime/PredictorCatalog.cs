using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Beta109;

namespace RolltheSpire2.Core.PredictorRuntime;

internal sealed record PredictorCatalog(ImmutableArray<NeowEffectCardSnapshot> CharacterCards,
    ImmutableArray<NeowEffectCardSnapshot> ColorlessCards)
{
    public ImmutableArray<PredictorEncounterDefinition> Encounters { get; init; } = [];
    public ImmutableArray<NeowEffectCardSnapshot> AllCharacterCards { get; init; } = [];
    public ImmutableArray<PredictorKaleidoscopePool>? KaleidoscopePools { get; init; }
    public string? KaleidoscopePoolIssue { get; init; }
    public ImmutableArray<PredictorCardDefinition> CardDefinitions { get; init; } = [];
    public ImmutableArray<PredictorCardPool> TransformationPools { get; init; } = [];
    public ImmutableArray<ModelKey> UnlockedCurseCards { get; init; } = [];
    public ImmutableArray<ModelKey> ModifierCurseCards { get; init; } = [];
    public ImmutableArray<PredictorShopRelicOption> ShopRelics { get; init; } = [];
    public ImmutableArray<PredictorCharacterPool> CharacterPools { get; init; } = [];
    public ImmutableArray<ModelKey> ShopGainsBlock { get; init; } = [];
    public ModelKey? CharacterStrikeKey { get; init; }
    public ModelKey? CharacterDefendKey { get; init; }
    public ImmutableArray<ModelKey> EventPetRelics { get; init; } = [];
    public ImmutableArray<ModelKey> StarterRelics { get; init; } = [];
    public ImmutableArray<ModelKey> DustyTomeCards { get; init; } = [];
    public ImmutableArray<ModelKey> TradableRelicTypes { get; init; } = [];

    // Several deck questions are asked for every card at both boundaries of
    // every drawn room. Index the detached catalog once. Identity matters here:
    // a record copy can replace definitions while keeping the same card keys.
    private static readonly ConditionalWeakTable<PredictorCatalog, Dictionary<ModelKey, PredictorCardDefinition>> CardIndexes = new();
    private Dictionary<ModelKey, PredictorCardDefinition> CardIndex => CardIndexes.GetValue(this, static catalog =>
    {
        var index = new Dictionary<ModelKey, PredictorCardDefinition>(catalog.CardDefinitions.Length);
        foreach (var definition in catalog.CardDefinitions) index.TryAdd(definition.Prototype.Key, definition);
        return index;
    });

    internal PredictorCardDefinition? FindCard(ModelKey key) => CardIndex.GetValueOrDefault(key);

    internal PredictorCardDefinition RequireCard(ModelKey key)
    {
        var index = CardIndex;
        if (index.Count == CardDefinitions.Length && index.TryGetValue(key, out var definition)) return definition;
        // Preserve Single's selected-key checks even for an incomplete or
        // ambiguous catalog. A duplicate elsewhere does not invalidate this key.
        return ResolveSingle(CardDefinitions, key);
        static PredictorCardDefinition ResolveSingle(ImmutableArray<PredictorCardDefinition> cards, ModelKey id) =>
            cards.Single(card => card.Prototype.Key == id);
    }

    internal IReadOnlyDictionary<ModelKey, PredictorCardDefinition> UniqueCardDefinitions()
    {
        var index = CardIndex;
        return index.Count == CardDefinitions.Length ? index : CardDefinitions.ToDictionary(d => d.Prototype.Key);
    }
}

internal sealed record PredictorCharacterPool(ModelKey Character, ImmutableArray<ModelKey> Cards, ModelKey? PoolKey = null);

internal sealed record PredictorKaleidoscopePool(string Source, ImmutableArray<NeowEffectCardSnapshot> Cards,
    string? Issue);

internal sealed record PredictorCardDefinition(PredictorCard Prototype, string Rarity, ModelKey TransformationPool,
    bool IsQuest, bool IsStrike, bool IsDefend)
{
    public bool Unplayable { get; init; }
    public bool CostsX { get; init; }
    public bool HasLocalExhaust { get; init; }
    public int CanonicalCost { get; init; }
    public ImmutableArray<PredictorCardLevelMetadata> Levels { get; init; } = [];

    // The live capture stores only level zero for cards whose local cost and
    // keywords never change. Callers still use the actual level for damage,
    // upgrade eligibility, sort order and card identity.
    internal PredictorCardLevelMetadata? CapturedLevel(int upgradeLevel)
    {
        if (Levels.IsDefaultOrEmpty) return null;
        int level = PredictorCardLevelEffects.HasInvariantLevelMetadata(Prototype.Key) ? 0 : upgradeLevel;
        foreach (var item in Levels)
            if (item.UpgradeLevel == level) return item;
        return null;
    }
}
internal sealed record PredictorCardLevelMetadata(int UpgradeLevel, int LocalCost, bool CostsX, bool Unplayable,
    bool LocalExhaust, bool Innate, bool Retain, bool Eternal)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PredictorCardSortValues? SortValues { get; init; }
}
internal sealed record PredictorCardPool(ModelKey Key, ImmutableArray<ModelKey> Cards);

