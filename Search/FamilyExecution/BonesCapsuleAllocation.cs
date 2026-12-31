using System.Diagnostics;
using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// Owner-accepted bounded K+Large default; explicit A/B controls retain precedence.
// No new logical Family or automatic multi-stage pricing.
internal static class BonesCapsuleAllocation
{
    internal const string LocalRevision = "N.Neow.Composite.RCapsule.BonesK.LocalSameRoute.DensePreBones.CanonicalAbi1Ready.20260909.v1" + NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision;
    internal static bool TryCreateDefaultUnit(SearchModel request, FilterExecutionPreferences preferences,
        IReadOnlyList<FilterBodyDescription> registered, out FilterBodyDescription? unit, NeowReplayPlan? replay = null)
    {
        unit = null;
        string control = System.Environment.GetEnvironmentVariable("RT2_BONES_CAPSULE_BOUNDARY") ?? "";
        if (control is not ("" or "default") ||
            !registered.Any(f => f.FamilyId == "N.Neow" && f.UsesGpu && f.Coverage.Count == 1) ||
            registered.SingleOrDefault(f => f.FamilyId == "R.Relic") is not { } relic ||
            relic.Preparation.Issues.Any(issue => issue.Stage == "GpuPreparation")) return false;
        // Ordinary Rfull deliberately cannot model the K-first continuation.
        // The coupled body below supplies those two same-route arrivals itself;
        // standalone R being CPU-only is therefore not an availability failure.
        return TryCreate(request, registered, "local", true, out unit,
            replay ?? NeowReplayPlan.Compile(request, false).ForCandidates(preferences.Source));
    }

    internal static bool TrySelect(PreparedSearch request,
        IReadOnlyList<FilterBodyDescription> registered, out FamilyExecutionPlan? selected)
    {
        selected = null;
        string mode = System.Environment.GetEnvironmentVariable("RT2_BONES_CAPSULE_BOUNDARY") ?? "";
        if (mode is "" or "ordinary" or "default") return false;
        if (!TryCreate(request.Model, registered, mode, false, out var unit,
            NeowReplayPlan.Compile(request.Model, false).ForCandidates(request.CandidateSource))) return false;
        selected = FamilyPlanner.InOrder([unit!, ..registered.Where(f => f.FamilyId is not ("N.Neow" or "R.Relic"))])
            with { SelectionPolicyId = "BonesCapsuleBoundary.Explicit.20260909.v1",
                RankingAuthority = FamilyPlannerRankingAuthority.UnpricedPhysicalTrial,
                DecisionEvidence = ["ExplicitBoundaryExperiment"] };
        return true;
    }

