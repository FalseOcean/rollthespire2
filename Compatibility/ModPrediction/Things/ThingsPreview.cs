using System.Collections.Immutable;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunOperations;
using RolltheSpire2.Ui.Settings;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

// The capture reads a handful of choices on copied cursors. Only the selected
// identities and displayed card attributes survive the main-thread boundary.
internal sealed class ThingsPreview(ModelKey source, string feature, OperationPredictionCategory category)
{
    private readonly List<OperationPreviewRow> _rows = [];
    private readonly List<string> _notes = [];
    private static IUiTextProvider Text => JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);

    internal void Note(string key, params object?[] args) => _notes.Add(Text.Format("operation.things." + key, args));
    internal void Relic(ModelKey? relic)
    {
        if (relic is { IsValid: true } key) Models(OperationPreviewAction.ObtainRelic, [key]);
    }
    internal void Relic(RelicModel? relic)
    {
        if (relic != null) Relic(Key(relic));
    }
    internal void Potions(IEnumerable<PotionModel?> potions, bool choose = false) =>
        Models(choose ? OperationPreviewAction.Choose : OperationPreviewAction.GeneratePotion,
            potions.OfType<PotionModel>().Select(Key));
    internal void Lose(PotionModel? potion)
    {
        if (potion != null) Note("losePotion", potion.Title.GetFormattedText());
    }
    internal void Models(OperationPreviewAction action, IEnumerable<ModelKey> keys)
    {
        var items = keys.ToImmutableArray();
        if (!items.IsEmpty) _rows.Add(new(action, items, [], false));
    }
    internal void Cards(OperationPreviewAction action, IEnumerable<CardModel> cards, bool upgraded = false)
        => Cards(action, cards.Select(c => Describe(c, upgraded)));

    internal void Cards(OperationPreviewAction action, IEnumerable<PredictorCard> cards, string? label = null)
    {
        var drawn = cards.ToImmutableArray();
        if (!drawn.IsEmpty) _rows.Add(new(action, [], drawn, false) { Label = label });
    }

    internal static PredictorCard Describe(CardModel card, bool upgrade = false) =>
        new(Id(card), Key(card), Enum.TryParse<EffectCardType>(card.Type.ToString(), out var type) ? type : EffectCardType.Other,
            card.CurrentUpgradeLevel + (upgrade && card.IsUpgradable ? 1 : 0), card.MaxUpgradeLevel, false,
            card.FloorAddedToDeck ?? 0, card.Enchantment == null ? null : Key(card.Enchantment), card.Enchantment?.Amount ?? 0);

    internal ModOperationSnapshot Freeze()
    {
        var rows = _rows.ToImmutableArray();
        var notes = _notes.ToImmutableArray();
        return new Snapshot(JsonSerializer.Serialize(new { source, rows, notes }), source, feature, category, rows, notes);
    }

    private sealed record Snapshot(string Stamp, ModelKey Source, string Feature, OperationPredictionCategory Category,
        ImmutableArray<OperationPreviewRow> Rows, ImmutableArray<string> Notes) : ModOperationSnapshot(Stamp)
    {
        internal override OperationPreview Predict(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var section = new OperationPreviewSection(Source, Rows, []) { FeatureId = Feature, Category = Category };
            return new(Source, [], [], false, Rows.IsEmpty ? [] : [new([], [section], [], 1, true)], [])
            { Style = OperationDisplayPolicy.A1, Notices = Notes, NoticesAreLocalized = true };
        }
    }
}
