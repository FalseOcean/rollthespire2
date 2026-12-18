using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task RunResultBrowseAsync(Node root, string output, ModRuntimeSnapshot runtime)
    {
        runtime = runtime with { Detection = new("0.114.0", "0.114.0", "beta", "ResultBrowse", true, "") };
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard).Assembly);
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        var surface = new Control { Size = new(1600, 900) };
        root.AddChild(surface);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, Path.Combine(output, "browse-state"));
        surface.AddChild(shell);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, flags)!.GetValue(target)!;
        var checks = new List<string>();
        var observations = new List<object>();
        void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidDataException("ResultBrowse: " + why);
            checks.Add(why);
            Console.WriteLine("RESULT_BROWSE_CHECK " + why);
        }
        async Task Until(Func<bool> ready, string stage)
        {
            for (int i = 0; i < 1200 && !ready(); i++)
                await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(ready(), stage);
        }
        void Press(Button button)
        {
            if (!button.IsVisibleInTree() || button.Disabled) throw new InvalidDataException("ResultBrowse: unavailable " + button.Name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        async Task Navigate(string field)
        {
            Press(Field<Button>(shell, field));
            await AwaitPageReady(root, shell);
        }
        try
        {
            shell.Open();
            await AwaitPageReady(root, shell);
            var store = Field<SearchWorkspace>(shell, "_persistence");
            var frame = Field<QueryWorkbenchFrame>(shell, "_references");
            var draft = frame.CaptureDraft().WithoutEditorSnapshots() with
            {
                Character = BaseGameModelKeys.Characters.Ironclad, Ascension = 3, UseFullUnlocks = true,
                Query = SearchQuery.Empty
            };
            store.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(runtime));
            var context = SeedLibraryContextCapture.ForSearch(draft, runtime);
            var active = store.PrepareResultWorkspace("browse-current", draft, context);
            store.BindPreparedResultWorkspace(active);
            var receive = typeof(SearchWorkspace).GetMethod("RecordHistoryResult", flags)!;
            const int last = SearchWorkspace.ResultsPerQuery;
            string Seed(int row) => Beta110SeedCodec.FormatOrdinal((ulong)(200 - row));
            for (int i = 0; i <= last; i++)
            {
                var selected = context.Players.Single() with { Selection = new(1 + i % 2, "", true) };
                receive.Invoke(store, [new PersistedSearchResult { Seed = Seed(i), Context = context with { Players = [selected] },
                    ValidationDisposition = SearchDisposition.Unknown }, active.History, active.Batch]);
            }
            // Another source of the exact same query is visible after the current group's last seed.
            var older = store.Environment.Snapshot();
            older.GameVersionIdentity = "0.107.0"; older.Fingerprint = "old-browse-source";
            var unrelatedSource = SearchQueryProjection.Create(draft, context with { GameVersion = "0.107.0" }, older,
                "second-source", store.Workspace.QueryHistory);
            unrelatedSource.RunCount = 1; unrelatedSource.LastUsedAtUtc = DateTimeOffset.UtcNow.AddDays(-1);
            unrelatedSource.Results.Add(new() { Seed = Seed(last), Context = context, ValidationDisposition = SearchDisposition.Match });
            store.Workspace.QueryHistory.Add(unrelatedSource);

            // An older party record retains its selected seat and opening per result, independently of today's Solo editor.
            var characters = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
            var partyDraft = draft with { Mode = WorldGameMode.Multiplayer, Version = 4, Ascension = 7,
                GameVersion = "0.107.0", Profile = runtime.Profile.ProfileId, ObservationVersion = OrderedPartyAuthority.ObservationVersion,
                Players = characters.Select((who, index) => new WorkbenchPlayerDraft(index, who, UnlockState.all.ToSerializable(),
                    "AssumedFullyUnlocked")).ToArray(),
                Query = SearchQuery.Empty with { Players = characters.Select((_, index) => new PlayerOfferQuery(index, ModelKeySetFilter.Empty)).ToArray() } };
            var party = SeedLibraryContextCapture.ForSearch(partyDraft, runtime) with { GameVersion = "0.107.0" };
            var history = SearchQueryProjection.Create(partyDraft, party, older, "party-history", store.Workspace.QueryHistory);
            history.RunCount = 1; history.LastUsedAtUtc = DateTimeOffset.UtcNow;
            foreach (var (seed, slot) in new[] { (Seed(3), 0), (Seed(17), 1), (Seed(6), 0) })
                history.Results.Add(new() { Seed = seed, Context = party with { SelectedSlot = slot,
                    Players = party.Players.Select(player => player with { Selection = new(1 + slot, "", true) }).ToArray() },
                    ValidationDisposition = SearchDisposition.Unknown });
            store.Workspace.QueryHistory.Add(history);
            store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
            store.SetDisplayRange(RecordDisplayPage.History, RecordDisplayRange.All);
            await Navigate("_analysis");
            var page = Field<AnalysisPage>(shell, "_predictor");
            Button? Previous() => page.FindChild("PreviousSearchSeed", true, false) as Button;
            Button? Next() => page.FindChild("NextSearchSeed", true, false) as Button;
            string Position() => ((Label)page.FindChild("SearchSeedPosition", true, false)).Text;
            bool NoBrowse() => Previous()?.IsVisibleInTree() != true && Next()?.IsVisibleInTree() != true;
            Check(NoBrowse(), "standalone analysis has no result browsing controls");

            await Navigate("_search");
            frame.ShowCurrentSessionResults();
            var resultRows = Field<VBoxContainer>(frame, "_resultRows");
            var panels = resultRows.GetChildren().OfType<PanelContainer>().ToArray();
            Check(panels.Length == last && store.DisplayResults.Count == last + 1, "current source spans two pages");
            var analyze = JsonUiTextProvider.CreateUi13(Field<string>(shell, "_languageCode")).Get("integration.analyze");
            Press(panels[last - 1].FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == analyze));
            async Task Predicted(string seed, int ascension, int seats, int slot, int choice)
            {
                await Until(() => page.IsVisibleInTree() && page.LastDocument?.CanonicalSeed == seed && page.LastFacts?.CanonicalSeed == seed,
                    "prediction opens " + seed);
                var request = page.LastRequest!;
                Check(request.Ascension == ascension && request.PlayersCount == seats && request.PlayerSlotIndex == slot &&
                    request.Character.CharacterKey == characters[slot] && page.PreferredOpeningChoiceSlotIndex == choice &&
                    page.LastFacts!.InputStatus == SeedPredictionInputStatus.Ready &&
                    page.LastFacts.Context.RequestId == request.RequestId && page.LastDocument!.Context.RequestId == request.RequestId,
                    $"document for {seed} has A{ascension} {seats} players P{slot+1} opening {choice}; actual A{request.Ascension} {request.PlayersCount} players P{request.PlayerSlotIndex+1} opening {page.PreferredOpeningChoiceSlotIndex}");
                observations.Add(new { seed, ascension, seats, slot, choice, request = request.RequestId.Serialized });
            }
            await Predicted(Seed(last - 1), 3, 1, 0, 1 + (last - 1) % 2);
            SeedLibraryEntry SaveVisiblePrediction(string seed)
            {
                Press((Button)page.FindChild("FavoritePredictionSeed", true, false));
                var dialog = (SeedLibraryNoteOverlay)shell.FindChild("SeedLibraryNoteOverlay", true, false);
                Check(dialog.IsOpen, "favorite editor opens for " + seed);
                Press(Field<Button>(dialog, "_save"));
                Check(!dialog.IsOpen, "favorite committed for " + seed);
                var disk = new SeedLibraryStore(Path.Combine(output, "browse-state", "RolltheSpire2", "state"), []);
                return disk.GetAll().Single(entry => entry.Seed == seed);
            }
            var firstFavorite = SaveVisiblePrediction(Seed(last - 1));
            Check(firstFavorite.ResultProvenance?.SearchRecordId == active.History!.Id &&
                firstFavorite.ResultProvenance.SourceSeed == Seed(last - 1), "first favorite retains its original search record");
            var requestBar = Field<AnalysisRequestBar>(page, "_requestBar");
            var ascension = Field<AscensionStepper>(requestBar, "_ascension");
            Press(ascension.GetChildren().OfType<Button>().Single(button => button.Text == "+"));
            await Until(() => page.LastRequest?.Ascension == 4, "player changes the visible prediction from A3 to A4");
            var tabs = Field<List<Button>>(page, "_wbTabs");
            Press(tabs[1]);
            CheckButton Bracelet() => (CheckButton)page.FindChild("UnknownJuzuToggle", true, false);
            Check(!Bracelet().ButtonPressed, "Act 2 opens with the bracelet preview off");
            Press((Button)page.FindChild("UnknownSequenceToggle", true, false));
            Check(Bracelet().IsVisibleInTree(), "three-act details expose the bracelet control");
            Bracelet().ButtonPressed = true;
            Check(Bracelet().ButtonPressed, "player enables the bracelet preview");
            int currentChoice = page.PreferredOpeningChoiceSlotIndex ?? throw new InvalidDataException("Current opening missing");
            Press(tabs[3]);
            Check(Next()?.IsVisibleInTree() == true && Previous()?.IsVisibleInTree() == true && Position() == $"{last} / {last+1}",
                "middle result exposes both directions and its position in the original source");
            var firstRequest = page.LastRequest!.RequestId;
            Press(Next()!);
            await Predicted(Seed(last), 4, 1, 0, currentChoice);
            Check(page.LastRequest!.RequestId != firstRequest && Field<int>(page, "_wbPage") == 3,
                "crossing the results page boundary recomputes and retains the shops report");
            Check(Next()!.Disabled && !Previous()!.Disabled && Position() == $"{last+1} / {last+1}", "next stops at the source end before a duplicate seed from another record");
            var adjacentFavorite = SaveVisiblePrediction(Seed(last));
            Check(adjacentFavorite.Context is { Ascension: 4 } && adjacentFavorite.ResultProvenance is null &&
                adjacentFavorite.QueryAssociations.Count == 0 && adjacentFavorite.QueryKeys.Count == 0,
                "adjacent favorite reopens from disk as its own manual A4 prediction");
            Press(tabs[1]);
            Check(Bracelet().ButtonPressed, "bracelet remains enabled on the adjacent seed");
            Press(Previous()!);
            await Predicted(Seed(last - 1), 4, 1, 0, currentChoice);
            Check(Bracelet().ButtonPressed, "returning to the original seed retains the edited bracelet preview");

            await Navigate("_seeds");
            var library = Field<SeedLibraryCanvas>(shell, "_seedLibrary");
            library.ShowSection(SeedLibraryCanvas.LibrarySection.History);
            await Until(() => library.IsPresentationReady, "history list ready");
            var entry = library.FindChildren("*", "Button", true, false).OfType<Button>().Single(b =>
                b.HasMeta("entry_id") && b.GetMeta("entry_id").AsString() == history.Id);
            Press(entry);
            await Until(() => library.IsPresentationReady, "party record ready");
            var historyRows = library.FindChildren("HistoryResultRow*", "HBoxContainer", true, false).OfType<HBoxContainer>().ToArray();
            Check(historyRows.Select(row => row.Name.ToString()).SequenceEqual(history.Results.AsEnumerable().Reverse()
                .Select(row => "HistoryResultRow" + row.Seed)), "history displays reverse record order");
            var predict = historyRows[0].GetNode<Button>("AnalyzeHistorySeed" + history.Results[^1].Seed);
            Check(predict.Text is "Analyze" or "分析", "short history analysis action");
            Press(predict);
            await Predicted(Seed(6), 7, 2, 0, 1);
            var seat = (OptionButton)page.FindChild("PredictorPlayer", true, false);
            seat.Select(1);
            seat.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
            await Predicted(Seed(6), 7, 2, 1, 1);
            Check(Previous()!.Disabled && !Next()!.Disabled && Position() == "1 / 3", "first visual history row has no previous result");
            Press(Next()!);
            await Predicted(Seed(17), 7, 2, 1, 1);
            Press(Next()!);
            await Predicted(Seed(3), 7, 2, 1, 1);
            Check(Next()!.Disabled && !Previous()!.Disabled && Position() == "3 / 3", "reverse history traversal stops at its oldest seed");
            var input = Field<LineEdit>(Field<AnalysisRequestBar>(page, "_requestBar"), "_seedInput");
            input.Text = Seed(1);
            input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
            await Until(() => page.LastFacts?.CanonicalSeed == Seed(1), "manual seed entry recomputed");
            Check(NoBrowse(), "manual seed entry clears the previous result source");
            File.WriteAllText(Path.Combine(output, "result-browse.json"), JsonSerializer.Serialize(new { checks, observations },
                new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"RESULT_BROWSE_PASS checks={checks.Count};predictions={observations.Count};crossPage=true;reverseHistory=true;standalone=true");
        }
        finally { surface.QueueFree(); }
    }
}