    private static bool TryCreate(SearchModel request,
        IReadOnlyList<FilterBodyDescription> registered, string mode, bool defaultSelection, out FilterBodyDescription? unit, NeowReplayPlan n)
    {
        unit = null;
        if (mode is not ("private" or "verify" or "mask" or "local" or "recompute" or "verify-mask" or "verify-local" or "verify-recompute"))
            throw new InvalidOperationException("BonesBoundary.UnknownMode");
        var effects = request.Evaluation.StructuredNeowEffects.Where(c => !c.IsEmpty).ToArray();
        var capsule = effects.FirstOrDefault(c => c.SourceRelicKey == BaseGameModelKeys.Relics.LargeCapsule);
        var leafy = effects.FirstOrDefault(c => c.SourceRelicKey == BaseGameModelKeys.Relics.LeafyPoultice);
        var kaleidoscope = effects.FirstOrDefault(c => c.SourceRelicKey == BaseGameModelKeys.Relics.Kaleidoscope);
        bool isK = kaleidoscope is not null && leafy is null;
        int hiddenMode = isK ? BonesHiddenUpgradeContinuation.CaptureMode() : 0;
        var pair = request.Evaluation.RequiredBonesAcquisitionOrder.Count == 2
            ? request.Evaluation.RequiredBonesAcquisitionOrder : request.Evaluation.RequiredBonesCombination;
        var companion = isK ? BaseGameModelKeys.Relics.Kaleidoscope : BaseGameModelKeys.Relics.LeafyPoultice;
        bool applicable = (!defaultSelection || isK) && (mode is "private" or "verify" || isK) && n.Bones && n.DirectNestedVanilla111 && !n.HasFinalCurseFastProjection && n.ExactOnly.Length == 0 &&
            request.Authority.CanUseCurrentModel && request.Authority.PlayersCount == 1 && request.Authority.NoRunModifiers == true &&
            request.Authority.AllCharacterCardPoolsUnlocked == true &&
            (request.Evaluation.RequiredBonesAcquisitionOrder.Count == 0 || hiddenMode != 0 && request.Evaluation.RequiredBonesAcquisitionOrder.Count == 2) &&
            pair.Count == 2 && pair.ToHashSet().SetEquals([BaseGameModelKeys.Relics.LargeCapsule, companion]) &&
            effects.Length == 2 && n.StructuredConditions.Length == 1 && capsule is not null && (leafy is not null || kaleidoscope is not null) &&
            NeowReplayPlan.IsCapsule(capsule) && capsule.Kind == NeowStructuredConditionKind.ExactUnorderedPair &&
            capsule.OutputKeys.Count >= (isK ? 1 : 2) && capsule.OutputKeys.Count <= 2 && capsule.OutputKeys.Distinct().Count() == capsule.OutputKeys.Count && !capsule.AllowDuplicateOutputs &&
            (isK || !capsule.OutputKeys.Any(k => k.Serialized is "RELIC:WHETSTONE" or "RELIC:WAR_PAINT")) &&
            ((!isK && leafy!.Kind == NeowStructuredConditionKind.ExactUnorderedPair && leafy.OutputKeys.Count is 1 or 2) ||
             (isK && kaleidoscope!.Kind == NeowStructuredConditionKind.IndependentOfferGroupTargets && kaleidoscope.OutputKeys.Count is 1 or 2)) &&
            !request.Evaluation.RelicSequenceConditions.Any(c => !c.IsEmpty) && !request.Evaluation.RelicShopSequenceConditions.Any(c => !c.IsEmpty) &&
            request.Evaluation.CapsuleContainedRelics.IsEmpty && !request.Evaluation.RequireWhetstone && !request.Evaluation.RequireWarPaint &&
            registered.Any(f => f.FamilyId == "N.Neow") && registered.Any(f => f.FamilyId == "R.Relic");
        if (!applicable || !NeowFamilyGpuPlan.TryCreate(n, out var np, out _) || np is null ||
            !CreateR(request, isK, hiddenMode != 0, out var rp) || rp is null)
        {
            if (!defaultSelection) Bootstrap.RuntimeLog.TryBackgroundInfo("bonesCapsuleBoundaryRequested=true;applicable=false;normalAllocationRetained=true");
            return false;
        }
        // Existing same-route body is indivisible and Dense-only. Its accepted
        // stable local default needs no complete-plan or suffix price.
        unit = BonesCapsuleBoundaryInvocation.Prepare(request, np, rp, mode, defaultSelection, hiddenMode);
        Bootstrap.RuntimeLog.TryBackgroundInfo($"bonesCapsuleBoundarySelected=true;mode={mode};coverage=N.Neow,R.Relic;order=N>R;intermediate={((mode.EndsWith("mask",StringComparison.Ordinal)) ? "PrivatePackedOrdinalRouteMask" : mode.EndsWith("local",StringComparison.Ordinal) ? "LocalCheckpoint" : "PrivateOrdinal")};localUnitSelection=true;defaultSelection={defaultSelection};physicalRevision={(mode=="local" ? LocalRevision : "ExplicitControl")};pricingDeferred=true");
        return true;
    }
    private static bool CreateR(SearchModel request, bool isK, bool allowPinned, out RelicFullGpuPlan? plan)
    {
        var route = NeowReplayPlan.Compile(request, true);
        return isK ? RelicFullGpuPlan.TryCreateBonesKBoundary(request, route, out plan, out _, allowPinned)
            : RelicFullGpuPlan.TryCreate(request, route, out plan, out _);
    }

}

