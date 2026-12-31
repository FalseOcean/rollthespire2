using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Nodes.Cards;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Analysis;

// Layout adapter over the existing document, opening selection and context controller.
// No Query draft, route simulation or alternate prediction authority lives here.
internal sealed partial class AnalysisPage
{
    private Control? _workbenchRoot;
    private VBoxContainer _wbCenter = null!, _wbRight = null!;
    private ScrollContainer _reportScroll = null!;
    private MarginContainer _wbMainInset = null!, _wbAuxiliaryInset = null!;
    private WorkspaceDivider _wbAuxiliaryDivider = null!;
    private readonly List<Button> _wbTabs = [];
    private int _wbPage;
    private enum ShopSection { Stock, RelicQueue, PartyChest }
    private ShopSection _shopSection;
    private bool _moreShops, _shopGuideExpanded;
    private const int ShopPreviewCount = Beta111NormalMerchantColorlessSequenceProjector.PreviewMerchantCount;
    private HBoxContainer _shopToolbar = null!;
    private VBoxContainer _shopReport = null!;
    private Action? _selectShopSection;
    private bool _wbHasResult;
    private string _wbStatusKey = "";
    private SeedLibraryResultProvenance? _resultOrigin;
    private IReadOnlyList<ModelKey> _declaredCapsulePickups = [];
    internal void SetSearchSource(SeedLibraryResultProvenance? provenance, IReadOnlyList<ModelKey>? pickups = null)
    {
        if (MapWitnessSourceChanged(provenance)) ResetMaps();
        _resultOrigin = provenance;
        RefreshMapWitnessEntries();
        pickups ??= [];
        if (!_declaredCapsulePickups.SequenceEqual(pickups))
        {
            _declaredCapsulePickups = pickups;
            if (_wbPage == 3) RenderWorkbench();
            else ClearShopPanes();
        }
    }

    private IEnumerable<RelicSequenceLaneViewModel> PlayerRelicLanes()
    {
        var pickups = CurrentRelicPickups();
        foreach (var lane in _viewModel!.RelicSequenceDomain.Items)
        {
            if (pickups is not { Count: > 0 } || lane.Kind == RelicSequenceKind.Shop) { yield return lane; continue; }
            var remaining = RelicSequencePredictionResult.AfterDeclaredPickups(lane.FullEntries, pickups,
                entry => entry.RelicDisplay.ModelKey).Select((entry, i) => entry with { Position = i + 1 }).ToArray();
            yield return lane with { FullEntries = remaining, TotalCount = remaining.Length };
        }
    }

    private readonly WorkspacePalette _palette = WorkspacePalette.MainPanel;
    private static readonly string[] PageKeys = ["predictor.act1", "predictor.act2", "predictor.act3", "predictor.shops"];

