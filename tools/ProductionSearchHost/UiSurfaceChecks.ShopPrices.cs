using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Shell;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckShopPrices(Node root, WorkspaceShell shell, ModRuntimeSnapshot runtime, string output)
    {
        async Task Frames(int count = 4)
        {
            for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Shop prices: " + message);
        }
        await AwaitPageReady(root, shell);
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).Assembly);
        var page = (AnalysisPage)shell.FindChild("PredictorWorkbench", true, false).GetParent();
        string version = runtime.Detection.NormalizedVersion;
        Require(OrdinarySearchData.TryGet(version, out var data), "missing ordinary data " + version);
        const string seed = "P7QQ83J42QLZ";
        const int ascension = 10;
        var ironclad = data.Solo(BaseGameModelKeys.Characters.Ironclad, ascension);
        var view = root.GetViewport();
        T Find<T>(Node parent, string name) where T : Node => parent.FindChild(name, true, false) as T ??
            throw new InvalidOperationException("Missing " + name + " in " + parent.Name);
        Control Store(int number) => Find<Control>(page, "ShopPreview" + number);
        Button Tag(int number, string slot) =>
            Find<Button>(Store(number), "ShopPrice" + slot);
        int Amount(Button button) => int.Parse(button.GetParent().FindChildren("*", "Label", true, false)
            .OfType<Label>().Single(l => l.AccessibilityName.Length > 0).Text);
        async Task Click(Button button, bool keyboard = false)
        {
            var point = button.GetGlobalRect().GetCenter();
            Require(button.IsVisibleInTree() && view.GetVisibleRect().HasPoint(point), "invisible " + button.Name);
            if (keyboard)
            {
                button.GrabFocus();
                await Frames(1);
                Require(button.HasFocus(), "cannot focus " + button.Name);
            }
            else view.PushInput(new InputEventMouseMotion { Position = point }, true);
            foreach (bool down in new[] { true, false })
            {
                if (keyboard) view.PushInput(new InputEventKey { Keycode = Key.Enter, Pressed = down }, true);
                else view.PushInput(new InputEventMouseButton { Position = point, ButtonIndex = MouseButton.Left,
                    Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 }, true);
            }
            view.PushInput(new InputEventMouseMotion { Position = new Vector2(2, 2) }, true);
            await Frames();
        }
        async Task Load(string raw)
        {
            if (!SeedPredictionRequest.TryCreate(raw, ironclad.Character, ascension, 1, 0, ironclad,
                    AncientOptionConditionProfile.BroadDefault, SeedPredictionDomainSelection.All,
                    SeedPredictionInputLimits.MaximumRelicSequencePreviewCount, false, out var request, out var error))
                throw new Exception(error.ToString());
            page.ShowFacts(request!, RuntimeProfileRegistry.Observe(runtime.Detection, request!), data.FullUnlocks());
            await Frames(6);
        }
        var text = JsonUiTextProvider.CreatePredictorUi13("zh");
        void Heading(int number, int count, int total)
        {
            var label = Find<Label>(Store(number), "ShopHeading");
            string title = text.Format("predictor.shop_number", number);
            string expected = count == 0 ? title : text.Format("predictor.shop_subtotal", title, count, total);
            Require(label.IsVisibleInTree() && label.Text == expected, $"{label.Text} expected {expected}");
        }
        void Shot(string key)
        {
            RenderingServer.ForceDraw();
            using var image = view.GetTexture().GetImage();
            Require(image.SavePng(Path.Combine(output, key + ".png")) == Error.Ok, key);
        }
        await Load(seed);
        var tabs = Find<HBoxContainer>(page, "PredictorPages");
        await Click(tabs.GetChild<Button>(3));
        var grid = Find<GridContainer>(page, "ShopPreviews");
        Shot("stock");
        Require(grid.GetChildCount() == 6 && grid.Columns == 3 &&
            grid.GetChildren().OfType<Control>().Count(c => c.Visible) == 3, "first three shops");
        var viewport = Find<ScrollContainer>(page, "PredictorMainScroll").GetGlobalRect();
        var bags = Find<GridContainer>(page, "RelicBagPreviews");
        void CheckPreviewHeight()
        {
            var chest = Find<GridContainer>(bags, "InitialTreasureRelicEntries");
            var last = chest.GetChild<Control>(8).GetGlobalRect();
            Require(bags.Columns == 2 && viewport.Grow(1).Encloses(bags.GetGlobalRect()) &&
                Math.Abs(viewport.End.Y - bags.GetGlobalRect().End.Y) <= 1 &&
                viewport.End.Y - last.End.Y is >= 0 and <= 8,
                $"both previews use the remaining viewport through the last relic: {last} in {bags.GetGlobalRect()} vs {viewport}");
        }
        CheckPreviewHeight();
        if (ironclad.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113)
        {
            for (int number = 1; number <= 3; number++)
            {
                var relic = Find<Control>(Store(number), "ShopRelicLeft").GetGlobalRect();
                var potions = Find<Control>(Store(number), "ShopPotions").GetGlobalRect();
                Require(potions.Position.X >= relic.End.X && Math.Abs(potions.Position.Y - relic.Position.Y) < 1,
                    "potion stock belongs beside relics in shop " + number);
                foreach (var (slot, stock) in new[] { ("UncommonCard", relic), ("RareCard", potions) })
                {
                    var tile = Find<Control>(Store(number), "ShopCard" + slot);
                    var face = tile.GetChild<Control>(0);
                    float center = stock.GetCenter().X;
                    Require(tile.Size.X >= 100 && tile.Size.Y >= 142 && face.Scale.X >= .29f &&
                        Math.Abs(tile.GetGlobalRect().GetCenter().X - center) <= 1 &&
                        Math.Abs(Tag(number, slot).GetGlobalRect().GetCenter().X - center) <= 1,
                        $"full size card and price centered below stock in shop {number} ({slot})");
                }
            }
        }
        var guide = Find<Control>(page, "ShopGuide");
        Require(!guide.Visible, "guide collapsed");
        await Click(Find<Button>(page, "ShopGuideToggle"));
        Require(guide.Visible, "guide opened");
        await Click(Find<Button>(page, "ShopGuideToggle"));
        var more = Find<Button>(page, "ShopMore");
        var scroll = Find<ScrollContainer>(page, "PredictorMainScroll");
        var anchor = more.GlobalPosition;
        await Click(more);
        Require(Store(6).IsVisibleInTree() && scroll.ScrollVertical == 0, "expand in place");
        scroll.EnsureControlVisible(Store(6));
        await Frames();
        Require(more.GlobalPosition.IsEqualApprox(anchor) && scroll.GetGlobalRect().Intersects(Store(6).GetGlobalRect()),
            "range switch remains reachable above the second row");
        await Click(more);
        Require(more.GlobalPosition.IsEqualApprox(anchor) && !Store(4).IsVisibleInTree() &&
            !Store(6).IsVisibleInTree() && scroll.ScrollVertical == 0,
            "collapse back to the first three shops");
        CheckPreviewHeight();
        bool modern = ironclad.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        Require(modern == (Store(1).FindChild("ShopPriceRight", true, false) != null), "exclusive relic pricing");
        Heading(1, 0, 0);
        var card = Tag(1, "UncommonCard");
        var shelfAnchor = Tag(1, "Potion1").GlobalPosition;
        int amount = Amount(card);
        await Click(card, keyboard: true);
        Require(card.ButtonPressed, "keyboard selection");
        Require(Tag(1, "Potion1").GlobalPosition.IsEqualApprox(shelfAnchor),
            "subtotal does not move the shelf under the pointer");
        Heading(1, 1, amount);
        int inventory = modern ? Amount(Tag(1, "Middle")) + Amount(Tag(1, "Right")) : 0;
        if (modern)
        {
            await Click(Tag(1, "Middle"));
            await Click(Tag(1, "Right"));
        }
        int count = modern ? 3 : 1;
        Heading(1, count, amount + inventory);
        Heading(2, 0, 0);
        Shot("marked");
        var potion = Tag(1, "Potion1");
        int bottle = Amount(potion);
        await Click(potion);
        // 0.115.0 offers the same bottle for the same price in the first two shops.
        if (version == "0.115.0")
        {
            var second = Tag(2, "Potion1");
            Require(potion.AccessibilityName == second.AccessibilityName && !second.ButtonPressed, "independent equal quotes");
            await Click(second);
            Heading(2, 1, bottle);
            await Click(second);
            Require(potion.ButtonPressed && !second.ButtonPressed, "cross-shop cancellation");
        }
        Heading(1, count + 1, amount + inventory + bottle);
        Shot("potions");
        // Switching acts reuses panes. Switching maps rebuilds them for the same report.
        var report = page.LastFacts;
        int total = amount + inventory + bottle;
        if (version == "0.115.0") Require(total == 511, "first shop fixture");
        foreach (bool toggleMap in new[] { false, true })
        {
            await Click(tabs.GetChild<Button>(1));
            if (toggleMap)
            {
                CheckButton MapSwitch() => Find<CheckButton>(page, "SpoilsMapToggle");
                bool original = MapSwitch().ButtonPressed;
                await Click(MapSwitch());
                Require(MapSwitch().ButtonPressed != original, "Spoils Map on");
                await Click(MapSwitch());
                Require(MapSwitch().ButtonPressed == original, "Spoils Map restored");
            }
            await Click(tabs.GetChild<Button>(3));
            Require(ReferenceEquals(page.LastFacts, report), "map replaced report");
            Heading(1, count + 1, total);
            Require(Tag(1, "UncommonCard").ButtonPressed &&
                (!modern || Tag(1, "Middle").ButtonPressed && Tag(1, "Right").ButtonPressed), "lost stock marks");
        }
        Shot("after-map");
        await Click(Tag(1, "UncommonCard"));
        Heading(1, count, inventory + bottle);
        potion = Tag(1, "Potion1");
        Require(potion.ButtonPressed, "return to selected potion");
        await Click(potion, keyboard: true);
        Heading(1, count - 1, inventory);
        // Even identical offers belong to a new report when the analysis is run again.
        await Click(Tag(1, "UncommonCard"));
        await Load(seed);
        Heading(1, 0, 0);
        Require(!Tag(1, "UncommonCard").ButtonPressed, "previous report's price");
        await Click(Tag(1, "UncommonCard"));
        await Load("000000000001");
        Heading(1, 0, 0);
        GD.Print($"SHOP_TAG_PASS version={version} seed={seed} card={amount} relics={inventory} potion={bottle} total={amount + inventory + bottle}");
    }
}
