using System.Diagnostics;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.InRunOperations;

internal static partial class UiSurfaceChecks
{
    private static async Task RunHeldRelicHoverChecks(Node root, string output, ModRuntimeSnapshot runtime,
        NGame game, SubViewport viewport, Control hoverRoot, RunState run, Player player, NGlobalUi global,
        Action<object, string, object?> set)
    {
        var args = OS.GetCmdlineUserArgs();
        string gamePack = Path.GetFullPath(args[Array.IndexOf(args, "--game-pck") + 1]);
        var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(gamePack)!, "release_info.json")]);
        var uiText = JsonUiTextProvider.CreateUi13("zh");
        string receipt = Path.Combine(output, "held-relic-hover-result.json");
        File.WriteAllText(receipt, "{\"passed\":false,\"state\":\"running\"}");
        int checks = 0;
        void Check(bool condition, string reason)
        { checks++; if (!condition) throw new InvalidOperationException("HeldRelicHoverUi: " + reason); }
        Check(detection.IsExact && Version.Parse(detection.NormalizedVersion) >= new Version(0, 113),
            "provided game PCK has modern release metadata for the native NonCombatGeneration oracle");
        var runtimeProperty = typeof(ModRuntime).GetProperty(nameof(ModRuntime.Snapshot))!;
        var originalRuntime = ModRuntime.Snapshot;
        var nativeRng = (Rng?)typeof(PlayerRngSet).GetProperty("NonCombatGeneration")?.GetValue(player.PlayerRng)
            ?? throw new MissingMemberException(typeof(PlayerRngSet).FullName, "NonCombatGeneration");
        var originalRng = nativeRng.ToSerializable();
        var originalInventory = global.RelicInventory;
        var originalCapstone = global.CapstoneContainer;
        var originalDeck = player.Deck.Cards.ToArray();
        var addedCards = new List<CardModel>();
        var orobas = new EventRoom(ModelDb.Event<Orobas>());
        var capstone = new NCapstoneContainer();
        var deckScreen = new NDeckViewScreen();
        var turnField = AccessTools.Field(typeof(CombatManager), "_turnState");
        var originalTurn = turnField.GetValue(CombatManager.Instance);
        var room = new CombatRoom(ModelDb.AllEncounters.First(encounter => encounter.RoomType == RoomType.Monster).ToMutable(), run);
        var originalRoom = run.CurrentRoom;
        var hammer = (WarHammer)ModelDb.Relic<WarHammer>().ToMutable();
        var rod = (FishingRod)ModelDb.Relic<FishingRod>().ToMutable();
        var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
        var storedCards = PredictorOperationCapture.Read<List<SerializableCard>>(tooth, "_serializableCards");
        void RefreshToothCounter() => AccessTools.Method(typeof(PaelsTooth), "UpdateCardList").Invoke(tooth, null);
        var frond = (DelicateFrond)ModelDb.Relic<DelicateFrond>().ToMutable();
        RelicModel[] added = [hammer, rod, tooth, frond];
        var inventory = new NRelicInventory { Name = "HeldRelicInventory", MouseFilter = Control.MouseFilterEnum.Ignore };
        var cases = new List<object>();
        string? failure = null;
        bool passed = false;
        string Signature() => JsonSerializer.Serialize(new
        {
            room = run.CurrentRoom?.RoomType, players = run.Players.Select(p => p.ToSerializable()), rng = run.Rng.ToSerializable(),
            personalBag = PredictorLiveRunCapture.Bag(player.RelicGrabBag), sharedBag = PredictorLiveRunCapture.Bag(run.SharedRelicGrabBag)
        });
        string initial = Signature();
        object? Field(object instance, string name) => PredictorOperationCapture.ReadNullable(instance, name);
        NeowOperationHoverController? Controller() => hoverRoot.GetNodeOrNull<NeowOperationHoverController>(NeowOperationHoverController.NodeName);
        NeowOperationOverlay? View() => Controller()?.GetNodeOrNull<NeowOperationOverlay>("Rt2NeowOperationOverlay");
        NRelicInventoryHolder Holder(RelicModel relic) => inventory.RelicNodes.Single(holder => ReferenceEquals(holder.Relic.Model, relic));
        NHoverTipSet? NativeTip(NRelicInventoryHolder holder) => hoverRoot.GetChildren().OfType<NHoverTipSet>()
            .FirstOrDefault(tip => ReferenceEquals(Field(tip, "_owner"), holder));
        async Task Frames(int count = 3)
        { for (int i = 0; i < count; i++) await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Until(Func<bool> ready, string reason)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(10)) await Frames(1);
            Check(ready(), reason);
        }
        void Move(Vector2 point) => viewport.PushInput(new InputEventMouseMotion
        { Position = point, GlobalPosition = point }, true);
        async Task Leave()
        {
            Move(new(4, viewport.Size.Y - 4));
            Check(View() == null && (Controller() is not { } controller || Field(controller, "_owner") == null),
                "native relic unfocus clears the result immediately");
            await Frames();
        }
        async Task Hover(RelicModel relic)
        {
            await Leave();
            var holder = Holder(relic);
            Move(holder.GetGlobalRect().GetCenter());
            Check(Controller() is { } controller && ReferenceEquals(Field(controller, "_owner"), holder) && NativeTip(holder) != null,
                relic.Id.Entry + " real inventory holder and native tooltip share the pointer owner");
        }
        async Task Verify(string name, RelicModel relic, OperationPreviewAction action, string[] labels,
            string[] localized, CardModel[] expected, bool compareIds, bool focus = true)
        {
            string before = Signature();
            if (focus) await Hover(relic);
            int seen = _neowSeenCalls;
            await Until(() => View() is { Visible: true, Modulate.A: > .99f }, name + " native focus publishes without forced controller updates");
            var view = View()!;
            var preview = (OperationPreview)Field(view, "_preview")!;
            var rows = preview.Branches.SelectMany(branch => branch.Sections).SelectMany(section => section.Rows).ToArray();
            var cards = rows.SelectMany(row => row.Cards).ToArray();
            Check(preview.Source == PredictorLiveRunCapture.Key(relic) && preview.Faults.IsEmpty &&
                rows.All(row => row.Action == action && !row.ShowCards) && rows.Select(row => row.Label).SequenceEqual(labels),
                name + " shows the correct source, timing and action in text rows");
            Check(cards.Select(card => (card.Key, card.UpgradeLevel)).SequenceEqual(expected.Select(card =>
                    (PredictorLiveRunCapture.Key(card), card.CurrentUpgradeLevel + (card.IsUpgradable ? 1 : 0)))) &&
                (!compareIds || cards.Select(card => card.Id).SequenceEqual(expected.Select(PredictorLiveRunCapture.Id))),
                name + " card identity, order and upgrade match native inputs using cloned RNG");
            var text = Descendants(view).OfType<Label>().Select(label => label.Text).ToArray();
            Check(localized.All(label => text.Contains(label)) && text.Contains(relic.Title.GetFormattedText()) &&
                cards.All(card => text.Any(line => line.EndsWith(" · " + OperationNativeCardDisplay.CardName(card), StringComparison.Ordinal))) &&
                !Descendants(view).OfType<MegaCrit.Sts2.Core.Nodes.Cards.NCard>().Any(),
                name + " displays Chinese timing and separate upgraded card names as text");
            var nativeText = NativeTip(Holder(relic))!.GetNode<Control>("textHoverTipContainer").GetGlobalRect();
            Check(view.VisibleRegions.Count > 0 && view.VisibleRegions.All(region =>
                viewport.GetVisibleRect().Grow(.5f).Encloses(region) && !region.Intersects(nativeText) &&
                !inventory.RelicNodes.Any(holder => region.Intersects(holder.GetGlobalRect()))),
                name + " keeps the night-blue panel beside the original tooltip and outside the relic bar");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            string screenshot = "held-relic-" + name + "-zh.png";
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, screenshot)) == Error.Ok, name + " native viewport screenshot saved");
            Check(before == Signature() && seen == _neowSeenCalls, name + " leaves the live run and RNG unchanged");
            cases.Add(new { name, screenshot, source = relic.Id.Entry, text, cardIds = cards.Select(card => card.Key.Serialized).ToArray() });
        }
        try
        {
            runtimeProperty.SetValue(null, runtime with { Detection = detection });
            foreach (var relic in added) player.AddRelicInternal(relic, silent: true);
            rod.CombatsSeen = 1;
            storedCards.AddRange([ModelDb.Card<Anger>().ToMutable().ToSerializable(),
                ModelDb.Card<ShrugItOff>().ToMutable().ToSerializable(), ModelDb.Card<IronWave>().ToMutable().ToSerializable()]);
            RefreshToothCounter();
            // The original run scene places its native relic inventory at (12, 82).
            game.AddChild(inventory);
            inventory.SetProcessInput(false); // The host has no game-wide debug hide-top-bar action.
            inventory.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            inventory.OffsetLeft = 12; inventory.OffsetTop = 82; inventory.OffsetRight = -84; inventory.OffsetBottom = -478;
            inventory.AddThemeConstantOverride("h_separation", 0); inventory.AddThemeConstantOverride("v_separation", 0);
            set(global, nameof(NGlobalUi.RelicInventory), inventory);
            var addHolder = AccessTools.Method(typeof(NRelicInventory), "Add");
            foreach (var relic in player.Relics) addHolder.Invoke(inventory, [relic, true, -1]);
            await Frames();
            Check(LocManager.Instance.Language == "zhs", "fixture uses the native Chinese locale");

            var belt = global.TopBar.PotionContainer;
            int originalCapacity = player.MaxPotionCount;
            var setCapacity = AccessTools.Method(typeof(Player), "SetMaxPotionCountInternal");
            setCapacity.Invoke(player, [9]);
            belt.Initialize(run);
            var potionOracle = new Rng(nativeRng.ToSerializable());
            var expectedBottles = Enumerable.Range(0, player.MaxPotionCount)
                .Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(player, potionOracle)).ToArray();
            Check(!player.Potions.Any() && expectedBottles.Length >= 2, "empty native belt for the refill check");
            var testBottles = new List<PotionModel>();
            TextureRect? Ghost(int slot) => belt.Holders[slot].GetNodeOrNull<TextureRect>("Rt2FrondGhost");
            try
            {
                string before = Signature();
                await Until(() => expectedBottles.Select((p, i) => Ghost(i)?.Texture == p.Image).All(b => b),
                    "all empty native slots show the independently rolled bottle in order");
                Check(before == Signature(), "passive ghosts preserve the run, inventory and RNG");
                var marker = belt.GetNode<CombatPotionDropIcon>("Rt2CombatPotionDrop");
                var odds = player.PlayerOdds.PotionReward;
                float savedOdds = odds.CurrentValue;
                try
                {
                    var cursor = new Rng(player.PlayerRng.Rewards.ToSerializable());
                    cursor.NextItem(storedCards);
                    float roll = cursor.NextFloat();
                    PotionModel? NativeDrop(RoomType type)
                    {
                        var copy = new Rng(player.PlayerRng.Rewards.ToSerializable());
                        copy.NextItem(storedCards);
                        if (!new MegaCrit.Sts2.Core.Odds.PotionRewardOdds(odds.CurrentValue, copy).Roll(player, type)) return null;
                        var encounter = run.Act.PullNextEncounter(type);
                        new MegaCrit.Sts2.Core.Rewards.GoldReward(encounter.MinGoldReward, encounter.MaxGoldReward, player)
                            .SetRng(copy).Populate();
                        var reward = new MegaCrit.Sts2.Core.Rewards.PotionReward(player);
                        reward.SetRng(copy).Populate();
                        return reward.Potion!.CanonicalInstance;
                    }
                    async Task CheckDropTip(string name, PotionModel? monster, PotionModel? elite, PotionModel? boss)
                    {
                        Move(marker.GetNode<Control>("DropHover").GetGlobalRect().GetCenter());
                        await Until(() => Field(marker, "_tip") is Control tip && tip.IsVisibleInTree() &&
                            new[] { uiText.Format("operation.dropTip.normal", monster?.Title.GetFormattedText() ?? uiText.Get("operation.dropTip.none")),
                                uiText.Format("operation.dropTip.elite", elite?.Title.GetFormattedText() ?? uiText.Get("operation.dropTip.none")),
                                uiText.Format("operation.dropTip.boss", boss?.Title.GetFormattedText() ?? uiText.Get("operation.dropTip.none")) }
                            .All(expected => Descendants(tip).OfType<Label>().Any(l => l.Text == expected)), name + " hover shows both actual alternatives");
                        await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "drop-tip-" + name + ".png")) == Error.Ok, "night tooltip screenshot");
                        Move(new(4, viewport.Size.Y - 4));
                        await Until(() => Field(marker, "_tip") == null, "leaving the ghost closes its tip");
                    }
                    async Task CheckDropGhosts(string name)
                    {
                        var monster = NativeDrop(RoomType.Monster);
                        var elite = NativeDrop(RoomType.Elite);
                        var boss = NativeDrop(RoomType.Boss);
                        var expected = new[] { monster, elite, boss }.OfType<PotionModel>().Distinct().ToArray();
                        string state = Signature();
                        await Until(() => marker.IsVisibleInTree() && Field(marker, "_groups") is ValueTuple<Texture2D, Texture2D?[]>[] groups &&
                            groups.Select(g => g.Item1).SequenceEqual(expected.Select(p => p.Image)) &&
                            ((CombatPotionDrops)Field(marker, "_drops")!).Boss == boss, "native rewards match all bottle textures: " + name);
                        Check(state == Signature() && (expected.Length == 0 ? Equals(Field(marker, "_reserved"), 0)
                            : marker.GlobalPosition.X < belt.GetGlobalRect().Position.X), "drop preview preserves belt, odds and RNG");
                        await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "drop-" + name + ".png")) == Error.Ok, "drop screenshot");
                        await CheckDropTip(name, monster, elite, boss);
                        Check(((CombatPotionDrops)Field(marker, "_drops")!).Statue != null == (name == "statue"), "statue badge follows relic ownership");
                        if (monster != null && monster == boss)
                        {
                            var groups = ((Texture2D Bottle, Texture2D[] Badges)[])Field(marker, "_groups")!;
                            Check(groups.Single(g => g.Bottle == monster.Image).Badges.Count(b => Equals(b, Field(marker, "_monsterBadge"))) == 1,
                                "shared normal and Boss reward uses one normal badge");
                        }
                        Check(Signature() == state, "drop tooltip preserves the reward roll");
                    }
                    foreach (var (chance, name) in new[] { (roll + .01f, "both"), (roll - .06f, "elite"), (roll - .2f, "none") })
                    {
                        odds.OverrideCurrentValue(chance);
                        await CheckDropGhosts(name);
                    }
                    var unforcedCursor = player.PlayerRng.Rewards.ToSerializable();
                    try
                    {
                        odds.OverrideCurrentValue(.5f);
                        bool firstDrop = NativeDrop(RoomType.Monster) != null;
                        for (int i = 0; i < 64 && (NativeDrop(RoomType.Monster) != null) == firstDrop; i++)
                            player.PlayerRng.Rewards.NextInt();
                        var changed = CombatPotionDropForecast.Capture(run, player, null);
                        Check((changed.Monster != null) != firstDrop && changed.Monster == NativeDrop(RoomType.Monster),
                            "holding the odds fixed, advancing only Rewards can flip the next normal drop");
                    }
                    finally { player.PlayerRng.Rewards.LoadFromSerializable(unforcedCursor); }
                    odds.OverrideCurrentValue(roll - .2f);
                    var statue = ModelDb.Relic<WhiteBeastStatue>().ToMutable();
                    player.AddRelicInternal(statue, silent: true);
                    try
                    {
                        await CheckDropGhosts("statue");
                        var rewards = player.PlayerRng.Rewards;
                        var original = rewards.ToSerializable();
                        try
                        {
                            var first = NativeDrop(RoomType.Elite);
                            Move(marker.GlobalPosition);
                            await Until(() => Field(marker, "_tip") is Control tip && tip.IsVisibleInTree(), "hover statue before Rewards changes");
                            for (int i = 0; i < 20 && NativeDrop(RoomType.Elite) == first; i++) rewards.NextInt();
                            Check(NativeDrop(RoomType.Elite) is { } changedBottle && changedBottle != first && NativeDrop(RoomType.Monster) == changedBottle,
                                "advancing Rewards keeps the statue drop but changes the bottle");
                            await Until(() => Field(marker, "_tip") is Control tip && Descendants(tip).OfType<Label>()
                                .Any(l => l.Text == uiText.Format("operation.dropTip.elite", NativeDrop(RoomType.Elite)!.Title.GetFormattedText())),
                                "hover refreshes after Rewards advances");
                            Move(new(4, viewport.Size.Y - 4));
                        }
                        finally { rewards.LoadFromSerializable(original); }
                    }
                    finally { player.RemoveRelicInternal(statue, silent: true); }
                }
                finally { odds.OverrideCurrentValue(savedOdds); }
                var novice = Player.CreateForNewRun<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(
                    MegaCrit.Sts2.Core.Unlocks.UnlockState.none, 1);
                var tutorial = RunState.CreateForTest([novice], seed: "DROPGHOST");
                for (int i = 0; i < 2; i++)
                    tutorial.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Monster, RoomType.Monster, null);
                var scripted = CombatPotionDropForecast.Capture(tutorial, novice, null);
                Check(scripted.Monster?.Id.Entry == "FIRE_POTION" && scripted.Elite?.Id.Entry == "BLOCK_POTION" && scripted.Boss == null,
                    "the third tutorial monster and first elite show their two distinct bottles");

                set(RunManager.Instance, "State", tutorial);
                try
                {
                    await Until(() => marker.IsVisibleInTree() && Equals(Field(marker, "_drops"), scripted), "both tutorial bottle textures are rendered");
                    await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "drop-split.png")) == Error.Ok, "split identities screenshot");
                    foreach (var point in new[] { marker.GlobalPosition, marker.GlobalPosition + new Vector2(50, 0) })
                    {
                        Move(point);
                        await Until(() => Field(marker, "_tip") is Control tip &&
                            new[] { uiText.Format("operation.dropTip.normal", scripted.Monster!.Title.GetFormattedText()),
                                uiText.Format("operation.dropTip.elite", scripted.Elite!.Title.GetFormattedText()) }
                            .All(expected => Descendants(tip).OfType<Label>().Any(label => label.Text == expected)),
                            "either split bottle shows the two distinct rewards");
                        Move(new(4, viewport.Size.Y - 4));
                        await Frames();
                    }
                    novice.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable(), silent: true);
                    Check(CombatPotionDropForecast.Capture(tutorial, novice, null).Boss == null, "tutorial Boss override precedes statue");
                    tutorial.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Boss, RoomType.Boss, null);
                    var firstBoss = new CombatRoom(run.Act.BossEncounter.ToMutable(), tutorial);
                    tutorial.PushRoom(firstBoss);
                    Check(CombatPotionDropForecast.Capture(tutorial, novice, firstBoss).Boss == null &&
                        !new MegaCrit.Sts2.Core.Rewards.RewardsSet(novice).WithRewardsFromRoom(firstBoss).Rewards
                            .OfType<MegaCrit.Sts2.Core.Rewards.PotionReward>().Any(), "first tutorial Boss has no native potion");
                }
                finally { set(RunManager.Instance, "State", run); }

                foreach (int act in new[] { 0, 1, 2 })
                {
                    var runner = Player.CreateForNewRun<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(
                        MegaCrit.Sts2.Core.Unlocks.UnlockState.all, 1);
                    var blitz = RunState.CreateForTest([runner], gameMode: GameMode.Blitz, seed: "DROPGHOST");
                    blitz.CurrentActIndex = act;
                    if (act == 1) runner.AddRelicInternal(ModelDb.Relic<WingCharm>().ToMutable(), silent: true);
                    var strong = new CombatRoom(ModelDb.AllEncounters.First(e => e.RoomType == RoomType.Monster && !e.IsWeak)
                        .ToMutable(), blitz);
                    blitz.PushRoom(strong);
                    string beforeRoll = JsonSerializer.Serialize(runner.PlayerRng.ToSerializable());
                    var predicted = CombatPotionDropForecast.Capture(blitz, runner, strong);
                    Check(beforeRoll == JsonSerializer.Serialize(runner.PlayerRng.ToSerializable()), "Blitz preview preserves the reward stream");
                    var rewards = new MegaCrit.Sts2.Core.Rewards.RewardsSet(runner).WithRewardsFromRoom(strong);
                    foreach (var reward in rewards.Rewards) reward.Populate();
                    Check(predicted.Monster?.Id == rewards.Rewards.OfType<MegaCrit.Sts2.Core.Rewards.PotionReward>().Single().Potion!.Id &&
                        predicted.Elite == null, "Blitz act " + (act + 1) + " matches native card-then-potion population");
                }
                // Compare Boss results against the game's own reward construction and population.
                foreach (var mode in new[] { GameMode.Standard, GameMode.Blitz })
                foreach (int act in new[] { 0, 1, 2 })
                {
                    var runner = Player.CreateForNewRun<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(
                        MegaCrit.Sts2.Core.Unlocks.UnlockState.all, 1);
                    var bossRun = RunState.CreateForTest([runner], gameMode: mode, seed: "BOSS-DROP");
                    bossRun.CurrentActIndex = act;
                    foreach (var model in bossRun.RunModels) model.OnRunCreated(bossRun);
                    set(RunManager.Instance, "State", bossRun);
                    try
                    {
                        RunManager.Instance.GenerateRooms();
                        if (act == 1) runner.AddRelicInternal(ModelDb.Relic<WingCharm>().ToMutable(), silent: true);
                        if (act == 2) runner.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable(), silent: true);
                        runner.PlayerOdds.PotionReward.OverrideCurrentValue(1);
                        var pre = CombatPotionDropForecast.Capture(bossRun, runner, null);
                        var fight = new CombatRoom(bossRun.Act.BossEncounter.ToMutable(), bossRun);
                        bossRun.PushRoom(fight);
                        var inside = CombatPotionDropForecast.Capture(bossRun, runner, fight);
                        if (mode == GameMode.Standard && act == 0)
                        {
                            object phase = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(turnField.FieldType);
                            set(phase, "IsInProgress", true);
                            turnField.SetValue(CombatManager.Instance, phase);
                            try
                            {
                                await Until(() => Equals(Field(marker, "_roomType"), RoomType.Boss) && Equals(Field(marker, "_drops"), inside),
                                    "HUD switches to the current Boss");
                                Move(marker.GlobalPosition);
                                await Until(() => Field(marker, "_tip") is Control tip && Descendants(tip).OfType<Label>().Count() == 3 &&
                                    Descendants(tip).OfType<Label>().Any(l => l.Text == uiText.Format("operation.dropTip.boss", inside.Boss!.Title.GetFormattedText())),
                                    "only the Boss line is visible in a Boss fight");
                                await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                                Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "drop-tip-boss-fight.png")) == Error.Ok, "Boss HUD screenshot");
                                Move(new(4, viewport.Size.Y - 4));
                            }
                            finally { turnField.SetValue(CombatManager.Instance, originalTurn); }
                        }
                        var rewards = new MegaCrit.Sts2.Core.Rewards.RewardsSet(runner).WithRewardsFromRoom(fight);
                        foreach (var reward in rewards.Rewards) reward.Populate();
                        var actual = rewards.Rewards.OfType<MegaCrit.Sts2.Core.Rewards.PotionReward>().SingleOrDefault()?.Potion;
                        Check(pre.Boss?.Id == actual?.Id && inside.Boss?.Id == actual?.Id && (actual != null) == (act < 2) &&
                            inside.Monster == null && inside.Elite == null, "real Boss reward before and in combat: " + mode + " act " + (act + 1));
                    }
                    finally { set(RunManager.Instance, "State", run); }
                }
                await Hover(frond);
                void RightClickFrond()
                {
                    var point = Holder(frond).GetGlobalRect().GetCenter();
                    foreach (bool press in new[] { true, false })
                        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right,
                            Position = point, GlobalPosition = point, Pressed = press }, true);
                }
                RightClickFrond();
                await Until(() => Ghost(0) == null && ((int)Field(marker, "_reserved")! > 0) ==
                    (CombatPotionDropForecast.Capture(run, player, null) != default) && View() is { Visible: true },
                    "right-click hides only the Frond ghosts and keeps both the drop marker and full hover");
                Check(RolltheSpire2.Ui.Workspace.SearchWorkspace.ReadFeaturePreferences(OS.GetUserDataDir()).OperationPredictionModes
                    .Get("extra:frond-belt") == RolltheSpire2.Ui.Settings.OperationPredictionMode.Off,
                    "Frond visibility choice persisted to disk");
                RightClickFrond();
                await Until(() => Ghost(0)?.Texture == expectedBottles[0].Image, "right-click restores the native empty-slot ghosts");
                await Leave();
                var preferences = RolltheSpire2.Ui.Workspace.SearchWorkspace.Open(OS.GetUserDataDir());
                preferences.SetOperationPredictionMode("extra:brew-route", RolltheSpire2.Ui.Settings.OperationPredictionMode.Off);
                foreach (var bottle in expectedBottles)
                {
                    var held = bottle.ToMutable();
                    player.AddPotionInternal(held, silent: true);
                    AccessTools.Method(belt.GetType(), "Add").Invoke(belt, [held, true]);
                    testBottles.Add(held);
                }
                await Until(() => belt.Holders.All(h => h.GetNodeOrNull("Rt2FrondGhost") == null), "full belt removes ghosts");
                await Hover(frond);
                await Until(() => View() is { Modulate.A: > 0 } view && Field(view, "_preview") is OperationPreview preview &&
                    preview.Branches.Single().Sections.Single().Rows.Single().Models.Select(k => k.Entry)
                        .SequenceEqual(expectedBottles.Select(p => p.Id.Entry)), "full belt shows complete discard sequence on relic hover");
                foreach (int slot in new[] { 2, 3, 4 }) player.DiscardPotionInternal(testBottles[slot]);
                await Until(() => Ghost(2)?.Texture == expectedBottles[0].Image &&
                    Ghost(3)?.Texture == expectedBottles[1].Image && Ghost(4)?.Texture == expectedBottles[2].Image &&
                    View() is { Modulate.A: > 0 } view && Field(view, "_preview") is OperationPreview preview &&
                    preview.Branches.Single().Sections.Single().Rows is { Length: 2 } rows &&
                    rows[0].Models.Length == 3 && rows[1].Models.Length == expectedBottles.Length - 3,
                    "discard reassigns the empty slot and splits the hovered sequence without leaving");
                await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "held-frond.png")) == Error.Ok, "Frond HUD screenshot");
                nativeRng.NextFloat();
                var advanced = new Rng(nativeRng.ToSerializable());
                var next = PotionFactory.CreateRandomPotionOutOfCombat(player, advanced);
                await Until(() => Ghost(2)?.Texture == next.Image && View() is { Modulate.A: > 0 } view &&
                    Field(view, "_preview") is OperationPreview preview &&
                    preview.Branches.Single().Sections.Single().Rows[0].Models[0].Entry == next.Id.Entry,
                    "belt and hover follow changes to the personal noncombat RNG");
                var sozu = ModelDb.Relic<Sozu>().ToMutable();
                player.AddRelicInternal(sozu, silent: true);
                try
                {
                    await Until(() => Ghost(2) == null && View() is { Modulate.A: > 0 } view &&
                        Descendants(view).OfType<Label>().Any(l => l.Text == uiText.Get("operation.frond.blocked")),
                        "Sozu removes all refill promises and explains the blocked pickup");
                }
                finally { player.RemoveRelicInternal(sozu, silent: true); }
                nativeRng.LoadFromSerializable(originalRng);
                await Leave();
            }
            finally
            {
                foreach (var bottle in testBottles.Where(player.Potions.Contains)) player.DiscardPotionInternal(bottle);
                setCapacity.Invoke(player, [originalCapacity]);
            }

            RolltheSpire2.Ui.Workspace.SearchWorkspace.Open(OS.GetUserDataDir())
                .SetOperationPredictionMode("extra:brew-route", RolltheSpire2.Ui.Settings.OperationPredictionMode.Auto);
            var brews = new List<PotionModel>();
            void AddBrew()
            {
                var brew = ModelDb.GetById<PotionModel>(new("POTION", "ENTROPIC_BREW")).ToMutable();
                player.AddPotionInternal(brew, silent: true);
                AccessTools.Method(belt.GetType(), "Add").Invoke(belt, [brew, true]);
                brews.Add(brew);
            }
            try
            {
                setCapacity.Invoke(player, [3]);
                AddBrew();
                // Three empty slots with no initial Brew draw cannot continue. Holding
                // one Brew lets the Frond draw two, drink three, then use draw #5.
                var candidate = new Rng(originalRng);
                string[] oracle = [];
                for (int n = 0; n < 20000; n++)
                {
                    var clone = new Rng(candidate.ToSerializable());
                    oracle = Enumerable.Range(0, 8).Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(player, clone).Id.Entry).ToArray();
                    if (oracle.Count(p => p == "ENTROPIC_BREW") == 1 && oracle[4] == "ENTROPIC_BREW") break;
                    candidate.NextInt();
                }
                Check(oracle[4] == "ENTROPIC_BREW" && !oracle.Take(4).Contains("ENTROPIC_BREW"), "native Brew at the fifth draw");
                nativeRng.LoadFromSerializable(candidate.ToSerializable());
                string before = Signature();
                await Hover(frond);
                async Task Route(string name, int[] counts, int[] retained, int[] origins, string[] bottles)
                {
                    await Until(() => View() is { Visible: true, Modulate.A: > .99f } view &&
                        Field(view, "_preview") is OperationPreview preview && preview.Branches.Single().Sections is { } sections &&
                        sections.Select(s => s.Refill?.Bottles.Length ?? -1).SequenceEqual(counts) &&
                        sections.Select(s => s.Refill!.Retained).SequenceEqual(retained) &&
                        sections.Select(s => s.Refill!.Drink?.Round ?? -2).SequenceEqual(origins) &&
                        sections.SelectMany(s => s.Refill!.Bottles).Select(k => k.Entry).SequenceEqual(bottles),
                        name + " native hovered route uses the real ordered bottles on one cursor");
                    var view = View()!;
                    Check(view.VisibleRegions.Count == counts.Length &&
                        Descendants(view).OfType<HFlowContainer>().Count(c => c.Name == "Rt2RefillBottles") == counts.Length &&
                        Descendants(view).OfType<PanelContainer>().Count(c => c.Name.ToString().StartsWith("Rt2ContinuedBrew_")) ==
                            origins.Count(o => o >= 0) &&
                        !Descendants(view).OfType<Label>().Any(l => l.Text.StartsWith('+')),
                        name + " one icon row per visible panel, highlights only bottles actually drunk later, no slot labels");
                    var labels = Descendants(view).OfType<Label>().Select(label => label.Text).ToHashSet();
                    var steps = ((OperationPreview)Field(view, "_preview")!).Branches.Single().Sections;
                    var rows = Descendants(view).OfType<HFlowContainer>().Where(c => c.Name == "Rt2RefillBottles").ToArray();
                    for (int r = 0; r < rows.Length; r++)
                    {
                        var step = steps[r].Refill!;
                        var lines = rows[r].GetParent().GetChildren().OfType<HFlowContainer>().ToArray();
                        Check(lines.Select(line => line.GetChildCount()).SequenceEqual(step.Bottles.Chunk(16).Select(chunk => chunk.Length)),
                            name + " at most sixteen bottles per line");
                        foreach (var line in lines)
                        {
                            var cells = line.GetChildren().OfType<Control>().Select(cell => cell.GetGlobalRect()).ToArray();
                            Check(cells.All(rect => rect.Position.Y <= cells[0].GetCenter().Y && rect.End.Y >= cells[0].GetCenter().Y),
                                name + " available width fits each labelled bottle on its line");
                            for (Node? parent = line.GetParent(); parent != null; parent = parent.GetParent())
                                if (parent is Control { ClipContents: true } clip)
                                    Check(cells.All(rect => clip.GetGlobalRect().Grow(.5f).Encloses(rect)), name + " full bottles and captions are visible");
                        }
                        int free = (r == 0 ? player.PotionSlots.Count(p => p == null) : 0) + (origins[r] == -2 ? 0 : 1);
                        for (int b = 0; b < step.Bottles.Length; b++)
                        {
                            var pair = lines[b / 16].GetNodeOrNull<HBoxContainer>("Rt2BrewCost_" + b);
                            int extra = Math.Max(0, b + 1 - free);
                            string cost = extra == 0 ? uiText.Get("operation.brewRoute.noClear") : uiText.Format("operation.brewRoute.clear", extra);
                            Check(step.Bottles[b].Entry == "ENTROPIC_BREW" ? pair?.GetChildren().OfType<Label>().Single().Text == cost : pair == null,
                                name + " slot cost at row " + r + " bottle " + b);
                        }
                    }
                    var numbers = Descendants(view).OfType<Label>().Where(l => l.Name == "Rt2BrewNumber").ToArray();
                    Check(numbers.Length == 2 * origins.Count(o => o >= 0), name + " one matched pair per generated brew consumed");
                    for (int r = 0; r < steps.Length; r++)
                    {
                        if (steps[r].Refill!.Drink is not { Round: >= 0 } origin) continue;
                        var sourceBottle = rows[origin.Round].GetParent().GetChildren().OfType<HFlowContainer>()
                            .SelectMany(line => line.GetChildren().OfType<Control>()).ElementAt(origin.Bottle);
                        var childPanel = Descendants(view).Single(n => n.Name == "Rt2EntropicChild_" + (r + 1));
                        var header = Descendants(childPanel).OfType<HBoxContainer>().First();
                        string expected = (r + 1).ToString();
                        Check(Descendants(sourceBottle).OfType<Label>().Any(l => l.Name == "Rt2BrewNumber" && l.Text == expected) &&
                            Descendants(header).OfType<Label>().Any(l => l.Name == "Rt2BrewNumber" && l.Text == expected),
                            name + " source bottle and drinking panel share the step number");
                    }
                    Check(labels.Contains(uiText.Get("operation.brewRoute.premise")) &&
                        steps.Select((section, i) => section.Refill!.Drink switch
                        {
                            null => uiText.Get("operation.brewRoute.frond"),
                            _ when i == 0 => uiText.Get("operation.brewRoute.brew"),
                            { Round: -1 } => uiText.Format("operation.brewRoute.original", i + 1),
                            { } origin => uiText.Format("operation.brewRoute.fromRound", i + 1, origin.Round + 1)
                        }).All(labels.Contains), name + " each action names the source of the bottle to drink");
                    await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, name + ".png")) == Error.Ok, "refill preview screenshot");
                }
                await Route("frond-three-refills", [2,3,3], [1,0,0], [-2,-1,1], oracle);
                Check(Signature() == before, "Frond route preserves run and RNG");
                await Leave();
                AddBrew(); AddBrew();
                // With three held Brews and no Brew in the next nine results, a
                // three-slot belt rolls one, then two, then three bottles.
                for (int n = 0; n < 20000; n++)
                {
                    var clone = new Rng(candidate.ToSerializable());
                    oracle = Enumerable.Range(0, 9).Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(player, clone).Id.Entry).ToArray();
                    if (!oracle.Contains("ENTROPIC_BREW")) break;
                    candidate.NextInt();
                }
                Check(!oracle.Contains("ENTROPIC_BREW"), "three held Brews case has no generated Brew");
                nativeRng.LoadFromSerializable(candidate.ToSerializable());
                before = Signature();
                Move(belt.Holders[1].GetGlobalRect().GetCenter());
                await Route("three-held-brews", [1,2,3], [2,1,0], [-1,-1,-1], oracle[..6]);
                Check(Signature() == before, "held Brew route preserves run and RNG");
                await Leave();

                setCapacity.Invoke(player, [9]);
                for (int n = 0; n < 20000; n++)
                {
                    var clone = new Rng(candidate.ToSerializable());
                    oracle = Enumerable.Range(0, 45).Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(player, clone).Id.Entry).ToArray();
                    if (oracle[..6].Contains("ENTROPIC_BREW") && oracle.Chunk(9).Take(4).All(row => row.Contains("ENTROPIC_BREW"))) break;
                    candidate.NextInt();
                }
                nativeRng.LoadFromSerializable(candidate.ToSerializable());
                before = Signature();
                await Hover(frond);
                await Route("nine-slot-frond", [9,9,9,9,9], [0,0,0,0,0], [-2,0,1,2,3], oracle);
                Check(Signature() == before, "nine-slot Frond route preserves run and RNG");
                await Leave();
                Move(belt.Holders[1].GetGlobalRect().GetCenter());
                await Route("five-brew-refills", [9,9,9,9,9], [0,0,0,0,0], [-1,0,1,2,3], oracle);
                Check(Signature() == before, "five drinks leave the real belt and RNG unchanged");
                await Leave();

                // Recorded native 0.114 stream, seed 12281 after 971746 bottle draws.
                // Includes a triple and a double Brew in consecutive thirty-slot refills.
                setCapacity.Invoke(player, [30]);
                var wideCursor = new MegaCrit.Sts2.Core.Saves.SerializableRng {
                    state0 = 12309113799370862995UL, state1 = 8807274694532652676UL, state2 = 3108194778865587398UL,
                    state3 = 1699097600202995583UL, counter = 1943492 };
                var wideOracle = new Rng(wideCursor);
                oracle = Enumerable.Range(0, 150).Select(_ => PotionFactory.CreateRandomPotionOutOfCombat(player, wideOracle).Id.Entry).ToArray();
                nativeRng.LoadFromSerializable(wideCursor);
                before = Signature();
                await Hover(frond);
                await Route("thirty-slot-frond", [30,30,30,30,30], [0,0,0,0,0], [-2,0,1,2,3], oracle);
                await Leave();
                Move(belt.Holders[1].GetGlobalRect().GetCenter());
                await Route("thirty-slot-brew", [30,30,30,30,30], [0,0,0,0,0], [-1,0,1,2,3], oracle);
                await Leave();
                Check(Signature() == before, "wide-belt previews leave the run unchanged");
            }
            finally
            {
                foreach (var brew in brews) player.DiscardPotionInternal(brew);
                nativeRng.LoadFromSerializable(originalRng);
                setCapacity.Invoke(player, [originalCapacity]);
            }

            CardModel[] Upgradable() => player.Deck.Cards.Where(card => card.IsUpgradable).ToArray();
            CardModel FishingChoice() => new Rng(nativeRng.ToSerializable()).NextItem(Upgradable())!;
            CardModel[] ReturnOrder()
            {
                var remaining = tooth.SerializableCards.ToList();
                var first = new Rng(player.PlayerRng.Rewards.ToSerializable()).NextItem(remaining)!;
                remaining.Remove(first);
                return (remaining.Count == 1 ? new[] { first, remaining[0] } : [first]).Select(CardModel.FromSerializable).ToArray();
            }

            await Verify("war-hammer", hammer, OperationPreviewAction.UpgradeCard, ["HeldRelicEliteVictory"],
                [uiText.Get("operation.heldRelic.eliteVictory")], Upgradable().ToList().StableShuffle(new Rng(nativeRng.ToSerializable()))
                    .Take(hammer.DynamicVars.Cards.IntValue).ToArray(), compareIds: true);
            long rodId = PredictorLiveRunCapture.Id(rod);
            var rodSnapshot = PredictorLiveRunCapture.CaptureHeldRelic(run, detection.NormalizedVersion, rodId, null);
            var missingStream = rodSnapshot with { State = rodSnapshot.State with { Streams = [] } };
            var partialRod = HeldRelicOperationPreview.Build(PredictorLiveRunCapture.Key(rod), missingStream);
            var knownTiming = PredictorLiveRunCapture.FishingRodProgress(run, rodId);
            Check(knownTiming.Remaining == 2 && !partialRod.Faults.IsEmpty &&
                partialRod.Branches.Single().Sections.Single() is
                    { Label: "HeldRelicFishingWait:2", EmptyReason: "UiText:operation.heldRelic.targetUnavailable" },
                "an unreadable target stream retains the observed fishing count without claiming an empty deck");
            await Verify("fishing-rod-wait", rod, OperationPreviewAction.UpgradeCard, ["HeldRelicFishingWait:2"],
                [uiText.Format("operation.heldRelic.fishingWait", 2)], [FishingChoice()], compareIds: true);
            var previousView = View();
            var firstFishing = FishingChoice();
            for (int i = 0; i < 16 && ReferenceEquals(firstFishing, FishingChoice()); i++) nativeRng.NextInt();
            Check(!ReferenceEquals(firstFishing, FishingChoice()), "cloned cursor probe changes the fishing target while pointer stays put");
            await Until(() => !ReferenceEquals(View(), previousView), "changed native RNG replaces the still-hovered prediction");
            await Verify("fishing-rod-refresh", rod, OperationPreviewAction.UpgradeCard, ["HeldRelicFishingWait:2"],
                [uiText.Format("operation.heldRelic.fishingWait", 2)], [FishingChoice()], compareIds: true, focus: false);
            await Leave();
            nativeRng.LoadFromSerializable(originalRng);

            rod.CombatsSeen = 2;
            run.PushRoom(room);
            object turn = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(turnField.FieldType);
            set(turn, "IsInProgress", true);
            turnField.SetValue(CombatManager.Instance, turn);
            var combatOdds = player.PlayerOdds.PotionReward;
            float preCombatOdds = combatOdds.CurrentValue;
            try
            {
                combatOdds.OverrideCurrentValue(1);
                var combatMarker = belt.GetNode<CombatPotionDropIcon>("Rt2CombatPotionDrop");
                await Until(() => combatMarker.IsVisibleInTree() && Equals(Field(combatMarker, "_roomType"), RoomType.Monster),
                    "drop ghost reflects the current fight");
                Move(combatMarker.GlobalPosition);
                await Until(() => Field(combatMarker, "_tip") is Control tip && Descendants(tip).OfType<Label>()
                    .Any(l => l.Text == uiText.Get("operation.dropTip.current")) && Descendants(tip).OfType<Label>().Count() == 3,
                    "in-combat tooltip contains only this fight's result");
                Move(new(4, viewport.Size.Y - 4));
            }
            finally { combatOdds.OverrideCurrentValue(preCombatOdds); }
            await Verify("fishing-rod-this-victory", rod, OperationPreviewAction.UpgradeCard, ["HeldRelicThisVictory"],
                [uiText.Get("operation.heldRelic.thisVictory")], [FishingChoice()], compareIds: true);
            turnField.SetValue(CombatManager.Instance, originalTurn);
            await Until(() => View() == null, "combat settlement transition dismisses a still-hovered forecast");
            run.PopCurrentRoom();

            await Verify("paels-tooth-three", tooth, OperationPreviewAction.ReturnCard, ["HeldRelicNextReturn"],
                [uiText.Get("operation.heldRelic.nextReturn")], ReturnOrder(), compareIds: false);
            await Leave();
            storedCards.RemoveAt(2);
            RefreshToothCounter();
            await Verify("paels-tooth-two", tooth, OperationPreviewAction.ReturnCard, ["HeldRelicNextReturn", "HeldRelicLastReturn"],
                [uiText.Get("operation.heldRelic.nextReturn"), uiText.Get("operation.heldRelic.lastReturn")], ReturnOrder(), compareIds: false);
            await Leave();

            run.PushRoom(orobas);
            var dagger = ModelDb.GetById<CardModel>(new("CARD", "DINGY_DAGGER")).ToMutable();
            for (int i = 0; i < 8; i++) { dagger.UpgradeInternal(); dagger.FinalizeUpgradeInternal(); }
            var guilty = (Guilty)ModelDb.Card<Guilty>().ToMutable();
            guilty.CombatsSeen = 2;
            foreach (var card in player.Deck.Cards.ToArray()) player.Deck.RemoveInternal(card, silent: true);
            foreach (var card in new[] { dagger, guilty })
            {
                run.AddCard(card, player); player.Deck.AddInternal(card, silent: true); addedCards.Add(card);
            }
            set(global, nameof(NGlobalUi.CapstoneContainer), capstone);
            set(capstone, nameof(NCapstoneContainer.CurrentCapstoneScreen), deckScreen);
            await Verify("fishing-rod-orobas-dagger", rod, OperationPreviewAction.UpgradeCard, ["HeldRelicFishingWait:1"],
                [uiText.Format("operation.heldRelic.fishingWait", 1)], [FishingChoice()], compareIds: true);
            var daggerPreview = ((OperationPreview)Field(View()!, "_preview")!).Branches.Single().Sections.Single().Rows.Single().Cards.Single();
            var nativeUpgrade = CardModel.FromSerializable(dagger.ToSerializable());
            nativeUpgrade.UpgradeInternal(); nativeUpgrade.FinalizeUpgradeInternal();
            Check(daggerPreview.PermanentCostOverride == null && OperationNativeCardDisplay.CardName(daggerPreview) == nativeUpgrade.Title,
                "high-level dagger retains canonical cost and the game's upgraded title");
            await Leave();
            set(capstone, nameof(NCapstoneContainer.CurrentCapstoneScreen), null);
            set(global, nameof(NGlobalUi.CapstoneContainer), originalCapstone);
            player.Deck.RemoveInternal(dagger, silent: true);
            await Hover(rod);
            await Until(() => View() is { Visible: true, Modulate.A: > .99f }, "fishing rod with no eligible card still publishes a panel");
            var noTarget = (OperationPreview)Field(View()!, "_preview")!;
            Check(noTarget.Branches.Single().Sections.Single().EmptyReason == "HeldRelicNoUpgradeTarget" &&
                Descendants(View()!).OfType<Label>().Any(label => label.Text == uiText.Get("operation.heldRelic.noUpgradeTarget")),
                "empty fishing pool shows its actual reason");
            await Leave();

            var guiltySnapshot = PredictorLiveRunCapture.Card(guilty,
                new PredictorCatalog([], []) { CardDefinitions = [CrystalSphereCatalogCapture.CaptureCardDefinition(
                    ModelDb.Card<Guilty>(), PredictorSeedCapture.CaptureLevels)] });
            string beforeCardFaces = Signature();
            var previewFaces = new HBoxContainer { Position = new(830, 180), MouseFilter = Control.MouseFilterEnum.Ignore };
            hoverRoot.AddChild(previewFaces);
            try
            {
                foreach (var snapshot in new[] { daggerPreview, guiltySnapshot })
                    previewFaces.AddChild(OperationNativeCardDisplay.Create(snapshot, .72f));
                await Frames();
                var cards = Descendants(previewFaces).OfType<NCard>().ToArray();
                Check(cards.Length == 2 && cards.All(card => card.IsVisibleInTree() && card.Model!.Portrait != null) &&
                    cards[0].GetNode<MegaLabel>("%TitleLabel").Text == nativeUpgrade.Title &&
                    cards[0].Model!.DynamicVars.Damage.BaseValue == nativeUpgrade.DynamicVars.Damage.BaseValue &&
                    cards[1].Model is Guilty { CombatsSeen: 2 } curse && curse.DynamicVars["Combats"].IntValue == 3,
                    "native dagger and Guilty faces show the upgraded art/title and recorded card values");
                await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "operation-dagger-and-guilty-zh.png")) == Error.Ok,
                    "native card faces screenshot saved");
                Check(beforeCardFaces == Signature(), "card faces never modify their source cards or RNG");
            }
            finally { previewFaces.Free(); }
            passed = true;
        }
        catch (Exception error) { failure = error.ToString(); throw; }
        finally
        {
            inventory.Free();
            set(global, nameof(NGlobalUi.RelicInventory), originalInventory);
            foreach (var relic in added.Where(player.Relics.Contains)) player.RemoveRelicInternal(relic, silent: true);
            if (ReferenceEquals(run.CurrentRoom, room) || ReferenceEquals(run.CurrentRoom, orobas)) run.PopCurrentRoom();
            set(global, nameof(NGlobalUi.CapstoneContainer), originalCapstone);
            deckScreen.Free(); capstone.Free();
            foreach (var card in addedCards)
            {
                if (player.Deck.Cards.Contains(card)) player.Deck.RemoveInternal(card, silent: true);
                run.RemoveCard(card);
            }
            if (addedCards.Count > 0)
                foreach (var card in originalDeck) player.Deck.AddInternal(card, silent: true);
            turnField.SetValue(CombatManager.Instance, originalTurn);
            nativeRng.LoadFromSerializable(originalRng);
            runtimeProperty.SetValue(null, originalRuntime);
            bool restored = initial == Signature() && ReferenceEquals(run.CurrentRoom, originalRoom);
            checks++;
            File.WriteAllText(receipt, JsonSerializer.Serialize(new { passed = passed && restored, failure, restored, checks,
                version = detection.NormalizedVersion, cases, controlledCombatPhase = true, nativeCombatHooksExecuted = false,
                ownerRuntimeAcceptance = false }, new JsonSerializerOptions { WriteIndented = true }));
            if (!restored) throw new InvalidOperationException("HeldRelicHoverUi: fixture did not restore original native state and RNG");
        }
        GD.Print($"HELD_RELIC_HOVER_UI_PASS checks={checks};cases={cases.Count};nativeFocus=true;cloneOracle=true");
    }
}
