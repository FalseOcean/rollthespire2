using RolltheSpire2.Core.Authority;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

/// <summary>
/// Validates Query against authoritative prediction. Treasure commitments use this
/// document's shared bags and actual opening; Unknown prefixes use the declared opening premise.
/// The document's OverallStatus is used only for request/document
/// viability; Query-relevant section/domain status is checked locally before
/// route-related conditions are evaluated against one OpeningRouteId and a Match
/// witness is emitted.
/// </summary>
public static partial class ProductionQueryValidator
{
    private static readonly ModelKey SeaGlassKey = new(BaseGameModelKeys.Categories.Relic, "SEA_GLASS");

    public static SearchQueryEvaluation Evaluate(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot? evaluatedAuthority = null)
    {
        SearchQueryEvaluation cheap = EvaluateCheap(plan, document, evaluatedAuthority, out SearchQueryEvaluation opening);
        SearchQueryEvaluation rewardBase = cheap.Disposition == SearchDisposition.Match ? cheap : opening;
        if (cheap.Disposition == SearchDisposition.NoMatch || !plan.Evaluation.RequiresNormalCombatRewardDomain ||
            rewardBase.Disposition != SearchDisposition.Match ||
            !rewardBase.Witnesses.Any(w => !string.IsNullOrWhiteSpace(w.OpeningRouteId)))
        {
            return cheap;
        }
        return ProductionExactSearchEvaluator.CombineIndependentEvaluations(EvaluateRewards(plan, document, rewardBase), cheap);
    }

    public static SearchQueryEvaluation EvaluateCheap(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot? evaluatedAuthority = null) => EvaluateCheap(plan, document, evaluatedAuthority, out _);

    // Preserve only the actually evaluated N result for C's common-route check.
    // The returned whole-query Unknown carries no borrowed Match witness.
    internal static SearchQueryEvaluation EvaluateCheap(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot? evaluatedAuthority,
        out SearchQueryEvaluation opening, ulong? rootHash = null)
    {
        opening = SearchQueryEvaluation.Unknown("OpeningDocumentContextNotValidated");
        RuntimeContextAuthoritySnapshot expectedAuthority = evaluatedAuthority ?? plan.Authority;
        SearchQueryEvaluation context = ValidateFactContextAndInput(plan, document, expectedAuthority);
        if (context.Disposition != SearchDisposition.Match)
        {
            return context;
        }

        ulong initialRoomRoot = HasInitialRoomConditions(plan.Evaluation)
            ? rootHash ?? RuntimeProfileRegistry.Select(plan.Detection).ComputeRootSeed(document.CanonicalSeed) : 0;

        bool requiresNeowTruth = plan.Evaluation.HasNeowConstraints || plan.Evaluation.RequiresNormalCombatRewardDomain;
        SearchQueryEvaluation neow = requiresNeowTruth
            ? EvaluateNeowAndOpeningRoutes(plan, document, expectedAuthority, initialRoomRoot)
            : SearchQueryEvaluation.Match();
        opening = neow;
        if (neow.Disposition == SearchDisposition.NoMatch)
        {
            return neow;
        }

        var initialRooms = EvaluateInitialRoomBaseline(plan, document, initialRoomRoot);
        if (initialRooms.Disposition == SearchDisposition.NoMatch) return initialRooms;
        neow = ProductionExactSearchEvaluator.CombineIndependentEvaluations(neow, initialRooms);
        if (neow.Disposition == SearchDisposition.Match && initialRooms.Evidence.Count > 0)
            neow = neow with { Witnesses = neow.Witnesses.Select(witness => witness with {
                MatchedConditions = witness.MatchedConditions.Concat(initialRooms.Evidence.Select(e => e.ConditionId ?? e.Code)).Distinct().ToArray(),
                EvidenceCodes = witness.EvidenceCodes.Concat(initialRooms.Evidence.Select(e => e.EvidenceCode)).Distinct().ToArray()
            }).ToArray() };
        opening = neow;

        var evidence = new List<SearchMatchEvidence>(neow.Evidence);
        SearchQueryEvaluation world = EvaluateWorld(plan, document, expectedAuthority);
        if (world.Disposition == SearchDisposition.NoMatch)
        {
            return world;
        }
        evidence.AddRange(world.Evidence);

        SearchQueryEvaluation relics = UsesRouteRelicBags(plan) ? SearchQueryEvaluation.Match() : EvaluateRelicSequences(plan, document);
        if (relics.Disposition == SearchDisposition.NoMatch)
        {
            return relics;
        }
        evidence.AddRange(relics.Evidence);

        SearchQueryEvaluation events = EvaluateEventSequences(plan, document, expectedAuthority);
        if (events.Disposition == SearchDisposition.NoMatch)
        {
            return events;
        }
        evidence.AddRange(events.Evidence);

        // These are conjunctive, independently observed domains. A proved
        // mismatch decides the query even when another required domain is
        // incomplete. Never create witnesses by combining unresolved routes:
        // all domain checks must still Match before the existing intersection.
        if (neow.Disposition != SearchDisposition.Match) return neow;
        if (world.Disposition != SearchDisposition.Match) return world;
        if (relics.Disposition != SearchDisposition.Match) return relics;
        if (events.Disposition != SearchDisposition.Match) return events;

        IReadOnlyList<SearchMatchWitness> witnesses = neow.Witnesses.Count > 0
            ? neow.Witnesses.Select(witness => witness with
            {
                MatchedConditions = witness.MatchedConditions
                    .Concat(world.Evidence.Select(item => item.ConditionId ?? item.Code))
                    .Concat(relics.Evidence.Select(item => item.ConditionId ?? item.Code))
                    .Concat(events.Evidence.Select(item => item.ConditionId ?? item.Code))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                EvidenceCodes = witness.EvidenceCodes
                    .Concat(world.Evidence.Select(item => item.EvidenceCode))
                    .Concat(relics.Evidence.Select(item => item.EvidenceCode))
                    .Concat(events.Evidence.Select(item => item.EvidenceCode))
                    .Where(code => !string.IsNullOrWhiteSpace(code.Value))
                    .Distinct()
                    .ToArray()
            }).ToArray()
            : new[]
            {
                new SearchMatchWitness(
                    document.CanonicalSeed,
                    string.Empty,
                    Array.Empty<ModelKey>(),
                    evidence.Select(item => item.ConditionId ?? item.Code).Distinct(StringComparer.Ordinal).ToArray(),
                    string.Empty,
                    null,
                    evidence.Select(item => item.EvidenceCode)
                        .Where(code => !string.IsNullOrWhiteSpace(code.Value))
                        .Distinct()
                        .ToArray())
            };

        return SearchQueryEvaluation.Match(
            evidence.Distinct().ToArray(),
            witnesses.Select(witness => witness.OpeningRouteId)
                .Where(routeId => !string.IsNullOrWhiteSpace(routeId))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            witnesses);
    }

