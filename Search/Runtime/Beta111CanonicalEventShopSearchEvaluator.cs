using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

/// <summary>
/// Production-Exact proof for conditional event results and pristine merchant stock.
/// These projections do not determine route or event occurrence.
/// </summary>
internal static class Beta111CanonicalEventShopSearchEvaluator
{
    public static SearchQueryEvaluation Evaluate(
        SearchModel plan,
        ulong rootHash,
        RuntimeContextAuthoritySnapshot authority,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(authority);

        var evidence = new List<SearchMatchEvidence>();

        SearchQueryEvaluation aggregate = TransformationAggregateValidator.Evaluate(plan, rootHash, authority, inspectRewardMenu: true);
        if (aggregate.Disposition == SearchDisposition.NoMatch) return aggregate;
        evidence.AddRange(aggregate.Evidence);

        SearchQueryEvaluation eventResult = EvaluateEventResult(plan, rootHash, authority, cancellationToken);
        if (eventResult.Disposition == SearchDisposition.NoMatch)
            return eventResult;
        evidence.AddRange(eventResult.Evidence);

        SearchQueryEvaluation merchant = plan.Evaluation.RequiresMerchantColorlessDomain &&
            !CustomWorldRules.PreservesColorlessShelf(plan.CompiledSearch.Context, authority)
            ? SearchQueryEvaluation.Unknown("CustomRun.MerchantCharacterPoolOverlapUnresolved")
            : MerchantShopColorlessQueryEvaluator.Evaluate(plan.Evaluation, rootHash, authority);
        if (merchant.Disposition == SearchDisposition.NoMatch)
            return merchant;
        evidence.AddRange(merchant.Evidence);

        SearchQueryEvaluation crystal = CrystalSphereSearchEvaluator.Evaluate(plan, rootHash, authority, cancellationToken);
        if (crystal.Disposition == SearchDisposition.NoMatch) return crystal;
        evidence.AddRange(crystal.Evidence);
        SearchQueryEvaluation combined = ProductionExactSearchEvaluator.CombineIndependentEvaluations(aggregate, eventResult, merchant, crystal);
        return combined.Disposition == SearchDisposition.Match
            ? SearchQueryEvaluation.Match(evidence.Distinct().ToArray()) with { RouteRejections = aggregate.RouteRejections }
            : combined;
    }

