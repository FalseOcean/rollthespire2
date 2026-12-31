using System.Diagnostics;
using System.Numerics;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

// Selected CPU resource/state owner. Domain preparation and frozen quotes live
// in Body; the original partitioned/packed/four-lane loops below remain local.
internal sealed class CpuFilterExecution : IFilterExecution
{
    internal const int Capacity = 8192;
    public FilterBodyDescription Body { get; }
    public bool ExecutionFaulted => _disabled;
    private readonly IRuntimeProfile _profile;
    private readonly Func<ulong, bool> _matches;
    private readonly CpuFirstDrawMask? _fourWayPreGate;
    private readonly bool _completeDraw;
    private readonly string _id;
    private readonly int _workers, _windowCapacity, _minimumPartitionInputs;
    private readonly bool _numericalRoots;
    private readonly Action? _disposeDiagnostics;
    private bool _disabled;
    private long _fourWayInputs, _fourWayRejected, _fourWayScalarInputs;
    internal long FourWayInputs => Interlocked.Read(ref _fourWayInputs);
    internal long FourWayRejected => Interlocked.Read(ref _fourWayRejected);
    internal long FourWayScalarInputs => Interlocked.Read(ref _fourWayScalarInputs);
    internal bool UsesFourWayPreGate => _fourWayPreGate is not null;
    internal double? CalibrationMeanInput { get; set; }
    internal CpuFilterExecution(FilterBodyDescription body, IRuntimeProfile profile, Func<ulong, bool> matches,
        CpuFirstDrawMask? gate = null, Action? disposeDiagnostics = null,
        int minimumPartitionInputs = 1024)
    {
        Body = body; _profile = profile; _matches = matches; _id = body.FamilyId;
        _workers = body.CpuWorkers; _windowCapacity = body.WindowCapacity;
        // A full first-draw body can publish its own mask. An optional
        // necessary gate still runs the original matcher on each survivor.
        _completeDraw = gate is null && body.FirstDraw is not null;
        _fourWayPreGate = gate ?? CpuFirstDrawMask.TryCompile(body.FirstDraw);
        _disposeDiagnostics=disposeDiagnostics;
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumPartitionInputs, 1);
        _minimumPartitionInputs = minimumPartitionInputs;
        if (_workers is < 1 or > 32 || _windowCapacity is < 1024 or > (1 << 20))
            throw new ArgumentOutOfRangeException(nameof(body));
        _numericalRoots = profile.ProfileId == RuntimeProfileId.Beta111;
    }

    internal static FamilyConditionPerformanceProjection Describe(string id, string revision,
        int workers, int capacity, RuntimeProfileId profileId, bool compact, CpuFirstDrawMask? gate = null)
    {
        bool numerical = profileId == RuntimeProfileId.Beta111;
        string mode = compact ? ".CompactAbi1" : ".Dense";
        return new(id, revision + ".RootMode" + (numerical ? 2 : 0) + ".P" + workers + ".B" + capacity +
            mode + (numerical ? ".PrefixHash.v1" : "") +
            ".CanonicalAbi1Ready" + (gate is null ? "" : CpuFirstDrawMask.Revision),
            "Cpu.NeutralCondition.20260905.v1", 1, "Neutral_NoAcceptedWithinPathCurve;device=CPU", false)
        { ScansDenseRoots = numerical && !compact };
    }

    public ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices services, FamilyCandidateSet input, CancellationToken token) =>
        new(Execute(input, token, services));
    public ValueTask DisposeAsync(FilterRuntimeServices services)
    {
        try { _disposeDiagnostics?.Invoke(); }
        catch(Exception error) { FamilyAuxiliaryEvidence.Report(error,nameof(CpuFilterExecution),"Dispose.Diagnostics",Body.InputIdentity); }
        return ValueTask.CompletedTask;
    }
    private FamilyCandidateSet Execute(FamilyCandidateSet input, CancellationToken token, FilterRuntimeServices context)
    {
        token.ThrowIfCancellationRequested();
        if (_disabled) throw new InvalidOperationException("FamilyCpuInvocationFaulted:" + _id);
        if (input.Count == 0) return input;
        var watch = Stopwatch.StartNew();
        try
        {
            var result = ExecutePartitioned(input, token, _matches, context);
            watch.Stop();
            context.Costs.ObserveCompleted(Body, input, result.Count, watch.Elapsed.TotalMilliseconds,
                passedCoverage: context.CoverageFor(Body), modeledInput: CalibrationMeanInput);
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _disabled = true;
            context.Costs.Invalidate(Body);
            RuntimeLog.TryBackgroundWarning($"familyPhysicalFault=true;family={_id};reason={ex.GetType().Name}:{ex.Message};recovery=None");
            throw;
        }
    }
    private void ScanPairs(SearchCandidateSource source, SearchBatch batch, int first, int end,
        List<ulong> output, Func<ulong, bool> matches, CancellationToken token)
    {
        for (int i = first; i < end; i++)
        {
            token.ThrowIfCancellationRequested();
            ulong ordinal = (ulong)i, global = batch.GlobalCandidate(ordinal);
            if (!source.TryPairedRoot(global, out ulong root)) continue;
            try { if (matches(root)) output.Add(ordinal); }
            catch (Exception error) when (error is not OutOfMemoryException &&
                !(error is OperationCanceledException && token.IsCancellationRequested))
            { throw new FamilyCpuMatchException(_id, batch, ordinal, global, root, error); }
        }
    }

    private FamilyCandidateSet ExecutePartitioned(FamilyCandidateSet input, CancellationToken token,
        Func<ulong, bool> matches, FilterRuntimeServices context, int firstIndex = 0, int? inputLength = null)
    {
        // Preserve the measured CPU window inside a larger GPU root batch.
        // No intermediate CPU chunk is published to the next Family.
        if (inputLength is null && input.Count > _windowCapacity)
        {
            var combined = new List<ulong>();
            for(int start=0;start<input.Count;start+=_windowCapacity)
            {
                var result = ExecutePartitioned(input, token, matches, context, start, Math.Min(_windowCapacity, input.Count - start));
                combined.AddRange(result.ExportAbi1().ToArray());
            }
            token.ThrowIfCancellationRequested();
            return FamilyCandidateSet.FromSortedAbi1(input.Batch,combined.ToArray());
        }
        int length = inputLength ?? input.Count;
        // Pure, batch-local CPU work. All partitions join before publishing ABI1;
        // the existing producer, Exact pipeline and safe cursor remain owners.
        int count = Math.Min(context.PlayingBudget ? 1 : _workers, Math.Max(1, length / _minimumPartitionInputs));
        var populations = new List<ulong>[count];
        void Partition(int part)
        {
            context.EnterCpu(token);
            try
            {
                int first = firstIndex + (int)((long)part * length / count);
                int end = firstIndex + (int)((long)(part + 1) * length / count);
                var output = new List<ulong>(Math.Min(end - first, 256));
                ReadOnlySpan<ulong> ordinals = input.IsDense ? default : input.ExportAbi1().Span;
                var source = input.Batch.CandidateSource;
                bool mapped = source != SearchCandidateSource.Text;
                bool denseRoots = _numericalRoots && input.IsDense;
                if (_numericalRoots)
                {
                    var dense = !mapped ? new CpuSeedRoots(
                        input.Batch.GlobalCandidate(denseRoots ? (ulong)first : ordinals[first])) : default;
                    int i = first;
                    if (denseRoots && mapped && source.ScansPair)
                    {
                        ScanPairs(source, input.Batch, first, end, output, matches, token);
                        populations[part] = output;
                        return;
                    }
                    if (denseRoots && _fourWayPreGate is { } preGate)
                    {
                        Span<ulong> roots = stackalloc ulong[4];
                        long vectorInputs = 0, rejected = 0;
                        for (; i + 3 < end; i += 4)
                        {
                            token.ThrowIfCancellationRequested();
                            if (mapped)
                                for (int lane = 0; lane < 4; lane++)
                                    roots[lane] = source.RootAt(input.Batch.GlobalCandidate((ulong)(i + lane)));
                            else dense.ReadFour(roots, i + 4 < end);
                            int passMask = preGate.PassMask(roots[0], roots[1], roots[2], roots[3]);
                            vectorInputs += 4;
                            rejected += 4 - BitOperations.PopCount((uint)passMask);
                            for (; passMask != 0; passMask &= passMask - 1)
                            {
                                int lane = BitOperations.TrailingZeroCount((uint)passMask);
                                ulong ordinal = (ulong)(i + lane);
                                if (_completeDraw) { output.Add(ordinal); continue; }
                                ulong global = input.Batch.GlobalCandidate(ordinal), root = roots[lane];
                                bool passed;
                                try { passed = matches(root); }
                                catch (Exception error) when (error is not OutOfMemoryException &&
                                    !(error is OperationCanceledException && token.IsCancellationRequested))
                                { throw new FamilyCpuMatchException(_id, input.Batch, ordinal, global, root, error); }
                                if (passed) output.Add(ordinal);
                            }
                        }
                        Interlocked.Add(ref _fourWayInputs, vectorInputs);
                        Interlocked.Add(ref _fourWayRejected, rejected);
                    }
                    if (_fourWayPreGate is not null) Interlocked.Add(ref _fourWayScalarInputs, end - i);
                    for (; i < end; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        ulong ordinal = input.IsDense ? (ulong)i : ordinals[i];
                        ulong global = input.Batch.GlobalCandidate(ordinal);
                        ulong root = mapped ? source.RootAt(global) : denseRoots ? dense.Hash() : dense.HashAt(global);
                        if (!mapped && denseRoots && i + 1 < end) dense.Advance();
                        bool passed;
                        try { passed = matches(root); }
                        catch (Exception error) when (error is not OutOfMemoryException &&
                            !(error is OperationCanceledException && token.IsCancellationRequested))
                        { throw new FamilyCpuMatchException(_id, input.Batch, ordinal, global, root, error); }
                        if (passed) output.Add(ordinal);
                    }
                    populations[part] = output;
                    return;
                }
                for (int i = first; i < end; i++)
                {
                    token.ThrowIfCancellationRequested();
                    ulong ordinal = input.IsDense ? (ulong)i : ordinals[i];
                    ulong global = input.Batch.GlobalCandidate(ordinal);
                    ulong root = input.Batch.Root(_profile, ordinal);
                    bool passed;
                    try { passed = matches(root); }
                    catch (Exception error) when (error is not OutOfMemoryException &&
                        !(error is OperationCanceledException && token.IsCancellationRequested))
                    { throw new FamilyCpuMatchException(_id, input.Batch, ordinal, global, root, error); }
                    if (passed) output.Add(ordinal);
                }
                populations[part] = output;
            }
            finally { context.ExitCpu(); }
        }
        if (count == 1) Partition(0);
        else Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = _workers, CancellationToken = token }, Partition);
        token.ThrowIfCancellationRequested();
        int total = 0;
        foreach (var population in populations) total = checked(total + population.Count);
        var survivors = new ulong[total];
        int offset = 0;
        foreach (var population in populations) { population.CopyTo(survivors, offset); offset += population.Count; }
        return FamilyCandidateSet.FromSortedAbi1(input.Batch, survivors);
    }

}
