using HarmonyLib;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Verification;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Bootstrap;

internal static class ModRuntime
{
    private static readonly object Sync = new();
    private static bool _initialized;

    public static ModRuntimeSnapshot Snapshot { get; private set; } = ModRuntimeSnapshot.NotInitialized;

    public static void Initialize()
    {
        lock (Sync)
        {
            if (_initialized)
            {
                return;
            }

            RuntimeLog.InitializeOnMainThread();
            Infrastructure.Diagnostics.RenderingEnvironmentEvidence.RecordStartup();
            Infrastructure.Persistence.HistoricalRuntimeData.Archive(Path.GetDirectoryName(OperationalFileLog.LogDirectory)!);
        Search.FamilyExecution.FamilyDeviceProfileFoundation.CaptureAvailabilityOnMainThread();
            // OneTimeInitialization reads this manager before ModManager invokes us.
            GameVersionDetection detection = GameVersionDetector.Detect(() =>
            {
                var release = MegaCrit.Sts2.Core.Debug.ReleaseInfoManager.Instance.ReleaseInfo;
                return release is null ? null : (release.Version, release.Branch);
            });
            RuntimeVersionResolution compatibility = RuntimeProfileRegistry.Resolve(detection);
            IRuntimeProfile profile = RuntimeProfileRegistry.Select(compatibility);
            SeedRngVectorVerification vectors = SeedRngVectorVerifier.RunAll();
            AssemblyEvidence assemblyEvidence = AssemblyEvidence.Capture();
            Snapshot = new ModRuntimeSnapshot(
                detection,
                profile,
                compatibility,
                vectors,
                assemblyEvidence,
                "RolltheSpire2 1.3.3: Query -> Filter -> Predictor -> Query validation -> Result. Runtime version and authority identities remain separate.");

            RuntimeLog.Info(
                $"Runtime initialized: game={detection.DisplayVersion}; profile={profile.ProfileId}; " +
                $"compatibility={compatibility.SupportKind}; confidence={compatibility.Confidence}; runtimeAccepted={compatibility.RuntimeAccepted.ToString().ToLowerInvariant()}; " +
                $"gameVersionIdentity={compatibility.GameVersionIdentity}; reference={compatibility.ReferenceVersion}; " +
                $"rulesAdaptedThrough={compatibility.RulesAdaptedThroughVersion}; releaseSupported={compatibility.IsReleaseSupported.ToString().ToLowerInvariant()}; " +
                $"semanticProfile={compatibility.SemanticProfileId}; " +
                $"semanticFingerprint={RuntimeProfilePolicies.RngSemanticFingerprint(compatibility.SemanticProfileId)}; " +
                $"capability={profile.Capability}; versionDetected={detection.IsExact.ToString().ToLowerInvariant()}; " +
                $"rngVectors={(vectors.Passed ? "Passed" : "Failed")}({vectors.Cases.Count})");
            if (compatibility.IsFallback)
            {
                RuntimeLog.Warn(
                    $"compatibilityWarning=UnvalidatedGameVersion;detected={compatibility.DetectedVersion}; " +
                    $"reference={compatibility.ReferenceVersion};rulesAdaptedThrough={compatibility.RulesAdaptedThroughVersion};profile={compatibility.ProfileId}; " +
                    "RT2 will attempt compatible prediction/search using captured authority; game-version validation remains pending.");
            }
            RuntimeLog.Info($"Readable log: {RuntimeLog.CurrentLogPath}");
            RuntimeLog.Info($"rt2BuildIdentity={assemblyEvidence.Build}");
            RuntimeLog.Info($"rt2LoadedModuleId={assemblyEvidence.LoadedModuleId:D}");
            RuntimeLog.GlobalSummary("RT2 loaded", startup: true);
            RuntimeLog.Info($"versionEvidence={detection.Evidence}");
            if (!detection.IsExact) RuntimeLog.Warn($"versionDetectionFailed={detection.FailureReason}");
            // Historical parser keys are retained. Their hash covers a matching startup file.
            RuntimeLog.Info($"rewriteAssemblyPath={(assemblyEvidence.AssemblyPath.Length > 0 ? "<RT2_DLL>" : "unavailable")}");
            RuntimeLog.Info($"rewriteAssemblySha256={(assemblyEvidence.HasStartupFileHash ? assemblyEvidence.StartupFileSha256 : "unavailable")}");
            RuntimeLog.Info($"rewriteAssemblyHashExact={assemblyEvidence.HasStartupFileHash.ToString().ToLowerInvariant()}");
            RuntimeLog.Info("rt2AssemblyHashScope=StartupFileMatchingLoadedModule");
            if (!assemblyEvidence.HasStartupFileHash)
            {
                RuntimeLog.Info($"RT2 startup file hash unavailable: {assemblyEvidence.FailureReason}");
            }

            InstallPatchOwner("MainMenu", harmony => MainMenuPatchInstaller.Install(harmony));
            InstallPatchOwner("OperationObservation", harmony =>
            {
                // The synchronized removal observer uses the common picker and
                // purchase observations. An unsupported removal hook can fail
                // independently while those common observations keep working.
                if (StartupPatchInstallation.Install(harmony, "OperationObservation", PredictorOperationCapture.Install))
                    StartupPatchInstallation.Install(harmony, "OperationShopRemoval", PredictorOperationCapture.InstallShopRemovalObserver);
            });
            InstallPatchOwner("OperationEventObservation", harmony =>
                StartupPatchInstallation.Install(harmony, "OperationEventObservation", PredictorOperationEventCapture.Install));
            InstallPatchOwner("NeowOperationUi", harmony =>
                StartupPatchInstallation.Install(harmony, "NeowOperationUi", group => NeowOperationPredictionPatch.Install(group)));

            if (compatibility.AllowsProductionSearch)
                Search.FamilyExecution.FamilyCanonicalMeasuredCost.BeginPreload();
            _initialized = true;
        }
    }

    private static void InstallPatchOwner(string owner, Action<Harmony> install)
    {
        try
        {
            install(new Harmony($"{ModEntry.ModId}.{owner}"));
        }
        catch (Exception ex)
        {
            RuntimeLog.Fault($"startupFault=true;phase={owner}Installation", ex);
        }
    }
}

internal sealed record ModRuntimeSnapshot(
    GameVersionDetection Detection,
    IRuntimeProfile Profile,
    RuntimeVersionResolution Compatibility,
    SeedRngVectorVerification Vectors,
    AssemblyEvidence AssemblyEvidence,
    string Status)
{
    public bool IsCompatibilityFallback => Compatibility.IsFallback;
    public bool IsPendingRuntimeValidation => Compatibility.IsPendingValidation;
    public bool RequiresCompatibilityWarning => Compatibility.RequiresCompatibilityWarning;
    public bool RuntimeAccepted => Compatibility.RuntimeAccepted;
    public CompatibilityConfidence CompatibilityConfidence => Compatibility.Confidence;

    public static ModRuntimeSnapshot NotInitialized { get; } = new(
        GameVersionDetection.NotDetected,
        UnsupportedProfile.Instance,
        RuntimeVersionResolution.Unsupported(string.Empty, "not-initialized"),
        SeedRngVectorVerification.NotRun,
        AssemblyEvidence.NotInitialized,
        "Not initialized.");
}
