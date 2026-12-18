using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunOperations;

namespace RolltheSpire2.Tests.FastSearch;

internal static class BlitzRewardRerollChecks
{
    public static async Task<int> RunAsync()
    {
        string version = NativeGameFixture.GameVersionOr("0.115.0");
        NativeWorkbenchCheckEnvironment.Initialize("BlitzRewardReroll", version);
        bool supportsBlitz = Enum.TryParse<GameMode>("Blitz", out var blitz);
        var game = typeof(CardReward).Assembly;
        var optionsForRoom = game.GetType("MegaCrit.Sts2.Core.Models.Blitz.BlitzRunModel")?
            .GetMethod("GetCardRewardOptions", [typeof(Player), typeof(RoomType)]);
        var manager = RunManager.Instance;
        PropertyInfo Property(string name) => typeof(RunManager).GetProperty(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
        var state = Property("State");
        var ascension = Property("AscensionManager");
        var synchronizer = Property("RewardsSetSynchronizer");
        var oldState = state.GetValue(manager);
        var oldAscension = ascension.GetValue(manager);
        var oldSync = synchronizer.GetValue(manager);
        var oldMe = LocalContext.NetId;
        bool oldTestMode = TestMode.IsOn;
        int checks = 0;
        string label = "";
        void Check(bool ok, string what)
        {
            checks++;
            if (!ok) throw new InvalidOperationException($"BlitzRewardReroll {label} {what}");
        }
        static string NativeCards(CardReward reward) => string.Join(",", reward.Cards.Select(card =>
            $"{card.Id.Entry}+{card.CurrentUpgradeLevel}/{card.Enchantment?.Id.Entry}"));
        static string Cards(IEnumerable<PredictorCard> cards) => string.Join(",", cards.Select(card =>
            $"{card.Key.Entry}+{card.UpgradeLevel}/{card.Enchantment?.Entry}"));
        static string Native(RunState run, CardReward[] panels) => JsonSerializer.Serialize(new
        {
            Players = run.Players.Select(p => p.ToSerializable()).ToArray(), Rng = run.Rng.ToSerializable(),
            Shared = PredictorLiveRunCapture.Bag(run.SharedRelicGrabBag),
            Personal = run.Players.Select(p => PredictorLiveRunCapture.Bag(p.RelicGrabBag)).ToArray(),
            Rewards = panels.Select(r => new { Display = NativeCards(r), r.CanReroll, r.SuccessfullySelected }).ToArray()
        }, new JsonSerializerOptions { IncludeFields = true });
        async Task Compare(string seed, GameMode mode, int act, RoomType kind, bool extra = false,
            bool rug = false, bool wing = false, bool party = false, int targetStep = 1, int? sacrifices = null)
        {
            label = $"{seed}/{mode}/Act{act}/{kind}/extra={extra}/rug={rug}/wing={wing}/party={party}/step={targetStep}";
            bool isBlitz = supportsBlitz && mode == blitz;
            var player = Player.CreateForNewRun<Silent>(UnlockState.all, 1);
            var run = NativeGameFixture.CreateRun(party ? [player, Player.CreateForNewRun<Ironclad>(UnlockState.all, 2)] : [player],
                gameMode: mode, seed: seed);
            LocalContext.NetId = player.NetId;
            state.SetValue(manager, run);
            ascension.SetValue(manager, isBlitz ? Activator.CreateInstance(typeof(AscensionManager), mode, 0) : NativeGameFixture.StandardAscension(0));
            if (typeof(RunState).GetProperty("RunModels")?.GetValue(run) is IEnumerable<object> models)
                foreach (object model in models) model.GetType().GetMethod("OnRunCreated")!.Invoke(model, [run]);
            var network = new NetSingleplayerGameService();
            using var sync = new RewardsSetSynchronizer(new RunLocationTargetedMessageBuffer(network), network, run, player.NetId);
            synchronizer.SetValue(manager, sync);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            foreach (var owner in run.Players) owner.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            manager.GenerateRooms();
            run.CurrentActIndex = act - 1;
            player.Deck.AddInternal(run.CreateCard<TheHunt>(player), silent: true);
            var pael = sacrifices.HasValue ? (PaelsWing)ModelDb.Relic<PaelsWing>().ToMutable() : null;
            if (pael != null) pael.RewardsSacrificed = sacrifices!.Value;
            player.AddRelicInternal(pael ?? ModelDb.Relic<Driftwood>().ToMutable(), silent: true);
            if (extra) player.AddRelicInternal(kind == RoomType.Elite ? ModelDb.Relic<WhiteStar>().ToMutable() :
                ModelDb.Relic<PrayerWheel>().ToMutable(), silent: true);
            if (rug) player.AddRelicInternal(ModelDb.Relic<DingyRug>().ToMutable(), silent: true);
            if (wing) player.AddRelicInternal(ModelDb.Relic<WingCharm>().ToMutable(), silent: true);
            run.Map = isBlitz ? (ActMap)Activator.CreateInstance(game.GetType("MegaCrit.Sts2.Core.Map.BlitzActMap")!, run)!
                : run.Act.CreateMap(run, false);
            var point = kind == RoomType.Boss ? run.Map.BossMapPoint :
                run.Map.GetAllMapPoints().First(p => p.PointType.ToString() == kind.ToString());
            run.AddVisitedMapCoord(point.coord);
            run.AppendToMapPointHistory(point.PointType, kind, null);
            var room = new CombatRoom(run.Act.PullNextEncounter(kind).ToMutable(), run);
            run.PushRoom(room);
            // Enter at the confirmed-fatal boundary of TheHunt.OnPlay. Older
            // assemblies grant an ordinary encounter recipe even in Blitz.
            var options = isBlitz && optionsForRoom != null
                ? (CardCreationOptions)optionsForRoom.Invoke(null, [player, kind])!
                : CardCreationOptions.ForRoom(player, kind);
            var hunt = NativeGameFixture.Reward<CardReward>(options, 3, player);
            room.AddExtraReward(player, hunt);
            var set = await RewardsCmd.GenerateForRoomEnd(player, room);
            _ = sync.BeginRewardsSet(set);
            var panels = set.Rewards.OfType<CardReward>().ToArray();
            Check(panels.Length == (extra ? 3 : 2) && panels.Contains(hunt) && panels.All(r => r.CanReroll == (pael == null)), "native offers");
            string before = Native(run, panels);
            var captured = PredictorOperationCapture.Capture(run, version);
            var scene = (PredictorOperationRewardsScene)captured.Scene;
            var huntId = PredictorLiveRunCapture.Id(hunt);
            var first = scene.Rewards.Single(r => r.Id == huntId);
            Check(first.RerollRecipe != null && Cards(first.Cards) == NativeCards(hunt), "captured Hunt recipe and initial cards");
            if (isBlitz && optionsForRoom != null)
            {
                var rarity = kind switch { RoomType.Monster => CardRarity.Common, RoomType.Elite => CardRarity.Uncommon, _ => CardRarity.Rare };
                Check(hunt.Cards.All(c => c.Rarity == rarity) && first.RerollRecipe!.Rarity.ToString() == rarity.ToString(), "fixed rarity");
            }
            else Check(first.RerollRecipe!.BlitzUpgradeCount is null or 0 && first.RerollRecipe.EncounterSource, "ordinary Hunt");
            if (isBlitz && rug && kind == RoomType.Boss)
            {
                Check(options.GetPossibleCards(player).Any(card => card.Id.Entry == "HAND_OF_GREED") &&
                    first.RerollRecipe!.CardPoolOverride.All(card => card.Entry != "HAND_OF_GREED"),
                    "Dingy Rug adds Hand of Greed before the run filter removes it");
                bool called = false;
                var unknown = CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool],
                    _ => { called = true; return true; }).WithFlags(CardCreationFlags.NoUpgradeRoll | CardCreationFlags.IsFromCombat);
                Check(PredictorOperationRewardRecipeCapture.Capture(NativeGameFixture.Reward<CardReward>(unknown, 3, player)) == null && !called,
                    "an unknown filter with the same flags must stay unavailable without invocation");
            }
            // Only the screen selection is supplied by the fixture. Cards,
            // active alternatives, relics, current recipes and RNG are native.
            PredictorOperationSnapshot Open(PredictorOperationSnapshot current)
            {
                var offers = (PredictorOperationRewardsScene)current.Scene;
                return current with { Scene = offers with { SelectedRewardId = huntId, Rewards = offers.Rewards.Select(r =>
                    r.Id == huntId ? r with { CardSelectionEntered = true } : r).ToImmutableArray() } };
            }
            var active = Open(captured);
            if (pael != null)
            {
                long wingId = PredictorLiveRunCapture.Id(pael);
                var sacrifice = SurfaceOperationPreview.BuildRewardAlternative(active, huntId, "SACRIFICE", wingId, default);
                var obtain = sacrifice.Branches.SelectMany(b => b.Sections).SelectMany(s => s.Rows)
                    .Where(r => r.Action == OperationPreviewAction.ObtainRelic).SelectMany(r => r.Models).ToArray();
                Check(obtain.Length == 1 && sacrifice.Notices.Contains("RewardSacrificeProgress:" + sacrifices) &&
                    Native(run, panels) == before, "sacrifice progress and conditional relic");
                int count = player.Relics.Count;
                await CardRewardAlternative.Generate(hunt).Single(o => o.OptionId == "SACRIFICE").OnSelect();
                if (sacrifices == 0)
                {
                    Check(pael.RewardsSacrificed == 1 && player.Relics.Count == count, "first sacrifice grants no relic");
                    await CardRewardAlternative.Generate(panels.Single(r => r != hunt)).Single(o => o.OptionId == "SACRIFICE").OnSelect();
                }
                Check(pael.RewardsSacrificed == 2 && player.Relics.Skip(count).Any(r => r.Id.Entry == obtain[0].Entry),
                    "second sacrifice matches the native award");
                return;
            }
            var preview = SurfaceOperationPreview.BuildRewardAlternative(active, huntId, "REROLL", null, default);
            Check(preview.Faults.IsEmpty, "forecast faults " + string.Join("/", preview.Faults.Select(f => f.Exception.ToString())));
            var groups = preview.Branches.SelectMany(b => b.Sections).SelectMany(s => s.CardGroups).ToArray();
            Check(groups.Length >= 1, "visible groups");
            var afterSkip = PredictorOperation.Preview(active, new SkipCardReward());
            var skip = CardRewardAlternative.Generate(hunt).Single(a => a.OptionId == "Skip");
            await skip.OnSelect();
            Check(skip.AfterSelected.ToString() == "EndSelectionAndDoNotCompleteReward" && hunt.CanReroll,
                "native Skip exits the picker");
            Check(afterSkip.Disposition == PredictorInputResult.Accepted && afterSkip.Rewards.Single(r => r.Id == huntId)
                is { Status: PredictorRewardStatus.Open, CanReroll: true }, "Skip leaves this offer open");
            Check(Native(run, panels) == before, "capture and prediction do not mutate the native run");
            ImmutableArray<PredictorInput> path = [new SkipCardReward()];
            var ordered = panels.Where(r => r != hunt).Reverse().ToList();
            ordered.Insert(targetStep - 1, hunt);
            foreach (var panel in ordered)
            {
                if (panel == hunt && targetStep > 1)
                {
                    Check(!PredictorOperationCapture.IsCurrent(captured, run, version), "previous reroll expires the old hover");
                    var fresh = Open(PredictorOperationCapture.Capture(run, version));
                    var next = SurfaceOperationPreview.BuildRewardAlternative(fresh, huntId, "REROLL", null, default);
                    Check(next.Faults.IsEmpty && groups.Any(g => g.SequenceOrdinal == targetStep &&
                        Cards(g.Cards) == Cards(next.Branches[0].Sections[0].CardGroups[0].Cards)), "updated hover is on the announced branch");
                }
                var id = PredictorLiveRunCapture.Id(panel);
                path = path.Add(new EnterCardSelection(id)).Add(new RerollCardReward(id));
                var result = PredictorOperation.Preview(active, path);
                var produced = result.Rewards.Single(r => r.Id == id);
                Check(result.Disposition == PredictorInputResult.Accepted && produced.HasRerolled && !produced.CanReroll, "accepted reroll");
                var reroll = CardRewardAlternative.Generate(panel).Single(o => o.OptionId == "REROLL");
                await reroll.OnSelect();
                string expected = NativeCards(panel);
                Check(Cards(produced.Cards) == expected, $"ordered cards {Cards(produced.Cards)} expected {expected}");
                var nativeCursor = player.PlayerRng.Rewards.ToSerializable();
                var cursor = result.State.Streams.Single(s => s.Stream == PredictorStream.Rewards);
                Check((cursor.S0, cursor.S1, cursor.S2, cursor.S3, cursor.Calls) ==
                    (nativeCursor.state0, nativeCursor.state1, nativeCursor.state2, nativeCursor.state3, nativeCursor.counter), "Rewards cursor");
                if (panel == hunt)
                {
                    Check(groups.Any(g => g.SequenceOrdinal == targetStep && Cards(g.Cards) == expected), "hovered order");
                    if (isBlitz && targetStep > 1 && (optionsForRoom == null || kind == RoomType.Monster && extra))
                    {
                        string positions = string.Join(" → ", ordered.Take(targetStep - 1).Select(r => Array.IndexOf(panels, r) + 1));
                        Check(groups.Any(g => g.Label == "RewardRerollAfter:" + positions && Cards(g.Cards) == expected),
                            "mixed rewards name the preceding rows in screen order");
                    }
                    Console.WriteLine($"REROLL_SAMPLE {label} hunt={expected} entries={groups.Length}");
                }
                path = path.Add(new ExitCardSelection());
            }
        }
        try
        {
            TestMode.IsOn = true; // Native relic acquisition must not start audio or visual effects.
            if (supportsBlitz)
            {
                await Compare("000000000111", blitz, 2, RoomType.Elite);
                await Compare("000000000111", blitz, 2, RoomType.Elite, targetStep: 2);
                await Compare("000000000111", blitz, 3, RoomType.Elite, extra: true, rug: true);
                await Compare("000000000111", blitz, 3, RoomType.Elite, extra: true, rug: true, targetStep: 3);
                await Compare("000000000115", blitz, 2, RoomType.Monster, extra: true);
                await Compare("000000000115", blitz, 2, RoomType.Monster, extra: true, targetStep: 2);
                await Compare("000000000007", blitz, 2, RoomType.Boss, rug: true);
                await Compare("000000000024", blitz, 3, RoomType.Elite, wing: true, party: true);
                await Compare("000000000111", blitz, 2, RoomType.Elite, sacrifices: 0);
                await Compare("000000000111", blitz, 2, RoomType.Elite, sacrifices: 1);
            }
            await Compare("000000000111", GameMode.Standard, 2, RoomType.Elite, extra: true);
        }
        finally
        {
            LocalContext.NetId = oldMe;
            TestMode.IsOn = oldTestMode;
            synchronizer.SetValue(manager, oldSync);
            ascension.SetValue(manager, oldAscension);
            state.SetValue(manager, oldState);
        }
        Console.WriteLine($"BLITZ_REWARD_REROLL_PASS checks={checks} game={version}");
        return 0;
    }
}
