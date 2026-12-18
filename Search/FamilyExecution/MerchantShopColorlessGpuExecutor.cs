using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed record MerchantShopColorlessGpuPreparation(uint[] Plan, uint[] Targets,
    string IdentityDefines, string PerformanceSuffix, string InputIdentity, bool EarlyRejection, bool DirectIndex = false);

internal readonly record struct MerchantShopColorlessGpuBatchMetrics(
    MerchantShopColorlessCompactionPath CompactionPath,
    int InputCandidates,
    int ProcessedCandidates,
    int Survivors,
    double UploadMs,
    double CommandMs,
    double SubmitMs,
    double SyncMs,
    double HeaderReadbackMs,
    double PayloadReadbackMs,
    double TypedAllocationMs,
    double DecodePayloadMs,
    double SortMs,
    double ValidationCandidateSetMs,
    long PayloadReadbackAllocatedBytes,
    long HostAllocatedBytes,
    long HeaderReadbackBytes,
    long PayloadReadbackBytes,
    double StablePhase1CommandMs,
    double StablePhase1SubmitMs,
    double StablePhase1SyncMs,
    double StableCountsReadbackMs,
    double StableHostPrefixMs,
    double StableOffsetsUploadMs,
    double StableScatterCommandMs,
    double StableScatterSubmitMs,
    double StableScatterSyncMs,
    long StableCountsReadbackBytes,
    double CanonicalAbi1ReadyMs,
    int Dispatches = 0)
{
    public double ReadbackMs => HeaderReadbackMs + PayloadReadbackMs + StableCountsReadbackMs;
    public double HostMaterializeMs => TypedAllocationMs + DecodePayloadMs + SortMs + ValidationCandidateSetMs;
    public long ReadbackBytes => HeaderReadbackBytes + PayloadReadbackBytes + StableCountsReadbackBytes;
    public double PhysicalMs => UploadMs + CommandMs + SubmitMs + SyncMs + ReadbackMs + StableHostPrefixMs + StableOffsetsUploadMs;
    public double CandidatesPerSecond => PhysicalMs <= 0d ? 0d : InputCandidates * 1000d / PhysicalMs;
}

/// <summary>
/// Family-specific GPU resources and synchronous batch execution. The unified
/// FamilyExecutionContext guarantees that every method is called on its single
/// session GPU owner thread; this class creates no thread, Task, or queue.
/// </summary>
internal sealed partial class MerchantShopColorlessGpuExecutor : IDisposable
{
    internal const string PrivateCompactPrefixHashRevision = ".CompactPrefixHash.20261206.v1";
    internal const int WorkgroupSize = 64;
    internal const int SeedsPerInvocation = 8;
    internal const int Capacity = FamilyPhysicalExecutionDefaults.DefaultCandidateBatchSize;
    internal const int CompactInputCapacity = 1 << 22;
    internal const int SurvivorCapacity = 1 << 22;
    internal const int MaximumInvocationCount = Capacity / SeedsPerInvocation;
    internal const int MaximumWorkgroupCount = Capacity / (WorkgroupSize * SeedsPerInvocation);
    internal const int StableKeepMaskBytes = MaximumInvocationCount * sizeof(uint);
    internal const int StableBlockCountBytes = MaximumWorkgroupCount * sizeof(uint);
    internal const int StableBlockOffsetBytes = MaximumWorkgroupCount * sizeof(uint);

    private const uint HeaderMagic = 0x53464D52u; // "SFMR"
    private const uint HeaderAbi = 1u;
    private const int HeaderUIntCount = 8;
    private const string ShaderSuffix = "MerchantShopColorless.comp.glsl";
    private const string StableScatterShaderSuffix = "MerchantShopColorlessStableScatter.comp.glsl";

    private readonly RenderingDevice _rd;
    private readonly List<Rid> _owned = new();
    private readonly Rid _pipeline;
    private readonly Rid _batchMeta;
    private readonly Rid _inputOrdinals;
    private readonly Rid _compactPrefixHashTable;
    private readonly Rid _outputHeader;
    private readonly Rid _outputOrdinals;
    private readonly Rid _uniformSet;
    private readonly bool _stableEnabled;
    private readonly Rid _stablePhase1Pipeline;
    private readonly Rid _stablePhase1UniformSet;
    private readonly Rid _stableScatterPipeline;
    private readonly Rid _stableScatterUniformSet;
    private readonly Rid _stableKeepMasks;
    private readonly Rid _stableBlockCounts;
    private readonly Rid _stableBlockOffsets;
    private readonly uint _planTag;
    private readonly string _performanceSuffix;
    private readonly int _ownerThreadId;
    private readonly byte[] _metadataBytes = new byte[7 * sizeof(uint)];
    private readonly byte[] _headerResetBytes;
    private bool _disposed;
    private PrivateOrdinalBuffer? _privateInput, _privateOutput;
    private readonly int _rootCapacity = GpuRootStorageBudget.Current?.RootCapacity ?? Capacity;
    private int _outputCapacity;
    private int OutputCapacity => _outputCapacity;

    private MerchantShopColorlessGpuExecutor(
        RenderingDevice rd,
        Rid pipeline,
        Rid batchMeta,
        Rid inputOrdinals,
        Rid compactPrefixHashTable,
        Rid outputHeader,
        Rid outputOrdinals,
        Rid uniformSet,
        bool stableEnabled,
        Rid stablePhase1Pipeline,
        Rid stablePhase1UniformSet,
        Rid stableScatterPipeline,
        Rid stableScatterUniformSet,
        Rid stableKeepMasks,
        Rid stableBlockCounts,
        Rid stableBlockOffsets,
        uint planTag,
        int ownerThreadId,
        double setupMs,
        string deviceName,
        string performanceSuffix)
    {
        _rd = rd;
        _pipeline = pipeline;
        _batchMeta = batchMeta;
        _inputOrdinals = inputOrdinals;
        _compactPrefixHashTable = compactPrefixHashTable;
        _outputHeader = outputHeader;
        _outputOrdinals = outputOrdinals;
        _uniformSet = uniformSet;
        _stableEnabled = stableEnabled;
        _stablePhase1Pipeline = stablePhase1Pipeline;
        _stablePhase1UniformSet = stablePhase1UniformSet;
        _stableScatterPipeline = stableScatterPipeline;
        _stableScatterUniformSet = stableScatterUniformSet;
        _stableKeepMasks = stableKeepMasks;
        _stableBlockCounts = stableBlockCounts;
        _stableBlockOffsets = stableBlockOffsets;
        _planTag = planTag;
        _headerResetBytes = FamilyGpuComputeUtility.ToBytes(CreateHeader(planTag));
        _ownerThreadId = ownerThreadId;
        SetupMs = setupMs;
        DeviceName = deviceName;
        _performanceSuffix = performanceSuffix;
    }

