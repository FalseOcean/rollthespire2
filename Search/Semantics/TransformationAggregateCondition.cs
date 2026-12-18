using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

public enum TransformationOpening { None, LeafyPoultice, NewLeaf, BonesLeafyNewLeaf, BonesLeafyOther, BonesLeafyAnyCompanion }
public enum TransformationPickupOrder { Any, LeafyThenNewLeaf, NewLeafThenLeafy, LeafyThenCompanion, CompanionThenLeafy }
public enum TransformationAggregatePredicate { RareCountAtLeast, ContainsMultiset, ContainsMultisetAndRemainingRare, ContainsMultisetAndRareCount }
public enum TransformationAncientSource { None, Astrolabe, PandorasBox }

/// <summary>One predicate over the selected sources of the same generated outcome.</summary>
public sealed record TransformationResultRequirement(IReadOnlyList<string> Sources,
    TransformationAggregatePredicate Predicate, int MinimumRareCount, IReadOnlyList<ModelKey> TargetMultiset);

/// <summary>One indivisible Query obligation. Event inputs are captured conditional
/// initial-Basic premises, never an assertion that an event occurs on a route.</summary>
public sealed record TransformationAggregateCondition(
    TransformationOpening Opening,
    TransformationPickupOrder PickupOrder,
    bool MorphicGrove,
    bool AromaOfChaos,
    bool WhisperingHollow,
    TransformationAggregatePredicate Predicate,
    int MinimumRareCount,
    IReadOnlyList<ModelKey> TargetMultiset)
{
    // The existing immutable initial-Basic capture is also the source pool for
    // selected one/two-card events. No mutable game state is stored.
    public MorphicGroveScenario? EventScenario { get; init; }
    public bool Symbiote { get; init; }
    public bool TrialNondescript { get; init; }
    public ModelKey? CompanionRelic { get; init; }
    public TransformationAncientSource AncientSource { get; init; }
    public int AncientAct { get; init; }
    public int? PandoraCountOverride { get; init; }
    public int PandoraAutomaticCount { get; init; }
    public IReadOnlyList<TransformationResultRequirement> ResultRequirements { get; init; } = [];
    public bool UsesAncient => AncientSource != TransformationAncientSource.None;
    // This source belongs to one seat. A selected opening may advance its
    // personal stream without contributing those opening cards to the count.
    internal bool IsAncientOnly => UsesAncient && !UsesNeow && !UsesEvents;
    internal bool IsAutomaticPandora => AncientSource == TransformationAncientSource.PandorasBox && !PandoraCountOverride.HasValue;
    // An unpinned reward request still requires one real opening. A route can
    // preserve the reward stream while advancing personal transformations.
    internal static bool UsesRewardOpening(SearchModel model) =>
        model.Evaluation.TransformationAggregate is { UsesAncient: true, UsesNeow: false } condition &&
        (condition.AncientOpportunityCount > 0 || condition.IsAutomaticPandora &&
            model.CompiledSearch.ResolvedRouteSemantics.CombatReward.Kind == ResolvedCombatRewardRouteKind.AnyRealOpeningRoute) &&
        model.Evaluation.NeowRoute is null && model.Evaluation.RequiresNormalCombatRewardDomain &&
        model.Authority.VersionResolution.SemanticProfileId == Compatibility.RngSemanticProfileId.Modern113;
    internal ModelKey RequiredAncientKey => new("RELIC", AncientSource == TransformationAncientSource.Astrolabe ? "ASTROLABE" : "PANDORAS_BOX");
    public bool UsesExtendedRequirements => AnyBonesCompanion || UsesAncient || ResultRequirements.Count > 0 || Predicate == TransformationAggregatePredicate.ContainsMultisetAndRareCount;
    public int AncientOpportunityCount => AncientSource switch {
        TransformationAncientSource.Astrolabe => 3,
        TransformationAncientSource.PandorasBox => PandoraCountOverride ?? PandoraAutomaticCount, _ => 0 };
    internal bool RequiresRareRemainder => Predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare;
    internal bool AnyBonesCompanion => Opening == TransformationOpening.BonesLeafyAnyCompanion;
    internal bool IsBones => AnyBonesCompanion || Opening is TransformationOpening.BonesLeafyNewLeaf or TransformationOpening.BonesLeafyOther;
    internal ModelKey BonesCompanion => Opening switch {
        TransformationOpening.BonesLeafyNewLeaf => BaseGameModelKeys.Relics.NewLeaf,
        TransformationOpening.BonesLeafyOther => CompanionRelic!.Value,
        _ => throw new InvalidOperationException("TransformationAggregate.NoFixedCompanion") };
    internal bool LeafyFirst => PickupOrder is TransformationPickupOrder.LeafyThenNewLeaf or TransformationPickupOrder.LeafyThenCompanion;
    // T already commits to a selection. Its own numerical check can answer a
    // standalone question without projecting unrelated pickup effects. Other
    // consumers must see the same commitment before normalization and pricing.
    internal SearchQuery BindOpening(SearchQuery query) =>
        UsesNeow && (AnyBonesCompanion || query.OpeningRoute is not null || query.OpeningRouteRelicRequirement is not null ||
            query.StructuredOpeningEffects.Count > 0 || HasLegacyNeow(query.LegacyNeow) ||
            query.TreasureRelics is { IsEmpty: false } || query.HasCombatRewardConstraints || HasRelicSequenceConditions(query))
            ? WithOpeningPremise(query) : query;

    internal SearchQuery WithOpeningPremise(SearchQuery query)
    {
        if (!UsesNeow) return query;
        if (query.OpeningRoute is null) query = query with { OpeningRoute = new(RequiredOpeningKey) };
        if (!IsBones) return query;
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        if (query.OpeningRouteRelicRequirement is { } supplied)
        {
            // Commit only a compatible refinement. A different parent, partner
            // or explicitly opposite order still reaches ownership validation.
            if (AnyBonesCompanion || supplied.ParentRouteRelicKey != RequiredOpeningKey) return query;
            if (MatchesBonesPickups(supplied.RequiredRelicKeys))
            {
                if (supplied.OrderMode == BonesRouteOrderMode.ExactOrder && PickupOrder == TransformationPickupOrder.Any)
                    return query with { TransformationAggregate = this with { PickupOrder = OrderOf(supplied) } };
                if (supplied.OrderMode != BonesRouteOrderMode.AnyOrder || PickupOrder == TransformationPickupOrder.Any) return query;
            }
            else if (supplied.OrderMode != BonesRouteOrderMode.AnyOrder || supplied.RequiredRelicKeys is not [var key] ||
                key != leafy && key != BonesCompanion) return query;
        }
        return query with
        {
            OpeningRouteRelicRequirement = new(RequiredOpeningKey,
                AnyBonesCompanion ? [leafy] : PickupOrder == TransformationPickupOrder.Any || LeafyFirst ? [leafy, BonesCompanion] : [BonesCompanion, leafy],
                PickupOrder == TransformationPickupOrder.Any ? BonesRouteOrderMode.AnyOrder : BonesRouteOrderMode.ExactOrder)
        };
    }
    public bool UsesNeow => Opening != TransformationOpening.None;
    public bool UsesEvents => MorphicGrove || AromaOfChaos || WhisperingHollow || Symbiote || TrialNondescript;
    public int OpportunityCount => (int)Math.Min(int.MaxValue, (long)(Opening switch {
        TransformationOpening.LeafyPoultice => 2, TransformationOpening.NewLeaf => 1,
        TransformationOpening.BonesLeafyNewLeaf => 3, TransformationOpening.BonesLeafyOther or TransformationOpening.BonesLeafyAnyCompanion => 2, _ => 0 }) +
        (MorphicGrove ? 2 : 0) + (AromaOfChaos ? 1 : 0) + (WhisperingHollow ? 1 : 0) + (Symbiote ? 1 : 0) + (TrialNondescript ? 2 : 0) + AncientOpportunityCount);

    public IReadOnlyDictionary<string, int> SourceCounts() => SourceCapacities(default);
    internal IReadOnlyDictionary<string, int> SourceCapacities(PandoraRewardOpening opening)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (UsesNeow) result[Opening switch {
            TransformationOpening.LeafyPoultice => "N.LeafyPoultice", TransformationOpening.NewLeaf => "N.NewLeaf",
            TransformationOpening.BonesLeafyAnyCompanion => "N.BonesLeafyAnyCompanion",
            TransformationOpening.BonesLeafyOther => "N.BonesLeafyOther", _ => "N.BonesLeafyNewLeaf" }] =
            Opening switch { TransformationOpening.NewLeaf => 1, TransformationOpening.BonesLeafyNewLeaf => 3, _ => 2 };
        foreach (var kind in EventResultTransformSemantics.Selected(this))
            result["E." + EventResultTransformSemantics.Entry(kind)] = EventResultTransformSemantics.DrawCount(kind);
        if (UsesAncient) result[AncientSource == TransformationAncientSource.Astrolabe ? "A.ASTROLABE" : "A.PANDORAS_BOX"] =
            IsAutomaticPandora && !UsesNeow ? opening.Capacity(PandoraAutomaticCount) : AncientOpportunityCount;
        return result;
    }

    internal TransformationAggregateCondition Normalize(PandoraRewardOpening opening = default)
    {
        var requirements = NormalizeRequirements(opening);
        if (UsesEvents && !ValidEventPremises() &&
            !EventResultTransformSemantics.IsIncompleteCapture(EventScenario, MorphicGrove || TrialNondescript ? 2 : 1))
            throw new ArgumentException("TransformationAggregate.InitialBasicEventPremisesRequired");
        return this with { TargetMultiset = SortedTargets(TargetMultiset), ResultRequirements = Array.AsReadOnly(requirements),
            EventScenario = UsesEvents ? CompleteEventOpportunities() : null };
    }

    // The saved target counts can be checked before a fresh event pool is
    // bound. Do not require a runtime observation to read authored constraints.
    internal TransformationResultRequirement[] NormalizeRequirements(PandoraRewardOpening opening)
    {
        if (!Enum.IsDefined(Opening) || !Enum.IsDefined(PickupOrder) || !Enum.IsDefined(Predicate) ||
            (!IsBones || AnyBonesCompanion) && PickupOrder != TransformationPickupOrder.Any ||
            !Enum.IsDefined(AncientSource) || OpportunityCount <= 0 && !(IsAutomaticPandora && !UsesNeow && opening.CanAddBasics) ||
            TargetMultiset is null || ResultRequirements is null ||
            (UsesAncient ? AncientAct is not (2 or 3) : AncientAct != 0) || PandoraCountOverride is < 0 || PandoraAutomaticCount < 0 ||
            AncientSource != TransformationAncientSource.PandorasBox && (PandoraCountOverride.HasValue || PandoraAutomaticCount != 0))
            throw new ArgumentException("TransformationAggregate.InvalidContributors");
        if (Opening == TransformationOpening.BonesLeafyOther
            ? CompanionRelic is not { IsValid: true } k || k.Category != "RELIC" || k == BaseGameModelKeys.Relics.LeafyPoultice || k == BaseGameModelKeys.Relics.NeowsBones || k == BaseGameModelKeys.Relics.NewLeaf || PickupOrder is TransformationPickupOrder.LeafyThenNewLeaf or TransformationPickupOrder.NewLeafThenLeafy
            : CompanionRelic.HasValue || PickupOrder is TransformationPickupOrder.LeafyThenCompanion or TransformationPickupOrder.CompanionThenLeafy)
            throw new ArgumentException("TransformationAggregate.InvalidBonesCompanion");
        var counts = SourceCapacities(opening);
        var requirements = ResultRequirements.Select(r => {
            if (r is null || r.Sources is null || r.Sources.Count == 0 || r.Sources.Any(s => s is null || !counts.ContainsKey(s)))
                throw new ArgumentException("TransformationAggregate.InvalidRequirementSources");
            var sources = r.Sources.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            ValidatePredicate(r.Predicate, r.MinimumRareCount, r.TargetMultiset, sources.Sum(s => (long)counts[s]));
            return r with { Sources = Array.AsReadOnly(sources), TargetMultiset = SortedTargets(r.TargetMultiset) };
        }).ToArray();
        if (requirements.Length == 0) ValidatePredicate(Predicate, MinimumRareCount, TargetMultiset, counts.Values.Sum(n => (long)n));
        return requirements;
    }

    private MorphicGroveScenario? CompleteEventOpportunities()
    {
        // Old search captures can contain exactly one source type because the
        // initial template contained only one instance. A source-read failure or
        // conflicting observed pools does not identify the missing source.
        if (!(MorphicGrove || TrialNondescript) || EventScenario is not
            { Targets: [var first], Premises.InitialBasicCaptureIssue: "EventTransform.LegalInitialBasicsRequired:2" } scenario ||
            first.OrderedSourceCandidates is not { Count: > 0 }) return EventScenario;
        return new(scenario.Authority, scenario.Premises with { InitialBasicCaptureIssue = null },
            [first, first with { InstanceId = MorphicGroveCommitment.InitialBasics.SecondInstanceId }]);
    }

    private static IReadOnlyList<ModelKey> SortedTargets(IReadOnlyList<ModelKey> targets) =>
        Array.AsReadOnly(targets.OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray());

    private static void ValidatePredicate(TransformationAggregatePredicate predicate, int rare, IReadOnlyList<ModelKey> targets, long capacity)
    {
        if (!Enum.IsDefined(predicate) || targets is null || targets.Any(k => !k.IsValid || k.Category != "CARD") ||
            (predicate == TransformationAggregatePredicate.RareCountAtLeast ? rare < 1 || rare > capacity || targets.Count != 0 :
                targets.Count < 1 || targets.Count > capacity ||
                (predicate == TransformationAggregatePredicate.ContainsMultisetAndRareCount ? rare < 1 || rare > capacity : rare != 0)))
            throw new ArgumentException("TransformationAggregate.InvalidPredicate");
    }

    private bool ValidEventPremises()
    {
        if (MorphicGrove || TrialNondescript) return MorphicGroveQuerySemantics.IsInitialBasics(EventScenario, allowDifferentPools: true);
        return EventScenario is { } s && s.Targets.Count is 1 or 2 &&
            !string.IsNullOrWhiteSpace(s.Premises.EventOccurrenceBasis) && s.Premises.EntryFloor is not < 0 &&
            s.Targets[0].InstanceId == "basic:0" && s.Targets[0].Original.Rarity == "Basic" &&
            s.Targets[0].Original.CanTransform && s.Targets[0].Original.CardType != "Quest" &&
            s.Targets[0].OrderedSourceCandidates is not { Count: 0 };
    }

    internal const string AuthoredPickupRollRevision = "authored-pickup-rolls-v2";
    internal const string AncientRollPremiseRevision = "ancient-roll-premise-v1";
    internal const string IndependentTrialCaseRevision = "trial-case-before-card-pool-v1";
    // Previous Exact could confirm a different source's target without verifying
    // Trial when both targets existed but their ordered pool was unavailable.
    internal bool NeedsTrialCaseRevision => TrialNondescript && EventScenario is { Targets.Count: 2 } scenario &&
        EventResultTransformSemantics.ClosedPool(new(EventResultConditionKind.TrialNondescriptInitialBasicsContains, default)
            { MorphicGroveScenario = scenario }) is null;

    internal bool UsesAuthoredPickupRolls(bool hasOpening) => UsesNeow || UsesAncient && hasOpening;

    internal string SemanticIdentity(bool hasOpening) => string.Join("|", Opening, PickupOrder, MorphicGrove, AromaOfChaos,
        WhisperingHollow, Symbiote, TrialNondescript, CompanionRelic, Predicate, MinimumRareCount,
        string.Join(',', TargetMultiset.Select(k => k.Serialized)), EventScenario?.Fingerprint ?? "none") +
        (UsesExtendedRequirements ? "|scoped.v1|" + string.Join('|', AncientSource, AncientAct, PandoraCountOverride, PandoraAutomaticCount,
            System.Text.Json.JsonSerializer.Serialize(ResultRequirements)) : "") +
        (UsesAncient ? "|" + AncientRollPremiseRevision : "") +
        (UsesAuthoredPickupRolls(hasOpening) ? "|" + AuthoredPickupRollRevision : "") +
        (NeedsTrialCaseRevision ? "|" + IndependentTrialCaseRevision : "");

    internal static void ValidateExclusiveOwnership(SearchQuery query)
    {
        if (query.TransformationAggregate is not { } condition) return;
        if (condition.UsesNeow && query.OpeningRoute is { } opening)
        {
            if (opening.RouteRelicKey != condition.RequiredOpeningKey)
                throw new ArgumentException("TransformationAggregate.NeowCommitmentMismatch");
            if (condition.IsBones)
            {
                var pair = query.OpeningRouteRelicRequirement;
                if (pair is null || !condition.MatchesBonesPickups(pair.RequiredRelicKeys))
                    throw new ArgumentException("TransformationAggregate.NeowPairMismatch");
                if (condition.OrderOf(pair) != condition.PickupOrder) throw new ArgumentException("TransformationAggregate.NeowOrderMismatch");
            }
        }
        if (condition.MorphicGrove && query.EventResultConditions.Any(c =>
            c.Kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains))
            throw new ArgumentException("TransformationAggregate.MorphicGroveOwnershipConflict");
        if (condition.AromaOfChaos && query.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.AromaOfChaosInitialBasicTransform) ||
            condition.WhisperingHollow && query.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.WhisperingHollowInitialBasicTransform) ||
            condition.Symbiote && query.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.SymbioteInitialBasicTransform) ||
            condition.TrialNondescript && query.EventResultConditions.Any(c => c.Kind is EventResultConditionKind.TrialNondescriptInitialBasicsContains or EventResultConditionKind.TrialCase))
            throw new ArgumentException("TransformationAggregate.EventResultOwnershipConflict");
    }

    internal static bool HasUnresolvedRewardContinuation(SearchQuery query) =>
        query.TransformationAggregate is { UsesNeow: true } && query.HasCombatRewardConstraints && !HasBoundOpeningContinuation(query);

    internal static bool HasUnresolvedRelicContinuation(SearchQuery query) =>
        query.TransformationAggregate is { UsesNeow: true } && HasRelicSequenceConditions(query) && !HasBoundOpeningContinuation(query);

    internal static bool HasBoundDirectRelicContinuation(SearchQuery query) =>
        query.TransformationAggregate is { Opening: TransformationOpening.LeafyPoultice or TransformationOpening.NewLeaf } &&
        HasRelicSequenceConditions(query) && HasBoundOpeningContinuation(query);

    internal static bool HasFixedBonesRelicContinuation(SearchQuery query) =>
        query.TransformationAggregate is { IsBones: true, AnyBonesCompanion: false } && HasBoundOpeningContinuation(query);

    // Earlier scans left C/R unresolved for this one bound shape, so even an
    // advanced cursor with an empty delivery ledger can have skipped a match.
    internal static string? PreviousFixedCompanionIssue(SearchQuery query) =>
        query.TransformationAggregate is { Opening: TransformationOpening.BonesLeafyOther } && HasBoundOpeningContinuation(query)
            ? ContinuationIssue(query.HasCombatRewardConstraints, HasRelicSequenceConditions(query)) : null;

    internal static string? ContinuationIssue(bool rewards, bool relics) =>
        rewards && relics ? "TransformationAggregate.NeowDependentRewardRelicContinuationNotSupportedInV1" :
        rewards ? "TransformationAggregate.NeowDependentCombatRewardContinuationNotSupported" :
        relics ? "TransformationAggregate.NeowDependentRelicContinuationNotSupported" : null;

    private static bool HasRelicSequenceConditions(SearchQuery query) =>
        query.RelicSequenceConstraints.Any(c => !c.IsEmpty) || query.RelicShopSequenceConditions.Any(c => !c.IsEmpty);

    private TransformationPickupOrder OrderOf(OpeningRouteRelicRequirement pair) =>
        pair.OrderMode == BonesRouteOrderMode.AnyOrder ? TransformationPickupOrder.Any :
        pair.RequiredRelicKeys[0] == BaseGameModelKeys.Relics.LeafyPoultice
            ? Opening == TransformationOpening.BonesLeafyOther ? TransformationPickupOrder.LeafyThenCompanion : TransformationPickupOrder.LeafyThenNewLeaf
            : Opening == TransformationOpening.BonesLeafyOther ? TransformationPickupOrder.CompanionThenLeafy : TransformationPickupOrder.NewLeafThenLeafy;

    private bool MatchesBonesPickups(IReadOnlyList<ModelKey> keys) =>
        keys.Count == (AnyBonesCompanion ? 1 : 2) && keys.Contains(BaseGameModelKeys.Relics.LeafyPoultice) &&
        (AnyBonesCompanion || keys.Contains(BonesCompanion));

    // Ownership validation also checks pickup order. Exact intersects the
    // transform witness with the same ordered opening before using its Rewards
    // continuation. A fixed partner can consume Rewards (e.g. Hefty Tablet).
    // Only an unspecified partner uses actual, route-dependent bag removals.
    private static bool HasBoundOpeningContinuation(SearchQuery query) =>
        query.TransformationAggregate is { UsesNeow: true } aggregate &&
        query.OpeningRoute?.RouteRelicKey == aggregate.RequiredOpeningKey &&
        (!aggregate.IsBones || query.OpeningRouteRelicRequirement is { } pair && aggregate.MatchesBonesPickups(pair.RequiredRelicKeys));

    internal ModelKey RequiredOpeningKey => Opening switch {
        TransformationOpening.LeafyPoultice => BaseGameModelKeys.Relics.LeafyPoultice,
        TransformationOpening.NewLeaf => BaseGameModelKeys.Relics.NewLeaf,
        _ => BaseGameModelKeys.Relics.NeowsBones };

    internal static bool HasSharedNeow(ExactSearchEvaluationProjection e) =>
        e.TransformationAggregate is { } aggregate && (aggregate.UsesNeow || aggregate.UsesAncient) && e.NeowRoute is not null;

    // Identity/pickup commitment is already necessary for T. More authored N
    // predicates can inspect these same outputs; their joint must not be multiplied.
    internal static bool SharedNeowIdentityOnly(ExactSearchEvaluationProjection e) => HasSharedNeow(e) &&
        (!e.RequireNeowsBones || e.TransformationAggregate!.IsBones) &&
        (e.TransformationAggregate!.IsBones ||
            e.RequiredBonesCombination.Count == 0 && e.RequiredBonesAcquisitionOrder.Count == 0) &&
        e.NeowOfferWhitelist is null && e.NeowRelics.IsEmpty && e.BonesRelics.IsEmpty && !e.RequireSmallCapsule && !e.RequireLargeCapsule &&
        e.CapsuleContainedRelics.IsEmpty && !e.RequireWhetstone && !e.RequireWarPaint &&
        e.RequiredFinalCurse is null && e.BannedFinalCurses.Count == 0 && e.Preset == NeowSearchPreset.None &&
        e.StructuredNeowEffects.Count == 0 && e.EffectOutputConditions.Count == 0;

    internal static bool HasLegacyNeow(LegacyNeowSemanticConstraints n) => !n.NeowRelics.IsEmpty ||
        n.RequireNeowsBones || !n.BonesRelics.IsEmpty || n.RequiredBonesCombination.Count != 0 ||
        n.RequireSmallCapsule || n.RequireLargeCapsule || !n.CapsuleContainedRelics.IsEmpty || n.RequireWhetstone ||
        n.RequireWarPaint || n.RequiredFinalCurse.HasValue || n.BannedFinalCurses.Count != 0 ||
        n.Preset != NeowSearchPreset.None || n.RequiredBonesAcquisitionOrder.Count != 0 || n.EffectOutputConditions.Count != 0;
}
