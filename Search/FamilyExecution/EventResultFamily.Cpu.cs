using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

internal static partial class EventResultFamily
{
    private static FilterBodyDescription PrepareCpu(PreparedFilter preparation, EventResultFamilyPlan plan,
        EventResultCpuPlan? compiled, FilterPricingAuthority authority, IRuntimeProfile profile, string identity, int workers,
        CrystalCardWindow? crystal, FamilyFirstDraw? firstDraw = null, double? suppliedDensity = null)
    {
        string revision = compiled is not null ? "E.EventResult.Cpu.CompiledColor.20261015.v3" :
            plan.HasLocalOpportunities ? "E.EventResult.Cpu.ConditionalOpportunities.v1" :
            plan.HasNewWhitelist ? "E.EventResult.Cpu.Whitelist.20261016.v4" :
            plan.HasMorphic ? "E.EventResult.Cpu.GroupInitialBasicsContains.20261016.v4" : "E.EventResult.Cpu.EventLocal.20261016.v4";
        revision += plan.Authority.UsesChildShuffle ? ".Modern113" : "";
        if (plan.RequiredPair is not null) revision += ".RequiredPair.v1";
        if (firstDraw is not null) revision += FamilyFirstDraw.CpuRevision;
        Func<ulong, bool> predicate = firstDraw?.CpuMatcher() ?? (!plan.NumericalSupported ? CreateMatcher(plan) :
            compiled is null ? plan.NumericalMatcher : compiled.Matches);
        bool checkEvent = plan.Conditions.Length != 0 && !suppliedDensity.HasValue;
        double earlier = checkEvent ? plan.Survival.SurvivalProbability ?? 1 : 1;
        Func<ulong, bool> matcher = predicate;
        if (crystal is not null)
        {
            revision += checkEvent ? ".ThenCrystalCardWindow.v1" : ".CrystalCardWindow.v1";
            matcher = checkEvent ? root => predicate(root) && crystal.MayMatch(root) : crystal.MayMatch;
            preparation = preparation with { Survival = FamilySurvivalProjection.Resolved(Id,
                (suppliedDensity ?? earlier) * crystal.Survival, "NecessaryMenuOffsets;OverlapUnmodeled;ExactSameBoardRequired") };
        }
        matcher = plan.WithPair(matcher);
        var costs = FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(Id, "CpuCostSnapshot", CpuCostCalibration.Capture, null);
        FamilyPhysicalQuote? Event(FamilyPhysicalQuoteRequest geometry) =>
            firstDraw?.CpuQuote(Id, workers, geometry) ?? (workers == 1 && !plan.Authority.UsesChildShuffle && !plan.HasLocalOpportunities
            ? compiled is null ? EventResultPhysicalPricing.QuoteCpu(authority, plan, geometry) :
                EventResultPhysicalPricing.QuoteCpuCompiledColor(authority, plan, compiled, geometry) : null) ??
            EventResultWorkEstimate.Cpu(plan, workers, geometry, compiled);
        FamilyPhysicalQuote? Raw(FamilyPhysicalQuoteRequest geometry)
        {
            var prior = checkEvent ? Event(geometry) : null;
            if (crystal is null || checkEvent && prior is null) return prior;
            var window = FamilyCoarsePricing.Cpu(Id, "E.CrystalCardWindow", earlier * crystal.Work,
                workers, geometry, "EstimatedMenuRankWork;OriginalBoardRequired");
            return prior is null || window is null ? window : window with
            {
                NanosecondsPerInput = prior.NanosecondsPerInput + window.NanosecondsPerInput,
                Evidence = prior.Evidence + ";" + window.Evidence
            };
        }
        return new(preparation, revision, profile.ProfileId) {
            FirstDraw = crystal is null && plan.RequiredPair is null ? firstDraw : null,
            InputIdentity = identity, PlayersCount = authority.PlayersCount,
            SmallTailCpuMatcher = plan.NumericalSupported ? matcher : null,
            WindowCapacity = 65536, CpuChunkCapacity = CpuFilterExecution.Capacity, CpuWorkers = workers,
            PerformanceProjection = compact => CpuFilterExecution.Describe(Id, revision, workers, 65536, profile.ProfileId, compact),
            Cost = new() {
                PartyChild = new(WorkUnits: 1, AllowsHistoricalEnvelope: crystal is null && !plan.Authority.UsesChildShuffle && !plan.HasLocalOpportunities),
                CanonicalScope = crystal is null && authority.PlayersCount == 1 && !plan.Authority.UsesChildShuffle && !plan.HasLocalOpportunities,
                CanonicalWorkShape = _ => FamilyCanonicalCostShape.DescribeEvent(plan, compiled?.AllowedRemovalMask),
                CalibrationQuote = Raw,
                Quote = (selected, geometry, _) => FamilyCanonicalMeasuredCost.TryDenseQuote(selected, geometry) ??
                    (Raw(geometry) is { } raw ? costs?.Local(raw,
                        selected.ResolveConditionPerformance(geometry.CompactInput).PhysicalImplementationRevision, workers, geometry.CompactInput) ?? raw : null)
            },
            CreateExecution = (selected, _) => new CpuFilterExecution(selected, profile,
                matcher)
        };
    }
}