internal sealed record BonesCapsuleNumericalInputs(string Identity, NeowFamilyGpuPlan N, RelicFullGpuPlan R,
    CapsuleRelicReplay Cpu, NeowReplayPlan? NReplay, CapsuleRelicReplay? EarlyCpu, CapsuleRelicReplay? LateCpu,
    BonesHiddenUpgradeContinuation? HiddenUpgrades);

internal static class BonesCapsuleBoundaryInvocation
{
    internal static FilterBodyDescription Prepare(SearchModel model, NeowFamilyGpuPlan np, RelicFullGpuPlan rp,
        string mode, bool defaultSelection = false, int hiddenMode = 0)
    {
        const string id = "N.Neow";
        bool verify = mode.StartsWith("verify", StringComparison.Ordinal);
        if (hiddenMode != 0 && mode is not ("local" or "verify-local" or "recompute" or "verify-recompute"))
            throw new InvalidOperationException("BonesK.HiddenUpgradeExperimentRequiresLocalOrRecompute");
        var hidden = hiddenMode == 0 ? null : BonesHiddenUpgradeContinuation.Compile(model, rp, hiddenMode);
        if (hidden is not null) rp = rp with { CapsuleMetadata = hidden.AppendTo(rp.CapsuleMetadata) };
        var route = NeowReplayPlan.Compile(model, true);
        var numeric = new BonesCapsuleNumericalInputs(model.SnapshotFingerprint, np, rp, new(model, route),
            verify && rp.UsesBonesKBoundary ? NeowReplayPlan.Compile(model, false) : null,
            verify && rp.UsesBonesKBoundary ? new(model, route with { First = Beta110FastRelicCatalog.LargeCapsule, Second = Beta110FastRelicCatalog.Kaleidoscope }) : null,
            verify && rp.UsesBonesKBoundary ? new(model, route with { First = Beta110FastRelicCatalog.Kaleidoscope, Second = Beta110FastRelicCatalog.LargeCapsule }) : null, hidden);
        string revision = mode == "local" ? BonesCapsuleAllocation.LocalRevision :
            "N.Neow.Composite.RCapsule.Bones" + (rp.UsesBonesKBoundary ? "K" : "Leafy") + $".{mode}.CanonicalAbi1Ready.20260909.v2" + NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision;
        if (hidden is not null)
        {
            revision += BonesHiddenUpgradeContinuation.Revision + "." + hidden.ModeName;
            if(hidden.KnownFull) revision += BonesHiddenUpgradeContinuation.KnownFullGpuRevision;
            Bootstrap.RuntimeLog.TryBackgroundInfo($"bonesHiddenUpgradeArrival=true;mode={hidden.ModeName};ready={hidden.Ready};attackDraws={hidden.AttackDraws};skillDraws={hidden.SkillDraws};unknownSlots={hidden.UnknownSlots};explicitMask={hidden.ExplicitMask}");
        }
        if(np.CapsuleNicheMetaOffset>=0) revision += NeowCapsuleNicheContinuation.Revision;
        var preparation = new PreparedFilter(id) {
            Coverage = [id, "R.Relic"], AnalyticalCost = new(id, PrivateOrdinalBuffer.Capacity, [], "BonesKLocalAllocation.Unpriced"),
            Survival = FamilySurvivalProjection.Unresolved(id, "BoundedSameRouteProjectionUnpriced")
        };
        return new(preparation, revision, model.ProfileId) {
            UsesGpu = true, InputModes = FilterInputModes.Dense, InputIdentity = model.SnapshotFingerprint,
            PlayersCount = model.Authority.PlayersCount, WindowCapacity = PrivateOrdinalBuffer.Capacity,
            NumericRequirements = GpuNumericRequirements.Int64 | GpuNumericRequirements.Float64,
            RequiresBonesCapsuleDiagnostics = verify,
            Cost = new() { MinimumComparableInput = _ => int.MaxValue },
            PerformanceProjection = _ => new(id, revision, "Neutral", 1,
                defaultSelection ? "OwnerAcceptedBoundedDefault_Unpriced" : "Explicit", true),
            CreateExecution = (body, services) => new GpuExperimentExecution<BonesCapsuleBoundaryGpu>(body,
                device => new(device, numeric, mode, verify ? services.BonesCapsuleDiagnostics ??
                    throw new InvalidOperationException("BonesBoundary.VerifyServiceMissing") : null),
                (resource, input, token) => { var output = resource.Execute(input, token, out var ms); return new(output, ms); },
                resource => resource.Dispose(), resource => (resource.Device, resource.SetupMs), verify)
        };
    }
}

