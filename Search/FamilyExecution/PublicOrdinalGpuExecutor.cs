using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Godot;
namespace RolltheSpire2.Search.FamilyExecution;

internal readonly record struct PublicOrdinalGpuMetrics(int Input, int Output, int Dispatches, long ReadbackBytes,
    double ReadbackMs, double SortMs, double CanonicalMs, double DispatchSyncMs = 0)
{
    internal int SubmissionGroups { get; init; }
    internal int HeaderReadCalls { get; init; }
}
internal sealed class PublicOrdinalGpuExecutor : IDisposable
{
    private readonly RenderingDevice _rd;
    private readonly string _domain;
    private readonly List<Rid> _owned = [];
    // Two windows amortize submission while bounding output storage and cancellation latency.
    private const int GroupingK = 2;
    private const int HeaderWords = 8;
    private const int MirrorCount = 32;
    internal const string MirrorRevision = ".OrdinalHeader32.20261213.v1";
    private readonly uint[] _emptyHeader;
    private readonly Rid[] _batch = new Rid[GroupingK], _input = new Rid[GroupingK],
        _header = new Rid[GroupingK], _output = new Rid[GroupingK], _uniforms = new Rid[GroupingK];
    private readonly Rid _pipeline, _headerBank;
    private readonly int _owner = System.Environment.CurrentManagedThreadId;
    private bool _disposed;
    internal int Capacity { get; }
    internal string Device { get; }
    internal double SetupMs { get; }
    internal long WorkspaceBytes { get; }
    internal PublicOrdinalGpuExecutor(RenderingDevice rd, string domain, uint[][] planBuffers, string source, int subwindowCapacity,
        bool mirrorSmallOutputs = false)
    {
        _rd = rd;
        _domain = domain;
        _emptyHeader = new uint[HeaderWords + (mirrorSmallOutputs ? MirrorCount : 0)];
        _emptyHeader[0] = _emptyHeader[5] = 0x494E4954u;
        _emptyHeader[1] = 1;
        // Ordinal zero is a valid hit. Leave any unwritten payload out of range.
        _emptyHeader.AsSpan(HeaderWords).Fill(uint.MaxValue);
        if (mirrorSmallOutputs)
            source = GpuIntegerNumerics.ReplaceUnique(source, "#version 450",
                FormattableString.Invariant($"#version 450\n#define ORDINAL_MIRROR {MirrorCount}u\n#define ORDINAL_OFFSET {HeaderWords}u"), domain);
        Capacity = GpuFilterSubwindow.Capacity(subwindowCapacity, resident: false);
        var watch = Stopwatch.StartNew();
        Rid Add(Rid r) { _owned.Add(r); return r; }
        Rid Data(uint[] data) => Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytesNonEmpty(data)));
        try
        {
            var buffers = new Rid[6];
            for (int i = 0; i < planBuffers.Length; i++) buffers[i + 1] = Data(planBuffers[i]);

            if (Capacity > 32768 * 64) source = GpuRootWindow.Shader2D(source);
            Rid shader = Add(FamilyGpuComputeUtility.CompileShader(rd, source, domain + "Family"));
            _pipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, shader, _domain));
            if (!rd.ComputePipelineIsValid(_pipeline)) throw new InvalidOperationException(_domain + ".PipelineInvalid");
            for (int slot = 0; slot < GroupingK; slot++)
            {
                buffers[0] = _batch[slot] = Data(new uint[8]);
                buffers[3] = _input[slot] = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, Capacity * 4));
                buffers[4] = _header[slot] = Data(_emptyHeader);
                buffers[5] = _output[slot] = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, Capacity * 4));
                _uniforms[slot] = Add(FamilyGpuComputeUtility.CreateUniformSet(rd, shader, buffers, _domain));
            }
            _headerBank = Data(new uint[GroupingK * _emptyHeader.Length]);
            WorkspaceBytes = GroupingK * (32L + _emptyHeader.Length * 8L + Capacity * 8L) + planBuffers.Sum(b => Math.Max(4, b.Length * 4L));
            Device = rd.GetDeviceName(); SetupMs = watch.Elapsed.TotalMilliseconds;
        }
        catch (Exception failure)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(failure, () => FamilyGpuComputeUtility.FreeAll(rd, _owned), _domain);
            throw;
        }
    }
    // Both kernels bind the same dense/sparse input, result header and ordered-ordinal output.
    internal static string ShaderSource(string predicateResource, bool countByWorkgroup = false)
    {
        string donor = FamilyGpuComputeUtility.LoadEmbeddedShader("Beta111GpuEventResult.comp.glsl");
        string rng = donor[donor.IndexOf("uint64_t s0;", StringComparison.Ordinal)..donor.IndexOf("bool evaluate_event_results", StringComparison.Ordinal)];
        string predicate = FamilyGpuComputeUtility.LoadEmbeddedShader(predicateResource);
        string processed = countByWorkgroup
            ? "if(gl_LocalInvocationID.x==0u)atomicAdd(header.v[4],min(64u,batch.v[3]-i));"
            : "atomicAdd(header.v[4],1u);";
        return FamilyGpuComputeUtility.LoadEmbeddedShader("PublicOrdinalFamily.comp.glsl")
            .Replace("/*__RNG_HASH__*/", rng, StringComparison.Ordinal)
            .Replace("/*__FAMILY_PREDICATE__*/", predicate, StringComparison.Ordinal)
            .Replace("/*__COUNT_PROCESSED__*/", processed, StringComparison.Ordinal);
    }

    private void Check() { if (_owner != System.Environment.CurrentManagedThreadId) throw new InvalidOperationException(_domain + ".OwnerMismatch"); ObjectDisposedException.ThrowIf(_disposed, this); }
    internal FamilyCandidateSet Execute(FamilyCandidateSet input, CancellationToken token, out PublicOrdinalGpuMetrics metrics)
    {
        int inputCount = input.Count;
        int words = _emptyHeader.Length;
        uint headerBytes = (uint)words * sizeof(uint);
        Check(); token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew(); var survivors = new List<ulong>();
        int dispatches = 0, groups = 0, headerCalls = 0; long bytes = 0;
        double read = 0, submitSync = 0;
        for (int offset = 0; offset < inputCount;)
        {
            token.ThrowIfCancellationRequested();
            int slots = Math.Min(GroupingK, (inputCount - offset - 1) / Capacity + 1);
            int processed = offset + Math.Min(inputCount - offset, slots * Capacity);
            for (int slot = 0; slot < slots; slot++)
            {
                token.ThrowIfCancellationRequested();
                int windowOffset = offset + slot * Capacity, count = Math.Min(Capacity, inputCount - windowOffset);
                FamilyGpuComputeUtility.Update(_rd, _batch[slot], [(uint)input.Batch.BatchBase, (uint)(input.Batch.BatchBase >> 32),
                    (uint)input.Batch.BatchCandidateCount, (uint)count, input.IsDense ? 0u : 1u,
                    (uint)Capacity, (uint)windowOffset, 0], _domain + ".Batch");
                FamilyGpuComputeUtility.Update(_rd, _header[slot], _emptyHeader, _domain + ".Header");
                if (!input.IsDense)
                    FamilyGpuComputeUtility.UpdateBytes(_rd, _input[slot], FamilyGpuComputeUtility.PackAbi1UInt32(input, windowOffset, count), _domain + ".Input");
            }
            token.ThrowIfCancellationRequested();
            double dispatchStart = watch.Elapsed.TotalMilliseconds;
            // Once Begin returns, always attempt End and one bounded drain.
            Exception? recordingFailure = null;
            long list = _rd.ComputeListBegin();
            try
            {
                _rd.ComputeListBindComputePipeline(list, _pipeline);
                for (int slot = 0; slot < slots; slot++)
                {
                    // Finish and drain this bounded group before observing cancellation.
                    _rd.ComputeListBindUniformSet(list, _uniforms[slot], 0);
                    int count = Math.Min(Capacity, inputCount - offset - slot * Capacity);
                    GpuRootWindow.Dispatch(_rd, list, (uint)((count + 63) / 64));
                    dispatches++;
                }
            }
            catch (Exception failure) { recordingFailure = failure; }
            try { _rd.ComputeListEnd(); }
            catch (Exception failure)
            {
                recordingFailure = recordingFailure is null ? failure : new AggregateException(recordingFailure, failure);
            }
            try
            {
                if (recordingFailure is null && slots > 1)
                    for (int slot = 0; slot < slots; slot++)
                    {
                        Error error = _rd.BufferCopy(_header[slot], _headerBank, 0, (uint)slot * headerBytes, headerBytes);
                        if (error != Error.Ok)
                            throw new InvalidOperationException($"{_domain}.HeaderBankCopyFailure:batch={input.Batch.BatchBase};offset={offset + slot * Capacity};error={error}");
                    }
            }
            catch (Exception failure) { recordingFailure = failure; }
            // Report record/end/copy failures after draining the group. Pending
            // likewise retains scheduling failures until after Sync.
            var pending = recordingFailure is null
                ? FamilyGpuReadback.Queue(_rd, slots == 1 ? _header[0] : _headerBank, 0, (uint)slots * headerBytes, _domain + ".Header") : null;
            try { FamilyGpuComputeUtility.SubmitAndSync(_rd, _domain); }
            catch (Exception syncFailure) when (recordingFailure is not null)
            {
                throw new AggregateException(_domain + ".RecordAndDrain", recordingFailure, syncFailure);
            }
            groups++;
            submitSync += watch.Elapsed.TotalMilliseconds - dispatchStart;
            if (recordingFailure is not null) ExceptionDispatchInfo.Capture(recordingFailure).Throw();
            byte[]? headerData = null;
            if (pending is not null)
            {
                double collectStart = watch.Elapsed.TotalMilliseconds;
                headerData = pending.GetData();
                read += watch.Elapsed.TotalMilliseconds - collectStart;
            }
            token.ThrowIfCancellationRequested();
            double start = watch.Elapsed.TotalMilliseconds;
            var headers = FamilyGpuComputeUtility.UInt32Span(headerData!);
            if (headers.Length != slots * words) throw new InvalidDataException(_domain + ".HeaderBankLength");
            for (int slot = 0; slot < slots; slot++)
            {
                int h = slot * words, expected = Math.Min(Capacity, inputCount - offset - slot * Capacity);
                if (headers[h] != 0x494E4954u || headers[h + 1] != 1 || headers[h + 5] != 0x494E4954u ||
                    headers[h + 3] != 0 || headers[h + 4] != expected || headers[h + 2] > expected)
                    throw new InvalidDataException($"{_domain}.HeaderFault:batch={input.Batch.BatchBase};offset={offset + slot * Capacity};header={string.Join(',', headers.Slice(h, HeaderWords).ToArray())}");
            }
            headerCalls++; bytes += slots * headerBytes;
            read += watch.Elapsed.TotalMilliseconds - start;
            for (int slot = 0; slot < slots; slot++)
            {
                token.ThrowIfCancellationRequested();
                uint n = headers[slot * words + 2];
                if (n == 0) continue;
                // A complete small slot is already in the same read as its
                // count. For larger sets, always fetch the entire output.
                if (n <= words - HeaderWords)
                {
                    foreach (uint ordinal in headers.Slice(slot * words + HeaderWords, (int)n)) survivors.Add(ordinal);
                    continue;
                }
                start = watch.Elapsed.TotalMilliseconds;
                var output = FamilyGpuComputeUtility.UInt32Span(_rd.BufferGetData(_output[slot], 0, n * 4));
                if (output.Length != n) throw new InvalidDataException(_domain + ".PayloadMismatch");
                bytes += n * 4L; read += watch.Elapsed.TotalMilliseconds - start;
                foreach (uint ordinal in output) survivors.Add(ordinal);
            }
            offset = processed;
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
                if (i == source.Length || source[i] != ordinal) throw new InvalidDataException(_domain + ".OutputNotInputSubset");
            }
        }
        token.ThrowIfCancellationRequested();
        double validation = watch.Elapsed.TotalMilliseconds - validationStart;
        metrics = new(inputCount, result.Count, dispatches, bytes, read, sort, watch.Elapsed.TotalMilliseconds, submitSync)
            { SubmissionGroups = groups, HeaderReadCalls = headerCalls };
        return result;
    }
    public void Dispose() { if (_disposed) return; Check(); _disposed = true; FamilyGpuComputeUtility.FreeAll(_rd, _owned); }
}
