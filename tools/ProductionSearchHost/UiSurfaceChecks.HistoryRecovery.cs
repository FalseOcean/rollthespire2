using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

internal static partial class UiSurfaceChecks
{
    private static async Task CheckHistoryRecovery(Node root, string output, ModRuntimeSnapshot runtime)
    {
        runtime = runtime with { Detection = new("0.114.0", "0.114.0", "beta", "HistoryRecovery", true, "") };
        RuntimeAuthorityEnvironment.CaptureOnMainThread(runtime);
        string path = Path.Combine(output, "history-recovery");
        var store = new SearchWorkspace(path, false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        var surface = new Control { Size = new Vector2(1500, 800) };
        root.AddChild(surface);
        var frame = new QueryWorkbenchFrame(runtime, store);
        surface.AddChild(frame);
        try
        {
            var text = JsonUiTextProvider.CreateUi13("en");
            frame.Refresh("en", text);
            var draft = frame.CaptureDraft().WithoutEditorSnapshots() with { UseFullUnlocks = true };
            var relic = BaseGameModelKeys.Relics.NeowsBones;
            var removed = new ModelKey("RELIC", "REMOVED_HISTORY_FIXTURE");
            WorkbenchSearchDraft Any(params ModelKey[] keys) => draft with { Query = SearchQuery.Empty with
                { LegacyNeow = SearchQuery.Empty.LegacyNeow with { NeowRelics = new(keys, [], []) } } };
            var samples = Enumerable.Range(0, 64).Select(i => i.ToString("D12")).ToArray();
            var original = Any(relic, removed);
            var reference = await frame.CheckSavedSeeds(Any(relic), "control", samples, CancellationToken.None);
            var verdicts = await frame.CheckSavedSeeds(original, "original", samples, CancellationToken.None);
            string match = reference.First(p => p.Value.ValidationDisposition == SearchDisposition.Match).Key;
            string miss = reference.First(p => p.Value.ValidationDisposition == SearchDisposition.NoMatch).Key;
            if (reference.Any(p => p.Value.ValidationDisposition != verdicts[p.Key].ValidationDisposition) ||
                !original.Query.LegacyNeow.NeowRelics.Any.SequenceEqual([relic, removed]))
                throw new InvalidDataException("Old Any lost its original alternatives or current Exact observations");
            Console.WriteLine($"HISTORY_ANY_PASS match={match} miss={miss} roots={samples.Length}");

            frame.RestoreDraft(draft with { Query = SearchQuery.Empty with { OpeningRoute = new(relic) } }, render: false);
            var valid = frame.CaptureDraft();
            var context = SeedLibraryContextCapture.ForSearch(valid, runtime);
            var preset = SearchQueryProjection.Create(valid, context, store.Environment, "valid", []).AsPreset("Valid");
            var unresolved = SearchQueryProjection.Create(original, context, store.Environment, "missing", []).AsPreset("Missing");
            store.SaveWorkbench(valid);
            string file = Directory.GetFiles(path, "query_workbench.json", SearchOption.AllDirectories).Single();
            var future = JsonNode.Parse(File.ReadAllText(file))!;
            future["Version"] = 999;
            File.WriteAllText(file, future.ToJsonString(), new System.Text.UTF8Encoding(true));
            var bytes = File.ReadAllBytes(file);
            frame.Free();
            store = new SearchWorkspace(path, false);
            frame = new QueryWorkbenchFrame(runtime, store);
            surface.AddChild(frame);
            frame.Refresh("en", text);
            try { frame.ApplyPreset(unresolved); throw new InvalidDataException("Invalid preset replaced protected draft"); }
            catch (InvalidOperationException) { }
            if (!File.ReadAllBytes(file).SequenceEqual(bytes)) throw new InvalidDataException("Invalid preset altered original bytes");
            frame.ApplyPreset(preset);
            var reopened = new SearchWorkspace(path, false).LoadWorkbench();
            if (reopened is null || QueryHistoryIdentity.Key(reopened) != QueryHistoryIdentity.Key(valid) ||
                !File.ReadAllBytes(Directory.GetFiles(Path.GetDirectoryName(file)!, "query_workbench.json.recovery-*").Single()).SequenceEqual(bytes))
                throw new InvalidDataException("Good preset or original bytes did not survive reopening");
            Console.WriteLine("HISTORY_PRESET_PASS invalidPreserved=true validReopened=true byteExact=true");
            await CheckOpenLobbyHistory(root, surface, store, frame, draft, runtime, path, samples);
        }
        finally { surface.Free(); }
    }

    private static async Task CheckOpenLobbyHistory(Node root, Control surface, SearchWorkspace store, QueryWorkbenchFrame frame,
        WorkbenchSearchDraft draft, ModRuntimeSnapshot runtime, string path, string[] samples)
    {
        var screen = new HistoryRecoveryLobbyScreen();
        var net = DispatchProxy.Create<INetHostGameService, PartyPhase1Checks.EntryNetProxy>();
        var lobby = NativeRunFixture.Lobby(true, net, screen, 4);
        typeof(NCustomRunScreen).GetField("_lobby", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(screen, lobby);
        surface.AddChild(screen);
        var characters = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
        StartRunLobbyPlayer Player(int slot, ulong id, UnlockState unlocks) => new()
        {
            slotId = slot, id = id, character = ModelDb.AllCharacters.Single(c => c.Id.Entry == characters[slot].Entry),
            unlockState = unlocks.ToSerializable()
        };
        lobby.Players.Add(Player(0, 1, UnlockState.all));
        lobby.Players.Add(Player(1, 2, UnlockState.all));
        var party = draft with
        {
            Mode = WorldGameMode.Multiplayer, Version = 4, UseFullUnlocks = false, GameVersion = runtime.Detection.NormalizedVersion,
            Profile = runtime.Profile.ProfileId, Players = characters.Select((c,i) =>
                new WorkbenchPlayerDraft(i, c, UnlockState.all.ToSerializable(), "CapturedLobbySlot")).ToArray(),
            Query = SearchQuery.Empty with { Players = [new(0, ModelKeySetFilter.Empty),
                new(1, new([BaseGameModelKeys.Relics.Kaleidoscope], [], []))] }
        };
        string query = QueryHistoryIdentity.Key(party);
        var full = await frame.CheckSavedSeeds(party, query, samples, CancellationToken.None);
        lobby.Players[1] = Player(1, 3, UnlockState.none);
        var partial = await frame.CheckSavedSeeds(party, query, samples, CancellationToken.None);
        string? seed = samples.FirstOrDefault(s => full[s].ValidationDisposition == SearchDisposition.Match &&
            partial[s].ValidationDisposition == SearchDisposition.NoMatch);
        if (seed is null)
            throw new InvalidDataException("No different multiplayer observations: " + string.Join(" / ", new[] {full,partial}
                .Select(batch => string.Join(",", batch.Values.GroupBy(r => (r.ValidationDisposition,r.ValidationIssue)).Select(g => $"{g.Key}={g.Count()}")))));
        lobby.Players[1] = Player(1, 2, UnlockState.all);
        store.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(runtime));
        var context = SeedLibraryContextCapture.ForSearch(party, runtime);
        var saved = SearchQueryProjection.Create(party, context, store.Environment, "party-check", []);
        saved.RunCount = 1;
        saved.LastUsedAtUtc = DateTimeOffset.UtcNow;
        saved.Results.Add(new() { Seed = seed, ValidationDisposition = SearchDisposition.Unknown, Context = context });
        store.Workspace.QueryHistory.Add(saved);
        store.PruneAndFlushQueryHistory();
        Console.WriteLine($"HISTORY_LOBBY_PROBE seed={seed} env={store.Environment.GameVersionIdentity} full={full[seed].ValidationDisposition} replacement={partial[seed].ValidationDisposition}");
        var bookmarks = new SeedLibraryStore(path, []);
        bookmarks.Save(seed, context, "", queryKey: saved.QueryKey, queryIntent: party, manualSaveEnvironment: store.Environment);
        var library = new SeedLibraryCanvas(bookmarks, store, "en") { CheckSavedSeeds = frame.CheckSavedSeeds };
        surface.AddChild(library);
        async Task WaitUntil(Func<bool> ready, string where)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(12))
                await root.ToSignal(root.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!ready()) throw new InvalidDataException("Open lobby history timeout: " + where);
        }
        await WaitUntil(() => library.IsPresentationReady, "library");
        ((Button)library.FindChild("SeedLibraryHistory", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        Button? Entry() => library.FindChildren("*", "Button", true, false).OfType<Button>()
            .FirstOrDefault(b => b.IsVisibleInTree() && b.HasMeta("entry_id") && b.GetMeta("entry_id").AsString() == saved.Id);
        await WaitUntil(() => Entry() is not null, "history entry");
        Entry()!.EmitSignal(BaseButton.SignalName.Pressed);
        string? Mark() => (library.FindChild("HistorySeedStatus" + seed, true, false) as Label)?.Text;
        await WaitUntil(() => Mark() == "Matches now", "full seat");
        lobby.Players[1] = Player(1, 3, UnlockState.none);
        await WaitUntil(() => Mark() == "No longer matches", "replacement seat");
        lobby.Players[1] = Player(1, 3, UnlockState.all);
        await WaitUntil(() => Mark() == "Matches now", "same seat, different unlocks");
        ((Button)library.FindChild("SeedLibraryFavorites", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        bool HasFavoriteGroup(string label) => library.FindChildren("*", "Label", true, false).OfType<Label>()
            .Any(node => node.IsVisibleInTree() && node.Text == label);
        await WaitUntil(() => HasFavoriteGroup("Current matches"), "current favorite");
        lobby.Players[1] = Player(1, 3, UnlockState.none);
        await WaitUntil(() => HasFavoriteGroup("Ruled out now"), "favorite after unlock change");

        store.ActivateQueryResults(party);
        frame.ShowCurrentSessionResults();
        string? ResultMark() => (frame.FindChild("CurrentSeedCheck", true, false) as Label)?.Text;
        await WaitUntil(() => ResultMark() is "Ruled out now" ||
            ResultMark()?.StartsWith("Ruled out now · ", StringComparison.Ordinal) == true, "archived result");
        lobby.Players[1] = Player(1, 2, UnlockState.all);
        await WaitUntil(() => ResultMark() == "Matches now", "result after seat replacement");
        if (saved.Results.Single().ValidationDisposition != SearchDisposition.Unknown)
            throw new InvalidDataException("Viewing a current lobby overwrote its historical decision");
        Console.WriteLine($"HISTORY_LOBBY_PASS seed={seed} full=Match replacement=NoMatch samePlayerUnlockChange=Match favorites=true results=true original=Unknown");
    }
}

internal partial class HistoryRecoveryLobbyScreen : NCustomRunScreen
{
    public override void _Ready() { }
    public override void _EnterTree() { }
    public override void _ExitTree() { }
}
