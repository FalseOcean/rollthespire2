using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static partial class SmallCandidateExactChecks
{
    private static int _checks;
    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException("SmallCandidateExact: " + reason);
        _checks++;
    }
    internal static int Run() => RunAsync().GetAwaiter().GetResult();
    private static async Task<int> RunAsync()
    {
        // Generated Beta111 ordinals can enter Exact without parsing the same
        // seed twice. Check every radix carry against the general profile path.
        var visible = Beta111Profile.Instance;
        ulong space = VisibleSeedCandidateCodec.SpaceSize(visible);
        for (ulong power = 1; power < space; power *= 34)
        {
            foreach (ulong ordinal in new[] { power - 1, power, space - power })
            {
                string seed = VisibleSeedCandidateCodec.FormatOrdinal(visible, ordinal);
                var fast = TrustedRootHashInput.FromCanonicalSeed(visible, seed);
                Check(seed == VisibleSeedCandidateCodec.FormatOrdinal(Beta110Profile.Instance, ordinal) &&
                    VisibleSeedCandidateCodec.TryParseOrdinal(visible, seed, out var actual, out _, out _) && actual == ordinal &&
                    TrustedRootHashInput.TryBindCanonicalSeed(visible, CpuPackedSeed12.FromOrdinal(ordinal).Hash(),
                        seed, out var bound, out _) && bound == fast && new CpuDenseSeedRoots(ordinal).Hash() == fast.RootHash,
                    "generated seed, CPU tail and independently bound root at a radix carry");
            }
        }
        bool outsideSpace = false;
        try { VisibleSeedCandidateCodec.FormatOrdinal(visible, space); }
        catch (ArgumentOutOfRangeException) { outsideSpace = true; }
        Check(outsideSpace, "the first invalid ordinal must not wrap to the zero seed");

        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            Path.Combine(Environment.CurrentDirectory, "tools/ProductionSearchHost/Corpus/v1/context.json")).Context;
        PreparedSearch Compile(SearchQuery query, int count, bool skip = false)
        {
            var result = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
                new("000000000000", count, 100, 2, SkipExactValidation: skip));
            Check(result.Success && result.Plan is not null, "captured-context request compiles");
            return result.Plan!;
        }
        var plan = Compile(SearchQuery.Empty, 64);
        const string treasure = InitialRoomsInvocation.TreasureCoverage;
        Check(SmallCandidateExactPolicy.SkippedEntireBody([treasure], [treasure]) &&
            SmallCandidateExactPolicy.SkippedEntireBody(["R.Relic"], ["R.Relic"]) &&
            SmallCandidateExactPolicy.SkippedEntireBody(["R.Relic", treasure], [treasure, "R.Relic"]) &&
            !SmallCandidateExactPolicy.SkippedEntireBody(["R.Relic", treasure], ["R.Relic"]) &&
            !SmallCandidateExactPolicy.SkippedEntireBody(["R.Relic", treasure], [treasure]),
            "A single-family tail accepts only its complete skipped coverage, including standalone room obligations");
        {
            var lead = new FixtureFamily("dense", 64).Body;
            var left = new FixtureFamily("left", 64).Body with { SmallTailCpuMatcher = _ => true };
            var right = new FixtureFamily("right", 64).Body with { SmallTailCpuMatcher = _ => false };
            IReadOnlyList<string>? observed = null;
            var policy = new SmallCandidateExactPolicy(coverage => observed = coverage, [left, right]);
            var chain = SmallCandidateExactPolicy.ForPrivateChain(policy, [lead, left, right], []);
            const int limit = SmallCandidateExactPolicy.MaximumCpuTail;
            foreach (int amount in new[] { 0, 8, 9, limit, limit + 1 })
            {
                foreach (bool hasMirror in new[] { false, true })
                {
                    FilterBodyDescription[] bodies =
                        [lead with { MirrorsCpuTail = hasMirror }, left with { MirrorsCpuTail = hasMirror }, right];
                    for (int index = 0; index <= bodies.Length; index++)
                        Check(SmallCandidateExactPolicy.EstimateCpuTail([left, right], bodies, index, amount) ==
                            chain.ShouldFilterOnCpu(index, amount, hasMirror), "time estimate follows actual bounded-tail gate");
                }
            }
            Check(!SmallCandidateExactPolicy.EstimateCpuTail([left], [lead, left, right], 1, 9) &&
                !SmallCandidateExactPolicy.EstimateCpuTail([left, right with { PlayersCount = 2 }], [lead, left, right], 1, 9),
                "tail rate never credited without complete single-seat matchers");
            Check(!chain.ShouldFilterOnCpu(0, 9, true) && !chain.ShouldFilterOnCpu(1, 8, true) &&
                chain.ShouldFilterOnCpu(1, 9, false) && chain.ShouldFilterOnCpu(1, limit, true) &&
                !chain.ShouldFilterOnCpu(1, limit + 1, true), "bounded CPU filter only handles a compact population above the Exact threshold");
            Check(!chain.ShouldFilterOnCpu(2, limit, false) && chain.ShouldFilterOnCpu(2, limit, true),
                "a single remaining dispatch only crosses to CPU with a complete mirror");
            Check(!SmallCandidateExactPolicy.ForPrivateChain(null, [lead, left, right], []).ShouldFilterOnCpu(1, 9, true) &&
                !SmallCandidateExactPolicy.ForPrivateChain(policy, [lead, left, right], ["more"]).ShouldFilterOnCpu(1, 9, true) &&
                !SmallCandidateExactPolicy.ForPrivateChain(new(_ => { }, [right]), [lead, left, right], []).ShouldFilterOnCpu(1, 9, true),
                "the final private tail needs a production receiver and complete matcher coverage");
            var combined = left with { Preparation = left.Preparation with { Coverage = ["left", "right"] } };
            var joint = SmallCandidateExactPolicy.ForPrivateChain(new(_ => { }, [combined]), [lead, left, right], []);
            Check(joint.ShouldFilterOnCpu(1, 9, true) && !joint.ShouldFilterOnCpu(2, 9, true),
                "a composite matcher cannot be split across a GPU boundary");
            chain.ObserveCpuTail(1, 9);
            Check(observed is ["left", "right"] && chain.GetSummary().Contains("boundedCpuTailCandidates=9") &&
                chain.GetSummary().Contains("smallCandidateExactCandidates=0"), "bounded handoff records the full tail without changing the Exact count");
        }
        foreach (int count in new[] { 0, 1, 8, 9 })
        {
            var first = new FixtureFamily("prefix", count);
            var second = new FixtureFamily("tail", count == 9 ? 8 : count);
            var last = new FixtureFamily("last", 0);
            var policy = new SmallCandidateExactPolicy();
            await using var execution = new FilterRuntimeServices(requiresGpu: false, cpuWorkerCount: 2);
            var actual = await LinearFamilyPipeline.FilterAsync(execution,
                new SearchBatch(0, 16), [first, second, last], policy, CancellationToken.None);
            Check(first.Calls == 1 && second.Calls == (count == 9 ? 1 : 0) && last.Calls == 0,
                "0/1/8 stop; 9 runs the next filter before stopping at 8");
            Check(actual.EnumerateLogicalOrdinals().SequenceEqual(Enumerable.Range(0, Math.Min(count, 8)).Select(i => (ulong)i)),
                "handoff preserves the ordered original logical ordinals");
            Check(policy.GetSummary().Contains(count == 0 ? "zeroCandidateTailBatches=1" : "smallCandidateExactBatches=1"),
                "summary records the actual early boundary");
        }
        {
            var first = new FixtureFamily("prefix", 1);
            var tail = new FixtureFamily("tail", 0);
            await using var execution = new FilterRuntimeServices(requiresGpu: false, cpuWorkerCount: 2);
            var actual = await LinearFamilyPipeline.FilterAsync(execution, new SearchBatch(0, 16),
                [first, tail], CancellationToken.None);
            Check(tail.Calls == 1 && actual.Count == 0, "existing explicit pipeline without policy still runs the tail");
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            bool cancelled = false;
            try { await LinearFamilyPipeline.FilterAsync(execution, new SearchBatch(0, 16),
                [first], new SmallCandidateExactPolicy(), cancel.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && first.Calls == 1, "cancelled work never starts another filter");
        }

        var query = LegacySearchQueryAdapter.FromFilter(NeowSearchFilter.Empty with
        { NeowRelics = new([BaseGameModelKeys.Relics.GoldenPearl], [], []) });
        var actualPlan = Compile(query, 512);
        ulong? match = null, reject = null;
        for (ulong ordinal = 0; ordinal < 512 && (match is null || reject is null); ordinal++)
        {
            var exact = ProductionExactSearchEvaluator.Evaluate(actualPlan.Model,
                TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, Beta110SeedCodec.FormatOrdinal(ordinal)));
            if (exact.IsMatch) match ??= ordinal;
            else if (exact.Evaluation.Disposition == SearchDisposition.NoMatch) reject ??= ordinal;
        }
        Check(match.HasValue && reject.HasValue, "real Production Exact fixture includes both Match and NoMatch");
        ulong[] selected = new[] { match!.Value, reject!.Value }.Order().ToArray();
        var prefix = new FixtureFamily("prefix", selected.Length, selected);
        var forbiddenTail = new FixtureFamily("not-run", 0);
        var executionPlan = FamilyPlanner.InOrder([prefix, forbiddenTail]) with { AllowSmallCandidateExact = true };
        await using (var session = Start(actualPlan, executionPlan, 512))
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var outputs = Drain(session);
            Check(outputs.Length == 1 && outputs[0].Seed == Beta110SeedCodec.FormatOrdinal(match.Value) && !outputs[0].IsUnverified,
                "early handoff validates every original condition and publishes only the real Match");
            Check(prefix.Calls == 1 && forbiddenTail.Calls == 0 && session.GetProgress().ScannedCount == 512,
                "full batch accounting survives an unexecuted fast-filter tail");
            session.AcknowledgeCandidate(outputs[0].Seed);
            Check(session.CaptureContinuation()!.NextOrdinal == 512, "acknowledged early result commits its actual batch frontier");
        }

        var prefs = FilterExecutionPreferences.From(actualPlan.RunOptions);
        Check(NeowFamily.TryCreate(actualPlan.Model, prefs, out var neow) && neow is { UsesGpu: true },
            "the captured Neow selection has a GPU body");
        ulong matchRoot = Beta111Profile.Instance.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(match.Value));
        ulong rejectRoot = Beta111Profile.Instance.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(reject.Value));
        foreach (var body in neow!.CpuAlternatives.Append(neow))
            Check(body.SmallTailCpuMatcher is { } matcher && matcher(matchRoot) && !matcher(rejectRoot),
                "the selected Neow body retains the trusted positive and rejects a proved mismatch");

        // Simulate the ordered, bounded mirror supplied by a private chain.
        // An exception at the positive ordinal must still reach the original Exact.
        var compact = Enumerable.Range(0, 512).Select(i => (ulong)i).Where(i =>
            !neow.SmallTailCpuMatcher!(visible.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(i))))
            .Take(16).Append(match.Value).Order().ToArray();
        var visited = new List<ulong>();
        var mirror = new FixtureFamily("mock-mirror", compact.Length, compact, defer: true).Body with
        {
            SmallTailCpuMatcher = root =>
            {
                lock (visited) visited.Add(root);
                if (root == matchRoot) throw new InvalidDataException("Injected compact CPU failure");
                return false;
            }
        };
        await using (var session = Start(actualPlan, FamilyPlanner.InOrder([mirror]) with { AllowSmallCandidateExact = true }, 512))
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var kept = Drain(session);
            Check(compact.Length == 17 && visited.SequenceEqual(compact.Select(i => visible.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(i)))) &&
                kept is [var hit] && !hit.IsUnverified && hit.Seed == Beta110SeedCodec.FormatOrdinal(match.Value) &&
                session.GetSafeNextOrdinal() == 512 && session.CaptureContinuation()!.PendingCandidates.Count == 0,
                "compact CPU pass preserves ABI1 order, sends failures to Exact and commits the whole window");
        }

        var throwingTail = forbiddenTail.Body with { SmallTailCpuMatcher = root =>
            neow.SmallTailCpuMatcher!(root) ? throw new InvalidDataException("Injected prepared matcher failure") : false };
        var retryPlan = FamilyPlanner.InOrder([prefix, throwingTail]) with { AllowSmallCandidateExact = true };
        SearchContinuationSnapshot receipt;
        await using (var session = Start(actualPlan, retryPlan, 512))
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            var outputs = Drain(session);
            Check(outputs is [var kept] && kept.Seed == Beta110SeedCodec.FormatOrdinal(match.Value) && !kept.IsUnverified &&
                session.CaptureContinuation()!.PendingCandidates.Count == 0,
                "a failed optional matcher hands the original root to full Exact in this search");
            session.AcknowledgeCandidate(outputs[0].Seed);
            receipt = session.CaptureContinuation()!;
            Check(receipt.NextOrdinal == 512, "the fallback Match is included in the acknowledged checkpoint");
        }
        var resumedPlan = SearchPreparationCompiler.Compile(actualPlan.Model.CompiledSearch, actualPlan.RunOptions with
            { StartSeed = Beta110SeedCodec.FormatOrdinal(receipt.NextOrdinal) }).Plan!;
        await using (var retry = Start(resumedPlan, retryPlan, 512, receipt))
        {
            await retry.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            Check(Drain(retry).All(candidate => candidate.Seed != Beta110SeedCodec.FormatOrdinal(match.Value)) &&
                retry.CaptureContinuation()!.PendingCandidates.Count == 0 && retry.GetSafeNextOrdinal() == 1024,
                "resume does not deliver the acknowledged fallback Match twice");
        }

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelPrefix = new FixtureFamily("prefix", 1);
        var cancelTail = new FixtureFamily("tail", 0);
        var cancelExecution = FamilyPlanner.InOrder([cancelPrefix, cancelTail]) with { AllowSmallCandidateExact = true };
        SearchContinuationSnapshot continuation;
        await using (var session = Start(plan, cancelExecution, 16, beforePublish: async (_, token) =>
        { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }))
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            session.Cancel();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            continuation = session.CaptureContinuation()!;
            Check(continuation.NextOrdinal == 0 && session.GetProgress().State == SearchRunState.Cancelled,
                "cancellation before delivery retains the unreceived candidate frontier");
        }
        var resumeTail = new FixtureFamily("tail", 0);
        var resumeExecution = FamilyPlanner.InOrder([new FixtureFamily("prefix", 1), resumeTail]) with { AllowSmallCandidateExact = true };
        await using (var resumed = Start(plan, resumeExecution, 16, continuation))
        {
            await resumed.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            var outputs = Drain(resumed);
            Check(outputs.Select(c => c.Seed).SequenceEqual(new ulong[] { 0, 16, 32, 48 }.Select(Beta110SeedCodec.FormatOrdinal)) &&
                outputs.All(c => !c.IsUnverified) && resumeTail.Calls == 0, "resume delivers all four original Exact results once");
            foreach (var candidate in outputs) resumed.AcknowledgeCandidate(candidate.Seed);
            Check(resumed.CaptureContinuation()!.NextOrdinal == 64, "resumed ACK frontier reaches the full range");
        }
        var skipped = Compile(SearchQuery.Empty, 16, skip: true);
        var skippedTail = new FixtureFamily("tail", 0);
        var skippedExecution = FamilyPlanner.InOrder([new FixtureFamily("prefix", 1), skippedTail]) with { AllowSmallCandidateExact = true };
        await using (var session = Start(skipped, skippedExecution, 16))
        {
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(15));
            Check(skippedTail.Calls == 1 && Drain(session).Length == 0, "SkipExact cannot bypass a selected tail or secretly run Exact");
        }
        // Real complete-request Exact, including the whole party and map domain.
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        foreach (int players in new[] { 1, 2, 4 })
        {
            var source = players == 1 ? context : (SearchContext)typeof(CombinationRegressionChecks).GetMethod("PartyContext", flags)!
                .Invoke(null, [context, players, null, null])!;
            if (source.Party is { } party)
            {
                // PartyContext reuses the solo corpus. Multiplayer maps have one fewer
                // room per act, and each seat must carry its own personal slot.
                var seats = party.Players.Select(seat =>
                {
                    var world = seat.WorldAuthority!;
                    var generation = world.Beta109Generation!;
                    return seat.WithWorldAuthority(world with { Beta109Generation = generation with
                    {
                        OrderedActCatalog = generation.OrderedActCatalog.Select(act =>
                            act with { TotalNormalRooms = act.TotalNormalRooms - 1 }).ToArray()
                    } });
                }).ToArray();
                source = source with { Authority = seats[0], Party = new RolltheSpire2.Core.Authority.OrderedPartyAuthority(
                    seats, party.UnlockProvenance, seats[0].WorldAuthority!, party.UnlockSources) };
            }
            const string knownSeed = "000000000000";
            var knownOffers = RolltheSpire2.Core.Neow.ModernNeowIdentityPredictor.PredictModernCore(knownSeed,
                source.Authority, Beta111Profile.Instance, true).RelicKeys;
            var baseQuery = players == 1
                ? LegacySearchQueryAdapter.FromFilter(NeowSearchFilter.Empty with { NeowRelics = new([], knownOffers, []) })
                : SearchQuery.Empty with { Players = source.Party!.Players.Select(owner => new PlayerOfferQuery(owner.PlayerSlotIndex,
                    new([], RolltheSpire2.Core.Neow.ModernNeowIdentityPredictor.PredictModernCore(knownSeed, owner,
                        Beta111Profile.Instance, true).RelicKeys, []))).ToArray() };
            foreach (bool map in new[] { false, true })
            {
                var authored = map ? baseQuery with { StandardMaps = [new(1, StandardMapMetric.GuaranteedMonster, StandardMapComparison.AtLeast, 1)] } : baseQuery;
                PreparedSearch Request(bool skip = false) => SearchPreparationCompiler.Compile(
                    SearchCompiler.Compile(authored, source), new(knownSeed, 64, 100, 2, SkipExactValidation: skip)).Plan
                    ?? throw new InvalidOperationException("SmallCandidateExact.VariantCompile");
                var request = Request();
                var positive = ProductionExactSearchEvaluator.Evaluate(request.Model,
                    TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, knownSeed));
                Check(positive.IsMatch, $"authored known-positive whole request players={players};map={map};failure={positive.FailureCode}");
                ulong? mismatch = null;
                for (ulong ordinal = 1; ordinal < 64 && mismatch is null; ordinal++)
                {
                    var exact = ProductionExactSearchEvaluator.Evaluate(request.Model, TrustedRootHashInput.FromCanonicalSeed(
                        Beta111Profile.Instance, Beta110SeedCodec.FormatOrdinal(ordinal)));
                    if (exact.Evaluation.Disposition == SearchDisposition.NoMatch) mismatch = ordinal;
                }
                Check(mismatch.HasValue, "whole request includes a demonstrated Exact reject");
                var gate = new FixtureFamily("E.EventResult", 2, [0, mismatch!.Value]);
                var innerTails = new List<FixtureFamily>();
                FilterBodyDescription selectedGate = gate;
                if (players > 1)
                {
                    var children = request.Model.CompiledSearch.PlayerSearches.Take(players).Select((child, index) =>
                    {
                        var family = index == 0 ? gate : new FixtureFamily("E.EventResult", 0);
                        if (index > 0) innerTails.Add(family);
                        return (SearchPreparationCompiler.ForPlayer(request.Model, child), Family: (FilterBodyDescription)family);
                    }).ToArray();
                    selectedGate = PartyFamily.Prepare(request.Model, FilterExecutionPreferences.From(request.RunOptions),
                        children.Select(child => new PartyFilterStage(child.Item1.Authority.PlayerSlotIndex, child.Family)).ToArray());
                }
                var outerTail = new FixtureFamily("outer-tail", 0);
                var execution = FamilyPlanner.InOrder([selectedGate, outerTail]) with { AllowSmallCandidateExact = true };
                await using (var session = Start(request, execution, 64))
                {
                    await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                    var outputs = Drain(session);
                    Check(outputs.Length == 1 && outputs[0].Seed == knownSeed && !outputs[0].IsUnverified &&
                        innerTails.All(tail => tail.Calls == 0) && outerTail.Calls == 0,
                        "public party inner and outer handoffs retain every original predicate for whole-table Exact");
                    session.AcknowledgeCandidate(knownSeed);
                    Check(session.CaptureContinuation()!.NextOrdinal == 64, "whole-party/map ACK commits the trustworthy full batch frontier");
                }
                foreach (int population in new[] { 0, 1, 8, 9 })
                {
                    var first = new FixtureFamily("prefix", population);
                    var tail = new FixtureFamily("tail", 0);
                    var executionPlanVariant = FamilyPlanner.InOrder([first, tail]) with { AllowSmallCandidateExact = true };
                    await using var session = Start(request, executionPlanVariant, 64);
                    await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                    Check(first.Calls == 1 && tail.Calls == (population == 9 ? 1 : 0),
                        $"real session boundary 0/1/8/9 players={players};map={map};population={population}");
                }
                var skippedTailVariant = new FixtureFamily("tail", 0);
                var skippedPlanVariant = FamilyPlanner.InOrder([new FixtureFamily("prefix", 1), skippedTailVariant]) with { AllowSmallCandidateExact = true };
                await using (var session = Start(Request(skip: true), skippedPlanVariant, 64))
                {
                    await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                    Check(skippedTailVariant.Calls == 1 && Drain(session).Length == 0,
                        $"SkipExact preserves selected filtering players={players};map={map}");
                }
            }
        }
        await CheckDenseBatchGroupingAsync(plan);
        await CheckAdaptiveSessionRecoveryAsync(plan);
        await CheckRootWindowBindingRecoveryAsync(plan);
        await CheckPublicGpuTailAsync(plan);
        Console.WriteLine($"SMALL_CANDIDATE_EXACT_PASS checks={_checks};realMatchAndReject=true;cancelResume=true;skipExactPreserved=true;partyAndMap=true");
        return 0;
    }
    private static async Task CheckRootWindowBindingRecoveryAsync(PreparedSearch template)
    {
        const int ordinary = 1 << 24, enlarged = 1 << 25;
        const ulong start = 37;
        const int count = enlarged + 17;
        ulong[] hits = [start + 1, start + (ulong)ordinary, start + (ulong)enlarged + 16];
        var cause = new GpuStorageAllocationRefused("Injected root storage refusal");
        var refusal = new GpuRootWindowBindingRefused("window-fixture", cause);
        var cleanup = new AggregateException("Injected release failure", refusal, new IOException("Cleanup failed"));
        SearchContinuationSnapshot? continuation = null;

        foreach (var (window, strict, failure) in new (int, bool, Exception)[] {
            (ordinary, false, refusal), (enlarged, true, refusal), (enlarged, false, cleanup),
            (enlarged, false, new InvalidDataException("Injected invalid GPU header")) })
        {
            var fixture = new RootWindowBindingFixture(failure, hits);
            await using var session = Session(fixture, window, strict);
            await session.Completion.WaitAsync(PairTimeout);
            var progress = session.GetProgress();
            var saved = session.CaptureContinuation()!;
            Check(fixture.Batches.SequenceEqual([new SearchBatch(start, window)]) &&
                progress.State == SearchRunState.Faulted && progress.ActiveGpuRootBatchSize == window &&
                progress.FailureCode.Contains(failure.Message, StringComparison.Ordinal) &&
                progress.ScannedCount == 0 && saved.NextOrdinal == start && Drain(session).Length == 0,
                "default window, strict execution and unrelated or cleanup failures retain the original fault and frontier");
            if (strict) continuation = saved;
        }

        // Resume the strict failure at its uncommitted frontier with ordinary production recovery.
        var recovering = new RootWindowBindingFixture(refusal, hits);
        await using var recovered = Session(recovering, enlarged, strict: false, continuation);
        var reference = new RootWindowBindingFixture(null, hits);
        await using var single = Session(reference, ordinary, strict: false);
        await Task.WhenAll(recovered.Completion, single.Completion).WaitAsync(PairTimeout);
        SearchBatch[] completed = [new(start, ordinary), new(start + (ulong)ordinary, ordinary),
            new(start + (ulong)enlarged, 17)];
        Check(recovering.Batches.SequenceEqual(new[] { new SearchBatch(start, enlarged) }.Concat(completed)) &&
            reference.Batches.SequenceEqual(completed), "32M refusal retries the same ordinal once at 16M and retains that size");
        foreach (var session in new[] { recovered, single })
        {
            var progress = session.GetProgress();
            var candidates = Drain(session);
            Check(progress.State == SearchRunState.Completed && progress.ActiveGpuRootBatchSize == ordinary &&
                progress.ScannedCount == count && progress.MatchCount == hits.Length &&
                candidates.All(candidate => !candidate.IsUnverified) &&
                candidates.Select(candidate => candidate.Seed).Order(StringComparer.Ordinal)
                    .SequenceEqual(hits.Select(Beta110SeedCodec.FormatOrdinal).Order(StringComparer.Ordinal)),
                "smaller GPU windows deliver the same Exact hits and scan count as the reference GPU schedule");
            foreach (var candidate in candidates) session.AcknowledgeCandidate(candidate.Seed);
            Check(session.CaptureContinuation()!.NextOrdinal == start + count,
                "ACK commits the entire retried range without counting the refused large batch");
        }

        ProductionSearchSession Session(RootWindowBindingFixture fixture, int window, bool strict,
            SearchContinuationSnapshot? resume = null)
        {
            var options = template.RunOptions with { StartSeed = Beta110SeedCodec.FormatOrdinal(start),
                ScanCount = count, GpuRootBatchSize = window == ordinary ? 0 : window };
            var request = SearchPreparationCompiler.Compile(template.Model.CompiledSearch, options).Plan!;
            var execution = FamilyPlanner.InOrder([fixture.Body]);
            return new(request, execution, FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution),
                execution), window, 16, null, "", failOnPhysicalRecovery: strict, continuation: resume,
                executionContextFactory: () => new FilterRuntimeServices(requiresGpu: false, failOnPhysicalRecovery: strict));
        }
    }

    // The selected stage advertises GPU execution but injects only binding outcomes and compact ABI1.
    // This exercises production session recovery and Exact without allocating millions of roots or a device.
    private sealed class RootWindowBindingFixture(Exception? failure, ulong[] hits) : IFilterExecution
    {
        internal List<SearchBatch> Batches { get; } = [];
        private FilterBodyDescription? _body;
        public FilterBodyDescription Body => _body ??= new(new PreparedFilter("window-fixture"), "WindowFixture", RuntimeProfileId.Beta111)
        { UsesGpu = true, WindowCapacity = 1 << 25, MaximumGpuRootWindow = 1 << 25, CreateExecution = (_, _) => this };
        public bool ExecutionFaulted => false;
        public ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices services, FamilyCandidateSet input, CancellationToken token)
        {
            Batches.Add(input.Batch);
            if (failure is not null && Batches.Count == 1) throw failure;
            ulong first = input.Batch.BatchBase, end = first + (ulong)input.Count;
            return ValueTask.FromResult(FamilyCandidateSet.FromAbi1(input.Batch,
                hits.Where(root => root >= first && root < end).Select(root => root - first).ToArray()));
        }
        public ValueTask DisposeAsync(FilterRuntimeServices services) => ValueTask.CompletedTask;
    }
    private static ProductionSearchSession Start(PreparedSearch request, FamilyExecutionPlan execution,
        int window, SearchContinuationSnapshot? continuation = null,
        Func<int, CancellationToken, ValueTask>? beforePublish = null) =>
        new(request, execution, FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), window, 100, null, "",
            beforeCandidatePublish: beforePublish, continuation: continuation);
    private static SearchCandidate[] Drain(ProductionSearchSession session)
    {
        var result = new List<SearchCandidate>();
        while (session.TryReadCandidate(out var candidate)) result.Add(candidate!);
        return result.ToArray();
    }
    private sealed class FixtureFamily(string id, int count, ulong[]? selected = null, bool defer = false) : IFilterExecution
    {
        internal int Calls;
        public string FamilyId => id;
        private FilterBodyDescription? _body;
        public FilterBodyDescription Body => _body ??= new(new PreparedFilter(FamilyId)
        { AnalyticalCost = AnalyticalCost, Survival = Survival }, FamilyId, RolltheSpire2.Compatibility.RuntimeProfileId.Beta111)
        { PerformanceProjection = _ => ConditionPerformance, CreateExecution = (_, _) => this };
        public static implicit operator FilterBodyDescription(FixtureFamily fixture) => fixture.Body;
        public bool ExecutionFaulted => false;

        public FamilyAnalyticalCostProjection AnalyticalCost => new(id, 512, [], "TestOnly");
        public FamilySurvivalProjection Survival => FamilySurvivalProjection.Resolved(id, .5, "TestOnly");
        public FamilyConditionPerformanceProjection ConditionPerformance => new(id, id, "TestOnly", 1, "TestOnly", usesGpu: false);
        public FamilyPerformanceObservation CapturePerformanceObservation() => new(ConditionPerformance, "", 0, 0, 0, Calls,
            0, 0, 0, 0, false, "TestOnly");
        public ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices context,
            FamilyCandidateSet input, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Calls++;
            if (defer) context.SmallCandidateExact!.ObserveSkippedCoverage([id]);
            return ValueTask.FromResult(FamilyCandidateSet.FromAbi1(input.Batch,
                selected ?? input.EnumerateLogicalOrdinals().Take(count).ToArray()));
        }
        public ValueTask DisposeAsync(FilterRuntimeServices services) => ValueTask.CompletedTask;
    }
}
