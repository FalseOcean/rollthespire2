using System.Diagnostics;
using RolltheSpire2.Bootstrap;
using Godot;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal static partial class AutomaticPrivateSerialInvocation
{
    internal static bool CanBindWholeFamily(FilterBodyDescription body) => body.CanBindPrivateSerial &&
        (body.Coverage.Count == 1 && body.Coverage[0] == body.FamilyId ||
         body.FamilyId == RelicFamily.Id && body.Coverage.Count > 0 &&
         body.Coverage.Contains(ModernCapsuleRelicFamily.Obligation) &&
         body.Coverage.All(domain => domain is RelicFamily.Id or ModernCapsuleRelicFamily.Obligation));

    internal static bool TrySelectExplicit(PreparedSearch request,
        IReadOnlyList<FilterBodyDescription> registered, out FamilyExecutionPlan? selected)
    {
        selected = null;
        string mode = System.Environment.GetEnvironmentVariable("RT2_PRIVATE_SERIAL_EXPERIMENT") ?? "";
        if (mode.Length == 0) return false;
        if (NwaePhysicalExperiment.Mode.Length != 0 || NcPhysicalExperiment.Mode.Length != 0 || EwPhysicalExperiment.Mode.Length != 0 ||
            !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("RT2_RSW_EXPERIMENT")))
            throw new InvalidOperationException("AutomaticPrivateSerial.ConflictingControl");
        var parts = mode.Split('-');
        if (parts.Length != 2 || parts[0] is not ("ordinary" or "private" or "verify") ||
            parts[1].Length != registered.Count || parts[1].Distinct().Count() != registered.Count ||
            !parts[1].ToHashSet().SetEquals(registered.Select(f => f.FamilyId[0])))
            throw new InvalidOperationException("AutomaticPrivateSerial.ExplicitCompleteOrderRequired");
        var ordered = parts[1].Select(c => registered.Single(f => f.FamilyId[0] == c)).ToArray();
        selected = FamilyPlanner.InOrder(parts[0] == "ordinary" ? ordered :
            [Prepare(request.Model, FilterExecutionPreferences.From(request.RunOptions), ordered, parts[0] == "verify")]) with {
            PlanId = "AutomaticPrivateSerial." + mode, SelectionPolicyId = "AutomaticPrivateSerial.ExplicitUnpriced.20260910.v1",
            RankingAuthority = FamilyPlannerRankingAuthority.UnpricedPhysicalTrial, ExpectedFamilyPipelineMsPerRoot = null,
            DecisionEvidence = ["ExplicitWholeFamilyControl;NoSameRunRepricing"], MissingEvidence = ["ExplicitControlNotAutomaticPrice"]
        };
        return true;
    }

    internal static FilterBodyDescription Prepare(SearchModel model, FilterExecutionPreferences preferences,
        IReadOnlyList<FilterBodyDescription> orderedFamilies, bool verify = false, bool enableSmallCandidateExact = false,
        IReadOnlyList<FamilyExecutionPlanStage>? estimationStages = null, IReadOnlyList<string>? followingCoverage = null,
        NeowEventFirstDrawGate.OrderedFusion? preparedSharedRoot = null, bool useQuotedEntry = false,
        bool longTransformSearch = false)
    {
        var families = orderedFamilies.ToArray();
        if (families.Length is < 2 or > 8 || families.Select(f => f.FamilyId).Distinct().Count() != families.Length ||
            families.Any(f => !CanBindWholeFamily(f)) ||
            families.SelectMany(f => f.Coverage).Distinct(StringComparer.Ordinal).Count() != families.Sum(f => f.Coverage.Count))
            throw new ArgumentException("AutomaticPrivateSerial.WholeFamilyApplicability");
        string id = families[0].FamilyId, order = string.Concat(families.Select(f => f.FamilyId[0]));
        bool smallExact = enableSmallCandidateExact && !verify && !preferences.SkipExactValidation;
        var following = followingCoverage?.ToArray() ?? [];
        string revision = "AutomaticPrivateSerial." + order + ".CanonicalAbi1Ready.20260910.v1" + GpuRngRotation.Revision;
        FilterBodyDescription[] dispatches = families;
        var estimates = estimationStages?.ToArray() ?? [];
        // The logical order is final. Only one N can occur in this segment.
        int neowIndex = Array.FindIndex(families, family => family.FamilyId == "N.Neow");
        if (neowIndex >= 0 && neowIndex + 1 < families.Length &&
            (useQuotedEntry ? preparedSharedRoot :
                NeowEventFirstDrawGate.TryFuseOrdered(model, families[neowIndex..], preparedSharedRoot, neowIndex > 0)) is { } fusion)
        {
            var sharedRoot = fusion.Body;
            int end = neowIndex + fusion.FamilyCount;
            dispatches = [..families[..neowIndex], sharedRoot, ..families[end..]];
            revision += fusion.RevisionSuffix;
            if (estimates.Length != 0)
                estimates = FamilyAuxiliaryEvidence.Read<FamilyExecutionPlanStage[]>(nameof(AutomaticPrivateSerialInvocation),
                    "SharedRootEstimation", () => FamilyPlanner.InOrder(dispatches).Stages.ToArray(),
                    [], model.SnapshotFingerprint);
            string role = neowIndex == 0 ? "denseBody" : "compactBody";
            RuntimeLog.TryBackgroundInfo($"sharedRootNeow{fusion.EventGroup}=true;logicalOrder={order};{role}={sharedRoot.PhysicalRevision};coverage={string.Join(',', sharedRoot.Coverage)};independentEventStream=true");
        }
        int transformIndex = Array.FindIndex(dispatches, family => family.TransformPrefixSource is not null);
        if (transformIndex > 0 && transformIndex + 1 < dispatches.Length &&
            FamilyAuxiliaryEvidence.Read<FilterBodyDescription?>(nameof(AutomaticPrivateSerialInvocation),
                "CompactTransformEvent", () => TransformationAggregateFamily.TryCombineEvent(
                    dispatches[transformIndex], dispatches[transformIndex + 1]), null, model.SnapshotFingerprint) is { } together)
        {
            dispatches = [.. dispatches[..transformIndex], together, .. dispatches[(transformIndex + 2)..]];
            revision += "." + together.PhysicalRevision;
            if (estimates.Length != 0)
                estimates = FamilyAuxiliaryEvidence.Read<FamilyExecutionPlanStage[]>(nameof(AutomaticPrivateSerialInvocation),
                    "SharedTransformEstimation", () => FamilyPlanner.InOrder(dispatches).Stages.ToArray(),
                    [], model.SnapshotFingerprint);
            RuntimeLog.TryBackgroundInfo($"sharedRootTransformationEvent=true;logicalOrder={order};revision={together.PhysicalRevision}");
        }
        if (transformIndex == 1 &&
            FamilyAuxiliaryEvidence.Read<FilterBodyDescription?>(nameof(AutomaticPrivateSerialInvocation),
                "EventTransformPrefix", () => EventResultFamily.TryPrecheckTransform(dispatches[0], dispatches[1]),
                null, model.SnapshotFingerprint) is { } precheck)
        {
            // Keep logical order and the complete E/T estimates. The prefix
            // can reduce actual T work, but never covers T on its own.
            dispatches = [precheck, .. dispatches[1..]];
            revision += "." + precheck.PhysicalRevision;
            RuntimeLog.TryBackgroundInfo($"sharedEventTransformPrefix=true;logicalOrder={order};revision={precheck.PhysicalRevision}");
        }
        if (transformIndex == 1 && (verify || longTransformSearch) &&
            FamilyAuxiliaryEvidence.Read<FilterBodyDescription?>(nameof(AutomaticPrivateSerialInvocation),
                "NeowTransformPrefix", () => NeowTransformPrefix.Prepare(dispatches[0], dispatches[1]),
                null, model.SnapshotFingerprint) is { } pooled)
        {
            dispatches = [pooled, .. dispatches[1..]];
            revision += "." + pooled.PhysicalRevision;
            RuntimeLog.TryBackgroundInfo($"sharedNeowTransformPrefix=true;logicalOrder={order};draws={pooled.PrecheckedDraws!.Draws};revision={pooled.PhysicalRevision}");
        }
        int maximumWindow = verify ? PrivateOrdinalBuffer.Capacity : GpuRootWindow.MaximumFor(dispatches);
        int requestedWindow = preferences.GpuRootBatchSize > PrivateOrdinalBuffer.Capacity
            ? Math.Min(preferences.GpuRootBatchSize, maximumWindow) : PrivateOrdinalBuffer.Capacity;
        var preparation = new PreparedFilter(id) {
            Coverage = families.SelectMany(f => f.Coverage).ToArray(),
            Obligations = families.SelectMany(f => f.Preparation.EffectiveObligations).ToArray(),
            Remainders = families.SelectMany(f => f.Preparation.QualifiedRemainders).Distinct(StringComparer.Ordinal).ToArray(),
            AnalyticalCost = new(id, PrivateOrdinalBuffer.Capacity, [], "AutomaticPrivateSerial.WholeFamilySegment"),
            Survival = FamilySurvivalProjection.Unresolved(id, "CompletePlanOwnsStagePopulationProjection")
        };
        return new(preparation, revision, model.ProfileId) {
            UsesGpu = true, InputModes = FilterInputModes.Dense, InputIdentity = model.SnapshotFingerprint,
            PlayersCount = model.Authority.PlayersCount, CpuWorkers = preferences.WorkerCount,
            WindowCapacity = requestedWindow, MaximumGpuRootWindow = maximumWindow > PrivateOrdinalBuffer.Capacity ? maximumWindow : 0,
            DenseGpuCheckpointBytesAtBaseWindow = dispatches[0].DenseGpuCheckpointBytesAtBaseWindow,
            NumericRequirements = families.Aggregate(GpuNumericRequirements.None, (requirements, family) => requirements | family.NumericRequirements),
            PhysicalBodies = families, IsPrivateTransport = true, EstimationStages = estimates,
            AllowsBoundedCpuTail = smallExact && following.Length == 0 && model.Authority.PlayersCount == 1,
            // For a pooled N/T gate, retain the standalone T work in the
            // estimate. The draws moved to N still cost real arithmetic.
            PrecheckedDraws = dispatches[0].FamilyId == NeowTransformPrefix.Id ? null : dispatches[0].PrecheckedDraws,
            RequiresBonesCapsuleDiagnostics = families.Any(f => f.RequiresBonesCapsuleDiagnostics),
            PerformanceProjection = _ => new(id, revision, "AutomaticPrivateSerial.Neutral", 1, "WholeFamilyOrdinalComposition", true),
            CreateExecution = (body, services) => new Runtime(body, dispatches, verify, smallExact, following, services)
        };
    }

    private sealed partial class Runtime : IFilterExecution, IDenseFamilyBatchGrouping
    {
        public FilterBodyDescription Body { get; }
        public bool ExecutionFaulted => _faulted || (_references?.Any(f => f.ExecutionFaulted) ?? false);
        public (string Device, double SetupMs) ResourceInfo => (_gpu?.Device ?? "", (_gpu?.SetupMs ?? 0) + (_pairGpu?.SetupMs ?? 0));
        private readonly FilterBodyDescription[] _families;
        private readonly IFilterExecution[]? _references;
        private readonly bool _verify;
        private readonly SmallCandidateExactPolicy? _smallCandidateExact;
        private readonly string[] FollowingCoverage;
        private Gpu? _gpu;
        private bool _faulted, _disposed;
        private int _batches;
        private long _inputs, _outputs;
        private double _ms;
        private string Order => string.Concat(Body.PhysicalBodies.Select(f => f.FamilyId[0]));
        internal Runtime(FilterBodyDescription body, FilterBodyDescription[] families, bool verify,
            bool smallExact, string[] followingCoverage, FilterRuntimeServices services)
        {
            Body = body; _families = families; _verify = verify; FollowingCoverage = followingCoverage;
            _smallCandidateExact = smallExact ? SmallCandidateExactPolicy.ForPrivateChain(services.SmallCandidateExact, families, followingCoverage) : null;
            if (verify) _references = body.PhysicalBodies.Select(f =>
                (f.CreateExecution ?? throw new InvalidOperationException("AutomaticPrivateSerial.ReferenceFactoryMissing"))(f, services)).ToArray();
        }
        public async ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices services, FamilyCandidateSet input, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_faulted || !input.IsDense) throw new InvalidOperationException("AutomaticPrivateSerial.InvocationInvariant");
            try {
                var run = await services.ExecuteGpuAsync(rd => {
                    int capacity = PrivateOrdinalBuffer.Capacity;
                    if (input.Count > capacity && input.Count <= Body.WindowCapacity)
                        capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)input.Count);
                    // A partial last batch fits the live buffers. Rebuilding the chain
                    // here can compile a second shader set for only a few ordinals.
                    // Still release the larger workspace when entering play.
                    if (_gpu is not null && (_gpu.RootCapacity < capacity ||
                        services.PlayingBudget && _gpu.RootCapacity > capacity))
                    {
                        _gpu.Dispose();
                        _gpu = null;
                    }
                    _gpu ??= new Gpu(rd, _families, services.Costs, rootCapacity: capacity);
                    try { return _gpu.Execute(input, Order, _verify, _smallCandidateExact, FollowingCoverage, token); }
                    catch (GpuRootWindowBindingRefused failure)
                    {
                        var rejected = _gpu;
                        _gpu = null;
                        FamilyGpuComputeUtility.CleanupAfterFailure(failure, rejected.Dispose, "LargeWindow.RejectedBinding");
                        throw;
                    }
                }, token).ConfigureAwait(false);
                Volatile.Write(ref _lastDensePrefixCount, _gpu!.LastDensePrefixCount);
                if (_verify) {
                    var expected = input;
                    int nextReference = 0;
                    for (int i = 0; i < _families.Length; i++) {
                        // Ordinary reference bodies can themselves own multiple obligations.
                        // Advance exactly the adjacent logical bodies covered by this dispatch.
                        while (nextReference < _references!.Length &&
                            Body.PhysicalBodies[nextReference].Coverage.All(_families[i].Coverage.Contains))
                            expected = await _references![nextReference++].FilterAsync(services, expected, token).ConfigureAwait(false);
                        var stageOutput = expected.EnumerateLogicalOrdinals();
                        if (_families[i].PrecheckedDraws is { } prefix)
                        {
                            // Only the intermediate comparison uses this gate.
                            // Keep expected untouched for the independent full T.
                            ulong start = expected.Batch.BatchBase;
                            stageOutput = stageOutput.Where(ordinal =>
                            {
                                token.ThrowIfCancellationRequested();
                                return prefix.MayMatch(new CpuDenseSeedRoots(checked(start + ordinal)).Hash());
                            });
                        }
                        if (!stageOutput.SequenceEqual(run.Snapshots[i].EnumerateLogicalOrdinals()))
                            throw new InvalidDataException("AutomaticPrivateSerial.FullPopulationMismatch:" + _families[i].FamilyId);
                    }
                    if (nextReference != _references!.Length)
                        throw new InvalidDataException("AutomaticPrivateSerial.UnverifiedLogicalTail:" + _references[nextReference].Body.FamilyId);
                }
                _batches++; _inputs += input.Count; _outputs += run.Output.Count; _ms += run.Ms;
                // The transport wrapper has no single-stage calibration scope;
                // real child measurements are published separately by Gpu.Execute.
                services.Costs.ObserveCompletedGroup(Body, !input.IsDense, input.Count, run.Output.Count,
                    1, run.Ms, includeLive: _batches > 1);
                return run.Output;
            }
            catch (GpuRootWindowBindingRefused) { throw; }
            catch (OperationCanceledException) { throw; }
            catch { _faulted = true; throw; }
        }
        public async ValueTask DisposeAsync(FilterRuntimeServices services)
        {
            if (_disposed) return;
            _disposed = true;
            var failures = new List<Exception>();
            if (_gpu is not null || _pairGpu is not null)
                try { await services.ExecuteGpuAsync(_ => { PrivateOrdinalBuffer.DisposeAll(_pairGpu, _gpu); return true; }, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception error) { failures.Add(error); }
            foreach (var reference in _references ?? [])
                try { await reference.DisposeAsync(services).ConfigureAwait(false); }
                catch (Exception error) { failures.Add(error); }
            RuntimeLog.TryBackgroundInfo($"automaticPrivateSerialSummary=true;order={Order};followingCoverage={string.Join(',', FollowingCoverage)};batches={_batches};input={_inputs};output={_outputs};canonicalMs={_ms};faulted={_faulted};cleanupFaults={failures.Count};verification={_verify};recovery=None;" +
                (_smallCandidateExact?.GetSummary() ?? "smallCandidateExactEnabled=false") + $";densePairGroups={_prefixGroups};densePairDefaultPreference={FamilyDenseBatchGroupingPolicy.DefaultPreference};lastDensePrefixCount={Volatile.Read(ref _lastDensePrefixCount)}");
            if (failures.Count > 0) throw new AggregateException("AutomaticPrivateSerial.CleanupFailed", failures);
        }
    private sealed partial class Gpu : IDisposable
    {
        private readonly RenderingDevice _rd;
        private readonly int _rootCapacity;
        internal int RootCapacity => _rootCapacity;
        private readonly GpuRootStorageBudget? _storageBudget;
        private readonly PrivateOrdinalBuffer?[] _buffers;
        private readonly FamilyPrivateGpuExecution?[] _executors;
        private readonly FilterBodyDescription[] _families;
        private readonly IPrivateGpuScratchLease? _denseScratchDonor;
        private readonly FilterCostObserver _observer;
        internal int LastDensePrefixCount { get; private set; } = -1;
        private bool _disposed;
        internal string Device { get; }
        internal double SetupMs { get; private set; }
        internal Gpu(RenderingDevice rd, FilterBodyDescription[] families, FilterCostObserver observer, IPrivateGpuScratchLease? denseScratchDonor = null, int rootCapacity = PrivateOrdinalBuffer.Capacity)
        {
            _denseScratchDonor = denseScratchDonor;
            _rd = rd;
            _families = families; _observer = observer;
            _rootCapacity = rootCapacity;
            if (rootCapacity > PrivateOrdinalBuffer.Capacity)
            {
                if (rootCapacity > GpuRootWindow.MaximumFor(families) || denseScratchDonor is not null)
                    throw new ArgumentOutOfRangeException(nameof(rootCapacity));
                _storageBudget = new(rootCapacity);
            }
            _buffers = new PrivateOrdinalBuffer?[Math.Min(2, families.Length - 1)];
            _executors = new FamilyPrivateGpuExecution?[families.Length];
            Device = rd.GetDeviceName();
        }
        internal (FamilyCandidateSet Output, double Ms, FamilyCandidateSet[] Snapshots) Execute(
            FamilyCandidateSet input, string order, bool verify, SmallCandidateExactPolicy? smallCandidateExact,
            IReadOnlyList<string> followingCoverage, CancellationToken token, FamilyPrivateGpuOutcome? preparedPrefix = null)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (input.Batch.BatchCandidateCount > _rootCapacity)
                throw new InvalidDataException("AutomaticPrivateSerial.InputOutsideCapacity");
            using var budgetScope = _storageBudget?.Enter();
            int count = input.Count;
            var snapshots = verify ? new FamilyCandidateSet[_executors.Length] : [];
            FamilyCandidateSet? final = input, smallOutput = null;
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < _executors.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                int before = count;
                if (smallCandidateExact?.ShouldFilterOnCpu(i, count, smallOutput is not null) == true)
                {
                    final = smallOutput ?? _buffers[(i - 1) % 2]!.ReadAbi1ForCpuTail(input.Batch, count);
                    token.ThrowIfCancellationRequested();
                    smallCandidateExact.ObserveCpuTail(i, count);
                    break;
                }
                if (count == 0 || smallCandidateExact is not null && SmallCandidateExactPolicy.ShouldHandoff(count))
                {
                    final = count == 0 ? FamilyCandidateSet.FromSortedAbi1(input.Batch, []) :
                        i == 0 ? FamilyCandidateSet.FromSortedAbi1(input.Batch, input.EnumerateLogicalOrdinals().ToArray()) :
                        smallOutput ?? _buffers[(i - 1) % 2]!.ReadAbi1ForExact(input.Batch, count);
                    token.ThrowIfCancellationRequested();
                    smallCandidateExact?.Observe(i == 0 ? "Dense" :
                        string.Join(',', _families.Take(i).SelectMany(family => family.Coverage)),
                        [.._families.Skip(i).SelectMany(family => family.Coverage), ..followingCoverage], count);
                    if (verify) Array.Fill(snapshots, final, i, snapshots.Length - i);
                    break;
                }
                timer.Stop();
                FamilyPrivateGpuExecution executor;
                try { executor = EnsureExecutor(i, count); }
                catch (Exception error) when (_storageBudget is not null && GpuRootWindow.IsStorageRefusal(error))
                {
                    throw new GpuRootWindowBindingRefused(_families[i].FamilyId, error);
                }
                timer.Start();
                var result = i == 0 && preparedPrefix is { } prefix
                    ? executor.CompletePrepared(input.Batch, count, prefix) : executor.Execute(input.Batch, count, token);
                if (i != 0 || preparedPrefix is null)
                    _observer.ObserveGpuCompleted(_families[i], new(i != 0, i != _executors.Length - 1, before, i != 0), before, result.Count, result.DispatchSyncMs, result.CanonicalMs, result.ReportedReadbackMs, result.ReadbackBytes, verify);
                count = result.Count; final = result.PublicOutput; smallOutput = result.SmallOutput;
                if (i == 0) LastDensePrefixCount = result.Count;
                if (Bootstrap.RuntimeLog.DetailEnabled) Bootstrap.RuntimeLog.TryBackgroundDetail($"automaticPrivateSerialStage=true;order={order};stage={_families[i].FamilyId.Split('.')[0]};input={before};output={count};dispatches={result.Dispatches};dispatchSyncMs={result.DispatchSyncMs};reportedReadbackMs={result.ReportedReadbackMs};readbackBytes={result.ReadbackBytes};canonicalMs={result.CanonicalMs};boundary={(i == _executors.Length - 1 ? "CanonicalAbi1Ready" : "PrivateOrdinalCountReady")};smallOutputAbi1Ready={result.SmallOutput is not null};intermediatePayloadBytes=0;verification={verify}");
                if (verify)
                {
                    timer.Stop();
                    snapshots[i] = final ?? _buffers[i % 2]!.ReadForVerification(input.Batch, count);
                    if (smallOutput is not null && !smallOutput.EnumerateLogicalOrdinals()
                        .SequenceEqual(snapshots[i].EnumerateLogicalOrdinals()))
                        throw new InvalidDataException("AutomaticPrivateSerial.SmallOutputMismatch:" + _families[i].FamilyId);
                    timer.Start();
                }
            }
            timer.Stop();
            if (final is null) throw new InvalidDataException("AutomaticPrivateSerial.TerminalAbi1Missing");
            return (final, timer.Elapsed.TotalMilliseconds, snapshots);
        }

        internal FamilyPrivateGpuExecution EnsureExecutor(int index, int inputCount = PrivateOrdinalBuffer.Capacity)
        {
            // The first producer of buffer 1 sees at least as many candidates
            // as every later producer in this batch. Grow before this first write.
            if (index == 1 && _families.Length >= 3 && (_storageBudget is not null ||
                _families.Length <= 4 && _families[index].FamilyId == TransformationAggregateFamily.Id))
                EnsureSecondBuffer(inputCount);
            if (_executors[index] is { } existing) return existing;
            long started = Stopwatch.GetTimestamp();
            try
            {
                PrivateOrdinalBuffer? incoming = index == 0 ? null : (_buffers[(index - 1) % 2]
                    ?? throw new InvalidDataException("AutomaticPrivateSerial.InputBufferMissing"));
                PrivateOrdinalBuffer? outgoing = index == _families.Length - 1 ? null :
                    (_buffers[index % 2] ??= AllocatePort(index));
                var executor = index == 0 && _denseScratchDonor is not null
                    ? (_families[index].BindPrivateShared ?? throw new InvalidOperationException("AutomaticPrivateSerial.SharedScratchBindingUnavailable"))(_rd, incoming, outgoing, _denseScratchDonor)
                    : _families[index].BindPrivate!(_rd, incoming, outgoing);
                _executors[index] = executor;
                RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=PrivateFamilyBound;family={_families[index].FamilyId};ownerThreadId={System.Environment.CurrentManagedThreadId};elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4}");
                return executor;
            }
            finally { SetupMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds; }
        }
        private PrivateOrdinalBuffer AllocatePort(int index)
        {
            // All subsequent producers using the same slot filter subsets of
            // the first output. Their ordinals still address the original root batch.
            int capacity = index == 0
                ? _families[0].DensePrivateWordsAtBaseWindow * Math.Max(1, _rootCapacity / PrivateOrdinalBuffer.Capacity)
                : _rootCapacity;
            if (capacity < _rootCapacity)
                RuntimeLog.TryBackgroundInfo($"privateOrdinalAllocation=true;producer={_families[0].FamilyId};roots={_rootCapacity};capacity={capacity}");
            return new(_rd, Math.Min(capacity, _rootCapacity));
        }
        private void EnsureSecondBuffer(int inputCount)
        {
            var previous = _buffers[1];
            if (previous is not null && inputCount <= previous.ElementCapacity) return;
            if (inputCount <= 0 || inputCount > _rootCapacity)
                throw new InvalidDataException("AutomaticPrivateSerial.SecondBufferInputOutsideCapacity");
            long started = Stopwatch.GetTimestamp();
            int capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)inputCount);
            if (previous is not null)
            {
                // Release all downstream bindings that might borrow this ping-pong slot.
                PrivateOrdinalBuffer.DisposeAll([.._executors.Skip(1).Reverse(), previous]);
                Array.Clear(_executors, 1, _executors.Length - 1);
                _buffers[1] = null;
            }
            _buffers[1] = new PrivateOrdinalBuffer(_rd, capacity);
            SetupMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            RuntimeLog.TryBackgroundInfo($"privateOrdinalAllocation=true;producer={_families[1].FamilyId};input={inputCount};capacity={capacity};previousCapacity={previous?.ElementCapacity ?? 0}");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            PrivateOrdinalBuffer.DisposeAll(_executors.AsEnumerable().Reverse().Cast<IDisposable?>().Concat(_buffers).ToArray());
        }
    }
    }
}
