using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Ui.Components;
using System.Text.Json;
using Godot;
using Environment = System.Environment;
using FileAccess = System.IO.FileAccess;
using System.Text.Json.Nodes;
using System.Diagnostics;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Tests.FastSearch;

// Exercises real library controls and compares their read-only verdicts with a bounded CPU search.
internal static class SeedLibraryWorkflowChecks
{
    private static Dictionary<string, PersistedSearchResult> CheckHistory(QueryWorkbenchFrame frame, QueryHistoryEntry record) =>
        frame.CheckSavedSeeds(record.Draft, record.QueryKey, record.Results.Select(r => r.Seed).Distinct().ToArray(),
            CancellationToken.None).GetAwaiter().GetResult();

    private static void ProcessLibraryChecks(SeedLibraryCanvas library)
    {
        var type = library.GetType();
        object? Field(string name) => HarmonyLib.AccessTools.Field(type, name).GetValue(library);
        var deadline = Stopwatch.StartNew();
        do
        {
            library._Process(0.016);
            if (Field("_checking") is Task task) task.WaitAsync(TimeSpan.FromSeconds(90)).GetAwaiter().GetResult();
            if (Field("_presentation") is null && Field("_checking") is null &&
                Field("_waiting") is System.Collections.ICollection { Count: 0 } &&
                Field("_planNeeded") is false && Field("_verdictsChanged") is false) return;
        } while (deadline.Elapsed < TimeSpan.FromSeconds(120));
        throw new TimeoutException("Library current checks did not settle");
    }

    private static void ChooseRange(SeedLibraryCanvas library, RecordDisplayRange range)
    {
        if (library.Section == SeedLibraryCanvas.LibrarySection.Favorites)
            ((CheckBox)library.FindChild("ShowOlderFavorites", true, false)).ButtonPressed = range == RecordDisplayRange.All;
    }

