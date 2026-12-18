using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using System.Security.Cryptography;
using System.IO.Compression;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Predictability;

namespace RolltheSpire2.Search.FamilyExecution;

// Absolute, finite complete-Invoke references. They never enter the historical
// peak/ratio stores, learn from a running search, or supply numerical-only work.
// Stored budgets follow the producer: CPU wrappers record actual Workers and
// GPU keys retain the legal request budget. The reviewed solo N GPU lookup can
// group that unrelated CPU budget; it never scales price or execution workers.
internal sealed record FamilyCanonicalCostReference(int SchemaVersion, string Boundary,
    IReadOnlyList<FamilyCanonicalCostReferenceRow> Rows, JsonElement? CompleteCallCurves = null);

[JsonSerializable(typeof(FamilyCanonicalCostReference))]
[JsonSerializable(typeof(FamilyCompleteCallCurve))]
internal sealed partial class FamilyCanonicalCostJsonContext : JsonSerializerContext;

internal sealed record FamilyCanonicalCostReferenceRow(FamilyCanonicalCostKey Key, double MinimumInputs,
    double MaximumInputs, double InterceptMilliseconds, double NanosecondsPerInput, double? SetupMilliseconds,
    int MeasuredRepeats, double MeasuredMilliseconds, string TrainingRowsSha256, string FitMethod,
    IReadOnlyList<string> TrainingCases, string Evidence, bool HeldoutUsedForFit = false,
    // DenseEqualsInputRange declares both finite endpoints as measured Dense
    // N=span anchors. One anchor must retain MinimumInputs==MaximumInputs.
    string RootSpanMode = "Exact", string MeasurementCadence = "HistoricalUnspecified");

internal sealed record FamilyCanonicalStagePrice(double Milliseconds, double? SetupMilliseconds, string Evidence);

internal sealed class FamilyCanonicalCostSnapshot
{
    private readonly IReadOnlyDictionary<FamilyCanonicalCostKey, FamilyCanonicalCostReferenceRow[]> _byKey;
    private readonly IReadOnlyDictionary<FamilyCanonicalCostKey, FamilyCanonicalCostReferenceRow[]> _denseByShape;
    private readonly IReadOnlySet<FamilyCanonicalCostKey> _referencedShapes;
    private readonly FamilyCompleteCallSnapshot _completeCalls;
    internal string AssetEvidence { get; init; } = "";
    internal bool IsEmpty => _byKey.Count == 0 && _denseByShape.Count == 0 && _completeCalls.IsEmpty;
    internal FamilyCanonicalCostSnapshot(IEnumerable<FamilyCanonicalCostReferenceRow> rows, JsonElement? completeCallCurves = null,
        FamilyCanonicalCostJsonContext? reader = null)
    {
        var described = new List<FamilyCanonicalCostReferenceRow>();
        foreach (var row in rows)
        {
            if (!Valid(row)) throw new InvalidDataException("CanonicalCostReference.InvalidRow");
            if (!FamilyCanonicalMeasuredCost.KnownMeasurementCadence(row.MeasurementCadence))
            {
                FamilyAuxiliaryEvidence.Report(new InvalidDataException(
                    $"CanonicalCostReference.InvalidMeasurementCadence:value={row.MeasurementCadence ?? "null"};key={row.Key.StableKey}"),
                    nameof(FamilyCanonicalMeasuredCost), "LoadFiniteCanonicalCadence");
                continue;
            }
            described.Add(row);
        }
        // Historical GPU rows remain readable evidence, not prices for a live
        // Godot main loop. CPU collection has no GPU cadence requirement.
        var admitted = described.Where(row => row.Key.ExecutionClass == "CPU" ||
            row.MeasurementCadence == FamilyCanonicalMeasuredCost.LiveMainLoopCadence).ToArray();
        _byKey = Index(admitted.Where(row => row.RootSpanMode == "Exact"), key => key.PriceIdentity);
        _denseByShape = Index(admitted.Where(row => row.RootSpanMode == "DenseEqualsInputRange"), DenseShapeKey);
        _referencedShapes = admitted.Select(row => DenseShapeKey(row.Key)).ToHashSet();
        _completeCalls = FamilyCompleteCallSnapshot.Parse(completeCallCurves, reader);
    }