    public static SearchQueryEvaluation EvaluateRewards(
        SearchModel plan,
        SeedPredictionFacts rewardDocument,
        SearchQueryEvaluation cheapEvaluation)
    {
        if (!plan.Evaluation.RequiresNormalCombatRewardDomain)
        {
            return cheapEvaluation;
        }
        if (cheapEvaluation.Disposition != SearchDisposition.Match)
        {
            return cheapEvaluation;
        }

        NormalCombatRewardSequencePredictionResult? sequence = rewardDocument.CombatRewards;
        if (sequence is null)
        {
            return SearchQueryEvaluation.Unknown("NormalCombatRewardSectionMissing");
        }
        if (sequence.Status == SeedDomainEvaluationStatus.Unsupported)
        {
            return SearchQueryEvaluation.Unsupported("NormalCombatRewardDomainUnsupported:" + sequence.IssueCode);
        }
        if (sequence.Status != SeedDomainEvaluationStatus.Evaluated)
        {
            return SearchQueryEvaluation.Unknown("NormalCombatRewardDomainUnknown:" + sequence.IssueCode);
        }

        if (sequence.NoEligibleSearchRewardRoute)
        {
            if (plan.CombatRewardRoutePolicy.ExactPolicy == CombatRewardExactRoutePolicy.PinnedRealRoute)
                return SearchQueryEvaluation.NoMatch("NoEligiblePinnedRewardRoute");
            if (plan.CombatRewardRoutePolicy.IsUnpinned && sequence.RealOpeningRewardRouteCount > 0 &&
                sequence.IgnoredPerturbingRouteCount == sequence.RealOpeningRewardRouteCount)
                return SearchQueryEvaluation.NoMatch("AllOpeningsChangeCombatRewards");
            return SearchQueryEvaluation.Unknown("NoEligibleUnpinnedRewardRoute");
        }

        var allowed = cheapEvaluation.Witnesses
            .Where(witness => !string.IsNullOrWhiteSpace(witness.OpeningRouteId))
            .GroupBy(witness => witness.OpeningRouteId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        SearchMatchWitness[] globalWitnesses = cheapEvaluation.Witnesses
            .Where(witness => string.IsNullOrWhiteSpace(witness.OpeningRouteId))
            .ToArray();

        var matchedEvidence = new List<SearchMatchEvidence>(cheapEvaluation.Evidence);
        var matchedWitnesses = new List<SearchMatchWitness>();
        var rewardRejections = new List<SearchRouteRejection>();
        void RejectRewardRoute(NormalCombatRewardRoutePredictionResult route, SearchDisposition disposition, string reason)
        {
            if (rewardRejections.Count >= 8) return;
            rewardRejections.Add(new(route.RouteGroupId, Array.Empty<ModelKey>(), disposition, reason));
        }
        bool encounteredUnknown = false;
        bool encounteredUnsupported = false;
        bool ruledOutNeutralRewards = false;
        foreach (NormalCombatRewardRoutePredictionResult routeGroup in sequence.Routes)
        {
            if (routeGroup.Status == SeedDomainEvaluationStatus.Unsupported)
            {
                // Unimplemented alternatives are not disproven alternatives.
                // Continue looking for a common witness, but preserve uncertainty
                // when none of the supported routes can prove the whole query.
                encounteredUnsupported = true;
                RejectRewardRoute(routeGroup, SearchDisposition.Unsupported, "RewardRouteUnsupported:" + routeGroup.IssueCode);
                continue;
            }
            if (routeGroup.Status != SeedDomainEvaluationStatus.Evaluated ||
                routeGroup.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
            {
                encounteredUnknown = true;
                RejectRewardRoute(routeGroup, SearchDisposition.Unknown, "RewardRouteNotReliable:" + routeGroup.IssueCode);
                continue;
            }

            OpeningRewardRouteDescriptor[] eligibleDescriptors = routeGroup.EquivalentRoutes
                .Where(descriptor => IsRewardDescriptorEligible(plan, routeGroup, descriptor))
                .Where(descriptor => allowed.Count == 0 || allowed.ContainsKey(descriptor.RouteId) || globalWitnesses.Length > 0)
                .ToArray();
            if (eligibleDescriptors.Length == 0)
            {
                RejectRewardRoute(routeGroup, SearchDisposition.NoMatch, "RewardRouteNotEligibleForOpening");
                continue;
            }

            RewardRouteEvaluation rewardEvaluation = EvaluateRewardConditions(
                plan.Evaluation,
                routeGroup,
                plan.CompiledSearch.NormalizedQuery.LegacyCombatRewardConstraints, plan.Authority.AvailableCardIdentities,
                plan.Authority.PlayersCount > 1 ? plan.Authority.PlayerSlotIndex + 1 : 0);
            if (rewardEvaluation.Disposition == SearchDisposition.Unknown)
            {
                encounteredUnknown = true;
                RejectRewardRoute(routeGroup, rewardEvaluation.Disposition, rewardEvaluation.FailureCode);
                continue;
            }
            if (rewardEvaluation.Disposition != SearchDisposition.Match)
            {
                // All neutral continuations start with the same reward stream, odds and pools.
                // A card/potion/gold mismatch on one rules out that same reward on the others.
                ruledOutNeutralRewards |= plan.CombatRewardRoutePolicy.IsUnpinned &&
                    rewardEvaluation.Disposition == SearchDisposition.NoMatch;
                RejectRewardRoute(routeGroup, rewardEvaluation.Disposition, rewardEvaluation.FailureCode);
                continue;
            }

            foreach (OpeningRewardRouteDescriptor descriptor in eligibleDescriptors)
            {
                IReadOnlyList<SearchMatchWitness?> baseWitnesses = allowed.TryGetValue(descriptor.RouteId, out SearchMatchWitness[]? values)
                    ? values.Cast<SearchMatchWitness?>().ToArray()
                    : globalWitnesses.Length > 0
                        ? globalWitnesses.Cast<SearchMatchWitness?>().ToArray()
                        : new SearchMatchWitness?[] { null };
                var routeEvidence = new SearchMatchEvidence(
                    "NormalCombatRewardRouteMatched",
                    descriptor.RootRelicKey,
                    descriptor.RouteId,
                    descriptor.AcquisitionOrder,
                    routeGroup.EvidenceCode,
                    Act: sequence.Act,
                    StreamDomain: sequence.RngStream,
                    Authority: routeGroup.Authority,
                    AuthorityFingerprint: sequence.AuthorityFingerprint,
                    Ordinal: rewardEvaluation.MatchedBattleOrdinal,
                    ConditionId: "normal-combat-reward") { RewardHits = rewardEvaluation.Hits };
                matchedEvidence.Add(routeEvidence);
                foreach (SearchMatchWitness? baseWitness in baseWitnesses)
                {
                    matchedWitnesses.Add(new SearchMatchWitness(
                        rewardDocument.CanonicalSeed,
                        descriptor.RouteId,
                        descriptor.AcquisitionOrder,
                        (baseWitness?.MatchedConditions ?? Array.Empty<string>())
                            .Concat(rewardEvaluation.MatchedConditionIds)
                            .Append("normal-combat-reward")
                            .Distinct(StringComparer.Ordinal)
                            .ToArray(),
                        routeGroup.ContinuationFingerprint,
                        rewardEvaluation.MatchedBattleOrdinal,
                        (baseWitness?.EvidenceCodes ?? Array.Empty<EvidenceCode>())
                            .Concat(rewardEvaluation.EvidenceCodes)
                            .Append(routeGroup.EvidenceCode)
                            .Where(code => !string.IsNullOrWhiteSpace(code.Value))
                            .Distinct()
                            .ToArray())
                    {
                        RewardRouteGroupId = routeGroup.RouteGroupId,
                        ChoicePolicyId = baseWitness?.ChoicePolicyId ?? string.Empty,
                        OutcomeId = baseWitness?.OutcomeId ?? string.Empty
                    });
                }
            }
        }

        if (matchedWitnesses.Count == 0)
        {
            if (plan.CombatRewardRoutePolicy.IsUnpinned && sequence.IgnoredUnknownRouteCount > 0 &&
                !ruledOutNeutralRewards && !encounteredUnknown && !encounteredUnsupported)
                return SearchQueryEvaluation.Unknown("NeutralRewardOpeningImpactUnknown") with { RouteRejections = rewardRejections.ToArray() };
            return (encounteredUnknown
                ? SearchQueryEvaluation.Unknown("NoReliableNormalCombatRewardRouteMatched")
                : encounteredUnsupported
                    ? SearchQueryEvaluation.Unsupported("NoSupportedNormalCombatRewardRouteMatched")
                    : SearchQueryEvaluation.NoMatch("NoNormalCombatRewardRouteMatched")) with { RouteRejections = rewardRejections.ToArray() };
        }

        return SearchQueryEvaluation.Match(
            matchedEvidence.Distinct().ToArray(),
            matchedWitnesses.Select(item => item.OpeningRouteId).Distinct(StringComparer.Ordinal).ToArray(),
            matchedWitnesses
                .GroupBy(item => string.Join("|", item.OpeningRouteId, item.RewardRouteGroupId, item.MatchedBattleOrdinal, item.ChoicePolicyId, item.OutcomeId), StringComparer.Ordinal)
                .Select(group => group.First())
                .ToArray());
    }

    private static bool IsRewardDescriptorEligible(
        SearchModel plan,
        NormalCombatRewardRoutePredictionResult routeGroup,
        OpeningRewardRouteDescriptor descriptor)
    {
        switch (plan.CombatRewardRoutePolicy.ExactPolicy)
        {
            case CombatRewardExactRoutePolicy.PinnedRealRoute:
                if (plan.Evaluation.NeowRoute is not { IsValid: true } pinned ||
                    descriptor.RootRelicKey != pinned.RouteRelicKey)
                {
                    return false;
                }
                IReadOnlyList<ModelKey> requiredOrder = plan.Evaluation.RequiredBonesAcquisitionOrder;
                return requiredOrder.Count == 0 || descriptor.AcquisitionOrder.SequenceEqual(requiredOrder);

            case CombatRewardExactRoutePolicy.UnpinnedVerifyAnyRealRoute:
                return true; // The caller intersects this actual descriptor with the other condition witnesses.
            case CombatRewardExactRoutePolicy.UnpinnedVerifyNeutralRealRoute:
                return OpeningRewardNeutralityClassifier.Classify(routeGroup.RepresentativeContinuation) ==
                       OpeningRewardNeutrality.ProvablyNeutral;

            default:
                return false;
        }
    }

    /// <summary>
    /// Validates request/document identity and the preserved document-level
    /// viability contract. This deliberately does not aggregate or reject
    /// unrelated section/domain status; each consumed domain owns that check.
    /// </summary>
    private static SearchQueryEvaluation ValidateFactContextAndInput(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot expectedAuthority)
    {
        if (document.ProfileId != plan.ProfileId ||
            document.Context.Character.CharacterKey != plan.CharacterKey ||
            document.Context.Ascension != plan.Ascension)
        {
            return SearchQueryEvaluation.Unknown("DocumentContextMismatch");
        }
        if (!string.Equals(document.Context.UnlockSnapshotFingerprint, plan.Authority.UnlockSnapshotFingerprint, StringComparison.Ordinal) ||
            !string.Equals(document.Context.CatalogFingerprint, expectedAuthority.CatalogFingerprint, StringComparison.Ordinal))
        {
            return SearchQueryEvaluation.Unknown("DocumentSnapshotFingerprintMismatch");
        }
        if (document.InputStatus == SeedPredictionInputStatus.Unsupported)
        {
            return SearchQueryEvaluation.Unsupported("DocumentUnsupported");
        }
        if (document.InputStatus is SeedPredictionInputStatus.Unknown or SeedPredictionInputStatus.InvalidRequest)
        {
            return SearchQueryEvaluation.Unknown("DocumentNotReliable:" + document.InputStatus);
        }
        return SearchQueryEvaluation.Match();
    }

    private static SearchQueryEvaluation EvaluateNeowAndOpeningRoutes(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot evaluatedAuthority, ulong initialRoomRoot)
    {
        var failure = NeowOfferFailure(document.Neow, plan.Evaluation.NeowRelics, plan.Evaluation.NeowOfferWhitelist, out var choices,
            evaluatedAuthority.CapturedNeowOffers, plan.Evaluation.NeowRoute?.RouteRelicKey);
        // Only an exact, complete menu can disprove an individual offer.
        // A child projected onto a single party opening cannot do so.
        if (failure?.FailureCode == "NeowIdentityFilterRejectedColdPath" && plan.PartyOpeningChoices is null)
        {
            var required = plan.Evaluation.NeowRelics;
            foreach (var key in required.All)
                if (!choices.Any(c => c.RelicKey == key))
                    return SearchQueryEvaluation.NoMatch("NeowRequiredRelicMissing:" + key.Serialized);
            if (required.Any is [var only] && !choices.Any(c => c.RelicKey == only))
                return SearchQueryEvaluation.NoMatch("NeowRequiredRelicMissing:" + only.Serialized);
        }
        if (failure is not null) return failure;

        IReadOnlyList<NeowChoiceResult> routeChoices = choices;
        var globalEvidence = new List<SearchMatchEvidence>();
        if (!plan.Evaluation.NeowRelics.IsEmpty || plan.Evaluation.NeowOfferWhitelist is not null)
        {
            globalEvidence.Add(new SearchMatchEvidence(
                "NeowIdentityFilterMatched",
                EvidenceCode: "r3.search.neow-identity",
                ConditionId: "legacy-neow-identities"));
        }
        if (plan.Evaluation.NeowRoute is { } routeCondition)
        {
            NeowChoiceResult? selected = choices.FirstOrDefault(choice => choice.RelicKey == routeCondition.RouteRelicKey);
            if (selected is null)
            {
                return SearchQueryEvaluation.NoMatch("SelectedNeowRouteRelicMissing:" + routeCondition.RouteRelicKey.Serialized);
            }
            routeChoices = new[] { selected };
            globalEvidence.Add(new SearchMatchEvidence(
                "NeowRouteRelicMatched",
                selected.RelicKey,
                EvidenceCode: selected.EvidenceCode,
                ConditionId: "neow-route-relic"));
        }
        else if (globalEvidence.Count == 0)
        {
            globalEvidence.Add(new SearchMatchEvidence(
                "NeowUnconstrained",
                EvidenceCode: "r3.search.neow-unconstrained",
                ConditionId: "neow-unconstrained"));
        }

        bool routeScopeRequiredBeforeRewards = UsesRouteRelicBags(plan) || HasRouteScopedNeowConstraints(plan.Evaluation) ||
            HasOpeningInitialRoomConditions(plan.Evaluation) ||
            (plan.Evaluation.TransformationAggregate is { UsesAncient: true } && plan.Evaluation.NeowRoute is not null) ||
            Semantics.TransformationAggregateCondition.HasBoundDirectRelicContinuation(plan.CompiledSearch.NormalizedQuery);
        if (!routeScopeRequiredBeforeRewards && !plan.Evaluation.RequiresNormalCombatRewardDomain)
        {
            return SearchQueryEvaluation.Match(globalEvidence);
        }

        var criteria = plan.Evaluation;
        var incompleteBones = RequiresBonesRoute(criteria)
            ? routeChoices.FirstOrDefault(c => c.RelicKey == BaseGameModelKeys.Relics.NeowsBones &&
                c.BonesOutcome is not null && c.ProductRelevantProjectionStatus == ProductRelevantProjectionStatus.Unknown)
            : null;
        if (incompleteBones?.BonesOutcome is { } knownBones)
        {
            // The offer precedes all acquisition effects. Its contradictions
            // are decisive even if a later choice or curse is unresolved.
            var offered = knownBones.OfferedRelics;
            var order = criteria.RequiredBonesAcquisitionOrder;
            if (!QueryKeySetPredicate.MatchesKeySet(offered, criteria.BonesRelics) ||
                criteria.RequiredBonesCombination.Any(k => !offered.Contains(k)))
                return SearchQueryEvaluation.NoMatch("BonesRelicFilterRejected");
            if (order.Count > 0 && (order.Count != 2 || order.Distinct().Count() != 2 || order.Any(k => !offered.Contains(k))))
                return SearchQueryEvaluation.NoMatch("BonesAcquisitionOrderMismatch");
            bool identityOnly = !UsesRouteRelicBags(plan) && criteria.TransformationAggregate is not { UsesAncient: true } &&
                !HasOpeningInitialRoomConditions(criteria) && !criteria.RequiresNormalCombatRewardDomain &&
                criteria.StructuredNeowEffects.Count == 0 && criteria.EffectOutputConditions.Count == 0 &&
                criteria.CapsuleContainedRelics.IsEmpty && !criteria.RequireWhetstone && !criteria.RequireWarPaint &&
                !criteria.RequireSmallCapsule && !criteria.RequireLargeCapsule &&
                !criteria.RequiredFinalCurse.HasValue && criteria.BannedFinalCurses.Count == 0 &&
                criteria.Preset == NeowSearchPreset.None;
            if (identityOnly && offered.Count == 2 && (plan.PartyOpeningChoices is null || knownBones.OriginalRoutes.Count == 0))
            {
                globalEvidence.Add(new SearchMatchEvidence("BonesIdentityMatched", incompleteBones.RelicKey,
                    AcquisitionOrder: order, EvidenceCode: incompleteBones.EffectEvidenceCode, ConditionId: "bones-identities"));
                if (criteria.TransformationAggregate is { IsBones: true })
                {
                    // T can check its own numeric draws on either legal order.
                    // No reward continuation or resolved choice is claimed.
                    var orders = new[] { offered, offered.Reverse().ToArray() };
                    var pickupWitnesses = orders.Select((keys, index) => new SearchMatchWitness(document.CanonicalSeed,
                        $"choice.{incompleteBones.SlotIndex}.bones.order.{index}", keys,
                        ["bones-identities"], "", null, [incompleteBones.EffectEvidenceCode]))
                        .Where(w => order.Count == 0 || w.AcquisitionOrder.SequenceEqual(order)).ToArray();
                    return SearchQueryEvaluation.Match(globalEvidence, pickupWitnesses.Select(w => w.OpeningRouteId).ToArray(), pickupWitnesses);
                }
                return SearchQueryEvaluation.Match(globalEvidence);
            }
        }

        List<OpeningRouteContext> routeContexts = BuildOpeningRouteContexts(routeChoices);
        if (routeContexts.Count == 0)
        {
            return plan.Evaluation.RequiresNormalCombatRewardDomain || routeScopeRequiredBeforeRewards
                ? SearchQueryEvaluation.Unknown("OpeningRewardRoutesUnavailable")
                : SearchQueryEvaluation.Match(globalEvidence);
        }

        bool requiresBones = RequiresBonesRoute(plan.Evaluation);
        var routeMatches = new List<OpeningRouteEvaluation>();
        var routeRejections = new List<SearchRouteRejection>();
        bool unknownSeen = incompleteBones is not null;
        bool unsupportedSeen = false;
        string? missingBonesCause = null;
        bool notEvaluatedSeen = false;
        foreach (OpeningRouteContext route in routeContexts)
        {
            if (requiresBones && route.BonesRoute is null)
            {
                // PartyNeowProjection.UnknownAuthority can retain exact Bones
                // identity while publishing no outcome at an unknown shared
                // cursor. That is a missing observation, not an absent route.
                if (route.Choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones && route.Choice.BonesOutcome is null &&
                    (route.Choice.EffectPrecision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported ||
                     route.Choice.ProductRelevantProjectionStatus is ProductRelevantProjectionStatus.Unknown or ProductRelevantProjectionStatus.Unsupported))
                {
                    bool conflict = criteria.StructuredNeowEffects.Select(c => c.SourceRelicKey).Distinct()
                        .Any(source => !NeowChoiceCommitment.HasCompatibleRequirements(criteria.StructuredNeowEffects, source));
                    string cause = conflict ? "OptionalChoiceCommitmentConflict" :
                        string.IsNullOrWhiteSpace(route.Choice.EffectEvidenceCode.Value) ? "BonesOutcomeUnavailable" : route.Choice.EffectEvidenceCode.Value;
                    if (!conflict) { unknownSeen = true; missingBonesCause ??= cause; }
                    if (routeRejections.Count < 8) routeRejections.Add(new(route.RouteId, route.AcquisitionOrder,
                        conflict ? SearchDisposition.NoMatch : SearchDisposition.Unknown, cause));
                }
                continue;
            }
            OpeningRouteEvaluation evaluation = EvaluateOpeningRoute(
                plan.Evaluation,
                route,
                evaluatedAuthority.EffectAuthority);
            if (evaluation.Disposition == SearchDisposition.Match && UsesRouteRelicBags(plan))
            {
                var bags = EvaluateRouteRelicSequences(plan, document, route);
                evaluation = new(bags.Disposition, route, evaluation.Evidence.Concat(bags.Evidence).ToArray(), bags.FailureCode);
            }
            if (evaluation.Disposition == SearchDisposition.Match && HasOpeningInitialRoomConditions(criteria))
            {
                var rooms = EvaluateOpeningInitialRooms(plan, document, initialRoomRoot, route);
                evaluation = new(rooms.Disposition, route, evaluation.Evidence.Concat(rooms.Evidence).ToArray(), rooms.FailureCode);
            }
            // A missing continuation prevents using this route for battle.
            // The offer, order and earlier outcomes can still disprove it.
            if (evaluation.Disposition == SearchDisposition.Match && criteria.RequiresNormalCombatRewardDomain &&
                route.OpeningRewardPrecision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
                evaluation = OpeningRouteEvaluation.Unknown(route, "OpeningRewardContinuationPrecisionUnknown");
            if (evaluation.Disposition != SearchDisposition.Match && routeRejections.Count < 8)
                routeRejections.Add(new(route.RouteId, route.AcquisitionOrder, evaluation.Disposition, evaluation.FailureCode));
            if (evaluation.Disposition == SearchDisposition.Match)
            {
                routeMatches.Add(evaluation);
            }
            else if (evaluation.Disposition == SearchDisposition.Unknown)
            {
                unknownSeen = true;
            }
            else if (evaluation.Disposition == SearchDisposition.Unsupported) unsupportedSeen = true;
            else if (evaluation.Disposition == SearchDisposition.NotEvaluatedByPolicy)
            {
                notEvaluatedSeen = true;
            }
        }

        bool routeScopeRequired = routeScopeRequiredBeforeRewards || plan.Evaluation.RequiresNormalCombatRewardDomain;
        if (routeMatches.Count == 0)
        {
            if (!routeScopeRequired)
            {
                return SearchQueryEvaluation.Match(globalEvidence);
            }
            if (notEvaluatedSeen)
            {
                // This is an unimplemented internal observation policy, not the
                // user's explicit request to skip candidate checking.
                return SearchQueryEvaluation.Unknown("ComplexResultNotEvaluatedByPolicy") with { RouteRejections = routeRejections };
            }
            // Non-Bones choices were skipped above, not attempted and rejected.
            if (!unknownSeen && !unsupportedSeen && requiresBones && routeRejections.Count == 0 &&
                plan.PartyOpeningChoices is null && choices.All(c => c.RelicKey != BaseGameModelKeys.Relics.NeowsBones))
                return SearchQueryEvaluation.NoMatch("NeowRequiredRelicMissing:" + BaseGameModelKeys.Relics.NeowsBones.Serialized);
            return (unknownSeen
                ? SearchQueryEvaluation.Unknown(missingBonesCause ?? "NoReliableOpeningRouteMatched")
                : unsupportedSeen ? SearchQueryEvaluation.Unsupported("OpeningInitialRoomsUnsupported")
                : SearchQueryEvaluation.NoMatch("NoOpeningRouteMatched")) with { RouteRejections = routeRejections };
        }

        var witnesses = routeMatches.Select(match => new SearchMatchWitness(
            document.CanonicalSeed,
            match.Route.RouteId,
            match.Route.AcquisitionOrder,
            match.Evidence.Select(item => item.ConditionId ?? item.Code).Distinct(StringComparer.Ordinal).ToArray(),
            match.Route.ContinuationFingerprint,
            null,
            match.Evidence.Select(item => item.EvidenceCode)
                .Where(code => !string.IsNullOrWhiteSpace(code.Value))
                .Distinct()
                .ToArray())
        {
            ChoicePolicyId = match.Route.Outcome?.ChoicePolicy.PolicyId ??
                match.Route.BonesRoute?.PlayerChoiceSelections?.LastOrDefault()?.ChoicePolicy.PolicyId ?? string.Empty,
            OutcomeId = match.Route.Outcome?.OutcomeId ?? string.Empty
        }).ToArray();

        return SearchQueryEvaluation.Match(
            globalEvidence.Concat(routeMatches.SelectMany(match => match.Evidence)).Distinct().ToArray(),
            witnesses.Select(item => item.OpeningRouteId).Distinct(StringComparer.Ordinal).ToArray(),
            witnesses);
    }

    private static List<OpeningRouteContext> BuildOpeningRouteContexts(IReadOnlyList<NeowChoiceResult> choices)
    {
        var contexts = new List<OpeningRouteContext>();
        foreach (NeowChoiceResult choice in choices)
        {
            if (choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones && choice.BonesOutcome is { } bones)
            {
                Dictionary<string, DistinctPlayerChoiceOutcome[]> outcomes = (bones.PlayerChoiceImpact?.RouteSets ?? Array.Empty<PlayerChoiceRouteSet>())
                    .SelectMany(set => set.DistinctOutcomes)
                    .GroupBy(outcome => outcome.SourceRouteId, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.OrderBy(outcome => outcome.OutcomeId, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
                foreach (BonesAcquisitionRouteResult route in bones.OriginalRoutes)
                {
                    OpeningRewardContinuation? continuation = route.OpeningRewardContinuation;
                    string routeId = continuation is null
                        ? $"choice.{choice.SlotIndex}.{route.RouteId}"
                        : $"choice.{choice.SlotIndex}.{continuation.Route.RouteId}";
                    DistinctPlayerChoiceOutcome[] routeOutcomes = outcomes.TryGetValue(route.RouteId, out DistinctPlayerChoiceOutcome[]? values)
                        ? values
                        : Array.Empty<DistinctPlayerChoiceOutcome>();
                    if (routeOutcomes.Length == 0)
                    {
                        contexts.Add(new OpeningRouteContext(
                            routeId,
                            choice,
                            route.AcquisitionOrder,
                            route,
                            null,
                            continuation?.ContinuationFingerprint ?? string.Empty,
                            continuation?.Precision ?? PredictionPrecision.Unknown));
                        continue;
                    }
                    foreach (DistinctPlayerChoiceOutcome outcome in routeOutcomes)
                    {
                        contexts.Add(new OpeningRouteContext(
                            routeId,
                            choice,
                            route.AcquisitionOrder,
                            route,
                            outcome,
                            continuation?.ContinuationFingerprint ?? string.Empty,
                            continuation?.Precision ?? PredictionPrecision.Unknown));
                    }
                }
                continue;
            }

            IReadOnlyList<OpeningRewardContinuation> continuations = choice.OpeningRewardContinuations?.Routes ??
                Array.Empty<OpeningRewardContinuation>();
            if (continuations.Count == 0)
            {
                // Structured Neow filtering depends on the production effect
                // projection, not on the separate opening-reward continuation
                // capability. Keep a direct selected-relic route so exact effect
                // outputs remain searchable even when no reward continuation is
                // published. Reward filters still fail closed later because this
                // route has no continuation fingerprint.
                contexts.Add(new OpeningRouteContext(
                    $"choice.{choice.SlotIndex}.selected",
                    choice,
                    new[] { choice.RelicKey },
                    null,
                    null,
                    string.Empty,
                    PredictionPrecision.Unknown));
                continue;
            }
            foreach (OpeningRewardContinuation continuation in continuations)
            {
                contexts.Add(new OpeningRouteContext(
                    $"choice.{choice.SlotIndex}.{continuation.Route.RouteId}",
                    choice,
                    continuation.Route.AcquisitionOrder,
                    null,
                    null,
                    continuation.ContinuationFingerprint,
                    continuation.Precision));
            }
        }
        return contexts;
    }

    private static OpeningRouteEvaluation EvaluateOpeningRoute(
        ExactSearchEvaluationProjection filter,
        OpeningRouteContext route,
        NeowEffectAuthoritySnapshot? effectAuthority)
    {
        var evidence = new List<SearchMatchEvidence>();
        foreach (var source in filter.StructuredNeowEffects.Select(c => c.SourceRelicKey).Distinct())
            if (!NeowChoiceCommitment.HasCompatibleRequirements(filter.StructuredNeowEffects, source))
                return OpeningRouteEvaluation.NoMatch(route, "OptionalChoiceCommitmentConflict");
        foreach (var trace in route.BonesRoute?.PlayerChoiceSelections ?? Array.Empty<PlayerChoiceSelectionTrace>())
            if (!NeowChoiceCommitment.Matches(filter.StructuredNeowEffects, trace.ChoiceRelicKey,
                    trace.ChoicePolicy, trace.ChoiceEffects))
                return OpeningRouteEvaluation.NoMatch(route, "OptionalChoiceCommitmentMismatch");
        if (route.Outcome is { } outcome && !NeowChoiceCommitment.Matches(filter.StructuredNeowEffects,
                outcome.ChoiceRelicKey, outcome.ChoicePolicy, outcome.ChoiceEffectGroups.SelectMany(g => g.OrderedItems).ToArray()))
            return OpeningRouteEvaluation.NoMatch(route, "OptionalChoiceCommitmentMismatch");
        OpeningRouteEvaluation? pending = null;

        if (filter.RequireNeowsBones && route.BonesRoute is null)
        {
            return OpeningRouteEvaluation.NoMatch(route, "NeowsBonesRouteRequired");
        }
        if (!filter.BonesRelics.IsEmpty || filter.RequiredBonesCombination.Count > 0)
        {
            if (route.BonesRoute is null || route.Choice.BonesOutcome is null)
            {
                return OpeningRouteEvaluation.NoMatch(route, "BonesRelicsRequireBonesRoute");
            }
            ModelKey[] offered = route.Choice.BonesOutcome.OfferedRelics.ToArray();
            if (!QueryKeySetPredicate.MatchesKeySet(offered, filter.BonesRelics) ||
                filter.RequiredBonesCombination.Any(key => !offered.Contains(key)))
            {
                return OpeningRouteEvaluation.NoMatch(route, "BonesRelicFilterRejected");
            }
            evidence.Add(new SearchMatchEvidence(
                "BonesRelicsMatched",
                BaseGameModelKeys.Relics.NeowsBones,
                route.RouteId,
                route.AcquisitionOrder,
                route.BonesRoute.RouteEvidenceCode,
                ConditionId: "bones-relics"));
        }
        if (filter.RequiredBonesAcquisitionOrder.Count > 0)
        {
            if (route.BonesRoute is null || !route.AcquisitionOrder.SequenceEqual(filter.RequiredBonesAcquisitionOrder))
            {
                return OpeningRouteEvaluation.NoMatch(route, "BonesAcquisitionOrderMismatch");
            }
            evidence.Add(new SearchMatchEvidence(
                "BonesAcquisitionOrderMatched",
                BaseGameModelKeys.Relics.NeowsBones,
                route.RouteId,
                route.AcquisitionOrder,
                route.BonesRoute.RouteEvidenceCode,
                ConditionId: "bones-order"));
        }

        bool hasSmall = RouteContainsRelic(route, BaseGameModelKeys.Relics.SmallCapsule);
        bool hasLarge = RouteContainsRelic(route, BaseGameModelKeys.Relics.LargeCapsule);
        if (filter.RequireSmallCapsule && !hasSmall)
        {
            return OpeningRouteEvaluation.NoMatch(route, "SmallCapsuleMissingFromRoute");
        }
        if (filter.RequireLargeCapsule && !hasLarge)
        {
            return OpeningRouteEvaluation.NoMatch(route, "LargeCapsuleMissingFromRoute");
        }

        PredictedEffect[] nestedRelicEffects = EnumerateRouteEffects(route)
            .Where(effect => effect.Kind == PredictedEffectKind.AddRelic &&
                             effect.Relation == PredictedEffectRelation.NestedRelic)
            .ToArray();
        ModelKey[] containedRelics = nestedRelicEffects
            .Where(effect => effect.TargetKey.HasValue && effect.Precision == PredictionPrecision.Exact)
            .Select(effect => effect.TargetKey!.Value)
            .ToArray();
        bool unresolvedNestedRelic = containedRelics.Length < (hasSmall ? 1 : 0) + (hasLarge ? 2 : 0) ||
            nestedRelicEffects.Any(effect => !effect.TargetKey.HasValue || effect.Precision != PredictionPrecision.Exact);
        if (containedRelics.Length > 0 && filter.CapsuleContainedRelics.Ban.Any(containedRelics.Contains))
            return OpeningRouteEvaluation.NoMatch(route, "CapsuleContainedRelicFilterRejected");
        if (!QueryKeySetPredicate.MatchesKeySet(containedRelics, filter.CapsuleContainedRelics))
        {
            if (!unresolvedNestedRelic) return OpeningRouteEvaluation.NoMatch(route, "CapsuleContainedRelicFilterRejected");
            pending = OpeningRouteEvaluation.Unknown(route, "CapsuleContainedRelicNotExact");
        }
        if (filter.CapsuleContainedRelics.Ban.Count > 0 && unresolvedNestedRelic)
        {
            pending ??= OpeningRouteEvaluation.Unknown(route, "CapsuleContainedRelicBanNotExact");
        }
        if (filter.RequireWhetstone && !containedRelics.Contains(BaseGameModelKeys.OrdinaryRelics.Whetstone))
        {
            if (!unresolvedNestedRelic) return OpeningRouteEvaluation.NoMatch(route, "WhetstoneMissingFromCapsule");
            pending ??= OpeningRouteEvaluation.Unknown(route, "WhetstonePresenceNotExact");
        }
        if (filter.RequireWarPaint && !containedRelics.Contains(BaseGameModelKeys.OrdinaryRelics.WarPaint))
        {
            if (!unresolvedNestedRelic) return OpeningRouteEvaluation.NoMatch(route, "WarPaintMissingFromCapsule");
            pending ??= OpeningRouteEvaluation.Unknown(route, "WarPaintPresenceNotExact");
        }
        if (!filter.CapsuleContainedRelics.IsEmpty || filter.RequireWhetstone || filter.RequireWarPaint)
        {
            evidence.Add(new SearchMatchEvidence(
                "CapsuleObjectiveOutputMatched",
                route.Choice.RelicKey,
                route.RouteId,
                route.AcquisitionOrder,
                route.BonesRoute?.RouteEvidenceCode ?? route.Choice.EffectEvidenceCode,
                ConditionId: "capsule-output"));
        }

        foreach ((NeowStructuredEffectSearchCondition condition, int index) in filter.StructuredNeowEffects
                     .Concat(NeowChoiceCommitment.CombinedConditions(filter.StructuredNeowEffects)).Select((item, index) => (item, index)))
        {
            StructuredNeowConditionEvaluation structured = EvaluateStructuredNeowCondition(
                route, condition, effectAuthority);
            if (structured.Disposition == SearchDisposition.NotEvaluatedByPolicy)
            {
                pending ??= OpeningRouteEvaluation.NotEvaluatedByPolicy(route, structured.FailureCode);
                continue;
            }
            if (structured.Disposition == SearchDisposition.Unknown)
            {
                pending ??= OpeningRouteEvaluation.Unknown(route, structured.FailureCode);
                continue;
            }
            if (structured.Disposition != SearchDisposition.Match)
            {
                return OpeningRouteEvaluation.NoMatch(route, structured.FailureCode);
            }
            evidence.Add(new SearchMatchEvidence(
                "NeowStructuredEffectMatched",
                condition.SourceRelicKey,
                route.RouteId,
                route.AcquisitionOrder,
                structured.EvidenceCode,
                ChoicePolicyId: route.Outcome?.ChoicePolicy.PolicyId,
                OutcomeId: route.Outcome?.OutcomeId,
                ConditionId: "neow-structured-effect-" + index));
        }

        foreach ((NeowEffectOutputSearchCondition condition, int index) in filter.EffectOutputConditions.Select((item, index) => (item, index)))
        {
            PredictedEffect[] sourceEffects = EnumerateSourceEffects(route, condition.SourceRelicKey).ToArray();
            var source = GetSourceGroups(route, condition.SourceRelicKey);
            bool unresolved = source.IsPresent && source.Precision != PredictionPrecision.Exact ||
                sourceEffects.Any(effect => effect.Precision != PredictionPrecision.Exact);
            if (sourceEffects.Length == 0)
            {
                if (unresolved)
                {
                    pending ??= OpeningRouteEvaluation.Unknown(route, "EffectOutputNotExact:" + condition.SourceRelicKey.Serialized);
                    continue;
                }
                return OpeningRouteEvaluation.NoMatch(route, "EffectOutputSourceMissing:" + condition.SourceRelicKey.Serialized);
            }
            ModelKey[] exactOutputs = sourceEffects
                .Where(effect => effect.TargetKey.HasValue && effect.Precision == PredictionPrecision.Exact)
                .Select(effect => effect.TargetKey!.Value)
                .ToArray();
            if (!QueryKeySetPredicate.MatchesKeySet(exactOutputs, condition.OutputKeys))
            {
                if (!unresolved || condition.OutputKeys.Ban.Any(exactOutputs.Contains))
                    return OpeningRouteEvaluation.NoMatch(route, "EffectOutputFilterRejected:" + condition.SourceRelicKey.Serialized);
                pending ??= OpeningRouteEvaluation.Unknown(route, "EffectOutputNotExact:" + condition.SourceRelicKey.Serialized);
                continue;
            }
            if (condition.OutputKeys.Ban.Count > 0 && unresolved)
            {
                pending ??= OpeningRouteEvaluation.Unknown(route, "EffectOutputBanNotExact:" + condition.SourceRelicKey.Serialized);
                continue;
            }
            evidence.Add(new SearchMatchEvidence(
                "NeowEffectOutputMatched",
                condition.SourceRelicKey,
                route.RouteId,
                route.AcquisitionOrder,
                sourceEffects.FirstOrDefault()?.EvidenceCode ?? default,
                ConditionId: "effect-output-" + index));
        }

        if (filter.RequiredFinalCurse.HasValue || filter.BannedFinalCurses.Count > 0)
        {
            if (route.BonesRoute is null)
            {
                return OpeningRouteEvaluation.NoMatch(route, "FinalCurseRequiresBonesRoute");
            }
            ProductRelevantProjectionStatus projectionStatus = route.Outcome?.ProjectionStatus ??
                route.BonesRoute.ProductRelevantProjectionStatus;
            if (projectionStatus == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
            {
                return OpeningRouteEvaluation.NotEvaluatedByPolicy(route, "ComplexResultNotEvaluatedByPolicy");
            }
            PredictionPrecision finalCursePrecision = route.Outcome?.FinalCursePrecision ??
                route.BonesRoute.SharedContinuation.FinalCursePrecision;
            if (finalCursePrecision != PredictionPrecision.Exact)
            {
                return OpeningRouteEvaluation.Unknown(route, "FinalCurseNotExact");
            }
            ModelKey? finalCurse = route.Outcome?.FinalCurseKey ??
                route.BonesRoute.SharedContinuation.FinalCurseKey;
            if (filter.RequiredFinalCurse.HasValue && finalCurse != filter.RequiredFinalCurse)
            {
                return OpeningRouteEvaluation.NoMatch(route, "RequiredFinalCurseMismatch");
            }
            if (finalCurse.HasValue && filter.BannedFinalCurses.Contains(finalCurse.Value))
            {
                return OpeningRouteEvaluation.NoMatch(route, "BannedFinalCurse");
            }
            evidence.Add(new SearchMatchEvidence(
                "FinalCurseMatched",
                finalCurse,
                route.RouteId,
                route.AcquisitionOrder,
                route.BonesRoute.SharedContinuation.EvidenceCode,
                ChoicePolicyId: route.Outcome?.ChoicePolicy.PolicyId,
                OutcomeId: route.Outcome?.OutcomeId,
                ConditionId: "final-curse"));
        }

        if (filter.Preset == NeowSearchPreset.BonesCapsuleAutomaticUpgradeAfterDeckChange)
        {
            if (route.BonesRoute is null)
            {
                return OpeningRouteEvaluation.NoMatch(route, "ValidationPresetRequiresBonesRoute");
            }
            if (route.BonesRoute.ProductRelevantProjectionStatus == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
            {
                return OpeningRouteEvaluation.NotEvaluatedByPolicy(route, "ComplexResultNotEvaluatedByPolicy");
            }
            if (route.Outcome is null || route.Outcome.AutomaticEffectGroups.Count == 0)
            {
                return OpeningRouteEvaluation.NoMatch(route, "DistinctOutcomeAutomaticUpgradeMissing");
            }
            if (route.Outcome.ProjectionStatus == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
            {
                return OpeningRouteEvaluation.NotEvaluatedByPolicy(route, "ComplexResultNotEvaluatedByPolicy");
            }
            if (route.Outcome.ProductRelevantProjectionPrecision != PredictionPrecision.Exact)
            {
                return OpeningRouteEvaluation.Unknown(route, "ValidationPresetOutcomeNotExact");
            }
            evidence.Add(new SearchMatchEvidence(
                "DistinctPlayerChoiceOutcomeMatched",
                route.Outcome.ChoiceRelicKey,
                route.RouteId,
                route.AcquisitionOrder,
                route.Outcome.EvidenceCodes.FirstOrDefault(),
                route.Outcome.ChoicePolicy.PolicyId,
                route.Outcome.OutcomeId,
                route.Outcome.AutomaticEffectGroups
                    .SelectMany(group => group.OrderedItems)
                    .Where(item => item.TargetKey.HasValue)
                    .Select(item => item.TargetKey!.Value)
                    .Distinct()
                    .ToArray(),
                ConditionId: "complex-route-preset"));
        }

        if (pending is not null) return pending;
        foreach (ModelKey source in route.AcquisitionOrder.Append(route.Choice.RelicKey).Distinct()
                     .Where(NeowChoiceCommitment.IsOptionalCardOffer))
        {
            ModelKey[] committed = NeowChoiceCommitment.Cards(filter.StructuredNeowEffects, source);
            evidence.Add(new SearchMatchEvidence("OptionalChoiceCommitment", source, route.RouteId, route.AcquisitionOrder,
                ChoicePolicyId: committed.Length == 0 ? "QueryCommitment.Skip" : "QueryCommitment.TakeAuthored.SkipRemainder",
                OrderedOptionKeys: committed, ConditionId: "optional-card-commitment"));
        }
        if (evidence.Count == 0)
        {
            evidence.Add(new SearchMatchEvidence(
                "OpeningRouteAvailable",
                route.Choice.RelicKey,
                route.RouteId,
                route.AcquisitionOrder,
                route.BonesRoute?.RouteEvidenceCode ?? route.Choice.EffectEvidenceCode,
                ConditionId: "opening-route"));
        }
        return OpeningRouteEvaluation.Match(route, evidence);
    }

    internal static bool IsBossIdentityUsableForSearch(BossPredictionResult boss) =>
        boss.IdentityPrecision == PredictionPrecision.Exact ||
        boss.SearchIdentityReplayable;

    private static SearchQueryEvaluation EvaluateWorld(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot authority)
    {
        var existing = EvaluateWorldIdentities(plan, document, authority);
        if (plan.Evaluation.EncounterQueues.Count == 0) return existing;
        return ProductionExactSearchEvaluator.CombineIndependentEvaluations(existing,
            EncounterQueueMatcher.Evaluate(plan.Evaluation.EncounterQueues, document.World, authority.WorldAuthority));
    }

    private static SearchQueryEvaluation EvaluateWorldIdentities(
        SearchModel plan,
        SeedPredictionFacts document,
        RuntimeContextAuthoritySnapshot authority)
    {
        if (!plan.Evaluation.RequiresWorldDomain)
        {
            return SearchQueryEvaluation.Match();
        }

        WorldPredictionResult? world = document.World;
        var evidence = new List<SearchMatchEvidence>();
        SearchQueryEvaluation variants = EvaluateVariantBossBranches(plan.Evaluation.VariantBossBranches, world, authority);
        if (variants.Disposition == SearchDisposition.NoMatch) return variants;
        evidence.AddRange(variants.Evidence);
        // A menu/target can be unknown for one Ancient while another requested
        // act already proves a mismatch. Keep its original cause, then finish
        // the other independently observed World predicates before returning it.
        SearchQueryEvaluation? unresolved = variants.Disposition == SearchDisposition.Match ? null : variants;

        foreach (ActModelKeySetFilter filter in plan.Evaluation.BossFilters)
        {
            SearchQueryEvaluation status = ValidateDomain(world?.BossStatus, world?.BossIssueCode, "Boss");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }
            BossPredictionResult[] bosses = world!.Bosses.Where(item => item.Act == filter.Act).ToArray();
            var result = QueryKeySetPredicate.MatchActBosses(bosses, filter.Act, plan.Ascension, filter.Keys);
            if (result == SearchDisposition.Unknown)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("BossIdentityNotReplayable:Act" + filter.Act);
                continue;
            }
            if (result == SearchDisposition.NoMatch) return SearchQueryEvaluation.NoMatch("BossFilterRejected:Act" + filter.Act);
            evidence.AddRange(bosses.Where(IsBossIdentityUsableForSearch).Select(boss => new SearchMatchEvidence(
                boss.IdentityPrecision == PredictionPrecision.Exact
                    ? "BossIdentityMatched"
                    : "BossIdentityMatchedCompatible",
                boss.BossKey, $"boss:act{boss.Act}:ordinal{boss.Ordinal}",
                EvidenceCode: boss.EvidenceCode, ProfileId: document.ProfileId, Act: boss.Act,
                StreamDomain: boss.RngStream, Authority: boss.Authority,
                AuthorityFingerprint: boss.AuthorityFingerprint, Ordinal: boss.Ordinal,
                ConditionId: $"boss-act-{filter.Act}")));
        }

        foreach (ActOrdinalModelKeySetFilter filter in plan.Evaluation.BossOrdinalFilters)
        {
            SearchQueryEvaluation status = ValidateDomain(world?.BossStatus, world?.BossIssueCode, "Boss");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }
            BossPredictionResult? boss = world!.Bosses.FirstOrDefault(item => item.Act == filter.Act && item.Ordinal == filter.Ordinal);
            if (boss is null || !IsBossIdentityUsableForSearch(boss))
            {
                unresolved ??= SearchQueryEvaluation.Unknown($"BossOrdinalNotReplayable:Act{filter.Act}:Ordinal{filter.Ordinal}");
                continue;
            }
            if (!QueryKeySetPredicate.MatchesKeySet(new[] { boss.BossKey }, filter.Keys))
                return SearchQueryEvaluation.NoMatch($"BossOrdinalFilterRejected:Act{filter.Act}:Ordinal{filter.Ordinal}");
            evidence.Add(new SearchMatchEvidence(
                boss.IdentityPrecision == PredictionPrecision.Exact
                    ? "BossOrdinalIdentityMatched"
                    : "BossOrdinalIdentityMatchedCompatible",
                boss.BossKey, $"boss:act{boss.Act}:ordinal{boss.Ordinal}",
                EvidenceCode: boss.EvidenceCode, ProfileId: document.ProfileId, Act: boss.Act,
                StreamDomain: boss.RngStream, Authority: boss.Authority,
                AuthorityFingerprint: boss.AuthorityFingerprint, Ordinal: boss.Ordinal,
                ConditionId: $"boss-act-{filter.Act}-ordinal-{filter.Ordinal}"));
        }

        return EvaluateAncientOffers(document, plan.Evaluation.AncientBranchConditions, plan.Evaluation.AncientIdentityFilters,
            plan.Evaluation.AncientOptionFilters, plan.Evaluation.AncientSeaGlassTargetFilters, evidence, unresolved);
    }

    // Checking a menu never requires taking an option or projecting its effects.
    internal static SearchQueryEvaluation? NeowOfferFailure(NeowSeedObservation? section, ModelKeySetFilter relics,
        NeowOfferWhitelistSearchCondition? whitelist, out NeowChoiceResult[] choices,
        NeowOfferCatalog? catalog = null, ModelKey? selected = null)
    {
        choices = [];
        if (section?.Status == SeedDomainEvaluationStatus.Unsupported)
            return SearchQueryEvaluation.Unsupported("NeowDomainUnsupported:" + section.IssueCode);
        if (section is not null && section.Status != SeedDomainEvaluationStatus.Evaluated)
            return SearchQueryEvaluation.Unknown("NeowDomainUnknown:" + section.IssueCode);
        choices = (section?.Choices ?? []).OrderBy(choice => choice.SlotIndex).ToArray();
        if (choices.Length == 0 || choices.Any(choice => choice.IdentityPrecision != PredictionPrecision.Exact))
            return SearchQueryEvaluation.Unknown("NeowIdentityNotExact");
        var choiceKeys = choices is [{ PartyMenu: { } complete }] ? complete : choices.Select(choice => choice.RelicKey).ToArray();
        if (catalog is { PossibleExtraOffers.IsDefaultOrEmpty: false } &&
            NeowOfferWhitelist.DependsOnExtra(choiceKeys, catalog.PossibleExtraOffers, relics, whitelist, selected))
            return SearchQueryEvaluation.Unknown("NeowAdditionalOfferUnobserved");
        if (!QueryKeySetPredicate.MatchesKeySet(choiceKeys, relics))
            return SearchQueryEvaluation.NoMatch("NeowIdentityFilterRejectedColdPath");
        if (!NeowOfferWhitelist.Matches(whitelist, choiceKeys))
            return SearchQueryEvaluation.NoMatch("NeowOfferWhitelistRejected");
        return null;
    }

    // Each act can also be inspected independently, with its original alternatives
    // and the current seat's offers. Exact keeps prior evidence and pending causes.
    internal static SearchQueryEvaluation EvaluateAncientOffers(SeedPredictionFacts document,
        IReadOnlyList<AncientSearchBranchCondition> branches, IReadOnlyList<ActModelKeySetFilter> identities,
        IReadOnlyList<ActModelKeySetFilter> optionsByAct, IReadOnlyList<ActModelKeySetFilter> seaGlassTargets,
        List<SearchMatchEvidence>? evidence = null, SearchQueryEvaluation? unresolved = null)
    {
        evidence ??= [];
        var world = document.World;
        foreach (IGrouping<int, AncientSearchBranchCondition> actBranches in
                 branches.GroupBy(condition => condition.Act).OrderBy(group => group.Key))
        {
            SearchQueryEvaluation status = ValidateDomain(world?.AncientStatus, world?.AncientIssueCode, "Ancient");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }

            AncientPredictionResult? ancient = world!.Ancients.FirstOrDefault(item => item.Act == actBranches.Key);
            if (ancient is null || ancient.IdentityPrecision != PredictionPrecision.Exact)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("AncientBranchIdentityNotExact:Act" + actBranches.Key);
                continue;
            }

            var rows = actBranches.Where(item => item.AncientKey == ancient.AncientKey).ToArray();
            // Rows are alternatives even when they bind the same Ancient. Keep
            // each row's option/SeaGlass conjunction intact, and preserve Unknown
            // when no row matches but at least one cannot yet be evaluated.
            SearchDisposition RowDisposition(AncientSearchBranchCondition row)
            {
                if (row.OptionAny.Count > 0)
                {
                    var disposition = QueryKeySetPredicate.MatchVisibleAncientOptions(ancient.OptionsEvaluationStatus, ancient.Options, new(row.OptionAny, [], []));
                    if (disposition != SearchDisposition.Match) return disposition;
                }
                if (row.SeaGlassTargetAny.Count > 0)
                {
                    if (!AncientOptionsEvaluated(ancient.OptionsEvaluationStatus)) return SearchDisposition.Unknown;
                    var sea = ancient.Options.FirstOrDefault(o => o.IsVisible && o.OptionKey == SeaGlassKey);
                    if (sea is null) return SearchDisposition.NoMatch;
                    if (sea.CharacterTarget is not { Precision: PredictionPrecision.Exact, CharacterKey: { } target })
                        return SearchDisposition.Unknown;
                    if (!row.SeaGlassTargetAny.Contains(target, ModelKeyComparer.Instance)) return SearchDisposition.NoMatch;
                }
                return SearchDisposition.Match;
            }
            AncientSearchBranchCondition? branch = rows.FirstOrDefault(row => RowDisposition(row) == SearchDisposition.Match) ??
                rows.FirstOrDefault(row => RowDisposition(row) == SearchDisposition.Unknown) ?? rows.FirstOrDefault();
            if (branch is null)
            {
                return SearchQueryEvaluation.NoMatch("AncientBranchIdentityRejected:Act" + actBranches.Key);
            }

            string conditionId = $"ancient-act-{branch.Act}-row-{branch.AncientKey.Entry}";
            evidence.Add(new SearchMatchEvidence(
                "AncientBranchIdentityMatched", ancient.AncientKey, $"ancient:act{ancient.Act}",
                EvidenceCode: ancient.IdentityEvidenceCode, ProfileId: document.ProfileId, Act: ancient.Act,
                StreamDomain: ancient.IdentityRngStream, Authority: ancient.Authority,
                AuthorityFingerprint: ancient.AuthorityFingerprint,
                ConditionId: conditionId));

            if (branch.OptionAny.Count > 0)
            {
                var disposition = QueryKeySetPredicate.MatchVisibleAncientOptions(ancient.OptionsEvaluationStatus, ancient.Options, new(branch.OptionAny, [], []));
                if (disposition == SearchDisposition.Unknown)
                {
                    unresolved ??= SearchQueryEvaluation.Unknown("AncientBranchOptionsNotExact:Act" + branch.Act);
                    continue;
                }
                AncientOptionPredictionResult[] visibleOptions = ancient.Options
                    .Where(option => option.IsVisible && option.OptionPrecision == PredictionPrecision.Exact)
                    .ToArray();
                AncientOptionPredictionResult? matchedOption = visibleOptions.FirstOrDefault(option =>
                    branch.OptionAny.Contains(option.OptionKey, ModelKeyComparer.Instance));
                if (matchedOption is null)
                {
                    return SearchQueryEvaluation.NoMatch("AncientBranchOptionAnyRejected:Act" + branch.Act);
                }

                ModelKey[] orderedOptions = visibleOptions.Select(option => option.OptionKey).ToArray();
                evidence.Add(new SearchMatchEvidence(
                    "AncientBranchOptionAnyMatched", matchedOption.OptionKey, $"ancient-options:act{ancient.Act}",
                    EvidenceCode: matchedOption.EvidenceCode, ProfileId: document.ProfileId, Act: ancient.Act,
                    StreamDomain: ancient.OptionRngStream, Authority: ancient.Authority,
                    AuthorityFingerprint: ancient.AuthorityFingerprint, OrderedOptionKeys: orderedOptions,
                    Ordinal: matchedOption.Ordinal,
                    ConditionId: conditionId + "-options"));
            }

            if (branch.SeaGlassTargetAny.Count > 0)
            {
                if (!AncientOptionsEvaluated(ancient.OptionsEvaluationStatus))
                {
                    unresolved ??= SearchQueryEvaluation.Unknown("AncientBranchSeaGlassOptionsNotEvaluated:Act" + branch.Act);
                    continue;
                }
                AncientOptionPredictionResult? seaGlass = ancient.Options.FirstOrDefault(option =>
                    option.IsVisible && option.OptionKey == SeaGlassKey);
                if (seaGlass is null)
                {
                    return SearchQueryEvaluation.NoMatch("AncientBranchSeaGlassOptionMissing:Act" + branch.Act);
                }
                AncientOptionCharacterTargetProjection? target = seaGlass.CharacterTarget;
                if (target is null || target.Precision != PredictionPrecision.Exact || !target.CharacterKey.HasValue)
                {
                    unresolved ??= SearchQueryEvaluation.Unknown("AncientBranchSeaGlassTargetNotExact:Act" + branch.Act);
                    continue;
                }
                if (!branch.SeaGlassTargetAny.Contains(target.CharacterKey.Value, ModelKeyComparer.Instance))
                {
                    return SearchQueryEvaluation.NoMatch("AncientBranchSeaGlassTargetRejected:Act" + branch.Act);
                }
                evidence.Add(new SearchMatchEvidence(
                    "AncientBranchSeaGlassTargetMatched", target.CharacterKey, $"ancient-seaglass:act{branch.Act}",
                    EvidenceCode: target.EvidenceCode, Act: branch.Act,
                    ConditionId: conditionId + "-sea-glass-target"));
            }
        }

        foreach (ActModelKeySetFilter filter in identities)
        {
            SearchQueryEvaluation status = ValidateDomain(world?.AncientStatus, world?.AncientIssueCode, "Ancient");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }
            AncientPredictionResult? ancient = world!.Ancients.FirstOrDefault(item => item.Act == filter.Act);
            if (ancient is null || ancient.IdentityPrecision != PredictionPrecision.Exact)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("AncientIdentityNotExact:Act" + filter.Act);
                continue;
            }
            if (!QueryKeySetPredicate.MatchesKeySet(new[] { ancient.AncientKey }, filter.Keys))
                return SearchQueryEvaluation.NoMatch("AncientIdentityFilterRejected:Act" + filter.Act);
            evidence.Add(new SearchMatchEvidence(
                "AncientIdentityMatched", ancient.AncientKey, $"ancient:act{ancient.Act}",
                EvidenceCode: ancient.IdentityEvidenceCode, ProfileId: document.ProfileId, Act: ancient.Act,
                StreamDomain: ancient.IdentityRngStream, Authority: ancient.Authority,
                AuthorityFingerprint: ancient.AuthorityFingerprint,
                ConditionId: $"ancient-act-{filter.Act}"));
        }

        foreach (ActModelKeySetFilter filter in optionsByAct)
        {
            if (filter.Act == 1)
            {
                var neow = (document.Neow?.Choices ?? []).ToArray();
                if (neow.Length == 0 || neow.Any(c => c.IdentityPrecision != PredictionPrecision.Exact))
                {
                    unresolved ??= SearchQueryEvaluation.Unknown("Act1NeowOptionsNotExact");
                    continue;
                }
                var offered = neow.Select(c => c.RelicKey).ToArray();
                if (!QueryKeySetPredicate.MatchesKeySet(offered, filter.Keys))
                    return SearchQueryEvaluation.NoMatch("Act1NeowOptionFilterRejected");
                evidence.Add(new SearchMatchEvidence("Act1NeowOptionsMatched", Act: 1,
                    OrderedOptionKeys: offered, ConditionId: "ancient-options-act-1"));
                continue;
            }
            SearchQueryEvaluation status = ValidateDomain(world?.AncientStatus, world?.AncientIssueCode, "Ancient");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }
            AncientPredictionResult? ancient = world!.Ancients.FirstOrDefault(item => item.Act == filter.Act);
            if (ancient is null || ancient.IdentityPrecision != PredictionPrecision.Exact)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("AncientIdentityNotExact:Act" + filter.Act);
                continue;
            }
            var disposition = QueryKeySetPredicate.MatchVisibleAncientOptions(ancient.OptionsEvaluationStatus, ancient.Options, filter.Keys);
            if (disposition == SearchDisposition.Unknown)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("AncientOptionsNotExact:Act" + filter.Act);
                continue;
            }
            if (disposition == SearchDisposition.NoMatch)
                return SearchQueryEvaluation.NoMatch("AncientOptionFilterRejected:Act" + filter.Act);
            ModelKey[] options = ancient.Options.Where(option => option.IsVisible && option.OptionPrecision == PredictionPrecision.Exact)
                .Select(option => option.OptionKey).ToArray();
            evidence.Add(new SearchMatchEvidence(
                "AncientOptionsMatched", ancient.AncientKey, $"ancient-options:act{ancient.Act}",
                EvidenceCode: ancient.OptionEvidenceCode, ProfileId: document.ProfileId, Act: ancient.Act,
                StreamDomain: ancient.OptionRngStream, Authority: ancient.Authority,
                AuthorityFingerprint: ancient.AuthorityFingerprint, OrderedOptionKeys: options,
                ConditionId: $"ancient-options-act-{filter.Act}"));
        }

        foreach (ActModelKeySetFilter filter in seaGlassTargets)
        {
            if (filter.Act == 1)
            {
                // Act 1 belongs to Neow, whose offer catalog cannot contain Sea
                // Glass. A target-only refinement is vacuous when it is absent.
                evidence.Add(new SearchMatchEvidence("SeaGlassTargetNotApplicable", Act: 1,
                    ConditionId: "sea-glass-target-act-1"));
                continue;
            }
            SearchQueryEvaluation status = ValidateDomain(world?.AncientStatus, world?.AncientIssueCode, "Ancient");
            if (status.Disposition != SearchDisposition.Match)
            {
                unresolved ??= status;
                continue;
            }
            AncientPredictionResult? ancient = world!.Ancients.FirstOrDefault(item => item.Act == filter.Act);
            if (ancient is null || !AncientOptionsEvaluated(ancient.OptionsEvaluationStatus))
            {
                unresolved ??= SearchQueryEvaluation.Unknown("AncientOptionsNotEvaluatedForSeaGlass:Act" + filter.Act);
                continue;
            }
            AncientOptionPredictionResult? seaGlass = ancient.Options.FirstOrDefault(option => option.IsVisible && option.OptionKey == SeaGlassKey);
            if (seaGlass is null)
            {
                // Target is a refinement only. Requiring SeaGlass itself is an
                // independent AncientOption filter.
                evidence.Add(new SearchMatchEvidence(
                    "SeaGlassTargetNotApplicable", ancient.AncientKey, $"ancient-seaglass:act{filter.Act}",
                    EvidenceCode: ancient.OptionEvidenceCode, Act: filter.Act,
                    ConditionId: $"sea-glass-target-act-{filter.Act}"));
                continue;
            }
            AncientOptionCharacterTargetProjection? target = seaGlass.CharacterTarget;
            if (target is null || target.Precision != PredictionPrecision.Exact || !target.CharacterKey.HasValue)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("SeaGlassTargetNotExact:Act" + filter.Act);
                continue;
            }
            if (!QueryKeySetPredicate.MatchesKeySet(new[] { target.CharacterKey.Value }, filter.Keys))
                return SearchQueryEvaluation.NoMatch("SeaGlassTargetFilterRejected:Act" + filter.Act);
            evidence.Add(new SearchMatchEvidence(
                "SeaGlassTargetMatched", target.CharacterKey, $"ancient-seaglass:act{filter.Act}",
                EvidenceCode: target.EvidenceCode, Act: filter.Act,
                ConditionId: $"sea-glass-target-act-{filter.Act}"));
        }

        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    private static SearchQueryEvaluation EvaluateVariantBossBranches(
        IReadOnlyList<VariantScopedBossBranch> branches,
        WorldPredictionResult? world,
        RuntimeContextAuthoritySnapshot authority)
    {
        if (branches.Count == 0) return SearchQueryEvaluation.Match();
        var selected = authority.WorldAuthority?.Beta109Generation;
        if (selected is null || !selected.SelectedActsExact)
            return SearchQueryEvaluation.Unknown("VariantSelectedActsNotExact");
        var evidence = new List<SearchMatchEvidence>();
        SearchQueryEvaluation? unresolved = null;
        foreach (var group in branches.GroupBy(b => b.Act).OrderBy(g => g.Key))
        {
            if (selected.SelectedActs.Count < group.Key)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("VariantSelectedActMissing:Act" + group.Key);
                continue;
            }
            ModelKey actual = selected.SelectedActs[group.Key - 1];
            if (!actual.IsValid)
            {
                unresolved ??= SearchQueryEvaluation.Unknown("VariantSelectedActInvalid:Act" + group.Key);
                continue;
            }
            var result = CompareBossBranches(group, group.Key, actual, world);
            if (result.Disposition == SearchDisposition.NoMatch) return result;
            if (result.Disposition == SearchDisposition.Match)
            {
                evidence.Add(new SearchMatchEvidence("VariantBossBranchMatched", actual,
                    Act: group.Key, AuthorityFingerprint: selected.SnapshotFingerprint,
                    ConditionId: "variant-boss-act-" + group.Key));
            }
            else unresolved ??= result;
        }
        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    internal static SearchQueryEvaluation CompareBossBranches(IEnumerable<VariantScopedBossBranch> branches,
        int act, ModelKey actual, WorldPredictionResult? world)
    {
        var rows = branches.Where(b => b.Act == act && b.VariantKey == actual).ToArray();
        if (rows.Length == 0) return SearchQueryEvaluation.NoMatch("VariantParentRejected:Act" + act);

        SearchQueryEvaluation Boss(ModelKeySetFilter predicate, int ordinal, bool requiresObservation = false)
        {
            if (predicate.IsEmpty && !requiresObservation) return SearchQueryEvaluation.Match();
            SearchQueryEvaluation status = ValidateDomain(world?.BossStatus, world?.BossIssueCode, "Boss");
            if (status.Disposition != SearchDisposition.Match) return status;
            var boss = world!.Bosses.FirstOrDefault(b => b.Act == act && b.Ordinal == ordinal);
            if (boss is null || !IsBossIdentityUsableForSearch(boss))
                return SearchQueryEvaluation.Unknown($"VariantBossNotReplayable:Act{act}:Ordinal{ordinal}");
            return QueryKeySetPredicate.MatchesKeySet([boss.BossKey], predicate)
                ? SearchQueryEvaluation.Match()
                : SearchQueryEvaluation.NoMatch($"VariantBossRejected:Act{act}:Ordinal{ordinal}");
        }
        var results = rows.Select(row => ProductionExactSearchEvaluator.CombineIndependentEvaluations(
            Boss(row.FirstBoss, 1), row.IncludesSecondBoss ? Boss(row.SecondBoss, 2, requiresObservation: true) : SearchQueryEvaluation.Match())).ToArray();
        return results.FirstOrDefault(r => r.Disposition == SearchDisposition.Match)
            ?? results.FirstOrDefault(r => r.Disposition != SearchDisposition.NoMatch)
            ?? SearchQueryEvaluation.NoMatch("VariantBossBranchesRejected:Act" + act);
    }

    private static bool UsesRouteRelicBags(SearchModel plan) => plan.Evaluation.HasInitialBagConditions &&
        plan.Evaluation.TransformationAggregate?.AnyBonesCompanion == true && plan.Evaluation.NeowRoute is not null;

    private static SearchQueryEvaluation EvaluateRouteRelicSequences(SearchModel plan, SeedPredictionFacts document,
        OpeningRouteContext route)
    {
        var removed = RouteCapsulePickups(route);
        return removed is null ? SearchQueryEvaluation.Unknown("TransformationAggregate.RouteCapsuleGrantsUnknown") :
            EvaluateRelicSequences(plan, document, removed);
    }

    // Analysis has a selected route, but no implicit choice of an optional
    // outcome. Only removals common to the selected route's outcomes are safe.
    internal static IReadOnlyList<ModelKey>? BonesCapsulePickups(NeowChoiceResult? choice, string routeId)
    {
        if (choice?.BonesOutcome is null || choice.RelicKey != BaseGameModelKeys.Relics.NeowsBones)
            return null;
        IReadOnlyList<ModelKey>? result = null;
        foreach (var route in DisplayedOpeningRoutes(choice, routeId))
        {
            if (!route.AcquisitionOrder.Contains(BaseGameModelKeys.Relics.LeafyPoultice)) return null;
            var pickups = RouteCapsulePickups(route);
            if (pickups is null || result is not null && !result.SequenceEqual(pickups)) return null;
            result = pickups;
        }
        return result;
    }

    private static IEnumerable<OpeningRouteContext> DisplayedOpeningRoutes(NeowChoiceResult choice, string routeId) =>
        BuildOpeningRouteContexts([choice]).Where(route => routeId.Length == 0 || route.RouteId == routeId ||
            route.RouteId == $"choice.{choice.SlotIndex}.{routeId}" || route.BonesRoute?.RouteId == routeId);

    private static IReadOnlyList<ModelKey>? RouteCapsulePickups(OpeningRouteContext route)
    {
        var removed = new List<ModelKey>();
        foreach (var pickup in route.AcquisitionOrder)
        {
            int count = pickup == BaseGameModelKeys.Relics.SmallCapsule ? 1 :
                pickup == BaseGameModelKeys.Relics.LargeCapsule ? 2 : 0;
            if (count == 0) continue;
            var grants = EnumerateSourceEffects(route, pickup).Where(e => e.Kind == PredictedEffectKind.AddRelic &&
                e.Relation == PredictedEffectRelation.NestedRelic).ToArray();
            if (grants.Any(e => e.TargetKey is null || e.Precision != PredictionPrecision.Exact || e.Multiplicity <= 0) ||
                grants.Sum(e => e.Multiplicity) != count)
                return null;
            removed.AddRange(grants.SelectMany(e => Enumerable.Repeat(e.TargetKey!.Value, e.Multiplicity)));
        }
        return removed;
    }

    private static SearchQueryEvaluation EvaluateRelicSequences(
        SearchModel plan,
        SeedPredictionFacts document, IReadOnlyList<ModelKey>? removed = null)
    {
        if (!plan.Evaluation.HasInitialBagConditions)
        {
            return SearchQueryEvaluation.Match();
        }
        RelicSequencePredictionResult? prediction = document.Relics;
        SearchQueryEvaluation status = ValidateDomain(prediction?.Status, prediction?.IssueCode, "RelicSequence");
        if (status.Disposition != SearchDisposition.Match) return status;
        if (prediction is null || prediction.Status != SeedDomainEvaluationStatus.Evaluated)
            return SearchQueryEvaluation.Unknown("RelicSequencePredictionMissingOrUnknown");

        var evidence = new List<SearchMatchEvidence>();
        SearchQueryEvaluation? unresolvedRelic = null;
        foreach ((RelicSequenceSearchCondition condition, int index) in plan.Evaluation.RelicSequenceConditions.Select((item, index) => (item, index)))
        {
            var window = RelicSequenceWindow.Compare(prediction, condition, removed ?? plan.Evaluation.DeclaredCapsuleContents, index);
            if (window.Disposition == SearchDisposition.NoMatch) return SearchQueryEvaluation.NoMatch(window.Issue);
            if (window.Disposition == SearchDisposition.Unknown)
                unresolvedRelic ??= SearchQueryEvaluation.Unknown(window.Issue);
            else evidence.Add(window.Evidence(condition, index, prediction.GetPlayerLane(condition.Lane)!.EvidenceCode));
        }
        int shopSequenceIndex = 0;
        RelicSequenceLaneResult? shopLane = prediction.GetPlayerLane(RelicSequenceKind.Shop);
        foreach (RelicShopSequenceSearchCondition condition in plan.Evaluation.RelicShopSequenceConditions)
        {
            RelicSequenceEntryResult[] range = (shopLane?.Entries ?? []).TakeWhile(e => e.Precision == PredictionPrecision.Exact)
                .Where(item => item.Position <= condition.Count)
                .OrderBy(item => item.Position)
                .ToArray();
            bool complete = shopLane?.Precision == PredictionPrecision.Exact && range.Length >= Math.Min(condition.Count, shopLane.TotalCount);
            bool? match = ShopSequenceSemantics.MatchPrefix(range.Select(item => item.RelicKey).ToArray(),
                condition.Count, condition.OrderMode, condition.Slots, complete);
            if (match is null)
            {
                unresolvedRelic ??= SearchQueryEvaluation.Unknown($"RelicShopSequenceRangeNotExact:{condition.Count}:{shopLane?.IssueCode}");
                shopSequenceIndex++;
                continue;
            }
            if (match == false)
                return SearchQueryEvaluation.NoMatch($"RelicShopSequenceRejected:{shopSequenceIndex}");
            evidence.Add(new SearchMatchEvidence(
                "RelicShopSequenceMatched",
                null,
                "relic-sequence:shop",
                EvidenceCode: shopLane?.EvidenceCode ?? default,
                ConditionId: "relic-shop-sequence-" + shopSequenceIndex));
            shopSequenceIndex++;
        }
        if (Semantics.TransformationAggregateCondition.HasFixedBonesRelicContinuation(plan.CompiledSearch.NormalizedQuery))
            evidence.Add(new SearchMatchEvidence("FixedBonesRelicContinuationMatched",
                EvidenceCode: new(plan.Evaluation.TransformationAggregate?.Opening == TransformationOpening.BonesLeafyNewLeaf
                    ? "RelicContinuation.FixedBonesLeafyNewLeaf.UnchangedInitialBags"
                    : "RelicContinuation.FixedBones.DeclaredCapsuleContents"),
                StreamDomain: "up_front", ConditionId: "fixed-bones-relic-continuation"));
        return unresolvedRelic ?? SearchQueryEvaluation.Match(evidence);
    }

    private static SearchQueryEvaluation EvaluateEventSequences(
        SearchModel plan, SeedPredictionFacts document, RuntimeContextAuthoritySnapshot authority)
    {
        if (!plan.Evaluation.RequiresEventSequenceDomain)
        {
            return SearchQueryEvaluation.Match();
        }
        var prediction = document.World?.EventPoolSequencePrediction;
        var generation = authority.WorldAuthority?.Beta109Generation;
        var excluded = generation is { WorldGenerationHooksExact: true } ? generation.EventAuthority.EpochsInFilterOrder
            .Where(epoch => epoch.MembershipExact && epoch.RevealFactExact && !epoch.IsRevealed)
            .SelectMany(epoch => epoch.OrderedMemberKeys).ToHashSet() : null;
        SearchQueryEvaluation? unresolved = null;
        var evidence = new List<SearchMatchEvidence>();
        foreach ((EventSequenceSearchCondition condition, int index) in plan.Evaluation.EventSequenceConditions.Select((item, index) => (item, index)))
        {
            if (excluded is { Count: > 0 } &&
                !generation!.OrderedActCatalog.Any(a => a.Act == condition.Act &&
                    (generation.UsesFirstRunQueue(a, authority.WorldAuthority?.EncounterNumberOfRuns) ||
                     generation.EventOrderUnknown(a, authority.WorldAuthority?.EncounterNumberOfRuns))) &&
                (condition.Keys.All.Any(excluded.Contains) ||
                condition.Keys.Any.Count > 0 && condition.Keys.Any.All(excluded.Contains)))
                return SearchQueryEvaluation.NoMatch($"EventSequenceEpochExcluded:Act{condition.Act}:{index}");

            var act = prediction?.Acts.FirstOrDefault(item => item.Act == condition.Act);
            if (act?.Precision != PredictionPrecision.Exact || act.RawEntries.Any(entry => entry.Precision != PredictionPrecision.Exact))
            {
                var status = ValidateDomain(prediction?.Status, prediction?.IssueCode, "EventSequence");
                unresolved ??= status.Disposition == SearchDisposition.Match
                    ? SearchQueryEvaluation.Unknown("EventSequenceActNotExact:Act" + condition.Act) : status;
                continue;
            }
            // Always use the production effective queue. RawEntries is diagnostic only.
            var range = act.Entries.Where(item => condition.Covers(item.Ordinal, item.Source)).ToArray();
            if (condition.RangeMode == SearchSequenceRangeMode.ExactSlot && range.Length == 0)
            {
                // A source mismatch is a definite NoMatch, while a missing absolute
                // slot means the effective queue is too short and is also definite.
                return SearchQueryEvaluation.NoMatch($"EventSequenceSlotRejected:Act{condition.Act}:{condition.RangeValue}");
            }
            if (range.Any(item => item.Precision != PredictionPrecision.Exact))
            {
                unresolved ??= SearchQueryEvaluation.Unknown($"EventSequenceRangeNotExact:Act{condition.Act}:{condition.RangeValue}");
                continue;
            }
            if (!QueryKeySetPredicate.MatchesKeySet(range.Select(item => item.EventKey), condition.Keys))
                return SearchQueryEvaluation.NoMatch($"EventSequenceConditionRejected:Act{condition.Act}:{index}");
            // A prefix is not witnessed by its first entry. Keep one slot per
            // required identity and a single alternative if All did not supply it.
            // A pure exclusion has no positive target to attribute to a room.
            var keys = condition.Keys;
            if (keys.Any.Count == 0 && keys.All.Count == 0)
                Record(null, condition.RangeMode == SearchSequenceRangeMode.ExactSlot ? condition.RangeValue : null);
            else
            {
                bool any = keys.Any.Count > 0 && !keys.All.Any(keys.Any.Contains);
                foreach (var item in range)
                {
                    if (keys.All.Contains(item.EventKey)) Record(item.EventKey, item.Ordinal);
                    else if (any && keys.Any.Contains(item.EventKey))
                    {
                        Record(item.EventKey, item.Ordinal);
                        any = false;
                    }
                }
            }

            void Record(ModelKey? key, int? ordinal) => evidence.Add(new SearchMatchEvidence(
                "EffectiveEventSequenceConditionMatched", key, $"event-effective:act{condition.Act}",
                EvidenceCode: act.EvidenceCode, Act: condition.Act, StreamDomain: act.RngStream,
                Ordinal: ordinal, ConditionId: "event-sequence-" + index));
        }
        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    private static RewardRouteEvaluation EvaluateRewardConditions(
        ExactSearchEvaluationProjection filter,
        NormalCombatRewardRoutePredictionResult route,
        IReadOnlyList<NormalCombatRewardSearchCondition> legacyConditions,
        IReadOnlyList<ModelKey>? availableCardIdentities, int player)
    {
        var hits = new CombatRewardHitBuilder(player, route);
        var ids = new List<string>();
        var evidence = new List<EvidenceCode>();
        int? representative = null;
        string? unresolved = null;
        CombatRewardWindow? window = null;
        if (legacyConditions.Count > 0)
        {
            window = CombatRewardWindow.From(route);
            for (int index = 0; index < legacyConditions.Count; index++)
            {
                var row = legacyConditions[index];
                if (row.IsEmpty) continue;
                var status = window.Legacy(row, out int ordinal);
                if (status == SearchDisposition.NoMatch)
                    return RewardRouteEvaluation.NoMatch("RewardConditionRejected:" + index);
                if (status != SearchDisposition.Match)
                {
                    unresolved ??= route.Battles.Any(b => row.BattleOrdinal == 0
                            ? b.BattleOrdinal is >= 1 and <= 3 : b.BattleOrdinal == row.BattleOrdinal)
                        ? "RewardConditionNotReliablyEvaluated:" + index : "RewardBattleMissing:" + row.BattleOrdinal;
                    continue;
                }
                ids.Add("normal-combat-reward-condition-" + index);
                Record(ordinal);
                hits.Legacy(row, ordinal, window[ordinal]);
            }
        }
        if (filter.CombatCardExclusion is { IsEmpty: false } exclusion)
        {
            var result = CombatCardExclusionMatcher.Evaluate(exclusion, route, availableCardIdentities);
            if (result.Disposition == SearchDisposition.NoMatch) return RewardRouteEvaluation.NoMatch(result.FailureCode);
            if (result.Disposition != SearchDisposition.Match) unresolved ??= result.FailureCode;
            else
            {
                ids.Add(exclusion.Mode == CombatCardCollectionMode.AnyOffered ? "combat-card-any-offered" : "combat-card-exclusion");
                var decisive = result.Evidence.FirstOrDefault();
                representative ??= decisive?.Ordinal;
                if (decisive is { Code: "CombatCardCollection.AnyOffered", RelatedKey: { } member, Ordinal: { } at })
                    hits.Card(at, member, default);
                evidence.AddRange(route.Battles.Where(b => b.BattleOrdinal >= 1 && b.BattleOrdinal <= exclusion.BattleCount)
                    .OrderBy(b => b.BattleOrdinal).Select(b => b.EvidenceCode));
            }
        }
        CombatRewardAssignment cardAssignment = default, potionAssignment = default;
        if (filter.CombatCardRewardSequence is { IsEmpty: false } cards &&
            !Accept(cardAssignment = (window ??= CombatRewardWindow.From(route)).Cards(cards), cards.OrderMode,
                "CombatCardRewardSequence", "combat-card-reward-"))
            return RewardRouteEvaluation.NoMatch("CombatCardRewardSequenceRejected");
        if (filter.CombatPotionRewardSequence is { IsEmpty: false } potions &&
            !Accept(potionAssignment = (window ??= CombatRewardWindow.From(route)).Potions(potions), potions.OrderMode,
                "CombatPotionRewardSequence", "combat-potion-reward-"))
            return RewardRouteEvaluation.NoMatch("CombatPotionRewardSequenceRejected");

        // Each independent contradiction rejects this opening, even if a
        // different obligation could not be checked.
        if (unresolved is not null) return RewardRouteEvaluation.Unknown(unresolved);
        if (cardAssignment.Battles is { Length: > 0 })
            hits.Cards(filter.CombatCardRewardSequence!, cardAssignment, window!);
        if (potionAssignment.Battles is { Length: > 0 })
            hits.Potions(filter.CombatPotionRewardSequence!, potionAssignment, window!);
        return RewardRouteEvaluation.Match(ids, representative,
            evidence.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Distinct().ToArray(), hits.Finish());

        bool Accept(CombatRewardAssignment assignment, CombatRewardSequenceOrderMode mode, string issue, string prefix)
        {
            if (assignment.Disposition == SearchDisposition.NoMatch) return false;
            if (assignment.Disposition != SearchDisposition.Match) unresolved ??= issue + "NotReliablyEvaluated";
            int index = 0;
            foreach (int ordinal in assignment.Battles)
            {
                ids.Add(prefix + (mode == CombatRewardSequenceOrderMode.Ordered ? "slot-" + ordinal : "target-" + ++index));
                Record(ordinal);
            }
            return true;
        }

        void Record(int ordinal)
        {
            representative ??= ordinal;
            evidence.Add(route.Battles.First(b => b.BattleOrdinal == ordinal).EvidenceCode);
        }
    }

    private static SearchQueryEvaluation ValidateDomain(SeedDomainEvaluationStatus? status, string? issue, string domain)
    {
        if (status is null) return SearchQueryEvaluation.Unknown(domain + "SectionMissing");
        if (status == SeedDomainEvaluationStatus.Unsupported)
            return SearchQueryEvaluation.Unsupported(domain + "DomainUnsupported:" + issue);
        if (status != SeedDomainEvaluationStatus.Evaluated)
            return SearchQueryEvaluation.Unknown(domain + "DomainUnknown:" + issue);
        return SearchQueryEvaluation.Match();
    }

    private static bool AncientOptionsEvaluated(AncientOptionsEvaluationStatus status) =>
        status is AncientOptionsEvaluationStatus.EvaluatedNonEmpty or
            AncientOptionsEvaluationStatus.EvaluatedKnownEmpty or
            AncientOptionsEvaluationStatus.EvaluatedLocked;

    private static StructuredNeowConditionEvaluation EvaluateStructuredNeowCondition(
        OpeningRouteContext route,
        NeowStructuredEffectSearchCondition condition,
        NeowEffectAuthoritySnapshot? authority)
    {
        if (!RouteContainsRelic(route, condition.SourceRelicKey))
        {
            return StructuredNeowConditionEvaluation.NoMatch("StructuredEffectSourceNotOnRoute");
        }

        if (condition.Scope == NeowStructuredEffectScope.BonesOfferedRelics)
        {
            if (route.Choice.BonesOutcome is null)
            {
                return StructuredNeowConditionEvaluation.NoMatch("BonesOfferMissing");
            }
            ModelKey[] offered = route.Choice.BonesOutcome.OfferedRelics.ToArray();
            if (offered.Length != 2)
            {
                return StructuredNeowConditionEvaluation.Unknown("BonesOfferCountNotExact");
            }
            return UnorderedKeysContain(offered, condition.OutputKeys)
                ? StructuredNeowConditionEvaluation.Match(route.BonesRoute?.RouteEvidenceCode ?? route.Choice.EffectEvidenceCode)
                : StructuredNeowConditionEvaluation.NoMatch("BonesOfferedRelicTargetsMismatch");
        }

        if (condition.Scope == NeowStructuredEffectScope.FinalCurse)
        {
            if (route.BonesRoute is null)
            {
                return StructuredNeowConditionEvaluation.NoMatch("FinalCurseRequiresBonesRoute");
            }
            ProductRelevantProjectionStatus status = route.Outcome?.ProjectionStatus ??
                route.BonesRoute.ProductRelevantProjectionStatus;
            if (status == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
            {
                return StructuredNeowConditionEvaluation.NotEvaluated("ComplexResultNotEvaluatedByPolicy");
            }
            PredictionPrecision precision = route.Outcome?.FinalCursePrecision ??
                route.BonesRoute.SharedContinuation.FinalCursePrecision;
            if (precision != PredictionPrecision.Exact)
            {
                return StructuredNeowConditionEvaluation.Unknown("FinalCurseNotExact");
            }
            ModelKey? actual = route.Outcome?.FinalCurseKey ?? route.BonesRoute.SharedContinuation.FinalCurseKey;
            return actual.HasValue && actual.Value == condition.OutputKeys[0]
                ? StructuredNeowConditionEvaluation.Match(route.BonesRoute.SharedContinuation.EvidenceCode)
                : StructuredNeowConditionEvaluation.NoMatch("FinalCurseStructuredMismatch");
        }

        if (condition.Kind == NeowStructuredConditionKind.ExactGroupedCapsuleMultiset)
        {
            if (route.BonesRoute is null || condition.Scope != NeowStructuredEffectScope.NestedRelics ||
                condition.OutputKind != NeowStructuredOutputKind.Relic || condition.OutputKeys.Count is < 1 or > 3)
                return StructuredNeowConditionEvaluation.NoMatch("GroupedCapsuleRequiresBonesSmallLargeRoute");
            SourceGroupProjection small = GetSourceGroups(route, BaseGameModelKeys.Relics.SmallCapsule);
            SourceGroupProjection large = GetSourceGroups(route, BaseGameModelKeys.Relics.LargeCapsule);
            if (!small.IsPresent || !large.IsPresent)
                return StructuredNeowConditionEvaluation.NoMatch("GroupedCapsuleSourceMissing");
            if (small.Status == ProductRelevantProjectionStatus.NotEvaluatedByPolicy ||
                large.Status == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
                return StructuredNeowConditionEvaluation.NotEvaluated("GroupedCapsuleNotEvaluatedByPolicy");
            // This predicate owns the three obtained relic identities, not every
            // effect of their sources (e.g. Large Capsule's fixed starter cards).
            // As with source-separated identity predicates, Partial is usable
            // only when the requested observations themselves are complete/Exact.
            if (small.Status != ProductRelevantProjectionStatus.Evaluated || large.Status != ProductRelevantProjectionStatus.Evaluated ||
                small.Precision is not (PredictionPrecision.Exact or PredictionPrecision.Partial) ||
                large.Precision is not (PredictionPrecision.Exact or PredictionPrecision.Partial))
                return StructuredNeowConditionEvaluation.Unknown("GroupedCapsuleOutputNotExact");
            PredictedEffect[] smallEffects = RelevantEffects(small.Groups, condition).ToArray();
            PredictedEffect[] largeEffects = RelevantEffects(large.Groups, condition).ToArray();
            PredictedEffect[] effects = smallEffects.Concat(largeEffects).ToArray();
            if (effects.Any(effect => effect.Precision != PredictionPrecision.Exact || !effect.TargetKey.HasValue || effect.Multiplicity <= 0))
                return StructuredNeowConditionEvaluation.Unknown("GroupedCapsuleOutputNotExact");
            if (smallEffects.Sum(effect => (long)effect.Multiplicity) != 1 || largeEffects.Sum(effect => (long)effect.Multiplicity) != 2)
                return StructuredNeowConditionEvaluation.Unknown("GroupedCapsuleOutputCountNotExact");
            ModelKey[] actual = effects
                .SelectMany(effect => Enumerable.Repeat(effect.TargetKey!.Value, effect.Multiplicity))
                .ToArray();
            return UnorderedKeysContain(actual, condition.OutputKeys)
                ? StructuredNeowConditionEvaluation.Match(effects.FirstOrDefault()?.EvidenceCode ?? default)
                : StructuredNeowConditionEvaluation.NoMatch("GroupedCapsuleMultisetMismatch");
        }

        SourceGroupProjection source = GetSourceGroups(route, condition.SourceRelicKey);
        if (!source.IsPresent)
        {
            return StructuredNeowConditionEvaluation.NoMatch("StructuredEffectSourceMissing");
        }
        if (source.Status == ProductRelevantProjectionStatus.NotEvaluatedByPolicy)
        {
            return StructuredNeowConditionEvaluation.NotEvaluated("StructuredEffectNotEvaluatedByPolicy");
        }
        if (source.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
        {
            return StructuredNeowConditionEvaluation.Unknown(condition.SourceRelicKey == BaseGameModelKeys.Relics.Kaleidoscope &&
                source.Evidence.IsValid ? source.Evidence.Value : "StructuredEffectSourcePrecisionUnknown");
        }

        PredictedEffectGroup[] groups = FilterGroupsForScope(source.Groups, condition.Scope).ToArray();
        bool hasComparableOutput = RelevantEffects(groups, condition).Any();
        if (source.Precision == PredictionPrecision.Partial && !hasComparableOutput)
            return StructuredNeowConditionEvaluation.Unknown("StructuredEffectOutputIncomplete");
        if (groups.Length == 0)
        {
            return StructuredNeowConditionEvaluation.NoMatch("StructuredEffectGroupMissing");
        }
        bool capabilityOnly = groups
            .SelectMany(group => group.OrderedItems)
            .Any(effect => effect.IsProductRelevant && effect.Kind == PredictedEffectKind.DescriptionOnly);
        if (!hasComparableOutput && capabilityOnly)
        {
            return StructuredNeowConditionEvaluation.Unknown("StructuredOutputCapabilityOnly");
        }

        return condition.Kind switch
        {
            NeowStructuredConditionKind.ExactSingle => EvaluateExactSingle(groups, condition),
            NeowStructuredConditionKind.ExactUnorderedPair => EvaluateExactUnorderedPair(groups, condition),
            NeowStructuredConditionKind.IndependentOfferGroupTargets => EvaluateIndependentOfferTargets(groups, condition),
            NeowStructuredConditionKind.StructuredCardComposition => EvaluateStructuredCardComposition(groups, condition, authority),
            NeowStructuredConditionKind.SpecialOffer => EvaluateSpecialOffer(groups, condition, authority),
            _ => StructuredNeowConditionEvaluation.Unknown("UnsupportedStructuredNeowCondition")
        };
    }

    private static StructuredNeowConditionEvaluation EvaluateExactSingle(
        IReadOnlyList<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition)
    {
        ModelKey target = condition.OutputKeys[0];
        bool unresolved = false;
        foreach (PredictedEffect effect in RelevantEffects(groups, condition))
        {
            if (effect.Precision != PredictionPrecision.Exact || !effect.TargetKey.HasValue)
            {
                unresolved = true;
                continue;
            }
            if (effect.TargetKey.Value == target)
            {
                return StructuredNeowConditionEvaluation.Match(effect.EvidenceCode);
            }
        }
        return unresolved
            ? StructuredNeowConditionEvaluation.Unknown("ExactSingleOutputNotExact")
            : StructuredNeowConditionEvaluation.NoMatch("ExactSingleOutputMismatch");
    }

    private static StructuredNeowConditionEvaluation EvaluateExactUnorderedPair(
        IReadOnlyList<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition)
    {
        PredictedEffect[] effects = RelevantEffects(groups, condition).ToArray();
        if (effects.Any(effect => effect.Precision != PredictionPrecision.Exact || !effect.TargetKey.HasValue))
        {
            return StructuredNeowConditionEvaluation.Unknown("UnorderedPairOutputNotExact");
        }
        ModelKey[] actual = effects
            .SelectMany(effect => Enumerable.Repeat(effect.TargetKey!.Value, Math.Max(1, effect.Multiplicity)))
            .ToArray();
        if (actual.Length != 2)
        {
            return StructuredNeowConditionEvaluation.Unknown("UnorderedPairOutputCountNotExact");
        }
        return UnorderedKeysContain(actual, condition.OutputKeys)
            ? StructuredNeowConditionEvaluation.Match(effects.FirstOrDefault()?.EvidenceCode ?? default)
            : StructuredNeowConditionEvaluation.NoMatch("UnorderedOutputTargetsMismatch");
    }

    private static StructuredNeowConditionEvaluation EvaluateIndependentOfferTargets(
        IReadOnlyList<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition)
    {
        PredictedEffectGroup[] orderedGroups = groups.OrderBy(group => group.GroupOrder).ToArray();
        bool unresolved = false;

        if (condition.KaleidoscopeGroupOrder == KaleidoscopeGroupOrderMode.ExactOrder)
        {
            ModelKey?[] slots = condition.KaleidoscopePositionalSlots.Count == 2
                ? condition.KaleidoscopePositionalSlots.ToArray()
                : condition.OutputKeys.Take(2).Select(key => (ModelKey?)key)
                    .Concat(Enumerable.Repeat<ModelKey?>(null, Math.Max(0, 2 - condition.OutputKeys.Count)))
                    .Take(2).ToArray();
            if (orderedGroups.Length < 2)
                return StructuredNeowConditionEvaluation.Unknown("KaleidoscopeExactOrderGroupCountNotExact");
            for (int index = 0; index < 2; index++)
            {
                ModelKey? target = slots[index];
                if (!target.HasValue) continue;
                GroupTargets actual = GetExactGroupTargets(orderedGroups[index], condition);
                unresolved |= actual.Unresolved;
                if (!actual.Keys.Contains(target.GetValueOrDefault()))
                {
                    return unresolved
                        ? StructuredNeowConditionEvaluation.Unknown("KaleidoscopeExactOrderGroupsNotExact")
                        : StructuredNeowConditionEvaluation.NoMatch("KaleidoscopeExactOrderTargetsMismatch");
                }
            }
            return unresolved
                ? StructuredNeowConditionEvaluation.Unknown("KaleidoscopeExactOrderGroupsNotExact")
                : StructuredNeowConditionEvaluation.Match(
                    orderedGroups[0].OrderedItems.FirstOrDefault()?.EvidenceCode ?? default);
        }

        ModelKey first = condition.OutputKeys[0];
        if (condition.OutputKeys.Count == 1)
        {
            foreach (PredictedEffectGroup group in orderedGroups)
            {
                GroupTargets targets = GetExactGroupTargets(group, condition);
                unresolved |= targets.Unresolved;
                if (targets.Keys.Contains(first))
                {
                    return StructuredNeowConditionEvaluation.Match(
                        group.OrderedItems.FirstOrDefault()?.EvidenceCode ?? default);
                }
            }
            return unresolved
                ? StructuredNeowConditionEvaluation.Unknown("IndependentOfferGroupsNotExact")
                : StructuredNeowConditionEvaluation.NoMatch("IndependentOfferGroupTargetMissing");
        }

        ModelKey second = condition.OutputKeys[1];
        for (int i = 0; i < orderedGroups.Length; i++)
        {
            GroupTargets left = GetExactGroupTargets(orderedGroups[i], condition);
            unresolved |= left.Unresolved;
            if (!left.Keys.Contains(first)) continue;
            for (int j = 0; j < orderedGroups.Length; j++)
            {
                if (i == j) continue;
                GroupTargets right = GetExactGroupTargets(orderedGroups[j], condition);
                unresolved |= right.Unresolved;
                if (right.Keys.Contains(second))
                {
                    return StructuredNeowConditionEvaluation.Match(
                        orderedGroups[i].OrderedItems.FirstOrDefault()?.EvidenceCode ?? default);
                }
            }
        }
        return unresolved
            ? StructuredNeowConditionEvaluation.Unknown("IndependentOfferGroupsNotExact")
            : StructuredNeowConditionEvaluation.NoMatch("IndependentOfferGroupTargetsMismatch");
    }

    private static StructuredNeowConditionEvaluation EvaluateStructuredCardComposition(
        IReadOnlyList<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition,
        NeowEffectAuthoritySnapshot? authority)
    {
        if (authority?.HasExactCharacterRewardPool != true || authority.CharacterRewardPool is null)
        {
            return StructuredNeowConditionEvaluation.Unknown("ScrollBoxesCardRarityAuthorityMissing");
        }
        var rarityByKey = authority.CharacterRewardPool
            .GroupBy(card => card.CardKey, ModelKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First().Rarity, ModelKeyComparer.Instance);
        EffectCardRarity[] targetRarities = condition.OutputKeys
            .Select(key => rarityByKey.TryGetValue(key, out EffectCardRarity rarity) ? rarity : (EffectCardRarity)(-1))
            .ToArray();
        int targetCommon = targetRarities.Count(rarity => rarity == EffectCardRarity.Common);
        int targetUncommon = targetRarities.Count(rarity => rarity == EffectCardRarity.Uncommon);
        if (targetRarities.Any(rarity => rarity != EffectCardRarity.Common && rarity != EffectCardRarity.Uncommon) ||
            targetCommon > 2 ||
            targetUncommon > 1)
        {
            return StructuredNeowConditionEvaluation.NoMatch("ScrollBoxesCompositionRarityMismatch");
        }

        bool unresolved = false;
        foreach (PredictedEffectGroup group in groups)
        {
            GroupTargets targets = GetExactGroupTargets(group, condition);
            unresolved |= targets.Unresolved;
            if (targets.Unresolved)
            {
                continue;
            }

            EffectCardRarity[] actualRarities = targets.Keys
                .Select(key => rarityByKey.TryGetValue(key, out EffectCardRarity rarity) ? rarity : (EffectCardRarity)(-1))
                .ToArray();
            if (actualRarities.Any(rarity => rarity != EffectCardRarity.Common && rarity != EffectCardRarity.Uncommon))
            {
                unresolved = true;
                continue;
            }
            bool productionShapeExact =
                actualRarities.Count(rarity => rarity == EffectCardRarity.Common) == 2 &&
                actualRarities.Count(rarity => rarity == EffectCardRarity.Uncommon) == 1;
            if (productionShapeExact && UnorderedKeysContain(targets.Keys, condition.OutputKeys))
            {
                return StructuredNeowConditionEvaluation.Match(group.OrderedItems.FirstOrDefault()?.EvidenceCode ?? default);
            }
        }
        return unresolved
            ? StructuredNeowConditionEvaluation.Unknown("ScrollBoxesBundleNotExact")
            : StructuredNeowConditionEvaluation.NoMatch("ScrollBoxesBundleCompositionMismatch");
    }

    private static StructuredNeowConditionEvaluation EvaluateSpecialOffer(
        IReadOnlyList<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition,
        NeowEffectAuthoritySnapshot? authority)
    {
        if (condition.SpecialOffer != NeowSpecialOfferKind.ScrollBoxesTripleClaw)
        {
            return StructuredNeowConditionEvaluation.Unknown("UnsupportedNeowSpecialOffer");
        }
        ModelKey claw = authority?.ClawKey ?? BaseGameModelKeys.Cards.Claw;
        bool unresolved = false;
        foreach (PredictedEffectGroup group in groups)
        {
            PredictedEffect[] cards = group.OrderedItems
                .Where(effect => effect.Kind == PredictedEffectKind.AddCard && effect.IsProductRelevant)
                .ToArray();
            unresolved |= cards.Any(effect => effect.Precision != PredictionPrecision.Exact || !effect.TargetKey.HasValue);
            if (cards.Length == 1 && cards[0].Precision == PredictionPrecision.Exact &&
                cards[0].TargetKey == claw && cards[0].Multiplicity == 3)
            {
                return StructuredNeowConditionEvaluation.Match(cards[0].EvidenceCode);
            }
        }
        return unresolved
            ? StructuredNeowConditionEvaluation.Unknown("ScrollBoxesSpecialOfferNotExact")
            : StructuredNeowConditionEvaluation.NoMatch("ScrollBoxesTripleClawMissing");
    }

    private static IEnumerable<PredictedEffectGroup> FilterGroupsForScope(
        IEnumerable<PredictedEffectGroup> groups,
        NeowStructuredEffectScope scope) =>
        groups.Where(group => group.IsProductRelevant).Where(group => scope switch
        {
            NeowStructuredEffectScope.SelectableOfferGroups =>
                group.SelectionPolicy is EffectSelectionPolicy.ChooseExactlyOne or
                    EffectSelectionPolicy.ChooseOneOrSkip or
                    EffectSelectionPolicy.ChooseExactlyN or
                    EffectSelectionPolicy.ChooseAny or
                    EffectSelectionPolicy.OptionalClaim,
            _ => true
        });

    private static IEnumerable<PredictedEffect> RelevantEffects(
        IEnumerable<PredictedEffectGroup> groups,
        NeowStructuredEffectSearchCondition condition) =>
        groups.OrderBy(group => group.GroupOrder)
            .SelectMany(group => group.OrderedItems.OrderBy(effect => effect.ItemOrder))
            .Where(effect => effect.IsProductRelevant)
            .Where(effect => condition.Scope switch
            {
                NeowStructuredEffectScope.NestedRelics =>
                    effect.Kind == PredictedEffectKind.AddRelic && effect.Relation == PredictedEffectRelation.NestedRelic,
                NeowStructuredEffectScope.TransformResults => effect.Kind == PredictedEffectKind.TransformCard,
                NeowStructuredEffectScope.GeneratedPotions =>
                    effect.Kind is PredictedEffectKind.AddPotion or PredictedEffectKind.AttemptAddPotion,
                _ => EffectMatchesOutputKind(effect, condition.OutputKind)
            });

    private static bool EffectMatchesOutputKind(PredictedEffect effect, NeowStructuredOutputKind outputKind) => outputKind switch
    {
        NeowStructuredOutputKind.Relic => effect.Kind == PredictedEffectKind.AddRelic,
        NeowStructuredOutputKind.Card => effect.Kind is PredictedEffectKind.AddCard or PredictedEffectKind.TransformCard,
        NeowStructuredOutputKind.Potion => effect.Kind is PredictedEffectKind.AddPotion or PredictedEffectKind.AttemptAddPotion,
        NeowStructuredOutputKind.Curse => effect.Kind == PredictedEffectKind.AddCard,
        _ => false
    };

    private static GroupTargets GetExactGroupTargets(
        PredictedEffectGroup group,
        NeowStructuredEffectSearchCondition condition)
    {
        PredictedEffect[] relevant = RelevantEffects(new[] { group }, condition).ToArray();
        bool unresolved = relevant.Any(effect => effect.Precision != PredictionPrecision.Exact || !effect.TargetKey.HasValue);
        ModelKey[] keys = relevant
            .Where(effect => effect.Precision == PredictionPrecision.Exact && effect.TargetKey.HasValue)
            .SelectMany(effect => Enumerable.Repeat(effect.TargetKey!.Value, Math.Max(1, effect.Multiplicity)))
            .ToArray();
        return new GroupTargets(keys, unresolved);
    }

    private static SourceGroupProjection GetSourceGroups(OpeningRouteContext route, ModelKey sourceRelicKey)
    {
        // A DistinctPlayerChoiceOutcome is the route-specific product result for
        // its choice relic. Never combine it with the pre-choice scoped offer,
        // otherwise one condition could match the offer while another matches a
        // different concrete choice outcome on the same nominal acquisition order.
        // Optional traces were already restricted to the authored multiset (and
        // positional picks) in EvaluateOpeningRoute. Keep their original offer
        // groups here: the choice summary collapses two K groups into one.
        if (route.Outcome?.ChoiceRelicKey == sourceRelicKey && !NeowChoiceCommitment.IsOptionalCardOffer(sourceRelicKey))
        {
            return new SourceGroupProjection(
                true,
                route.Outcome.ChoiceEffectGroups,
                route.Outcome.ProductRelevantProjectionPrecision,
                route.Outcome.ProjectionStatus);
        }

        if (route.BonesRoute is null && route.Choice.RelicKey == sourceRelicKey)
        {
            return new SourceGroupProjection(
                true,
                route.Choice.EffectGroups,
                route.Choice.ProductRelevantProjectionPrecision,
                route.Choice.ProductRelevantProjectionStatus,
                route.Choice.EffectEvidenceCode);
        }

        if (route.BonesRoute is not null)
        {
            BonesRelicScopedResult? scoped = route.BonesRoute.RelicScopedResults
                .FirstOrDefault(item => item.SourceRelicKey == sourceRelicKey);
            if (scoped is not null)
            {
                return new SourceGroupProjection(
                    true,
                    scoped.EffectGroups,
                    scoped.ProductRelevantProjectionPrecision,
                    scoped.ProductRelevantProjectionStatus,
                    scoped.EvidenceCode);
            }
        }

        return new SourceGroupProjection(
            false,
            Array.Empty<PredictedEffectGroup>(),
            PredictionPrecision.Unsupported,
            ProductRelevantProjectionStatus.Unsupported);
    }

    /// <summary>
    /// Multiset containment for optional multi-output refinements. Repeated
    /// targets retain multiplicity, so selecting the same LeafyPoultice result
    /// twice still requires two generated copies.
    /// </summary>
    private static bool UnorderedKeysContain(
        IReadOnlyList<ModelKey> actual,
        IReadOnlyList<ModelKey> required)
    {
        if (required.Count > actual.Count)
        {
            return false;
        }

        var remaining = actual
            .GroupBy(key => key, ModelKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.Count(), ModelKeyComparer.Instance);
        foreach (ModelKey key in required)
        {
            if (!remaining.TryGetValue(key, out int count) || count <= 0)
            {
                return false;
            }
            remaining[key] = count - 1;
        }
        return true;
    }

    private sealed record GroupTargets(IReadOnlyList<ModelKey> Keys, bool Unresolved);
    private sealed record SourceGroupProjection(
        bool IsPresent,
        IReadOnlyList<PredictedEffectGroup> Groups,
        PredictionPrecision Precision,
        ProductRelevantProjectionStatus Status,
        EvidenceCode Evidence = default);
    private sealed record StructuredNeowConditionEvaluation(
        SearchDisposition Disposition,
        string FailureCode,
        EvidenceCode EvidenceCode)
    {
        public static StructuredNeowConditionEvaluation Match(EvidenceCode evidence) =>
            new(SearchDisposition.Match, string.Empty, evidence);
        public static StructuredNeowConditionEvaluation NoMatch(string code) =>
            new(SearchDisposition.NoMatch, code, default);
        public static StructuredNeowConditionEvaluation Unknown(string code) =>
            new(SearchDisposition.Unknown, code, default);
        public static StructuredNeowConditionEvaluation NotEvaluated(string code) =>
            new(SearchDisposition.NotEvaluatedByPolicy, code, default);
    }

    private static bool RequiresBonesRoute(ExactSearchEvaluationProjection filter) =>
        (filter.TransformationAggregate is { UsesAncient: true } && filter.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones) ||
        (filter.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones &&
         filter.StructuredNeowEffects.Count > 0) ||
        filter.RequireNeowsBones ||
        !filter.BonesRelics.IsEmpty ||
        filter.RequiredBonesCombination.Count > 0 ||
        filter.RequiredBonesAcquisitionOrder.Count > 0 ||
        filter.RequiredFinalCurse.HasValue ||
        filter.BannedFinalCurses.Count > 0 ||
        filter.Preset != NeowSearchPreset.None;

    private static bool HasRouteScopedNeowConstraints(ExactSearchEvaluationProjection filter) =>
        RequiresBonesRoute(filter) ||
        filter.RequireSmallCapsule ||
        filter.RequireLargeCapsule ||
        !filter.CapsuleContainedRelics.IsEmpty ||
        filter.RequireWhetstone ||
        filter.RequireWarPaint ||
        filter.EffectOutputConditions.Any(condition => !condition.IsEmpty) ||
        filter.StructuredNeowEffects.Any(condition => !condition.IsEmpty);

    private static bool RouteContainsRelic(OpeningRouteContext route, ModelKey key) =>
        route.Choice.RelicKey == key || route.AcquisitionOrder.Contains(key);

    private static IEnumerable<PredictedEffect> EnumerateRouteEffects(OpeningRouteContext route)
    {
        if (route.BonesRoute is null)
        {
            return EnumerateEffects(route.Choice.EffectGroups);
        }
        return route.BonesRoute.RelicScopedResults
            .SelectMany(scope => EnumerateEffects(scope.EffectGroups));
    }

    private static IEnumerable<PredictedEffect> EnumerateSourceEffects(OpeningRouteContext route, ModelKey sourceRelicKey)
    {
        IEnumerable<PredictedEffect> objective = route.BonesRoute is null
            ? route.Choice.RelicKey == sourceRelicKey
                ? EnumerateEffects(route.Choice.EffectGroups)
                : Array.Empty<PredictedEffect>()
            : route.BonesRoute.RelicScopedResults
                .Where(scope => scope.SourceRelicKey == sourceRelicKey)
                .SelectMany(scope => EnumerateEffects(scope.EffectGroups));
        IEnumerable<PredictedEffect> choiceOutcome = route.Outcome?.ChoiceRelicKey == sourceRelicKey
            ? EnumerateEffects(route.Outcome.ChoiceEffectGroups)
            : Array.Empty<PredictedEffect>();
        return objective.Concat(choiceOutcome);
    }

    private static IEnumerable<PredictedEffect> EnumerateEffects(IEnumerable<PredictedEffectGroup> groups) =>
        groups.OrderBy(group => group.GroupOrder)
            .SelectMany(group => group.OrderedItems.OrderBy(effect => effect.ItemOrder));

    private sealed record OpeningRouteContext(
        string RouteId,
        NeowChoiceResult Choice,
        IReadOnlyList<ModelKey> AcquisitionOrder,
        BonesAcquisitionRouteResult? BonesRoute,
        DistinctPlayerChoiceOutcome? Outcome,
        string ContinuationFingerprint,
        PredictionPrecision OpeningRewardPrecision);

    private sealed record OpeningRouteEvaluation(
        SearchDisposition Disposition,
        OpeningRouteContext Route,
        IReadOnlyList<SearchMatchEvidence> Evidence,
        string FailureCode)
    {
        public static OpeningRouteEvaluation Match(OpeningRouteContext route, IReadOnlyList<SearchMatchEvidence> evidence) =>
            new(SearchDisposition.Match, route, evidence, string.Empty);
        public static OpeningRouteEvaluation NoMatch(OpeningRouteContext route, string code) =>
            new(SearchDisposition.NoMatch, route, Array.Empty<SearchMatchEvidence>(), code);
        public static OpeningRouteEvaluation Unknown(OpeningRouteContext route, string code) =>
            new(SearchDisposition.Unknown, route, Array.Empty<SearchMatchEvidence>(), code);
        public static OpeningRouteEvaluation NotEvaluatedByPolicy(OpeningRouteContext route, string code) =>
            new(SearchDisposition.NotEvaluatedByPolicy, route, Array.Empty<SearchMatchEvidence>(), code);
    }

    private sealed record RewardRouteEvaluation(
        SearchDisposition Disposition,
        IReadOnlyList<string> MatchedConditionIds,
        int? MatchedBattleOrdinal,
        IReadOnlyList<EvidenceCode> EvidenceCodes,
        string FailureCode)
    {
        internal CombatRewardHit[]? Hits { get; init; }

        public static RewardRouteEvaluation Match(IReadOnlyList<string> ids, int? ordinal, IReadOnlyList<EvidenceCode> evidence,
            CombatRewardHit[]? hits) => new(SearchDisposition.Match, ids, ordinal, evidence, string.Empty) { Hits = hits };
        public static RewardRouteEvaluation NoMatch(string code) =>
            new(SearchDisposition.NoMatch, Array.Empty<string>(), null, Array.Empty<EvidenceCode>(), code);
        public static RewardRouteEvaluation Unknown(string code) =>
            new(SearchDisposition.Unknown, Array.Empty<string>(), null, Array.Empty<EvidenceCode>(), code);
    }

}
