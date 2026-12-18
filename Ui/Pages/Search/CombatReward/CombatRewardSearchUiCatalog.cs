using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Search.CombatReward;

internal sealed partial record CombatRewardSearchUiCatalog(
    RuntimeProfileId ProfileId,
    IReadOnlyList<ModelKey> CardCandidates,
    IReadOnlyList<ModelKey> PotionCandidates,
    IReadOnlyDictionary<ModelKey, RelicPickerCategory> CardCategories,
    IReadOnlyDictionary<ModelKey, RelicPickerCategory> PotionCategories,
    bool CardCatalogAvailable,
    bool PotionCatalogAvailable,
    string EvidenceCode)
{
    public IReadOnlyDictionary<ModelKey, CardPickerCandidateMetadata> CardPickerMetadata { get; init; } =
        new Dictionary<ModelKey, CardPickerCandidateMetadata>(ModelKeyComparer.Instance);
    public IReadOnlySet<ModelKey> MultiplayerOnlyCards { get; init; } = new HashSet<ModelKey>(ModelKeyComparer.Instance);
    public bool CardSupportModelAvailable { get; init; }
    public bool CardSupportProofAvailable { get; init; }

    public CardPickerContext CreateCardPickerContext(string sourceId, IReadOnlyList<ModelKey>? candidates = null) => new(
        candidates ?? CardCandidates,
        CardPickerMetadata,
        AllowCharacterFilter: true,
        SourceId: sourceId);

    public static CombatRewardSearchUiCatalog Empty(
        RuntimeProfileId profileId,
        string evidenceCode) => new(
            profileId,
            Array.Empty<ModelKey>(),
            Array.Empty<ModelKey>(),
            new Dictionary<ModelKey, RelicPickerCategory>(ModelKeyComparer.Instance),
            new Dictionary<ModelKey, RelicPickerCategory>(ModelKeyComparer.Instance),
            false,
            false,
            evidenceCode);

    public static CombatRewardSearchUiCatalog FromAuthority(
        RuntimeProfileId profileId,
        NeowEffectAuthoritySnapshot? authority,
        bool includeMultiplayerOnly = false,
        ModelKey? characterKey = null,
        CustomRunSearchConfig? config = null)
    {
        if (authority is null)
        {
            return Empty(profileId, "combat-reward-ui-effect-authority-missing");
        }

        var picker = CardPickerMetadataCapture.Rewards(authority, characterKey, includeMultiplayerOnly, config);
        ModelKey[] cards = picker.Metadata.Keys.ToArray();

        var potionCategories = CombatRewardPoolRules.Potions(authority.PotionPool ?? [], includeMultiplayerOnly)
            .Where(potion => potion.PotionKey.IsValid && potion.PotionKey.Category == BaseGameModelKeys.Categories.Potion)
            .DistinctBy(potion => potion.PotionKey)
            .ToDictionary(potion => potion.PotionKey, potion => PotionCategory(potion.Rarity));
        ModelKey[] potions = potionCategories.Keys.ToArray();
        var cardCategories = picker.Metadata.ToDictionary(pair => pair.Key, pair => CardCategory(pair.Value.Rarity));

        bool cardAvailable = cards.Length > 0;
        bool standardCards = config?.Modifiers.Length is not > 0;
        bool potionAvailable = potions.Length > 0;
        string precision = standardCards && !authority.RewardCardOptionsUnobserved && authority.CharacterRewardPoolExact && authority.PotionPoolExact
            ? "exact"
            : "partial";

        return new CombatRewardSearchUiCatalog(
            profileId,
            cards,
            potions,
            cardCategories,
            potionCategories,
            cardAvailable,
            potionAvailable,
            $"combat-reward-ui-runtime-catalog:{precision}")
        {
            CardSupportModelAvailable = standardCards && !authority.RewardCardOptionsUnobserved && cardAvailable && RuntimeProfilePolicies.UsesBeta110SharedAlgorithms(profileId),
            // HasExactCharacterRewardPool also admits best-effort Mod models. The
            // raw capture flags, not that admission property, authorize exclusions.
            CardSupportProofAvailable = standardCards && !authority.RewardCardOptionsUnobserved && authority.HasCapturedIdentityFoundation &&
                authority.CharacterRewardPoolExact && authority.CharacterRewardHooksNoOpExact &&
                RuntimeProfilePolicies.UsesBeta110SharedAlgorithms(profileId),
            MultiplayerOnlyCards = picker.MultiplayerOnly,
            CardPickerMetadata = picker.Metadata
        };
    }

    private static RelicPickerCategory CardCategory(EffectCardRarity rarity) => rarity switch
    {
        EffectCardRarity.Common => RelicPickerCategory.Common,
        EffectCardRarity.Uncommon => RelicPickerCategory.Uncommon,
        EffectCardRarity.Rare => RelicPickerCategory.Rare,
        _ => RelicPickerCategory.Other
    };

    private static RelicPickerCategory PotionCategory(EffectPotionRarity rarity) => rarity switch
    {
        EffectPotionRarity.Common => RelicPickerCategory.Common,
        EffectPotionRarity.Uncommon => RelicPickerCategory.Uncommon,
        EffectPotionRarity.Rare => RelicPickerCategory.Rare,
        _ => RelicPickerCategory.Other
    };
}