    // Only the price index omits RootWindow. Stored keys and runtime batch/RNG
    // geometry remain the actual measured/requested spans. Every other field,
    // including body, children, device and work shape, remains exact. Reviewed
    // current solo N GPU calls additionally omit the unrelated CPU budget.
    private static FamilyCanonicalCostKey DenseShapeKey(FamilyCanonicalCostKey key) => (key with { RootWindow = 0 }).PriceIdentity;

    // Existence only: a known finite body may lack this population/span. This
    // never returns a price or relaxes the finite Quote admission contract.
    internal bool HasShapeReference(FamilyCanonicalCostKey? key, double? sourceSurvival = null) =>
        key is not null && (_referencedShapes.Contains(DenseShapeKey(key)) || _completeCalls.HasShapeReference(key, sourceSurvival));
    internal bool RequiresSourceSurvival(FamilyCanonicalCostKey? key) =>
        key is not null && _completeCalls.RequiresSourceSurvival(key);
    internal (double Ratio, string Evidence) CpuWorkerRatio(string family, int workers, bool compact) =>
        _completeCalls.CpuWorkerRatio(family, workers, compact);

    private static IReadOnlyDictionary<FamilyCanonicalCostKey, FamilyCanonicalCostReferenceRow[]> Index(
        IEnumerable<FamilyCanonicalCostReferenceRow> rows, Func<FamilyCanonicalCostKey, FamilyCanonicalCostKey> identity)
    {
        var groups = new Dictionary<FamilyCanonicalCostKey, FamilyCanonicalCostReferenceRow[]>();
        foreach (var group in rows.GroupBy(row => identity(row.Key)))
        {
            var ranges = group.OrderBy(row => row.MinimumInputs).ToArray();
            for (int i = 1; i < ranges.Length; i++)
                if (ranges[i].MinimumInputs <= ranges[i - 1].MaximumInputs)
                    throw new InvalidDataException("CanonicalCostReference.AmbiguousOverlappingRanges");
            groups.Add(group.Key, ranges);
        }
        return groups;
    }

    internal static bool Valid(FamilyCanonicalCostReferenceRow row) => row is not null && row.Key is not null &&
        row.Key.SchemaVersion == FamilyCanonicalCostShape.SchemaVersion &&
        !string.IsNullOrWhiteSpace(row.Key.FamilyId) && !string.IsNullOrWhiteSpace(row.Key.PhysicalRevision) &&
        !string.IsNullOrWhiteSpace(row.Key.WorkShape) && !string.IsNullOrWhiteSpace(row.Key.RuntimeTarget) &&
        !string.IsNullOrWhiteSpace(row.Key.CpuIdentity) && !string.IsNullOrWhiteSpace(row.Key.Profile) &&
        row.Key.ExecutionClass is "CPU" or "GPU" && row.Key.ConfiguredWorkers is >= 1 and <= 64 &&
        row.Key.Players is >= 1 and <= 4 && row.Key.RootWindow is > 0 and <= 16777216 &&
        (row.Key.ExecutionClass != "GPU" || !string.IsNullOrWhiteSpace(row.Key.GpuIdentity) &&
            !string.IsNullOrWhiteSpace(row.Key.RenderingBackend)) &&
        double.IsFinite(row.MinimumInputs) && double.IsFinite(row.MaximumInputs) &&
        row.MinimumInputs >= 1 && row.MaximumInputs >= row.MinimumInputs &&
        (row.RootSpanMode == "Exact" && row.MaximumInputs <= row.Key.RootWindow ||
            row.RootSpanMode == "DenseEqualsInputRange" && !row.Key.CompactInput &&
            row.MinimumInputs == Math.Truncate(row.MinimumInputs) && row.MaximumInputs == Math.Truncate(row.MaximumInputs) &&
            row.MaximumInputs <= 16777216 && row.Key.RootWindow >= row.MinimumInputs && row.Key.RootWindow <= row.MaximumInputs) &&
        double.IsFinite(row.InterceptMilliseconds) && row.InterceptMilliseconds >= 0 &&
        double.IsFinite(row.NanosecondsPerInput) && row.NanosecondsPerInput >= 0 &&
        (row.InterceptMilliseconds > 0 || row.NanosecondsPerInput > 0) &&
        (!row.SetupMilliseconds.HasValue || double.IsFinite(row.SetupMilliseconds.Value) && row.SetupMilliseconds.Value >= 0) &&
        row.MeasuredRepeats >= 1 && double.IsFinite(row.MeasuredMilliseconds) && row.MeasuredMilliseconds > 0 &&
        row.TrainingRowsSha256 is { Length: 64 } && row.TrainingRowsSha256.All(Uri.IsHexDigit) &&
        !string.IsNullOrWhiteSpace(row.FitMethod) && row.TrainingCases is { Count: > 0 } &&
        !string.IsNullOrWhiteSpace(row.Evidence) && !row.HeldoutUsedForFit;

