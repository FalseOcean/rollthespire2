using System.Collections;
using System.Reflection;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Infrastructure.ContentNames;

/// <summary>
/// Main-thread-only adapter for the runtime potion display chain:
/// ModelKey -> ModelId -> ModelDb.GetByIdOrNull&lt;PotionModel&gt; -> HoverTip/HoverTips.
/// It never opens the native hover-tip UI and never mutates discovery state.
/// </summary>
internal sealed class RuntimePotionTooltipResolver : IPotionTooltipResolver
{
    private readonly RuntimeContentModels? _models;
    private readonly Type? _potionModelType;
    private readonly PropertyInfo? _hoverTipProperty;
    private readonly PropertyInfo? _hoverTipsProperty;

    public RuntimePotionTooltipResolver()
    {
        try
        {
            _models = RuntimeContentModels.FindLoaded();
            _potionModelType = _models?.ModelType(GameContentKind.Potion);
            _hoverTipProperty = _potionModelType?.GetProperty(
                "HoverTip",
                BindingFlags.Public | BindingFlags.Instance);
            _hoverTipsProperty = _potionModelType?.GetProperty(
                "HoverTips",
                BindingFlags.Public | BindingFlags.Instance);
        }
        catch
        {
            // A missing or incompatible runtime ABI degrades to a name-only tooltip.
        }
    }

    public PotionTooltipSnapshot Resolve(ModelKey potionKey, string fallbackTitle)
    {
        string title = string.IsNullOrWhiteSpace(fallbackTitle) ? potionKey.Entry : fallbackTitle.Trim();
        if (!RuntimeSnapshotThreadGuard.IsMainThread)
        {
            return Missing(potionKey, title, "RuntimePotionTooltipRequiresMainThread");
        }
        if (!potionKey.IsValid)
        {
            return Missing(potionKey, title, "RuntimePotionTooltipInvalidModelKey");
        }

        if (_potionModelType is null ||
            _models?.CanLookUp(GameContentKind.Potion) != true ||
            (_hoverTipProperty is null && _hoverTipsProperty is null))
        {
            return Missing(potionKey, title, "RuntimePotionTooltipAbiUnavailable");
        }

        try
        {
            object? potion = _models.GetById(potionKey, GameContentKind.Potion);
            if (potion is null || !_potionModelType.IsInstanceOfType(potion))
            {
                return Missing(potionKey, title, "RuntimePotionTooltipModelNotFound");
            }

            object? hoverTip = _hoverTipProperty?.GetValue(potion);
            if (hoverTip is null && _hoverTipsProperty?.GetValue(potion) is IEnumerable hoverTips)
            {
                hoverTip = hoverTips.Cast<object?>().FirstOrDefault(value => value is not null);
            }
            if (hoverTip is null)
            {
                return Missing(potionKey, title, "RuntimePotionTooltipHoverTipMissing");
            }

            Type hoverTipType = hoverTip.GetType();
            PropertyInfo? titleProperty = hoverTipType.GetProperty(
                "Title",
                BindingFlags.Public | BindingFlags.Instance);
            PropertyInfo? descriptionProperty = hoverTipType.GetProperty(
                "Description",
                BindingFlags.Public | BindingFlags.Instance);
            if (titleProperty is null || descriptionProperty is null)
            {
                return Missing(potionKey, title, "RuntimePotionTooltipContractUnavailable");
            }

            string? runtimeTitle = titleProperty.GetValue(hoverTip) as string;
            string? runtimeDescription = descriptionProperty.GetValue(hoverTip) as string;
            if (!string.IsNullOrWhiteSpace(runtimeTitle))
            {
                string plainTitle = ItemRules.Plain(runtimeTitle);
                if (plainTitle.Length > 0)
                {
                    title = plainTitle;
                }
            }

            string description = ItemRules.Plain(runtimeDescription ?? string.Empty, out var icons, Godot.TranslationServer.GetLocale());
            return new PotionTooltipSnapshot(
                potionKey,
                title,
                description,
                description.Length > 0,
                description.Length > 0
                    ? "RuntimePotionTooltipHoverTipResolved"
                    : "RuntimePotionTooltipDescriptionEmpty") { Icons = icons };
        }
        catch (Exception ex)
        {
            return Missing(potionKey, title, "RuntimePotionTooltipResolveFailed:" + ex.GetType().Name);
        }
    }

    private static PotionTooltipSnapshot Missing(ModelKey key, string title, string evidence) =>
        new(key, title, string.Empty, false, evidence);
}
