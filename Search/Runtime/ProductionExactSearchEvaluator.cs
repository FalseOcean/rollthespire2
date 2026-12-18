using RolltheSpire2.Core.Authority;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Profiles;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Bootstrap;

namespace RolltheSpire2.Search.Runtime;

internal sealed record ProductionExactSearchResult(
    SeedPredictionRequest? Request,
    SeedPredictionFacts? Facts,
    RuntimeContextAuthoritySnapshot Authority,
    SearchQueryEvaluation Evaluation,
    string FailureCode)
{
    public bool IsMatch => Evaluation.Disposition == SearchDisposition.Match;

    internal SearchCandidate ToCandidate(PreparedSearch plan, string seed, IReadOnlyList<string>? executionWarnings = null,
        MapSearchProvenance? mapSearch = null)
    {
        string fingerprint = IsMatch ? string.Join("|", new[] { plan.SnapshotFingerprint,
            Authority.EffectSnapshotFingerprint, Authority.WorldSnapshotFingerprint }
            .Where(value => !string.IsNullOrWhiteSpace(value))) : plan.SnapshotFingerprint;
        return new(seed, plan.Model.ProfileId, plan.Model.CharacterKey, plan.Model.Ascension, fingerprint, Authority, Evaluation)
        {
            Facts = Facts, ValidationIssue = IsMatch ? "" : DescribeFailure(),
            ExecutionWarnings = executionWarnings ?? [], MapSearch = mapSearch
        };
    }

    private string DescribeFailure()
    {
        string issue = string.IsNullOrWhiteSpace(Evaluation.FailureCode) ? FailureCode : Evaluation.FailureCode;
        if (string.IsNullOrWhiteSpace(issue)) issue = "Validation." + Evaluation.Disposition;
        if (Evaluation.RouteRejections.Count > 0)
            issue += "\n" + string.Join("\n", Evaluation.RouteRejections.Select(route =>
                $"route={route.RouteId};disposition={route.Disposition};reason={route.Reason}"));
        foreach (var scope in Evaluation.Evidence.Where(e => e.Code == "Party.ChildEvaluationScope").Take(4))
            issue += $"\nsource=P{scope.Ordinal};character={scope.RelatedKey}";
        return issue;
    }
}

/// <summary>
/// Production validation stage: call the version-bound Predictor for the required
/// domains and validate its result against Query. Filter predicates cannot emit
/// a final Match; SearchQueryEvaluation carries the validated route evidence.
/// </summary>
internal static partial class ProductionExactSearchEvaluator
{
    internal static ProductionExactSearchResult EvaluateCandidate(SearchModel plan, TrustedRootHashInput input,
        CancellationToken cancellationToken = default)
    {
        var strict = Evaluate(plan, input, cancellationToken);
        if (strict.Evaluation.Disposition is not (SearchDisposition.Unknown or SearchDisposition.Unsupported))
            return strict;
        SearchReplayInputs? replay = null;
        SearchReplayEstimate estimate;
        try
        {
            replay = SearchReplayInputs.For(plan);
            if (replay.Model is null) return strict;
            var conditional = Evaluate(replay.Model, input, cancellationToken);
            estimate = new(conditional.Evaluation.Disposition, replay.Assumptions,
                conditional.Evaluation.FailureCode, conditional.Evaluation.MatchedRouteIds, conditional.Evaluation.Evidence);
        }
        catch (Exception exception) when (exception is not OperationCanceledException cancelled ||
            !cancellationToken.IsCancellationRequested || cancelled.CancellationToken != cancellationToken)
        {
            string stage = replay is null ? "SearchReplayPreparation" : "SearchReplayEvaluation";
            string issue = stage + "Failed:" + exception;
            RuntimeLog.TryBackgroundWarning($"searchReplayFailed=true;stage={stage};seed={input.CanonicalSeed};" +
                $"query={plan.CompiledSearch.SemanticFingerprint};causeJson=" + RuntimeLog.SafeJson(issue));
            estimate = new(SearchDisposition.Unknown, replay?.Assumptions ?? "", issue, [], []);
        }
        return strict with { Evaluation = strict.Evaluation with { ReplayEstimate = estimate } };
    }

    public static ProductionExactSearchResult Evaluate(
        SearchModel plan,
        TrustedRootHashInput input) => Evaluate(plan, input, CancellationToken.None);

    internal static ProductionExactSearchResult Evaluate(
        SearchModel plan,
        TrustedRootHashInput input, CancellationToken cancellationToken) =>
        Evaluate(plan, input, cancellationToken, null, plan.ExactOptions);

    internal static ProductionExactSearchResult Evaluate(
        SearchModel plan, TrustedRootHashInput input,
        CancellationToken cancellationToken, ShionExactTrialOptions options) =>
        Evaluate(plan, input, cancellationToken, null, options);

