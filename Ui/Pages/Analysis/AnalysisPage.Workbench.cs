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

namespace RolltheSpire2.Ui.Pages.Analysis;

// Layout adapter over the existing document, opening selection and context controller.
// No Query draft, route simulation or alternate prediction authority lives here.
internal sealed partial class AnalysisPage
{
    private Control? _workbenchRoot;
    private VBoxContainer _wbCenter = null!, _wbRight = null!;
    private ScrollContainer _reportScroll = null!;
    private MarginContainer _wbMainInset = null!, _wbAuxiliaryInset = null!;
    private ColorRect _wbAuxiliaryDivider = null!;
    private readonly List<Button> _wbTabs = [];
    private int _wbPage;
    private bool _openingSubview = true;
    private bool _shopFullQueue;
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
        }
    }

    private IEnumerable<RelicSequenceLaneViewModel> PlayerRelicLanes()
    {
        foreach (var lane in _viewModel!.RelicSequenceDomain.Items)
        {
            if (_declaredCapsulePickups.Count == 0 || lane.Kind == RelicSequenceKind.Shop) { yield return lane; continue; }
            var remaining = RelicSequencePredictionResult.AfterDeclaredPickups(lane.FullEntries, _declaredCapsulePickups,
                entry => entry.RelicDisplay.ModelKey).Select((entry, i) => entry with { Position = i + 1 }).ToArray();
            yield return lane with { FullEntries = remaining, TotalCount = remaining.Length };
        }
    }

    private readonly WorkspacePalette _palette = WorkspacePalette.MainPanel;
    private static readonly string[] PageKeys = ["predictor.act1", "predictor.act2", "predictor.act3", "predictor.shops"];

    private void BuildWorkbench(IReadOnlyList<ModelKey> characters)
    {
        AddChild(_encounterPortraits);
        _neowChoiceStrip.HorizontalChoices = true;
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
        _wbMainInset.AddChild(centerScroll);
        var thumb = centerScroll.GetVScrollBar();
        foreach (var (part, color) in new[] { ("scroll", _palette.ContentSurface), ("grabber", _palette.Disabled),
                     ("grabber_highlight", _palette.Secondary), ("grabber_pressed", _palette.Active) })
        {
            var box = _palette.Box(color);
            MainPanelTheme.SetMargins(box, 6, 8, 6, 8);
            thumb.AddThemeStyleboxOverride(part, box);
        }
        var contentInset = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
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
        _wbCenter.AddThemeConstantOverride("separation", 18);
        report.AddChild(_wbCenter);
        _wbAuxiliaryInset = WorkbenchInset("PredictorAuxiliaryInset", WorkspaceLayout.RightRailLeft, WorkspaceLayout.RightRailWidth,
            WorkspaceLayout.HeaderHeight, WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);
        _workbenchRoot.AddChild(_wbAuxiliaryInset);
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

    private ColorRect WorkbenchDivider(string name, float left, float top, float height)
    {
        var divider = new ColorRect { Name = name, Position = new(left, top), Size = new(1, height),
            MouseFilter = MouseFilterEnum.Ignore };
        MainPanelTheme.SetBackground(divider, _palette.Line);
        _workbenchRoot!.AddChild(divider);
        return divider;
    }

    private void RefreshWorkbenchColumns()
    {
        bool shops = _wbPage == 3;
        _wbMainInset.Size = new(shops ? WorkspaceLayout.CanvasWidth - WorkspaceLayout.CenterLeft : WorkspaceLayout.CenterWidth,
            WorkspaceLayout.CanvasHeight - WorkspaceLayout.HeaderHeight);
        _wbAuxiliaryInset.Visible = _wbAuxiliaryDivider.Visible = !shops;
    }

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
    private void RefreshWorkbenchLabels()
    {
        RefreshWorkbenchColumns();
        RefreshFavoriteSeed();
        RefreshLiveRunNotice();
        for (int i = 0; i < _wbTabs.Count; i++)
        { RenderActTab(i); _palette.SetActive(_wbTabs[i], _wbPage == i); }
    }
    private void RenderWorkbench()
    {
        if (_workbenchRoot is null || _uiText is null) return;
        RefreshWorkbenchLabels();
        if (!_wbHasResult || _viewModel is null) return;
        _wbStatusKey = "";
        _unknownSequenceRows = null;
        _juzuToggle = null;
        _refreshUnknownRoute = null;
        _combatSurface = null; _ancientSurface = null; DetachOpeningDonors(); WClear(_wbCenter); WClear(_wbRight);
        // Clear the previous page's minimum width before restoring the narrower act body.
        RefreshWorkbenchColumns();
        _wbRight.CustomMinimumSize = Vector2.Zero;
        ShowMapRail(true);
        // Partial/Unknown domains do not erase other known domains.
        if (_wbPage == 3)
        {
            AddModelPremise(_wbCenter, SeedPredictionDomainSelection.RelicSequence);
            RenderShopOverview();
        }
        else RenderActOverview(_wbPage + 1);
    }

    private void OpenReport()
    {
        _reportScroll.ScrollVertical = 0;
        _reportScroll.ScrollHorizontal = 0;
        RenderWorkbench();
    }
    private void AddModelPremise(Node parent, SeedPredictionDomainSelection domain)
    {
        if (LastFacts is null || !LastFacts.ModelAssumptions.TryGetValue(domain, out var causes)) return;
        var reasons = RolltheSpire2.Presentation.Ui1.ReplayAssumptionPresentation.Describe(_uiText!, causes);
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
        row.AddChild(WLabel(name ?? _contentNames!.Resolve(key, kind), true)); return row;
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
        "PANDORAS_BOX" => Ui1TextKey.AncientConditionDarvPandorasBox,
        _ => null
    };

    private Control WAncientOption(ModelKey key, string name)
    {
        var identity = WCompactIdentity(key, GameContentKind.Relic, name, 32);
        BindWorkbenchTooltip(identity, key, GameContentKind.Relic, name);
        return identity;
    }
    private void RenderOpeningOverview()
    {
        if (_customOpening is null) RenderOpeningInspector();
        else RenderCustomOpening(_customOpening);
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
        BindWorkbenchTooltip(icon, key, kind, label);
        tile.AddChild(icon);
        var nameLabel = WLabel(label, title: true, fontSize: 16);
        nameLabel.CustomMinimumSize = new Vector2(0, 50);
        nameLabel.VerticalAlignment = VerticalAlignment.Center;
        nameLabel.MouseFilter = MouseFilterEnum.Ignore;
        tile.AddChild(nameLabel);
        return tile;
    }
    private Control WShopCard(ModelKey key, double priceRoll)
    {
        const float width = 100f, height = 142f, scale = .29f;
        var tile = new Control { CustomMinimumSize = new Vector2(width, height),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        BindWorkbenchTooltip(tile, key, GameContentKind.Card, _contentNames!.Resolve(key, GameContentKind.Card));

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
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 2);
        column.AddChild(tile);
        var price = ObservePreview<int?>($"ShopCardPrice/{key}", () =>
        {
            Enum.TryParse<EffectCardRarity>(model.Rarity.ToString(), out var rarity);
            return MerchantCardPrice.Calculate(rarity, model.Pool is ColorlessCardPool, priceRoll);
        });
        column.AddChild(WShopPrice(price, BoxContainer.AlignmentMode.Center));
        return column;
    }

    private Texture2D? _shopGoldIcon;
    private Control WShopPrice(int? gold, BoxContainer.AlignmentMode alignment)
    {
        var row = new HBoxContainer { Alignment = alignment, MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 4);
        const string iconPath = "res://images/packed/sprite_fonts/gold_icon.png";
        string description = gold is int amount ? _uiText!.Format("predictor.shop_relics.gold", amount)
            : Text("predictor.shop_relics.unknown_price");
        if (gold.HasValue && _shopGoldIcon is null && ResourceLoader.Exists(iconPath))
            _shopGoldIcon = GD.Load<Texture2D>(iconPath);
        string priceText = description;
        if (gold is int value && _shopGoldIcon is not null)
        {
            priceText = value.ToString();
            row.AddChild(new TextureRect { Texture = _shopGoldIcon, CustomMinimumSize = new Vector2(15, 15),
                Modulate = _palette.Color(_palette.Selected).Lightened(.18f),
                SizeFlagsVertical = SizeFlags.ShrinkCenter, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
        }
        var label = WLabel(priceText, fontSize: 15);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.AccessibilityName = description;
        label.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        if (gold.HasValue)
            label.AddThemeColorOverride("font_color", _palette.Color(_palette.Selected).Lerp(_palette.Color(_palette.Text), .5f));
        row.AddChild(label);
        return row;
    }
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
    private void RenderShopOverview()
    {
        ShowMapRail(false);
        var subpages = new HBoxContainer();
        subpages.AddThemeConstantOverride("separation", 12);
        _wbCenter.AddChild(subpages);
        var shops = _palette.Button(Text("predictor.shop_first_three"));
        var fullQueue = _palette.Button(Text("predictor.relic_full_queue"));
        shops.Name = "ShopPreviewTab"; fullQueue.Name = "FullRelicQueueTab";
        _palette.SetActive(shops, !_shopFullQueue);
        _palette.SetActive(fullQueue, _shopFullQueue);
        subpages.AddChild(shops);
        subpages.AddChild(fullQueue);
        shops.Pressed += () => { if (_shopFullQueue) { _shopFullQueue = false; OpenReport(); } };
        fullQueue.Pressed += () => { if (!_shopFullQueue) { _shopFullQueue = true; OpenReport(); } };

        if (_shopFullQueue)
        {
            RenderFullRelicQueues();
            return;
        }

        bool showOrdinaryRelics = LastRequest?.Authority.VersionResolution.SemanticProfileId ==
            RolltheSpire2.Compatibility.RngSemanticProfileId.Modern113;
        var run = _liveRunPremises is { GameMode: not "Blitz" } && _liveShopRun?.Rng.StringSeed == LastRequest?.OriginalSeed &&
            LastRequest?.Authority.ProfileId == Compatibility.RuntimeProfileId.Beta111 ? _liveShopRun : null;
        _displayedShopStock = run is null ? null : ObservePreview("LiveShopStock", () => LiveMerchantStock.Read(run, LastRequest!.PlayerSlotIndex));
        var current = _displayedShopStock;
        NormalMerchantRelicProjection? ordinary = null;
        if (showOrdinaryRelics)
        {
            if (run is not null && current is not null)
                ordinary = ObservePreview("LiveShopRelics", () => current.Project(run, LastRequest!.Authority, ReadMerchantCost));
            else if (run is null && LastFacts?.Relics is { } sequences && TryGetProjectionRoot(out ulong root))
                ordinary = ObservePreview("ShopRelics", () => NormalMerchantRelicProjector.ProjectForSeat(root, LastRequest!.Authority, sequences,
                    NormalMerchantRelicProjector.MerchantCount, ReadMerchantCost));
        }
        _wbCenter.AddChild(WNote(Text("predictor.shop_relics.chest")));
        _wbCenter.AddChild(WNote(Text(run is not null ? "predictor.shop_relics.live_scope" :
            showOrdinaryRelics ? "predictor.shop_relics.scope" : "predictor.design.shop_scope")));
        var shop = _viewModel!.RelicSequenceDomain.Items.FirstOrDefault(l => l.Kind == RelicSequenceKind.Shop);
        var liveExclusive = ordinary?.Merchants.Count != NormalMerchantRelicProjector.MerchantCount && run is not null && current is not null
            ? ObservePreview("LiveShopExclusive", () => current.ExclusivePrefix(run)) : null;
        var colorless = run is null ? BuildMerchantColorlessProjection() :
            current is null ? null : ProjectMerchantColorlessCards(current.Shops);
        if (colorless is { ReplayAssumption.Length: > 0 })
        {
            var reason = ReplayAssumptionPresentation.Describe(_uiText!, colorless.ReplayAssumption);
            var note = WNote(_uiText!.Format("predictor.analysis.assumed.MerchantColorless", reason));
            note.Name = "AnalysisAssumptionMerchantColorless";
            _wbCenter.AddChild(note);
        }
        if (colorless is { Merchants.Count: < Beta111NormalMerchantColorlessSequenceProjector.MerchantCount })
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
            _wbCenter.AddChild(WNote(Text("predictor.shop_colorless.issue." + reason)));
        }
        var grid = WResponsiveGrid(_wbCenter, "ShopPreviews", 238, 5);
        for (int i = 1; i <= 5; i++)
        {
            var col = WCard(grid, ""); col.Name = "ShopPreview" + i;
            col.AddThemeConstantOverride("separation", 8);
            var heading = WLabel(_uiText!.Format(run is null ? "predictor.shop_number" : "predictor.shop_upcoming_number", i), true);
            heading.AddThemeFontSizeOverride("font_size", 17);
            heading.Modulate = _palette.Color(_palette.Selected);
            col.AddChild(heading);
            var offers = ordinary?.Merchants.FirstOrDefault(merchant => merchant.MerchantOrdinal == i);
            if (showOrdinaryRelics)
            {
                AddOrdinaryRelic("Left", "predictor.shop_relics.left", offers?.Left.RelicKey, offers?.Left.Rarity, offers?.Quotes?.Left);
                AddOrdinaryRelic("Middle", "predictor.shop_relics.middle", offers?.Middle.RelicKey, offers?.Middle.Rarity, offers?.Quotes?.Middle);
            }
            void AddOrdinaryRelic(string id, string slotLabel, ModelKey? key, RelicSequenceKind? rarity, int? price)
            {
                string label = Text(slotLabel);
                var row = key is { } item
                    ? WRelicTile(item, _contentNames!.Resolve(item, GameContentKind.Relic), label, price, showPrice: true)
                    : WNote(label + "  " + (rarity.HasValue ? Text("rarity." + rarity.Value.ToString().ToLowerInvariant()) + " · " : "")
                        + Text("predictor.unavailable"));
                row.Name = "ShopRelic" + id;
                col.AddChild(row);
            }
            var relic = shop?.Entries.OrderBy(e => e.Position).Skip(i - 1).FirstOrDefault();
            if (showOrdinaryRelics)
            {
                var right = offers is not null ? offers.Quotes?.RightRelic :
                    run is null ? NormalMerchantRelicProjector.KnownExclusiveSlot(LastFacts?.Relics, i) :
                    liveExclusive is not null && i <= liveExclusive.Count ? liveExclusive[i - 1] : (ModelKey?)null;
                AddOrdinaryRelic("Right", "predictor.shop_relics.right", right, null, offers?.Quotes?.Right);
            }
            else if (run is not null)
            {
                if (liveExclusive is not null && i <= liveExclusive.Count)
                    col.AddChild(WRelicTile(liveExclusive[i - 1], _contentNames!.Resolve(liveExclusive[i - 1], GameContentKind.Relic), null));
                else WEmpty(col);
            }
            else if (relic is not null)
                col.AddChild(WRelicTile(relic.RelicDisplay.ModelKey, relic.RelicDisplay.DisplayName, null));
            else WEmpty(col);
            var cards = colorless?.Merchants.FirstOrDefault(m => m.MerchantOrdinal == i);
            if (cards is not null)
            {
                var cardRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Alignment = BoxContainer.AlignmentMode.Center };
                cardRow.AddThemeConstantOverride("separation", 6);
                cardRow.AddChild(WShopCard(cards.UncommonColorless, cards.UncommonPriceRoll));
                cardRow.AddChild(WShopCard(cards.RareColorless, cards.RarePriceRoll));
                col.AddChild(cardRow);
            }
            else WEmpty(col);
        }
        var bags = WResponsiveGrid(_wbCenter, "RelicBagPreviews", 560, 2);
        var playerBag = RenderRelicPreviewRow(bags, run is null ? "predictor.player_relic_bag" : "predictor.initial_player_relic_bag", PlayerRelicLanes().ToArray());
        playerBag.Name = "PlayerRelicBagPreview";
        if (LastRequest?.PlayersCount == 1) AlignRelicPreviewRows(playerBag, RenderInitialTreasureRelicPreview(bags));
        else RenderRelicPreviewRow(bags, "predictor.chest_shared_bag", _viewModel.TreasureRoomRelicSequenceDomain.Items);
    }
    private VBoxContainer RenderInitialTreasureRelicPreview(Node parent)
    {
        var section = WCard(parent, "");
        section.Name = "InitialTreasureRelicPreview";
        section.AddChild(WLabel(Text("predictor.treasure.initial_order_title"), true, 18));
        section.AddChild(WNote(Text("predictor.treasure.initial_order_premise")));
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 4);
        body.AddChild(new Control { Name = "InitialTreasureRaritySpacer", MouseFilter = MouseFilterEnum.Ignore });
        section.AddChild(body);
        var sequences = LastFacts?.Relics;
        if (sequences is null || !TryGetProjectionRoot(out ulong rootHash)) { WEmpty(body); return section; }
        var profile = LastRequest!.Authority.ProfileId == RolltheSpire2.Compatibility.RuntimeProfileId.Beta111
            ? RolltheSpire2.Compatibility.Beta111Profile.Instance : _runtime.Profile;
        var prediction = ObservePreview("InitialTreasureOrder", () => TreasureRelicPredictor.PredictInitialOrderPreview(profile, rootHash, sequences));
        if (prediction?.Status != SeedDomainEvaluationStatus.Evaluated) { WEmpty(body); return section; }
        var grid = new GridContainer { Name = "InitialTreasureRelicEntries", Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 4);
        body.AddChild(grid);
        foreach (var entry in prediction.Entries)
        {
            Control tile = entry.RelicKey is { } relic
                ? WRelicPreviewTile(new RelicSequenceEntryViewModel(entry.EncounterOrdinal,
                    GameContentDisplayPresentationBuilder.BuildRelic(relic, _contentNames!, false), entry.Precision,
                    _uiText!.Get(UiTextKey.Precision(entry.Precision)), entry.EvidenceCode.ToString()))
                : WNote(Text("predictor.treasure.none"));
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
            new[] { playerBag.GetChild<Control>(1), chestBag.GetChild<Control>(1) },
            rarityGroups.Select(group => group.GetChild<Control>(0)).Append(chestBody.GetChild<Control>(0)).ToArray()
        };
        if (chestBody.GetChildren().OfType<GridContainer>().FirstOrDefault() is { } chestGrid)
            for (int row = 0; row < 3; row++)
                heights.Add(rarityGroups.Select(group => group.GetChild<VBoxContainer>(1))
                    .Where(entries => entries.GetChildCount() > row).Select(entries => entries.GetChild<Control>(row))
                    .Concat(chestGrid.GetChildren().OfType<Control>().Skip(row * 3).Take(3)).ToArray());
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
        var section = WCard(parent, "");
        var title = WLabel(Text(titleKey), true); title.AddThemeFontSizeOverride("font_size", 18);
        section.AddChild(title);
        section.AddChild(WNote(Text(titleKey == "predictor.player_relic_bag" && _declaredCapsulePickups.Count > 0
            ? "query.relic.capsule_deductions" : "predictor.design.relic_preview_scope")));
        var row = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("h_separation", 10);
        section.AddChild(row);

        foreach (var (kind, rarityKey) in new[]
                 {
                     (RelicSequenceKind.Common, "rarity.common"),
                     (RelicSequenceKind.Uncommon, "rarity.uncommon"),
                     (RelicSequenceKind.Rare, "rarity.rare")
                 })
        {
            var group = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            group.AddThemeConstantOverride("separation", 4);
            row.AddChild(group);
            var rarity = WLabel(Text(rarityKey)); rarity.Modulate = WRelicRarityColor(kind);
            group.AddChild(rarity);
            var entries = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            entries.AddThemeConstantOverride("separation", 4);
            group.AddChild(entries);
            var lane = lanes.FirstOrDefault(item => item.Kind == kind);
            if (lane is null) { WEmpty(entries); continue; }
            foreach (var entry in lane.FullEntries.OrderBy(item => item.Position).Take(3))
                entries.AddChild(WRelicPreviewTile(entry));
            if (entries.GetChildCount() == 0) entries.AddChild(WNote(Text(lane.Precision == PredictionPrecision.Exact
                ? "predictor.analysis.bag_empty" : "predictor.unavailable")));
        }
        return section;
    }
    private Control WRelicPreviewTile(RelicSequenceEntryViewModel entry, bool showPosition = true) =>
        WRelicTile(entry.RelicDisplay.ModelKey, entry.RelicDisplay.DisplayName,
            showPosition ? entry.Position.ToString("D2") : null);

    private int? ReadMerchantCost(ModelKey key) => ObservePreview<int?>($"ShopRelicPrice/{key}", () =>
    {
        var model = ModelDb.GetByIdOrNull<RelicModel>(new ModelId(key.Category, key.Entry));
        // Native getters depend only on the relic model. A mod override can require live state.
        if (model?.GetType().GetProperty(nameof(RelicModel.MerchantCost))?.GetMethod?.DeclaringType?.Assembly
            != typeof(RelicModel).Assembly) return null;
        return model.MerchantCost;
    });

    private Control WRelicTile(ModelKey key, string displayName, string? position, int? price = null, bool showPrice = false)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var box = _palette.Box(_palette.Canvas);
        box.ContentMarginLeft = box.ContentMarginRight = 6;
        box.ContentMarginTop = box.ContentMarginBottom = 4;
        panel.AddThemeStyleboxOverride("panel", box);
        BindWorkbenchTooltip(panel, key, GameContentKind.Relic, displayName);
        var tile = new HBoxContainer { CustomMinimumSize = new Vector2(0, 40),
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddChild(tile);
        tile.AddThemeConstantOverride("separation", 6);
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
            CustomMinimumSize = new Vector2(36, 36),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
            Texture = _icons.Resolve(key, GameContentKind.Relic, IconVariant.Small).Texture,
        };
        tile.AddChild(icon);
        var name = WLabel(displayName, title: true, fontSize: 15);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MouseFilter = MouseFilterEnum.Ignore;
        if (showPrice)
        {
            var details = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
            tile.AddChild(details);
            details.AddChild(name);
            details.AddChild(WShopPrice(price, BoxContainer.AlignmentMode.Begin));
        }
        else tile.AddChild(name);
        return panel;
    }
    private void RenderFullRelicQueues() => RenderRelicInspector();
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
        BindWorkbenchTooltip(panel, entry.RelicDisplay.ModelKey, GameContentKind.Relic, entry.RelicDisplay.DisplayName);
        var col = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 2); panel.AddChild(col);
        col.AddChild(new TextureRect { Texture = _icons.Resolve(entry.RelicDisplay.ModelKey, GameContentKind.Relic, IconVariant.Small).Texture,
            CustomMinimumSize = new Vector2(40, 40), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });
        var number = _palette.Label(entry.Position.ToString("D2"), 12, true);
        number.HorizontalAlignment = HorizontalAlignment.Center; col.AddChild(number);
        return panel;
    }
    private void BindWorkbenchTooltip(Control anchor, ModelKey key, GameContentKind kind, string name)
    {
        anchor.MouseFilter = MouseFilterEnum.Stop;
        anchor.MouseEntered += () => _tooltipHost.ShowFor(anchor, key, kind, name);
        anchor.MouseExited += () => _tooltipHost.Dismiss(anchor);
        anchor.TreeExiting += () => _tooltipHost.Dismiss(anchor);
    }
    private void RenderActOverview(int act)
    {
        bool openingPage = act == 1 && _openingSubview && !_routeSubview;
        var modes = new HBoxContainer(); modes.AddThemeConstantOverride("separation", 10); _wbCenter.AddChild(modes);
        if (act == 1)
        {
            var opening = WAction("predictor.opening_prediction"); opening.Name = "OpeningPredictionTab";
            _palette.SetActive(opening, openingPage); modes.AddChild(opening);
            opening.Pressed += () => { if (!openingPage) { _openingSubview = true; _routeSubview = false; OpenReport(); } };
        }
        var overview = WAction("predictor.overview"); overview.Name = "OverviewTab";
        _palette.SetActive(overview, !openingPage && !_routeSubview); modes.AddChild(overview);
        overview.Pressed += () => { if (openingPage || _routeSubview) { _openingSubview = false; _routeSubview = false; OpenReport(); } };
        // The seed-information route entry is temporarily hidden. Retain its
        // runtime for dedicated route checks and future entry restoration.
        if (_routeSubview) { AddModelPremise(_wbRight, SeedPredictionDomainSelection.World); RenderRouteRuntime(act); return; }
        var actInfo = _viewModel!.EventPoolSequenceDomain.Items.FirstOrDefault(a => a.Act == act);
        var actKey = OverviewActKey(act);
        bool mapSupported = LastRequest?.Authority.ProfileId == RolltheSpire2.Compatibility.RuntimeProfileId.Beta111;
        if (openingPage) RenderOpeningOverview();
        else if (act > 1 && SharedRoomIssue is { Length: > 0 } roomIssue &&
                 LastFacts!.World!.EventPoolSequencePrediction is null && actInfo is null &&
                 !_viewModel.BossDomain.Items.Any(b => b.Act == act) &&
                 !_viewModel.AncientDomain.Items.Any(a => a.Act == act) &&
                 !_viewModel.EncounterSequences.Any(a => a.Act == act))
        {
            var section = WCard(_wbCenter, Text("predictor.world.missing_rooms"));
            section.Name = "UnavailableActRooms";
            section.AddChild(WNote(WorldIssueText(roomIssue, "predictor.world.rooms_unknown")));
        }
        else
        {
            if (act > 1)
            {
                var ancient = _viewModel.AncientDomain.Items.FirstOrDefault(a => a.Act == act);
                if (ancient?.AncientDisplay.ModelKey.IsValid == true) RenderAncientInspector(ancient);
                else
                {
                    var section = WCard(_wbCenter, Text("predictor.ancient_options"));
                    var message = ancient?.OptionIssueCode == "AncientIdentityPoolEmpty" ? Text("predictor.world.ancient_empty") :
                        WorldIssueText(_viewModel.AncientDomain.IssueCode, "predictor.world.ancient_unknown");
                    section.AddChild(WNote(message));
                }
            }
            RenderEventInspector(act, actInfo);
            _combatSurface = WCard(_wbCenter, "");
            _combatSurface.Name = "CombatDetails";
            if (!mapSupported || !actKey.IsValid) PopulateCombatDetails(act, null);
        }
        if (!openingPage && mapSupported) BuildUnknownSequenceCard();
        ShowMapRail(true);
        var controlsScroll = WScroll();
        controlsScroll.Name = "PredictorMapControlsScroll";
        controlsScroll.FollowFocus = true;
        controlsScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Auto;
        _wbRight.AddChild(controlsScroll);
        var controls = WColumn();
        controls.AddThemeConstantOverride("separation", 4);
        controlsScroll.AddChild(controls);
        AddModelPremise(controls, SeedPredictionDomainSelection.World);
        var mapHeader = new HBoxContainer { Name = "PredictorMapHeader", CustomMinimumSize = new Vector2(0, WorkspaceLayout.HeaderHeight) };
        controls.AddChild(mapHeader);
        AddMapWitnessEntry(controls, act);
        var seen = SeenMap(act);
        bool canSwitch = mapSupported && act == 2 && actKey.Entry == "HIVE" && seen is null;
        string mapTitle = seen is not null ? "predictor.map.played" : canSwitch && SpoilsPreview ? "predictor.map.spoils_title" :
            ShowsStandardMapReference ? "predictor.live.map_reference" : "predictor.map";
        mapHeader.AddChild(WLabel(_uiText!.Format(mapTitle, act), true));
        var clearRoute = WAction("ui1.map.route.clear"); clearRoute.Name = "ClearMapRoute"; clearRoute.Disabled = true;
        mapHeader.AddChild(clearRoute);
        if (canSwitch)
        {
            var toggle = new CheckButton { Name = "SpoilsMapToggle", Text = Text("predictor.map.spoils_toggle"),
                ButtonPressed = SpoilsPreview };
            toggle.Toggled += SetSpoilsPreview;
            controls.AddChild(toggle);
        }
        if (!mapSupported)
        { controls.AddChild(WNote(Text("ui1.map.unavailable"))); return; }
        if (!actKey.IsValid)
        { controls.AddChild(WNote(Text("predictor.map_act_unknown"))); return; }
        var routeStatus = WNote(Text("predictor.design.map_draw")); routeStatus.Name = "MapRouteStatus";
        routeStatus.TooltipText = Text("predictor.design.map_ordinary"); controls.AddChild(routeStatus);
        var saveNotice = WNote(""); saveNotice.Name = "MapRouteSaveNotice";
        controls.AddChild(saveNotice);
        saveNotice.Hide();
        var mapStats = new GridContainer { Name = "MapMaximums", Columns = 4, CustomMinimumSize = new Vector2(0, 34) };
        mapStats.AddThemeConstantOverride("h_separation", 4);
        mapStats.AddThemeConstantOverride("v_separation", 4);
        controls.AddChild(mapStats);
        var routeBrowser = new HBoxContainer { Name = "MapRouteBrowser", Visible = false };
        controls.AddChild(routeBrowser);
        var actModel = ObservePreview("MapAppearance:" + actKey.Serialized,
            () => ModelDb.GetById<ActModel>(new ModelId(actKey.Category, actKey.Entry)));
        if (actModel is null)
        {
            controls.AddChild(WNote(Text("ui1.map.unavailable")));
            PopulateCombatDetails(act, null);
            return;
        }
        var mapPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 3 };
        mapPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = actModel.MapBgColor,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        _wbRight.AddChild(mapPanel);
        var surface = new VerticalMapView { Name = $"Act{act}OverviewMap", PreferredRoomSize = 30 };
        surface.SetBackgroundColor(actModel.MapBgColor);
        mapPanel.AddChild(surface); LoadOverviewMap(act, actKey, surface, mapStats, clearRoute, routeStatus, saveNotice, routeBrowser);
    }
    private async void LoadOverviewMap(int act, ModelKey actKey, VerticalMapView surface, GridContainer mapStats, Button clearRoute, Label routeStatus, Label saveNotice, HBoxContainer routeBrowser)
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
            surface.Bind(map, bosses.Select(b => _icons.Resolve(b.BossDisplay.ModelKey, GameContentKind.Encounter, IconVariant.WorldCompendiumBossIcon).Texture).ToArray(),
                ancient is null ? null : _icons.Resolve(ancient.AncientDisplay.ModelKey, GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon).Texture, _uiText!);
            RestoreDrawnRoute(map);
            RenderMapStats(map, surface, mapStats, clearRoute, routeStatus, saveNotice, routeBrowser);
            PopulateCombatDetails(act, map);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex,
                "PredictionOverviewMapFailed", nameof(AnalysisPage), "OverviewMap", "issues.capture_failed",
                correlationId: $"seed={request.OriginalSeed};act={act}");
            if (!cancellation.IsCancellationRequested && IsInstanceValid(surface) && surface.IsInsideTree())
            {
                mapStats.GetParent().AddChild(WLabel(Text("ui1.map.unavailable")));
                PopulateCombatDetails(act, null);
            }
        }
    }
    private void RenderMapStats(MapPrediction map, VerticalMapView surface, GridContainer row, Button clearRoute, Label routeStatus, Label saveNotice, HBoxContainer routeBrowser)
    {
        int act = map.ActIndex + 1;
        var allRoutes = new MapRouteSet(map);
        MapPointType? selected = _overviewRouteMetrics.TryGetValue(act, out var metric) ? metric : null;
        MapRouteSet? optimalRoutes = null;
        System.Numerics.BigInteger rank = 0;
        var extrema = new Dictionary<MapPointType, MapRouteSet>();
        var buttons = new List<(MapPointType Type, Button Button)>();
        var previous = WAction("ui1.map.route.previous"); previous.Name = "PreviousMapRoute";
        previous.Text = "‹"; previous.TooltipText = Text("ui1.map.route.previous");
        var routeCount = WNote(""); routeCount.Name = "MapRouteCount";
        routeCount.HorizontalAlignment = HorizontalAlignment.Center;
        routeCount.AutowrapMode = TextServer.AutowrapMode.Off;
        routeCount.ClipText = true; routeCount.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var next = WAction("ui1.map.route.next"); next.Name = "NextMapRoute";
        next.Text = "›"; next.TooltipText = Text("ui1.map.route.next");
        routeBrowser.AddChild(previous); routeBrowser.AddChild(routeCount); routeBrowser.AddChild(next);
        void PresentRoute()
        {
            RefreshUnknownSequenceRows();
            var route = _overviewRoutes.GetValueOrDefault(act);
            surface.SetPointTypeHighlight(selected);
            surface.SetRoute(route?.Coordinates, committed: route is not null, clearStroke: true);
            surface.SetUnknownRooms(null);
            surface.SetWalkedRoute(SeenMap(act));
            routeStatus.Text = Text(SeenMap(act) is null ? "predictor.design.map_draw" : "predictor.map.walked");
            clearRoute.Disabled = route is null;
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
            int walked = MapRouteSet.WalkedPrefixLength(route.Coordinates, SeenMap(act)?.Walked ?? []);
            if (walked < 0)
            {
                routeStatus.Text = Text("predictor.map.diverged");
                return;
            }
            int first = _liveUnknownRooms?.Act ?? 1;
            if (act < first) return;
            int draws = 0;
            for (int earlier = first; earlier < act; earlier++)
            {
                if (!_overviewRoutes.TryGetValue(earlier, out var preceding))
                {
                    routeStatus.Text = _uiText!.Format("predictor.design.map_prior", earlier);
                    return;
                }
                int prefix = MapRouteSet.WalkedPrefixLength(preceding.Coordinates, SeenMap(earlier)?.Walked ?? []);
                if (prefix < 0)
                {
                    routeStatus.Text = Text("predictor.map.diverged");
                    return;
                }
                draws += OrdinaryUnknownRoomPredictor.CountVisits(preceding, prefix);
            }
            var sequence = OrdinaryUnknownRoomPredictor.ForRoute(route, UnknownCursor(act, draws), PreviewJuzuRule,
                walked, act == _liveUnknownRooms?.Act && _liveUnknownRooms.PreviousWasShop);
            surface.SetUnknownRooms(sequence.Steps);
            routeStatus.Text = Text("predictor.design.map_drawn");
        }
        void SelectMetric(MapPointType? type, bool save = false)
        {
            selected = type;
            optimalRoutes = type is { } value ? extrema[value] : null;
            if (type is { } saved) _overviewRouteMetrics[act] = saved;
            else _overviewRouteMetrics.Remove(act);
            if (optimalRoutes is not null && (!_overviewRoutes.TryGetValue(act, out var current) || !optimalRoutes.IsLegal(current.Coordinates)))
                _overviewRoutes[act] = new MapRouteCommitment(map, optimalRoutes.At(0));
            if (save) StoreDrawnRoute(act);
            PresentRoute();
        }
        void Browse(int delta)
        {
            if (optimalRoutes is null) return;
            rank = (rank + delta + optimalRoutes.Count) % optimalRoutes.Count;
            _overviewRoutes[act] = new MapRouteCommitment(map, optimalRoutes.At(rank));
            StoreDrawnRoute(act);
            PresentRoute();
        }
        previous.Pressed += () => Browse(-1);
        next.Pressed += () => Browse(1);
        surface.StrokeFinished += stroke =>
        {
            var walked = SeenMap(act)?.Walked ?? [];
            _overviewRoutes[act] = new MapRouteCommitment(map, allRoutes.MatchFrom(stroke, walked), walked);
            StoreDrawnRoute(act);
            SelectMetric(null);
        };
        clearRoute.Pressed += () => { _overviewRoutes.Remove(act); StoreDrawnRoute(act); SelectMetric(null); };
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
            button.TooltipText = _uiText!.Format("ui1.map.route.max", Text(textKey), maximum) + "\n" + Text("predictor.design.map_scope");
            button.CustomMinimumSize = new Vector2(54, 34);
            button.Pressed += () => SelectMetric(selected == type ? null : type, save: true);
            row.AddChild(button);
            buttons.Add((type, button));
        }
        _refreshUnknownRoute = PresentRoute;
        SelectMetric(selected);
    }
}
