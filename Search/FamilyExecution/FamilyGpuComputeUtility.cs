using System.Reflection;
using System.Runtime.InteropServices;
using Godot;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>Minimal topology-neutral RenderingDevice helpers used by GPU Families.</summary>
internal static class FamilyGpuComputeUtility
{
    private const string VisibleSeedRootHashMarker = "/*__RT2_VISIBLE_SEED_ROOT_HASH__*/";
    private const string VisibleSeedRootHashCommonSuffix = "VisibleSeedRootHashCommon.glsl";

    // One owner may prepare multiple physical variants. Scope the source to
    // the current owner work item, including lazy and recovery bindings.
    [ThreadStatic] private static SearchCandidateSource? _source;
    internal static SearchCandidateSource Source => _source ?? SearchCandidateSource.Text;
    internal static SourceScope BindSource(SearchCandidateSource source)
    {
        var scope = new SourceScope(_source);
        _source = source;
        return scope;
    }

    internal readonly struct SourceScope(SearchCandidateSource? previous) : IDisposable
    {
        public void Dispose() => _source = previous;
    }

    [ThreadStatic] private static ShaderReuse? _shaderReuse;
    [ThreadStatic] private static Dictionary<(RenderingDevice, Rid), ShaderReuse>? _borrowedResources;

    // Only exact source matches on this device share modules and the default
    // compute pipeline. Each binding still owns its uniforms, counters and buffers.
    internal sealed class ShaderReuse(RenderingDevice rd) : IDisposable
    {
        private readonly Dictionary<string, Rid> _modules = new(StringComparer.Ordinal);
        private readonly Dictionary<Rid, Rid> _pipelines = [];
        private readonly Dictionary<Rid, int> _borrowers = [];
        internal IDisposable Activate()
        {
            var previous = _shaderReuse; _shaderReuse = this;
            return new Scope(() => _shaderReuse = previous);
        }
        internal bool Applies(RenderingDevice device) => ReferenceEquals(rd, device);
        internal bool TryBorrow(string source, out Rid shader)
        {
            if (!_modules.TryGetValue(source, out shader)) return false;
            _borrowers[shader]++; return true;
        }
        internal void Add(string source, Rid shader)
        {
            _modules.Add(source, shader); _borrowers.Add(shader, 1);
            (_borrowedResources ??= []).Add((rd, shader), this);
        }
        internal bool TryBorrowPipeline(Rid shader, out Rid pipeline)
        {
            if (!_pipelines.TryGetValue(shader, out pipeline)) return false;
            _borrowers[pipeline]++;
            return true;
        }
        internal void AddPipeline(Rid shader, Rid pipeline)
        {
            if (!_borrowers.ContainsKey(shader)) return;
            _pipelines.Add(shader, pipeline);
            _borrowers.Add(pipeline, 1);
            _borrowedResources!.Add((rd, pipeline), this);
        }
        internal void Release(Rid resource)
        {
            if (--_borrowers[resource] < 0) throw new InvalidOperationException("ShaderReuse.DoubleRelease");
        }
        public void Dispose()
        {
            if (_borrowers.Values.Any(count => count != 0)) throw new InvalidOperationException("ShaderReuse.LiveBorrower");
            List<Exception>? failures = null;
            foreach (Rid resource in _pipelines.Values.Concat(_modules.Values))
            {
                try { rd.FreeRid(resource); }
                catch (Exception ex) { (failures ??= []).Add(ex); }
                finally { _borrowedResources!.Remove((rd, resource)); }
            }
            _pipelines.Clear(); _modules.Clear(); _borrowers.Clear();
            if (failures is not null) throw new AggregateException("ShaderReuse.ResourceReleaseFailed", failures);
        }
        private sealed class Scope(Action close) : IDisposable
        {
            public void Dispose() => close();
        }
    }

