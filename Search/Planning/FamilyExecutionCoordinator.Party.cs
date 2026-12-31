using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

public static partial class FamilyExecutionCoordinator
{
    private delegate bool CreateFamily(SearchModel model, out FilterBodyDescription? body);

    private static FamilyExecutionPlan PlanParty(PreparedSearch request, IReadOnlyList<FilterBodyDescription> registered) =>
        request.RunOptions.ManualFamilyOrder is { Count: > 0 } manual
            ? FamilyPlanner.InManualOrder(registered, registered, manual)
            : FamilyPlanner.PlanSimple(registered, includeCpuAlternatives: true, source: request.CandidateSource);

    private static IReadOnlyList<FilterBodyDescription> CreatePartyFamilies(SearchModel model,
        FilterExecutionPreferences preferences, bool gpu, bool gpuFloat64, bool gpuInt64, bool custom)
    {
        var result = new List<FilterBodyDescription>();
        var numerical = gpuFloat64 ? GpuNumericalVariant.NativeFloat64 : GpuNumericalVariant.IntegerRne;
        var unavailable = UnavailableNumerics(gpuFloat64, gpuInt64);
        if (!custom && NeowFamily.TryCreateParty(model, preferences, out var neow, gpu,
            gpuPlanFactory: gpu && !gpuFloat64 ? NeowFamilyGpuPlan.TryCreateIntegerUnitFloat : null) && neow is not null)
            result.Add(neow);
        var children = model.CompiledSearch.PlayerSearches.Select(p => SearchPreparationCompiler.ForPlayer(model, p)).ToArray();
        // The ordinary GPU reward body cannot replay the full unpinned menu.
        // For a reward-only party use the seat-aware CPU filter on either device.
        // Missing proofs still go to the whole-party evaluator.
        if (!custom && !preferences.SkipExactValidation && CombatRewardFamily.PlainPartyRewards(model))
            return CombatRewardFamily.PartyRewardFilters(model, children, preferences);
        Add(CreateShop);
        Add(CreateOrdinaryShelf);
        Add(CreatePotions);
        Add(CreateRelic);
        var arrivals = new Dictionary<int, (int? Niche, int? Potions)>();
        bool hasCombat = children.Any(c => c.CompiledSearch.NormalizedQuery.HasCombatRewardConstraints);
        int? niche = 0, potions = 0;
        foreach (var child in children.Take(model.CompiledSearch.Context.Party!.Players.Count))
        {
            arrivals[child.Authority.PlayerSlotIndex] = (niche, potions);
            if (child.CombatRewardRoutePolicy.ExactPolicy == CombatRewardExactRoutePolicy.UnpinnedVerifyAnyRealRoute)
            {
                // Which opening this seat takes is decided by the whole-table witness.
                niche = potions = null;
                continue;
            }
            if (!hasCombat || child.CompiledSearch.NormalizedQuery.OpeningRoute is null) continue;
            try
            {
                var advance = NeowFamily.PartyInitial.SharedAdvance(child, NeowReplayPlan.Compile(child, false));
                niche = niche.HasValue && advance.Niche.HasValue ? niche.Value + advance.Niche.Value : null;
                potions = potions.HasValue && advance.Potions.HasValue ? potions.Value + advance.Potions.Value : null;
            }
            catch (InvalidOperationException error)
            {
                niche = potions = null;
                RuntimeLog.TryBackgroundInfo($"partyOpeningPrefixUnresolved=true;slot={child.Authority.PlayerSlotIndex};reason={error.Message};owner=WholeTableExact");
            }
        }
        Add(CreateCombat);
        VariantOpeningFamily.TryPrepare(model, preferences, out var variant, gpu, numerical);
        if (variant is not null) result.Add(variant.Body);
        Add(CreateWorld, sharedOnly: true);
        Add(CreateAncient);
        if (!custom) Add(CreateTransformation);
        Add(CreateEvents);
        RuntimeLog.TryBackgroundInfo($"partyFamilyRegistration=true;familyMajor=true;families={string.Join(',', result.Select(f => f.FamilyId))};gpuAvailable={gpu};cost=FamilyOwnedStageProjection");
        return result;

        bool CreateShop(SearchModel child, out FilterBodyDescription? body) =>
            MerchantShopColorlessFamily.TryCreate(child, preferences, out body, gpu);
        bool CreateOrdinaryShelf(SearchModel child, out FilterBodyDescription? body)
        {
            body = child.CompiledSearch.NormalizedQuery.MerchantRelicConditions.Count > 0
                ? NormalMerchantShelfFilter.TryPrepare(child, preferences, preferGpu: false) : null;
            return body is not null;
        }
        bool CreatePotions(SearchModel child, out FilterBodyDescription? body)
        {
            body = MerchantPotionFilter.TryPrepare(child, preferences);
            return body is not null;
        }
        bool CreateRelic(SearchModel child, out FilterBodyDescription? body)
        {
            if (!custom && ModernCapsuleRelicFamily.TryCreate(child, preferences, out body, gpu, numerical)) return true;
            return !custom && NeowReplayPlan.HasCapsule(child) &&
                child.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113
                ? CapsuleRelicFamily.TryCreate(child, preferences, out body, gpu, numerical)
                : RelicFamily.TryCreate(child, preferences, out body, gpu, numerical);
        }
        bool CreateAncient(SearchModel child, out FilterBodyDescription? body) =>
            AncientOptionFamily.TryCreate(child, preferences, out body, gpu, numerical);
        bool CreateTransformation(SearchModel child, out FilterBodyDescription? body)
        {
            body = null;
            return child.Evaluation.TransformationAggregate is { IsAncientOnly: true } &&
                TransformationAggregateFamily.TryCreate(child, preferences, out body, gpu, numerical);
        }
        bool CreateWorld(SearchModel child, out FilterBodyDescription? body) =>
            WorldFamily.TryCreate(child, preferences, out body, gpu, numerical, variant?.Plan.CheckedPreparation);
        bool CreateEvents(SearchModel child, out FilterBodyDescription? body) =>
            EventResultFamily.TryCreate(child, preferences, out body, gpu, numerical);
        bool CreateCombat(SearchModel child, out FilterBodyDescription? body)
        {
            var arrival = arrivals[child.Authority.PlayerSlotIndex];
            bool admitted = CombatRewardFamily.TryCreateParty(child, preferences, arrival.Niche, arrival.Potions,
                out body, gpu, numerical);
            if (!admitted && child.CompiledSearch.NormalizedQuery.HasCombatRewardConstraints)
                RuntimeLog.TryBackgroundInfo($"partyCombatRemainder=true;slot={child.Authority.PlayerSlotIndex};reason=UnsupportedProfileContextOrOpeningIdentity;owner=WholeTableExact");
            return admitted;
        }
        void Add(CreateFamily create, bool sharedOnly = false)
        {
            var stages = new List<PartyFilterStage>();
            foreach (var child in sharedOnly ? children.TakeLast(1) : children)
            {
                if (!create(child, out var body) || body is null) continue;
                if (!gpu || unavailable != GpuNumericRequirements.None && !RunsWith(body, unavailable))
                {
                    var cpu = body.CpuAlternatives.FirstOrDefault(candidate => candidate.CpuWorkers == Math.Clamp(preferences.WorkerCount, 1, 32))
                        ?? body.CpuAlternatives.FirstOrDefault();
                    if (cpu is not null) body = cpu;
                    else if (body.UsesGpu)
                    {
                        if (!gpu) throw new InvalidOperationException("Party.CpuRealizationMissing:" + body.FamilyId);
                        RuntimeLog.TryBackgroundWarning($"partyFilterNumericUnavailable=true;family={body.FamilyId};" +
                            $"slot={child.Authority.PlayerSlotIndex};requirements={body.NumericRequirements};remainingQueryOwner=ProductionExact");
                        continue;
                    }
                }
                stages.Add(new(child.Authority.PlayerSlotIndex, body));
            }
            if (stages.Count > 0) result.Add(PartyFamily.Prepare(model, preferences, stages));
        }
    }
}
