using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class UnknownSequenceUiChecks
{
    internal static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("UnknownSequenceUi", NativeGameFixture.GameVersionOr("0.111.0"));
        var icons = new ReflectionGameIconResolver("unknown-sequence");
        using var characterIcons = new NativeCharacterPoolIconProvider(icons);
        var tooltip = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(), new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());
        var page = new AnalysisPage(runtime, icons, characterIcons, [BaseGameModelKeys.Characters.Ironclad], tooltip);
        var tree = (Godot.SceneTree)Godot.Engine.GetMainLoop();
        tree.Root.AddChild(page);
        page.Size = new(1536, 772);
        try
        {
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("zh"), RuntimeGameContentNameResolver.Create("zh"));
            var workspace = new SearchWorkspace(Path.Combine(Path.GetTempPath(), "rt2-unknown-series", Guid.NewGuid().ToString("N")), false);
            var controller = new AnalysisPageController(page, runtime,
                new NullRuntimePredictionDiagnosticSink(), workspace, (_, _, _) => { });
            controller.AnalyzeCurrentDraft();
            string seed = page.LastFacts!.CanonicalSeed;
            // Prewarm the same map tasks as the real overview. This synchronous
            // host does not run an engine frame while a test is executing.
            PrepareMaps(page);
            T Find<T>(string name) where T : Godot.Node => page.FindChild(name, true, false) as T ?? throw new Exception(name);
            Find<Godot.Button>("UnknownSequenceToggle").EmitSignal(Godot.BaseButton.SignalName.Pressed);
            CheckButton Juzu() => Find<CheckButton>("UnknownJuzuToggle");
            Require(Juzu().IsVisibleInTree() && !Juzu().ButtonPressed && Juzu().Text == "假定持有佛珠手链",
                "offline bracelet starts off and is labeled as an assumption");
            var report = Find<Godot.ScrollContainer>("PredictorMainScroll");
            Require(report.VerticalScrollMode == Godot.ScrollContainer.ScrollMode.Reserve &&
                report.HorizontalScrollMode == Godot.ScrollContainer.ScrollMode.Auto,
                "reserve the vertical gutter and keep wide content inside the report");
            var localize = JsonUiTextProvider.CreatePredictorUi13("zh");
            var marks = new HashSet<int>();
            string[] Verify(bool juzu = false)
            {
                var rooms = new List<string>();
                int priorDraws = 0;
                for (int act = 1; act <= 3; act++)
                {
                    int count = Find<Godot.OptionButton>("UnknownCount" + act).ItemCount - 2;
                    var selection = Find<Godot.OptionButton>("UnknownCount" + act).Selected;
                    if (selection > 0) count = selection - 1;
                    var rule = OrdinaryUnknownRoomPredictor.JuzuRule(juzu, page.LastRequest!.Authority.VersionResolution.SemanticProfileId);
                    var expected = OrdinaryUnknownRoomPredictor.Preview(seed, new(priorDraws), 0, count, act == 1 ? marks : null, rule);
                    foreach (var step in expected.Steps)
                    {
                        var b = Find<Godot.Button>($"Unknown{act}_{step.Ordinal}");
                        var textWidth = b.GetThemeFont("font").GetStringSize(b.Text, fontSize: b.GetThemeFontSize("font_size")).X;
                        Require(b.GetCombinedMinimumSize().X >= textWidth, "room text fits the horizontal strip");
                        var roomType = Enum.Parse<MegaCrit.Sts2.Core.Rooms.RoomType>(step.Room.ToString());
                        var point = roomType == MegaCrit.Sts2.Core.Rooms.RoomType.Event
                            ? MegaCrit.Sts2.Core.Map.MapPointType.Unknown : Enum.Parse<MegaCrit.Sts2.Core.Map.MapPointType>(step.Room.ToString());
                        var path = MegaCrit.Sts2.Core.Helpers.ImageHelper.GetRoomIconPath(point, roomType, null);
                        Require(b.Icon?.ResourcePath == path && b.Text == step.Ordinal.ToString(), "native resolved room icon and ordinal");
                        Require(b.ButtonPressed == step.ShopBlacklisted &&
                            b.GetNode<Godot.ColorRect>("ShopMark").Visible == step.ShopBlacklisted &&
                            b.AccessibilityName.Contains(localize.Get("ui1.map.room." + step.Room)), "room name and shop mark");
                        rooms.Add(b.AccessibilityName);
                    }
                    priorDraws += count;
                }
                return rooms.ToArray();
            }
            var baseline = Verify();
            Juzu().ButtonPressed = true;
            Require(!baseline.SequenceEqual(Verify(juzu: true)), "offline bracelet changes the actual cross-act results");
            page.Hide();
            page.Show();
            page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), RuntimeGameContentNameResolver.Create("en"));
            Require(Juzu().ButtonPressed && Juzu().Text == "Assume Juzu Bracelet", "reopening and translation preserve the offline assumption");
            page.ApplyLocalization(localize, RuntimeGameContentNameResolver.Create("zh"));
            controller.AnalyzeCurrentDraft();
            ShowUnknownSequence(page);
            Require(Juzu().ButtonPressed, "reanalyzing the same seed preserves the offline assumption");
            Verify(juzu: true);
            Juzu().ButtonPressed = false;
            Require(baseline.SequenceEqual(Verify()), "turning the bracelet off restores baseline rooms");
            var first = Find<Godot.Button>("Unknown1_1");
            first.EmitSignal(Godot.BaseButton.SignalName.Pressed); marks.Add(1); Verify();
            first.EmitSignal(Godot.BaseButton.SignalName.Pressed); marks.Clear(); Verify();
            var countPicker = Find<Godot.OptionButton>("UnknownCount1");
            countPicker.Select(1);
            countPicker.EmitSignal(Godot.OptionButton.SignalName.ItemSelected, 1);
            Require(page.FindChild("Unknown1_1", true, false) is null, "zero visits");
            Verify();
            var card = Find<Godot.Control>("UnknownSequenceCard").GetParent();
            Require(card.GetIndex() < Find<Control>("EventSection").GetParent().GetIndex(),
                "question marks precede the independent candidate queue");
            Find<Button>("UnknownSequenceToggle").EmitSignal(BaseButton.SignalName.Pressed);
            Require(Find<Control>("UnknownAct1").IsVisibleInTree() && page.FindChild("UnknownAct2", true, false) is null,
                "Act 1 keeps just its own room strip when details close");
            Require(page.FindChild("UnknownCount1", true, false) is null && Find<Button>("Unknown1_1").IsVisibleInTree(),
                "first Act glance follows the map even when zero visits were used for a later Act");
            var tabs = Find<Godot.HBoxContainer>("PredictorPages");
            tabs.GetChild<Godot.Button>(1).EmitSignal(Godot.BaseButton.SignalName.Pressed);
            Require(Find<Control>("UnknownAct1").IsVisibleInTree() && Find<Control>("UnknownAct2").IsVisibleInTree() &&
                page.FindChild("UnknownAct3", true, false) is null, "Act 2 retains the first Act premise without a third row");
            Require(Find<OptionButton>("UnknownCount1").Selected == 1 && page.FindChild("Unknown1_1", true, false) is null,
                "Act 2 remembers the zero-visit premise");
            var toggle = Find<Godot.CheckButton>("SpoilsMapToggle");
            toggle.ButtonPressed = true;
            Require(Find<Godot.CheckButton>("SpoilsMapToggle").ButtonPressed, "Act 2 Spoils preview toggled");
            Find<Godot.CheckButton>("SpoilsMapToggle").ButtonPressed = false;
            RouteNotebookChecks.Run(page, seed);
            controller.ClearSeedLibraryOverrides();
            ShowUnknownSequence(page);
            Juzu().ButtonPressed = true;
            CheckJuzu(page, controller, workspace, runtime, seed);
            controller.SetPartyDraft(null);
            string otherSeed = seed == "000000000000" ? "000000000001" : "000000000000";
            page.SetSeedText(otherSeed, commit: true);
            controller.AnalyzeCurrentDraft();
            ShowUnknownSequence(page);
            Require(page.LastFacts!.CanonicalSeed == otherSeed && !Juzu().ButtonPressed, "a different offline seed starts with the bracelet off");
            page.SetSeedText(seed, commit: true);
            controller.AnalyzeCurrentDraft();
            ShowUnknownSequence(page);
            Require(page.LastFacts!.CanonicalSeed == seed && !Juzu().ButtonPressed, "a new seed clears the old offline assumption");
            Console.WriteLine("UNKNOWN_SERIES_UI_PASS rows=3 toggle=on/off priorActCount=0 scrollbar=reserved");
        }
        finally { page.Free(); tooltip.Free(); }
        return 0;
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void PrepareMaps(AnalysisPage page)
    {
        for (int act = 1; act <= 3; act++)
        {
            var key = typeof(AnalysisPage).GetMethod("OverviewActKey", Private)!.Invoke(page, [act]);
            var map = (Task)typeof(AnalysisPage).GetMethod("GetOverviewMap", Private)!.Invoke(page, [act, key, CancellationToken.None])!;
            map.GetAwaiter().GetResult();
        }
    }

    private static void ShowUnknownSequence(AnalysisPage page)
    {
        PrepareMaps(page);
        ((HBoxContainer)page.FindChild("PredictorPages", true, false)).GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed);
        typeof(AnalysisPage).GetMethod("RenderWorkbench", Private)!.Invoke(page, null);
        if (!((Control)page.FindChild("UnknownJuzuToggle", true, false)).IsVisibleInTree())
            ((Button)page.FindChild("UnknownSequenceToggle", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void CheckJuzu(AnalysisPage page, AnalysisPageController controller, SearchWorkspace workspace,
        ModRuntimeSnapshot runtime, string seed)
    {
        CheckButton Toggle() => (CheckButton)page.FindChild("UnknownJuzuToggle", true, false);
        Button Room(int ordinal) => (Button)page.FindChild($"Unknown1_{ordinal}", true, false);
        foreach (int count in new[] { 1, 2 })
        {
            var players = Enumerable.Range(1, count).Select(i => Player.CreateForNewRun<Ironclad>(UnlockState.all, (ulong)i)).ToArray();
            var run = NativeGameFixture.CreateRun(players, seed);
            run.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Unknown, RoomType.Treasure, null);
            // Make the next ordinary roll a guaranteed Monster unless the bracelet excludes it.
            run.Rng.UnknownMapPoint.NextFloat();
            run.Odds.UnknownMapPoint.MonsterOdds = 1;
            var saved = run.Rng.UnknownMapPoint.ToSerializable();
            var context = WorkspaceShell.CaptureRunPredictionContext(run, runtime.Detection.NormalizedVersion,
                runtime.Profile.ProfileId, players[0].NetId, workspace.PredictorContext);
            var holder = players[^1];
            var relic = ModelDb.Relic<JuzuBracelet>().ToMutable();
            controller.OpenRunPredictionContext(seed, context, LiveRunPredictionPremises.Capture(run));
            page.SyncLiveRoute(run);
            ShowUnknownSequence(page);
            var visits = (OptionButton)page.FindChild("UnknownCount1", true, false);
            visits.Select(0);
            visits.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
            Require(Toggle().IsVisibleInTree() && !Toggle().ButtonPressed && Toggle().Text.Contains("未持有") &&
                Room(2).AccessibilityName.Contains("普通战斗"), $"offline assumption does not enter a live run with {count} seat(s)");
            // A mod can connect rooms on the same floor. Preserve the observed
            // graph and history without using the forward-only route solver.
            var key = new RouteBookKey(seed, run.AscensionLevel, count, "observed-cross-link");
            var book = new RouteBook(key);
            var act = (ModelKey)typeof(AnalysisPage).GetMethod("OverviewActKey", Private)!.Invoke(page, [1])!;
            book.Seen[1] = new SeenAct(act.Serialized, 7, [
                new(new(3, 0), MapPointType.Ancient, false, [new(2, 1)]),
                new(new(2, 1), MapPointType.Unknown, false, [new(4, 1)]),
                new(new(4, 1), MapPointType.Monster, false, [new(3, 2)]),
                new(new(3, 2), MapPointType.Boss, false, [])
            ], [new(3, 0), new(2, 1)], []);
            void BindBook(RouteBook? value)
            {
                typeof(AnalysisPage).GetField("_liveRouteKey", Private)!.SetValue(page, value?.Key);
                typeof(AnalysisPage).GetField("_routeBook", Private)!.SetValue(page, value);
                typeof(AnalysisPage).GetMethod("InvalidateRouteMap", Private)!.Invoke(page, [1]);
                ShowUnknownSequence(page);
            }
            BindBook(book);
            Require(page.FindChild("Act1OverviewMap", true, false) is Ui.Components.VerticalMapView { ReadOnly: true } &&
                Room(1).Disabled && Room(2).AccessibilityName.Contains("普通战斗") &&
                page.FindChild("UnknownCount1", true, false) is null && page.FindChild("Unknown2_1", true, false) is null,
                "a horizontal edge preserves the live map, visits and next roll without inventing an Act 2 cursor");
            BindBook(null);
            holder.AddRelicInternal(relic, silent: true);
            page.SyncLiveRoute(run);
            Require(Toggle().IsVisibleInTree() && Toggle().ButtonPressed, $"active bracelet on seat {count}");
            Require(Room(1).Disabled && Room(1).AccessibilityName.Contains("宝箱") && !Room(1).GetNode<ColorRect>("ShopMark").Visible,
                "visited room read from run without a hypothetical shop mark");
            Require(!Room(2).AccessibilityName.Contains("普通战斗"), "live bracelet excludes Monster");
            Toggle().ButtonPressed = false;
            page.SyncLiveRoute(run);
            Require(!Toggle().ButtonPressed && Toggle().Text.Contains("已持有") && Room(2).AccessibilityName.Contains("普通战斗"),
                "manual preview survives refresh and uses current odds");
            Require(Room(1).AccessibilityName.Contains("宝箱"), "changing preview keeps visited result");
            page.Hide(); page.Show();
            Require(Toggle().ButtonPressed && !Room(2).AccessibilityName.Contains("普通战斗"), "reopening restores the observed bracelet");
            holder.RemoveRelicInternal(relic, silent: true);
            page.SyncLiveRoute(run);
            Require(!Toggle().ButtonPressed && Toggle().Text.Contains("未持有"), "loss refreshes in the same room");
            var wax = ModelDb.Relic<JuzuBracelet>().ToMutable();
            wax.IsWax = true;
            holder.AddRelicInternal(wax, silent: true);
            page.SyncLiveRoute(run);
            Require(Toggle().ButtonPressed, "pickup restores the observed state");
            holder.DeactivateHooks(); page.SyncLiveRoute(run);
            Require(!Toggle().ButtonPressed, "inactive teammate cannot apply the bracelet");
            holder.ActivateHooks(); page.SyncLiveRoute(run);
            Require(Toggle().ButtonPressed, "reactivated player contributes the bracelet");
            holder.MeltRelicInternal(wax); page.SyncLiveRoute(run);
            Require(!Toggle().ButtonPressed && Toggle().Text.Contains("当前未生效"), "a melted wax bracelet is owned but inactive");
            var after = run.Rng.UnknownMapPoint.ToSerializable();
            Require((saved.state0, saved.state1, saved.state2, saved.state3, saved.counter) ==
                (after.state0, after.state1, after.state2, after.state3, after.counter) && run.Odds.UnknownMapPoint.MonsterOdds == 1,
                "prediction leaves native RNG and odds unchanged");
            controller.ClearSeedLibraryOverrides();
            Require(Toggle().IsVisibleInTree() && Toggle().ButtonPressed && Toggle().Text == "假定持有佛珠手链",
                "leaving the bound run restores the same seed's offline assumption");
        }
        Console.WriteLine("UNKNOWN_SERIES_JUZU_PASS solo and remote teammate, actual history, cursor, manual preview, pickup/loss, offline");
    }

    private static void Require(bool value, string label) { if (!value) throw new InvalidOperationException(label); }
}