    public static Rid CompileShader(RenderingDevice rd, string sourceText, string name)
    {
        if (_source is { } mapped && sourceText.Contains("RT2_MAPPED_SOURCE", StringComparison.Ordinal))
            sourceText = mapped.Specialize(sourceText);
        var reuse = _shaderReuse is { } current && current.Applies(rd) ? current : null;
        if (reuse is not null && reuse.TryBorrow(sourceText, out var cached))
        {
            RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ShaderModuleReused;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};cache=SearchLocalSourceReuse");
            return cached;
        }
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        byte[] sourceBytes = System.Text.Encoding.UTF8.GetBytes(sourceText);
        string sourceHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sourceBytes));
        FamilyShaderBinaryCache.Key? binaryKey = null;
        try { binaryKey = FamilyShaderBinaryCache.Identity(rd, sourceHash); }
        catch (Exception cacheError)
        {
            RuntimeLog.TryBackgroundWarning($"shaderBinaryCacheUnavailable=true;name={Sanitize(name)};failure={Sanitize(cacheError.ToString())};creation=NormalEnginePath");
        }
        if (binaryKey is { } hitKey && FamilyShaderBinaryCache.TryGet(hitKey, out var binary, out string origin))
        {
            Rid restored = default;
            try
            {
                restored = rd.ShaderCreateFromBytecode(binary);
                if (!restored.IsValid) throw CreationFailure("ShaderModule", name, "CachedBinaryEmptyRid;seeGodotNativeLog=true");
            }
            catch (Exception restoreError)
            {
                FamilyShaderBinaryCache.Remove(hitKey);
                RuntimeLog.TryBackgroundWarning($"shaderBinaryRestoreRejected=true;name={Sanitize(name)};cache={origin};exceptionJson={RuntimeLog.SafeJson(restoreError.ToString())}");
            }
            if (restored.IsValid)
            {
                RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ShaderModuleReady;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};sourceSha256={sourceHash};binaryBytes={binary.Length};moduleMs={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4};cache={origin};engineCacheHit=Unknown");
                reuse?.Add(sourceText, restored);
                return restored;
            }
        }
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ShaderCompileStarted;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};sourceSha256={sourceHash};sourceBytes={sourceBytes.Length};allowCache=true;engineCacheHit=Unknown");
        using var source = new RDShaderSource { SourceCompute = sourceText };
        using RDShaderSpirV spirV = rd.ShaderCompileSpirVFromSource(source, allowCache: true);
        if (spirV is null) throw CreationFailure("ShaderCompile", name, "NoSpirV");
        string error = spirV.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrWhiteSpace(error))
            throw CreationFailure("ShaderCompile", name, error);
        byte[] bytecode = spirV.GetStageBytecode(RenderingDevice.ShaderStage.Compute);
        if (bytecode.Length == 0) throw CreationFailure("ShaderCompile", name, "EmptyComputeSpirV");
        double compileMs=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        string spirvHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytecode));
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ShaderModuleCreateStarted;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};sourceSha256={sourceHash};spirvSha256={spirvHash};spirvBytes={bytecode.Length};compileSpirvMs={compileMs:F4}");
        started=System.Diagnostics.Stopwatch.GetTimestamp();
        byte[]? compiledBinary = null;
        double? driverCompileMs = null;
        if (binaryKey.HasValue)
        {
            try
            {
                compiledBinary = rd.ShaderCompileBinaryFromSpirV(spirV, name);
                driverCompileMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (compiledBinary.Length == 0) throw CreationFailure("ShaderBinaryCompile", name, "EmptyBinary");
            }
            catch (Exception cacheError)
            {
                // Binary reuse is optional preparation. A failure here does not
                // replace the normal shader creation path or a query obligation.
                RuntimeLog.TryBackgroundWarning($"shaderBinaryCacheUnavailable=true;name={Sanitize(name)};failure={Sanitize(cacheError.ToString())};creation=NormalEnginePath");
                compiledBinary = null;
            }
        }
        long createStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        Rid shader=compiledBinary is null ? rd.ShaderCreateFromSpirV(spirV, name) : rd.ShaderCreateFromBytecode(compiledBinary);
        double shaderCreateMs = System.Diagnostics.Stopwatch.GetElapsedTime(createStarted).TotalMilliseconds;
        // The creation API returns an empty RID on failure. IsValid only tests
        // that fresh result; it must never be used to prove a RID is still owned.
        if (!shader.IsValid) throw CreationFailure("ShaderModule", name, "EmptyRid;seeGodotNativeLog=true");
        if (compiledBinary is not null && binaryKey is { } storeKey) FamilyShaderBinaryCache.Add(storeKey, compiledBinary);
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ShaderModuleReady;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};sourceSha256={sourceHash};spirvSha256={spirvHash};compileSpirvMs={compileMs:F4};moduleMs={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4};driverCompileMs={driverCompileMs:F4};shaderCreateMs={shaderCreateMs:F4};allowCache=true;engineCacheHit=Unknown");
        reuse?.Add(sourceText, shader);
        return shader;
    }

    internal static Rid CreateComputePipeline(RenderingDevice rd,Rid shader, string name = "Family")
    {
        var reuse = _shaderReuse is { } current && current.Applies(rd) ? current : null;
        if (reuse is not null && reuse.TryBorrowPipeline(shader, out var existing))
        {
            RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ComputePipelineReused;name={Sanitize(name)};ownerThreadId={System.Environment.CurrentManagedThreadId}");
            return existing;
        }
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ComputePipelineCreateStarted;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId}");
        Rid pipeline=rd.ComputePipelineCreate(shader);
        if (!rd.ComputePipelineIsValid(pipeline)) throw CreationFailure("ComputePipeline", name, "InvalidPipeline;seeGodotNativeLog=true");
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=ComputePipelineReady;name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};elapsedMs={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4}");
        reuse?.AddPipeline(shader, pipeline);
        return pipeline;
    }

    public static Rid CreateStorageBuffer(RenderingDevice rd, byte[] bytes, string name = "Storage")
    {
        if (bytes.Length == 0) bytes = new byte[sizeof(uint)];
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        GpuRootStorageBudget.Current?.Check(rd, bytes.Length);
        Rid buffer=rd.StorageBufferCreate(checked((uint)bytes.Length), bytes);
        if (!buffer.IsValid) throw CreationFailure("StorageBuffer", name, $"EmptyRid;bytes={bytes.Length};initialBytes={bytes.Length}");
        GpuRootStorageBudget.Current?.Add(rd, buffer, bytes.Length);
        TraceBuffer(started,bytes.Length,name,bytes.Length);return buffer;
    }

    // Allocation does not upload zeros. Callers initialize counters explicitly
    // and only read payload entries written by the current dispatch.
    public static Rid AllocateStorageBuffer(RenderingDevice rd, int byteCount, string name = "Workspace")
    {
        if (byteCount < sizeof(uint)) byteCount = sizeof(uint);
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        GpuRootStorageBudget.Current?.Check(rd, byteCount);
        Rid buffer=rd.StorageBufferCreate(checked((uint)byteCount), Array.Empty<byte>());
        if (!buffer.IsValid) throw CreationFailure("StorageBuffer", name, $"EmptyRid;bytes={byteCount};initialBytes=0");
        GpuRootStorageBudget.Current?.Add(rd, buffer, byteCount);
        TraceBuffer(started,byteCount,name,0);return buffer;
    }

    private static void TraceBuffer(long started,int bytes,string name,int initialBytes) => RuntimeLog.TryBackgroundDetail(
        $"searchStartup=true;phase=BufferReady;name={Sanitize(name)};ownerThreadId={System.Environment.CurrentManagedThreadId};bytes={bytes};initialBytes={initialBytes};elapsedMs={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4}");

    public static Rid CreateUniformSet(RenderingDevice rd, Rid shader, IReadOnlyList<Rid> buffers, string name = "Family")
    {
        var uniforms = new Godot.Collections.Array<RDUniform>();
        try
        {
            for (int index = 0; index < buffers.Count; index++)
            {
                var uniform = new RDUniform
                {
                    UniformType = RenderingDevice.UniformType.StorageBuffer,
                    Binding = index
                };
                uniform.AddId(buffers[index]);
                uniforms.Add(uniform);
            }
            Rid set = rd.UniformSetCreate(uniforms, shader, 0);
            if (!rd.UniformSetIsValid(set)) throw CreationFailure("UniformSet", name, $"InvalidUniformSet;set=0;storageBindings={buffers.Count};seeGodotNativeLog=true");
            RuntimeLog.TryBackgroundDetail($"searchStartup=true;phase=UniformSetReady;name={Sanitize(name)};stage=Compute;set=0;storageBindings={buffers.Count}");
            return set;
        }
        finally { foreach (RDUniform uniform in uniforms) uniform.Dispose(); }
    }

    internal static (double SubmitMs, double SyncMs) SubmitAndSync(RenderingDevice rd, string family)
    {
        bool first = FamilyGpuExecutionOwner.ObserveFirstSubmit(family);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        rd.Submit();
        double submitMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (first) RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=FirstSubmitReturned;family={Sanitize(family)};ownerThreadId={System.Environment.CurrentManagedThreadId}");
        // Cancellation belongs before submission or after completion. Never
        // leave a submitted local device unsynchronized while unwinding.
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        rd.Sync();
        double syncMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (first) RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=FirstSyncCompleted;family={Sanitize(family)};ownerThreadId={System.Environment.CurrentManagedThreadId}");
        return (submitMs, syncMs);
    }

    private static InvalidOperationException CreationFailure(string operation, string name, string detail)
    {
        RuntimeLog.TryBackgroundWarning($"familyGpuCreationFailed=true;operation={operation};name={Sanitize(name)};stage=Compute;ownerThreadId={System.Environment.CurrentManagedThreadId};detail={Sanitize(detail)}");
        string message = $"FamilyGpu.{operation}Failed:{name}:{detail}";
        return operation == "StorageBuffer" ? new GpuStorageAllocationRefused(message) : new InvalidOperationException(message);
    }

    private static string Sanitize(string value) => value.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ');

    // Only embedded source and its fixed includes are process-immutable.
    // Per-query substitutions and driver resources stay outside this cache.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Embedded = new(StringComparer.Ordinal);
    public static string LoadEmbeddedShader(string suffix) => Embedded.GetOrAdd(suffix, ReadEmbeddedShader);

    private static string ReadEmbeddedShader(string suffix)
    {
        Assembly assembly = typeof(FamilyGpuComputeUtility).Assembly;
        string resource = assembly.GetManifestResourceNames().Single(name => name.EndsWith(suffix, StringComparison.Ordinal));
        using Stream stream = assembly.GetManifestResourceStream(resource) ??
                              throw new InvalidOperationException("Embedded Family shader missing: " + suffix);
        using var reader = new StreamReader(stream);
        string source = reader.ReadToEnd();
        // Expand at resource load so donor slicing, numerical adapters and source
        // exports all observe the same implementation that reaches compilation.
        if (source.Contains(GpuRngRotation.SourceMarker, StringComparison.Ordinal))
            source = source.Replace(GpuRngRotation.SourceMarker,
                LoadEmbeddedShader(GpuRngRotation.ShaderResourceSuffix), StringComparison.Ordinal);
        const string prefixLookup = "/*__RT2_ORDINAL_PREFIX_LOOKUP__*/";
        if (source.Contains(prefixLookup, StringComparison.Ordinal))
            source = source.Replace(prefixLookup, LoadEmbeddedShader("SeedOrdinalPrefixLookup.glsl").TrimEnd('\r', '\n'), StringComparison.Ordinal);
        if (source.Contains(NeowIdentityShaderFacts.SourceMarker, StringComparison.Ordinal))
            source = source.Replace(NeowIdentityShaderFacts.SourceMarker,
                NeowIdentityShaderFacts.Source, StringComparison.Ordinal);
        return source;
    }

    public static string LoadFamilyShaderWithVisibleSeedRootHash(string suffix)
    {
        string source = LoadEmbeddedShader(suffix);
        if (!source.Contains(VisibleSeedRootHashMarker, StringComparison.Ordinal))
            throw new InvalidOperationException("Family shader root-hash marker missing: " + suffix);
        return source.Replace(
            VisibleSeedRootHashMarker,
            LoadEmbeddedShader(VisibleSeedRootHashCommonSuffix),
            StringComparison.Ordinal);
    }

    public static byte[] ToBytes(uint[] values)
    {
        byte[] bytes = new byte[checked(values.Length * sizeof(uint))];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    // Compact ABI1 remains owned by the candidate set. Only this physical upload
    // is narrowed, with the same checked conversion as the former uint[] staging.
    internal static byte[] PackAbi1UInt32(FamilyCandidateSet input) => PackAbi1UInt32(input, 0, input.Count);

    internal static byte[] PackAbi1UInt32(FamilyCandidateSet input, int offset, int count)
    {
        ReadOnlySpan<ulong> ordinals = input.ExportAbi1().Span.Slice(offset, count);
        byte[] bytes = new byte[checked(ordinals.Length * sizeof(uint))];
        Span<uint> packed = UInt32Span(bytes);
        for (int index = 0; index < ordinals.Length; index++)
            packed[index] = checked((uint)ordinals[index]);
        return bytes;
    }

    public static byte[] ToBytesNonEmpty(uint[] values) => values.Length == 0 ? new byte[sizeof(uint)] : ToBytes(values);

    public static uint[] FromUInt32Bytes(byte[] bytes)
    {
        if ((bytes.Length & 3) != 0) throw new InvalidDataException("Family GPU uint buffer is not aligned.");
        var output = new uint[bytes.Length / sizeof(uint)];
        Buffer.BlockCopy(bytes, 0, output, 0, bytes.Length);
        return output;
    }

    internal static Span<uint> UInt32Span(byte[] bytes)
    {
        if ((bytes.Length & 3) != 0) throw new InvalidDataException("Family GPU uint buffer is not aligned.");
        return MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
    }

    public static void Update(RenderingDevice rd, Rid buffer, uint[] values, string label)
    {
        byte[] bytes = ToBytes(values);
        UpdateBytes(rd, buffer, bytes, label);
    }

    public static void UpdateBytes(RenderingDevice rd, Rid buffer, byte[] bytes, string label)
    {
        Error error = rd.BufferUpdate(buffer, 0u, checked((uint)bytes.Length), bytes);
        if (error != Error.Ok) throw new InvalidOperationException(label + ":" + error);
    }

    // Call from an initialization catch and rethrow the original exception after
    // successful cleanup. If both fail, retain both causes and their stacks.
    internal static void CleanupAfterFailure(Exception primary, Action cleanup, string scope)
    {
        try { cleanup(); }
        catch (Exception failure) { throw new AggregateException(scope + ".InitializationAndCleanup", primary, failure); }
    }

    public static void FreeAll(RenderingDevice rd, List<Rid> owned)
    {
        List<Exception>? failures = null;
        for (int index = owned.Count - 1; index >= 0; index--)
        {
            try
            {
                if (_borrowedResources is not null && _borrowedResources.TryGetValue((rd, owned[index]), out var owner)) owner.Release(owned[index]);
                else { rd.FreeRid(owned[index]); GpuRootStorageBudget.Release(rd, owned[index]); }
            }
            catch (Exception ex)
            {
                RuntimeLog.TryBackgroundWarning($"familyGpuResourceReleaseFailed=true;ownerThreadId={System.Environment.CurrentManagedThreadId};ownedIndex={index};failure={Sanitize(ex.GetType().Name + ":" + ex.Message)}");
                (failures ??= []).Add(ex);
            }
        }
        owned.Clear();
        if (failures is not null) throw new AggregateException("PrivateGpu.ResourceReleaseFailed", failures);
    }
}
