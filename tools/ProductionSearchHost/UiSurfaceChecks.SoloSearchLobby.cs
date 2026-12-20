using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Test;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    internal static async Task RunSoloSearchLobbyUiAsync(Node root, string output, string gamePack, bool checkOpeningGpu)
    {
        Directory.CreateDirectory(output);
        if (DisplayServer.GetName() == "headless" || !ProjectSettings.LoadResourcePack(gamePack, false))
            throw new InvalidOperationException("The solo lobby check needs a rendered host and its native PCK.");
        var detection = GameVersionDetector.DetectFromCandidates([Path.Combine(Path.GetDirectoryName(gamePack)!, "release_info.json")]);
        if (detection.NormalizedVersion is not ("0.114.0" or "0.115.0"))
            throw new InvalidOperationException("Use the 0.114.0 or 0.115.0 native lobby and its assets.");
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(NGame).Assembly);
        typeof(MegaCrit.Sts2.Core.Modding.ModManager).GetProperty("State")!.SetValue(null, MegaCrit.Sts2.Core.Modding.ModManagerState.Initialized);
        TestMode.IsOn = true;
        ModelDb.Init(); MegaCrit.Sts2.Core.Modding.AssemblyInfo.Init();
        MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache.Init(); ModelDb.InitIds();
        var save = new SaveManager(new MockGodotFileIo("user://solo-search-lobby-memory"), true);
        SaveManager.MockInstanceForTesting(save);
        save.InitSettingsDataForTest(); save.InitPrefsDataForTest(); save.InitProfileId(1); save.InitProgressData();
        save.SettingsSave.Language = "zhs"; LocManager.Initialize();
        TestMode.IsOn = false;
        if (!ReferenceEquals(SaveManager.Instance, save)) throw new InvalidOperationException("Isolated mock save was lost");
        RuntimeSnapshotThreadGuard.BindCurrentThread();
        var runtime = ModRuntimeSnapshot.NotInitialized with
        {
            Profile = RuntimeProfileRegistry.Select(detection), Detection = detection, Compatibility = RuntimeProfileRegistry.Resolve(detection)
        };
        var priorRuntime = ModRuntime.Snapshot;
        var priorGame = NGame.Instance;
        typeof(ModRuntime).GetProperty(nameof(ModRuntime.Snapshot))!.SetValue(null, runtime);
        var sharedWorkspace = SearchWorkspace.Open(OS.GetUserDataDir());
        sharedWorkspace.SetLanguageOverride("zh");

        root.GetWindow().Size = new(1600, 900);
        var viewport = new SubViewport { Size = new(1600, 900), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, HandleInputLocally = true };
        root.AddChild(viewport);
        viewport.NotifyMouseEntered();
        var game = new PanelOpenGameFixture { MouseFilter = Control.MouseFilterEnum.Ignore };
        var container = new NSceneContainer();
        var input = new NInputManager();
        var controller = new NControllerManager();
        var hotkeys = new NHotkeyManager();
        var patchNotes = new NPatchNotesScreen();
        var menu = new PanelOpenMenuFixture();
        var stack = new PanelOpenMenuStackFixture();
        var detached = new Node[] { container, input, controller, hotkeys, patchNotes };
        PanelOpenSet(game, nameof(NGame.RootSceneContainer), container);
        PanelOpenSet(input, nameof(NInputManager.ControllerManager), controller);
        PanelOpenSet(game, nameof(NGame.InputManager), input);
        PanelOpenSet(game, nameof(NGame.HotkeyManager), hotkeys);
        PanelOpenSet(menu, nameof(NMainMenu.SubmenuStack), stack);
        PanelOpenSet(menu, nameof(NMainMenu.PatchNotesScreen), patchNotes);
        PanelOpenSet(container, nameof(NSceneContainer.CurrentScene), menu);
        typeof(NGame).GetProperty(nameof(NGame.Instance))!.SetValue(null, game);
        viewport.AddChild(game); game.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        game.AddChild(menu); menu.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        menu.AddChild(stack); stack.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        stack.StackModified += () => AppShellHost.SyncMainMenuSurfaceVisibility(menu);

        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("SoloSearchLobbyUi: " + message);
            checks++;
            GD.Print("SOLO_SEARCH_LOBBY_UI " + message);
        }
        async Task Frames(int count = 3)
        {
            for (int n = 0; n < count; n++)
                await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        async Task Wait(Func<bool> condition, string message, ulong timeoutMs = 5_000)
        {
            // Lobby updates are polled by elapsed time, including when the host renders uncapped.
            ulong deadline = Time.GetTicksMsec() + timeoutMs;
            while (!condition() && Time.GetTicksMsec() < deadline) await Frames(1);
            Check(condition(), message);
        }
        async Task Click(Control control)
        {
            Check(control.IsVisibleInTree(), $"pointer target {control.Name} is on the native viewport");
            PanelOpenClick(viewport, control);
            await Frames();
        }
        T Named<T>(Node owner, string name) where T : Node => owner.FindChild(name, owned: false) is T result
            ? result : throw new InvalidOperationException("Expected " + name);
        async Task ChooseEnvironment(OptionButton picker, SeedSearchEnvironment environment)
        {
            await Click(picker);
            var popup = picker.GetPopup();
            Check(popup.Visible, "native environment dropdown opens from a pointer click");
            popup.EmitSignal(PopupMenu.SignalName.IndexPressed, picker.GetItemIndex((int)environment));
            popup.Hide();
            await Frames();
            Check(sharedWorkspace.SearchEnvironment == environment, "environment choice reaches the shared workspace");
        }

        StartRunLobby CreateLobby(NSubmenu screen, bool custom, CharacterModel character, int ascension)
        {
            var listener = DispatchProxy.Create<IStartRunLobbyListener, SoloSearchLobbyListener>();
            var lobby = NativeRunFixture.Lobby(custom, new NetSingleplayerGameService(), listener, 1);
            var add = AccessTools.Method(typeof(StartRunLobby), "AddLocalHostPlayer");
            add.Invoke(lobby, [UnlockState.all, 10, 10]);
            AccessTools.Method(typeof(StartRunLobby), "SetLocalCharacter").Invoke(lobby, [character, false]);
            lobby.SyncAscensionChange(ascension);
            PanelOpenSet(screen, "_lobby", lobby);
            return lobby;
        }

        bool addedBackAction = !InputMap.HasAction("mega_pause_and_back");
        if (addedBackAction) InputMap.AddAction("mega_pause_and_back");
        try
        {
            var customScreen = new SoloSearchCustomScreen();
            var ordinaryScreen = new SoloSearchStandardScreen();
            stack.AddChild(customScreen); customScreen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); customScreen.Hide();
            stack.AddChild(ordinaryScreen); ordinaryScreen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); ordinaryScreen.Hide();
            AppShellHost.EnsureAttached(menu, runtime);
            var entry = menu.GetNode<AppShellHostRoot>("RolltheSpire2_WorkspaceLauncherRoot");
            var launcher = (Button)PanelOpenField(entry, "_launcher")!;
            async Task<QueryWorkbenchFrame> OpenFrom(Node expectedParent)
            {
                await Wait(() => ReferenceEquals(launcher.GetParent(), expectedParent) && launcher.IsVisibleInTree() &&
                    !launcher.Disabled, "RT2 launcher follows the active native entry");
                await Click(launcher);
                await Wait(() => stack.Peek() is Rt2TopLevelSubmenu { Visible: true }, "real pointer opens RT2 through native stack Push");
                return Named<QueryWorkbenchFrame>(stack.Peek()!, "QueryWorkbenchFrame");
            }
            async Task CloseFromRt2()
            {
                var submenu = (Rt2TopLevelSubmenu)stack.Peek()!;
                var shell = (WorkspaceShell)PanelOpenField(submenu, "_shell")!;
                await Click(shell.CloseButton);
                await Wait(() => stack.Peek() != submenu, "RT2 close returns to the native stack");
            }

            var nativeVintage = ModelDb.Modifier<Vintage>().ToMutable();
            var custom = CreateLobby(customScreen, true, ModelDb.Character<Silent>(), 3);
            custom.SetModifiers([nativeVintage]);
            stack.Push(customScreen);
            var frame = await OpenFrom(customScreen);
            var shell = (WorkspaceShell)PanelOpenField(stack.Peek()!, "_shell")!;
            await Click(Named<Button>(shell, "ChooseSimple"));
            Check(shell.IntroFocus is null && sharedWorkspace.Preferences.SearchModeIntroSeen,
                "first launch accepts Simple before interacting with the environment selector");
            Check(shell.FindChild("FirstSearchEnvironment", owned: false) is null &&
                !sharedWorkspace.ProfessionalInterface && sharedWorkspace.SearchEnvironment == SeedSearchEnvironment.Ordinary,
                "first launch goes directly to vanilla even in a Vintage lobby");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "first-search-environment.png")) == Error.Ok,
                "first-run workbench rendered in Chinese");
            var ordinaryDraft = frame.CaptureDraft();
            Check(ordinaryDraft is { Environment: SeedSearchEnvironment.Ordinary, UseFullUnlocks: true,
                    Players.Count: 0, Query.CustomRun.Modifiers: [{ Id: "VINTAGE" }], SoloLobbyUnlocks: null } &&
                (ordinaryDraft.Character.Entry, ordinaryDraft.Ascension) == ("SILENT", 3) &&
                Named<Button>(frame, "SearchRunConfigurationEntry").IsVisibleInTree(),
                "ordinary solo reads the lobby character, ascension and Vintage without lobby progress");

            await Click(Named<Button>(frame, "OpenSearchSettings"));
            Check(Named<OptionButton>(frame, "RunSearchEnvironment").IsVisibleInTree(), "simple exposes the environment selector");
            await Click(Named<Button>(shell, "FilterPro"));
            Check(sharedWorkspace.ProfessionalInterface && frame.CaptureDraft().Environment == SeedSearchEnvironment.Ordinary,
                "Pro retains the source");
            await ChooseEnvironment(Named<OptionButton>(frame, "RunSearchEnvironment"), SeedSearchEnvironment.Compatible);
            Check(frame.CurrentCustomRun?.Has("VINTAGE") == true && Named<OptionButton>(frame, "RunSearchEnvironment").IsVisibleInTree(),
                "switching from search settings reads compatible lobby inputs and retains the settings panel");
            var shellSettings = (Button)PanelOpenField(shell, "_settings")!;
            await Click(shellSettings);
            await AwaitPageReady(root, shell);
            await Wait(() => shell.FindChild("SettingsScroll", owned: false) is Control page && page.IsVisibleInTree(),
                "shared settings are visible");
            Check(shell.FindChild("SettingsSearchEnvironment", owned: false) is null, "one source selector");
            await Click(Named<Button>(shell, "SettingsBack"));
            var selector = Named<OptionButton>(frame, "RunSearchEnvironment");
            Check(selector.GetSelectedId() == (int)SeedSearchEnvironment.Compatible, "global settings retain live content");
            await ChooseEnvironment(selector, SeedSearchEnvironment.Ordinary);
            Check(frame.CurrentCustomRun?.Has("VINTAGE") == true, "returning to vanilla keeps Vintage");
            await ChooseEnvironment(Named<OptionButton>(frame, "RunSearchEnvironment"), SeedSearchEnvironment.Compatible);
            Check(new SearchWorkspace(OS.GetUserDataDir(), false) is { HasChosenSearchEnvironment: true,
                    SearchEnvironment: SeedSearchEnvironment.Compatible },
                "the selected mode reopens from the on-disk preferences");
            await Click(Named<Button>(frame, "OpenSearchSettings"));
            var analysisTab = (Button)PanelOpenField(shell, "_analysis")!;
            var searchTab = (Button)PanelOpenField(shell, "_search")!;
            custom.SetModifiers([ModelDb.Modifier<Draft>().ToMutable()]);
            await Click(analysisTab);
            await Wait(() => PanelOpenField(shell, "_predictor") is AnalysisPage { Visible: true } opening &&
                opening.OpeningConfiguration?.Has("DRAFT") == true,
                "seed information reads Draft directly from the solo lobby");
            var prediction = (AnalysisPage)PanelOpenField(shell, "_predictor")!;
            var inputBar = PanelOpenField(prediction, "_requestBar")!;
            var seedField = (LineEdit)PanelOpenField(inputBar, "_seedInput")!;
            seedField.Text = "4CP88N3L2EHD";
            seedField.EmitSignal(LineEdit.SignalName.TextChanged, seedField.Text);
            await Wait(() => prediction.LastFacts?.CanonicalSeed == seedField.Text &&
                prediction.FindChild("CustomOpeningDRAFT", owned: false) is Control,
                "entering a seed opens the custom deal");
            var rounds = Named<Control>(prediction, "CustomOpeningDRAFT");
            Check(Enumerable.Range(1, 10).All(i => Named<GridContainer>(rounds, $"Round{i}").GetChildCount() == 3),
                "Draft displays all ten ordered rounds of three cards");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "prediction-draft.png")) == Error.Ok,
                "solo Draft prediction rendered");
            await Click(searchTab);
            custom.SetModifiers([ModelDb.Modifier<SealedDeck>().ToMutable(), ModelDb.Modifier<Specialized>().ToMutable(),
                ModelDb.Modifier<AllStar>().ToMutable()]);
            await Click(analysisTab);
            await Wait(() => prediction.FindChild("CustomOpeningSEALED_DECK", owned: false) != null, "new lobby modifiers replace Draft on re-entry");
            int CardsIn(string id) => Named<GridContainer>(Named<Control>(prediction, "CustomOpening" + id), "Cards").GetChildCount();
            Check(CardsIn("SEALED_DECK") == 30 && CardsIn("SPECIALIZED") == 1 && CardsIn("ALL_STAR") == 5 &&
                prediction.FindChild("CustomOpeningDRAFT", owned: false) == null,
                "Sealed Deck shows thirty choices with Specialized and All Star in their own sections");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "prediction-sealed.png")) == Error.Ok,
                "sealed prediction rendered");
            await Click(searchTab);
            var net = DispatchProxy.Create<INetHostGameService, PartyPhase1Checks.EntryNetProxy>();
            var partyLobby = NativeRunFixture.Lobby(true, net, DispatchProxy.Create<IStartRunLobbyListener, SoloSearchLobbyListener>(), 2);
            partyLobby.Players.Add(new() { id = 2, slotId = 0, character = ModelDb.Character<Ironclad>(), unlockState = UnlockState.all.ToSerializable() });
            partyLobby.Players.Add(new() { id = 1, slotId = 1, character = ModelDb.Character<Silent>(), unlockState = UnlockState.all.ToSerializable() });
            partyLobby.SetModifiers([ModelDb.Modifier<Insanity>().ToMutable()]);
            PanelOpenSet(customScreen, "_lobby", partyLobby);
            await Click(analysisTab);
            await Wait(() => prediction.LastRequest is { PlayerSlotIndex: 1, PlayersCount: 2 } &&
                prediction.FindChild("CustomOpeningINSANITY", owned: false) != null, "party analysis starts on the local second seat");
            Check(CardsIn("INSANITY") == 30, "Insanity displays all thirty cards");
            var seatPicker = Named<OptionButton>(prediction, "PredictorPlayer");
            var guestCards = Named<Control>(prediction, "CustomOpeningINSANITY").FindChildren("*", "Label", owned: false)
                .Cast<Label>().Select(label => label.Text).ToArray();
            seatPicker.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
            await Wait(() => prediction.LastRequest is { PlayerSlotIndex: 0, PlayersCount: 2 }, "switching seat recomputes the deal");
            Check(CardsIn("INSANITY") == 30 && !guestCards.SequenceEqual(Named<Control>(prediction, "CustomOpeningINSANITY")
                .FindChildren("*", "Label", owned: false).Cast<Label>().Select(label => label.Text)), "both seats show their own character cards");
            await Click(searchTab);
            var remote = partyLobby.Players[0];
            var unread = remote;
            unread.unlockState = null!;
            partyLobby.Players[0] = unread;
            partyLobby.SetModifiers([ModelDb.Modifier<Vintage>().ToMutable()]);
            await Click(analysisTab);
            await Wait(() => prediction.LastRequest is { PlayersCount: 2, PlayerSlotIndex: 1 } &&
                prediction.OpeningConfiguration?.Has("VINTAGE") == true &&
                prediction.FindChild("CustomOpeningINSANITY", owned: false) == null &&
                Named<Label>(prediction, "LiveRunPredictionScope").Text.Contains("P1"),
                "Vintage keeps the local second seat and discloses unread P1 while waiting for progress");
            partyLobby.Players[0] = remote;
            await Wait(() => !Named<Label>(prediction, "LiveRunPredictionScope").Text.Contains("P1") &&
                prediction.LastRequest is { PlayersCount: 2, PlayerSlotIndex: 1 },
                "late remote progress refreshes the same Vintage preview");
            await Click(searchTab);
            PanelOpenSet(customScreen, "_lobby", custom);
            custom.SetModifiers([nativeVintage]);
            await Click(analysisTab);
            await Wait(() => prediction.LastRequest is { PlayersCount: 1, Ascension: 3 } &&
                prediction.OpeningConfiguration?.Has("VINTAGE") == true &&
                prediction.FindChild("CustomBattleRewards", owned: false) is Control { Visible: true } &&
                prediction.FindChild("OpeningBattleRewards", owned: false) == null,
                "solo Vintage displays custom battle rewards even though it deals no opening cards");
            var clasp = RuntimeGameContentNameResolver.Create("zh").Resolve(new("RELIC", "CLOAK_CLASP"), GameContentKind.Relic);
            Check(Named<Control>(prediction, "Battle1Outcome").FindChildren("*", "Label", owned: false)
                .OfType<Label>().Any(label => label.IsVisibleInTree() && label.Text == clasp),
                "the first Vintage battle shows Cloak Clasp on 4CP88N3L2EHD");
            await Click(searchTab);
            await CloseFromRt2();
            PanelOpenSet(customScreen, "_lobby", null);
            frame = await OpenFrom(customScreen);
            Check(customScreen.Lobby is null && frame.CaptureDraft().Query.CustomRun is null &&
                frame.FindChild("SearchRunConfiguration", owned: false) is null,
                "a native custom screen can open RT2 before its lobby exists, with configuration collapsed");
            await Click(Named<Button>(frame, "SearchRunConfigurationEntry"));
            Check(Named<Button>(frame, "PartyReadLobby").Disabled,
                "manual configuration can open while the lobby data is pending");
            custom = CreateLobby(customScreen, true, ModelDb.Character<Silent>(), 3);
            custom.SetModifiers([nativeVintage]);
            await Wait(() => frame.CurrentCustomRun?.Has("VINTAGE") == true &&
                !Named<Button>(frame, "PartyReadLobby").Disabled,
                "normal Godot frame polling adopts and reads the late native lobby without reopening or clicking Read");
            PanelOpenSet(custom, nameof(custom.GameMode), Enum.Parse<GameMode>("Blitz"));
            await Wait(() => frame.CurrentCustomRun?.BaseMode == "Blitz", "the workbench retains the actual Blitz lobby mode");
            var baseMode = Named<OptionButton>(frame, "SearchCustomBaseMode");
            await Click(baseMode);
            var modeMenu = baseMode.GetPopup();
            Check(modeMenu.Visible && modeMenu.ItemCount == 2 && modeMenu.GetItemText(0) == "标准" &&
                modeMenu.GetItemText(1) == "恐惧" && baseMode.Selected == -1 && baseMode.Text == "极速",
                "Blitz is displayed for the observed lobby but absent from the manual choices");
            modeMenu.EmitSignal(PopupMenu.SignalName.IndexPressed, 0);
            modeMenu.Hide();
            await Frames();
            Check(frame.CurrentCustomRun is { BaseMode: "Standard" } manual && manual.Has("VINTAGE"),
                "choosing Standard from the Blitz readout preserves the lobby modifiers");
            PanelOpenSet(custom, nameof(custom.GameMode), GameMode.Standard);
            await Click(Named<Button>(frame, "PartyReadLobby"));
            await Click(Named<Button>(frame, "CloseSearchRunConfiguration"));
            var initial = frame.CaptureDraft();
            Check(initial is { Players.Count: 0, Character.Entry: "SILENT", Ascension: 3,
                Query.CustomRun.BaseMode: "Standard", SoloLobbyUnlocks: not null } &&
                initial.Query.CustomRun.Modifiers is [{ Id: "VINTAGE" }] &&
                JsonSerializer.Serialize(initial.SoloLobbyUnlocks) == JsonSerializer.Serialize(custom.LocalPlayer.unlockState),
                "solo custom entry automatically reads native Vintage, character, ascension and unlocks");
            Check(LobbyUnlockReadout.ConnectedLobby(customScreen) is null &&
                LobbyUnlockReadout.Find(customScreen) is null,
                "the existing multiplayer-only lookups do not bind the solo lobby as a table");
            var frozen = SearchWorkspace.Open(OS.GetUserDataDir());
            if (checkOpeningGpu)
            {
                AccessTools.Method(typeof(StartRunLobby), "SetLocalCharacter").Invoke(custom, [ModelDb.Character<Ironclad>(), false]);
                custom.SyncAscensionChange(10);
                custom.SetModifiers([ModelDb.Modifier<Draft>().ToMutable()]);
                await Wait(() => frame.CurrentCustomRun?.Has("DRAFT") == true && frame.CaptureDraft().Character.Entry == "IRONCLAD",
                    "the workbench reads Draft and Ironclad from the custom lobby");
                var request = frame.CaptureDraft();
                string[] cards = ["DISMANTLE", "MOLTEN_FIST", "SWORD_BOOMERANG", "BATTLE_TRANCE", "SETUP_STRIKE",
                    "TREMBLE", "ANGER", "CINDER", "CRUELTY", "TWIN_STRIKE"];
                frame.RestoreDraft(request with { NeowEditor = null, Query = RolltheSpire2.Search.Semantics.SearchQuery.Empty with {
                    CustomRun = request.Query.CustomRun, CustomOpeningCardGoals = [new("DRAFT", false,
                        cards.Select(c => new RolltheSpire2.Search.Semantics.CustomOpeningCardMinimum(new("CARD", c), 1)).ToArray())] } });
                Check(frozen.TrySetPersistentOrigin("EBXGDQUHD09N", out _, out _), "start before the historical ten-card Draft");
                // This button stops after one hit. Verify in ordinal order when checking a particular first seed.
                frozen.SetSearchWorkerBudget(1);
                ((SpinBox)PanelOpenField(frame, "_targetCount")!).Value = 1;
                await Click(Named<Button>(frame, "StartSearch"));
                await Wait(() => frozen.Runtime.SessionResults.Count == 1 && !frozen.Runtime.Receiving,
                    "Start Search delivers the ten-card result", timeoutMs: 60_000);
                var result = frozen.Runtime.SessionResults.Single();
                var groups = (result.CustomOpening ?? []).Where(g => g.Source == "DRAFT").ToArray();
                Check(result.Seed == "EBXGDQUHD09X" && !result.IsUnverified && groups.Length == 10 &&
                    groups.All(g => g.Taken.Length == 1 && g.Offered!.Contains(g.Taken[0])) &&
                    cards.ToHashSet().SetEquals(groups.Select(g => g.Taken[0])),
                    "all ten requested cards can be taken in distinct rounds on the delivered seed");
                ProductionSearchReplay.FlushHostOnMainThread();
                using var log = new StreamReader(File.Open(RuntimeLog.CurrentLogPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite));
                Check(log.ReadToEnd().Contains("physicalExecutionSummary=true;key=CustomOpeningCards|", StringComparison.Ordinal),
                    "the workbench dispatched the opening filter on the GPU");
                GD.Print($"CUSTOM_OPENING_GPU_WORKBENCH_PASS seed={result.Seed}");
                return;
            }
            frozen.SaveWorkbench(initial);
            Check(JsonSerializer.Serialize(frozen.LoadWorkbench()?.SoloLobbyUnlocks) == JsonSerializer.Serialize(initial.SoloLobbyUnlocks) &&
                initial.ToPresetIntent().SoloLobbyUnlocks is null,
                "the frozen request retains solo lobby unlocks and editable presets do not carry the account snapshot");
            var boundPreset = (WorkbenchSearchDraft)AccessTools.Method(typeof(QueryWorkbenchFrame), "BindPresetEnvironment")
                .Invoke(frame, [initial.ToPresetIntent(), null])!;
            Check(JsonSerializer.Serialize(boundPreset.SoloLobbyUnlocks) == JsonSerializer.Serialize(initial.SoloLobbyUnlocks),
                "loading a portable solo preset binds the currently available lobby unlocks anew");
            _ = initial.Compile(runtime, out var compiledAuthority);
            var nativeAuthority = RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(runtime.Profile,
                ProfileSeedGenerator.CreateProbeSeed(runtime.Profile), CharacterIdentity.FromKey(initial.Character),
                custom.Ascension, runtime.Detection.DisplayVersion, predictionGameMode: WorldGameMode.Singleplayer,
                predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest,
                explicitUnlockState: UnlockState.FromSerializable(custom.LocalPlayer.unlockState));
            Check(compiledAuthority.UnlockSnapshotFingerprint == nativeAuthority.UnlockSnapshotFingerprint,
                "ordinary search compilation uses the same unlock authority as the native solo lobby");

            await Click(Named<Button>(frame, "SearchCategory_combat"));
            Check(Named<Control>(frame, "CombatRelicSpecificMode").IsVisibleInTree(),
                "the auto-read Vintage config shows relic targets in the live battle rewards page");
            await Click(Named<Button>(frame, "SearchRunConfigurationEntry"));
            Check(!Named<Button>(frame, "PartyReadLobby").Disabled &&
                Named<CheckBox>(frame, "SearchModifier_VINTAGE").ButtonPressed,
                "the live solo panel has an enabled reread and checks the modifier it observed");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var closeConfig = Named<Button>(frame, "CloseSearchRunConfiguration");
            Check(closeConfig.Size.X >= 64 && closeConfig.GetThemeFont("font").GetStringSize(closeConfig.Text,
                fontSize: closeConfig.GetThemeFontSize("font_size")).X < closeConfig.Size.X,
                "the configuration close button fits its localized label");
            string screenshot = Path.Combine(output, "solo-vintage-battle-rewards.png");
            Check(viewport.GetTexture().GetImage().SavePng(screenshot) == Error.Ok, "rendered solo Vintage battle page saved");
            await Click(closeConfig);
            Check(frame.FindChild("SearchRunConfiguration", owned: false) is null,
                "the configuration panel closes through its own visible control");
            await Click(Named<Button>(frame, "SearchCategory_ancient"));
            await Click(Named<Button>(frame, "AncientEligibilityToggle"));
            var ancientSettings = Named<Control>(frame, "AncientMatchingSettings");
            var modesTop = Named<Button>(ancientSettings, "AncientModeBasic").Position.Y;
            // Vanilla always meets Touch of Orobas. Its default is hidden there only.
            int expectedOptions = compiledAuthority.IsVanilla && initial.AncientPremises.OrobasTouchOfOrobasConditionMet ? 7 : 8;
            int visibleOptions = ancientSettings.GetChildren().OfType<Button>().Count(button =>
                button.IsVisibleInTree() && button.Position.Y > 0 && button.Position.Y < modesTop);
            Check(visibleOptions == expectedOptions,
                $"editable eligibility options above the matching modes: {visibleOptions}/{expectedOptions}");
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "ancient-eligibility.png")) == Error.Ok,
                "expanded Ancient eligibility saved from the same workspace");
            await Click(Named<Button>(frame, "SearchCategory_combat"));
            await Click(Named<Button>(frame, "SearchRunConfigurationEntry"));

            var vintageToggle = Named<CheckBox>(frame, "SearchModifier_VINTAGE");
            // The last modifier is inside the scroll view. Reach it before sending the pointer event.
            Named<ScrollContainer>(frame, "SearchCustomModifiers").EnsureControlVisible(vintageToggle);
            await Frames();
            await Click(vintageToggle);
            Check(frame.CurrentCustomRun is { Modifiers.Length: 0 } &&
                Named<Control>(frame, "CombatCardSpecificMode").IsVisibleInTree(),
                "manual uncheck immediately restores normal battle card targets");
            custom.SetModifiers([]);
            custom.SetModifiers([nativeVintage]);
            custom.SyncAscensionChange(5);
            frame._Process(1);
            await Click(Named<Button>(frame, "SearchCategory_map"));
            await Click(Named<Button>(frame, "SearchCategory_combat"));
            Check(frame.CaptureDraft() is { Ascension: 3, Query.CustomRun.Modifiers.Length: 0 } &&
                Named<Control>(frame, "CombatCardSpecificMode").IsVisibleInTree(),
                "manual solo settings survive native updates and switching condition pages");
            await Click(Named<Button>(frame, "CloseSearchRunConfiguration"));
            await Click(Named<Button>(frame, "OpenSearchSettings"));
            await ChooseEnvironment(Named<OptionButton>(frame, "RunSearchEnvironment"), SeedSearchEnvironment.Ordinary);
            await ChooseEnvironment(Named<OptionButton>(frame, "RunSearchEnvironment"), SeedSearchEnvironment.Compatible);
            Check(frame.CaptureDraft() is { Ascension: 3, Query.CustomRun.Modifiers.Length: 0 },
                "returning to a manually edited environment restores its same-opening settings without rereading");
            await Click(Named<Button>(frame, "OpenSearchSettings"));
            await CloseFromRt2();
            frame = await OpenFrom(customScreen);
            Check(frame.CaptureDraft() is { Ascension: 5, Query.CustomRun.Modifiers: [{ Id: "VINTAGE" }] } &&
                Named<Control>(frame, "CombatRelicSpecificMode").IsVisibleInTree(),
                "reopening the same solo lobby reads its current ascension and Vintage reward mode automatically");

            // Both modes retain their own inputs even while a lobby is the active source.
            await Click(Named<Button>(frame, "SearchMode1"));
            Check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun: null, SoloLobbyUnlocks: null },
                "opening a solo lobby did not modify the manual multiplayer context");
            var readLobby = Named<Button>(frame, "SearchRunConfigurationEntry");
            bool readPressed = false;
            readLobby.Pressed += () => readPressed = true;
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "multiplayer-read-lobby.png"));
            await Click(readLobby);
            var updated = frame.CaptureDraft();
            Check(readPressed, "native pointer activates the multiplayer lobby button");
            Check(updated is { Players.Count: 0, Ascension: 5, Query.CustomRun.Modifiers: [{ Id: "VINTAGE" }] } &&
                Named<Control>(frame, "CombatRelicSpecificMode").IsVisibleInTree(),
                $"reread returns to the native solo setup; seats={updated.Players.Count}, ascension={updated.Ascension}, modifier={updated.Query.CustomRun?.Modifiers.FirstOrDefault()?.Id}");

            var nativeService = (NetSingleplayerGameService)custom.NetService;
            nativeService.Disconnect(NetError.Quit);
            frame._Process(1);
            Check(nativeService.IsConnected && !Named<Button>(frame, "PartyReadLobby").Disabled,
                "native single-player Disconnect is a no-op and does not expire the current screen");
            AccessTools.Method(typeof(NetSingleplayerGameService), "SimulateConnectionLost").Invoke(nativeService,
                [new NetErrorInfo(NetError.HostAbandoned, false)]);
            frame._Process(1);
            Check(nativeService.IsConnected && Named<Button>(frame, "PartyReadLobby").Disabled &&
                frame.CaptureDraft().Query.CustomRun?.Has("VINTAGE") == true,
                "native Disconnected event prevents reread although IsConnected remains true");

            custom = CreateLobby(customScreen, true, ModelDb.Character<Silent>(), 7);
            custom.SetModifiers([nativeVintage]);
            await Wait(() => frame.CaptureDraft().Ascension == 7 && !Named<Button>(frame, "PartyReadLobby").Disabled,
                "the same screen can supply a new native lobby after disconnect");
            AccessTools.Method(typeof(NetSingleplayerGameService), "SimulateConnectionLost").Invoke(nativeService,
                [new NetErrorInfo(NetError.HostAbandoned, false)]);
            Check(!Named<Button>(frame, "PartyReadLobby").Disabled, "old lobby disconnect cannot invalidate its replacement");

            custom.SetModifiers([]);
            await Wait(() => frame.CurrentCustomRun is { Modifiers.Length: 0 },
                "removing the last native modifier during an open workspace updates the conditions");
            Check(Named<Button>(frame, "PartyReadLobby").IsVisibleInTree(), "live updates retain the manually opened panel");
            await CloseFromRt2();
            frame = await OpenFrom(customScreen);
            Check(frame.CurrentCustomRun is { Modifiers.Length: 0 } &&
                frame.FindChild("SearchRunConfiguration", owned: false) is null,
                "reopening an empty custom lobby collapses the previously open configuration");
            await Click(Named<Button>(frame, "SearchRunConfigurationEntry"));
            Check(!Named<CheckButton>(frame, "SearchCustomRunEnabled").ButtonPressed,
                "an empty standard lobby opens the ordinary configuration");
            await Click(Named<Button>(frame, "SearchCategory_map"));
            await Click(Named<Button>(frame, "SearchCategory_combat"));
            Check(Named<Button>(frame, "PartyReadLobby").IsVisibleInTree(),
                "the configuration can be opened manually and stays open across condition pages");

            await CloseFromRt2();
            stack.Pop();
            Check(customScreen.Lobby is null && LobbyUnlockReadout.SearchEntryLobby(customScreen) is null,
                "native lobby cleanup invalidates the original screen source");
            frame = await OpenFrom(entry);
            Check(frame.CaptureDraft() is { SoloLobbyUnlocks: null, Query.CustomRun: null } &&
                Named<Button>(frame, "PartyReadLobby").Disabled && Named<Control>(frame, "CombatCardSpecificMode").IsVisibleInTree(),
                "opening from the main menu after lobby exit restores ordinary reward mode");
            await Click(Named<CheckButton>(frame, "SearchCustomRunEnabled"));
            Check(frame.CurrentCustomRun is { Modifiers.Length: 0 } && Named<ScrollContainer>(frame, "SearchCustomModifiers").IsVisibleInTree(),
                "custom mode can be configured without a lobby and its modifier list is visible");
            await CloseFromRt2();
            frame = await OpenFrom(entry);
            Check(frame.CurrentCustomRun is null && !Named<CheckButton>(frame, "SearchCustomRunEnabled").ButtonPressed,
                "opening again without a lobby clears even an empty manually enabled custom mode");
            await CloseFromRt2();
            var ordinary = CreateLobby(ordinaryScreen, false, ModelDb.Character<Ironclad>(), 2);
            stack.Push(ordinaryScreen);
            frame = await OpenFrom(ordinaryScreen);
            Check(frame.CaptureDraft() is { Players.Count: 0, Character.Entry: "IRONCLAD", Ascension: 2,
                Query.CustomRun: null, SoloLobbyUnlocks: not null } && !ordinary.Modifiers.Any() &&
                Named<Control>(frame, "CombatCardSpecificMode").IsVisibleInTree() &&
                frame.FindChild("SearchRunConfiguration", owned: false) is null,
                "ordinary native solo entry reads its character and ascension and collapses the former custom panel");

            var openingDraft = frame.CaptureDraft();
            frame.RestoreDraft(openingDraft with { Ascension = 10, NeowEditor = null, Query = openingDraft.Query with
            {
                OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones), CustomOpeningCardGoals = null,
                CustomRun = new("Standard", [new("SEALED_DECK")])
            } }, render: false);
            frame.Refresh("zh", RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13("zh"));
            await Frames();
            if (frame.FindChild("CloseSearchRunConfiguration", owned: false) is Button openConfig) await Click(openConfig);
            await Click(Named<Button>(frame, "SearchCategory_neow"));
            var openingPanel = Named<Control>(frame, "CustomOpeningGoals");
            void CheckCaption(Button button)
            {
                var width = button.GetThemeFont("font").GetStringSize(button.Text, fontSize: button.GetThemeFontSize("font_size")).X;
                Check(button.IsVisibleInTree() && button.Size.X >= width + button.GetThemeStylebox("normal").GetMinimumSize().X - 1 &&
                    openingPanel.GetGlobalRect().Encloses(button.GetGlobalRect()),
                    "the rendered opening action fits its full caption and remains inside the editor: " + button.Text);
            }
            var addCard = Named<Button>(frame, "CustomOpeningAddCard");
            CheckCaption(addCard);
            Check(frame.FindChild("CustomOpeningAddRare", owned: false) is null, "fresh opening has only named card targets");
            await PickTarget("暴走");
            Check(frame.CaptureDraft().ForNewSearch().Query is { OpeningRoute: null, CustomOpeningCardGoals: [{ Source: "SEALED_DECK", MinimumRare: 0 }] },
                "Sealed Deck applies its own goal independently from the dormant Bones search");
            await Click(Named<Button>(frame, "ClearCategoryConditions"));
            Check(frame.CaptureDraft().Query is { OpeningRoute: not null, CustomOpeningCardGoals: null },
                "clearing the custom opening keeps the ordinary Neow route");
            await Click(Named<Button>(frame, "UndoClearConditions"));
            Check(frame.CaptureDraft().Query is { OpeningRoute: not null, CustomOpeningCardGoals.Length: 1 },
                "undo restores the custom goal and keeps Neow");
            if (frame.FindChild("CloseSearchRunConfiguration", owned: false) is null)
                await Click(Named<Button>(frame, "SearchRunConfigurationEntry"));
            await Click(Named<CheckBox>(frame, "SearchModifier_SPECIALIZED"));
            await Click(Named<CheckBox>(frame, "SearchModifier_ALL_STAR"));
            Check(new[] { "SEALED_DECK", "SPECIALIZED", "ALL_STAR" }.All(s =>
                Named<Control>(frame, "OpeningSource_" + s).IsVisibleInTree()), "all three enabled sources have their own open section");
            async Task PickTarget(string name, bool capturePicker = false, Button? existing = null)
            {
                var sealedDeck = Named<Control>(frame, "OpeningSource_SEALED_DECK");
                await Click(existing ?? Named<Button>(sealedDeck, "CustomOpeningAddCard"));
                var picker = Named<Control>(viewport, "WorkbenchObjectPicker");
                if (capturePicker)
                {
                    await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "custom-opening-picker.png")) == Error.Ok,
                        "card picker rendered over the open configuration");
                }
                var search = picker.FindChildren("*", "LineEdit", owned: false).OfType<LineEdit>().Single();
                search.Text = name;
                search.EmitSignal(LineEdit.SignalName.TextChanged, name);
                await Frames();
                await Click(picker.FindChildren("*", "Button", owned: false).OfType<Button>().Single(b => b.AccessibilityName == name));
            }
            await PickTarget("暴走", capturePicker: true);
            await PickTarget("壁垒");
            var quantities = frame.CaptureDraft().ForNewSearch().Query.CustomOpeningCardGoals!.Single().Cards;
            Check(quantities.Any(c => c.Card.Entry == "RAMPAGE" && c.Minimum == 2) &&
                quantities.Any(c => c.Card.Entry == "BARRICADE" && c.Minimum == 1),
                "adding Rampage twice and Barricade once produces two independent minima");
            await Click(Named<Button>(frame, "CloseSearchRunConfiguration"));
            HFlowContainer CardTiles() => Named<HFlowContainer>(Named<Control>(frame, "OpeningSource_SEALED_DECK"), "OpeningCardTiles");
            string[] TileNames() => CardTiles().GetChildren().OfType<WorkspaceResultTile>().Select(tile => tile.GetChild<Button>(0).AccessibilityName).ToArray();
            Check(TileNames().SequenceEqual(["暴走", "暴走", "壁垒"]) && frame.FindChild("OpeningCombinedToggle", owned: false) is null,
                "three requested copies display as three tiles and each source stands alone");
            await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            Check(viewport.GetTexture().GetImage().SavePng(Path.Combine(output, "custom-opening-goals.png")) == Error.Ok,
                "rendered Sealed Deck, Specialized and All Star sections saved");
            await PickTarget("壁垒", existing: CardTiles().GetChild(1).GetChild<Button>(0));
            Check(TileNames().SequenceEqual(["暴走", "壁垒", "壁垒"]), "replacing one copy affects only one tile");
            var tile = CardTiles().GetChild<Control>(1);
            var center = tile.GetGlobalRect().GetCenter();
            viewport.PushInput(new InputEventMouseMotion { Position = center, GlobalPosition = center }, true);
            await Frames();
            await Click(tile.GetChild(1).GetChild<Button>(0));
            Check(TileNames().SequenceEqual(["暴走", "壁垒"]) && frame.CaptureDraft().ForNewSearch().Query
                .CustomOpeningCardGoals!.Single().Cards.All(c => c.Minimum == 1), "removing one copy keeps the other copy in the request");

            await CloseFromRt2();
            stack.Pop();
            Check(ordinaryScreen.Lobby is null && stack.Peek() is null, "the ordinary solo lobby closes normally");
            var unavailableWorkspace = new SearchWorkspace(Path.Combine(output, "missing-ordinary-version"), false);
            unavailableWorkspace.SaveWorkbench(ordinaryDraft with { Ascension = 4 });
            var preserved = JsonSerializer.Serialize(unavailableWorkspace.LoadWorkbench(SeedSearchEnvironment.Ordinary));
            var unavailableRuntime = runtime with { Detection = detection with { NormalizedVersion = "0.999.0" } };
            var unavailableFrame = new QueryWorkbenchFrame(unavailableRuntime, unavailableWorkspace);
            viewport.AddChild(unavailableFrame);
            unavailableFrame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            unavailableFrame.Refresh("zh", RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13("zh"));
            await Frames();
            Check(unavailableFrame.FindChild("OrdinarySearchUnavailable", owned: false) is Label &&
                Named<Button>(unavailableFrame, "StartSearch").Disabled,
                "missing vanilla data leaves a visible message and disables starting ordinary search");
            Named<Button>(unavailableFrame, "OpenSearchSettings").ButtonPressed = true;
            var unavailablePicker = Named<OptionButton>(unavailableFrame, "RunSearchEnvironment");
            unavailablePicker.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
            Check(unavailableWorkspace.SearchEnvironment == SeedSearchEnvironment.Compatible &&
                unavailableFrame.FindChild("OrdinarySearchUnavailable", owned: false) is null &&
                JsonSerializer.Serialize(unavailableWorkspace.LoadWorkbench(SeedSearchEnvironment.Ordinary)) == preserved,
                "the same workbench leaves an unavailable ordinary environment without overwriting its saved draft");
            unavailableFrame.QueueFree();
            await Frames();

            File.WriteAllText(Path.Combine(output, "solo-search-lobby-ui.json"), JsonSerializer.Serialize(
                new { passed = true, checks, runtime = detection.NormalizedVersion, screenshot, initial, updated }));
            GD.Print($"SOLO_SEARCH_LOBBY_UI_PASS checks={checks}");
        }
        finally
        {
            viewport.Free();
            foreach (var node in detached) node.Free();
            if (addedBackAction) InputMap.EraseAction("mega_pause_and_back");
            typeof(NGame).GetProperty(nameof(NGame.Instance))!.SetValue(null, priorGame);
            typeof(ModRuntime).GetProperty(nameof(ModRuntime.Snapshot))!.SetValue(null, priorRuntime);
        }
    }
}

// The fixture supplies only native screen/lobby ownership. Rendering the game's
// own character menu and connecting to a platform service are unrelated here.
internal partial class SoloSearchCustomScreen : NCustomRunScreen
{
    public override void _Ready() { }
    public override void _Process(double delta) { }
    public override void _Input(InputEvent input) { }
    public override void OnSubmenuOpened() { }
    public override void OnSubmenuClosed() =>
        AccessTools.Method(typeof(NCustomRunScreen), "CleanUpLobby").Invoke(this, [true, NetError.Quit]);
}

internal partial class SoloSearchStandardScreen : NCharacterSelectScreen
{
    public override void _Ready() { }
    public override void _Process(double delta) { }
    public override void _Input(InputEvent input) { }
    public override void OnSubmenuOpened() { }
    public override void OnSubmenuClosed() =>
        AccessTools.Method(typeof(NCharacterSelectScreen), "CleanUpLobby").Invoke(this, [true, NetError.Quit]);
}

public class SoloSearchLobbyListener : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method!.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType);
}
