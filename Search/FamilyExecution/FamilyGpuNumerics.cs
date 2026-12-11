using System.Collections.Concurrent;
using Godot;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Search.FamilyExecution;

internal enum FamilyGpuNumericProbe { Int64, Float64, DeviceHealth }

internal sealed record FamilyGpuNumericReceipt(bool Int64, bool Float64);

// These checks establish usable arithmetic on the engine's local device. They
// carry no per-seed result authority and create no reusable native resources.
internal static class FamilyGpuNumerics
{
    internal readonly record struct DeviceKey(string Environment, string Backend, string Vendor, string Device, string PipelineUuid);
    private sealed class Slot
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal FamilyGpuNumericReceipt? Receipt;
    }
    private static readonly ConcurrentDictionary<DeviceKey, Slot> Cache = new();
    private sealed record Observation(DeviceKey First, bool Ambiguous = false);
    private static readonly ConcurrentDictionary<string, Observation> Observed = new();
    private static long _previewRevision;
    internal static long PreviewRevision => Interlocked.Read(ref _previewRevision);

    // Preview never creates a device and does not assume the main renderer is
    // the local compute adapter. Once two local identities have been observed
    // under the same renderer environment, only actual startup can select one.
    internal static FamilyGpuNumericReceipt? Preview()
    {
        var environment = FamilyDeviceProfileFoundation.Initialization.Capture();
        if (!environment.GpuEligible || !Observed.TryGetValue(environment.NumericEnvironmentKey, out var observed) ||
            observed.Ambiguous || !Cache.TryGetValue(observed.First, out var slot)) return null;
        return Volatile.Read(ref slot.Receipt);
    }

    internal static FamilyGpuNumericReceipt Verify(RenderingDevice device, DeviceKey key, CancellationToken token,
        Func<FamilyGpuNumericProbe, bool>? injectMismatch = null)
    {
        if (injectMismatch is not null) return CheckDevice(device, key, token, injectMismatch);
        Observed.AddOrUpdate(key.Environment, _ => new(key), (_, first) =>
        {
            if (first.Ambiguous || first.First == key) return first;
            Interlocked.Increment(ref _previewRevision);
            return first with { Ambiguous = true };
        });
        if (string.IsNullOrWhiteSpace(key.PipelineUuid))
            return CheckDevice(device, key, token, injectMismatch);
        var slot = Cache.GetOrAdd(key, static _ => new Slot());
        slot.Gate.Wait(token);
        try
        {
            if (slot.Receipt is { } receipt)
            {
                Log(key, receipt, "Cache");
                return receipt;
            }
            var observed = CheckDevice(device, key, token, null);
            token.ThrowIfCancellationRequested();
            Volatile.Write(ref slot.Receipt, observed);
            Interlocked.Increment(ref _previewRevision);
            return observed;
        }
        finally { slot.Gate.Release(); }
    }

    internal static void Invalidate(DeviceKey key)
    {
        if (Cache.TryRemove(key, out _))
        {
            Interlocked.Increment(ref _previewRevision);
            RuntimeLog.TryBackgroundWarning("searchGpuNumericsInvalidated=true;cause=GpuOwnerWorkFault");
        }
    }

    internal static DeviceKey Identity(RenderingDevice device, string environment)
    {
        string backend = RenderingServer.GetCurrentRenderingDriverName();
        try { return new(environment, backend, device.GetDeviceVendorName(), device.GetDeviceName(), device.GetDevicePipelineCacheUuid()); }
        catch (Exception error)
        {
            RuntimeLog.TryBackgroundWarning($"searchGpuNumericsIdentityUnavailable=true;exception={error}");
            return new(environment, backend, "", "", "");
        }
    }

    private static FamilyGpuNumericReceipt CheckDevice(RenderingDevice device, DeviceKey key, CancellationToken token,
        Func<FamilyGpuNumericProbe, bool>? injectMismatch)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Exception? int64 = Check(FamilyGpuNumericProbe.Int64);
        bool metal = key.Backend.Equals("metal", StringComparison.OrdinalIgnoreCase);
        Exception? float64 = metal ? null : Check(FamilyGpuNumericProbe.Float64);
        if ((int64 is not null || float64 is not null) && Check(FamilyGpuNumericProbe.DeviceHealth) is { } health)
            throw new AggregateException("SearchGpuNumerics.DeviceHealthFailed", new[] { int64, float64, health }.OfType<Exception>());
        token.ThrowIfCancellationRequested();
        var receipt = new FamilyGpuNumericReceipt(int64 is null, !metal && float64 is null);
        Log(key, receipt, injectMismatch is null ? "Dispatch" : "Injected", started);
        return receipt;

        Exception? Check(FamilyGpuNumericProbe kind)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Dispatch(device, kind, token);
                if (injectMismatch?.Invoke(kind) == true)
                    throw new InvalidDataException($"SearchGpuNumerics.InjectedMismatch:{kind}");
                RuntimeLog.TryBackgroundInfo($"searchGpuNumericProbe=true;kind={kind};result=Pass;ownerThreadId={System.Environment.CurrentManagedThreadId}");
                return null;
            }
            catch (Exception error) when (error is not OperationCanceledException && error is not AggregateException)
            {
                RuntimeLog.TryBackgroundWarning($"searchGpuNumericProbe=true;kind={kind};result=Refused;ownerThreadId={System.Environment.CurrentManagedThreadId};exceptionJson={RuntimeLog.SafeJson(error.ToString())}");
                return error;
            }
        }
    }

    private static void Log(DeviceKey key, FamilyGpuNumericReceipt receipt, string source, long started = 0) =>
        RuntimeLog.TryBackgroundInfo($"searchGpuNumerics=true;source={source};backend={key.Backend};device={key.Device};" +
            $"uuid={key.PipelineUuid};int64={receipt.Int64};fp64={receipt.Float64};ownerThreadId={System.Environment.CurrentManagedThreadId};" +
            $"elapsedMs={(started == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds):F4}");

    private static void Dispatch(RenderingDevice device, FamilyGpuNumericProbe kind, CancellationToken token)
    {
        var (extension, body, inputs, expected) = Recipe(kind);
        string label = "SearchGpuNumerics." + kind;
        using var source = new RDShaderSource { SourceCompute = "#version 450\n" + extension + "\n" +
            "layout(local_size_x = 1) in;\nlayout(set = 0, binding = 0, std430) buffer Values { uint words[]; };\n" +
            "void main() {\n" + body + "\n}" };
        using RDShaderSpirV spirv = device.ShaderCompileSpirVFromSource(source);
        if (spirv is null) throw new InvalidOperationException(label + ".NoSpirV");
        string compilationError = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrWhiteSpace(compilationError)) throw new InvalidOperationException(label + ".Compile:" + compilationError);
        var owned = new List<Rid>();
        Rid Own(Rid rid) { owned.Add(rid); return rid; }
        try
        {
            Rid shader = device.ShaderCreateFromSpirV(spirv, label);
            if (!shader.IsValid) throw new InvalidOperationException(label + ".InvalidShader");
            Own(shader);
            Rid pipeline = Own(FamilyGpuComputeUtility.CreateComputePipeline(device, shader, label));
            Rid data = Own(FamilyGpuComputeUtility.CreateStorageBuffer(device, FamilyGpuComputeUtility.ToBytesNonEmpty(inputs), label));
            Rid uniforms = Own(FamilyGpuComputeUtility.CreateUniformSet(device, shader, [data], label));
            token.ThrowIfCancellationRequested();
            long list = device.ComputeListBegin();
            if (list == 0) throw new InvalidOperationException(label + ".InvalidComputeList");
            try
            {
                device.ComputeListBindComputePipeline(list, pipeline);
                device.ComputeListBindUniformSet(list, uniforms, 0);
                device.ComputeListDispatch(list, 1, 1, 1);
            }
            catch (Exception error)
            {
                FamilyGpuComputeUtility.CleanupAfterFailure(error, FinishDispatch, label);
                throw new AggregateException(label + ".DispatchFailed", error);
            }
            // A recorded list must be submitted and synchronized even when
            // cancellation arrives after ComputeListBegin.
            try { FinishDispatch(); }
            catch (Exception error) { throw new AggregateException(label + ".SynchronizationFailed", error); }
            var words = FamilyGpuComputeUtility.UInt32Span(device.BufferGetData(data));
            if (words.Length != inputs.Length || !words[^2..].SequenceEqual(expected))
                throw new InvalidDataException($"{label}.ReadbackMismatch:expected={string.Join(',', expected)};actual={string.Join(',', words.ToArray())}");

            void FinishDispatch()
            {
                device.ComputeListEnd();
                FamilyGpuComputeUtility.SubmitAndSync(device, label);
            }
        }
        catch (Exception error)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(error, () => FamilyGpuComputeUtility.FreeAll(device, owned), label);
            throw;
        }
        try { FamilyGpuComputeUtility.FreeAll(device, owned); }
        catch (Exception error) { throw new AggregateException(label + ".CleanupFailed", error); }
    }

    private static (string Extension, string Body, uint[] Inputs, uint[] Expected) Recipe(FamilyGpuNumericProbe kind)
    {
        if (kind == FamilyGpuNumericProbe.Int64)
        {
            const ulong x = 0xe2950f912546b991, y = 0x000012405f9024cb;
            const int Shift = 43;
            ulong answer = unchecked((x ^ (y << Shift)) * y + (x >> Shift));
            return ("#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require", """
                uint64_t x = (uint64_t(words[1]) << 32) | uint64_t(words[0]);
                uint64_t y = (uint64_t(words[3]) << 32) | uint64_t(words[2]);
                uint n = words[4];
                uint64_t answer = (x ^ (y << n)) * y + (x >> n);
                words[5] = uint(answer);
                words[6] = uint(answer >> 32);
                """, [unchecked((uint)x), (uint)(x >> 32), unchecked((uint)y), (uint)(y >> 32), Shift, 0, 0],
                [(uint)answer, (uint)(answer >> 32)]);
        }
        if (kind == FamilyGpuNumericProbe.Float64)
        {
            double x = 1.0 + Math.ScaleB(1.0, -35), y = 1.0 - Math.ScaleB(1.0, -34);
            ulong xBits = BitConverter.DoubleToUInt64Bits(x), yBits = BitConverter.DoubleToUInt64Bits(y);
            ulong answer = BitConverter.DoubleToUInt64Bits(x * y - 1.0);
            return ("#extension GL_EXT_shader_explicit_arithmetic_types_float64 : require", """
                double x = packDouble2x32(uvec2(words[0], words[1]));
                double y = packDouble2x32(uvec2(words[2], words[3]));
                precise double product = x * y;
                precise double answer = product - double(words[4]);
                uvec2 bits = unpackDouble2x32(answer);
                words[5] = bits.x;
                words[6] = bits.y;
                """, [(uint)xBits, (uint)(xBits >> 32), (uint)yBits, (uint)(yBits >> 32), 1, 1, 1],
                [(uint)answer, (uint)(answer >> 32)]);
        }
        return ("", """
            words[2] = words[0] * 3u ^ words[1];
            words[3] = words[1] * 5u + words[0];
            """, [19, 27, 0, 0], [(19 * 3) ^ 27, 27 * 5 + 19]);
    }
}
