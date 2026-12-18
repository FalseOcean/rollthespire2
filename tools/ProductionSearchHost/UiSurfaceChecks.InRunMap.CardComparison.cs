using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunMap;
using Comparison = RolltheSpire2.Ui.InRunMap.InRunMapCardComparison;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckDrawingCardComparison(Node root, string output, NMapScreen screen, InRunMapPredictionPanel panel,
        InRunMapPredictionSession session, MapPosition first, MapPosition suffix, PredictorRouteNodeKnowledge wheel,
        IGameContentNameResolver names,
        IUiTextProvider text, Func<string> signature, Action<bool, string> require)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var source = session.Snapshot!;
        int act = source.State.Position.Act - 1;
        var nodes = session.Nodes;
        var shop = nodes[(act, first)];
        var combat = nodes[(act, suffix)];
        int a = shop.Position.Floor, b = combat.Position.Floor;
        var cards = combat.Rewards.Where(r => r.IsKnown && r.Value != null).SelectMany(r => r.Value!.Cards).ToArray();
        var stock = shop.Shop!.Offers.Select(o => o.Value?.Card).OfType<PredictorCard>()
            .First(c => !cards.Any(r => r.Key == c.Key));
        var later = stock with { UpgradeLevel = 0 };
        var earlier = cards[0] with { UpgradeLevel = 0 };
        var lost = cards[1] with { UpgradeLevel = 0 };
        var added = cards[2] with { UpgradeLevel = 0 };
        var native = signature();
        var draft = JsonSerializer.Serialize(panel.DisplayedDraft);
        var size = root.GetWindow().Size;
        var pin = (Button)DiagnosticField(panel, "_pinCards");
        var compare = (MenuButton)DiagnosticField(panel, "_comparisonMenu");
        var locations = (MenuButton)DiagnosticField(panel, "_cardLocations");
        var popup = compare.GetPopup();
        var analysis = (MenuButton)DiagnosticField(panel, "_analysisRouteMenu");
        var available = typeof(InRunMapPredictionPanel).GetField("_hasAnalysisDrawing", members)!;
        var originalAvailability = available.GetValue(panel);
        void CheckPopup(PopupMenu open, Vector2I window)
        {
            var box = new Rect2(open.Position, open.Size);
            require(open.Visible && (!open.IsEmbedded() ||
                new[] { locations, compare, analysis }.All(button =>
                    !box.Intersects(button.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, button.Size)))),
                $"popup {box} leaves wrapped route actions visible at {window}");
        }
        void Invoke(string name) => typeof(InRunMapPredictionPanel).GetMethod(name, members)!.Invoke(panel, null);
        void Select(params ModelKey[] keys) => panel.UseOverviewCardCollection(new("test:compare", text.LanguageCode == "zh" ? "目标牌" : "Targets", 1, keys));
        string T(string key, params object[] args) => text.Format("predictor.map.compare." + key, args);
        string Name(PredictorCard card) => names.Resolve(card.Key, GameContentKind.Card);
        string[] Items() => Enumerable.Range(0, popup.ItemCount).Select(popup.GetItemText).ToArray();
        void Press(string label)
        {
            int index = Array.IndexOf(Items(), label);
            require(index >= 0 && !popup.IsItemDisabled(index), $"comparison action {label} in {string.Join("/", Items())}");
            popup.EmitSignal(PopupMenu.SignalName.IndexPressed, index);
        }
        PredictorRouteNodeKnowledge WithCards(PredictorRouteNodeKnowledge node, params PredictorCard[] list) =>
            node with { Advanced = true, Shop = null, Rewards = [new(PredictorRewardKind.Card,
                new(1, PredictorRewardKind.Card, PredictorRewardOrigin.Combat, default, list.ToImmutableArray()), [])] };
        // Controlled projections give exact counterexamples, independently
        // of native RNG. Use the actual rendering, picker and popup callbacks.
        void Show(PredictorRouteNodeKnowledge one, PredictorRouteNodeKnowledge? two)
        {
            var visible = nodes.Clear().Add((act, first), one);
            if (two != null) visible = visible.Add((act, suffix), two);
            typeof(InRunMapPredictionSession).GetProperty("Nodes", members)!.SetValue(session, visible);
            Invoke("RenderInformation");
            Invoke("UpdateCollectionPicker");
        }
        var leftA = WithCards(shop, later, lost, lost);
        var leftB = WithCards(combat, earlier, lost);
        var rightA = WithCards(shop, earlier, added, added);
        var rightB = WithCards(combat, later, lost);
        try
        {
            Select(stock.Key);
            Invoke("UpdateCollectionPicker");
            pin.EmitSignal(BaseButton.SignalName.Pressed);
            Show(WithCards(shop, stock), combat);
            string stockName = Name(stock) + (stock.UpgradeLevel > 0 ? "+" : "");
            require(Items().Contains(T("source", a, T("stock", stockName), stockName)), "shop stock and other sightings are distinguished");
            Invoke("ResetComparison");
            string Pick(string key, params object[] args) => text.Format("predictor.map.pick." + key, args);
            string[] Locations() => Enumerable.Range(0, locations.GetPopup().ItemCount).Select(locations.GetPopup().GetItemText).ToArray();
            var single = WithCards(combat, earlier, lost);
            var firstReward = WithCards(combat, earlier).Rewards[0];
            var secondReward = WithCards(combat, lost).Rewards[0];
            secondReward = secondReward with { Value = secondReward.Value! with { Id = 2 }, Occurrence = 1 };
            var split = combat with { Advanced = true, Rewards = [firstReward, secondReward] };
            var unrelated = WithCards(shop, added);
            Select(earlier.Key, lost.Key);
            Show(unrelated, split);
            var rows = Locations();
            require(locations.Text == text.Format("predictor.map.card_locations", 1) && rows.Length == 2 &&
                rows[0].Contains(Pick("reward", 1)) && rows[1].Contains(Pick("reward", 2)) &&
                rows.All(row => !row.Contains(Pick("one"))) &&
                ((List<MapPosition>)DiagnosticField(panel, "_cardPoints")).SequenceEqual([suffix, suffix]),
                "two independent reward pickers share one location and both navigate to it");
            pin.EmitSignal(BaseButton.SignalName.Pressed);
            require(Items().Count(row => row.Contains(Pick("reward", 1)) || row.Contains(Pick("reward", 2))) == 2,
                "independent pickers remain distinguishable in an unchanged comparison");
            Show(unrelated, split with { Rewards = [secondReward, firstReward] });
            require(Items().Contains(T("unchanged")) && Items().Count(row => row.Contains(Pick("individual"))) == 2,
                "reordering the reward containers changes neither the opportunities nor the card counts");
            Show(unrelated, single);
            Select(earlier.Key);
            require(!Locations().Single().Contains(Pick("one")) && Items().Contains(T("unchanged")),
                "only one tracked option remains; changing the collection filters both sides");
            Select(earlier.Key, lost.Key);
            require(Locations().Single().Contains(Pick("one")) && compare.Text == T("count_changed", 2, 2) &&
                Items().Any(row => row.Contains(Pick("together")) && row.Contains(Name(earlier)) && row.Contains(Name(lost))) &&
                Items().Contains(Pick("forecast")) && !Items().Contains(T("unchanged")),
                "same hits and floor but two rewards became one");
            Press(T("replace"));
            Show(unrelated, split);
            require(Items().Any(row => row.Contains(Pick("separate"))), "splitting one picker is visible in reverse");
            Show(unrelated, WithCards(combat, lost, earlier));
            require(Items().Contains(T("unchanged")), "reordering a picker preserves its membership");
            Show(WithCards(shop, earlier), single);
            Press(T("replace"));
            Show(unrelated, split);
            require(!Items().Any(row => row.Contains(Pick("separate"))), "another occurrence prevents a blanket claim of exclusivity");
            Invoke("ResetComparison");
            Show(WithCards(shop, earlier), WithCards(combat, lost));
            pin.EmitSignal(BaseButton.SignalName.Pressed);
            Show(unrelated, single);
            require(Items().Any(row => row.Contains(Pick("together"))) && Items().Contains(T("later", a, b, Name(earlier))),
                "independent floors joined in one picker, preserving the timing change");
            // Reserve the same action as an available analysis plan. At 800
            // the longer comparison title moves this action above locations.
            available.SetValue(panel, true);
            foreach (var window in new[] { new Vector2I(1680, 1080), new Vector2I(800, 720) })
            {
                root.GetWindow().Size = window;
                await DiagnosticFrame(root);
                Invoke("UpdateCollectionPicker");
                await CompleteDrawingLabels(root, panel);
                compare.ShowPopup();
                await DiagnosticFrame(root);
                await DiagnosticFrame(root);
                require(!popup.IsEmbedded() || popup.Position.X >= 0 && popup.Position.X + popup.Size.X <= window.X &&
                    popup.Position.Y >= 0 && popup.Position.Y + popup.Size.Y <= compare.GetGlobalTransformWithCanvas().Origin.Y,
                    "choice comparison fits " + window);
                require(analysis.IsVisibleInTree() && (window.X != 800 || analysis.Position.Y < locations.Position.Y),
                    "analysis action wraps above the other triggers in the narrow layout");
                CheckPopup(popup, window);
                using var image = root.GetViewport().GetTexture().GetImage();
                image.SavePng(Path.Combine(output, $"card-groups-{text.LanguageCode}-{window.X}.png"));
                popup.Hide();
                locations.ShowPopup();
                await DiagnosticFrame(root);
                await DiagnosticFrame(root);
                CheckPopup(locations.GetPopup(), window);
                locations.GetPopup().Hide();
            }
            available.SetValue(panel, originalAvailability);
            Show(unrelated, WithCards(combat, earlier, earlier));
            require(Locations().Single().Contains(Name(earlier) + " ×2") && Locations().Single().Contains(Pick("one")),
                "two identical candidates in one picker remain visible");
            Show(unrelated, split with { Rewards = [firstReward, firstReward] });
            require(Locations().Length == 2 && Locations().All(row => row.Contains(Name(earlier)) && !row.Contains(Pick("one"))),
                "two copies in different rewards retain separate positions");
            Show(unrelated, split with { Rewards = [firstReward, new(PredictorRewardKind.Card, null, [], true)] });
            require(Locations().Length == 1 && Items().Contains(T("pending", b.ToString())) &&
                !Items().Any(row => row.Contains(Pick("together")) || row.Contains(Pick("separate"))),
                "unknown second offer keeps independent sightings and cannot prove a regrouping");
            Invoke("ResetComparison");
            Select(Comparison.Offers(wheel).Select(c => c.Key).Distinct().ToArray());
            Show(shop with { Shop = null, Rewards = [] }, wheel);
            await CompleteDrawingLabels(root, panel);
            string[] distinct = Locations();
            require(distinct.Length == 2 && distinct[0].Contains(Pick("reward", 1)) && distinct[0].Contains(Pick("rerolled")) &&
                distinct[1].Contains(Pick("reward", 2)) && !distinct[1].Contains(Pick("rerolled")) &&
                distinct.All(line => line.Contains(Pick("one"))) && locations.Text == text.Format("predictor.map.card_locations", 1),
                "Prayer Wheel and Driftwood produce two labelled rows on one floor");
            locations.ShowPopup();
            await DiagnosticFrame(root);
            await DiagnosticFrame(root);
            using (var image = root.GetViewport().GetTexture().GetImage())
                image.SavePng(Path.Combine(output, $"card-wheel-{text.LanguageCode}-800.png"));
            locations.GetPopup().Hide();
            Select(later.Key, earlier.Key, lost.Key, added.Key);
            Show(leftA, leftB);
            require(pin.IsVisibleInTree() && !compare.Visible, "first line can be pinned");
            pin.EmitSignal(BaseButton.SignalName.Pressed);
            require(compare.Text == T("count", 5, 5) && Items().Contains(T("unchanged")), "five hits on two floors");
            Show(rightA, rightB);
            string forward = T("earlier", b, a, Name(earlier));
            require(compare.Text == T("count_changed", 5, 5) && Items().Contains(forward) && Items().Contains(T("later", a, b, Name(later))) &&
                Items().Contains(T("lost", a, Name(lost)) + " ×2") && Items().Contains(T("added", a, Name(added)) + " ×2"),
                "equal totals can hide gains, losses and both time shifts; identical copy on second floor stays put");
            foreach (var window in new[] { new Vector2I(1680, 1080), new Vector2I(800, 720) })
            {
                root.GetWindow().Size = window;
                await DiagnosticFrame(root);
                Invoke("UpdateCollectionPicker");
                await CompleteDrawingLabels(root, panel);
                await DiagnosticFrame(root);
                compare.ShowPopup();
                await DiagnosticFrame(root);
                await DiagnosticFrame(root);
                var box = compare.GetGlobalRect();
                var bounds = screen.GetGlobalRect().Intersection(panel.GetCanvasTransform().AffineInverse() * panel.GetViewportRect());
                var annotations = (Dictionary<MapPosition, Control>)DiagnosticField(panel, "_annotations");
                require(annotations.Values.All(c => !c.IsVisibleInTree() || !c.GetGlobalRect().Intersects(box)),
                    "settled card labels avoid comparison at " + window);
                require(compare.IsVisibleInTree() && popup.Visible && bounds.Encloses(box) &&
                    !box.Intersects(locations.GetGlobalRect()) && !box.Intersects(screen.GetNode<Control>("%DrawingTools").GetGlobalRect()) &&
                    (!popup.IsEmbedded() || popup.Position.Y + popup.Size.Y <= compare.GetGlobalTransformWithCanvas().Origin.Y) &&
                    !panel.AllowsNativeDrawing(new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right,
                        Position = box.GetCenter(), GlobalPosition = box.GetCenter() }),
                    $"comparison fits and excludes map input at {window} rect={box} locations={locations.GetGlobalRect()} " +
                    $"tools={screen.GetNode<Control>("%DrawingTools").GetGlobalRect()} bounds={bounds} popup={popup.Position}/{popup.Size}");
                using var image = root.GetViewport().GetTexture().GetImage();
                image.SavePng(Path.Combine(output, $"card-compare-{text.LanguageCode}-{window.X}.png"));
                popup.Hide();
            }
            var drag = NMapScreen.PropertyName._targetDragPos;
            var previous = screen.Get(drag);
            Press(forward);
            require(screen.Get(drag).AsVector2().IsEqualApprox(new Vector2(0, InRunMapPredictionPanel.NativeRowScroll(screen, first.Row)!.Value)),
                "earlier link navigates to the new row");
            screen.Set(drag, previous);
            Select(added.Key);
            require(compare.Text == T("count", 0, 2), "re-filter both lines, including zero hits");
            Press(T("replace"));
            require(compare.Text == T("count", 2, 2), "replacement");
            Press(T("undo"));
            Press(T("clear"));
            require(!Items().Any(i => i == T("replace")), "unpin removes comparison rows");
            Press(T("restore"));
            require(compare.Text == T("count", 0, 2), "undo replacement and unpin");
            Select(earlier.Key, later.Key);
            Show(leftA, null);
            require(compare.Text == T("partial", 1, 1) && Items().Contains(T("pending", b.ToString())) &&
                !Items().Contains(T("lost", b, Name(earlier))), "unreached suffix cannot lose a card");
            Show(leftA, leftB with { Rewards = [new(PredictorRewardKind.Card, null, [], true)] });
            require(compare.Text == T("partial", 1, 1), "unknown card count cannot lose a card");
            Show(leftA, WithCards(combat, earlier with { UpgradeLevel = 1 }));
            require(Items().Contains(T("level", b, Name(earlier), Name(earlier) + "+")), "same-floor upgrade");
            Show(leftA, leftB);
            require(Items().Contains(T("unchanged")), "undoing the edit returns to an unchanged comparison");
            var snapshot = typeof(InRunMapPredictionSession).GetProperty("Snapshot", members)!;
            foreach (var changed in new[] { source with { Context = source.Context with { Seed = "another" } },
                source with { Context = source.Context with { Character = new("CHARACTER", "OTHER") } },
                source with { Fingerprint = "next room" },
                source with { State = source.State with { Position = source.State.Position with { Act = act + 2 } } } })
            {
                snapshot.SetValue(session, changed);
                Show(leftA, leftB);
                require(!compare.Visible && popup.ItemCount == 0, "new origin drops pin, restore and stale navigation");
                snapshot.SetValue(session, source);
                Show(leftA, leftB);
                pin.EmitSignal(BaseButton.SignalName.Pressed);
            }
            require(native == signature() && draft == JsonSerializer.Serialize(panel.DisplayedDraft), "comparison preserves drawing and native RNG");
        }
        finally
        {
            available.SetValue(panel, originalAvailability);
            Invoke("ResetComparison");
            typeof(InRunMapPredictionSession).GetProperty("Snapshot", members)!.SetValue(session, source);
            typeof(InRunMapPredictionSession).GetProperty("Nodes", members)!.SetValue(session, nodes);
            root.GetWindow().Size = size;
            panel.UseDefaultOverviewCardCollection();
            Invoke("RenderInformation");
        }
    }
}
