using System.Reflection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Dread;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.InRunMap;

internal static class PredictorModeRewardChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("MODE_REWARDS " + message);
    }

    internal static int Run()
    {
        string version = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("ModeRewards", "").Detection.NormalizedVersion;
        var manager = RunManager.Instance;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var state = typeof(RunManager).GetProperty("State", flags)!;
        var ascension = typeof(RunManager).GetProperty("AscensionManager", flags)!;
        var priorState = state.GetValue(manager);
        var priorAscension = ascension.GetValue(manager);
        var priorLocal = LocalContext.NetId;
        try
        {
            void Exercise(CharacterModel hero, CardModel source, int triggers, int level, GameMode mode = GameMode.Standard,
                EncounterModel? second = null)
            {
                var player = Player.CreateForNewRun(hero, UnlockState.all, 1);
                const string seed = "000000000001";
                var native = NativeGameFixture.CreateRun([player], seed, mode, level);
                LocalContext.NetId = player.NetId;
                state.SetValue(manager, native);
                ascension.SetValue(manager, NativeGameFixture.StandardAscension(level));
                native.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(UnlockState.all), native.Rng.UpFront);
                player.PopulateRelicGrabBagIfNecessary(native.Rng.UpFront);
                manager.GenerateRooms();
                native.ExtraFields.StartedWithNeow = true;
                var card = source.ToMutable();
                native.AddCard(card, player);
                player.Deck.AddInternal(card);
                // Establish a valid prefix without replaying earlier battles. Both
                // paths start from the same controlled player stream and deck.
                for (int index = 0; index < 2; index++)
                {
                    native.CurrentActIndex = index;
                    native.Map = native.Act.CreateMap(native, false);
                    for (MapPoint? p = native.Map.StartingMapPoint; p != null; p = p.Children.FirstOrDefault()) Visit(native, p);
                }
                native.CurrentActIndex = 2;
                var beforeRoom = mode == GameMode.Dread ? CheckDread(native, second) : null;
                var map = native.Act.CreateMap(native, false);
                native.Map = map;
                Visit(native, map.StartingMapPoint);
                var point = map.StartingMapPoint.Children.First();
                if (beforeRoom != null)
                {
                    Compare(native, player, [point], source.Id.Entry, triggers, version, beforeRoom);
                    point = point.Children.First();
                }
                while (point != map.BossMapPoint)
                {
                    Visit(native, point);
                    point = point.Children.First();
                }
                Check((map.SecondBossMapPoint != null) == (level == 10), "boss count");
                Compare(native, player, map.SecondBossMapPoint is { } next ? [point, next] : [point],
                    source.Id.Entry, triggers, version, beforeRoom);
            }

            var silent = ModelDb.Character<Silent>();
            var hunt = ModelDb.Card<TheHunt>();
            Exercise(silent, hunt, 1, 10);
            Exercise(silent, hunt, 0, 10);
            Exercise(silent, hunt, 1, 0);
            Exercise(ModelDb.Character<Regent>(), ModelDb.Card<Royalties>(), 1, 10);
            Exercise(ModelDb.Character<Necrobinder>(), ModelDb.Card<ForbiddenGrimoire>(), 1, 10);
            if (Version.Parse(version) >= new Version(0, 115, 0))
            {
                Exercise(silent, hunt, 1, 10, GameMode.Dread);
                Exercise(silent, hunt, 1, 10, GameMode.Dread, ModelDb.Encounter<TestSubjectBoss>());
                Exercise(silent, hunt, 1, 10, GameMode.Dread, ModelDb.Encounter<AeonglassBoss>());
            }
        }
        finally
        {
            LocalContext.NetId = priorLocal;
            state.SetValue(manager, priorState);
            ascension.SetValue(manager, priorAscension);
        }
        Console.WriteLine($"MODE_REWARDS_PASS {version}");
        return 0;
    }

    private static void Visit(RunState native, MapPoint point)
    {
        var room = point.PointType is MapPointType.Ancient or MapPointType.Unknown ? RoomType.Event :
            Enum.Parse<RoomType>(point.PointType.ToString());
        native.AddVisitedMapCoord(point.coord);
        native.AppendToMapPointHistory(point.PointType, room, null);
        native.Act.MarkRoomVisited(room);
    }

    private static Action<CombatRoom> CheckDread(RunState native, EncounterModel? overrideSecond)
    {
        if (overrideSecond != null)
        {
            native.Act.SetBossEncounter(ModelDb.Encounter<QueenBoss>());
            native.Act.SetSecondBossEncounter(overrideSecond);
        }
        foreach (var model in native.RunModels) model.OnRunCreated(native);
        var dread = native.RunModels.OfType<DreadRunModel>().Single();
        var second = native.Act.SecondBossEncounter!;
        dread.BeforeActEntered().GetAwaiter().GetResult();
        Check(native.Dominion?.Id == second.GetDominion()!.Id, "Dread entry should use second dominion");
        native.SetDominion(null);
        dread.AfterRunLoaded();
        Check(native.Dominion?.Id == second.GetDominion()!.Id, "Dread reload should use second dominion");
        Console.WriteLine($"DREAD {native.Act.BossEncounter.Id.Entry}>{second.Id.Entry} active={native.Dominion!.Id.Entry}");
        return room =>
        {
            dread.BeforeRoomEntered(room).GetAwaiter().GetResult();
            Check((native.Dominion == null) == (room.RoomType == RoomType.Boss), "Dread removal at first boss");
        };
    }

    private static void Compare(RunState native, Player player, MapPoint[] path, string card, int triggers,
        string version, Action<CombatRoom>? beforeRoom)
    {
        var positions = path.Select(p => PredictorLiveRunCapture.Position(p.coord)).ToArray();
        var draft = new PredictorMapRouteDraft(PredictorLiveRunCapture.Map(native),
            PredictorLiveRunCapture.Position(native.CurrentMapCoord!.Value));
        draft.ApplyStroke(positions, PredictorMapStrokeMode.Draw);
        var session = new InRunMapPredictionSession();
        session.Update(native, version, true, new Dictionary<int, PredictorMapRouteDraft> { [2] = draft });
        var snapshot = session.Snapshot!;
        var source = snapshot.State.Deck.Select(snapshot.State.Card).Single(c => c.Key.Entry == card);
        var facts = new PredictorCombatNodeOverrides { CardTriggers = [new(source.Id, triggers)] };
        foreach (var p in positions)
        {
            Check(session.Nodes.TryGetValue((2, p), out var node), "live map stopped at " + p);
            if (triggers != 1)
                Check(session.SetPlan(2, p, new(node!.Position.NodeId) { Combat = facts }), "edit combat");
        }
        var presenter = new InRunMapNodePresenter(session, RuntimeGameContentNameResolver.Create("en"),
            JsonUiTextProvider.CreatePredictorUi13("en"));
        bool takeThird = native.GameMode == GameMode.Standard && path.Length == 2 && card == "THE_HUNT" && triggers == 1 &&
            Version.Parse(version) >= new Version(0, 113, 0);
        if (takeThird)
        {
            var first = (2, positions[0]);
            var detail = presenter.Detail(first)!;
            var thirdCard = detail.Sections.Single(s => s.LargeCardResults).Choices.Where(c => c.Object != null).ElementAt(2);
            Check(thirdCard.Enabled && presenter.ApplyChoice(detail.NodeId, thirdCard.Id) &&
                session.Nodes[first].Rewards.Single().AppliedChoice?.CardIndex == 2 &&
                session.Nodes.ContainsKey((2, positions[1])), "select first boss's third card and continue");
        }
        Check(PredictorLiveRunCapture.Fingerprint(native, true) == snapshot.Fingerprint, "preview mutated source run");
        for (int i = 0; i < path.Length; i++)
        {
            var drawn = session.Nodes[(2, positions[i])];
            var detail = presenter.Detail((2, positions[i]))!;
            var type = Enum.Parse<RoomType>(path[i].PointType.ToString());
            var encounter = native.Act.PullNextEncounter(type);
            Check(drawn.Model == PredictorLiveRunCapture.Key(encounter), "native encounter order");
            var settled = PredictorLiveRunCapture.Capture(native, version, true).CreateRun();
            settled.EnterCombatRewards(Enum.Parse<PredictorCombatKind>(type.ToString()), 3, native.TotalFloor + 1,
                facts: new(AutomaticCardEffects: false) { CardTriggers = facts.CardTriggers });
            Visit(native, path[i]);
            var room = new CombatRoom(encounter.ToMutable(), native);
            beforeRoom?.Invoke(room);
            native.PushRoom(room);
            // The declared card effect has occurred. Build the exact extra reward
            // appended by TheHunt.OnPlay or the corresponding AfterCombatEnd power.
            for (int j = 0; j < triggers; j++)
                room.AddExtraReward(player, card switch
                {
                    "THE_HUNT" => HuntReward(player, type),
                    "ROYALTIES" => new GoldReward(30, player),
                    "FORBIDDEN_GRIMOIRE" => new CardRemovalReward(player),
                    _ => throw new InvalidOperationException(card)
                });
            var expected = RewardsCmd.GenerateForRoomEnd(player, room).GetAwaiter().GetResult();
            var actual = expected.Rewards.Select(r => r switch
            {
                CardReward cards => string.Join(",", cards.Cards.Select(c => c.Id.Entry + "+" + c.CurrentUpgradeLevel)),
                GoldReward gold => "gold=" + gold.Amount, PotionReward potion => potion.Potion!.Id.Entry,
                CardRemovalReward => "remove", _ => throw new InvalidOperationException(r.GetType().Name)
            }).ToArray();
            var predicted = drawn.Rewards.Select(r => r.Value switch
            {
                { Kind: PredictorRewardKind.Card } cards => string.Join(",", cards.Cards.Select(c => c.Key.Entry + "+" + c.UpgradeLevel)),
                { Kind: PredictorRewardKind.Gold } gold => "gold=" + gold.GoldAmount,
                { Kind: PredictorRewardKind.Potion } potion => potion.Key.Entry,
                { Kind: PredictorRewardKind.RemoveCard } => "remove", _ => "unknown"
            }).ToArray();
            string label = $"{version} {native.GameMode} A{native.AscensionLevel} {encounter.Id.Entry} {card}={triggers}";
            var p = settled.Working.Streams.Single(s => s.Stream == PredictorStream.Rewards);
            var n = player.PlayerRng.Rewards.ToSerializable();
            Console.WriteLine($"MODE_BATTLE {label} native={string.Join("/", actual)} map={string.Join("/", predicted)} calls={n.counter}/{p.Calls}");
            Check(drawn.Rewards.All(r => r.IsKnown) && predicted.SequenceEqual(actual), label + " drops");
            var displayed = detail.Sections.Where(section => section.LargeCardResults)
                .SelectMany(section => section.Objects.Select(c => (c.Key.Entry, c.UpgradeLevel)));
            Check(displayed.SequenceEqual(expected.Rewards.OfType<CardReward>().SelectMany(r =>
                r.Cards.Select(c => (c.Id.Entry, c.CurrentUpgradeLevel)))), label + " displayed card order");
            Check((p.S0, p.S1, p.S2, p.S3, p.Calls) == (n.state0, n.state1, n.state2, n.state3, n.counter) &&
                settled.Working.Odds.CardRarityOffset == player.PlayerOdds.CardRarity.CurrentValue &&
                settled.Working.Odds.PotionDropChance == player.PlayerOdds.PotionReward.CurrentValue, label + " Rewards / odds");
            if (takeThird && i == 0)
                player.Deck.AddInternal(expected.Rewards.OfType<CardReward>().Single().Cards.ElementAt(2));
            native.PopCurrentRoom();
        }
    }

    private static CardReward HuntReward(Player player, RoomType room)
    {
        // 0.113 added the optional selector stack to the generated-card constructor.
        var ctor = typeof(CardReward).GetConstructors().Single(c => c.GetParameters()[0].ParameterType == typeof(CardCreationOptions));
        return (CardReward)ctor.Invoke([CardCreationOptions.ForRoom(player, room), 3, player,
            .. ctor.GetParameters().Skip(3).Select(p => p.DefaultValue)]);
    }
}
