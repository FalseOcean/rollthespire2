using System.Reflection;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Presentation.ContentNames;

namespace RolltheSpire2.Infrastructure.ContentNames;

/// <summary>
/// Main-thread-only adapter for the audited runtime chain:
/// ModelKey -> ModelId -> ModelDb.GetByIdOrNull&lt;RelicModel&gt; -> RelicModel.HoverTip.
/// It never creates mutable relics and never invokes the game's native hover-tip UI.
/// </summary>
internal sealed class RuntimeRelicTooltipResolver : IRelicTooltipResolver
{
    private readonly RuntimeContentModels? _models;
    private readonly Type? _relicModelType;
    private readonly PropertyInfo? _hoverTipProperty;
    private readonly PropertyInfo? _hoverTipTitleProperty;
    private readonly PropertyInfo? _hoverTipDescriptionProperty;

    public RuntimeRelicTooltipResolver()
    {
        try
        {
            _models = RuntimeContentModels.FindLoaded();
            _relicModelType = _models?.ModelType(GameContentKind.Relic);
            _hoverTipProperty = _relicModelType?.GetProperty(
                "HoverTip",
                BindingFlags.Public | BindingFlags.Instance);
            Type? hoverTipType = _hoverTipProperty?.PropertyType;
            _hoverTipTitleProperty = hoverTipType?.GetProperty(
                "Title",
                BindingFlags.Public | BindingFlags.Instance);
            _hoverTipDescriptionProperty = hoverTipType?.GetProperty(
                "Description",
                BindingFlags.Public | BindingFlags.Instance);
        }
        catch
        {
            // A missing or incompatible runtime ABI degrades to a name-only tooltip.
        }
    }

    public RelicTooltipSnapshot Resolve(ModelKey relicKey, string fallbackTitle)
    {
        string title = string.IsNullOrWhiteSpace(fallbackTitle) ? relicKey.Entry : fallbackTitle.Trim();
        if (!RuntimeSnapshotThreadGuard.IsMainThread)
        {
            return Missing(relicKey, title, "RuntimeRelicTooltipRequiresMainThread");
        }
        if (!relicKey.IsValid)
        {
            return Missing(relicKey, title, "RuntimeRelicTooltipInvalidModelKey");
        }

        if (_relicModelType is null ||
            _models?.CanLookUp(GameContentKind.Relic) != true ||
            _hoverTipProperty is null ||
            _hoverTipTitleProperty is null ||
            _hoverTipDescriptionProperty is null)
        {
            return Missing(relicKey, title, "RuntimeRelicTooltipAbiUnavailable");
        }

        try
        {
            object? relic = _models.GetById(relicKey, GameContentKind.Relic);
            if (relic is null || !_relicModelType.IsInstanceOfType(relic))
            {
                return Missing(relicKey, title, "RuntimeRelicTooltipModelNotFound");
            }

            object? hoverTip = _hoverTipProperty.GetValue(relic);
            if (hoverTip is null)
            {
                return Missing(relicKey, title, "RuntimeRelicTooltipHoverTipMissing");
            }

            string? runtimeTitle = _hoverTipTitleProperty.GetValue(hoverTip) as string;
            string? runtimeDescription = _hoverTipDescriptionProperty.GetValue(hoverTip) as string;
            if (!string.IsNullOrWhiteSpace(runtimeTitle))
            {
                string plainTitle = ItemRules.Plain(runtimeTitle);
                if (plainTitle.Length > 0)
                {
                    title = plainTitle;
                }
            }

            string description = ItemRules.Plain(runtimeDescription ?? string.Empty, out var icons, Godot.TranslationServer.GetLocale());
            return new RelicTooltipSnapshot(
                relicKey,
                title,
                description,
                description.Length > 0,
                description.Length > 0
                    ? "RuntimeRelicTooltipHoverTipResolved"
                    : "RuntimeRelicTooltipDescriptionEmpty") { Icons = icons };
        }
        catch (Exception ex)
        {
            return Missing(relicKey, title, "RuntimeRelicTooltipResolveFailed:" + ex.GetType().Name);
        }
    }

    private static RelicTooltipSnapshot Missing(ModelKey key, string title, string evidence) =>
        new(key, title, string.Empty, false, evidence);
}
