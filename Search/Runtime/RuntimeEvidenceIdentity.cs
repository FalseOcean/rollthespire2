using System.Runtime.InteropServices;

namespace RolltheSpire2.Search.Runtime;

internal readonly record struct SearchPerformanceDeviceIdentity(
    string RuntimeTarget,
    string CpuIdentity,
    string GpuIdentity,
    string RenderingBackend)
{
    public bool HasKnownGpu => !string.IsNullOrWhiteSpace(GpuIdentity);
    public string Summary =>
        $"runtime={RuntimeTarget};cpu={CpuIdentity};gpu={(HasKnownGpu ? GpuIdentity : "Unknown")};rendering={(string.IsNullOrWhiteSpace(RenderingBackend) ? "Unknown" : RenderingBackend)}";
}

/// <summary>
/// Compatibility identity shared by current hardware calibration and Exact timing evidence.
/// This deliberately contains no legacy performance profile, Planner pricing, or persistence logic.
/// </summary>
internal static class SearchPerformanceProfileFoundation
{
    public const int MeasurementAttributionSchemaVersion = 2;
    public const string RuntimeTarget = "Modern110-Physical-v1";

    private static readonly object DeviceGate = new();
    private static string _lastObservedGpu = string.Empty;
    private static string _lastObservedRenderingBackend = string.Empty;
    private static string? _rendererEnvironment;
    private static string? _computeEnvironment;
    private static long _quoteDeviceRevision;
    internal static long QuoteDeviceRevision { get { lock (DeviceGate) return _quoteDeviceRevision; } }

    public static SearchPerformanceDeviceIdentity CaptureKnownDeviceIdentity()
    {
        string cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? RuntimeInformation.ProcessArchitecture.ToString();
        lock (DeviceGate)
        {
            return new SearchPerformanceDeviceIdentity(RuntimeTarget, San(cpu), _lastObservedGpu, _lastObservedRenderingBackend);
        }
    }

    public static void ObserveRenderingBackend(string renderingBackend)
    {
        if (string.IsNullOrWhiteSpace(renderingBackend)) return;
        lock (DeviceGate) SetDevice(_lastObservedGpu, San(renderingBackend));
    }

    // Reopening the panel observes the renderer again. Keep the local
    // compute adapter as the quote source until that environment changes.
    internal static void ObserveRenderer(string environment, string name, string backend)
    {
        lock (DeviceGate)
        {
            _rendererEnvironment = environment;
            if (_computeEnvironment == environment) return;
            SetDevice(San(name), San(backend));
        }
    }

    public static void ObserveGpuIdentity(string gpuDevice, string renderingBackend) =>
        ObserveGpuIdentity(gpuDevice, renderingBackend, null);

    internal static void ObserveGpuIdentity(string gpuDevice, string renderingBackend, string? computeEnvironment)
    {
        if (string.IsNullOrWhiteSpace(gpuDevice)) return;
        lock (DeviceGate)
        {
            // The renderer publishes a generation key. A local device from
            // an earlier generation can finish creation after a switch.
            if (computeEnvironment is not null && _rendererEnvironment is not null &&
                computeEnvironment != _rendererEnvironment) return;
            _computeEnvironment = computeEnvironment;
            SetDevice(San(gpuDevice), string.IsNullOrWhiteSpace(renderingBackend)
                ? _lastObservedRenderingBackend : San(renderingBackend));
        }
    }

    // Under DeviceGate. A switch away and back during planning counts too.
    private static void SetDevice(string gpu, string backend)
    {
        if (gpu == _lastObservedGpu && backend == _lastObservedRenderingBackend) return;
        _lastObservedGpu = gpu;
        _lastObservedRenderingBackend = backend;
        _quoteDeviceRevision++;
    }

    public static string San(string value) =>
        (value ?? string.Empty).Replace(';', '_').Replace('\r', ' ').Replace('\n', ' ').Trim();
}