    private static ProductionExactSearchResult Evaluate(
        SearchModel plan,
        TrustedRootHashInput input, CancellationToken cancellationToken,
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? preparedRelicBag, ShionExactTrialOptions options = default)
    {
        if (Semantics.CustomRunPredicates.Active(plan.CompiledSearch.NormalizedQuery))
            return EvaluateCustomRun(plan, input, cancellationToken);
        if (plan.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113)
        {
            var projection = Compilation.SearchRuleRemainders.For(plan.CompiledSearch);
            if (projection.Causes.Length != 0)
            {
                var executable = Compilation.SearchRuleRemainders.ForExecution(plan, projection);
                var checkedResult = Evaluate(executable, input, cancellationToken, preparedRelicBag, options);
                var pending = SearchQueryEvaluation.Unknown(string.Join("|", projection.Causes));
                var disposition = CombineIndependentEvaluations(checkedResult.Evaluation, pending);
                if (disposition.Disposition != SearchDisposition.NoMatch && checkedResult.Evaluation.Disposition != SearchDisposition.Match)
                    disposition = disposition with { FailureCode = disposition.FailureCode + "|" + pending.FailureCode };
                return checkedResult with { Authority = plan.Authority, Evaluation = disposition, FailureCode = disposition.FailureCode };
            }
        }
        if (plan.CompiledSearch.Context.Party is not null)
        {
            bool initialRooms = PartyInitialRooms.HasConditions(plan);
            // The execution-only projection excludes these separately owned
            // observations; the caller keeps the original request and sources.
            var domains = initialRooms ? PartyInitialRooms.IndependentDomains(plan) : plan;
            bool linkedChest = initialRooms && PartyInitialRooms.ChestNeedsOpening(plan);
            var partyResult = EvaluatePartyInitial(domains, input, cancellationToken, linkedChest ? plan : null);
            var partyEvaluation = initialRooms ? CombineIndependentEvaluations(partyResult.Evaluation,
                PartyInitialRooms.Evaluate(plan, input.RootHash, linkedChest)) : partyResult.Evaluation;
            if (partyEvaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported &&
                plan.CompiledSearch.NormalizedQuery.StandardMapRoutes.Count > 0 &&
                !partyEvaluation.Evidence.Any(e => e.Code == StandardMapExactEvaluator.RouteEvidenceCode))
            {
                partyEvaluation = CombineIndependentEvaluations(partyEvaluation,
                    StandardMapExactEvaluator.Evaluate(plan, input.SeedIdentity, cancellationToken));
            }
            return partyResult with { Authority = plan.Authority,
                Evaluation = partyEvaluation, FailureCode = partyEvaluation.FailureCode };
        }
        if ((plan.CompiledSearch.NormalizedQuery.TransformationAggregate is null) != (plan.Evaluation.TransformationAggregate is null))
            throw new InvalidOperationException("TransformationAggregate.MissingExactObligation");
        var query = plan.CompiledSearch.NormalizedQuery;
        SearchQueryEvaluation drawEvaluation = SearchQueryEvaluation.Match();
        if (query.FishingRodDrawResearch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = query.FishingRodDrawRequirements ?? Semantics.FishingRodDrawResearch.DefaultRequirements;
            if (!Semantics.FishingRodDrawResearch.Matches(input.RootHash, rows))
            {
                const string issue = Semantics.FishingRodDrawResearch.Id + ".DrawsRejected";
                return new(null, null, plan.Authority, SearchQueryEvaluation.NoMatch(issue), issue);
            }
            drawEvaluation = SearchQueryEvaluation.Match([
                new(Semantics.FishingRodDrawResearch.Id, StreamDomain: Semantics.FishingRodDrawResearch.Stream,
                    ConditionId: Semantics.FishingRodDrawResearch.Id, OutcomeId: Semantics.FishingRodDrawResearch.OutcomeIdentity(rows))]);
        }
        if (EvaluatePristineMerchants(plan.CompiledSearch, input.RootHash, cancellationToken) is { } shelves)
        {
            if (shelves.Disposition == SearchDisposition.NoMatch)
                return new(null, null, plan.Authority, shelves, shelves.FailureCode);
            drawEvaluation = CombineIndependentEvaluations(drawEvaluation, shelves);
        }
        bool unresolvedRewards = Semantics.TransformationAggregateCondition.HasUnresolvedRewardContinuation(query);
        bool unresolvedRelics = Semantics.TransformationAggregateCondition.HasUnresolvedRelicContinuation(query);
        var continuationIssue = Semantics.TransformationAggregateCondition.ContinuationIssue(unresolvedRewards, unresolvedRelics);
        SearchQueryEvaluation continuationEvaluation = continuationIssue is null
            ? SearchQueryEvaluation.Match() : SearchQueryEvaluation.Unknown(continuationIssue);
        if (unresolvedRewards || unresolvedRelics)
        {
            // These obligations require the same actual continuation as T. The
            // current model cannot supply it: retain an explicit residual, never
            // evaluate C/R against an invented independent initial state.
            plan = plan with { Evaluation = plan.Evaluation with
            {
                NormalCombatRewardConditions = unresolvedRewards ? [] : plan.Evaluation.NormalCombatRewardConditions,
                CombatCardRewardSequence = unresolvedRewards ? null : plan.Evaluation.CombatCardRewardSequence,
                CombatCardExclusion = unresolvedRewards ? null : plan.Evaluation.CombatCardExclusion,
                CombatPotionRewardSequence = unresolvedRewards ? null : plan.Evaluation.CombatPotionRewardSequence,
                RelicSequenceConditions = unresolvedRelics ? [] : plan.Evaluation.RelicSequenceConditions,
                RelicShopSequenceConditions = unresolvedRelics ? [] : plan.Evaluation.RelicShopSequenceConditions
            }};
        }
        RuntimeContextAuthoritySnapshot authority;
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? projectedBag = null;
        if (plan.Evaluation.RequiresEffectColdPath || plan.Evaluation.RequiresWorldAuthority)
        {
            if (!SearchAuthorityProjector.TryProjectForRootHash(
                    plan,
                    input.RootHash,
                    input.SeedIdentity,
                    out authority,
                    out SearchDisposition projectionDisposition,
                    out string projectionIssue,
                    out projectedBag, preparedRelicBag))
            {
                SearchQueryEvaluation projectionFailure = projectionDisposition switch
                {
                    SearchDisposition.Unsupported => SearchQueryEvaluation.Unsupported(projectionIssue),
                    SearchDisposition.NotEvaluatedByPolicy => SearchQueryEvaluation.Unknown(projectionIssue),
                    _ => SearchQueryEvaluation.Unknown(projectionIssue)
                };
                var independent = CombineIndependentEvaluations(projectionFailure,
                    StandardMapExactEvaluator.Evaluate(plan, input.SeedIdentity, cancellationToken));
                return new ProductionExactSearchResult(null, null, plan.Authority, independent, independent.FailureCode);
            }
        }
        else
        {
            authority = SearchAuthorityProjector.PreserveSeedIndependentEffectFoundation(plan.Authority);
        }

        // Canonical Event Result and Merchant Colorless are global/root-local facts.
        // Prove them directly before facts/route evaluation so neither Event
        // occurrence nor OpeningRoute precision can reject an otherwise exact result.
        // Reuse this seat's observed menu, ordered pickups and outputs whenever
        // N is already being evaluated. T alone keeps its lean numeric path.
        bool usesRewardOpening = Semantics.TransformationAggregateCondition.UsesRewardOpening(plan);
        bool shareOpening = usesRewardOpening || Semantics.TransformationAggregateCondition.HasSharedNeow(plan.Evaluation) &&
            (plan.Evaluation.CheapPredictionDomains & SeedPredictionDomainSelection.Neow) != 0;
        SearchQueryEvaluation canonicalEvaluation = Beta111CanonicalEventShopSearchEvaluator.Evaluate(
            shareOpening ? plan with { Evaluation = plan.Evaluation with { TransformationAggregate = null } } : plan,
            input.RootHash,
            authority,
            cancellationToken);
        if (canonicalEvaluation.Disposition == SearchDisposition.NoMatch)
        {
            return new ProductionExactSearchResult(
                null,
                null,
                authority,
                canonicalEvaluation,
                canonicalEvaluation.FailureCode);
        }

        var mapEvaluation = StandardMapExactEvaluator.Evaluate(plan, input.SeedIdentity, cancellationToken);
        if (mapEvaluation.Disposition == SearchDisposition.NoMatch)
            return new(null,null,authority,mapEvaluation,mapEvaluation.FailureCode);
        canonicalEvaluation = CombineIndependentEvaluations(canonicalEvaluation, mapEvaluation, drawEvaluation, continuationEvaluation);

        // These root-local facts already completed the full request. Analysis
        // requests and documents are optional consumers, not Match prerequisites.
        if ((plan.Evaluation.RequiresCanonicalRootLocalDomain || plan.CompiledSearch.NormalizedQuery.StandardMaps.Count > 0 ||
            plan.CompiledSearch.NormalizedQuery.StandardMapRoutes.Count > 0 || plan.CompiledSearch.NormalizedQuery.ElitePrefixResearch is not null ||
            query.FishingRodDrawResearch || query.MerchantRelicConditions.Count > 0 || query.MerchantPotionConditions is not null) &&
            plan.Evaluation.CheapPredictionDomains == SeedPredictionDomainSelection.None &&
            !plan.Evaluation.RequiresNormalCombatRewardDomain)
        {
            canonicalEvaluation = CombineIndependentEvaluations(canonicalEvaluation,
                ProductionQueryValidator.EvaluateInitialRoomBaseline(plan,null,input.RootHash));
            var evaluated=AttachCanonicalGlobalWitness(canonicalEvaluation,input.CanonicalSeed);
            return new(null,null,authority,evaluated,evaluated.FailureCode);
        }

        CharacterIdentity character = CharacterIdentity.FromKey(plan.CharacterKey);
        int relicSequencePreviewCount = plan.Evaluation.RelicSequenceConditions.Count == 0
            ? SeedPredictionInputLimits.DefaultRelicSequencePreviewCount
            : Math.Max(
                SeedPredictionInputLimits.DefaultRelicSequencePreviewCount,
                plan.Evaluation.RelicSequenceConditions.Max(condition => condition.RangeValue));

        if (!SeedPredictionRequest.TryCreateFromRootHash(
                input,
                character,
                plan.Ascension,
                authority.PlayersCount,
                authority.PlayerSlotIndex,
                authority,
                plan.Evaluation.AncientOptionConditions,
                plan.Evaluation.CheapPredictionDomains,
                relicSequencePreviewCount,
                plan.IncludeDiagnostics,
                out SeedPredictionRequest? cheapRequest,
                out SeedPredictionRequestError requestError))
        {
            string failure = "CheapPathRequestRejected:" + requestError;
            return new ProductionExactSearchResult(
                null,
                null,
                authority,
                CombineIndependentEvaluations(SearchQueryEvaluation.Unknown(failure), canonicalEvaluation),
                failure);
        }

        cheapRequest = cheapRequest!.WithComplexBonesDeckInteractions(
            plan.CompiledSearch.RequiresComplexBonesDeckInteractionEvaluation);
        cheapRequest.ProjectedRelicBag = projectedBag;
        cheapRequest.PartyOpeningChoices = plan.PartyOpeningChoices;
        cheapRequest.CaptureTransformationContinuation = usesRewardOpening;
        cheapRequest.RewardPoolPreparation = plan.RewardPoolPreparation;
        SelectRequiredNeowEffects(cheapRequest, plan);
        Beta111NeowIdentityReuse? identityReuse = options.OpeningReuse && plan.ProfileId == RuntimeProfileId.Beta111 &&
            plan.Authority.PlayersCount == 1 && plan.PartyOpeningChoices is null && plan.Evaluation.RequiresNormalCombatRewardDomain
                ? new() : null;
        if (identityReuse is not null) ShionExactTrialMetrics.Candidate();
        SeedPredictionFacts cheapFacts = RuntimeProfileRegistry.ObserveFromRootHash(plan.Detection, cheapRequest, input,
            identityReuse: identityReuse);
        ThrowIfPredictionFailed(cheapFacts);
        SearchQueryEvaluation cheapEvaluation = ProductionQueryValidator.EvaluateCheap(plan, cheapFacts, authority,
            out SearchQueryEvaluation openingEvaluation, input.RootHash);
        bool bindAggregateRoute = usesRewardOpening || plan.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 ||
            plan.Evaluation.NeowRoute is not null;
        SearchQueryEvaluation unfilteredRewardBase = cheapEvaluation.Disposition == SearchDisposition.Match
            ? cheapEvaluation : openingEvaluation;
        var routeEvaluation = canonicalEvaluation;
        if (shareOpening && cheapEvaluation.Disposition != SearchDisposition.NoMatch)
        {
            var transforms = TransformationAggregateValidator.Evaluate(plan, input.RootHash, authority,
                rewardOpenings: unfilteredRewardBase.Witnesses, inspectRewardMenu: true,
                openingChoices: cheapFacts.Neow?.Choices);
            canonicalEvaluation = CombineIndependentEvaluations(transforms, canonicalEvaluation);
            if (canonicalEvaluation.Disposition == SearchDisposition.NoMatch)
                return new(cheapRequest, cheapFacts, authority, canonicalEvaluation, canonicalEvaluation.FailureCode);
            // An unrelated missing event or shop observation must not hide a
            // contradiction between the reward and transformation routes.
            routeEvaluation = canonicalEvaluation.Disposition == SearchDisposition.Match ? canonicalEvaluation : transforms;
        }
        SearchQueryEvaluation BindRoutes(SearchQueryEvaluation source)
        {
            if (source.Disposition != SearchDisposition.Match) return source;
            if (routeEvaluation.Disposition == SearchDisposition.Match)
                return MergeCanonicalGlobalEvidence(source, routeEvaluation, bindAggregateRoute);
            // All observed T routes are either disproven or pending. C can
            // still disprove the latter without reviving any rejected route.
            return shareOpening && routeEvaluation.RouteRejections.Count > 0 ? routeEvaluation : source;
        }
        cheapEvaluation = BindRoutes(cheapEvaluation);
        SearchQueryEvaluation rewardBase = cheapEvaluation.Disposition == SearchDisposition.Match ? cheapEvaluation : BindRoutes(openingEvaluation);
        SearchMatchWitness[] pendingRewardRoutes = rewardBase.RouteRejections.Count == 0
            ? []
            : unfilteredRewardBase.Witnesses.Where(w =>
                rewardBase.RouteRejections.Any(r => IsSameAggregateOpeningRoute(w, r))).ToArray();
        if (cheapEvaluation.Disposition == SearchDisposition.NoMatch || !plan.Evaluation.RequiresNormalCombatRewardDomain ||
            (pendingRewardRoutes.Length == 0 && (rewardBase.Disposition != SearchDisposition.Match ||
                !rewardBase.Witnesses.Any(w => !string.IsNullOrWhiteSpace(w.OpeningRouteId)))))
        {
            cheapEvaluation = CombineIndependentEvaluations(cheapEvaluation, canonicalEvaluation, rewardBase);
            return new ProductionExactSearchResult(
                cheapRequest,
                cheapFacts,
                authority,
                cheapEvaluation,
                cheapEvaluation.FailureCode);
        }

        SeedPredictionDomainSelection rewardDomains =
            SeedPredictionDomainSelection.Neow |
            SeedPredictionDomainSelection.NormalCombatRewards;
        int legacyHorizon = plan.CompiledSearch.NormalizedQuery.LegacyCombatRewardConstraints
            .Select(condition => condition.BattleOrdinal == 0 ? 3 : condition.BattleOrdinal)
            .DefaultIfEmpty(1).Max();
        NormalCombatRewardProjectionRequest rewardProjectionRequest = BuildRewardProjectionRequest(plan) with
        {
            BattleCount = Math.Max(Math.Max(legacyHorizon, plan.Evaluation.CombatCardExclusion?.BattleCount ?? 0),
                Math.Max(plan.Evaluation.CombatCardRewardSequence?.Count ?? 0, plan.Evaluation.CombatPotionRewardSequence?.Count ?? 0))
        };
        if (!SeedPredictionRequest.TryCreateFromRootHash(
                input,
                character,
                plan.Ascension,
                authority.PlayersCount,
                authority.PlayerSlotIndex,
                authority,
                plan.Evaluation.AncientOptionConditions,
                rewardDomains,
                relicSequencePreviewCount,
                plan.IncludeDiagnostics,
                rewardProjectionRequest,
                out SeedPredictionRequest? rewardRequest,
                out requestError))
        {
            string failure = "RewardPathRequestRejected:" + requestError;
            return new ProductionExactSearchResult(
                cheapRequest,
                cheapFacts,
                authority,
                CombineIndependentEvaluations(SearchQueryEvaluation.Unknown(failure), canonicalEvaluation),
                failure);
        }

        rewardRequest = rewardRequest!.WithComplexBonesDeckInteractions(
            plan.CompiledSearch.RequiresComplexBonesDeckInteractionEvaluation);
        rewardRequest.ProjectedRelicBag = projectedBag;
        rewardRequest.PartyOpeningChoices = plan.PartyOpeningChoices;
        rewardRequest.RewardPoolPreparation = plan.RewardPoolPreparation;
        SelectRequiredNeowEffects(rewardRequest, plan);
        // Both requests use this candidate's same authority, effect roots,
        // Bones mode and party choices. Reuse the immutable opening projection;
        // the profile still validates identity authority and the full reward
        // sequence. The candidate-local proof avoids only duplicate pure identity work.
        SeedPredictionFacts rewardFacts = RuntimeProfileRegistry.ObserveFromRootHash(plan.Detection, rewardRequest, input,
            cheapFacts.Neow?.Choices ?? [], identityReuse);
        if (identityReuse?.WasReused == true) ShionExactTrialMetrics.IdentityReused();
        ThrowIfPredictionFailed(rewardFacts);
        SearchQueryEvaluation evaluation = rewardBase.Disposition == SearchDisposition.Match
            ? ProductionQueryValidator.EvaluateRewards(plan, rewardFacts, rewardBase)
            : SearchQueryEvaluation.NoMatch("TransformationAggregate.NoProvenSharedOpeningRoute");
        if (evaluation.Disposition == SearchDisposition.NoMatch && pendingRewardRoutes.Length > 0)
        {
            // A route with an unresolved T output can still be disproven by C.
            // Its reward match cannot serve as proof of the combined request.
            var pending = ProductionQueryValidator.EvaluateRewards(plan, rewardFacts, SearchQueryEvaluation.Match(
                unfilteredRewardBase.Evidence, pendingRewardRoutes.Select(w => w.OpeningRouteId).Distinct(StringComparer.Ordinal).ToArray(),
                pendingRewardRoutes));
            if (pending.Disposition != SearchDisposition.NoMatch)
                evaluation = SearchQueryEvaluation.Unknown("TransformationAggregate.SharedOpeningRouteOutputUnknown")
                    with { RouteRejections = rewardBase.RouteRejections };
        }
        evaluation = CombineIndependentEvaluations(evaluation, cheapEvaluation, canonicalEvaluation);
        if (bindAggregateRoute && plan.Evaluation.TransformationAggregate is not null && evaluation.Disposition == SearchDisposition.Match)
            evaluation = evaluation with { Evidence = evaluation.Evidence.Where(e => e.Code != "TransformationAggregateMatched" ||
                e.AcquisitionOrder is not { Count: > 0 } || evaluation.Witnesses.Any(w => IsSameAggregateOpeningRoute(w, e))).ToArray() };
        return new ProductionExactSearchResult(
            rewardRequest,
            rewardFacts,
            authority,
            evaluation,
            evaluation.FailureCode);
    }

