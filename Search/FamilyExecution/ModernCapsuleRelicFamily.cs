using System.Diagnostics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal static partial class ModernCapsuleRelicFamily
{
    internal const string Obligation = "R.Capsule";
    private const string Revision = "R.Relic.Cpu.ModernCapsuleHeads.20261114.v1";

    internal static bool TryCreate(SearchModel model, FilterExecutionPreferences preferences,
        out FilterBodyDescription? body, bool preferGpu, GpuNumericalVariant numericalVariant, bool includeOrdinary = true)
    {
        body = null;
        if (model.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 ||
            !NeowReplayPlan.HasCapsule(model)) return false;
        NeowReplayPlan route;
        try { route = NeowReplayPlan.Compile(model, true); }
        catch (InvalidOperationException error) when (error.Message is "NeowFamilyReplayAuthorityUnavailable" or "NeowFamilyUnmappedIdentity" or
            "RFamilyUnboundCapsuleRoute_ExactOnly" or "RFamilyCapsulePredicateUnsupported_ExactOnly")
        {
            return false;
        }
        if (ModernCapsuleRelicPlan.TryCompile(model, route) is not { } plan) return false;
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        int slot = model.Authority.PlayerSlotIndex;
        // With fully modeled direct pickups, the existing conditional solver owns
        // both the offer and its bag draws. Unknown pickups and Bones route unions
        // can keep extra candidates and retain their separate survival status.
        var projection = !plan.HasUnresolvedPickup && !route.Bones &&
            !model.Evaluation.RelicSequenceConditions.Any(c => !c.IsEmpty) &&
            !model.Evaluation.RelicShopSequenceConditions.Any(c => !c.IsEmpty)
            ? FamilyAuxiliaryEvidence.Read<NeowFamilyProjections?>(RelicFamily.Id, "ModernCapsule.Survival",
                () => new(model, route, true, plan.Pool), null, model.SnapshotFingerprint) : null;
        var unknown = FamilySurvivalProjection.Unresolved(RelicFamily.Id, "ModernCapsuleSelectionProbabilityUnpriced");
        var heads = FamilyAuxiliaryEvidence.Read<double?>(RelicFamily.Id, "ModernCapsule.BagHeadProbability",
            () => plan.EstimateHeadSurvival(), null, model.SnapshotFingerprint);
        var identity = FamilyAuxiliaryEvidence.Read<double?>(RelicFamily.Id, "ModernCapsule.OfferProbability",
            () => NeowFamilyProjections.IdentityProbability(route, route.Filter), null, model.SnapshotFingerprint);
        FamilySurvivalProjection Survival(IReadOnlySet<string> passed)
        {
            if (projection?.Survival(passed) is { IsResolved: true } existing) return existing;
            if (passed.Contains(InitialRoomsInvocation.TreasureCoverage))
                return FamilySurvivalProjection.Unresolved(RelicFamily.Id, "InitialTreasureSharedCapsuleBagJointUnknown");
            if (heads is null || identity is null) return unknown;
            bool afterNeow = passed.Contains("N.Neow");
            return FamilySurvivalProjection.Resolved(RelicFamily.Id, heads.Value * (afterNeow ? 1 : identity.Value),
                "ModernCapsule.RequiredLaneHeadsAndEarlyUnknownUpperEnvelope;" +
                (afterNeow ? "ConditionalOnOpening;AdditionalNeowEffectsAssumedIndependent" : "OpeningOfferIncluded"));
        }
        var preparation = new PreparedFilter(RelicFamily.Id)
        {
            Coverage = [Obligation],
            Obligations = [new(Obligation, slot)],
            Remainders = plan.HasUnresolvedPickup ? [Obligation + ":UnresolvedPickupContinuationRetainedForExact"] : [],
            AnalyticalCost = new(RelicFamily.Id, CpuFilterExecution.Capacity, [], "ModernCapsuleHeadWorkUnpriced"),
            Survival = FamilyAuxiliaryEvidence.Read(RelicFamily.Id, "ModernCapsule.OfferAndBag",
                () => Survival(new HashSet<string>()), unknown, model.SnapshotFingerprint),
            HasConditionalProjections = true, SurvivalResolver = Survival
        };
        // Let a parallel lead feed its workers and the next family before
        // handing a tiny population to Exact. Each private CPU chunk stays 8192.
        int window = Math.Max(CpuFilterExecution.Capacity, workers * 2048);
        var capsule = new FilterBodyDescription(preparation, Revision, profile.ProfileId)
        {
            InputIdentity = model.SnapshotFingerprint,
            PlayersCount = model.Authority.PlayersCount,
            CpuWorkers = workers,
            SmallTailCpuMatcher = plan.Matches,
            WindowCapacity = window,
            CpuChunkCapacity = CpuFilterExecution.Capacity,
            Cost = new() { PartyChild = new(AllowsHistoricalEnvelope: false),
                Quote = (_, geometry, _) => plan.QuoteCpu(workers, window, geometry) },
            PerformanceProjection = compact => CpuFilterExecution.Describe(RelicFamily.Id, Revision,
                workers, window, profile.ProfileId, compact),
            CreateExecution = (self, _) => new CpuFilterExecution(self, profile, plan.Matches)
        };
        RelicPreparation? ordinary = null;
        if (includeOrdinary) RelicFamily.TryPrepare(model, preferences, out ordinary, preferGpu, numericalVariant);
        var cpu = ordinary is null ? capsule : Compose(ordinary.Body.UsesGpu ? ordinary.Body.CpuAlternatives.Single() : ordinary.Body, capsule);
        if (preferGpu && plan.PackGpu(numericalVariant) is { } gpu)
            body = PrepareGpu(model, profile, ordinary?.Plan, plan, gpu, cpu);
        else
            body = ordinary?.Body.UsesGpu == true ? Compose(ordinary.Body, capsule) : cpu;
        return true;
    }

    private static FilterBodyDescription PrepareGpu(SearchModel model, IRuntimeProfile profile, RelicFamilyPlan? ordinary,
        ModernCapsuleRelicPlan plan, ModernCapsuleGpuPlan gpu, FilterBodyDescription cpu)
    {
        var sequence = ordinary ?? new RelicFamilyPlan(plan.Pool, [], [], [], new byte[4], new byte[4], [],
            new int[4], new byte[4], 0, false);
        gpu = gpu.WithOrdinarySequence(sequence);
        string identity = model.SnapshotFingerprint;
        bool native = gpu.NumericalVariant == GpuNumericalVariant.NativeFloat64;
        return new(cpu.Preparation, gpu.Revision(false), profile.ProfileId)
        {
            UsesGpu = true, CapsuleSource = plan,
            NumericRequirements = GpuIntegerNumerics.Requirements(gpu.NumericalVariant),
            WindowCapacity = RelicFamilyGpuExecutor.Capacity,
            PreferredRootWindowSize = RelicFamilyGpuExecutor.Capacity,
            PlayersCount = cpu.PlayersCount,
            CpuWorkers = cpu.CpuWorkers,
            InputIdentity = identity,
            CpuAlternatives = [cpu],
            SmallTailCpuMatcher = cpu.SmallTailCpuMatcher,
            Cost = new()
            {
                PartyChild = new(AllowsHistoricalEnvelope: false),
                PrivateOutputRevision = native ? RelicFamilyGpuExecutor.SmallHeaderRevision : "",
                PrivateOutputPathSuffix = native ? ".PrivateSmallHeader8" : "",
                Quote = (_, geometry, _) => RelicWorkEstimate.ModernCapsule(sequence, gpu, geometry)
            },
            PerformanceProjection = compact => new(RelicFamily.Id, gpu.Revision(compact),
                "ModernCapsule.EligibleLaneHeads", 1, "IndependentAbi1;EligibleLaneHeadWork", true),
            CreateExecution = (self, _) => new GpuFilterExecution<RelicFamilyGpuExecutor>(self,
                device => RelicFamilyGpuExecutor.Create(device, identity, sequence, gpu),
                (resource, input, token) =>
                {
                    var output = resource.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalAbi1ReadyMs, metrics.CommandMs + metrics.SubmitMs + metrics.SyncMs,
                        metrics.ReadbackMs, metrics.ReadbackBytes);
                },
                resource => resource.Dispose(), Reference(ordinary, plan), profile,
                resource => (resource.DeviceName, resource.SetupMs), 256, "ModernCapsuleGpuFault.Dispose"),
            SupportsStandaloneLargeWindow = true,
            LargeWindowRole = GpuLargeWindowRole.Dense | GpuLargeWindowRole.Compact,
            BindPrivate = native ? (device, input, output) =>
                RelicFamilyGpuExecutor.Create(device, identity, sequence, gpu, input, output).BindPrivateSerial() : null
        };
    }

    private static Func<ulong, bool> Reference(RelicFamilyPlan? ordinary, ModernCapsuleRelicPlan capsule)
    {
        if (ordinary is null) return capsule.Matches;
        if (RelicShopCpuPlan.TryCompile(ordinary) is { } shop) return root => shop.Matches(root) && capsule.Matches(root);
        var relics = RelicCpuPlan.TryCompile(ordinary) ?? throw new InvalidOperationException("R.ModernCapsuleOrdinaryMatcherMissing");
        return root => relics.Matches(root) && capsule.Matches(root);
    }

    private static FilterBodyDescription Compose(FilterBodyDescription ordinary, FilterBodyDescription capsule)
    {
        FamilySurvivalProjection Survival(IReadOnlySet<string> passed)
        {
            var bag = ordinary.ResolveSurvival(passed).SurvivalProbability;
            var head = capsule.ResolveSurvival(passed).SurvivalProbability;
            // Both stages inspect the same shuffled relic lanes.
            double? upper = bag.HasValue && head.HasValue ? Math.Min(bag.Value, head.Value) : bag ?? head;
            return upper is { } p ? FamilySurvivalProjection.Resolved(RelicFamily.Id, p, "ModernCapsule.OrdinaryAndHeadMinimumMarginalUpperEnvelope")
                : FamilySurvivalProjection.Unresolved(RelicFamily.Id, "ModernCapsule.BothBagMarginalsUnavailable");
        }
        var preparation = capsule.Preparation with
        {
            Survival = Survival(new HashSet<string>()), SurvivalResolver = Survival,
            Coverage = [..ordinary.Coverage, ..capsule.Coverage],
            Obligations = [..ordinary.Preparation.EffectiveObligations, ..capsule.Preparation.EffectiveObligations]
        };
        string revision = ordinary.PhysicalRevision + "+" + Revision;
        return new(preparation, revision, ordinary.ProfileId)
        {
            UsesGpu = ordinary.UsesGpu,
            SmallTailCpuMatcher = ordinary.SmallTailCpuMatcher is { } first && capsule.SmallTailCpuMatcher is { } second
                ? root => first(root) && second(root) : null,
            NumericRequirements = ordinary.NumericRequirements,
            WindowCapacity = ordinary.WindowCapacity,
            PreferredRootWindowSize = ordinary.PreferredRootWindowSize,
            CpuChunkCapacity = capsule.CpuChunkCapacity,
            CpuWorkers = capsule.CpuWorkers,
            PlayersCount = capsule.PlayersCount,
            InputIdentity = capsule.InputIdentity,
            CpuAlternatives = ordinary.CpuAlternatives.Select(cpu => Compose(cpu, capsule)).ToArray(),
            PhysicalBodies = [ordinary, capsule],
            Cost = new() { PartyChild = new(AllowsHistoricalEnvelope: false),
                Quote = (_, geometry, passed) => QuoteComposition(ordinary, capsule, geometry, passed) },
            PerformanceProjection = compact => new(RelicFamily.Id,
                ordinary.ResolveConditionPerformance(compact).PhysicalImplementationRevision + "+" +
                capsule.ResolveConditionPerformance(true).PhysicalImplementationRevision,
                "ModernCapsuleWithInitialRelicSequence", 1, "OrderedPublicAbi1BetweenOrdinaryRelicsAndCapsule",
                ordinary.UsesGpu),
            CreateExecution = (self, services) => new Execution(self, ordinary, capsule, services)
        };
    }

    private static FamilyPhysicalQuote? QuoteComposition(FilterBodyDescription ordinary, FilterBodyDescription capsule,
        FamilyPhysicalQuoteRequest geometry, IReadOnlySet<string> passed)
    {
        if (!FamilyPhysicalQuote.AdmittedRequest(geometry) || geometry.PrivateInput || geometry.PrivateOutput ||
            geometry.MeanInputPopulation <= 0) return null;
        double reach = ordinary.ResolveSurvival(passed).SurvivalProbability ?? 1;
        double? Time(FilterBodyDescription child, FamilyPhysicalQuoteRequest input, double pass)
        {
            if (input.MeanInputPopulation == 0) return 0;
            if (geometry.ComputationOnly)
            {
                var body = FamilyPhysicalQuote.Computation(child, input, input.CostSnapshot, passed);
                return body is null ? null : FamilyCoarsePricing.ComputationMilliseconds(body, input);
            }
            var quote = child.QuotePhysicalWork(input, passed);
            return quote is null ? null : FamilyCoarsePricing.PublicMilliseconds(quote, input, pass);
        }
        double? first = Time(ordinary, geometry, reach);
        var survivors = geometry with { CompactInput = true, MeanInputPopulation = geometry.MeanInputPopulation * reach };
        double? next = Time(capsule, survivors, capsule.ResolveSurvival(passed).SurvivalProbability ?? 1);
        if (first is null || next is null) return null;
        string transport = geometry.ComputationOnly ? ordinary.UsesGpu ? "DeviceFamilyWork" : "CpuOrderedAbi1" : "CompleteCanonicalAbi1";
        return new(RelicFamily.Id, "R.ModernCapsuleWithOrdinary", (first.Value + next.Value) * 1e6 / geometry.MeanInputPopulation,
            ordinary.WindowCapacity, null, FormattableString.Invariant($"PriceQuality=Estimate;SeparateBodies;OrdinaryOnce;CapsuleOnSurvivors={reach:G9};ComputationOnly={geometry.ComputationOnly}"),
            OutputElementBytes: 8, OutputAlreadyOrdered: true, PublicTransportClass: transport)
            { LocalCostSource = geometry.ComputationOnly ? "ComponentComposition" : "ReferenceEstimate" };
    }

    private sealed class Execution : IFilterExecution
    {
        public FilterBodyDescription Body { get; }
        private readonly IFilterExecution _ordinary, _capsule;
        public (string Device, double SetupMs) ResourceInfo => _ordinary.ResourceInfo;
        public bool ExecutionFaulted => _ordinary.ExecutionFaulted || _capsule.ExecutionFaulted;

        internal Execution(FilterBodyDescription body, FilterBodyDescription ordinary, FilterBodyDescription capsule,
            FilterRuntimeServices services)
        {
            Body = body;
            var passed = services.CoverageFor(body);
            services.BindCoverage(ordinary, passed);
            services.BindCoverage(capsule, passed);
            _ordinary = ordinary.CreateExecution!(ordinary, services);
            _capsule = capsule.CreateExecution!(capsule, services);
        }

        public async ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices services, FamilyCandidateSet input,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            try
            {
                var ordinary = await _ordinary.FilterAsync(services, input, token).ConfigureAwait(false);
                var output = ordinary.Count == 0 ? ordinary :
                    await _capsule.FilterAsync(services, ordinary, token).ConfigureAwait(false);
                services.Costs.ObserveCompleted(Body, input, output.Count, watch.Elapsed.TotalMilliseconds,
                    passedCoverage: services.CoverageFor(Body));
                return output;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // Child timings have their own identity. Invalidate this whole
                // public invocation too, without replacing the original failure.
                services.Costs.Invalidate(Body);
                throw;
            }
        }

        public async ValueTask DisposeAsync(FilterRuntimeServices services)
        {
            try { await _capsule.DisposeAsync(services).ConfigureAwait(false); }
            finally { await _ordinary.DisposeAsync(services).ConfigureAwait(false); }
        }
    }
}
