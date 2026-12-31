using System.Diagnostics;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Predictability;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// Registers necessary filters, orders their available numerical units,
/// and starts the Search runtime. Range/cursor/result lifecycle lives in ProductionSearchSession.
/// </summary>
public static partial class FamilyExecutionCoordinator
{
    private const string PartyFilterScopeInfo = "Party:OnlySelectedBoundedFiltersParticipate;SlotAndSharedRemaindersRetainedByQuery";
    private const string ExplicitPhysicalSelection = "ExplicitPhysicalSelection=true";

    // Selection bound for callers: reserve one logical processor, while keeping
    // a usable single-worker choice on single-processor environments.
    public static int MaximumCpuSearchWorkers(int logicalProcessors) => Math.Clamp(logicalProcessors - 1, 1, 32);

    internal static string FamilyOrderKey(FilterBodyDescription family) =>
        string.Join('+', family.Coverage.Order(StringComparer.Ordinal));

    internal static bool IsDenseOnlyFamilyOrderUnit(FilterBodyDescription family) =>
        family.InputModes == FilterInputModes.Dense;

    internal static IReadOnlyList<string> ReconcileFamilyOrder(IReadOnlyList<string> previous,
        IReadOnlyList<FilterBodyDescription> currentUnits)
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < previous.Count; index++)
            foreach (string coverage in previous[index].Split('+')) ranks.TryAdd(coverage, index);
        // V inherits the position of the duties previously carried by W. An
        // authored V position is already authoritative and must not move.
        bool inheritedVariant = !ranks.ContainsKey(VariantOpeningFamily.Id);
        if (inheritedVariant)
        {
            int inherited = Math.Min(ranks.GetValueOrDefault("W.World", int.MaxValue),
                ranks.GetValueOrDefault(InitialRoomsInvocation.UnknownCoverage, int.MaxValue));
            if (inherited != int.MaxValue) ranks.Add(VariantOpeningFamily.Id, inherited);
        }
        return currentUnits.Select((unit, index) => (Unit: unit, Index: index,
                Rank: unit.Coverage.Select(coverage => ranks.GetValueOrDefault(coverage, int.MaxValue)).Min()))
            .OrderBy(item => item.Rank)
            .ThenBy(item => inheritedVariant && item.Unit.Coverage.Contains(VariantOpeningFamily.Id) ? 0 : 1)
            .ThenBy(item => item.Index)
            .Select(item => FamilyOrderKey(item.Unit)).ToArray();
    }

    internal static FamilyExecutionPlan Plan(PreparedSearch plan, bool? gpuAvailable = null,
        bool? gpuFloat64Available = null, bool? gpuInt64Available = null) =>
        PlanWithRegisteredFamilies(plan, gpuAvailable, gpuFloat64Available, gpuInt64Available, out _);

    // A workbench preview also quotes the available families. Keep those bodies
    // bound to the same request and numerical capabilities as the selected order.
    internal static FamilyExecutionPlan PlanWithRegisteredFamilies(PreparedSearch plan, bool? gpuAvailable,
        bool? gpuFloat64Available, bool? gpuInt64Available, out IReadOnlyList<FilterBodyDescription> registered,
        CancellationToken token = default)
    {
        using var logScope = RuntimeLog.PlanningScope();
        bool gpu = GpuAvailability(gpuAvailable);
        var numeric = FamilyDeviceProfileFoundation.Initialization.Capture();
        // A planning preview cannot establish FP64. Verified startup supplies
        // the result from the local device that will execute the plan.
        var preview = gpu && gpuFloat64Available is null && gpuInt64Available is null ? FamilyGpuNumerics.Preview() : null;
        bool float64 = gpuFloat64Available ?? preview?.Float64 ?? false;
        bool int64 = gpuInt64Available ?? preview?.Int64 ?? true;
        var unavailable = UnavailableNumerics(float64, int64);
        registered = RegisterFamilies(plan, gpu, float64, int64, out var soloNeow);
        token.ThrowIfCancellationRequested();
        // The restriction belongs to the backend, even after registration has
        // replaced every affected body. Otherwise later selectors rebuild FP64.
        bool numericRestriction = gpu && unavailable != GpuNumericRequirements.None;
        string numericCode = int64 ? "GpuFloat64Unavailable" : "GpuInt64Unavailable";
        if (numericRestriction)
        {
            // An affected semantic family can already be CPU-only because its
            // numerical authority/shape has no GPU implementation. Preserve that
            // existing plan, including SkipExact and integer-only private trials.
            // This speculative planning creates no native device or GPU resources.
            bool explicitControl = HasExplicitPhysicalControl();
            bool mapCpuEquivalent = false;
            if (plan.RunOptions.SkipExactValidation || explicitControl)
            {
                var original = Plan(plan, gpuAvailable: gpu, gpuFloat64Available: true);
                if (original.OrderedFamilies.All(f => RunsWith(f, unavailable))) return original;
                var affected = original.ExecutionOrderUnits.Where(f => !RunsWith(f, unavailable)).ToArray();
                // M uses the identical Round1 proposal and full Final predicate on
                // CPU. This physical substitution needs no extra Exact authority.
                mapCpuEquivalent = !explicitControl && affected.Length > 0 && affected.All(f => f.FamilyId == StandardMapFamily.Id);
            }
            // Fused route-aware GPU filters can reject more than separate CPU
            // sieves. Only the unchanged final Exact can establish equivalence.
            if (plan.RunOptions.SkipExactValidation && !mapCpuEquivalent)
                throw new InvalidOperationException(numericCode + "WithExactSkipped:ExistingCpuFiltersRequireProductionExact");
            if (explicitControl)
                throw new InvalidOperationException("GpuFloat64PhysicalSelectionUnavailable:RequestedTrialRequiresUnavailableNumericImplementations");
        }
        FamilyExecutionPlan selected;
        var rules = Compilation.SearchRuleRemainders.For(plan.Model.CompiledSearch);
        var execution = plan with { Model = Compilation.SearchRuleRemainders.ForExecution(plan.Model, rules) };
        // Remove only complete numerical predicates implied by every word
        // in this enumeration. Retain their obligations and Exact remainders.
        FilterBodyDescription[] supplied = plan.IsMapped && !HasExplicitPhysicalControl()
            ? registered.Where(plan.CandidateSource.SuppliesBody).ToArray() : [];
        var active = supplied.Length == 0 ? registered : registered.Where(body => !supplied.Contains(body)).ToArray();
        if (plan.Model.CompiledSearch.Context.Party is not null) selected = PlanParty(execution, active);
        else selected = PlanSingleplayer(execution, active, soloNeow, gpu, allowFloat64Allocations: !numericRestriction);
        if (supplied.Length != 0)
            selected = selected with { DecisionEvidence = [..selected.DecisionEvidence,
                "SuppliedByCandidateSource=" + string.Join('+', supplied.Select(b => b.FamilyId))] };
        selected = WithGpuRootBatchSize(selected, plan.RunOptions.GpuRootBatchSize);
        if (numericRestriction && selected.OrderedFamilies.Any(f => !RunsWith(f, unavailable)))
            throw new InvalidOperationException("GpuNumericRequirementsViolation:RestrictedPlannerSelectedUnavailableBody");
        if (numericRestriction)
            selected = selected with { DecisionEvidence = [..selected.DecisionEvidence,
                $"{numericCode};int64Permitted={int64};float64Permitted={float64};" +
                $"float64Reason={(gpuFloat64Available is null && preview is null ? numeric.Float64Reason : "SearchCapabilitySelection")};" +
                $"selectedGpu={string.Join(',', selected.OrderedFamilies.Where(f => f.ConditionPerformance.UsesGpu).Select(f => f.FamilyId))};" +
                $"selectedCpu={string.Join(',', selected.OrderedFamilies.Where(f => !f.ConditionPerformance.UsesGpu).Select(f => f.FamilyId))};" +
                (plan.RunOptions.SkipExactValidation ? "remainingQueryOwner=UnverifiedOutput;FinalValidationSkipped=true" : "remainingQueryOwner=ProductionExact")] };
        bool unfiltered = selected.Stages.Count == 0 && supplied.Length == 0 && FamilyExactTimingDomains.HasQueryWork(plan.Model.CompiledSearch.NormalizedQuery);
        return selected with
        {
            AllConditionsUnfiltered = unfiltered,
            FinalValidationSkipped = plan.RunOptions.SkipExactValidation,
            GpuPreparationFallbacks = SelectedPreparationFallbacks(registered, selected),
            FilterRemainders = DescribeFilterRemainders(plan, selected, supplied),
            DecisionEvidence = [..selected.DecisionEvidence,
                $"AllConditionsUnfiltered={unfiltered};SelectedFilterCount={selected.Stages.Count};FinalValidation={(plan.RunOptions.SkipExactValidation ? "Skipped" : "ProductionExact")}"]
        };
    }
    private static GpuNumericRequirements UnavailableNumerics(bool float64, bool int64) =>
        (float64 ? GpuNumericRequirements.None : GpuNumericRequirements.Float64) |
        (int64 ? GpuNumericRequirements.None : GpuNumericRequirements.Int64);

    private static bool RunsWith(FilterBodyDescription family, GpuNumericRequirements unavailable) =>
        (family.GpuNumericRequirements & (unavailable | GpuNumericRequirements.Unspecified)) == 0;

    private static bool HasLocalGpuPhysicalControl()
    {
        string direct = Environment.GetEnvironmentVariable("RT2_N_DIRECT_EXPERIMENT") ?? "default";
        // Match the effective controls in the N/T GPU plan factories. Pair-local
        // (N Bones) and optimized (T Bones) are aliases of their unset defaults;
        // ignored values do not become backend-forcing requests here.
        bool localTrial = direct is "baseline" or "replay" or "continue" or "both" or "local" or
            "new-replay" or "new-pass" or "scroll-first" or "scroll-local" or "identity-direct" or
            "lost-local" or "lost-replay" or "lost-continue" or "lost-potion-first" or "lost-direct" or
            "lead-local" or "lead-first" or "lead-direct" or "arcane-first" or "arcane-index-first" or
            "arcane-direct" or "arcane-index-local" or "phial-first" or "phial-local" or "phial-direct" ||
            Environment.GetEnvironmentVariable("RT2_N_BONES_EXPERIMENT") is "baseline" or "early-accept" or "rare-local" ||
            Environment.GetEnvironmentVariable("RT2_T_FULL_TARGET_EXPERIMENT") is "baseline" or "full1m" ||
            Environment.GetEnvironmentVariable("RT2_T_BONES_EXPERIMENT") == "baseline" ||
            Environment.GetEnvironmentVariable("RT2_N_TRANSFORM_AGGREGATE_EXPERIMENT") == "baseline";
        return localTrial;
    }

    private static bool HasExplicitPhysicalControl()
    {
        string bones = Environment.GetEnvironmentVariable("RT2_BONES_CAPSULE_BOUNDARY") ?? "";
        return HasLocalGpuPhysicalControl() || bones is not ("" or "default" or "ordinary") || PrivateOrdinalSelection.IsRequested ||
            new[] { "RT2_PRIVATE_SERIAL_EXPERIMENT", "RT2_DIRECT_CAPSULE_EXPERIMENT", "RT2_RSW_EXPERIMENT",
                "RT2_NWAE_EXPERIMENT", "RT2_NC_EXPERIMENT", "RT2_EW_EXPERIMENT" }
                .Any(name => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)));
    }

    private static IReadOnlyList<string> DescribeFilterRemainders(PreparedSearch request,
        FamilyExecutionPlan selected, FilterBodyDescription[] supplied)
    {
        var model = request.Model;
        bool party = model.CompiledSearch.Context.Party is not null;
        bool modern = model.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        var expected = new List<FilterObligation>();
        var eventResultRemainders = new List<string>();
        var anyOpeningRewardSeats = new HashSet<int?>();
        void Need(bool required, string domain, int? slot = null, int? through = null)
        { if (required) expected.Add(new(domain, slot, through)); }
        void Personal(SearchModel child, int? slot)
        {
            var e = child.Evaluation;
            foreach (var goal in child.CompiledSearch.NormalizedQuery.CustomOpeningCardGoals ?? [])
                Need(true, CustomOpeningCardFilter.Domain(goal.Source), slot);
            if (child.CombatRewardRoutePolicy.FastPolicy == CombatRewardFastRoutePolicy.DeferRealRoutesToExact)
                anyOpeningRewardSeats.Add(slot);
            Need(e.HasNeowConstraints, "N.Neow", slot);
            bool capsule = NeowReplayPlan.HasCapsule(child);
            Need(e.RelicSequenceConditions.Any(c => !c.IsEmpty) || e.RelicShopSequenceConditions.Any(c => !c.IsEmpty) ||
                capsule && !modern, "R.Relic", slot);
            Need(capsule && modern, "R.Capsule", slot);
            Need(e.RequiresNormalCombatRewardDomain, "C.CombatReward", slot);
            Need(e.CombatCardExclusion is { IsEmpty: false }, "CombatCardExclusion", slot);
            Need(e.TreasureRelics is { IsEmpty: false }, InitialRoomsInvocation.TreasureCoverage, slot);
            Need(e.AncientBranchConditions.Any(b => b.OptionAny.Count > 0 || b.SeaGlassTargetAny.Count > 0) ||
                e.AncientOptionFilters.Any(f => !f.IsEmpty) || e.AncientSeaGlassTargetFilters.Any(f => !f.IsEmpty), "A.AncientOption", slot);
            bool needsEventFilter = false;
            foreach (var condition in e.EventResultConditions)
            {
                if (Semantics.EventOpportunitySemantics.FilterRemainder(condition.Kind, child.ProfileId,
                    child.Authority.VersionResolution.SemanticProfileId) is { } cause)
                    eventResultRemainders.Add(EventResultFamily.Id + (slot is int seat ? $":slot={seat}" : "") + ":" + cause);
                else
                    needsEventFilter = true;
            }
            Need(needsEventFilter, EventResultFamily.Id, slot);
            Need(e.RequiresMerchantColorlessDomain, "S.MerchantShopColorless", slot);
            Need(child.CompiledSearch.NormalizedQuery.MerchantRelicConditions.Count > 0, Semantics.MerchantRelicCondition.Domain, slot);
            Need(child.CompiledSearch.NormalizedQuery.MerchantPotionConditions is not null, Semantics.MerchantPotionCondition.Domain, slot);
            Need(e.TransformationAggregate is not null, TransformationAggregateFamily.Id, slot);
            int unknown = Math.Max(e.FirstActUnknownEventPrefixCount, e.FirstActUnknownMonsterPrefixCount);
            Need(unknown > 0, InitialRoomsInvocation.UnknownCoverage, slot, unknown);
        }
        if (party)
        {
            var players = model.CompiledSearch.NormalizedQuery.Players;
            foreach (var compiled in model.CompiledSearch.PlayerSearches.Take(players.Count))
            {
                var child = SearchPreparationCompiler.ForPlayer(model, compiled);
                int slot = child.Authority.PlayerSlotIndex;
                Personal(child, slot);
                Need(NeowFamily.PartyInitial.HasConditions(players[slot]), "N.Neow", slot);
            }
            int prefix = Math.Max(model.CompiledSearch.NormalizedQuery.FirstActUnknownEventPrefixCount,
                model.CompiledSearch.NormalizedQuery.FirstActUnknownMonsterPrefixCount);
            Need(prefix > 0, InitialRoomsInvocation.UnknownCoverage, through: prefix);
            Need(model.CompiledSearch.NormalizedQuery.TreasureRelics is { IsEmpty: false }, InitialRoomsInvocation.TreasureCoverage);
        }
        else Personal(model, null);
        Need(WorldFamilyReplay.HasConditions(model), "W.World");
        var encounterRemainders = WorldFamilyReplay.EncounterRemainders(model);
        Need((model.VariantOpening ?? VariantOpeningPreparation.Prepare(model.CompiledSearch)).HasVariantRestrictions, VariantOpeningFamily.Id);
        var query = model.CompiledSearch.NormalizedQuery;
        Need(query.StandardMaps.Count > 0 || query.StandardMapRoutes.Count > 0, "M.StandardMap");
        Need(query.ElitePrefixResearch is not null, "ElitePrefixResearch");
        Need(query.FishingRodDrawResearch, Semantics.FishingRodDrawResearch.Id);
        var bodies = supplied.Length == 0 ? selected.OrderedFamilies : [..selected.OrderedFamilies, ..supplied];
        var covered = bodies.SelectMany(body => body.Preparation.EffectiveObligations).ToArray();
        bool Covers(FilterObligation obligation) => covered.Any(c => c.Domain == obligation.Domain &&
            (!party || c.PlayerSlot == obligation.PlayerSlot) &&
            (!obligation.ThroughOrdinal.HasValue || c.ThroughOrdinal >= obligation.ThroughOrdinal));
        string Scope(FilterObligation obligation) => party ? obligation.PlayerSlot is int slot ? $":slot={slot}" : ":Shared" : "";
        string Label(string domain) => domain == InitialRoomsInvocation.TreasureCoverage ? "TreasureRelics" :
            !party && domain == InitialRoomsInvocation.UnknownCoverage ? "FirstActUnknownEventPrefix" :
            !party && domain == VariantOpeningFamily.Id ? "ActVariants" : domain;
        var missing = expected.Distinct().Where(e => !Covers(e)).ToArray();
        bool custom = Semantics.CustomRunPredicates.RequiresCustomFilters(query);
        var remainder = missing.Select(e => Label(e.Domain) + Scope(e) +
            (custom || e.Domain == "C.CombatReward" && anyOpeningRewardSeats.Contains(e.PlayerSlot) ||
             e.Domain is Semantics.MerchantRelicCondition.Domain or Semantics.MerchantPotionCondition.Domain or "ElitePrefixResearch" or "CombatCardExclusion" or "R.Capsule" or InitialRoomsInvocation.TreasureCoverage or InitialRoomsInvocation.UnknownCoverage or VariantOpeningFamily.Id
                ? ":ProductionExactOnly" : ":NoSelectedFilter")).ToList();
        if (custom && !Semantics.CustomWorldRules.CanReuseVanillaFamilies(model.CompiledSearch.Context))
            remainder.Add("CustomRun:ProductionExactOnly");
        if (query.CombatRelicRewards != null || query.Players.Any(p => p.Conditions.CombatRelicRewards != null))
            remainder.Add("CustomRun.CombatRelicRewards:ProductionExactOnly");
        remainder.AddRange(eventResultRemainders);
        remainder.AddRange(Compilation.SearchRuleRemainders.For(model.CompiledSearch).Causes);
        if (!party)
        {
            if (Semantics.TransformationAggregateCondition.HasUnresolvedRelicContinuation(query))
                remainder.Add("R.Relic:TransformationDependentRelicContinuation");
            if (Semantics.TransformationAggregateCondition.HasUnresolvedRewardContinuation(query))
                remainder.Add("C.CombatReward:TransformationDependentCombatRewardContinuation");
        }
        remainder.AddRange(encounterRemainders.Select(cause => "W.World:" + cause));
        foreach (var obligation in missing.Where(e => e.Domain == "CombatCardExclusion"))
        {
            var child = party && obligation.PlayerSlot is int slot
                ? SearchPreparationCompiler.ForPlayer(model, model.CompiledSearch.PlayerSearches[slot]) : model;
            string cause = CombatCardCollectionFastProjection.AuthorityIssue(child);
            if (cause.Length > 0) remainder.Add("CombatCardExclusion" + Scope(obligation) + ":" + cause);
        }
        // The retained final duty and the absent filtering unit are separate
        // facts. A partial V may still check Unknown rooms and report its own
        // variant cause; only an entirely absent V gets NoSelectedFilter.
        if (!custom && !bodies.Any(body => body.Coverage.Contains(VariantOpeningFamily.Id)))
            remainder.AddRange(missing.Where(e => e.Domain == VariantOpeningFamily.Id)
                .Select(e => VariantOpeningFamily.Id + Scope(e) + ":NoSelectedFilter"));
        foreach (var body in Descendants(bodies))
        {
            remainder.AddRange(body.Preparation.QualifiedRemainders);
            remainder.AddRange(body.Preparation.Issues.Where(i => !IsGpuPreparationIssue(i))
                .Select(i => body.FamilyId + ":" + i.Cause));
        }
        if (party && expected.Count > 0) remainder.Add(PartyFilterScopeInfo);
        return remainder.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static bool IsGpuPreparationIssue(FilterPreparationIssue issue) =>
        issue.Stage is "GpuPreparation" or "GpuPlanConstruction";

    internal static IReadOnlyList<string> FilterWarningRemainders(FamilyExecutionPlan plan) =>
        plan.FilterRemainders.Where(remainder => remainder != PartyFilterScopeInfo &&
            (plan.FinalValidationSkipped || !remainder.EndsWith(":ProductionExactOnly", StringComparison.Ordinal))).ToArray();

    private static IEnumerable<FilterBodyDescription> Descendants(IEnumerable<FilterBodyDescription> bodies)
    {
        foreach (var body in bodies)
        {
            yield return body;
            foreach (var child in Descendants(body.PhysicalBodies)) yield return child;
        }
    }

    internal static IReadOnlyList<FamilyGpuPreparationFallback> SelectedPreparationFallbacks(
        IReadOnlyList<FilterBodyDescription> registered, FamilyExecutionPlan selected)
    {
        var selectedCpu = Descendants(selected.OrderedFamilies).Where(b => !b.UsesGpu).ToArray();
        return Descendants(registered).SelectMany(body => body.Preparation.Issues
            .Where(issue => IsGpuPreparationIssue(issue) && selectedCpu.Any(cpu =>
                cpu.FamilyId == body.FamilyId && cpu.InputIdentity == body.InputIdentity &&
                body.Coverage.All(cpu.Coverage.Contains)))
            .Select(issue => new FamilyGpuPreparationFallback(body.FamilyId,
                $"coverage={string.Join(',', body.Coverage)};slots={string.Join(',', body.Preparation.Obligations.Select(o => o.PlayerSlot).Where(slot => slot.HasValue).Distinct())};replacement=CpuExistingFilter;remainingQueryOwner=ProductionExact", issue.Detail)))
            .Distinct().ToArray();
    }
    internal static bool GpuAvailability(bool? requested)
    {
        if (requested.HasValue) return requested.Value;
        var snapshot = FamilyDeviceProfileFoundation.Initialization.Capture();
        return snapshot.GpuEligible && snapshot.State != FamilyGpuInitializationState.Creating &&
            FamilyDeviceProfileFoundation.RetryTask is not { IsCompleted: false };
    }
    private static FamilyExecutionPlan PlanSingleplayer(PreparedSearch request,
        IReadOnlyList<FilterBodyDescription> registered, NeowReplayPlan? soloNeow, bool gpu, bool allowFloat64Allocations = true)
    {
        RuntimeLog.TryBackgroundInfo($"searchPhysicalAvailability=true;gpuAvailable={gpu};cpuQuotes=UnitReferences;unpricedNotUnsupported=true");
        if (HasExplicitPhysicalControl())
        {
            if (request.RunOptions.ManualFamilyOrder is { Count: > 0 })
                throw new InvalidOperationException("ManualFamilyOrder.ConflictsWithExplicitPhysicalControl");
            if (!gpu && HasLocalGpuPhysicalControl())
                throw new InvalidOperationException("ExplicitPhysicalSelectionGpuUnavailable:RequestedGpuNumericalBodyUnavailable");
            var trial = PlanExplicitPhysicalTrial(request, registered);
            if (!gpu && trial.OrderedFamilies.Any(f => f.ConditionPerformance.UsesGpu))
                throw new InvalidOperationException("ExplicitPhysicalSelectionGpuUnavailable:RequestedGpuNumericalBodyUnavailable");
            return trial with { DecisionEvidence = [..trial.DecisionEvidence, ExplicitPhysicalSelection] };
        }
        return PlanSimpleSingleplayer(request, registered, soloNeow, gpu, allowFloat64Allocations);
    }
    private static IReadOnlyList<FilterBodyDescription> CpuAllocation(IReadOnlyList<FilterBodyDescription> registered)
    {
        var selected = new List<FilterBodyDescription>();
        foreach (var family in registered)
        {
            var cpu = family.CpuAlternatives.FirstOrDefault(c => c.CpuWorkers == family.CpuWorkers) ?? family.CpuAlternatives.FirstOrDefault();
            if (cpu is not null) selected.Add(cpu);
            else if (!family.ConditionPerformance.UsesGpu) selected.Add(family);
            else RuntimeLog.TryBackgroundWarning($"filterPhysicalUnavailable=true;family={family.FamilyId};requested=CPU;replacement=None;remainingQueryOwner=ProductionExact;replacementCompleteness=NotClaimed");
        }
        return selected;
    }
    private static FamilyExecutionPlan PlanExplicitPhysicalTrial(PreparedSearch request,
        IReadOnlyList<FilterBodyDescription> registered)
    {
        // Explicit diagnostics select their requested numerical bodies directly.
        // No automatic allocation optimizer or complete-chain quote participates.
        if (AutomaticPrivateSerialInvocation.TrySelectExplicit(request, registered, out var serial)) return serial!;
        var specified = FamilyPlanner.InOrder(registered);
        if (BonesCapsuleAllocation.TrySelect(request, registered, out var bones)) return bones!;
        if (DirectCapsuleAllocation.TrySelect(request, registered, out var capsule)) return capsule!;
        if (RswPhysicalExperiment.TrySelect(request, registered, specified, out var rsw)) return rsw!;
        if (NwaePhysicalExperiment.TrySelect(request, registered, specified, out var nwae)) return nwae!;
        if (PrivateOrdinalSelection.TrySelect(request, registered, specified, out var ordinal)) return ordinal!;
        if (NcPhysicalExperiment.TrySelect(request, registered, specified, out var nc)) return nc!;
        if (EwPhysicalExperiment.TrySelect(request, registered, specified, out var ew)) return ew!;
        return specified;
    }

    public static ProductionSearchSession Start(
        PreparedSearch plan,
        int queueCapacity = 64,
        IRuntimePredictionDiagnosticSink? diagnosticSink = null,
        string traceSingleCandidateSeed = "",
        bool failOnPhysicalRecovery = false,
        bool? gpuAvailable = null,
        SearchContinuationSnapshot? continuation = null,
        bool? gpuFloat64Available = null)
    {
        using var logScope = RuntimeLog.SearchScope(RuntimeLog.SessionId.Length > 0 ? RuntimeLog.SessionId : Guid.NewGuid().ToString("N"));
        try
        {
            SearchContinuationIdentity.BeginPreparation(plan);
            return StartPrepared(plan, queueCapacity, diagnosticSink, traceSingleCandidateSeed,
                failOnPhysicalRecovery, gpuAvailable, continuation, gpuFloat64Available);
        }
        catch
        {
            Infrastructure.Snapshots.ProductionSearchReplay.LogSessionWorkload(plan, RuntimeLog.SessionId);
            throw;
        }
    }

    private static ProductionSearchSession StartPrepared(PreparedSearch plan, int queueCapacity,
        IRuntimePredictionDiagnosticSink? diagnosticSink, string traceSingleCandidateSeed, bool failOnPhysicalRecovery,
        bool? gpuAvailable, SearchContinuationSnapshot? continuation, bool? gpuFloat64Available,
        FamilyGpuNumericReceipt? numericReceipt = null, FamilyGpuExecutionOwner? verifiedOwner = null,
        ConcurrentPlan? concurrentPlan = null)
    {
        // Device eligibility constrains planning. A prior GPU failure does not
        // reject an allocation that can execute entirely on admitted CPU filters.
        long started=Stopwatch.GetTimestamp();
        // Only an owner verified for this session can promote a production
        // execution. The legacy synchronous path remains conservative unless
        // a controlled caller supplies an explicit capability override.
        FamilyExecutionPlan executionPlan = concurrentPlan?.Plan ?? Plan(plan, gpuAvailable, numericReceipt?.Float64 ?? gpuFloat64Available ?? false,
            numericReceipt?.Int64 ?? true);
        if (numericReceipt is not null)
            executionPlan = executionPlan with { DecisionEvidence = [..executionPlan.DecisionEvidence,
                $"LocalDeviceNumerics;int64={numericReceipt.Int64};fp64={numericReceipt.Float64}"] };
        double priorMs = concurrentPlan?.ElapsedMs ?? 0;
        double planningMs = priorMs + Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        FamilyAuxiliaryEvidence.Read(nameof(FamilyExecutionCoordinator), "AllocationDiagnostics", () =>
        {
            if (executionPlan.DecisionEvidence.FirstOrDefault(e => e.StartsWith("GpuFloat64Unavailable;", StringComparison.Ordinal) ||
                e.StartsWith("GpuInt64Unavailable;", StringComparison.Ordinal)) is { } numericSelection)
            {
                RuntimeLog.TryBackgroundInfo($"searchNumericSelection=true;{numericSelection}");
                if (!executionPlan.FinalValidationSkipped &&
                    (executionPlan.AllConditionsUnfiltered || executionPlan.OrderedFamilies.Any(f => !f.UsesGpu)))
                    Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation(numericSelection.Split(';')[0],
                        nameof(FamilyExecutionCoordinator), "AllocationSelected", "issues.cpu_for_gpu_numeric_limit",
                        $"{numericSelection};originalQueryRetained=true;plan={executionPlan.FormatSummary()}");
            }
            foreach (var fallback in executionPlan.GpuPreparationFallbacks)
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation("GpuPlanConstructionFailed",
                    fallback.FamilyId, "AllocationSelected", "issues.cpu_after_gpu_preparation_failure",
                    $"{fallback.Scope};plan={executionPlan.FormatSummary()};exception={fallback.Detail}");
            // Deliberate Exact obligations are normal allocation information.
            // Missing/partial filters still warn even with Exact enabled; when
            // Exact is skipped, every remaining obligation needs disclosure.
            var warningRemainders = FilterWarningRemainders(executionPlan);
            if (warningRemainders.Count > 0)
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation("SearchFilterIncomplete", nameof(FamilyExecutionCoordinator),
                    "AllocationSelected", plan.RunOptions.SkipExactValidation ? "issues.conditions_unchecked" : "issues.filter_incomplete",
                    $"remainders={string.Join('|', warningRemainders)};finalValidationSkipped={plan.RunOptions.SkipExactValidation};matchClaimed=false;plan={executionPlan.FormatSummary()}");
            var device = FamilyDeviceProfileFoundation.Initialization.Capture();
            if (gpuAvailable != false && device.State == FamilyGpuInitializationState.Failed &&
                !executionPlan.OrderedFamilies.Any(f => f.ConditionPerformance.UsesGpu))
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation("GpuInitializationUnavailable",
                    nameof(FamilyExecutionCoordinator), "AllocationSelected", "issues.cpu_after_gpu_failure",
                    $"stage={device.Stage};reason={device.LastFailure?.Reason};details={device.LastFailure?.Details};plan={executionPlan.FormatSummary()}");
            if (executionPlan.AllConditionsUnfiltered && plan.RunOptions.SkipExactValidation)
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordDegradation("AllConditionsUnfiltered",
                    nameof(FamilyExecutionCoordinator), "AllocationSelected", "issues.raw_seeds", executionPlan.FormatSummary());
            RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=AllocationSelected;elapsedMs={priorMs + Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4};concurrentPlanningMs={priorMs:F4};plan={executionPlan.PlanId};processId={Environment.ProcessId}");
            return true;
        }, false, plan.SnapshotFingerprint);
        IReadOnlyList<FilterBodyDescription> families = executionPlan.OrderedFamilies;
        int executionWindowSize = ResolveExecutionWindowSize(plan, families);
        var unavailableEta = new FamilySearchEtaProjectionV1(FamilySearchEtaStatus.Unavailable, null,
            "EtaPreparationFailed", executionPlan, Math.Max(1, plan.TargetMatchCount), plan.ScanCount,
            null, null, null, null, null, null, null, null, null, null, null, [], ["EtaPreparationFailed"]);
        long etaStarted = Stopwatch.GetTimestamp();
        FamilySearchEtaProjectionV1 eta = FamilyAuxiliaryEvidence.Read(nameof(FamilyExecutionCoordinator), "EtaPreparation",
            () => FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, executionPlan), executionPlan),
            unavailableEta, plan.SnapshotFingerprint);
        long sessionStarted = Stopwatch.GetTimestamp();
        var session = new ProductionSearchSession(
            plan, executionPlan, eta, executionWindowSize, queueCapacity, diagnosticSink, traceSingleCandidateSeed, failOnPhysicalRecovery,
            continuation: continuation, allowInitialGpuCreationFallback: !HasExplicitPhysicalControl(),
            executionContextFactory: verifiedOwner is not null && families.Any(f => f.UsesGpu) ? () => new FilterRuntimeServices(
                requiresGpu: true, failOnPhysicalRecovery, cpuWorkerCount: plan.WorkerCount, gpuOwnerFactory: () => verifiedOwner)
                { CorrelationId = plan.SnapshotFingerprint, SkipExactValidation = plan.RunOptions.SkipExactValidation } : null,
            logWorkload: true,
            enableAdaptiveGpuBatch: plan.RunOptions.GpuRootBatchSize == 0 && !HasExplicitPhysicalControl());
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=CoordinatorReturned;planningMs={planningMs:F4};allocationEvidenceMs={priorMs + Stopwatch.GetElapsedTime(started, etaStarted).TotalMilliseconds - planningMs:F4};etaMs={Stopwatch.GetElapsedTime(etaStarted, sessionStarted).TotalMilliseconds:F4};sessionConstructionMs={Stopwatch.GetElapsedTime(sessionStarted).TotalMilliseconds:F4}");
        return session;
    }

    internal static int ResolveExecutionWindowSize(PreparedSearch plan, IReadOnlyList<FilterBodyDescription> families)
    {
        if (families.Count == 0)
            return plan.Model.CompiledSearch.Context.Party is not null ? CpuFilterExecution.Capacity :
                Math.Min(ProductionSearchSession.ExactOnlyMaximumBatchSize, Math.Max(256, plan.WorkerCount * 128));
        bool gpu = families.Any(f => f.UsesGpu);
        if (plan.RunOptions.GpuRootBatchSize > PrivateOrdinalBuffer.Capacity &&
            families[0].MaximumGpuRootWindow > PrivateOrdinalBuffer.Capacity &&
            (families.Count == 1 || CanExpandPublicOrder(families)))
        {
            int ceiling = PublicRootLimit(families, families[0].MaximumGpuRootWindow);
            return Math.Min(plan.RunOptions.GpuRootBatchSize, ceiling);
        }
        // A compact CPU replay processes its own chunks. Give a parallel lead
        // enough roots to keep its workers busy, while a serial lead keeps the
        // small window for prompt progress.
        int fallback = gpu ? FamilyPhysicalExecutionDefaults.DefaultCandidateBatchSize
            : families.Select((body, index) => index > 0 && body.MaximumEntryRootWindowSize.HasValue
                ? body.WindowCapacity * families[0].CpuWorkers
                : body.WindowCapacity).Min();
        return families.Where(f => !gpu || f.UsesGpu).Select(f => f.PreferredRootWindowSize).Where(size => size.HasValue)
            .Select(size => size!.Value).Append(Math.Min(fallback, families[0].MaximumEntryRootWindowSize ?? fallback))
            .Concat(families.Where(f => f.MaximumRootWindowSize.HasValue).Select(f => f.MaximumRootWindowSize!.Value)).Min();
    }

    private static bool CanExpandPublicOrder(IReadOnlyList<FilterBodyDescription> families) =>
        families[0].UsesGpu && families[0].MaximumEntryRootWindowSize is null &&
        families.All(body => !body.Coverage.Contains(StandardMapFamily.Id) &&
            body.MaximumRootWindowSize is null &&
            (!body.UsesGpu || (body.PreferredRootWindowSize ?? PrivateOrdinalBuffer.Capacity) >= PrivateOrdinalBuffer.Capacity));

    // A later public GPU needs space for its own resident buffers on the same device.
    private static int PublicRootLimit(IReadOnlyList<FilterBodyDescription> families, int requested) =>
        families.Skip(1).Any(family => family.UsesGpu) ? Math.Min(requested, 1 << 25) : requested;

    internal static FamilyExecutionPlan WithGpuRootBatchSize(FamilyExecutionPlan selected, int requested)
    {
        if (requested <= PrivateOrdinalBuffer.Capacity || selected.Stages.Count == 0 ||
            selected.Stages.Count > 1 && !CanExpandPublicOrder(selected.OrderedFamilies)) return selected;
        var stage = selected.Stages[0];
        int limit = PublicRootLimit(selected.OrderedFamilies, requested);
        var body = stage.Family;
        if (body.IsPrivateTransport && body.MaximumGpuRootWindow > PrivateOrdinalBuffer.Capacity)
        {
            int capacity = Math.Min(body.MaximumGpuRootWindow, limit);
            if (capacity != body.WindowCapacity) body = body with { WindowCapacity = capacity };
        }
        else body = GpuRootWindow.PrepareStandalone(body, limit);
        return ReferenceEquals(body, stage.Family) ? selected :
            selected with { Stages = [stage with { Family = body }, ..selected.Stages.Skip(1)] };
    }

    internal static IReadOnlyList<FilterBodyDescription> CreateRegisteredFamilies(PreparedSearch plan, bool? gpuAvailable = null,
        bool? gpuFloat64Available = null, bool? gpuInt64Available = null) =>
        RegisterFamilies(plan, gpuAvailable, gpuFloat64Available, gpuInt64Available, out _);

    private static IReadOnlyList<FilterBodyDescription> RegisterFamilies(PreparedSearch plan, bool? gpuAvailable,
        bool? gpuFloat64Available, bool? gpuInt64Available, out NeowReplayPlan? soloNeow)
    {
        ArgumentNullException.ThrowIfNull(plan);
        bool gpu = GpuAvailability(gpuAvailable);
        var preview = gpu && gpuFloat64Available is null && gpuInt64Available is null ? FamilyGpuNumerics.Preview() : null;
        bool float64 = !gpu || (gpuFloat64Available ?? preview?.Float64 ?? false);
        bool int64 = gpuInt64Available ?? preview?.Int64 ?? true;
        var preferences = FilterExecutionPreferences.From(plan);
        var model = Compilation.SearchRuleRemainders.ForExecution(plan.Model, Compilation.SearchRuleRemainders.For(plan.Model.CompiledSearch));
        bool custom = Semantics.CustomRunPredicates.RequiresCustomFilters(model.CompiledSearch.NormalizedQuery);
        bool reuseCustom = custom && Semantics.CustomWorldRules.CanReuseVanillaFamilies(model.CompiledSearch.Context);
        NeowReplayPlan? replay = null;
        IReadOnlyList<FilterBodyDescription> Register(bool withGpu) => custom && !reuseCustom
            ? CreateLimitedCustomRunFamilies(model, preferences, withGpu, float64)
            : model.CompiledSearch.Context.Party is not null
            ? CreatePartyFamilies(model, preferences, withGpu, float64, int64, custom)
            : CreateSingleplayerFamilies(model, preferences, withGpu, float64, custom, out replay);
        var registered = Register(gpu);
        soloNeow = replay;
        if (reuseCustom && CustomOpeningCardFilter.Prepare(model, preferences, gpu) is { } opening)
            registered = [..registered, opening];
        var unavailable = UnavailableNumerics(float64, int64);
        if (!gpu || unavailable == GpuNumericRequirements.None) return registered;
        IReadOnlyList<FilterBodyDescription>? cpuRegistered = null;
        var compatible = new List<FilterBodyDescription>();
        foreach (var body in registered)
        {
            if (RunsWith(body, unavailable)) { compatible.Add(body); continue; }
            var cpu = body.CpuAlternatives.FirstOrDefault(c => c.CpuWorkers == body.CpuWorkers && RunsWith(c, unavailable)) ??
                body.CpuAlternatives.FirstOrDefault(c => RunsWith(c, unavailable));
            if (cpu is null && !int64)
                cpu = (cpuRegistered ??= Register(false)).FirstOrDefault(c => !c.UsesGpu && FamilyOrderKey(c) == FamilyOrderKey(body));
            if (cpu is not null) compatible.Add(cpu);
            RuntimeLog.TryBackgroundWarning($"filterNumericUnavailable=true;family={body.FamilyId};" +
                $"requirements={body.NumericRequirements};replacement={(cpu is null ? "None" : "ExistingCpuFilter")};" +
                "originalQueryRetained=true;remainingQueryOwner=ProductionExact;filterCompletenessNotClaimed=true");
        }
        return compatible;
    }

    private static IReadOnlyList<FilterBodyDescription> CreateLimitedCustomRunFamilies(SearchModel model,
        FilterExecutionPreferences preferences, bool gpu, bool float64)
    {
        var compiled = model.CompiledSearch;
        var query = compiled.NormalizedQuery;
        var config = query.CustomRun;
        if (config == null || Semantics.CustomRunPredicates.Unsupported(config) != null) return [];
        var families = new List<FilterBodyDescription>();
        if (query.FishingRodDrawResearch) families.Add(FishingRodDrawResearchFilter.Prepare(model, preferences));
        // W consumes the projected custom discovery flags. Its world/queue body never rolls question rooms.
        var numeric = float64 ? GpuNumericalVariant.NativeFloat64 : GpuNumericalVariant.IntegerRne;
        if (WorldFamily.TryCreate(model, preferences, out var world, gpu, numeric) && world != null) families.Add(world);
        if (compiled.Context.Party != null) return families;
        if (Semantics.CustomWorldRules.PreservesColorlessShelf(compiled.Context, model.Authority) &&
            MerchantShopColorlessFamily.TryCreate(model, preferences, out var shelf, gpu) && shelf != null)
            families.Add(shelf);
        if (query.MerchantRelicConditions.Count > 0 &&
            NormalMerchantShelfFilter.TryPrepare(model, preferences, preferGpu: false) is { } ordinaryShelf)
            families.Add(ordinaryShelf);
        bool scalarMap = query.StandardMaps.Count > 0 || query.ElitePrefixResearch != null;
        if (model.ProfileId == RuntimeProfileId.Beta111 && (scalarMap || query.StandardMapRoutes.Count > 0) &&
            !config.Has("BIG_GAME_HUNTER") && !config.Has("FLIGHT") && StandardMapFamily.SupportsRequest(model.CompiledSearch))
            families.Add(StandardMapFamily.Prepare(model, preferences, gpu, float64));
        return families;
    }

    private static IReadOnlyList<FilterBodyDescription> CreateSingleplayerFamilies(SearchModel model,
        FilterExecutionPreferences preferences, bool preferGpu, bool preferGpuFloat64, bool custom, out NeowReplayPlan? replay)
    {
        replay = null;
        if (model.Authority.PlayersCount != 1 || model.Authority.PlayerSlotIndex != 0)
            throw new InvalidOperationException("SingleplayerFamilyRegistrationRequiresSoloContext");
        long started = Stopwatch.GetTimestamp();
        var families = new List<FilterBodyDescription>();
        if (model.CompiledSearch.NormalizedQuery.FishingRodDrawResearch)
            families.Add(FishingRodDrawResearchFilter.Prepare(model, preferences));
        var numerical = preferGpuFloat64 ? GpuNumericalVariant.NativeFloat64 : GpuNumericalVariant.IntegerRne;
        FilterBodyDescription? transformation = null;
        if (!custom) TransformationAggregateFamily.TryCreate(model, preferences, out transformation, preferGpu, numerical);
        bool scopedTransformation = model.Evaluation.TransformationAggregate is { UsesExtendedRequirements: true };
        if (transformation is not null && !scopedTransformation)
            families.Add(transformation);
        if (!custom && NeowFamily.TryPrepare(model, preferences, out var neow, preferGpu,
            gpuPlanFactory: preferGpu && !preferGpuFloat64 ? NeowFamilyGpuPlan.TryCreateIntegerUnitFloat : null) && neow is not null)
        {
            families.Add(neow.Body);
            replay = neow.Replay;
        }
        if (MerchantShopColorlessFamily.TryCreate(model, preferences, out var shop, preferGpu) && shop is not null) families.Add(shop);
        if (model.CompiledSearch.NormalizedQuery.MerchantRelicConditions.Count > 0 &&
            NormalMerchantShelfFilter.TryPrepare(model, preferences, preferGpu) is { } shelf)
            families.Add(shelf);
        var query = model.CompiledSearch.NormalizedQuery;
        if (query.MerchantPotionConditions is not null &&
            MerchantPotionFilter.TryPrepare(model, preferences) is { } potions)
            families.Add(potions);
        // The actual partner can change the bag and the battle rewards. The
        // independent R and C filters cannot reject before the shared pickup.
        bool perRoute = query.TransformationAggregate?.AnyBonesCompanion == true;
        bool deferRelic = perRoute && model.Evaluation.HasInitialBagConditions ||
            Semantics.TransformationAggregateCondition.HasUnresolvedRelicContinuation(query);
        bool deferReward = perRoute && query.HasCombatRewardConstraints ||
            Semantics.TransformationAggregateCondition.HasUnresolvedRewardContinuation(query);
        FilterBodyDescription? relic = null;
        if ((custom || !ModernCapsuleRelicFamily.TryCreate(model, preferences, out relic, preferGpu, numerical,
                includeOrdinary: !deferRelic)) && !deferRelic)
        {
            if (!custom && NeowReplayPlan.HasCapsule(model) &&
                model.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113)
                CapsuleRelicFamily.TryCreate(model, preferences, out relic, preferGpu, numerical);
            else RelicFamily.TryCreate(model, preferences, out relic, preferGpu, numerical);
        }
        if (deferRelic) RuntimeLog.TryBackgroundInfo("relicFilterUnavailable=true;scope=OrdinaryRelics;cause=TransformationContinuationRequiresExact;remainingQueryOwner=ProductionExact;matchClaimed=false");
        // Treasure is an independent bounded predicate. Ordinary-R failure must
        // not discard it or substitute an unrelated continuation.
        if (InitialRoomsPlan.TryCompileTreasure(model, numerical) is { } treasure)
            relic = InitialRoomsInvocation.Prepare(model, preferences, "R.Relic", treasure, relic, preferGpu);
        if (relic is not null) families.Add(relic);
        if (!deferReward && CombatRewardFamily.TryCreate(model, preferences, out var combat, preferGpu, numerical) && combat is not null)
            families.Add(combat);
        if (deferReward) RuntimeLog.TryBackgroundInfo("combatRewardFilterUnavailable=true;cause=TransformationContinuationRequiresExact;remainingQueryOwner=ProductionExact;matchClaimed=false");
        VariantOpeningFamily.TryPrepare(model, preferences, out var variant, preferGpu, numerical);
        if (variant is not null) families.Add(variant.Body);
        WorldFamily.TryCreate(model, preferences, out var world, preferGpu, numerical, variant?.Plan.CheckedPreparation);
        int coveredPrefix = variant?.Plan.UnknownPrefixCount ?? 0;
        if (coveredPrefix < Math.Max(model.Evaluation.FirstActUnknownEventPrefixCount, model.Evaluation.FirstActUnknownMonsterPrefixCount) &&
            InitialRoomsPlan.TryCompileUnknown(model, numerical) is { } unknown)
            world = InitialRoomsInvocation.Prepare(model, preferences, "W.World", unknown, world, preferGpu);
        if (world is not null) families.Add(world);
        if (AncientOptionFamily.TryCreate(model, preferences, out var ancient, preferGpu, numerical) && ancient is not null) families.Add(ancient);
        if (EventResultFamily.TryCreate(model, preferences, out var events, preferGpu, numerical) && events is not null) families.Add(events);
        if ((model.CompiledSearch.NormalizedQuery.StandardMaps.Count > 0 || model.CompiledSearch.NormalizedQuery.StandardMapRoutes.Count > 0 ||
            model.CompiledSearch.NormalizedQuery.ElitePrefixResearch is not null) &&
            model.ProfileId == RuntimeProfileId.Beta111 && StandardMapFamily.SupportsRequest(model.CompiledSearch) &&
            (!custom || query.CustomRun is { } config && !config.Has("BIG_GAME_HUNTER") && !config.Has("FLIGHT")))
            families.Add(StandardMapFamily.Prepare(model, preferences, preferGpu, preferGpuFloat64));
        // Preserve the registration fallback for unpriced scoped replay;
        // fixed-pool numerical T participates with its own local quote.
        if (transformation is not null && scopedTransformation) families.Add(transformation);
        RuntimeLog.TryBackgroundInfo($"searchStartup=true;phase=FamilyDescriptionsPrepared;elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F4};families={string.Join(',',families.Select(f=>f.FamilyId))};gpuResourcesCreated=false");
        return families;
    }
}
