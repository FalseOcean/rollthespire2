using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static partial class ScopedTransformationPools
{
    // Each inner array is one physical draw. Both orders start at the same word
    // and reach the same post-pickup cursor. Later Ancient and event draws are
    // shared by both witnesses. Second is omitted for a fixed or equivalent
    // order. An unknown sequence has no result.
    internal static (ModelKey[][] First, ModelKey[][]? Second)? Bones(
        SearchModel model, TransformationAggregateCondition condition)
    {
        if (condition.AnyBonesCompanion || !SupportsPersonalStream(model, condition) ||
            model.Authority.EffectAuthority is not { } effects ||
            effects.CapturedProfileId != model.Authority.ProfileId) return null;
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var newLeaf = BaseGameModelKeys.Relics.NewLeaf;
        ModelKey companion;
        if (condition.IsBones) companion = condition.BonesCompanion;
        else
        {
            // A T row that only observes the Ancient still starts after the
            // pair selected on the N page. Require the actual pair to be bound.
            var required = model.Evaluation.RequiredBonesCombination;
            if (model.Evaluation.NeowRoute?.RouteRelicKey != BaseGameModelKeys.Relics.NeowsBones ||
                required.Count != 2 || !required.Contains(leafy) || required[0] == required[1]) return null;
            companion = required[0] == leafy ? required[1] : required[0];
        }
        bool both = !condition.IsBones || condition.PickupOrder == TransformationPickupOrder.Any;
        bool leafyFirst = both || condition.LeafyFirst;
        if (model.Evaluation.RequiredBonesAcquisitionOrder is { Count: 2 } order)
        {
            bool orderedLeafyFirst = order[0] == leafy;
            if (!both && orderedLeafyFirst != leafyFirst) return null;
            leafyFirst = orderedLeafyFirst;
            both = false;
        }

        if (companion != newLeaf)
        {
            return Opening(model, leafy, effects) is { Length: 2 } draws ? (draws, null) : null;
        }

        var leafyDraws = Opening(model, leafy, effects);
        var leafDraws = Opening(model, newLeaf, effects);
        if (leafyDraws is null || leafDraws is null) return null;
        ModelKey[][] Pickups(bool startWithLeafy) =>
            startWithLeafy ? [..leafyDraws, ..leafDraws] : [..leafDraws, ..leafyDraws];

        var first = Pickups(leafyFirst);
        if (!both) return (first, null);
        var second = Pickups(!leafyFirst);
        return first.Zip(second).All(pair => pair.First.SequenceEqual(pair.Second))
            ? (first, null) : (first, second);
    }
}
