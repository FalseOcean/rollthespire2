using System.Collections.Frozen;
using System.Collections.Immutable;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// Necessary options-only sieve: OR hypothetical Ancient rows within each Act,
/// AND across Acts. Actual Ancient appearance/row binding remains W/Exact truth.
/// All numerical option generation is delegated to the existing event-local core.
/// </summary>
internal sealed class AncientOptionFamilyPlan
{
    private readonly RolltheSpire2.Compatibility.RuntimeProfileId _profileId;
    private readonly ModelKey _characterKey;
    private readonly int _playerSlot, _playersCount;
    private readonly Beta109WorldGenerationSnapshot _generation;
    private readonly NeowSearchFilter _filter;
    private readonly ActBinding[] _acts;
    private sealed record NumericalRow(ushort AncientId, WorldFastActPlan Fast, AncientOptionDarvDraw? Darv);
    private sealed record ActBinding(int Act, ModelKey[] Keys, bool CoversPossibleOwners, bool Exact, NumericalRow[] NumericalRows);
    internal bool HasUsableAct => _acts.Any(act => act.CoversPossibleOwners && act.Keys.Length != 0);
    // Request-local static row inputs only; root-bound predictions are never cached.
    private readonly FrozenDictionary<(int Act, ModelKey Key), ReferenceRowBinding> _referenceRows;
    private sealed record ReferenceRowBinding(Beta109AncientEventContextSnapshot? Context,
        ImmutableArray<AncientSearchBranchCondition> Branches,
        ImmutableArray<ActModelKeySetFilter> OptionFilters,
        ImmutableArray<ActModelKeySetFilter> SeaGlassFilters,
        bool Unconditional, bool HasSeaGlassFilter);
    private readonly Dictionary<ModelKey, ushort> _ids = new(ModelKeyComparer.Instance);
    internal ushort PricingDenseId(ModelKey key) => _ids.TryGetValue(key, out ushort id) ? id : ushort.MaxValue;
    internal bool GpuSupported { get; }
    internal GpuNumericalVariant NumericalVariant { get; }
    internal string RuleRevision => _generation.RngSemantics == RolltheSpire2.Compatibility.RngSemanticProfileId.Modern113 ? ".Modern113" : "";
    internal GpuNumericRequirements GpuNumericRequirements => GpuSupported
        ? GpuIntegerNumerics.Requirements(NumericalVariant) : GpuNumericRequirements.None;
    internal string GpuPreparationIssue { get; }
    internal string GpuPreparationFailureDetail { get; } = "";
    internal delegate uint[][] GpuPacker(IReadOnlyList<Beta110GpuAncientOptionPreGateGate> gates, int scratchWords, int capacity);
    internal int Capacity { get; }
    internal int ScratchWords { get; }
    internal bool HasOnlyNumericalRows => _acts.All(act => act.Exact && act.Keys.Length > 0);
    internal int PricingReferenceRows => _acts.Where(a => !a.Exact).Sum(a => a.Keys.Length);
    internal WorldFastAncientOptionPlan? SingleOptionPlan { get; }
    internal IReadOnlyList<WorldFastAncientOptionPlan> OptionPlans { get; }
    internal IReadOnlyList<WorldFastAncientOptionPlan> CpuOptionPlans { get; }
    private readonly HashSet<WorldFastAncientOptionPlan> _trackedDarv = [];
    internal bool CpuTracksDarv(WorldFastAncientOptionPlan menu) => _trackedDarv.Contains(menu);
    internal string CpuMenuRevision => (CpuOptionPlans.Count == OptionPlans.Count ? "" : ".EligibleMenus.20261209.v1") +
        (_trackedDarv.Count == 0 ? "" : ".DarvGroupPositions.20261209.v1");
    internal bool UsesNumericalAct(int act) => _acts.Any(a => a.Act == act && a.Exact);
    internal string PricingSignature => string.Join('|', OptionPlans.Select(p =>
        $"{p.Generator}:s{p.MaxScratchCount}:" + string.Join(',', p.Pools.Select(pool => $"{pool.Role}={pool.Values.Length}"))));
    internal uint[][] Buffers { get; }
    internal FamilySurvivalProjection Survival { get; }
    internal AncientOptionFamilyPlan(SearchModel request, bool prepareGpu = true, GpuPacker? gpuPacker = null,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        NumericalVariant = numericalVariant;
        _profileId = request.ProfileId; _characterKey = request.CharacterKey;
        _playerSlot = request.Authority.PlayerSlotIndex; _playersCount = request.Authority.PlayersCount;
        _generation = request.Authority.WorldAuthority?.Beta109Generation ??
            throw new InvalidOperationException("A.OptionContextUnavailable");
        var e = request.Evaluation;
        _filter = NeowSearchFilter.Empty with
        {
            AncientBranchConditions = e.AncientBranchConditions,
            AncientOptionFilters = e.AncientOptionFilters,
            AncientSeaGlassTargetFilters = e.AncientSeaGlassTargetFilters,
            AncientOptionConditions = e.AncientOptionConditions
        };
        ushort Add(ModelKey key) { if (!_ids.TryGetValue(key, out var id)) { id = checked((ushort)_ids.Count); _ids.Add(key, id); } return id; }
        int[] acts = e.AncientBranchConditions.Where(b => b.OptionAny.Count > 0 || b.SeaGlassTargetAny.Count > 0).Select(b => b.Act)
            .Concat(e.AncientOptionFilters.Where(f => !f.IsEmpty).Select(f => f.Act))
            .Concat(e.AncientSeaGlassTargetFilters.Where(f => !f.IsEmpty).Select(f => f.Act)).Distinct().Order().ToArray();
        var compiled = new List<ActBinding>();
        var gates = new List<Beta110GpuAncientOptionPreGateGate>();
        var excludedCpuMenus = new HashSet<WorldFastAncientOptionPlan>();
        bool gpu = request.Authority.PlayerSlotIndex >= 0 && request.Authority.PlayerSlotIndex < request.Authority.PlayersCount;
        foreach (int act in acts)
        {
            var branches = e.AncientBranchConditions.Where(b => b.Act == act).ToArray();
            bool legacy = e.AncientOptionFilters.Any(f => f.Act == act && !f.IsEmpty) || e.AncientSeaGlassTargetFilters.Any(f => f.Act == act && !f.IsEmpty);
            ModelKey[] possible = _generation.AncientEventContexts.Where(c => c.Act == act).Select(c => c.AncientKey).Distinct().ToArray();
            ModelKey[] keys = branches.Length > 0 ? branches.Select(b => b.AncientKey).Distinct().ToArray() : possible;
            if (branches.Length == 0 && !CoversPossibleOwners(_generation, act, possible))
            {
                // An unobserved owner could offer the requested item. Other acts
                // still compile their CPU and GPU predicates independently.
                compiled.Add(new(act, keys, false, false, []));
                continue;
            }
            foreach (var key in keys.Concat(possible)) Add(key);
            var c = Beta110AncientOptionFastPlanCompiler.Compile(_generation, _filter, act, keys, Add, _ids, request.Authority.PlayerSlotIndex);
            var fast = new WorldFastActPlan(act, 0, 0, 0, 0, [], 0, [], [], [], [], [], [], [], [], [], [], [],
                c.Plans, c.BranchPredicates, c.LegacyOptionPredicates, c.LegacySeaGlassPredicates, []);
            bool exact = c.AncientOptionExactOnlyPredicateCount == 0 && c.SeaGlassExactOnlyPredicateCount == 0;
            // Exact counters alone do not establish the provider's full row
            // contract. Legacy options additionally prove every hypothetical row;
            // SeaGlass target obligations retain their canonical reference path.
            bool legacyOptionsExact = legacy && exact && CanUseLegacyOptions(act, keys, fast);
            bool numerical = exact && (!legacy || legacyOptionsExact);
            var rows = new List<NumericalRow>();
            if (numerical) foreach (var key in keys)
            {
                ushort id = _ids[key];
                var row = fast with {
                    AncientOptionPlans = fast.AncientOptionPlans.Where(p => p.AncientId == id).ToArray(),
                    AncientBranchOptionPredicates = fast.AncientBranchOptionPredicates.Where(p => p.AncientId == id).ToArray()
                };
                AncientOptionDarvDraw? draw = null;
                if (row.AncientOptionPlans is [var menu])
                {
                    if (!CanSupplyRequestedOptions(row, menu))
                    {
                        excludedCpuMenus.Add(menu);
                        continue;
                    }
                    draw = AncientOptionDarvDraw.Compile(row, menu);
                    if (draw is not null) _trackedDarv.Add(menu);
                }
                rows.Add(new(id, row, draw));
            }
            compiled.Add(new(act, keys, true, numerical, rows.ToArray()));
            gpu &= exact;
            foreach (var key in keys)
            {
                var rowPredicates = c.BranchPredicates.Where(b => b.AncientId == _ids[key]).ToArray();
                if (rowPredicates.Length == 0) rowPredicates = [new(_ids[key], [], [], false, false, false, false)];
                var plan = c.Plans.FirstOrDefault(p => p.AncientId == _ids[key]);
                if (legacy && plan is null) gpu = false;
                foreach (var branch in rowPredicates)
                    gates.Add(new(act, branch.AncientId, fast, plan, branch, branch.HasOptionCondition, branch.HasSeaGlassCondition));
            }
        }
        _acts = compiled.ToArray();
        var referenceRows = new Dictionary<(int Act, ModelKey Key), ReferenceRowBinding>();
        foreach (var act in _acts)
        {
            var optionFilters = _filter.AncientOptionFilters.Where(f => f.Act == act.Act).ToImmutableArray();
            var seaFilters = _filter.AncientSeaGlassTargetFilters.Where(f => f.Act == act.Act).ToImmutableArray();
            bool hasOptions = optionFilters.Any(f => !f.IsEmpty), hasSea = seaFilters.Any(f => !f.IsEmpty);
            foreach (var key in act.Keys)
            {
                var branches = _filter.AncientBranchConditions.Where(b => b.Act == act.Act && b.AncientKey == key).ToImmutableArray();
                var context = MenuFor(_generation, act.Act, key, _playerSlot);
                referenceRows.Add((act.Act, key), new(context, branches, optionFilters, seaFilters,
                    branches.Any(b => b is { OptionAny.Count: 0, SeaGlassTargetAny.Count: 0 }) && !hasOptions && !hasSea, hasSea));
            }
        }
        _referenceRows = referenceRows.ToFrozenDictionary();
        SingleOptionPlan = gates.Count == 1 ? gates[0].OptionPlan : null;
        OptionPlans = gates.Where(g => g.OptionPlan is not null).Select(g => g.OptionPlan!).ToArray();
        CpuOptionPlans = excludedCpuMenus.Count == 0 ? OptionPlans : OptionPlans.Where(p => !excludedCpuMenus.Contains(p)).ToArray();
        ScratchWords = Math.Max(1, gates.Where(g => g.OptionPlan != null).Select(g => g.OptionPlan!.MaxScratchCount).DefaultIfEmpty(1).Max());
        Capacity = Math.Min(1 << 20, Math.Max(64, (32 * 1024 * 1024 / 4 / ScratchWords / 64) * 64));
        // CPU predicates and their projections are complete before optional GPU packing.
        Survival = FamilyAuxiliaryEvidence.Read("A.AncientOption", "InitialSurvival", () =>
            _acts is [{ CoversPossibleOwners: true, Exact: true } act] &&
            !e.AncientBranchConditions.Any(b => b.Act == act.Act) && !e.AncientSeaGlassTargetFilters.Any(f => !f.IsEmpty)
                ? AncientOptionPhysicalPricing.ResolveUnscopedOffer(request, act.Act, act.Keys)
                : AncientOptionPhysicalPricing.ResolveSurvival(request),
            FamilySurvivalProjection.Unresolved("A.AncientOption", "AuxiliarySurvivalFailed"), request.SnapshotFingerprint);
        Buffers = [];
        GpuPreparationIssue = !prepareGpu ? "CpuReferenceSelected" : !gpu || gates.Count == 0 ? "GpuPredicateNotAdmitted" : "";
        if (!prepareGpu || !gpu || gates.Count == 0) return;
        try
        {
            Buffers = (gpuPacker ?? PackGpu)(gates, ScratchWords, Capacity);
            GpuSupported = true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            GpuPreparationIssue = "GpuPlanConstructionFailed";
            GpuPreparationFailureDetail = ex.ToString();
            RolltheSpire2.Bootstrap.RuntimeLog.TryBackgroundWarning("ancientGpuPreparationFailed=true;selected=CpuEventLocal;scope=A.AncientOption;exceptionJson=" + RolltheSpire2.Bootstrap.RuntimeLog.SafeJson(ex.ToString()));
        }
    }
    private static uint[][] PackGpu(IReadOnlyList<Beta110GpuAncientOptionPreGateGate> gates, int scratchWords, int capacity)
    {
        AncientOptionGpuPacking.Pack(gates, scratchWords, capacity,
            out var meta, out var gm, out var plans, out var pools, out var poolIds, out var others, out var bp, out var bi);
        return [meta, gm, plans, pools, poolIds, others, bp, bi];
    }
    // A menu's RNG and draw order are local. To reject an unscoped option we
    // only need an upper bound on who may arrive, independent of assignment,
    // draw order, encounter history, or whether the identity itself is known.
    private static bool CoversPossibleOwners(Beta109WorldGenerationSnapshot generation, int act, ModelKey[] observed)
    {
        if (act == 1) return observed.Contains(new ModelKey("EVENT", "NEOW"));
        var shared = generation.SharedAncientCatalogExact ? generation.SharedAncients :
            generation.AllSharedAncientCatalogExact ? generation.AllSharedAncients : null;
        if (shared is null || !shared.All(observed.Contains)) return false;
        var group = generation.ActSelectionGroups.FirstOrDefault(g => g.Act == act);
        if (group is not { EligibilityAndOrderExact: true, EligibleActsInSourceOrder.Count: > 0 }) return false;
        foreach (var variant in group.EligibleActsInSourceOrder)
        {
            var catalog = generation.OrderedActCatalog.FirstOrDefault(row => row.Act == act && row.ActKey == variant);
            if (catalog is null || !(catalog.UnlockedAncientOrderExact ?? catalog.UnlockFilteringExact) ||
                !catalog.OrderedAncients.All(observed.Contains)) return false;
        }
        return true;
    }

