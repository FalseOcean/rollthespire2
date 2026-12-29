using Godot;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.InRunOperations;

internal static class NextRoomTip
{
    private const Control.MouseFilterEnum Ignore = Control.MouseFilterEnum.Ignore;
    private static readonly Color Gold = new("f3d38a"), Muted = new("b6c9d6"), Short = new("ff9c8b");

    internal static string EncounterName(ModelKey key) =>
        DisplayName(key, id => ModelDb.GetById<EncounterModel>(id).Title.GetFormattedText());

    private static string DisplayName(ModelKey key, Func<ModelId, string> read)
    {
        try
        {
            string name = read(new(key.Category, key.Entry));
            return string.IsNullOrWhiteSpace(name) ? key.Entry : name;
        }
        catch (Exception ex)
        {
            RuntimeLog.WarnException($"nextRoomNameMissing={key}", ex);
            return key.Entry;
        }
    }

    internal static NextRoomSlot Slot(UnknownRoomCategory room) => room switch
    {
        UnknownRoomCategory.Monster => NextRoomSlot.Monster, UnknownRoomCategory.Elite => NextRoomSlot.Elite,
        UnknownRoomCategory.Treasure => NextRoomSlot.Chest, UnknownRoomCategory.Shop => NextRoomSlot.Shop,
        _ => NextRoomSlot.Unknown
    };

    private static string ItemName(ModelKey key) =>
        DisplayName(key, id => key.Category switch
        {
            "CARD" => ModelDb.GetById<CardModel>(id).Title,
            "POTION" => ModelDb.GetById<PotionModel>(id).Title.GetFormattedText(),
            _ => ModelDb.GetById<RelicModel>(id).Title.GetFormattedText()
        });

