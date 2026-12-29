using Godot;
using HarmonyLib;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using static RolltheSpire2.Search.Contracts.SeedSearchEnvironment;

namespace RolltheSpire2.Tests.FastSearch;

internal static class AnalysisEnvironmentChecks
{
    private static int _liveReads;
    private static void CountLiveRead() => _liveReads++;
    private static void ChangeLiveOptions(ref IEnumerable<EventOption> __result) => __result = __result.Take(1);

    public static async Task<int> RunAsync()
    {
        const string seed = "SE1KRNPV2VRM";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("AnalysisEnvironment", "0.115.0");
        string version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.Size = new(1600, 900);
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetProfessionalInterface(true, fromIntro: true);
        store.SetSearchEnvironment(Ordinary);
        store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        int checks = 0;
        void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("AnalysisEnvironment: " + detail);
            checks++;
        }
        T Field<T>(string name) => (T)AccessTools.Field(typeof(WorkspaceShell), name).GetValue(shell)!;
        T Named<T>(string name) where T : Node => shell.FindChild(name, true, false) as T ??
            throw new Exception("Missing " + name);
        async Task Settle()
        {
            for (int frame = 0; frame < 6; frame++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        void Select(string name, int index)
        {
            var option = Named<OptionButton>(name);
            Check(!option.Disabled, name + " disabled");
            option.Select(index);
            option.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
        }

        ModelKey[] roles = [BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Regent,
            BaseGameModelKeys.Characters.Necrobinder, BaseGameModelKeys.Characters.Silent];
        var owner = data.Party(roles, 10).Players[2];
        var offers = ModernNeowIdentityPredictor.PredictModernCore(seed, owner, runtime.Profile, true).RelicKeys;
        Console.WriteLine($"ANALYSIS_VANILLA version={version} seed={seed} p3={string.Join(",", offers)}");
        var draft = new WorkbenchSearchDraft(roles[0], 10, SearchQuery.Empty with
        {
            Players = roles.Select((_, seat) => new PlayerOfferQuery(seat, ModelKeySetFilter.Empty)
            {
                Conditions = seat == 2 ? SearchQuery.Empty with { NeowOfferWhitelist = new(offers.ToArray()) } : SearchQuery.Empty
            }).ToArray()
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
            Environment = Ordinary, UseFullUnlocks = true, Mode = WorldGameMode.Multiplayer,
            Players = roles.Select((role, seat) => new WorkbenchPlayerDraft(seat, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
        };
        var hooks = new Harmony("rt2.tests.analysis-environment");
        var getter = AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Models.Events.Neow), "AllPossibleOptions");
        var curses = AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Models.Events.Neow), "CurseOptions");
        try
        {
            var compiled = draft.Compile(runtime, out _);
            var search = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1));
            var plan = search.Plan ?? throw new InvalidOperationException(search.Issue);
            var hit = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed)).ToCandidate(plan, seed);
            Check(hit.ValidationDisposition == SearchDisposition.Match && hit.Party!.Players[2].Offers.SequenceEqual(offers),
                "P3 Exact " + hit.ValidationDisposition);
            var prepared = store.PrepareSearchStart(draft, plan, SeedLibraryContextCapture.ForSearch(draft, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(hit, plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            var row = store.ResultAction(store.DisplayResults.Single(r => r.Seed == seed));
            var frame = Field<QueryWorkbenchFrame>("_references");
            frame.ShowCurrentSessionResults();
            await Settle();
            var entry = frame.FindChildren("*", "Label", owned: false).Cast<Label>()
                .Single(l => l.Name == "ResultSeed" && (l.Text == seed || l.Text.StartsWith(seed + " · "))).GetParent();
            var analyze = entry.GetChildren().OfType<Button>()
                .Single(b => b.Text == JsonUiTextProvider.CreateUi13("en").Get("integration.analyze"));
            Check(analyze.IsVisibleInTree() && !analyze.Disabled, "workbench result");
            hooks.Patch(getter, prefix: new HarmonyMethod(typeof(AnalysisEnvironmentChecks), nameof(CountLiveRead)));
            hooks.Patch(curses, postfix: new HarmonyMethod(typeof(AnalysisEnvironmentChecks), nameof(ChangeLiveOptions)));
            _liveReads = 0;
            analyze.EmitSignal(BaseButton.SignalName.Pressed);
            var page = Field<AnalysisPage>("_predictor");
            var controller = Field<AnalysisPageController>("_predictorController");
            void CheckP3(string origin)
            {
                var ctx = controller.CaptureSeedLibraryContext();
                Check(page.EnvironmentMode == Ordinary && page.EnvironmentPicker.Selected == 0 &&
                    page.LastRequest is { PlayerSlotIndex: 2, PlayersCount: 4, Ascension: 10 } request &&
                    request.Character.CharacterKey == roles[2] && request.Authority.WorldSnapshotFingerprint == owner.WorldSnapshotFingerprint &&
                    request.Authority.EffectSnapshotFingerprint == owner.EffectSnapshotFingerprint &&
                    page.LastFacts!.Neow!.Choices.Select(c => c.RelicKey).SequenceEqual(offers), origin + " P3 seat, world, pools and opening");
                Check(ctx.SelectedSlot == 2 && ctx.SearchEnvironment == Ordinary && ctx.Players.Select(p => p.Character).SequenceEqual(roles)
                    && ctx.Players.All(p => p.UnlockSource == "AssumedFullyUnlocked" &&
                        JsonSerializer.Serialize(p.Unlocks) == JsonSerializer.Serialize(data.FullUnlocks())), origin + " full roster");
                Console.WriteLine($"ANALYSIS_P3 source={origin} seed={page.LastFacts!.CanonicalSeed} offers={string.Join(",", offers)}");
            }
            CheckP3("row");
            Check(_liveReads == 0, "opening an ordinary row queried live Neow");
            await Settle();
            await CheckScroll();
            Check(page.EnvironmentPicker.IsVisibleInTree() && page.EnvironmentPicker.Size.X > 100, "visible source control");
            Named<Button>("PredictorPartyConfiguration").EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            Check(Enumerable.Range(1, 4).All(i => Named<OptionButton>("PartyProgress" + i) is { Disabled: true, Selected: 0 }),
                "ordinary party cannot mix in profile progress");
            Named<Button>("ApplyPartyConfig").EmitSignal(BaseButton.SignalName.Pressed);
            CheckP3("party");
            var context = controller.CaptureSeedLibraryContext();
            var library = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            var bookmark = library.Save(seed, context, "P3");
            var saved = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []).GetAll().Single(e => e.Id == bookmark.Id);
            store.FlushPredictorContext();
            var disk = new SearchWorkspace(directory);
            Check(disk.PredictorFor(Ordinary)?.Party is { SelectedSlot: 2, SearchEnvironment: Ordinary } &&
                disk.PredictorContext.Party is null, "ordinary roster persists separately");
            var cleanRequest = page.LastRequest;
            _liveReads = 0;
            Select("PredictorEnvironment", 1);
            Check(store.SearchEnvironment == Compatible && page.EnvironmentMode == Compatible && _liveReads > 0 &&
                !ReferenceEquals(cleanRequest, page.LastRequest) && page.CurrentDraft.PlayerSlotIndex == 2, "compatible recompute");
            var liveRequest = page.LastRequest;
            var liveOffers = page.LastFacts!.Neow!.Choices.Select(c => c.RelicKey).ToArray();
            Console.WriteLine($"ANALYSIS_SYNTHETIC seed={seed} p3={string.Join(",", liveOffers)} reads={_liveReads}");
            Check(liveOffers.Length == 3 && !liveOffers.SequenceEqual(offers), "synthetic live menu differs");
            await Settle();
            Select("RunSearchEnvironment", 0);
            Check(store.SearchEnvironment == Ordinary && !ReferenceEquals(liveRequest, page.LastRequest), "search to prediction");
            CheckP3("return");
            Select("PredictorEnvironment", 1);
            string before = JsonSerializer.Serialize(frame.CaptureDraft().WithoutCapturedAuthority());
            string receipt = JsonSerializer.Serialize(row.Result);
            _liveReads = 0;
            controller.OpenSavedSearchResult(row.Result, source: draft);
            CheckP3("history");
            controller.OpenSeedLibraryEntry(saved);
            CheckP3("favorite");
            Check(_liveReads == 0 && store.SearchEnvironment == Compatible &&
                before == JsonSerializer.Serialize(frame.CaptureDraft().WithoutCapturedAuthority()) &&
                receipt == JsonSerializer.Serialize(row.Result), "record source isolated from current draft");
            Select("PredictorEnvironment", 1);
            Check(page.EnvironmentMode == Compatible && page.CurrentDraft.PlayerSlotIndex == 2, "leave record without changing preference");
            Select("PredictorEnvironment", 0);
            // A legacy bookmark without a source or a pickup carries only the
            // roster and progress. Do not inject today's vanilla-only options.
            controller.OpenSeedLibraryEntry(saved with { Context = context with
                { SearchEnvironment = null, Players = context.Players.Select(p => p with { Selection = null }).ToArray() } });
            Check(page.EnvironmentMode == Compatible && controller.CaptureSeedLibraryContext().SearchEnvironment is null,
                "legacy full progress does not imply vanilla");
            controller.OpenSeedLibraryEntry(saved);
            Named<HBoxContainer>("PredictorModeTabs").GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed);
            Check(page.LastRequest is { PlayersCount: 1 } && page.EnvironmentMode == Ordinary, "ordinary solo");
            var solo = controller.CaptureSeedLibraryContext();
            Check(solo.SearchEnvironment == Ordinary && solo.Players[0].UnlockSource == "AssumedFullyUnlocked", "manual source");
            var native = RunState.CreateForTest([Player.CreateForNewRun<Silent>(UnlockState.all, 1)], seed: seed);
            shell.OpenRunPrediction(native);
            Check(controller.HasLiveRunPredictionBinding && page.EnvironmentMode == Compatible && page.EnvironmentPicker.Disabled &&
                store.SearchEnvironment == Ordinary && controller.CaptureSeedLibraryContext().Players[0].UnlockSource == "CapturedRunSlot",
                "actual run stays live without changing the saved source");
            controller.OpenSeedLibraryEntry(saved);
            CheckP3("after-live");
            Check(!page.EnvironmentPicker.Disabled, "the live lock was released");
            await CheckUnavailable();
            Console.WriteLine($"ANALYSIS_ENVIRONMENT_PASS checks={checks} game={version}");
            return 0;
        }
        finally
        {
            hooks.Unpatch(curses, HarmonyPatchType.Postfix, hooks.Id);
            hooks.Unpatch(getter, HarmonyPatchType.Prefix, hooks.Id);
            shell.CleanupForTopLevelClose();
            scene.Free();
        }

        async Task CheckScroll()
        {
            var viewport = scene.GetViewport();
            viewport.NotifyMouseEntered();
            var tabs = Named<HBoxContainer>("PredictorPages");
            foreach (int tab in new[] { 1, 2, 0, 2, 1 })
                tabs.GetChild<Button>(tab).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var map = Named<Control>("Act2OverviewMap");
            for (int i = 0; i < 30 && !map.GetChildren().OfType<TextureRect>().Any(); i++) await Settle();
            await Settle();
            var scroll = Named<ScrollContainer>("PredictorMainScroll");
            var bar = scroll.GetVScrollBar();
            foreach (string detail in new[] { "UnknownSequenceToggle", "EventQueueExpand" })
            {
                if (bar.MaxValue > bar.Page + 1) break;
                if (shell.FindChild(detail, owned: false) is Button button && button.IsVisibleInTree())
                {
                    button.EmitSignal(BaseButton.SignalName.Pressed);
                    await Settle();
                }
            }
            Console.WriteLine($"SCROLL_LAYOUT map={map.IsVisibleInTree()} bar={bar.IsVisibleInTree()} offset={scroll.ScrollVertical} range={bar.MaxValue - bar.Page} window={tree.Root.Size}");
            Check(map.IsVisibleInTree() && bar.IsVisibleInTree() && bar.MaxValue > bar.Page + 1 &&
                scroll.ScrollVertical == 0, "second act needs a scrollable report at the top");
            var room = map.GetChildren().OfType<TextureRect>().First(c => c.IsVisibleInTree());
            var mapRect = map.GetGlobalRect();
            var roomRect = room.GetGlobalRect();
            async Task Wheel(Vector2 point, MouseButton direction)
            {
                viewport.PushInput(new InputEventMouseMotion { Position = point }, true);
                foreach (bool down in new[] { true, false })
                    viewport.PushInput(new InputEventMouseButton { Position = point,
                        ButtonIndex = direction, Pressed = down, Factor = 1 }, true);
                await Settle();
            }
            await Wheel(mapRect.GetCenter(), MouseButton.WheelDown);
            await Wheel(roomRect.GetCenter(), MouseButton.WheelDown);
            Check(scroll.ScrollVertical == 0 && mapRect.IsEqualApprox(map.GetGlobalRect()) &&
                roomRect.IsEqualApprox(room.GetGlobalRect()), "wheel over map or room moved the report or map");

            var track = bar.GetGlobalRect();
            var from = track.Position + new Vector2(track.Size.X / 2, 9 * shell.Scale.Y);
            var to = new Vector2(from.X, track.End.Y - 1);
            viewport.PushInput(new InputEventMouseMotion { Position = from }, true);
            viewport.PushInput(new InputEventMouseButton { Position = from, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left }, true);
            viewport.PushInput(new InputEventMouseMotion { Position = to, Relative = to - from, ButtonMask = MouseButtonMask.Left }, true);
            viewport.PushInput(new InputEventMouseButton { Position = to, ButtonIndex = MouseButton.Left, Pressed = false }, true);
            await Settle();
            Console.WriteLine($"SCROLL_ACT2 drag={bar.Value}/{bar.MaxValue - bar.Page} map={mapRect} track={track}");
            var last = Named<Control>("UnknownSequenceCard");
            Check(bar.Value >= bar.MaxValue - bar.Page - 1 && last.IsVisibleInTree() &&
                last.GetGlobalRect().End.Y <= scroll.GetGlobalRect().End.Y + 1,
                "cannot drag to the end of the report after rapid act switches");
            double bottom = bar.Value;
            await Wheel(scroll.GetGlobalRect().GetCenter(), MouseButton.WheelUp);
            Check(bar.Value < bottom && roomRect.IsEqualApprox(room.GetGlobalRect()),
                "wheel should move the report and leave the map still");
        }

        async Task CheckUnavailable()
        {
            var unknown = runtime with { Detection = new("0.115.99", "0.115.99", "beta", "MissingOrdinaryFixture", true, "") };
            var workspace = new SearchWorkspace(Path.Combine(directory, "unknown"), false);
            var icons = new ReflectionGameIconResolver("analysis-unavailable");
            using var pools = new NativeCharacterPoolIconProvider(icons);
            var tooltip = AnchoredTooltipHost.CreateDefault();
            scene.AddChild(tooltip);
            var page = new AnalysisPage(unknown, icons, pools, roles, tooltip);
            scene.AddChild(page);
            page.Size = new(1536, 772);
            var text = JsonUiTextProvider.CreatePredictorUi13("zh");
            page.ApplyLocalization(text, RuntimeGameContentNameResolver.Create("zh"));
            _liveReads = 0;
            var controller = new AnalysisPageController(page, unknown, new NullRuntimePredictionDiagnosticSink(),
                workspace, (_, _, _) => { });
            page.SetSeedText(seed, true);
            controller.AnalyzeCurrentDraft();
            bool Blocked() => page.LastFacts is null && page.LastRequest is null && !page.CanFavoriteVisibleSeed &&
                page.FindChildren("*", "Label", owned: false).OfType<Label>().Any(l => l.IsVisibleInTree() &&
                    l.Text == text.Get("predictor.environment.unavailable"));
            Check(Blocked() && _liveReads == 0 && page.EnvironmentPicker.Selected == 0, "unknown version never falls back");
            page.EnvironmentPicker.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            await Settle();
            Check(workspace.SearchEnvironment == Compatible && page.LastRequest?.OriginalSeed == seed && _liveReads > 0,
                "explicit live choice after unavailable snapshot");
            _liveReads = 0;
            workspace.SetSearchEnvironment(Ordinary);
            Check(Blocked() && _liveReads == 0 && page.CurrentDraft.RawSeed == seed, "switch clears stale facts without losing seed");
            page.Free();
            tooltip.Free();
        }
    }
}
