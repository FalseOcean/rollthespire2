using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

public static partial class ProductionQueryValidator
{
    internal static bool HasInitialRoomConditions(ExactSearchEvaluationProjection criteria) =>
        criteria.TreasureRelics is { IsEmpty: false } || criteria.FirstActUnknownEventPrefixCount > 0 || criteria.FirstActUnknownMonsterPrefixCount > 0;

    // Treasure uses actual opening pickups. Unknown-room prefixes instead use
    // the declared opening premise independently of generated acquisitions.
    internal static bool HasOpeningInitialRoomConditions(ExactSearchEvaluationProjection criteria) =>
        criteria.TreasureRelics is { IsEmpty: false } &&
        (criteria.NeowRoute is { IsValid: true } || HasRouteScopedNeowConstraints(criteria));

    internal static SearchQueryEvaluation EvaluateInitialRoomBaseline(SearchModel plan,
        SeedPredictionFacts? document, ulong rootHash) =>
        ProductionExactSearchEvaluator.CombineIndependentEvaluations(
            EvaluateDeclaredUnknownRooms(plan, rootHash),
            HasOpeningInitialRoomConditions(plan.Evaluation) ? SearchQueryEvaluation.Match() :
                EvaluateInitialTreasure(plan, document, rootHash, [], true, null));

    private static SearchQueryEvaluation EvaluateDeclaredUnknownRooms(SearchModel plan, ulong rootHash)
    {
        int count = Math.Max(plan.Evaluation.FirstActUnknownEventPrefixCount, plan.Evaluation.FirstActUnknownMonsterPrefixCount);
        if (count == 0) return SearchQueryEvaluation.Match();
        if (plan.Authority.PlayersCount != 1)
            return SearchQueryEvaluation.Unsupported("InitialRooms.SinglePlayerOnly");
        if (plan.ProfileId != RuntimeProfileId.Beta111)
            return SearchQueryEvaluation.Unsupported("InitialRooms.ProfileUnsupported");
        if (plan.Evaluation.FirstActUnknownEventPrefixCount > 0 && plan.Evaluation.FirstActUnknownMonsterPrefixCount > 0)
            return SearchQueryEvaluation.NoMatch("UnknownRoomPrefix.EventMonsterConflict");
        bool monster = plan.Evaluation.FirstActUnknownMonsterPrefixCount > 0;
        string id = monster ? "FirstActUnknownMonsterPrefix" : "FirstActUnknownEventPrefix";
        bool juzu = ExplicitOpeningRelicFacts.HasDeclaredJuzuForUnknownRooms(plan.CompiledSearch.NormalizedQuery);
        var matches = CustomWorldRules.MatchesUnknownPrefix(plan.CompiledSearch.Context, rootHash, juzu, count,
            (_, room) => room == (monster ? UnknownRoomCategory.Monster : UnknownRoomCategory.Event));
        if (matches is null) return SearchQueryEvaluation.Unknown("UnknownRoomPrefix.MissingFirstRunFact");
        return matches.Value
            ? SearchQueryEvaluation.Match([new SearchMatchEvidence(id + "Matched",
                juzu ? new ModelKey("RELIC", "JUZU_BRACELET") : null,
                EvidenceCode: "search.initial-rooms.standard-singleplayer", ProfileId: plan.ProfileId,
                Ordinal: count, ConditionId: id)])
            : SearchQueryEvaluation.NoMatch(id + (monster ? ".NonMonsterEncounter" : ".NonEventEncounter"));
    }

    private static SearchQueryEvaluation EvaluateOpeningInitialRooms(SearchModel plan,
        SeedPredictionFacts document, ulong rootHash, OpeningRouteContext route)
    {
        if (route.Choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones && route.BonesRoute is null)
            return SearchQueryEvaluation.Unknown("InitialRooms.BonesAcquisitionsUnavailable");
        var (keys, complete) = TreasureAcquisitions(route);
        return EvaluateInitialTreasure(plan, document, rootHash, keys, complete, route);
    }

    // A displayed opening need not select an optional player choice. Only
    // guaranteed acquisitions count, and a new draw needs the whole bag.
    internal static (ModelKey[] Keys, bool Complete) DisplayedTreasureAcquisitions(NeowChoiceResult? choice, string routeId)
    {
        if (choice is null || choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones && choice.BonesOutcome is null)
            return ([], false);
        HashSet<ModelKey>? common = null;
        bool complete = true;
        foreach (var route in DisplayedOpeningRoutes(choice, routeId))
        {
            var (keys, exact) = TreasureAcquisitions(route);
            complete &= exact && (common is null || common.SetEquals(keys));
            if (common is null) common = new(keys);
            else common.IntersectWith(keys);
        }
        return common is null ? ([], false) : (common.ToArray(), complete);
    }

