using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal static partial class PredictorLiveRunCapture
{
    // Conditional on receiving this offer. Ballots consume the chest cursor,
    // not the personal non-combat cursor used by these two pickups.
    internal static PredictorCard[] TreasureUpgrades(RunState run, Player player, RelicModel relic, string version)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var type = relic.Id.Entry switch
        {
            "WHETSTONE" => CardType.Attack,
            "WAR_PAINT" => CardType.Skill,
            _ => CardType.None
        };
        if (type == CardType.None) return [];
        var raw = player.Deck.Cards.Where(c => c != null && c.Type == type && c.IsUpgradable).ToArray();
        if (raw.Length == 0) return [];
        var levels = new CatalogLevels(null);
        var catalog = new PredictorCatalog([], [])
        {
            CardDefinitions = raw.Select(c => c.Id).Distinct().Select(ModelDb.GetById<CardModel>)
                .Select(c => CrystalSphereCatalogCapture.CaptureCardDefinition(c, levels.Capture)).ToImmutableArray()
        };
        var context = new PredictorContext(run.Rng.StringSeed, version, Key(player.Character), run.AscensionLevel,
            "", "", [], [], [], 0) { Catalog = catalog };
        bool modern = context.UsesNonCombatGeneration;
        var cards = raw.Select(c => Card(c, catalog, captureSort: modern)).ToList();
        int count = relic.DynamicVars.Cards.IntValue;
        if (cards.Count > count || !cards.Any(c => c.HasCustomStableComparison))
        {
            PredictorCardStableOrder.Sort(cards, context);
            var rng = modern
                ? CrystalSphereLiveCapture.RngState(PredictorStream.NonCombatGeneration, PredictorOperationCapture.NonCombatGeneration(player))
                : CrystalSphereLiveCapture.RngState(PredictorStream.Niche, run.Rng.Niche);
            rng.Restore().UnstableShuffle(cards, context.VersionResolution.SemanticProfileId);
        }
        return cards.Take(count).Select(c => PredictorCardLevelEffects.Reconcile(context,
            c with { UpgradeLevel = c.UpgradeLevel + 1 })).ToArray();
    }
}
