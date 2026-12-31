using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Search.Runtime;
using Godot;
using System.Text.Json;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

public partial class Main : Node
{
    protected Task? _run;
    protected ProductionSearchSession? _session;
    protected Exception? _failure;
    public override void _Ready()
    {
        GetTree().AutoAcceptQuit = false;
        ProductionSearchReplay.InitializeHostOnMainThread();
        _run = RunAsync();
    }
    public override void _Process(double delta)
    {
        if (_run is not { IsCompleted: true }) return;
        ProductionSearchReplay.FlushHostOnMainThread();
        if (_failure is not null) GD.PrintErr(_failure);
        GetTree().Quit(_failure is null ? 0 : 1);
        SetProcess(false);
    }
    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) _session?.Cancel();
    }
    protected async Task RunAsync(string[]? requestArgs = null)
    {
        try
        {
            string[] args = requestArgs ?? OS.GetCmdlineUserArgs();
            var mod = typeof(SearchCompiler).Assembly;
            string location = mod.Location;
            string hash = string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(location)));
            GD.Print($"Host=ProductionSearchHost;args={string.Join(' ', args.Where(a => a.StartsWith("--", StringComparison.Ordinal)))};mod={(string.IsNullOrEmpty(location) ? "unavailable:byte-loaded" : location)};modMvid={mod.ManifestModule.ModuleVersionId};modSha256={hash}");
            string Arg(string key, string? fallback = null)
            {
                int i = Array.IndexOf(args, key);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback ?? throw new ArgumentException("Missing " + key);
            }
            GD.Print("HostGroup=production-replay;requires=context,workload");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i++)
            {
                var option = args[i];
                if (!seen.Add(option)) throw new ArgumentException("Duplicate option " + option);
                switch (option)
                {
                    case "--context" or "--workload" or "--draft-snapshot" or "--output" or
                        "--warmup" or "--repeat" or "--cancel-after-ms":
                        if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                            throw new ArgumentException("Missing value for " + option);
                        break;
                    case "--cpu-only" or "--compat-no-fp64" or "--progress-log" or "--map-lossy-pipeline" or
                        "--check-exact" or "--require-gpu":
                        break;
                    default: throw new ArgumentException("Unknown replay option " + option);
                }
            }
            var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(Arg("--context"));
            var workload = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(Arg("--workload"));
            if (Array.IndexOf(args, "--draft-snapshot") >= 0)
            {
                // Import an actual saved UI draft through the current UI builder;
                // never maintain a second draft-to-query mapping in this host.
                var type = typeof(SearchCompiler).Assembly.GetType("RolltheSpire2.Ui.Workspace.WorkbenchQueryCompiler", true)!;
                var method = type.GetMethod("BuildSearchQuery", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    ?? throw new InvalidOperationException("UiQueryBuilderMissing");
                var draft = JsonSerializer.Deserialize(File.ReadAllText(Arg("--draft-snapshot")), method.GetParameters()[0].ParameterType, ProductionSearchReplay.JsonOptions)
                    ?? throw new InvalidDataException("UiDraftMissing");
                object?[] values = [draft, null, null];
                method.Invoke(null, values);
                if (JsonSerializer.Serialize(values[2], ProductionSearchReplay.JsonOptions) != JsonSerializer.Serialize(context.Context.EvaluationAssumptions.AncientEligibilityAssumptions, ProductionSearchReplay.JsonOptions))
                    throw new InvalidDataException("UiDraftContextAssumptionsMismatch");
                workload = workload with { Query = (SearchQuery)values[1]! };
            }
            if (context.SchemaVersion != 1 || workload.SchemaVersion != 1) throw new InvalidDataException("ReplaySchemaMismatch");
            string output = System.IO.Path.GetFullPath(Arg("--output"));
            Directory.CreateDirectory(output);
            int warmup = int.Parse(Arg("--warmup", "0")), repeat = int.Parse(Arg("--repeat", "1"));
            int cancelAfterMs = int.Parse(Arg("--cancel-after-ms", "0"));
            if (cancelAfterMs < 0) throw new ArgumentException("Invalid cancellation delay");
            if (warmup < 0 || repeat < 1) throw new ArgumentException("Invalid repeat/warmup");
            if (args.Contains("--cpu-only"))
                workload = workload with { Options = workload.Options with { CpuOnly = true } };
            if (args.Contains("--map-lossy-pipeline"))
            {
                var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(workload.Query, context.Context), workload.Options);
                await MapLossyPipelineChecks.RunAsync(compiled.Plan ?? throw new InvalidDataException(compiled.Issue), output);
                return;
            }
            for (int run = -warmup; run < repeat; run++)
            {
                var preparationWatch = System.Diagnostics.Stopwatch.StartNew();
                var compiled = SearchCompiler.Compile(workload.Query, context.Context);
                var result = SearchPreparationCompiler.Compile(compiled, workload.Options);
                if (!result.Success || result.Plan is null) throw new InvalidOperationException("ProductionCompile:" + result.Issue);
                if (args.Contains("--check-exact")) Recall.CheckRange(result.Plan);
                double compilePreparationMs = preparationWatch.Elapsed.TotalMilliseconds;
                var rewardPoolPreparationBefore = result.Plan.Model.RewardPoolPreparation?.Capture();
                string label = run < 0 ? "warmup" + (-run) : "run" + run;
                Console.WriteLine($"standaloneRun={label};semanticFingerprint={compiled.SemanticFingerprint}");
                RolltheSpire2.Search.Runtime.ShionExactTrialMetrics.Reset();
                long allocatedBefore = GC.GetTotalAllocatedBytes(precise: false);
                var observationWatch = System.Diagnostics.Stopwatch.StartNew();
                double? firstCandidateMs = null, cancellationRequestedMs = null;
                var completedScanSamples = new List<object> { new { scanned = 0L, elapsedMs = 0d, afterCompletion = false } };
                // Rejections can be counted before earlier ordinals finish Exact.
                // Keep that progress series and observe the contiguous cursor independently.
                var profile = RolltheSpire2.Compatibility.RuntimeProfileRegistry.Select(result.Plan.Model.Detection);
                ulong scanStart = result.Plan.MappedStartOrdinal;
                if (!result.Plan.IsMapped && !VisibleSeedCandidateCodec.TryParseOrdinal(profile, result.Plan.CanonicalStartSeed,
                        out scanStart, out _, out _))
                    throw new InvalidDataException("Host.InvalidCanonicalStartSeed");
                var safeCursorSamples = new List<object>
                    { new { scanned = 0L, nextOrdinal = scanStart, elapsedMs = 0d, afterCompletion = false } };
                ulong lastCursor = scanStart;
                long lastSampledScanned = 0;
                double nextScanObservationMs = 0;
                bool logProgress = args.Contains("--progress-log");
                double nextProgressMs = 10000;

                await using var session = args.Contains("--compat-no-fp64")
                    ? FamilyExecutionCoordinator.Start(result.Plan, failOnPhysicalRecovery: true, gpuFloat64Available: false)
                    : await FamilyExecutionCoordinator.StartVerifiedAsync(result.Plan, CancellationToken.None,
                        failOnPhysicalRecovery: true, gpuAvailable: args.Contains("--cpu-only") ? false : null);
                _session = session;
                double sessionConstructionMs = observationWatch.Elapsed.TotalMilliseconds;
                var cancelWatch = System.Diagnostics.Stopwatch.StartNew();
                bool cancelIssued = false;
                var confirmed = args.Contains("--check-exact") ? new List<string>() : null;
                using var matches = new StreamWriter(System.IO.Path.Combine(output, label + ".matches.jsonl"));
                while (!session.Completion.IsCompleted)
                {
                    if (logProgress && observationWatch.Elapsed.TotalMilliseconds >= nextProgressMs)
                    {
                        var observed = session.GetProgress();
                        RolltheSpire2.Bootstrap.RuntimeLog.TryBackgroundInfo($"hostObservedProgress=true;run={label};scanned={observed.ScannedCount};requested={observed.RequestedScanCount};matches={observed.MatchCount};unverified={observed.UnverifiedCandidateCount};pending={observed.PendingCandidateCount};elapsedMs={observationWatch.Elapsed.TotalMilliseconds:F1}");
                        nextProgressMs = observationWatch.Elapsed.TotalMilliseconds + 10000;
                    }
                    if (observationWatch.Elapsed.TotalMilliseconds >= nextScanObservationMs)
                    {
                        ObserveCompletedScan(afterCompletion: false);
                        nextScanObservationMs = observationWatch.Elapsed.TotalMilliseconds + 25;
                    }
                    if (cancelAfterMs > 0 && !cancelIssued && cancelWatch.ElapsedMilliseconds >= cancelAfterMs)
                    { cancellationRequestedMs = observationWatch.Elapsed.TotalMilliseconds; session.Cancel(); cancelIssued = true; }
                    Drain();
                    // Drain on the thread pool; a Godot frame must not throttle
                    // the bounded Production candidate channel.
                    await Task.WhenAny(session.Completion, Task.Delay(1)).ConfigureAwait(false);
                }
                await session.Completion.ConfigureAwait(false);
                ObserveCompletedScan(afterCompletion: true);
                Drain();
                double completionAndDrainMs = observationWatch.Elapsed.TotalMilliseconds;
                var progress = session.GetProgress();
                var rows = ReplayEvidence.WriteInvocationReceipt(session, output, label, args.Contains("--compat-no-fp64"));
                var continuationPath = System.IO.Path.Combine(output, label + ".continuation.json");
                ReplayEvidence.WriteEvidence(continuationPath, session.CaptureContinuation());
                File.WriteAllText(System.IO.Path.Combine(output, label + ".summary.json"), JsonSerializer.Serialize(new
                { progress, families = session.FamilyIds, session.ExecutionPlan.DecisionEvidence, result.Plan.SourceIdentity,
                    scanStart, safeNextOrdinal = session.GetSafeNextOrdinal(), diagnostics = session.GetDiagnosticSummary(),
                    exactTrialMetrics = RolltheSpire2.Search.Runtime.ShionExactTrialMetrics.Snapshot(),
                    hostObservations = new { compilePreparationMs, sessionConstructionMs, completionAndDrainMs,
                        requestedGpuOptimizations = System.Environment.GetEnvironmentVariable("RT2_SHION_GPU_TRIAL") ?? "production-default",
                        requestedExactOptimizations = System.Environment.GetEnvironmentVariable("RT2_SHION_EXACT_TRIAL") ?? "production-default",
                        requestedCpuPrefilter = System.Environment.GetEnvironmentVariable("RT2_CPU_FOUR_WAY_PREFILTER") ?? "production-default",
                        requestedPreparedPools = System.Environment.GetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS") ?? "production-default",
                        rewardPoolPreparationBefore, rewardPoolPreparationAfter = session.CaptureRewardPoolPreparationEvidence(),
                        firstCandidateMs, cancellationRequestedMs,
                        cancellationCompletionMs = cancellationRequestedMs.HasValue ? observationWatch.Elapsed.TotalMilliseconds - cancellationRequestedMs.Value : (double?)null,
                        managedAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false) - allocatedBefore,
                        processPeakWorkingSetBytes = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64,
                        completedScanSamples, safeCursorSamples, scanObservationCadenceMs = 25,
                        boundary = "SessionConstructionToDrain;ProcessPeakIncludesEarlierHostWork;AllocationIncludesAllManagedThreads" }
                }, ProductionSearchReplay.JsonOptions));
                Console.WriteLine($"standaloneCompleted={label};state={progress.State};scanned={progress.ScannedCount};matches={progress.MatchCount};cps={progress.SeedsPerSecond}");
                if (progress.State == SearchRunState.Faulted) throw new InvalidOperationException(progress.FailureCode);
                if (!cancelIssued && progress.State != SearchRunState.Completed && requestArgs is null)
                    throw new InvalidOperationException($"Unexpected search state {progress.State}");
                if (args.Contains("--require-gpu") && !rows.Any(row => row.UsesGpu && row.Inputs > 0))
                    throw new InvalidOperationException("No measured GPU inputs");
                if (args.Contains("--check-exact"))
                    Recall.Compare(result.Plan, scanStart, confirmed!, progress, session.GetSafeNextOrdinal(), session.AllowsRareBlockedSeed());
                _session = null;
                void ObserveCompletedScan(bool afterCompletion)
                {
                    if (session.TryGetSafeNextOrdinal(out ulong cursor) && cursor > lastCursor)
                    {
                        safeCursorSamples.Add(new { scanned = checked((long)(cursor - scanStart)), nextOrdinal = cursor,
                            elapsedMs = observationWatch.Elapsed.TotalMilliseconds, afterCompletion });
                        lastCursor = cursor;
                    }
                    long scanned = session.GetProgress().ScannedCount;
                    if (scanned <= lastSampledScanned) return;
                    completedScanSamples.Add(new { scanned, elapsedMs = observationWatch.Elapsed.TotalMilliseconds, afterCompletion });
                    lastSampledScanned = scanned;
                }
                void Drain()
                {
                    var received = new List<string>();
                    while (session.TryReadCandidate(out var candidate))
                        if (candidate is not null)
                        {
                            firstCandidateMs ??= observationWatch.Elapsed.TotalMilliseconds;
                            matches.WriteLine(JsonSerializer.Serialize(new
                            {
                                candidate.Seed, candidate.MatchEvidence, candidate.MatchedRouteIds, candidate.Witnesses,
                                candidate.ProfileId, candidate.CharacterKey, candidate.Ascension, candidate.SnapshotFingerprint,
                                candidate.ValidationDisposition, candidate.ValidationIssue, candidate.ExecutionWarnings,
                                candidate.SupportScope, candidate.IsUnverified, candidate.IsUnfiltered
                            }, new JsonSerializerOptions(ProductionSearchReplay.JsonOptions) { WriteIndented = false }));
                            if (candidate.ValidationDisposition == SearchDisposition.Match) confirmed?.Add(candidate.Seed);
                            received.Add(candidate.Seed);
                        }
                    if (received.Count == 0) return;
                    ReplayEvidence.FlushReceipt(matches);
                    foreach (string seed in received) session.AcknowledgeCandidate(seed);
                }
            }
            Console.WriteLine("Replay complete");
        }
        catch (Exception ex) { _failure = ex; }
    }
}