internal sealed class BonesCapsuleBoundaryGpu : IDisposable
{
    private readonly RenderingDevice _rd;
    private readonly BonesCapsuleDiagnosticVerification? _diagnostics;
    private readonly string _mode;
    private readonly PrivateOrdinalBuffer? _ordinals;
    private readonly NeowFamilyGpuExecutor _n;
    private readonly RelicFamilyGpuExecutor? _r;
    private readonly NeowFamilyGpuExecutor? _recompute, _referenceN;
    private readonly RelicFamilyGpuExecutor? _referenceR;
    private readonly CapsuleRelicReplay _cpu;
    private readonly NeowReplayPlan? _nReplay;
    private readonly CapsuleRelicReplay? _earlyCpu, _lateCpu;
    private readonly BonesHiddenUpgradeContinuation? _hiddenUpgrades;
    private readonly uint[] _capsuleMetadata;
    private bool _disposed, _checked;
    private long _batches, _inputs, _middle, _outputs, _zero, _pairs;
    private long _aOnly, _bOnly, _both, _evalA, _evalB, _heavyA, _heavyB, _removed;
    private long _validA, _validB, _validBoth, _sameFailure, _unsafe;
    private double _nDispatch, _nReadback, _nCanonical, _rDispatch, _rReadback, _rCanonical, _canonical;
    private readonly double _setupBaseMs;
    private double NeowSetupMs => _n.SetupMs + (_recompute?.SetupMs ?? 0) + (_referenceN?.SetupMs ?? 0);
    internal double SetupMs => _setupBaseMs + NeowSetupMs;
    internal string Device => _n.Device;
    internal BonesCapsuleBoundaryGpu(RenderingDevice rd, BonesCapsuleNumericalInputs inputs, string mode, BonesCapsuleDiagnosticVerification? diagnostics = null)
    {
        _rd=rd; _diagnostics=diagnostics;
        var np=inputs.N; var rp=inputs.R;
        bool verify=mode.StartsWith("verify",StringComparison.Ordinal);
        _mode=mode.Replace("verify-", "", StringComparison.Ordinal); if (_mode=="verify") _mode="private";
        var timer=Stopwatch.StartNew();
        _cpu=inputs.Cpu;
        _hiddenUpgrades=inputs.HiddenUpgrades; _capsuleMetadata=rp.CapsuleMetadata;
        try {
            if(_mode!="local") _ordinals=new(rd);
            // The repaired recompute donor retains every identity pair. It must
            // not run the incomplete legacy N predicate before the receiver.
            var firstN=np;
            if(_hiddenUpgrades is not null && _mode=="recompute") {
                uint[] firstMeta=(uint[])np.Meta.Clone(); firstMeta[83]=firstMeta[84]=0;
                firstN=np with { Meta=firstMeta };
            }
            _n = _mode=="local" ? new(rd,np,1,bonesKMode:2,bonesKMetadata:rp.CapsuleMetadata,bonesHiddenUpgrades:_hiddenUpgrades)
                : new(rd,firstN,1,privateOutput:_ordinals,bonesKMode:_mode=="mask" ? 1 : 0);
            if(_mode=="recompute") {
                uint[] meta=(uint[])np.Meta.Clone(); meta[66]=0; // Compact receiver has no Dense stages.
                _recompute=new(rd,np with { Meta=meta },2,privateInput:_ordinals,bonesKMode:2,bonesKMetadata:rp.CapsuleMetadata,bonesHiddenUpgrades:_hiddenUpgrades);
            } else if(_mode!="local") _r=RelicFamilyGpuExecutor.Create(rd,inputs.Identity,rp,_ordinals,_mode=="mask");
            if(verify) {
                _referenceN=new(rd,np,3); _referenceR=RelicFamilyGpuExecutor.Create(rd,inputs.Identity,rp);
                if(rp.UsesBonesKBoundary) {
                    _nReplay=inputs.NReplay; _earlyCpu=inputs.EarlyCpu; _lateCpu=inputs.LateCpu;
                }
            }
            _setupBaseMs=timer.Elapsed.TotalMilliseconds-NeowSetupMs;
        } catch (Exception failure)
        {
            FamilyGpuComputeUtility.CleanupAfterFailure(failure, () => PrivateOrdinalBuffer.DisposeAll(_referenceR,_referenceN,_recompute,_r,_n,_ordinals), "BonesCapsule");
            throw;
        }
    }
    internal FamilyCandidateSet Execute(FamilyCandidateSet input, CancellationToken token, out double ms)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        if(!input.IsDense) throw new InvalidOperationException("BonesBoundary.DenseRequired");
        double setupBefore=NeowSetupMs;
        var timer=Stopwatch.StartNew();
        FamilyCandidateSet output;
        NeowFamilyGpuMetrics nm;
        int middle;
        double rDispatch=0,rReadback=0,rCanonical=0;
        uint[]? counts=null;
        if(_mode=="local") {
            output=_n.Execute(input,token,out nm); counts=_n.BonesKCounts;
            middle=checked((int)(counts[0]+counts[1]+counts[2]));
        } else {
            middle=_n.ExecutePrivateOutput(input,token,out nm);
            _ordinals!.CheckPopulation(input.Batch,middle);
            if(_recompute is not null) {
                output=_recompute.ExecutePrivate(input.Batch,middle,token,out var rm);
                rDispatch=rm.DispatchSyncMs; rReadback=rm.ReadbackMs; rCanonical=rm.CanonicalMs;
                counts=_recompute.BonesKCounts;
            } else {
                output=_r!.ExecutePrivate(input.Batch,middle,token,out var rm);
                rDispatch=rm.CommandMs+rm.SubmitMs+rm.SyncMs; rReadback=rm.ReadbackMs; rCanonical=rm.CanonicalAbi1ReadyMs;
                _evalA+=_r.LastRouteA; _evalB+=_r.LastRouteB;
                _heavyA+=_r.LastLateHeavy; _heavyB+=_r.LastEarlyHeavy;
                if(_mode=="mask") counts=_n.BonesKCounts;
            }
        }
        ms=Math.Max(0,timer.Elapsed.TotalMilliseconds-(NeowSetupMs-setupBefore));
        if(counts is not null) {
            _aOnly+=counts[0]; _bOnly+=counts[1]; _both+=counts[2];
            if(_mode!="mask") { _evalA+=counts[3]; _evalB+=counts[4]; _heavyA+=counts[5]; _heavyB+=counts[6]; }
        }
        _batches++; _inputs+=input.Count; _middle+=middle; _outputs+=output.Count; _pairs+=nm.PairSurvivors;
        if(output.Count==0) _zero++;
        _nDispatch+=nm.DispatchSyncMs; _nReadback+=nm.ReadbackMs; _nCanonical+=nm.CanonicalMs;
        _rDispatch+=rDispatch; _rReadback+=rReadback; _rCanonical+=rCanonical; _canonical+=ms;
        if(_referenceN is not null) {
            Verify(input,middle,output,token);
            if(!_checked) { _checked=true; CheckLifecycle(input.Batch); }
        }
        if (RolltheSpire2.Bootstrap.RuntimeLog.DetailEnabled) Bootstrap.RuntimeLog.TryBackgroundDetail($"bonesCapsuleBoundaryBatch=true;mode={_mode};input={input.Count};entryPass={nm.CurseSurvivors};pairPass={nm.PairSurvivors};privatePopulation={middle};output={output.Count};nDispatchSyncMs={nm.DispatchSyncMs};nCanonicalMs={nm.CanonicalMs};rDispatchSyncMs={rDispatch};rReadbackMs={rReadback};canonicalMs={ms};intermediatePayloadBytes=0;publicPayloadBytes={output.Count*4L};verification={_referenceN is not null}");
        return output;
    }
    private void Verify(FamilyCandidateSet input,int middle,FamilyCandidateSet output,CancellationToken token)
    {
        if (_hiddenUpgrades is not null) { VerifyHiddenUpgrades(input,output,token); return; }
        var ordinaryN=_referenceN!.Execute(input,token,out _);
        Dictionary<uint,uint>? masks=null;
        if(_mode=="mask") {
            uint[] packed=middle==0 ? [] : FamilyGpuComputeUtility.FromUInt32Bytes(_rd.BufferGetData(_ordinals!.Buffer,0,checked((uint)middle*4)));
            masks=packed.ToDictionary(x=>x&0xffffffu,x=>x>>24);
            if(!ordinaryN.EnumerateLogicalOrdinals().SequenceEqual(masks.Keys.Order().Select(x=>(ulong)x))) throw new InvalidDataException("BonesK.MaskOrdinalMismatch");
        } else if(_mode!="local") _ordinals!.VerifyPopulation(input.Batch,middle,ordinaryN);
        if(ordinaryN.Count!=middle) throw new InvalidDataException("BonesK.NPopulationMismatch");
        var ordinaryR=_referenceR!.Execute(ordinaryN,token,out _);
        var old=ordinaryR.EnumerateLogicalOrdinals().ToHashSet();
        var actual=output.EnumerateLogicalOrdinals().ToHashSet();
        if(!actual.IsSubsetOf(old)) throw new InvalidDataException("BonesK.NotSubsetOfIndependent");
        foreach(var ordinal in ordinaryN.EnumerateLogicalOrdinals()) {
            ulong root=input.Batch.Root(Beta111Profile.Instance,ordinal);
            string seed=input.Batch.CandidateSource == SearchCandidateSource.Text
                ? Beta110SeedCodec.FormatOrdinal(input.Batch.GlobalCandidate(ordinal)) : $"root-hash:{root:x16}";
            if(_cpu.Matches(root)!=old.Contains(ordinal)) throw new InvalidDataException("BonesBoundary.CpuMismatch");
            if(_nReplay is null) { if(actual.Contains(ordinal)!=old.Contains(ordinal)) throw new InvalidDataException("BonesBoundary.FullPopulationMismatch"); continue; }
            var observation=NeowFamilyReplay.Observe(root,_nReplay);
            bool na=NeowFamilyReplay.Route(root,_nReplay,Beta110FastRelicCatalog.Kaleidoscope,Beta110FastRelicCatalog.LargeCapsule,observation.RewardsAfterBones);
            bool nb=NeowFamilyReplay.Route(root,_nReplay,Beta110FastRelicCatalog.LargeCapsule,Beta110FastRelicCatalog.Kaleidoscope,observation.RewardsAfterBones);
            uint mask=(na?1u:0u)|(nb?2u:0u);
            if(mask==0 || masks is not null && masks[(uint)ordinal]!=mask) throw new InvalidDataException("BonesK.RouteMaskMismatch");
            if(_mode=="private") { if(mask==1)_aOnly++; else if(mask==2)_bOnly++; else _both++; }
            // Pinned CPU references reproduce actual arrivals independently of N.
            bool ra=_lateCpu!.Matches(root), rb=_earlyCpu!.Matches(root);
            bool same=(na&&ra)||(nb&&rb);
            bool expected=_mode=="private" ? old.Contains(ordinal) : same;
            if(actual.Contains(ordinal)!=expected) throw new InvalidDataException("BonesK.SameRouteCpuMismatch");
            if(!same) _sameFailure++;
            if(!old.Contains(ordinal)) continue;
            var bound = TrustedRootHashInput.RootOnly(root);
            if(input.Batch.CandidateSource == SearchCandidateSource.Text &&
                !TrustedRootHashInput.TryBindCanonicalSeed(Beta111Profile.Instance,root,seed,out bound,out var issue)) throw new InvalidDataException(issue);
            var exact=(_diagnostics ?? throw new InvalidOperationException("BonesBoundary.VerifyServiceMissing")).Verify(bound);
            if(!same) {
                if(exact.Disposition==SearchDisposition.NoMatch) _removed++; else _unsafe++;
                if(_mode!="private" && (exact.IsMatch || exact.Disposition!=SearchDisposition.NoMatch)) {
                    Bootstrap.RuntimeLog.TryBackgroundInfo($"bonesKCounterexample=true;seed={seed};ordinal={input.Batch.BatchBase+ordinal};na={na};nb={nb};ra={ra};rb={rb};exactMatch={exact.IsMatch};disposition={exact.Disposition};failure={exact.FailureCode};evaluationJson={exact.EvaluationJson}");
                    bool excludedPickup=exact.ExcludedMatchedPickup;
                    // Diagnostic classification only, never a simulation/fallback or
                    // a same-run pricing input. Other Exact divergences still fail.
                    if(!excludedPickup) throw new InvalidDataException("BonesK.RemovedExactNotNoMatch:"+seed+":"+exact.Disposition);
                    Bootstrap.RuntimeLog.TryBackgroundInfo($"bonesKScopedDivergence=true;seed={seed};excludedPickupEvidence=true;knownProductLimitation=WWP;realExactMismatchUnresolved=true");
                }
            } else if(exact.IsMatch) {
                if(na&&ra&&nb&&rb) _validBoth++; else if(na&&ra) _validA++; else _validB++;
            }
        }
    }
    private void VerifyHiddenUpgrades(FamilyCandidateSet input,FamilyCandidateSet output,CancellationToken token)
    {
        var actual=output.EnumerateLogicalOrdinals().ToHashSet();
        foreach(var ordinal in input.EnumerateLogicalOrdinals()) {
            token.ThrowIfCancellationRequested();
            ulong root=input.Batch.Root(Beta111Profile.Instance,ordinal);
            string seed=input.Batch.CandidateSource == SearchCandidateSource.Text
                ? Beta110SeedCodec.FormatOrdinal(input.Batch.GlobalCandidate(ordinal)) : $"root-hash:{root:x16}";
            var observation=NeowFamilyReplay.Observe(root,_nReplay!);
            bool same=false;
            if(observation.IdentityPass) {
                bool na=(_capsuleMetadata[29]==0 || _capsuleMetadata[30]==Beta110FastRelicCatalog.Kaleidoscope) &&
                    NeowFamilyReplay.Route(root,_nReplay!,Beta110FastRelicCatalog.Kaleidoscope,Beta110FastRelicCatalog.LargeCapsule,observation.RewardsAfterBones);
                bool nb=(_capsuleMetadata[29]==0 || _capsuleMetadata[30]==Beta110FastRelicCatalog.LargeCapsule) &&
                    _hiddenUpgrades!.LargeFirstMatches(root,_nReplay!,observation.RewardsAfterBones,_capsuleMetadata);
                same=(na&&_lateCpu!.Matches(root))||(nb&&_earlyCpu!.Matches(root));
            }
            if(actual.Contains(ordinal)!=same) throw new InvalidDataException("BonesK.HiddenUpgradeCpuMismatch:"+seed);
            // Check removals from the complete identity domain, including roots
            // the legacy N predicate incorrectly discarded. No W/WP waiver.
            if(!observation.IdentityPass || same) continue;
            var bound = TrustedRootHashInput.RootOnly(root);
            if(input.Batch.CandidateSource == SearchCandidateSource.Text &&
                !TrustedRootHashInput.TryBindCanonicalSeed(Beta111Profile.Instance,root,seed,out bound,out var issue)) throw new InvalidDataException(issue);
            var exact=(_diagnostics ?? throw new InvalidOperationException("BonesBoundary.VerifyServiceMissing")).Verify(bound);
            if(exact.Disposition!=SearchDisposition.NoMatch)
                throw new InvalidDataException("BonesK.RemovedExactNotNoMatch:"+seed+":"+exact.Disposition);
            _removed++;
        }
    }
    private void CheckLifecycle(SearchBatch batch)
    {
        var tail=FamilyCandidateSet.Dense(new SearchBatch(batch.BatchBase+16777200,67,batch.CandidateSource));
        Execute(tail,CancellationToken.None,out _);
        Execute(FamilyCandidateSet.Dense(new SearchBatch(batch.BatchBase,0,batch.CandidateSource)),CancellationToken.None,out _);
        using var cancelled=new CancellationTokenSource(); cancelled.Cancel();
        try { Execute(tail,cancelled.Token,out _); throw new InvalidDataException("BonesBoundary.CancelIgnored"); } catch(OperationCanceledException) {}
        Execute(tail,CancellationToken.None,out _);
        try {
            if(_mode=="local") _n.Execute(FamilyCandidateSet.Dense(new SearchBatch(batch.BatchBase,NeowFamilyGpuExecutor.Capacity+1,batch.CandidateSource)),CancellationToken.None,out _);
            else if(_r is not null) _r.ExecutePrivate(batch,batch.BatchCandidateCount+1,CancellationToken.None,out _);
            else _recompute!.ExecutePrivate(batch,batch.BatchCandidateCount+1,CancellationToken.None,out _);
            throw new InvalidDataException("BonesBoundary.BoundsIgnored");
        } catch(Exception ex) when(ex.Message is "PrivateOrdinal.CountOutsideBatch" or "PrivateOrdinal.CountOutsideCapacity" or "NFamilyGpuCapacityExceeded" or "N.PrivateCountInvalid") {}
        Bootstrap.RuntimeLog.TryBackgroundInfo("bonesCapsuleBoundaryLifecycle=true;tail=true;zero=true;cancelReuse=true;invalidCountThrows=true;orderedAbi1=true");
    }
    public void Dispose()
    {
        if(_disposed)return; _disposed=true;
        PrivateOrdinalBuffer.DisposeAll(_referenceR,_referenceN,_recompute,_r,_n,_ordinals);
        Bootstrap.RuntimeLog.TryBackgroundInfo($"bonesCapsuleBoundaryTiming=true;mode={_mode};batches={_batches};input={_inputs};pairInputs={_pairs};privatePopulation={_middle};output={_outputs};zeroSurvivorBatches={_zero};routeAOnly={_aOnly};routeBOnly={_bOnly};routeBoth={_both};routeAEvaluations={_evalA};routeBEvaluations={_evalB};heavyA={_heavyA};heavyB={_heavyB};nDispatchSyncMs={_nDispatch};nReadbackMs={_nReadback};nCanonicalMs={_nCanonical};rDispatchSyncMs={_rDispatch};rReadbackMs={_rReadback};rCanonicalMs={_rCanonical};canonicalMs={_canonical};intermediatePayloadBytes=0;publicPayloadBytes={_outputs*4};dispatchesPerNonemptyBatch={(_mode=="local" ? 3 : 4)};submitsPerNonemptyBatch={(_mode=="local" ? 1 : 2)};verification={_referenceN is not null};removedExactRejected={_removed};unsafeSameRouteRoots={_unsafe};validA={_validA};validB={_validB};validBoth={_validBoth};sameRouteFailure={_sameFailure}");
    }
}
