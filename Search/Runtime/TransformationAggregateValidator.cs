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
    private static readonly ConditionalWeakTable<NeowEffectAuthoritySnapshot, RelicPoolCapture> RelicPoolCaptures = new();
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
        List<Output>? knownEvents = null)
    {
        if (request.Evaluation.TransformationAggregate is not { } condition) return SearchQueryEvaluation.Match();
        if (CustomWorldRules.ClearsDeck(request.CompiledSearch.Context.AppliedCustomRun))
        {
            if (condition.UsesEvents) return SearchQueryEvaluation.NoMatch("CustomRun.EventInitialBasicsRemoved");
            if (condition.AncientSource == TransformationAncientSource.PandorasBox)
                return SearchQueryEvaluation.NoMatch("CustomRun.DarvPandoraUnavailable");
        }
        if (authority.ProfileId != RuntimeProfileId.Beta111 || authority.PlayersCount != 1)
            return SearchQueryEvaluation.Unsupported("TransformationAggregate.SinglePlayerBeta111Required");

        var events = knownEvents ?? ProjectEvents(request, condition, root, authority);
        if (events is null) return SearchQueryEvaluation.NoMatch("TransformationAggregate.TrialCaseNotNondescript");

        var profile = RuntimeProfileRegistry.Select(request.Detection);
        // Per-root reprojection replaces relic bag authority only. The request's
        // captured card inputs are immutable and can be reused across candidates.
        var relicPoolAuthority = request.Authority.EffectAuthority ?? authority.EffectAuthority;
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

        SearchQueryEvaluation Witness(OpeningTransformationContinuation? continuation, string route,
            IReadOnlyList<ModelKey>? pickup, string? pendingOpening = null, IReadOnlyList<ModelKey>? selectedPickups = null)
        {
            var outputs = new List<Output>();
            if (selectedPickups is not null)
            {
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
                        var pools = observe ? SearchOpeningTransformations.CapturePools(relicPoolAuthority, relic) : null;
                        if (pools is null) AddUnknownOutputs(outputs, count, openingSource);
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
                continuation = new(transformOffset, null, null);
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
                else ancient = AddAncientOutputs(outputs, profile, root, authority, relicPoolAuthority,
                    condition, continuation, source);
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

        if (opening is not { } selectedOpening)
            return Witness(new(0, null, null), "events", null);

        string? pendingOffer = null;
        if (authority.EffectAuthority is null)
            return Witness(null, selectedOpening.Serialized, null, "TransformationAggregate.NeowAuthorityUnavailable");
        if (!authority.HasExactModernNeowIdentityInputs)
            pendingOffer = "TransformationAggregate.NeowAuthorityUnavailable";
        else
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
        if (authority.EffectAuthority is not { HasExactBonesOffer: true, BonesEligibleRelics: { } eligible } ||
            NeowEffectProjectionEngine.RollBonesOffer(eligible, new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(
                unchecked(root + (ulong)authority.PlayerSlotIndex), authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113
                    ? "non_combat_generation" : "rewards")), authority.VersionResolution.SemanticProfileId) is not { } offered)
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
        RuntimeContextAuthoritySnapshot authority, NeowEffectAuthoritySnapshot? relicPoolAuthority, TransformationAggregateCondition condition,
        OpeningTransformationContinuation? continuation, string source)
    {
        bool upgrade = condition.AncientSource == TransformationAncientSource.Astrolabe;
        int count = condition.AncientOpportunityCount;
        if (count > TransformationRelicProjector.ProjectionDrawBudget) return new("TransformationAggregate.AncientDrawBudgetExceeded", true);
        if (count == 0) return default;

        string? pending = authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113
            ? "TransformationAggregate.AncientStreamContinuationUnavailableForVersion" :
            continuation?.StreamOffset is null ? "TransformationAggregate.AncientStreamOffsetUnknown" : null;
        var projector = pending is null && relicPoolAuthority is not null
            ? RelicPoolCaptures.GetValue(relicPoolAuthority, snapshot => new(TransformationRelicProjector.Capture(snapshot, assumeAuthoredBasics: true))).Projector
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
