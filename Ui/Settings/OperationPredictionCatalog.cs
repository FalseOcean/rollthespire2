using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Ui.Settings;

internal sealed record OperationPredictionEntry(string Id, OperationPredictionCategory Category,
    ModelKey? Source = null, bool IsSupplement = false, string? NameKey = null);

// Product-owned inventory of existing operation previews, independent of RF.
// Sources follow admitted event scenes and the hidden outputs of relic obtains,
// card-reward hooks and rest effects. Public-only obtain text is not a preview.
internal static class OperationPredictionCatalog
{
    internal const string BlitzTransform = "shop:blitz-transform";
    internal static readonly ImmutableArray<OperationPredictionEntry> Entries = Build();
    internal static readonly ImmutableDictionary<string, OperationPredictionEntry> ById =
        Entries.ToImmutableDictionary(entry => entry.Id, StringComparer.Ordinal);
    internal static IEnumerable<OperationPredictionEntry> ForCategory(OperationPredictionCategory category) =>
        Entries.Where(entry => entry.Category == category);
    internal static string ForSource(ModelKey source) => source.Category.ToLowerInvariant() + ":" + source.Entry;

    private static ImmutableArray<OperationPredictionEntry> Build()
    {
        var entries = ImmutableArray.CreateBuilder<OperationPredictionEntry>();
        void Named(string id, OperationPredictionCategory category, bool supplement = false) =>
            entries.Add(new(id, category, IsSupplement: supplement, NameKey: "settings.operation.entry." + id));
        void Sources(string kind, OperationPredictionCategory category, params string[] sources)
        {
            foreach (string source in sources)
            {
                var key = new ModelKey(kind, source);
                entries.Add(new(ForSource(key), category, key));
            }
        }
        Named("reward:reroll", OperationPredictionCategory.RewardReroll);
        Named("extra:reroll-sequence", OperationPredictionCategory.RewardReroll, true);
        Named("reward:sacrifice", OperationPredictionCategory.RewardSacrifice);
        Named("extra:sacrifice-sequence", OperationPredictionCategory.RewardSacrifice, true);
        Named("shop:restock", OperationPredictionCategory.ShopRestock);
        if (MerchantRuntimeBinding.BlitzCardTransform != null)
            Named(BlitzTransform, OperationPredictionCategory.CardTransform);
        Named("extra:conditional-restock", OperationPredictionCategory.ShopRestock, true);
        Named("extra:restock-whetstone", OperationPredictionCategory.ShopRestock, true);
        Sources("RELIC", OperationPredictionCategory.CardTransform,
            "NEW_LEAF", "ASTROLABE", "PANDORAS_BOX", "LEAFY_POULTICE");
        Named("extra:transform-effects", OperationPredictionCategory.CardTransform, true);
        Sources("RELIC", OperationPredictionCategory.RelicEffect,
            "ALCHEMICAL_COFFER", "ARCANE_SCROLL", "BEAUTIFUL_BRACELET", "CALLING_BELL", "CAULDRON",
            "DISTINGUISHED_CAPE", "FRAGRANT_MUSHROOM", "FUR_COAT", "GLASS_EYE", "HEFTY_TABLET", "KALEIDOSCOPE",
            "LARGE_CAPSULE", "LEAD_PAPERWEIGHT", "LOST_COFFER", "MASSIVE_SCROLL", "NEOWS_BONES",
            "ORRERY", "PHIAL_HOLSTER", "SAND_CASTLE", "SCROLL_BOXES", "SEA_GLASS", "SMALL_CAPSULE",
            "TOY_BOX", "WAR_PAINT", "WHETSTONE", "SILKEN_TRESS", "WING_CHARM", "FRESNEL_LENS",
            "GLITTER", "LAVA_LAMP", "MOLTEN_EGG", "TOXIC_EGG", "FROZEN_EGG", "SILVER_CRUCIBLE",
            "WAR_HAMMER", "FISHING_ROD", "PAELS_TOOTH", "DELICATE_FROND",
            "DREAM_CATCHER", "TINY_MAILBOX", "SHOVEL");
        entries.AddRange(RolltheSpire2.Compatibility.ModPrediction.ModOperationPredictions.Settings);
        Named("extra:frond-belt", OperationPredictionCategory.RelicEffect, true);
        Named("extra:combat-potion-drop", OperationPredictionCategory.PotionResult);
        Named("extra:next-rooms", OperationPredictionCategory.TopBar);
        Named("extra:next-monster", OperationPredictionCategory.TopBar);
        Named("extra:next-elite", OperationPredictionCategory.TopBar);
        Named("extra:next-unknown", OperationPredictionCategory.TopBar);
        Named("extra:next-chest", OperationPredictionCategory.TopBar);
        Named("extra:next-shop", OperationPredictionCategory.TopBar);
        Named("extra:next-ancient", OperationPredictionCategory.TopBar);
        Named("extra:next-boss", OperationPredictionCategory.TopBar);
        Named("extra:obtain-chain", OperationPredictionCategory.RelicEffect, true);
        Sources("EVENT", OperationPredictionCategory.EventOption, EventOperationForecast.InteractiveSources.ToArray());
        Named("extra:event-continuation", OperationPredictionCategory.EventOption, true);
        Named("extra:event-combat", OperationPredictionCategory.EventOption, true);
        Sources("POTION", OperationPredictionCategory.PotionResult,
            "ATTACK_POTION", "SKILL_POTION", "POWER_POTION", "COLORLESS_POTION", "COSMIC_CONCOCTION", "OROBIC_ACID", "ENTROPIC_BREW",
            "BOTTLED_SONG");
        Named("extra:brew-route", OperationPredictionCategory.PotionResult, true);
        Named("extra:potion-order", OperationPredictionCategory.PotionResult, true);
        Named("extra:potion-inventory", OperationPredictionCategory.PotionResult, true);
        return entries.ToImmutable();
    }
}