    internal FamilyPhysicalQuote? Quote(FamilyCanonicalCostKey? key, FamilyPhysicalQuoteRequest geometry, double? sourceSurvival = null)
    {
        if (key is null || geometry.ComputationOnly && key.ExecutionClass == "GPU" ||
            !FamilyPhysicalQuote.AdmittedRequest(geometry) || geometry.PrivateInput || geometry.PrivateOutput ||
            geometry.CompactInput != key.CompactInput || geometry.MeanInputPopulation < 1) return null;
        if (_completeCalls.Quote(key, geometry, sourceSurvival, out string? selectorGap) is { } complete)
            return complete with { Evidence = complete.Evidence + AssetEvidence };
        var row = Find(_byKey, key.PriceIdentity, geometry.MeanInputPopulation);
        // A Dense interval is an explicit finite fit over measured N=span
        // endpoints, not permission to infer span from Compact mean population.
        // Exact rows win even when an interval also covers this geometry.
        if (row is null && !key.CompactInput && geometry.MeanInputPopulation == key.RootWindow &&
            key.RootWindow is > 0 and <= 16777216)
            row = Find(_denseByShape, DenseShapeKey(key), geometry.MeanInputPopulation);
        if (row is null) return null;
        // The existing same-position comparison consumes ns at this geometry.
        // Fold the measured invocation floor into that value exactly once;
        // TryStage separately owns nonempty/full/tail invocation multiplicity.
        double ns = row.NanosecondsPerInput + row.InterceptMilliseconds * 1e6 / geometry.MeanInputPopulation;
        if (!double.IsFinite(ns) || ns <= 0) return null;
        return new(key.FamilyId, "CanonicalInvoke." + key.WorkShape, ns, key.RootWindow,
            row.SetupMilliseconds, FamilyCanonicalMeasuredCost.Boundary + ";AbsoluteFiniteReference;" + row.Evidence +
            $";ActualMeasurementCadence={row.MeasurementCadence};CurrentCadenceAdmission={(key.ExecutionClass == "CPU" ? "CpuCadenceUnrestricted" : "ExplicitLiveMainLoop")}" +
            $";RootSpanMode={row.RootSpanMode};ActualRootWindow={key.RootWindow};MeasuredInputRange={row.MinimumInputs:G17}..{row.MaximumInputs:G17};FitMethod={row.FitMethod};TrainingRowsSha256={row.TrainingRowsSha256};NoPeakRatio;NoSameRunRepricing" +
            BudgetEvidence(key, row.Key) +
            (selectorGap is null ? "" : ";NewCompleteCallCurveUnavailable=" + selectorGap + ";LegacyFiniteReferenceFallback") + AssetEvidence,
            OutputElementBytes: 8, OutputAlreadyOrdered: true,
            PublicTransportClass: key.ExecutionClass == "CPU" ? "CpuOrderedAbi1" : "CompleteCanonicalAbi1")
        {
            FixedWindowMilliseconds = 0, LocalCostSource = "LocalMeasurement",
            ReferencePeakThroughput = 0, GpuCostRatio = 1, LocalExecutorCostRatio = 1
        };
    }