    internal static SearchQueryEvaluation CombineIndependentEvaluations(params SearchQueryEvaluation[] evaluations)
    {
        // NoMatch proves a conjunction false even if another independent
        // observation is unresolved. Only all-Match may carry proof witnesses.
        SearchQueryEvaluation? mismatch = evaluations.FirstOrDefault(e => e.Disposition == SearchDisposition.NoMatch);
        if (mismatch is not null) return mismatch;
        SearchQueryEvaluation? unresolved = evaluations.FirstOrDefault(e => e.Disposition != SearchDisposition.Match);
        if (unresolved is not null)
        {
            // A known route or shared offer remains useful even if another
            // observation is unavailable. Neither confirms the whole query.
            var independent = evaluations.SelectMany(e => e.Evidence)
                .Where(e => e.Code is StandardMapExactEvaluator.RouteEvidenceCode or PartyInitialRooms.ChestEvidence);
            return unresolved with { Evidence = unresolved.Evidence.Concat(independent).Distinct().ToArray() };
        }
        return evaluations[0] with { Evidence = evaluations.SelectMany(e => e.Evidence).Distinct().ToArray() };
    }

    private static void SelectRequiredNeowEffects(SeedPredictionRequest request, SearchModel plan)
    {
        request.NeowEffectRoots = !plan.Evaluation.RequiresEffectColdPath
            ? new HashSet<ModelKey>()
            : plan.Evaluation.NeowRoute is { IsValid: true } pinned
                ? new HashSet<ModelKey> { pinned.RouteRelicKey }
                : null;
    }

