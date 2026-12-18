using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Components;

// Anchor the effects to their actual source. For Bones these are the two
// contained pickups, while the rolled curse belongs on the choice itself.
internal sealed partial class NeowChoiceDetailPanel : VBoxContainer
{
    private readonly IGameIconResolver _icons;
    private string _offers = "";
    private string _pickFirst = "";
    private string _groupShortFormat = "";
    private string _predictionFailed = "";

    public NeowChoiceDetailPanel(IGameIconResolver icons)
    {
        _icons = icons;
        ApplyLocalization(JsonUiTextProvider.Create("en"));
        Name = "OpeningPredictionDetails";
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 4);
        Visible = false;
    }

    public void ApplyLocalization(IUiTextProvider uiText)
    {
        _offers = JsonUiTextProvider.CreateUi13(uiText.LanguageCode).Get("predictor.opening.offers");
        _pickFirst = uiText.Get(Ui1TextKey.AnalysisNeowPickFirst);
        _groupShortFormat = uiText.Get(Ui1TextKey.AnalysisNeowGroupShort);
        _predictionFailed = uiText.Get(Ui1TextKey.AnalysisPredictionFailed);
    }

    public void Bind(
        NeowChoiceViewModel? choice,
        string selectedOpeningRouteId,
        string missingIconTooltip, Action<string> pickFirst, bool previewOnly)
    {
        Clear();
        if (choice is null)
        {
            Visible = false;
            return;
        }

        if (choice.BonesOutcome is { } bones)
        {
            var group = NeowPredictedResultPresentationPolicy.SelectedBonesGroup(choice, selectedOpeningRouteId);
            // Ambiguous Bones without a selected child route must not silently render
            // the first branch. A proven-equivalent one-group Bones can use that sole
            // canonical group even when restored context did not yet carry its route ID.
            if (group is null && bones.OutcomeGroups.Count == 1)
            {
                group = bones.OutcomeGroups[0];
            }
            if (group is not null)
            {
                AddBones(bones, group, missingIconTooltip, pickFirst, previewOnly);
                if (bones.PlayerChoiceImpact is { } impact)
                {
                    if (bones.OutcomeGroups.Count > 1)
                    {
                        var order = group.RelicResults.Select(relic => relic.SourceRelicKey).ToArray();
                        impact = impact with { RouteSets = impact.RouteSets.Where(set =>
                            set.AcquisitionOrder.SequenceEqual(order)).ToArray() };
                    }
                    if (impact.RouteSets.Count > 0)
                    {
                        var summary = new PlayerChoiceImpactSummaryList(_icons);
                        summary.Bind(impact, missingIconTooltip);
                        AddChild(summary);
                    }
                }
                Visible = GetChildCount() > 0;
                return;
            }

            AddChild(MainPanelTheme.Label(_predictionFailed, Ui1TextRole.Warning, true));
            Visible = true;
            return;
        }

        IReadOnlyList<PredictedEffectGroupViewModel> predictedGroups =
            NeowPredictedResultPresentationPolicy.Filter(choice.RelicKey, choice.EffectGroups);
        if (predictedGroups.Count == 0)
        {
            if (choice.PredictionState == NeowPredictionPresentationState.PredictionUnavailable)
            {
                AddChild(MainPanelTheme.Label(_predictionFailed, Ui1TextRole.Warning, true));
                Visible = true;
                return;
            }
            Visible = false;
            return;
        }

        var row = new HBoxContainer { Name = "OpeningRelicResult" };
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(BuildSourceHeader(choice.RelicDisplay, 30, missingIconTooltip,
            choice.RelicKey.Entry == "LOST_COFFER" ? _offers : null));
        AddEffects(row, predictedGroups, missingIconTooltip);
        AddChild(row);
        Visible = true;
    }

    private void AddBones(BonesOutcomeViewModel bones, BonesOutcomeGroupViewModel group,
        string missingIconTooltip, Action<string> pickFirst, bool previewOnly)
    {
        int index = 0;
        foreach (var relic in group.RelicResults)
        {
            index++;
            if (!NeowPredictedResultPresentationPolicy.NeedsPickupRow(bones, relic)) continue;
            var row = new HBoxContainer { Name = "BonesPickup" + index };
            row.AddThemeConstantOverride("separation", 10);
            var route = bones.OutcomeGroups.Count > 1 ? bones.OutcomeGroups.FirstOrDefault(g =>
                g.RelicResults.FirstOrDefault()?.SourceRelicKey == relic.SourceRelicKey &&
                !string.IsNullOrWhiteSpace(g.RepresentativeRouteId)) : null;
            if (route is not null)
            {
                var number = MainPanelTheme.Label(index.ToString(), Ui1TextRole.Muted);
                number.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                row.AddChild(number);
                var pick = AncientOfferTile.Create(_icons, relic.SourceRelicKey, relic.DisplayName,
                    "", !previewOnly && route.GroupId == group.GroupId, null, missingIconTooltip);
                pick.Name = "PickFirst_" + relic.SourceRelicKey.Entry;
                pick.AccessibilityName = _pickFirst + " " + relic.DisplayName;
                pick.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                pick.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                pick.CustomMinimumSize = new(206, 34);
                pick.Pressed += () => pickFirst(route.RepresentativeRouteId);
                row.AddChild(pick);
            }
            else row.AddChild(BuildSourceHeader(relic.RelicDisplay, 30, missingIconTooltip));
            var groups = NeowPredictedResultPresentationPolicy.Filter(relic.SourceRelicKey, relic.EffectGroups);
            if (groups.Count > 0) AddEffects(row, groups, missingIconTooltip);
            AddChild(row);
        }
        var continuation = NeowPredictedResultPresentationPolicy.Filter(default, group.SharedContinuationGroups);
        if (group.FinalCurseDisplay is null && continuation.Count > 0)
            AddEffects(this, continuation, missingIconTooltip);
        foreach (var warning in group.RouteWarningLabels)
            AddChild(MainPanelTheme.Label("△ " + warning, Ui1TextRole.Warning, true));
    }

    private void AddEffects(Control parent, IReadOnlyList<PredictedEffectGroupViewModel> groups, string missingIconTooltip)
    {
        var effects = new NeowCompactEffectList(_icons, _groupShortFormat);
        effects.Bind(groups, missingIconTooltip);
        parent.AddChild(effects);
    }

    private Control BuildSourceHeader(
        GameContentDisplayViewModel source,
        float iconSize,
        string missingIconTooltip, string? verb = null)
    {
        var row = new HBoxContainer
        {
            Name = "EffectSource",
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Alignment = BoxContainer.AlignmentMode.Begin
        };
        row.AddThemeConstantOverride("separation", 7);

        IconDescriptor descriptor = _icons.Resolve(source.ModelKey, source.ContentKind, IconVariant.Small);
        var iconHost = new Control
        {
            CustomMinimumSize = new Vector2(iconSize, iconSize),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var texture = new TextureRect
        {
            Texture = descriptor.Texture,
            Visible = !descriptor.IsMissing && descriptor.Texture is not null,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        texture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        texture.OffsetLeft = 3f;
        texture.OffsetTop = 3f;
        texture.OffsetRight = -3f;
        texture.OffsetBottom = -3f;
        Label missing = MainPanelTheme.Label(texture.Visible ? string.Empty : "?", Ui1TextRole.Muted, wrap: false);
        missing.HorizontalAlignment = HorizontalAlignment.Center;
        missing.VerticalAlignment = VerticalAlignment.Center;
        missing.MouseFilter = Control.MouseFilterEnum.Ignore;
        missing.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        iconHost.AddChild(texture);
        iconHost.AddChild(missing);
        UiTooltip.BindItem(row, source.ModelKey, source.ContentKind, source.DisplayName,
            texture.Visible ? string.Empty : missingIconTooltip);

        row.AccessibilityName = source.DisplayName;
        Label name = MainPanelTheme.Label(verb ?? source.DisplayName, Ui1TextRole.Body, wrap: false);
        name.CustomMinimumSize = new Vector2(verb is null ? 132f : 0, iconSize);
        name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(iconHost);
        row.AddChild(name);
        return row;
    }

    private void Clear()
    {
        foreach (Node child in GetChildren())
        {
            RemoveChild(child);
            child.QueueFree();
        }
    }
}
