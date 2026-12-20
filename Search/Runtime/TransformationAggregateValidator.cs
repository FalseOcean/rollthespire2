using System.Runtime.CompilerServices;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

/// <summary>Validates every predicate on each independently replayed opening witness.</summary>
internal static class TransformationAggregateValidator
{
    internal readonly record struct Output(ModelKey? Card, bool? Rare, string Source = "");

    private sealed record RelicPoolCapture(TransformationRelicProjector? Projector);
    private static readonly ConditionalWeakTable<RuntimeContextAuthoritySnapshot, RelicPoolCapture> RelicPoolCaptures = new();
    private readonly record struct AncientProjectionStatus(string? FailureCode = null, bool OutputCountUnknown = false);
    internal static Func<ulong, List<Output>?>? PrepareIndependentEventCheck(SearchModel request)
    {
        if (request.Evaluation.TransformationAggregate is not { UsesAncient: true, UsesEvents: true } condition ||
            request.Authority.ProfileId != RuntimeProfileId.Beta111 || request.Authority.PlayersCount != 1)
            return null;
        var requirements = condition.ResultRequirements.Where(requirement =>
            requirement.Sources.All(source => source.StartsWith("E.", StringComparison.Ordinal))).ToArray();
        if (requirements.Length == 0) return null;

        // Event transforms use event-local streams and captured card inputs. Their
        // scoped requirements apply to every opening and Ancient witness.
        return root =>
        {
            var events = ProjectEvents(request, condition, root, request.Authority);
            if (events is null) return null;
            foreach (var requirement in requirements)
                if (EvaluateRequirement(requirement, events, null) == SearchDisposition.NoMatch) return null;
            return events;
        };
    }

    private static List<Output>? ProjectEvents(SearchModel request, TransformationAggregateCondition condition,
        ulong root, RuntimeContextAuthoritySnapshot authority)
    {
        var events = new List<Output>();
        if (condition.EventScenario is { } scenario)
        {
            MorphicGrovePredictor.ValidateAuthority(request.Detection, authority, scenario);
            foreach (var (kind, selected) in EventResultTransformSemantics.Sources)
            {
                if (!selected(condition)) continue;
                // The combined source capture carries two targets. A one-draw
                // event consumes only the first captured target.
                var entry = EventResultTransformSemantics.Entry(kind);
                string source = "E." + entry;
                int count = EventResultTransformSemantics.DrawCount(kind);
                var projection = ProjectEvent(root, kind, scenario);
                if (projection is { Count: 0 }) return null;
                if (projection is null) AddUnknownOutputs(events, count, source);
                else events.AddRange(projection.Select(card => new Output(card?.CardKey, card is null ? null : card.Rarity == "Rare", source)));
            }
        }
        return events;
    }