    // Error is not a semantic Unknown/NoMatch. Do not let a failed computation
    // mark its candidate complete and advance the session's committed prefix.
    internal static void ThrowIfPredictionFailed(SeedPredictionFacts facts)
    {
        if (!facts.Warnings.Any(w => w.Code == PredictionWarningCode.AnalysisFailed)) return;
        string evidence = string.Join(" | ", facts.Diagnostics
            .Where(d => d.Code == PredictionDiagnosticCodes.Exception).Select(d => d.Value));
        throw new InvalidOperationException($"ProductionExact.AnalysisFailed:{facts.PredictorId}:{facts.CanonicalSeed}:{evidence}");
    }

    // Both observations use the same initial personal stock, regardless of a
    // selected opening or a shared chest. A known miss disproves the request
    // even if another seat or the other shelf is unresolved.
    private static SearchQueryEvaluation? EvaluatePristineMerchants(Semantics.CompiledSearch compiled,
        ulong rootHash, CancellationToken token)
    {
        var query = compiled.NormalizedQuery;
        SearchQueryEvaluation? bottles = null;
        if (query.MerchantPotionConditions is { } rows)
        {
            token.ThrowIfCancellationRequested();
            bottles = Semantics.MerchantPotionQueryEvaluator.Evaluate(rows, compiled.Context, rootHash);
            if (bottles.Disposition == SearchDisposition.NoMatch) return bottles;
        }
        if (query.MerchantRelicConditions.Count == 0) return bottles;
        token.ThrowIfCancellationRequested();
        var relics = Semantics.MerchantRelicQueryEvaluator.Evaluate(query.MerchantRelicConditions,
            compiled.Context.Authority, rootHash, compiled.Context.AppliedCustomRun);
        return bottles is null ? relics : CombineIndependentEvaluations(bottles, relics);
    }

