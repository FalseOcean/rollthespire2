using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.InRunOperations;
using RolltheSpire2.Ui.Settings;

internal static class NextRoomVictoryChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private sealed class ForeignPotion(Player player) : PotionReward(player)
    {
        public override bool IsPopulated => throw new InvalidOperationException("Called an external reward");
        public override void Populate() => throw new InvalidOperationException("Populated an external reward");
    }

    private sealed class ForeignOpenEvent : EventModel
    {
        protected override IReadOnlyList<EventOption> GenerateInitialOptions() => [];
    }

    private sealed class ForeignGateEvent : EventModel
    {
        public override bool IsAllowed(IRunState runState) => throw new InvalidOperationException("Called a foreign gate");
        protected override IReadOnlyList<EventOption> GenerateInitialOptions() => [];
    }

    internal static int Run()
    {
        string version = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("NextRoomVictory", "").Detection.NormalizedVersion;
        var manager = RunManager.Instance;
        var combat = CombatManager.Instance;
        var state = typeof(RunManager).GetProperty("State", Members)!;
        var ascension = typeof(RunManager).GetProperty("AscensionManager", Members)!;
        var turn = typeof(CombatManager).GetField("_turnState", Members);
        var legacy = typeof(CombatManager).GetField("_state", Members);
        var oldState = state.GetValue(manager);
        var service = typeof(RunManager).GetProperty("NetService", Members)!;
        var oldService = service.GetValue(manager);
        var network = new NetSingleplayerGameService();
        var oldAscension = ascension.GetValue(manager);
        var oldTurn = (turn ?? legacy!).GetValue(combat);
        bool oldProgress = combat.IsInProgress, oldTest = TestMode.IsOn;
        var oldLocal = LocalContext.NetId;
        int checks = 0;
        string label = "";
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("NextRoomVictory " + label + " " + message);
        }

        using var belt = new VictoryPotionBelt(Check);
        bool firstParty = true;
        static string Bottle(RewardsSet set) =>
            set.Rewards.OfType<PotionReward>().FirstOrDefault()?.Potion?.Id.Entry ?? "-";
        static void Offer(RewardsSet set) =>
            typeof(PredictorOperationCapture).GetMethod("BeforeRewardsSet", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [set]);

        void Fight(CombatRoom? room)
        {
            if (turn != null)
            {
                var active = room == null ? null : Activator.CreateInstance(turn.FieldType, room.CombatState);
                if (active != null) turn.FieldType.GetProperty("IsInProgress", Members)!.SetValue(active, true);
                turn.SetValue(combat, active);
            }
            else
            {
                legacy!.SetValue(combat, room?.CombatState);
                typeof(CombatManager).GetProperty("IsInProgress", Members)!.SetValue(combat, room != null);
            }
        }

        void Compare(RoomType kind, RoomType following, int act = 1, int level = 0, bool party = false,
            bool extra = false, bool escape = false, bool reroll = false, bool tutorial = false, bool lamp = false,
            GameMode mode = GameMode.Standard, bool storedCard = false, string seed = "000000000111",
            bool chest = false, bool silver = false, bool ticket = false, bool vintage = false, bool late = false)
        {
            label = $"{mode} {act}/A{level} {kind}>{following} party={party} extra={extra} escape={escape} reroll={reroll} tutorial={tutorial} tooth={storedCard}";
            bool blitz = mode.ToString() == "Blitz";
            var me = tutorial ? Player.CreateForNewRun<Ironclad>(UnlockState.none, 1) :
                Player.CreateForNewRun<Silent>(UnlockState.all, 2);
            var run = NativeGameFixture.CreateRun(party ? [Player.CreateForNewRun<Ironclad>(UnlockState.all, 1), me] : [me],
                seed, mode, level);
            LocalContext.NetId = me.NetId;
            state.SetValue(manager, run);
            ascension.SetValue(manager, blitz ? Activator.CreateInstance(typeof(AscensionManager), mode, level) :
                NativeGameFixture.StandardAscension(level));
            if (typeof(RunState).GetProperty("RunModels")?.GetValue(run) is IEnumerable<object> models)
                foreach (object model in models) model.GetType().GetMethod("OnRunCreated")!.Invoke(model, [run]);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            foreach (var seat in run.Players) seat.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            manager.GenerateRooms();
            run.CurrentActIndex = act - 1;
            if (late) while (run.TotalFloor < 36) run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
            if (vintage) run.AddModifierDebug(ModelDb.Modifier<Vintage>().ToMutable());
            if (ticket)
            {
                var wongo = (WongosMysteryTicket)ModelDb.Relic<WongosMysteryTicket>().ToMutable();
                wongo.CombatsFinished = 4;
                run.Players[0].AddRelicInternal(wongo, silent: true);
            }
            if (silver) me.AddRelicInternal(ModelDb.Relic<SilverCrucible>().ToMutable(), silent: true);
            if (kind == RoomType.Boss && !blitz) me.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable(), silent: true);
            if (!tutorial) me.Deck.AddInternal(run.CreateCard<TheHunt>(me), silent: true);
            if (reroll) me.AddRelicInternal(ModelDb.Relic<Driftwood>().ToMutable(), silent: true);
            if (extra) me.AddRelicInternal(kind == RoomType.Elite ? blitz ? ModelDb.Relic<WhiteStar>().ToMutable() :
                ModelDb.Relic<BlackStar>().ToMutable() :
                ModelDb.Relic<PrayerWheel>().ToMutable(), silent: true);
            var light = (LavaLamp)ModelDb.Relic<LavaLamp>().ToMutable();
            if (lamp) me.AddRelicInternal(light, silent: true);
            var tooth = (PaelsTooth)ModelDb.Relic<PaelsTooth>().ToMutable();
            if (storedCard)
            {
                me.AddRelicInternal(tooth, silent: true);
                tooth.DebugAddCard(run.CreateCard<Backflip>(me).ToSerializable());
                me.AddRelicInternal(ModelDb.Relic<WhiteBeastStatue>().ToMutable(), silent: true);
            }
            var forecast = new NextRoomForecast(run, me, version);
            bool Refresh() => forecast.Refresh(ex => throw ex);
            void ChestReady()
            {
                Check(SpinWait.SpinUntil(() => !forecast.TreasureComputing || forecast.TreasureReady, 10000),
                    "treasure worker did not finish");
                Refresh();
            }
            string Badge() => string.Join("/", forecast.Treasure.Select(k => k.Entry));
            string QueueSignature() => string.Join("|", new[] { false, true }.SelectMany(shared =>
                new[] { "Common", "Uncommon", "Rare", "Shop" }.Select(rarity =>
                    string.Join(",", forecast.RelicQueue(shared, rarity)!.Select(k => k.Entry)))));
            CombatRoom Enter(RoomType type, bool gremlins = false)
            {
                var encounter = gremlins ? ModelDb.Encounter<GremlinMercNormal>() : run.Act.PullNextEncounter(type);
                var battle = new CombatRoom(encounter.ToMutable(), run);
                var node = type switch { RoomType.Elite => MapPointType.Elite, RoomType.Boss => MapPointType.Boss, _ => MapPointType.Monster };
                run.AppendToMapPointHistory(node, type, encounter.Id);
                run.Act.MarkRoomVisited(type);
                run.PushRoom(battle);
                return battle;
            }
            Refresh();
            foreach (bool shared in new[] { false, true })
            foreach (var rarity in new[] { RelicRarity.Common, RelicRarity.Uncommon, RelicRarity.Rare, RelicRarity.Shop })
            {
                if (rarity == RelicRarity.Shop && (shared || blitz)) continue;
                var copy = RelicGrabBag.FromSerializable((shared ? run.SharedRelicGrabBag : me.RelicGrabBag).ToSerializable());
                var expectedQueue = Enumerable.Range(0, 3).Select(_ => rarity == RelicRarity.Shop
                    ? copy.PullFromBack(rarity, r => r.IsAllowedInShops, run) : copy.PullFromFront(rarity, run))
                    .TakeWhile(r => r?.Rarity == rarity).Select(r => r!.Id.Entry);
                Check(forecast.RelicQueue(shared, rarity.ToString())!.Select(k => k.Entry).SequenceEqual(expectedQueue),
                    $"queue before opening shared={shared} {rarity}");
            }
            string initialRelics = Badge();
            int? initialGold = forecast.TreasureGold;
            string? earlyBoss = null;
            if (kind == RoomType.Boss)
            {
                Check(forecast.HasBoss == (!blitz && act < 3), "boss reward availability");
                var beforeBoss = NativeState(run);
                if (forecast.HasBoss)
                {
                    earlyBoss = Signature(forecast.Details().Boss.Result);
                }
                Check(beforeBoss == NativeState(run), "pre-boss preview changed live state");
            }
            var room = Enter(kind, escape);
            if (chest) foreach (var seat in run.Players) room.CombatState.AddPlayer(seat);
            Fight(room);
            if (kind == RoomType.Boss)
            {
                Refresh();
                string? activeBoss = earlyBoss == null ? null : Signature(forecast.Details().Current!.Result.Rewards);
                string boss = belt.Read(kind, kind);
                Fight(null);
                room.MarkPreFinished();
                belt.ExpectHidden();
                var rewards = RewardsCmd.GenerateForRoomEnd(me, room).GetAwaiter().GetResult();
                if (earlyBoss != null)
                {
                    Check(earlyBoss == NativeRewards(rewards) && activeBoss == earlyBoss,
                        $"boss before={earlyBoss} active={activeBoss} native={NativeRewards(rewards)}");
                    Console.WriteLine($"BOSS_REWARDS act={act} party={party} {earlyBoss}");
                }
                Check(boss == Bottle(rewards) && (boss == "-") == (act == 3), $"Boss potion {boss} vs {Bottle(rewards)}");
                Offer(rewards);
                if (!party) belt.CheckSettings();
                string nextBoss = belt.Read(null, kind);
                Console.WriteLine($"BELT_BOSS mode={mode} act={act} active={boss} pending=hidden after={nextBoss}");
                run.PopCurrentRoom();
                if (earlyBoss != null)
                    for (int future = forecast.NextAct; future <= forecast.LastAct; future++)
                    {
                        var menuState = NativeState(run);
                        var predicted = forecast.Gifts(future).Select(k => k.Entry).ToArray();
                        Check(menuState == NativeState(run), "ancient preview changed live state");
                        var native = forecast.Ancient(future).ToMutable();
                        // Darv filters four pools by the act in which the event actually opens.
                        run.CurrentActIndex = future - 1;
                        native.BeginEvent(me, null, false).GetAwaiter().GetResult();
                        run.CurrentActIndex = act - 1;
                        var actualGifts = native.CurrentOptions.Select(o => o.Relic?.Id.Entry).ToArray();
                        Check(predicted.Length > 0 && predicted.SequenceEqual(actualGifts),
                            $"act {future} {native.Id} {string.Join(",", predicted)} vs {string.Join(",", actualGifts)}");
                        Console.WriteLine($"ANCIENT_MENU act={future} seat={run.GetPlayerSlotIndex(me)} {native.Id} {string.Join(",", predicted)}");
                    }
                return;
            }
            if (party && !chest) room.AddExtraReward(run.Players[0], new GoldReward(999, run.Players[0]));
            string originalState = NativeState(run);
            Check(Refresh() && forecast.Combat.Room == room, "active room");
            var original = forecast.Details().Current!.GetAwaiter().GetResult();
            ChestReady();
            Check(originalState == NativeState(run), "first capture changed live state");
            Check(original.Rewards.Count(r => r.Kind == PredictorRewardKind.Card) == (vintage ? 0 : extra && (kind == RoomType.Monster || blitz) ? 2 : 1),
                "holding The Hunt must not create a reward");
            if (party && chest)
            {
                string known = Badge();
                int? own = forecast.TreasureGold;
                var remote = run.Players[0];
                if (ticket)
                {
                    var wongo = remote.Relics.OfType<WongosMysteryTicket>().Single();
                    wongo.CombatsFinished = 3;
                    Check(Refresh() && Badge() == initialRelics, "ticket too early");
                    wongo.CombatsFinished++;
                    Check(Refresh(), "remote ticket due");
                    ChestReady();
                    Check(Badge() == known, "refresh without reopening");
                }
                var cursor = remote.PlayerRng.Rewards.ToSerializable();
                remote.PlayerRng.Rewards.NextInt(7);
                Check(Refresh(), "remote reward draw invalidates the pending badge");
                remote.PlayerRng.Rewards.LoadFromSerializable(cursor);
                Check(Refresh(), "restored cursor invalidates even a completed job");
                room.AddExtraReward(remote, new ForeignPotion(remote));
                Check(Refresh(), "unknown on another seat");
                forecast.Details().Current!.GetAwaiter().GetResult();
                ChestReady();
                Check(!forecast.TreasureKnown && Badge() == "" && forecast.TreasureGold == own,
                    "a missing party continuation must hide only shared candidates");
                Check(forecast.RelicQueue(false, "Common") != null && forecast.RelicQueue(true, "Common") == null,
                    "uncertain remote reward preserves the personal queue");
                CheckChestPanel(forecast, Check);
                room.ExtraRewards[remote].RemoveAt(room.ExtraRewards[remote].Count - 1);
                Check(Refresh(), "removed unknown on another seat");
                ChestReady();
                Check(Badge() == known && forecast.TreasureKnown, "shared badge restored without a new hover");
            }
            if (lamp)
            {
                Check(original.Rewards.SelectMany(r => r.Cards).All(c => c.UpgradeLevel > 0), "Lava Lamp upgrades before damage");
                light.TookDamageThisCombat = true;
                Check(Refresh() && forecast.Details().Current!.Result.Rewards.SelectMany(r => r.Cards).Any(c => c.UpgradeLevel == 0),
                    "lamp damage invalidates stationary hover");
            }
            if (extra)
            {
                var factory = typeof(CardReward).Assembly.GetType("MegaCrit.Sts2.Core.Models.Blitz.BlitzRunModel")?
                    .GetMethod("GetCardRewardOptions", [typeof(Player), typeof(RoomType)]);
                var options = blitz && factory != null ? (CardCreationOptions)factory.Invoke(null, [me, kind])! :
                    CardCreationOptions.ForRoom(me, kind);
                room.AddExtraReward(me, NativeGameFixture.Reward<CardReward>(options, 3, me));
                Check(Refresh(), "fatal added an original");
                if (!blitz)
                {
                    ModelDb.Power<RoyaltiesPower>().ToMutable().ApplyInternal(me.Creature, 60, true);
                    ModelDb.Power<ForbiddenGrimoirePower>().ToMutable().ApplyInternal(me.Creature, 2, true);
                    Check(Refresh(), "victory powers changed");
                }
            }
            if (escape)
            {
                var merc = room.CombatState.CreateCreature(ModelDb.Monster<GremlinMerc>().ToMutable(), CombatSide.Enemy, "merc");
                room.CombatState.AddCreature(merc);
                var theft = ModelDb.Power<ThieveryPower>().ToMutable();
                var surprise = ModelDb.Power<SurprisePower>().ToMutable();
                surprise.ApplyInternal(merc, 1, true);
                theft.Target = me.Creature;
                theft.ApplyInternal(merc, 12, true);
                theft.DynamicVars.Gold.BaseValue = 23;
                Check(Refresh() && forecast.Details().Current!.Result.Rewards.Single(r => r.WasGoldStolenBack).GoldAmount == 23,
                    "the mercenary transfers the accumulated balance, not the per-attack amount");
                room.CombatState.RemoveCreature(merc);
                var enemy = room.CombatState.CreateCreature(ModelDb.Monster<FatGremlin>().ToMutable(), CombatSide.Enemy, "fat");
                room.CombatState.AddCreature(enemy);
                var heist = ModelDb.Power<HeistPower>().ToMutable();
                heist.Target = me.Creature;
                heist.ApplyInternal(enemy, 23, true);
                Check(Refresh() && forecast.Details().Current!.Result.Rewards.Any(r => r.WasGoldStolenBack && r.GoldAmount == 23),
                    "return if thief dies");
                ((GremlinMercNormal)room.Encounter).MarkGoldStolen();
                room.CombatState.CreatureEscaped(enemy);
                Check(Refresh(), "escape changed");
                room.OnCombatEnded();
                Check(room.GoldProportion == 0, "fixture lost all base gold");
            }
            if (lamp)
            {
                // Artificial unknown mod extra. The ordinary prefix and an
                // independent fixed reward remain knowable, but not the cursor.
                room.AddExtraReward(me, new ForeignPotion(me));
                room.AddExtraReward(me, new GoldReward(77, me));
                var returned = run.CreateCard<Backflip>(me);
                DetachedCardUpgrade.Apply(returned);
                room.AddExtraReward(me, new SpecialCardReward(returned, me));
                Check(Refresh(), "added an unmodelled extra");
                var partial = forecast.Details();
                var known = partial.Current!.Result;
                Check(known.Rewards.Any(r => r.GoldAmount == 77) && known.Rewards.Any(r => r.Kind == PredictorRewardKind.Card),
                    "a later unknown does not hide the default cards or fixed gold");
                Check(known.Rewards.Any(r => r.PreserveCardInstance && r.Cards.Single().UpgradeLevel == 1),
                    "returned card retains its existing upgrade");
                Check(known.After == null && partial.Elite.Result.IsEmpty && partial.Monster.Result.IsEmpty &&
                    forecast.Potion(false, false) == null && forecast.EliteRelic == null,
                    "do not reuse the current drop as a future drop");
                room.ExtraRewards[me].Clear();
                Check(Refresh(), "removed test extras");
            }

            string before = NativeState(run);
            var tables = forecast.Details();
            var current = tables.Current!.GetAwaiter().GetResult();
            var monster = Signature(tables.Monster.GetAwaiter().GetResult());
            var elite = Signature(tables.Elite.GetAwaiter().GetResult());
            ChestReady();
            string predictedRelics = Badge();
            string predictedQueues = QueueSignature();
            Check(forecast.EliteRelic == tables.Elite.Result.FirstOrDefault(r => r.Kind == PredictorRewardKind.Relic)?.Key,
                "badge follows next elite, even if the current fight is elite or there are two relics");
            int? predictedGold = forecast.TreasureGold;
            Check(forecast.TreasureKnown && forecast.Treasure.Count == (silver ? 0 : run.Players.Count * (blitz ? 2 : 1)) &&
                (predictedGold == null) == (blitz || silver), $"chest {predictedGold}/{predictedRelics}");
            if (chest) CheckChestPanel(forecast, Check);
            if (late) Check(run.TotalFloor == 37 && ModelDb.Relic<Planisphere>().IsAllowed(run) &&
                !predictedRelics.Contains("PLANISPHERE"), "floor 38 chest excludes a currently eligible relic");
            Check(!Refresh() && ReferenceEquals(tables, forecast.Details()), "stable hover");
            if (lamp || party) CheckPanel(forecast, kind, Check);
            if (party && firstParty)
            {
                Check(!InRunFeaturePreferences.OperationPredictionEnabled, "solo opt-in did not enable multiplayer");
                belt.ExpectHidden();
                belt.CheckPartyFair();
                belt.EnableParty();
                firstParty = false;
            }
            Check(InRunFeaturePreferences.OperationPredictionEnabled, "use the active run's preference");
            string thisBottle = belt.Read(kind, kind);
            Check(before == NativeState(run), "hover changed live state");
            Fight(null);
            Check(Refresh() && forecast.Combat.Waiting && forecast.Details().Monster.Result.IsEmpty, "animation gap");
            Check(forecast.TreasureGold == null && forecast.Treasure.Count == 0 && !forecast.TreasureKnown, "no obsolete badge while settling");
            Check(forecast.EliteRelic == null && forecast.RelicQueue(false, "Rare") == null &&
                forecast.RelicQueue(true, "Rare") == null, "do not leak pre-victory queue or elite reward");
            if (chest) CheckChestPanel(forecast, Check);
            if (ticket) run.Players[0].Relics.OfType<WongosMysteryTicket>().Single().AfterCombatEnd(room).GetAwaiter().GetResult();
            if (storedCard) tooth.AfterCombatEnd(room).GetAwaiter().GetResult();
            foreach (var power in me.Creature.Powers.ToArray())
            {
                power.AfterCombatEnd(room).GetAwaiter().GetResult();
                power.RemoveInternal();
            }
            room.MarkPreFinished();
            Refresh();
            Check(forecast.Combat.Waiting, "pre-finished is not generated");
            belt.ExpectHidden();
            RewardsSet Generate(CombatRoom battle)
            {
                var order = chest ? battle.CombatState.Players : run.Players;
                var sets = order.Select(p => RewardsCmd.GenerateForRoomEnd(p, battle).GetAwaiter().GetResult()).ToArray();
                if (chest && party)
                {
                    string previous = initialRelics.Split('/')[0];
                    Console.WriteLine("CHEST_PARTY " + seed + " " + string.Join(" | ", sets.Select(NativeRewards)));
                    if (version == "0.115.0" && !blitz && !late)
                        Check(sets[0].Rewards.OfType<RelicReward>().Any(r => r.Relic!.Id.Entry == previous) &&
                            sets[1].Rewards.OfType<RelicReward>().All(r => r.Relic!.Id.Entry != previous) &&
                            predictedRelics.Split('/')[0] != previous, "teammate alone removes the old badge");
                }
                foreach (var set in sets) Hook.BeforeCombatRewardOffered(set, run, battle).GetAwaiter().GetResult();
                return sets.Single(s => s.Player == me);
            }
            var actual = Generate(room);
            Check(thisBottle == Bottle(actual), $"active bottle {thisBottle} vs {Bottle(actual)}");
            belt.ExpectHidden();
            string originalOffer = NativeRewards(actual);
            if (storedCard) Check(tooth.SerializableCards.Count == 0 && actual.Rewards.Any(r => r is PotionReward),
                "tooth returned before White Beast's forced potion");
            Check(Signature(current.Rewards) == NativeRewards(actual), $"current {Signature(current.Rewards)} vs {NativeRewards(actual)}");
            var p = current.After!.Streams.Single(s => s.Stream == PredictorStream.Rewards);
            var n = me.PlayerRng.Rewards.ToSerializable();
            Check((p.S0, p.S1, p.S2, p.S3, p.Calls) == (n.state0, n.state1, n.state2, n.state3, n.counter) &&
                current.After.Odds.CardRarityOffset == me.PlayerOdds.CardRarity.CurrentValue &&
                current.After.Odds.PotionDropChance == me.PlayerOdds.PotionReward.CurrentValue, "post-offer RNG and odds");
            Offer(actual);
            string nextBottle = belt.Read(null, following);
            if (party && extra && version == "0.115.0")
                Check(thisBottle != nextBottle && thisBottle != "-" && nextBottle != "-", "two different elite drops");
            Console.WriteLine($"BELT_SAMPLE {seed} {kind}>{following} active={thisBottle} pending=hidden after={nextBottle}");
            Check(Refresh() && forecast.Combat == default && forecast.Details().Current == null, "discard preview once offered");
            Check(QueueSignature() == predictedQueues, "post-victory personal and shared queues match actual native rewards");
            Check(Badge() == predictedRelics && forecast.TreasureGold == predictedGold,
                $"combat chest {predictedGold}/{predictedRelics} vs post-offer {forecast.TreasureGold}/{Badge()}");
            if (chest) CheckChestPanel(forecast, Check);
            Check(monster == Signature(forecast.Details().Monster.Result) && elite == Signature(forecast.Details().Elite.Result),
                "both next branches must start after the current offer");
            string next = following == RoomType.Monster ? monster : elite;
            if (reroll)
            {
                actual.Rewards.OfType<CardReward>().First().Reroll();
                Check(Refresh(), "reroll refresh");
                string afterBottle = belt.Read(null, following);
                Console.WriteLine($"BELT_REROLL {seed} before={nextBottle} after={afterBottle}");
                nextBottle = afterBottle;
                string after = Signature((following == RoomType.Monster ? forecast.Details().Monster : forecast.Details().Elite).Result);
                Check(next != after, "reroll changes future");
                if (chest)
                {
                    if (version == "0.115.0") Check(forecast.TreasureGold != predictedGold, $"reroll repeated {predictedGold}");
                    CheckChestPanel(forecast, Check);
                }
                next = after;
            }
            run.PopCurrentRoom();
            Check(belt.Read(null, following) == nextBottle, "leaving combat changed bottle");
            if (chest)
            {
                int? finalGold = forecast.TreasureGold;
                foreach (var seat in run.Players) room.CombatState.RemoveCreature(seat.Creature);
                var treasure = new TreasureRoom(run.CurrentActIndex);
                run.AppendToMapPointHistory(MapPointType.Treasure, RoomType.Treasure, null);
                run.PushRoom(treasure);
                Hook.AfterRoomEntered(run, treasure).GetAwaiter().GetResult();
                // The first argument changed from IPlayerCollection to IRunState in 0.113.
                var sync = (TreasureRoomRelicSynchronizer)typeof(TreasureRoomRelicSynchronizer).GetConstructors().Single()
                    .Invoke([run, me.NetId, null, run.SharedRelicGrabBag, run.Rng.TreasureRoomRelics]);
                sync.BeginRelicPicking();
                string found = string.Join("/", sync.CurrentRelics?.Select(r => r.Id.Entry) ?? []);
                using var oneOff = new OneOffSynchronizer(new RunLocationTargetedMessageBuffer(network), network, run, me.NetId);
                int gold = oneOff.DoLocalTreasureRoomRewards().GetAwaiter().GetResult();
                Check(found == predictedRelics && gold == (finalGold ?? 0), $"opened {gold}/{found} vs {finalGold}/{predictedRelics}");
                Console.WriteLine($"CHEST_SAMPLE {seed} {label} silver={silver} ticket={ticket} vintage={vintage} before={initialGold}/{initialRelics} predicted={predictedGold}/{predictedRelics} opened={gold}/{found}");
                run.PopCurrentRoom();
                return;
            }
            light.TookDamageThisCombat = false;
            var nextRoom = Enter(following);
            Fight(nextRoom);
            Check(belt.Read(following, following) == nextBottle, "new fight reused the previous phase");
            Fight(null);
            var nextSet = Generate(nextRoom);
            Check(nextBottle == Bottle(nextSet), $"next bottle {nextBottle} vs {Bottle(nextSet)}");
            var expected = NativeRewards(nextSet);
            Check(next == expected, $"next {next} vs {expected}");
            Console.WriteLine($"NEXT_ROOM_SAMPLE {label} current={originalOffer} next={next} calls={n.counter}");
            run.PopCurrentRoom();
            Check(Refresh() && forecast.Combat == default && forecast.Details().Current == null, "room exit cleared the fight");
            if (lamp)
            {
                // The game has generated its normal rooms. Replace two entries
                // in place, without changing any cursor, odds or player facts.
                ModelDb.Inject(typeof(ForeignOpenEvent));
                ModelDb.Inject(typeof(ForeignGateEvent));
                try
                {
                    var odds = run.Odds.UnknownMapPoint;
                    odds.MonsterOdds = odds.EliteOdds = odds.TreasureOdds = odds.ShopOdds = -100;
                    Refresh();
                    var rooms = PredictorOperationCapture.Read<RoomSet>(run.Act, "_rooms");
                    rooms.events[0] = ModelDb.Event<ForeignOpenEvent>();
                    rooms.events[1] = ModelDb.Event<ForeignGateEvent>();
                    rooms.events[2] = ModelDb.Event<MegaCrit.Sts2.Core.Models.Events.Wellspring>();
                    Check(Refresh(), "in-place event replacement without a cursor change");
                    var rows = forecast.UnknownRooms;
                    Check(rows.Count == 5 && rows[0].Step.Content?.Entry == rooms.events[0].Id.Entry &&
                        !rows[0].Step.AssumesEligibility && rows[1].Step.AssumesEligibility &&
                        rows[2].Step.AssumesEligibility && rows[2].Item is { IsValid: true },
                        "foreign default, opaque gate and following native offer: " + string.Join(", ", rows));
                }
                finally
                {
                    ModelDb.Remove(typeof(ForeignOpenEvent));
                    ModelDb.Remove(typeof(ForeignGateEvent));
                }
            }
            if (blitz && act == 3)
            {
                // Cross the actual Blitz late-relic boundary outside a fight.
                var snapshot = PredictorLiveRunCapture.CaptureNextRoom(run, me, version, null, default);
                int blitzLate = snapshot.Context.NextRoom!.BlitzLateFloor!.Value;
                var belt = ModelDb.Relic<PotionBelt>();
                var key = PredictorLiveRunCapture.Key(belt);
                foreach (int floor in new[] { blitzLate - 1, blitzLate })
                {
                    while (run.TotalFloor < floor) run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
                    var atFloor = snapshot.State with { Position = snapshot.State.Position with { Floor = floor } };
                    Check(belt.IsAllowed(run) == (floor < blitzLate) &&
                        PredictorRewardGeneration.RelicAllowed(snapshot.Context, atFloor, key) == belt.IsAllowed(run),
                        "Blitz late potion belt at floor " + floor);
                }
            }
        }

        try
        {
            TestMode.IsOn = true;
            service.SetValue(manager, network);
            // Two identical rooms, differing only in whether the local player contests the dummy vote.
            var syncProperty = typeof(RunManager).GetProperty("TreasureRoomRelicSynchronizer", Members)!;
            var priorSync = syncProperty.GetValue(manager);
            try
            {
                foreach (string chestSeed in new[] { "000000000033", "000000000111" })
                foreach (bool contest in new[] { false, true })
                {
                    var me = Player.CreateForNewRun<Silent>(UnlockState.all, 2);
                    var other = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
                    var run = NativeGameFixture.CreateRun([other, me], chestSeed, GameMode.Standard, 10);
                    LocalContext.NetId = me.NetId;
                    state.SetValue(manager, run);
                    ascension.SetValue(manager, NativeGameFixture.StandardAscension(10));
                    run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
                    foreach (var seat in run.Players) seat.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
                    manager.GenerateRooms();
                    var rng = run.Rng.TreasureRoomRelics;
                    var sync = new MegaCrit.Sts2.Core.Multiplayer.Game.TreasureRoomRelicSynchronizer(run, me.NetId, null!, run.SharedRelicGrabBag, rng);
                    syncProperty.SetValue(manager, sync);
                    var forecast = new NextRoomForecast(run, me, version);
                    void Refresh() => forecast.Refresh(ex => throw ex);
                    Refresh();
                    var first = forecast.Treasure.Select(k => k.Entry).ToArray();
                    sync.BeginRelicPicking();
                    Check(first.Length == 2 && first.SequenceEqual(sync.CurrentRelics!.Select(r => r.Id.Entry)), "party first offers");
                    Refresh();
                    Check(forecast.ChestVoting && !forecast.TreasureKnown && forecast.Treasure.Count == 0, "no future offers during vote");
                    CheckChestPanel(forecast, Check);
                    int vote = sync.GetPlayerVote(other).index!.Value;
                    var before = rng.ToSerializable().counter;
                    sync.OnPicked(me, contest ? vote : 1 - vote, 0);
                    var after = rng.ToSerializable().counter;
                    // StableShuffle consumes one child seed even when nobody lost.
                    Check(contest ? after > before + 1 : after == before + 1, $"vote cursor {contest}: {before}->{after}");
                    Refresh();
                    Check(!forecast.ChestVoting && forecast.TreasureKnown && after == rng.ToSerializable().counter, "resume from settled cursor");
                    CheckChestPanel(forecast, Check);
                    sync.BeginRelicPicking();
                    Check(forecast.Treasure.Select(k => k.Entry).SequenceEqual(sync.CurrentRelics!.Select(r => r.Id.Entry)), "next offers after vote");
                    Console.WriteLine($"PARTY_VOTE seed={chestSeed} contested={contest} cursor={before}->{after} next={string.Join(",", forecast.Treasure.Select(k => k.Entry))}");
                }
            }
            finally { syncProperty.SetValue(manager, priorSync); }
            Compare(RoomType.Boss, RoomType.Monster, 2, seed: "000000000004");
            Compare(RoomType.Boss, RoomType.Monster, 3);
            Compare(RoomType.Monster, RoomType.Elite, tutorial: true, chest: true);
            Compare(RoomType.Elite, RoomType.Monster, 2, level: 10, party: true, seed: "000000000033", chest: true);
            Compare(RoomType.Boss, RoomType.Monster, 1, party: true);
            Compare(RoomType.Elite, RoomType.Monster, 3, level: 10, party: true, seed: "000000000033", chest: true, late: true);
            Compare(RoomType.Monster, RoomType.Elite, 2, level: 10, party: true, seed: "000000000004", chest: true, ticket: true);
            Compare(RoomType.Monster, RoomType.Elite, 2, chest: true, extra: true, reroll: true, seed: "000000000033");
            Compare(RoomType.Monster, RoomType.Elite, 2, chest: true, silver: true);
            Compare(RoomType.Monster, RoomType.Elite, 2, chest: true, vintage: true);
            Compare(RoomType.Monster, RoomType.Elite, lamp: true);
            Compare(RoomType.Elite, RoomType.Elite, 2, level: 10, party: true, extra: true);
            Compare(RoomType.Monster, RoomType.Monster, 2, extra: true, reroll: true);
            Compare(RoomType.Monster, RoomType.Elite, escape: true);
            Compare(RoomType.Elite, RoomType.Monster, 2, storedCard: true);
            Compare(RoomType.Monster, RoomType.Monster, tutorial: true);
            if (Enum.TryParse<GameMode>("Blitz", out var blitz))
            {
                Compare(RoomType.Boss, RoomType.Monster, 2, mode: blitz);
                Compare(RoomType.Monster, RoomType.Elite, 2, extra: true, mode: blitz);
                Compare(RoomType.Elite, RoomType.Monster, 3, extra: true, mode: blitz);
                Compare(RoomType.Elite, RoomType.Monster, 2, chest: true, mode: blitz);
            }
        }
        finally
        {
            (turn ?? legacy!).SetValue(combat, oldTurn);
            if (turn == null) typeof(CombatManager).GetProperty("IsInProgress", Members)!.SetValue(combat, oldProgress);
            LocalContext.NetId = oldLocal;
            TestMode.IsOn = oldTest;
            service.SetValue(manager, oldService);
            state.SetValue(manager, oldState);
            ascension.SetValue(manager, oldAscension);
        }
        Console.WriteLine($"NEXT_ROOM_VICTORY_PASS checks={checks} version={version}");
        return 0;
    }

    // Only the surrounding scene is a fixture. Exercise the production
    // polling, hit target, heading and potion table, including the no-drop case.
    private sealed class VictoryPotionBelt : IDisposable
    {
        private const string Mode = "extra:combat-potion-drop";
        private readonly NGame _game = new();
        private readonly NSceneContainer _scenes = new();
        private readonly NRun _native = new();
        private readonly NGlobalUi _ui = new();
        private readonly NTopBar _bar = new();
        private readonly MarginContainer _margin = new();
        private readonly CombatPotionDropIcon _icon = new();
        private readonly string _directory = PlayerDataFiles.StateDirectory(OS.GetUserDataDir());
        private readonly bool _enabled = InRunFeaturePreferences.OperationPredictionEnabled;
        private readonly OperationPredictionMode _mode = InRunFeaturePreferences.GetOperationMode(Mode);
        private readonly Action<bool, string> _check;

        internal VictoryPotionBelt(Action<bool, string> check)
        {
            _check = check;
            var belt = new VictoryTestContainer();
            static void Set(object node, string property, object value) =>
                node.GetType().GetProperty(property, Members)!.SetValue(node, value);
            Set(_game, "RootSceneContainer", _scenes);
            Set(_scenes, "CurrentScene", _native);
            Set(_native, "GlobalUi", _ui);
            Set(_ui, "TopBar", _bar);
            Set(_bar, "PotionContainer", belt);
            _margin.AddChild(belt);
            belt.AddChild(_icon);
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(_margin);
            InRunFeaturePreferences.SetOperation(_directory, true);
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, OperationPredictionMode.Auto);
        }

        private void Poll()
        {
            var instance = typeof(NGame).GetProperty("Instance")!;
            var old = NGame.Instance;
            instance.SetValue(null, _game);
            try { _icon._Process(.26); }
            finally { instance.SetValue(null, old); }
        }

        private MarginContainer? Tip => _icon.GetChildren().OfType<MarginContainer>().SingleOrDefault(c => c.Visible);

        internal void ExpectHidden()
        {
            Poll();
            _check(!_icon.Visible && Tip == null, "stale potion ghost or tooltip before offer");
        }

        internal void CheckSettings()
        {
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, OperationPredictionMode.Off);
            ExpectHidden();
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, OperationPredictionMode.Auto);
            InRunFeaturePreferences.SetOperation(_directory, false);
            ExpectHidden();
            InRunFeaturePreferences.SetOperation(_directory, true);
        }

        internal void CheckPartyFair()
        {
            var manager = RunManager.Instance;
            var save = typeof(RunManager).GetProperty("ShouldSave", Members)!;
            var service = typeof(RunManager).GetProperty("NetService", Members)!;
            var previous = service.GetValue(manager);
            var shouldSave = manager.ShouldSave;
            try
            {
                save.SetValue(manager, true);
                InRunFeaturePreferences.SetTier(_directory, OperationTier.Fair, multiplayer: true);
                ExpectHidden();
                var modes = InRunFeaturePreferences.CaptureOperationModes();
                _check(modes.FairOnly && modes.Get("shop:restock") == OperationPredictionMode.Auto &&
                    modes.Get("extra:next-rooms") == OperationPredictionMode.Off &&
                    modes.Get("extra:next-boss") == OperationPredictionMode.Off &&
                    modes.Get("extra:next-ancient") == OperationPredictionMode.Off &&
                    modes.Get(Mode) == OperationPredictionMode.Off, "party fair only previews retryable actions");
                // These services supply just the Type discriminator. No network is started.
                foreach (var type in new[] { typeof(NetHostGameService), typeof(NetClientGameService) })
                {
                    service.SetValue(manager, System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type));
                    save.SetValue(manager, true);
                    _check(InRunFeaturePreferences.OperationPredictionEnabled, type.Name + " uses host checkpoint");
                    save.SetValue(manager, false);
                    _check(!InRunFeaturePreferences.OperationPredictionEnabled, type.Name + " requires a checkpoint");
                }
            }
            finally
            {
                service.SetValue(manager, previous);
                save.SetValue(manager, shouldSave);
            }
        }

        internal void EnableParty()
        {
            InRunFeaturePreferences.SetTier(_directory, OperationTier.Full, multiplayer: true);
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, OperationPredictionMode.Off);
            _check(InRunFeaturePreferences.GetOperationMode(Mode) == OperationPredictionMode.Auto,
                "solo exclusions do not leak into multiplayer");
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, OperationPredictionMode.Auto);
        }

        internal string Read(RoomType? room, RoomType column)
        {
            Poll();
            _check(_icon.IsVisibleInTree(), "missing potion hover");
            if (Tip == null) _icon.GetNode<Control>("DropHover").EmitSignal(Control.SignalName.MouseEntered);
            var labels = Tip!.FindChildren("*", "Label", true, false).Cast<Label>().Select(l => l.Text).ToArray();
            var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
            _check(labels[0] == text.Get(room == null ? "operation.dropTip.next" : "operation.dropTip.current"),
                "wrong potion heading " + labels[0]);
            var drops = (CombatPotionDrops)typeof(CombatPotionDropIcon).GetField("_drops", Members)!.GetValue(_icon)!;
            var potion = column switch { RoomType.Elite => drops.Elite, RoomType.Boss => drops.Boss, _ => drops.Monster };
            _check(labels.Any(s => s.Contains(potion?.Title.GetFormattedText() ?? text.Get("operation.dropTip.none"))),
                "potion row " + string.Join("/", labels));
            return potion?.Id.Entry ?? "-";
        }

        public void Dispose()
        {
            InRunFeaturePreferences.SetTier(_directory, OperationTier.Off, multiplayer: true);
            InRunFeaturePreferences.SetOperationMode(_directory, Mode, _mode);
            InRunFeaturePreferences.SetOperation(_directory, _enabled);
            _margin.Free(); _bar.Free(); _ui.Free(); _native.Free(); _scenes.Free(); _game.Free();
        }
    }

    private static string NativeState(RunState run) => JsonSerializer.Serialize(new
    {
        Players = run.Players.Select(p => p.ToSerializable()).ToArray(), Rng = run.Rng.ToSerializable(),
        Shared = PredictorLiveRunCapture.Bag(run.SharedRelicGrabBag),
        Personal = run.Players.Select(p => PredictorLiveRunCapture.Bag(p.RelicGrabBag)).ToArray(),
        Rooms = run.Act.ToSave().SerializableRooms
    }, new JsonSerializerOptions { IncludeFields = true });

    private static string Signature(IEnumerable<PredictorReward> rewards) => string.Join("/", rewards.Select(r => r.Kind switch
    {
        PredictorRewardKind.Card or PredictorRewardKind.SpecialCard => string.Join(",", r.Cards.Select(c => $"{c.Key.Entry}+{c.UpgradeLevel}")),
        PredictorRewardKind.Gold => "$" + r.GoldAmount,
        PredictorRewardKind.RemoveCard => "remove",
        _ => r.Key.Entry
    }));
    private static string NativeRewards(RewardsSet set) => string.Join("/", set.Rewards.Select(r => r switch
    {
        CardReward cards => string.Join(",", cards.Cards.Select(c => $"{c.Id.Entry}+{c.CurrentUpgradeLevel}")),
        GoldReward gold => "$" + gold.Amount,
        RelicReward relic => relic.Relic!.Id.Entry,
        PotionReward potion => potion.Potion!.Id.Entry,
        CardRemovalReward => "remove",
        _ => throw new InvalidOperationException(r.GetType().Name)
    }));

    private static void CheckPanel(NextRoomForecast forecast, RoomType type, Action<bool, string> check)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        string T(string key) => text.Get("operation.nextRooms." + key);
        foreach (var slot in new[] { NextRoomSlot.Monster, NextRoomSlot.Elite })
        {
            var panel = NextRoomTip.Create(slot, new Godot.Texture2D[5], forecast, ex => throw ex, _ => throw new Exception("unfinished"));
            try
            {
                var labels = panel.FindChildren("*", "Label", true, false).Cast<Godot.Label>().Select(l => l.Text).ToArray();
                bool matching = slot.ToString() == type.ToString();
                string heading = T(type == RoomType.Monster ? "currentNormal" : "currentElite");
                string next = T(slot == NextRoomSlot.Monster ? "normal" : "elite");
                check(labels.Any(s => s.StartsWith(heading)) == matching && labels.Any(s => s.StartsWith(next)) &&
                    labels.Contains(T("skip")) && labels.Contains(T("victory")) == matching, "panel " + string.Join("/", labels));
                check(panel.FindChildren("*", "Control", true, false).Cast<Godot.Control>()
                    .All(c => c.MouseFilter == Godot.Control.MouseFilterEnum.Ignore), "hover hit areas unchanged");
            }
            finally { panel.Free(); }
        }
    }

    private static void CheckChestPanel(NextRoomForecast forecast, Action<bool, string> check)
    {
        var text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode);
        string T(string name) => text.Get("operation.nextRooms." + name);
        var panel = NextRoomTip.Create(NextRoomSlot.Chest, new Godot.Texture2D[5], forecast,
            ex => throw ex, _ => throw new Exception("unfinished"));
        try
        {
            var labels = panel.FindChildren("*", "Label", true, false).Cast<Godot.Label>().Select(l => l.Text).ToArray();
            if (forecast.ChestVoting)
            {
                check(labels.Contains(T("chestVoting")) && labels.Contains(T("personal")) && labels.Contains(T("shared"))
                    && forecast.RelicQueue(true, "Common") != null && !labels.Contains(T("choice")),
                    "show remaining queues while waiting for party allocation");
                return;
            }
            string condition = forecast.Combat.Waiting ? "settling" : forecast.Combat.Room == null ? "now" : "chestAfter";
            check(labels.Contains(T(condition)) && labels.Contains(T("chest")), "chest premise " + string.Join("/", labels));
            if (forecast.Combat.Waiting) { check(labels.Length == 2, "only pending text"); return; }
            foreach (string key in new[] { "personal", "shared", "queue.Rare" })
                check(labels.Contains(T(key)), "solo and party chest display queues: " + key);
            check(labels.Contains(T("missing")) == !forecast.TreasureKnown &&
                labels.Contains(T("empty")) == (forecast.TreasureKnown && forecast.Treasure.Count == 0) &&
                labels.Contains(T("choice")) == (forecast.Treasure.Count > 1), "candidate status");
            if (forecast.TreasureGold is { } gold) check(labels.Contains(gold.ToString()), "local gold");
            foreach (var key in forecast.Treasure)
                check(labels.Contains(ModelDb.GetById<RelicModel>(new(key.Category, key.Entry)).Title.GetFormattedText()), "candidate " + key);
        }
        finally { panel.Free(); }
    }
}

internal partial class VictoryTestContainer : NPotionContainer
{
    // The marker only needs a live belt in the global UI, not potion holders.
    public override void _Ready() { }
}
