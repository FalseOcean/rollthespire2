using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
namespace RolltheSpire2.Search.FamilyExecution;
internal sealed partial class NeowFamily
{
    private IEnumerable<FilterBodyDescription> DescribeCpu(PreparedFilter prepared, IRuntimeProfile profile, FilterExecutionPreferences preferences)
    {
        if(_composite is not null || _transformations is not null || _profile.ProfileId!=RuntimeProfileId.Beta111)yield break;
        bool capsuleNiche=HasCapsuleNicheContinuation;
        var pair=capsuleNiche ? null : NeowIdentityCpuPlan.TryCompile(_plan);
        var local=capsuleNiche || pair is not null ? null : _cpuLocalPlan;
        // The selected fast matcher gets the rarity check once, including when
        // the pre-gate delegates back to ordinary replay.
        var ungatedPlan = _plan.HasCapsuleRarityGate ? _plan with { HasCapsuleRarityGate = false } : _plan;
        var gate=pair is null && local is null ? NeowCpuPreGate.TryCompile(ungatedPlan) : null;
        var fourWay = _plan.OfferConditioned ? null :
            CpuFirstDrawMask.TryCompile((gate ?? NeowCpuPreGate.TryCompile(_plan))?.NecessaryDraw());
        Func<ulong,bool>? fastMatcher = capsuleNiche ? null : local is not null ? local.Matches : pair is not null ? pair.Matches :
            _cpuPositiveIdentity is not null ? _cpuPositiveIdentity.Matches : gate is not null ? gate.Matches : null;
        Func<ulong,bool> matcher = fastMatcher is null ? _cpuMatcher : NeowCapsuleRarityGate.Refine(_plan, fastMatcher);
        string revision=capsuleNiche ? CpuRevision : (local is not null ? local.Revision :
            (gate is not null ? "N.Neow.Cpu.IdentityPreGate.20261015.v3" : pair is null ? "N.Neow.Cpu.LocalReplay.20261015.v3" : pair.FixedPair ? "N.Neow.Cpu.IdentityPair.20260912.v1" : "N.Neow.Cpu.SinglePosition.v1")+
            (_cpuPositiveIdentity is null ? "" : NeowCpuPositiveIdentityPlan.Revision))+NeowIdentityOfferFacts.Revision;
        if (_plan.Authority.UsesChildShuffle) revision += ".Modern113";
        revision += _plan.CapsuleNonCombatRevision;
        revision += _plan.CapsuleRarityRevision;
        if (_plan.UnobservedRewardsDraws.Length != 0) revision += NeowUnobservedRewards.Revision;
        if (_plan.Authority.UsesChildShuffle) revision += _sparseRefinement?.PhysicalRevision ?? "";
        if (preferences.Source.OpeningPair is { } required)
        {
            matcher = required.Before(matcher);
            revision += ".RequiredPair.v1";
        }
        int workers=Math.Clamp(preferences.WorkerCount,1,32);
        if(capsuleNiche) prepared=prepared with {
            AnalyticalCost=new(FamilyId,65536,[],"SoloCapsuleNicheCpuFullWorkUnpriced"),
            Survival=FamilySurvivalProjection.Unresolved(FamilyId,"SoloCapsuleNicheJointProbabilityUnpriced"),
            ExpectedFilteringCost=new(FamilyId,0,null,null,1,[],"SoloCapsuleNicheCpuWorkAndJointProbabilityUnpriced"),
            SurvivalResolver=null,ExpectedCostResolver=null
        };
        Func<FamilyPhysicalQuoteRequest,FamilyPhysicalQuote?> raw=g=>capsuleNiche ? null : NeowWorkEstimate.Cpu(this,_workEstimate,g,workers,
            gate,tracked:pair,directLocal:local is not null,fourWay:fourWay,drawGate:local?.DrawGate,
            checksPairBeforeResults:local?.ChecksPairBeforeResults == true);
        var snapshot=FamilyAuxiliaryEvidence.Read<CpuCostSnapshot?>(nameof(NeowFamily),"CostSnapshot",CpuCostCalibration.Capture,null);
        yield return new(prepared,revision,_profile.ProfileId)
        {
            CpuWorkers=workers,WindowCapacity=65536,PreferredRootWindowSize=65536,CpuChunkCapacity=CpuFilterExecution.Capacity,InputIdentity=_inputIdentity,
            PlayersCount=_plan.Authority.PlayersCount, SmallTailCpuMatcher=matcher,
            FirstDraw = preferences.Source.Kind == SearchCandidateKind.FirstDraw && !_plan.HasCapsuleRarityGate &&
                _sparseRefinement is null && _cpuPositiveIdentity is null ? gate?.CompleteFirstDraw() : null,
            PerformanceProjection=compact=>CpuFilterExecution.Describe(FamilyId,revision,workers,65536,profile.ProfileId, compact,fourWay),
            Cost=new(){CalibrationQuote=raw,CanonicalScope=_canonicalScope,
                CanonicalWorkShape=_=>FamilyCanonicalCostShape.DescribeNeow(_plan,_gpuPlan),
                OptimizationShape=_=>fourWay is null ? "" : FormattableString.Invariant($";N.FourWayGate.v2:reach={fourWay.Reach:R}"),
                Quote=(body,g,passed)=>FamilyCanonicalMeasuredCost.TryDenseQuote(body,g) ??
                    (raw(g) is {} quote ? snapshot?.Local(quote,body.ResolveConditionPerformance(g.CompactInput).PhysicalImplementationRevision,workers,g.CompactInput) ?? quote : null)},
            CreateExecution=BindCpu(profile,matcher,fourWay,_sparseRefinement)
        };
    }
    private static Func<FilterBodyDescription,FilterRuntimeServices,IFilterExecution> BindCpu(IRuntimeProfile profile,
        Func<ulong,bool> matcher,CpuFirstDrawMask? fourWay,NeowCapsuleSparseRefinement? sparse)=>(body,services)=>
        NeowCapsuleSparseRefinementRun.WrapCpu(body,profile,matcher,fourWay,sparse);
}