    internal static string BudgetEvidence(FamilyCanonicalCostKey requested, FamilyCanonicalCostKey measured) =>
        requested.HasBudgetIndependentGpuWork
            ? $";WorkerBudgetScope=IndependentSoloNGpuInvoke;MeasuredRequestWorkers={measured.ConfiguredWorkers};RequestedWorkers={requested.ConfiguredWorkers};CpuAndExactExcluded;"
            : "";

    private static FamilyCanonicalCostReferenceRow? Find(
        IReadOnlyDictionary<FamilyCanonicalCostKey, FamilyCanonicalCostReferenceRow[]> index, FamilyCanonicalCostKey key, double inputs) =>
        index.TryGetValue(key, out var rows)
            ? rows.SingleOrDefault(row => inputs >= row.MinimumInputs && inputs <= row.MaximumInputs) : null;
}

internal static class FamilyCanonicalMeasuredCost
{
    private static readonly IReadOnlySet<string> EmptyCoverage = new HashSet<string>();
    internal const string HistoricalCadence = "HistoricalUnspecified";
    internal const string BlockedMainLoopCadence = "BlockedMainLoop";
    internal const string LiveMainLoopCadence = "LiveMainLoop";
    internal static bool KnownMeasurementCadence(string? value) =>
        value is HistoricalCadence or BlockedMainLoopCadence or LiveMainLoopCadence;
    internal const string Boundary = "CompleteInvokeAsyncWall.FirstAndWarmupExcluded.20261021.v1";
    internal const string ResourceName = "RolltheSpire2.Search.FamilyExecution.CanonicalCostReference.json";
    internal const string CompressedResourceName = ResourceName + ".gz";
    private static readonly Lazy<FamilyCanonicalCostSnapshot> Reference = new(() =>
        FamilyAuxiliaryEvidence.Read(nameof(FamilyCanonicalMeasuredCost), "LoadFiniteCanonicalReference",
            LoadReference, new FamilyCanonicalCostSnapshot([])));
    private static int _preloadRequested;

    // This immutable asset needs no query, save, or Godot state. Pricing still
    // awaits the very same snapshot when a search reaches it before preload.
    internal static void BeginPreload()
    {
        if (Interlocked.Exchange(ref _preloadRequested, 1) == 0 && !Reference.IsValueCreated)
            _ = Task.Run(static () => { _ = Reference.Value; });
    }

    internal static (double Ratio, string Evidence) CpuWorkerRatio(string family, int workers, bool compact) =>
        FamilyAuxiliaryEvidence.Read(nameof(FamilyCanonicalMeasuredCost), "CpuWorkerReferenceRatio",
            () => Reference.Value.CpuWorkerRatio(family, workers, compact),
            (Ratio: 1d, Evidence: "WorkerScale=UnavailableConservativeP1"));

    private static FamilyCanonicalCostSnapshot LoadReference()
    {
        string? path = Environment.GetEnvironmentVariable("RT2_CANONICAL_COST_REFERENCE_PATH");
        if (!string.IsNullOrWhiteSpace(path)) return ParseLoaded(File.ReadAllBytes(path), "Override:" + Path.GetFullPath(path));
        using var stream = typeof(FamilyCanonicalMeasuredCost).Assembly.GetManifestResourceStream(CompressedResourceName)
            ?? throw new FileNotFoundException("CanonicalCostReference.EmbeddedResourceMissing", CompressedResourceName);
        return ReadEmbeddedReference(stream);
    }

