using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// Shared capture for count kernels and query probability. Slot order and multiplicity
// matter to the kernel, while the distribution also observes the captured rarity.
internal static partial class ScopedTransformationPools
{
    internal static bool Supports(SearchModel model, TransformationAggregateCondition condition) =>
        condition is { UsesExtendedRequirements: true, IsBones: false } && SupportsPersonalStream(model, condition);

    internal static bool SupportsBonesDistribution(SearchModel model, TransformationAggregateCondition condition) =>
        condition.IsBones && !condition.AnyBonesCompanion && SupportsPersonalStream(model, condition);

    private static bool SupportsPersonalStream(SearchModel model, TransformationAggregateCondition condition) =>
        model.Authority.PlayersCount == 1 && model.Authority.PlayerSlotIndex == 0 &&
        HasModernStream(model, condition);

    // A single Darv source uses a fixed player-local pool and offset. The
    // multi-source count kernels above still assume slot zero.
    internal static bool SupportsAncientOnly(SearchModel model, TransformationAggregateCondition condition) =>
        condition.IsAncientOnly && HasModernStream(model, condition);

    private static bool HasModernStream(SearchModel model, TransformationAggregateCondition condition) =>
        model.Authority.ProfileId == RuntimeProfileId.Beta111 &&
        model.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 &&
        condition.AncientOpportunityCount is >= 0 and <= TransformationRelicProjector.ProjectionDrawBudget;

    internal static int OpeningDrawCount(SearchModel model, ModelKey? opening)
    {
        if (opening is null) return 0;
        if (opening != BaseGameModelKeys.Relics.NeowsBones)
            return SearchOpeningTransformations.DrawCount(opening.Value);
        IEnumerable<ModelKey> selected = model.Evaluation.TransformationAggregate is { IsBones: true } pair
            ? [BaseGameModelKeys.Relics.LeafyPoultice, pair.BonesCompanion]
            : model.Evaluation.RequiredBonesCombination.Concat(model.Evaluation.RequiredBonesAcquisitionOrder).Distinct();
        return selected.Sum(SearchOpeningTransformations.DrawCount);
    }

    internal static ModelKey[][]? Opening(SearchModel model, ModelKey? opening, NeowEffectAuthoritySnapshot effects)
    {
        if (OpeningDrawCount(model, opening) == 0) return [];
        return opening.HasValue && opening != BaseGameModelKeys.Relics.NeowsBones ? SearchOpeningTransformations.CapturePools(effects, opening.Value)?
            .Select(pool => pool.Select(card => card.CardKey).ToArray()).ToArray() : null;
    }

    internal static IReadOnlyList<MorphicGroveCard>[]? Event(EventResultConditionKind kind, MorphicGroveScenario scenario)
    {
        bool trial = kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains;
        bool grove = kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains;
        if (!scenario.Premises.VanillaLocalDependenciesBound || scenario.Premises.EntryFloor < 0 ||
            string.IsNullOrWhiteSpace(scenario.Premises.EventOccurrenceBasis)) return null;
        if (kind == EventResultConditionKind.SymbioteInitialBasicTransform &&
            EventResultTransformSemantics.ClosedPool(EventResultTransformSemantics.ForAggregate(kind, scenario)) is null)
            return null;
        int draws = EventResultTransformSemantics.DrawCount(kind);
        if (scenario.Targets.Count < draws || (grove || trial) && scenario.Targets.Count != draws) return null;
        var pools = new IReadOnlyList<MorphicGroveCard>[draws];
        var basics = MorphicGroveCommitment.InitialBasics;
        for (int i = 0; i < draws; i++)
        {
            // Both two-draw sources resolve each named target separately.
            string id = i == 0 ? basics.FirstInstanceId : basics.SecondInstanceId;
            var target = grove || trial ? scenario.Targets.FirstOrDefault(t => t.InstanceId == id) : scenario.Targets[0];
            if (target?.OrderedSourceCandidates is not { Count: > 0 } ||
                !trial && target.Original is not { CanTransform: true, CardType: not "Quest" })
                return null;
            pools[i] = target.OrderedSourceCandidates;
        }
        return pools;
    }
}