    internal static SearchQueryEvaluation Evaluate(SearchModel request, ulong root, RuntimeContextAuthoritySnapshot authority,
        List<Output>? knownEvents = null, IReadOnlyList<SearchMatchWitness>? rewardOpenings = null, bool inspectRewardMenu = false,
        IReadOnlyList<NeowChoiceResult>? openingChoices = null)
    {
        if (request.Evaluation.TransformationAggregate is not { } condition) return SearchQueryEvaluation.Match();
        if (CustomWorldRules.ClearsDeck(request.CompiledSearch.Context.AppliedCustomRun))
        {
            if (condition.UsesEvents) return SearchQueryEvaluation.NoMatch("CustomRun.EventInitialBasicsRemoved");
            if (condition.AncientSource == TransformationAncientSource.PandorasBox)
                return SearchQueryEvaluation.NoMatch("CustomRun.DarvPandoraUnavailable");
        }
        if (authority.ProfileId != RuntimeProfileId.Beta111 || authority.PlayersCount != 1 && !condition.IsAncientOnly)
            return SearchQueryEvaluation.Unsupported("TransformationAggregate.SinglePlayerBeta111Required");

        var events = knownEvents ?? ProjectEvents(request, condition, root, authority);
        if (events is null) return SearchQueryEvaluation.NoMatch("TransformationAggregate.TrialCaseNotNondescript");

        var profile = RuntimeProfileRegistry.Select(request.Detection);
        // Per-root reprojection replaces relic bag authority only. The request's
        // captured card inputs are immutable and can be reused across candidates.
        var relicPoolOwner = request.Authority.EffectAuthority is not null ? request.Authority : authority;
        string? openingSource = condition.UsesNeow
            ? condition.SourceCounts().Keys.Single(source => source.StartsWith("N.", StringComparison.Ordinal))
            : null;
        int openingCount = openingSource is null ? 0 : condition.Opening switch
        {
            TransformationOpening.NewLeaf => 1,
            TransformationOpening.BonesLeafyNewLeaf => 3,
            _ => 2
        };
        ModelKey? boundOpening = request.Evaluation.NeowRoute?.RouteRelicKey;
        ModelKey? opening = condition.UsesNeow ? condition.RequiredOpeningKey : condition.UsesAncient ? boundOpening : null;
        bool usesRewardOpening = TransformationAggregateCondition.UsesRewardOpening(request);
        var observed = openingChoices?.FirstOrDefault(c => c.RelicKey == opening && c.IdentityPrecision == PredictionPrecision.Exact);

        SearchQueryEvaluation Witness(OpeningTransformationContinuation? continuation, string route,
            IReadOnlyList<ModelKey>? pickup, string? pendingOpening = null, IReadOnlyList<ModelKey>? selectedPickups = null,
            int? possibleAncientCount = null)
        {
            var outputs = new List<Output>();
            int ancientCount = possibleAncientCount ?? condition.AncientOpportunityCount;
            if (selectedPickups is not null)
            {
                var choice = observed;
                if (usesRewardOpening)
                {
                    var key = selectedPickups.Count == 2 ? BaseGameModelKeys.Relics.NeowsBones : selectedPickups[0];
                    choice = openingChoices?.FirstOrDefault(c => c.RelicKey == key && c.IdentityPrecision == PredictionPrecision.Exact);
                }
                var routeFacts = FindRoute(choice, selectedPickups);
                int transformOffset = 0;
                foreach (var relic in selectedPickups)
                {
                    int count = SearchOpeningTransformations.DrawCount(relic);
                    if (count == 0) continue;
                    bool niche = authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 &&
                        relic == BaseGameModelKeys.Relics.NewLeaf;
                    // The unpinned companion consumes its real draws. Only the
                    // selected Poultice's two outputs enter this aggregate.
                    if (openingSource is not null && (!condition.AnyBonesCompanion || relic == BaseGameModelKeys.Relics.LeafyPoultice))
                    {
                        bool observe = condition.ResultRequirements.Count == 0 ||
                            condition.ResultRequirements.Any(requirement => requirement.Sources.Contains(openingSource));
                        if (observe && ReadObserved(openingSource, relic, count, choice, routeFacts, relicPoolOwner.EffectAuthority) is { } actual)
                            outputs.AddRange(actual);
                        else if (!observe || SearchOpeningTransformations.CapturePools(relicPoolOwner.EffectAuthority, relic) is not { } pools)
                            AddUnknownOutputs(outputs, count, openingSource);
                        else
                        {
                            var rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(niche ? root :
                                unchecked(root + (ulong)authority.PlayerSlotIndex), niche ? "niche" : "transformations"));
                            if (!niche) rng.Advance(transformOffset);
                            foreach (var pool in pools)
                            {
                                var card = pool[rng.NextInt(pool.Length)];
                                outputs.Add(new(card.CardKey, card.Rarity == EffectCardRarity.Rare, openingSource));
                            }
                        }
                    }
                    if (!niche) transformOffset += count;
                }
                // A reward witness chooses the full opening. A pinned query
                // instead counts only authored pickups (including the
                // single-relic Bones premise). Never add an unseen partner.
                var inherited = routeFacts?.TransformationContinuation ?? choice?.TransformationContinuation;
                continuation = usesRewardOpening && inherited?.StreamOffset is not null ? inherited : new(transformOffset, null, null);
                if (usesRewardOpening)
                    ancientCount = PandoraRewardOpening.DrawCount(condition, continuation.StreamOffset!.Value,
                        selectedPickups.Contains(BaseGameModelKeys.Relics.LargeCapsule));
            }
            else if (openingSource is not null)
            {
                AddUnknownOutputs(outputs, openingCount, openingSource);
            }
            outputs.AddRange(events);

            AncientProjectionStatus ancient = default;
            string? unboundedSource = null;
            if (condition.UsesAncient)
            {
                string source = condition.AncientSource == TransformationAncientSource.Astrolabe ? "A.ASTROLABE" : "A.PANDORAS_BOX";
                if (CustomWorldRules.ClearsDeck(request.CompiledSearch.Context.AppliedCustomRun) &&
                    condition.AncientSource == TransformationAncientSource.Astrolabe)
                {
                    // Darv can still offer Astrolabe. Its search projection assumes
                    // three removable character Basics at pickup, which the edited
                    // starting deck cannot supply without later card acquisitions.
                    AddUnknownOutputs(outputs, condition.AncientOpportunityCount, source);
                    pendingOpening ??= "CustomRun.AstrolabeBasicTargetsUnobserved";
                }
                else ancient = AddAncientOutputs(outputs, profile, root, relicPoolOwner,
                    condition, continuation, source, ancientCount);
                if (ancient.OutputCountUnknown) unboundedSource = source;
            }

            SearchDisposition disposition = EvaluateOutputs(condition, outputs, unboundedSource);
            if (disposition == SearchDisposition.NoMatch)
                return SearchQueryEvaluation.NoMatch("TransformationAggregate.PredicateRejected");
            if (pendingOpening is not null || disposition == SearchDisposition.Unknown)
                return SearchQueryEvaluation.Unknown(pendingOpening ?? ancient.FailureCode ??
                    condition.EventScenario?.Premises.InitialBasicCaptureIssue ?? "TransformationAggregate.OutputUnknown");
            return Result(outputs, route, pickup);
        }

