using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunMap;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckDrawingCardLocations(Node root, NMapScreen screen, InRunMapPredictionPanel panel,
        InRunMapPredictionSession session, MapPosition shopPoint, MapPosition combatPoint, IGameContentNameResolver names,
        IUiTextProvider text, Func<string> signature, Action<bool, string> require)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        int act = session.Snapshot!.State.Position.Act - 1;
        var shop = session.Nodes[(act, shopPoint)];
        var combat = session.Nodes[(act, combatPoint)];
        var shopCards = shop.Shop!.Offers.Where(offer => offer.IsKnown).Select(offer => offer.Value?.Card).OfType<PredictorCard>().ToArray();
        var rewardCards = combat.Rewards.Where(reward => reward.Kind is PredictorRewardKind.Card or PredictorRewardKind.SpecialCard)
            .SelectMany(reward => reward.IsKnown && reward.Value != null
                ? (IEnumerable<PredictorCard>)reward.Value.Cards : reward.CardOptions.Select(option => option.Value)).ToArray();
        var rewardKeys = rewardCards.Select(card => card.Key).ToHashSet(ModelKeyComparer.Instance);
        require(rewardKeys.Count >= 2 && shopCards.Any(card => !rewardKeys.Contains(card.Key)),
            "location fixture has distinct battle cards and a stock card exclusive to the shop floor");
        var shopOnly = shopCards.First(card => !rewardKeys.Contains(card.Key));
        var tracked = rewardCards.Select(card => card.Key).Distinct(ModelKeyComparer.Instance).Take(2).Append(shopOnly.Key)
            .ToHashSet(ModelKeyComparer.Instance);
        var locations = (MenuButton)DiagnosticField(panel, "_cardLocations");
        var picker = (OptionButton)DiagnosticField(panel, "_collectionPicker");
        var map = screen.GetNode<Control>("TheMap");
        var popup = locations.GetPopup();
        var originalSize = root.GetWindow().Size;
        var refresh = typeof(InRunMapPredictionPanel).GetMethod("UpdateCollectionPicker", members)!;
        var publishedPoints = (List<MapPosition>)DiagnosticField(panel, "_cardPoints");
        void Select(params ModelKey[] keys) => panel.UseOverviewCardCollection(new("test:card-locations", "Drawing locations", 1, keys));
        string CardName(PredictorCard card) => names.Resolve(card.Key, GameContentKind.Card) + (card.UpgradeLevel switch
        {
            0 => "", 1 => "+", _ => "+" + card.UpgradeLevel
        });
        string Item(int floor, IEnumerable<PredictorCard> cards)
        {
            bool inShop = floor == shop.Position.Floor;
            return text.Format("predictor.map.card_location", floor, text.Get(inShop ? "predictor.map.pick.shop" : "predictor.map.pick.one") +
                "  " + string.Join(inShop ? " · " : " / ", cards.Select(CardName)));
        }
        string[] Items() => Enumerable.Range(0, popup.ItemCount).Select(popup.GetItemText).ToArray();
        async Task RefreshPlacement()
        {
            await DiagnosticFrame(root);
            refresh.Invoke(panel, null);
            await DiagnosticFrame(root);
        }

        try
        {
            Select(shopOnly.Key);
            await RefreshPlacement();
            require(locations.IsVisibleInTree() && publishedPoints.SequenceEqual([shopPoint]) &&
                Items().SequenceEqual([Item(shop.Position.Floor, shopCards.Where(card => card.Key == shopOnly.Key))]),
                "a card sold in the projected shop only lists that floor and its actual localized stock name");

            Select(tracked.ToArray());
            var expected = new[] { Item(shop.Position.Floor, shopCards.Where(card => tracked.Contains(card.Key))),
                Item(combat.Position.Floor, rewardCards.Where(card => tracked.Contains(card.Key))) };
            Vector2 formerMenuCenter = default;
            foreach (var size in new[] { new Vector2I(1680, 1080), new Vector2I(800, 720) })
            {
                root.GetWindow().Size = size;
                await RefreshPlacement();
                var rect = locations.GetGlobalRect();
                formerMenuCenter = rect.GetCenter();
                var canvas = panel.GetCanvasTransform().AffineInverse() * panel.GetViewportRect();
                var bounds = screen.GetGlobalRect().Intersection(canvas);
                var tools = screen.GetNode<Control>("%DrawingTools");
                var share = screen.GetNode<Control>("%ShareButton");
                require(locations.IsVisibleInTree() && rect.HasArea() && bounds.Grow(1).Encloses(rect) &&
                    Mathf.IsEqualApprox(rect.Size.Y, picker.GetGlobalRect().Size.Y) &&
                    !rect.Intersects(picker.GetGlobalRect()) && !rect.Intersects(tools.GetGlobalRect()) &&
                    (!share.IsVisibleInTree() || !rect.Intersects(share.GetGlobalRect())) &&
                    !panel.AllowsNativeDrawing(new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right,
                        Position = formerMenuCenter, GlobalPosition = formerMenuCenter }),
                    $"location menu occupies its own input region away from picker and native controls at {size}; menu={rect}; bounds={bounds}");
                locations.ShowPopup();
                await DiagnosticFrame(root);
                require(!popup.IsEmbedded() || popup.Position.Y + popup.Size.Y <= locations.GetGlobalTransformWithCanvas().Origin.Y,
                    "the embedded menu clears its trigger before a player releases the mouse at " + size);
                require(popup.Visible && locations.Text == text.Format("predictor.map.card_locations", expected.Length) &&
                    publishedPoints.SequenceEqual([shopPoint, combatPoint]) && Items().SequenceEqual(expected),
                    "native menu lists exactly two matching floors in route order and preserves localized card names and upgrades at " + size);
                int index = size.X == 1680 ? 0 : 1;
                int row = index == 0 ? shopPoint.Row : combatPoint.Row;
                var nativeTarget = screen.Call(NMapScreen.MethodName.GetRowScrollPos, row);
                require(nativeTarget.VariantType == Variant.Type.Float && float.IsFinite(nativeTarget.AsSingle()),
                    "matching floor has a native scroll target");
                float expectedY = nativeTarget.AsSingle();
                var targetProperty = NMapScreen.PropertyName._targetDragPos;
                var oldTarget = screen.Get(targetProperty).AsVector2();
                var mapPosition = map.Position;
                var focus = root.GetViewport().GuiGetFocusOwner();
                var travelling = (screen.IsTravelEnabled, screen.IsTraveling);
                var nativeBefore = signature();
                var draft = JsonSerializer.Serialize(panel.DisplayedDraft);
                var callerState = JsonSerializer.Serialize(session.Snapshot?.State);
                var plans = JsonSerializer.Serialize(session.Plans);
                var forecast = session.Forecast;
                var nodes = session.Nodes;
                long revision = session.Revision;
                int history = session.HistoryCount;
                try
                {
                    screen.Set(targetProperty, new Vector2(0, expectedY < 0 ? 1800 : -600));
                    popup.EmitSignal(PopupMenu.SignalName.IndexPressed, index);
                    require(screen.Get(targetProperty).AsVector2().IsEqualApprox(new Vector2(0, expectedY)) && map.Position == mapPosition &&
                        root.GetViewport().GuiGetFocusOwner() == focus && travelling == (screen.IsTravelEnabled, screen.IsTraveling),
                        "selecting a floor changes only the native smooth scroll target, without moving or focusing a point");
                    require(signature() == nativeBefore && JsonSerializer.Serialize(panel.DisplayedDraft) == draft &&
                        JsonSerializer.Serialize(session.Snapshot?.State) == callerState &&
                        JsonSerializer.Serialize(session.Plans) == plans && ReferenceEquals(session.Forecast, forecast) &&
                        ReferenceEquals(session.Nodes, nodes) && session.Revision == revision && session.HistoryCount == history,
                        "location navigation preserves native state and RNG, draft, plans, history and forecast");
                }
                finally { screen.Set(targetProperty, oldTarget); }
                if (size.X == 1680) popup.Hide();
            }

            Select();
            await RefreshPlacement();
            require(!locations.IsVisibleInTree() && !popup.Visible && popup.ItemCount == 0 && publishedPoints.Count == 0 &&
                panel.AllowsNativeDrawing(new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right,
                    Position = formerMenuCenter, GlobalPosition = formerMenuCenter }),
                "an empty collection clears and closes the locations menu and its old position releases map input");
        }
        finally
        {
            popup.Hide();
            root.GetWindow().Size = originalSize;
            await RefreshPlacement();
        }
    }
}
