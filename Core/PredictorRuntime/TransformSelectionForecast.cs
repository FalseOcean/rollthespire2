using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.PredictorRuntime;

// One selected sequence, projected only through the detached operation model.
// Original IDs are retained explicitly; generated IDs do not encode slot order.
internal static class TransformSelectionForecast
{
    internal sealed record Result(long OriginalId, PredictorCard Card);
    internal static readonly ModelKey BlitzMerchant = new("SHOP", "CARD_TRANSFORM");

    internal static ModelKey? Source(PredictorOperationSnapshot snapshot) => snapshot.Scene switch
    {
        PredictorOperationEventScene { AwaitingCards: true } scene when IsRandomEventTransform(scene.Event.Entry, scene.Branch) => scene.Event,
        PredictorOperationMerchantTransformScene => BlitzMerchant,
        PredictorOperationObtainScene { Kind: PredictorOperationObtainChildKind.NewLeaf } scene => scene.Source,
        PredictorOperationObtainScene { Kind: PredictorOperationObtainChildKind.Deck,
            DeckChoice.Operation: PredictorObtainDeckOperation.Astrolabe } scene => scene.Source,
        PredictorOperationShopScene { PendingRelic.Choice.Operation: PredictorObtainDeckOperation.Astrolabe } scene =>
            scene.PendingRelic!.Choice.Source,
        _ => null
    };

    // These parents finish the Astrolabe obtain without another deck-dependent
    // choice or effect to include in the hover. A composite parent can resume
    // additional work with the transformed deck.
    internal static long? DirectAstrolabeRelicId(PredictorOperationSnapshot snapshot) => snapshot.Scene switch
    {
        PredictorOperationObtainScene { Source.Entry: "ASTROLABE", Kind: PredictorOperationObtainChildKind.Deck,
            Destination: PredictorObtainReturn.Ancient, Parent: PredictorOperationAncientScene } scene => scene.RelicId,
        PredictorOperationObtainScene { Source.Entry: "ASTROLABE", Kind: PredictorOperationObtainChildKind.Deck,
            Destination: PredictorObtainReturn.Reward, Parent: PredictorOperationRewardsScene } scene => scene.RelicId,
        PredictorOperationShopScene { PendingRelic.Choice.Source.Entry: "ASTROLABE" } scene => scene.PendingRelic.Choice.RelicId,
        _ => null
    };

    internal static bool HasRandomEventTransform(string? entry) => RandomEventTransformBranch(entry) != null;

    internal static bool IsRandomEventTransform(string? entry, string? branch) =>
        RandomEventTransformBranch(entry) is { } supported && supported == branch;

    internal static bool SupportsRelicPicker(string? entry) => entry is "NEW_LEAF" or "ASTROLABE";

    private static string? RandomEventTransformBranch(string? entry) => entry switch
    {
        "AROMA_OF_CHAOS" => "LET_GO",
        "MORPHIC_GROVE" => "GROUP",
        "SYMBIOTE" => "KILL_WITH_FIRE",
        "WHISPERING_HOLLOW" => "HUG",
        "ENDLESS_CONVEYOR" => "GRAB_JELLY_LIVER",
        "TRIAL" => "NONDESCRIPT_INNOCENT",
        _ => null
    };

    internal static PredictorInput Input(PredictorOperationSnapshot snapshot, ImmutableArray<long> orderedIds)
    {
        if (Source(snapshot) is not { } source) throw new NotSupportedException("TransformSelectionSourceUnsupported");
        if (snapshot.Scene is PredictorOperationEventScene) return new SelectEventCards(orderedIds);
        if (source == BlitzMerchant || source.Entry == "NEW_LEAF")
            return orderedIds is [var only] ? new SelectTransformationCard(only) :
                throw new ArgumentException("TransformRequiresOneCard", nameof(orderedIds));
        return new ChooseObtainDeckCards(orderedIds);
    }

    internal static ImmutableArray<Result> Build(PredictorOperationSnapshot snapshot, ImmutableArray<long> orderedIds,
        CancellationToken token = default)
    {
        if (orderedIds.IsDefaultOrEmpty || orderedIds.Distinct().Count() != orderedIds.Length)
            throw new ArgumentException("TransformSelectionIdsInvalid", nameof(orderedIds));
        try
        {
            var result = PredictorOperation.Preview(snapshot, [Input(snapshot, orderedIds)], token, keepKnown: true);
            return Read(result, orderedIds);
        }
        catch (OperationForecastInterrupted interruption) when (!interruption.Transformations.IsEmpty)
        {
            return orderedIds.Where(interruption.Transformations.ContainsKey)
                .Select(id => new Result(id, interruption.Transformations[id])).ToImmutableArray();
        }
    }

    internal static ImmutableArray<Result> Read(PredictorOperationResult result, ImmutableArray<long> orderedIds)
    {
        if (result.Disposition != PredictorInputResult.Accepted)
            throw new InvalidOperationException("TransformSelectionRejected:" + result.Disposition);
        var changes = result.Effects.SelectMany(effect => effect.Transformations).ToArray();
        return orderedIds.SelectMany(id =>
        {
            var matching = changes.Where(change => change.OriginalId == id).Take(2).ToArray();
            if (matching.Length != 1 || !result.State.Cards.Any(card => card.Id == matching[0].ReplacementId))
                return Array.Empty<Result>();
            var change = matching[0];
            // Preserve the final result state, including Astrolabe's upgrade
            // and actual automatic add-card hooks, rather than its prototype.
            return new[] { new Result(id, result.State.Card(change.ReplacementId)) };
        }).ToImmutableArray();
    }
}