    internal static bool CouldPreviouslyRejectIncompleteAncientSet(SearchModel model)
    {
        if (model.CompiledSearch.Context.Party is { } party)
            return model.CompiledSearch.PlayerSearches.Take(party.Players.Count)
                .Where(player => player.NormalizedQuery.LegacyWorld.AncientOptionFilters.Count != 0 ||
                    player.NormalizedQuery.LegacyWorld.AncientSeaGlassTargetFilters.Count != 0)
                .Any(player => CouldPreviouslyRejectIncompleteAncientSet(SearchPreparationCompiler.ForPlayer(model, player)));
        if (model.Authority.WorldAuthority?.Beta109Generation is not { } generation) return false;
        var evaluation = model.Evaluation;
        return evaluation.AncientOptionFilters.Concat(evaluation.AncientSeaGlassTargetFilters)
            .Where(row => !row.IsEmpty).Select(row => row.Act).Distinct().Any(act =>
            {
                if (evaluation.AncientBranchConditions.Any(branch => branch.Act == act)) return false;
                var observed = generation.AncientEventContexts.Where(row => row.Act == act).Select(row => row.AncientKey).Distinct().ToArray();
                if (observed.Length == 0 || CoversPossibleOwners(generation, act, observed)) return false;
                // Sea Glass refines an offer only when it is present. A non-Orobas
                // alternative already kept a target-only request. A missing slot's
                // menu likewise retained the old CPU row and disabled legacy GPU.
                if (!evaluation.AncientOptionFilters.Any(row => row.Act == act && !row.IsEmpty) &&
                    observed.Any(key => key != new ModelKey("EVENT", "OROBAS"))) return false;
                return observed.All(key => MenuFor(generation, act, key, model.Authority.PlayerSlotIndex) is
                    { Catalog: not null, EventIdEntry.Length: > 0, EventRngRootExact: true,
                        HookDecision: not Beta109HookDecision.Unknown });
            });
    }