    private static ProductionExactSearchResult EvaluatePartyInitial(SearchModel plan, TrustedRootHashInput input,
        CancellationToken cancellationToken, SearchModel? chest)
    {
        if (plan.CompiledSearch.UsesPartyFamilyProjection)
        {
            var result = EvaluatePartyFamilies(plan, input, cancellationToken, chest);
            if (result.Evaluation.Disposition is not (SearchDisposition.Match or SearchDisposition.NoMatch))
            {
                // An unresolved shared observation or earlier seat cannot hide a
                // contradiction in a later root/slot-local Event, Darv, pristine Shop
                // or closed reward pool. These facts consume no opening continuation
                // and prove no route/occurrence. Do not resume dependent N/C children
                // with an invented shared cursor, or use a local Match as a witness.
                foreach (var personal in plan.CompiledSearch.PlayerSearches.Take(plan.CompiledSearch.Context.Party!.Players.Count))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var child = Compilation.SearchPreparationCompiler.ForPlayer(plan, personal);
                    if (child.Evaluation.RequiresNormalCombatRewardDomain &&
                        Semantics.SearchFeasibilityAnalyzer.TryProveCombatRewardIdentityImpossible(personal,
                            out var conflict, plan.CompiledSearch.Context.Party))
                    {
                        var rejected = SearchQueryEvaluation.NoMatch(conflict!.Diagnostic);
                        result = new(null, null, child.Authority, rejected, rejected.FailureCode);
                        break;
                    }
                    if (EvaluatePristineMerchants(personal, input.RootHash, cancellationToken)
                            is { Disposition: SearchDisposition.NoMatch } shelves)
                    {
                        result = new(null, null, child.Authority, shelves, shelves.FailureCode);
                        break;
                    }
                    if (!child.Evaluation.RequiresEventResultDomain && !child.Evaluation.RequiresMerchantColorlessDomain &&
                        child.Evaluation.TransformationAggregate is null) continue;
                    var authority = SearchAuthorityProjector.PreserveSeedIndependentEffectFoundation(child.Authority);
                    var independent = Beta111CanonicalEventShopSearchEvaluator.Evaluate(child, input.RootHash, authority, cancellationToken);
                    if (independent.Disposition != SearchDisposition.NoMatch) continue;
                    result = new(null, null, authority, independent, independent.FailureCode);
                    break;
                }
            }
            if (result.Evaluation.Disposition == SearchDisposition.Match || ReferenceEquals(result.Authority, plan.Authority)) return result;
            // A child owns its observation and unresolved cause. The whole-table
            // result still belongs to the parent request's delivery identity.
            // Retain the child facts/request for diagnostics without relabeling
            // their observed payload or manufacturing a whole-table witness.
            var source = result.Authority;
            var scope = new SearchMatchEvidence("Party.ChildEvaluationScope", RelatedKey: source.Character.CharacterKey,
                EvidenceCode: new("Party.NonMatch.SourceContext"), ProfileId: source.ProfileId,
                Authority: source.SourceAuthority, AuthorityFingerprint: string.Join("|", source.CatalogFingerprint,
                    source.UnlockSnapshotFingerprint, source.EffectSnapshotFingerprint, source.WorldSnapshotFingerprint),
                Ordinal: source.PlayerSlotIndex + 1);
            return result with { Authority = plan.Authority,
                Evaluation = result.Evaluation with { Evidence = [..result.Evaluation.Evidence, scope] } };
        }
        var party = plan.CompiledSearch.Context.Party!;
        var query = plan.CompiledSearch.NormalizedQuery;
        var initial = ProjectPartyObservations(input, party, query, includeWorld: true);
        SearchQueryEvaluation initialStatus = EvaluatePartyObservations(query, initial);
        if (initialStatus.Disposition != SearchDisposition.Match)
            return PartyObservationResult(plan, input, initial, initialStatus);
        PartySeedInformation? observation;
        try { observation = Semantics.PartyNeowQuery.Complete(initial, plan.CompiledSearch, cancellationToken); }
        catch (PartyNeowObservationUnavailable missing)
        {
            return PartyObservationResult(plan, input, initial, SearchQueryEvaluation.Unknown(missing.Message));
        }
        if (observation is null) return new(null, null, plan.Authority, SearchQueryEvaluation.NoMatch("Party.N.NoJointWitness"), "Party.N.NoJointWitness");
        if (observation.Root != input.RootHash) throw new InvalidOperationException("Party.WrongRoot");
        if (!Semantics.PartyInitialQuery.MatchesWorld(query, observation) || !Semantics.PartyInitialQuery.MatchesOffers(query, observation))
            return new(null, null, plan.Authority, SearchQueryEvaluation.NoMatch("Party.InitialPredicate"), "Party.InitialPredicate");
        var request = SeedPredictionRequest.ForPartyInitialInformation(input, party, plan.IncludeDiagnostics);
        var facts = CreateCanonicalOnlyFacts(request, plan, input, observation);
        var evidence = new List<SearchMatchEvidence>();
        if (Semantics.PartyInitialQuery.HasWorld(query)) evidence.Add(new("W.World.Shared.Initial", AuthorityFingerprint: party.Fingerprint));
        foreach (var p in query.Players.Where(p => !p.Offers.IsEmpty))
            evidence.Add(new($"N.Neow.P{p.Slot + 1}.InitialOffers", AuthorityFingerprint: party.Fingerprint,
                OrderedOptionKeys: observation.Players[p.Slot].Offers));
        foreach (var transaction in observation.Transactions)
            evidence.Add(new($"N.Neow.P{transaction.Slot + 1}.SelectedResult.{transaction.Intent}", AuthorityFingerprint: party.Fingerprint,
                OrderedOptionKeys: [transaction.Option]));
        return new(request, facts, plan.Authority, SearchQueryEvaluation.Match(evidence), "");
    }

    private static ProductionExactSearchResult EvaluatePartyFamilies(SearchModel plan,
        TrustedRootHashInput input, CancellationToken token, SearchModel? chest)
    {
        var party = plan.CompiledSearch.Context.Party!;
        // The shared child owns requested World facts. This envelope only needs
        // the players whose initial N observations participate in the query.
        var initial = ProjectPartyObservations(input, party, plan.CompiledSearch.NormalizedQuery,
            includeWorld: false) with { IncludesFamilyInformation = true };
        SearchQueryEvaluation initialStatus = EvaluatePartyObservations(plan.CompiledSearch.NormalizedQuery, initial, includeWorld: false);
        if (initialStatus.Disposition != SearchDisposition.Match)
            return PartyObservationResult(plan, input, initial, initialStatus);
        if (!Semantics.PartyInitialQuery.MatchesOffers(plan.CompiledSearch.NormalizedQuery, initial))
            return new(null, null, plan.Authority, SearchQueryEvaluation.NoMatch("Party.InitialOffers"), "Party.InitialOffers");
        var shared = Compilation.SearchPreparationCompiler.ForPlayer(plan, plan.CompiledSearch.PlayerSearches[^1]);
        var sharedResult = HasPartyChildObservations(shared) ? Evaluate(shared, input, token) : null;
        if (sharedResult is { IsMatch: false }) return sharedResult;
        var streams = NeowEffectRngContext.CreateFromRootHash(Beta111Profile.Instance, input.RootHash, 0);
        var evidence = new List<SearchMatchEvidence>(sharedResult?.Evaluation.Evidence ?? []) { new(Semantics.PartyInitialQuery.OpeningPremiseId) };
        var transactions = new List<PartyNeowResult>();
        // Root and original owner are fixed for this synchronous candidate. The
        // bag is independent of shared opening cursors; each effect clones it.
        var preparedBags = new Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>?[party.Players.Count];
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>> BagForSlot(int slot)
        {
            if (preparedBags[slot] is { } prepared) return prepared;
            var owner = party.Players[slot];
            ulong root = input.RootHash;
            return preparedBags[slot] = new(
                () => NeowRewardGenerator.BuildSearchRelicBag(Beta111Profile.Instance, root, owner),
                LazyThreadSafetyMode.None);
        }
        if (!plan.CompiledSearch.NormalizedQuery.Players.Any(p => p.Conditions.OpeningRoute is not null || p.Conditions.HasCombatRewardConstraints))
        {
            foreach (var personal in plan.CompiledSearch.PlayerSearches.Take(party.Players.Count))
            {
                var result = EvaluateUnselected(personal);
                if (result is null) continue;
                if (!result.IsMatch) return result;
                evidence.AddRange(result.Evaluation.Evidence.Select(e => e with { Code = $"P{personal.Context.Authority.PlayerSlotIndex + 1}." + e.Code }));
            }
            var envelope = SeedPredictionRequest.ForPartyInitialInformation(input, party, plan.IncludeDiagnostics);
            return new(envelope, CreateCanonicalOnlyFacts(envelope, plan, input, initial), plan.Authority,
                SearchQueryEvaluation.Match(evidence), "");
        }
        ProductionExactSearchResult? unresolved = null;
        List<SearchRouteRejection>? rejected = null;
        var selectedForChest = chest is null ? null : new List<Core.Neow.NeowChoiceResult>(party.Players.Count);
        var matched = Visit(0, streams.Niche, streams.CombatPotionGeneration, true);
        return matched ?? unresolved ?? new(null, null, plan.Authority,
            SearchQueryEvaluation.NoMatch("Party.NoJointOpeningWitness") with { RouteRejections = rejected ?? [] },
            "Party.NoJointOpeningWitness");

        // Diagnostic samples only. A later witness or an unresolved branch
        // discards these misses. Keep distinct causes, not just the last seat.
        void RecordMiss(int? seat, string reason, string route = "", IReadOnlyList<ModelKey>? order = null)
        {
            if (rejected is { Count: >= 8 }) return;
            string scope = seat.HasValue ? $"P{seat}/" : "Party/";
            rejected ??= [];
            if (rejected.Any(r => r.Reason == reason && r.RouteId.StartsWith(scope, StringComparison.Ordinal))) return;
            string prefix = string.Join("+", transactions.Select(t =>
                $"P{t.Slot + 1}=" + (t.OpeningRouteId.Length > 0 ? t.OpeningRouteId : t.Option.Serialized)));
            rejected.Add(new(scope + prefix + (prefix.Length > 0 && route.Length > 0 ? "+" : "") + route,
                order ?? [], SearchDisposition.NoMatch, reason));
        }

        ProductionExactSearchResult? EvaluateUnselected(Semantics.CompiledSearch compiled)
        {
            var child = Compilation.SearchPreparationCompiler.ForPlayer(plan, compiled);
            // A None-domain general request defaults to N. Do not manufacture
            // that unrelated prediction for a seat with no evaluation obligation.
            if (!HasPartyChildObservations(child)) return null;
            if (!child.Evaluation.HasNeowConstraints) return Evaluate(child, input, token);
            var owner = party.Players[compiled.Context.Authority.PlayerSlotIndex];
            if (!SeedPredictionRequest.TryCreateFromRootHash(input, owner.Character, owner.Ascension,
                owner.PlayersCount, owner.PlayerSlotIndex, owner, compiled.Context.EvaluationAssumptions.AncientEligibilityAssumptions,
                SeedPredictionDomainSelection.Neow, 10, false, out var request, out var error))
                throw new InvalidOperationException("Party.UnselectedPlayerRequest:" + error);
            // Observation-only N starts at its initial shared cursor and uses the
            // same explicit Capsule obtain-effect premise as selected openings.
            SelectRequiredNeowEffects(request!, child);
            var preparedBag = BagForSlot(owner.PlayerSlotIndex);
            var choices = PartyNeowProjection.ProjectChoices(request!, input.RootHash,
                streams.Niche, streams.CombatPotionGeneration, true, Semantics.PartyInitialQuery.CapsuleEffectPremise(compiled.Query), preparedBag);
            return Evaluate(child with { PartyOpeningChoices = choices }, input, token, preparedBag);
        }

        ProductionExactSearchResult? Visit(int slot, Core.Rng.Xoshiro256StarStar niche, Core.Rng.Xoshiro256StarStar potions, bool sharedRngKnown)
        {
            token.ThrowIfCancellationRequested();
            if (slot == party.Players.Count)
            {
                // The shared row belongs to this joint choice, including the
                // actual Bones order. A miss only eliminates this branch.
                if (chest is not null)
                {
                    var row = PartyInitialRooms.EvaluateChest(chest, input.RootHash, selectedForChest!);
                    if (row.Disposition != SearchDisposition.Match)
                    {
                        if (row.Disposition != SearchDisposition.NoMatch)
                            unresolved ??= new(null, null, plan.Authority, row, row.FailureCode);
                        else RecordMiss(null, row.FailureCode);
                        return null;
                    }
                    evidence.AddRange(row.Evidence);
                }
                var envelope = SeedPredictionRequest.ForPartyInitialInformation(input, party, plan.IncludeDiagnostics);
                return new(envelope, CreateCanonicalOnlyFacts(envelope, plan, input, initial with { Transactions = transactions.ToArray() }), plan.Authority,
                    SearchQueryEvaluation.Match(evidence.ToArray()), "");
            }
            var compiled = plan.CompiledSearch.PlayerSearches[slot];
            if (compiled.Query.OpeningRoute is null && !compiled.Query.HasCombatRewardConstraints)
            {
                // Explicit product premise: an unselected predecessor consumes no shared RNG.
                var independent = EvaluateUnselected(compiled);
                if (independent is { IsMatch: false }) return independent;
                int count = evidence.Count;
                if (independent is not null)
                    evidence.AddRange(independent.Evaluation.Evidence.Select(e => e with { Code = $"P{slot + 1}." + e.Code }));
                var found = Visit(slot + 1, niche, potions, sharedRngKnown);
                evidence.RemoveRange(count, evidence.Count - count);
                return found;
            }

            var owner = party.Players[slot];
            if (!SeedPredictionRequest.TryCreateFromRootHash(input, owner.Character, owner.Ascension,
                owner.PlayersCount, slot, owner, compiled.Context.EvaluationAssumptions.AncientEligibilityAssumptions,
                SeedPredictionDomainSelection.Neow, 10, false, out var request, out var error))
                throw new InvalidOperationException("Party.PlayerRequest:" + error);
            SelectRequiredNeowEffects(request!, Compilation.SearchPreparationCompiler.ForPlayer(plan, compiled));
            if (chest is not null && compiled.Query.OpeningRoute is { } route)
                request!.NeowEffectRoots = new HashSet<ModelKey> { route.RouteRelicKey };
            else if (chest is not null && compiled.ResolvedRouteSemantics.CombatReward.Kind == Semantics.ResolvedCombatRewardRouteKind.AnyRealOpeningRoute)
                request!.NeowEffectRoots = null;
            var preparedBag = BagForSlot(slot);
            var choices = PartyNeowProjection.ProjectChoices(request!, input.RootHash, niche, potions, sharedRngKnown,
                Semantics.PartyInitialQuery.CapsuleEffectPremise(compiled.Query), preparedBag,
                captureTransformationContinuation: compiled.Query.OpeningRoute is null && compiled.Query.TransformationAggregate is { UsesAncient: true });
            // Each candidate uses one actual acquisition route. Only the neutral policy preserves shared cursors.
            var selected = compiled.Query.OpeningRoute?.RouteRelicKey;
            bool triedChoice = false;
            foreach (var choice in choices.Where(c => selected is null || c.RelicKey == selected).SelectMany(PartyNeowProjection.ConcreteRoutes))
            {
                triedChoice = true;
                var local = selected is not null
                    ? compiled.Query with { OpeningRoute = new(choice.RelicKey) } : compiled.Query;
                var pinned = local == compiled.Query ? compiled : Semantics.SearchCompiler.CompilePlayer(local, compiled.Context);
                var child = Compilation.SearchPreparationCompiler.ForPlayer(plan, pinned) with { PartyOpeningChoices = [choice] };
                var result = Evaluate(child, input, token, preparedBag);
                if (!result.IsMatch)
                {
                    if (result.Evaluation.Disposition != SearchDisposition.NoMatch) unresolved ??= result;
                    else if (result.Evaluation.RouteRejections.Count == 0)
                        RecordMiss(slot + 1, result.Evaluation.FailureCode, choice.RelicKey.Serialized);
                    else
                        foreach (var rejection in result.Evaluation.RouteRejections)
                            if (rejection.Disposition == SearchDisposition.NoMatch)
                                RecordMiss(slot + 1, rejection.Reason, rejection.RouteId, rejection.AcquisitionOrder);
                    continue;
                }
                var continuation = choice.OpeningRewardContinuations?.Routes.SingleOrDefault();
                bool neutralPredecessor = selected is null &&
                    compiled.ResolvedRouteSemantics.CombatReward.Kind != Semantics.ResolvedCombatRewardRouteKind.AnyRealOpeningRoute;
                bool nextSharedKnown = sharedRngKnown && (neutralPredecessor || continuation?.NicheState is not null && continuation.CombatPotionGenerationState is not null);
                int before = evidence.Count;
                evidence.AddRange(result.Evaluation.Evidence.Select(e => e with { Code = $"P{slot + 1}." + e.Code }));
                var knownOrder = result.Evaluation.Evidence.FirstOrDefault(e =>
                    e.Code == "BonesIdentityMatched" && e.AcquisitionOrder is { Count: 2 })?.AcquisitionOrder;
                transactions.Add(new(slot, choice.RelicKey, PartyNeowIntent.ResultTarget, [], choice.EffectGroups, choice.EffectGroups)
                {
                    OpeningRouteId = continuation?.Route.RouteId ?? "",
                    AcquisitionOrder = continuation?.Route.RouteKind == OpeningRewardRouteKind.BonesAcquisitionOrder &&
                        continuation.Route.AcquisitionOrder.Count == 2 ? continuation.Route.AcquisitionOrder : knownOrder
                });
                // Unknown shared state taints only a later consumer; independent family facts remain usable.
                if (!neutralPredecessor) selectedForChest?.Add(choice);
                var found = Visit(slot + 1, !neutralPredecessor && nextSharedKnown ? continuation!.NicheState!.Restore() : niche,
                    !neutralPredecessor && nextSharedKnown ? continuation!.CombatPotionGenerationState!.Restore() : potions, nextSharedKnown);
                if (!neutralPredecessor && selectedForChest is not null) selectedForChest.RemoveAt(selectedForChest.Count - 1);
                transactions.RemoveAt(transactions.Count - 1);
                evidence.RemoveRange(before, evidence.Count - before);
                if (found is not null) return found;
            }
            if (!triedChoice && selected is { } target &&
                initial.Players.Single(p => p.Slot == slot) is { ObservationRequested: true, IdentityPrecision: PredictionPrecision.Exact } offers &&
                !offers.Offers.Contains(target))
                RecordMiss(slot + 1, "SelectedNeowRouteRelicMissing:" + target.Serialized, target.Serialized);
            return null;
        }
    }

    private static bool HasPartyChildObservations(SearchModel child) =>
        child.CompiledSearch.NormalizedQuery.MerchantRelicConditions.Count > 0 ||
        child.CompiledSearch.NormalizedQuery.MerchantPotionConditions is not null ||
        child.Evaluation.HasNeowConstraints || child.Evaluation.RequiresWorldDomain ||
        child.Evaluation.RequiresRelicSequenceDomain || child.Evaluation.RequiresNormalCombatRewardDomain ||
        child.Evaluation.RequiresCanonicalRootLocalDomain || child.CompiledSearch.NormalizedQuery.StandardMaps.Count > 0 ||
        child.CompiledSearch.NormalizedQuery.StandardMapRoutes.Count > 0 || child.CompiledSearch.NormalizedQuery.ElitePrefixResearch is not null;

    private static bool RequiresPartyInitialOffers(Semantics.PlayerOfferQuery player)
    {
        var n = player.Conditions.LegacyNeow;
        return !player.Offers.IsEmpty || player.SelectedOption is not null ||
            player.Conditions.HasCombatRewardConstraints || player.Conditions.OpeningRoute is not null ||
            player.Conditions.StructuredOpeningEffects.Count > 0 || player.Conditions.NeowOfferWhitelist is not null || !n.NeowRelics.IsEmpty || n.RequireNeowsBones ||
            !n.BonesRelics.IsEmpty || n.RequiredBonesCombination.Count > 0 || n.RequiredBonesAcquisitionOrder.Count > 0 ||
            n.RequireSmallCapsule || n.RequireLargeCapsule || !n.CapsuleContainedRelics.IsEmpty || n.RequireWhetstone ||
            n.RequireWarPaint || n.RequiredFinalCurse.HasValue || n.BannedFinalCurses.Count > 0 ||
            n.EffectOutputConditions.Any(c => !c.IsEmpty) || n.Preset != NeowSearchPreset.None;
    }

    private static bool RequiresPartyBosses(Semantics.SearchQuery query) =>
        query.LegacyWorld.BossFilters.Count > 0 || query.LegacyWorld.BossOrdinalFilters.Count > 0 ||
        query.VariantBossBranches.Any(b => !b.FirstBoss.IsEmpty || b.IncludesSecondBoss);

    private static PartySeedInformation ProjectPartyObservations(TrustedRootHashInput input,
        OrderedPartyAuthority party, Semantics.SearchQuery query, bool includeWorld) =>
        PartySeedInformation.Project(input.CanonicalSeed, party,
            includeActs: includeWorld && query.VariantBossBranches.Count > 0,
            includeBosses: includeWorld && RequiresPartyBosses(query),
            query.Players.Where(RequiresPartyInitialOffers).Select(p => p.Slot).ToHashSet());

    private static SeedPredictionFacts CreateCanonicalOnlyFacts(
        SeedPredictionRequest request,
        SearchModel plan,
        TrustedRootHashInput input, PartySeedInformation? party = null) => new()
    {
        Party = party,
        Context = PredictionContext.FromRequest(request, plan.Detection.DisplayVersion, plan.ProfileId),
        PredictorId = party is null ? "Beta111CanonicalEventShopSearchEvaluator" : "Beta111PartyInitialInformation",
        OriginalSeed = request.OriginalSeed,
        CanonicalSeed = input.CanonicalSeed,
        Warnings = Array.Empty<PredictionWarning>(),
        Diagnostics = Array.Empty<PredictionDiagnostic>(),
        InputStatus = SeedPredictionInputStatus.Ready
    };

    internal static SearchQueryEvaluation EvaluatePartyObservations(Semantics.SearchQuery query, PartySeedInformation initial, bool includeWorld = true)
    {
        SearchQueryEvaluation? unresolved = null;
        foreach (var player in query.Players)
        {
            if (!RequiresPartyInitialOffers(player)) continue;
            var offers = initial.Players.Single(p => p.Slot == player.Slot);
            if (offers.IdentityPrecision != PredictionPrecision.Exact)
                unresolved ??= offers.IdentityPrecision == PredictionPrecision.Unsupported
                    ? SearchQueryEvaluation.Unsupported(offers.IssueCode) : SearchQueryEvaluation.Unknown(offers.IssueCode);
            else if (Semantics.NeowOfferWhitelist.DependsOnExtra(offers.Offers, offers.PossibleExtraOffers,
                player.Offers, player.Conditions.NeowOfferWhitelist,
                player.Conditions.OpeningRoute?.RouteRelicKey ?? player.SelectedOption?.Option))
                unresolved ??= SearchQueryEvaluation.Unknown("NeowAdditionalOfferUnobserved:P" + (player.Slot + 1));
            else if (!Semantics.PartyInitialQuery.Matches(player.Offers, offers.Offers))
                return SearchQueryEvaluation.NoMatch("Party.InitialOffers:P" + (player.Slot + 1));
        }
        if (includeWorld && Semantics.PartyInitialQuery.HasWorld(query))
        {
            var world = Semantics.PartyInitialQuery.EvaluateWorld(query, initial);
            if (world.Disposition == SearchDisposition.NoMatch) return world;
            if (world.Disposition != SearchDisposition.Match) unresolved ??= world;
        }
        return unresolved ?? SearchQueryEvaluation.Match();
    }

    private static ProductionExactSearchResult PartyObservationResult(SearchModel plan,
        TrustedRootHashInput input, PartySeedInformation information, SearchQueryEvaluation evaluation)
    {
        var request = SeedPredictionRequest.ForPartyInitialInformation(input, plan.CompiledSearch.Context.Party!, plan.IncludeDiagnostics);
        return new(request, CreateCanonicalOnlyFacts(request, plan, input, information), plan.Authority, evaluation, evaluation.FailureCode);
    }

    private static NormalCombatRewardProjectionRequest BuildRewardProjectionRequest(SearchModel plan) =>
        plan.CombatRewardRoutePolicy.ExactPolicy switch
        {
            CombatRewardExactRoutePolicy.PinnedRealRoute when plan.Evaluation.NeowRoute is { IsValid: true } pinned =>
                new NormalCombatRewardProjectionRequest(
                    NormalCombatRewardProjectionScope.SearchExact,
                    NormalCombatRewardRouteSelectionMode.PinnedRealRoute,
                    pinned.RouteRelicKey,
                    plan.Evaluation.RequiredBonesAcquisitionOrder),
            CombatRewardExactRoutePolicy.UnpinnedVerifyNeutralRealRoute =>
                new NormalCombatRewardProjectionRequest(
                    NormalCombatRewardProjectionScope.SearchExact,
                    NormalCombatRewardRouteSelectionMode.ProvablyNeutralRealRoutes),
            CombatRewardExactRoutePolicy.UnpinnedVerifyAnyRealRoute => new NormalCombatRewardProjectionRequest(
                NormalCombatRewardProjectionScope.SearchExact, NormalCombatRewardRouteSelectionMode.AllRealRoutes),
            _ => throw new InvalidOperationException("MissingCombatRewardOpeningPolicy")
        };

    private static SearchQueryEvaluation AttachCanonicalGlobalWitness(
        SearchQueryEvaluation canonicalEvaluation,
        string canonicalSeed)
    {
        if (canonicalEvaluation.Disposition != SearchDisposition.Match)
            return canonicalEvaluation;

        string[] conditionIds = canonicalEvaluation.Evidence
            .Select(item => item.ConditionId ?? item.Code)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        EvidenceCode[] evidenceCodes = canonicalEvaluation.Evidence
            .Select(item => item.EvidenceCode)
            .Where(code => !string.IsNullOrWhiteSpace(code.Value))
            .Distinct()
            .ToArray();
        var witness = new SearchMatchWitness(
            canonicalSeed,
            string.Empty,
            Array.Empty<ModelKey>(),
            conditionIds,
            string.Empty,
            null,
            evidenceCodes);
        return SearchQueryEvaluation.Match(
            canonicalEvaluation.Evidence,
            Array.Empty<string>(),
            new[] { witness });
    }

    internal static SearchQueryEvaluation MergeCanonicalGlobalEvidence(
        SearchQueryEvaluation factsEvaluation,
        SearchQueryEvaluation canonicalEvaluation,
        bool bindAggregateRoute = true)
    {
        if (factsEvaluation.Disposition != SearchDisposition.Match ||
            canonicalEvaluation.Disposition != SearchDisposition.Match ||
            canonicalEvaluation.Evidence.Count == 0)
        {
            return factsEvaluation;
        }

        // An aggregate's Bones results are route facts, not global facts. Retain
        // every matching route, then intersect with the N witness carrying R's
        // proven bag facts before C validates its copied Rewards continuation.
        // Never combine two existential routes or report discarded T alternatives.
        var aggregateRoutes = canonicalEvaluation.Evidence.Where(e =>
            e.Code == "TransformationAggregateMatched" && e.AcquisitionOrder is { Count: > 0 }).ToArray();
        SearchRouteRejection[] pending = [];
        if (bindAggregateRoute && aggregateRoutes.Length > 0)
        {
            var compatible = factsEvaluation.Witnesses.Where(w => aggregateRoutes.Any(e => IsSameAggregateOpeningRoute(w, e))).ToArray();
            pending = canonicalEvaluation.RouteRejections.Where(r =>
                factsEvaluation.Witnesses.Any(w => IsSameAggregateOpeningRoute(w, r))).ToArray();
            if (compatible.Length == 0)
            {
                return pending.Length > 0
                    ? SearchQueryEvaluation.Unknown("TransformationAggregate.SharedOpeningRouteOutputUnknown") with { RouteRejections = pending }
                    : SearchQueryEvaluation.NoMatch("TransformationAggregate.NoSharedOpeningRoute");
            }
            factsEvaluation=SearchQueryEvaluation.Match(factsEvaluation.Evidence,
                compatible.Select(w=>w.OpeningRouteId).Distinct(StringComparer.Ordinal).ToArray(),compatible);
            canonicalEvaluation = SearchQueryEvaluation.Match(canonicalEvaluation.Evidence.Where(e =>
                e.Code != "TransformationAggregateMatched" || compatible.Any(w => IsSameAggregateOpeningRoute(w, e))).ToArray());
        }

        SearchMatchEvidence[] evidence = factsEvaluation.Evidence
            .Concat(canonicalEvaluation.Evidence)
            .Distinct()
            .ToArray();
        string[] conditionIds = canonicalEvaluation.Evidence
            .Select(item => item.ConditionId ?? item.Code)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        EvidenceCode[] evidenceCodes = canonicalEvaluation.Evidence
            .Select(item => item.EvidenceCode)
            .Where(code => !string.IsNullOrWhiteSpace(code.Value))
            .Distinct()
            .ToArray();
        SearchMatchWitness[] witnesses = factsEvaluation.Witnesses
            .Select(witness => witness with
            {
                MatchedConditions = witness.MatchedConditions
                    .Concat(conditionIds)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                EvidenceCodes = witness.EvidenceCodes
                    .Concat(evidenceCodes)
                    .Distinct()
                    .ToArray()
            })
            .ToArray();

        return SearchQueryEvaluation.Match(evidence, factsEvaluation.MatchedRouteIds, witnesses) with { RouteRejections = pending };
    }

    // T observes the ordered pickups. Any facts-side player-choice branch
    // within that same order shares its authored transformation opportunities.
    private static bool IsSameAggregateOpeningRoute(SearchMatchWitness witness, SearchRouteRejection rejection) =>
        witness.OpeningRouteId.Length > 0 && witness.AcquisitionOrder.SequenceEqual(rejection.AcquisitionOrder);

    private static bool IsSameAggregateOpeningRoute(SearchMatchWitness witness, SearchMatchEvidence evidence) =>
        evidence.AcquisitionOrder is { Count: > 0 } order &&
        witness.OpeningRouteId.Length > 0 && witness.AcquisitionOrder.SequenceEqual(order);
}
