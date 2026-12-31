using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Godot;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal readonly record struct RelicFamilyGpuBatchMetrics(
    int InputCandidates,
    int ProcessedCandidates,
    int Survivors,
    uint DispatchGroups,
    double MetadataUploadMs,
    double CompactPackAllocationMs,
    double CompactPackConvertValidateMs,
    long CompactPackAllocatedBytes,
    double CompactUploadStagingMs,
    long CompactUploadStagingAllocatedBytes,
    double CompactBufferUpdateMs,
    double CommandMs,
    double SubmitMs,
    double SyncMs,
    double ReadbackMs,
    long ReadbackBytes,
    double CanonicalAbi1ReadyMs)
{
    internal FamilyCandidateSet? SmallOutput { get; init; }
    public double CompactPackMs => CompactPackAllocationMs + CompactPackConvertValidateMs;
    public double CompactUploadMs => CompactUploadStagingMs + CompactBufferUpdateMs;
    public double UploadMs => MetadataUploadMs + CompactPackMs + CompactUploadMs;
    public double PhysicalMs => UploadMs + CommandMs + SubmitMs + SyncMs + ReadbackMs;
    public double CandidatesPerSecond => PhysicalMs <= 0d ? 0d : InputCandidates * 1000d / PhysicalMs;
}

/// <summary>
/// Family-local R physical implementation. Resources are prepared once and reused;
/// every method is invoked synchronously by the session GPU owner.
/// </summary>
internal sealed partial class RelicFamilyGpuExecutor : IDisposable
{
    internal const int WorkgroupSize = 64;
    internal const int SeedsPerInvocation = 8;
    internal const int Capacity = FamilyPhysicalExecutionDefaults.DefaultCandidateBatchSize;
    internal const int CompactInputCapacity = 1 << 22;
    internal const int OutputCapacity = Capacity;
    private const long MaximumWorkspaceBytes = 640L * 1024L * 1024L;
    private const uint HeaderMagic = 0x52464D52u; // "RFMR"
    private const uint HeaderAbi = 1u;
    private const int HeaderUIntCount = 8;
    private const string ShaderSuffix = "RelicFamily.comp.glsl";
    private const string RfullShaderSuffix = "RelicFullCapsule.glsl";
    private const string RfullBindingMarker = "/*__RT2_RFULL_BINDING__*/";
    private const string RfullFunctionsMarker = "/*__RT2_RFULL_FUNCTIONS__*/";
    private const string RfullFilterMarker = "/*__RT2_RFULL_FILTER__*/";
    internal const string ShopFirstTailRevision = ".ShopFirstTail.v1";

    private readonly RenderingDevice _rd;
    private readonly List<Rid> _owned = new();
    private readonly Rid _pipeline;
    private readonly Rid _batchMeta;
    private readonly Rid _inputOrdinals;
    private readonly Rid _outputHeader;
    private readonly Rid _outputOrdinals;
    private readonly Rid _uniformSet;
    private readonly uint _planTag;
    private readonly int _ownerThreadId;
    private readonly byte[] _metadataBytes = new byte[6 * sizeof(uint)];
    private byte[]? _headerResetBytes;
    private bool _disposed;
    internal uint LastRouteA { get; private set; }
    internal uint LastRouteB { get; private set; }
    internal uint LastEarlyHeavy { get; private set; }
    internal uint LastLateHeavy { get; private set; }
    private PrivateOrdinalBuffer? _privateInput, _privateOutput;
    internal const string SmallHeaderRevision = ".QueuedPrivateSmallHeader8.20261120.v1";
    private int _populationCapacity = Capacity, _outputCapacity = OutputCapacity;
    internal const string CpuTailHeaderRevision = ".QueuedPrivateSmallHeader1024.20261213.v1";
    private int _mirrorCount;
    private bool _bonesKBoundary;
    internal GpuNumericalVariant NumericalVariant { get; }
    internal uint LastEarlyPass { get; private set; }
    internal uint LastLatePass { get; private set; }
    private int ActiveHeaderUIntCount => _bonesKBoundary ? 12 : HeaderUIntCount + _mirrorCount;

    private RelicFamilyGpuExecutor(
        RenderingDevice rd,
        Rid pipeline,
        Rid batchMeta,
        Rid inputOrdinals,
        Rid outputHeader,
        Rid outputOrdinals,
        Rid uniformSet,
        uint planTag,
        int ownerThreadId,
        double setupMs,
        string deviceName,
        long workspaceBytes,
        GpuNumericalVariant numericalVariant)
    {
        _rd = rd;
        _pipeline = pipeline;
        _batchMeta = batchMeta;
        _inputOrdinals = inputOrdinals;
        _outputHeader = outputHeader;
        _outputOrdinals = outputOrdinals;
        _uniformSet = uniformSet;
        _planTag = planTag;
        _ownerThreadId = ownerThreadId;
        SetupMs = setupMs;
        DeviceName = deviceName;
        WorkspaceBytes = workspaceBytes;
        NumericalVariant = numericalVariant;
    }

