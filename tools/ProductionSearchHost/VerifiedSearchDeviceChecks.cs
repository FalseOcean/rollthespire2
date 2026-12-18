using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;

internal static class VerifiedSearchDeviceChecks
{
    internal static async Task RunAsync(ProductionSearchReplayContext captured, ProductionSearchReplayWorkload workload,
        string output, Action<ProductionSearchSession?> observeSession)
    {
        var compiled = SearchCompiler.Compile(workload.Query, captured.Context);
        var request = SearchPreparationCompiler.Compile(compiled, workload.Options with
        { ScanCount = 128, TargetMatchCount = int.MaxValue }).Plan ?? throw new InvalidDataException("DeviceProbe.Compile");
        var state = FamilyDeviceProfileFoundation.Initialization;
        var before = state.Capture();
        Require(FamilyGpuNumerics.Preview() is null, "ColdPreviewCannotAssumeFp64");
        var cold = Preview();
        Require(state.Capture() == before && cold.Eta?.Plan.ExecutionOrderUnits.All(unit =>
            !unit.GpuNumericRequirements.HasFlag(GpuNumericRequirements.Float64)) == true, "ColdPreviewCreatesNoDevice");

        var first = await Run("verified-first", null);
        Require(first.Int64 && first.Float64 && first.UsesGpu, "LocalDoubleAndIntegerResultsInActualPlan");
        var hot = Preview();
        Require(FamilyGpuNumerics.Preview() is { Float64: true, Int64: true } &&
            hot.FamilyOrder.SequenceEqual(first.Order) && hot.Eta!.Plan.ExecutionOrderUnits.Any(unit =>
                unit.GpuNumericRequirements.HasFlag(GpuNumericRequirements.Float64)), "HotPreviewMatchesVerifiedExecutionOrder");
        var again = await Run("verified-second", null);
        Require(again.Order.SequenceEqual(hot.FamilyOrder), "SecondSearchRetainsHotPreviewOrder");

        // Simulate a renderer/compute adapter disagreement, even if the old
        // pricing identity is restored by the local owner during planning.
        var local = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        long priceRevision = SearchPerformanceProfileFoundation.QuoteDeviceRevision;
        string pricingEnvironment = state.Capture().NumericEnvironmentKey;
        SearchPerformanceProfileFoundation.ObserveRenderer(pricingEnvironment, "Fixture-Other-Renderer", local.RenderingBackend);
        Require(SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity() == local &&
            SearchPerformanceProfileFoundation.QuoteDeviceRevision == priceRevision, "ReopenedRendererKeepsComputeDevice");
        var reference = local with { GpuIdentity = "NVIDIA GeForce RTX 4060 Laptop GPU", RenderingBackend = "d3d12" };
        Require(ModernNeowCapsuleComposite.IsMeasuredDevice(reference) &&
            !ModernNeowCapsuleComposite.IsMeasuredDevice(reference with { GpuIdentity = "Fixture-Other-Adapter" }) &&
            !ModernNeowCapsuleComposite.IsMeasuredDevice(reference with { RenderingBackend = "vulkan" }),
            "MeasuredNeowRelicPreferenceRequiresTheMeasuredComputeDevice");
        SearchPerformanceProfileFoundation.ObserveGpuIdentity(local.GpuIdentity, local.RenderingBackend);
        Require(SearchPerformanceProfileFoundation.QuoteDeviceRevision == priceRevision, "SameDeviceKeepsPricingRevision");
        SearchPerformanceProfileFoundation.ObserveGpuIdentity("Fixture-Other-Pricing-Adapter", local.RenderingBackend);
        long staleQuote = SearchPerformanceProfileFoundation.QuoteDeviceRevision;
        var switched = await Run("verified-price-switch", null);
        var arithmetic = new FamilyGpuNumericReceipt(switched.Int64, switched.Float64);
        Require(!FamilyExecutionCoordinator.CanReuseVerifiedPlan(arithmetic, staleQuote, out bool sameDevice) && !sameDevice &&
            FamilyExecutionCoordinator.CanReuseVerifiedPlan(arithmetic, SearchPerformanceProfileFoundation.QuoteDeviceRevision, out _) &&
            !FamilyExecutionCoordinator.CanReuseVerifiedPlan(arithmetic with { Float64 = false }, SearchPerformanceProfileFoundation.QuoteDeviceRevision, out _),
            "DiscardStaleQuoteEvenIfBothDevicesVerifyBothWidths");
        Require(SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity() == local &&
            SearchPerformanceProfileFoundation.QuoteDeviceRevision > priceRevision &&
            switched.Order.SequenceEqual(first.Order) && switched.Matches.SequenceEqual(first.Matches) && switched.Next == first.Next,
            "LocalOwnerReplacesStalePricingDeviceWithoutChangingResults");

        var firstWindow = SearchPreparationCompiler.Compile(compiled, request.RunOptions with { ScanCount = 1 }).Plan!;
        var prefix = await Run("verified-resume-prefix", null, prepared: firstWindow);
        var checkpoint = ProductionSearchReplay.Read<SearchContinuationSnapshot>(Path.Combine(output, "verified-resume-prefix.continuation.json"));
        var nextWindow = SearchPreparationCompiler.Compile(compiled, request.RunOptions with
        {
            StartSeed = VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, checkpoint.NextOrdinal),
            ScanCount = request.ScanCount - 1
        }).Plan!;
        var resumed = await Run("verified-resume-remainder", null, prepared: nextWindow, continuation: checkpoint);
        Require(prefix.Next == checkpoint.NextOrdinal && resumed.Next == first.Next &&
            prefix.Matches.Concat(resumed.Matches).SequenceEqual(first.Matches) && resumed.Order.SequenceEqual(hot.FamilyOrder),
            "SavedContinuationReusesVerifiedOrderAndKeepsAllExactResults");