    private static FamilyCanonicalCostSnapshot ReadEmbeddedReference(Stream stream)
    {
        int capacity = 0;
        if (stream.CanSeek && stream.Length >= sizeof(uint))
        {
            // A gzip member ends with its uncompressed length modulo 2^32.
            // Use it only as a bounded allocation hint; CopyTo still reads and
            // validates the full payload, including longer or concatenated members.
            Span<byte> size = stackalloc byte[sizeof(uint)];
            stream.Seek(-size.Length, SeekOrigin.End);
            stream.ReadExactly(size);
            stream.Position = 0;
            capacity = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(size), 16u * 1024 * 1024);
        }
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var bytes = new MemoryStream(capacity);
        gzip.CopyTo(bytes);
        return ParseLoaded(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)), "Embedded:" + ResourceName);
    }

    // Most of the measured asset is repeated escaped JSON inside work-shape
    // strings. A lookup belongs to just one parse. Compare the entire token,
    // so a hash collision or an alternate spelling can only miss the cache.
    private sealed class ReferenceStrings : JsonConverter<string>
    {
        private readonly Dictionary<int, (byte[] Token, string Value)> _values = [];

        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || reader.HasValueSequence || reader.ValueSpan.Length < 80)
                return reader.GetString();
            var token = reader.ValueSpan;
            var hash = new HashCode();
            hash.AddBytes(token);
            int key = hash.ToHashCode();
            if (_values.TryGetValue(key, out var hit) && token.SequenceEqual(hit.Token)) return hit.Value;
            string value = reader.GetString()!;
            _values[key] = (token.ToArray(), value);
            return value;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    private static FamilyCanonicalCostSnapshot ParseLoaded(ReadOnlySpan<byte> bytes, string source)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        var json = bytes;
        while (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        var reader = new FamilyCanonicalCostJsonContext(new JsonSerializerOptions { Converters = { new ReferenceStrings() } });
        var snapshot = CreateSnapshot(JsonSerializer.Deserialize(json, reader.FamilyCanonicalCostReference),
            ";CanonicalAssetSource=" + source + ";CanonicalAssetSha256=" + Convert.ToHexString(SHA256.HashData(bytes)), reader);
        Bootstrap.RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=CanonicalCostReferenceLoaded;elapsedMs={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4}");
        return snapshot;
    }

    internal static FamilyCanonicalCostSnapshot Parse(string json) =>
        CreateSnapshot(JsonSerializer.Deserialize(json, FamilyCanonicalCostJsonContext.Default.FamilyCanonicalCostReference), "");

    private static FamilyCanonicalCostSnapshot CreateSnapshot(FamilyCanonicalCostReference? document, string assetEvidence,
        FamilyCanonicalCostJsonContext? reader = null)
    {
        if (document is null) throw new InvalidDataException("CanonicalCostReference.NullDocument");
        if (document.SchemaVersion != 1 || document.Boundary != Boundary || document.Rows is null)
            throw new InvalidDataException("CanonicalCostReference.SchemaOrBoundaryMismatch");
        return new(document.Rows, document.CompleteCallCurves, reader) { AssetEvidence = assetEvidence };
    }

    internal static bool InScope(FilterBodyDescription family) => family.PlayersCount == 1 && family.Cost.CanonicalScope;
    internal static FamilyPhysicalQuote? TryQuote(FilterBodyDescription family, FamilyPhysicalQuoteRequest geometry,
        int rootPopulation, IReadOnlySet<string>? passedCoverage = null)
    {
        if (!InScope(family) || geometry.PrivateInput || geometry.PrivateOutput ||
            geometry.ComputationOnly && family.ConditionPerformance.UsesGpu) return null;
        if (family.RequiredPassedCoverage is { } required &&
            (passedCoverage is null || !required.SetEquals(passedCoverage))) return null;
        if (Reference.Value.IsEmpty) return null;
        return FamilyAuxiliaryEvidence.Read<FamilyPhysicalQuote?>(family.FamilyId, "FiniteCanonicalQuote", () =>
        {
            var snapshot = Reference.Value;
            var key = FamilyCanonicalCostShape.Describe(family, geometry.CompactInput, rootPopulation);
            return FamilyGpuReadback.Reference(family, snapshot.Quote(key, geometry, snapshot.RequiresSourceSurvival(key)
                ? SourceSurvival(family, passedCoverage, family.InputIdentity) : null));
        },
            null, family.InputIdentity);
    }

    // Boundary identity covers finite historical rows and complete-call curves.
    // LocalMeasurement/transport alone also occur on unrelated legacy paths.
    internal static bool IsCanonicalQuote(FamilyPhysicalQuote? quote) => quote is not null &&
        quote.Evidence.StartsWith(Boundary + ";", StringComparison.Ordinal);

    internal static bool HasShapeReference(FilterBodyDescription family, bool compact, int rootWindow,
        IReadOnlySet<string>? passedCoverage = null)
    {
        if (rootWindow <= 0) return false;
        if (family.RequiredPassedCoverage is { } required &&
            (passedCoverage is null || !required.SetEquals(passedCoverage))) return false;
        return InScope(family) && !Reference.Value.IsEmpty && FamilyAuxiliaryEvidence.Read(family.FamilyId, "FiniteCanonicalShapePresence",
            () =>
            {
                var snapshot = Reference.Value;
                var key = FamilyCanonicalCostShape.Describe(family, compact, rootWindow);
                // This is structural existence for finite-gap handling, not
                // admission of a price. A known N body with an unknown or
                // unmeasured source selector must not become a static CPS fit.
                // Quote remains responsible for selecting actual p or an
                // explicitly applicable legacy finite row.
                return snapshot.HasShapeReference(key) || snapshot.RequiresSourceSurvival(key);
            },
            false, family.InputIdentity);
    }

    private static double? SourceSurvival(FilterBodyDescription family, IReadOnlySet<string>? passed, string correlation) =>
        family.FamilyId != "N.Neow" ? null : FamilyAuxiliaryEvidence.Read<double?>(family.FamilyId, "FiniteCanonicalSourceSurvival",
            () => family.ResolveSurvival(passed ?? EmptyCoverage).SurvivalProbability, null, correlation);

    // The public quote request has no Compact root span. Only Dense implies its
    // own root count; Compact callers must use the explicit rootPopulation API.
    internal static FamilyPhysicalQuote? TryDenseQuote(FilterBodyDescription family, FamilyPhysicalQuoteRequest geometry)
    {
        if (geometry.ComputationOnly && family.ConditionPerformance.UsesGpu) return null;
        double n = geometry.MeanInputPopulation;
        return geometry.CompactInput || !double.IsFinite(n) || n < 1 || n > 16777216 || n != Math.Truncate(n)
            ? null : TryQuote(family, geometry, (int)n);
    }

    internal static FamilyCanonicalStagePrice? TryInvocation(FilterBodyDescription family, double inputs, bool compact,
        int rootPopulation, IReadOnlySet<string>? passedCoverage = null)
    {
        var quote = TryQuote(family, new(compact, false, inputs), rootPopulation, passedCoverage);
        if (quote is null) return null;
        double ms = quote.FixedWindowMilliseconds + inputs * quote.NanosecondsPerInput / 1e6;
        return double.IsFinite(ms) && ms >= 0 ? new(ms, quote.SetupMilliseconds, quote.Evidence) : null;
    }

    // ETA may repeat one public unit reference over real root fragments. This
    // does not quote a chain or a private transport allocation. Never infer a
    // Compact root span from its expected survivor population.
    internal static FamilyCanonicalStagePrice? TryStage(FilterBodyDescription family, double roots, double fraction,
        bool compact, int rootWindow, IReadOnlySet<string>? passedCoverage = null)
    {
        if (!double.IsFinite(roots) || roots <= 0 ||
            !double.IsFinite(fraction) || fraction is <= 0 or > 1 || rootWindow <= 0) return null;
        double full = Math.Floor(roots / rootWindow), remainder = roots - full * rootWindow;
        // No fictitious fractional SearchBatch and no implicit tail extrapolation.
        if (remainder != Math.Truncate(remainder)) return null;
        double milliseconds = 0; double? setup = 0;
        var evidence = new List<string>();
        bool Add(int population, double repetitions)
        {
            if (population == 0 || repetitions == 0) return true;
            double reached = SearchPredictabilityMath.ProbabilityAtLeastOne(fraction, population);
            if (!(reached > 0) || !double.IsFinite(reached)) return false;
            double inputs = population * fraction / reached;
            var price = TryInvocation(family, inputs, compact, population, passedCoverage);
            if (price is null) return false;
            milliseconds += repetitions * reached * price.Milliseconds;
            setup = setup.HasValue && price.SetupMilliseconds.HasValue ? Math.Max(setup.Value, price.SetupMilliseconds.Value) : null;
            evidence.Add($"RootFragment={population};Windows={repetitions:G17};Reach={reached:G17};" + price.Evidence);
            return true;
        }
        if (!Add(rootWindow, full) || !Add((int)remainder, 1) || !double.IsFinite(milliseconds)) return null;
        return new(milliseconds, setup, string.Join(';', evidence));
    }
}