    private void BuildWorkbench(IReadOnlyList<ModelKey> characters)
    {
        AddChild(_encounterPortraits);
        _workbenchRoot = new Control { Name = "PredictorWorkbench" };
        AddChild(_workbenchRoot);
        var rail = new VBoxContainer { Name = "PredictorContextRail", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var railScroll = WScroll();
        var contextInset = WorkbenchInset("PredictorContextInset", 0, WorkspaceLayout.LeftRailWidth);
        _workbenchRoot.AddChild(contextInset); contextInset.AddChild(railScroll); railScroll.AddChild(rail);
        _requestBar.Reparent(rail);
        _requestBar.UseRail(characters);
        BuildFavoriteSeed(rail);
        var navigationInset = WorkbenchInset("PredictorNavigationInset", WorkspaceLayout.CenterLeft,
            WorkspaceLayout.CanvasWidth - WorkspaceLayout.CenterLeft, height: WorkspaceLayout.HeaderHeight);
        _workbenchRoot.AddChild(navigationInset);
        var tabs = new HBoxContainer { Name = "PredictorPages", CustomMinimumSize = new Vector2(0, WorkspaceLayout.HeaderHeight) };
        tabs.AddThemeConstantOverride("separation", 0); navigationInset.AddChild(tabs);
        for (int i = 0; i < PageKeys.Length; i++)
        {
            int page = i;
            var button = _palette.Button(""); button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.CustomMinimumSize = new Vector2(0, WorkspaceLayout.HeaderHeight);
            button.ClipContents = true;
            button.AddThemeFontSizeOverride("font_size", 17);
            button.Pressed += () =>
            {
                if (_wbPage == page) return;
                ObserveAction("ViewSection", new { Before = PageKeys[_wbPage], After = PageKeys[page] });
                _wbPage = page;
                OpenReport();
            };
            tabs.AddChild(button); _wbTabs.Add(button);
        }
        _wbMainInset = WorkbenchInset("PredictorMainInset", WorkspaceLayout.CenterLeft, WorkspaceLayout.CenterWidth,
            WorkspaceLayout.HeaderHeight, WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);
        _workbenchRoot.AddChild(_wbMainInset);
        var centerScroll = _reportScroll = WScroll(); centerScroll.Name = "PredictorMainScroll";
        // A wide result must scroll inside the column. Disabled propagates its
        // minimum width to the inset and moves the vertical thumb behind the map.
        centerScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
        centerScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Reserve;
        // Keep shop navigation and the range switch reachable from the second row.
        var reportStack = WColumn();
        reportStack.SizeFlagsVertical = SizeFlags.ExpandFill;
        reportStack.AddThemeConstantOverride("separation", 9);
        _wbMainInset.AddChild(reportStack);
        _shopToolbar = new HBoxContainer { Name = "ShopToolbar", Visible = false };
        _shopToolbar.AddThemeConstantOverride("separation", 12);
        reportStack.AddChild(_shopToolbar);
        reportStack.AddChild(centerScroll);
        var thumb = centerScroll.GetVScrollBar();
        foreach (var (part, color) in new[] { ("scroll", _palette.ContentSurface), ("grabber", _palette.Disabled),
                     ("grabber_highlight", _palette.Secondary), ("grabber_pressed", _palette.Active) })
        {
            var box = _palette.Box(color);
            MainPanelTheme.SetMargins(box, 6, 8, 6, 8);
            thumb.AddThemeStyleboxOverride(part, box);
        }
        // Let the stock preview use spare viewport height without increasing the
        // scroll minimum when names wrap, details open or six shops are visible.
        var contentInset = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        contentInset.AddThemeConstantOverride("margin_right", 12);
        centerScroll.AddChild(contentInset);
        var report = WColumn();
        report.AddThemeConstantOverride("separation", 0);
        contentInset.AddChild(report);
        _liveRunNotice = WNote("");
        _liveRunNotice.Name = "LiveRunPredictionScope";
        _liveRunNotice.Visible = false;
        report.AddChild(_liveRunNotice);
        _wbCenter = WColumn();
        _wbCenter.AddThemeConstantOverride("separation", 7);
        var actInset = new MarginContainer { Name = "ActReportInset" };
        actInset.AddThemeConstantOverride("margin_top", 8);
        actInset.AddChild(_wbCenter);
        report.AddChild(actInset);
        _shopReport = WColumn();
        _shopReport.SizeFlagsVertical = SizeFlags.ExpandFill;
        _shopReport.AddThemeConstantOverride("separation", 9);
        _shopReport.Hide();
        report.AddChild(_shopReport);
        _wbAuxiliaryInset = WorkbenchInset("PredictorAuxiliaryInset", WorkspaceLayout.RightRailLeft, WorkspaceLayout.RightRailWidth,
            WorkspaceLayout.HeaderHeight, WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);
        _workbenchRoot.AddChild(_wbAuxiliaryInset);
        _wbAuxiliaryInset.MinimumSizeChanged += FitMapRail;
        _wbRight = WColumn(); _wbRight.Name = "PredictorAuxiliaryRail";
        _wbRight.AddThemeConstantOverride("separation", 6);
        _wbAuxiliaryInset.AddChild(_wbRight);
        WorkbenchDivider("PredictorContextDivider", WorkspaceLayout.LeftRailWidth + WorkspaceLayout.RailGap / 2,
            WorkspaceLayout.DividerTop, WorkspaceLayout.DividerHeight);
        _wbAuxiliaryDivider = WorkbenchDivider("PredictorAuxiliaryDivider", WorkspaceLayout.RightRailLeft - WorkspaceLayout.RailGap / 2,
            WorkspaceLayout.HeaderHeight, WorkspaceLayout.DividerTop + WorkspaceLayout.DividerHeight - WorkspaceLayout.HeaderHeight);
        TreeExiting += ClearWorkbenchProjections;
        // Wrapped labels settle after Godot's deferred container layout. Refit to
        // the shell canvas when their transient minimum shrinks after binding.
        MinimumSizeChanged += () => Callable.From(() =>
        {
            if (IsInsideTree() && GetParent() is Control) SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }).CallDeferred();
    }

    private static MarginContainer WorkbenchInset(string name, float left, float width, float top = 0,
        float height = WorkspaceLayout.CanvasHeight)
    {
        var inset = new MarginContainer { Name = name, Position = new(left, top), Size = new(width, height) };
        inset.AddThemeConstantOverride("margin_left", WorkspaceLayout.ColumnInset);
        inset.AddThemeConstantOverride("margin_right", WorkspaceLayout.ColumnInset);
        inset.AddThemeConstantOverride("margin_top", 0);
        inset.AddThemeConstantOverride("margin_bottom", 0);
        return inset;
    }

    private WorkspaceDivider WorkbenchDivider(string name, float left, float top, float height)
    {
        var divider = new WorkspaceDivider { Name = name, Position = new(left, top), Size = new(1, height),
            Color = _palette.Color(_palette.Line) };
        _workbenchRoot!.AddChild(divider);
        return divider;
    }

    private void RefreshWorkbenchColumns()
    {
        bool shops = _wbPage == 3;
        _wbMainInset.Size = new(shops ? WorkspaceLayout.CanvasWidth - WorkspaceLayout.CenterLeft : WorkspaceLayout.CenterWidth,
            WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);
        FitMapRail();
        _wbAuxiliaryInset.Visible = _wbAuxiliaryDivider.Visible = !shops;
    }

    // Godot can retain a larger size after the previous result's controls
    // shrink. The map occupies the fixed rail, independently of report scroll.
    private void FitMapRail() => _wbAuxiliaryInset.Size =
        new(WorkspaceLayout.RightRailWidth, WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);

    private static VBoxContainer WColumn()
    {
        var c = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        c.AddThemeConstantOverride("separation", 14); return c;
    }
    private static ScrollContainer WScroll()
    {
        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        // MegaDot can discard the content extent when equally tall reports replace
        // one another. Measure the current children before each native layout,
        // including the layout initiated by the first wheel movement.
        scroll.PreSortChildren += () => scroll.GetMinimumSize();
        return scroll;
    }
    private Label WLabel(string text, bool title = false, int? fontSize = null)
    {
        var label = new Label
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        label.AddThemeFontSizeOverride("font_size", fontSize ?? (title ? 20 : 17));
        label.AddThemeColorOverride("font_color", _palette.Color(title ? _palette.Text : _palette.Secondary));
        return label;
    }
    private void WTitle(Node parent, string key) => parent.AddChild(WLabel(Text(key), true));
    private void WEmpty(Node parent) => parent.AddChild(WLabel(Text("predictor.unavailable")));
    private static void WClear(Node parent)
    {
        foreach (var child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
    }
    private void ClearWorkbenchResults(string status)
    {
        if (_workbenchRoot is null) return;
        _wbHasResult = false; ClearWorkbenchProjections();
        RefreshWorkbenchLabels();
        _wbStatusKey = status;
        ShowMapRail(false);
        ClearShopPanes();
        _wbCenter.GetParent<Control>().Show();
        _wbCenter.Show();
        DetachOpeningDonors(); WClear(_wbCenter); WClear(_wbRight);
        RefreshWorkbenchColumns();
        if (status.Length > 0) _wbCenter.AddChild(WLabel(Text(status)));
    }
    private void DetachOpeningDonors()
    {
        // Keep reusable selector/detail nodes alive while replacing page contents.
        if (_neowChoiceStrip.GetParent() != _openingDonors) _neowChoiceStrip.Reparent(_openingDonors);
        if (_neowChoiceDetail.GetParent() != _openingDonors) _neowChoiceDetail.Reparent(_openingDonors);
    }
    private void RefreshWorkbenchLabels(bool refreshPreviews = true)
    {
        RefreshWorkbenchColumns();
        RefreshFavoriteSeed();
        RefreshLiveRunNotice();
        for (int i = 0; i < _wbTabs.Count; i++)
        {
            if (refreshPreviews) RenderActTab(i);
            _palette.SetActive(_wbTabs[i], _wbPage == i);
        }
    }

    private void RenderWorkbench()
    {
        if (_workbenchRoot is null || _uiText is null) return;
        RefreshWorkbenchLabels();
        ClearShopPanes();
        RenderReportBody();
    }

    // Rebuilding the map or opening choices can recreate these controls without
    // changing the report. Each rebuilt shop rechecks its marked slots and prices.
    private void ClearShopPanes()
    {
        if (_selectShopSection is null) return;
        _selectShopSection = null;
        _shopReport.Hide();
        _shopToolbar.Hide();
        WClear(_shopToolbar);
        WClear(_shopReport);
    }

    private void RenderReportBody()
    {
        if (!_wbHasResult || _viewModel is null) return;
        _wbStatusKey = "";
        _unknownSequenceRows = null;
        _juzuToggle = null;
        _refreshUnknownRoute = null;
        _combatSurface = null; _ancientSurface = null; DetachOpeningDonors(); WClear(_wbCenter); WClear(_wbRight);
        if (_liveRunPremises is not null) ClearShopPanes();
        _wbCenter.GetParent<Control>().Visible = _wbPage != 3;
        _wbCenter.Visible = _wbPage != 3;
        _shopToolbar.Visible = _shopReport.Visible = _wbPage == 3;
        // Clear the previous page's minimum width before restoring the narrower act body.
        RefreshWorkbenchColumns();
        _wbRight.CustomMinimumSize = Vector2.Zero;
        ShowMapRail(_wbPage != 3);
        // Partial/Unknown domains do not erase other known domains.
        if (_wbPage == 3)
        {
            _selectShopSection ??= BuildShopSections();
            _selectShopSection();
        }
        else RenderActOverview(_wbPage + 1);
    }

    private void OpenReport()
    {
        _reportScroll.ScrollVertical = 0;
        _reportScroll.ScrollHorizontal = 0;
        // Tab previews belong to the current report, so reuse them during navigation.
        RefreshWorkbenchLabels(refreshPreviews: false);
        RenderReportBody();
    }
    private void AddModelPremise(Node parent, SeedPredictionDomainSelection domain)
    {
        if (LastFacts is null || !LastFacts.ModelAssumptions.TryGetValue(domain, out var causes)) return;
        var premises = ReplayAssumptionPresentation.AnalysisPremises(causes);
        if (premises.Length == 0) return;
        var reasons = ReplayAssumptionPresentation.Describe(_uiText!, premises);
        var note = WNote(_uiText!.Format("predictor.analysis.assumed." + domain, reasons));
        note.Name = "AnalysisAssumption" + domain;
        parent.AddChild(note);
    }

    private Control WObject(ModelKey key, GameContentKind kind, string? name = null, int size = 36, IconVariant? iconVariant = null)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 8);
        var variant = iconVariant ?? (kind == GameContentKind.Encounter ? IconVariant.WorldCompendiumBossIcon :
            kind == GameContentKind.Ancient ? IconVariant.WorldCompendiumAncientIcon : IconVariant.Small);
        var descriptor = _icons.Resolve(key, kind, variant);
        row.AddChild(new TextureRect { Texture = descriptor.Texture, CustomMinimumSize = new Vector2(size, size),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore });
        string label = name ?? _contentNames!.Resolve(key, kind);
        row.AddChild(WLabel(label, true));
        if (kind is GameContentKind.Relic or GameContentKind.Potion or GameContentKind.Card)
            UiTooltip.BindItem(row, key, kind, label);
        return row;
    }
    private Control WCompactIdentity(ModelKey key, GameContentKind kind, string name, int iconSize = 30)
    {
        var tile = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.Fill,
            CustomMinimumSize = new Vector2(0, 42),
            MouseFilter = MouseFilterEnum.Ignore };
        tile.AddThemeConstantOverride("separation", 6);
        var variant = kind == GameContentKind.Ancient ? IconVariant.WorldCompendiumAncientIcon : IconVariant.Small;
        tile.AddChild(new TextureRect { Texture = _icons.Resolve(key, kind, variant).Texture,
            CustomMinimumSize = new Vector2(iconSize, iconSize),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore });
        var label = _palette.Label(name, 15);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.SizeFlagsHorizontal = SizeFlags.Fill;
        label.VerticalAlignment = VerticalAlignment.Center;
        tile.AddChild(label);
        if (kind is GameContentKind.Relic or GameContentKind.Potion or GameContentKind.Card)
            UiTooltip.BindItem(tile, key, kind, name);
        return tile;
    }
    private static string? AncientOptionPremiseTextKey(ModelKey option) => option.Entry switch
    {
        "PAELS_CLAW" => Ui1TextKey.AncientConditionPaelGoopyDefend,
        "PAELS_LEGION" => Ui1TextKey.AncientConditionPaelNoEventPet,
        "PAELS_TOOTH" => Ui1TextKey.AncientConditionPaelRemovable,
        "ARCHAIC_TOOTH" => Ui1TextKey.AncientConditionOrobasArchaicTooth,
        "TOUCH_OF_OROBAS" => Ui1TextKey.AncientConditionOrobasTouch,
        "NUTRITIOUS_SOUP" => Ui1TextKey.AncientConditionTezcataraBasicStrike,
        "BEAUTIFUL_BRACELET" => Ui1TextKey.AncientConditionNonupeipeSwift,
        "TRI_BOOMERANG" => Ui1TextKey.AncientConditionTanxInstinct,
        _ => null
    };

    private Control WAncientOption(ModelKey key, string name)
    {
        // A read-only offer keeps its item hover, without a button or keyboard stop.
        var offer = WCompactIdentity(key, GameContentKind.Relic, name, 32);
        offer.Name = "AncientIdentity_" + key.Entry;
        offer.CustomMinimumSize = new(0, 50);
        var caption = offer.GetChildren().OfType<Label>().Single();
        caption.AddThemeFontSizeOverride("font_size", 17);
        caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        caption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        offer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return offer;
    }
    private Control WTile(ModelKey key, GameContentKind kind, string? name = null)
    {
        var tile = new HBoxContainer { CustomMinimumSize = new Vector2(0, 58),
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tile.AddThemeConstantOverride("separation", 8);
        string label = name ?? _contentNames!.Resolve(key, kind);
        var icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(44, 44),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Texture = _icons.Resolve(key, kind, IconVariant.Small).Texture,
        };
        icon.MouseFilter = MouseFilterEnum.Ignore;
        UiTooltip.BindItem(tile, key, kind, label);
        tile.AddChild(icon);
        var nameLabel = WLabel(label, title: true, fontSize: 16);
        nameLabel.CustomMinimumSize = new Vector2(0, 50);
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameLabel.MouseFilter = MouseFilterEnum.Ignore;
        tile.AddChild(nameLabel);
        return tile;
    }
    private Control WShopCard(PricedShop shop, PriceSlot slot, ModelKey key, double priceRoll)
    {
        const float width = 100f, height = 142f, scale = .29f;
        var tile = new Control { Name = "ShopCard" + slot, CustomMinimumSize = new Vector2(width, height),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        string displayName = _contentNames!.Resolve(key, GameContentKind.Card);

        // Use the same read-only native card scene as the Neow card picker.
        var model = ModelDb.GetById<CardModel>(new ModelId(key.Category, key.Entry)).ToMutable();
        NativeCardPortraits.BindDisplayModel(model);
        var card = PreloadManager.Cache.GetScene("res://scenes/cards/card.tscn").Instantiate<NCard>();
        card.Model = model;
        card.Position = new Vector2(width / 2f, height / 2f);
        card.Scale = Vector2.One * scale;
        card.Ready += () =>
        {
            card.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            card.GetNode<Control>("%Highlight").Hide();
            IgnoreShopCardInput(card);
        };
        tile.AddChild(card);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 2);
        column.AddChild(tile);
        var price = ObservePreview<int?>($"ShopCardPrice/{key}", () =>
        {
            if (UsesOrdinaryEnvironment)
                return MerchantCardPrice.Calculate(slot == PriceSlot.RareCard ? EffectCardRarity.Rare : EffectCardRarity.Uncommon,
                    colorless: true, priceRoll);
            Enum.TryParse<EffectCardRarity>(model.Rarity.ToString(), out var rarity);
            return MerchantCardPrice.Calculate(rarity, model.Pool is ColorlessCardPool, priceRoll);
        });
        column.AddChild(ShopPriceTag(shop, slot, key, displayName, price, centered: true));
        return column;
    }

    private Texture2D? _shopGoldIcon;
    private static void IgnoreShopCardInput(Node node)
    {
        node.SetProcessInput(false);
        node.SetProcessUnhandledInput(false);
        node.SetProcessUnhandledKeyInput(false);
        if (node is Control control)
        {
            control.MouseFilter = MouseFilterEnum.Ignore;
            control.FocusMode = FocusModeEnum.None;
        }
        foreach (var child in node.GetChildren()) IgnoreShopCardInput(child);
    }
    private Action BuildShopSections()
    {
        AddModelPremise(_shopReport, SeedPredictionDomainSelection.RelicSequence);
        if (!HasPartyChest && _shopSection == ShopSection.PartyChest) _shopSection = ShopSection.Stock;
        var subpages = _shopToolbar;
        // Own the native card scenes and the long relic list only for this report.
        // A language, seed, seat or premise change replaces the whole report.
        var panes = new List<(ShopSection Section, Button Tab, VBoxContainer Body, Action<Node> Build)>();
        var hint = WNote("");
        var prices = new WorkbenchHint(HintPreferences, "hint.analysis.prices", hint, _uiText!);
        bool hasPrices = false;
        var guide = _palette.Button("");
        guide.Name = "ShopGuideToggle";
        void UpdateGuide()
        {
            if (_shopReport.FindChild("ShopGuide", true, false) is Control notes)
                notes.Visible = _shopGuideExpanded;
            prices.SetRelevant(hasPrices && !_shopGuideExpanded);
            guide.Text = Text(_shopGuideExpanded ? "predictor.shop_guide.hide" : "predictor.shop_guide.show");
        }
        guide.Pressed += () => { _shopGuideExpanded = !_shopGuideExpanded; UpdateGuide(); };
        UpdateGuide();
        // Reserve the hidden-selection check so returning to the three-shop
        // view never moves the switch out from under the pointer.
        var more = _palette.Button(Text("predictor.shop_more") + "  ✓");
        more.Name = "ShopMore";
        GridContainer? shops = null;
        void UpdateRange()
        {
            if (shops is null) return;
            for (int index = 3; index < shops.GetChildCount(); index++)
                shops.GetChild<Control>(index).Visible = _moreShops;
            more.Text = Text(_moreShops ? "predictor.shop_less" : "predictor.shop_more");
            if (!_moreShops && _markedPrices.Any(p => p.Shop > 3)) more.Text += "  ✓";
        }
        more.Pressed += () =>
        {
            if (shops is null) return;
            _moreShops = !_moreShops;
            UpdateRange();
            if (!_moreShops) _reportScroll.ScrollVertical = 0;
        };
        Add(ShopSection.Stock, "ShopPreviewTab", "predictor.shop_first_three", parent =>
        {
            shops = RenderShopStock(parent);
            UpdateRange();
        });
        Add(ShopSection.RelicQueue, "FullRelicQueueTab", "predictor.relic_full_queue", RenderRelicInspector);
        if (HasPartyChest) Add(ShopSection.PartyChest, "PartyChestTab", "query.treasure.party.title", RenderPartyChest);
        hint.Name = "ShopPriceHint";
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        hint.VerticalAlignment = VerticalAlignment.Center;
        // Keep the range and help buttons right aligned even after dismissal.
        var flexible = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        flexible.AddChild(prices);
        subpages.AddChild(flexible);
        subpages.AddChild(more);
        more.CustomMinimumSize = more.GetCombinedMinimumSize();
        subpages.AddChild(guide);
        return ShowSection;

        void Add(ShopSection section, string name, string title, Action<Node> build)
        {
            var tab = _palette.Button(Text(title));
            tab.Name = name;
            subpages.AddChild(tab);
            var body = WColumn();
            if (section == ShopSection.Stock) body.SizeFlagsVertical = SizeFlags.ExpandFill;
            body.AddThemeConstantOverride("separation", _shopReport.GetThemeConstant("separation"));
            body.Hide();
            _shopReport.AddChild(body);
            panes.Add((section, tab, body, build));
            tab.Pressed += () =>
            {
                if (_shopSection == section) return;
                _shopSection = section;
                _reportScroll.ScrollVertical = _reportScroll.ScrollHorizontal = 0;
                ShowSection();
            };
        }

        void ShowSection()
        {
            foreach (var (section, tab, body, build) in panes)
            {
                bool selected = section == _shopSection;
                _palette.SetActive(tab, selected);
                body.Visible = selected;
                // A live merchant can have changed while another pane was open.
                if (!selected && section == ShopSection.Stock && _liveRunPremises is not null)
                    WClear(body);
                if (!selected) continue;
                if (body.GetChildCount() == 0) build(body);
                guide.Visible = more.Visible = section == ShopSection.Stock;
                hasPrices = section == ShopSection.Stock &&
                    body.FindChild("ShopPrice*", true, false) is not null;
                hint.Text = Text(_displayedShopStock is null ? "hint.analysis.prices" : "hint.analysis.live_prices");
                prices.SetRelevant(hasPrices && !_shopGuideExpanded);
            }
        }
    }

    private MegaCrit.Sts2.Core.Runs.IRunState? ObserveShopRun()
    {
        var run = _liveRunPremises is { GameMode: not "Blitz" } && _liveShopRun?.Rng.StringSeed == LastRequest?.OriginalSeed &&
            LastRequest?.Authority.ProfileId == Compatibility.RuntimeProfileId.Beta111 ? _liveShopRun : null;
        if (_markedPrices.Count > 0 && (_displayedShopStock is { } previous
                ? run is null || ObservePreview("LiveShopStock", () => previous.IsCurrent(run, LastRequest!.PlayerSlotIndex)) != true
                : run is not null))
            _markedPrices.Clear();
        _displayedShopStock = run is null ? null : ObservePreview("LiveShopStock", () => LiveMerchantStock.Read(run, LastRequest!.PlayerSlotIndex));
        return run;
    }

    private GridContainer RenderShopStock(Node parent)
    {
        AddBlitzShopPreview(parent);
        bool showOrdinaryRelics = LastRequest?.Authority.VersionResolution.SemanticProfileId ==
            RolltheSpire2.Compatibility.RngSemanticProfileId.Modern113;
        var run = ObserveShopRun();
        var current = _displayedShopStock;
        NormalMerchantRelicProjection? ordinary = null;
        if (showOrdinaryRelics)
        {
            if (run is not null && current is not null)
                ordinary = ObservePreview("LiveShopRelics", () => current.Project(run, LastRequest!.Authority, ReadMerchantCost, ShopPreviewCount));
            else if (run is null && LastFacts?.Relics is { } sequences && TryGetProjectionRoot(out ulong root))
                ordinary = ObservePreview("ShopRelics", () => NormalMerchantRelicProjector.ProjectForSeat(root, LastRequest!.Authority, sequences,
                    ShopPreviewCount, ReadMerchantCost));
        }
        var notes = WColumn();
        notes.Name = "ShopGuide";
        notes.AddChild(WNote(Text(run is not null ? "predictor.shop_relics.live_scope" :
            showOrdinaryRelics ? "predictor.shop_relics.scope" : "predictor.design.shop_scope")));
        notes.AddChild(WNote(Text("predictor.shop_subtotal.hint")));
        notes.AddChild(WNote(Text("predictor.shop_relics.chest")));
        if (LastRequest?.PlayersCount == 1) notes.AddChild(WNote(Text("predictor.treasure.initial_order_premise")));
        notes.Visible = _shopGuideExpanded;
        parent.AddChild(notes);
        var shop = _viewModel!.RelicSequenceDomain.Items.FirstOrDefault(l => l.Kind == RelicSequenceKind.Shop);
        var liveExclusive = ordinary?.Merchants.Count != ShopPreviewCount && run is not null && current is not null
            ? ObservePreview("LiveShopExclusive", () => current.ExclusivePrefix(run, ShopPreviewCount)) : null;
        var colorless = run is null ? BuildMerchantColorlessProjection() :
            current is null ? null : ProjectMerchantColorlessCards(current.Shops);
        if (ReplayAssumptionPresentation.AnalysisPremises(colorless?.ReplayAssumption) is { Length: > 0 } merchantPremises)
        {
            var reason = ReplayAssumptionPresentation.Describe(_uiText!, merchantPremises);
            var note = WNote(_uiText!.Format("predictor.analysis.assumed.MerchantColorless", reason));
            note.Name = "AnalysisAssumptionMerchantColorless";
            parent.AddChild(note);
        }
        if (colorless is { Merchants.Count: < ShopPreviewCount })
        {
            string reason = colorless.EvidenceCode.Split(':', 2)[0] switch
            {
                "MerchantColorlessPoolKnownEmpty" => "empty",
                "MerchantColorlessPoolOrderUnobserved" => "order",
                "MerchantColorlessRulesUnobserved" => "rules",
                "MerchantColorlessProjectionFailed" => "failed",
                "MerchantPotionStockExhausted" => "stock",
                "MerchantPotionCloneRuleUnobserved" => "potion_rule",
                _ => "inventory"
            };
            parent.AddChild(WNote(Text("predictor.shop_colorless.issue." + reason)));
        }
        ModelKey? Exclusive(int ordinal, NormalMerchantRelics? offers)
        {
            if (showOrdinaryRelics && offers is not null) return offers.Quotes?.RightRelic;
            if (run is not null) return liveExclusive is not null && ordinal <= liveExclusive.Count
                ? liveExclusive[ordinal - 1] : null;
            return showOrdinaryRelics ? NormalMerchantRelicProjector.KnownExclusiveSlot(LastFacts?.Relics, ordinal) :
                shop?.Entries.OrderBy(e => e.Position).Skip(ordinal - 1).FirstOrDefault()?.RelicDisplay.ModelKey;
        }
        bool normalShop = (_liveRunPremises ?? _searchRunPremises)?.GameMode != "Blitz" &&
            (_liveRunPremises is null || run is not null);
        var sales = normalShop ? ProjectShopPotionsAndSale(run) : null;
        if (normalShop) ShowShopPotionIssues(parent, sales);
        ShowShopTargets(parent, (goal, ordinal) =>
        {
            if (goal.Kind == ShopGoalKind.Potion)
                return sales?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == ordinal)?.Slots.Any(s => s.Key == goal.Key);
            var row = ordinary?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == ordinal);
            if (goal.Kind == ShopGoalKind.OrdinaryRelic)
            {
                if (row?.Left.RelicKey == goal.Key || row?.Middle.RelicKey == goal.Key) return true;
                return row?.Left.RelicKey is null || row.Middle.RelicKey is null ? null : false;
            }
            if (goal.Kind == ShopGoalKind.ExclusiveRelic)
                return Exclusive(ordinal, row) is { } right ? right == goal.Key : null;
            var pair = colorless?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == ordinal);
            return pair is null ? null :
                (goal.Kind == ShopGoalKind.Uncommon ? pair.UncommonColorless : pair.RareColorless) == goal.Key;
        });
        var grid = WResponsiveGrid(parent, "ShopPreviews", 366, 3);
        for (int i = 1; i <= ShopPreviewCount; i++)
        {
            var stock = sales?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == i);
            var shelf = ShopColumn(grid, i, run is not null, stock?.SaleSlot);
            // Keep both card centres under the corresponding stock columns even when a long name wraps.
            const int columnGap = 8;
            var inventory = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            inventory.AddThemeConstantOverride("separation", columnGap);
            shelf.Body.AddChild(inventory);
            var col = WColumn();
            col.AddThemeConstantOverride("separation", 4);
            inventory.AddChild(col);
            var offers = ordinary?.Merchants.FirstOrDefault(merchant => merchant.MerchantOrdinal == i);
            if (showOrdinaryRelics)
            {
                AddOrdinaryRelic(PriceSlot.Left, offers?.Left.RelicKey, offers?.Left.Rarity, offers?.Quotes?.Left);
                AddOrdinaryRelic(PriceSlot.Middle, offers?.Middle.RelicKey, offers?.Middle.Rarity, offers?.Quotes?.Middle);
            }
            void AddOrdinaryRelic(PriceSlot id, ModelKey? key, RelicSequenceKind? rarity, int? price)
            {
                Control row;
                if (key is { } item)
                {
                    var name = _contentNames!.Resolve(item, GameContentKind.Relic);
                    row = WRelicTile(item, name, null, ShopPriceTag(shelf, id, item, name, price));
                }
                else row = WNote((rarity.HasValue ? Text("rarity." + rarity.Value.ToString().ToLowerInvariant()) + " · " : "")
                    + Text("predictor.unavailable"));
                row.Name = "ShopRelic" + id;
                col.AddChild(row);
            }
            var right = Exclusive(i, offers);
            if (showOrdinaryRelics)
                AddOrdinaryRelic(PriceSlot.Right, right, null, offers?.Quotes?.Right);
            else if (right is { } relic)
                col.AddChild(WRelicTile(relic, _contentNames!.Resolve(relic, GameContentKind.Relic), null));
            else WEmpty(col);
            if (normalShop) AddShopPotions(inventory, shelf, stock);
            var cards = colorless?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == i);
            if (cards is not null)
            {
                var cardRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                cardRow.AddThemeConstantOverride("separation", columnGap);
                cardRow.AddChild(WShopCard(shelf, PriceSlot.UncommonCard, cards.UncommonColorless, cards.UncommonPriceRoll));
                cardRow.AddChild(WShopCard(shelf, PriceSlot.RareCard, cards.RareColorless, cards.RarePriceRoll));
                shelf.Body.AddChild(cardRow);
            }
            else WEmpty(shelf.Body);
        }
        ShowRelicTargets(parent, "RelicPreviewSearchScope");
        var bags = WResponsiveGrid(parent, "RelicBagPreviews", 560, LastRequest?.PlayersCount == 1 ? 2 : 1);
        bags.SizeFlagsVertical = SizeFlags.ExpandFill;
        var playerBag = RenderRelicPreviewRow(bags, run is null ? "predictor.player_relic_bag" : "predictor.initial_player_relic_bag", PlayerRelicLanes().ToArray());
        playerBag.Name = "PlayerRelicBagPreview";
        if (LastRequest?.PlayersCount == 1) AlignRelicPreviewRows(playerBag, RenderInitialTreasureRelicPreview(bags));
        return grid;
    }
    private VBoxContainer RenderInitialTreasureRelicPreview(Node parent)
    {
        var section = WCard(parent, "", compact: true);
        section.GetParent<PanelContainer>().SizeFlagsVertical = SizeFlags.ExpandFill;
        section.AddThemeConstantOverride("separation", 4);
        section.Name = "InitialTreasureRelicPreview";
        section.AddChild(WLabel(Text("predictor.treasure.initial_order_title"), true, 18));
        section.AddChild(new Control { Name = "ChestDeductionSpacer", MouseFilter = MouseFilterEnum.Ignore });
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 4);
        // The chest has no rarity headings. Use the matching line for its hint.
        var caption = new MarginContainer { Name = "InitialTreasureRaritySpacer" };
        caption.AddChild(Teaching("hint.analysis.chest"));
        body.AddChild(caption);
        section.AddChild(body);
        var sequences = LastFacts?.Relics;
        if (sequences is null || !TryGetProjectionRoot(out ulong rootHash)) { WEmpty(body); return section; }
        var profile = LastRequest!.Authority.ProfileId == RolltheSpire2.Compatibility.RuntimeProfileId.Beta111
            ? RolltheSpire2.Compatibility.Beta111Profile.Instance : _runtime.Profile;
        var prediction = ObservePreview("InitialTreasureOrder", () => TreasureRelicPredictor.PredictInitialOrderPreview(profile, rootHash, sequences));
        if (prediction?.Status != SeedDomainEvaluationStatus.Evaluated) { WEmpty(body); return section; }
        var grid = new GridContainer { Name = "InitialTreasureRelicEntries", Columns = 3,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 4);
        body.AddChild(grid);
        foreach (var entry in prediction.Entries)
        {
            Control tile = entry.RelicKey is { } relic
                ? WRelicPreviewTile(new RelicSequenceEntryViewModel(entry.EncounterOrdinal,
                    GameContentDisplayPresentationBuilder.BuildRelic(relic, _contentNames!, false), entry.Precision,
                    _uiText!.Get(UiTextKey.Precision(entry.Precision)), entry.EvidenceCode.ToString()), compact: true)
                : WNote(Text("predictor.treasure.none"));
            tile.SizeFlagsVertical = SizeFlags.ExpandFill;
            tile.Name = "InitialTreasureRelic" + entry.EncounterOrdinal;
            grid.AddChild(tile);
        }
        return section;
    }
    private static void AlignRelicPreviewRows(VBoxContainer playerBag, VBoxContainer chestBag)
    {
        var rarityGroups = playerBag.GetChild<GridContainer>(2).GetChildren().OfType<VBoxContainer>().ToArray();
        var chestBody = chestBag.GetChild<VBoxContainer>(2);
        var heights = new List<Control[]>
        {
            new[] { playerBag.GetChild<Control>(0), chestBag.GetChild<Control>(0) },
            rarityGroups.Select(group => group.GetChild<Control>(0)).Append(chestBody.GetChild<Control>(0)).ToArray()
        };
        if (chestBody.GetChildren().OfType<GridContainer>().FirstOrDefault() is { } chestGrid)
            for (int row = 0; row < 3; row++)
                heights.Add(rarityGroups.Select(group => group.GetChild<VBoxContainer>(1))
                    .Where(entries => entries.GetChildCount() > row).Select(entries => entries.GetChild<Control>(row))
                    .Concat(chestGrid.GetChildren().OfType<Control>().Skip(row * 3).Take(3)).ToArray());
        var deduction = playerBag.GetChild<Label>(1);
        var spacer = chestBag.GetChild<Control>(1);
        spacer.Visible = deduction.Visible;
        if (deduction.Visible) heights.Add([deduction, spacer]);
        bool pending = false;
        void QueueAlignment()
        {
            if (pending) return;
            pending = true;
            Callable.From(() =>
            {
                pending = false;
                if (!IsInstanceValid(playerBag) || !IsInstanceValid(chestBag) || !playerBag.IsInsideTree() || !chestBag.IsInsideTree()) return;
                foreach (var group in heights)
                {
                    float height = group.Max(control => control.GetMinimumSize().Y);
                    foreach (var control in group) control.CustomMinimumSize = new Vector2(control.CustomMinimumSize.X, height);
                }
            }).CallDeferred();
        }
        chestBody.GetChild(0).GetChild<Control>(0).VisibilityChanged += QueueAlignment;
        playerBag.Resized += QueueAlignment;
        chestBag.Resized += QueueAlignment;
        foreach (var control in heights.SelectMany(group => group)) control.MinimumSizeChanged += QueueAlignment;
        QueueAlignment();
    }
    private static GridContainer WResponsiveGrid(Node parent, string name, int itemWidth, int maximumColumns)
    {
        var grid = new GridContainer { Name = name, Columns = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        grid.Resized += () => grid.Columns = Math.Clamp((int)((grid.Size.X + 10) / (itemWidth + 10)), 1, maximumColumns);
        parent.AddChild(grid);
        return grid;
    }

    private Color WRelicRarityColor(RelicSequenceKind kind) => kind switch
    {
        RelicSequenceKind.Uncommon => new Color("AFC9E5"),
        RelicSequenceKind.Rare => _palette.Color(_palette.Selected),
        _ => _palette.Color(_palette.Secondary)
    };

    private VBoxContainer RenderRelicPreviewRow(Node parent, string titleKey, IReadOnlyList<RelicSequenceLaneViewModel> lanes)
    {
        var section = WCard(parent, "", compact: true);
        section.GetParent<PanelContainer>().SizeFlagsVertical = SizeFlags.ExpandFill;
        section.AddThemeConstantOverride("separation", 4);
        var title = WLabel(Text(titleKey), true); title.AddThemeFontSizeOverride("font_size", 18);
        section.AddChild(title);
        var premise = WNote(titleKey == "predictor.player_relic_bag" ? RelicLanePremise() ?? "" : "");
        premise.Visible = premise.Text.Length > 0;
        section.AddChild(premise);
        var row = new GridContainer { Columns = 3,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("h_separation", 10);
        section.AddChild(row);

        foreach (var (kind, rarityKey) in new[]
                 {
                     (RelicSequenceKind.Common, "rarity.common"),
                     (RelicSequenceKind.Uncommon, "rarity.uncommon"),
                     (RelicSequenceKind.Rare, "rarity.rare")
                 })
        {
            var group = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            group.AddThemeConstantOverride("separation", 4);
            row.AddChild(group);
            var rarity = WLabel(Text(rarityKey)); rarity.Modulate = WRelicRarityColor(kind);
            group.AddChild(rarity);
            var entries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            entries.AddThemeConstantOverride("separation", 4);
            group.AddChild(entries);
            var lane = lanes.FirstOrDefault(item => item.Kind == kind);
            if (lane is null) { WEmpty(entries); continue; }
            foreach (var entry in lane.FullEntries.OrderBy(item => item.Position).Take(3))
            {
                var tile = WRelicPreviewTile(entry, compact: true);
                tile.SizeFlagsVertical = SizeFlags.ExpandFill;
                entries.AddChild(tile);
            }
            if (entries.GetChildCount() == 0) entries.AddChild(WNote(Text(lane.Precision == PredictionPrecision.Exact
                ? "predictor.analysis.bag_empty" : "predictor.unavailable")));
        }
        return section;
    }
    private Control WRelicPreviewTile(RelicSequenceEntryViewModel entry, bool compact = false) =>
        WInventoryTile(entry.RelicDisplay.ModelKey, GameContentKind.Relic, entry.RelicDisplay.DisplayName,
            entry.Position.ToString("D2"), null, compact);

    private int? ReadMerchantCost(ModelKey key) => ObservePreview<int?>($"ShopRelicPrice/{key}", () =>
    {
        if (UsesOrdinaryEnvironment)
        {
            // RelicModel.MerchantCost, normal inventory only. The third slot
            // can consume a Common, so use the actual lane rather than its slot.
            if (key == BaseGameModelKeys.OrdinaryRelics.Circlet) return 1;
            return LastFacts?.Relics?.Lanes.FirstOrDefault(lane => lane.FullEntries.Any(e => e.RelicKey == key))?.Kind switch
            {
                RelicSequenceKind.Common => 175, RelicSequenceKind.Uncommon => 225,
                RelicSequenceKind.Rare => 275, RelicSequenceKind.Shop => 200, _ => null
            };
        }
        var model = ModelDb.GetByIdOrNull<RelicModel>(new ModelId(key.Category, key.Entry));
        // Native getters depend only on the relic model. A mod override can require live state.
        if (model?.GetType().GetProperty(nameof(RelicModel.MerchantCost))?.GetMethod?.DeclaringType?.Assembly
            != typeof(RelicModel).Assembly) return null;
        return model.MerchantCost;
    });

    private Control WRelicTile(ModelKey key, string displayName, string? position, Control? priceTag = null) =>
        WInventoryTile(key, GameContentKind.Relic, displayName, position, priceTag);

    private Control WInventoryTile(ModelKey key, GameContentKind kind, string displayName, string? position,
        Control? priceTag, bool compact = false)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var box = _palette.Box(_palette.Canvas);
        box.ContentMarginLeft = box.ContentMarginRight = priceTag is null ? 6 : 4;
        box.ContentMarginTop = box.ContentMarginBottom = compact ? 2 : 4;
        panel.AddThemeStyleboxOverride("panel", box);
        UiTooltip.BindItem(panel, key, kind, displayName);
        var tile = new HBoxContainer { CustomMinimumSize = new Vector2(0, compact ? 34 : 40),
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddChild(tile);
        tile.AddThemeConstantOverride("separation", priceTag is null ? 6 : 4);
        if (position is not null)
        {
            var number = _palette.Label(position, 12, true);
            number.CustomMinimumSize = new Vector2(18, 0);
            number.HorizontalAlignment = HorizontalAlignment.Right;
            tile.AddChild(number);
        }
        var icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = compact ? new Vector2(32, 32) : new Vector2(36, 36),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
            Texture = _icons.Resolve(key, kind, IconVariant.Small).Texture,
        };
        tile.AddChild(icon);
        var name = WLabel(displayName, title: true, fontSize: 15);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MouseFilter = MouseFilterEnum.Ignore;
        if (priceTag is null) tile.AddChild(name);
        else
        {
            var details = WColumn();
            details.MouseFilter = MouseFilterEnum.Ignore;
            details.AddThemeConstantOverride("separation", 0);
            details.AddChild(name);
            details.AddChild(priceTag);
            tile.AddChild(details);
        }
        return panel;
    }
    private void ShowMapRail(bool visible)
    {
        // Only the Shops & Relics page changes column width; other absent maps keep their space.
        _wbRight.Visible = visible;
    }
    private Control WSequenceIcon(RelicSequenceEntryViewModel entry)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(54, 66) };
        var box = _palette.Box(_palette.Canvas);
        box.ContentMarginLeft = box.ContentMarginRight = 7;
        box.ContentMarginTop = box.ContentMarginBottom = 4;
        panel.AddThemeStyleboxOverride("panel", box);
        UiTooltip.BindItem(panel, entry.RelicDisplay.ModelKey, GameContentKind.Relic, entry.RelicDisplay.DisplayName);
        var col = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 2); panel.AddChild(col);
        col.AddChild(new TextureRect { Texture = _icons.Resolve(entry.RelicDisplay.ModelKey, GameContentKind.Relic, IconVariant.Small).Texture,
            CustomMinimumSize = new Vector2(40, 40), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
        var number = _palette.Label(entry.Position.ToString("D2"), 12, true);
        number.HorizontalAlignment = HorizontalAlignment.Center; col.AddChild(number);
        return panel;
    }
    internal void OpenActOverview(int act)
    {
        _wbPage = act - 1;
        _routeSubview = false;
        _reportScroll.ScrollVertical = _reportScroll.ScrollHorizontal = 0;
    }

    private void RenderActOverview(int act)
    {
        var modes = new HBoxContainer { Name = "ActOverviewHeader" };
        modes.AddThemeConstantOverride("separation", 10);
        var opening = act == 1 && _customOpening is null && !_routeSubview ? ReportSection("NeowSection") : null;
        if (opening is null) _wbCenter.AddChild(modes);
        else
        {
            var inset = new MarginContainer();
            inset.AddThemeConstantOverride("margin_top", 3);
            opening.AddChild(inset);
            inset.AddChild(modes);
        }
        var ancient = _viewModel!.AncientDomain.Items.FirstOrDefault(a => a.Act == act);
        if (act == 1 && _customOpening is null && !OverviewStartsWithNeow)
            modes.AddChild(WLabel(Text("predictor.live.without_neow"), true));
        else if (act == 1 && _customOpening is null)
            modes.AddChild(WObject(new("EVENT", "NEOW"), GameContentKind.Ancient, Text("predictor.overview.neow"), 30));
        else if (act == 1 && HasPartyChest || EnableDistributionFixture)
            modes.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        else modes.Hide();
        if (act == 1 && HasPartyChest)
        {
            var chest = WAction("query.treasure.party.title");
            chest.Name = "PartyChestShortcut";
            chest.Pressed += () => { OpenPartyChestOverview(); OpenReport(); };
            modes.AddChild(chest);
        }
        // The seed-information route entry is temporarily hidden. Retain its
        // runtime for dedicated route checks and future entry restoration.
        if (_routeSubview) { AddModelPremise(_wbRight, SeedPredictionDomainSelection.World); RenderRouteRuntime(act); return; }
        var actInfo = _viewModel!.EventPoolSequenceDomain.Items.FirstOrDefault(a => a.Act == act);
        var actKey = OverviewActKey(act);
        ShowMapGoals(act);
        bool mapSupported = SupportsOverviewMap(act, actKey);
        bool showUnknownRooms = mapSupported || _liveUnknownRooms is { } live && act <= live.Act;
        if (opening is not null) RenderOpeningInspector(opening);
        else if (act == 1 && _customOpening is not null) RenderCustomOpening(_customOpening);
        if (act > 1 && SharedRoomIssue is { Length: > 0 } roomIssue &&
                 LastFacts!.World!.EventPoolSequencePrediction is null && actInfo is null &&
                 !_viewModel.BossDomain.Items.Any(b => b.Act == act) &&
                 !_viewModel.AncientDomain.Items.Any(a => a.Act == act) &&
                 !_viewModel.EncounterSequences.Any(a => a.Act == act))
        {
            var section = WCard(_wbCenter, Text("predictor.world.missing_rooms"));
            section.Name = "UnavailableActRooms";
            ShowAncientOffers(section, act);
            ShowWorldGoals(section, act);
            section.AddChild(WNote(WorldIssueText(roomIssue, "predictor.world.rooms_unknown")));
            if (showUnknownRooms) BuildUnknownSequenceCard(act);
        }
        else
        {
            if (act > 1)
            {
                if (ancient?.AncientDisplay.ModelKey.IsValid == true) RenderAncientInspector(ancient);
                else
                {
                    var section = WCard(_wbCenter, Text("predictor.ancient_options"));
                    ShowAncientOffers(section, act);
                    var message = ancient?.OptionIssueCode == "AncientIdentityPoolEmpty" ? Text("predictor.world.ancient_empty") :
                        WorldIssueText(_viewModel.AncientDomain.IssueCode, "predictor.world.ancient_unknown");
                    section.AddChild(WNote(message));
                }
            }
            if (showUnknownRooms) BuildUnknownSequenceCard(act);
            RenderEventInspector(act, actInfo);
            _combatSurface = ReportSection("CombatDetails");
            PopulateCombatDetails(act);
        }
        ShowMapRail(true);
        var controlsScroll = WScroll();
        controlsScroll.Name = "PredictorMapControlsScroll";
        controlsScroll.FollowFocus = true;
        controlsScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
        _wbRight.AddChild(controlsScroll);
        var controls = WColumn();
        controls.AddThemeConstantOverride("separation", 4);
        controlsScroll.AddChild(controls);
        var mapHeader = new HBoxContainer { Name = "PredictorMapHeader", CustomMinimumSize = new Vector2(0, WorkspaceLayout.HeaderHeight) };
        controls.AddChild(mapHeader);
        AddModelPremise(controls, SeedPredictionDomainSelection.World);
        AddMapWitnessEntry(controls, act);
        var seen = SeenMap(act);
        bool canSwitch = mapSupported && act == 2 && actKey.Entry == "HIVE" && seen is null;
        string mapTitle = seen is not null ? "predictor.map.played" :
            canSwitch && SpoilsPreview ? (UsesHunterMap ? "predictor.map.spoils_hunter" : "predictor.map.spoils_title") :
            UsesHunterMap ? "predictor.map.hunter" :
            ShowsStandardMapReference ? "predictor.live.map_reference" : "predictor.map";
        var caption = WLabel(_uiText!.Format(mapTitle, act), true);
        mapHeader.AddChild(caption);
        if (canSwitch)
        {
            var toggle = new CheckButton { Name = "SpoilsMapToggle", Text = Text("predictor.map.spoils_toggle"),
                ButtonPressed = SpoilsPreview };
            toggle.Toggled += SetSpoilsPreview;
            controls.AddChild(toggle);
        }
        if (act == 3 && actKey.Entry == "THINGS_JOURNEY" &&
            LastRequest?.Authority.WorldAuthority?.Beta109Generation?.OrderedActCatalog.Any(a => a.ThingsAct && a.ActKey == actKey) == true)
        {
            if (seen == null) caption.Text = Text("predictor.map.journey_title");
            controls.AddChild(WNote(Text("predictor.map.things_journey")));
            var graph = ObservePreview("JourneyMap", () => seen?.Map(LastFacts!.CanonicalSeed, act) ??
                (UsesHunterMap ? null : ThingsJourneyMap.Preview(LastFacts!.CanonicalSeed, actKey,
                    ModelDb.GetById<ActModel>(new ModelId(actKey.Category, actKey.Entry)), LastRequest.Ascension,
                    LastRequest.PlayersCount > 1)));
            if (graph == null) { controls.AddChild(WNote(Text("ui1.map.unavailable"))); return; }
            var preview = new VerticalMapView { Name = "Act3OverviewMap", ReadOnly = true, PreferredRoomSize = 30,
                SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 4 };
            _wbRight.AddChild(preview);
            preview.SetBackgroundColor(new Color(0.06f, 0.09f, 0.16f));
            var portraits = _viewModel!.BossDomain.Items.Where(b => b.Act == act).OrderBy(b => b.Ordinal)
                .Select(b => _icons.Resolve(b.BossDisplay.ModelKey, GameContentKind.Encounter, IconVariant.WorldCompendiumBossIcon).Texture).ToArray();
            if (graph.Points.First(p => p.Type == MapPointType.Boss).Position.Column == 6) Array.Reverse(portraits);
            var guide = _viewModel.AncientDomain.Items.FirstOrDefault(a => a.Act == act);
            preview.Bind(graph, portraits, guide == null ? null : _icons.Resolve(guide.AncientDisplay.ModelKey,
                GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon).Texture, _uiText!);
            preview.SetWalkedRoute(seen);
            return;
        }
        if (!mapSupported)
        { controls.AddChild(WNote(Text("ui1.map.unavailable"))); return; }
        if (!actKey.IsValid)
        { controls.AddChild(WNote(Text("predictor.map_act_unknown"))); return; }
        Button MapAction(string name, string key)
        {
            var button = _palette.CompactButton(Text(key), 36, 15);
            button.Name = name;
            button.ClipText = false;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            button.Disabled = true;
            mapHeader.AddChild(button);
            return button;
        }
        var undoRoute = MapAction("UndoMapRoute", "workflow.conditions.undo");
        var clearRoute = MapAction("ClearMapRoute", "ui1.map.route.clear");
        // Keep room counts visible above the map even with the longer English title.
        var available = WorkspaceLayout.RightRailWidth - 2 * WorkspaceLayout.ColumnInset -
            undoRoute.GetCombinedMinimumSize().X - clearRoute.GetCombinedMinimumSize().X -
            2 * mapHeader.GetThemeConstant("separation") - controlsScroll.GetVScrollBar().GetCombinedMinimumSize().X - 4;
        for (int size = 20; size > 15 && caption.GetThemeFont("font").GetStringSize(caption.Text, fontSize: size).X > available; size--)
            caption.AddThemeFontSizeOverride("font_size", size - 1);
        var routeStatus = WNote("");
        routeStatus.Name = "MapRouteStatus";
        routeStatus.Hide();
        controls.AddChild(routeStatus);
        if (IsCurrentObservedAct(act)) controls.MoveChild(routeStatus, 1);
        var saveNotice = WNote(""); saveNotice.Name = "MapRouteSaveNotice";
        controls.AddChild(saveNotice);
        saveNotice.Hide();
        var mapStats = new GridContainer { Name = "MapMaximums", Columns = 4, CustomMinimumSize = new Vector2(0, 34) };
        mapStats.AddThemeConstantOverride("h_separation", 4);
        mapStats.AddThemeConstantOverride("v_separation", 4);
        controls.AddChild(mapStats);
        var routeBrowser = new HBoxContainer { Name = "MapRouteBrowser", Visible = false };
        controls.AddChild(routeBrowser);
        controls.AddChild(Teaching("hint.analysis.map"));
        // Let translations use one or two extra lines above the fixed map. Only
        // the controls can scroll when route details need more than this.
        controls.MinimumSizeChanged += () =>
            controlsScroll.CustomMinimumSize = new(0, Math.Min(208, MathF.Ceiling(controls.GetCombinedMinimumSize().Y)));
        var actModel = ObservePreview("MapAppearance:" + actKey.Serialized,
            () => ModelDb.GetById<ActModel>(new ModelId(actKey.Category, actKey.Entry)));
        if (actModel is null && seen is null)
        {
            controls.AddChild(WNote(Text("ui1.map.unavailable")));
            return;
        }
        var mapPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 4 };
        var background = actModel is not null && actModel.GetType().Assembly == typeof(ActModel).Assembly
            ? actModel.MapBgColor : new Color(0.06f, 0.09f, 0.16f);
        mapPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = background,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        _wbRight.AddChild(mapPanel);
        var surface = new VerticalMapView { Name = $"Act{act}OverviewMap", PreferredRoomSize = 30 };
        surface.SetBackgroundColor(background);
        mapPanel.AddChild(surface);
        LoadOverviewMap(act, actKey, surface, mapStats, undoRoute, clearRoute, routeStatus, saveNotice, routeBrowser, modes);
    }
    private bool SupportsOverviewMap(int act, ModelKey key) =>
        SeenMap(act) is not null ||
        LastRequest?.Authority.ProfileId == RolltheSpire2.Compatibility.RuntimeProfileId.Beta111 &&
        (!key.IsValid || StandardMapLayout.Supports(LastRequest.Authority.WorldAuthority?.Beta109Generation,
            act, key, LastRequest.PlayersCount > 1));

    private async void LoadOverviewMap(int act, ModelKey actKey, VerticalMapView surface, GridContainer mapStats,
        Button undoRoute, Button clearRoute, Label routeStatus, Label saveNotice, HBoxContainer routeBrowser, HBoxContainer modes)
    {
        var request = LastRequest!;
        var cancellation = (_overviewLifetime ??= new CancellationTokenSource()).Token;
        var bosses = _viewModel!.BossDomain.Items.Where(b => b.Act == act).OrderBy(b => b.Ordinal).ToArray();
        var ancient = _viewModel.AncientDomain.Items.FirstOrDefault(a => a.Act == act);
        try
        {
            var map = await GetOverviewMap(act, actKey, cancellation);
            // A premise-only request revision shares this map's authority and
            // lifetime. A new seed/context cancels the lifetime in ShowFacts.
            if (cancellation.IsCancellationRequested || !IsInstanceValid(surface) || !surface.IsInsideTree() ||
                !ReferenceEquals(LastRequest?.Authority, request.Authority) || _wbPage != act - 1) return;
            using var update = surface.BeginUpdate();
            surface.Bind(map, bosses.Select(b => _icons.Resolve(b.BossDisplay.ModelKey, GameContentKind.Encounter, IconVariant.WorldCompendiumBossIcon).Texture).ToArray(),
                ancient is null ? null : _icons.Resolve(ancient.AncientDisplay.ModelKey, GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon).Texture, _uiText!);
            if (SeenMap(act) is { } observed && !observed.HasForwardEdgesOnly())
            {
                surface.ReadOnly = true;
                surface.SetWalkedRoute(observed);
                undoRoute.Hide();
                clearRoute.Hide();
                modes.Hide();
                mapStats.Hide();
                Bootstrap.RuntimeLog.Info($"liveMapViewOnly=true;act={act};reason=NonForwardOrMissingEdge");
                return;
            }
            RenderMapStats(map, surface, mapStats, undoRoute, clearRoute, routeStatus, saveNotice, routeBrowser, modes);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            FeedbackAction?.Invoke("OverviewMap", request.RequestId.Serialized,
                new { request.OriginalSeed, Act = act, Error = ex.ToString() }, true);
            RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex,
                "PredictionOverviewMapFailed", nameof(AnalysisPage), "OverviewMap", "issues.capture_failed",
                correlationId: $"request={request.RequestId.Serialized};seed={request.OriginalSeed};act={act}");
            if (!cancellation.IsCancellationRequested && IsInstanceValid(surface) && surface.IsInsideTree())
            {
                mapStats.GetParent().AddChild(WLabel(Text("ui1.map.unavailable")));
            }
        }
    }
    private void RenderMapStats(MapPrediction map, VerticalMapView surface, GridContainer row, Button undoRoute,
        Button clearRoute, Label routeStatus, Label saveNotice, HBoxContainer routeBrowser, HBoxContainer modes)
    {
        int act = map.ActIndex + 1;
        var originalRoute = _overviewRoutes.GetValueOrDefault(act);
        RestoreDrawnRoute(map);
        var allRoutes = new MapRouteSet(map);
        var seen = SeenMap(act);
        var walkedCoords = seen?.Walked ?? [];
        bool currentMap = seen is not null && IsCurrentObservedAct(act);
        var travel = currentMap ? _observedTravel : default;
        string? travelHint = travel.Flight || seen is null && AppliesMapModifier("FLIGHT") ? Text("predictor.map.travel_flight") :
            travel.WingedBootsUsesLeft > 0 || travel.WingedBootsExhausted
                ? _uiText!.Format("predictor.map.travel_boots", travel.WingedBootsUsesLeft) : null;
        MapPointType? selected = _overviewRouteMetrics.TryGetValue(act, out var metric) ? metric : null;
        MapRouteSet? optimalRoutes = null;
        System.Numerics.BigInteger rank = 0;
        var extrema = new Dictionary<MapPointType, MapRouteSet>();
        var buttons = new List<(MapPointType Type, Button Button)>();
        var previous = WAction("ui1.map.route.previous"); previous.Name = "PreviousMapRoute";
        previous.Text = "‹"; UiTooltip.Set(previous, Text("ui1.map.route.previous"));
        var routeCount = WNote(""); routeCount.Name = "MapRouteCount";
        routeCount.HorizontalAlignment = HorizontalAlignment.Center;
        routeCount.AutowrapMode = TextServer.AutowrapMode.Off;
        routeCount.ClipText = true; routeCount.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var next = WAction("ui1.map.route.next"); next.Name = "NextMapRoute";
        next.Text = "›"; UiTooltip.Set(next, Text("ui1.map.route.next"));
        routeBrowser.AddChild(previous); routeBrowser.AddChild(routeCount); routeBrowser.AddChild(next);
        void SetRouteStatus(string message, int? after = null)
        {
            string? hint = after < travel.WingedBootsUsesLeft
                ? _uiText!.Format(travel.Flight ? "predictor.map.travel_both_plan" : "predictor.map.travel_boots_plan",
                    travel.WingedBootsUsesLeft, after.Value)
                : travelHint;
            routeStatus.Text = string.IsNullOrEmpty(message) ? hint ?? "" : hint is null ? message : message + "\n" + hint;
            routeStatus.Visible = routeStatus.Text.Length > 0;
        }
        Action? endCombinationPreview = null;
        void PresentRoute() => ShowRoute(refreshRooms: true);
        void ShowRoute(bool refreshRooms)
        {
            endCombinationPreview?.Invoke();
            if (refreshRooms) RefreshUnknownSequenceRows();
            using var update = surface.BeginUpdate();
            var route = _overviewRoutes.GetValueOrDefault(act);
            bool routeUnavailable = route is null && ReadSavedPlayedRoute(act) is not null;
            surface.SetPointTypeHighlight(selected);
            surface.SetRoute(route?.Coordinates, committed: route is not null, clearStroke: true, showFlightJumps: currentMap);
            surface.SetUnknownRooms(null);
            surface.SetWalkedRoute(seen);
            SetRouteStatus(routeUnavailable ? Text("predictor.map.travel_route_unavailable") :
                seen is null ? "" : Text("predictor.map.walked"));
            undoRoute.Disabled = !_overviewRouteUndo.ContainsKey(act);
            clearRoute.Disabled = route is null && !routeUnavailable;
            RefreshRouteSaveNotice(act, saveNotice, clearRoute);
            routeBrowser.Visible = optimalRoutes is not null;
            previous.Disabled = next.Disabled = optimalRoutes is null || optimalRoutes.Count <= 1;
            if (optimalRoutes is not null)
            {
                rank = optimalRoutes.Rank(route!.Coordinates);
                routeCount.Text = _uiText!.Format("predictor.design.map_route_count", rank + 1, optimalRoutes.Count);
            }
            foreach (var item in buttons) _palette.SetActive(item.Button, item.Type == selected);
            if (route is null) return;
            int walked = MapRouteSet.WalkedPrefixLength(route.Coordinates, walkedCoords);
            if (walked < 0)
            {
                SetRouteStatus(Text("predictor.map.diverged"));
                return;
            }
            int first = _liveUnknownRooms?.Act ?? 1;
            if (act < first) return;
            int draws = 0;
            for (int earlier = first; earlier < act; earlier++)
            {
                if (!_overviewRoutes.TryGetValue(earlier, out var preceding))
                {
                    SetRouteStatus(_uiText!.Format("predictor.design.map_prior", earlier));
                    return;
                }
                int prefix = MapRouteSet.WalkedPrefixLength(preceding.Coordinates, SeenMap(earlier)?.Walked ?? []);
                if (prefix < 0)
                {
                    SetRouteStatus(Text("predictor.map.diverged"));
                    return;
                }
                draws += OrdinaryUnknownRoomPredictor.CountVisits(preceding, prefix);
            }
            var sequence = OrdinaryUnknownRoomPredictor.ForRoute(route, UnknownCursor(act, draws), PreviewJuzuRule,
                walked, act == _liveUnknownRooms?.Act && _liveUnknownRooms.PreviousWasShop);
            surface.SetUnknownRooms(sequence.Steps);
            SetRouteStatus(Text("predictor.design.map_drawn"), travel.WingedBootsUsesLeft > 0
                ? allRoutes.RemainingBoots(route.Coordinates, walkedCoords, travel.WingedBootsUsesLeft, travel.Flight) : null);
        }
        void SelectMetric(MapPointType? type)
        {
            selected = type;
            optimalRoutes = type is { } value ? extrema[value] : null;
            if (type is { } saved) _overviewRouteMetrics[act] = saved;
            else _overviewRouteMetrics.Remove(act);
            if (optimalRoutes is not null && (!_overviewRoutes.TryGetValue(act, out var current) || !optimalRoutes.IsLegal(current.Coordinates)))
                _overviewRoutes[act] = new MapRouteCommitment(map, optimalRoutes.At(0));
        }
        void ChangeRoute(Action change)
        {
            ChangeOverviewRoute(act, change);
            PresentRoute();
        }
        void Browse(int delta)
        {
            if (optimalRoutes is null) return;
            rank = (rank + delta + optimalRoutes.Count) % optimalRoutes.Count;
            ChangeRoute(() => _overviewRoutes[act] = new MapRouteCommitment(map, optimalRoutes.At(rank)));
        }
        previous.Pressed += () => Browse(-1);
        next.Pressed += () => Browse(1);
        surface.StrokeFinished += stroke =>
        {
            var route = currentMap
                ? allRoutes.MatchFrom(stroke, walkedCoords, travel.WingedBootsUsesLeft, travel.Flight)
                : allRoutes.MatchFrom(stroke, walkedCoords);
            ObserveAction("DrawMapRoute", new
            {
                Act = act, Stroke = stroke, WasCurrentMap = currentMap, Walked = walkedCoords,
                travel.WingedBootsUsesLeft, travel.Flight, Matched = route.Length > 0, Route = route
            });
            if (route.Length == 0) { PresentRoute(); return; }
            ChangeRoute(() =>
            {
                _overviewRoutes[act] = currentMap
                    ? new MapRouteCommitment(map, route, walkedCoords, travel.WingedBootsUsesLeft, travel.Flight)
                    : new MapRouteCommitment(map, route, walkedCoords);
                SelectMetric(null);
            });
        };
        clearRoute.Pressed += () => ChangeRoute(() => { _overviewRoutes.Remove(act); SelectMetric(null); });
        undoRoute.Pressed += () =>
        {
            if (!_overviewRouteUndo.TryGetValue(act, out var undo)) return;
            var before = _overviewRoutes.GetValueOrDefault(act);
            if (undo.Route is null) _overviewRoutes.Remove(act);
            else _overviewRoutes[act] = undo.Route;
            SelectMetric(undo.Metric);
            bool saved = StoreDrawnRoute(act, undo.Unavailable);
            if (saved) _overviewRouteUndo.Remove(act);
            ObserveAction("UndoMapRoute", new { Act = act, Before = before?.Coordinates,
                After = undo.Route?.Coordinates, Saved = saved });
            PresentRoute();
        };
        foreach (var (type, textKey) in new[]
                 {
                     (MapPointType.RestSite, "query.map.node.rest"),
                     (MapPointType.Elite, "query.map.node.elite"),
                     (MapPointType.Unknown, "query.map.node.unknown"),
                     (MapPointType.Monster, "query.map.node.monster")
                 })
        {
            var routes = new MapRouteSet(map, type);
            extrema[type] = routes;
            int maximum = routes.Value;
            var button = _palette.Button("");
            button.Name = "MapMaximum" + type;
            var content = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            content.AddThemeConstantOverride("separation", 5);
            button.AddChild(content); content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            content.AddChild(new TextureRect { Texture = VerticalMapView.ResolveRoomIcon(type), CustomMinimumSize = new Vector2(24, 24),
                SizeFlagsVertical = SizeFlags.ShrinkCenter, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
            var valueLabel = _palette.Label(maximum.ToString(), 16); valueLabel.Name = "MaximumValue";
            valueLabel.VerticalAlignment = VerticalAlignment.Center; valueLabel.MouseFilter = MouseFilterEnum.Ignore;
            content.AddChild(valueLabel);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.AddThemeFontSizeOverride("font_size", 15);
            UiTooltip.Set(button, _uiText!.Format("ui1.map.route.max", Text(textKey), maximum));
            button.CustomMinimumSize = new Vector2(54, 34);
            button.Pressed += () => ChangeRoute(() => SelectMetric(selected == type ? null : type));
            row.AddChild(button);
            buttons.Add((type, button));
        }
        if (EnableDistributionFixture)
            endCombinationPreview = BindRouteCombinations(modes, allRoutes, surface, walkedCoords,
                previewStatus =>
                {
                    routeBrowser.Hide();
                    routeStatus.Text = previewStatus;
                    routeStatus.Show();
                    foreach (var item in buttons) _palette.SetActive(item.Button, false);
                },
                () => ShowRoute(refreshRooms: false),
                path => ChangeRoute(() =>
                {
                    _overviewRoutes[act] = new MapRouteCommitment(map, path);
                    SelectMetric(null);
                }));
        _refreshUnknownRoute = PresentRoute;
        SelectMetric(selected);
        // The sequence card already used this route unless a saved path or
        // the initial maximum was just applied. Later edits always refresh.
        ShowRoute(refreshRooms: !ReferenceEquals(originalRoute, _overviewRoutes.GetValueOrDefault(act)));
    }
}
