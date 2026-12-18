using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Timeline;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

// Native, one CPU seed, mock account. In 0.115.0 the first fight under Booming
// Conch offers Perfected Strike before Ironclad 7 and Molten Fist afterwards.
internal static class RecordedSoloValidationChecks
{
    private const string Seed = "000000000552", Epoch = "IRONCLAD7_EPOCH";

    public static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("RecordedSoloValidation", "0.115.0");
        string version = runtime.Detection.NormalizedVersion;
        string root = Path.Combine(Path.GetTempPath(), "RT2-recorded-solo", Guid.NewGuid().ToString("N"));
        int checks = 0;
        void Check(bool condition, string issue)
        {
            if (!condition) throw new InvalidOperationException("RecordedSoloValidation." + issue);
            checks++;
        }

        SearchEnvironmentSignature Stage(bool revealed, bool underdocks = true, bool hideSilent = false, int runs = 1)
        {
            var save = SaveManager.Instance;
            var progress = save.Progress.ToSerializable();
            var stats = new CharacterStats { Id = new("CHARACTER", "IRONCLAD") };
            var standard = stats.GetType().GetProperty("StandardStats")?.GetValue(stats) ?? stats;
            standard.GetType().GetProperty("TotalLosses")!.SetValue(standard, revealed ? 3 : runs);
            progress.CharStats = [stats];
            progress.Epochs = EpochModel.AllEpochIds.Select(id => new SerializableEpoch(id,
                id == Epoch && !revealed || id == "SILENT7_EPOCH" && hideSilent ? EpochState.Obtained : EpochState.Revealed)).ToList();
            progress.DiscoveredActs = new[] { "OVERGROWTH", "UNDERDOCKS", "HIVE", "GLORY" }
                .Where(id => underdocks || id != "UNDERDOCKS").Select(id => new ModelId("ACT", id)).ToList();
            var errors = new MegaCrit.Sts2.Core.Saves.Validation.DeserializationContext();
            save.Progress = ProgressState.FromSerializable(progress, errors);
            Check(!errors.HasFatal && save.GenerateUnlockStateFromProgress().ToSerializable().UnlockedEpochs.Contains(Epoch) == revealed,
                "MockAccount");
            var authority = RuntimeAuthoritySnapshotCapture.Capture(version);
            typeof(RuntimeAuthorityEnvironment).GetField("_current", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null,
                new RuntimeAuthorityEnvironmentSnapshot(authority, RuntimeAuthorityInterpreter.Interpret(authority), ""));
            return SearchEnvironmentSignatureBuilder.Capture(runtime, SeedSearchEnvironment.Compatible);
        }