    internal static IEnumerable<(Font Font, string Text)> InitialNames(NextRoomForecast forecast, NextRoomTables tables)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        var regular = MainPanelTheme.Regular;
        var medium = MainPanelTheme.Medium;
        foreach (string key in new[] { "elite", "normal", "currentElite", "currentNormal", "shop", "unknown", "chest" })
            yield return (medium, text.Get("operation.nextRooms." + key));
        foreach (string key in new[] { "drops", "three", "standard", "victory", "skip", "settling", "recovered",
                     "balance", "sale", "remove", "now", "chestAfter", "loading" })
            yield return (regular, text.Get("operation.nextRooms." + key));
        if (forecast.Elite is { } elite) yield return (medium, EncounterName(elite));
        if (forecast.Monster is { } normal) yield return (medium, EncounterName(normal));
        foreach (var job in new[] { tables.Elite, tables.Monster })
            if (job.IsCompletedSuccessfully)
                foreach (var reward in job.Result)
                {
                    if (reward.Kind is PredictorRewardKind.Potion or PredictorRewardKind.Relic)
                        yield return (regular, ItemName(reward.Key));
                    foreach (var card in reward.Cards) yield return (regular, ItemName(card.Key));
                }
        if (tables.Shop.IsCompletedSuccessfully)
            foreach (var offer in tables.Shop.Result)
                if (offer.Key is { } key) yield return (regular, ItemName(key));
        foreach (var relic in forecast.Treasure) yield return (regular, ItemName(relic));
    }

    internal static Control Create(NextRoomSlot slot, Texture2D[] icons, NextRoomForecast forecast,
        Action<Exception> report, Action<Task> wait)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        string T(string key) => text.Get("operation.nextRooms." + key);
        var gold = GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_gold.tres");
        var panel = new MarginContainer { Name = "Rt2NextRoomTip", ZIndex = 100, MouseFilter = Ignore };
        panel.AddChild(NativeNightSurface.Backdrop());
        var padding = new MarginContainer { MouseFilter = Ignore };
        foreach (string side in new[] { "left", "right", "top", "bottom" })
            padding.AddThemeConstantOverride("margin_" + side, side is "left" or "right" ? 18 : 13);
        panel.AddChild(padding);
        var column = new VBoxContainer { MouseFilter = Ignore };
        column.AddThemeConstantOverride("separation", 6);
        padding.AddChild(column);
        bool elite = slot == NextRoomSlot.Elite;
        if (slot is NextRoomSlot.Monster or NextRoomSlot.Elite && forecast.Combat.Room is { } current &&
            current.RoomType == (elite ? MegaCrit.Sts2.Core.Rooms.RoomType.Elite : MegaCrit.Sts2.Core.Rooms.RoomType.Monster))
        {
            var now = Row(column);
            Icon(now, icons[(int)slot], 30, 26);
            Label(now, T(elite ? "currentElite" : "currentNormal") + " · " +
                EncounterName(PredictorLiveRunCapture.Key(current.Encounter)), 22, Gold);
            Current();
            column.AddChild(new ColorRect { Color = new("395677"), CustomMinimumSize = new(0, 1), MouseFilter = Ignore });
        }
        var title = Row(column);
        if (slot != NextRoomSlot.Ancient) Icon(title, icons[(int)slot], 30, 26);
        string heading = T(slot == NextRoomSlot.Monster ? "normal" : slot.ToString().ToLowerInvariant());
        if (slot is NextRoomSlot.Monster or NextRoomSlot.Elite && (elite ? forecast.Elite : forecast.Monster) is { } enemy)
            heading += " · " + EncounterName(enemy);
        Label(title, heading, 22, Gold);
        if (slot is NextRoomSlot.Monster or NextRoomSlot.Elite or NextRoomSlot.Unknown)
        {
            try
            {
                var type = slot == NextRoomSlot.Unknown ? MegaCrit.Sts2.Core.Rooms.RoomType.Event :
                    elite ? MegaCrit.Sts2.Core.Rooms.RoomType.Elite : MegaCrit.Sts2.Core.Rooms.RoomType.Monster;
                if (forecast.TrainNext(type) is { } next)
                {
                    string name = slot == NextRoomSlot.Unknown
                        ? DisplayName(next, id => ModelDb.GetById<EventModel>(id).Title.GetFormattedText())
                        : EncounterName(next);
                    Label(column, T(slot == NextRoomSlot.Unknown ? "trainEvent" : "train") + " · " + name, 17, Gold);
                }
            }
            catch (Exception ex) { report(ex); }
        }
        try
        {
            switch (slot)
            {
                case NextRoomSlot.Ancient:
                    for (int act = forecast.NextAct; act <= forecast.LastAct; act++)
                    {
                        var line = Row(column);
                        Label(line, string.Format(T("act"), act), 18, Muted);
                        try
                        {
                            var ancient = forecast.Ancient(act);
                            Icon(line, ancient.RunHistoryIcon, 39, 39);
                            Label(line, ancient.Title.GetFormattedText(), 20, Gold);
                            var gifts = forecast.Gifts(act).ToArray();
                            if (gifts.Length == 0) Label(column, T("missing"), 17, Muted);
                            else
                            {
                                var options = Row(column, 10);
                                foreach (var gift in gifts) Item(options, gift);
                            }
                        }
                        catch (Exception ex) { report(ex); Label(column, T("missing"), 17, Muted); }
                    }
                    Label(column, T("ancientNow"), 16, Muted);
                    break;
                case NextRoomSlot.Boss:
                    if (forecast.Combat.Waiting) Label(column, T("settling"), 17, Muted);
                    else if (forecast.Combat.Room?.RoomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss) Current();
                    else
                    {
                        var preview = forecast.Details();
                        if (!Ready(preview.Boss)) break;
                        var rewards = preview.Boss.GetAwaiter().GetResult();
                        if (rewards.IsEmpty) Label(column, T("missing"), 17, Muted);
                        else Rewards(rewards);
                        Label(column, T(preview.Current == null ? "bossNow" : "skip"), 16, Muted);
                    }
                    break;
                case NextRoomSlot.Shop: Shop(); break;
                case NextRoomSlot.Chest: Chest(); break;
                case NextRoomSlot.Unknown: Unknown(); break;
                default: Combat(); break;
            }
        }
        catch (Exception ex)
        {
            if (slot == NextRoomSlot.Boss) Partial(ex, false);
            else { report(ex); Label(column, T("missing"), 18, Muted); }
        }
        if (slot is NextRoomSlot.Monster or NextRoomSlot.Elite or NextRoomSlot.Shop && forecast.ExternalInventory)
            Label(column, T("externalInventory"), 16, Muted);
        return panel;

        bool Ready(Task job)
        {
            if (job.IsCompleted) return true;
            wait(job);
            Label(column, T("loading"), 17, Muted);
            return false;
        }

        void Item(Control row, ModelKey key, int upgrade = 0)
        {
            try
            {
                var id = new ModelId(key.Category, key.Entry);
                var image = key.Category switch
                {
                    "CARD" => ModelDb.GetById<CardModel>(id).Portrait,
                    "POTION" => ModelDb.GetById<PotionModel>(id).Image,
                    _ => ModelDb.GetById<RelicModel>(id).Icon
                };
                if (image != null) Icon(row, image, key.Category == "CARD" ? 32 : 27, 27);
            }
            catch (Exception ex) { report(ex); }
            string name = ItemName(key) + (upgrade > 0 ? upgrade == 1 ? "+" : "+" + upgrade : "");
            Label(row, name, 19, upgrade > 0 ? new Color("9ce4ad") : Colors.White);
        }

        void Shop()
        {
            if (forecast.IsBlitz)
            {
                var blitz = forecast.BlitzShop(report);
                if (blitz?.Act == null) Label(column, T("noservice"), 18, Muted);
                else foreach (string? service in blitz.Services) Label(column, service ?? T("missing"), 19);
                if (blitz?.UnverifiedEnchantment == true) Label(column, T("missing"), 17, Muted);
                return;
            }
            Spring(title);
            Label(title, T("balance"), 18, Muted);
            Icon(title, gold, 22, 22);
            Label(title, forecast.Gold.ToString(), 20, Gold);
            if (InRunFeaturePreferences.GetOperationMode("shop:things") != OperationPredictionMode.Off &&
                forecast.NextBargain is { } win)
                Label(column, text.Get("operation.things." + (win ? "nextWin" : "nextLoss")), 17, win ? Gold : Muted);
            var preview = forecast.Details();
            if (!Ready(preview.Shop)) return;
            var offers = preview.Shop.GetAwaiter().GetResult();
            var columns = Row(column, 38);
            var cards = new VBoxContainer { MouseFilter = Ignore, CustomMinimumSize = new(190, 0) };
            var supplies = new VBoxContainer { MouseFilter = Ignore, CustomMinimumSize = new(190, 0) };
            columns.AddChild(cards); columns.AddChild(supplies);
            foreach (var entry in offers)
            {
                var row = Row(entry.Kind is PredictorShopEntryKind.CharacterCard or PredictorShopEntryKind.ColorlessCard
                    ? cards : supplies, 7);
                if (entry.Key is { } key) Item(row, key, entry.Card?.UpgradeLevel ?? 0);
                else { Icon(row, gold, 26, 24); Label(row, T("remove")); }
                if (entry.IsOnSale) Label(row, T("sale"), 16, new Color("8ae5bd"));
                Spring(row);
                Label(row, entry.Cost.ToString(), 20, entry.Affordable ? Gold : Short);
            }
            Label(column, T(preview.AutomaticPurchases ? "initial" : "now"), 16, Muted);
        }

        void Chest()
        {
            if (forecast.ChestVoting) { Label(column, T("chestVoting"), 17, Muted); ChestQueues(); return; }
            if (forecast.Combat.Waiting) { Label(column, T("settling"), 17, Muted); return; }
            var row = Row(column);
            if (forecast.TreasurePaysGold)
            {
                Icon(row, gold, 23, 23);
                string amount = "?";
                try
                {
                    var current = forecast.Combat.Room == null ? null : forecast.Details().Current;
                    if (current is { IsCompleted: false }) { wait(current); amount = "…"; }
                    else amount = forecast.TreasureGold?.ToString() ?? "?";
                }
                catch (Exception ex) { report(ex); }
                Label(row, amount, 20, Gold);
            }
            if (forecast.Treasure.Count > 1) Label(row, T("choice"), 18, Muted);
            for (int i = 0; i < forecast.Treasure.Count; i++)
            {
                if (i > 0 && i % 3 == 0) row = Row(column);
                Item(row, forecast.Treasure[i]);
            }
            if (!forecast.TreasureKnown) Label(row, T(forecast.TreasureComputing ? "loading" : "missing"), 17, Muted);
            else if (forecast.Treasure.Count == 0) Label(row, T("empty"));
            ChestQueues();
        }

        void ChestQueues()
        {
            column.AddChild(new ColorRect { Color = new("395677"), CustomMinimumSize = new(0, 1), MouseFilter = Ignore });
            var grid = new GridContainer { Columns = 3, MouseFilter = Ignore };
            grid.AddThemeConstantOverride("h_separation", 20);
            grid.AddThemeConstantOverride("v_separation", 3);
            column.AddChild(grid);
            Label(grid, T("queue"), 17, Muted);
            Label(grid, T("personal"), 18, Gold);
            Label(grid, T("shared"), 18, Gold);
            foreach (string rarity in new[] { "Common", "Uncommon", "Rare", "Shop" })
            {
                if (rarity == "Shop" && forecast.IsBlitz) break;
                Label(grid, T("queue." + rarity), 18);
                QueueCell(false, rarity);
                if (rarity != "Shop") QueueCell(true, rarity);
            }
            Label(column, T(forecast.Combat.Room == null ? "now" : "chestAfter"), 16, Muted);

            void QueueCell(bool shared, string rarity)
            {
                var cell = Row(grid, 6);
                cell.CustomMinimumSize = new(117, 35);
                ModelKey[]? keys = null;
                try { keys = forecast.RelicQueue(shared, rarity); }
                catch (Exception ex) { report(ex); }
                if (keys == null) { Label(cell, forecast.TreasureComputing ? "…" : "?", 18, Muted); return; }
                if (keys.Length == 0) { Label(cell, "—", 18, Muted); return; }
                foreach (var key in keys)
                {
                    try
                    {
                        if (ModelDb.GetById<RelicModel>(new(key.Category, key.Entry)).Icon is { } image)
                        {
                            Icon(cell, image, 35, 35);
                            continue;
                        }
                    }
                    catch (Exception ex) { report(ex); }
                    Label(cell, "?", 18, Muted).CustomMinimumSize = new(35, 35);
                }
            }
        }

        void Unknown()
        {
            if (forecast.UnknownRooms.Count == 0) { Label(column, T("missing"), 17, Muted); return; }
            var items = new List<HBoxContainer>();
            for (int i = 0; i < forecast.UnknownRooms.Count; i++)
            {
                Show(forecast.UnknownRooms[i], i + 1);
                if (i == 0 && forecast.BlockedShop is { } alternative) Show(alternative, 0);
            }
            if (items.Count > 1)
            {
                float width = items.Max(item => item.GetCombinedMinimumSize().X);
                foreach (var item in items) item.CustomMinimumSize = new(width, 0);
            }
            Label(column, T(forecast.Combat.Room != null ? "unknownAfter" : "unknownNow"), 16, Muted);
            if (forecast.UnknownRooms.Any(r => r.Step.AssumesEligibility) || forecast.BlockedShop?.Step.AssumesEligibility == true)
                Label(column, T("assumed"), 16, Muted);

            void Show(UnknownRoomPreview next, int ordinal)
            {
                var row = Row(column, 9);
                Label(row, ordinal == 0 ? "" : ordinal.ToString(), 18, ordinal == 1 ? Gold : Muted)
                    .CustomMinimumSize = new(14, 0);
                if (ordinal == 0) Label(row, T("blocked"), 17, Muted);
                var step = next.Step;
                Icon(row, icons[(int)Slot(step.Room)], 29, 26);
                switch (step.Room)
                {
                    case UnknownRoomCategory.Event:
                        if (step.Content is not { } ev) { Label(row, T("event")); return; }
                        string name = DisplayName(ev, id =>
                        {
                            var title = ModelDb.GetById<EventModel>(id).Title;
                            return title.Exists() ? title.GetFormattedText() : ev.Entry;
                        });
                        Label(row, step.AssumesEligibility ? "≈ " + name : name);
                        if (next.Offer is { Item: null }) Label(row, "?", 17, Muted);
                        break;
                    case UnknownRoomCategory.Monster:
                    case UnknownRoomCategory.Elite:
                        Label(row, step.Content is { } enemy ? EncounterName(enemy) : T(step.Room == UnknownRoomCategory.Elite ? "elite" : "normal"));
                        break;
                    case UnknownRoomCategory.Treasure:
                        Label(row, T("unknownChest"));
                        break;
                    case UnknownRoomCategory.Shop:
                        Label(row, T("unknownShop"));
                        break;
                }
                if (next.Item is { } key)
                {
                    Spring(row);
                    var cell = Row(row);
                    Item(cell, key);
                    items.Add(cell);
                }
            }
        }

        void Current()
        {
            try
            {
                var job = forecast.Details().Current!;
                if (!Ready(job)) return;
                var victory = job.GetAwaiter().GetResult();
                Rewards(victory.Rewards);
                if (victory.After == null) Label(column, T("partial"), 17, Muted);
                Label(column, T("victory"), 16, Muted);
            }
            catch (Exception ex) { Partial(ex, true); }
        }

        void Combat()
        {
            if (forecast.Combat.Waiting) { Label(column, T("settling"), 17, Muted); return; }
            try
            {
                var preview = forecast.Details();
                if (preview.Current is { } currentJob)
                {
                    if (!Ready(currentJob)) return;
                    if (currentJob.GetAwaiter().GetResult().After == null)
                    {
                        Label(column, T("missing"), 17, Muted);
                        return;
                    }
                }
                var job = elite ? preview.Elite : preview.Monster;
                if (!Ready(job)) return;
                Rewards(job.GetAwaiter().GetResult());
                Label(column, T(preview.Current == null ? "standard" : "skip"), 16, Muted);
            }
            catch (Exception ex) { Partial(ex, false); }
        }

        void Partial(Exception error, bool current)
        {
            report(error);
            try
            {
                if (forecast.Potion(elite, current, slot == NextRoomSlot.Boss) is { } potion) Item(Row(column), potion);
            }
            catch (Exception ex) { report(ex); }
            Label(column, T("partial"), 17, Muted);
        }

        void Rewards(IReadOnlyList<PredictorReward> rewards)
        {
            var drops = Row(column, 9);
            Label(drops, T("drops"), 18, Muted).CustomMinimumSize = new(66, 0);
            foreach (var reward in rewards)
            {
                switch (reward.Kind)
                {
                    case PredictorRewardKind.Gold:
                        if (reward.WasGoldStolenBack) Label(drops, T("recovered"), 17, Muted);
                        Icon(drops, gold, 24, 24);
                        Label(drops, reward.GoldAmountUnspecified ? "?" : reward.GoldAmount.ToString(), 20, Gold);
                        break;
                    case PredictorRewardKind.Potion:
                    case PredictorRewardKind.Relic:
                        Item(drops, reward.Key);
                        break;
                    case PredictorRewardKind.RemoveCard:
                        Label(drops, T("remove")); break;
                    case PredictorRewardKind.Card:
                    case PredictorRewardKind.SpecialCard:
                        for (int i = 0; i < reward.Cards.Length; i += 3)
                        {
                            var row = Row(column, 9);
                            if (slot == NextRoomSlot.Boss)
                            {
                                foreach (var card in reward.Cards.Skip(i).Take(3))
                                    row.AddChild(OperationNativeCardDisplay.Create(card, .62f));
                                continue;
                            }
                            Label(row, i > 0 ? "" : T(reward.PreserveCardInstance ? "recovered" :
                                reward.Cards.Length == 3 ? "three" : "cards"), 18, Muted)
                                .CustomMinimumSize = new(66, 0);
                            foreach (var card in reward.Cards.Skip(i).Take(3)) Item(row, card.Key, card.UpgradeLevel);
                        }
                        break;
                    default: Label(drops, T("missing"), 17, Muted); break;
                }
            }
            if (drops.GetChildCount() == 1) drops.Hide();
        }
    }

    private static HBoxContainer Row(Control parent, int gap = 7)
    {
        var row = new HBoxContainer { MouseFilter = Ignore };
        row.AddThemeConstantOverride("separation", gap);
        parent.AddChild(row);
        return row;
    }

    private static void Spring(Control parent) => parent.AddChild(new Control
        { MouseFilter = Ignore, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

    private static void Icon(Control parent, Texture2D image, float w, float h) => parent.AddChild(new TextureRect
    {
        Texture = image, CustomMinimumSize = new(w, h), MouseFilter = Ignore,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
    });

    private static Label Label(Control parent, string value, int size = 19, Color? color = null)
    {
        var label = new Label { Text = value, MouseFilter = Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", size >= 20 ? MainPanelTheme.Medium : MainPanelTheme.Regular);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? Colors.White);
        parent.AddChild(label);
        return label;
    }
}