        var cases = new List<Receipt> { first, again };
        foreach (var (name, int64, float64) in new[] { ("fp64-refused", true, false), ("int64-refused", false, true), ("both-refused", false, false) })
        {
            var result = await Run(name, kind => kind == FamilyGpuNumericProbe.Int64 && !int64 ||
                kind == FamilyGpuNumericProbe.Float64 && !float64);
            Require(result.Int64 == int64 && result.Float64 == float64 && result.UsesGpu == int64,
                "ObservedLimitsOnlyExcludeDependentGpuBodies:" + name);
            cases.Add(result);
        }
        var unhealthy = await Run("health-refused", kind => kind != FamilyGpuNumericProbe.Float64, allowRecovery: true);
        Require(!unhealthy.UsesGpu && unhealthy.FilterPlan.All(f => (f & GpuNumericRequirements.Int64) == 0),
            "FailedHealthCheckDoesNotSendAnySearchWorkToDevice");
        cases.Add(unhealthy);
        Require(FamilyGpuNumerics.Preview() is null && Preview().Eta?.Plan.ExecutionOrderUnits.All(unit =>
            !unit.GpuNumericRequirements.HasFlag(GpuNumericRequirements.Float64)) == true,
            "FailedHealthCheckInvalidatesReceiptAndRestoresColdPreview");
        var recovered = await Run("verified-after-failed-health", null);
        Require(recovered.Int64 && recovered.Float64 && recovered.Order.SequenceEqual(Preview().FamilyOrder),
            "NewLocalDeviceReestablishesCapabilitiesAndHotPreview");
        cases.Add(recovered);
        string[] seeds = ["FYCYJK6FCJFP"];
        ulong next = first.Next;
        Require(cases.All(data => data.Matches.SequenceEqual(seeds) && data.Next == next), "AllModesReturnIdenticalExactAndCursor");