        if (usesRewardOpening)
        {
            SearchQueryEvaluation UnresolvedOrder()
            {
                // Before the opening is observed, only a contradiction at every
                // possible combination of stream position and material count can reject.
                var windows = inspectRewardMenu ? KnownRewardWindows(request, root, authority, profile, condition, openingChoices) : null;
                foreach (var (offset, count) in windows ?? PandoraRewardOpening.PossibleWindows(request))
                    if (Witness(new(offset, null, null), "", null, possibleAncientCount: count).Disposition != SearchDisposition.NoMatch)
                        return SearchQueryEvaluation.Unknown("TransformationAggregate.SharedOpeningRouteOutputUnknown");
                return SearchQueryEvaluation.NoMatch("TransformationAggregate.AllRoutesRejected");
            }

            if (rewardOpenings is not { Count: > 0 }) return UnresolvedOrder();
            var matching = new List<SearchMatchEvidence>();
            var pending = new List<SearchRouteRejection>();
            foreach (var witness in rewardOpenings)
            {
                var order = witness.AcquisitionOrder;
                // Without a Bones continuation the identity-only fallback
                // carries the parent relic, not the two real pickups.
                var verdict = order.Count == 0 || order.Contains(BaseGameModelKeys.Relics.NeowsBones)
                    ? UnresolvedOrder()
                    : Witness(null, witness.OpeningRouteId, order, selectedPickups: order);
                if (verdict.Disposition == SearchDisposition.Match) matching.AddRange(verdict.Evidence);
                if (verdict.Disposition == SearchDisposition.Unknown)
                    pending.Add(new(witness.OpeningRouteId, order, verdict.Disposition, verdict.FailureCode));
            }
            if (matching.Count > 0) return SearchQueryEvaluation.Match(matching) with { RouteRejections = pending };
            if (pending.Count > 0) return SearchQueryEvaluation.Unknown(pending[0].Reason) with { RouteRejections = pending };
            return SearchQueryEvaluation.NoMatch("TransformationAggregate.AllRoutesRejected");
        }
        if (opening is not { } selectedOpening)
            return Witness(new(0, null, null), "events", null);

