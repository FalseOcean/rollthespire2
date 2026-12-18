using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.InRunConsole;

internal sealed partial class InRunConsolePanel
{
    private readonly RuntimeCardTooltipResolver _contentCardTooltipResolver = new();
    private AnchoredTooltipHost? _contentTooltipHost;

    // The overlay owns this host alongside the scaled panel, in its CanvasLayer.
    // Keeping it outside every clipped tile/scroll also keeps viewport positions
    // in the same coordinate system used by AnchoredTooltipHost.
    internal void AttachContentTooltips(Control surface)
    {
        _contentTooltipHost = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(),
            new RuntimePotionTooltipResolver(), _contentCardTooltipResolver);
        _contentTooltipHost.EnergyCharacter = () => ConsoleActions.GetLocalPlayer() is { } player
            ? KeyOf(player.Character) : null;
        surface.AddChild(_contentTooltipHost);
        _contentTooltipHost.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        UiTooltip.AttachScope(this, _contentTooltipHost, surface);
        VisibilityChanged += () => { if (!IsVisibleInTree()) DismissContentTooltip(); };
        TreeExiting += DismissContentTooltip;
    }

    internal void DismissContentTooltip() => UiTooltip.DismissScope(this);

    private void BindContentTooltip(Control tile, AbstractModel model, string title)
    {
        GameContentKind? kind = model switch
        {
            RelicModel => GameContentKind.Relic,
            PotionModel => GameContentKind.Potion,
            CardModel => GameContentKind.Card,
            EventModel and not AncientEventModel => GameContentKind.Event,
            EncounterModel => GameContentKind.Encounter,
            _ => null
        };
        if (kind is null) return;
        if (model is EncounterModel || model is EventModel and not AncientEventModel)
            UiTooltip.BindPreview(tile, title);
        else if (_holdings.ButtonPressed && model is CardModel instance)
            UiTooltip.BindPreview(tile, title, () => HeldCardPreview(instance, title));
        else
            UiTooltip.BindItem(tile, KeyOf(model), kind.Value, title);
    }

    private UiTooltip.Preview HeldCardPreview(CardModel card, string fallbackTitle)
    {
        string title = fallbackTitle;
        string metadata = string.Empty;
        string rules = string.Empty;
        ItemIcon[] icons = [];
        try
        {
            metadata = CardInstanceDetails(card);
            title = card.Title;
            // The shared resolver accepts only ModelKey and therefore describes
            // the canonical card. Read the bound instance's official formatter
            // for upgraded/enchantment rules; never substitute canonical rules
            // if instance formatting fails. Preserve the resolver's mod-hook scope.
            if (card.GetType().Assembly == typeof(CardModel).Assembly)
                rules = ItemRules.Plain(card.GetDescriptionForPile(PileType.None, null), out icons, Godot.TranslationServer.GetLocale());
        }
        catch (Exception ex)
        {
            RuntimeLog.WarnException($"inRunConsoleCardTooltipFailed=true;card={card.Id}", ex);
        }
        return new(title, metadata, rules, icons);
    }
}