        using var cancelled = new CancellationTokenSource();
        try
        {
            await using var unexpected = await FamilyExecutionCoordinator.StartVerifiedAsync(request, cancelled.Token, injectMismatch: kind =>
            { if (kind == FamilyGpuNumericProbe.Int64) cancelled.Cancel(); return false; });
            throw new InvalidOperationException("DeviceProbe.CancelledStartupReturnedSession");
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }
        Require(state.Capture().ActiveOwners == 0 && FamilyGpuNumerics.Preview() is { Int64: true, Float64: true },
            "CancelledStartupReleasesOwnerAndPreservesIndependentReceipt");

        await using (var owner = new FamilyGpuExecutionOwner())
        {
            await owner.VerifyNumericsAsync(CancellationToken.None);
            var original = new InvalidOperationException("DeviceProbe.InjectedExecutionFault");
            try { await owner.ExecuteAsync<bool>(_ => throw original, CancellationToken.None); }
            catch (InvalidOperationException caught) when (ReferenceEquals(caught, original)) { }
            Require(FamilyGpuNumerics.Preview() is null, "GpuWorkFaultInvalidatesPreviewReceipt");
        }
        var active = state.Capture();
        state.ObserveEnvironment(active.EnvironmentKey + ":fixture-other-environment", true, active.RenderingBackend);
        Require(FamilyGpuNumerics.Preview() is null, "OtherEnvironmentCannotReadReceipt");
        string other = state.Capture().NumericEnvironmentKey;
        SearchPerformanceProfileFoundation.ObserveRenderer(other, "Fixture-New-Renderer", active.RenderingBackend);
        var expected = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        long switchedRevision = SearchPerformanceProfileFoundation.QuoteDeviceRevision;
        FamilyDeviceProfileFoundation.ObserveFamilyComputeAvailable("Fixture-Late-Adapter", active.NumericEnvironmentKey);
        Require(expected.GpuIdentity == "Fixture-New-Renderer" &&
            SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity() == expected &&
            SearchPerformanceProfileFoundation.QuoteDeviceRevision == switchedRevision, "IgnoreLateComputeAfterRendererChange");
        state.ObserveEnvironment(active.EnvironmentKey, true, active.RenderingBackend);
        Require(FamilyGpuNumerics.Preview() is null, "ReobservedEnvironmentRequiresItsOwnReceipt");
        SearchPerformanceProfileFoundation.ObserveRenderer(state.Capture().NumericEnvironmentKey, local.GpuIdentity, active.RenderingBackend);
        FamilyDeviceProfileFoundation.ObserveFamilyComputeAvailable("Fixture-Late-Adapter", active.NumericEnvironmentKey);
        Require(SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity() == local,
            "ReturningToSameRendererStillRejectsItsPreviousGeneration");
        long revision = FamilyGpuNumerics.PreviewRevision;
        await using (var firstOwner = new FamilyGpuExecutionOwner())
        await using (var secondOwner = new FamilyGpuExecutionOwner())
        {
            var verified = await Task.WhenAll(firstOwner.VerifyNumericsAsync(CancellationToken.None).AsTask(),
                secondOwner.VerifyNumericsAsync(CancellationToken.None).AsTask());
            Require(verified[0] == verified[1] && FamilyGpuNumerics.PreviewRevision == revision + 1,
                "ConcurrentEquivalentLocalDevicesShareOneReceipt");
            var environment = state.Capture().NumericEnvironmentKey;
            await firstOwner.ExecuteAsync(rd =>
            {
                var key = FamilyGpuNumerics.Identity(rd, environment);
                return FamilyGpuNumerics.Verify(rd, key with { PipelineUuid = key.PipelineUuid + ":fixture-second-device" }, CancellationToken.None);
            }, CancellationToken.None);
            Require(FamilyGpuNumerics.Preview() is null, "TwoObservedDeviceIdentitiesCannotChoosePreviewReceipt");
        }