    private static (ModelKey[] Keys, bool Complete) TreasureAcquisitions(OpeningRouteContext route)
    {
        var acquired = new HashSet<ModelKey>(route.AcquisitionOrder) { route.Choice.RelicKey };
        // Optional outcomes belong only to this route/outcome. Do not flatten
        // Bones offers or sibling choice outcomes into fictitious ownership.
        var effects = EnumerateRouteEffects(route)
            .Concat(route.Outcome is { } outcome ? EnumerateEffects(outcome.ChoiceEffectGroups) : [])
            .Where(effect => effect.Kind == PredictedEffectKind.AddRelic).ToArray();
        bool complete = effects.All(effect => effect.TargetKey is { IsValid: true, Category: "RELIC" } &&
            effect.Precision == PredictionPrecision.Exact);
        foreach (var effect in effects.Where(effect => effect.Precision == PredictionPrecision.Exact &&
                     effect.TargetKey is { IsValid: true, Category: "RELIC" }))
            acquired.Add(effect.TargetKey!.Value);
        // Missing capsule observations must not silently become an empty bag
        // removal. The existing small-capsule product premise assumes obtain.
        int expectedNested = (acquired.Contains(BaseGameModelKeys.Relics.SmallCapsule) ? 1 : 0) +
            (acquired.Contains(BaseGameModelKeys.Relics.LargeCapsule) ? 2 : 0);
        complete &= effects.Count(effect => effect.Relation == PredictedEffectRelation.NestedRelic &&
            effect.Precision == PredictionPrecision.Exact && effect.TargetKey.HasValue) >= expectedNested;
        return (acquired.ToArray(), complete);
    }

    private static SearchQueryEvaluation EvaluateInitialTreasure(SearchModel plan,
        SeedPredictionFacts? document, ulong rootHash, IReadOnlyList<ModelKey> acquired,
        bool acquisitionsExact, OpeningRouteContext? route)
    {
        if (plan.Evaluation.TreasureRelics is not { IsEmpty: false }) return SearchQueryEvaluation.Match();
        if (plan.Authority.PlayersCount != 1)
            return SearchQueryEvaluation.Unsupported("InitialRooms.SinglePlayerOnly");
        if (plan.ProfileId != RuntimeProfileId.Beta111)
            return SearchQueryEvaluation.Unsupported("InitialRooms.ProfileUnsupported");

        SearchMatchEvidence Evidence(string code, string condition, ModelKey? key = null, int? ordinal = null) =>
            new(code, key, route?.RouteId, route?.AcquisitionOrder,
                "search.initial-rooms.standard-singleplayer", OutcomeId: route?.Outcome?.OutcomeId,
                ProfileId: plan.ProfileId, Ordinal: ordinal, ConditionId: condition);

        SearchQueryEvaluation Treasure()
        {
            if (plan.Evaluation.TreasureRelics is not { IsEmpty: false } condition)
                return SearchQueryEvaluation.Match();
            var evidence = new List<SearchMatchEvidence>();
            var remaining = condition.RemainingAfterOpening(acquired);
            for (int slot = 0; slot < remaining.Length; slot++)
                if (remaining[slot] is null && condition.Slots[slot] is { } obtained)
                    evidence.Add(Evidence("TreasureRelicObtainedAtOpening", "TreasureRelics.Slot" + (slot + 1), obtained));
            // An actual acquisition proves the requested goal even when some
            // unrelated future bag observation is unavailable.
            if (remaining.All(key => !key.HasValue)) return SearchQueryEvaluation.Match(evidence);
            if (!acquisitionsExact)
                return SearchQueryEvaluation.Unknown("TreasureRelics.OpeningAcquisitionsUnresolved");
            if (TreasureRelicPredictor.SuppressesFirstEncounter(acquired) && condition.NeedsFirstEncounter(remaining))
                return SearchQueryEvaluation.NoMatch("TreasureRelics.FirstEncounterSuppressed");
            var initial = document?.Relics;
            if (initial is null) return SearchQueryEvaluation.Unknown("TreasureRelics.SharedBagUnavailable");
            var prediction = TreasureRelicPredictor.Predict(RuntimeProfileRegistry.Select(plan.Detection), rootHash,
                initial, acquired, condition.StartOrdinal + condition.Count - 1);
            if (prediction.Status == SeedDomainEvaluationStatus.Unsupported)
                return SearchQueryEvaluation.Unsupported("TreasureRelics." + prediction.IssueCode);
            if (prediction.Status != SeedDomainEvaluationStatus.Evaluated)
                return SearchQueryEvaluation.Unknown("TreasureRelics.SharedBagNotExact:" + prediction.IssueCode);
            // A claim uses one observed draw. An unknown draw can keep at most
            // one missing claim open and cannot undo another fixed-slot mismatch.
            var exact = prediction.Entries.Where(e => e.Precision == PredictionPrecision.Exact).ToArray();
            int pending = 0;
            int unavailable = prediction.Entries.Count(e => e.Precision != PredictionPrecision.Exact &&
                e.EncounterOrdinal >= condition.StartOrdinal);
            var usedEncounters = new HashSet<int>();
            for (int slot = 0; slot < remaining.Length; slot++)
            {
                if (remaining[slot] is not { } target) continue;
                var found = condition.Claim(exact, slot, usedEncounters);
                if (found is null)
                {
                    pending++;
                    if (pending > unavailable || condition.OrderMode == TreasureRelicOrderMode.Ordered &&
                        exact.Any(e => e.EncounterOrdinal == condition.StartOrdinal + slot))
                        return SearchQueryEvaluation.NoMatch("TreasureRelics.TargetMismatch.Slot" + (slot + 1));
                    continue;
                }
                evidence.Add(Evidence("TreasureRelicAtEncounter", "TreasureRelics.Slot" + (slot + 1), target, found.EncounterOrdinal));
            }
            return pending == 0 ? SearchQueryEvaluation.Match(evidence) :
                SearchQueryEvaluation.Unknown("TreasureRelics.SharedBagNotExact:" + prediction.IssueCode);
        }

        return Treasure();
    }
}
