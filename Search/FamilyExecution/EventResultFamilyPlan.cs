using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// Canonical event-result facts are root-local, independent of W occurrence.
/// Shared Trash Grab/Dive facts retain their joint probability; distinct event
/// groups use the existing assumed-independent probability model, not runtime ratios.
/// </summary>
internal sealed partial class EventResultFamilyPlan
{
    internal int Capacity { get; } = 1 << 20;
    internal SearchCandidateSource.RequiredPair? RequiredPair { get; init; }
    internal Func<ulong, bool> WithPair(Func<ulong, bool> predicate) => RequiredPair?.Before(predicate) ?? predicate;

    internal EventResultSearchCondition[] Conditions { get; }
    internal Beta111EventResultAuthority Authority { get; }
    internal int PlayerSlot { get; }
    internal bool NumericalSupported { get; }
    internal bool GpuSupported { get; }
    internal GpuNumericalVariant NumericalVariant { get; }
    internal double? TransformIntervalSecondDrawReach { get; }
    internal double? CpuTwoDrawReach { get; }
    internal bool UsesTransformIntervals => TransformIntervalSecondDrawReach.HasValue;
    internal uint TransformIntervalPrefix => UsesTransformIntervals ? _morphic[0]!.Prefix : 0;
    internal GpuNumericRequirements GpuNumericRequirements => GpuSupported
        ? GpuIntegerNumerics.Requirements(NumericalVariant) : GpuNumericRequirements.None;
    internal string GpuPreparationFailureDetail { get; } = "";
    internal uint[][] Buffers { get; }
    internal FamilySurvivalProjection Survival { get; }
    internal bool HasMorphic => _morphic.Length > 0;
    internal bool HasLocalOpportunities => _localOpportunities.Length > 0;
    internal bool HasNewWhitelist => Conditions.Any(c => c.Kind > EventResultConditionKind.MorphicGroveGroupInitialBasicsContains);
    private readonly MorphicGroveContainsPlan?[] _morphic;
    private readonly (EventResultSearchCondition Condition, EventResultNumericPredicate.RelicOffer? Relic)[] _localOpportunities;
    private readonly EventResultSearchCondition[] _ordinary;
    private readonly EventResultNumericPredicate.Compiled _ordinaryNumeric;
    // A necessary first draw can restrict the source. Replacing this
    // entire family additionally requires all its fast work to be covered.
    // Other obligations (e.g. Crystal Sphere) stay on the Exact request.
    private IEnumerable<(FamilyFirstDraw Draw, int Covered, MorphicGroveContainsPlan? Transform)> InitialDraws()
    {
        foreach (var transform in _morphic)
            if (transform?.FirstDraw() is { } draw)
                yield return (draw with { UsesStandaloneTransformInterval = UsesTransformIntervals },
                    transform.DrawCount == 1 ? 1 : 0, transform);
        foreach (var (draw, count) in _ordinaryNumeric.InitialDraws(PlayerSlot))
            yield return (draw, count, null);
        foreach (var (_, relic) in _localOpportunities)
            if (relic?.FirstDraw(Authority.UsesChildShuffle) is { } draw)
                yield return (draw, 1, null);
    }

    internal void OfferDraws(SearchCandidateSource.Draws draws)
    {
        foreach (var (draw, _, transform) in InitialDraws())
            draws.Require(draw.StreamOffset, draw.AcceptedRanks, pairs: transform?.Pairs(),
                original: transform is not null, relativeCost: transform is not null ? 1.12 : 1.5);
    }

    internal FamilyFirstDraw? CompileFirstDraw()
    {
        if (!NumericalSupported) return null;
        foreach (var (draw, covered, _) in InitialDraws())
            if (covered == Conditions.Length) return draw;
        return null;
    }

