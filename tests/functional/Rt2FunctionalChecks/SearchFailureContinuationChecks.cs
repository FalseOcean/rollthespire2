using RolltheSpire2.Ui.Workspace;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Diagnostics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Core.Events;

internal static class SearchFailureContinuationChecks
{
    private static int _checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Search failure continuation: " + message);
        _checks++;
    }

    internal static int Run() => RunAsync().GetAwaiter().GetResult();

    private static async Task<int> RunAsync()
    {
        var context = CombinationRegressionChecks.Ordinary();
        var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(SearchQuery.Empty, context),
            new("000000000000", 4, 10, 1));
        Check(compiled.Success && compiled.Plan is not null, "ordinary context compiles");
        var plan = compiled.Plan!;
        var (continuation, _) = await CheckPendingAndAcknowledgement(plan);
        await CheckResume(plan, continuation, failsAgain: false);
        await CheckResume(plan, continuation, failsAgain: true);
        await CheckLiveExactCheckpoint(plan);
        await CheckRecompiledPersistenceResume(plan);
        Console.WriteLine($"PASS search recovery: {_checks} checks");
        return 0;
    }
    private static async Task CheckLiveExactCheckpoint(PreparedSearch original)
    {
        var plan = Recompile(original, new(Seed(0), 1024, 10, 1));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input)
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            if (ordinal == 512)
            {
                reached.SetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Exact checkpoint test paused");
            }
            return ordinal == 3 ? Match(request, input) : Reject(request);
        }
        await using var session = Start(plan, Evaluate, window: 1024);
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Check(session.GetSafeNextOrdinal() == 512 && Snapshot(session).NextOrdinal == 3,
                "a live Exact prefix advances inside a batch and preserves the unacknowledged result");
            var output = Drain(session).Single();
            session.AcknowledgeCandidate(output.Seed);
            Check(Snapshot(session).NextOrdinal == 512,
                "after receipt the live checkpoint starts at the first unfinished candidate");
        }
        finally { release.Set(); }
        await Finish(session);
        Check(Snapshot(session).NextOrdinal == 1024, "the remainder completes from the in-batch frontier");
    }

    private static async Task<(SearchContinuationSnapshot Partial, SearchContinuationSnapshot Compacted)>
        CheckPendingAndAcknowledgement(PreparedSearch plan)
    {
        var original = new IOException("InjectedCandidateCheckFailure", new InvalidOperationException("OriginalCandidateCause"));
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input) =>
            Ordinal(input.CanonicalSeed) switch
            {
                0 => throw original,
                3 => Reject(request),
                _ => Match(request, input)
            };
        await using var session = Start(plan, Evaluate);
        await Finish(session);
        var outputs = Drain(session);
        var progress = session.GetProgress();
        Check(progress.State == SearchRunState.Completed && progress.ScannedCount == 4 &&
            progress.PendingCandidateCount == 1 && progress.MatchCount == 2 &&
            progress.UnverifiedCandidateCount == 0 && progress.DeliveredCandidateCount == 2 &&
            progress.DeliveredCandidateCount < progress.TargetMatchCount,
            "a failed seed remains pending while later normal seeds complete without counting the failure toward target");
        Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(new ulong[] { 1, 2 }) &&
            outputs.All(c => c.ValidationDisposition == SearchDisposition.Match),
            "the failed seed is never published as Match or ordinary unresolved output");
        var summary = session.GetDiagnosticSummary();
        Check(summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Match)) == 2 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.NoMatch)) == 1 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Unknown)) == 0 &&
            summary.DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Unsupported)) == 0,
            "only actual model outcomes enter disposition accounting");
        var unacknowledged = Snapshot(session);
        Check(session.GetSafeNextOrdinal() == 4 && unacknowledged.NextOrdinal == 1,
            "durable frontier stays behind an unacknowledged result despite the advanced in-memory scan frontier");
        var pending = unacknowledged.PendingCandidates.Single();
        Check(pending.Ordinal == 0 && pending.Seed == Seed(0) && pending.Stage == "CandidateCheck" &&
            pending.Attempts == 1 && pending.ExceptionText.Contains("InjectedCandidateCheckFailure", StringComparison.Ordinal) &&
            pending.ExceptionText.Contains("OriginalCandidateCause", StringComparison.Ordinal) &&
            pending.QueryFingerprint == plan.Model.CompiledSearch.SemanticFingerprint && pending.SnapshotFingerprint == plan.SnapshotFingerprint,
            "pending preserves original exception chain, seed, stage and frozen request identity");

        // P2 is durably received first. P1 remains unacknowledged, so resume must
        // revisit P1 while remembering that the later result was already received.
        session.AcknowledgeCandidate(Seed(2));
        var partialReceipt = Snapshot(session);
        Check(partialReceipt.NextOrdinal == 1 && partialReceipt.PublishedOrdinals.SequenceEqual(new ulong[] { 2 }) &&
            partialReceipt.PendingCandidates.Single() == pending,
            "received tail is retained independently from the clamped frontier and pending candidate");
        session.AcknowledgeCandidate(Seed(2));
        session.AcknowledgeCandidate(Seed(3));
        Check(JsonSerializer.Serialize(Snapshot(session)) == JsonSerializer.Serialize(partialReceipt),
            "duplicate ACK and ACK of a nonpublication do not resolve pending work or invent a received result");
        var serialized = JsonSerializer.Serialize(partialReceipt);
        var persisted = JsonSerializer.Deserialize<SearchContinuationSnapshot>(serialized)!;
        Check(persisted.NextOrdinal == partialReceipt.NextOrdinal && persisted.PendingCandidates.Single() == pending &&
            persisted.PublishedOrdinals.SequenceEqual(partialReceipt.PublishedOrdinals),
            "continuation serialization retains pending evidence and acknowledged tail identities");
        session.AcknowledgeCandidate(Seed(1));
        var acknowledged = Snapshot(session);
        Check(acknowledged.NextOrdinal == 4 && acknowledged.PendingCandidates.Single() == pending,
            "ACK permits durable frontier advancement without deleting pending work below it");
        bool rejectedInvalidAck = false;
        try { session.AcknowledgeCandidate("invalid delivery seed"); }
        catch (ArgumentException exception) when (exception.Message.StartsWith("SearchDeliverySeedInvalid:", StringComparison.Ordinal))
        { rejectedInvalidAck = true; }
        Check(rejectedInvalidAck && JsonSerializer.Serialize(Snapshot(session)) == JsonSerializer.Serialize(acknowledged),
            "invalid ACK retains its original rejection and cannot mutate the recovery snapshot");
        return (persisted, acknowledged);
    }

    private static async Task CheckResume(PreparedSearch original, SearchContinuationSnapshot continuation, bool failsAgain)
    {
        var calls = new ConcurrentDictionary<ulong, int>();
        ProductionExactSearchResult Evaluate(SearchModel request, TrustedRootHashInput input)
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            calls.AddOrUpdate(ordinal, 1, (_, count) => count + 1);
            if (ordinal == 0 && failsAgain) throw new IOException("InjectedRetryFailure");
            return ordinal == 3 ? Reject(request) : Match(request, input);
        }
        var plan = ResumePlan(original, continuation.NextOrdinal);
        await using var session = Start(plan, Evaluate, continuation: continuation);
        await Finish(session);
        var outputs = Drain(session);
        Check(session.GetProgress().State == SearchRunState.Completed && calls.GetValueOrDefault(0UL) == 1 &&
            calls.GetValueOrDefault(1UL) == 1 && calls.GetValueOrDefault(2UL) == 0 && calls.GetValueOrDefault(3UL) == 1,
            "explicit resume retries pending exactly once and never re-evaluates an acknowledged later seed");
        Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(failsAgain ? new ulong[] { 1 } : new ulong[] { 0, 1 }),
            "resume republishes the unacknowledged result and excludes the already received tail");
        var snapshot = Snapshot(session);
        if (failsAgain)
        {
            var pending = snapshot.PendingCandidates.Single();
            Check(pending.Ordinal == 0 && pending.Attempts == 2 &&
                pending.FirstFailedAtUtc == continuation.PendingCandidates.Single().FirstFailedAtUtc &&
                pending.ExceptionText.Contains("InjectedRetryFailure", StringComparison.Ordinal) &&
                session.GetProgress().PendingCandidateCount == 1 && session.GetProgress().MatchCount == 1,
                "another failed explicit retry increases Attempts, retains first failure time and remains outside target progress");
        }
        else
        {
            Check(snapshot.PendingCandidates.Single() == continuation.PendingCandidates.Single() &&
                session.GetProgress().PendingCandidateCount == 1 &&
                session.GetProgress().MatchCount == 2 && snapshot.NextOrdinal == 1,
                "unacknowledged retry stays pending while the ordinary unacknowledged result alone clamps the frontier");
        }
        foreach (var output in outputs) session.AcknowledgeCandidate(output.Seed);
        Check(Snapshot(session).NextOrdinal == 4 && Snapshot(session).PendingCandidates.Count == (failsAgain ? 1 : 0),
            "resumed ACKs preserve the independent pending obligation");
    }

    private static void Checkpoint(SearchWorkspace store, IProductionSearchSession session, bool complete)
    {
        var continuation = session.CaptureContinuation();
        ulong next;
        bool safe = continuation is not null ? (next = continuation.NextOrdinal) <= Beta110SeedCodec.SpaceSize : session.TryGetSafeNextOrdinal(out next);
        store.SaveCheckpoint(session.GetProgress(), continuation, safe ? next : null, complete && safe && next == Beta110SeedCodec.SpaceSize);
    }

    private static ProductionSearchSession Start(PreparedSearch plan,
        Func<SearchModel, TrustedRootHashInput, ProductionExactSearchResult> evaluator,
        SearchContinuationSnapshot? continuation = null, FilterBodyDescription? family = null, int window = 4,
        Func<int, CancellationToken, ValueTask>? beforePublish = null,
        IRuntimePredictionDiagnosticSink? sink = null, string traceSeed = "",
        long payloadLimit = ProductionSearchSession.DefaultPendingPayloadLimitBytes,
        Func<SearchPendingCandidate, long>? measurePayload = null, Action? receiptWaitStarted = null)
    {
        var execution = FamilyPlanner.InOrder(family is null ? [] : [family]) with
        {
            AllConditionsUnfiltered = family is null,
            FinalValidationSkipped = plan.RunOptions.SkipExactValidation
        };
        return new(plan, execution, FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, execution), execution), window, 16,
            sink, traceSeed, exactEvaluator: evaluator, beforeCandidatePublish: beforePublish, continuation: continuation,
            pendingPayloadLimitBytes: payloadLimit, measurePendingPayload: measurePayload,
            recoveryReceiptWaitStarted: receiptWaitStarted);
    }

    private static Task Finish(ProductionSearchSession session) => session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
    private static SearchContinuationSnapshot Snapshot(ProductionSearchSession session) =>
        session.CaptureContinuation() ?? throw new InvalidOperationException("Missing initialized continuation");
    private static SearchCandidate[] Drain(ProductionSearchSession session)
    {
        var result = new List<SearchCandidate>();
        while (session.TryReadCandidate(out var candidate)) result.Add(candidate!);
        return result.ToArray();
    }
    private static async Task<SearchCandidate> ReadOne(ProductionSearchSession session)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (session.TryReadCandidate(out var candidate)) return candidate!;
            if (session.Completion.IsCompleted) throw new InvalidOperationException("Session ended without the required first publication");
            await Task.Delay(5, timeout.Token);
        }
    }
    private static PreparedSearch Recompile(PreparedSearch plan, SearchRunOptions options)
    {
        var result = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch, options);
        Check(result.Success && result.Plan is not null, "actual execution compiler accepts resumed options: " + result.Issue);
        return result.Plan!;
    }

    private static PreparedSearch ResumePlan(PreparedSearch plan, ulong start) =>
        Recompile(plan, plan.RunOptions with { StartSeed = Seed(start), ScanCount = checked(4 - (long)start) });

    private static async Task CheckRecompiledPersistenceResume(PreparedSearch original)
    {
        using var temporaryProfile = new TestProfile();
        string directory = temporaryProfile.Folder;
        var environment = new SearchEnvironmentSignature { CaptureComplete = true, Fingerprint = "compiled-environment",
            GameVersionIdentity = original.Model.Authority.GameVersion };
        var draft = new WorkbenchSearchDraft(original.Model.CharacterKey, original.Model.Ascension,
            original.Model.CompiledSearch.NormalizedQuery, AncientOptionConditionProfile.BroadDefault);
        var store = new SearchWorkspace(directory, false);
        store.EnsureEnvironment(environment);
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace(original.Model.CompiledSearch.SemanticFingerprint, draft, null));
        SearchPendingCandidate firstFailure;
        await using (var first = Start(original, (request, input) => Ordinal(input.CanonicalSeed) switch
        { 0 => throw new IOException("CompiledResumeOriginalFailure"), 3 => Reject(request), _ => Match(request, input) }))
        {
            await Finish(first);
            var results = Drain(first);
            var acceptedTail = results.Single(candidate => candidate.Seed == Seed(2));
            store.AppendResult(acceptedTail, original.Model.CompiledSearch.SemanticFingerprint);
            first.AcknowledgeCandidate(acceptedTail.Seed);
            Checkpoint(store, first, true);
            firstFailure = SearchWorkspace.PendingForHistory(store.Workspace.QueryHistory.Single()).Single();
            store.FlushAll();
        }
        store = new(directory, false);
        Check(store.CurrentNextCursorSeed == Seed(1), "actual persisted cursor stops at the unACKed ordinary result");
        var resumed = Recompile(original, new(store.CurrentNextCursorSeed, 5, 20, 2));
        Check(resumed.SnapshotFingerprint != original.SnapshotFingerprint &&
            SearchContinuationIdentity.For(resumed) == SearchContinuationIdentity.For(original),
            "start/count/target/workers change attempt identity, not stable request identity");
        var continuation = store.ContinuationFor(draft, resumed);
        Check(continuation is not null && continuation.PendingCandidates.Single() == firstFailure &&
            continuation.PublishedOrdinals.SequenceEqual(new ulong[] { 2 }), "restart plus real Compile finds pending and ACK tail");

        var changedQuery = original.Model.CompiledSearch.NormalizedQuery with
        { LegacyNeow = original.Model.CompiledSearch.NormalizedQuery.LegacyNeow with
            { NeowRelics = new ModelKeySetFilter([BaseGameModelKeys.Relics.Kaleidoscope], [], []) } };
        var changedCompiled = SearchCompiler.Compile(changedQuery, original.Model.CompiledSearch.Context);
        var changed = SearchPreparationCompiler.Compile(changedCompiled, resumed.RunOptions).Plan!;
        Check(changed is not null && store.ContinuationFor(draft, changed) is null,
            "another actual request cannot reuse pending/ACK even under the same history lookup");
        store.EnsureEnvironment(new() { CaptureComplete = true, Fingerprint = "another-content-environment" });
        Check(store.ContinuationFor(draft, resumed) is null && store.PendingHistories.Count == 1,
            "a genuinely different captured environment preserves but cannot reuse the old pending");
        store.EnsureEnvironment(environment);

        var calls = new ConcurrentDictionary<ulong, int>();
        store.BindPreparedResultWorkspace(store.PrepareResultWorkspace(resumed.Model.CompiledSearch.SemanticFingerprint, draft, null));
        await using (var retry = Start(resumed, (request, input) =>
        {
            ulong ordinal = Ordinal(input.CanonicalSeed);
            calls.AddOrUpdate(ordinal, 1, (_, count) => count + 1);
            return ordinal <= 2 ? Match(request, input) : Reject(request);
        }, continuation: continuation))
        {
            await Finish(retry);
            var outputs = Drain(retry);
            Check(outputs.Select(c => Ordinal(c.Seed)).SequenceEqual(new ulong[] { 0, 1 }) &&
                calls.GetValueOrDefault(0UL) == 1 && calls.GetValueOrDefault(1UL) == 1 && calls.GetValueOrDefault(2UL) == 0,
                "real recompiled resume retries failure once, delivers the unACKed result and never repeats the acknowledged tail");
            foreach (var output in outputs)
            { store.AppendResult(output, resumed.Model.CompiledSearch.SemanticFingerprint); retry.AcknowledgeCandidate(output.Seed); }
            Checkpoint(store, retry, true);
            store.FlushAll();
        }
        store = new(directory, false);
        Check(store.PendingHistories.Count == 0 && store.DisplayResults.Select(r => r.Seed).Order().SequenceEqual(
            new[] { Seed(0), Seed(1), Seed(2) }), "results and resolved pending/ACK survive the next restart together");
        var finalPlan = Recompile(original, new(store.CurrentNextCursorSeed, 1, 20, 1));
        Check(store.ContinuationFor(draft, finalPlan) is { PendingCandidates.Count: 0 },
            "next actual compilation finds the updated continuation without retaining the resolved older snapshot");
    }
    private static string Seed(ulong ordinal) => Beta110SeedCodec.FormatOrdinal(ordinal);
    private static ulong Ordinal(string seed)
    {
        if (!VisibleSeedCandidateCodec.TryParseOrdinal(Beta111Profile.Instance, seed, out var ordinal, out _, out var issue))
            throw new InvalidOperationException("Fixture seed identity: " + issue);
        return ordinal;
    }
    private static ProductionExactSearchResult Reject(SearchModel request) =>
        new(null, null, request.Authority, SearchQueryEvaluation.NoMatch("ExplicitFixtureMismatch"), "ExplicitFixtureMismatch");
    private static ProductionExactSearchResult Match(SearchModel request, TrustedRootHashInput input)
    {
        if (!SeedPredictionRequest.TryCreateFromRootHash(input, CharacterIdentity.FromKey(request.CharacterKey), request.Ascension,
            request.Authority.PlayersCount, request.Authority.PlayerSlotIndex, request.Authority,
            request.Evaluation.AncientOptionConditions, SeedPredictionDomainSelection.None,
            SeedPredictionInputLimits.DefaultRelicSequencePreviewCount, true, out var predictionRequest, out var issue))
            throw new InvalidOperationException("FailureContinuationFixtureRequest:" + issue);
        var facts = new SeedPredictionFacts
        {
            Context = PredictionContext.FromRequest(predictionRequest!, request.Detection.DisplayVersion, request.ProfileId),
            PredictorId = "FailureContinuationFixture", OriginalSeed = input.CanonicalSeed, CanonicalSeed = input.CanonicalSeed,
            InputStatus = SeedPredictionInputStatus.Ready, Warnings = [], Diagnostics = []
        };
        return new(predictionRequest, facts, request.Authority,
            SearchQueryEvaluation.Match([new("FixtureEvidence")], ["fixture:" + input.CanonicalSeed]), "");
    }

}
