using Godot;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Tooltips;

internal sealed partial class AnchoredTooltipHost : Control
{
    private const float AnchorGap = 16f;
    private const float ViewportMargin = 8f;
    private const float DetailedTooltipWidth = 380f;
    private const float ShortTextTooltipWidth = 180f;
    private const float TooltipPanelMargin = 12f;

    internal bool PreferVerticalPlacement { get; init; }

    // Resolve at hover time. A single shell can switch character or party seat
    // without recreating its tooltip host.
    internal Func<ModelKey?>? EnergyCharacter { get; set; }

    private readonly IRelicTooltipResolver _relicResolver;
    private readonly IPotionTooltipResolver _potionResolver;
    private readonly ICardTooltipResolver _cardResolver;
    private readonly PanelContainer _panel;
    private readonly Label _title;
    private readonly Label _metadata;
    private readonly MarginContainer _rulesMargin;
    private readonly MarginContainer _customMargin;
    private readonly Label _description;
    private readonly RichTextLabel _inlineRules = new()
    {
        FitContent = true,
        ScrollActive = false,
        BbcodeEnabled = false,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        MouseFilter = MouseFilterEnum.Ignore,
        Visible = false
    };
    private Control? _anchor;
    private int _showGeneration;
    private float _pendingPreferredWidth = DetailedTooltipWidth;

    internal static AnchoredTooltipHost CreateDefault() => new(new RuntimeRelicTooltipResolver(),
        new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());

    public AnchoredTooltipHost(
        IRelicTooltipResolver relicResolver,
        IPotionTooltipResolver potionResolver,
        ICardTooltipResolver cardResolver)
    {
        _relicResolver = relicResolver ?? throw new ArgumentNullException(nameof(relicResolver));
        _potionResolver = potionResolver ?? throw new ArgumentNullException(nameof(potionResolver));
        _cardResolver = cardResolver ?? throw new ArgumentNullException(nameof(cardResolver));
        Theme = MainPanelTheme.Create();
        Name = "AnchoredContentTooltipHost";
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;
        ZIndex = UiZLayers.Tooltip;

        _panel = new PanelContainer
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(DetailedTooltipWidth, 0f),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ShrinkBegin
        };
        // This is a manually positioned child of the full-rect tooltip host. Keep
        // its anchors explicitly at top-left so no parent/previous layout state can
        // stretch the tooltip to the viewport height.
        _panel.AnchorLeft = 0f;
        _panel.AnchorTop = 0f;
        _panel.AnchorRight = 0f;
        _panel.AnchorBottom = 0f;
        MainPanelTheme.ApplyPanel(_panel, Ui1SurfaceRole.CardElevated, 4f, 1, TooltipPanelMargin);

        var content = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        content.AddThemeConstantOverride("separation", 4);

        _title = MainPanelTheme.Label(string.Empty, Ui1TextRole.CardTitle, true);
        _title.MouseFilter = MouseFilterEnum.Ignore;
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _metadata = MainPanelTheme.Label(string.Empty, Ui1TextRole.Muted, true);
        _metadata.MouseFilter = MouseFilterEnum.Ignore;
        _metadata.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _metadata.Visible = false;

        _rulesMargin = new MarginContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _rulesMargin.AddThemeConstantOverride("margin_top", 6);

        _description = MainPanelTheme.Label(string.Empty, Ui1TextRole.Body, true);
        _description.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _description.MouseFilter = MouseFilterEnum.Ignore;
        _description.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _rulesMargin.AddChild(_description);
        _rulesMargin.AddChild(_inlineRules);