    public double SetupMs { get; }
    public string DeviceName { get; }
    internal FamilyPrivateGpuExecution BindPrivateSerial() =>
        new(this, DeviceName, SetupMs, _privateInput, _privateOutput, (batch, count, token) =>
        {
            FamilyCandidateSet? result = null; RelicFamilyGpuBatchMetrics m;
            if (_privateOutput is not null) ExecutePrivateStage(batch, count, token, out m);
            else result = _privateInput is null ? Execute(FamilyCandidateSet.Dense(batch), token, out m) : ExecutePrivate(batch, count, token, out m);
            return new(m.Survivors, result, m.CommandMs + m.SubmitMs + m.SyncMs,
                m.ReadbackMs, m.ReadbackBytes, m.CanonicalAbi1ReadyMs, count == 0 ? 0 : 1) { SmallOutput = m.SmallOutput };
        });
    public long WorkspaceBytes { get; }
    public static long InputWorkspaceBytes => (long)CompactInputCapacity * sizeof(uint);
    public static long OutputWorkspaceBytes => (long)OutputCapacity * sizeof(uint);
    public static long ScratchWorkspaceBytes => 0;
    public static long CaptureWorkspaceBytes => 0;

    public static RelicFamilyGpuExecutor Create(RenderingDevice rd, string inputIdentity, RelicFamilyPlan plan)
        => Create(rd, inputIdentity, plan, privateInput: null, privateOutput: null);
    internal static RelicFamilyGpuExecutor Create(RenderingDevice rd, string inputIdentity, RelicFamilyPlan plan,
        PrivateOrdinalBuffer? privateInput, PrivateOrdinalBuffer? privateOutput, bool shopFirstTail = false,
        bool mirrorCpuTail = false)
        => Create(rd, inputIdentity, plan, fullPlan: null, privateInput: privateInput, privateOutput: privateOutput,
            shopFirstTail: shopFirstTail, mirrorCpuTail: mirrorCpuTail);

    internal static RelicFamilyGpuExecutor Create(
        RenderingDevice rd,
        string inputIdentity,
        RelicFullGpuPlan fullPlan, PrivateOrdinalBuffer? privateInput = null, bool bonesKRouteMask = false) =>
        Create(rd, inputIdentity, fullPlan, privateInput, bonesKRouteMask, null);

    internal static RelicFamilyGpuExecutor Create(RenderingDevice rd, string inputIdentity,
        RelicFullGpuPlan fullPlan, PrivateOrdinalBuffer? privateInput, bool bonesKRouteMask, PrivateOrdinalBuffer? privateOutput) =>
        Create(rd, inputIdentity, fullPlan.SequencePlan, fullPlan, privateInput, bonesKRouteMask, privateOutput);

    internal static RelicFamilyGpuExecutor Create(RenderingDevice rd, string inputIdentity,
        RelicFamilyPlan sequence, ModernCapsuleGpuPlan capsule,
        PrivateOrdinalBuffer? privateInput = null, PrivateOrdinalBuffer? privateOutput = null) =>
        Create(rd, inputIdentity, sequence, fullPlan: null, privateInput: privateInput, privateOutput: privateOutput,
            modernCapsule: capsule);

