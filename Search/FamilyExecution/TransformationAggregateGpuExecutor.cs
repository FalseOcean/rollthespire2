using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Godot;
namespace RolltheSpire2.Search.FamilyExecution;

internal readonly record struct TransformationAggregateGpuMetrics(int Input, int Output, int Dispatches, long ReadbackBytes,
    double ReadbackMs, double SortMs, double CanonicalMs, double DispatchSyncMs = 0)
{
    internal int SubmissionGroups { get; init; }
    internal FamilyCandidateSet? SmallOutput { get; init; }
}
internal sealed class TransformationAggregateGpuExecutor : IDisposable
{
    private readonly RenderingDevice _rd;
    private readonly List<Rid> _owned = [];
    private readonly Rid[] _batch, _input, _header, _output, _uniforms;
    private readonly Rid _pipeline;
    private readonly Rid _prefixHashTable;
    private readonly int _groupingK;
    private readonly int _owner = System.Environment.CurrentManagedThreadId;
    private bool _disposed;
    private readonly bool _privateInput, _privateOutput;
    private readonly bool _ancientFixedPool;
    private readonly bool _denseTiles;
    private readonly int _seedsPerInvocation;
    private readonly int _outputCapacity;
    private readonly bool _largeWindow;
    private readonly int _prefixCapacity;
    private readonly bool _tracePrivate = EwPhysicalExperiment.Mode.Length != 0 || PrivateOrdinalSelection.IsRequested || NwaePhysicalExperiment.Mode.Length != 0;
    internal int Capacity { get; }
    internal GpuNumericalVariant NumericalVariant { get; }
    internal string Device { get; }
    internal double SetupMs { get; }
    internal long WorkspaceBytes { get; }
    internal TransformationAggregateGpuExecutor(RenderingDevice rd, TransformationAggregateGpuPlan plan,
        PrivateOrdinalBuffer? privateInput = null, PrivateOrdinalBuffer? privateOutput = null, FamilyFirstDraw? following = null)
    {
        if (plan.NumericalVariant == GpuNumericalVariant.IntegerRne && (privateInput is not null || privateOutput is not null))
            throw new InvalidOperationException("T.IntegerRne.PublicTransportOnly");
        _privateInput = privateInput is not null; _privateOutput = privateOutput is not null;
        _ancientFixedPool = plan.AncientFixedPool;
        _denseTiles = plan.UsesDenseTiles && !_privateInput;

        if (_privateInput && ReferenceEquals(privateInput, privateOutput)) throw new ArgumentException("T.PrivateBuffersAlias");
        int portCapacity = Math.Max(privateInput?.ElementCapacity ?? 0, privateOutput?.ElementCapacity ?? 0);
        if (privateInput is null && privateOutput is null) portCapacity = GpuRootStorageBudget.Current?.RootCapacity ?? 0;
        _largeWindow = portCapacity > PrivateOrdinalBuffer.Capacity ||
            _privateOutput && portCapacity > plan.Capacity;
        _prefixCapacity = _largeWindow ? GpuRootWindow.Maximum : NeowPrefixHashCache.MaxCandidateCount;
        _rd = rd;
        Capacity = _largeWindow ? (privateInput is not null && privateOutput is null ? Math.Min(portCapacity, 1 << 23) : portCapacity) : plan.Capacity;
        _outputCapacity = privateOutput?.ElementCapacity ?? Capacity; NumericalVariant = plan.NumericalVariant; _seedsPerInvocation=plan.SeedsPerInvocation; var watch = Stopwatch.StartNew();
        // The full-target 16m window already uses 128 MiB for public ordinals.
        // Keep it single; normal windows add at most one 8 MiB ordinal pair.
        _groupingK = _privateOutput ? 4 : Capacity <= TransformationAggregateGpuPlan.WindowCapacity ? 2 : 1;
        int inputBytes = _privateOutput && !_privateInput ? sizeof(uint) :
            _largeWindow && !_privateInput ? 65536 * sizeof(uint) : Capacity * sizeof(uint);
        _batch=new Rid[_groupingK]; _input=new Rid[_groupingK]; _header=new Rid[_groupingK];
        _output=new Rid[_groupingK]; _uniforms=new Rid[_groupingK];
        Rid Add(Rid r) { _owned.Add(r); return r; }
        Rid Data(uint[] data) => Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytesNonEmpty(data)));
        try
        {
            var buffers = new Rid[plan.PrefixReuse ? 7 : 6];
            for (int i = 0; i < plan.Buffers.Length; i++)
                buffers[i + 1] = Data(i == 0 && following is not null
                    ? following.AppendTo(plan.Buffers[0]) : plan.Buffers[i]);
            if (plan.PrefixReuse)
                buffers[6] = _prefixHashTable = plan.UsesDenseTiles ? Data(NeowPrefixHashCache.SuffixProducts.Words) :
                    Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, NeowPrefixHashCache.TableWordsFor(_prefixCapacity) * 4));
            string source = plan.ShaderSource(compactOnly: _privateInput);
            if (following is not null)
            {
                if (!_privateInput || plan.RequiredDrawPrefix is null)
                    throw new InvalidOperationException("T.EventFirstDrawNeedsCompactPrefix");
                string helper = "#define RT2_DRAW_WORD(i) plan.v[i]\n" +
                    FamilyGpuComputeUtility.LoadEmbeddedShader("FamilyFirstDraw.glsl") + "\n#undef RT2_DRAW_WORD\n";
                source = GpuIntegerNumerics.ReplaceUnique(source, "void main() {", helper + "\nvoid main() {", "TE");
                source = GpuIntegerNumerics.ReplaceUnique(source, "may_supply_prefix(root) && matches(root)",
                    FormattableString.Invariant($"may_supply_prefix(root) && family_first_draw(root, {plan.Buffers[0].Length}u) && matches(root)"), "TE");
            }
            if (_largeWindow)
                source = GpuRootWindow.Shader2D(source);
            if (_privateInput)
            {
                const string address = "input_ids.v[i]";
                if (source.IndexOf(address, StringComparison.Ordinal) < 0 ||
                    source.IndexOf(address, StringComparison.Ordinal) != source.LastIndexOf(address, StringComparison.Ordinal))
                    throw new InvalidOperationException("T.PrivateInputShaderSeam");
                source = source.Replace(address, "input_ids.v[batch.v[6]+i]", StringComparison.Ordinal);
            }
            Rid shader = Add(FamilyGpuComputeUtility.CompileShader(rd, source, "TransformationAggregateFamily"));
            _pipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, shader, "T.TransformationAggregate"));
            if (!rd.ComputePipelineIsValid(_pipeline)) throw new InvalidOperationException("T.TransformationAggregate.PipelineInvalid");
            for(int slot=0;slot<_groupingK;slot++)
            {
                buffers[0]=_batch[slot]=Data(new uint[8]);
                buffers[3]=_input[slot]=privateInput?.Buffer ?? (_privateOutput && slot>0 ? _input[0] : Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, inputBytes)));
                buffers[4]=_header[slot]=_privateOutput && slot>0 ? _header[0] : Data(_privateOutput ? new uint[8 + SmallCandidateExactPolicy.MaximumCpuTail] : Header());
                buffers[5]=_output[slot]=privateOutput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, Capacity*4));
                _uniforms[slot]=Add(FamilyGpuComputeUtility.CreateUniformSet(rd, shader, buffers, "T.TransformationAggregate"));
            }
            WorkspaceBytes = _groupingK*32L + (_privateOutput ? 32L + 4L * SmallCandidateExactPolicy.MaximumCpuTail : _groupingK*32L) +
                (privateInput is not null ? 0 : (long)inputBytes*(_privateOutput ? 1 : _groupingK)) +
                (privateOutput is not null ? 0 : Capacity*4L*_groupingK) + plan.Buffers.Sum(b => Math.Max(4, b.Length*4L)) +
                (plan.UsesDenseTiles ? NeowPrefixHashCache.SuffixProducts.Words.Length * 4L : plan.PrefixReuse ? NeowPrefixHashCache.TableWordsFor(_prefixCapacity) * 4L : 0);
            Device = rd.GetDeviceName(); SetupMs = watch.Elapsed.TotalMilliseconds;
        }
        catch (Exception failure)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(failure, () => FamilyGpuComputeUtility.FreeAll(rd, _owned), "T.TransformationAggregate");
            throw;
        }
    }
    private static uint[] Header() => [0x5452414Eu, 1, 0, 0, 0, 0x5452414Eu, 0, 0];
    private void Check() { if (_owner != System.Environment.CurrentManagedThreadId) throw new InvalidOperationException("T.TransformationAggregate.OwnerMismatch"); ObjectDisposedException.ThrowIf(_disposed, this); }
    internal FamilyCandidateSet Execute(FamilyCandidateSet input, CancellationToken token, out TransformationAggregateGpuMetrics metrics)
    {
        if (_privateInput || _privateOutput) throw new InvalidOperationException("T.PrivateEntryRequired");
        return ExecuteCore(input, input.Count, token, out metrics)!;
    }
    internal FamilyCandidateSet ExecutePrivate(SearchBatch batch, int count, CancellationToken token, out TransformationAggregateGpuMetrics metrics)
    {
        if (!_privateInput || _privateOutput || count < 0 || count > batch.BatchCandidateCount || batch.BatchCandidateCount > GpuRootWindow.Maximum)
            throw new InvalidDataException("T.PrivateTerminalBounds");
        return ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics)!;
    }
    internal int ExecutePrivateStage(SearchBatch batch, int count, CancellationToken token, out TransformationAggregateGpuMetrics metrics)
    {
        if (!_privateOutput || (!_privateInput && count != batch.BatchCandidateCount) || count < 0 || count > batch.BatchCandidateCount || batch.BatchCandidateCount > GpuRootWindow.Maximum)
            throw new InvalidDataException("T.PrivateStageBounds");
        ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics);
        return metrics.Output;
    }
    private FamilyCandidateSet? ExecuteCore(FamilyCandidateSet input, int inputCount, CancellationToken token, out TransformationAggregateGpuMetrics metrics)
    {
        Check(); token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew(); var survivors = new List<ulong>(); int dispatches = 0, groups = 0; long bytes = 0; double read = 0;
        // One table owns the complete logical batch, including every slot's
        // batch.v[6] offset. It is immutable until all these submissions drain.
        // The fixed-pool body indexes this table by the actual batch-local ordinal,
        // including sparse and resident inputs. Oversized batches use the full codec.
        bool ancientPrefix = _ancientFixedPool && input.Batch.BatchCandidateCount <= _prefixCapacity;
        bool usesPrefix = _ancientFixedPool ? ancientPrefix : input.IsDense && !_privateInput;
        if (_prefixHashTable.IsValid && usesPrefix && inputCount > 0)
            FamilyGpuComputeUtility.Update(_rd, _prefixHashTable,
                NeowPrefixHashCache.BuildTable(input.Batch.BatchBase, input.Batch.BatchCandidateCount, _prefixCapacity), "T.PrefixHash");
        double submitSync = 0, widen = 0;
        int privateCount = 0;
        int prefix = _privateOutput ? Math.Min(Math.Min(inputCount, _outputCapacity), SmallCandidateExactPolicy.MaximumCpuTail) : 0;
        FamilyCandidateSet? smallOutput = null;
        if (_privateOutput) FamilyGpuComputeUtility.Update(_rd, _header[0], Header(), "T.PrivateHeader");
        for (int offset = 0; offset < inputCount;)
        {
            token.ThrowIfCancellationRequested();
            int slots=Math.Min(_groupingK,(inputCount-offset-1)/Capacity+1);
            for(int slot=0;slot<slots;slot++)
            {
                token.ThrowIfCancellationRequested();
                int windowOffset=offset+slot*Capacity,count=Math.Min(Capacity,inputCount-windowOffset);
                FamilyGpuComputeUtility.Update(_rd, _batch[slot], [(uint)input.Batch.BatchBase,(uint)(input.Batch.BatchBase>>32),
                    (uint)input.Batch.BatchCandidateCount,(uint)count,input.IsDense && !_privateInput?0u:1u,
                    (uint)_outputCapacity,(uint)windowOffset,ancientPrefix ? 1u : 0u], "T.TransformationAggregate.Batch");
                if (!_privateOutput) FamilyGpuComputeUtility.Update(_rd, _header[slot], Header(), "T.TransformationAggregate.Header");
                if(!input.IsDense && !_privateInput)
                    FamilyGpuComputeUtility.UpdateBytes(_rd,_input[slot],FamilyGpuComputeUtility.PackAbi1UInt32(input,windowOffset,count),"T.TransformationAggregate.Input");
            }
            token.ThrowIfCancellationRequested();
            int processed=offset+Math.Min(inputCount-offset,slots*Capacity);
            int headerCount=_privateOutput ? processed==inputCount ? 1 : 0 : slots;
            var pendingHeaders=new FamilyGpuReadback.Pending[headerCount];
            var headerData=new byte[headerCount][];
            double dispatchStart = watch.Elapsed.TotalMilliseconds;
            Exception? recordingFailure=null;
            long list = _rd.ComputeListBegin();
            try
            {
                _rd.ComputeListBindComputePipeline(list, _pipeline);
                for(int slot=0;slot<slots;slot++)
                {
                    // Finish this bounded group before observing cancellation so
                    // queued work cannot outlive reused/freed buffers (<=4 windows).
                    if(slot>0)_rd.ComputeListAddBarrier(list);
                    _rd.ComputeListBindUniformSet(list, _uniforms[slot], 0);
                    int count=Math.Min(Capacity,inputCount-offset-slot*Capacity),groupRoots=64*_seedsPerInvocation;
                    uint grid = (uint)((count + groupRoots - 1) / groupRoots);
                    if (_denseTiles && ancientPrefix && input.IsDense)
                    {
                        ulong first = input.Batch.BatchBase + (ulong)(offset + slot * Capacity);
                        grid = GpuSeedOrdinalPrefix.TileGroups(first, count);
                    }
                    if (_largeWindow) GpuRootWindow.Dispatch(_rd, list, grid);
                    else _rd.ComputeListDispatch(list, grid, 1, 1);
                    dispatches++;
                }
            }
            catch(Exception failure) { recordingFailure=failure; }
            try { _rd.ComputeListEnd(); }
            catch(Exception failure) { recordingFailure=recordingFailure is null ? failure : new AggregateException(recordingFailure,failure); }
            if(recordingFailure is not null)
            {
                FamilyGpuComputeUtility.CleanupAfterFailure(recordingFailure,
                    ()=>FamilyGpuComputeUtility.SubmitAndSync(_rd,"T.TransformationAggregate"),"T.RecordAndDrain");
                ExceptionDispatchInfo.Capture(recordingFailure).Throw();
            }
            for(int slot=0;slot<headerCount;slot++)
                pendingHeaders[slot] = FamilyGpuReadback.QueueWithPrefix(_rd, _header[slot], 32, _output[slot], prefix, "T.Header");
            FamilyGpuComputeUtility.SubmitAndSync(_rd, "T.TransformationAggregate"); groups++;
            for(int slot=0;slot<headerCount;slot++) headerData[slot]=pendingHeaders[slot].GetData();
            submitSync += watch.Elapsed.TotalMilliseconds - dispatchStart;
            token.ThrowIfCancellationRequested();
            // Appends have no CPU dependency; sticky fault and processed counters
            // validate all resident windows together after the final submission.
            if(_privateOutput && processed<inputCount) { offset=processed; continue; }
            double start = watch.Elapsed.TotalMilliseconds;
            for(int slot=0;slot<(_privateOutput?1:slots);slot++)
            {
                ReadOnlySpan<uint> h = FamilyGpuComputeUtility.UInt32Span(headerData[slot]);
                int expected = _privateOutput ? inputCount : Math.Min(Capacity,inputCount-offset-slot*Capacity);
                if (h.Length != 8 + prefix || h[0] != 0x5452414Eu || h[1] != 1 || h[5] != 0x5452414Eu || h[3] != 0 || h[4] != expected || h[2] > expected)
                    throw new InvalidDataException($"T.TransformationAggregate.HeaderFault:batch={input.Batch.BatchBase};offset={offset+slot*Capacity};header={string.Join(',', h.ToArray())}");
                bytes += headerData[slot].Length;
                if (_privateOutput)
                {
                    privateCount = checked((int)h[2]);
                    if (privateCount > 0 && privateCount <= prefix)
                        smallOutput = PrivateOrdinalBuffer.FromGpuOrdinals(input.Batch, h.Slice(8, privateCount));
                    read += watch.Elapsed.TotalMilliseconds - start;
                    break;
                }
                uint n = h[2]; bytes += n * 4L;
                ReadOnlySpan<uint> output = n == 0 ? [] : FamilyGpuComputeUtility.UInt32Span(_rd.BufferGetData(_output[slot], 0, n * 4));
                if (output.Length != n) throw new InvalidDataException("T.TransformationAggregate.PayloadMismatch");
                read += watch.Elapsed.TotalMilliseconds - start;
                double widenStart = watch.Elapsed.TotalMilliseconds;
                foreach (uint ordinal in output) survivors.Add(ordinal);
                widen += watch.Elapsed.TotalMilliseconds - widenStart;
                start=watch.Elapsed.TotalMilliseconds;
            }
            offset=processed;
        }
        if (_privateOutput)
        {
            token.ThrowIfCancellationRequested();
            metrics = new(inputCount, privateCount, dispatches, bytes, read, 0, watch.Elapsed.TotalMilliseconds, submitSync) { SubmissionGroups=groups, SmallOutput=smallOutput };
            return null;
        }
        token.ThrowIfCancellationRequested(); double sortStart = watch.Elapsed.TotalMilliseconds;
        survivors.Sort(); double sort = watch.Elapsed.TotalMilliseconds - sortStart;
        double validationStart = watch.Elapsed.TotalMilliseconds;
        var result = FamilyCandidateSet.FromSortedAbi1(input.Batch, survivors.ToArray());
        if (!input.IsDense)
        {
            var source = input.ExportAbi1().Span; int i = 0;
            foreach (ulong ordinal in survivors)
            {
                while (i < source.Length && source[i] < ordinal) i++;
                if (i == source.Length || source[i] != ordinal) throw new InvalidDataException("T.TransformationAggregate.OutputNotInputSubset");
            }
        }
        token.ThrowIfCancellationRequested();
        double validation = watch.Elapsed.TotalMilliseconds - validationStart;
        metrics = new(inputCount, result.Count, dispatches, bytes, read, sort, watch.Elapsed.TotalMilliseconds, submitSync) { SubmissionGroups=groups };
        if (_tracePrivate)
            RolltheSpire2.Bootstrap.RuntimeLog.TryBackgroundDetail($"transformationStageTiming=true;stage=T;input={input.Count};output={result.Count};dispatches={dispatches};groups={groups};dispatchSyncMs={submitSync};readbackBytes={bytes};readbackMs={read};widenMs={widen};sortMs={sort};validationMs={validation};prepareOtherMs={metrics.CanonicalMs-submitSync-read-widen-sort-validation};canonicalMs={metrics.CanonicalMs}");
        return result;
    }
    public void Dispose() { if (_disposed) return; Check(); _disposed = true; FamilyGpuComputeUtility.FreeAll(_rd, _owned); }
}
