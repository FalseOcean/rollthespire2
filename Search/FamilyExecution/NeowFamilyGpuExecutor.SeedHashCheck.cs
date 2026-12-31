using System.Security.Cryptography;
using System.Text;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed class GpuSeedHashMismatch(string comparisons) : Exception(comparisons)
{
    internal const string Code = "GpuSeedHashMismatch:";
}

internal sealed partial class NeowFamilyGpuExecutor
{
    // Cache numerical comparisons for this process. Native resources always
    // belong to the device which created them, including rejected attempts.
    private readonly record struct SeedHashKey(string Backend, string Device, string PipelineUuid, string ShaderDigest);
    private static readonly Dictionary<SeedHashKey, string?> SeedHashChecks = new();
    private static volatile bool _autoSelectedCompatibleSeedHash;
    internal static bool AutoSelectedCompatibleSeedHash => _autoSelectedCompatibleSeedHash;

    private void InitializeCheckedSeedHashStage(bool direct = false)
    {
        if (TryBindHashStage(direct) is not { } first) return;
        if (_optimizations.CompatibleSeedHash)
            throw new GpuSeedHashMismatch("Compatible=" + first);
        _optimizations = _optimizations with { CompatibleSeedHash = true, SuffixTiles = false, FourSuffixTiles = false };
        if (TryBindHashStage(direct) is { } second)
            throw new GpuSeedHashMismatch($"Fast={first};Compatible={second}");
        _autoSelectedCompatibleSeedHash = true;
        RuntimeLog.TryBackgroundWarning($"neowSeedHashAutoSelected=Compatible;device={Device};fastFailure={first}");
    }

    private string? TryBindHashStage(bool direct)
    {
        string name = direct ? "NeowFamilyDirectFirstDraw" : "NeowFamilyPreBones0";
        string source = direct ? ModuleSource(3, specializedDense: true) : ModuleSource(0);
        Rid[] buffers = direct ? _buffers : _stagedBuffers!;
        var key = new SeedHashKey(RenderingServer.GetCurrentRenderingDriverName(), Device, _rd.GetDevicePipelineCacheUuid(),
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FamilyGpuComputeUtility.Source.Identity + "\n" + source))));
        bool cacheable = !string.IsNullOrWhiteSpace(key.PipelineUuid);
        bool cached = false;
        string? mismatch = null;
        if (cacheable)
            lock (SeedHashChecks) cached = SeedHashChecks.TryGetValue(key, out mismatch);
        if (cached && mismatch is not null) return mismatch;

        var attempt = new List<Rid>();
        Rid Own(Rid resource) { attempt.Add(resource); return resource; }
        try
        {
            var table = Own(FamilyGpuComputeUtility.CreateStorageBuffer(_rd, FamilyGpuComputeUtility.ToBytesNonEmpty(SuffixTable), "N.PrefixAndSuffix"));
            var shader = Own(FamilyGpuComputeUtility.CompileShader(_rd, source, name));
            var pipeline = Own(FamilyGpuComputeUtility.CreateComputePipeline(_rd, shader, name));
            var uniforms = Own(FamilyGpuComputeUtility.CreateUniformSet(_rd, shader, [.. buffers, table], name));
            if (!cached)
            {
                mismatch = CompareSeedHash(pipeline, uniforms, table, direct ? _output : buffers[_buffers.Length]);
                if (cacheable)
                    lock (SeedHashChecks) SeedHashChecks[key] = mismatch;
                string evidence = $"neowSeedHashCheck=true;device={Device};backend={key.Backend};source={key.ShaderDigest};compatible={_optimizations.CompatibleSeedHash};tiles={_optimizations.SuffixTiles};fourTiles={_optimizations.FourSuffixTiles};result={mismatch ?? "Pass"}";
                if (mismatch is null) RuntimeLog.TryBackgroundInfo(evidence);
                else RuntimeLog.TryBackgroundWarning(evidence);
            }
            if (mismatch is null)
            {
                _owned.AddRange(attempt);
                _prefixHashTable = table;
                if (direct)
                {
                    _denseShader = shader;
                    _densePipeline = pipeline;
                    _denseUniforms = uniforms;
                }
                else
                {
                    _stageShaders[0] = shader;
                    _stages.Add((pipeline, uniforms));
                }
                return null;
            }
        }
        catch (Exception error)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(error, () => FamilyGpuComputeUtility.FreeAll(_rd, attempt), name);
            throw;
        }
        FamilyGpuComputeUtility.FreeAll(_rd, attempt);
        return mismatch;
    }

    private string? CompareSeedHash(Rid pipeline, Rid uniforms, Rid table, Rid records)
    {
        // Exercise the real selected pipeline across a prefix carry. Four full
        // tiles plus a partial tile cover the vector and scalar paths together.
        int beforeCarry = _optimizations.FourSuffixTiles ? 4 * 34 * 34 : 69;
        int count = beforeCarry + 73;
        ulong batchBase = 0x123456789aUL * NeowPrefixHashCache.BlockSize - (uint)beforeCarry;
        if (FamilyGpuComputeUtility.Source is { Kind: not SearchCandidateKind.Text } mapped)
            batchBase = Math.Min(batchBase, mapped.Count / 2);
        FamilyGpuComputeUtility.Update(_rd, _meta, [(uint)batchBase, (uint)(batchBase >> 32), (uint)count,
            (uint)count, 2, (uint)_outputCapacity, (uint)count, (uint)PairCapacity], "N.HashCheckBatch");
        FamilyGpuComputeUtility.Update(_rd, _header, Header(), "N.HashCheckHeader");
        FamilyGpuComputeUtility.Update(_rd, table, NeowPrefixHashCache.BuildTable(batchBase, count), "N.HashCheckPrefix");
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, pipeline);
        _rd.ComputeListBindUniformSet(list, uniforms, 0);
        _rd.ComputeListDispatch(list, DenseStageGroups(batchBase, count), 1, 1);
        _rd.ComputeListEnd();
        FamilyGpuComputeUtility.SubmitAndSync(_rd, "N.HashCheck");
        var counters = FamilyGpuComputeUtility.UInt32Span(_rd.BufferGetData(_header));
        if (counters.Length < 7 || counters[3] != 0 || counters[4] != count || counters[6] != count)
            return $"CheckpointCount:expected={count};header={string.Join(',', counters.ToArray())}";
        var bytes = _rd.BufferGetData(records, 0, (uint)(count * CurseRecordBytes));
        return CompareRoots(batchBase, count, FamilyGpuComputeUtility.UInt32Span(bytes));
    }

    private static string? CompareRoots(ulong batchBase, int count, ReadOnlySpan<uint> records)
    {
        if (records.Length != count * 3) return $"RecordLength:expected={count * 3};actual={records.Length}";
        var seen = new bool[count];
        var profile = Beta111Profile.Instance;
        for (int i = 0; i < records.Length; i += 3)
        {
            uint ordinal = records[i];
            if (ordinal >= count || seen[ordinal]) return $"InvalidOrdinal:{ordinal}";
            seen[ordinal] = true;
            var source = FamilyGpuComputeUtility.Source;
            ulong expected = source == SearchCandidateSource.Text
                ? profile.ComputeRootSeed(VisibleSeedCandidateCodec.FormatOrdinal(profile, batchBase + ordinal))
                : source.RootAt(batchBase + ordinal);
            ulong actual = records[i + 1] | ((ulong)records[i + 2] << 32);
            if (expected != actual) return $"RootMismatch:source={source.Identity};ordinal={batchBase + ordinal};cpu={expected:x16};gpu={actual:x16}";
        }
        return null;
    }
}