    internal EventResultFamilyPlan(SearchModel request, bool prepareGpu = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        NumericalVariant = numericalVariant;
        Authority = Beta111EventResultAuthority.From(request.Authority);
        bool clearsBasics = CustomWorldRules.ClearsDeck(request.CompiledSearch.Context.AppliedCustomRun);
        Conditions = request.Evaluation.EventResultConditions.Where(c =>
            (!clearsBasics || !EventResultTransformSemantics.IsTransform(c.Kind)) &&
            EventOpportunitySemantics.FilterRemainder(c.Kind, Authority.ProfileId, Authority.RngSemantics) is null)
            .Distinct().ToArray();
        PlayerSlot = request.Authority.PlayerSlotIndex;
        _localOpportunities = Conditions.Where(c => EventOpportunitySemantics.IsEventLocalOpportunity(c.Kind))
            .Select(c => (c, EventResultNumericPredicate.RelicOffer.Compile(c, PlayerSlot))).ToArray();
        _ordinary = Conditions.Where(c => !EventResultTransformSemantics.IsTransform(c.Kind) &&
            !EventOpportunitySemantics.IsEventLocalOpportunity(c.Kind)).ToArray();
        var morphic = Conditions.Where(c => EventResultTransformSemantics.IsTransform(c.Kind)).ToArray();
        foreach (var c in morphic) MorphicGrovePredictor.ValidateAuthority(request.Detection, request.Authority, c.MorphicGroveScenario!);
        _morphic = morphic.Select(MorphicGroveContainsPlan.Compile).ToArray();
        _ordinaryNumeric = new(_ordinary, Authority);
        bool numericalSupported = _ordinaryNumeric.CanReject &&
            PlayerSlot >= 0 && PlayerSlot < request.Authority.PlayersCount &&
            (!HasMorphic || _morphic.All(p => p is not null)) &&
            Conditions.All(c => Enum.IsDefined(c.Kind)) &&
            (!Conditions.Any(c => c.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor) ||
             Authority.ColorfulPoolAuthorityExact && Authority.OwnerCharacterKey.IsValid);
        NumericalSupported = numericalSupported;
        if (numericalSupported && Authority.UsesChildShuffle && Conditions.Length == 1 &&
            _morphic is [{ Prefix: 0, DrawCount: 2 } transform])
            CpuTwoDrawReach = transform.SecondDrawReach();
        Buffers = [];
        if (prepareGpu && numericalSupported && Conditions.Length != 0)
        {
            try
            {
                var meta = PackGpu(out var colors);
                if (Conditions.Length == 1 && _morphic is [{ Prefix: <= 2 } sole] &&
                    TryPackTransformIntervals(sole, out var intervals))
                {
                    colors = intervals;
                    TransformIntervalSecondDrawReach = CpuTwoDrawReach ?? sole.SecondDrawReach();
                }
                Buffers = [meta, colors];
                GpuSupported = true;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                GpuPreparationFailureDetail = ex.ToString();
                RolltheSpire2.Bootstrap.RuntimeLog.TryBackgroundWarning("eventResultGpuPreparationFailed=true;selected=CpuEventLocal;exceptionJson=" + RolltheSpire2.Bootstrap.RuntimeLog.SafeJson(ex.ToString()));
            }
        }
        Survival = FamilyAuxiliaryEvidence.Read("E.EventResult", "InitialSurvival", () =>
        {
            var model = SearchSelectivityInput.From(request);
            var estimate = EventResultProbabilityEstimator.EstimateBlock(model, Conditions, out string issue);
            return numericalSupported && estimate is { IsPriced: true, Probability: { } p }
                ? FamilySurvivalProjection.Resolved("E.EventResult", p, estimate.EvidenceCode)
                : FamilySurvivalProjection.Unresolved("E.EventResult", "EventResultJointModelUnavailable:" + issue);
        }, FamilySurvivalProjection.Unresolved("E.EventResult", "AuxiliarySurvivalFailed"), request.SnapshotFingerprint);
    }
    internal Func<ulong, bool> NumericalMatcher =>
        Conditions.Length == 1 && !HasLocalOpportunities && _morphic is [{ } sole] ? sole.Matches : Matches;
    internal bool Matches(ulong root) => MatchesObserved(root, null);
    internal bool MatchesObserved(ulong root, Action<EventResultConditionKind, string>? onUnresolved)
    {
        if (NumericalSupported)
            foreach (var (condition, relic) in _localOpportunities)
                if (!(relic?.Matches(root, Authority.UsesChildShuffle) ??
                    EventOpportunitySemantics.Matches(root, PlayerSlot, Authority.RngSemantics, condition)))
                    return false;
        if (!HasMorphic) return NumericalSupported
            ? !EventResultNumericPredicate.RejectsEventResultForFamily(root, _ordinaryNumeric, PlayerSlot) : ReferenceObserved(root, onUnresolved);
        foreach (var plan in _morphic) if (plan is not null && !plan.Matches(root)) return false;
        return _ordinary.Length == 0 || (NumericalSupported
            ? !EventResultNumericPredicate.RejectsEventResultForFamily(root, _ordinaryNumeric, PlayerSlot) : ReferenceObserved(root, onUnresolved));
    }
    internal bool Reference(ulong root) => ReferenceObserved(root, null);
    private bool ReferenceObserved(ulong root, Action<EventResultConditionKind, string>? onUnresolved)
    {
        Beta111EventResultProjection? p = null;
        foreach (var c in Conditions)
        {
            if (EventOpportunitySemantics.IsEventLocalOpportunity(c.Kind))
            {
                if (!EventOpportunitySemantics.Matches(root, PlayerSlot, Authority.RngSemantics, c)) return false;
                continue;
            }
            if (EventResultTransformSemantics.IsTransform(c.Kind) && c.Kind != EventResultConditionKind.MorphicGroveGroupInitialBasicsContains)
            {
                if (EventResultTransformSemantics.Evaluate(root, c) == MorphicGrovePredicateResult.NoMatch) return false;
                continue;
            }
            if (c.Kind == EventResultConditionKind.TrialCase)
            {
                if (Beta111TrialTinkerProjector.TrialCase(root, PlayerSlot) != (int)c.TrialCase!) return false;
                continue;
            }
            if (c.Kind == EventResultConditionKind.TinkerTimeTypeAndRider)
            {
                if (!Beta111TrialTinkerProjector.TinkerContains(root, PlayerSlot, (int)c.TinkerCardType!, (int?)c.TinkerRider, Authority.RngSemantics)) return false;
                continue;
            }
            if (c.Kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains)
            {
                var scenario = c.MorphicGroveScenario!;
                if (EventResultTransformSemantics.IsIncompleteCapture(scenario, 2))
                {
                    onUnresolved?.Invoke(c.Kind, scenario.Premises.InitialBasicCaptureIssue!);
                    continue;
                }
                var projection = Beta111MorphicGroveProjector.Project(root, MorphicGroveCommitment.InitialBasics,
                    scenario.Premises, scenario.Targets);
                var match = c.MorphicGroveSecondCard is { } second
                    ? Beta111MorphicGroveProjector.ContainsPair(projection, c.TargetKey, second, false)
                    : Beta111MorphicGroveProjector.Contains(projection, c.TargetKey, false);
                if (match == MorphicGrovePredicateResult.NoMatch) return false;
                continue;
            }
            p ??= Beta111EventResultProjector.Project(root, PlayerSlot, Authority);
            var (precision, pass) = c.Kind switch
            {
                EventResultConditionKind.TrashHeapGrabCard => (p.TrashGrabPrecision, p.TrashHeapGrabCard == c.TargetKey),
                EventResultConditionKind.TrashHeapDiveRelic => (p.TrashDivePrecision, p.TrashHeapDiveRelic == c.TargetKey),
                EventResultConditionKind.FakeMerchantOfferedFakeRelic => (p.FakeMerchantPrecision, p.FakeMerchantInventory.Contains(c.TargetKey)),
                EventResultConditionKind.ColorfulPhilosophersOfferedColor => (p.ColorfulPrecision, p.ColorfulOfferedColors.Contains(c.TargetKey)),
                _ => throw new InvalidOperationException("E.UnknownPredicate")
            };
            if (precision != PredictionPrecision.Exact)
            {
                onUnresolved?.Invoke(c.Kind, !Authority.IsBeta111 ? p.EvidenceCode :
                    precision == PredictionPrecision.Unsupported ? Beta111EventResultProjector.StaticCatalogIncomplete :
                    "EventResultObservableNotExact:" + c.Kind);
                continue;
            }
            if (!pass) return false;
        }
        return true;
    }
    internal string ShaderSource(TransformationCountPrefix? precheck = null, SearchCandidateSource? input = null)
    {
        // Only the identical stream at draw zero can reuse the state
        // recovered during inversion. No predicate is removed.
        var known = input?.Kind == SearchCandidateKind.FirstDraw ? _morphic.FirstOrDefault(
            t => t is { Prefix: 0 } && input.ConditionsStream(t.EventSeedOffset)) : null;
        bool reusePair = RequiredPair is not null && input?.Pair == RequiredPair;
        string numerical;
        if (UsesTransformIntervals)
        {
            // The shader depends only on the draw shape. Target ranks stay in
            // the immutable data buffer, including the repeated-card case.
            uint kind = Buffers[0][9];
            bool repeat = kind == 5 && Buffers[1].AsSpan(0, 4).SequenceEqual(Buffers[1].AsSpan(4, 4));
            numerical = FormattableString.Invariant($"#define E_TRANSFORM_KIND {kind}u\n#define E_TRANSFORM_PREFIX {TransformIntervalPrefix}\n") +
                (repeat ? "#define E_REPEAT_CARD\n" : "") +
                FamilyGpuComputeUtility.LoadEmbeddedShader("EventTransformInterval.glsl");
        }
        else
        {
            numerical = FamilyGpuComputeUtility.LoadEmbeddedShader("EventResultPredicate.glsl");
            if (HasLocalOpportunities) numerical = "#define RT2_E_LOCAL_OPPORTUNITIES\n" + numerical;
            if (Authority.UsesChildShuffle) numerical = "#define RT2_E_CHILD_SHUFFLE\n" + numerical;
        }
        // Scalar, compact and dense tiles all call the same composed
        // predicate. Additional necessary checks never replace full N/T.
        if (known is not null)
            numerical = "#define E_KNOWN_FIRST " + SearchCandidateSource.Word(known.EventSeedOffset) + "\n" + numerical;
        bool fromOrdinal = known is not null || reusePair;
        if (fromOrdinal) numerical = "#define RT2_MATCH_ORDINAL\n" + numerical;
        string entry = fromOrdinal
            ? "bool rt2_match_ordinal(uint64_t i) { uint64_t first, b; uint64_t root = rt2_input(i, first, b);"
            : "bool event_candidate(uint64_t root) {";
        string match = known is not null ? "evaluate_event_results(root, first, b)" : "evaluate_event_results(root)";
        if (precheck is not null)
        {
            numerical += "\n" + precheck.Shader(Buffers[1].Length, "colorful_pool_buffer.ids");
            match += " && may_supply_prefix(root)";
        }
        if (RequiredPair is { } pair)
        {
            numerical += "\n" + pair.Shader(reusePair);
            match += reusePair ? " && rt2_required_pair(root, first, b)" : " && rt2_required_pair(root)";
        }
        numerical += "\n" + entry + " return " + match + "; }\n";
        string source = FamilyGpuComputeUtility.LoadEmbeddedShader("EventResultFamily.comp.glsl")
            .Replace("/*__SECOND_WORD__*/", FamilyGpuComputeUtility.LoadEmbeddedShader("XoshiroSecondWord.glsl"), StringComparison.Ordinal)
            .Replace("/*__E_PREDICATE__*/", numerical, StringComparison.Ordinal);
        return GpuIntegerNumerics.BindRootDraws(source, NumericalVariant, "E");
    }

    private static bool TryPackTransformIntervals(MorphicGroveContainsPlan plan, out uint[] words)
    {
        words = new uint[8];
        for (int target = 0; target < (plan.RequiresPair ? 2 : 1); target++)
        {
            uint bit = 1u << target;
            if (!NeowStaticDrawGateCompiler.TryCompileRanks(plan.TargetPositions.Length,
                    i => (plan.TargetPositions[i] & bit) != 0, 1, out var gate) ||
                gate!.Intervals is not [var rank]) return false;
            int word = 4 * target;
            ulong width = rank.UpperExclusive - rank.LowerInclusive;
            words[word] = (uint)rank.LowerInclusive;
            words[word + 1] = (uint)(rank.LowerInclusive >> 32);
            words[word + 2] = (uint)width;
            words[word + 3] = (uint)(width >> 32);
        }
        return true;
    }
}
