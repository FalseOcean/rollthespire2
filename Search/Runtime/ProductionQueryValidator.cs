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
                plan.CompiledSearch.NormalizedQuery.LegacyCombatRewardConstraints, plan.Authority.AvailableCardIdentities);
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
                    ConditionId: "normal-combat-reward");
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
        NeowSeedObservation? section = document.Neow;
        if (section?.Status == SeedDomainEvaluationStatus.Unsupported)
            return SearchQueryEvaluation.Unsupported("NeowDomainUnsupported:" + section.IssueCode);
        if (section is not null && section.Status != SeedDomainEvaluationStatus.Evaluated)
            return SearchQueryEvaluation.Unknown("NeowDomainUnknown:" + section.IssueCode);
        NeowChoiceResult[] choices = (document.Neow?.Choices ?? [])
            .OrderBy(choice => choice.SlotIndex)
            .ToArray();
        if (choices.Length == 0 || choices.Any(choice => choice.IdentityPrecision != PredictionPrecision.Exact))
        {
            return SearchQueryEvaluation.Unknown("NeowIdentityNotExact");
        }

        ModelKey[] choiceKeys = choices.Select(choice => choice.RelicKey).ToArray();
        if (!QueryKeySetPredicate.MatchesKeySet(choiceKeys, plan.Evaluation.NeowRelics))
        {
            return SearchQueryEvaluation.NoMatch("NeowIdentityFilterRejectedColdPath");
        }
        if (!NeowOfferWhitelist.Matches(plan.Evaluation.NeowOfferWhitelist, choiceKeys))
            return SearchQueryEvaluation.NoMatch("NeowOfferWhitelistRejected");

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
                return SearchQueryEvaluation.NoMatch("SelectedNeowRouteRelicMissing");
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
            // Only identity observations can be decided from the retained offer.
            // Do not invent continuation or a successful nested-result witness.
            bool identityOnly = !UsesRouteRelicBags(plan) && criteria.TransformationAggregate is not { UsesAncient: true } &&
                !HasOpeningInitialRoomConditions(criteria) && !criteria.RequiresNormalCombatRewardDomain &&
                criteria.StructuredNeowEffects.Count == 0 && criteria.EffectOutputConditions.Count == 0 &&
                criteria.CapsuleContainedRelics.IsEmpty && !criteria.RequireWhetstone && !criteria.RequireWarPaint &&
                !criteria.RequireSmallCapsule && !criteria.RequireLargeCapsule &&
                !criteria.RequiredFinalCurse.HasValue && criteria.BannedFinalCurses.Count == 0 &&
                criteria.Preset == NeowSearchPreset.None;
            if (identityOnly)
            {
                var offered = knownBones.OfferedRelics;
                if (!QueryKeySetPredicate.MatchesKeySet(offered, criteria.BonesRelics) ||
                    criteria.RequiredBonesCombination.Any(k => !offered.Contains(k)))
                    return SearchQueryEvaluation.NoMatch("BonesRelicFilterRejected");
                var order = criteria.RequiredBonesAcquisitionOrder;
                if (order.Count > 0 && (order.Count != 2 || order.Distinct().Count() != 2 || order.Any(k => !offered.Contains(k))))
                    return SearchQueryEvaluation.NoMatch("BonesAcquisitionOrderMismatch");
                globalEvidence.Add(new SearchMatchEvidence("BonesIdentityMatched", incompleteBones.RelicKey,
                    AcquisitionOrder: order, EvidenceCode: incompleteBones.EffectEvidenceCode, ConditionId: "bones-identities"));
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
        // OpeningRouteContext.OpeningRewardPrecision belongs only to the normal-combat-
        // reward continuation observation domain. Route-scoped Neow observables (Bones
        // identity/order, Capsule outputs, structured effects, Final Curse, etc.) prove
        // their own authority below and must not be rejected because an unrelated reward
        // continuation is unknown. Reward queries retain the fail-closed guard.
        if (filter.RequiresNormalCombatRewardDomain &&
            route.OpeningRewardPrecision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
        {
            return OpeningRouteEvaluation.Unknown(route, "OpeningRewardContinuationPrecisionUnknown");
        }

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
        bool unresolvedNestedRelic = nestedRelicEffects.Any(effect =>
            !effect.TargetKey.HasValue || effect.Precision != PredictionPrecision.Exact);
        if (!QueryKeySetPredicate.MatchesKeySet(containedRelics, filter.CapsuleContainedRelics))
        {
            return unresolvedNestedRelic
                ? OpeningRouteEvaluation.Unknown(route, "CapsuleContainedRelicNotExact")
                : OpeningRouteEvaluation.NoMatch(route, "CapsuleContainedRelicFilterRejected");
        }
        if (filter.CapsuleContainedRelics.Ban.Count > 0 && unresolvedNestedRelic)
        {
            return OpeningRouteEvaluation.Unknown(route, "CapsuleContainedRelicBanNotExact");
        }
        if (filter.RequireWhetstone && !containedRelics.Contains(BaseGameModelKeys.OrdinaryRelics.Whetstone))
        {
            return unresolvedNestedRelic
                ? OpeningRouteEvaluation.Unknown(route, "WhetstonePresenceNotExact")
                : OpeningRouteEvaluation.NoMatch(route, "WhetstoneMissingFromCapsule");
        }
        if (filter.RequireWarPaint && !containedRelics.Contains(BaseGameModelKeys.OrdinaryRelics.WarPaint))
        {
            return unresolvedNestedRelic
                ? OpeningRouteEvaluation.Unknown(route, "WarPaintPresenceNotExact")
                : OpeningRouteEvaluation.NoMatch(route, "WarPaintMissingFromCapsule");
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
                return OpeningRouteEvaluation.NotEvaluatedByPolicy(route, structured.FailureCode);
            }
            if (structured.Disposition == SearchDisposition.Unknown)
            {
                return OpeningRouteEvaluation.Unknown(route, structured.FailureCode);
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
            if (sourceEffects.Length == 0)
            {
                return OpeningRouteEvaluation.NoMatch(route, "EffectOutputSourceMissing:" + condition.SourceRelicKey.Serialized);
            }
            ModelKey[] exactOutputs = sourceEffects
                .Where(effect => effect.TargetKey.HasValue && effect.Precision == PredictionPrecision.Exact)
                .Select(effect => effect.TargetKey!.Value)
                .ToArray();
            bool unresolved = sourceEffects.Any(effect => effect.Precision != PredictionPrecision.Exact);
            if (!QueryKeySetPredicate.MatchesKeySet(exactOutputs, condition.OutputKeys))
            {
                return unresolved
                    ? OpeningRouteEvaluation.Unknown(route, "EffectOutputNotExact:" + condition.SourceRelicKey.Serialized)
                    : OpeningRouteEvaluation.NoMatch(route, "EffectOutputFilterRejected:" + condition.SourceRelicKey.Serialized);
            }
            if (condition.OutputKeys.Ban.Count > 0 && unresolved)
            {
                return OpeningRouteEvaluation.Unknown(route, "EffectOutputBanNotExact:" + condition.SourceRelicKey.Serialized);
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

    private static bool IsBossIdentityUsableForSearch(BossPredictionResult boss) =>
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

        foreach (IGrouping<int, AncientSearchBranchCondition> actBranches in
                 plan.Evaluation.AncientBranchConditions.GroupBy(condition => condition.Act).OrderBy(group => group.Key))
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

        foreach (ActModelKeySetFilter filter in plan.Evaluation.AncientIdentityFilters)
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

        foreach (ActModelKeySetFilter filter in plan.Evaluation.AncientOptionFilters)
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

        foreach (ActModelKeySetFilter filter in plan.Evaluation.AncientSeaGlassTargetFilters)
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
            var rows = group.Where(b => b.VariantKey == actual).ToArray();
            if (rows.Length == 0) return SearchQueryEvaluation.NoMatch("VariantParentRejected:Act" + group.Key);

            SearchQueryEvaluation Boss(ModelKeySetFilter predicate, int ordinal, bool requiresObservation = false)
            {
                if (predicate.IsEmpty && !requiresObservation) return SearchQueryEvaluation.Match();
                SearchQueryEvaluation status = ValidateDomain(world?.BossStatus, world?.BossIssueCode, "Boss");
                if (status.Disposition != SearchDisposition.Match) return status;
                var boss = world!.Bosses.FirstOrDefault(b => b.Act == group.Key && b.Ordinal == ordinal);
                if (boss is null || !IsBossIdentityUsableForSearch(boss))
                    return SearchQueryEvaluation.Unknown($"VariantBossNotReplayable:Act{group.Key}:Ordinal{ordinal}");
                return QueryKeySetPredicate.MatchesKeySet([boss.BossKey], predicate)
                    ? SearchQueryEvaluation.Match()
                    : SearchQueryEvaluation.NoMatch($"VariantBossRejected:Act{group.Key}:Ordinal{ordinal}");
            }
            var results = rows.Select(row => ProductionExactSearchEvaluator.CombineIndependentEvaluations(
                Boss(row.FirstBoss, 1), row.IncludesSecondBoss ? Boss(row.SecondBoss, 2, requiresObservation: true) : SearchQueryEvaluation.Match())).ToArray();
            if (results.Any(r => r.Disposition == SearchDisposition.Match))
            {
                evidence.Add(new SearchMatchEvidence("VariantBossBranchMatched", actual,
                    Act: group.Key, AuthorityFingerprint: selected.SnapshotFingerprint,
                    ConditionId: "variant-boss-act-" + group.Key));
            }
            else
            {
                SearchQueryEvaluation? unknown = results.FirstOrDefault(r => r.Disposition != SearchDisposition.NoMatch);
                if (unknown is null) return SearchQueryEvaluation.NoMatch("VariantBossBranchesRejected:Act" + group.Key);
                unresolved ??= unknown;
            }
        }
        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    private static bool UsesRouteRelicBags(SearchModel plan) => plan.Evaluation.HasInitialBagConditions &&
        plan.Evaluation.TransformationAggregate?.AnyBonesCompanion == true && plan.Evaluation.NeowRoute is not null;

    private static SearchQueryEvaluation EvaluateRouteRelicSequences(SearchModel plan, SeedPredictionFacts document,
        OpeningRouteContext route)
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
                return SearchQueryEvaluation.Unknown("TransformationAggregate.RouteCapsuleGrantsUnknown");
            removed.AddRange(grants.SelectMany(e => Enumerable.Repeat(e.TargetKey!.Value, e.Multiplicity)));
        }
        return EvaluateRelicSequences(plan, document, removed);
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
            RelicSequenceLaneResult? lane = prediction.GetPlayerLane(condition.Lane, removed ?? plan.Evaluation.DeclaredCapsuleContents);
            bool complete = lane?.Precision == PredictionPrecision.Exact;
            var known = lane?.Entries.TakeWhile(e => e.Precision == PredictionPrecision.Exact).ToArray() ?? [];
            var range = known.Where(item => condition.RangeMode == SearchSequenceRangeMode.FirstN
                ? item.Position <= condition.RangeValue : item.Position == condition.RangeValue).ToArray();
            if (!complete && known.Length < condition.RangeValue)
            {
                if (range.Any(entry => condition.Keys.Ban.Contains(entry.RelicKey)))
                    return SearchQueryEvaluation.NoMatch($"RelicSequenceConditionRejected:{condition.Lane}:{index}");
                if (range.Length == 0 || condition.Keys.Ban.Count > 0 ||
                    !QueryKeySetPredicate.MatchesKeySet(range.Select(e => e.RelicKey), condition.Keys))
                {
                    unresolvedRelic ??= SearchQueryEvaluation.Unknown($"RelicSequenceRangeNotExact:{condition.Lane}:{condition.RangeValue}:{lane?.IssueCode}");
                    continue;
                }
            }
            if (complete && condition.RangeMode == SearchSequenceRangeMode.ExactSlot && condition.RangeValue > lane!.TotalCount)
            {
                if (condition.RangeValue <= prediction.GetPlayerLane(condition.Lane)!.TotalCount)
                    return SearchQueryEvaluation.NoMatch($"RelicSequenceSlotConsumed:{condition.Lane}:{condition.RangeValue}");
                unresolvedRelic ??= SearchQueryEvaluation.Unknown($"RelicSequenceSlotUnavailable:{condition.Lane}:{condition.RangeValue}");
                continue;
            }
            if (complete && known.Length < Math.Min(condition.RangeValue, lane!.TotalCount))
            {
                unresolvedRelic ??= SearchQueryEvaluation.Unknown($"RelicSequenceRangeNotExact:{condition.Lane}:{condition.RangeValue}");
                continue;
            }
            if (!QueryKeySetPredicate.MatchesKeySet(range.Select(item => item.RelicKey), condition.Keys))
                return SearchQueryEvaluation.NoMatch($"RelicSequenceConditionRejected:{condition.Lane}:{index}");
            evidence.Add(new SearchMatchEvidence(
                "RelicSequenceConditionMatched",
                range.FirstOrDefault()?.RelicKey,
                $"relic-sequence:{condition.Lane}",
                EvidenceCode: lane!.EvidenceCode,
                Ordinal: condition.RangeMode == SearchSequenceRangeMode.ExactSlot ? condition.RangeValue : null,
                ConditionId: "relic-sequence-" + index));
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
                EvidenceCode: new("RelicContinuation.FixedBonesLeafyNewLeaf.UnchangedInitialBags"),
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
            if (excluded is { Count: > 0 } && (condition.Keys.All.Any(excluded.Contains) ||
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
            IEnumerable<EventPoolSequenceEntryResult> absoluteRange = condition.RangeMode == SearchSequenceRangeMode.FirstN
                ? act.Entries.Where(item => item.Ordinal <= condition.RangeValue)
                : act.Entries.Where(item => item.Ordinal == condition.RangeValue);
            EventPoolSequenceEntryResult[] range = absoluteRange
                .Where(item => !condition.Source.HasValue || item.Source == condition.Source.Value)
                .ToArray();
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
            evidence.Add(new SearchMatchEvidence(
                "EffectiveEventSequenceConditionMatched",
                range.FirstOrDefault()?.EventKey,
                $"event-effective:act{condition.Act}",
                EvidenceCode: act.EvidenceCode,
                Act: condition.Act,
                StreamDomain: act.RngStream,
                Ordinal: condition.RangeMode == SearchSequenceRangeMode.ExactSlot ? condition.RangeValue : null,
                ConditionId: "event-sequence-" + index));
        }
        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    private static RewardRouteEvaluation EvaluateRewardConditions(
        ExactSearchEvaluationProjection filter,
        NormalCombatRewardRoutePredictionResult route,
        IReadOnlyList<NormalCombatRewardSearchCondition> legacyConditions,
        IReadOnlyList<ModelKey>? availableCardIdentities)
    {
        var results = new List<RewardRouteEvaluation> { EvaluateLegacyRewardConditions(legacyConditions, route) };
        if (filter.CombatCardExclusion is { IsEmpty: false } exclusion)
        {
            var result = CombatCardExclusionMatcher.Evaluate(exclusion, route, availableCardIdentities);
            results.Add(result.Disposition switch
            {
                SearchDisposition.Match => RewardRouteEvaluation.Match(["combat-card-exclusion"], null,
                    FirstBattles(route, exclusion.BattleCount).Select(b => b.EvidenceCode).ToArray()),
                SearchDisposition.NoMatch => RewardRouteEvaluation.NoMatch(result.FailureCode),
                _ => RewardRouteEvaluation.Unknown(result.FailureCode)
            });
        }
        if (filter.CombatCardRewardSequence is { IsEmpty: false } cards)
            results.Add(EvaluateCardRewardSequence(cards, route));
        if (filter.CombatPotionRewardSequence is { IsEmpty: false } potions)
            results.Add(EvaluatePotionRewardSequence(potions, route));
        // Independent proven contradictions reject this witness; otherwise any
        // unfinished obligation prevents confirmation of the conjunction.
        if (results.FirstOrDefault(r => r.Disposition == SearchDisposition.NoMatch) is { } mismatch) return mismatch;
        if (results.FirstOrDefault(r => r.Disposition != SearchDisposition.Match) is { } unresolved) return unresolved;
        return RewardRouteEvaluation.Match(results.SelectMany(r => r.MatchedConditionIds).Distinct(StringComparer.Ordinal).ToArray(),
            results.Select(r => r.MatchedBattleOrdinal).FirstOrDefault(o => o.HasValue),
            results.SelectMany(r => r.EvidenceCodes).Where(c => !string.IsNullOrWhiteSpace(c.Value)).Distinct().ToArray());
    }

    private static RewardRouteEvaluation EvaluateLegacyRewardConditions(
        IReadOnlyList<NormalCombatRewardSearchCondition> conditions,
        NormalCombatRewardRoutePredictionResult route)
    {
        if (conditions.Count == 0)
            return RewardRouteEvaluation.Match(Array.Empty<string>(), null, Array.Empty<EvidenceCode>());

        var matchedIds = new List<string>();
        var evidenceCodes = new List<EvidenceCode>();
        int? representativeBattle = null;
        string? unresolved = null;
        foreach ((NormalCombatRewardSearchCondition condition, int index) in conditions.Select((item, index) => (item, index)))
        {
            NormalCombatRewardBattleResult[] battles = condition.BattleOrdinal == 0
                ? route.Battles.Where(item => item.BattleOrdinal is >= 1 and <= 3).ToArray()
                : route.Battles.Where(item => item.BattleOrdinal == condition.BattleOrdinal).ToArray();
            if (battles.Length == 0)
            {
                unresolved ??= "RewardBattleMissing:" + condition.BattleOrdinal;
                continue;
            }

            NormalCombatRewardBattleResult? matched = null;
            bool unknownSeen = false;
            foreach (NormalCombatRewardBattleResult battle in battles)
            {
                BattleConditionEvaluation battleEvaluation = EvaluateBattleCondition(condition, battle);
                if (battleEvaluation.Disposition == SearchDisposition.Match)
                {
                    matched = battle;
                    break;
                }
                if (battleEvaluation.Disposition == SearchDisposition.Unknown)
                    unknownSeen = true;
            }
            if (matched is null)
            {
                if (!unknownSeen && (condition.BattleOrdinal != 0 || battles.Length == 3))
                    return RewardRouteEvaluation.NoMatch("RewardConditionRejected:" + index);
                unresolved ??= "RewardConditionNotReliablyEvaluated:" + index;
                continue;
            }
            representativeBattle ??= matched.BattleOrdinal;
            matchedIds.Add("normal-combat-reward-condition-" + index);
            evidenceCodes.Add(matched.EvidenceCode);
        }
        return unresolved is null ? RewardRouteEvaluation.Match(matchedIds, representativeBattle, evidenceCodes)
            : RewardRouteEvaluation.Unknown(unresolved);
    }

    private static RewardRouteEvaluation EvaluateCardRewardSequence(
        CombatCardRewardSequenceSearchCondition sequence,
        NormalCombatRewardRoutePredictionResult route)
    {
        NormalCombatRewardBattleResult[] battles = FirstBattles(route, sequence.Count);
        BattleConditionEvaluation Evaluate(ModelKey target, NormalCombatRewardBattleResult battle) =>
            EvaluateBattleCondition(
                new NormalCombatRewardSearchCondition(
                    battle.BattleOrdinal,
                    new ModelKeySetFilter(new[] { target }, Array.Empty<ModelKey>(), Array.Empty<ModelKey>()),
                    NormalCombatPotionRequirement.Any,
                    ModelKeySetFilter.Empty,
                    null,
                    null),
                battle);

        if (sequence.OrderMode == CombatRewardSequenceOrderMode.Ordered)
        {
            var evidence = new List<EvidenceCode>();
            bool unknown = false;
            for (int slot = 0; slot < sequence.Count; slot++)
            {
                ModelKey? target = sequence.Slots[slot];
                if (!target.HasValue) continue;
                var battle = battles.FirstOrDefault(b => b.BattleOrdinal == slot + 1);
                if (battle is null) { unknown = true; continue; }
                BattleConditionEvaluation result = Evaluate(target.Value, battle);
                if (result.Disposition == SearchDisposition.NoMatch)
                    return RewardRouteEvaluation.NoMatch("CombatCardRewardSequenceRejected");
                unknown |= result.Disposition == SearchDisposition.Unknown;
                evidence.Add(battle.EvidenceCode);
            }
            if (unknown) return RewardRouteEvaluation.Unknown("CombatCardRewardSequenceNotReliablyEvaluated");
            return RewardRouteEvaluation.Match(
                Enumerable.Range(0, sequence.Count)
                    .Where(index => sequence.Slots[index].HasValue)
                    .Select(index => "combat-card-reward-slot-" + (index + 1))
                    .ToArray(),
                battles.FirstOrDefault()?.BattleOrdinal,
                evidence);
        }

        ModelKey[] constraints = sequence.Slots.Where(key => key.HasValue).Select(key => key!.Value).ToArray();
        if (!TryFindUnorderedAssignment(
                constraints.Length,
                sequence.Count,
                (constraint, battle) => battle < battles.Length ? Evaluate(constraints[constraint], battles[battle])
                    : BattleConditionEvaluation.Unknown("CombatCardRewardSequenceBattleMissing"),
                out int[]? assignment,
                out bool unknownPossible) || assignment is null)
        {
            return unknownPossible
                ? RewardRouteEvaluation.Unknown("CombatCardRewardSequenceNotReliablyEvaluated")
                : RewardRouteEvaluation.NoMatch("CombatCardRewardSequenceRejected");
        }
        return RewardRouteEvaluation.Match(
            Enumerable.Range(0, constraints.Length).Select(index => "combat-card-reward-target-" + (index + 1)).ToArray(),
            constraints.Length > 0 ? battles[assignment[0]].BattleOrdinal : battles.FirstOrDefault()?.BattleOrdinal,
            assignment.Select(index => battles[index].EvidenceCode).ToArray());
    }

    private static RewardRouteEvaluation EvaluatePotionRewardSequence(
        CombatPotionRewardSequenceSearchCondition sequence,
        NormalCombatRewardRoutePredictionResult route)
    {
        NormalCombatRewardBattleResult[] battles = FirstBattles(route, sequence.Count);
        BattleConditionEvaluation Evaluate(CombatPotionRewardSlotSearchCondition slot, NormalCombatRewardBattleResult battle)
        {
            if (slot.IsNeutral)
                return BattleConditionEvaluation.Match();
            NormalCombatPotionRequirement requirement = slot.Requirement == CombatPotionSlotRequirement.NoDrop
                ? NormalCombatPotionRequirement.MustNotDrop
                : NormalCombatPotionRequirement.MustDrop;
            ModelKeySetFilter potionKeys = slot.Requirement == CombatPotionSlotRequirement.DropSpecific && slot.PotionKey.HasValue
                ? new ModelKeySetFilter(new[] { slot.PotionKey.Value }, Array.Empty<ModelKey>(), Array.Empty<ModelKey>())
                : ModelKeySetFilter.Empty;
            return EvaluateBattleCondition(
                new NormalCombatRewardSearchCondition(
                    battle.BattleOrdinal,
                    ModelKeySetFilter.Empty,
                    requirement,
                    potionKeys,
                    null,
                    null),
                battle);
        }

        if (sequence.OrderMode == CombatRewardSequenceOrderMode.Ordered)
        {
            var evidence = new List<EvidenceCode>();
            bool unknown = false;
            for (int slotIndex = 0; slotIndex < sequence.Count; slotIndex++)
            {
                CombatPotionRewardSlotSearchCondition slot = sequence.Slots[slotIndex];
                if (slot.IsNeutral) continue;
                var battle = battles.FirstOrDefault(b => b.BattleOrdinal == slotIndex + 1);
                if (battle is null) { unknown = true; continue; }
                BattleConditionEvaluation result = Evaluate(slot, battle);
                if (result.Disposition == SearchDisposition.NoMatch)
                    return RewardRouteEvaluation.NoMatch("CombatPotionRewardSequenceRejected");
                unknown |= result.Disposition == SearchDisposition.Unknown;
                evidence.Add(battle.EvidenceCode);
            }
            if (unknown) return RewardRouteEvaluation.Unknown("CombatPotionRewardSequenceNotReliablyEvaluated");
            return RewardRouteEvaluation.Match(
                Enumerable.Range(0, sequence.Count)
                    .Where(index => !sequence.Slots[index].IsNeutral)
                    .Select(index => "combat-potion-reward-slot-" + (index + 1))
                    .ToArray(),
                battles.FirstOrDefault()?.BattleOrdinal,
                evidence);
        }

        CombatPotionRewardSlotSearchCondition[] constraints = sequence.Slots.Where(slot => !slot.IsNeutral).ToArray();
        if (!TryFindUnorderedAssignment(
                constraints.Length,
                sequence.Count,
                (constraint, battle) => battle < battles.Length ? Evaluate(constraints[constraint], battles[battle])
                    : BattleConditionEvaluation.Unknown("CombatPotionRewardSequenceBattleMissing"),
                out int[]? assignment,
                out bool unknownPossible) || assignment is null)
        {
            return unknownPossible
                ? RewardRouteEvaluation.Unknown("CombatPotionRewardSequenceNotReliablyEvaluated")
                : RewardRouteEvaluation.NoMatch("CombatPotionRewardSequenceRejected");
        }
        return RewardRouteEvaluation.Match(
            Enumerable.Range(0, constraints.Length).Select(index => "combat-potion-reward-target-" + (index + 1)).ToArray(),
            constraints.Length > 0 ? battles[assignment[0]].BattleOrdinal : battles.FirstOrDefault()?.BattleOrdinal,
            assignment.Select(index => battles[index].EvidenceCode).ToArray());
    }

    private static bool TryFindUnorderedAssignment(
        int constraintCount,
        int battleCount,
        Func<int, int, BattleConditionEvaluation> evaluate,
        out int[]? assignment,
        out bool unknownPossible)
    {
        assignment = null;
        unknownPossible = false;
        if (constraintCount == 0)
        {
            assignment = Array.Empty<int>();
            return true;
        }
        if (constraintCount > battleCount) return false;

        var chosen = new int[constraintCount];
        var used = new bool[battleCount];
        int[]? foundAssignment = null;
        bool unknown = false;
        bool Search(int constraint, bool allowUnknown)
        {
            if (constraint == constraintCount)
            {
                foundAssignment = chosen.ToArray();
                return true;
            }
            for (int battle = 0; battle < battleCount; battle++)
            {
                if (used[battle]) continue;
                BattleConditionEvaluation result = evaluate(constraint, battle);
                if (result.Disposition == SearchDisposition.NoMatch) continue;
                if (result.Disposition == SearchDisposition.Unknown)
                {
                    unknown = true;
                    if (!allowUnknown) continue;
                }
                used[battle] = true;
                chosen[constraint] = battle;
                if (Search(constraint + 1, allowUnknown)) return true;
                used[battle] = false;
            }
            return false;
        }
        bool matched = Search(0, false);
        if (matched) assignment = foundAssignment;
        else if (unknown) unknownPossible = Search(0, true);
        return matched;
    }

    private static NormalCombatRewardBattleResult[] FirstBattles(
        NormalCombatRewardRoutePredictionResult route,
        int count) =>
        route.Battles
            .Where(item => item.BattleOrdinal >= 1 && item.BattleOrdinal <= count)
            .OrderBy(item => item.BattleOrdinal)
            .Take(count)
            .ToArray();

    private static int[]? FindSequencePermutation(
        int count,
        CombatRewardSequenceOrderMode orderMode,
        Func<int, int, BattleConditionEvaluation> evaluate,
        out bool unknownPossible)
    {
        unknownPossible = false;
        IEnumerable<int[]> permutations = orderMode == CombatRewardSequenceOrderMode.Ordered
            ? new[] { Enumerable.Range(0, count).ToArray() }
            : EnumerateRewardPermutations(count);

        foreach (int[] permutation in permutations)
        {
            bool anyUnknown = false;
            bool rejected = false;
            for (int slot = 0; slot < count; slot++)
            {
                BattleConditionEvaluation result = evaluate(slot, permutation[slot]);
                if (result.Disposition == SearchDisposition.NoMatch)
                {
                    rejected = true;
                    break;
                }
                if (result.Disposition == SearchDisposition.Unknown)
                    anyUnknown = true;
            }
            if (!rejected && !anyUnknown)
                return permutation;
            if (!rejected && anyUnknown)
                unknownPossible = true;
        }
        return null;
    }

    private static IEnumerable<int[]> EnumerateRewardPermutations(int count)
    {
        if (count <= 1)
        {
            yield return new[] { 0 };
            yield break;
        }
        if (count == 2)
        {
            yield return new[] { 0, 1 };
            yield return new[] { 1, 0 };
            yield break;
        }
        yield return new[] { 0, 1, 2 };
        yield return new[] { 0, 2, 1 };
        yield return new[] { 1, 0, 2 };
        yield return new[] { 1, 2, 0 };
        yield return new[] { 2, 0, 1 };
        yield return new[] { 2, 1, 0 };
    }

    private static BattleConditionEvaluation EvaluateBattleCondition(
        NormalCombatRewardSearchCondition condition,
        NormalCombatRewardBattleResult battle)
    {
        if (battle.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported)
        {
            return BattleConditionEvaluation.Unknown("BattlePrecisionUnknown");
        }
        string? unresolved = null;
        if (!condition.Cards.IsEmpty)
        {
            var cards = battle.CardRewards.Count > 0
                ? battle.CardRewards.SelectMany(reward => reward.Cards) : battle.Cards;
            var known = new HashSet<ModelKey>(ModelKeyComparer.Instance);
            bool complete = battle.CardRewardsComplete;
            foreach (var card in cards)
            {
                if (card.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported || !card.CardKey.IsValid)
                    complete = false;
                else
                    known.Add(card.CardKey);
            }
            if (condition.Cards.Ban.Any(known.Contains))
                return BattleConditionEvaluation.NoMatch("RewardCardsRejected");
            bool requiredPresent = condition.Cards.All.All(known.Contains) &&
                (condition.Cards.Any.Count == 0 || condition.Cards.Any.Any(known.Contains));
            if (complete && !requiredPresent)
                return BattleConditionEvaluation.NoMatch("RewardCardsRejected");
            if (!requiredPresent || !complete && condition.Cards.Ban.Count > 0)
                unresolved = "RewardCardIdentityUnknown";
        }

        if (condition.PotionRequirement == NormalCombatPotionRequirement.MustDrop && !battle.Potion.Generated)
        {
            return BattleConditionEvaluation.NoMatch("PotionDropRequired");
        }
        if (condition.PotionRequirement == NormalCombatPotionRequirement.MustNotDrop && battle.Potion.Generated)
        {
            return BattleConditionEvaluation.NoMatch("PotionDropBanned");
        }
        if (!condition.Potions.IsEmpty)
        {
            if (!battle.Potion.Generated)
            {
                return BattleConditionEvaluation.NoMatch("PotionIdentityRequiresDrop");
            }
            if (battle.Potion.Precision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported ||
                !battle.Potion.PotionKey.HasValue)
            {
                unresolved ??= "PotionIdentityUnknown";
            }
            else if (!QueryKeySetPredicate.MatchesKeySet(new[] { battle.Potion.PotionKey.Value }, condition.Potions))
            {
                return BattleConditionEvaluation.NoMatch("PotionIdentityRejected");
            }
        }

        if (condition.MinimumGold.HasValue || condition.MaximumGold.HasValue)
        {
            if (!battle.Gold.HasValue || battle.GoldStatus != NormalCombatGoldProjectionStatus.ConditionalDefaultMonsterFullKill)
            {
                return BattleConditionEvaluation.Unknown(unresolved ?? "GoldNotAvailableUnderSupportedBaseline");
            }
            int supportedGold = battle.GoldRewards.Count > 0
                ? battle.GoldRewards.Sum(entry => entry.Amount)
                : battle.Gold.Value;
            if (condition.MinimumGold.HasValue && supportedGold < condition.MinimumGold.Value)
            {
                return BattleConditionEvaluation.NoMatch("GoldBelowMinimum");
            }
            if (condition.MaximumGold.HasValue && supportedGold > condition.MaximumGold.Value)
            {
                return BattleConditionEvaluation.NoMatch("GoldAboveMaximum");
            }
        }
        return unresolved is null ? BattleConditionEvaluation.Match() : BattleConditionEvaluation.Unknown(unresolved);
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
        if (groups.Length == 0)
        {
            return StructuredNeowConditionEvaluation.NoMatch("StructuredEffectGroupMissing");
        }
        bool hasComparableOutput = RelevantEffects(groups, condition).Any();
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
        public static RewardRouteEvaluation Match(IReadOnlyList<string> ids, int? ordinal, IReadOnlyList<EvidenceCode> evidence) =>
            new(SearchDisposition.Match, ids, ordinal, evidence, string.Empty);
        public static RewardRouteEvaluation NoMatch(string code) =>
            new(SearchDisposition.NoMatch, Array.Empty<string>(), null, Array.Empty<EvidenceCode>(), code);
        public static RewardRouteEvaluation Unknown(string code) =>
            new(SearchDisposition.Unknown, Array.Empty<string>(), null, Array.Empty<EvidenceCode>(), code);
    }

    private sealed record BattleConditionEvaluation(SearchDisposition Disposition, string FailureCode)
    {
        public static BattleConditionEvaluation Match() => new(SearchDisposition.Match, string.Empty);
        public static BattleConditionEvaluation NoMatch(string code) => new(SearchDisposition.NoMatch, code);
        public static BattleConditionEvaluation Unknown(string code) => new(SearchDisposition.Unknown, code);
    }
}