    private static Beta109AncientEventContextSnapshot? MenuFor(Beta109WorldGenerationSnapshot generation,
        int act, ModelKey key, int slot) =>
        generation.AncientEventContexts.FirstOrDefault(c => c.Act == act && c.AncientKey == key && c.PlayerSlot == slot)
        ?? generation.AncientEventContexts.FirstOrDefault(c => c.Act == act && c.AncientKey == key && c.IsShared);

    private bool CanUseLegacyOptions(int act, ModelKey[] keys, WorldFastActPlan fast)
    {
        int optionCount = _filter.AncientOptionFilters.Count(f => f.Act == act && !f.IsEmpty);
        if (optionCount == 0 || keys.Length == 0 || fast.AncientOptionPredicates.Length != optionCount ||
            _generation.Profile != _profileId || _playerSlot < 0 ||
            _playerSlot >= _playersCount ||
            _filter.AncientSeaGlassTargetFilters.Any(f => f.Act == act && !f.IsEmpty) ||
            _filter.AncientBranchConditions.Any(b => b.Act == act && b.SeaGlassTargetAny.Count > 0)) return false;
        foreach (var key in keys)
        {
            var context = MenuFor(_generation, act, key, _playerSlot);
            // These provider checks precede generation and identity precision.
            // The existing compiler separately proves generator/catalog/pool,
            // hook, modifier, context and RNG-root authority for the same row.
            if (context is null || context.CharacterKey != _characterKey ||
                context.Catalog is null || !key.IsValid ||
                !string.Equals(context.EventIdEntry, context.Catalog.EventIdEntry, StringComparison.Ordinal) ||
                !fast.AncientOptionPlans.Any(p => p.AncientId == _ids[key] && p.IsExact)) return false;
        }
        return true;
    }
    private static bool CanSupplyRequestedOptions(WorldFastActPlan row, WorldFastAncientOptionPlan menu)
    {
        // Every visible option in an exact numerical generator comes from its
        // captured pools, including a hook's Proceed and Darv's Dusty Tome.
        // A Sea Glass target is a different observation and is never tested here.
        var available = menu.Pools.SelectMany(p => p.Values).ToHashSet();
        foreach (var condition in row.AncientOptionPredicates)
            if (condition.AlwaysReject || condition.All.Any(id => !available.Contains(id)) ||
                condition.Any.Length > 0 && !condition.Any.Any(available.Contains)) return false;
        return row.AncientBranchOptionPredicates.Length == 0 || row.AncientBranchOptionPredicates.Any(branch =>
            !branch.OptionAlwaysReject && (branch.OptionAny.Length == 0 || branch.OptionAny.Any(available.Contains)));
    }