    public double SetupMs { get; }
    public string DeviceName { get; }
    public bool StableOrderedCompactionEnabled => _stableEnabled;
    public string PhysicalImplementationRevision => (_stableEnabled
        ? FamilyPhysicalImplementationRevisions.MerchantShopColorlessStableOrderedCompaction
        : FamilyPhysicalImplementationRevisions.MerchantShopColorlessAtomicAppendHostSort) + _performanceSuffix;

    internal static MerchantShopColorlessGpuPreparation PrepareInputs(ExactSearchEvaluationProjection evaluation,
        Beta111MerchantColorlessAuthority authority, string identity)
    {
        if (authority.UsesModern113 && authority.HasExactV1Inputs)
            return PrepareObservationInputs(evaluation, authority, identity);
        uint[] plan = PackPlan(evaluation, authority, out var targets, out var defines);
        if (authority.UsesModern113)
        {
            var calls = authority.Calls;
            defines += FormattableString.Invariant($"\n#define RT2_S_BEFORE_U {calls.Uncommon - 1}u\n#define RT2_S_BETWEEN {calls.Rare - calls.Uncommon - 1}u\n#define RT2_S_AFTER_R {calls.Total - calls.Rare}u\n");
        }
        return new(plan, targets, defines, PartyEarlyRejectionRevision(evaluation, authority.PlayersCount) + authority.RuleRevision,
            identity, HasEarlyRejectionOpportunity(evaluation, authority.PlayersCount));
    }

    private static MerchantShopColorlessGpuPreparation PrepareObservationInputs(ExactSearchEvaluationProjection evaluation,
        Beta111MerchantColorlessAuthority authority, string identity)
    {
        const uint wildcard = uint.MaxValue;
        const uint absent = uint.MaxValue - 1;
        // The canonical fixed-slot evaluator treats any non-Uncommon value as Rare.
        var fixedSlots = evaluation.MerchantColorlessConditions.Select(condition => condition.Slot is MerchantColorlessSlot.Uncommon or MerchantColorlessSlot.Rare
            ? condition : condition with { Slot = MerchantColorlessSlot.Rare }).ToList();
        var unordered = new List<MerchantColorlessSequenceSearchCondition>();
        foreach (var sequence in evaluation.MerchantColorlessSequenceConditions)
        {
            if (sequence.IsEmpty) continue;
            if (sequence.OrderMode == CombatRewardSequenceOrderMode.Unordered && sequence.Count > 1)
            {
                unordered.Add(sequence);
                continue;
            }
            // A one-shop unordered sequence has the same single fixed slot.
            for (int slot = 0; slot < sequence.Count; slot++)
                if (sequence.Slots[slot] is { } target) fixedSlots.Add(new(slot + 1, sequence.Slot, target));
        }

        // Keep binding 3 for both shader families, including fixed-only
        // observations. The plan holds offsets into the target buffer.
        ulong shopsHash = XxHash64.Hash("shops"u8, 0UL);
        var plan = new List<uint> { 0u, (uint)authority.PlayerSlotIndex, (uint)shopsHash, (uint)(shopsHash >> 32) };
        var targets = new List<uint>();

        uint uncommonCanonical = PackCanonicalIndexes(authority.UncommonPool, targets);
        uint rareCanonical = PackCanonicalIndexes(authority.RarePool, targets);
        uint TargetIndex(IReadOnlyList<ModelKey> pool, ModelKey key)
        {
            int index = IndexOf(pool, key);
            return index < 0 ? absent : (uint)index;
        }
        var packedSequences = unordered.Select(sequence => {
            var pool = sequence.Slot == MerchantColorlessSlot.Uncommon ? authority.UncommonPool : authority.RarePool;
            var required = sequence.Slots.Take(sequence.Count).Where(key => key.HasValue)
                .Select(key => TargetIndex(pool, key.GetValueOrDefault())).ToArray();
            return (sequence.Slot, sequence.Count, RequiredCount: required.Length,
                Requirements: required.GroupBy(index => index).Select(group => (Index: group.Key, Count: group.Count())).ToArray());
        }).ToArray();

        int previousCall = 0;
        for (int merchant = 1; merchant <= Beta111NormalMerchantColorlessSequenceProjector.MerchantCount; merchant++)
        foreach (var slot in new[] { MerchantColorlessSlot.Uncommon, MerchantColorlessSlot.Rare })
        {
            var slotTargets = fixedSlots.Where(c => c.MerchantOrdinal == merchant && c.Slot == slot)
                .Select(c => c.TargetCardKey).Distinct().ToArray();
            var slotSequences = packedSequences.Where(sequence => sequence.Slot == slot && sequence.Count >= merchant).ToArray();
            if (slotTargets.Length == 0 && slotSequences.Length == 0) continue;
            bool uncommon = slot == MerchantColorlessSlot.Uncommon;
            var pool = uncommon ? authority.UncommonPool : authority.RarePool;
            int call = authority.Calls.At(merchant, uncommon);
            uint fixedTarget = slotTargets.Length switch { 0 => wildcard, 1 => TargetIndex(pool, slotTargets[0]), _ => absent };
            uint fixedTargetOffset = (uint)targets.Count;
            targets.Add(fixedTarget);
            uint checkStart = (uint)targets.Count;
            uint checkCount = 0;
            foreach (var sequence in slotSequences)
            {
                int remaining = sequence.Count - merchant;
                // No observed prefix can disprove this sequence while every
                // required identity could still fit in the remaining slots.
                if (remaining >= sequence.RequiredCount) continue;
                targets.AddRange([(uint)remaining, (uint)sequence.Requirements.Length]);
                foreach (var requirement in sequence.Requirements)
                    targets.AddRange([requirement.Index, (uint)requirement.Count]);
                checkCount++;
            }
            int historyIndex = (uncommon ? 0 : Beta111NormalMerchantColorlessSequenceProjector.MerchantCount) + merchant - 1;
            plan.AddRange([(uint)(call - previousCall - 1), (uint)pool.Count, fixedTargetOffset,
                uncommon ? uncommonCanonical : rareCanonical, (uint)historyIndex, (uint)merchant, checkStart, checkCount]);
            plan[0]++;
            previousCall = call;
        }

        string defines = "\n#define RT2_S_ABSOLUTE_OBSERVATIONS 1\n";
        if (uncommonCanonical != wildcard || rareCanonical != wildcard) defines += "#define RT2_S_OBSERVATION_CANONICAL 1\n";
        if (packedSequences.Length != 0) defines += "#define RT2_S_OBSERVATION_SEQUENCES 1\n";
        bool singleFixed = plan[0] == 1 && packedSequences.Length == 0;
        if (singleFixed)
            defines += FormattableString.Invariant($"#define RT2_S_SINGLE_OBSERVATION_GAP {plan[4]}u\n");
        bool powerOfTwo = singleFixed && plan[5] > 1 &&
            System.Numerics.BitOperations.IsPow2(plan[5]);
        if (powerOfTwo)
            defines += FormattableString.Invariant($"#define RT2_S_SINGLE_INDEX_SHIFT {64 - System.Numerics.BitOperations.Log2(plan[5])}u\n");
        bool pairBurn = string.Equals(System.Environment.GetEnvironmentVariable("RT2_S_PAIR_BURN"), "on", StringComparison.OrdinalIgnoreCase);
        if (pairBurn) defines += "#define RT2_S_PAIR_BURN 1\n";
        return new(plan.ToArray(), targets.ToArray(), defines,
            PartyEarlyRejectionRevision(evaluation, authority.PlayersCount) + authority.RuleRevision +
            (pairBurn ? ".PairedBurn.v1" : "") + ".PreparedObservations.v1" + (powerOfTwo ? ".HighIndex.v1" : ""),
            identity, HasEarlyRejectionOpportunity(evaluation, authority.PlayersCount), powerOfTwo);
    }

