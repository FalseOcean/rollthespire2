using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

// Closed E whitelist only. Reuses the captured Basic/pool donor; neither occurrence
// nor final deck state is inferred. This is not an arbitrary event program.
internal static class EventResultTransformSemantics
{
    private static readonly (EventResultConditionKind Kind, Func<TransformationAggregateCondition, bool> Selected)[] EventSources =
    [
        (EventResultConditionKind.MorphicGroveGroupInitialBasicsContains, c => c.MorphicGrove),
        (EventResultConditionKind.AromaOfChaosInitialBasicTransform, c => c.AromaOfChaos),
        (EventResultConditionKind.WhisperingHollowInitialBasicTransform, c => c.WhisperingHollow),
        (EventResultConditionKind.SymbioteInitialBasicTransform, c => c.Symbiote),
        (EventResultConditionKind.TrialNondescriptInitialBasicsContains, c => c.TrialNondescript)
    ];

    internal static ReadOnlySpan<(EventResultConditionKind Kind, Func<TransformationAggregateCondition, bool> Selected)> Sources => EventSources;

    internal static IEnumerable<EventResultConditionKind> Selected(TransformationAggregateCondition condition)
    {
        foreach (var (kind, selected) in EventSources)
            if (selected(condition)) yield return kind;
    }

    // The shared query capture can contain two targets while a one-card event
    // consumes only the first. Use the same slice for Exact and device admission.
    internal static EventResultSearchCondition ForAggregate(EventResultConditionKind kind, MorphicGroveScenario scenario)
    {
        var capture = DrawCount(kind) == 1 && scenario.Targets.Count > 1
            ? new MorphicGroveScenario(scenario.Authority, scenario.Premises, [scenario.Targets[0]])
            : scenario;
        return new(kind, default) { MorphicGroveScenario = capture };
    }

    internal static bool IsTransform(EventResultConditionKind kind) => kind is
        EventResultConditionKind.MorphicGroveGroupInitialBasicsContains or
        EventResultConditionKind.SymbioteInitialBasicTransform or
        EventResultConditionKind.AromaOfChaosInitialBasicTransform or
        EventResultConditionKind.WhisperingHollowInitialBasicTransform or
        EventResultConditionKind.TrialNondescriptInitialBasicsContains;
    internal static int DrawCount(EventResultConditionKind kind) => Beta111EventTransformProjector.DrawCount(Entry(kind));
    internal static string Entry(EventResultConditionKind kind) => kind switch {
        EventResultConditionKind.MorphicGroveGroupInitialBasicsContains => "MORPHIC_GROVE",
        EventResultConditionKind.SymbioteInitialBasicTransform => "SYMBIOTE",
        EventResultConditionKind.AromaOfChaosInitialBasicTransform => "AROMA_OF_CHAOS",
        EventResultConditionKind.WhisperingHollowInitialBasicTransform => "WHISPERING_HOLLOW",
        EventResultConditionKind.TrialNondescriptInitialBasicsContains => "TRIAL",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)) };
    internal static bool IsInitialBasics(EventResultSearchCondition c)
    {
        if (!IsTransform(c.Kind)) return false;
        if (DrawCount(c.Kind) == 2) return MorphicGroveQuerySemantics.IsInitialBasics(c.MorphicGroveScenario);
        var s = c.MorphicGroveScenario;
        return s is not null && s.Targets.Count == 1 && s.Targets[0].InstanceId == "basic:0" &&
            s.Premises.EntryFloor is null or >= 0 && !string.IsNullOrWhiteSpace(s.Premises.EventOccurrenceBasis) &&
            s.Targets[0].Original is { Rarity: "Basic", CanTransform: true } card && card.CardType != "Quest" &&
            s.Targets[0].OrderedSourceCandidates is not { Count: 0 };
    }
    internal static bool IsIncompleteCapture(MorphicGroveScenario? scenario, int count) =>
        scenario is { Premises.InitialBasicCaptureIssue.Length: > 0 } &&
        scenario.Targets.Count < count && !string.IsNullOrWhiteSpace(scenario.Premises.EventOccurrenceBasis) &&
        scenario.Premises.EntryFloor is null or >= 0 &&
        (scenario.Targets.Count == 0 || scenario.Targets is [{ InstanceId: "basic:0", Original: { Rarity: "Basic", CanTransform: true, CardType: not "Quest" },
            OrderedSourceCandidates.Count: > 0 }]);

    internal static IReadOnlyList<MorphicGroveCard>? ClosedPool(EventResultSearchCondition c) =>
        IsInitialBasics(c) && c.MorphicGroveScenario!.Premises.VanillaLocalDependenciesBound &&
        c.MorphicGroveScenario.Authority.ProfileId == Compatibility.RuntimeProfileId.Beta111 &&
        c.MorphicGroveScenario.Authority.PlayerSlotIndex >= 0 &&
        c.MorphicGroveScenario.Authority.PlayerSlotIndex < c.MorphicGroveScenario.Authority.PlayersCount &&
        c.MorphicGroveScenario.Targets.All(t => t.OrderedSourceCandidates is { Count: > 0 })
            ? c.MorphicGroveScenario.Targets[0].OrderedSourceCandidates : null;

    internal static IReadOnlyList<MorphicGroveCard>? Project(ulong root, EventResultSearchCondition c)
    {
        if (ClosedPool(c) is not { } pool)
        {
            var authority = c.MorphicGroveScenario?.Authority;
            return authority is not null && Compatibility.RuntimeProfilePolicies.SupportsEventResultModel(authority.ProfileId) &&
                authority.PlayerSlotIndex >= 0 && authority.PlayerSlotIndex < authority.PlayersCount &&
                RejectsTrialCase(root, c.Kind, authority.PlayerSlotIndex) ? [] : null;
        }
        return Beta111EventTransformProjector.Project(root,
            c.MorphicGroveScenario!.Authority.PlayerSlotIndex, Entry(c.Kind), pool);
    }

    // Accept selects the case before it reads either replacement pool.
    internal static bool RejectsTrialCase(ulong root, EventResultConditionKind kind, int playerSlot) =>
        kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains &&
        Beta111TrialTinkerProjector.TrialCase(root, playerSlot) != (int)TrialCaseTarget.Nondescript;
    internal static MorphicGrovePredicateResult Evaluate(ulong root, EventResultSearchCondition c)
    {
        var outputs = Project(root, c);
        if (outputs is null) return MorphicGrovePredicateResult.Unknown;
        if (outputs.Count == 0) return MorphicGrovePredicateResult.NoMatch;
        bool match = c.MorphicGroveSecondCard is { } b
            ? outputs.Count == 2 && (outputs[0].CardKey == c.TargetKey && outputs[1].CardKey == b ||
                outputs[1].CardKey == c.TargetKey && outputs[0].CardKey == b)
            : outputs.Any(o => o.CardKey == c.TargetKey);
        return match ? MorphicGrovePredicateResult.Match : MorphicGrovePredicateResult.NoMatch;
    }
}