        var goal = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Ironclad, 0, SearchQuery.Empty with
        {
            OpeningRoute = new(new ModelKey("RELIC", "BOOMING_CONCH")),
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("CARD", "PERFECTED_STRIKE")])
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 3, UseFullUnlocks = false, Environment = SeedSearchEnvironment.Compatible,
            GameVersion = version, Profile = runtime.Profile.ProfileId
        };
        string Folder(bool retry) => Path.Combine(root, retry ? "retry" : "first");
        SearchWorkspace Load(bool retry, SearchEnvironmentSignature environment)
        {
            var disk = new SearchWorkspace(Folder(retry), false);
            disk.EnsureEnvironment(environment);
            return disk;
        }
        void Drain(SearchWorkspace disk, QueryHistoryEntry history)
        {
            Check(SpinWait.SpinUntil(() =>
            {
                disk.Runtime.PollManualCandidateValidations();
                return !disk.Runtime.HasManualCandidateDelivery(history.Id, Seed);
            }, TimeSpan.FromSeconds(5)), "Delivery");
            disk.FlushAll();
        }

        string Archive(bool retry, SearchEnvironmentSignature source, bool evict = false)
        {
            var plan = SearchPreparationCompiler.Compile(goal.ForNewSearch().Compile(runtime, out _),
                new(Seed, 1, 1, 1, SkipExactValidation: true)).Plan!;
            var context = SeedLibraryContextCapture.ForSearch(goal, runtime);
            var workspace = new SearchWorkspace(Folder(retry), false);
            workspace.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
            workspace.EnsureEnvironment(source);
            workspace.TrySetPersistentOrigin(Seed, out _, out _);
            workspace.BindPreparedResultWorkspace(workspace.PrepareSearchStart(goal, plan, context));
            if (!retry)
            {
                // A later batch of this very history sees a higher post-tutorial
                // run count. The row, not the history's first batch, owns it.
                workspace.FlushAll();
                var later = Stage(false, runs: 2);
                Check(later.Fingerprint == source.Fingerprint, "EquivalentProgress");
                workspace.EnsureEnvironment(later);
                plan = SearchPreparationCompiler.Compile(goal.ForNewSearch().Compile(runtime, out _),
                    new(Seed, 1, 1, 1, SkipExactValidation: true)).Plan!;
                context = SeedLibraryContextCapture.ForSearch(goal, runtime);
                workspace.BindPreparedResultWorkspace(workspace.PrepareSearchStart(goal, plan, context));
            }
            SearchCandidate? row;
            var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
            try
            {
                session.Completion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                Check(session.TryReadCandidate(out row) &&
                    row is { Seed: Seed, IsUnfiltered: false, ValidationDisposition: SearchDisposition.NotEvaluatedByPolicy }, "Candidate");
                workspace.AppendResult(row!, plan.Model.CompiledSearch.SemanticFingerprint);
                session.AcknowledgeCandidate(Seed);
                var scan = session.CaptureContinuation()!;
                workspace.SaveCheckpoint(session.GetProgress(), scan, scan.NextOrdinal);
                workspace.FlushAll();
            }
            finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

            var disk = Load(retry, source);
            var history = disk.ActiveHistory!;
            var saved = history.Results.Single();
            var action = disk.ResultAction(saved, history.Id);
            Check(disk.TryManualValidationSource(Seed, out _, out _, out _, history.Id) &&
                disk.RestoreRecordedSoloValidation(runtime, history, saved, action, source) is null, "UnchangedAccount");
            if (!retry)
            {
                Check(history.Context!.Players[0].Unlocks.NumberOfRuns == 1 &&
                    saved.Context!.Players[0].Unlocks.NumberOfRuns == 2, "BatchProgress");
                new SeedLibraryStore(root, []).Save(Seed, saved.Context!, "", history.QueryKey, action.Association,
                    queryIntent: history.Draft, resultProvenance: action.Provenance with { RecordedEnvironment = source.Snapshot() });
                return history.Id;
            }
            var exact = SearchResultProjection.RebuildSavedValidationPlan(runtime, history, saved);
            disk.Runtime.TrackManualCandidateValidation(history, saved, exact, () => throw new InvalidOperationException("Test interruption"));
            Drain(disk, history);
            Check(history.ManualValidationSources is [{ Version: 2 }] &&
                SearchWorkspace.PendingForHistory(history).Single().Stage == "ManualCandidateCheck", "Pending");
            if (evict)
            {
                // Project additional deliveries solely to hit the normal persistence limit.
                for (ulong i = 0; i < SearchWorkspace.ResultsPerQuery; i++)
                    disk.AppendResult(row! with { Seed = Beta110SeedCodec.FormatOrdinal(i) }, saved.QueryFingerprint);
                disk.FlushAll();
            }
            return history.Id;
        }

        CheckCandidateCounts(runtime, Stage(true), goal, Path.Combine(root, "counts"), Check);
        // Both searches have a pending manual check for precisely the same seed
        // and condition. Only the selected, older record has lost the visible row.
        var early = Stage(false, hideSilent: true);
        string oldId = Archive(true, early, evict: true);
        var original = Stage(false);
        string firstId = Archive(false, original);
        string retryId = Archive(true, original);
        var paired = Load(true, original);
        var older = paired.Workspace.QueryHistory.Single(h => h.Id == oldId);
        var active = paired.Workspace.QueryHistory.Single(h => h.Id == retryId);
        Check(active.QueryKey == older.QueryKey && active.EnvironmentFingerprint != older.EnvironmentFingerprint &&
            !older.Results.Any(row => row.Seed == Seed), "Quota");
        string other = JsonSerializer.Serialize(active);
        var view = new QueryWorkbenchFrame(runtime, paired);
        try
        {
            void Show(QueryHistoryEntry entry)
            {
                view.LoadQueryHistory(entry, "Recorded solo");
                view.ShowLastResults();
            }
            Button? Retry(bool loaded) => view.FindChild(loaded ? "RetrySavedManualPending_*" : "RetryManualPending_*",
                owned: false) as Button;
            Show(older);
            Check(Retry(true) != null && Retry(false) != null && paired.ActiveHistory?.Id == retryId, "SeparateRetries");
            Show(active);
            Check(Retry(true) == null && Retry(false) != null, "SwitchedHistory");
            Show(older);
            paired.ActivateQueryResults(goal with { Ascension = 1 });
            view.ShowCurrentSessionResults();
            Check(Retry(true) == null && Retry(false) == null, "SwitchedConditions");
            view.ShowLastResults();
            string preferences = JsonSerializer.Serialize(paired.Preferences);
            ulong cursor = paired.CurrentNextCursorOrdinal;
            string workspaceFile = Path.Combine(Folder(true), "RolltheSpire2", "state", "search_workspace.json");
            using (new FileStream(workspaceFile, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
            {
                Retry(true)!.EmitSignal(BaseButton.SignalName.Pressed);
                Check(SpinWait.SpinUntil(() =>
                {
                    paired.Runtime.PollManualCandidateValidations();
                    return paired.Runtime.Snapshot.Receipt is { ObservationReceived: true, Accepted: false };
                }, TimeSpan.FromSeconds(5)), "SaveBlocked");
                HarmonyLib.AccessTools.Method(view.GetType(), "PollCandidateValidation").Invoke(view, null);
                string validate = JsonUiTextProvider.CreateUi13("zh").Get("workflow.validate");
                var currentRow = view.FindChildren("*", "Label", owned: false).OfType<Label>()
                    .Where(label => label.Text.StartsWith(Seed + " · ", StringComparison.Ordinal))
                    .SelectMany(label => label.GetParent().GetChildren().OfType<Button>()).Single(button => button.Text == validate);
                Check(!currentRow.Disabled && Retry(false) is { Disabled: false } && Retry(true) is { Disabled: true },
                    "OtherHistoryUsable");
            }
            paired.Runtime.PollManualCandidateValidations(long.MaxValue);
            Drain(paired, older);
            HarmonyLib.AccessTools.Method(view.GetType(), "PollCandidateValidation").Invoke(view, null);
            var status = (Label)HarmonyLib.AccessTools.Field(view.GetType(), "_status").GetValue(view)!;
            Check(status.Text.Contains("按原搜索时的解锁进度", StringComparison.Ordinal) &&
                older.Results.Single(row => row.Seed == Seed).ValidationDisposition == SearchDisposition.Match &&
                !SearchWorkspace.PendingForHistory(older).Any() && Retry(true) == null && Retry(false) != null, "RetryClick");
            Check(paired.ActiveHistory?.Id == retryId && paired.PreferredHistoryId == oldId &&
                paired.CurrentNextCursorOrdinal == cursor && paired.Environment.Fingerprint == original.Fingerprint &&
                JsonSerializer.Serialize(active) == other && JsonSerializer.Serialize(paired.Preferences) == preferences, "OtherHistory");
        }
        finally { view.Free(); }

        var worldChanged = Load(false, Stage(true, false));
        var old = worldChanged.Workspace.QueryHistory.Single();
        try
        {
            worldChanged.Runtime.Validate(worldChanged.ResultAction(old.Results.Single(), old.Id), runtime, null);
            throw new InvalidOperationException("Accepted changed acts");
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("ManualValidationOriginalEnvironmentChanged", StringComparison.Ordinal))
        { Check(old.Results.Single().IsUnverified && !worldChanged.Runtime.HasManualCandidateValidation, "WorldChanged"); }

        var current = Stage(true);
        Check(original.Fingerprint != current.Fingerprint && original.SemanticOverallHash == current.SemanticOverallHash, "UnlockChange");
        foreach (bool retry in new[] { false, true })
        {
            var disk = Load(retry, current);
            var history = disk.Workspace.QueryHistory.Single(h => h.Id == (retry ? retryId : firstId));
            var saved = history.Results.Single();
            string checkpoint = JsonSerializer.Serialize(history.Continuation);
            var action = retry ? disk.PendingResultAction(history, SearchWorkspace.PendingForHistory(history).Single())!
                : disk.ResultAction(saved, history.Id);
            var row = retry ? history.ManualValidationCandidates.Single().Original : saved;
            bool Reject(SearchResultAction source, SearchEnvironmentSignature? observed = null) =>
                disk.RestoreRecordedSoloValidation(runtime, history, row, source, observed ?? current) is null;
            Check(Reject(action with { HistoryId = "different" }) && Reject(action with { Association = null }), "History");
            Check(Reject(action with { Draft = goal with { Environment = SeedSearchEnvironment.Ordinary } }) &&
                Reject(action with { Draft = goal with { UseFullUnlocks = true } }) &&
                Reject(action with { Draft = goal with { SoloLobbyUnlocks = action.Context!.Players[0].Unlocks } }) &&
                Reject(action with { Draft = goal with { Query = SearchQuery.Empty } }), "ChangedRequest");
            var changed = current.Snapshot();
            changed.GameVersionIdentity = "0.114.0";
            Check(Reject(action, changed), "ChangedVersion");
            changed = current.Snapshot();
            changed.SemanticOverallHash = "different-models";
            Check(Reject(action, changed), "ChangedContent");
            changed = current.Snapshot();
            changed.CaptureComplete = false;
            Check(Reject(action, changed), "IncompleteCapture");
            var evidence = row.SupportScope;
            row.SupportScope = null;
            Check(Reject(action), "MissingOriginalEvidence");
            row.SupportScope = evidence;
            var context = action.Context!;
            var player = context.Players.Single();
            Check(Reject(action with { Context = context with { Players = [player with { Slot = 1 }] } }) &&
                Reject(action with { Context = context with { Players = [player with { UnlockSource = "All" }] } }), "SlotOrSource");
            if (retry)
            {
                var proof = history.ManualValidationSources.Single();
                history.ManualValidationSources[0] = proof with { PayloadSignature = "changed" };
                Check(Reject(action), "RetryProof");
                history.ManualValidationSources[0] = proof with { Authorities = [proof.Authorities.Single() with { Slot = 1 }] };
                Check(Reject(action), "RetrySeat");
                history.ManualValidationSources[0] = proof;
                var recovery = history.ManualValidationCandidates.Single();
                var scan = recovery.Continuation;
                history.ManualValidationCandidates[0] = recovery with { Continuation = scan with
                    { PendingCandidates = [scan.PendingCandidates.Single() with { Ordinal = 1 }] } };
                Check(Reject(action), "RetryOrdinal");
                history.ManualValidationCandidates[0] = recovery;
            }
            else
            {
                var scan = history.Continuation!;
                history.Continuation = scan with { ContinuationFingerprint = "changed" };
                Check(Reject(action), "FirstProof");
                history.Continuation = scan;
            }
            disk.Runtime.Validate(action, runtime, null);
            Drain(disk, history);
            Check(disk.Runtime.Snapshot.Receipt is { IsMatch: true, Accepted: true, UsedRecordedUnlocks: true,
                Disposition: SearchDisposition.Match }, "Receipt");
            var reopened = Load(retry, current);
            var record = reopened.Workspace.QueryHistory.Single(h => h.Id == history.Id);
            var confirmed = record.Results.Single();
            Check(!confirmed.IsUnverified && confirmed.SourceAssociation?.SearchRecordId == history.Id &&
                confirmed.SupportScope?.Evidence.Unlock is { Source: RequestFactSource.CurrentAccount, CaptureEvidence: "SavedSearch.CapturedLocalProfile" } &&
                confirmed.SupportScope.Evidence.Unlock.NumberOfRuns == player.Unlocks.NumberOfRuns &&
                confirmed.Context?.Players.Single().Unlocks.UnlockedEpochs.Contains(Epoch) == false, "SavedResult");
            Check(!SearchWorkspace.PendingForHistory(record).Any() && record.ManualValidationCandidates.Count == 0 &&
                JsonSerializer.Serialize(record.Continuation) == checkpoint, "Checkpoint");
            var frame = new QueryWorkbenchFrame(runtime, reopened);
            try
            {
                bool Miss(WorkbenchSearchDraft draft) => frame.CheckSavedSeeds(draft, record.QueryKey, [Seed], CancellationToken.None)
                    .GetAwaiter().GetResult()[Seed].ValidationDisposition == SearchDisposition.NoMatch;
                Check(Miss(record.Draft), "CurrentHistory");
                var favorite = new SeedLibraryStore(root, []).GetAll().Single();
                Check(Miss(SeedLibraryStore.ReadSavedQuery(favorite.SavedQueries[record.QueryKey])), "CurrentFavorite");
            }
            finally { frame.Free(); }
            Check(SearchEnvironmentSignatureBuilder.Capture(runtime, SeedSearchEnvironment.Compatible).Fingerprint == current.Fingerprint &&
                reopened.Environment.Fingerprint == current.Fingerprint && reopened.ResultCountForQuery(goal) == 0, "CurrentEnvironment");
        }
        Console.WriteLine($"RECORDED_SOLO_PASS version={version} seed={Seed} checks={checks}");
        return 0;
    }

    private static void CheckCandidateCounts(ModRuntimeSnapshot runtime, SearchEnvironmentSignature environment,
        WorkbenchSearchDraft source, string folder, Action<bool, string> check)
    {
        string seed = "000000000000";
        var crystal = new EventResultSearchCondition(EventResultConditionKind.CrystalSphereRewards, new("EVENT", "CRYSTAL_SPHERE"))
            { CrystalDivinations = 3, CrystalTargetCards = [new("CARD", "DEMON_FORM")] };
        var draft = source with { Query = SearchQuery.Empty with { EventResultConditions = [crystal] } };
        var request = SearchPreparationCompiler.Compile(draft.ForNewSearch().Compile(runtime, out _),
            new(seed, 8, 8, 1, SkipExactValidation: true));
        var plan = request.Plan ?? throw new InvalidOperationException(request.Issue);
        var store = new SearchWorkspace(folder, false);
        store.SetSearchEnvironment(SeedSearchEnvironment.Compatible);
        store.EnsureEnvironment(environment);
        store.SetSkipExactValidation(true);
        store.TrySetPersistentOrigin(seed, out _, out _);
        store.BindPreparedResultWorkspace(store.PrepareSearchStart(draft, plan, SeedLibraryContextCapture.ForSearch(draft, runtime)));
        var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
        try
        {
            session.Completion.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            while (session.TryReadCandidate(out var row))
            {
                store.AppendResult(row!, plan.Model.CompiledSearch.SemanticFingerprint);
                session.AcknowledgeCandidate(row!.Seed);
            }
            var scan = session.CaptureContinuation()!;
            store.SaveCheckpoint(session.GetProgress(), scan, scan.NextOrdinal);
            store.FlushAll();
        }
        finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var history = store.ActiveHistory!;
        check(history.Results.Count == 8 && history.Results.All(r => r.EffectiveValidationDisposition ==
            SearchDisposition.NotEvaluatedByPolicy && r.IsUnfiltered), "raw seeds");
        seed = history.Results.First(r => ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
            TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, r.Seed)).Evaluation.Disposition == SearchDisposition.NoMatch).Seed;
        string checkpoint = JsonSerializer.Serialize(history.Continuation);
        var view = new QueryWorkbenchFrame(runtime, store);
        try
        {
            view.LoadQueryHistory(history, "Raw candidates");
            view.ShowCurrentSessionResults();
            var text = JsonUiTextProvider.CreateUi13("zh");
            Label[] Labels() => view.FindChildren("*", "Label", owned: false).OfType<Label>().ToArray();
            Button? Validate(string id) => Labels().Single(label => label.Text.StartsWith(id + " · ", StringComparison.Ordinal))
                .GetParent().GetChildren().OfType<Button>().SingleOrDefault(b => b.Text == text.Get("workflow.validate"));
            check(Validate(seed) is { Disabled: false } && Labels().Any(l =>
                l.Text == text.Format("workflow.mixed_results_count", 0, 8)), "BeforeRawCheck");
            Validate(seed)!.EmitSignal(BaseButton.SignalName.Pressed);
            check(SpinWait.SpinUntil(() =>
            {
                store.Runtime.PollManualCandidateValidations();
                return !store.Runtime.HasManualCandidateDelivery(history.Id, seed);
            }, TimeSpan.FromSeconds(10)), "RawDelivery");
            HarmonyLib.AccessTools.Method(view.GetType(), "PollCandidateValidation").Invoke(view, null);
            check(store.Runtime.Snapshot.Receipt?.Disposition == SearchDisposition.NoMatch &&
                Labels().Any(l => l.Text == seed + " · " + text.Get("workflow.validation_mismatch")) &&
                Labels().Any(l => l.Text == text.Format("workflow.mixed_results_count", 0, 7) + "　" +
                    text.Format("workflow.rejected_results_count", 1)), "CheckedMismatchCount");
            check(Validate(seed) is null && Validate(history.Results.First(r => r.Seed != seed).Seed) is { Disabled: false } &&
                JsonSerializer.Serialize(history.Continuation) == checkpoint, "MismatchLeavesOtherRowsAndScanIntact");
        }
        finally { view.Free(); }
    }
}