    private static SearchQueryEvaluation EvaluateEventResult(
        SearchModel plan,
        ulong rootHash,
        RuntimeContextAuthoritySnapshot authority,
        CancellationToken cancellationToken)
    {
        if (!plan.Evaluation.RequiresEventResultDomain)
            return SearchQueryEvaluation.Match();

        Beta111EventResultAuthority eventAuthority = Beta111EventResultAuthority.From(authority);
        Beta111EventResultProjection? projection = null;

        var evidence = new List<SearchMatchEvidence>();
        SearchQueryEvaluation? unresolved = null;
        foreach ((EventResultSearchCondition condition, int index) in
                 plan.Evaluation.EventResultConditions.Select((condition, index) => (condition, index)))
        {
            if (condition.Kind == EventResultConditionKind.CrystalSphereRewards) continue;
            if (CustomWorldRules.ClearsDeck(plan.CompiledSearch.Context.AppliedCustomRun) &&
                EventResultTransformSemantics.IsTransform(condition.Kind))
                return SearchQueryEvaluation.NoMatch("CustomRun.EventInitialBasicsRemoved");
            if (EventResultTransformSemantics.IsTransform(condition.Kind) && condition.IsValid &&
                EventResultTransformSemantics.IsIncompleteCapture(condition.MorphicGroveScenario, EventResultTransformSemantics.DrawCount(condition.Kind)))
            {
                if (EventResultTransformSemantics.RejectsTrialCase(rootHash, condition.Kind, authority.PlayerSlotIndex))
                    return SearchQueryEvaluation.NoMatch("EventResult.TrialCaseNotNondescript");
                unresolved ??= SearchQueryEvaluation.Unknown(condition.MorphicGroveScenario!.Premises.InitialBasicCaptureIssue!);
                continue;
            }
            if (EventOpportunitySemantics.IsEventLocalOpportunity(condition.Kind))
            {
                if (!condition.IsValid || !EventOpportunitySemantics.SupportsProfile(condition.Kind,
                    authority.ProfileId, eventAuthority.RngSemantics))
                {
                    unresolved ??= SearchQueryEvaluation.Unsupported(condition.IsValid
                        ? EventOpportunitySemantics.ProfileUnavailable(condition.Kind)
                        : "EventResult.InvalidOpportunityCondition");
                    continue;
                }
                if (!EventOpportunitySemantics.Matches(rootHash, authority.PlayerSlotIndex,
                    eventAuthority.RngSemantics, condition))
                    return SearchQueryEvaluation.NoMatch("EventResult.OpportunityRejected:" + condition.Kind);

                string opportunitySource = "event-result:" + condition.Kind;
                if (condition.Kind == EventResultConditionKind.EventRelicRarityRoll)
                    opportunitySource += $":rolled-rarity:{condition.RelicRarityBranch}:{condition.RelicRaritySelection}:{condition.RelicRarity}";
                evidence.Add(new SearchMatchEvidence("EventResultConditionMatched", condition.TargetKey, opportunitySource,
                    EvidenceCode: new(EventOpportunitySemantics.EvidenceCode), ProfileId: authority.ProfileId,
                    StreamDomain: "EventLocal", Authority: SourceAuthority.OfficialRuntimeExact,
                    AuthorityFingerprint: eventAuthority.AuthorityFingerprint, ConditionId: "event-result-" + index));
                continue;
            }

            if (condition.Kind > EventResultConditionKind.MorphicGroveGroupInitialBasicsContains)
            {
                if (!condition.IsValid || !eventAuthority.IsBeta111)
                {
                    unresolved ??= SearchQueryEvaluation.Unsupported(!condition.IsValid
                        ? "EventResult.InvalidWhitelistCondition" : "EventResult.Beta111Required");
                    continue;
                }
                bool match;
                if (EventResultTransformSemantics.IsTransform(condition.Kind))
                {
                    MorphicGrovePredictor.ValidateAuthority(plan.Detection, authority, condition.MorphicGroveScenario!);
                    var result = EventResultTransformSemantics.Evaluate(rootHash, condition);
                    if (result == MorphicGrovePredicateResult.Unknown)
                    {
                        unresolved ??= SearchQueryEvaluation.Unknown("EventResult.InitialBasicPoolUnknown");
                        continue;
                    }
                    match = result == MorphicGrovePredicateResult.Match;
                }
                else match = condition.Kind switch {
                    EventResultConditionKind.TrialCase => Beta111TrialTinkerProjector.TrialCase(rootHash, authority.PlayerSlotIndex) == (int)condition.TrialCase!,
                    EventResultConditionKind.TinkerTimeTypeAndRider => Beta111TrialTinkerProjector.TinkerContains(rootHash, authority.PlayerSlotIndex,
                        (int)condition.TinkerCardType!, (int?)condition.TinkerRider, eventAuthority.RngSemantics),
                    _ => throw new InvalidOperationException("EventResult.UnrecognizedWhitelistKind") };
                if (!match) return SearchQueryEvaluation.NoMatch("EventResult.WhitelistRejected:" + condition.Kind);
                evidence.Add(new SearchMatchEvidence("EventResultConditionMatched", condition.TargetKey,
                    "event-result:" + condition.Kind + ":case=" + condition.TrialCase + ":type=" + condition.TinkerCardType + ":rider=" + condition.TinkerRider,
                    ProfileId: authority.ProfileId, StreamDomain: "EventLocal", Authority: SourceAuthority.OfficialRuntimeExact,
                    AuthorityFingerprint: condition.MorphicGroveScenario?.Fingerprint ?? eventAuthority.AuthorityFingerprint,
                    ConditionId: "event-result-" + index));
                continue;
            }
            if (condition.Kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains)
            {
                if (!condition.IsValid)
                {
                    unresolved ??= SearchQueryEvaluation.Unsupported("MorphicGrove.InvalidInitialBasicsScenario");
                    continue;
                }
                var root = TrustedRootHashInput.RootOnly(rootHash);
                if (!SeedPredictionRequest.TryCreateFromRootHash(root, authority.Character, plan.Ascension,
                    authority.PlayersCount, authority.PlayerSlotIndex, authority, plan.Evaluation.AncientOptionConditions, SeedPredictionDomainSelection.None,
                    SeedPredictionInputLimits.DefaultRelicSequencePreviewCount, plan.IncludeDiagnostics,
                    out var request, out var error))
                {
                    unresolved ??= SearchQueryEvaluation.Unknown("MorphicGrove.RequestRejected:" + error);
                    continue;
                }
                var prediction = RuntimeProfileRegistry.PredictMorphicGrove(plan.Detection, request!,
                    condition.MorphicGroveScenario!, MorphicGroveCommitment.InitialBasics);
                if (prediction.Projection is null)
                {
                    unresolved ??= prediction.Precision == PredictionPrecision.Unsupported
                        ? SearchQueryEvaluation.Unsupported(prediction.Evidence) : SearchQueryEvaluation.Unknown(prediction.Evidence);
                    continue;
                }
                var result = condition.MorphicGroveSecondCard is { } second
                    ? Beta111MorphicGroveProjector.ContainsPair(prediction.Projection, condition.TargetKey, second, finalDeckCard: false)
                    : Beta111MorphicGroveProjector.Contains(prediction.Projection, condition.TargetKey, finalDeckCard: false);
                if (result == MorphicGrovePredicateResult.Unknown)
                {
                    unresolved ??= SearchQueryEvaluation.Unknown(prediction.Evidence);
                    continue;
                }
                if (result == MorphicGrovePredicateResult.NoMatch) return SearchQueryEvaluation.NoMatch("MorphicGrove.ContainsRejected");
                evidence.Add(new SearchMatchEvidence("EventResultConditionMatched", condition.TargetKey,
                    "event-result:morphic-grove:group:initial-basics:raw-contains" +
                    (condition.MorphicGroveSecondCard is { } paired ? ":pair:" + paired.Serialized : ""),
                    EvidenceCode: new EvidenceCode(prediction.Evidence), ProfileId: authority.ProfileId,
                    StreamDomain: "EventLocal", Authority: SourceAuthority.OfficialRuntimeExact,
                    AuthorityFingerprint: MorphicGroveQuerySemantics.Fingerprint(condition.MorphicGroveScenario),
                    ConditionId: "event-result-" + index));
                continue;
            }
            projection ??= ProjectRequestedEvents(rootHash, authority.PlayerSlotIndex, eventAuthority, plan.Evaluation.EventResultConditions);
            bool matched;
            ModelKey? relatedKey = condition.TargetKey;
            PredictionPrecision precision;
            string source;
            switch (condition.Kind)
            {
                case EventResultConditionKind.TrashHeapGrabCard:
                    precision = projection.TrashGrabPrecision;
                    matched = projection.TrashHeapGrabCard == condition.TargetKey;
                    source = "event-result:trash-heap:grab";
                    break;
                case EventResultConditionKind.TrashHeapDiveRelic:
                    precision = projection.TrashDivePrecision;
                    matched = projection.TrashHeapDiveRelic == condition.TargetKey;
                    source = "event-result:trash-heap:dive";
                    break;
                case EventResultConditionKind.ColorfulPhilosophersOfferedColor:
                    precision = projection.ColorfulPrecision;
                    matched = projection.ColorfulOfferedColors.Contains(condition.TargetKey);
                    source = "event-result:colorful-philosophers:offers";
                    break;
                case EventResultConditionKind.FakeMerchantOfferedFakeRelic:
                    precision = projection.FakeMerchantPrecision;
                    matched = projection.FakeMerchantInventory.Contains(condition.TargetKey);
                    source = "event-result:fake-merchant:inventory";
                    break;
                default:
                    unresolved ??= SearchQueryEvaluation.Unsupported("EventResultConditionKindUnsupported");
                    continue;
            }

            if (precision != PredictionPrecision.Exact)
            {
                unresolved ??= precision == PredictionPrecision.Unsupported
                    ? SearchQueryEvaluation.Unsupported(eventAuthority.IsBeta111
                        ? Beta111EventResultProjector.StaticCatalogIncomplete : projection.EvidenceCode)
                    : SearchQueryEvaluation.Unknown($"EventResultObservableNotExact:{condition.Kind}");
                continue;
            }
            if (!matched)
                return SearchQueryEvaluation.NoMatch($"EventResultConditionRejected:{condition.Kind}:{index}");

            evidence.Add(new SearchMatchEvidence(
                "EventResultConditionMatched",
                relatedKey,
                source,
                EvidenceCode: new EvidenceCode(projection.EvidenceCode),
                ProfileId: authority.ProfileId,
                StreamDomain: "EventLocal",
                Authority: SourceAuthority.OfficialRuntimeExact,
                AuthorityFingerprint: eventAuthority.AuthorityFingerprint,
                ConditionId: "event-result-" + index));
        }

        return unresolved ?? SearchQueryEvaluation.Match(evidence);
    }

    private static Beta111EventResultProjection ProjectRequestedEvents(ulong rootHash, int slot,
        Beta111EventResultAuthority authority, IReadOnlyList<EventResultSearchCondition> conditions)
    {
        EventResultCatalogParts parts = EventResultCatalogParts.None;
        bool colors = false;
        foreach (var condition in conditions)
            switch (condition.Kind)
            {
                case EventResultConditionKind.TrashHeapGrabCard: parts |= EventResultCatalogParts.TrashGrab; break;
                case EventResultConditionKind.TrashHeapDiveRelic: parts |= EventResultCatalogParts.TrashDive; break;
                case EventResultConditionKind.FakeMerchantOfferedFakeRelic: parts |= EventResultCatalogParts.FakeMerchant; break;
                case EventResultConditionKind.ColorfulPhilosophersOfferedColor: colors = true; break;
            }
        return Beta111EventResultProjector.Project(rootHash, slot, authority, parts, colors);
    }
}