    private static RelicFamilyGpuExecutor Create(
        RenderingDevice rd,
        string inputIdentity,
        RelicFamilyPlan plan,
        RelicFullGpuPlan? fullPlan, PrivateOrdinalBuffer? privateInput = null, bool bonesKRouteMask = false,
        PrivateOrdinalBuffer? privateOutput = null, ModernCapsuleGpuPlan? modernCapsule = null,
        bool shopFirstTail = false, bool mirrorCpuTail = false)
    {
        var numerical = modernCapsule?.NumericalVariant ?? fullPlan?.NumericalVariant ?? GpuNumericalVariant.NativeFloat64;
        if ((fullPlan is not null || modernCapsule is not null) && numerical == GpuNumericalVariant.IntegerRne &&
            (privateInput is not null || privateOutput is not null || bonesKRouteMask))
            throw new InvalidOperationException("Rfull.IntegerRne.PublicTransportOnly");
        if (privateInput is not null && ReferenceEquals(privateInput, privateOutput)) throw new ArgumentException("R.PrivateBuffersAlias");
        if (bonesKRouteMask && (privateInput is null || fullPlan?.UsesBonesKBoundary != true)) throw new InvalidOperationException("BonesK.MaskConsumerScope");
        ArgumentNullException.ThrowIfNull(rd);
        ArgumentNullException.ThrowIfNull(inputIdentity);
        ArgumentNullException.ThrowIfNull(plan);
        var timer = Stopwatch.StartNew();
        var owned = new List<Rid>();
        try
        {
            Rid Add(Rid rid) { owned.Add(rid); return rid; }
            // Reserve counters 8-11 exclusively for the Bones boundary.
            int mirrorCount = privateOutput is null || fullPlan is not null ? 0 :
                modernCapsule is not null ? SmallCandidateExactPolicy.MaximumCandidates :
                mirrorCpuTail ? SmallCandidateExactPolicy.MaximumCpuTail : 0;
            string mirrorRevision = mirrorCount == 0 ? "" : modernCapsule is not null ? SmallHeaderRevision : CpuTailHeaderRevision;
            uint planTag = StableTag(
                inputIdentity + "|" +
                (modernCapsule?.Revision(false) ?? fullPlan?.ActualAlgorithmRevision ?? FamilyPhysicalImplementationRevisions.Relic) +
                (shopFirstTail ? ShopFirstTailRevision : "") + mirrorRevision);
            int portCapacity = Math.Max(privateInput?.ElementCapacity ?? 0, privateOutput?.ElementCapacity ?? 0);
            if (privateInput is null && privateOutput is null) portCapacity = GpuRootStorageBudget.Current?.RootCapacity ?? 0;
            int populationCapacity = Math.Max(Capacity, portCapacity);
            int outputCapacity = privateOutput?.ElementCapacity ?? populationCapacity;
            bool ordinary = fullPlan is null && modernCapsule is null;
            uint prefixMask = ordinary ? plan.RequiredPrefixMask() : 0;
            var shopPosition = ordinary ? RelicShopPosition.Prepare(plan) : null;
            uint[] planMeta = PackPlanMeta(plan);
            if (prefixMask != 0) planMeta = [.. planMeta, prefixMask];
            if (shopPosition is { } probe)
            {
                // Common child and optional ordinary-prefix facts, then the
                // selected-index sequence or the identity and allowed slots.
                planMeta = [.. planMeta, (uint)probe.Bucket, (uint)probe.Length,
                    (uint)(probe.Prefix?.Bucket ?? 0), probe.Prefix?.Mask ?? 0];
                planMeta = probe.OrderedDraws is { } draws
                    ? [.. planMeta, (uint)draws.Length, .. draws.Select(i => (uint)i)]
                    : [.. planMeta, (uint)probe.InitialPosition, probe.AllowedSlots];
            }
            planMeta[5] = (uint)outputCapacity;
            uint[] bucketMeta = PackBuckets(plan.Pool);
            uint[] predicates = PackPredicates(plan.Predicates);
            uint[] shopPredicates = PackShopPredicates(plan.ShopPredicates, out uint[] shopTargets);
            long inputBytes = InputWorkspaceBytes;
            long outputBytes = (long)outputCapacity * sizeof(uint);
            long workspaceBytes = checked(inputBytes + outputBytes);
            if (inputBytes > int.MaxValue || outputBytes > int.MaxValue || workspaceBytes > MaximumWorkspaceBytes)
                throw new InvalidOperationException(
                    $"RFamilyWorkspaceUnsupported:bytes={workspaceBytes};max={MaximumWorkspaceBytes};" +
                    $"bucket={plan.Pool.MaxBucketLength};localState={RelicFamilyPlanCompiler.MaximumShaderLocalState}");

            Rid batchMeta = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, 6 * sizeof(uint)));
            Rid inputOrdinals = privateInput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, checked((int)inputBytes)));
            Rid poolIds = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytes(plan.Pool.DenseRelicIds.Select(value => (uint)value).ToArray())));
            Rid entryFlags = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytes(plan.Pool.EntryFlags.Select(value => (uint)value).ToArray())));
            Rid buckets = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytes(bucketMeta)));
            Rid planBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytes(planMeta)));
            Rid predicateBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytesNonEmpty(predicates)));
            Rid predicateIds = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytesNonEmpty(plan.PredicateTargetIndexes.Select(value => (uint)value).ToArray())));
            Rid trackedInitialPositions = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytesNonEmpty(plan.TrackedInitialPositions.Select(value => (uint)value).ToArray())));
            Rid outputHeader = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytes(CreateHeader(planTag, fullPlan?.UsesBonesKBoundary == true, mirrorCount))));
            Rid outputOrdinals = privateOutput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, checked((int)outputBytes)));
            Rid shopPredicateBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytesNonEmpty(shopPredicates)));
            Rid shopTargetBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytesNonEmpty(shopTargets)));

            var buffers = new List<Rid>
            {
                batchMeta, inputOrdinals, poolIds, entryFlags, buckets, planBuffer, predicateBuffer,
                predicateIds, trackedInitialPositions, outputHeader, outputOrdinals, shopPredicateBuffer, shopTargetBuffer
            };
            if ((modernCapsule?.Metadata ?? fullPlan?.CapsuleMetadata) is { } capsuleMetadata)
                buffers.Add(Add(FamilyGpuComputeUtility.CreateStorageBuffer(
                    rd, FamilyGpuComputeUtility.ToBytesNonEmpty(capsuleMetadata))));

            string source = modernCapsule?.ShaderSource(plan.LocalStateCapacity) ??
                ShaderSource(fullPlan is not null, fullPlan?.UsesBonesKBoundary == true, bonesKRouteMask,
                fullPlan?.GenericReplay == true, plan.LocalStateCapacity, numerical,
                fullPlan?.UsesOpeningPrefix == true, plan.Pool.UsesChildShuffle, shopFirstTail);
            if (fullPlan is null && modernCapsule is null)
            {
                if (shopPosition?.OrderedDraws is not null)
                    source = source.Replace("#version 450", "#version 450\n#define RT2_R_ORDERED_SHOP_DRAWS", StringComparison.Ordinal);
                if (shopPosition is not null)
                    source = source.Replace("#version 450", "#version 450\n#define RT2_R_SHOP_POSITION", StringComparison.Ordinal);
                if (shopPosition?.Prefix is not null)
                    source = source.Replace("#version 450", "#version 450\n#define RT2_R_SHOP_AND_PREFIX", StringComparison.Ordinal);
                if (prefixMask != 0)
                    source = source.Replace("#version 450", "#version 450\n#define RT2_R_REQUIRED_PREFIX", StringComparison.Ordinal);
                bool ranks = plan.Predicates.Any(p => p.Lane != 3);
                bool shop = plan.ShopPredicates.Length != 0 || plan.Predicates.Any(p => p.Lane == 3);
                if (ranks != shop) source = source.Replace("#version 450", ranks
                    ? "#version 450\n#define RT2_R_ONLY_RANKS" : "#version 450\n#define RT2_R_ONLY_SHOP", StringComparison.Ordinal);
            }
            if (populationCapacity > Capacity) source = GpuRootWindow.Shader2D(source);
            if (mirrorCount > 0)
                source = GpuIntegerNumerics.ReplaceUnique(source, "#version 450",
                    FormattableString.Invariant($"#version 450\n#define RT2_R_SMALL_HEADER_CAPACITY {mirrorCount}u\n#define RT2_R_SMALL_HEADER_OFFSET {HeaderUIntCount}u"), "R");
            if (fullPlan?.GenericReplay == true)
                source = source.Replace("#version 450", "#version 450\n#define RT2_R_GENERIC_BAG_CAPACITY " +
                    fullPlan.ConfiguredGenericBagCapacity.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            if (privateInput is not null)
            {
                const string bounds = "if (logical >= batch_meta.values[2u]) return;";
                if (!source.Contains(bounds, StringComparison.Ordinal)) throw new InvalidOperationException("R.PrivateInputSeamChanged");
                // An impossible predicate still must not hide a corrupt borrowed ordinal.
                const string reject = "if (plan_meta.values[2u] != 0u) return;";
                if (!source.Contains(reject, StringComparison.Ordinal)) throw new InvalidOperationException("R.PrivateRejectSeamChanged");
                source = source.Replace(reject, string.Empty, StringComparison.Ordinal)
                    .Replace(bounds, "if (logical >= batch_meta.values[2u]) { atomicExchange(output_header.values[3u],2u); return; } " + reject, StringComparison.Ordinal);
            }
            Rid shader = Add(FamilyGpuComputeUtility.CompileShader(rd, source,
                modernCapsule is not null ? "RelicFamilyModernCapsule" : fullPlan is null ? "RelicFamilyR" : "RelicFamilyRfull"));
            Rid pipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, shader, fullPlan is null ? "R.Relic" : "R.RelicFull"));
            if (!rd.ComputePipelineIsValid(pipeline)) throw new InvalidOperationException("RFamilyGpuPipelineInvalid");
            Rid uniformSet = Add(FamilyGpuComputeUtility.CreateUniformSet(rd, shader, buffers));

            timer.Stop();
            var result = new RelicFamilyGpuExecutor(
                rd, pipeline, batchMeta, inputOrdinals, outputHeader, outputOrdinals, uniformSet,
                planTag, Thread.CurrentThread.ManagedThreadId, timer.Elapsed.TotalMilliseconds,
                rd.GetDeviceName()?.Trim() ?? "unknown", workspaceBytes,
                numerical);
            result._privateInput = privateInput; result._privateOutput = privateOutput;
            result._populationCapacity = populationCapacity; result._outputCapacity = outputCapacity;
            result._mirrorCount = mirrorCount;
            result._bonesKBoundary = fullPlan?.UsesBonesKBoundary == true;
            result._owned.AddRange(owned);
            owned.Clear();
            return result;
        }
        catch (Exception ex)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(ex,
                () => FamilyGpuComputeUtility.FreeAll(rd, owned), "R.Initialize");
            throw;
        }
    }

    internal static string ShaderSource(bool rfull, bool bonesKBoundary = false, bool bonesKRouteMask = false,
        bool genericReplay = false, int localStateCapacity = 64,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64, bool openingPrefix = false,
        bool childShuffle = false, bool shopFirstTail = false)
    {
        string source = ShaderTemplate(localStateCapacity, childShuffle, shopFirstTail);
        if (bonesKRouteMask) source = source.Replace(
            "uint logical = batch_meta.values[4u] == 0u ? invocation : input_ordinals.values[invocation];",
            "uint packed=input_ordinals.values[invocation]; nr_route_mask=packed>>24u; uint logical=packed&0xffffffu; if(nr_route_mask==0u || nr_route_mask>3u || logical>=batch_meta.values[2u]) { atomicExchange(output_header.values[3u],1u); return; }", StringComparison.Ordinal);
        string binding = rfull
            ? "layout(set = 0, binding = 13, std430) readonly restrict buffer RfullCapsuleMeta { uint values[]; } rfull_capsule;"
            : string.Empty;
        string functions = genericReplay ? RelicFullGpuPlan.GenericShaderFunctions() : rfull ? FamilyGpuComputeUtility.LoadEmbeddedShader(RfullShaderSuffix) : string.Empty;
        if (openingPrefix) source = source.Replace("#version 450", "#version 450\n#define RFULL_OPENING_PREFIX", StringComparison.Ordinal);
        if (genericReplay) source = source.Replace("#version 450", "#version 450\n#extension GL_EXT_shader_explicit_arithmetic_types_float64 : require", StringComparison.Ordinal);
        if (bonesKBoundary) functions = "#define RFULL_TRACK_HEAVY_ENTRY\n#define BONES_K_MASK " + (bonesKRouteMask ? "1" : "0") + "\nuint nr_heavy_entries; uint nr_route_mask;\n" + functions.Replace(
            "return rfull_prepare_rewards(root) && rfull_capsule_after_rewards(root);",
            FamilyGpuComputeUtility.LoadEmbeddedShader("RelicFullBonesKBoundary.glsl"), StringComparison.Ordinal);
        string filter = rfull ? "if (!rfull_capsule_matches(root)) return;" : string.Empty;
        source = BindCapsule(source, binding, functions, filter);
        if (numericalVariant == GpuNumericalVariant.NativeFloat64) return source;
        if (numericalVariant != GpuNumericalVariant.IntegerRne || !rfull)
            throw new InvalidOperationException("Rfull.UnknownGpuNumericalVariant");
        return RelicFullGpuNumericalSource.IntegerRne(source, genericReplay);
    }

    internal static string ShaderTemplate(int localStateCapacity, bool childShuffle, bool shopFirstTail = false)
    {
        string source = GpuIntegerNumerics.BindHistoricalRootDraws(
            FamilyGpuComputeUtility.LoadEmbeddedShader(ShaderSuffix), "RelicFamily");
        if (childShuffle) source = source.Replace("#version 450", "#version 450\n#define RT2_R_CHILD_SHUFFLE 1", StringComparison.Ordinal);
        if (shopFirstTail) source = source.Replace("#version 450", "#version 450\n#define RT2_R_SHOP_FIRST_TAIL 1", StringComparison.Ordinal);
        source = source.Replace("const int MAX_LOCAL_STATE = 64;", $"const int MAX_LOCAL_STATE = {localStateCapacity};", StringComparison.Ordinal);
        return source;
    }

    // Both capsule implementations wrap the ordinary sequence at the declared
    // boundaries. Shop rank checks can initialize the UpFront stream more than once.
    internal static string BindCapsule(string source, string binding, string functions, string filter,
        bool capsuleOnly = false)
    {
        bool conditional = !capsuleOnly && filter.Length > 0;
        string begin = capsuleOnly ? "#if 0" : conditional
            ? "if (plan_meta.values[3u] != 0u || plan_meta.values[4u] != 0u) {" : "";
        string end = capsuleOnly ? "#endif" : conditional ? "}" : "";
        source = GpuIntegerNumerics.ReplaceUnique(source, RfullBindingMarker, binding, "R");
        source = GpuIntegerNumerics.ReplaceUnique(source, RfullFunctionsMarker, functions, "R");
        source = GpuIntegerNumerics.ReplaceUnique(source, "/*__RT2_RFULL_SEQUENCE_BEGIN__*/", begin, "R");
        source = GpuIntegerNumerics.ReplaceUnique(source, "/*__RT2_RFULL_SEQUENCE_END__*/", end, "R");
        return GpuIntegerNumerics.ReplaceUnique(source, RfullFilterMarker, filter, "R");
    }

    internal static uint[][] PackRfullFixtureBuffers(RelicFullGpuPlan fullPlan)
    {
        RelicFamilyPlan plan = fullPlan.SequencePlan;
        uint[] shopPredicates = PackShopPredicates(plan.ShopPredicates, out uint[] shopTargets);
        return
        [
            plan.Pool.DenseRelicIds.Select(value => (uint)value).ToArray(),
            plan.Pool.EntryFlags.Select(value => (uint)value).ToArray(),
            PackBuckets(plan.Pool),
            PackPlanMeta(plan),
            PackPredicates(plan.Predicates),
            plan.PredicateTargetIndexes.Select(value => (uint)value).ToArray(),
            plan.TrackedInitialPositions.Select(value => (uint)value).ToArray(),
            shopPredicates,
            shopTargets,
            fullPlan.CapsuleMetadata
        ];
    }

    public FamilyCandidateSet Execute(
        FamilyCandidateSet input,
        CancellationToken cancellationToken,
        out RelicFamilyGpuBatchMetrics metrics)
    {
        if (_privateInput is not null || _privateOutput is not null) throw new InvalidOperationException("R.PrivateTransportRequiresPrivateEntry");
        if (!input.IsDense && input.Count > CompactInputCapacity && input.Count <= Capacity)
            return ExecutePublicCompactWindows(input, cancellationToken, out metrics);
        return ExecuteCore(input, input.Count, cancellationToken, out metrics)!;
    }

    internal FamilyCandidateSet ExecutePrivate(SearchBatch batch, int count, CancellationToken token,
        out RelicFamilyGpuBatchMetrics metrics)
    {
        if (_privateInput is null || _privateOutput is not null) throw new InvalidOperationException("R.PrivateTerminalPortsRequired");
        _privateInput.CheckPopulation(batch, count);
        return ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics)!;
    }

    internal int ExecutePrivateStage(SearchBatch batch, int count, CancellationToken token, out RelicFamilyGpuBatchMetrics metrics)
    {
        if (_privateOutput is null || (_privateInput is null && count != batch.BatchCandidateCount)) throw new InvalidOperationException("R.PrivateStagePortsRequired");
        _privateOutput.CheckPopulation(batch, count);
        _privateInput?.CheckPopulation(batch, count);
        ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics);
        return metrics.Survivors;
    }

    private FamilyCandidateSet? ExecuteCore(FamilyCandidateSet input, int inputCount,
        CancellationToken cancellationToken, out RelicFamilyGpuBatchMetrics metrics)
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        LastRouteA = LastRouteB = LastEarlyHeavy = LastLateHeavy = LastEarlyPass = LastLatePass = 0;
        if (inputCount == 0)
        {
            metrics = new RelicFamilyGpuBatchMetrics();
            return FamilyCandidateSet.FromSortedAbi1(input.Batch, []);
        }
        if (inputCount > _populationCapacity) throw new InvalidOperationException("RFamilyGpuInputExceedsCapacity");
        if (!input.IsDense && inputCount > CompactInputCapacity)
            throw new InvalidOperationException("RFamilyCompactInputExceedsTransferCapacity");

        var canonicalTimer = Stopwatch.StartNew();
        var timer = Stopwatch.StartNew();
        Span<uint> meta = FamilyGpuComputeUtility.UInt32Span(_metadataBytes);
        meta[0] = unchecked((uint)input.Batch.BatchBase); meta[1] = unchecked((uint)(input.Batch.BatchBase >> 32));
        meta[2] = checked((uint)input.Batch.BatchCandidateCount); meta[3] = checked((uint)inputCount);
        meta[4] = input.IsDense && _privateInput is null ? 0u : 1u; meta[5] = (uint)_outputCapacity;
        FamilyGpuComputeUtility.UpdateBytes(_rd, _batchMeta, _metadataBytes, "RFamilyBatchMeta");
        _headerResetBytes ??= FamilyGpuComputeUtility.ToBytes(CreateHeader(_planTag, _bonesKBoundary, _mirrorCount));
        FamilyGpuComputeUtility.UpdateBytes(_rd, _outputHeader, _headerResetBytes, "RFamilyOutputHeader");
        timer.Stop();
        double metadataUploadMs = timer.Elapsed.TotalMilliseconds;
        double compactPackAllocationMs = 0d;
        double compactPackConvertValidateMs = 0d;
        long compactPackAllocatedBytes = 0L;
        double compactUploadStagingMs = 0d;
        long compactUploadStagingAllocatedBytes = 0L;
        double compactBufferUpdateMs = 0d;
        if (!input.IsDense && _privateInput is null)
        {
            long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
            timer.Restart();
            byte[] packedBytes = FamilyGpuComputeUtility.PackAbi1UInt32(input);
            timer.Stop();
            compactPackConvertValidateMs = timer.Elapsed.TotalMilliseconds;
            compactPackAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;

            timer.Restart();
            FamilyGpuComputeUtility.UpdateBytes(_rd, _inputOrdinals, packedBytes, "RFamilyCompactInput");
            timer.Stop();
            compactBufferUpdateMs = timer.Elapsed.TotalMilliseconds;
        }

        cancellationToken.ThrowIfCancellationRequested();
        timer.Restart();
        long list = _rd.ComputeListBegin();
        int candidatesPerGroup = WorkgroupSize * SeedsPerInvocation;
        uint groups = checked((uint)((inputCount + candidatesPerGroup - 1) / candidatesPerGroup));
        try
        {
            _rd.ComputeListBindComputePipeline(list, _pipeline);
            _rd.ComputeListBindUniformSet(list, _uniformSet, 0);
            if (_populationCapacity > Capacity) GpuRootWindow.Dispatch(_rd, list, groups);
            else _rd.ComputeListDispatch(list, groups, 1u, 1u);
        }
        finally { _rd.ComputeListEnd(); }
        uint headerBytes = checked((uint)ActiveHeaderUIntCount * sizeof(uint));
        var pendingHeader = FamilyGpuReadback.Queue(_rd, _outputHeader, 0u, headerBytes, "R.Header");
        timer.Stop();
        double commandMs = timer.Elapsed.TotalMilliseconds;
        (double submitMs, double syncMs) = FamilyGpuComputeUtility.SubmitAndSync(_rd, "R.Relic");
        cancellationToken.ThrowIfCancellationRequested();

        timer.Restart();
        byte[] rawHeader = pendingHeader.GetData();
        ReadOnlySpan<uint> header = FamilyGpuComputeUtility.UInt32Span(rawHeader);
        int processedCount = ValidateHeader(header, inputCount);
        LastEarlyHeavy = header[6]; LastLateHeavy = header[7];
        if (_bonesKBoundary) { LastEarlyPass = header[8]; LastLatePass = header[9]; LastRouteA=header[10]; LastRouteB=header[11]; }
        if (_bonesKBoundary && (header[10] > inputCount || header[11] > inputCount || header[6] > header[11] || header[7] > header[10] || header[6] > inputCount || header[7] > inputCount ||
            header[8] > header[6] || header[9] > header[7] || header[2] < Math.Max(header[8], header[9]) ||
            header[2] > (ulong)header[8] + header[9])) throw new InvalidDataException("R.BonesBoundaryRouteCountersInvalid");
        int survivorCount = checked((int)header[2]);
        byte[] rawOrdinals = _privateOutput is not null || survivorCount == 0 ? [] : _rd.BufferGetData(
            _outputOrdinals, 0u, checked((uint)(survivorCount * sizeof(uint))));
        timer.Stop();
        FamilyCandidateSet? result = null;
        if (_privateOutput is null)
        {
            if (rawOrdinals.Length != survivorCount * sizeof(uint)) throw new InvalidDataException("R.PayloadLengthMismatch");
            ReadOnlySpan<uint> packed = FamilyGpuComputeUtility.UInt32Span(rawOrdinals);
            var survivors = new ulong[survivorCount];
            for (int index = 0; index < survivors.Length; index++) survivors[index] = packed[index];
            if (survivors.Length > 1) Array.Sort(survivors);
            result = FamilyCandidateSet.FromSortedAbi1(input.Batch, survivors);
        }
        FamilyCandidateSet? smallOutput = null;
        if (survivorCount > 0 && survivorCount <= _mirrorCount)
            smallOutput = PrivateOrdinalBuffer.FromGpuOrdinals(input.Batch, header.Slice(HeaderUIntCount, survivorCount));
        canonicalTimer.Stop();
        metrics = new RelicFamilyGpuBatchMetrics(
            inputCount, processedCount, survivorCount, groups,
            metadataUploadMs,
            compactPackAllocationMs, compactPackConvertValidateMs, compactPackAllocatedBytes,
            compactUploadStagingMs, compactUploadStagingAllocatedBytes, compactBufferUpdateMs,
            commandMs, submitMs, syncMs,
            timer.Elapsed.TotalMilliseconds, rawHeader.LongLength + rawOrdinals.LongLength,
            canonicalTimer.Elapsed.TotalMilliseconds) { SmallOutput = smallOutput };
        return result;
    }

    public void Dispose()
    {
        AssertOwnerThread();
        if (_disposed) return;
        _disposed = true;
        // Execute completes each Submit/Sync pair before returning.
        FamilyGpuComputeUtility.FreeAll(_rd, _owned);
    }

    private void AssertOwnerThread()
    {
        if (Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("RFamilyGpuOwnerThreadMismatch");
    }

    private int ValidateHeader(ReadOnlySpan<uint> header, int inputCount)
    {
        if (header.Length != ActiveHeaderUIntCount || header[0] != HeaderMagic || header[1] != HeaderAbi || header[5] != _planTag)
            throw new InvalidDataException("RFamilyGpuHeaderIdentityMismatch");
        int survivors = checked((int)header[2]);
        int overflow = checked((int)header[3]);
        int processed = checked((int)header[4]);
        if (overflow == 3)
            throw new InvalidDataException("RFamilyOpeningPrefixBagCapacityExceeded");
        if (overflow is >= 256 and < 286)
            throw new InvalidDataException("RFamilyOpeningPrefixContinuationUnavailable:Source" + (overflow - 256));
        if (overflow != 0 || survivors < 0 || survivors > processed || processed != inputCount || survivors > _outputCapacity)
            throw new InvalidDataException(
                $"RFamilyGpuHeaderInvalid:survivors={survivors};processed={processed};input={inputCount};overflow={overflow}");
        return processed;
    }

    private static uint[] CreateHeader(uint planTag, bool bonesKBoundary, int mirrorCount)
    {
        var header = new uint[bonesKBoundary ? 12 : HeaderUIntCount + mirrorCount];
        header[0] = HeaderMagic;
        header[1] = HeaderAbi;
        header[5] = planTag;
        // A missing single write must not look like a real hit at ordinal zero.
        if (mirrorCount > 0) header.AsSpan(HeaderUIntCount).Fill(uint.MaxValue);
        return header;
    }

    private static uint[] PackPlanMeta(RelicFamilyPlan plan) =>
    [
        checked((uint)plan.Pool.BucketCount), checked((uint)plan.LastRequiredBucket),
        plan.AlwaysReject ? 1u : 0u, checked((uint)plan.Predicates.Length),
        checked((uint)plan.ShopPredicates.Length), OutputCapacity,
        checked((uint)plan.LocalStateCapacity), SeedsPerInvocation,
        .. plan.PositiveDepthByLane.Select(value => (uint)value),
        .. plan.ExclusionDepthByLane.Select(value => (uint)value),
        .. plan.TrackedOffsetsByLane.Select(value => (uint)value),
        .. plan.TrackedCountsByLane.Select(value => (uint)value),
        .. plan.RemovedCountsByLane.Select(value => (uint)value)
    ];

    private static uint[] PackBuckets(RelicFamilyPool pool)
    {
        var output = new uint[checked(pool.BucketCount * 4)];
        for (int index = 0; index < pool.BucketCount; index++)
        {
            int offset = index * 4;
            output[offset] = checked((uint)pool.BucketOffsets[index]);
            output[offset + 1] = checked((uint)pool.BucketLengths[index]);
            output[offset + 2] = pool.BucketScopes[index] |
                                 ((uint)pool.BucketKinds[index] << 8) |
                                 ((uint)pool.DrawDirections[index] << 16);
        }
        return output;
    }

    private static uint[] PackPredicates(RelicFamilyPredicate[] predicates)
    {
        var output = new uint[checked(predicates.Length * 9)];
        for (int index = 0; index < predicates.Length; index++)
        {
            RelicFamilyPredicate p = predicates[index];
            int o = index * 9;
            output[o] = p.Lane; output[o + 1] = p.RangeMode; output[o + 2] = p.RangeValue;
            output[o + 3] = checked((uint)p.AnyOffset); output[o + 4] = p.AnyCount;
            output[o + 5] = checked((uint)p.AllOffset); output[o + 6] = p.AllCount;
            output[o + 7] = checked((uint)p.BanOffset); output[o + 8] = p.BanCount;
        }
        return output;
    }

    private static uint[] PackShopPredicates(RelicFamilyShopPredicate[] predicates, out uint[] targets)
    {
        var output = new uint[checked(predicates.Length * 4)];
        var allTargets = new List<uint>();
        for (int index = 0; index < predicates.Length; index++)
        {
            RelicFamilyShopPredicate p = predicates[index];
            int o = index * 4;
            output[o] = p.Count; output[o + 1] = p.OrderMode;
            output[o + 2] = checked((uint)allTargets.Count); output[o + 3] = checked((uint)p.TargetIds.Length);
            allTargets.AddRange(p.TargetIds.Select(value => (uint)value));
        }
        targets = allTargets.ToArray();
        return output;
    }

    private static uint StableTag(string value) =>
        BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0);
}