    internal bool Matches(ulong root) => MatchesObserved(root, null);
    internal bool MatchesObserved(ulong root, Action<int, ModelKey?, string>? onUnresolved)
    {
        foreach (var act in _acts)
        {
            if (!act.CoversPossibleOwners)
            {
                ReferenceUnresolved(act.Act, null, "A.AncientCandidateSetIncomplete", onUnresolved);
                continue;
            }
            if (act.Keys.Length == 0)
            {
                ReferenceUnresolved(act.Act, null, "A.ReferenceActContextsMissing", onUnresolved: onUnresolved);
                continue;
            }
            bool pass = false;
            if (act.Exact)
            {
                foreach (var row in act.NumericalRows)
                {
                    if (row.Darv is { } draw)
                    {
                        if (draw.Matches(root)) { pass = true; break; }
                        continue;
                    }
                    var result = Beta110AncientOptionFastStage.Evaluate(root, row.AncientId, row.Fast);
                    if (result.Evaluation == WorldFastAncientOptionEvaluation.ConservativeKeep)
                        throw new InvalidOperationException("A.CompiledExactProjectionFailed");
                    pass = result.Evaluation != WorldFastAncientOptionEvaluation.Reject;
                    if (pass) break;
                }
            }
            else foreach (var key in act.Keys)
            {
                pass = ReferenceRow(root, act.Act, key, onUnresolved: onUnresolved) != SearchDisposition.NoMatch;
                if (pass) break;
            }
            if (!pass) return false;
        }
        return true;
    }
    internal bool Reference(ulong root) => ReferenceDisposition(root) != SearchDisposition.NoMatch;
    internal SearchDisposition ReferenceDisposition(ulong root)
    {
        bool unresolved = false;
        foreach (var act in _acts)
        {
            if (act.Keys.Length == 0) { unresolved = true; continue; }
            bool matched = false, rowUnresolved = false;
            foreach (var key in act.Keys)
            {
                var disposition = ReferenceRow(root, act.Act, key);
                if (disposition == SearchDisposition.Match) { matched = true; break; }
                rowUnresolved |= disposition != SearchDisposition.NoMatch;
            }
            if (!matched && !rowUnresolved && act.CoversPossibleOwners) return SearchDisposition.NoMatch;
            unresolved |= !matched;
        }
        return unresolved ? SearchDisposition.Unknown : SearchDisposition.Match;
    }
    private SearchDisposition ReferenceRow(ulong root, int act, ModelKey key, Action<int, ModelKey?, string>? onUnresolved = null)
    {
        var row = _referenceRows[(act, key)];
        var branches = row.Branches;
        if (row.Unconditional) return SearchDisposition.Match;
        var context = row.Context;
        if (context is null) return Unresolved("A.ReferenceContextMissing");
        // Options start a fresh EventModel-local RNG. Preserve captured immutable
        // eligibility/shared assignment, derive only this hypothetical arrival root.
        var snapshot = _generation with
        {
            RunSeedRoot = root,
            AncientEventContexts = [context with {
            EventRngRoot=Beta109WorldRng.DeriveEventLocalSeed(root,context.PlayerSlot,context.IsShared,context.EventIdEntry)}]
        };
        var prediction = Beta109AncientOptionProvider.PredictEventLocal(snapshot, act, key, _playerSlot,
            _characterKey, _filter.AncientOptionConditions);
        SearchDisposition Options(ModelKeySetFilter keys) =>
            QueryKeySetPredicate.MatchVisibleAncientOptions(prediction.EvaluationStatus, prediction.Options, keys);
        bool allOptionsKnown = prediction.EvaluationStatus is (AncientOptionsEvaluationStatus.EvaluatedNonEmpty or
            AncientOptionsEvaluationStatus.EvaluatedKnownEmpty or AncientOptionsEvaluationStatus.EvaluatedLocked) &&
            prediction.Options.All(o => o.OptionPrecision == PredictionPrecision.Exact);
        var sea = prediction.Options.FirstOrDefault(o => o.IsVisible && o.OptionPrecision == PredictionPrecision.Exact &&
            o.OptionKey.Entry == "SEA_GLASS");
        bool branchMatched = branches.Length == 0, branchUnresolved = false, branchTargetUnresolved = false;
        foreach (var branch in branches)
        {
            if (branch.OptionAny.Count > 0)
            {
                var disposition = Options(new(branch.OptionAny, [], []));
                if (disposition == SearchDisposition.NoMatch) continue;
                if (disposition == SearchDisposition.Unknown) { branchUnresolved = true; continue; }
            }
            if (branch.SeaGlassTargetAny.Count > 0)
            {
                if (sea is null) { branchUnresolved |= !allOptionsKnown; continue; }
                if (sea.CharacterTarget is not { Precision: PredictionPrecision.Exact, CharacterKey: { } target })
                { branchUnresolved = branchTargetUnresolved = true; continue; }
                if (!branch.SeaGlassTargetAny.Contains(target)) continue;
            }
            branchMatched = true;
            break;
        }
        if (!branchMatched && !branchUnresolved) return SearchDisposition.NoMatch;
        bool filtersUnresolved = false;
        foreach (var filter in row.OptionFilters)
        {
            var disposition = Options(filter.Keys);
            if (disposition == SearchDisposition.NoMatch) return SearchDisposition.NoMatch;
            filtersUnresolved |= disposition == SearchDisposition.Unknown;
        }
        if (sea is null && row.HasSeaGlassFilter && !allOptionsKnown) filtersUnresolved = true;
        if (sea is not null && row.HasSeaGlassFilter)
        {
            if (sea.CharacterTarget is not { Precision: PredictionPrecision.Exact, CharacterKey: { } target })
                return Unresolved("A.SeaGlassTargetNotExact:" + sea.CharacterTarget?.IssueCode);
            if (!row.SeaGlassFilters.All(f => QueryKeySetPredicate.MatchesKeySet([target], f.Keys))) return SearchDisposition.NoMatch;
        }
        if (!branchMatched && branchTargetUnresolved)
            return Unresolved("A.SeaGlassTargetNotExact:" + sea!.CharacterTarget?.IssueCode);
        return branchMatched && !filtersUnresolved ? SearchDisposition.Match : Unresolved("A.ReferenceNotExact:" + prediction.IssueCode);

        SearchDisposition Unresolved(string cause) => ReferenceUnresolved(act, key, cause, onUnresolved);
    }
    private static SearchDisposition ReferenceUnresolved(int act, ModelKey? key, string cause,
        Action<int, ModelKey?, string>? onUnresolved)
    {
        // A missing reference only keeps this candidate for final model judgment.
        // Notification deduplication belongs to the selected execution lifetime.
        onUnresolved?.Invoke(act, key, cause);
        return SearchDisposition.Unknown;
    }
    internal string ShaderSource()
    {
        string donor = FamilyGpuComputeUtility.LoadEmbeddedShader("Beta110GpuAncientOptionPreGateP3A.comp.glsl");
        string numerical = donor[donor.IndexOf("struct RngState", StringComparison.Ordinal)..donor.IndexOf("void main()", StringComparison.Ordinal)];
        if (_generation.RngSemantics == RolltheSpire2.Compatibility.RngSemanticProfileId.Modern113)
            numerical = "#define RT2_A_MODERN113 1\n" + numerical;
        string source = FamilyGpuComputeUtility.LoadEmbeddedShader("AncientOptionFamily.comp.glsl").Replace("/*__DONOR__*/", numerical, StringComparison.Ordinal);
        if (NumericalVariant == GpuNumericalVariant.NativeFloat64) return source;
        if (NumericalVariant != GpuNumericalVariant.IntegerRne) throw new InvalidOperationException("A.UnknownGpuNumericalVariant");
        source = GpuIntegerNumerics.NormalizeLines(source);
        const string native = "double next_double(inout RngState r){return double(next_u64(r)>>11u)*1.1102230246251565e-16lf;}\n" +
            "float next_float(inout RngState r){return float(next_double(r));}\n" +
            "uint next_int(inout RngState r,uint bound){return uint(next_double(r)*double(bound));}";
        string integer = GpuIntegerNumerics.NextIntSource + "\n" + GpuIntegerNumerics.UnitFloatSource + "\n" +
            "float next_float(inout RngState r){uint64_t draw=next_u64(r);return rt2_next_float_from_words_u32(uvec2(uint(draw),uint(draw>>32u)));}\n" +
            "uint next_int(inout RngState r,uint bound){uint64_t draw=next_u64(r);return rt2_next_int_rne_raw32(uint(draw),uint(draw>>32u),bound);}";
        source = GpuIntegerNumerics.ReplaceUnique(source, native, integer, "A");
        return GpuIntegerNumerics.RequireNoFloat64(GpuIntegerNumerics.RemoveFloat64Extension(source, "A"), "A");
    }
}