        content.AddChild(_title);
        content.AddChild(_metadata);
        content.AddChild(_rulesMargin);
        _customMargin = new MarginContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _customMargin.AddThemeConstantOverride("margin_top", 6);
        content.AddChild(_customMargin);
        _panel.AddChild(content);
        AddChild(_panel);
    }

    internal AnchoredTooltipHost ForChildWindow() => new(_relicResolver, _potionResolver, _cardResolver) { EnergyCharacter = this.EnergyCharacter };

    public void ShowFor(
        Control anchor,
        ModelKey contentKey,
        GameContentKind contentKind,
        string fallbackTitle,
        string note = "")
    {
        if (!IsUsableAnchor(anchor))
        {
            Dismiss();
            return;
        }

        string title = string.IsNullOrWhiteSpace(fallbackTitle)
            ? contentKey.Entry
            : fallbackTitle;

        string WithNote(string rules) => string.IsNullOrWhiteSpace(note) ? rules :
            string.IsNullOrWhiteSpace(rules) ? note : $"{rules}\n\n{note}";
        try
        {
            switch (contentKind)
            {
                case GameContentKind.Relic:
                {
                    RelicTooltipSnapshot snapshot = _relicResolver.Resolve(contentKey, title);
                    ShowResolved(anchor, snapshot.Title, string.Empty,
                        WithNote(snapshot.HasOfficialDescription ? snapshot.Description : string.Empty), icons: snapshot.Icons);
                    return;
                }
                case GameContentKind.Potion:
                {
                    PotionTooltipSnapshot snapshot = _potionResolver.Resolve(contentKey, title);
                    ShowResolved(anchor, snapshot.Title, string.Empty,
                        WithNote(snapshot.HasOfficialDescription ? snapshot.Description : string.Empty), icons: snapshot.Icons);
                    return;
                }
                case GameContentKind.Card:
                {
                    ShowResolvedCard(anchor, _cardResolver.Resolve(contentKey, title), note);
                    return;
                }
            }
        }
        catch
        {
            // Picker tooltips are presentation-only. Runtime text failures never
            // affect candidate visibility, selection or search semantics.
        }

        ShowResolved(anchor, title, string.Empty, note);
    }

    public void ShowText(Control anchor, string title, string description = "")
    {
        float width = ShortTextTooltipWidth;
        if (string.IsNullOrWhiteSpace(description))
        {
            var font = _title.GetThemeFont("font");
            int size = _title.GetThemeFontSize("font_size");
            float textWidth = title.Split('\n').Max(line => font.GetStringSize(line, fontSize: size).X);
            width = Math.Clamp(Mathf.Ceil(textWidth) + TooltipPanelMargin * 2f, 72f, 320f);
        }
        ShowResolved(anchor, title, string.Empty, description, width);
    }

    /// <summary>
    /// Shows the project-standard anchored tooltip with a title, a short metadata/section line,
    /// and a player-facing description. This is presentation-only and does not affect selection state.
    /// </summary>
    public void ShowStructuredText(
        Control anchor,
        string title,
        string metadata,
        string description,
        ItemIcon[]? icons = null) =>
        ShowResolved(anchor, title, metadata, description, icons: icons);

    public void ShowStructuredContent(
        Control anchor,
        string title,
        string metadata,
        string description,
        Control content)
    {
        ShowResolved(anchor, title, metadata, description, DetailedTooltipWidth, content);
    }

    private void ShowResolvedCard(Control anchor, CardTooltipSnapshot snapshot, string note = "")
    {
        string metadata = string.Join(
            " · ",
            new[]
            {
                snapshot.PoolOrCharacterName,
                snapshot.RarityName,
                snapshot.CardTypeName
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
        string rules = string.IsNullOrWhiteSpace(note) ? snapshot.RulesText : $"{snapshot.RulesText}\n\n{note}";
        ShowResolved(anchor, snapshot.DisplayName, metadata, rules, icons: snapshot.Icons);
    }

    private void ShowResolved(
        Control anchor,
        string title,
        string metadata,
        string description,
        float preferredWidth = DetailedTooltipWidth,
        Control? customContent = null,
        ItemIcon[]? icons = null)
    {
        if (!IsUsableAnchor(anchor))
        {
            Dismiss();
            return;
        }

        _anchor = anchor;
        _pendingPreferredWidth = preferredWidth;
        int generation = ++_showGeneration;
        ApplyStableWrapWidth(preferredWidth);
        _title.Text = title;
        _metadata.Text = metadata;
        _metadata.Visible = !string.IsNullOrWhiteSpace(metadata);
        _description.Text = description;
        _inlineRules.Visible = icons is { Length: > 0 };
        _description.Visible = !_inlineRules.Visible;
        if (icons is { Length: > 0 }) RenderRules(description, icons);
        _rulesMargin.Visible = !string.IsNullOrWhiteSpace(description);
        foreach (Node child in _customMargin.GetChildren())
        {
            _customMargin.RemoveChild(child);
            child.QueueFree();
        }
        if (customContent is not null)
        {
            _customMargin.AddChild(customContent);
            _customMargin.Visible = true;
        }
        else
        {
            _customMargin.Visible = false;
        }

        // Autowrapped Label minimum height is width-dependent. Calling ResetSize()
        // before the child labels have a concrete width can measure them at an
        // effectively zero-width layout and cache a viewport-sized/tall minimum.
        // Instead, pin the wrap width first, show transparently, and give the two
        // nested Containers time to lay out at that width. Only then do we read the
        // final combined minimum height. Never inherit a previous tooltip Y size.
        _panel.Visible = true;
        _panel.Modulate = new Color(1f, 1f, 1f, 0f);
        _panel.Size = new Vector2(preferredWidth, 1f);
        Callable.From(() => PrepareFirstShowLayout(generation)).CallDeferred();
    }

    private string? CharacterEnergyPath()
    {
        try
        {
            if (EnergyCharacter?.Invoke() is not { IsValid: true } key) return null;
            var model = ModelDb.GetByIdOrNull<CharacterModel>(new ModelId(key.Category, key.Entry));
            if (model is null || model.GetType().Assembly != typeof(CharacterModel).Assembly) return null;
            return ItemRules.EnergyPath(model.CardPool.EnergyColorName);
        }
        catch (Exception ex)
        {
            RuntimeLog.WarnException("tooltipCharacterEnergyUnavailable=true", ex);
            return null;
        }
    }

    private void RenderRules(string text, ItemIcon[] icons)
    {
        _inlineRules.Clear();
        int size = _description.GetThemeFontSize("font_size");
        _inlineRules.AddThemeFontOverride("normal_font", _description.GetThemeFont("font"));
        _inlineRules.AddThemeFontSizeOverride("normal_font_size", size);
        _inlineRules.AddThemeColorOverride("default_color", _description.GetThemeColor("font_color"));
        int side = Mathf.RoundToInt(size * 1.25f);
        string? energyPath = icons.Any(icon => icon.IsEnergy) ? CharacterEnergyPath() : null;
        if (energyPath is not null && !ResourceLoader.Exists(energyPath)) energyPath = null;
        int start = 0;
        foreach (var icon in icons)
        {
            if (icon.Offset > start) _inlineRules.AddText(text[start..icon.Offset]);
            string path = icon.IsEnergy && energyPath is not null ? energyPath : icon.Path;
            if (ResourceLoader.Exists(path) && GD.Load<Texture2D>(path) is { } texture)
            {
                for (int i = 0; i < icon.Count; ++i) _inlineRules.AddImage(texture, side, side);
            }
            else _inlineRules.AddText(text.Substring(icon.Offset, icon.Length));
            start = icon.Offset + icon.Length;
        }
        if (start < text.Length) _inlineRules.AddText(text[start..]);
    }

    private void ApplyStableWrapWidth(float preferredWidth)
    {
        float contentWidth = Math.Max(1f, preferredWidth - TooltipPanelMargin * 2f);
        _panel.CustomMinimumSize = new Vector2(preferredWidth, 0f);

        // These labels all autowrap. Giving them the real inner width up front makes
        // their minimum-height calculation deterministic even before the first
        // visible layout pass. The VBox/PanelContainer still owns the final height.
        _title.CustomMinimumSize = new Vector2(contentWidth, 0f);
        _metadata.CustomMinimumSize = new Vector2(contentWidth, 0f);
        _description.CustomMinimumSize = new Vector2(contentWidth, 0f);
        _inlineRules.CustomMinimumSize = _description.CustomMinimumSize;
    }

    private void PrepareFirstShowLayout(int generation)
    {
        if (generation != _showGeneration || _anchor is null || !_panel.Visible || !IsUsableAnchor(_anchor))
        {
            return;
        }

        ApplyStableWrapWidth(_pendingPreferredWidth);
        _panel.Size = new Vector2(_pendingPreferredWidth, 1f);
        Callable.From(() => PresentAfterFirstShowLayout(generation)).CallDeferred();
    }

    private void PresentAfterFirstShowLayout(int generation)
    {
        if (generation != _showGeneration || _anchor is null || !_panel.Visible || !IsUsableAnchor(_anchor))
        {
            return;
        }

        Vector2 minimum = _panel.GetCombinedMinimumSize();
        _panel.Size = new Vector2(
            _customMargin.Visible ? Math.Max(_pendingPreferredWidth, minimum.X) : _pendingPreferredWidth,
            Math.Max(1f, minimum.Y));
        RepositionCurrent();
        _panel.Modulate = Colors.White;
    }

    private static bool IsUsableAnchor(Control anchor) =>
        GodotObject.IsInstanceValid(anchor) && anchor.IsInsideTree();

    public void Dismiss(Control? owner = null)
    {
        if (owner is not null && !ReferenceEquals(owner, _anchor))
        {
            return;
        }

        _showGeneration++;
        _panel.Visible = false;
        _panel.Modulate = Colors.White;
        // Do not retain a bad first-layout height across hover sessions.
        _panel.Size = new Vector2(_pendingPreferredWidth, 1f);
        _anchor = null;
    }

    public override void _ExitTree() => Dismiss();

    internal void RepositionCurrent()
    {
        if (_anchor is null || !_panel.Visible || !GodotObject.IsInstanceValid(_anchor))
        {
            return;
        }

        Rect2 anchorRect = _anchor.GetGlobalRect();
        Rect2 viewportRect = GetViewport().GetVisibleRect();
        Rect2 hostRect = GetGlobalRect();
        Vector2 tooltipSize = _panel.Size;
        if (tooltipSize.X <= 0f || tooltipSize.Y <= 0f)
        {
            tooltipSize = _panel.GetCombinedMinimumSize();
            _panel.Size = tooltipSize;
        }
        // Bounds below are global. Account for the shell's inherited scale (or
        // a detached Search layer's explicit scale) before choosing and clamping
        // the panel's position. Layout measurements remain in local coordinates.
        tooltipSize *= _panel.GetGlobalTransform().Scale.Abs();

        // The workspace shell clips its children even when the game viewport is
        // wider. Keep the tooltip within this host, not merely within the viewport.
        float visibleLeft = Math.Max(viewportRect.Position.X, hostRect.Position.X);
        float visibleTop = Math.Max(viewportRect.Position.Y, hostRect.Position.Y);
        float visibleRight = Math.Min(viewportRect.End.X, hostRect.End.X);
        float visibleBottom = Math.Min(viewportRect.End.Y, hostRect.End.Y);
        float rightX = anchorRect.End.X + AnchorGap;
        float leftX = anchorRect.Position.X - AnchorGap - tooltipSize.X;
        float minX = visibleLeft + ViewportMargin;
        float minY = visibleTop + ViewportMargin;
        float maxX = Math.Max(minX, visibleRight - tooltipSize.X - ViewportMargin);
        float maxY = Math.Max(minY, visibleBottom - tooltipSize.Y - ViewportMargin);

        float x = rightX <= maxX ? rightX : leftX;
        float y = anchorRect.Position.Y + (anchorRect.Size.Y - tooltipSize.Y) * 0.5f;
        if (PreferVerticalPlacement || (rightX > maxX && leftX < minX))
        {
            float below = anchorRect.End.Y + AnchorGap;
            float above = anchorRect.Position.Y - AnchorGap - tooltipSize.Y;
            if (below <= maxY || above >= minY)
            {
                x = anchorRect.GetCenter().X - tooltipSize.X * 0.5f;
                y = below <= maxY ? below : above;
            }
        }
        _panel.GlobalPosition = new Vector2(
            Math.Clamp(x, minX, maxX),
            Math.Clamp(y, minY, maxY));
    }
}