        CompatibilityChecks.WriteEvidence(Path.Combine(output, "verified-device-checks.json"), new
        {
            Passed = true, ActualMath = true, FailureMode = "Injected post-dispatch mismatch, not physical missing-capability hardware",
            ColdOrder = cold.FamilyOrder, HotOrder = hot.FamilyOrder, Cases = cases, Prefix = prefix, Resumed = resumed,
            FailedHealthRechecksAndRestoresPreview = true, CancelledDuringInt64 = true, ReobservedEnvironmentInvalidatesPreview = true,
            InjectedGpuWorkFaultInvalidatesPreview = true, ConcurrentVerificationSingleFlight = true,
            SyntheticSecondDeviceIdentityDisablesPreview = true, LateAdapterIgnored = true, StaleQuoteDiscarded = true
        });
        Console.WriteLine("VERIFIED_SEARCH_DEVICE_PASS actual=true;injectedRestrictions=4;cancellation=true;preview=true;searchResults=true");

        RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview Preview() => WorkbenchProbabilityPreview.Compute(compiled,
            request.TargetMatchCount, request.WorkerCount, cpuOnly: false, mapLossy: request.MapLossy,
            gpuRootBatchSize: request.RunOptions.GpuRootBatchSize, useCompatibleSeedHash: request.RunOptions.UseCompatibleSeedHash);

        async Task<Receipt> Run(string name, Func<FamilyGpuNumericProbe, bool>? inject, bool allowRecovery = false,
            PreparedSearch? prepared = null, SearchContinuationSnapshot? continuation = null)
        {
            var current = prepared ?? request;
            await using var session = await FamilyExecutionCoordinator.StartVerifiedAsync(current, CancellationToken.None,
                failOnPhysicalRecovery: !allowRecovery, continuation: continuation, injectMismatch: inject);
            observeSession(session);
            var matches = new List<string>();
            while (!session.Completion.IsCompleted)
            {
                Drain();
                await Task.WhenAny(session.Completion, Task.Delay(2));
            }
            await session.Completion;
            Drain();
            observeSession(null);
            var progress = session.GetProgress();
            Require(progress.State == SearchRunState.Completed && progress.ScannedCount == current.ScanCount &&
                progress.UnverifiedCandidateCount == 0 && progress.PendingCandidateCount == 0, "CompletedOriginalQuery:" + name);
            string decision = session.ExecutionPlan.DecisionEvidence.FirstOrDefault(s => s.StartsWith("LocalDeviceNumerics;", StringComparison.Ordinal)) ?? "";
            bool verifiedInt64 = decision.Contains("int64=True", StringComparison.Ordinal);
            bool verifiedFloat64 = decision.Contains("fp64=True", StringComparison.Ordinal);
            var units = session.ExecutionPlan.ExecutionOrderUnits;
            GpuNumericRequirements[] requirements = units.Select(body => body.GpuNumericRequirements).ToArray();
            Require((verifiedInt64 || requirements.All(r => !r.HasFlag(GpuNumericRequirements.Int64))) &&
                (verifiedFloat64 || requirements.All(r => !r.HasFlag(GpuNumericRequirements.Float64))), "NoExcludedBodySelected:" + name);
            CompatibilityChecks.WriteInvocationReceipt(session, output, name, false);
            CompatibilityChecks.WriteEvidence(Path.Combine(output, name + ".continuation.json"), session.CaptureContinuation());
            return new Receipt(name, verifiedInt64, verifiedFloat64, units.Any(body => body.UsesGpu),
                units.Select(FamilyExecutionCoordinator.FamilyOrderKey).ToArray(), requirements, matches.ToArray(), session.GetSafeNextOrdinal());

            void Drain()
            {
                while (session.TryReadCandidate(out var candidate) && candidate is not null)
                {
                    Require(candidate.ValidationDisposition == SearchDisposition.Match, "ExactDelivery:" + name);
                    matches.Add(candidate.Seed);
                    session.AcknowledgeCandidate(candidate.Seed);
                }
            }
        }
    }

    private static void Require(bool okay, string issue)
    {
        if (!okay) throw new InvalidDataException("DeviceProbe." + issue);
    }

    private sealed record Receipt(string Case, bool Int64, bool Float64, bool UsesGpu, string[] Order,
        GpuNumericRequirements[] FilterPlan, string[] Matches, ulong Next);
}