    public static MerchantShopColorlessGpuExecutor Create(RenderingDevice rd, MerchantShopColorlessGpuPreparation request,
        MerchantShopColorlessCompactionPath compactionPath) => Create(rd, request, compactionPath, null, null);
    internal static MerchantShopColorlessGpuExecutor Create(
        RenderingDevice rd,
        MerchantShopColorlessGpuPreparation request,
        MerchantShopColorlessCompactionPath compactionPath,
        PrivateOrdinalBuffer? privateInput, PrivateOrdinalBuffer? privateOutput)
    {
        if (privateInput is not null && ReferenceEquals(privateInput, privateOutput)) throw new ArgumentException("S.PrivateBuffersAlias");
        if ((privateInput is not null || privateOutput is not null) && compactionPath == MerchantShopColorlessCompactionPath.StableOrderedCompaction)
            throw new ArgumentException("S.PrivateAppendRequiresAtomicPath");
        ArgumentNullException.ThrowIfNull(rd);
        ArgumentNullException.ThrowIfNull(request);
        var timer = Stopwatch.StartNew();
        var owned = new List<Rid>();
        try
        {
            Rid Add(Rid rid) { owned.Add(rid); return rid; }
            bool stableEnabled = compactionPath == MerchantShopColorlessCompactionPath.StableOrderedCompaction;
            string performanceSuffix = request.PerformanceSuffix;
            if (privateInput is not null) performanceSuffix += PrivateCompactPrefixHashRevision;
            uint[] plan = request.Plan, targets = request.Targets;
            string identityDefines = request.IdentityDefines;
            uint planTag = StableTag(
                request.InputIdentity + "|" + (stableEnabled
                    ? FamilyPhysicalImplementationRevisions.MerchantShopColorlessStableOrderedCompaction
                    : FamilyPhysicalImplementationRevisions.MerchantShopColorlessAtomicAppendHostSort) + performanceSuffix);

            Rid batchMeta = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, 7 * sizeof(uint)));
            Rid inputOrdinals = privateInput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(
                rd, privateOutput is null ? CompactInputCapacity * 2 * sizeof(uint) : sizeof(uint)));
            Rid planBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytes(plan)));
            Rid targetBuffer = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd, FamilyGpuComputeUtility.ToBytesNonEmpty(targets)));
            Rid outputHeader = Add(FamilyGpuComputeUtility.CreateStorageBuffer(rd,
                FamilyGpuComputeUtility.ToBytes(CreateHeader(planTag))));
            bool large = GpuRootStorageBudget.Current is not null;
            int publicOutputCapacity = privateInput is null ? (large ? Capacity : SurvivorCapacity) :
                (large ? SurvivorCapacity : Capacity);
            Rid outputOrdinals = privateOutput?.Buffer ?? Add(FamilyGpuComputeUtility.AllocateStorageBuffer(
                rd, publicOutputCapacity * 2 * sizeof(uint)));

            string source = FamilyGpuComputeUtility.LoadFamilyShaderWithVisibleSeedRootHash(ShaderSuffix);
            source = ConfigureEarlyRejection(source, request.EarlyRejection);
            if (identityDefines.Length != 0) source = source.Insert("#version 450".Length, identityDefines);
            Rid compactPrefixHashTable = default;
            // The private compact path already carries root-window-relative ordinals.
            // Reconstruct the same roots from a small per-window xxHash prefix table.
            // The ordinary dense and public ABI1 bodies keep their existing codec.
            // All paths reuse the same merchant predicate and RNG body.
            if (privateInput is not null)
            {
                int rootCapacity = GpuRootStorageBudget.Current?.RootCapacity ?? Capacity;
                compactPrefixHashTable = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(
                    rd, NeowPrefixHashCache.TableWordsFor(rootCapacity) * sizeof(uint)));
                source = ConfigureCompactPrefixHash(source);
                const string read = "make_u64(compact_input.values[input_index * 2u], compact_input.values[input_index * 2u + 1u])";
                if (!source.Contains(read, StringComparison.Ordinal)) throw new InvalidOperationException("S.PrivateInputSeamChanged");
                string address = large ? "input_index + batch_meta.values[6u]" : "input_index";
                source = source.Replace(read, $"uint64_t(compact_input.values[{address}])", StringComparison.Ordinal)
                    .Replace("if (logical_ordinal >= uint64_t(batch_meta.values[2u])) return;",
                        "if (logical_ordinal >= uint64_t(batch_meta.values[2u])) { atomicExchange(output_header.values[3u],2u); return; }", StringComparison.Ordinal);
            }
            if (privateOutput is not null)
            {
                const string low = "compact_output.values[slot * 2u] = uint(logical_ordinal);";
                const string high = "compact_output.values[slot * 2u + 1u] = uint(logical_ordinal >> 32u);";
                if (!source.Contains(low, StringComparison.Ordinal) || !source.Contains(high, StringComparison.Ordinal)) throw new InvalidOperationException("S.PrivateOutputSeamChanged");
                source = source.Replace(low, "compact_output.values[slot] = uint(logical_ordinal);", StringComparison.Ordinal).Replace(high, "", StringComparison.Ordinal);
            }
            // Stable public passes operate on bounded 1-D slices; only a resident
            // atomic append can dispatch the entire large root in one command.
            if (large && privateOutput is not null) source = GpuRootWindow.Shader2D(source);
            Rid shader = Add(FamilyGpuComputeUtility.CompileShader(rd, source, "MerchantShopColorlessFamilyS"));
            Rid pipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, shader, "S.MerchantShopColorless"));
            if (!rd.ComputePipelineIsValid(pipeline))
                throw new InvalidOperationException("SFamilyGpuPipelineInvalid");
            Rid[] buffers = [batchMeta, inputOrdinals, planBuffer, targetBuffer, outputHeader, outputOrdinals];
            Rid uniformSet = Add(FamilyGpuComputeUtility.CreateUniformSet(rd, shader,
                compactPrefixHashTable.IsValid ? [.. buffers, compactPrefixHashTable] : buffers));

            Rid stablePhase1Pipeline = default;
            Rid stablePhase1UniformSet = default;
            Rid stableScatterPipeline = default;
            Rid stableScatterUniformSet = default;
            Rid stableKeepMasks = default;
            Rid stableBlockCounts = default;
            Rid stableBlockOffsets = default;
            if (stableEnabled)
            {
                stableKeepMasks = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, StableKeepMaskBytes));
                stableBlockCounts = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, StableBlockCountBytes));
                stableBlockOffsets = Add(FamilyGpuComputeUtility.AllocateStorageBuffer(rd, StableBlockOffsetBytes));

                string stablePhase1Source = EnableStableOrderedCompaction(source);
                Rid stablePhase1Shader = Add(FamilyGpuComputeUtility.CompileShader(
                    rd, stablePhase1Source, "MerchantShopColorlessFamilySStablePhase1"));
                stablePhase1Pipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, stablePhase1Shader, "S.StablePhase1"));
                if (!rd.ComputePipelineIsValid(stablePhase1Pipeline))
                    throw new InvalidOperationException("SFamilyStablePhase1PipelineInvalid");
                stablePhase1UniformSet = Add(FamilyGpuComputeUtility.CreateUniformSet(rd, stablePhase1Shader, new[]
                {
                    batchMeta, inputOrdinals, planBuffer, targetBuffer, outputHeader, outputOrdinals,
                    stableKeepMasks, stableBlockCounts
                }));

                string scatterSource = FamilyGpuComputeUtility.LoadEmbeddedShader(StableScatterShaderSuffix);
                Rid scatterShader = Add(FamilyGpuComputeUtility.CompileShader(
                    rd, scatterSource, "MerchantShopColorlessFamilySStableScatter"));
                stableScatterPipeline = Add(FamilyGpuComputeUtility.CreateComputePipeline(rd, scatterShader, "S.StableScatter"));
                if (!rd.ComputePipelineIsValid(stableScatterPipeline))
                    throw new InvalidOperationException("SFamilyStableScatterPipelineInvalid");
                stableScatterUniformSet = Add(FamilyGpuComputeUtility.CreateUniformSet(rd, scatterShader, new[]
                {
                    batchMeta, stableKeepMasks, stableBlockOffsets, outputHeader, outputOrdinals
                }));
            }

            timer.Stop();
            var result = new MerchantShopColorlessGpuExecutor(
                rd, pipeline, batchMeta, inputOrdinals, compactPrefixHashTable, outputHeader, outputOrdinals,
                uniformSet, stableEnabled, stablePhase1Pipeline, stablePhase1UniformSet,
                stableScatterPipeline, stableScatterUniformSet, stableKeepMasks, stableBlockCounts,
                stableBlockOffsets, planTag, Thread.CurrentThread.ManagedThreadId,
                timer.Elapsed.TotalMilliseconds, rd.GetDeviceName()?.Trim() ?? "unknown", performanceSuffix);
            result._outputCapacity = privateOutput?.ElementCapacity ?? publicOutputCapacity;
            result._privateInput = privateInput; result._privateOutput = privateOutput;
            result._owned.AddRange(owned);
            owned.Clear();
            return result;
        }
        catch (Exception ex)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(ex,
                () => FamilyGpuComputeUtility.FreeAll(rd, owned), "S.Initialize");
            throw;
        }
    }

    public FamilyCandidateSet Execute(FamilyCandidateSet input, CancellationToken token, out MerchantShopColorlessGpuBatchMetrics metrics)
    {
        if (_privateInput is not null || _privateOutput is not null) throw new InvalidOperationException("S.PrivateEntryRequired");
        // Public output has the same bounded capacity as compact upload. Dense
        // inputs also need windows: legal small/modded pools can pass every root.
        if (input.Count > _rootCapacity) throw new InvalidOperationException("SFamilyGpuInputExceedsPhysicalBatch");
        if (input.Count > (input.IsDense ? OutputCapacity : Math.Min(CompactInputCapacity, OutputCapacity)))
            return ExecutePublicWindows(input, token, out metrics);
        return ExecuteCore(input, input.Count, token, out metrics)!;
    }
    internal FamilyCandidateSet ExecutePrivate(SearchBatch batch, int count, CancellationToken token, out MerchantShopColorlessGpuBatchMetrics metrics)
    {
        if (_privateInput is null || _privateOutput is not null) throw new InvalidOperationException("S.PrivateTerminalPortsRequired");
        _privateInput.CheckPopulation(batch, count);
        if (count > OutputCapacity)
            return ExecutePrivateInputWindows(batch, count, token, out metrics);
        return ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics)!;
    }
    internal int ExecutePrivateStage(SearchBatch batch, int count, CancellationToken token, out MerchantShopColorlessGpuBatchMetrics metrics)
    {
        if (_privateOutput is null || (_privateInput is null && count != batch.BatchCandidateCount)) throw new InvalidOperationException("S.PrivateStagePortsRequired");
        _privateOutput.CheckPopulation(batch, count); _privateInput?.CheckPopulation(batch, count);
        ExecuteCore(FamilyCandidateSet.Dense(batch), count, token, out metrics);
        return metrics.Survivors;
    }
    private FamilyCandidateSet? ExecuteCore(FamilyCandidateSet input, int inputCount, CancellationToken cancellationToken, out MerchantShopColorlessGpuBatchMetrics metrics, int privateInputOffset = 0)
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (inputCount == 0)
        {
            metrics = new MerchantShopColorlessGpuBatchMetrics();
            return FamilyCandidateSet.FromSortedAbi1(input.Batch, Array.Empty<ulong>());
        }
        if (inputCount > _rootCapacity)
            throw new InvalidOperationException("SFamilyGpuInputExceedsPhysicalBatch");
        if (!input.IsDense && inputCount > CompactInputCapacity)
            throw new InvalidOperationException("SFamilyCompactInputExceedsTransferCapacity");
        if (_stableEnabled && input.IsDense)
            return ExecuteStableOrdered(input, cancellationToken, out metrics);

        var canonicalTimer = Stopwatch.StartNew();
        var timer = Stopwatch.StartNew();
        Span<uint> meta = FamilyGpuComputeUtility.UInt32Span(_metadataBytes);
        meta[0] = unchecked((uint)input.Batch.BatchBase); meta[1] = unchecked((uint)(input.Batch.BatchBase >> 32));
        meta[2] = checked((uint)input.Batch.BatchCandidateCount); meta[3] = checked((uint)inputCount);
        meta[4] = input.IsDense && _privateInput is null ? 0u : 1u; meta[5] = (uint)OutputCapacity;
        meta[6] = (uint)privateInputOffset;
        FamilyGpuComputeUtility.UpdateBytes(_rd, _batchMeta, _metadataBytes, "SFamilyBatchMeta");
        FamilyGpuComputeUtility.UpdateBytes(_rd, _outputHeader, _headerResetBytes, "SFamilyOutputHeader");
        if (_compactPrefixHashTable.IsValid)
        {
            uint[] words = NeowPrefixHashCache.BuildTable(input.Batch.BatchBase, input.Batch.BatchCandidateCount, _rootCapacity);
            FamilyGpuComputeUtility.UpdateBytes(_rd, _compactPrefixHashTable, FamilyGpuComputeUtility.ToBytes(words), "S.CompactPrefixHash");
        }
        if (!input.IsDense && _privateInput is null)
        {
            ReadOnlySpan<ulong> ordinals = input.ExportAbi1().Span;
            // S's public transport is genuinely two-word. Copy the complete
            // ABI1 words directly without a second typed staging allocation.
            byte[] packed = MemoryMarshal.AsBytes(ordinals).ToArray();
            FamilyGpuComputeUtility.UpdateBytes(_rd, _inputOrdinals, packed, "SFamilyCompactInput");
        }
        timer.Stop();
        double uploadMs = timer.Elapsed.TotalMilliseconds;

        cancellationToken.ThrowIfCancellationRequested();
        timer.Restart();
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _pipeline);
        _rd.ComputeListBindUniformSet(list, _uniformSet, 0);
        int candidatesPerGroup = WorkgroupSize * SeedsPerInvocation;
        uint groups = checked((uint)((inputCount + candidatesPerGroup - 1) / candidatesPerGroup));
        if (_privateOutput is not null && _rootCapacity > Capacity) GpuRootWindow.Dispatch(_rd, list, groups);
        else _rd.ComputeListDispatch(list, groups, 1u, 1u);
        _rd.ComputeListEnd();
        var pendingHeaderRead = FamilyGpuReadback.Queue(_rd, _outputHeader, 0u, HeaderUIntCount * sizeof(uint), "S.AtomicHeader");
        timer.Stop();
        double commandMs = timer.Elapsed.TotalMilliseconds;

        (double submitMs, double syncMs) = FamilyGpuComputeUtility.SubmitAndSync(_rd, "S.MerchantShopColorless");
        cancellationToken.ThrowIfCancellationRequested();

        timer.Restart();
        byte[] rawHeader = pendingHeaderRead.GetData();
        ReadOnlySpan<uint> header = FamilyGpuComputeUtility.UInt32Span(rawHeader);
        int processedCount = ValidateHeader(header, inputCount);
        int survivorCount = checked((int)header[2]);
        timer.Stop();
        double headerReadbackMs = timer.Elapsed.TotalMilliseconds;

        if (_privateOutput is not null)
        {
            metrics = new MerchantShopColorlessGpuBatchMetrics
            {
                CompactionPath = MerchantShopColorlessCompactionPath.AtomicAppendHostSort,
                InputCandidates = inputCount, ProcessedCandidates = processedCount, Survivors = survivorCount, Dispatches = 1,
                UploadMs = uploadMs, CommandMs = commandMs, SubmitMs = submitMs, SyncMs = syncMs,
                HeaderReadbackMs = headerReadbackMs, HeaderReadbackBytes = rawHeader.LongLength,
                CanonicalAbi1ReadyMs = canonicalTimer.Elapsed.TotalMilliseconds
            };
            return null;
        }
        long payloadAllocationBefore = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        byte[] rawOrdinals = survivorCount == 0
            ? Array.Empty<byte>()
            : _rd.BufferGetData(_outputOrdinals, 0u, checked((uint)(survivorCount * 2 * sizeof(uint))));
        timer.Stop();
        double payloadReadbackMs = timer.Elapsed.TotalMilliseconds;
        long payloadReadbackAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - payloadAllocationBefore;

        long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        var survivors = new ulong[survivorCount];
        timer.Stop();
        double typedAllocationMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        if (rawOrdinals.Length != checked(survivorCount * sizeof(ulong)))
            throw new InvalidDataException("SFamilyGpuPayloadLengthMismatch");
        if (rawOrdinals.Length > 0)
            Buffer.BlockCopy(rawOrdinals, 0, survivors, 0, rawOrdinals.Length);
        timer.Stop();
        double decodePayloadMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        if (survivors.Length > 1) Array.Sort(survivors);
        timer.Stop();
        double sortMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        FamilyCandidateSet result = FamilyCandidateSet.FromSortedAbi1(input.Batch, survivors);
        timer.Stop();
        double validationCandidateSetMs = timer.Elapsed.TotalMilliseconds;
        long hostAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;
        canonicalTimer.Stop();
        metrics = new MerchantShopColorlessGpuBatchMetrics(
            MerchantShopColorlessCompactionPath.AtomicAppendHostSort,
            inputCount, processedCount, survivors.Length,
            uploadMs, commandMs, submitMs, syncMs,
            headerReadbackMs, payloadReadbackMs,
            typedAllocationMs, decodePayloadMs, sortMs, validationCandidateSetMs,
            payloadReadbackAllocatedBytes, hostAllocatedBytes,
            rawHeader.LongLength, rawOrdinals.LongLength,
            0d, 0d, 0d, 0d, 0d, 0d, 0d, 0d, 0d, 0L,
            canonicalTimer.Elapsed.TotalMilliseconds, 1);
        return result;
    }

    private FamilyCandidateSet ExecuteStableOrdered(
        FamilyCandidateSet input,
        CancellationToken cancellationToken,
        out MerchantShopColorlessGpuBatchMetrics metrics)
    {
        if (!input.IsDense) throw new InvalidOperationException("SFamilyStableCompactionRequiresDenseInput");
        var canonicalTimer = Stopwatch.StartNew();
        var timer = Stopwatch.StartNew();
        Span<uint> meta = FamilyGpuComputeUtility.UInt32Span(_metadataBytes);
        meta[0] = unchecked((uint)input.Batch.BatchBase); meta[1] = unchecked((uint)(input.Batch.BatchBase >> 32));
        meta[2] = checked((uint)input.Batch.BatchCandidateCount); meta[3] = checked((uint)input.Count);
        meta[4] = 0u; meta[5] = (uint)OutputCapacity;
        FamilyGpuComputeUtility.UpdateBytes(_rd, _batchMeta, _metadataBytes, "SFamilyStableBatchMeta");
        FamilyGpuComputeUtility.UpdateBytes(_rd, _outputHeader, _headerResetBytes, "SFamilyStableOutputHeader");
        timer.Stop();
        double uploadMs = timer.Elapsed.TotalMilliseconds;

        int candidatesPerGroup = WorkgroupSize * SeedsPerInvocation;
        uint groups = checked((uint)((input.Count + candidatesPerGroup - 1) / candidatesPerGroup));
        cancellationToken.ThrowIfCancellationRequested();
        timer.Restart();
        long phase1List = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(phase1List, _stablePhase1Pipeline);
        _rd.ComputeListBindUniformSet(phase1List, _stablePhase1UniformSet, 0);
        _rd.ComputeListDispatch(phase1List, groups, 1u, 1u);
        _rd.ComputeListEnd();
        var phase1HeaderRead = FamilyGpuReadback.Queue(_rd, _outputHeader, 0u, HeaderUIntCount * sizeof(uint), "S.phase1Header");
        var countsRead = FamilyGpuReadback.Queue(_rd, _stableBlockCounts, 0u, checked(groups * sizeof(uint)), "S.StableCounts");
        timer.Stop();
        double phase1CommandMs = timer.Elapsed.TotalMilliseconds;

        (double phase1SubmitMs, double phase1SyncMs) = FamilyGpuComputeUtility.SubmitAndSync(_rd, "S.StablePhase1");
        cancellationToken.ThrowIfCancellationRequested();

        timer.Restart();
        byte[] phase1RawHeader = phase1HeaderRead.GetData();
        ReadOnlySpan<uint> phase1Header = FamilyGpuComputeUtility.UInt32Span(phase1RawHeader);
        int processedCount = ValidateHeader(phase1Header, input.Count);
        int survivorCount = checked((int)phase1Header[2]);
        timer.Stop();
        double phase1HeaderReadbackMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        byte[] rawCounts = countsRead.GetData();
        if (rawCounts.Length != checked((int)groups * sizeof(uint)))
            throw new InvalidDataException("SFamilyStableBlockCountLengthMismatch");
        ReadOnlySpan<uint> counts = FamilyGpuComputeUtility.UInt32Span(rawCounts);
        timer.Stop();
        double countsReadbackMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        var offsetBytes = new byte[checked(counts.Length * sizeof(uint))];
        Span<uint> offsets = FamilyGpuComputeUtility.UInt32Span(offsetBytes);
        ulong total = 0UL;
        for (int index = 0; index < counts.Length; index++)
        {
            offsets[index] = checked((uint)total);
            total += counts[index];
            if (total > checked((ulong)OutputCapacity))
                throw new InvalidDataException("SFamilyStablePrefixExceedsSurvivorCapacity");
        }
        if (total != checked((uint)survivorCount))
        {
            throw new InvalidDataException(
                $"SFamilyStablePrefixCountMismatch:prefix={total};header={survivorCount};blocks={counts.Length}");
        }
        timer.Stop();
        double hostPrefixMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        FamilyGpuComputeUtility.UpdateBytes(_rd, _stableBlockOffsets, offsetBytes, "SFamilyStableBlockOffsets");
        timer.Stop();
        double offsetsUploadMs = timer.Elapsed.TotalMilliseconds;
        cancellationToken.ThrowIfCancellationRequested();

        timer.Restart();
        long scatterList = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(scatterList, _stableScatterPipeline);
        _rd.ComputeListBindUniformSet(scatterList, _stableScatterUniformSet, 0);
        _rd.ComputeListDispatch(scatterList, groups, 1u, 1u);
        _rd.ComputeListEnd();
        var scatterHeaderRead = FamilyGpuReadback.Queue(_rd, _outputHeader, 0u, HeaderUIntCount * sizeof(uint), "S.scatterHeader");
        timer.Stop();
        double scatterCommandMs = timer.Elapsed.TotalMilliseconds;

        (double scatterSubmitMs, double scatterSyncMs) = FamilyGpuComputeUtility.SubmitAndSync(_rd, "S.StableScatter");
        cancellationToken.ThrowIfCancellationRequested();

        timer.Restart();
        byte[] finalRawHeader = scatterHeaderRead.GetData();
        ReadOnlySpan<uint> finalHeader = FamilyGpuComputeUtility.UInt32Span(finalRawHeader);
        ValidateHeader(finalHeader, input.Count);
        if (checked((int)finalHeader[2]) != survivorCount)
            throw new InvalidDataException("SFamilyStableScatterChangedSurvivorCount");
        timer.Stop();
        double finalHeaderReadbackMs = timer.Elapsed.TotalMilliseconds;

        long payloadAllocationBefore = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        byte[] rawOrdinals = survivorCount == 0
            ? Array.Empty<byte>()
            : _rd.BufferGetData(_outputOrdinals, 0u, checked((uint)(survivorCount * 2 * sizeof(uint))));
        timer.Stop();
        double payloadReadbackMs = timer.Elapsed.TotalMilliseconds;
        long payloadReadbackAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - payloadAllocationBefore;

        long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        var survivors = new ulong[survivorCount];
        timer.Stop();
        double typedAllocationMs = timer.Elapsed.TotalMilliseconds;

        timer.Restart();
        if (rawOrdinals.Length != checked(survivorCount * sizeof(ulong)))
            throw new InvalidDataException("SFamilyGpuPayloadLengthMismatch");
        if (rawOrdinals.Length > 0)
            Buffer.BlockCopy(rawOrdinals, 0, survivors, 0, rawOrdinals.Length);
        timer.Stop();
        double decodePayloadMs = timer.Elapsed.TotalMilliseconds;

        // Stable scatter is constructive; the retained O(N) ABI1 validator below
        // remains the fail-closed range/order/duplicate authority for this experiment.
        timer.Restart();
        FamilyCandidateSet result = FamilyCandidateSet.FromSortedAbi1(input.Batch, survivors);
        timer.Stop();
        double validationCandidateSetMs = timer.Elapsed.TotalMilliseconds;
        long hostAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;
        canonicalTimer.Stop();

        metrics = new MerchantShopColorlessGpuBatchMetrics(
            MerchantShopColorlessCompactionPath.StableOrderedCompaction,
            input.Count, processedCount, survivors.Length,
            uploadMs,
            phase1CommandMs + scatterCommandMs,
            phase1SubmitMs + scatterSubmitMs,
            phase1SyncMs + scatterSyncMs,
            phase1HeaderReadbackMs + finalHeaderReadbackMs,
            payloadReadbackMs,
            typedAllocationMs,
            decodePayloadMs,
            0d,
            validationCandidateSetMs,
            payloadReadbackAllocatedBytes,
            hostAllocatedBytes,
            phase1RawHeader.LongLength + finalRawHeader.LongLength,
            rawOrdinals.LongLength,
            phase1CommandMs,
            phase1SubmitMs,
            phase1SyncMs,
            countsReadbackMs,
            hostPrefixMs,
            offsetsUploadMs,
            scatterCommandMs,
            scatterSubmitMs,
            scatterSyncMs,
            rawCounts.LongLength,
            canonicalTimer.Elapsed.TotalMilliseconds, 2);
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
            throw new InvalidOperationException("SFamilyGpuOwnerThreadMismatch");
    }

    private int ValidateHeader(ReadOnlySpan<uint> header, int maximumProcessed)
    {
        if (header.Length < HeaderUIntCount || header[0] != HeaderMagic || header[1] != HeaderAbi || header[5] != _planTag)
            throw new InvalidDataException("SFamilyGpuHeaderIdentityMismatch");
        int output = checked((int)header[2]);
        int overflow = checked((int)header[3]);
        int processed = checked((int)header[4]);
        if (overflow != 0 || output < 0 || output > processed || processed != maximumProcessed || output > OutputCapacity)
        {
            throw new InvalidDataException(
                $"SFamilyGpuHeaderInvalid:output={output};processed={processed};max={maximumProcessed};" +
                $"overflow={overflow};survivorCapacity={SurvivorCapacity}");
        }
        return processed;
    }

    private static uint[] CreateHeader(uint planTag) =>
        [HeaderMagic, HeaderAbi, 0u, 0u, 0u, planTag, 0u, 0u];

    private static string ConfigureCompactPrefixHash(string source)
    {
        const string candidateFunction = "void process_candidate(uint input_index)";
        const string rootHash = "uint64_t global_ordinal = make_u64(batch_meta.values[0u], batch_meta.values[1u]) + logical_ordinal;";
        const string evaluate = "evaluate_merchant_colorless(root_hash_for_ordinal(global_ordinal))";
        if (!source.Contains(candidateFunction, StringComparison.Ordinal) ||
            !source.Contains(rootHash, StringComparison.Ordinal) || !source.Contains(evaluate, StringComparison.Ordinal))
            throw new InvalidOperationException("S.CompactPrefixHashShaderSeamChanged");
        string prefix = FamilyGpuComputeUtility.LoadEmbeddedShader("MerchantShopColorlessCompactPrefix.glsl")
            .Replace("/*__RT2_SEED_PREFIX_TABLE__*/", FamilyGpuComputeUtility.LoadEmbeddedShader("NeowSeedPrefixTable.glsl"), StringComparison.Ordinal);
        return source.Replace(candidateFunction, prefix + "\n" + candidateFunction, StringComparison.Ordinal)
            .Replace(rootHash, "uint64_t root; if (!load_compact_root(uint(logical_ordinal), root)) return;", StringComparison.Ordinal)
            .Replace(evaluate, "evaluate_merchant_colorless(root)", StringComparison.Ordinal);
    }

    private static string EnableStableOrderedCompaction(string source)
    {
        const string version = "#version 450";
        if (!source.StartsWith(version, StringComparison.Ordinal))
            throw new InvalidOperationException("SFamilyStableShaderVersionMarkerMissing");
        return source.Insert(version.Length, "\n#define RT2_S_STABLE_ORDERED_COMPACTION 1");
    }

    internal static string PartyEarlyRejectionRevision(ExactSearchEvaluationProjection evaluation, int playersCount) =>
        playersCount > 1 && HasEarlyRejectionOpportunity(evaluation, playersCount)
            ? FamilyPhysicalImplementationRevisions.MerchantShopColorlessPartyPrefix : "";

    private static bool HasEarlyRejectionOpportunity(ExactSearchEvaluationProjection evaluation, int playersCount)
    {
        if (playersCount is < 1 or > 4) return false;
        int earliestFailure = int.MaxValue, lastObservation = 0;
        foreach (var condition in evaluation.MerchantColorlessConditions)
        {
            lastObservation = Math.Max(lastObservation, condition.MerchantOrdinal);
            earliestFailure = Math.Min(earliestFailure, condition.MerchantOrdinal);
        }
        foreach (var condition in evaluation.MerchantColorlessSequenceConditions)
        {
            lastObservation = Math.Max(lastObservation, condition.Count);
            if (condition.OrderMode == CombatRewardSequenceOrderMode.Ordered)
            {
                for (int i = 0; i < condition.Slots.Count; i++)
                {
                    if (!condition.Slots[i].HasValue) continue;
                    earliestFailure = Math.Min(earliestFailure, i + 1);
                    break;
                }
            }
            else if (condition.OrderMode == CombatRewardSequenceOrderMode.Unordered)
            {
                // Every non-wildcard is an obligation, including repeated identities.
                int required = condition.Slots.Count(slot => slot.HasValue);
                earliestFailure = Math.Min(earliestFailure, condition.Count - required + 1);
            }
        }
        return earliestFailure < lastObservation;
    }

    internal static string ConfigureEarlyRejection(string source, ExactSearchEvaluationProjection evaluation, int playersCount) =>
        ConfigureEarlyRejection(source, HasEarlyRejectionOpportunity(evaluation, playersCount));

    private static string ConfigureEarlyRejection(string source, bool enabled)
    {
        const string version = "#version 450";
        if (!source.StartsWith(version, StringComparison.Ordinal))
            throw new InvalidOperationException("SFamilyEarlyRejectionShaderVersionMarkerMissing");
        return source.Insert(version.Length, "\n#define RT2_S_EARLY_REJECTION " + (enabled ? "1" : "0") + "\n");
    }

    private static uint[] PackPlan(
        ExactSearchEvaluationProjection evaluation,
        Beta111MerchantColorlessAuthority authority,
        out uint[] targets,
        out string identityDefines)
    {
        ulong shopsHash = XxHash64.Hash("shops"u8, 0UL);
        var output = new List<uint> { 0u, 0u, 0u, 0u, 0u, 0u, 0u };
        var targetValues = new List<uint>();
        foreach (MerchantColorlessSlotCondition condition in evaluation.MerchantColorlessConditions)
        {
            IReadOnlyList<ModelKey> pool = condition.Slot == MerchantColorlessSlot.Uncommon
                ? authority.UncommonPool
                : authority.RarePool;
            output.Add(checked((uint)condition.MerchantOrdinal));
            output.Add(condition.Slot == MerchantColorlessSlot.Uncommon ? 0u : 1u);
            int target = IndexOf(pool, condition.TargetCardKey);
            output.Add(target < 0 ? uint.MaxValue - 1 : checked((uint)target));
        }
        foreach (MerchantColorlessSequenceSearchCondition condition in evaluation.MerchantColorlessSequenceConditions)
        {
            IReadOnlyList<ModelKey> pool = condition.Slot == MerchantColorlessSlot.Uncommon
                ? authority.UncommonPool
                : authority.RarePool;
            output.Add(condition.Slot == MerchantColorlessSlot.Uncommon ? 0u : 1u);
            output.Add(checked((uint)condition.Count));
            output.Add(condition.OrderMode == CombatRewardSequenceOrderMode.Ordered ? 0u : 1u);
            output.Add(checked((uint)targetValues.Count));
            output.Add(checked((uint)condition.Slots.Count));
            targetValues.AddRange(condition.Slots.Select(key =>
            {
                if (!key.HasValue) return uint.MaxValue;
                int target = IndexOf(pool, key.Value);
                return target < 0 ? uint.MaxValue - 1 : checked((uint)target);
            }));
        }
        // Draw from every original occurrence, then compare its ModelKey identity.
        // Unique pools retain the original shader body without an extra lookup.
        string CanonicalDefine(IReadOnlyList<ModelKey> pool, string macro)
        {
            uint offset = PackCanonicalIndexes(pool, targetValues);
            return offset == uint.MaxValue ? string.Empty : FormattableString.Invariant($"\n#define {macro} {offset}u\n");
        }
        identityDefines = CanonicalDefine(authority.UncommonPool, "RT2_S_CANONICAL_UNCOMMON_OFFSET") +
            CanonicalDefine(authority.RarePool, "RT2_S_CANONICAL_RARE_OFFSET");
        output[0] = checked((uint)evaluation.MerchantColorlessConditions.Count);
        output[1] = checked((uint)evaluation.MerchantColorlessSequenceConditions.Count);
        output[2] = checked((uint)authority.UncommonPool.Count);
        output[3] = checked((uint)authority.RarePool.Count);
        output[4] = checked((uint)authority.PlayerSlotIndex);
        output[5] = unchecked((uint)shopsHash);
        output[6] = unchecked((uint)(shopsHash >> 32));
        targets = targetValues.ToArray();
        return output.ToArray();
    }

    private static uint PackCanonicalIndexes(IReadOnlyList<ModelKey> pool, List<uint> targets)
    {
        var first = new Dictionary<ModelKey, uint>(ModelKeyComparer.Instance);
        var canonical = new uint[pool.Count];
        bool duplicates = false;
        for (int index = 0; index < pool.Count; index++)
        {
            if (!first.TryGetValue(pool[index], out uint position)) first.Add(pool[index], position = (uint)index);
            else duplicates = true;
            canonical[index] = position;
        }
        if (!duplicates) return uint.MaxValue;
        uint offset = (uint)targets.Count;
        targets.AddRange(canonical);
        return offset;
    }

    private static int IndexOf(IReadOnlyList<ModelKey> values, ModelKey target)
    {
        for (int index = 0; index < values.Count; index++)
            if (values[index] == target) return index;
        return -1;
    }

    private static uint StableTag(string value) =>
        BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0);
}