    internal static void CheckReworkedCard(ModRuntimeSnapshot runtime, WorkbenchSearchDraft party, string directory,
        Action<bool, string> check)
    {
        var rapid = new ModelKey("CARD", "RAPID_SHOT");
        var twin = new ModelKey("CARD", "TWIN_SHOT");
        var hop = new ModelKey("CARD", "KI_HOP");
        var silent = BaseGameModelKeys.Characters.Silent;
        var fool = BaseGameModelKeys.Characters.Fool;
        var conditions = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.MassiveScroll),
            CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [rapid, null, null, null, null, hop]) };
        var draft = party.WithoutEditorSnapshots() with { Character = silent, GameVersion = "0.113.1", Ascension = 0,
            UseFullUnlocks = true, Players = [party.Players[0] with { Character = silent }, party.Players[1] with { Character = fool }],
            Query = SearchQuery.Empty with { Players = [new(0, ModelKeySetFilter.Empty),
                new(1, ModelKeySetFilter.Empty) { Conditions = conditions }] } };
        var original = new QueryHistoryEntry { Id = "reworked-card", RunCount = 1, Draft = draft, QueryKey = QueryHistoryIdentity.Key(draft) };
        original.Results.Add(new() { Seed = "000000000024", ValidationDisposition = SearchDisposition.Match });
        var store = new SearchWorkspace(directory, false);
        store.Workspace.QueryHistory.Add(original);
        var preset = original.AsPreset("RAPID_SHOT");
        var code = SearchPresetShare.Encode(preset);
        var frame = new QueryWorkbenchFrame(runtime, store);
        var library = new SeedLibraryCanvas(new SeedLibraryStore(directory, []), store, "zh", gameVersion: runtime.Detection.NormalizedVersion)
            { CheckSavedSeeds = frame.CheckSavedSeeds };
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(library);
        try
        {
            string before = JsonSerializer.Serialize(original), cursor = JsonSerializer.Serialize(store.Cursor);
            var catalogs = SeedSearchEnvironmentInputs.Catalogs(store.SearchEnvironment, runtime);
            var incomplete = catalogs.Content with { SemanticUniverse = catalogs.Content.SemanticUniverse
                .Select(d => d.Domain == "Cards" ? d with { AuthorityComplete = false } : d).ToArray() };
            var missing = SearchPresetCompatibilityResolver.Resolve(preset.Workbench!, incomplete, catalogs.Encounters, forSeedRecheck: true);
            check(!missing.CanLoad && missing.MissingRequiredOutput is null &&
                SearchPresetReplacement.ForEditor(preset, missing, incomplete, catalogs.Encounters) is null,
                "An incomplete card catalogue cannot establish absence or suggest a replacement");
            var absent = new ModelKey("RELIC", "RETIRED_TEST_RELIC");
            var chest = draft with { Query = draft.Query with {
                TreasureRelics = new(1, 1, TreasureRelicOrderMode.Ordered, [absent, null]) } };
            var missingChest = SearchPresetCompatibilityResolver.Resolve(chest, incomplete, catalogs.Encounters, forSeedRecheck: true);
            check(missingChest.MissingRequiredOutput == absent,
                "A missing party chest goal rules out the old search even when its required combat card is unobserved");
            var result = CheckHistory(frame, original).Values.Single();
            check(result.ValidationDisposition == SearchDisposition.NoMatch && result.ValidationIssue == "SavedRequiredCardMissing:CARD:RAPID_SHOT",
                "The old card stays a required identity in the original search");
            check(result.Context is { } current && current.Players.Select(p => p.Character).SequenceEqual([silent, fool]) &&
                current.Players[1].OpeningPremise.OpeningRoute == conditions.OpeningRoute && result.SourceAssociation?.QueryKey == original.QueryKey &&
                current.Players.All(p => p.Selection is null), "A retired target in six battles does not hide the current prediction or invent a witness");
            int copies = 0;
            library.PresetUseRequested += copy =>
            {
                check(copy.Source == SearchPresetSource.Temporary && copy.Id != preset.Id, "Only a new temporary copy can use the new card");
                frame.ApplyPreset(copy, render: false);
                copies++;
            };
            void Load(string name)
            {
                for (int i = 0; i < 4000 && HarmonyLib.AccessTools.Field(library.GetType(), "_presentation").GetValue(library) != null; i++)
                    HarmonyLib.AccessTools.Method(library.GetType(), "TickPresentation").Invoke(library, null);
                check(library.FindChild(name, true, false) is Button { Disabled: true } &&
                    library.FindChild("LoadReplacementPreset", true, false) is Button { Disabled: false },
                    "Explicit copy alongside the unavailable original action " + name);
                if (name == "ReloadHistory")
                    check(library.FindChild("CopyHistoryConditions", owned: false) is Button { Disabled: false } &&
                        SearchPresetShare.Encode(original.AsPreset("original")) == code,
                        "The original history stays shareable with the old identity even when it cannot be loaded here");
                ((Button)library.FindChild("LoadReplacementPreset", true, false)).EmitSignal(Button.SignalName.Pressed);
                var applied = frame.CaptureDraft();
                var second = applied.Query.Players[1].Conditions;
                check(applied.Players.Select(p => p.Character).SequenceEqual([silent, fool]) && second.OpeningRoute == conditions.OpeningRoute &&
                    second.CombatCardRewards is { Count: 6, OrderMode: CombatRewardSequenceOrderMode.Ordered } active &&
                    active.Slots.Take(6).SequenceEqual([twin, null, null, null, null, hop]) &&
                    string.IsNullOrEmpty(store.PreferredHistoryId) && QueryHistoryIdentity.Key(applied) != original.QueryKey,
                    "The editor holds a fresh query for the same seat, opening and six battles");
            }
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            ChooseRange(library, RecordDisplayRange.All);
            Load("ReloadHistory");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.Presets);
            library.PreviewSharedPreset(code);
            Load("UseLibraryPreset");
            check(copies == 2 && before == JsonSerializer.Serialize(original) && cursor == JsonSerializer.Serialize(store.Cursor) &&
                code == SearchPresetShare.Encode(preset) && store.Workspace.QueryHistory.Count == 1,
                "Reusing an old search or share leaves the saved result, share and cursor untouched");
        }
        finally { library.Free(); frame.Free(); }
    }

    private static void CheckDisplayRangeEvidence(string directory, SeedLibraryContext context, WorkbenchSearchDraft draft,
        Action<bool, string> check)
    {
        var workspace = new SearchWorkspace(directory, false);
        var now = new SearchEnvironmentSignature { GameVersionIdentity = "0.115.0", VanillaData = true,
            RngRuleIdentity = nameof(RngSemanticProfileId.Modern113),
            CaptureComplete = true, Fingerprint = "current-fixture", RuntimeContentFingerprint = "current-content" };
        workspace.EnsureEnvironment(now);
        context = context with { GameVersion = now.GameVersionIdentity };
        var previous = now.Snapshot(); previous.GameVersionIdentity = "0.113.1"; previous.Fingerprint = "prior-fixture";
        var history = new QueryHistoryEntry { Id = "original", QueryKey = QueryHistoryIdentity.Key(draft), Draft = draft,
            EnvironmentSignature = previous, EnvironmentFingerprint = "original-environment", RunCount = 1 };
        workspace.Workspace.QueryHistory.Add(history);
        var store = new SeedLibraryStore(directory, []);
        var legacy = store.Save("0000000000B0", context, "equal version without environment");
        var sourceContext = context with { GameVersion = previous.GameVersionIdentity };
        var association = new SeedQueryAssociation(history.QueryKey, SeedQueryAssociationKind.VerifiedFromSearch,
            history.EnvironmentFingerprint, history.Id);
        var receipt = new PersistedSearchResult { Seed = "0000000000B1", Context = sourceContext, ValidationDisposition = SearchDisposition.Match };
        var view = new SeedLibraryCanvas(store, workspace, "en", gameVersion: now.GameVersionIdentity);
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(view);
        view.AttachOverlay(view);
        try
        {
            void Save() => ((Button)HarmonyLib.AccessTools.Field(typeof(SeedLibraryNoteOverlay), "_save")
                .GetValue(HarmonyLib.AccessTools.Field(typeof(SeedLibraryCanvas), "_note").GetValue(view))!).EmitSignal(BaseButton.SignalName.Pressed);
            bool Listed(string id) => view.FindChildren("LibraryItem*", "Button", true, false).OfType<Button>()
                .Any(row => row.GetMeta("entry_id").AsString() == id);
            view.OpenSave("0000000000B2", context); Save();
            view.OpenSave(receipt.Seed, sourceContext, association: association, resultProvenance: SeedLibraryResultProvenance.From(receipt, association));
            Save();
            var reopened = new SeedLibraryStore(directory, []).GetAll();
            var manual = reopened.Single(entry => entry.Seed == "0000000000B2");
            var old = reopened.Single(entry => entry.Seed == receipt.Seed);
            workspace.SetDisplayRange(RecordDisplayPage.History, RecordDisplayRange.Current);
            ChooseRange(view, RecordDisplayRange.Current);
            ProcessLibraryChecks(view);
            check(manual.ManualSaveEnvironment?.Fingerprint == now.Fingerprint && manual.ResultProvenance is null &&
                old.ResultProvenance?.RecordedEnvironment?.Fingerprint == previous.Fingerprint && old.ManualSaveEnvironment is null &&
                Listed(manual.Id) && Listed(old.Id) && Listed(legacy.Id),
                "New manual saves carry their actual environment; searching history never relabels an old source as current");
            ChooseRange(view, RecordDisplayRange.SameRules); ProcessLibraryChecks(view);
            check(Listed(manual.Id) && Listed(old.Id) && Listed(legacy.Id), "Same-rule favorites include proven current, older rules-compatible, and version-only records");
            var oldRow = view.FindChildren("LibraryItem*", "Button", true, false).OfType<Button>().Single(row => row.GetMeta("entry_id").AsString() == old.Id);
            oldRow.EmitSignal(BaseButton.SignalName.Pressed); ProcessLibraryChecks(view);
            check(view.FindChild("ViewFavoriteSource", true, false) is null, "Favorite source navigation is folded by default");
            ((Button)view.FindChild("LibraryOriginalRecord", true, false)).EmitSignal(BaseButton.SignalName.Pressed); ProcessLibraryChecks(view);
            ((Button)view.FindChild("ViewFavoriteSource", true, false)).EmitSignal(BaseButton.SignalName.Pressed); ProcessLibraryChecks(view);
            check(Listed(history.Id) && workspace.GetDisplayRange(RecordDisplayPage.History) == RecordDisplayRange.Current,
                "A direct source link opens a record outside the history range without changing the remembered range");
            ((Button)view.FindChild("ClearHistoryFilter", true, false)).EmitSignal(BaseButton.SignalName.Pressed); ProcessLibraryChecks(view);
            check(Listed(history.Id) && new SearchWorkspace(directory, false).GetDisplayRange(RecordDisplayPage.Favorites) == RecordDisplayRange.SameRules,
                "Leaving source navigation shows all history and preserves the favorite preference");
            ChooseRange(view, RecordDisplayRange.SameRules); ProcessLibraryChecks(view);
            check(Listed(history.Id), "On 0.115, current rules also shows the original 0.113.1 history");
        }
        finally { view.Free(); }
    }

    private static void CheckOldFavoriteScope(QueryWorkbenchFrame frame, QueryHistoryEntry source,
        Dictionary<string, PersistedSearchResult> current, string directory, Action<bool, string> check)
    {
        var context = source.Context! with { GameVersion = "0.111.0" };
        var history = new QueryHistoryEntry { Id = "old-favorite-source", Draft = source.Draft, QueryKey = source.QueryKey,
            Context = context, RunCount = 1 };
        var workspace = new SearchWorkspace(directory, false);
        workspace.Workspace.QueryHistory.Add(history);
        var store = new SeedLibraryStore(directory, []);
        string hit = current.Values.First(r => r.ValidationDisposition == SearchDisposition.Match).Seed;
        string miss = current.Values.First(r => r.ValidationDisposition == SearchDisposition.NoMatch).Seed;
        foreach (string seed in new[] { hit, miss })
            history.Results.Add(new() { Seed = seed, Context = context, ValidationDisposition = SearchDisposition.Match });
        const string note = "保存时的备注";
        var matched = store.Save(hit, context, note, history.QueryKey, title: "命中收藏");
        var excluded = store.Save(miss, context, note, history.QueryKey, title: "不符收藏");
        var locale = JsonUiTextProvider.CreateUi13("zh");
        string reason = SearchMismatchText.Describe(locale, current[miss].ValidationIssue);
        check(current.Values.Any(r => r.ValidationDisposition == SearchDisposition.NoMatch &&
            r.ValidationIssue.Contains(BaseGameModelKeys.Relics.NeowsBones.Serialized) &&
            SearchMismatchText.Describe(locale, r.ValidationIssue).Contains("涅奥没有提供「")),
            "a missing Bones opening identifies the actual relic in the current check");
        var checkedSeeds = new List<string>();
        var library = new SeedLibraryCanvas(new SeedLibraryStore(directory, []), workspace, "zh");
        library.CheckSavedSeeds = (draft, key, seeds, cancel) =>
        {
            checkedSeeds.AddRange(seeds);
            return frame.CheckSavedSeeds(draft, key, seeds, cancel);
        };
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(library);
        try
        {
            string[] RowIds() => library.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Select(row => row.GetMeta("entry_id").AsString()).ToArray();
            ProcessLibraryChecks(library);
            check(checkedSeeds.Count == 0 && RowIds().Length == 0, "Current-only favorites wait for evidence of the recorded environment");
            ChooseRange(library, RecordDisplayRange.All);
            ProcessLibraryChecks(library);
            check(checkedSeeds.Order().SequenceEqual(new[] { hit, miss }.Order()) && RowIds().Contains(excluded.Id) && RowIds().Contains(matched.Id),
                "Both old favorites remain visible after their current check, including the ruled-out seed");
            foreach (var (entry, verdict) in new[] { (matched, "当前命中"), (excluded, "当前不符") })
            {
                var row = library.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                    .Single(button => button.GetMeta("entry_id").AsString() == entry.Id);
                row.EmitSignal(BaseButton.SignalName.Pressed);
                ProcessLibraryChecks(library);
                var detail = library.FindChild("LibraryDetailPanel", owned: false);
                var labels = detail.FindChildren("*", "Label", owned: false).OfType<Label>().Select(label => label.Text).ToArray();
                check(labels.Contains(entry.Seed) && labels.Any(label => label.StartsWith(
                        entry.Title + " · " + context.GameVersion + " · ", StringComparison.Ordinal)) &&
                    labels.Contains(note) && labels.Contains(verdict) && library.FindChild("ViewFavoriteSource", owned: false) is null,
                    "Default favorite details preserve title, seed, original version, note, and source-check verdict");
                check(labels.Contains(reason) == (entry.Id == excluded.Id) && reason != locale.Get("workflow.mismatch.unknown"),
                    "only the rejected favorite explains its specific mismatch: " + current[miss].ValidationIssue);
            }
            check(library.FindChild("LibraryCheckStatus", true, false) is null,
                "Finished favorite checks leave no aggregate count");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            ChooseRange(library, RecordDisplayRange.All);
            ProcessLibraryChecks(library);
            Button Inspect(string seed) => (Button)library.FindChild("CheckHistorySeed" + seed, true, false);
            Label Status(string seed) => (Label)library.FindChild("HistorySeedStatus" + seed, true, false);
            check(checkedSeeds.Count == 2 && history.Results.All(r =>
                Inspect(r.Seed).Visible && Inspect(r.Seed).Text == "旧版本 · 核验这颗" && !Status(r.Seed).Visible),
                "Opening those same seeds in their old source history performs no new checks");
            var original = JsonSerializer.Serialize(history);
            Inspect(miss).EmitSignal(BaseButton.SignalName.Pressed);
            Inspect(miss).EmitSignal(BaseButton.SignalName.Pressed);
            ProcessLibraryChecks(library);
            check(checkedSeeds.Skip(2).SequenceEqual([miss]) && Status(miss).Visible && Status(miss).Text == "不符合" &&
                !Inspect(miss).Visible && Inspect(hit).Visible && !Status(hit).Visible, "Only the requested old seed was checked");
            check(library.FindChildren("*", "Label", owned: false).OfType<Label>().Any(label =>
                label.IsVisibleInTree() && label.Text == locale.Format("workflow.mismatch.current", reason)),
                "history clearly attributes the mismatch to the current check");
            Console.WriteLine($"LIBRARY_MISMATCH {miss} " + reason.Replace('\n', ' '));
            Inspect(hit).EmitSignal(BaseButton.SignalName.Pressed);
            ProcessLibraryChecks(library);
            check(checkedSeeds.Skip(2).SequenceEqual([miss, hit]) && Status(hit).Text == "仍符合" &&
                Status(miss).Text == "不符合" && original == JsonSerializer.Serialize(history),
                "The other old seed can be checked independently without replacing the original result or progress");
            PersistedSearchResult? preview = null;
            library.HistoryResultsOpenRequested += (browse, _, _) => preview = browse.Selected;
            ((HBoxContainer)library.FindChild("HistoryResultRow" + hit, true, false)).GetChildren().OfType<Button>()
                .Single(b => b.Name == "AnalyzeHistorySeed" + hit).EmitSignal(BaseButton.SignalName.Pressed);
            check(preview?.Context?.GameVersion == current[hit].Context!.GameVersion && preview?.Seed == hit,
                "Prediction uses the freshly checked context");
            library.LeaveLibraryView();
            library.OpenLibraryView();
            ProcessLibraryChecks(library);
            check(checkedSeeds.Count == 4 && Inspect(hit).Visible && Inspect(miss).Visible,
                "Explicit history checks do not enroll old records in automatic rechecks on return");
            Console.WriteLine($"FAVORITE_VERSION_SCOPE saved={context.GameVersion};current={current[hit].Context!.GameVersion};visibleMatch={hit};visibleMiss={miss};autoHistoryChecks=0;explicitChecks=2");
        }
        finally { library.Free(); }
    }

    private static void CheckCopiedFavoriteRows(SeedLibraryStore favorites, SearchWorkspace workspace, QueryWorkbenchFrame frame,
        Action<bool, string> check)
    {
        var view = new SeedLibraryCanvas(favorites, workspace, "en");
        var evaluated = new HashSet<string>(StringComparer.Ordinal);
        view.CheckSavedSeeds = (draft, key, seeds, cancel) =>
        {
            evaluated.UnionWith(seeds);
            return frame.CheckSavedSeeds(draft, key, seeds, cancel);
        };
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(view);
        try
        {
            ChooseRange(view, RecordDisplayRange.All);
            ProcessLibraryChecks(view);
            var entries = (VBoxContainer)HarmonyLib.AccessTools.Field(typeof(SeedLibraryCanvas), "_entries").GetValue(view)!;
            var groups = new Dictionary<string, string>();
            string group = "";
            foreach (var item in entries.GetChildren())
                if (item is Label heading) group = heading.Text;
                else if (item is Button row && row.HasMeta("entry_id")) groups.Add(row.GetMeta("entry_id").AsString(), group);
            foreach (var entry in favorites.GetAll())
            {
                check(groups.ContainsKey(entry.Id) || evaluated.Contains(entry.Seed), "Every saved favorite is visible or received a current check");
                Console.WriteLine($"ARCHIVED_FAVORITE seed={entry.Seed};saved={entry.Context?.GameVersion};group={groups.GetValueOrDefault(entry.Id, "Original records only")};checked={evaluated.Contains(entry.Seed)}");
            }
        }
        finally { view.Free(); }
    }
    private static void CheckRealLibraryViews(ModRuntimeSnapshot runtime, string sample, string directory,
        QueryHistoryEntry[] records, Action<bool, string> check)
    {
        string root = Path.Combine(directory, "real-library-views"), state = Path.Combine(root, "RolltheSpire2", "state");
        Directory.CreateDirectory(state);
        string sourceState = Path.Combine(sample, "RolltheSpire2", "state");
        foreach (var name in new[] { "search_workspace.json", "search_cursor.json", "search_run_update.json" })
            if (File.Exists(Path.Combine(sourceState, name))) File.Copy(Path.Combine(sourceState, name), Path.Combine(state, name));
        string recordRoot = Path.Combine(sourceState, "search_records");
        if (Directory.Exists(recordRoot))
            foreach (string original in Directory.EnumerateFiles(recordRoot, "*.json", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(state, Path.GetRelativePath(sourceState, original));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(original, copy);
            }
        var prefs = Path.Combine(sample, "RolltheSpire2", "state", "user_preferences.json");
        if (File.Exists(prefs))
        {
            var beforeRanges = JsonNode.Parse(File.ReadAllBytes(prefs))!.AsObject();
            beforeRanges.Remove(nameof(UserPreferencesDocument.FavoriteSeedsRange));
            beforeRanges.Remove(nameof(UserPreferencesDocument.SearchHistoryRange));
            File.WriteAllText(Path.Combine(state, "user_preferences.json"), beforeRanges.ToJsonString());
        }
        var favorites = new SeedLibraryStore(state, []);
        var bookmarks = new Dictionary<string, SeedLibraryEntry>();
        foreach (var record in records)
        foreach (var row in record.Results)
        {
            var association = new SeedQueryAssociation(record.QueryKey, SeedQueryAssociationKind.LegacyUnspecified,
                record.EnvironmentFingerprint, record.Id);
            bookmarks[row.Seed] = favorites.Save(row.Seed, row.Context ?? record.Context!, "archived seed",
                record.QueryKey, association, resultProvenance: SeedLibraryResultProvenance.From(row, association));
        }
        var manual = favorites.Save("0000000000A1", records[0].Context!, "manual");
        var unresolved = favorites.Save("0000000000A2", records[0].Context!, "unavailable query", "removed-query");
        var unreadable = favorites.Save("0000000000A3", records[0].Context!, "future conditions", "future",
            queryIntent: records[0].Draft);
        var futureFile = Directory.EnumerateFiles(Path.Combine(state, "seed_library"), "*.json")
            .Single(path => (string?)JsonNode.Parse(File.ReadAllBytes(path))!["Id"] == unreadable.Id);
        var future = JsonNode.Parse(File.ReadAllBytes(futureFile))!;
        future["SavedQueries"]!["future"] = new JsonObject { ["UnknownCondition"] = true };
        File.WriteAllText(futureFile, future.ToJsonString());
        new SeedLibraryStore(state, []).UpdateNote(unreadable.Id, "retained note");
        check((bool)JsonNode.Parse(File.ReadAllBytes(futureFile))!["SavedQueries"]!["future"]!["UnknownCondition"]!,
            "A note edit preserves an unreadable original condition");
        var tree = (SceneTree)Engine.GetMainLoop();
        var canvas = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(canvas);
        var shell = new WorkspaceShell();
        try
        {
            // The original 1-hit/6-miss observation was checked against the running
            // game's catalogue and unlocks. The ordinary full-unlock dataset differs.
            SearchWorkspace.Open(root).SetSearchEnvironment(SeedSearchEnvironment.Compatible);
            shell.InitializeWithPersistence(runtime, root); canvas.AddChild(shell); shell.Open();
            var workspace = SearchWorkspace.Open(root);
            string receipts = JsonSerializer.Serialize(workspace.Workspace.QueryHistory);
            string cursor = JsonSerializer.Serialize(workspace.Cursor);
            var frame = (RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame)
                HarmonyLib.AccessTools.Field(typeof(WorkspaceShell), "_references").GetValue(shell)!;
            string draft = JsonSerializer.Serialize(frame.CaptureDraft());
            ((Button)HarmonyLib.AccessTools.Field(typeof(WorkspaceShell), "_seeds").GetValue(shell)!).EmitSignal(BaseButton.SignalName.Pressed);
            var library = (SeedLibraryCanvas)shell.FindChild("SeedLibraryCanvas", true, false);
            void Click(string name) => ((Button)library.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            Button[] Rows() => library.FindChildren("LibraryItem*", "Button", true, false).OfType<Button>().ToArray();
            string[] RowIds() => Rows().Select(b => b.GetMeta("entry_id").AsString()).ToArray();
            void Select(string id) => Rows().Single(b => b.GetMeta("entry_id").AsString() == id).EmitSignal(BaseButton.SignalName.Pressed);
            void PresentOriginal()
            {
                for (int i = 0; i < 5000 && HarmonyLib.AccessTools.Field(library.GetType(), "_presentation").GetValue(library) is not null; i++)
                    library._Process(0.001);
            }
            var hit = records[0].Results.Single().Seed;
            var misses = records[1].Results.Select(row => row.Seed).ToArray();
            check(misses.Length == 6 && records[0].Context!.Players.Count == 2, "archived party and six solo seeds loaded");
            var productionCheck = library.CheckSavedSeeds;
            var delayed = new TaskCompletionSource<Dictionary<string, PersistedSearchResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken pendingToken = default;
            library.CheckSavedSeeds = (_, _, _, token) => { pendingToken = token; return delayed.Task; };
            check(workspace.GetDisplayRange(RecordDisplayPage.Favorites) == RecordDisplayRange.SameRules, "Favorites default to the current rules");
            ChooseRange(library, RecordDisplayRange.All);
            for (int i = 0; i < 30 && !pendingToken.CanBeCanceled; i++) library._Process(0.016);
            PresentOriginal();
            check(pendingToken.CanBeCanceled && library.FindChild("LibraryCheckStatus", true, false) is null &&
                library.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text is "正在核验" or "Checking"),
                "An in-flight favorite check shows its pending group without an aggregate count");
            ChooseRange(library, RecordDisplayRange.Current); PresentOriginal();
            check(pendingToken.IsCancellationRequested && bookmarks.Values.All(b => !RowIds().Contains(b.Id)),
                "Narrowing the range cancels out-of-range checks and releases their rows");
            delayed.SetResult([]);
            library.CheckSavedSeeds = productionCheck;
            ChooseRange(library, RecordDisplayRange.All);
            shell.CleanupForTopLevelClose(); shell.Open();
            ProcessLibraryChecks(library);
            check(RowIds().Contains(bookmarks[hit].Id) && misses.All(seed => RowIds().Contains(bookmarks[seed].Id)) &&
                RowIds().Contains(manual.Id) && RowIds().Contains(unresolved.Id),
                "Reopening remembers the range and shows matched, ruled out, manual and unconfirmed favorites");
            void CheckUnconfirmedFavorite(string id, string reasonKey)
            {
                string reasonZh = JsonUiTextProvider.CreateUi13("zh").Get(reasonKey);
                string reasonEn = JsonUiTextProvider.CreateUi13("en").Get(reasonKey);
                Select(id);
                ProcessLibraryChecks(library);
                Node detail = library.FindChild("LibraryDetailPanel", true, false);
                bool Shows(string zh, string en) => detail.FindChildren("*", "Label", owned: false).OfType<Label>()
                    .Any(label => label.Text.Contains(zh) || label.Text.Contains(en));
                check(Shows("当前未确认", "Unconfirmed now") && Shows(reasonZh, reasonEn),
                    "A favorite without a readable query shows the verdict and reason together");
            }
            CheckUnconfirmedFavorite(unresolved.Id, "issues.saved_query_missing");
            CheckUnconfirmedFavorite(unreadable.Id, "issues.saved_query_read_failed");
            check(bookmarks.Values.All(b => RowIds().Contains(b.Id)), "Original favorites retain all seven archived results");
            int historyChecks = 0;
            library.CheckSavedSeeds = (query, key, seeds, cancel) => { historyChecks++; return productionCheck!(query, key, seeds, cancel); };
            Click("SeedLibraryHistory"); ProcessLibraryChecks(library);
            check(workspace.Workspace.QueryHistory.Where(record => record.RunCount > 0)
                    .All(record => RowIds().Contains(record.Id)), "History includes all versions by default");
            var originalIds = RowIds();
            Label Mark(string seed) => (Label)library.FindChild("HistorySeedStatus" + seed, true, false);
            bool Says(string seed, string zh, string en) => Mark(seed).Text.Contains(zh) || Mark(seed).Text.Contains(en);
            check(originalIds.Contains(records[0].Id) && originalIds.Contains(records[1].Id) &&
                library.FindChild("RecordDisplayRange", true, false) is null,
                "History lists the original searches and only checks the selected record");
            Select(records[0].Id); ProcessLibraryChecks(library);
            check(Says(hit, "仍符合", "Matches now"), "The old party seed is marked in its original result row");
            Select(records[1].Id); ProcessLibraryChecks(library);
            string[] Labels() => library.FindChildren("*", "Label", owned: false).OfType<Label>()
                .Where(label => label.IsVisibleInTree()).Select(label => label.Text).ToArray();
            bool IsRecordedEnvironment(string line) => line.StartsWith("记录时的环境") || line.StartsWith("Recorded environment");
            bool IsRecordedMods(string line) => line.StartsWith("记录时的模组") || line.StartsWith("Recorded mods");
            var verdicts = misses.Select(seed => Mark(seed).Text).ToArray();
            check(misses.All(seed => Says(seed, "不符合", "No longer matches")),
                "All six archived seeds still receive their individual negative verdicts: " + string.Join(" / ", verdicts));
            check(originalIds.SequenceEqual(RowIds()), "Checking the saved seeds preserves the history list order");
            check(library.FindChildren("HistoryResultRow*", "HBoxContainer", true, false).Select(row => row.Name.ToString())
                .SequenceEqual(misses.AsEnumerable().Reverse().Select(seed => "HistoryResultRow" + seed)), "Result rows preserve their saved order");
            check(!Labels().Any(line => IsRecordedEnvironment(line) || IsRecordedMods(line)), "Original environment details are folded");
            Click("LibraryOriginalRecord"); PresentOriginal();
            var originalLabels = Labels();
            check(originalLabels.Any(line => IsRecordedEnvironment(line) && line.Contains("0.113.0")) &&
                originalLabels.Any(line => IsRecordedMods(line) && line.Contains("RolltheSpire2 1.4.2")),
                "Original record still exposes the historical version and exact recorded mod version");
            int skipped = 0, missingCard = 0;
            var issueRevision = RuntimeIssueLedger.Current.Revision;
            foreach (var record in workspace.Workspace.QueryHistory.Where(h => h.Results.Count > 0))
            {
                bool old = record.Context?.GameVersion.StartsWith("0.111.") == true;
                bool removed = record.QueryKey.StartsWith("E88B2C7F9EBD941A") || record.QueryKey.StartsWith("6703F0D1ED94A560");
                if (!old && !removed) continue;
                int before = historyChecks;
                Select(record.Id); ProcessLibraryChecks(library);
                if (old)
                {
                    check(historyChecks == before && record.Results.All(r => Says(r.Seed, "未核验", "Not checked")),
                        "A 0.111 search remains readable without starting a check in 0.114");
                    skipped += record.Results.Count;
                }
                else
                {
                    check(record.Results.All(r => Says(r.Seed, "不符合", "No longer matches")),
                        "A required output absent from the complete current card catalogue rules out these seeds");
                    missingCard += record.Results.Count;
                }
            }
            check(RuntimeIssueLedger.Current.Revision == issueRevision, "Expected version and content differences produce no new runtime issues");
            Console.WriteLine($"HISTORY_MARKS_REAL rows={originalIds.Length} saved={workspace.Workspace.QueryHistory.Sum(h => h.Results.Count)} oldSkipped={skipped} missingRequiredCard={missingCard} layout=history-records");
            check(receipts == JsonSerializer.Serialize(workspace.Workspace.QueryHistory) && cursor == JsonSerializer.Serialize(workspace.Cursor) &&
                draft == JsonSerializer.Serialize(frame.CaptureDraft()), "Both entries preserve the editor, search cursor and original receipts");

            // Save through the normal library action, then retire its source history in this isolated workspace.
            Select(records[0].Id); ProcessLibraryChecks(library);
            var hitRow = (HBoxContainer)library.FindChild("HistoryResultRow" + hit, true, false);
            hitRow.GetChildren().OfType<Button>().Last().EmitSignal(BaseButton.SignalName.Pressed);
            var note = (RolltheSpire2.Ui.Components.SeedLibraryNoteOverlay)HarmonyLib.AccessTools.Field(library.GetType(), "_note").GetValue(library)!;
            ((Button)HarmonyLib.AccessTools.Field(note.GetType(), "_save").GetValue(note)!).EmitSignal(BaseButton.SignalName.Pressed);
            var durable = new SeedLibraryStore(state, []).GetAll().Single(entry => entry.Seed == hit && entry.SavedQueries.Count > 0);
            workspace.Workspace.QueryHistory.Clear();
            Click("SeedLibraryFavorites"); ProcessLibraryChecks(library);
            check(RowIds().Contains(durable.Id), "Favorite remains listed after its original history leaves");
            Select(durable.Id); ProcessLibraryChecks(library);
            var details = library.FindChild("LibraryDetailPanel", true, false);
            check(details.FindChildren("*", "Label", owned: false).OfType<Label>().Any(label => label.Text is "当前命中" or "Matches now") &&
                library.FindChild("LibraryCheckStatus", true, false) is null,
                "The retained query still confirms the favorite without an aggregate result count");
            Click("LibraryOriginalRecord"); PresentOriginal();
            check(durable.ResultProvenance?.RecordedEnvironment is not null &&
                Labels().Any(line => IsRecordedEnvironment(line) && line.Contains("0.114.0")),
                "The favorite retains its own check's environment after its source history leaves");
            Console.WriteLine($"CURRENT_LIBRARY_REAL_PASS game={runtime.Detection.NormalizedVersion} original=0.113.0 partyHit={hit} soloMisses={misses.Length} favoritesAndHistory=true manual=true unknown=true retainedQuery=true");
        }
        finally { shell.CleanupForTopLevelClose(); canvas.Free(); }
    }

    private static void CheckCustomResultAnalysis(ModRuntimeSnapshot runtime, string directory, WorkbenchSearchDraft solo,
        WorkbenchSearchDraft party, AnalysisPage page, AnalysisPageController controller, Action<bool, string> check)
    {
        const string seed = "000000000000";
        const string adjacent = "000000000001";
        var unlocks = LobbyUnlockReadout.Copy(party.Players[0].RequireUnlocks());
        unlocks.NumberOfRuns = 137;
        var config = new CustomRunSearchConfig("Standard", [new("CHARACTER_CARDS", "SILENT"), new("FLIGHT")]);
        var draft = solo with { Query = SearchQuery.Empty with { CustomRun = config }, SoloLobbyUnlocks = unlocks };
        var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
        unlocks.NumberOfRuns++;
        check(context.Players[0] is { UnlockSource: "CapturedLobbySlot", Unlocks.NumberOfRuns: 137 } &&
            context.CustomRun!.Modifiers.SequenceEqual(config.Modifiers), "Search preserves modifiers, character parameter and exact solo lobby unlocks");
        var history = new PersistedSearchResult { Seed = seed, Context = context };
        controller.OpenSavedSearchResult(history);
        var notice = (Label)page.FindChild("LiveRunPredictionScope", true, false);
        bool Bound() => controller.CaptureSeedLibraryContext() is { CustomRun: { } saved, Players: [var player] } &&
            saved.Modifiers.SequenceEqual(config.Modifiers) && player.Unlocks.NumberOfRuns == 137 && notice.Visible &&
            notice.Text.Contains("Search configuration", StringComparison.Ordinal) && notice.Text.Contains("Silent", StringComparison.OrdinalIgnoreCase);
        check(Bound(), "History opens the original custom configuration and lobby unlocks with an explicit prediction scope");
        // The live result and history both use the detached row.
        var candidate = new SearchCandidate(seed, context.Profile, draft.Character, draft.Ascension, "",
            page.LastRequest!.Authority, SearchQueryEvaluation.Match());
        controller.OpenSavedSearchResult(SearchResultProjection.FromCandidate(candidate, "", context, ex => throw ex), source: draft);
        check(Bound(), "Direct results import the same custom configuration and unlocks");
        var location = Path.Combine(directory, "custom-analysis-favorite");
        var entry = new SeedLibraryStore(location, []).Save(seed, controller.CaptureSeedLibraryContext(), "");
        controller.OpenSeedLibraryEntry(new SeedLibraryStore(location, []).GetAll().Single(e => e.Id == entry.Id));
        check(Bound(), "Custom favorite reopens with its search configuration");
        page.SetResultNavigation(0, 2, _ => controller.AnalyzeAdjacentSeed(adjacent));
        var navigation = (Control)page.FindChild("SearchSeedNavigation", true, false);
        check(navigation.Visible, "Search-origin custom runs keep adjacent navigation");
        navigation.GetChildren().OfType<Button>().Last().EmitSignal(BaseButton.SignalName.Pressed);
        check(page.LastFacts?.CanonicalSeed == adjacent && Bound(), "Adjacent prediction changes only the seed");
        controller.OpenSavedSearchResult(new PersistedSearchResult { Seed = seed, Context = context with { CustomRun = null } });
        check(!notice.Visible && controller.CaptureSeedLibraryContext().CustomRun is null, "An ordinary record clears the previous custom context");
        var empty = context with { CustomRun = new("Standard", []) };
        check(SeedLibraryStore.ContextIdentity(seed, empty) != SeedLibraryStore.ContextIdentity(seed, context with { CustomRun = null }),
            "Custom zero modifiers stays distinct from ordinary play");
        var partySource = SeedLibraryContextCapture.ForSearch(party, runtime);
        var customParty = partySource with { CustomRun = config, Players = partySource.Players.Select(p =>
            p with { OpeningPremise = SearchQuery.Empty, Selection = null }).ToArray() };
        controller.OpenPredictionContext(seed, customParty);
        var partyContext = controller.CaptureSeedLibraryContext();
        check(partyContext.CustomRun!.Modifiers.SequenceEqual(config.Modifiers) && partyContext.Players.Count == party.Players.Count &&
            partyContext.Players.Select(p => (p.Character, p.UnlockSource)).SequenceEqual(customParty.Players.Select(p => (p.Character, p.UnlockSource))) &&
            notice.Visible, "Multiplayer reopen retains custom setup, seat order and per-seat unlocks");
        Console.WriteLine("CUSTOM_RESULT_ANALYSIS_PASS direct/history/favorite/adjacent/ordinary/solo-lobby-unlocks/party");
    }

    internal static int Run(bool archivedHistory = false, bool customResultOnly = false)
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("NativeSeedLibraryWorkflow", archivedHistory || customResultOnly ? "0.114.0" : "0.111.0");
        string directory = Path.Combine(Path.GetTempPath(), "RolltheSpire2-seed-workflow", Guid.NewGuid().ToString("N"));
        Run(runtime, directory, PresetWorkbenchChecks.BuildDraft(runtime, 1), PresetWorkbenchChecks.BuildDraft(runtime, 4), archivedHistory, customResultOnly);
        return 0;
    }

    private static void Run(ModRuntimeSnapshot runtime, string directory, WorkbenchSearchDraft solo, WorkbenchSearchDraft party, bool archivedHistory, bool customResultOnly)
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new InvalidOperationException("SEED_LIBRARY_WORKFLOW " + message);
        }
        var json = SeedLibraryStore.CreateJsonOptions();
        var store = new SeedLibraryStore(directory, []);
        var selectedContext = SeedLibraryContextCapture.ForSearch(party, runtime);
        CheckDisplayRangeEvidence(Path.Combine(directory, "range-evidence"), SeedLibraryContextCapture.ForSearch(solo, runtime), solo, Check);
        Check(selectedContext.Players.All(p => p.OpeningPremise.OpeningRoute?.RouteRelicKey == BaseGameModelKeys.Relics.GoldenPearl),
            "Search capture retains each declared opening premise");
        // This fixed seed is not claimed to match the filter fixture. Use the
        // neutral opening context for native reopen; witness transport is checked below.
        var searchContext = SeedLibraryContextCapture.ForSearch(party with { Query = party.Query with
            { Players = party.Query.Players.Select(p => p with { Conditions = p.Conditions with { OpeningRoute = null } }).ToArray() } }, runtime);
        Check(searchContext.Mode == WorldGameMode.Multiplayer && searchContext.Players.Count == party.Players.Count &&
            searchContext.Players.Select(p => (p.Slot, p.Character, p.UnlockSource))
                .SequenceEqual(party.Players.Select(p => (p.Slot, p.Character, p.UnlockSource))),
            "Search capture retains ordered table and source");
        Check(searchContext.Players.All(p => p.OpeningPremise.AncientBranches.Count == 0 &&
            p.OpeningPremise.CombatCardRewards is null && p.OpeningPremise.EventResultConditions.Count == 0 &&
            p.OpeningPremise.RelicSequenceConstraints.Count == 0 && p.OpeningPremise.StandardMaps.Count == 0),
            "Library context excludes Search predicates");
        int originalRuns = searchContext.Players[1].Unlocks.NumberOfRuns;
        party.Players[1].RequireUnlocks().NumberOfRuns++;
        Check(searchContext.Players[1].Unlocks.NumberOfRuns == originalRuns, "Search capture isolates mutable unlock DTOs");
        party.Players[1].RequireUnlocks().NumberOfRuns--;
        var entry = store.Save("000000000000", searchContext with { SelectedSlot = 1 }, "中文备注 🌱");
        var reopened = new SeedLibraryStore(directory, []).GetAll().Single();
        Check(reopened.Note == "中文备注 🌱" && reopened.Context!.SelectedSlot == 1, "Library reopen preserves note and selected seat");
        Check(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(searchContext.Players, json),
            JsonSerializer.SerializeToNode(reopened.Context!.Players, json)), "Library retains the captured table context");

        var icons = new ReflectionGameIconResolver("native-seed-library-check");
        using var characterIcons = new NativeCharacterPoolIconProvider(icons);
        var tooltip = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(), new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());
        var page = new AnalysisPage(runtime, icons, characterIcons,
            [BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Defect, BaseGameModelKeys.Characters.Regent], tooltip);
        page.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13("en"), RuntimeGameContentNameResolver.Create("en"));
        var persistence = new SearchWorkspace(Path.Combine(directory, "predictor"), false);
        var controller = new AnalysisPageController(page, runtime,
            new NullRuntimePredictionDiagnosticSink(), persistence,
            (_, _, _) => { });

        if (customResultOnly)
        {
            try { CheckCustomResultAnalysis(runtime, directory, solo, party, page, controller, Check); }
            finally { page.QueueFree(); tooltip.QueueFree(); }
            return;
        }
        controller.OpenSeedLibraryEntry(reopened);
        var actual = controller.CaptureSeedLibraryContext();
        Check(actual.Mode == WorldGameMode.Multiplayer && actual.SelectedSlot == 1 && actual.Ascension == searchContext.Ascension &&
            actual.Players.Select(p => (p.Slot, p.Character, p.UnlockSource))
                .SequenceEqual(searchContext.Players.Select(p => (p.Slot, p.Character, p.UnlockSource))),
            "Predictor opens complete roster and selected seat");
        Check(page.LastRequest!.PlayerSlotIndex == 1 && page.LastRequest.PlayersCount == party.Players.Count &&
            page.LastRequest.Character.CharacterKey == party.Players[1].Character, "Predictor request uses saved seat");
        Check(actual.Players.Select(p => p.AncientPremises).SequenceEqual(searchContext.Players.Select(p => p.AncientPremises)),
            "Predictor retains each player's Ancient premises");
        Check(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(actual.Players.Select(p => p.Unlocks), json),
            JsonSerializer.SerializeToNode(searchContext.Players.Select(p => p.Unlocks), json)), "Predictor recapture retains unlock values");
        Check(store.TryFind(reopened.Seed, actual, out var partyFavorite) && partyFavorite.Id == reopened.Id,
            "Opening and recapturing a neutral party finds the existing favorite");

        // Inspecting one seat preserves authored premises on the rest of the table.
        // A contradictory requirement cannot make an unrelated seat's document unusable.
        var held = SearchQuery.Empty with
        {
            OpeningRoute = new(BaseGameModelKeys.Relics.GoldenPearl),
            OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones, [BaseGameModelKeys.Relics.LeafyPoultice])
        };
        SeedLibraryContext HoldOnLastSeat(SearchQuery premise) => reopened.Context! with
        {
            Players = reopened.Context!.Players.Select(p => p.Slot == reopened.Context.Players.Count - 1
                ? p with { OpeningPremise = premise } : p).ToArray()
        };
        controller.OpenPredictionContext(reopened.Seed, HoldOnLastSeat(held));
        Check(page.LastRequest!.PlayerSlotIndex == 1 && JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(controller.CaptureSeedLibraryContext().Players[^1].OpeningPremise, json),
            JsonSerializer.SerializeToNode(held, json)), "A conflicting last-seat requirement survives opening the selected seat");
        var lastValid = page.LastFacts;
        bool invalidPremiseRejected = false;
        try
        {
            controller.OpenPredictionContext(reopened.Seed, HoldOnLastSeat(held with
            { OpeningRouteRelicRequirement = held.OpeningRouteRelicRequirement! with { OrderMode = BonesRouteOrderMode.ExactOrder } }));
        }
        catch (ArgumentException ex) when (ex.Message == "BonesExactOrderRequiresTwoDistinctRouteRelics")
        { invalidPremiseRejected = true; }
        Check(invalidPremiseRejected && ReferenceEquals(page.LastFacts, lastValid),
            "An invalid last-seat opening is rejected before replacing the selected seat's document");
        var twoPlayer = store.Save(reopened.Seed, searchContext with { Players = searchContext.Players.Take(2).ToArray(), SelectedSlot = 1 }, "2P");
        controller.OpenSeedLibraryEntry(twoPlayer);
        Check(controller.CaptureSeedLibraryContext().Players.Count == 2 && page.LastRequest!.PlayersCount == 2 &&
            page.LastRequest.PlayerSlotIndex == 1, "Opening a two-player favorite replaces the full four-player roster");

        var soloContext = SeedLibraryContextCapture.ForSearch(solo with { Query = solo.Query with { OpeningRoute = null } }, runtime);
        var soloEntry = store.Save("000000000000", soloContext, "solo");
        controller.OpenSeedLibraryEntry(soloEntry);
        var soloCaptured = controller.CaptureSeedLibraryContext();
        Check(soloCaptured.Mode == WorldGameMode.Singleplayer && soloCaptured.Players.Count == 1 &&
            page.LastRequest!.PlayersCount == 1 && page.LastRequest.PlayerSlotIndex == 0 &&
            page.LastRequest.Character.CharacterKey == solo.Character,
            "Opening solo clears previous party predictor context");
        Check(soloCaptured.Players[0].UnlockSource == soloContext.Players[0].UnlockSource &&
            JsonNode.DeepEquals(JsonSerializer.SerializeToNode(soloCaptured.Players[0].Unlocks, json),
                JsonSerializer.SerializeToNode(soloContext.Players[0].Unlocks, json)), "Solo predictor uses saved unlock context");
        Check(store.TryFind(soloEntry.Seed, soloCaptured, out var soloFavorite) && soloFavorite.Id == soloEntry.Id,
            "Opening and recapturing a default solo finds the existing favorite");
        page.SetSeedText("invalid!", commit: false);
        bool visibleInputRejected = false;
        try { controller.CaptureSeedLibraryContext(); }
        catch (InvalidOperationException) { visibleInputRejected = true; }
        Check(visibleInputRejected && !page.CanFavoriteVisibleSeed, "Invalid visible input cannot favorite the previous valid prediction");
        page.SetSeedText(soloEntry.Seed, commit: true);
        var candidate = new SearchCandidate("000000000000", runtime.Profile.ProfileId, solo.Character, solo.Ascension, "fixture",
            page.LastRequest!.Authority, SearchQueryEvaluation.Match(witnesses:
            [new("000000000000", "choice.2.fixture-route", [], [], "", null, [])])) { Facts = page.LastFacts };
        var witnessed = SeedLibraryContextCapture.WithWitness(soloContext, candidate);
        Check(witnessed.Players[0].Selection is { ChoiceSlot: 2, Route: "fixture-route", Explicit: true },
            "Search result transport extracts one explicit solo choice and route");
        CheckIncompleteInformationPresentation(page, page.LastRequest!, page.LastFacts!, Check);
        if (soloCaptured.Players[0].Selection is { ChoiceSlot: > 0, Route.Length: > 0 } validSelection)
        {
            var actualWitness = SeedLibraryContextCapture.WithWitness(soloContext, candidate with
            { Evaluation = candidate.Evaluation with { Witnesses = [new(candidate.Seed, $"choice.{validSelection.ChoiceSlot}.{validSelection.Route}", [], [], "", null, [])] } });
            var witnessedEntry = store.Save(candidate.Seed, actualWitness, "native witnessed opening");
            controller.OpenSeedLibraryEntry(witnessedEntry);
            Check(store.TryFind(candidate.Seed, controller.CaptureSeedLibraryContext(), out var witnessedFavorite) &&
                witnessedFavorite.Id == witnessedEntry.Id, "Native witnessed opening finds the existing favorite after reopen");
        }
        else Console.WriteLine("SEED_LIBRARY_WORKFLOW nativeWitnessRoundtrip=unavailable:no-concrete-native-selection");
        var partyDocument = new SeedPredictionFacts
        {
            Context = page.LastFacts!.Context, PredictorId = "transport-fixture", OriginalSeed = candidate.Seed, CanonicalSeed = candidate.Seed,
            Warnings = [], Diagnostics = [],
            Party = new(candidate.Seed, 0, runtime.Detection.NormalizedVersion, party.Ascension, "transport-fixture", [], [],
                party.Players.Select(p => new PlayerInitialOffers(p.Slot, p.Character,
                    [BaseGameModelKeys.Relics.CursedPearl, BaseGameModelKeys.Relics.GoldenPearl]) { UnlockSource = p.UnlockSource }).ToArray())
            {
                Transactions = [new(1, BaseGameModelKeys.Relics.GoldenPearl, PartyNeowIntent.PremiseOnly, [], [], [])
                    { OpeningRouteId = "party-route" }]
            }
        };
        var partyWitnessed = SeedLibraryContextCapture.WithWitness(searchContext, candidate with { Facts = partyDocument });
        Check(partyWitnessed.Players[1].Selection is { ChoiceSlot: 2, Route: "party-route", Explicit: false } &&
            partyWitnessed.Players.Where(p => p.Slot != 1).All(p => p.Selection is null),
            "Automatic witness stays on its slot without declaring a pickup");
        var declaredContext = searchContext with { Players = searchContext.Players.Select(p => p.Slot == 1
            ? p with { OpeningPremise = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.GoldenPearl) } } : p).ToArray() };
        Check(SeedLibraryContextCapture.WithWitness(declaredContext, candidate with { Facts = partyDocument }).Players[1].Selection!.Explicit,
            "Declared pickup premise retains its explicit witness");
        bool rosterRejected = false;
        try { SeedLibraryContextCapture.WithWitness(searchContext with { Players = searchContext.Players.Select(p => p.Slot == 1
            ? p with { Character = BaseGameModelKeys.Characters.Necrobinder } : p).ToArray() }, candidate with { Facts = partyDocument }); }
        catch (InvalidOperationException) { rosterRejected = true; }
        Check(rosterRejected, "Same-count mismatched roster cannot borrow result witness");
        string previousVersion = archivedHistory ? "0.113.1" : "0.110.2";
        var archived = entry with { Context = entry.Context! with { GameVersion = previousVersion } };
        controller.OpenSeedLibraryEntry(archived);
        var predicted = controller.CaptureSeedLibraryContext();
        Check(predicted.GameVersion == runtime.Detection.NormalizedVersion && archived.Context.GameVersion == previousVersion &&
            predicted.Players.Select(p => p.Character).SequenceEqual(archived.Context.Players.Select(p => p.Character)) &&
            predicted.SelectedSlot == archived.Context.SelectedSlot, "Archived party favorite predicts with current rules and original roster");
        var oldResult = new PersistedSearchResult { Seed = soloEntry.Seed, Context = soloContext with { GameVersion = previousVersion },
            ValidationDisposition = SearchDisposition.Match, QueryFingerprint = "archived" };
        controller.OpenSavedSearchResult(oldResult);
        var currentContext = controller.CaptureSeedLibraryContext();
        Check(page.LastFacts?.CanonicalSeed == oldResult.Seed && currentContext.GameVersion == runtime.Detection.NormalizedVersion &&
            controller.CaptureResultOrigin(currentContext).Provenance?.AppliesToCurrentContext == false &&
            oldResult.Context.GameVersion == previousVersion && oldResult.ValidationDisposition == SearchDisposition.Match,
            "Stored search result opens without transferring its historical confirmation");
        if (archivedHistory && Environment.GetEnvironmentVariable("RT2_ARCHIVED_LIBRARY_SAMPLE") is { Length: > 0 } sample)
        {
            var copiedFavorites = new SeedLibraryStore(sample, []);
            var copies = copiedFavorites.GetAll();
            foreach (var favorite in copies)
            {
                controller.OpenSeedLibraryEntry(favorite);
                Check(page.LastFacts?.CanonicalSeed == favorite.Seed, "Archived sample did not predict its saved seed");
            }
            Console.WriteLine($"ARCHIVED_LIBRARY_SAMPLE reopened={copies.Count}");
            // Range selections save preferences. Run those actual controls on an
            // isolated copy, so the same archived input can be exercised again.
            string archivedState = Path.Combine(sample, "RolltheSpire2", "state");
            string copy = Path.Combine(directory, "copied-searches");
            foreach (string original in Directory.EnumerateFiles(archivedState, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(copy, "RolltheSpire2", "state", Path.GetRelativePath(archivedState, original));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(original, destination);
            }
            var historicalStore = new SearchWorkspace(copy, false);
            var ids = File.ReadAllLines(Path.Combine(sample, "history-samples.txt"));
            CheckRealLibraryViews(runtime, sample, directory,
                ids.Take(2).Select(id => historicalStore.Workspace.QueryHistory.Single(h => h.Id == id)).ToArray(), Check);
            var historicalFrame = new RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame(runtime, persistence);
            try
            {
                CheckCopiedFavoriteRows(copiedFavorites, historicalStore, historicalFrame, Check);
                foreach (var id in ids)
                {
                    var record = historicalStore.Workspace.QueryHistory.Single(h => h.Id == id);
                    var evaluated = CheckHistory(historicalFrame, record);
                    Check(evaluated.Count == record.Results.Select(r => r.Seed).Distinct().Count(), "Real historical rows missing");
                    Console.WriteLine($"ARCHIVED_HISTORY version={record.Context?.GameVersion};seats={record.Context?.Players.Count};" +
                        string.Join(";", evaluated.Values.GroupBy(r => r.ValidationDisposition).Select(g => $"{g.Key}={g.Count()}")));
                }
            }
            finally { historicalFrame.Free(); }
        }
        var checkStore = new SearchWorkspace(Path.Combine(directory, "history-recheck"), false);
        var recheckFrame = new RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame(runtime, checkStore);
        var library = new SeedLibraryCanvas(new SeedLibraryStore(directory, []), checkStore, "zh");
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(library);
        try
        {
            var oldHistory = new QueryHistoryEntry { Id = "old-search", Draft = solo with { AncientEditor = null,
                Query = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
                    CombatPotionRewards = archivedHistory ? new(1, CombatRewardSequenceOrderMode.Ordered,
                        [new(CombatPotionSlotRequirement.NoDrop, null)]) : null } } };
            for (ulong ordinal = 0; ordinal < 64; ordinal++)
                oldHistory.Results.Add(new() { Seed = Beta110SeedCodec.FormatOrdinal(ordinal), Context = ordinal == 0 ? null : oldResult.Context,
                    ValidationDisposition = SearchDisposition.Match });
            oldHistory.QueryKey = QueryHistoryIdentity.Key(oldHistory.Draft);
            oldHistory.RunCount = 1; oldHistory.Context = oldResult.Context;
            checkStore.Workspace.QueryHistory.Add(oldHistory);
            Task<Dictionary<string, PersistedSearchResult>>? pending = null;
            library.CheckSavedSeeds = (draft, key, seeds, cancel) => pending = recheckFrame.CheckSavedSeeds(draft, key, seeds, cancel);
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            ChooseRange(library, RecordDisplayRange.All);
            void Present()
            {
                var type = library.GetType();
                for (int i = 0; i < 4000 && HarmonyLib.AccessTools.Field(type, "_presentation").GetValue(library) != null; i++)
                    HarmonyLib.AccessTools.Method(type, "TickPresentation").Invoke(library, null);
            }
            var cursor = JsonSerializer.Serialize(checkStore.Cursor);
            var editor = JsonSerializer.Serialize(recheckFrame.CaptureDraft());
            ProcessLibraryChecks(library);
            var observations = pending!.GetAwaiter().GetResult();
            HarmonyLib.AccessTools.Method(library.GetType(), "PollRecheck").Invoke(library, [0d]);
            Present();
            Check(library.FindChildren("HistoryResultRow*", "HBoxContainer", owned: false).OfType<HBoxContainer>().Any(row =>
                row.GetChildren().OfType<Label>().Any(label => label.Text.Contains("仍符合"))) &&
                JsonSerializer.Serialize(recheckFrame.CaptureDraft()) == editor,
                "Opening history automatically shows current hits and preserves the active editor");
            Check(observations.Count == oldHistory.Results.Count &&
                observations.Values.Any(r => r.ValidationDisposition == SearchDisposition.Match) &&
                observations.Values.Any(r => r.ValidationDisposition == SearchDisposition.NoMatch) &&
                observations.Values.All(r => r.Context?.GameVersion == runtime.Detection.NormalizedVersion) &&
                oldHistory.Results[0].Context is null && oldHistory.Results.Skip(1).All(r => r.Context?.GameVersion == previousVersion) &&
                oldHistory.Results.All(r => r.ValidationDisposition == SearchDisposition.Match) && cursor == JsonSerializer.Serialize(checkStore.Cursor) &&
                !checkStore.Runtime.Receiving, "Checked the saved seeds only, retaining original receipts and producing fresh matches and misses");
            if (archivedHistory)
            {
                CheckOldFavoriteScope(recheckFrame, oldHistory, observations, Path.Combine(directory, "old-favorite-scope"), Check);
                var absent = new ModelKey(BaseGameModelKeys.Categories.Card, "RT2_MISSING_HISTORY_CARD");
                var required = new NeowStructuredEffectSearchCondition(BaseGameModelKeys.Relics.LeafyPoultice,
                    NeowStructuredConditionKind.ExactUnorderedPair, NeowStructuredEffectScope.TransformResults,
                    NeowStructuredOutputKind.Card, [absent]);
                string seed = oldHistory.Results[0].Seed;
                SearchDisposition? CheckOldCondition(SearchQuery conditions) =>
                    recheckFrame.CheckSavedSeeds(solo with { Query = conditions }, "archived-condition", [seed],
                        CancellationToken.None).GetAwaiter().GetResult()[seed].ValidationDisposition;
                long issueRevision = RuntimeIssueLedger.Current.Revision;
                Check(CheckOldCondition(SearchQuery.Empty with { StructuredOpeningEffects = [required] }) == SearchDisposition.NoMatch,
                    "A missing required card rules out the saved transform even without a local archive fixture");
                var astrolabe = new ModelKey("RELIC", "ASTROLABE");
                var transform = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
                    false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [absent])
                {
                    AncientSource = TransformationAncientSource.Astrolabe, AncientAct = 2,
                    ResultRequirements = [new(["A.ASTROLABE"], TransformationAggregatePredicate.ContainsMultiset, 0, [absent, absent])]
                };
                Check(CheckOldCondition(SearchQuery.Empty with { AncientBranches = [new(2, new("EVENT", "DARV"), [astrolabe], [])],
                        TransformationAggregate = transform }) == SearchDisposition.NoMatch,
                    "A required retired card rules out a saved Astrolabe multiset");
                foreach (var order in new[] { CombatRewardSequenceOrderMode.Ordered, CombatRewardSequenceOrderMode.Unordered })
                {
                    var sixth = SearchQuery.Empty with { CombatCardRewards = new(6, order, [null, null, null, null, null, absent]) };
                    Check(CheckOldCondition(sixth) == SearchDisposition.NoMatch,
                        $"A required card absent from the current game rules out the original six-battle request ({order})");
                    var secondSeat = SearchQuery.Empty with { Players = party.Players.Select(p =>
                        new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty) {
                            Conditions = p.Slot == 1 ? sixth : SearchQuery.Empty }).ToArray() };
                    Check(recheckFrame.CheckSavedSeeds(party with { Query = secondSeat }, "archived-seat", [seed],
                            CancellationToken.None).GetAwaiter().GetResult()[seed].ValidationDisposition == SearchDisposition.NoMatch,
                        $"The other player's required card rules out the shared seed ({order})");
                }
                var missingPotion = new ModelKey(BaseGameModelKeys.Categories.Potion, "RT2_MISSING_HISTORY_POTION");
                var missingRelic = new ModelKey(BaseGameModelKeys.Categories.Relic, "RT2_MISSING_HISTORY_RELIC");
                Check(CheckOldCondition(SearchQuery.Empty with { CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered,
                        [new(CombatPotionSlotRequirement.DropSpecific, missingPotion)]) }) == SearchDisposition.NoMatch &&
                    CheckOldCondition(SearchQuery.Empty with { MerchantColorlessSequenceConditions = [
                        new(2, CombatRewardSequenceOrderMode.Unordered, MerchantColorlessSlot.Uncommon, [null, absent])] }) == SearchDisposition.NoMatch &&
                    CheckOldCondition(SearchQuery.Empty with { RelicShopSequenceConditions = [
                        new(1, CombatRewardSequenceOrderMode.Ordered, [missingRelic])] }) == SearchDisposition.NoMatch,
                    "Mandatory potion and merchant slots need their original identities too");
                Check(CheckOldCondition(SearchQuery.Empty with { CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Ordered, [absent]) })
                    == SearchDisposition.Unknown, "A malformed saved sequence is not a proven miss");
                var firstBattle = new CombatCardRewardSequenceSearchCondition(1, CombatRewardSequenceOrderMode.Ordered,
                    [new ModelKey(BaseGameModelKeys.Categories.Card, "BODY_SLAM")]);
                var activeOnly = CheckOldCondition(SearchQuery.Empty with { CombatCardRewards = firstBattle });
                Check(activeOnly is SearchDisposition.Match or SearchDisposition.NoMatch &&
                    CheckOldCondition(SearchQuery.Empty with { CombatCardRewards = firstBattle with {
                        Slots = [firstBattle.Slots[0], absent] } }) == activeOnly,
                    "A retired card outside the active prefix cannot block rechecking the saved battle");
                var alternatives = new RelicSequenceSearchCondition(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1,
                    new([BaseGameModelKeys.Relics.GoldenPearl, missingRelic], [], []));
                var observed = alternatives with { Keys = new([BaseGameModelKeys.Relics.GoldenPearl], [], []) };
                var control = CheckOldCondition(SearchQuery.Empty with { RelicSequenceConstraints = [observed] });
                var mixed = CheckOldCondition(SearchQuery.Empty with { RelicSequenceConstraints = [alternatives] });
                Check(control is SearchDisposition.Match or SearchDisposition.NoMatch && mixed == control &&
                    RuntimeIssueLedger.Current.Revision == issueRevision,
                    $"The observed common relic slot decides the original Any without dropping a key or a runtime incident: {control}/{mixed}");
                Check(observations.Values.Any(item => item.ValidationDisposition == SearchDisposition.NoMatch &&
                    item.ValidationIssue.Contains("\nroute=")), "Current recheck gives the rejected opening routes for a proven miss");
                // Recheck runs the saved conditions in the selected environment, including its unlocks.
                var current = oldHistory.Draft with { Environment = checkStore.SearchEnvironment, UseFullUnlocks = true };
                var compiled = current.Compile(runtime, out _);
                var plan = SearchPreparationCompiler.Compile(compiled, new(Beta110SeedCodec.FormatOrdinal(0), 64, 65, 1)).Plan!;
                var searchStore = new SearchWorkspace(Path.Combine(directory, "compared-cpu-search"), false);
                searchStore.BindPreparedResultWorkspace(searchStore.PrepareResultWorkspace(compiled.SemanticFingerprint,
                    oldHistory.Draft, SeedLibraryContextCapture.ForSearch(oldHistory.Draft, runtime), skipExactValidation: false));
                var watch = Stopwatch.StartNew();
                var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
                var routes = new Dictionary<string, string>();
                try
                {
                    session.Completion.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                    while (session.TryReadCandidate(out var hit))
                    {
                        searchStore.AppendResult(hit!, compiled.SemanticFingerprint);
                        session.AcknowledgeCandidate(hit!.Seed);
                    }
                    foreach (var delivered in searchStore.DisplayResults) routes.Add(delivered.Seed, delivered.WitnessOpeningRouteId);
                    var checkpoint = session.CaptureContinuation()!;
                    var expected = observations.Values.Where(row => row.ValidationDisposition == SearchDisposition.Match).ToArray();
                    Console.WriteLine($"HISTORY_RECHECK_SEARCH elapsedMs={watch.Elapsed.TotalMilliseconds:F1};next={checkpoint.NextOrdinal};hits={routes.Count};expected={expected.Length};" +
                        string.Join(",", routes.OrderBy(pair => pair.Key).Select(pair => pair.Key + "=" + pair.Value)));
                    Check(routes.Count > 0 && routes.Count == expected.Length && expected.All(row =>
                        row.WitnessOpeningRouteId.Length > 0 && routes.GetValueOrDefault(row.Seed) == row.WitnessOpeningRouteId) &&
                        checkpoint.NextOrdinal == 64 && checkpoint.PendingCandidates.Count == 0,
                        "Current historical hits and opening witnesses agree with a full CPU search of the same seeds");
                }
                finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

                _failureSeed = routes.Keys.First();
                var harmony = new HarmonyLib.Harmony("rt2.check.history-witness-failure");
                var method = HarmonyLib.AccessTools.Method(typeof(SeedLibraryContextCapture), nameof(SeedLibraryContextCapture.WithWitness));
                try
                {
                    harmony.Patch(method, prefix: new HarmonyLib.HarmonyMethod(typeof(SeedLibraryWorkflowChecks), nameof(FailOneWitness)));
                    var retry = CheckHistory(recheckFrame, oldHistory);
                    Check(retry.Count == observations.Count && observations.All(pair =>
                        retry[pair.Key].ValidationDisposition == pair.Value.ValidationDisposition) &&
                        retry[_failureSeed].ExecutionWarnings.Any(w => w.Contains("test witness projection failure")) &&
                        retry[_failureSeed].WitnessOpeningRouteId == observations[_failureSeed].WitnessOpeningRouteId,
                        "A failed detail projection keeps each Exact verdict and its route, with the failing seed diagnosed");
                    library.CheckSavedSeeds = (_, _, _, _) => Task.FromResult(retry);
                    library.OpenLibraryView();
                    ProcessLibraryChecks(library);
                    Present();
                    bool ShowsProjectionFailure() => library.FindChildren("*", "Label", owned: false).OfType<Label>().Any(label =>
                        label.Text.Contains("test witness projection failure"));
                    Check(!ShowsProjectionFailure(), "History keeps technical projection diagnostics folded by default");
                    ((Button)library.FindChild("LibraryOriginalRecord", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
                    Present();
                    var messages = JsonUiTextProvider.CreateUi13("zh");
                    var warningButton = library.FindChildren("*", "Button", owned: false).OfType<Button>()
                        .First(button => button.Text == messages.Get("workflow.execution_warning"));
                    warningButton.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(!ShowsProjectionFailure() && library.FindChildren("*", "Label", owned: false).OfType<Label>()
                            .Any(label => label.Visible && label.Text == messages.Get("workflow.execution_warning_detail")),
                        "The original record explains the execution warning in the player's language");
                }
                finally { harmony.Unpatch(method, HarmonyLib.HarmonyPatchType.Prefix, harmony.Id); }

                var capture = HarmonyLib.AccessTools.Method(typeof(SeedLibraryContextCapture), nameof(SeedLibraryContextCapture.ForSearch));
                var evaluate = HarmonyLib.AccessTools.Method(typeof(RuntimeProfileRegistry), nameof(RuntimeProfileRegistry.ObserveFromRootHash));
                try
                {
                    harmony.Patch(capture, prefix: new HarmonyLib.HarmonyMethod(typeof(SeedLibraryWorkflowChecks), nameof(FailContextCapture)));
                    harmony.Patch(evaluate, prefix: new HarmonyLib.HarmonyMethod(typeof(SeedLibraryWorkflowChecks), nameof(FailOneExact)));
                    var retry = CheckHistory(recheckFrame, oldHistory);
                    Check(retry.Count == observations.Count && retry.Values.All(item => item.Context is null &&
                        item.ExecutionWarnings.Any(w => w.Contains("test context capture failure"))) &&
                        retry[_failureSeed].ValidationDisposition == SearchDisposition.Unknown &&
                        retry[_failureSeed].ValidationIssue.Contains("test foreign cancellation") &&
                        observations.Where(pair => pair.Key != _failureSeed).All(pair =>
                            retry[pair.Key].ValidationDisposition == pair.Value.ValidationDisposition &&
                            retry[pair.Key].WitnessOpeningRouteId == pair.Value.WitnessOpeningRouteId),
                        "A detail capture failure and unrelated one-seed cancellation preserve all independent Exact verdicts");
                }
                finally
                {
                    harmony.Unpatch(capture, HarmonyLib.HarmonyPatchType.Prefix, harmony.Id);
                    harmony.Unpatch(evaluate, HarmonyLib.HarmonyPatchType.Prefix, harmony.Id);
                    _failureSeed = "";
                }
            }
        }
        finally { library.Free(); recheckFrame.Free(); }
        CheckTrialHistory(runtime, solo, Path.Combine(directory, "trial-history"), Check);
        if (archivedHistory)
        {
            CheckLinkedFavoriteOpenings(runtime, Path.Combine(directory, "linked-openings"), Check);
            page.Free(); tooltip.Free();
            Console.WriteLine($"ARCHIVED_HISTORY_WORKFLOW checks={checks};failures=0");
            return;
        }
        CheckSearchOriginRoundtrips(page, controller, runtime, solo, Path.Combine(directory, "search-origin"), Check);
        CheckManualPendingQuota(runtime, solo, Path.Combine(directory, "manual-pending-quota"), Check);
        CheckPredictorPartyConfiguration(page, controller, persistence, Path.Combine(directory, "predictor"), runtime, party, Check);
        page.Free(); tooltip.Free();
        Console.WriteLine($"SEED_LIBRARY_WORKFLOW checks={checks};failures=0;seedScans=0");
    }

    private static void CheckLinkedFavoriteOpenings(ModRuntimeSnapshot runtime, string directory, Action<bool, string> check)
    {
        const string seed = "000000000552";
        var silent = BaseGameModelKeys.Characters.Silent;
        var ironclad = BaseGameModelKeys.Characters.Ironclad;
        var signature = SearchEnvironmentSignatureBuilder.Capture(runtime, SeedSearchEnvironment.Ordinary);
        var data = OrdinarySearchData.TryGet(runtime.Detection.NormalizedVersion, out var inputs) ? inputs :
            throw new InvalidOperationException("Missing ordinary reward data");
        var workspace = new SearchWorkspace(directory, false);
        workspace.EnsureEnvironment(signature);
        var frame = new QueryWorkbenchFrame(runtime, workspace);

        WorkbenchSearchDraft Goal(int battle, string reward, string? transform = null, int? count = null)
        {
            var slots = new ModelKey?[battle];
            slots[^1] = new("CARD", reward);
            var local = SearchQuery.Empty with
            {
                CombatCardRewards = new(battle, CombatRewardSequenceOrderMode.Ordered, slots),
                AllowAnyCombatRewardOpening = true
            };
            var query = SearchQuery.Empty;
            if (transform is not null)
            {
                var card = new ModelKey("CARD", transform);
                const TransformationAggregatePredicate predicate = TransformationAggregatePredicate.ContainsMultiset;
                query = query with { LegacyWorld = query.LegacyWorld with
                    { AncientIdentityFilters = [new(3, new([new("EVENT", "DARV")], [], []))] } };
                local = local with
                {
                    AncientBranches = [new(3, new("EVENT", "DARV"), [new("RELIC", "PANDORAS_BOX")], [])],
                    TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any,
                        false, false, false, predicate, 0, [card])
                    {
                        AncientSource = TransformationAncientSource.PandorasBox, AncientAct = 3,
                        PandoraAutomaticCount = 9, PandoraCountOverride = count,
                        ResultRequirements = [new(["A.PANDORAS_BOX"], predicate, 0, [card])]
                    }
                };
            }
            query = query with { Players = [new(0, ModelKeySetFilter.Empty),
                new(1, ModelKeySetFilter.Empty) { Conditions = local }] };
            return new(silent, 0, query, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, Mode = WorldGameMode.Multiplayer, UseFullUnlocks = true,
                Environment = SeedSearchEnvironment.Ordinary, GameVersion = runtime.Detection.NormalizedVersion,
                Profile = runtime.Profile.ProfileId,
                Players = [new(0, silent, data.FullUnlocks(), "AssumedFullyUnlocked"),
                    new(1, ironclad, data.FullUnlocks(), "AssumedFullyUnlocked")]
            };
        }

        void Verify(WorkbenchSearchDraft first, WorkbenchSearchDraft last, bool different)
        {
            var folder = Path.Combine(directory, different ? "two-picks" : "one-pick");
            var store = new SeedLibraryStore(folder, []);
            string firstKey = QueryHistoryIdentity.Key(first), lastKey = QueryHistoryIdentity.Key(last);
            foreach (var draft in new[] { first, last })
            {
                string key = QueryHistoryIdentity.Key(draft);
                var row = frame.CheckSavedSeeds(draft, key, [seed], CancellationToken.None).GetAwaiter().GetResult()[seed];
                check(row is { ValidationDisposition: SearchDisposition.Match, Context: not null } &&
                    row.Context.Players[1].Selection is { Explicit: false }, $"P2 automatic witness for {key}: {row.ValidationIssue}");
                store.Save(seed, row.Context!, "Two filters", key, row.SourceAssociation, queryIntent: draft,
                    resultProvenance: SeedLibraryResultProvenance.From(row, row.SourceAssociation) with
                        { RecordedEnvironment = signature.Snapshot() });
            }
            store = new SeedLibraryStore(folder, []);
            var entry = store.GetAll().Single();
            check(entry.SavedQueries.Count == 2 && entry.ResultProvenance?.SourceQueryKey == lastKey &&
                workspace.Workspace.QueryHistory.Count == 0, "Both goals survive without any source history");
            var fresh = new Dictionary<string, PersistedSearchResult>();
            void Click(SearchDisposition? replacement = null, bool ignoreOrigin = false, bool noMatches = false)
            {
                var library = new SeedLibraryCanvas(store, workspace, "en", gameVersion: runtime.Detection.NormalizedVersion);
                library.CheckSavedSeeds = (draft, key, seeds, cancel) =>
                {
                    if (!fresh.TryGetValue(key, out var row))
                        fresh[key] = row = frame.CheckSavedSeeds(draft, key, seeds, cancel).GetAwaiter().GetResult()[seed];
                    // A Match without a captured context is still true, but cannot open analysis.
                    if (noMatches || key == lastKey && replacement.HasValue)
                        row = new() { Seed = seed, ValidationDisposition = replacement };
                    return Task.FromResult(new Dictionary<string, PersistedSearchResult> { [seed] = row });
                };
                PersistedSearchResult? prediction = null;
                library.OpenRecheckedFavoriteRequested += (_, result) => prediction = result;
                SeedLibraryEntry? original = null;
                library.OpenRequested += saved => original = saved;
                ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(library);
                try
                {
                    if (ignoreOrigin) ChooseRange(library, RecordDisplayRange.All);
                    ProcessLibraryChecks(library);
                    void Press(string name) => ((Button)library.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                    Button[] Picks() => library.FindChildren("PredictFavoriteMatch*", "Button", true, false).OfType<Button>().ToArray();
                    Press("PredictFavorite");
                    if (noMatches)
                    {
                        check(original?.Id == entry.Id && prediction is null && Picks().Length == 0,
                            "When no link matches, the original bookmark opens without a current verdict");
                        return;
                    }
                    check(ReferenceEquals(prediction, fresh[replacement.HasValue || ignoreOrigin ? firstKey : lastKey]),
                        $"Use the latest openable current witness, then a fresh fallback ({replacement})");
                    var picks = Picks();
                    check(picks.Length == (different && !replacement.HasValue ? 2 : 0), "Only distinct openings need quick actions");
                    if (replacement.HasValue) return;
                    var routes = fresh.Values.Select(r => r.Context!.Players[1].Selection!.Route).ToArray();
                    check(different ? routes.Any(r => r.EndsWith("NUTRITIOUS_OYSTER")) && routes.Any(r => r.EndsWith("LEAFY_POULTICE")) :
                        routes.Distinct().Count() == 1, "Same seed can prove separate goals with the same or different picks");
                    void CheckRows(Button[] rows)
                    {
                        var selected = new HashSet<PersistedSearchResult>();
                        foreach (var button in rows)
                        {
                            prediction = null;
                            button.EmitSignal(BaseButton.SignalName.Pressed);
                            selected.Add(prediction!);
                        }
                        check(selected.SetEquals(fresh.Values), "Each linked goal opens only its own current result");
                    }
                    if (different) CheckRows(picks);
                    Press("LibraryOriginalRecord");
                    ProcessLibraryChecks(library);
                    CheckRows(Picks());
                    string details = string.Join("\n", library.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text));
                    check(different ? details.Contains("Demon Form") && details.Contains("Juggling") :
                        details.Contains("4 battles") && details.Contains("6 battles"), "Expanded record identifies each saved goal");
                }
                finally { library.Free(); }
            }
            Click();
            check(store.GetAll().Single() == entry && workspace.Workspace.QueryHistory.Count == 0, "Opening any linked result is read-only");
            if (!different) return;
            Click(SearchDisposition.NoMatch);
            Click(SearchDisposition.Unknown);
            Click(SearchDisposition.Match);
            Click(SearchDisposition.Unknown, noMatches: true);
            const string legacy = "old-favorite-query";
            workspace.Workspace.LegacyQueryAliases[legacy] = lastKey;
            store.Save(seed, entry.Context!, entry.Note, resultProvenance: entry.ResultProvenance! with { SourceQueryKey = legacy });
            Click();
            store.Save(seed, entry.Context!, entry.Note, resultProvenance: entry.ResultProvenance! with { SourceSeed = "000000000553" });
            Click(ignoreOrigin: true);
        }
        try
        {
            Verify(Goal(1, "SWORD_BOOMERANG", "DEMON_FORM"), Goal(1, "SWORD_BOOMERANG", "JUGGLING", 9), true);
            Verify(Goal(4, "ANGER"), Goal(6, "SETUP_STRIKE"), false);
            Console.WriteLine($"LINKED_FAVORITE_PASS seed={seed} P2=Oyster/Leafy samePick=4/6 fallback=miss/unknown/no-context");
        }
        finally { frame.Free(); }
    }

    private static void CheckTrialHistory(ModRuntimeSnapshot runtime, WorkbenchSearchDraft solo, string directory,
        Action<bool, string> check)
    {
        var trial = new TransformationAggregateCondition(TransformationOpening.None, TransformationPickupOrder.Any,
            false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [new("CARD", "PERFECTED_STRIKE")])
        {
            Symbiote = true, TrialNondescript = true,
            ResultRequirements = [new(["E.SYMBIOTE", "E.TRIAL"], TransformationAggregatePredicate.ContainsMultiset, 0,
                [new("CARD", "PERFECTED_STRIKE")])]
        };
        var draft = solo with { AncientEditor = null, Query = SearchQuery.Empty with
        {
            TransformationAggregate = trial,
            EventSequenceConstraints =
            [
                new(3, null, SearchSequenceRangeMode.FirstN, 25, new([new("EVENT", "SYMBIOTE")], [], [])),
                new(3, null, SearchSequenceRangeMode.FirstN, 25, new([new("EVENT", "TRIAL")], [], []))
            ]
        } };
        const string wrongCase = "0000000000E2";
        string correctCase = Enumerable.Range(0, 64).Select(value => Beta110SeedCodec.FormatOrdinal((ulong)value))
            .First(seed => !EventResultTransformSemantics.RejectsTrialCase(runtime.Profile.ComputeRootSeed(seed),
                EventResultConditionKind.TrialNondescriptInitialBasicsContains, 0));
        // The archived row form is from an uncorrected CPU run independently reproduced
        // against the old product. No old candidate pool belongs in the stored draft.
        const string oldFingerprint = "profile=Beta111|game=0.111.0|transformationAggregate=None|Any|False|False|False|True|True";
        var store = new SearchWorkspace(directory, false);
        store.EnsureEnvironment(new() { CaptureComplete = true, Fingerprint = "trial-history-fixture",
            GameVersionIdentity = runtime.Detection.NormalizedVersion });
        var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
        var saved = store.PrepareResultWorkspace(oldFingerprint, draft, context);
        var history = saved.History!;
        var association = new SeedQueryAssociation(history.QueryKey, SeedQueryAssociationKind.VerifiedFromSearch,
            history.EnvironmentFingerprint, history.Id);
        history.Results.Add(new() { Seed = wrongCase, Context = context, ValidationDisposition = SearchDisposition.Match,
            QueryFingerprint = oldFingerprint, SourceAssociation = association, WitnessOpeningRouteId = "original-route" });
        history.Results.Add(new() { Seed = correctCase, Context = context, ValidationDisposition = SearchDisposition.Match,
            QueryFingerprint = oldFingerprint, SourceAssociation = association });
        store.BindPreparedResultWorkspace(saved);
        store.FlushAll();
        string state = Path.Combine(directory, "RolltheSpire2", "state");
        var favorites = new SeedLibraryStore(state, []);
        var legacyFavorite = favorites.Save(wrongCase, context, "archived", association: association, resultProvenance:
            SeedLibraryResultProvenance.From(history.Results[0], association));
        string archiveBeforeCheck = File.ReadAllText(Path.Combine(state, "search_workspace.json"));

        store = new(directory, false);
        history = store.Workspace.QueryHistory.Single();
        var original = history.Results.Single(row => row.Seed == wrongCase);
        var harmless = history.Results.Single(row => row.Seed == correctCase);
        var action = store.ResultAction(original, history.Id);
        var favoriteView = store.PresentFavorite(legacyFavorite);
        check(action.Provenance.IsHistoricalTrialMatch && action.Association?.Kind == SeedQueryAssociationKind.HistoricalFromSearch &&
            favoriteView.ResultProvenance is { IsHistoricalTrialMatch: false, TrialEvidence: FavoriteTrialEvidence.ConflictingCase } &&
            favoriteView.QueryAssociations.Single().Kind == SeedQueryAssociationKind.HistoricalFromSearch &&
            !store.IsHistoricalTrialMatch(harmless, history) &&
            store.ResultAssociation(correctCase, history)?.Kind == SeedQueryAssociationKind.VerifiedFromSearch &&
            original.EffectiveValidationDisposition == SearchDisposition.Match && original.SourceAssociation == association &&
            original.WitnessOpeningRouteId == "original-route", "Only the wrong old Trial case has historical confidence");

        string detachedFolder = Path.Combine(directory, "projected-favorite");
        _ = new SeedLibraryStore(detachedFolder, []).Save(wrongCase, context, "from old search",
            association: action.Association, resultProvenance: action.Provenance);
        var detached = new SeedLibraryStore(detachedFolder, []).GetAll().Single();
        check(detached.ResultProvenance?.IsHistoricalTrialMatch == true &&
            detached.QueryAssociations.Single().Kind == SeedQueryAssociationKind.HistoricalFromSearch,
            "A newly saved favorite retains historical confidence independently of the source row");

        var recheckFrame = new RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame(runtime, store);
        var library = new SeedLibraryCanvas(favorites, store, "zh");
        ((SceneTree)Engine.GetMainLoop()).CurrentScene.AddChild(library);
        try
        {
            void Present()
            {
                var type = library.GetType();
                for (int i = 0; i < 4000 && HarmonyLib.AccessTools.Field(type, "_presentation").GetValue(library) != null; i++)
                    HarmonyLib.AccessTools.Method(type, "TickPresentation").Invoke(library, null);
            }
            string[] RowLabels() => ((HBoxContainer)library.FindChild("HistoryResultRow" + wrongCase, owned: false))
                .GetChildren().OfType<Label>().Select(label => label.Text).ToArray();
            Task<Dictionary<string, PersistedSearchResult>>? pending = null;
            Exception? setupFailure = null;
            library.CheckSavedSeeds = (originalDraft, key, seeds, cancel) =>
            {
                try { return pending = recheckFrame.CheckSavedSeeds(originalDraft, key, seeds, cancel); }
                catch (Exception exception) { setupFailure = exception; throw; }
            };
            foreach (var locale in new[] { "zh", "en" })
            {
                var text = JsonUiTextProvider.CreateUi13(locale);
                var workbench = new RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame(runtime, store);
                try
                {
                    var workbenchRows = new VBoxContainer();
                    workbench.AddChild(workbenchRows);
                    var type = workbench.GetType();
                    HarmonyLib.AccessTools.Field(type, "_resultRows").SetValue(workbench, workbenchRows);
                    HarmonyLib.AccessTools.Field(type, "_text").SetValue(workbench, text);
                    HarmonyLib.AccessTools.Field(type, "_language").SetValue(workbench, locale);
                    HarmonyLib.AccessTools.Method(type, "RenderResults").Invoke(workbench, null);
                    var labels = workbenchRows.FindChildren("*", "Label", owned: false).OfType<Label>().Select(label => label.Text).ToArray();
                    check(labels.Any(label => label.Contains(wrongCase + " · " + text.Get("workflow.trial_history_match"), StringComparison.Ordinal)) &&
                        labels.Contains(text.Format("workbench.result_records_shown", 2)) && labels.Contains(text.Get("workflow.trial_history_warning")),
                        "Workbench separates historical receipts from model-confirmed totals and labels in both languages");
                }
                finally { workbench.Free(); }
                library.Refresh(locale);
                library.ShowSection(SeedLibraryCanvas.LibrarySection.Favorites);
                ChooseRange(library, RecordDisplayRange.All);
                Present();
                check(!library.FindChildren("*", "Label", owned: false).OfType<Label>().Any(label =>
                    label.Text == text.Get("workflow.favorite_trial_conflict")), "Favorite receipt stays folded by default");
                ((Button)library.FindChild("LibraryOriginalRecord", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
                Present();
                check(library.FindChildren("*", "Label", owned: false).OfType<Label>().Any(label =>
                    label.Text == text.Get("workflow.favorite_trial_conflict")), "Favorite details show the original receipt and known case conflict in both languages");
                library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
                ChooseRange(library, RecordDisplayRange.All);
                Present();
                check(RowLabels().Contains(wrongCase) && !RowLabels().Any(label =>
                    label.Contains(text.Get("workflow.trial_history_match"), StringComparison.Ordinal)), "Default history row shows the seed without its original verdict");
                ((Button)library.FindChild("LibraryOriginalRecord", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
                Present();
                check(RowLabels().Any(label => label.Contains(text.Get("workflow.trial_history_match"), StringComparison.Ordinal)),
                    "Original history record reveals the localized historical verdict");
            }
            ProcessLibraryChecks(library);
            var rechecked = (pending ?? throw new InvalidOperationException("Historical Trial recheck failed to start", setupFailure)).GetAwaiter().GetResult();
            HarmonyLib.AccessTools.Method(library.GetType(), "PollRecheck").Invoke(library, [0d]);
            Present();
            check(rechecked[wrongCase].EffectiveValidationDisposition == SearchDisposition.NoMatch &&
                ((Label)library.FindChild("HistorySeedStatus" + wrongCase, owned: false)).Text == "No longer matches",
                "A currently ruled-out Trial seed remains in its original row with its current verdict");
        }
        finally { library.Free(); recheckFrame.Free(); }

        var reopened = new SearchWorkspace(directory, false);
        var retained = reopened.Workspace.QueryHistory.Single().Results.Single(row => row.Seed == wrongCase);
        check(File.ReadAllText(Path.Combine(state, "search_workspace.json")) == archiveBeforeCheck &&
            reopened.ResultAction(retained).Provenance.IsHistoricalTrialMatch &&
            new SeedLibraryStore(state, []).GetAll().Single().QueryAssociations.Single().Kind == SeedQueryAssociationKind.VerifiedFromSearch &&
            retained.WitnessOpeningRouteId == "original-route", "Checking and reopening preserve original evidence and project its historical status again");

        // The result history retains only the latest 30 distinct seeds. A bookmark
        // is independent of this quota, even after another run of the same request.
        draft.Compile(runtime, out var authority);
        string revisedFingerprint = oldFingerprint + "|" + TransformationAggregateCondition.IndependentTrialCaseRevision;
        reopened.EnsureEnvironment(new() { CaptureComplete = true, Fingerprint = "trial-history-fixture",
            GameVersionIdentity = runtime.Detection.NormalizedVersion });
        var more = reopened.PrepareResultWorkspace(revisedFingerprint, draft, context);
        reopened.BindPreparedResultWorkspace(more);
        for (ulong ordinal = 1000; ordinal < 1000 + SearchWorkspace.ResultsPerQuery; ordinal++)
            reopened.AppendResult(new(Beta110SeedCodec.FormatOrdinal(ordinal), context.Profile, solo.Character, solo.Ascension,
                "quota-fixture", authority, new SearchQueryEvaluation(SearchDisposition.NotEvaluatedByPolicy, [], [], [])), revisedFingerprint);
        favorites.UpdateInformation(legacyFavorite.Id, "Renamed", "Retain original search");
        reopened.FlushAll();
        var afterQuota = new SearchWorkspace(directory, false);
        var archivedFavorite = new SeedLibraryStore(state, []).GetAll().Single();
        var bounded = afterQuota.Workspace.QueryHistory.Single();
        check(bounded.Id == history.Id && bounded.Results.Count == SearchWorkspace.ResultsPerQuery &&
            bounded.Results.All(r => r.Seed != wrongCase && r.QueryFingerprint == revisedFingerprint) &&
            archivedFavorite.Title == "Renamed" && afterQuota.PresentFavorite(archivedFavorite).QueryAssociations.Single().Kind ==
                SeedQueryAssociationKind.HistoricalFromSearch,
            "Original Trial contradiction survives source-row eviction, a second run, rename and restart");

        var originalSource = archivedFavorite.ResultProvenance!;
        var changed = favorites.Save(correctCase, context with { Ascension = context.Ascension == 0 ? 1 : 0 },
            "different seed and context", association: association, resultProvenance: originalSource);
        check(afterQuota.PresentFavorite(changed).ResultProvenance is { AppliesToCurrentContext: false,
                TrialEvidence: FavoriteTrialEvidence.ConflictingCase, SourceSeed: wrongCase } &&
            changed.QueryAssociations.Count == 0, "A changed favorite reports the conflict only on its original seed");
        var missing = new SearchWorkspace(Path.Combine(directory, "no-source"), false);
        var modern = SeedLibraryResultProvenance.From(new PersistedSearchResult { Seed = correctCase, Context = context,
            QueryFingerprint = revisedFingerprint, ValidationDisposition = SearchDisposition.Match }, association);
        check(missing.PresentFavorite(archivedFavorite).ResultProvenance is { IsHistoricalTrialMatch: false,
                TrialEvidence: FavoriteTrialEvidence.SourceMatchOnly } &&
            missing.PresentFavorite(archivedFavorite with { ResultProvenance = modern }).ResultProvenance == modern &&
            missing.PresentFavorite(archivedFavorite with { ResultProvenance = originalSource with
                { SearchRecordId = "", SourceQueryKey = revisedFingerprint } }).ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.Unaffected &&
            missing.PresentFavorite(detached).ResultProvenance!.IsHistoricalTrialMatch,
            "A detached bookmark distinguishes the original receipt from known revised and previous rule evidence");
        SeedLibraryEntry WithSource(SeedLibraryResultProvenance source) => archivedFavorite with { ResultProvenance = source };
        check(afterQuota.PresentFavorite(WithSource(originalSource with { SourceEnvironmentFingerprint = "other" }))
                .ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.SourceMatchOnly &&
            afterQuota.PresentFavorite(WithSource(originalSource with { SourceSeed = "" }))
                .ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.SourceMatchOnly &&
            afterQuota.PresentFavorite(WithSource(originalSource with { SourceSeed = correctCase }))
                .ResultProvenance!.TrialEvidence != FavoriteTrialEvidence.ConflictingCase,
            "An unrelated environment, missing source seed or correct Trial case never grants a conflict");
        var otherLink = association with { EnvironmentFingerprint = "separate" };
        var manual = association with { Kind = SeedQueryAssociationKind.UserAssigned };
        check(afterQuota.PresentFavorite(archivedFavorite with { QueryAssociations = [association, otherLink, manual] })
                .QueryAssociations.SequenceEqual([association with { Kind = SeedQueryAssociationKind.HistoricalFromSearch }, otherLink, manual]),
            "Projecting a stale origin preserves manual and unrelated environment links");
        afterQuota.AppendResult(new(wrongCase, context.Profile, solo.Character, solo.Ascension, "later-attempt",
            authority, new SearchQueryEvaluation(SearchDisposition.Unknown, [], [], [])), revisedFingerprint);
        afterQuota.FlushAll();
        var merged = new SearchWorkspace(directory, false);
        var mixed = merged.Workspace.QueryHistory.Single();
        check(mixed.Results.Single(row => row.Seed == wrongCase) is { ValidationDisposition: SearchDisposition.Unknown,
                QueryFingerprint: var fingerprint } && fingerprint == revisedFingerprint &&
            merged.PresentFavorite(archivedFavorite).ResultProvenance is { ValidationDisposition: SearchDisposition.Match,
                IsHistoricalTrialMatch: false, TrialEvidence: FavoriteTrialEvidence.ConflictingCase },
            "A later attempt for the same seed cannot lend its rule version or verdict to the bookmark");
        mixed.Context = null;
        check(merged.PresentFavorite(archivedFavorite).ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.ConflictingCase &&
            merged.PresentFavorite(changed).ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.SourceMatchOnly &&
            merged.PresentFavorite(WithSource(originalSource with { SourceContextIdentity = "" }))
                .ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.SourceMatchOnly,
            "With no record context, only a bookmark with the original context identity can establish its profile");
        mixed.Context = context;
        mixed.Draft = draft with { Mode = WorldGameMode.Multiplayer };
        check(merged.PresentFavorite(archivedFavorite).ResultProvenance!.TrialEvidence == FavoriteTrialEvidence.SourceMatchOnly,
            "The single-player slot-zero calculation never labels an imported party request");
    }

    private static string _failureSeed = "";
    private static void FailOneWitness(SearchCandidate candidate)
    {
        if (candidate.Seed == _failureSeed) throw new InvalidDataException("test witness projection failure");
    }
    private static void FailContextCapture() => throw new InvalidDataException("test context capture failure");
    private static void FailOneExact(TrustedRootHashInput input)
    {
        if (input.CanonicalSeed == _failureSeed) throw new OperationCanceledException("test foreign cancellation");
    }

    // Store/compile lifecycle coverage needs no Godot controls or simulated clicks.
    private static void CheckManualPendingQuota(ModRuntimeSnapshot runtime, WorkbenchSearchDraft solo,
        string directory, Action<bool, string> check)
    {
        string Seed(ulong ordinal) => Beta110SeedCodec.FormatOrdinal(ordinal);
        var draft = new WorkbenchSearchDraft(solo.Character, solo.Ascension, SearchQuery.Empty, solo.AncientPremises);
        var compiled = draft.Compile(runtime, out var authority);
        var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
        var plan = SearchPreparationCompiler.Compile(compiled, new(Seed(0), 1, 1, 1)).Plan
            ?? throw new InvalidOperationException("Manual quota fixture Exact admission failed");
        var store = new SearchWorkspace(directory, false);
        store.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(runtime));
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace(compiled.SemanticFingerprint, draft, context, skipExactValidation: true));
        void Add(ulong ordinal) => store.AppendResult(new(Seed(ordinal), plan.Model.ProfileId, plan.Model.CharacterKey, plan.Model.Ascension,
            plan.SnapshotFingerprint, authority, new SearchQueryEvaluation(SearchDisposition.NotEvaluatedByPolicy,[],[],[]))
            { ValidationIssue = "quota-original-unchecked" }, compiled.SemanticFingerprint);
        Add(0);
        check(store.TryManualValidationSource(Seed(0), out var history, out var original, out _), "Quota fixture original source available");
        string historyId = history.Id;
        var scanPending = new SearchPendingCandidate(500, Seed(500), "ExactValidation", "scan-original-cause", "scan-original-detail",
            compiled.SemanticFingerprint, "ordinary-scanning-snapshot", DateTimeOffset.UtcNow);
        history.Continuation = new(compiled.SemanticFingerprint, "ordinary-scanning-snapshot", 900, [scanPending], [42]);
        string normal = JsonSerializer.Serialize(history.Continuation);
        var failure = new IOException("quota-first-original-cause");
        var first = store.Runtime.TrackManualCandidateValidation(history, original, plan, () => throw failure);
        try { first.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); } catch (IOException) { }
        store.Runtime.PollManualCandidateValidations();
        check(first.Accepted && history.ManualValidationCandidates.Single().Continuation is { NextOrdinal: 0, PublishedOrdinals.Count: 0 } &&
            JsonSerializer.Serialize(history.Continuation) == normal,
            "Manual fault owns a single-seed snapshot without borrowing the scan cursor, publication set or other pending work");
        var firstPending = SearchWorkspace.PendingForHistory(history).Single(p => p.Stage == "ManualCandidateCheck");
        for (ulong ordinal = 1; ordinal <= SearchWorkspace.ResultsPerQuery; ordinal++) Add(ordinal);
        store.FlushAll();
        store = new(directory, false);
        history = store.Workspace.QueryHistory.Single(record => record.Id == historyId);
        var pending = SearchWorkspace.PendingForHistory(history).Single(p => p.Stage == "ManualCandidateCheck");
        check(store.DisplayResults.Count == SearchWorkspace.ResultsPerQuery &&
            store.DisplayResults.All(result => result.Seed != Seed(0)) && history.Results.All(result => result.Seed != Seed(0)) &&
            pending == firstPending && store.TryManualValidationSource(Seed(0), out _, out original, out _, historyId, pending),
            "After quota eviction and restart pending independently restores the original seed, cause and author context");

        var metadata = history.ManualValidationCandidates;
        history.ManualValidationCandidates = [];
        history.RetainedContinuations.Add(metadata.Single().Continuation);
        check(!store.TryManualValidationSource(Seed(0), out _, out _, out var missing, historyId, pending) && missing.Length > 0,
            "Old quota-evicted pending without saved source metadata refuses recovery rather than guessing an original result");
        history.RetainedContinuations.Clear(); history.ManualValidationCandidates = metadata;

        int changedAscension = solo.Ascension == 0 ? 1 : solo.Ascension - 1;
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace("different-active-query", draft with { Ascension = changedAscension }, context with { Ascension = changedAscension }));
        check(store.TryManualValidationSource(Seed(0), out history, out original, out _, historyId, pending) && store.DisplayResults.Count == 0,
            "Pending-list identity selects its original history even when another query is active");
        var retryPlan = RolltheSpire2.Ui.Workspace.SearchResultProjection.RebuildSavedValidationPlan(runtime, history, original);
        var secondFailure = new IOException("quota-explicit-retry-cause");
        var again = store.Runtime.TrackManualCandidateValidation(history, original, retryPlan, () => throw secondFailure);
        try { again.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); } catch (IOException) { }
        store.Runtime.PollManualCandidateValidations();
        pending = SearchWorkspace.PendingForHistory(history).Single(p => p.Stage == "ManualCandidateCheck");
        check(again.Accepted && pending.Attempts == 2 && pending.FirstFailedAtUtc == firstPending.FirstFailedAtUtc &&
            pending.ExceptionText.Contains(failure.ToString()) && pending.ExceptionText.Contains(secondFailure.ToString()) &&
            pending.SnapshotFingerprint == firstPending.SnapshotFingerprint && JsonSerializer.Serialize(history.Continuation) == normal && store.DisplayResults.Count == 0,
            "Another explicit failure preserves both causes and the original obligation without affecting active-query results or ordinary scanning");
        store = new(directory, false);
        check(store.TryManualValidationSource(Seed(0), out history, out original, out _, historyId, pending), "Second failure remains recoverable after another restart");
        retryPlan = RolltheSpire2.Ui.Workspace.SearchResultProjection.RebuildSavedValidationPlan(runtime, history, original);
        if (!SeedPredictionRequest.TryCreateFromRootHash(TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, Seed(0)),
            CharacterIdentity.FromKey(plan.Model.CharacterKey), plan.Model.Ascension, 1, 0, retryPlan.Model.Authority, plan.Model.Evaluation.AncientOptionConditions,
            SeedPredictionDomainSelection.None, 1, false, out var request, out var requestIssue))
            throw new InvalidOperationException("Manual quota success request: " + requestIssue);
        var document = new SeedPredictionFacts { Context = PredictionContext.FromRequest(request!, runtime.Detection.DisplayVersion, plan.Model.ProfileId),
            PredictorId = "ManualQuotaLifecycleFixture", OriginalSeed = Seed(0), CanonicalSeed = Seed(0), Warnings = [], Diagnostics = [] };
        int exactCalls = 0;
        var success = store.Runtime.TrackManualCandidateValidation(history, original, retryPlan, () =>
        {
            Interlocked.Increment(ref exactCalls);
            return new(request, document, retryPlan.Model.Authority, SearchQueryEvaluation.Match([new("ManualQuotaFixture")], ["quota-fixture"]), "");
        });
        success.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        string workspaceFile = Path.Combine(directory, "RolltheSpire2", "state", "search_workspace.json");
        long now = Stopwatch.GetTimestamp();
        using (var locked = new FileStream(workspaceFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            store.Runtime.PollManualCandidateValidations(now);
            for (int i = 0; i < 20; i++) store.Runtime.PollManualCandidateValidations(now);
            check(success.ObservationReceived && !success.Accepted && exactCalls == 1 && success.DeliveryAttempts == 1 &&
                history.ManualValidationCandidates.Single().Continuation.PendingCandidates.Single() == pending && store.DisplayResults.Count == 0,
                "A successful Exact with a failed save retains pending plus the actual observation and never reruns Exact during delivery retries");
            var disk = new SearchWorkspace(directory, false);
            check(disk.PendingHistories.Single(record => record.Id == historyId).ManualValidationCandidates.Single().Original.Seed == Seed(0),
                "A failed delivery cannot erase the disk's independent pending source");
        }
        // Freeze the real receipt and original obligation in the first commit,
        // then simulate a restart before the second (pending-removal) commit.
        store.FlushAll();
        store = new(directory, false);
        history = store.Workspace.QueryHistory.Single(record => record.Id == historyId);
        check(store.HasManualPendingObservation(historyId, pending) &&
            !store.TryManualValidationSource(Seed(0), out _, out _, out var deliveryIssue, historyId, pending) &&
            deliveryIssue == "ManualValidationObservationAwaitingDelivery",
            "A durable received observation survives restart independently and prohibits repeating Exact");
        using (var locked = new FileStream(workspaceFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            check(!store.DeliverManualPendingObservation(historyId, pending) && exactCalls == 1 &&
                store.HasManualPendingObservation(historyId, pending),
                "Restarted save-only retry retains the original observation when storage still fails");
        bool delivered = store.DeliverManualPendingObservation(historyId, pending);
        store = new(directory, false);
        history = store.Workspace.QueryHistory.Single(record => record.Id == historyId);
        check(delivered && exactCalls == 1 && history.ManualValidationCandidates.Count == 0 &&
            SearchWorkspace.PendingForHistory(history).Single() == scanPending &&
            history.Results.Single(result => result.Seed == Seed(0)).EffectiveValidationDisposition == SearchDisposition.Match &&
            store.DisplayResults.Count == 0 && JsonSerializer.Serialize(history.Continuation) == normal,
            "Durable Match resolves only its manual obligation, retaining ordinary pending/cursor and isolating the active query");
    }

    private static void CheckSearchOriginRoundtrips(AnalysisPage page, AnalysisPageController controller,
        ModRuntimeSnapshot runtime, WorkbenchSearchDraft solo, string directory, Action<bool, string> check)
    {
        const string seed = "N9U3WB5KM4ZX"; // Existing B-SourceCapsules-positive fixture.
        var neutral = SeedLibraryContextCapture.ForSearch(solo with { Query = SearchQuery.Empty }, runtime);
        controller.OpenPredictionContext(seed, neutral);
        var request = page.LastRequest!;
        var document = page.LastFacts!;
        var bones = document.Neow!.Choices.Single(c => c.RelicKey == BaseGameModelKeys.Relics.NeowsBones);
        var ordered = bones.BonesOutcome!.OriginalRoutes.Last();
        var query = solo.Query with { OpeningRoute = new(bones.RelicKey), OpeningRouteRelicRequirement =
            new(bones.RelicKey, ordered.AcquisitionOrder, BonesRouteOrderMode.ExactOrder), StructuredOpeningEffects = [] };
        var store = new SeedLibraryStore(directory, []);
        string originalQuery = JsonSerializer.Serialize(query);
        bool OriginRowHidden() => page.FindChild("UnverifiedSearchOrigin", true, false) is not Godot.Control { Visible: true };
        void AssertOpening(string route, int? choice, string where) => check(
            page.PreferredOpeningRouteId == route && page.PreferredOpeningChoiceSlotIndex == choice, where);
        foreach (var disposition in new[] { SearchDisposition.NotEvaluatedByPolicy, SearchDisposition.Unknown })
        {
            var draft = solo with { Query = query };
            var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
            check(context.Players[0].Selection is null && context.Players[0].OpeningPremise.OpeningRouteRelicRequirement!.OrderMode == BonesRouteOrderMode.ExactOrder &&
                context.Players[0].OpeningPremise.StandardMaps.Count == 0 && JsonSerializer.Serialize(draft.Query) == originalQuery,
                "Real ForSearch retains authored solo order without fabricating a selection or changing the original query");
            var candidate = new SearchCandidate(seed, runtime.Profile.ProfileId, solo.Character, solo.Ascension, "origin-fixture",
                request.Authority, new SearchQueryEvaluation(disposition, [], [], [])) {
                ValidationIssue = "origin-cause:" + disposition, IsUnfiltered = disposition == SearchDisposition.NotEvaluatedByPolicy };
            var association = new SeedQueryAssociation("original-query", SeedQueryAssociationKind.UnverifiedFromSearch, "original-environment", "record-" + disposition);
            var row = SearchResultProjection.FromCandidate(candidate, "", context, ex => throw ex);
            row.SourceAssociation = association;
            controller.OpenSavedSearchResult(row, source: draft);
            var expected = AnalysisPageController.ResolveSearchOpening(page.LastFacts!, query);
            check(expected.Available, "Native fixed Bones acquisition order is available");
            AssertOpening(expected.Route, expected.ChoiceSlot, "Direct unverified navigation uses the authored Bones order");
            var captured = controller.CaptureSeedLibraryContext();
            var origin = controller.CaptureResultOrigin(captured);
            check(origin.Association == association && origin.Provenance is { AppliesToCurrentContext: true } &&
                origin.Provenance.ValidationDisposition == disposition && origin.Provenance.ValidationIssue == candidate.ValidationIssue &&
                origin.Provenance.SourceEnvironmentFingerprint == association.EnvironmentFingerprint &&
                captured.Players[0].Selection?.Explicit == false && candidate.Witnesses.Count == 0,
                "Search to Analysis capture retains the actual source and keeps authored selection separate from witness evidence");
            var favorite = store.Save(seed, captured, "via Analysis", association: origin.Association, resultProvenance: origin.Provenance);
            var reopened = new SeedLibraryStore(directory, []).GetAll().Single(e => e.Id == favorite.Id);
            controller.OpenSeedLibraryEntry(reopened);
            AssertOpening(expected.Route, expected.ChoiceSlot, "Analysis favorite reopening restores the same Bones order");
            check(controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext()).Provenance?.ValidationDisposition == disposition &&
                OriginRowHidden(),
                "Favorite reopening keeps the original disposition while the removed Analysis origin row stays hidden");
            var persisted = new PersistedSearchResult { Seed = seed, Context = context, SourceAssociation = association,
                ValidationDisposition = disposition, ValidationIssue = candidate.ValidationIssue, IsUnfiltered = candidate.IsUnfiltered };
            controller.OpenSavedSearchResult(persisted);
            AssertOpening(expected.Route, expected.ChoiceSlot, "Saved-history reopening resolves the same authored order from ForSearch");
            var historyOrigin = controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext());
            check(historyOrigin.Association == association && historyOrigin.Provenance?.SearchRecordId == association.SearchRecordId,
                "Saved history transports its actual record rather than the active Search record");
            page.SetSeedText("000000000000", commit: true);
            controller.AnalyzeCurrentDraft();
            var altered = controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext());
            check(altered.Association is null && altered.Provenance is { AppliesToCurrentContext: false, SourceSeed: seed } &&
                altered.Provenance.ValidationDisposition == disposition,
                "Changing the seed retains history without associating the new prediction with the original query evidence");
            controller.OpenSavedSearchResult(persisted);
            page.SetPredictorContext(solo.Character, solo.Ascension == 0 ? 1 : solo.Ascension - 1, 1, 0, solo.AncientPremises, "", null, "", false);
            controller.AnalyzeCurrentDraft();
            altered = controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext());
            check(altered.Association is null && altered.Provenance?.AppliesToCurrentContext == false && OriginRowHidden(),
                "Changing configuration separates historical validation from the current prediction");

            var missingDraft = draft with { Query = query with { OpeningRouteRelicRequirement = new(bones.RelicKey,
                [BaseGameModelKeys.Relics.NewLeaf, BaseGameModelKeys.Relics.LeafyPoultice], BonesRouteOrderMode.ExactOrder) } };
            var missingContext = SeedLibraryContextCapture.ForSearch(missingDraft, runtime);
            var missingRow = SearchResultProjection.FromCandidate(candidate, "", missingContext, ex => throw ex);
            missingRow.SourceAssociation = association;
            controller.OpenSavedSearchResult(missingRow, source: missingDraft);
            check(!AnalysisPageController.ResolveSearchOpening(page.LastFacts!, missingDraft.Query).Available && OriginRowHidden(),
                "Missing authored Bones order remains unavailable while its Analysis origin row stays hidden");
            var missingCaptured = controller.CaptureSeedLibraryContext();
            var missingOrigin = controller.CaptureResultOrigin(missingCaptured);
            var missingFavorite = store.Save(seed, missingCaptured, "missing authored order", association: missingOrigin.Association, resultProvenance: missingOrigin.Provenance);
            controller.OpenSeedLibraryEntry(new SeedLibraryStore(directory, []).GetAll().Single(e => e.Id == missingFavorite.Id));
            check(OriginRowHidden() && controller.CaptureSeedLibraryContext().Players[0].OpeningPremise.OpeningRouteRelicRequirement!
                .RequiredRelicKeys.SequenceEqual(missingDraft.Query.OpeningRouteRelicRequirement!.RequiredRelicKeys),
                "Favorite reopening retains the missing authored requirement without an Analysis origin row");
            controller.OpenSavedSearchResult(new PersistedSearchResult { Seed = seed, Context = missingContext, SourceAssociation = association,
                ValidationDisposition = disposition, ValidationIssue = candidate.ValidationIssue });
            check(OriginRowHidden() && !AnalysisPageController.ResolveSearchOpening(page.LastFacts!, missingDraft.Query).Available,
                "History reopening preserves the unavailable authored opening without showing the removed origin row");
        }
        controller.OpenPredictionContext(seed, neutral);
        check(controller.CaptureResultOrigin(controller.CaptureSeedLibraryContext()).Provenance is null &&
            controller.CaptureSeedLibraryContext().Players[0].OpeningPremise.OpeningRoute is null,
            "Old neutral context has no invented opening premise or search source");
    }

    private static void CheckIncompleteInformationPresentation(AnalysisPage page, SeedPredictionRequest request,
        SeedPredictionFacts document, Action<bool, string> check)
    {
        var unknown = document with
        {
            Neow = new([], PredictionPrecision.Unknown, Core.World.SeedDomainEvaluationStatus.Unknown, "Party.NeowAuthorityIncomplete"),
            World = document.World! with { Bosses = [], BossStatus = Core.World.SeedDomainEvaluationStatus.Unsupported,
                BossIssueCode = "Party.BossModelUnsupported" }
        };
        var text = JsonUiTextProvider.CreateUi13("zh");
        var view = Presentation.Ui1.SeedAnalysisPresentationBuilder.Build(SeedPredictionDocument.FromFacts(unknown), text, RuntimeGameContentNameResolver.Create("zh"), false);
        check(view.NeowChoices.Count == 0 && view.NeowIdentityStatus == Core.World.SeedDomainEvaluationStatus.Unknown &&
            view.NeowIdentityIssueCode == "Party.NeowAuthorityIncomplete" && view.BossDomain.Status == Core.World.SeedDomainEvaluationStatus.Unsupported &&
            view.BossDomain.IssueCode == "Party.BossModelUnsupported", "Empty incomplete offers/bosses retain actual status and cause in presentation");
        var preferred = page.PreferredOpeningRouteId;
        var choice = page.PreferredOpeningChoiceSlotIndex;
        page.ShowFacts(request, unknown);
        check(page.LastFacts == unknown && page.PreferredOpeningRouteId == preferred && page.PreferredOpeningChoiceSlotIndex == choice,
            "An unknown opening projection cannot erase the player's frozen choice/route");
        page.ShowFacts(request, document);
    }

    private static void CheckPredictorPartyConfiguration(AnalysisPage page, AnalysisPageController controller,
        SearchWorkspace persistence, string directory, ModRuntimeSnapshot runtime, WorkbenchSearchDraft party, Action<bool, string> check)
    {
        object? Call(object target, string method, params object[] args) => target.GetType()
            .GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(target, args);
        const string seed = "SKDTNY1YQEPG";
        var draft = party with { Query = SearchQuery.Empty with { Players = party.Players.Select(p =>
            new PlayerOfferQuery(p.Slot, ModelKeySetFilter.Empty)).ToArray() } };
        controller.ClearSeedLibraryOverrides();
        controller.SetPartyDraft(draft, seed);
        var first = page.LastFacts!.Neow!.Choices
            .Single(c => c.SlotIndex == page.PreferredOpeningChoiceSlotIndex);
        var before = first.OpeningRewardContinuations!.Routes.Single(r => r.Route.RouteId == page.PreferredOpeningRouteId);
        check(before.NicheState is { CallCount: > 0 }, "Fixed default opening consumes shared RNG");
        Call(controller, "SelectPartyPlayer", 1);
        void CheckPrefix(Core.Rewards.OpeningRewardContinuation prefix)
        {
            var request = page.LastRequest!;
            var expected = PartyNeowProjection.ProjectChoices(request, runtime.Profile.ComputeRootSeed(seed),
                prefix.NicheState!.Restore(), prefix.CombatPotionGenerationState!.Restore(), true,
                PartyInitialQuery.CapsuleEffectPremise(SearchQuery.Empty));
            var actual = request.PartyOpeningChoices!;
            check(actual.Select(c => c.RelicKey).SequenceEqual(expected.Select(c => c.RelicKey)) &&
                actual.Zip(expected).All(pair => JsonSerializer.Serialize(pair.First.EffectGroups) == JsonSerializer.Serialize(pair.Second.EffectGroups)),
                "P2 uses the complete P1 shared prefix rather than fresh streams");
        }
        CheckPrefix(before);
        Call(controller, "SelectPartyPlayer", 0);
        var alternative = page.LastFacts!.Neow!.Choices
            .First(c => c.SlotIndex != first.SlotIndex && c.OpeningRewardContinuations?.Routes.Count > 0);
        var next = alternative.OpeningRewardContinuations!.Routes[0];
        Call(page, "ApplyOpeningSelection", alternative.RelicKey, next.Route.RouteId);
        Call(controller, "SelectPartyPlayer", 1);
        CheckPrefix(next);
        var savedChoice = controller.CaptureSeedLibraryContext().Players[0].Selection;
        Call(controller, "SelectPartyMode", false);
        check(!persistence.PredictorContext.PartyActive && persistence.PredictorContext.Party is { SelectedSlot: 0 } remembered &&
            remembered.Players[0].Selection == savedChoice,
            "Inactive party memory retains its roster and explicit choices with selected slot zero");
        Call(controller, "SelectPartyMode", true);
        check(controller.CaptureSeedLibraryContext().Players[0].Selection == savedChoice,
            "Solo/party toggle retains each player's selected opening");
        persistence.FlushPredictorContext();
        var stored = new SearchWorkspace(directory, false);
        check(stored.PredictorContext.PartyActive && stored.PredictorContext.Party?.Players.Count == 4 &&
            stored.PredictorContext.PartySeed == seed && stored.PredictorContext.Party.Players[0].Selection == savedChoice,
            "Predictor persistence retains full roster and selected N separately from Search");
        Call(controller, "SelectPartyMode", false);
        controller.RestorePartyConfiguration(stored.PredictorContext, true);
        controller.AnalyzeCurrentDraft();
        check(page.LastRequest!.PlayersCount == 4 && controller.CaptureSeedLibraryContext().Players[0].Selection == savedChoice,
            "Persisted party restores with its opening choices");
        var older = new PredictorContextDocument { Party = stored.PredictorContext.Party! with { GameVersion = "older-runtime" },
            PartySeed = seed, PartyActive = true };
        controller.RestorePartyConfiguration(older, true);
        var restored = (WorkbenchSearchDraft)controller.GetType().GetField("_partyDraft",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(controller)!;
        var selections = (System.Collections.IDictionary)controller.GetType().GetField("_partySelections",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(controller)!;
        check(restored.Players.Select(p => p.Character).SequenceEqual(party.Players.Select(p => p.Character)) &&
            restored.Players.Select(p => p.UnlockSource).SequenceEqual(party.Players.Select(p => p.UnlockSource)) && selections.Count == 0,
            "Older predictor memory restores its roster and unlock provenance while discarding stale opening selections");
        controller.RestorePartyConfiguration(stored.PredictorContext, true);
        controller.AnalyzeCurrentDraft();
        ((Godot.SceneTree)Godot.Engine.GetMainLoop()).Root.GetChildren().Single(n => n.GetType().Name == "Runner").AddChild(page);
        check(page.IsInsideTree(), "Party dialog checks run in the native scene tree");
        Call(controller, "OpenPartyConfiguration");
        var popup = (Godot.PopupPanel)page.GetChildren().Single(n => n is Godot.PopupPanel);
        var count = (Godot.OptionButton)popup.FindChild("PartyCount", true, false);
        count.Select(0); count.EmitSignal(Godot.OptionButton.SignalName.ItemSelected, 0L);
        page.ClosePartyConfiguration();
        check(controller.CaptureSeedLibraryContext().Players.Count == 4, "Cancel leaves roster unchanged");
        Call(controller, "OpenPartyConfiguration");
        popup = page.GetChildren().OfType<Godot.PopupPanel>().Last();
        ((Godot.Button)popup.FindChild("ReadPartyLobby", true, false)).EmitSignal(Godot.Button.SignalName.Pressed);
        count = (Godot.OptionButton)popup.FindChild("PartyCount", true, false);
        check(count.GetSelectedId() == 4, "Absent lobby does not erase the staged roster");
        count.Select(0); count.EmitSignal(Godot.OptionButton.SignalName.ItemSelected, 0L);
        ((Godot.Button)popup.FindChild("PartyFullUnlocks", true, false)).EmitSignal(Godot.Button.SignalName.Pressed);
        ((Godot.Button)popup.FindChild("ApplyPartyConfig", true, false)).EmitSignal(Godot.Button.SignalName.Pressed);
        check(page.LastRequest!.PlayersCount == 2 && controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "AssumedFullyUnlocked"),
            "Applying offline config changes player count and full-unlock authority");
        Call(controller, "OpenPartyConfiguration");
        popup = page.GetChildren().OfType<Godot.PopupPanel>().Last();
        var p1Progress = (OptionButton)popup.FindChild("PartyProgress1", true, false);
        var p2Progress = (OptionButton)popup.FindChild("PartyProgress2", true, false);
        p1Progress.Select(1); p1Progress.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        p2Progress.Select(1); p2Progress.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        check(p1Progress.Selected == 0 && p2Progress.Selected == 1 &&
            controller.CaptureSeedLibraryContext().Players.All(p => p.UnlockSource == "AssumedFullyUnlocked"),
            "Local progress moves between seats only in the staged analysis roster");
        ((Button)popup.FindChild("ApplyPartyConfig", true, false)).EmitSignal(Button.SignalName.Pressed);
        var manual = controller.CaptureSeedLibraryContext();
        check(manual.Players.Select(p => p.UnlockSource).SequenceEqual(["AssumedFullyUnlocked", "CapturedLocalProfile"]) &&
            manual.Players.Select(p => p.Character).SequenceEqual(restored.Players.Take(2).Select(p => p.Character)),
            "Seed analysis binds the local profile to P2 without moving either character");
    }
}
