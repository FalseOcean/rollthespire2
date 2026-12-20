using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class PartySearchContextChecks
{
    internal static void Check(ModRuntimeSnapshot runtime, string directory, WorkbenchSearchDraft four,
        Action<bool, string> check)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var store = new SearchWorkspace(Path.Combine(directory, "party-context"), false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        var frame = new QueryWorkbenchFrame(runtime, store) { Size = new(1536, 772) };
        var panel = new Control { Size = new(1600, 900), Theme = MainPanelTheme.Create() };
        tree.CurrentScene.AddChild(panel);
        panel.AddChild(frame);
        T ControlNamed<T>(string name) where T : Control => (T)frame.FindChild(name, owned: false);
        void Press(string name) => ControlNamed<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        void Toggle(string name, bool enabled)
        {
            var button = ControlNamed<BaseButton>(name);
            button.SetPressedNoSignal(enabled);
            button.EmitSignal(BaseButton.SignalName.Toggled, enabled);
        }
        void Count(int count)
        {
            var pick = frame.GetNode<OptionButton>("PartyPlayerCount");
            int index = pick.GetItemIndex(count);
            pick.Select(index);
            pick.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        }
        var full = UnlockState.all.ToSerializable();
        var local = SaveManager.Instance.GenerateUnlockStateFromProgress().ToSerializable();
        bool SameProgress(SerializableUnlockState? found, SerializableUnlockState expected) =>
            found is not null && found.NumberOfRuns == expected.NumberOfRuns &&
            found.EncountersSeen.SequenceEqual(expected.EncountersSeen) &&
            found.UnlockedEpochs.SequenceEqual(expected.UnlockedEpochs);
        void Offline(WorkbenchSearchDraft draft, string action)
        {
            check(!draft.RequiresLobbyRead && draft.Players[0].UnlockSource == "CapturedLocalProfile" &&
                SameProgress(draft.Players[0].Unlocks, local), action + ": P1 uses local progress");
            check(draft.Players.Skip(1).All(p => p.UnlockSource == "AssumedFullyUnlocked" && SameProgress(p.Unlocks, full)),
                action + ": other seats use full progress");
            _ = draft.Compile(runtime, out _);
        }
        try
        {
            frame.Refresh("en", JsonUiTextProvider.CreateUi13("en"));
            bool modalOpened = false;
            frame.ModalChanged += open => modalOpened |= open;
            check(frame.CaptureDraft().Query.CustomRun is null, "ordinary solo has no custom configuration");
            Press("SearchRunConfigurationEntry");
            Toggle("SearchCustomRunEnabled", true);
            check(frame.CaptureDraft().Query.CustomRun is { BaseMode: "Standard", Modifiers.Length: 0 },
                "custom solo keeps its separate identity with zero modifiers");
            using var nativeList = new NCustomRunModifiersList();
            var native = ((IEnumerable<ModifierModel>)AccessTools.Method(typeof(NCustomRunModifiersList), "GetAllModifiers")!
                .Invoke(nativeList, null)!).Select(LobbyUnlockReadout.SearchModifier).ToArray();
            string ModifierNode(CustomRunModifier modifier) =>
                "SearchModifier_" + modifier.Id + (modifier.Character is { } character ? "_" + character : "");
            check(native.Length > 15 && native.All(modifier => ControlNamed<CheckBox>(ModifierNode(modifier)) is { ButtonPressed: false }),
                $"native modifier list, order and character parameters are available ({native.Length} options)");
            var characterCards = native.First(modifier => modifier.Id == "CHARACTER_CARDS");
            Toggle(ModifierNode(characterCards), true);
            var oneModifier = frame.CaptureDraft();
            check(oneModifier.Query.CustomRun?.Modifiers.SequenceEqual([characterCards]) == true,
                "real checkbox preserves the selected character parameter in the solo draft");
            Press("SearchCategory_combat");
            check(!modalOpened && ControlNamed<PanelContainer>("SearchRunConfiguration").IsVisibleInTree() &&
                frame.CaptureDraft().Query.CustomRun?.Modifiers.SequenceEqual([characterCards]) == true,
                "category switches without closing configuration or discarding a modifier");
            Toggle("SearchCustomRunEnabled", false);
            Press("CloseSearchRunConfiguration");
            var soloDefaults = frame.CaptureDraft();
            Press("SearchMode1");
            var defaults = frame.CaptureDraft();
            check(defaults.Players.Count == 2, "default multiplayer size is 2");
            Offline(defaults, "initial party");
            void PlaceProfile(int player)
            {
                var picker = frame.GetNode<OptionButton>("SearchPartyProfileSeat");
                picker.Select(player);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)player);
            }
            void SecondProfile(WorkbenchSearchDraft draft, string reason)
            {
                check(!draft.UseFullUnlocks && draft.Players.Count == 2 && draft.Players[0].UnlockSource == "AssumedFullyUnlocked" &&
                    SameProgress(draft.Players[0].Unlocks, full) && draft.Players[1].UnlockSource == "CapturedLocalProfile" &&
                    SameProgress(draft.Players[1].Unlocks, local), reason);
            }
            PlaceProfile(2);
            var moved = frame.CaptureDraft();
            SecondProfile(moved, "A visiting player can use their own progress on P2");
            check(moved.Players.Select(p => p.Character).SequenceEqual(defaults.Players.Select(p => p.Character)) &&
                QueryHistoryIdentity.Key(moved) != QueryHistoryIdentity.Key(defaults),
                "Moving progress does not exchange characters or reuse the earlier search identity");
            var rebound = (WorkbenchSearchDraft)AccessTools.Method(typeof(QueryWorkbenchFrame), "BindPresetEnvironment")
                .Invoke(frame, [moved.ToPresetIntent(), null])!;
            SecondProfile(rebound, "An offline preset uses current progress on the designated seat");
            frame.RestoreDraft(soloDefaults with { UseFullUnlocks = true });
            Press("SearchMode1");
            SecondProfile(frame.CaptureDraft(), "Loading a fully unlocked solo draft preserves the manual P2 profile");
            PlaceProfile(0);
            check(frame.CaptureDraft() is { UseFullUnlocks: true } all &&
                all.Players.All(p => p.UnlockSource == "AssumedFullyUnlocked" && SameProgress(p.Unlocks, full)),
                "A manual party can return to full unlocks on every seat");
            PlaceProfile(1);
            Offline(frame.CaptureDraft(), "restore local P1");
            foreach (var saved in new[] { defaults, moved })
            {
                var oldStore = new SearchWorkspace(Path.Combine(directory, "older-manual-party-" + saved.Players[0].UnlockSource), false);
                oldStore.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                oldStore.SaveWorkbench(saved with { GameVersion = "0.110.1" });
                var reopened = new QueryWorkbenchFrame(runtime, oldStore) { Size = frame.Size };
                tree.CurrentScene.AddChild(reopened);
                try
                {
                    reopened.Refresh("en", JsonUiTextProvider.CreateUi13("en"));
                    var migrated = reopened.CaptureDraft();
                    check(migrated.GameVersion == runtime.Detection.NormalizedVersion && migrated.Players.Count == 2,
                        "opening an older saved manual party rebinds to the detected game version");
                    if (ReferenceEquals(saved, defaults)) Offline(migrated, "cross-version editable party");
                    else SecondProfile(migrated, "Reopening the saved editor preserves the chosen manual seat");
                }
                finally { reopened.Free(); }
            }
            foreach (var lang in new[] { "en", "zh" })
            {
                var text = JsonUiTextProvider.CreateUi13(lang);
                frame.Refresh(lang, text);
                var count = frame.GetNode<OptionButton>("PartyPlayerCount");
                var read = frame.GetNode<Button>("SearchRunConfigurationEntry");
                var left = count.GetRect();
                var right = read.GetRect();
                check(count.ItemCount == 3 && Enumerable.Range(0, 3).All(i => count.GetItemId(i) == i + 2 &&
                    count.GetItemText(i) == text.Format("query.context.player_count_value", i + 2)) &&
                    read.Text == text.Get("query.context.read_configure_custom"), lang + ": count options and compatible configuration entry");
                check(left.Position.X == right.Position.X && right.End.X == 216 && right.End.Y <= left.Position.Y &&
                    count.IsVisibleInTree() && read.IsVisibleInTree(),
                    lang + ": full-width custom mode entry fits above the player count");
                var readFont = read.GetThemeFont("font");
                float labelWidth = readFont.GetStringSize(read.Text, fontSize: read.GetThemeFontSize("font_size")).X;
                float margins = read.GetThemeStylebox("normal").GetMinimumSize().X;
                string geometry = $"{lang}: '{read.Text}' text={labelWidth}, margins={margins}, button={right.Size.X}";
                Console.WriteLine("PARTY_SEARCH_RAIL " + geometry);
                check(labelWidth + margins <= right.Size.X, geometry);
                float arrow = count.GetThemeIcon("arrow").GetWidth() + count.GetThemeConstant("h_separation");
                var countFont = count.GetThemeFont("font");
                var countMargins = count.GetThemeStylebox("normal").GetMinimumSize().X;
                foreach (int index in Enumerable.Range(0, count.ItemCount))
                {
                    string title = count.GetItemText(index);
                    float width = countFont.GetStringSize(title, fontSize: count.GetThemeFontSize("font_size")).X;
                    string line = $"{lang}: '{title}' text={width}, margins={countMargins}, arrow+gap={arrow}, option={left.Size.X}";
                    Console.WriteLine("PARTY_SEARCH_RAIL " + line);
                    check(width + countMargins + arrow <= left.Size.X, line);
                }
                Count(4);
                foreach (int slot in Enumerable.Range(0, 4))
                {
                    var tab = frame.GetNode<Button>("SearchPlayer" + slot);
                    float width = tab.GetThemeFont("font").GetStringSize(tab.Text, fontSize: tab.GetThemeFontSize("font_size")).X;
                    var spacing = tab.GetThemeConstant("h_separation");
                    float margin = tab.GetThemeStylebox("normal").GetMinimumSize().X;
                    var icon = Math.Min(tab.Icon?.GetWidth() ?? 0, tab.GetThemeConstant("icon_max_width"));
                    string line = $"{lang}: {tab.Text} x={tab.Position.X}, text={width}, icon={icon}, gap={spacing}, margin={margin}, available={tab.Size.X}";
                    Console.WriteLine("PARTY_SEARCH_RAIL " + line);
                    check(tab.Text == "P" + (slot + 1) && width + icon + spacing + margin <= tab.Size.X, line);
                }
                Count(2);
            }
            Press("SearchRunConfigurationEntry");
            check(frame.FindChild("PartyReadLobby", owned: false) is null, "offline party configuration needs no second read button");
            Offline(frame.CaptureDraft(), "no lobby");
            Press("CloseSearchRunConfiguration");
            Count(4);
            check(frame.CaptureDraft().Players.Count == 4 && Enumerable.Range(0, 4).All(i =>
                frame.GetNode<Button>("SearchPlayer" + i).Text == "P" + (i + 1)), "2 to 4 reveals P1–P4");
            frame.RestoreDraft(four);
            Press("SearchPlayer3");
            var authored = frame.CaptureDraft();
            string lastQuery = JsonSerializer.Serialize(authored.Query.Players[3]);
            Count(2);
            var reduced = frame.CaptureDraft();
            check(reduced.Players.Count == 2 && reduced.Query.Players.Count == 2 &&
                frame.GetNodeOrNull<Button>("SearchPlayer3") is null, "removing seats excludes their predicates from the request");
            Count(4);
            var expanded = frame.CaptureDraft();
            var expandedQuery = JsonSerializer.Serialize(expanded.Query.Players[3]);
            if (expandedQuery != lastQuery || expanded.Players[3].Character != authored.Players[3].Character)
            {
                File.WriteAllText(Path.Combine(directory, "p4-before.json"), lastQuery);
                File.WriteAllText(Path.Combine(directory, "p4-after.json"), expandedQuery);
            }
            check(expandedQuery == lastQuery && expanded.Players[3].Character == authored.Players[3].Character,
                "P4 character and authored query survive 4 to 2 to 4; evidence=" + directory);
            // Use a fresh, empty manual request for the lobby fixture. Party authoring
            // with unsatisfied card conditions must not affect this setup's compile checks.
            frame.RestoreDraft(defaults);
            var screen = new PartySearchLobbyScreen();
            var service = DispatchProxy.Create<INetHostGameService, PartySearchNetProxy>();
            var proxy = (PartySearchNetProxy)(object)service;
            var lobbyType = typeof(StartRunLobby);
            var listener = DispatchProxy.Create<IStartRunLobbyListener, PartySearchNetProxy>();
            object[] args = lobbyType.GetConstructors().Any(c => c.GetParameters().Length == 5 &&
                c.GetParameters()[1].ParameterType == typeof(bool))
                ? [GameMode.Standard, false, service, listener, 4] : [GameMode.Standard, service, listener, 4];
            var lobby = (StartRunLobby)Activator.CreateInstance(lobbyType, args)!;
            AccessTools.Property(lobbyType, nameof(StartRunLobby.Ascension)).SetValue(lobby, 7);
            var slotKeys = new[] { "SILENT", "DEFECT", "IRONCLAD" };
            var slotProgress = new[] { UnlockState.none.ToSerializable(), UnlockState.all.ToSerializable(), null };
            for (int i = 0; i < slotKeys.Length; i++)
                lobby.Players.Add(new() { slotId = i, id = (ulong)(100 + i),
                    character = ModelDb.AllCharacters.Single(c => c.Id.Entry == slotKeys[i]),
                    unlockState = slotProgress[i]! });
            tree.CurrentScene.AddChild(screen);
            try
            {
                var beforeLobby = frame.CaptureDraft();
                frame.BindSearchLobby(null, screen);
                check(frame.CaptureDraft().Players.Select(p => (p.Character, p.UnlockSource))
                    .SequenceEqual(beforeLobby.Players.Select(p => (p.Character, p.UnlockSource))),
                    "following a pending native screen keeps the existing party inputs");
                AccessTools.Field(typeof(NCharacterSelectScreen), "_lobby").SetValue(screen, lobby);
                frame._Process(2);
                var captured = frame.CaptureDraft();
                check(captured.Ascension == 7 && captured.Players.Select(p => p.Character.Entry).SequenceEqual(slotKeys) &&
                    frame.GetNode<OptionButton>("PartyPlayerCount").GetSelectedId() == 3, "a late native party supplies count, ascension and characters without reopening");
                check(captured.Players.Select(p => p.UnlockSource).SequenceEqual(["CapturedLobbySlot", "CapturedLobbySlot", LobbyUnlockReadout.AssumedUnreadSlot]) &&
                    SameProgress(captured.Players[0].Unlocks, slotProgress[0]!) && SameProgress(captured.Players[1].Unlocks, slotProgress[1]!) &&
                    SameProgress(captured.Players[2].Unlocks, full), "missing P3 progress falls back independently");
                _ = captured.Compile(runtime, out _);
                proxy.Connected = false;
                frame._Process(2);
                var disconnected = frame.CaptureDraft();
                check(disconnected.Ascension == captured.Ascension && disconnected.Players.Select(p => p.Character.Entry).SequenceEqual(slotKeys) &&
                    disconnected.Players.Select(p => p.UnlockSource).SequenceEqual(captured.Players.Select(p => p.UnlockSource)),
                    "disconnect keeps the last completely observed party and its provenance editable");
                proxy.Connected = true;
                proxy.Type = NetGameType.Client;
                AccessTools.Method(lobbyType, "HandlePlayerLeftMessage").Invoke(lobby,
                    [new PlayerLeftMessage { playerId = 101 }, 100UL]);
                frame._Process(2);
                var sparse = frame.CaptureDraft();
                check(lobby.Players.Select(p => p.slotId).SequenceEqual([0, 2]) &&
                    sparse.Players.Select(p => p.Character.Entry).SequenceEqual(["SILENT", "IRONCLAD"]) &&
                    sparse.Players[1].UnlockSource == LobbyUnlockReadout.AssumedUnreadSlot,
                    "native client departure leaves a visual hole and RT2 reads the remaining two run seats");

                var replacement = lobby.Players[0];
                replacement.id = 105;
                replacement.slotId = 1;
                replacement.character = ModelDb.AllCharacters.Single(c => c.Id.Entry == "REGENT");
                replacement.unlockState = UnlockState.all.ToSerializable();
                AccessTools.Method(lobbyType, "HandlePlayerJoinedMessage").Invoke(lobby,
                    [new PlayerJoinedMessage { lobbyPlayer = replacement }, 100UL]);
                frame._Process(2);
                var refilled = frame.CaptureDraft();
                check(lobby.Players.Select(p => p.slotId).SequenceEqual([0, 2, 1]) &&
                    refilled.Players.Select(p => p.Character.Entry).SequenceEqual(["SILENT", "IRONCLAD", "REGENT"]) &&
                    refilled.Players.Select(p => p.UnlockSource).SequenceEqual(["CapturedLobbySlot", LobbyUnlockReadout.AssumedUnreadSlot, "CapturedLobbySlot"]),
                    "native join appends the reused visual slot while RT2 follows the actual run order and unlock sources");
                var boundPreset = (WorkbenchSearchDraft)AccessTools.Method(typeof(QueryWorkbenchFrame), "BindPresetEnvironment")
                    .Invoke(frame, [refilled.ToPresetIntent(), null])!;
                check(boundPreset.Players.Select(p => p.UnlockSource).SequenceEqual(refilled.Players.Select(p => p.UnlockSource)),
                    "party preset binding uses the same native seat positions as automatic read");
                var missingProgress = lobby.Players[1];
                var recovered = missingProgress;
                recovered.unlockState = UnlockState.none.ToSerializable();
                lobby.Players[1] = recovered;
                var reboundLobby = (WorkbenchSearchDraft)AccessTools.Method(typeof(QueryWorkbenchFrame), "BindPresetEnvironment")
                    .Invoke(frame, [refilled.ToPresetIntent(), null])!;
                check(reboundLobby.Players[1].UnlockSource == "CapturedLobbySlot" && SameProgress(reboundLobby.Players[1].Unlocks, recovered.unlockState)
                    && SameProgress(refilled.Players[1].Unlocks, full),
                    "current binding retries the unread roster seat without changing its original full-unlock calculation");
                lobby.Players[1] = missingProgress;
                check(captured.Query.CustomRun is null && refilled.Query.CustomRun is null, "ordinary multiplayer remains ordinary");
                CheckAnalysisRoster(runtime, panel, lobby, proxy, four, check);
                proxy.Type = NetGameType.Host;

                using var customScreen = new NCustomRunScreen();
                var customArgs = args.Length == 5
                    ? new object[] { GameMode.Standard, true, service, listener, 4 }
                    : [Enum.Parse<GameMode>("Custom"), service, listener, 4];
                var custom = (StartRunLobby)Activator.CreateInstance(lobbyType, customArgs)!;
                AccessTools.Field(typeof(NCustomRunScreen), "_lobby").SetValue(customScreen, custom);
                AccessTools.Property(lobbyType, nameof(StartRunLobby.Ascension)).SetValue(custom, 6);
                custom.Players.AddRange(lobby.Players.OrderBy(p => p.slotId).Take(1));
                custom.Players.Add(new() { slotId = 1, id = 101, character = ModelDb.AllCharacters.First(c => c.Id.Entry == "DEFECT"),
                    unlockState = UnlockState.none.ToSerializable() });
                frame.BindSearchLobby(LobbyUnlockReadout.ConnectedLobby(customScreen));
                check(frame.CaptureDraft() is { Ascension: 6, Players.Count: 2, Query.CustomRun.Modifiers.Length: 0 },
                    "host custom entry reads its own roster and keeps an empty native modifier list");

                var nativeCharacterCards = QueryWorkbenchFrame.NativeSearchModifierOptions()
                    .Single(model => LobbyUnlockReadout.SearchModifier(model) == characterCards);
                custom.SetModifiers([nativeCharacterCards]);
                frame._Process(2);
                var hostConfig = frame.CaptureDraft().Query.CustomRun;
                check(hostConfig?.Modifiers.SequenceEqual([characterCards]) == true,
                    "native host modifiers update without clicking Read");

                proxy.Type = NetGameType.Client;
                var clientMessage = new LobbyModifiersChangedMessage { modifiers = [] };
                AccessTools.Method(lobbyType, "HandleModifiersChangedMessage").Invoke(custom, [clientMessage, 100UL]);
                frame._Process(2);
                check(frame.CaptureDraft().Query.CustomRun is { Modifiers.Length: 0 } &&
                    hostConfig?.Modifiers.SequenceEqual([characterCards]) == true,
                    "native client synchronization clears the draft modifiers without mutating a captured request");
                Press("SearchRunConfigurationEntry");
                Toggle("SearchCustomRunEnabled", true);
                Toggle(ModifierNode(characterCards), true);
                clientMessage.modifiers = [];
                AccessTools.Method(lobbyType, "HandleModifiersChangedMessage").Invoke(custom, [clientMessage, 100UL]);
                frame._Process(2);
                check(frame.CaptureDraft().Query.CustomRun?.Modifiers.SequenceEqual([characterCards]) == true,
                    "manual trial configuration survives updates during this open");
                frame.BindSearchLobby(custom);
                check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun.Modifiers.Length: 0 },
                    "reopening the same client lobby automatically reads the synchronized party configuration");
                check(frame.FindChild("SearchRunConfiguration", owned: false) is null,
                    "opening an empty client lobby collapses the previously opened configuration");
                Press("SearchCategory_map");
                Press("SearchRunConfigurationEntry");
                Toggle("SearchCustomRunEnabled", true);
                Toggle(ModifierNode(characterCards), true);
                Count(4);
                Press("SearchRunConfigurationEntry");
                var reread = frame.CaptureDraft();
                check(reread is { Players.Count: 2, Ascension: 6, Query.CustomRun.Modifiers.Length: 0 } &&
                    reread.Players.Select(p => p.Character.Entry).SequenceEqual(custom.Players.Select(p => p.character.Id.Entry)),
                    "one rail click restores the lobby count, roles, shared ascension and current modifiers");
                Press("CloseSearchRunConfiguration");
                store.SaveWorkbench(oneModifier);
                frame.RestoreDraft(store.LoadWorkbench()!);
                frame.Refresh("en", JsonUiTextProvider.CreateUi13("en"));
                check(frame.CaptureDraft() is { Players.Count: 0, Query.CustomRun: null } &&
                    oneModifier.ToPresetIntent().Query.CustomRun?.Modifiers.SequenceEqual([characterCards]) == true,
                    "automatic draft persistence omits custom mode while explicit preset intent retains its configuration");

                if (OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out var ordinary))
                {
                    proxy.Type = NetGameType.Host;
                    custom.SetModifiers([nativeCharacterCards]);
                    frame.BindSearchLobby(custom);
                    store.SetSearchEnvironment(SeedSearchEnvironment.Ordinary);
                    var standard = frame.CaptureDraft();
                    check(standard is { Environment: SeedSearchEnvironment.Ordinary, Players.Count: 2, Ascension: 6,
                            Query.CustomRun: { } rules, UseFullUnlocks: true } && rules.Modifiers.SequenceEqual([characterCards]) &&
                        standard.Players.Select(player => player.Character.Entry).SequenceEqual(["SILENT", "DEFECT"]) &&
                        standard.Players.All(player => player.UnlockSource == "AssumedFullyUnlocked" &&
                            SameProgress(player.Unlocks, ordinary.FullUnlocks())),
                        "ordinary reads native party seats and ascension and modifiers while replacing lobby progress");
                    check(frame.FindChild("SearchRunConfiguration", owned: false) is null &&
                        frame.FindChild("SearchRunConfigurationEntry", owned: false) is Button &&
                        ControlNamed<OptionButton>("SearchCharacter").ItemCount == ordinary.Characters.Count,
                        "ordinary party offers custom configuration and only original characters");
                    Press("SearchRunConfigurationEntry");
                    // The preset migration fixture uses 0.111 snapshots even when hosted by 0.115.
                    var expectedOptions = native.Where(m => m.Character is null ||
                        ordinary.Characters.Any(key => key.Entry == m.Character)).Select(ModifierNode).ToArray();
                    var vanillaOptions = frame.FindChildren("SearchModifier_*", "CheckBox", owned: false).Cast<CheckBox>().ToArray();
                    check(native.Select(m => m.Id).Distinct().Count() == 16 &&
                        vanillaOptions.Select(box => box.Name.ToString()).SequenceEqual(expectedOptions) &&
                        vanillaOptions.Single(box => box.ButtonPressed).Name == ModifierNode(characterCards),
                        "vanilla modifier list differs from native: " + string.Join(",", vanillaOptions.Select(box => box.Name)) +
                        " expected " + string.Join(",", expectedOptions));
                    Toggle("SearchModifier_BIG_GAME_HUNTER", true);
                    var modified = frame.CaptureDraft();
                    check(modified.Query.CustomRun!.Modifiers.SequenceEqual([characterCards, new("BIG_GAME_HUNTER")]),
                        "vanilla editing keeps character parameter and native order");
                    modified.Compile(runtime, out var vanillaSeat);
                    check(vanillaSeat.EffectAuthority?.OtherCharacterPools?.Any(pool => pool.CharacterKey.Entry == characterCards.Character) == true,
                        "additional card pools come from the snapshot");
                    Press("CloseSearchRunConfiguration");
                    store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
                    check(frame.CaptureDraft() is { Players.Count: 2, Query.CustomRun: not null } &&
                        frame.CurrentCustomRun?.Modifiers.SequenceEqual([characterCards]) == true,
                        "returning to compatible restores the custom lobby configuration");
                }
            }
            finally { screen.Free(); }
        }
        finally { panel.Free(); }
    }

    private static void CheckAnalysisRoster(ModRuntimeSnapshot runtime, Control panel, StartRunLobby lobby,
        PartySearchNetProxy proxy, WorkbenchSearchDraft previous, Action<bool, string> check)
    {
        var icons = new ReflectionGameIconResolver("party-roster");
        using var characterIcons = new NativeCharacterPoolIconProvider(icons);
        var tooltip = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(), new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());
        var page = new AnalysisPage(runtime, icons, characterIcons,
            [BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Regent], tooltip);
        page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), RuntimeGameContentNameResolver.Create("en"));
        panel.AddChild(page);
        WorkbenchSearchDraft Read()
        {
            WorkbenchSearchDraft? result = null;
            page.OpenPartyConfiguration(previous, draft => result = draft);
            var popup = page.GetChildren().OfType<PopupPanel>().Last();
            ((Button)popup.FindChild("ReadPartyLobby", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
            ((Button)popup.FindChild("ApplyPartyConfig", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
            return result ?? throw new InvalidOperationException("No roster applied");
        }

        var original = lobby.Players.ToArray();
        try
        {
            var guest = original[1];
            proxy.LocalId = guest.id;
            check(Read().Players.Count == previous.Players.Count, "Incomplete unlocks keep the analysis roster intact");
            guest.unlockState = UnlockState.all.ToSerializable();
            guest.unlockState.NumberOfRuns = 37;
            lobby.Players[1] = guest;
            lobby.Players.RemoveAt(2);
            var sparse = Read();
            check(sparse.Ascension == 7 && sparse.Players.Select(p => (p.Slot, p.Character.Entry))
                .SequenceEqual([(0, "SILENT"), (1, "IRONCLAD")]), "Analysis reads run seats even with an empty visual slot");
            lobby.Players.Add(original[2]);
            var filled = Read();
            check(filled.Players.Select(p => (p.Slot, p.Character.Entry)).SequenceEqual([(0, "SILENT"), (1, "IRONCLAD"), (2, "REGENT")]) &&
                filled.Players[1].RequireUnlocks().NumberOfRuns == 37 && filled.Players.All(p => p.UnlockSource == "CapturedLobbySlot"),
                "A guest keeps their run seat and progress when a new member takes the empty slot");
            var watch = new SavedSeedLobbyWatch();
            watch.Changed(panel, 1);
            lobby.Players.Reverse(1, 2);
            check(watch.Changed(panel, 1), "Saved checks notice a change in run order with the same visual slots");
        }
        finally
        {
            proxy.LocalId = original[0].id;
            lobby.Players.Clear();
            lobby.Players.AddRange(original);
            page.Free();
            tooltip.Free();
        }
    }
}

internal partial class PartySearchLobbyScreen : NCharacterSelectScreen
{
    public override void _Ready() { }
    public override void _Process(double delta) { }
    public override void _Input(InputEvent input) { }
}

public class PartySearchNetProxy : DispatchProxy
{
    internal bool Connected = true;
    internal NetGameType Type = NetGameType.Host;
    internal ulong LocalId = 100;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
    {
        "get_Type" => Type, "get_IsConnected" => Connected, "get_NetId" => LocalId,
        _ => method.ReturnType == typeof(void) || !method.ReturnType.IsValueType ? null : Activator.CreateInstance(method.ReturnType)
    };
}
