using System.Text.Json;
using Godot;
using HarmonyLib;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class WorkbenchFavoriteChecks
{
    public static async Task<int> RunAsync()
    {
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("FavoriteCheck", "0.115.0");
        string version = runtime.Detection.NormalizedVersion;
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Missing ordinary data");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1280, 720) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetSkipExactValidation(true);
        store.SetLanguageOverride("en");
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("FavoriteCheck: " + message);
            checks++;
        }
        T Field<T>(string key) => (T)AccessTools.Field(shell.GetType(), key).GetValue(shell)!;
        T Named<T>(string name, Node? root = null) where T : Node =>
            (root ?? shell).FindChild(name, true, false) as T ?? throw new Exception("Missing " + name);
        void Click(string name, Node? root = null)
        {
            var button = Named<Button>(name, root);
            Check(button.IsVisibleInTree() && !button.Disabled, "available " + name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        async Task Wait(int frames = 5)
        {
            for (int i = 0; i < frames; i++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        const string hit = "000000000111";
        var roles = new[] { BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad };
        var solo = new WorkbenchSearchDraft(roles[1], 10, SearchQuery.Empty with
        {
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered, [new("CARD", "POMMEL_STRIKE"), null, null])
        }, AncientOptionConditionProfile.BroadDefault)
        {
            GameVersion = version, Profile = runtime.Profile.ProfileId, Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true
        };
        string opening = version.StartsWith("0.111.") ? "CURSED_PEARL" : "NUTRITIOUS_OYSTER";
        var fight = SearchQuery.Empty with
        {
            OpeningRoute = new(new("RELIC", opening)),
            CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, new("CARD", "BODY_SLAM")]),
            CombatPotionRewards = new(6, CombatRewardSequenceOrderMode.Ordered, Enumerable.Range(1, 6)
                .Select(i => new CombatPotionRewardSlotSearchCondition(i == 6 ? CombatPotionSlotRequirement.DropSpecific :
                    CombatPotionSlotRequirement.Neutral, i == 6 ? new("POTION", "SWIFT_POTION") : null)).ToArray())
        };
        var party = new WorkbenchSearchDraft(roles[0], 0, SearchQuery.Empty with
        {
            Players = [new(0, ModelKeySetFilter.Empty), new(1, ModelKeySetFilter.Empty) { Conditions = fight }]
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId, Mode = WorldGameMode.Multiplayer,
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
            Players = roles.Select((role, slot) => new WorkbenchPlayerDraft(slot, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
        };

        var frame = Field<QueryWorkbenchFrame>("_references");
        void Apply(WorkbenchSearchDraft draft)
        {
            var now = DateTimeOffset.UnixEpoch;
            var code = SearchPresetShare.Encode(new("check", SearchPresetSource.Temporary, "test", "", draft.Character, draft.Ascension,
                draft, SearchQueryProjection.CountConditions(draft.Query), [], SearchPresetProbabilitySnapshot.Unavailable(now),
                SearchPresetProvenance.Unknown(version, now), now));
            frame.ApplyPreset(SearchPresetShare.Decode(code));
        }

        string folder = Path.Combine(PlayerDataFiles.StateDirectory(directory), "seed_library");
        string Documents() => string.Join("\n", Directory.GetFiles(folder, "*.json").OrderBy(path => path)
            .Select(path => Path.GetFileName(path) + "=" + Convert.ToBase64String(File.ReadAllBytes(path))));
        string State() => JsonSerializer.Serialize(new { store.Cursor, store.Workspace.QueryHistory, store.Workspace.Results,
            store.Workspace.ResultProgress, store.Preferences.SkipExactValidation, Draft = frame.CaptureDraft().WithoutCapturedAuthority() });
        try
        {
            await Wait();
            Check(!store.ProfessionalInterface && store.SearchEnvironment == SeedSearchEnvironment.Ordinary,
                "first launch uses simple vanilla search");
            Check(shell.FindChild("FirstSearchEnvironment", owned: false) is null, "no content selection on first launch");
            var favorites = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            favorites.Save(hit, SeedLibraryContextCapture.ForSearch(solo, runtime), "manual");
            Check(favorites.GetAll().Any(e => e.Seed == hit), "manual favorite remains available");
            string legacy = Path.Combine(directory, "legacy");
            string records = Directory.CreateDirectory(Path.Combine(legacy, "seed_library")).FullName;
            File.WriteAllText(Path.Combine(records, "old.json"), JsonSerializer.Serialize(new
            {
                SchemaVersion = 1, Id = "user:legacy", Seed = hit, Note = "unknown old configuration",
                Context = new { OldRoster = true }, SavedAtUtc = DateTimeOffset.UnixEpoch
            }));
            File.WriteAllText(Path.Combine(records, "damaged.json"), "{");
            var recovered = new SeedLibraryStore(legacy, []);
            Check(recovered.GetAll().Single().Context is null && recovered.LoadIssues.Count > 0,
                "one readable seed with obsolete context and one unreadable file");

            foreach (var request in new[] { solo, party })
            {
                Apply(request);
                await Wait(14);
                string state = State(), docs = Documents();
                foreach (var pro in new[] { true, false })
                {
                    Click(pro ? "FilterPro" : "FilterSimple");
                    await Wait();
                    var simpleMode = Named<Button>("FilterSimple");
                    var proMode = Named<Button>("FilterPro");
                    Check(store.ProfessionalInterface == pro && simpleMode.ButtonPressed == !pro &&
                          proMode.ButtonPressed == pro && simpleMode.ButtonGroup is not null &&
                          simpleMode.ButtonGroup == proMode.ButtonGroup, "one selected display mode");
                    Check(frame.FindChild("SeedCheckInput", owned: false) is null &&
                          frame.FindChild("CheckFavorites", owned: false) is null &&
                          frame.FindChild("SearchCategory_ideas", owned: false) is null, "retired entries");
                    Check(Named<OptionButton>("RunSearchEnvironment").IsVisibleInTree(),
                        "environment selector is visible in both modes");
                    Check(State() == state && Documents() == docs, "mode switch preserves request, results and favorites");
                }
            }
            Click("FilterPro");
            store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
            await Wait();
            string compatible = State();
            Click("FilterSimple");
            await Wait();
            Check(store.SearchEnvironment == SeedSearchEnvironment.Compatible && State() == compatible,
                "switching display keeps compatible data");
            Check(Named<OptionButton>("RunSearchEnvironment").Text == JsonUiTextProvider.CreateUi13("en").Get("settings.search_environment.compatible"),
                "live source stays visible");
            Console.WriteLine($"WORKBENCH_FAVORITES_PASS checks={checks} game={version}");
            return 0;
        }
        finally
        {
            shell.CleanupForTopLevelClose();
            scene.Free();
        }
    }
}