        string? pendingOffer = null;
        if (authority.EffectAuthority is null)
            return Witness(null, selectedOpening.Serialized, null, "TransformationAggregate.NeowAuthorityUnavailable");
        if (observed is null && !authority.HasExactModernNeowIdentityInputs)
            pendingOffer = "TransformationAggregate.NeowAuthorityUnavailable";
        else if (observed is null)
        {
            var identity = ModernNeowIdentityPredictor.PredictModernCore(root, authority, profile, true);
            if (identity.UnknownEligibilityAffectedPool)
                pendingOffer = "TransformationAggregate.NeowEligibilityUnknown";
            else if (!identity.RelicKeys.Contains(selectedOpening))
                return SearchQueryEvaluation.NoMatch("TransformationAggregate.OpeningNotOffered");
        }
        // Under a direct pickup premise the transform count can contradict
        // the request even when the offer menu remains unknown.
        if (pendingOffer is not null && selectedOpening == BaseGameModelKeys.Relics.NeowsBones)
            return Witness(null, selectedOpening.Serialized, null, pendingOffer);
        if (selectedOpening != BaseGameModelKeys.Relics.NeowsBones)
        {
            bool committed = boundOpening == selectedOpening && (condition.UsesAncient ||
                request.Evaluation.RequiresNormalCombatRewardDomain ||
                TransformationAggregateCondition.HasBoundDirectRelicContinuation(request.CompiledSearch.NormalizedQuery));
            return Witness(null, selectedOpening.Serialized, committed ? [selectedOpening] : null,
                pendingOffer, [selectedOpening]);
        }
        if ((observed?.BonesOutcome?.OfferedRelics ?? BonesPair(root, authority, profile)) is not { Count: 2 } offered)
            return Witness(null, selectedOpening.Serialized, null, "TransformationAggregate.BonesOutcomeUnknown");
        if (condition.IsBones && (!offered.Contains(BaseGameModelKeys.Relics.LeafyPoultice) || !condition.AnyBonesCompanion && !offered.Contains(condition.BonesCompanion)) ||
            request.Evaluation.RequiredBonesCombination.Any(key => !offered.Contains(key)))
            return SearchQueryEvaluation.NoMatch("TransformationAggregate.BonesPairNotOffered");

