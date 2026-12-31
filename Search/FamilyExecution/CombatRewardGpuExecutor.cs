using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Godot;

namespace RolltheSpire2.Search.FamilyExecution;

internal readonly record struct CombatRewardGpuMetrics(int Input, int Output, int Dispatches, long ReadbackBytes,
    double UploadMs, double DispatchSyncMs, double ReadbackMs, double CanonicalMs)
{
    internal int SubmissionGroups { get; init; }
    internal int ObservedConditionalKeeps { get; init; }
    internal uint ObservedConditionalReasons { get; init; }
    internal bool ObservedCountsAvailable { get; init; } = true;
}

// Bounded private dispatch windows, never a change to the root SearchBatch/ABI.
internal sealed class CombatRewardGpuExecutor : IDisposable
{
    internal const int Capacity = 1 << 20;
    private const int HeaderWords = 8;
    private const int PrefixCapacity = 8;
    private readonly uint[] _emptyHeader;
    private readonly int _windowCapacity;
    private readonly RenderingDevice _rd;
    private readonly List<Rid> _owned = new();
    private readonly Rid[] _batch, _header, _input, _output, _uniforms;
    private readonly Rid _pipeline;
    private readonly Rid _prefixHashes;
    private readonly int _groupingK;
    private readonly int _owner = System.Environment.CurrentManagedThreadId;
    private readonly int _routes;
    private readonly bool _denseCarry8;
    private readonly bool _observedHot;
    private readonly PrivateOrdinalBuffer? _privateOutput;
    private readonly bool _privateInput;
    private readonly PrivateOrdinalBuffer? _privateInputBuffer;
    private bool _disposed;
    internal string Device { get; }
    internal double SetupMs { get; }
    internal CombatRewardGpuExecutor(RenderingDevice rd, CombatRewardGpuPlan plan, bool forceGeneric = false, PrivateOrdinalBuffer? privateOutput = null, PrivateOrdinalBuffer? privateInput = null)
    {
        if (plan.NumericalVariant != GpuNumericalVariant.NativeFloat64 &&
            (privateInput is not null || privateOutput is not null))
            throw new InvalidOperationException("C.IntegerRne.PublicTransportOnly");
        _windowCapacity = GpuFilterSubwindow.Capacity(Capacity, privateOutput is not null);
        _rd = rd; _routes = plan.Routes; _privateOutput = privateOutput;
        _denseCarry8 = plan.UsesDenseCarry8 && privateInput is null; _observedHot = plan.UsesObservedOpeningHotLoop;
        _privateInput=privateInput is not null; _privateInputBuffer=privateInput;
        if (_privateInput && ReferenceEquals(privateInput,privateOutput)) throw new ArgumentException("C.PrivateBuffersAlias");
        // Public transport adds at most one 8 MiB input/output pair. Resident
        // transport borrows its ordinal buffers and needs only small meta slots.
        _groupingK = privateOutput is null ? 2 : 4;
        _batch=new Rid[_groupingK]; _header=new Rid[_groupingK]; _input=new Rid[_groupingK];
        _output=new Rid[_groupingK]; _uniforms=new Rid[_groupingK];
        var watch = Stopwatch.StartNew();
        Rid Add(Rid rid) { _owned.Add(rid); return rid; }
        Rid Buffer(uint[] values) => Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytesNonEmpty(values)));
        try
        {
            Rid[] buffers=[default,Buffer(plan.Meta),Buffer(plan.ObservedBonesIds.Length > 0 ? plan.ObservedBonesIds : [0]),Buffer(plan.Pools),Buffer(plan.Ids),Buffer(plan.ObservedOpeningData.Length > 0 ? plan.ObservedOpeningData : [0]),
                Buffer(plan.Predicates),Buffer(plan.Targets),default,default,default];
            string source=plan.ShaderSource(forceGeneric, compactOnly: _privateInput);
            if (_privateInput)
            {
                _prefixHashes = Buffer(NeowPrefixHashCache.SuffixProducts.Words);
                buffers = [..buffers, _prefixHashes];
                string helper = FamilyGpuComputeUtility.LoadEmbeddedShader("CombatRewardCompactRoot.glsl").Replace(
                    "/*__TABLE_OFFSET__*/", NeowPrefixHashCache.SuffixProducts.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
                source = GpuIntegerNumerics.ReplaceUnique(source,"void main(){", helper + "\nvoid main(){","C");
                source = GpuIntegerNumerics.ReplaceUnique(source,
                    "cr_hash_seed12(cr_make_u64(batch_meta.values[0],batch_meta.values[1])+uint64_t(ordinal))", "cr_compact_root(ordinal)", "C");
            }
            const string compactWrite = "output_ordinals.values[output_base+rank]=ordinal;";
            bool prefix = _privateInput && privateOutput is null && source.Contains(compactWrite, StringComparison.Ordinal);
            _emptyHeader = new uint[HeaderWords + (prefix ? PrefixCapacity : 0)];
            _emptyHeader[0] = 0x43464d52;
            _emptyHeader[1] = 1;
            _emptyHeader[5] = 0x43463031;
            if (prefix)
            {
                // This terminal receives compact ordinals. Return its first few results with
                // the validated count so a rare hit does not trigger a separate GPU download.
                string write = FormattableString.Invariant(
                    $"{{ uint slot=output_base+rank; if(slot<{PrefixCapacity}u) header.values[{HeaderWords}u+slot]=ordinal; else output_ordinals.values[slot]=ordinal; }}");
                source = source.Replace(compactWrite, write, StringComparison.Ordinal);
            }
            // A one-row grid is also a valid 2D grid. Reuse the same compact
            // pipeline when adaptive sizing changes only the buffer capacity.
            if (_windowCapacity > Capacity || _privateInput)
                source = GpuRootWindow.Shader2D(source).Replace("#version 450", "#version 450\n#define RT2_C_LARGE_WINDOW", StringComparison.Ordinal);
            if (_privateInput)
            {
                const string read="input_ordinals.values[index]";
                if(!source.Contains(read,StringComparison.Ordinal))throw new InvalidOperationException("C.PrivateInputSeamChanged");
                source=source.Replace(read,"input_ordinals.values[batch_meta.values[6]+index]",StringComparison.Ordinal);
            }
            Rid shader=Add(FamilyGpuComputeUtility.CompileShader(rd,source,"CombatRewardFamily"));
            _pipeline=Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, shader, "C.CombatReward"));
            if(!rd.ComputePipelineIsValid(_pipeline))throw new InvalidOperationException("C.GpuPipelineInvalid");
            for (int slot=0;slot<_groupingK;slot++)
            {
                buffers[0]=_batch[slot]=Buffer(new uint[8]);
                buffers[8]=_header[slot]=privateOutput is not null && slot>0 ? _header[0] : Buffer(_emptyHeader);
                buffers[9]=_output[slot]=privateOutput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, _windowCapacity*4));
                buffers[10]=_input[slot]=privateInput?.Buffer ?? (privateOutput is not null && slot>0
                    ? _input[0] : Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, privateOutput is null ? _windowCapacity*4 : sizeof(uint))));
                _uniforms[slot]=Add(FamilyGpuComputeUtility.CreateUniformSet(rd, shader, buffers, "C.CombatReward"));
            }
            Device=rd.GetDeviceName(); SetupMs=watch.Elapsed.TotalMilliseconds;
        }
        catch (Exception failure)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(failure, () => FamilyGpuComputeUtility.FreeAll(rd, _owned), "C.CombatReward");
            throw;
        }
    }
    private void AssertOwner()
    {
        if(_owner!=System.Environment.CurrentManagedThreadId)throw new InvalidOperationException("C.GpuOwnerMismatch");
        ObjectDisposedException.ThrowIf(_disposed,this);
    }
    internal FamilyCandidateSet Execute(FamilyCandidateSet input,CancellationToken token,out CombatRewardGpuMetrics metrics)
    {
        if (_privateOutput is not null || _privateInput) throw new InvalidOperationException("C.PrivateTransportRequiresPrivateEntry");
        return ExecuteCore(input, token, out metrics, out _)!;
    }
    internal FamilyCandidateSet ExecutePrivateInput(SearchBatch batch,int count,CancellationToken token,out CombatRewardGpuMetrics metrics)
    {
        if(!_privateInput || _privateOutput is not null || count<0 || count>batch.BatchCandidateCount || count>GpuRootWindow.Maximum)throw new InvalidDataException("C.PrivateInputCountInvalid");
        _privateInputBuffer!.CheckPopulation(batch,count);
        return ExecuteCore(FamilyCandidateSet.Dense(batch),token,out metrics,out _,count)!;
    }

    internal int ExecutePrivate(FamilyCandidateSet input,CancellationToken token,out CombatRewardGpuMetrics metrics)
    {
        if (_privateOutput is null || _privateInput || !input.IsDense) throw new InvalidOperationException("C.PrivateDenseOnly");
        _privateOutput.CheckPopulation(input.Batch,input.Count);
        ExecuteCore(input, token, out metrics, out int count);
        return count;
    }
    // Both endpoints borrow distinct buffers; ordinal order is private and arbitrary.
    internal int ExecutePrivateStage(SearchBatch batch,int count,CancellationToken token,out CombatRewardGpuMetrics metrics)
    {
        if(!_privateInput || _privateOutput is null) throw new InvalidOperationException("C.PrivateMiddlePortsRequired");
        _privateInputBuffer!.CheckPopulation(batch,count);
        _privateOutput.CheckPopulation(batch,count);
        ExecuteCore(FamilyCandidateSet.Dense(batch),token,out metrics,out int output,count);
        return output;
    }
    private FamilyCandidateSet? ExecuteCore(FamilyCandidateSet input,CancellationToken token,out CombatRewardGpuMetrics metrics, out int privateCount,int? privateInputCount=null)
    {
        AssertOwner(); token.ThrowIfCancellationRequested();
        privateCount = 0;
        bool resident = _privateOutput is not null;
        int inputCount=privateInputCount??input.Count;
        bool dense=input.IsDense&&!_privateInput;
        if (resident && !input.IsDense) throw new InvalidOperationException("C.PrivateDenseOnly");
        var watch=Stopwatch.StartNew(); var survivors=new List<ulong>();
        double upload=0,sync=0,read=0,widen=0; long bytes=0; int dispatches=0,groups=0;
        int conditionalKeeps=0; uint conditionalReasons=0; bool observedCountsAvailable=true;
        // Keep the ordinary codec for thin tails. Bulk resident ordinals index a
        // table for their original logical batch, before any dispatch subwindows.
        bool cachedPrefix = input.Batch.CandidateSource == SearchCandidateSource.Text && _privateInput && inputCount >= 8192 && input.Batch.BatchBase <= NeowPrefixHashCache.SpaceSize &&
            (ulong)input.Batch.BatchCandidateCount <= NeowPrefixHashCache.SpaceSize - input.Batch.BatchBase;
        if (cachedPrefix)
            FamilyGpuComputeUtility.Update(_rd, _prefixHashes, NeowPrefixHashCache.BuildTable(
                input.Batch.BatchBase, input.Batch.BatchCandidateCount, GpuRootWindow.Maximum), "C.PrefixHash");
        uint inputMode = dense ? 0u : cachedPrefix ? 2u : 1u;
        if (resident) FamilyGpuComputeUtility.Update(_rd,_header[0],_emptyHeader,"C.PrivateHeader");
        for(int offset=0;offset<inputCount;)
        {
            token.ThrowIfCancellationRequested();
            int slots=Math.Min(_groupingK,(inputCount-offset-1)/_windowCapacity+1);
            double start=watch.Elapsed.TotalMilliseconds;
            for(int slot=0;slot<slots;slot++)
            {
                token.ThrowIfCancellationRequested();
                int windowOffset=offset+slot*_windowCapacity,count=Math.Min(_windowCapacity,inputCount-windowOffset);
                FamilyGpuComputeUtility.Update(_rd,_batch[slot],[(uint)input.Batch.BatchBase,(uint)(input.Batch.BatchBase>>32),
                    (uint)input.Batch.BatchCandidateCount,(uint)count,inputMode,(uint)(_privateOutput?.ElementCapacity ?? _windowCapacity),(uint)windowOffset,(uint)_routes],"C.Batch");
                if (!resident) FamilyGpuComputeUtility.Update(_rd,_header[slot],_emptyHeader,"C.Header");
                if(!input.IsDense)
                    FamilyGpuComputeUtility.UpdateBytes(_rd,_input[slot],FamilyGpuComputeUtility.PackAbi1UInt32(input,windowOffset,count),"C.CompactInput");
            }
            upload+=watch.Elapsed.TotalMilliseconds-start;
            token.ThrowIfCancellationRequested();
            int processed=offset+Math.Min(inputCount-offset,slots*_windowCapacity);
            int headerCount=resident ? processed==inputCount ? 1 : 0 : slots;
            var pendingHeaders=new FamilyGpuReadback.Pending[headerCount];
            var headerData=new byte[headerCount][];
            start=watch.Elapsed.TotalMilliseconds;
            Exception? recordingFailure=null;
            long list=_rd.ComputeListBegin();
            try
            {
                _rd.ComputeListBindComputePipeline(list,_pipeline);
                for(int slot=0;slot<slots;slot++)
                {
                    // Cancellation is observed around each bounded group. Once a list
                    // starts, drain it before reusing/disposal; at most four windows.
                    if(slot>0)_rd.ComputeListAddBarrier(list);
                    _rd.ComputeListBindUniformSet(list,_uniforms[slot],0);
                    int count=Math.Min(_windowCapacity,inputCount-offset-slot*_windowCapacity);
                    int candidatesPerGroup=dense&&_denseCarry8?512:64;
                    GpuRootWindow.Dispatch(_rd, list, (uint)((count+candidatesPerGroup-1)/candidatesPerGroup));
                    dispatches++;
                }
            }
            catch(Exception failure) { recordingFailure=failure; }
            try { _rd.ComputeListEnd(); }
            catch(Exception failure) { recordingFailure=recordingFailure is null ? failure : new AggregateException(recordingFailure,failure); }
            if(recordingFailure is not null)
            {
                FamilyGpuComputeUtility.CleanupAfterFailure(recordingFailure,
                    ()=>FamilyGpuComputeUtility.SubmitAndSync(_rd,"C.CombatReward"),"C.RecordAndDrain");
                ExceptionDispatchInfo.Capture(recordingFailure).Throw();
            }
            for(int slot=0;slot<headerCount;slot++)
                pendingHeaders[slot]=FamilyGpuReadback.Queue(_rd,_header[slot],0,(uint)(_emptyHeader.Length*sizeof(uint)),"C.Header");
            FamilyGpuComputeUtility.SubmitAndSync(_rd, "C.CombatReward"); groups++;
            for(int slot=0;slot<headerCount;slot++) headerData[slot]=pendingHeaders[slot].GetData();
            sync+=watch.Elapsed.TotalMilliseconds-start;
            token.ThrowIfCancellationRequested();
            // These windows append independently. Only the final cumulative header
            // is needed; its sticky faults/processed count cover every dispatch.
            if (resident && processed<inputCount) { offset=processed; continue; }
            start=watch.Elapsed.TotalMilliseconds;
            for(int slot=0;slot<(resident?1:slots);slot++)
            {
                ReadOnlySpan<uint> header=FamilyGpuComputeUtility.UInt32Span(headerData[slot]);
                int expected=resident?inputCount:Math.Min(_windowCapacity,inputCount-offset-slot*_windowCapacity);
                if(header.Length!=_emptyHeader.Length||header[0]!=0x43464d52||header[1]!=1||header[5]!=0x43463031||
                    header[3]!=0||header[4]!=expected||header[2]>expected)
                    throw new InvalidDataException($"C.GpuHeaderOrNumericFailure:batch={input.Batch.BatchBase};offset={offset+slot*_windowCapacity};header={string.Join(',',header.ToArray())}");
                bytes+=_emptyHeader.Length*sizeof(uint);
                if (_observedHot)
                {
                    int conditional = checked((int)(header[7] & 0x0fffffffu));
                    uint reasons = header[7] >> 28;
                    if (conditional > header[2] || (reasons & ~7u) != 0 ||
                        (conditional == 0) != (reasons == 0))
                    {
                        // Auxiliary experimental counters cannot acquire
                        // authority over the independently checked result ABI.
                        observedCountsAvailable=false;
                        Bootstrap.RuntimeLog.TryBackgroundInfo($"combatRewardObservedHotObservationUnavailable=true;packed={header[7]};output={header[2]};batch={input.Batch.BatchBase};offset={offset};resultsUnaffected=true");
                    }
                    else { conditionalKeeps+=conditional; conditionalReasons|=reasons; }
                }
                if (resident)
                {
                    privateCount=checked((int)header[2]); read+=watch.Elapsed.TotalMilliseconds-start;
                    metrics=new(inputCount,privateCount,dispatches,bytes,upload,sync,read,watch.Elapsed.TotalMilliseconds) {
                        SubmissionGroups=groups, ObservedConditionalKeeps=conditionalKeeps, ObservedConditionalReasons=conditionalReasons,
                        ObservedCountsAvailable=observedCountsAvailable };
                    ReportObservedHot(metrics);
                    return null;
                }
                int n=checked((int)header[2]);
                int prefixCount=Math.Min(header.Length-HeaderWords,n);
                int remaining=n-prefixCount;
                ReadOnlySpan<uint> tail = remaining == 0 ? [] : FamilyGpuComputeUtility.UInt32Span(
                    _rd.BufferGetData(_output[slot], (uint)(prefixCount*sizeof(uint)), (uint)(remaining*sizeof(uint))));
                if(tail.Length!=remaining)throw new InvalidDataException("C.GpuPayloadCountMismatch");
                bytes+=(long)remaining*sizeof(uint);
                read+=watch.Elapsed.TotalMilliseconds-start;
                start=watch.Elapsed.TotalMilliseconds;
                foreach(uint ordinal in header.Slice(HeaderWords,prefixCount))survivors.Add(ordinal);
                foreach(uint ordinal in tail)survivors.Add(ordinal);
                widen+=watch.Elapsed.TotalMilliseconds-start;
                start=watch.Elapsed.TotalMilliseconds;
            }
            offset=processed;
        }
        if(resident)
        {
            // Zero input queues no dispatch and has no stale header dependency.
            metrics=new(inputCount,0,dispatches,bytes,upload,sync,read,watch.Elapsed.TotalMilliseconds) { SubmissionGroups=groups };
            return null;
        }
        double sortStart=watch.Elapsed.TotalMilliseconds;
        survivors.Sort();
        double sort=watch.Elapsed.TotalMilliseconds-sortStart,validationStart=watch.Elapsed.TotalMilliseconds;
        var result=FamilyCandidateSet.FromSortedAbi1(input.Batch,survivors.ToArray());
        if(!input.IsDense)
        {
            var source=input.ExportAbi1().Span;int index=0;
            foreach(ulong ordinal in survivors)
            {
                while(index<source.Length&&source[index]<ordinal)index++;
                if(index==source.Length||source[index]!=ordinal)throw new InvalidDataException("C.GpuOutputNotInputSubset");
            }
        }
        token.ThrowIfCancellationRequested();
        metrics=new(inputCount,result.Count,dispatches,bytes,upload,sync,read,watch.Elapsed.TotalMilliseconds) {
            SubmissionGroups=groups, ObservedConditionalKeeps=conditionalKeeps, ObservedConditionalReasons=conditionalReasons,
            ObservedCountsAvailable=observedCountsAvailable };
        ReportObservedHot(metrics);
        if (Bootstrap.RuntimeLog.DetailEnabled)
            Bootstrap.RuntimeLog.TryBackgroundDetail($"ncStageTiming=true;stage=C;input={inputCount};output={result.Count};dispatches={dispatches};groups={groups};uploadMs={upload};dispatchSyncMs={sync};readbackMs={read};readbackBytes={bytes};widenMs={widen};sortMs={sort};validationMs={watch.Elapsed.TotalMilliseconds-validationStart};canonicalMs={metrics.CanonicalMs}");
        return result;
    }
    private void ReportObservedHot(CombatRewardGpuMetrics metrics)
    {
        if (!_observedHot || !metrics.ObservedCountsAvailable) return;
        var reasons = new List<string>();
        if ((metrics.ObservedConditionalReasons & 1u) != 0) reasons.Add("UnresolvedObservedOpening");
        if ((metrics.ObservedConditionalReasons & 2u) != 0) reasons.Add("OutsideHotRewardStructure");
        if ((metrics.ObservedConditionalReasons & 4u) != 0) reasons.Add("UnresolvedPlanOpening");
        Bootstrap.RuntimeLog.TryBackgroundInfo($"combatRewardObservedHotWork=true;input={metrics.Input};output={metrics.Output};hotRejected={metrics.Input-metrics.Output};hotPassed={metrics.Output-metrics.ObservedConditionalKeeps};conditionalKeptForExact={metrics.ObservedConditionalKeeps};conditionalReasonFlags={metrics.ObservedConditionalReasons};conditionalReasons={string.Join(',',reasons)};canonicalMs={metrics.CanonicalMs};counts=DistinctRoots;reasonFlags=ObservedUnionNotPerCauseCounts;experiment=true");
    }
    public void Dispose(){AssertOwner();_disposed=true;FamilyGpuComputeUtility.FreeAll(_rd, _owned);}
}
