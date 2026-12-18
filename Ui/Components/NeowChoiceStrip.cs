using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Components;

// A disclosure is local to the report. Only a concrete choice/first pickup
// requests a different prediction route.
internal sealed partial class NeowChoiceStrip : VBoxContainer
{
    private readonly IGameIconResolver _icons;

    public NeowChoiceStrip(IGameIconResolver icons)
    {
        _icons = icons;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 5);
    }

    public event Action<ModelKey, string>? SelectionRequested;

    public void Bind(IReadOnlyList<NeowChoiceViewModel> choices, ModelKey selectedRootRelicKey,
        string selectedOpeningRouteId, string missingIconTooltip, bool expanded, bool party, Action toggleDetails, string? previewCaption)
    {
        Clear();
        // Keep the offer targets stable. Rolling or folding extra results changes
        // only the rows below them, never the height of the selectable area.
        var row = new HBoxContainer { CustomMinimumSize = new(0, 56) };
        row.AddThemeConstantOverride("separation", 8);
        AddChild(row);
        foreach (var choice in choices.OrderBy(choice => choice.SlotIndex))
        {
            bool selected = choice.RelicKey == selectedRootRelicKey;
            bool disclosure = NeowPredictedResultPresentationPolicy.HasVisibleResults(choice);
            // A manual switch to Bones uses the same concrete preview order as a fresh report.
            // Never replace a restored order just because the strip was redrawn.
            string route = selected ? selectedOpeningRouteId : DefaultRoute(choice);
            var group = NeowPredictedResultPresentationPolicy.SelectedBonesGroup(choice, route);
            if (group is null && choice.BonesOutcome is { OutcomeGroups.Count: 1 } bones)
                group = bones.OutcomeGroups[0];
            var identity = group is null ? null : BonesIdentity(group);
            var button = AncientOfferTile.Create(_icons, choice.RelicKey, choice.DisplayName,
                choice.BonesOutcome is null ? Preview(choice) : "",
                selected && previewCaption is null, disclosure ? selected && expanded : null, missingIconTooltip,
                party && selected && disclosure ? toggleDetails : null, identity, selected ? previewCaption : null);
            button.Name = "NeowOption" + choice.SlotIndex;
            row.AddChild(button);
            button.Pressed += () =>
            {
                if (selected && disclosure && !party) toggleDetails();
                else SelectionRequested?.Invoke(choice.RelicKey, route);
            };
        }
    }

    private HBoxContainer BonesIdentity(BonesOutcomeGroupViewModel group)
    {
        var row = new HBoxContainer { Name = "BonesIdentity", MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 6);
        foreach (var relic in group.RelicResults) AddIcon(relic.RelicDisplay);
        if (group.FinalCurseDisplay is { } curse)
        {
            row.AddChild(new Control { CustomMinimumSize = new(6, 0), MouseFilter = MouseFilterEnum.Ignore });
            AddIcon(curse);
            var label = MainPanelTheme.Label(curse.DisplayName, Ui1TextRole.Warning);
            label.Name = "BonesFinalCurse";
            label.AddThemeFontSizeOverride("font_size", 15);
            label.MouseFilter = MouseFilterEnum.Ignore;
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(label);
        }
        return row;

        void AddIcon(GameContentDisplayViewModel item)
        {
            var icon = _icons.Resolve(item.ModelKey, item.ContentKind, IconVariant.Small);
            if (icon.Texture is null || icon.IsMissing)
            {
                var fallback = MainPanelTheme.Label(item.DisplayName, Ui1TextRole.Muted);
                fallback.MouseFilter = MouseFilterEnum.Ignore;
                row.AddChild(fallback);
                return;
            }
            row.AddChild(new TextureRect { Texture = icon.Texture, CustomMinimumSize = new(25, 25),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore });
        }
    }

    private static string Preview(NeowChoiceViewModel choice)
    {
        var groups = NeowPredictedResultPresentationPolicy.Filter(choice.RelicKey, choice.EffectGroups);
        return string.Join("  /  ", groups.Select(g => string.Join(" · ", g.OrderedItems
            .OrderBy(item => item.ItemOrder)
            .Select(item => string.IsNullOrWhiteSpace(item.CompactDisplayText) ? item.DisplayText : item.CompactDisplayText))));
    }

    public static bool HasAmbiguousBonesRoutes(NeowChoiceViewModel choice) =>
        choice.BonesOutcome is { } bones &&
        bones.OutcomeGroups.Count(group =>
            group.RelicResults.Count > 0 &&
            !string.IsNullOrWhiteSpace(group.RepresentativeRouteId)) > 1;

    public static bool BonesOrderAffectsResults(NeowChoiceViewModel choice) =>
        choice.BonesOutcome is { } bones &&
        (bones.OverallImpact == AcquisitionOrderImpact.ProvenSensitive ||
         bones.OrderComparisonStatus == OrderComparisonStatus.ProvenSensitive);

    public static bool IsBonesPrimarySelectable(NeowChoiceViewModel choice) =>
            choice.BonesOutcome is not { } bones ||
            !HasAmbiguousBonesRoutes(choice) &&
            (bones.OutcomeGroups.Count <= 1 || choice.OpeningRoutes.Count > 0);

    private static string DefaultRoute(NeowChoiceViewModel choice) =>
        choice.BonesOutcome is { OutcomeGroups.Count: 1 } bones
            ? bones.OutcomeGroups[0].RepresentativeRouteId
            : choice.OpeningRoutes.OrderBy(route => route.RouteOrder).ThenBy(route => route.RouteId, StringComparer.Ordinal)
                .FirstOrDefault()?.RouteId ?? string.Empty;

    private void Clear()
    {
        foreach (Node child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
    }
}
