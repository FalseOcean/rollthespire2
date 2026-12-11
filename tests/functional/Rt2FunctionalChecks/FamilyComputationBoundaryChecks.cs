using System.Text.Json;
using System.IO.Compression;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;

internal static class FamilyComputationBoundaryChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) throw new InvalidDataException("FamilyComputationBoundary:" + message);
        }
        var old = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        string? oldCpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        PreparedSearch Request(SearchQuery query, SearchContext? actual = null,
            SearchRunOptions? options = null) => SearchPreparationCompiler.Compile(
                SearchCompiler.Compile(query, actual ?? context),
                options ?? new("000000000000", 1 << 24, 30, 16)).Plan
                ?? throw new InvalidDataException("BoundaryFixture.Compile");
        SearchQuery Read(string path) => ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(
            "tools/ProductionSearchHost/Corpus/" + path).Query;
        var snapshot = new GpuCostSnapshot([]);
        try
        {
            var syntheticGeometry = new FamilyPhysicalQuoteRequest(false, false, 2048) { ComputationOnly = true };
            var numerical = new FamilyPhysicalQuote("Fixture", "NumericalDevice", 1, 1024, null, "fixture") {
                FixedWindowMilliseconds = 100 };
            Check(FamilyCoarsePricing.ComputationMilliseconds(numerical, syntheticGeometry) == .002048,
                "GPU call-window allowance is outside numerical/device c");
            Check(FamilyCoarsePricing.HostTransferMilliseconds(numerical, syntheticGeometry, .5) ==
                FamilyCoarsePricing.HostTransferMilliseconds(numerical with { GpuCostRatio = 4 }, syntheticGeometry, .5),
                "GPU device ratio cannot scale host readback/control time");
            Check(FamilyCoarsePricing.HostTransferMilliseconds(numerical, syntheticGeometry with { PrivateOutput = true }, .5) <
                FamilyCoarsePricing.HostTransferMilliseconds(numerical, syntheticGeometry, .5),
                "private intermediate output retains control but has no public payload charge");
            Check(FamilyCoarsePricing.ComputationMilliseconds(numerical with {
                PublicTransportClass = "CompleteCanonicalAbi1" }, syntheticGeometry) is null,
                "complete GPU wall time has no fabricated numerical decomposition");
            var coupledAnchor = GpuReferenceCostAtlas.Measurements.Single(m => m.Key.StartsWith("DirectCapsule|", StringComparison.Ordinal));
            var mixedCalibration = new GpuCostSnapshot([new("fixture", "GPU", coupledAnchor.Key,
                coupledAnchor.PeakThroughput / 2, 1000, 1000000, DateTimeOffset.UtcNow)]);
            Check(mixedCalibration.ConditionCount == 0 && mixedCalibration.GlobalRatio == 1,
                "whole coupled-call evidence cannot calibrate numerical device rates");
            // Real immutable complete-call evidence remains usable at its own
            // public boundary. Only its use as computation is excluded.
            using var stream = typeof(FamilyCanonicalMeasuredCost).Assembly.GetManifestResourceStream(
                FamilyCanonicalMeasuredCost.CompressedResourceName)
                ?? throw new InvalidDataException("FamilyComputationBoundary.EmbeddedAssetMissing");
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var asset = JsonSerializer.Deserialize<FamilyCanonicalCostReference>(gzip)
                ?? throw new InvalidDataException("FamilyComputationBoundary.EmbeddedAssetNull");
            var curves = asset.CompleteCallCurves!.Value.Deserialize<FamilyCompleteCallCurve[]>()!;
            var curve = curves.Single(c => c.Key.ExecutionClass == "GPU" && !c.Key.CompactInput &&
                c.TrainingCases.Contains("r43t-c-six-terminal"));
            Environment.SetEnvironmentVariable("PROCESSOR_IDENTIFIER", curve.Key.CpuIdentity);
            SearchPerformanceProfileFoundation.ObserveGpuIdentity(curve.Key.GpuIdentity, curve.Key.RenderingBackend);
            var card = context.Authority.EffectAuthority!.CharacterRewardPool!
                .First(c => c.IsUnlockedInCapturedPool && c.Rarity == RolltheSpire2.Core.Effects.Snapshots.EffectCardRarity.Common).CardKey;
            var measuredRequest = Request(SearchQuery.Empty with { CombatCardRewards = new(6,
                CombatRewardSequenceOrderMode.Ordered, [null, null, null, null, null, card]) },
                options: new("000000000000", 1 << 24, 30, curve.Key.ConfiguredWorkers));
            var measuredFamily = FamilyExecutionCoordinator.CreateRegisteredFamilies(measuredRequest, gpuAvailable: true, gpuFloat64Available: true)
                .Single(body => body.FamilyId == "C.CombatReward");
            var publicGeometry = new FamilyPhysicalQuoteRequest(false, false, 1 << 24);
            var publicQuote = measuredFamily.QuotePhysicalWork(publicGeometry);
            var original = curve.Points.Single(p => p.N == 1 << 24);
            var historical = new FamilyCanonicalCostSnapshot(asset.Rows, asset.CompleteCallCurves)
                .Quote(curve.Key with { RootWindow = 1 << 24 }, publicGeometry);
            // With exact neutral reward inputs, the GPU compares the cards and Exact
            // checks that the menu offers a qualifying opening for each survivor.
            const string historicalPhysical = "C.CombatReward.Gpu.NeutralHotLoop.Dense.CanonicalAbi1Ready.20260907.v1";
            string currentPhysical = "C.CombatReward.Gpu.NeutralHotLoop" +
                ".DenseCarry8.20261030.v1.Dense.CanonicalAbi1Ready.20260907.v1" +
                NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision;
            Check(measuredRequest.Model.CombatRewardRoutePolicy.IsUnpinned && !new CombatRewardReplay(measuredRequest.Model).UsesNeutralWitness,
                "an unpinned solo card search prices the unchanged reward computation; Exact checks the opening");
            Console.WriteLine($"FamilyComputationBoundary historical={curve.Key.PhysicalRevision};actual={measuredFamily.ConditionPerformance.PhysicalImplementationRevision};" +
                $"historicalCanonical={FamilyCanonicalMeasuredCost.IsCanonicalQuote(historical)};currentCanonical={FamilyCanonicalMeasuredCost.IsCanonicalQuote(publicQuote)};currentShape={publicQuote?.Shape}");
            Check(FamilyCanonicalMeasuredCost.IsCanonicalQuote(historical) &&
                Math.Abs(historical!.NanosecondsPerInput * (1 << 24) / 1e6 - original.CallMilliseconds) < 1e-9 &&
                !FamilyCanonicalMeasuredCost.IsCanonicalQuote(publicQuote) && FamilyCoarsePricing.IsEstimate(publicQuote) &&
                curve.Key.PhysicalRevision == historicalPhysical &&
                measuredFamily.ConditionPerformance.PhysicalImplementationRevision == currentPhysical,
                "original complete-call knot retains its old identity while the rotated body uses an explicit estimate");
            var bodyGeometry = publicGeometry with { ComputationOnly = true };
            Check(FamilyCanonicalMeasuredCost.TryQuote(measuredFamily, bodyGeometry, 1 << 24) is null,
                "GPU complete-call measurement cannot answer a computation request");
            var body = measuredFamily.QuotePhysicalWork(bodyGeometry);
            Check(body is { NanosecondsPerInput: > 0 } && !FamilyCanonicalMeasuredCost.IsCanonicalQuote(body) &&
                body.PublicTransportClass != "CompleteCanonicalAbi1",
                "real family retains its numerical/device estimate after complete-call exclusion");
            var ranked = GpuCostSnapshot.ComputationReference(snapshot, measuredFamily, measuredFamily.ConditionPerformance, false);
            Check(body is not null && Math.Abs(1e9 / ranked.CurrentQueryReference - body.NanosecondsPerInput) < 1e-9,
                "actual ranking reference contains computation without public submit/readback/sort");
            var preview = WorkbenchProbabilityPreview.Compute(measuredRequest.Model.CompiledSearch, 1,
                measuredRequest.WorkerCount, cpuOnly: false);
            var previewFamily = FamilyExecutionCoordinator.CreateRegisteredFamilies(measuredRequest).Single(f => f.FamilyId == measuredFamily.FamilyId);
            var previewBody = previewFamily.QuotePhysicalWork(new(false, false, 1 << 20) { ComputationOnly = true });
            Check(preview.Issues.Count == 0 && previewBody is not null &&
                preview.Costs[measuredFamily.FamilyId].Gpu == previewBody.NanosecondsPerInput,
                "actual preview family check rate uses computation rather than the public complete-call curve");

            var cases = new (string Family, SearchQuery Query)[] {
                ("N.Neow", Read("n-cost-v1/Leafy.json")),
                ("R.Relic", Read("pricing-hole-v1/R-seven-tracked.json")),
                ("R.Relic", Read("v1/cases/NR-small-capsule.json")),
                ("S.MerchantShopColorless", Read("pricing-hole-v1/S-mixed.json")),
                ("C.CombatReward", Read("pricing-hole-v1/C-two-targets.json")),
                ("E.EventResult", Read("pricing-hole-v1/E-three-operators.json")),
                ("A.AncientOption", Read("pricing-hole-v1/A-two-generators.json")),
                ("W.World", Read("pricing-hole-v1/W-event-mix.json")),
                ("T.TransformationAggregate", SearchQuery.Empty with {
                    OpeningRoute = new(BaseGameModelKeys.Relics.LeafyPoultice),
                    TransformationAggregate = new(TransformationOpening.LeafyPoultice, TransformationPickupOrder.Any,
                        false, false, false, TransformationAggregatePredicate.RareCountAtLeast, 1, []) })
            };
            foreach (var item in cases)
            {
                var family = FamilyExecutionCoordinator.CreateRegisteredFamilies(Request(item.Query))
                    .Single(f => f.FamilyId == item.Family);
                foreach (bool compact in new[] { false, true })
                {
                    var geometry = new FamilyPhysicalQuoteRequest(compact, false, 1 << 24) { ComputationOnly = true };
                    var quote = family.QuotePhysicalWork(geometry);
                    Check(quote is { NanosecondsPerInput: > 0 } && quote.PublicTransportClass != "CompleteCanonicalAbi1" &&
                        !FamilyCanonicalMeasuredCost.IsCanonicalQuote(quote),
                        item.Family + " ordinary GPU computation retains numerical/device work " + compact);
                    var performance = GpuCostSnapshot.ComputationReference(snapshot, family, family.ResolveConditionPerformance(compact), compact);
                    Check(quote is not null && Math.Abs(1e9 / performance.CurrentQueryReference - quote.NanosecondsPerInput) < 1e-9,
                        item.Family + " ranking excludes host output envelope " + compact);
                    var privateQuote = family.QuotePhysicalWork(geometry with { PrivateOutput = true });
                    Check(privateQuote is { NanosecondsPerInput: > 0 } &&
                        privateQuote.PublicTransportClass != "CompleteCanonicalAbi1",
                        item.Family + " device-output computation does not borrow public complete-call price " + compact);
                }
                var cpu = family.CpuAlternatives.FirstOrDefault(alternative =>
                    alternative.CpuWorkers == Math.Clamp(family.CpuWorkers, 1, 32));
                if (cpu is not null)
                {
                    var full = cpu.QuotePhysicalWork(publicGeometry, new HashSet<string>());
                    var computation = cpu.QuotePhysicalWork(bodyGeometry, new HashSet<string>());
                    Check(full is not null && computation is not null &&
                        full.NanosecondsPerInput == computation.NanosecondsPerInput &&
                        computation.PublicTransportClass == "CpuOrderedAbi1",
                        item.Family + " CPU owns its canonical output work in both ranking and public quote");
                }
            }

            // Freeze the Owner's exact business condition. Optional captured
            // input repeats the real 09:37:09 query/authority; the portable
            // version uses the same premises and existing corpus authority.
            string? inputs = Environment.GetEnvironmentVariable("RT2_BOUNDARY_REGRESSION_INPUT_DIR");
            var realContext = inputs is null ? context : ProductionSearchReplay.Read<ProductionSearchReplayContext>(
                Path.Combine(inputs, "context.json")).Context;
            var realQuery = inputs is null ? LeafyNineQuery(context) : ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(
                Path.Combine(inputs, "workload-0b5fee80.json")).Query;
            Check(realQuery.OpeningRoute?.RouteRelicKey == BaseGameModelKeys.Relics.LeafyPoultice &&
                realQuery.TransformationAggregate is { OpportunityCount: 9, MinimumRareCount: 9,
                    Predicate: TransformationAggregatePredicate.RareCountAtLeast } && realQuery.EventSequenceConstraints.Count == 5,
                "regression retains Leafy identity, nine Rare opportunities, and all five W requirements");
            var realRequest = Request(realQuery, realContext);
            string[] required = ["N.Neow", "T.TransformationAggregate",
                ..(realRequest.Model.VariantOpening is { HasVariantRestrictions: true } ? new[] { VariantOpeningFamily.Id } : []), "W.World"];
            var automatic = FamilyExecutionCoordinator.Plan(realRequest, true);
            Check(automatic.ExecutionOrderUnits.SelectMany(f => f.Coverage).Order().SequenceEqual(
                required.Order()), "real automatic plan preserves N/T/W and the prepared necessary V gate");
            Console.WriteLine("FamilyComputationBoundary Leafy9 automatic=" +
                string.Join('>', automatic.ExecutionOrderUnits.Select(f => f.FamilyId)) + ";context=" +
                (inputs is null ? "CorpusV1AuthoredPremises" : "LoggedEventScenarioAuthority"));
            var independent = FamilyExecutionCoordinator.CreateRegisteredFamilies(realRequest);
            var natural = FamilyPlanner.PlanSimple(independent);
            foreach (var stage in natural.Stages)
            {
                Check(stage.PerInputTimeMs is > 0 && !stage.Performance.Evidence.Contains("TrainingRowsSha256=", StringComparison.Ordinal),
                    "real natural stage consumes honest computation evidence " + stage.Family.FamilyId);
                Console.WriteLine("FamilyComputationBoundary quote=" + stage.Family.FamilyId + ";ns=" +
                    stage.PerInputTimeMs * 1e6 + ";evidence=" + stage.Performance.Evidence);
            }
            var manualRequest = Request(realQuery, realContext, new("000000000000", 1 << 24, 30, 16) {
                ManualFamilyOrder = ["N.Neow", "T.TransformationAggregate", "W.World"] });
            var manual = FamilyExecutionCoordinator.Plan(manualRequest, true);
            Check(manual.ExecutionOrderUnits.Select(f => f.FamilyId).SequenceEqual(required),
                "manual NTW remains executable with V inheriting its former W duty position");
            Check(GreedyUnitOrder.Select(new[] { "missing", "priced" }, x => x == "priced" ? .1 : null,
                _ => .1, _ => null) == "missing", "missing price retains its obligation instead of becoming infinite cost");
            string First(double? worldCost, double transformCost) => GreedyUnitOrder.Select(
                new[] { "opening", "world", "transform" },
                family => family switch { "opening" => 1d, "world" => worldCost, _ => transformCost },
                family => family switch { "opening" => .5d, "world" => null, _ => 0d }, _ => null);
            Check(First(5, 1.5) == "transform", "a cheaper known rejection can cross a priced world stage with unknown survival");
            Check(First(1.5, 1.5) == "opening" && First(1, 1.5) == "opening" && First(null, 1.5) == "opening",
                "equal, overlapping or missing prices keep the unresolved registration boundary");
            Check(GreedyUnitOrder.Select(new[] { "world", "unknown", "transform" },
                family => family switch { "world" => 5d, "unknown" => null, _ => .2d },
                family => family == "transform" ? 0d : null, _ => null) == "world",
                "a known candidate must beat every intervening unresolved lower bound");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROCESSOR_IDENTIFIER", oldCpu);
            SearchPerformanceProfileFoundation.ObserveGpuIdentity(old.GpuIdentity, old.RenderingBackend);
        }
        Console.WriteLine($"FamilyComputationBoundary: {checks} checks passed.");
        return checks;
    }

    private static SearchQuery LeafyNineQuery(SearchContext context)
    {
        using var source = JsonDocument.Parse(File.ReadAllText("docs/source_audits/AUTHORED_MORPHIC_20260913.evidence.json"));
        var targets = source.RootElement.GetProperty("Evidence")[0].GetProperty("Targets")
            .Deserialize<MorphicGroveTarget[]>(ProductionSearchReplay.JsonOptions)!
            .Select((target, i) => target with { InstanceId = "basic:" + i }).ToArray();
        var scenario = new MorphicGroveScenario(context.Authority,
            new("Authored initial-Basic event entry; occurrence independently required by W", true, false, null), targets);
        EventSequenceSearchCondition Event(int act, string id) => new(act, null, SearchSequenceRangeMode.FirstN, 3,
            new([new ModelKey("EVENT", id)], [], []));
        return SearchQuery.Empty with {
            OpeningRoute = new(BaseGameModelKeys.Relics.LeafyPoultice),
            TransformationAggregate = new(TransformationOpening.LeafyPoultice, TransformationPickupOrder.Any,
                true, true, true, TransformationAggregatePredicate.RareCountAtLeast, 9, []) {
                EventScenario = scenario, Symbiote = true, TrialNondescript = true },
            EventSequenceConstraints = [Event(1, "AROMA_OF_CHAOS"), Event(1, "MORPHIC_GROVE"),
                Event(1, "WHISPERING_HOLLOW"), Event(3, "SYMBIOTE"), Event(3, "TRIAL")]
        };
    }
}
