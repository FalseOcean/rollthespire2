using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.InRunOperations;

internal static class PartyRelicEligibilityChecks
{
    internal static int Run()
    {
        string version = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("PartyRelicEligibility", "").Detection.NormalizedVersion;
        var manager = RunManager.Instance;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var state = typeof(RunManager).GetProperty("State", flags)!;
        var ascension = typeof(RunManager).GetProperty("AscensionManager", flags)!;
        var oldState = state.GetValue(manager);
        var oldAscension = ascension.GetValue(manager);
        var oldLocal = LocalContext.NetId;
        int checks = 0;
        void Check(bool ok, string message)
        {
            checks++;
            if (!ok) throw new InvalidOperationException("PartyRelicEligibility " + message);
        }

        RunState Start(string seed, bool first, GameMode mode = GameMode.Standard, Player[]? roster = null, int level = 0)
        {
            var run = NativeGameFixture.CreateRun(roster ?? [Player.CreateForNewRun<Silent>(UnlockState.all, 1),
                Player.CreateForNewRun<Ironclad>(first ? UnlockState.none : UnlockState.all, 2)], seed, mode, level);
            LocalContext.NetId = run.Players[0].NetId;
            state.SetValue(manager, run);
            ascension.SetValue(manager, mode == GameMode.Standard ? NativeGameFixture.StandardAscension(level)
                : Activator.CreateInstance(typeof(AscensionManager), mode, level));
            if (typeof(RunState).GetProperty("RunModels")?.GetValue(run) is IEnumerable<object> models)
                foreach (object model in models) model.GetType().GetMethod("OnRunCreated")!.Invoke(model, [run]);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            foreach (var seat in run.Players) seat.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            manager.GenerateRooms();
            return run;
        }

        static string Facts(RunState run) => JsonSerializer.Serialize(new
        {
            rng = run.Rng.ToSerializable(), shared = run.SharedRelicGrabBag.ToSerializable(),
            players = run.Players.Select(p => new { rng = p.PlayerRng.ToSerializable(), bag = p.RelicGrabBag.ToSerializable() })
        }, new JsonSerializerOptions { IncludeFields = true }); // SerializableRng stores its cursor in fields.

        try
        {
            // Exercise the next-room context, not just an in-shop Operation.
            // These rosters model the reported runs before any purchases.
            foreach (int count in new[] { 1, 4, 5 })
            {
                string input = count == 5 ? "N38JCPMBNMSV" : "0YMVEXP6XP73";
                GameMode mode = count > 1 && Enum.TryParse<GameMode>("Dread", out var dread) ? dread : GameMode.Standard;
                Check(TreasureDecisionTip.CanPreviewContest(mode, count) == (count > 1), "single-round party allocation");
                var seats = new List<Player> { Player.CreateForNewRun<Ironclad>(UnlockState.all, 1) };
                if (count > 1)
                {
                    seats.Add(Player.CreateForNewRun<Defect>(UnlockState.all, 2));
                    seats.Add(Player.CreateForNewRun<Silent>(UnlockState.all, 3));
                    seats.Add(Player.CreateForNewRun<Regent>(UnlockState.all, 4));
                    if (count > 4) seats.Add(Player.CreateForNewRun<Silent>(UnlockState.all, 5));
                }
                var run = Start(input, false, mode, seats.ToArray(), 10);
                foreach (var player in run.Players)
                {
                    LocalContext.NetId = player.NetId;
                    var before = Facts(run);
                    var predicted = PredictorLiveRunCapture.CaptureNextRoom(run, player, version, null, default).Shop();
                    Check(before == Facts(run), "preview advanced a live stream or bag");
                    var shop = MerchantInventory.CreateForNormalMerchant(player);
                    var native = shop.CardEntries.Select(e => (e.CreationResult!.Card.Id.Entry, e.Cost))
                        .Concat(shop.RelicEntries.Select(e => (e.Model!.Id.Entry, e.Cost)))
                        .Concat(shop.PotionEntries.Select(e => (e.Model!.Id.Entry, e.Cost))).ToArray();
                    var preview = predicted.Where(e => e.Kind != PredictorShopEntryKind.CardRemoval)
                        .OrderBy(e => e.Kind).Select(e => (e.Key!.Value.Entry, e.Cost)).ToArray();
                    string label = $"{input} {mode} seats={count} P{player.NetId}";
                    Console.WriteLine($"Stock {label}: {string.Join(",", native)}");
                    Check(native.Length == 13 && native.SequenceEqual(preview), $"{label} predicted {string.Join(",", preview)}");
                }
            }
            if (Enum.TryParse<GameMode>("Blitz", out var twoRounds))
                Check(!TreasureDecisionTip.CanPreviewContest(twoRounds, 4), "Blitz has two rounds");

            foreach (var first in new[] { false, true })
            foreach (int seat in new[] { 0, 1 })
            {
                const string seed = "000000000141";
                var run = Start(seed, first);
                var player = run.Players[seat];
                LocalContext.NetId = player.NetId;
                var saved = Facts(run);
                var forecast = new NextRoomForecast(run, player, version);
                forecast.Refresh(error => throw error);
                var shelf = PredictorLiveRunCapture.CaptureNextRoom(run, player, version, null, default).Shop()
                    .Where(r => r.Kind == PredictorShopEntryKind.Relic).Select(r => r.Key!.Value.Entry).ToArray();
                Check(saved == Facts(run), "shop preview changed a native bag or RNG");
                var actual = MerchantInventory.CreateForNormalMerchant(player).RelicEntries.Select(e => e.Model!.Id.Entry).ToArray();
                Console.WriteLine($"Shop {version} {seed} first={first} P{seat + 1}={string.Join(",", shelf)} icon={forecast.ShopRelic?.Entry} native={string.Join(",", actual)}");
                if (version == "0.115.0" && seat == 0)
                    Check(actual[1] == (first ? "PETRIFIED_TOAD" : "LASTING_CANDY"), "P1 shop depends on P2");
                Check(actual.SequenceEqual(shelf) && actual[^1] == forecast.ShopRelic?.Entry, "native shelf and shop-only icon");
            }
            // Floor fixtures isolate eligibility from intervening bag draws.
            var cases = new List<(bool First, int Floor, GameMode Mode)>
            {
                (false, 1, GameMode.Standard), (true, 1, GameMode.Standard),
                (false, 37, GameMode.Standard), (false, 38, GameMode.Standard)
            };
            if (Enum.TryParse<GameMode>("Blitz", out var blitz)) cases.Add((false, 1, blitz));
            foreach (var (first, targetFloor, mode) in cases)
            {
                const string seed = "000000000073";
                var run = Start(seed, first, mode);
                while (run.TotalFloor < targetFloor - 1)
                    run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, null);
                string saved = Facts(run);
                var rows = run.Players.Select(player =>
                {
                    LocalContext.NetId = player.NetId;
                    var forecast = new NextRoomForecast(run, player, version);
                    forecast.Refresh(error => throw error);
                    Check(forecast.TreasureKnown, "unknown chest");
                    return forecast.Treasure.Select(k => k.Entry).ToArray();
                }).ToArray();
                Check(saved == Facts(run), "forecast changed a native bag or RNG");
                run.AppendToMapPointHistory(MapPointType.Treasure, RoomType.Treasure, null);
                // 0.111 takes IPlayerCollection and newer versions take IRunState.
                var sync = (TreasureRoomRelicSynchronizer)typeof(TreasureRoomRelicSynchronizer).GetConstructors().Single()
                    .Invoke([run, 1UL, null, run.SharedRelicGrabBag, run.Rng.TreasureRoomRelics]);
                // The fixture has no network service. Do not auto-vote as dummy players.
                state.SetValue(manager, null);
                sync.BeginRelicPicking();
                var actual = sync.CurrentRelics!.Select(r => r.Id.Entry).ToArray();
                Console.WriteLine($"Chest {version} {mode} {seed} first={first} floor={targetFloor} P1={string.Join(",", rows[0])} P2={string.Join(",", rows[1])} native={string.Join(",", actual)}");
                if (version == "0.115.0")
                    Check(actual.Contains("LASTING_CANDY") == (mode == GameMode.Standard && !first && targetFloor < 38), "roster and floor both matter");
                Check(rows.All(row => row.SequenceEqual(actual)), "both seats must see the same native row");
            }
        }
        finally
        {
            LocalContext.NetId = oldLocal;
            state.SetValue(manager, oldState);
            ascension.SetValue(manager, oldAscension);
        }
        Console.WriteLine($"PARTY_RELIC_ELIGIBILITY_PASS checks={checks} game={version}");
        return 0;
    }
}
