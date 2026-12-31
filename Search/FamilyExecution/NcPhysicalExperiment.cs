using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class NcPhysicalExperiment
{
    internal static string Mode => Environment.GetEnvironmentVariable("RT2_NC_EXPERIMENT") ?? "";
    internal static bool TrySelect(PreparedSearch request,IReadOnlyList<FilterBodyDescription> registered,
        FamilyExecutionPlan ordinary,out FamilyExecutionPlan? selected, string? explicitMode = null)
    {
        selected=null;string mode=explicitMode ?? Mode;if(mode.Length==0)return false;
        if(EwPhysicalExperiment.Mode.Length!=0)throw new InvalidOperationException("Y5.ConflictingExperiments");
        if(mode is not ("ordinary" or "private-ordinal" or "verify-ordinal" or "ordinary-nc" or "ordinary-cn" or "private-nc" or "verify-nc"))throw new InvalidOperationException("Y5.UnknownMode");
        var model = request.Model;
        var preferences = FilterExecutionPreferences.From(request);
        NeowReplayPlan? neowReplay = null;
        if (registered.Count != 2 || !registered.Any(f => f.FamilyId == "C.CombatReward" && f.UsesGpu) ||
            !registered.Any(f => f.FamilyId == "N.Neow" && f.UsesGpu) ||
            !CombatRewardFamily.TryPrepare(model, preferences, out var combat) || combat!.GpuPlan is not { } c ||
            !NeowFamilyGpuPlan.TryCreate(neowReplay = NeowReplayPlan.Compile(model, false).ForCandidates(preferences.Source), out var n, out _) || n is null)
            throw new InvalidOperationException("Y5.RequiresGpuNCOnly");
        // Every trial names its execution order directly. The original Y5
        // aliases retain C>N independently of the ordinary Search planner.
        if(mode is "ordinary" or "ordinary-nc" or "ordinary-cn")
        {
            var first=mode=="ordinary-nc"?"N.Neow":"C.CombatReward";
            var ordered=registered.OrderBy(f=>f.FamilyId==first?0:1).ToArray();
            var stages=ordered.Select((f,i)=>
            {
                var condition=f.ResolveConditionPerformance(i!=0);
                return new FamilyExecutionPlanStage(f,f.Coverage,i!=0,i==0?1:double.NaN,null,null,null,condition,
                    GpuCostCalibration.ResolveReference(condition),null,null,null,null,i);
            }).ToArray();
            selected=new((mode=="ordinary"?"Y5.":"RareNC.")+mode,"RareNC.ExplicitUnpriced.20260908",FamilyPlannerRankingAuthority.UnpricedPhysicalTrial,
                stages,null,["ExplicitOwnerExperiment"],["ExperimentalQuoteUnavailable"]);
        }
        else
        {
            var f=NcPrivateInvocation.Prepare(model,c,n,mode,
                neowReplay!.FilterRemainders.Concat(combat.Body.Preparation.QualifiedRemainders).ToArray());
            var condition=f.ConditionPerformance;
            var stage=new FamilyExecutionPlanStage(f,f.Coverage,false,1,null,null,null,condition,
                GpuCostCalibration.ResolveReference(condition),null,null,null,null,0);
            selected=new("Y5."+mode,"Y5.ExplicitUnpriced.20260908",FamilyPlannerRankingAuthority.UnpricedPhysicalTrial,
                [stage],null,["ExplicitOwnerExperiment"],["ExperimentalQuoteUnavailable"]);
        }
        Bootstrap.RuntimeLog.TryBackgroundInfo($"ncExperimentSelected=true;mode={mode};ordinaryPlan={ordinary.PlanId};actual={(mode.EndsWith("-nc",StringComparison.Ordinal)?"N.Neow>C.CombatReward":"C.CombatReward>N.Neow")};pricingChanged=false");
        return true;
    }
}
