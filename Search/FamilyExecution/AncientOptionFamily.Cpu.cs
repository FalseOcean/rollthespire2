using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

internal static partial class AncientOptionFamily
{
    private static FilterBodyDescription PrepareCpu(PreparedFilter preparation, AncientOptionFamilyPlan plan,
        AncientOptionPricingInput pricing, IRuntimeProfile profile, string identity, int workers)
    {
        string revision = "A.AncientOption.Cpu.EventLocal.20261016.v3" + plan.RuleRevision + plan.CpuMenuRevision;
        bool numericalRoots = profile.ProfileId == RuntimeProfileId.Beta111;
        var costs = FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(Id, "CpuCostSnapshot", CpuCostCalibration.Capture, null);
        FamilyPhysicalQuote? Raw(FamilyPhysicalQuoteRequest geometry) => AncientOptionPhysicalPricing.QuoteCpu(pricing, plan, geometry, workers);
        var smallTail = plan.HasOnlyNumericalRows ? CreateMatcher(plan) : null;
        return new(preparation, revision, profile.ProfileId) {
            InputIdentity = identity, PlayersCount = pricing.Authority.PlayersCount,
            SmallTailCpuMatcher = smallTail,
            WindowCapacity = 65536, CpuChunkCapacity = CpuFilterExecution.Capacity, CpuWorkers = workers,
            PerformanceProjection = compact => CpuFilterExecution.Describe(Id, revision, workers, 65536, numericalRoots, false, compact),
            Cost = new() {
                PartyChild = new(WorkUnits: 1, AllowsHistoricalEnvelope: plan.CpuMenuRevision.Length == 0,
                    NumericalRevision: plan.CpuMenuRevision),
                CanonicalScope = pricing.Authority.PlayersCount == 1,
                CanonicalWorkShape = _ => FamilyCanonicalCostShape.DescribeAncient(pricing.Evaluation, plan),
                CalibrationQuote = Raw,
                Quote = (selected, geometry, _) => FamilyCanonicalMeasuredCost.TryDenseQuote(selected, geometry) ??
                    (Raw(geometry) is { } raw ? costs?.Local(raw,
                        selected.ResolveConditionPerformance(geometry.CompactInput).PhysicalImplementationRevision, workers, geometry.CompactInput) ?? raw : null)
            },
            CreateExecution = (selected, _) => new CpuFilterExecution(selected, profile, smallTail ?? CreateMatcher(plan), numericalRoots)
        };
    }
}