        var matched = new List<SearchMatchEvidence>();
        var unresolved = new List<SearchRouteRejection>();
        var demandedOrder = request.Evaluation.RequiredBonesAcquisitionOrder;
        for (int i = 0; i < 2; i++)
        {
            ModelKey[] order = [offered[i], offered[1 - i]];
            if (request.PartyOpeningChoices is [{ BonesOutcome.OriginalRoutes: [var concrete] }] &&
                !concrete.AcquisitionOrder.SequenceEqual(order)) continue;
            if (demandedOrder.Count > 0 && !demandedOrder.SequenceEqual(order)) continue;
            if (condition.IsBones && condition.PickupOrder != TransformationPickupOrder.Any && order[0] !=
                (condition.LeafyFirst ? BaseGameModelKeys.Relics.LeafyPoultice : condition.BonesCompanion)) continue;
            string route = $"bones.order.{i}";
            var verdict = Witness(null, route, order, selectedPickups: order.Where(relic =>
                condition.IsBones || request.Evaluation.RequiredBonesCombination.Contains(relic) || demandedOrder.Contains(relic)).ToArray());
            if (verdict.Disposition == SearchDisposition.Match) matched.AddRange(verdict.Evidence);
            if (verdict.Disposition == SearchDisposition.Unknown)
                unresolved.Add(new(route, order, verdict.Disposition, verdict.FailureCode));
        }
        if (matched.Count > 0) return SearchQueryEvaluation.Match(matched) with { RouteRejections = unresolved };
        if (unresolved.Count > 0) return SearchQueryEvaluation.Unknown(unresolved[0].Reason) with { RouteRejections = unresolved };
        return SearchQueryEvaluation.NoMatch("TransformationAggregate.AllRoutesRejected");
    }

    // An optional card pick can create several branches for one order. Never
    // borrow an output from a sibling branch or from a different acquisition.
    private static BonesAcquisitionRouteResult? FindRoute(NeowChoiceResult? choice, IReadOnlyList<ModelKey> pickups)
    {
        if (choice?.BonesOutcome is not { } bones || pickups.Count != 2) return null;
        BonesAcquisitionRouteResult? found = null;
        foreach (var route in bones.OriginalRoutes)
        {
            if (!route.AcquisitionOrder.SequenceEqual(pickups)) continue;
            if (found is not null) return null;
            found = route;
        }
        return found;
    }

    private static Output[]? ReadObserved(string source, ModelKey relic, int count,
        NeowChoiceResult? choice, BonesAcquisitionRouteResult? route, NeowEffectAuthoritySnapshot? effects)
    {
        var groups = choice?.RelicKey == relic ? choice.EffectGroups :
            route?.RelicScopedResults.FirstOrDefault(r => r.SourceRelicKey == relic)?.EffectGroups;
        if (groups is null) return null;
        var outputs = new Output[count];
        int index = 0;
        foreach (var group in groups)
        foreach (var card in group.OrderedItems)
        {
            if (card.Kind != PredictedEffectKind.TransformCard) continue;
            if (index == count || card.Precision != PredictionPrecision.Exact || card.TargetKey is not { } key ||
                card.IsPlayerChoiceEffect) return null;
            var model = effects?.HasExactTransformPool == true ? effects.TransformPool?.FirstOrDefault(c => c.CardKey == key) : null;
            outputs[index++] = new(key, model is null ? null : model.Rarity == EffectCardRarity.Rare, source);
        }
        return index == count ? outputs : null;
    }

    private static ModelKey[]? BonesPair(ulong root, RuntimeContextAuthoritySnapshot authority, IRuntimeProfile profile)
    {
        if (authority.EffectAuthority is not { HasExactBonesOffer: true, BonesEligibleRelics: { } eligible }) return null;
        var semantics = authority.VersionResolution.SemanticProfileId;
        var stream = semantics == RngSemanticProfileId.Modern113 ? "non_combat_generation" : "rewards";
        return NeowEffectProjectionEngine.RollBonesOffer(eligible, new Xoshiro256StarStar(
            profile.DeriveNamedStreamSeed(unchecked(root + (ulong)authority.PlayerSlotIndex), stream)), semantics);
    }

    // A missing reward continuation cannot establish a hit. It need not hide
    // a contradiction either: the Modern113 menu, Bones pair and transform
    // cursor use this seat's own streams, independent of earlier players.
    private static IEnumerable<(int Offset, int Count)>? KnownRewardWindows(SearchModel request, ulong root,
        RuntimeContextAuthoritySnapshot authority, IRuntimeProfile profile, TransformationAggregateCondition condition,
        IReadOnlyList<NeowChoiceResult>? choices)
    {
        if (request.CompiledSearch.Context.AppliedCustomRun?.ReplacesNeow == true ||
            !authority.IsBeta111NeowIdentityAuthorityExact || !authority.VersionResolution.IsAuditedCompatible ||
            authority.CapturedNeowOffers is not null || authority.UsesStandardOpeningAssumption ||
            authority.UsesBestEffortModel) return null;
        IReadOnlyList<ModelKey> options;
        if (choices is { Count: > 0 } && choices.All(c => c.IdentityPrecision == PredictionPrecision.Exact) &&
            (choices.Count == 3 || request.PartyOpeningChoices is [_]))
            options = choices.Select(c => c.RelicKey).ToArray();
        else
        {
            var menu = ModernNeowIdentityPredictor.PredictModernCore(root, authority, profile, true);
            if (menu.UnknownEligibilityAffectedPool || menu.RelicKeys.Count != 3) return null;
            options = menu.RelicKeys;
        }
        var windows = new HashSet<(int, int)>();
        foreach (var option in options)
        {
            if (request.PartyOpeningChoices is [var choice] && choice.IdentityPrecision == PredictionPrecision.Exact &&
                choice.RelicKey != option) continue;
            var pickups = option == BaseGameModelKeys.Relics.NeowsBones
                ? choices?.FirstOrDefault(c => c.RelicKey == option && c.IdentityPrecision == PredictionPrecision.Exact)
                    ?.BonesOutcome?.OfferedRelics ?? BonesPair(root, authority, profile) : [option];
            if (pickups is null) return null;
            bool capsule = pickups.Contains(BaseGameModelKeys.Relics.LargeCapsule);
            if (capsule && request.CompiledSearch.ResolvedRouteSemantics.CombatReward.Kind !=
                ResolvedCombatRewardRouteKind.AnyRealOpeningRoute) continue;
            int offset = pickups.Sum(SearchOpeningTransformations.DrawCount);
            windows.Add((offset, PandoraRewardOpening.DrawCount(condition, offset, capsule)));
        }
        return windows.Count > 0 ? windows : null;
    }

    internal static IReadOnlyList<MorphicGroveCard?>? ProjectEvent(ulong root, EventResultConditionKind kind,
        MorphicGroveScenario scenario)
    {
        if (kind is EventResultConditionKind.TrialNondescriptInitialBasicsContains or EventResultConditionKind.MorphicGroveGroupInitialBasicsContains)
        {
            var first = scenario.Targets.FirstOrDefault(t => t.InstanceId == MorphicGroveCommitment.InitialBasics.FirstInstanceId);
            var second = scenario.Targets.FirstOrDefault(t => t.InstanceId == MorphicGroveCommitment.InitialBasics.SecondInstanceId);
            return Beta111EventTransformProjector.ProjectPair(root, scenario.Authority.PlayerSlotIndex,
                EventResultTransformSemantics.Entry(kind),
                scenario.Premises.VanillaLocalDependenciesBound ? first?.OrderedSourceCandidates : null,
                scenario.Premises.VanillaLocalDependenciesBound ? second?.OrderedSourceCandidates : null);
        }
        if (scenario.Targets.Count == 0) return [null];
        if (kind is EventResultConditionKind.AromaOfChaosInitialBasicTransform or EventResultConditionKind.WhisperingHollowInitialBasicTransform)
        {
            var source = kind == EventResultConditionKind.AromaOfChaosInitialBasicTransform
                ? SingleBasicTransformEvent.AromaOfChaos : SingleBasicTransformEvent.WhisperingHollow;
            return [Beta111SingleBasicTransformProjector.Project(root, scenario.Authority.PlayerSlotIndex,
                source, scenario.Premises, scenario.Targets[0]).RawReplacement];
        }
        return EventResultTransformSemantics.Project(root, EventResultTransformSemantics.ForAggregate(kind, scenario));
    }

    private static AncientProjectionStatus AddAncientOutputs(List<Output> outputs, IRuntimeProfile profile, ulong root,
        RuntimeContextAuthoritySnapshot authority, TransformationAggregateCondition condition,
        OpeningTransformationContinuation? continuation, string source, int count)
    {
        bool upgrade = condition.AncientSource == TransformationAncientSource.Astrolabe;
        if (count > TransformationRelicProjector.ProjectionDrawBudget) return new("TransformationAggregate.AncientDrawBudgetExceeded", true);
        if (count == 0) return default;

        string? pending = authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113
            ? "TransformationAggregate.AncientStreamContinuationUnavailableForVersion" :
            continuation?.StreamOffset is null ? "TransformationAggregate.AncientStreamOffsetUnknown" : null;
        var projector = pending is null && authority.EffectAuthority is not null
            ? RelicPoolCaptures.GetValue(authority, owner => new(TransformationRelicProjector.Capture(
                owner.EffectAuthority, assumeAuthoredBasics: true, multiplayer: owner.PlayersCount > 1))).Projector
            : null;
        if (projector is null)
        {
            AddUnknownOutputs(outputs, count, source);
            return new(pending ?? "TransformationAggregate.AncientTransformPoolUnknown");
        }
        foreach (var card in projector.Project(profile, root, authority.PlayerSlotIndex, authority.VersionResolution.SemanticProfileId,
                     continuation!.StreamOffset!.Value, count, upgrade))
            outputs.Add(new(card.CardKey, card.Rarity == EffectCardRarity.Rare, source));
        return default;
    }

    private static void AddUnknownOutputs(List<Output> outputs, int count, string source)
    {
        for (int i = 0; i < count; i++) outputs.Add(new(null, null, source));
    }

    internal static SearchDisposition EvaluateOutputs(TransformationAggregateCondition condition, IReadOnlyList<Output> outputs) =>
        EvaluateOutputs(condition, outputs, null);

    private static SearchDisposition EvaluateOutputs(TransformationAggregateCondition condition, IReadOnlyList<Output> outputs,
        string? unboundedSource)
    {
        if (condition.ResultRequirements.Count == 0)
        {
            if (!condition.UsesAncient && outputs.Count != condition.OpportunityCount)
                throw new InvalidOperationException("TransformationAggregate.OutputCountMismatch");
            return EvaluatePredicate(condition.Predicate, condition.MinimumRareCount, condition.TargetMultiset, outputs,
                unboundedSource is not null);
        }

        var result = SearchDisposition.Match;
        foreach (var requirement in condition.ResultRequirements)
        {
            var disposition = EvaluateRequirement(requirement, outputs, unboundedSource);
            if (disposition == SearchDisposition.NoMatch) return disposition;
            if (disposition == SearchDisposition.Unknown) result = disposition;
        }
        return result;
    }

    private static SearchDisposition EvaluateRequirement(TransformationResultRequirement requirement,
        IReadOnlyList<Output> outputs, string? unboundedSource) =>
        EvaluatePredicate(requirement.Predicate, requirement.MinimumRareCount, requirement.TargetMultiset,
            outputs.Where(output => requirement.Sources.Contains(output.Source)).ToArray(),
            unboundedSource is not null && requirement.Sources.Contains(unboundedSource));

    private static SearchDisposition EvaluatePredicate(TransformationAggregatePredicate predicate, int minimumRare,
        IReadOnlyList<ModelKey> targets, IReadOnlyList<Output> outputs, bool outputCountUnknown)
    {
        if (predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare)
            return EvaluateRareRemainder(targets, outputs, outputCountUnknown);

        int rare = 0, unknownRarity = 0, unknownIdentity = 0;
        var needed = targets.GroupBy(key => key).ToDictionary(group => group.Key, group => group.Count());
        int missing = targets.Count;
        foreach (var output in outputs)
        {
            if (output.Rare == true) rare++;
            if (output.Rare is null) unknownRarity++;
            if (output.Card is not { } card) unknownIdentity++;
            else if (needed.TryGetValue(card, out int count) && count > 0)
            {
                needed[card] = count - 1;
                missing--;
            }
        }
        if (outputCountUnknown)
            return rare >= minimumRare && missing == 0 ? SearchDisposition.Match : SearchDisposition.Unknown;
        if (rare + unknownRarity < minimumRare || missing > unknownIdentity)
            return SearchDisposition.NoMatch;
        return rare >= minimumRare && missing == 0 ? SearchDisposition.Match : SearchDisposition.Unknown;
    }

    private static SearchDisposition EvaluateRareRemainder(IReadOnlyList<ModelKey> targets, IReadOnlyList<Output> outputs,
        bool outputCountUnknown)
    {
        // Every known non-Rare must occupy a matching target slot. The available
        // copies of an identity can be assigned interchangeably. After the forced
        // known assignments, unknown identities share the leftover slots.
        var targetCounts = targets.GroupBy(key => key).ToDictionary(group => group.Key, group => group.Count());
        var available = new Dictionary<ModelKey, int>();
        var required = new Dictionary<ModelKey, int>();
        var requiredForProof = new Dictionary<ModelKey, int>();
        int unknown = 0, forcedUnknown = 0;
        bool allUnknownCanProveRemainder = true;
        foreach (var output in outputs)
        {
            if (output.Card is not { } card)
            {
                unknown++;
                if (output.Rare == false) forcedUnknown++;
                if (output.Rare != true) allUnknownCanProveRemainder = false;
                continue;
            }
            available[card] = available.GetValueOrDefault(card) + 1;
            if (output.Rare == false) required[card] = required.GetValueOrDefault(card) + 1;
            if (output.Rare != true) requiredForProof[card] = requiredForProof.GetValueOrDefault(card) + 1;
        }

        int missing = targetCounts.Sum(pair => Math.Max(0, pair.Value - available.GetValueOrDefault(pair.Key)));
        if (required.Any(pair => pair.Value > targetCounts.GetValueOrDefault(pair.Key)) ||
            forcedUnknown > targets.Count - required.Values.Sum())
            return SearchDisposition.NoMatch;
        if (outputCountUnknown) return SearchDisposition.Unknown;
        if (missing > unknown) return SearchDisposition.NoMatch;
        return missing == 0 && allUnknownCanProveRemainder &&
            requiredForProof.All(pair => pair.Value <= targetCounts.GetValueOrDefault(pair.Key))
            ? SearchDisposition.Match : SearchDisposition.Unknown;
    }

    private static SearchQueryEvaluation Result(IReadOnlyList<Output> outputs, string route, IReadOnlyList<ModelKey>? pickup) =>
        SearchQueryEvaluation.Match([new SearchMatchEvidence("TransformationAggregateMatched", null,
            "transformation-aggregate:" + route,
            AcquisitionOrder: pickup,
            EvidenceCode: new("TransformationAggregate.ConditionalRawOutputs.v1"),
            ChoicePolicyId: "AuthoredInitialBasicsTransformations.v1",
            OutcomeId: string.Join(',', outputs.Select(output => output.Card?.Serialized ?? "unknown")),
            ProfileId: RuntimeProfileId.Beta111, StreamDomain: "TransformationAggregate",
            ConditionId: "transformation-aggregate")]);
}
