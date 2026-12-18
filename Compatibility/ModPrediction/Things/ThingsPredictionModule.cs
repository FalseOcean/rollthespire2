using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunOperations;
using RolltheSpire2.Ui.Settings;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

// The workshop package has a bootstrap assembly and two different embedded
// implementations. Match live objects, not the filename of the first assembly.
internal static class ThingsPredictionModule
{
    internal const string Events = "event:things", Forge = "rest:things", Potions = "potion:things", Shop = "shop:things";

    internal static ModPredictionModule Create() => new("STS2_Things",
    [
        new Surface(Events, OperationPredictionCategory.EventOption),
        new Surface(Forge, OperationPredictionCategory.RelicEffect),
        new Surface(Potions, OperationPredictionCategory.PotionResult),
        new Surface(Shop, OperationPredictionCategory.ShopRestock)
    ]);

    private sealed class Surface(string id, OperationPredictionCategory category) : IModOperationPrediction
    {
        public OperationPredictionEntry Setting { get; } = new(id, category, NameKey: "settings.operation.entry." + id);

        public bool WantsPrediction(OperationPredictionMode mode, RandomForeseerSnapshot other) =>
            mode != OperationPredictionMode.Off;

        public bool TryMatch(Control owner, out RunState? run, out ModelKey source, out long identity)
        {
            run = null; source = default; identity = 0;
            switch (id)
            {
                case Events when owner is NEventOptionButton button &&
                    button.Event?.GetType().Namespace == "STS2_Things.Events" &&
                    OperationSurfaceHoverCapture.TryEvent(button, out var current, out var ev, out var option):
                    run = current; source = Key(ev); identity = Id(option);
                    return true;
                case Forge when owner is NRestSiteButton { IsEnabled: true } rest &&
                    rest.Option?.GetType().FullName == "STS2_Things.RestSite.ThingsForgeStarBlankRestSiteOption" &&
                    rest.Option.IsEnabled && NOverlayStack.Instance?.Peek() == null &&
                    !PredictorOperationCapture.Read<bool>(rest, "_executingOption") &&
                    OperationSurfaceHoverCapture.CurrentRun() is { CurrentRoom: RestSiteRoom room } actual &&
                    room.Options.Any(o => ReferenceEquals(o, rest.Option)) &&
                    LocalContext.GetMe(actual)?.Deck.Cards.Any(c => c.Id.Entry == "THINGS_STAR_BLANK_QUEST") == true:
                    run = actual; source = new("CARD", "THINGS_STAR_BLANK_QUEST"); identity = Id(rest.Option);
                    return true;
                case Potions when owner is NPotionHolder holder && IsNegentropy(holder) && CombatManager.Instance.IsInProgress &&
                    !CombatManager.Instance.IsOverOrEnding && OperationSurfaceHoverCapture.TryHeldPotion(holder, out run,
                        out var potion, IsSupported) && potion != null:
                    source = potion.Potion.Key; identity = potion.Potion.Id;
                    return true;
                case Shop when owner is NMerchantSlot slot:
                    return ThingsShop.TryMatch(slot, out run, out source, out identity);
                default:
                    return false;
            }
        }

        private static bool IsNegentropy(NPotionHolder holder) =>
            holder.Potion?.Model?.GetType().FullName == "STS2_Things.Potions.ThingsNegentropy";
        private static bool IsSupported(ModelKey key) => key.Entry == "THINGS_NEGENTROPY";

        public ModOperationSnapshot Capture(Control owner, RunState run)
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (!TryMatch(owner, out var actual, out var source, out _) || !ReferenceEquals(run, actual))
                throw new InvalidOperationException("ThingsOperationChanged");
            var player = LocalContext.GetMe(run)!;
            var result = new ThingsPreview(source, id, category);
            switch (owner)
            {
                case NEventOptionButton button:
                    ThingsEvents.Read(button.Event!, button.Option!.TextKey.Split('.').Last(), result);
                    break;
                case NRestSiteButton:
                    result.Relic(ThingsDraws.Forge(player));
                    break;
                case NPotionHolder holder when OperationSurfaceHoverCapture.TryHeldPotion(holder, out _, out var potion, IsSupported):
                    var target = potion?.Aim is { } aim ? run.Players.Single(p => p.NetId == aim.Recipient) : player;
                    ThingsDraws.Negentropy(run, target, result);
                    break;
                case NMerchantSlot slot:
                    ThingsShop.Read(slot, run, player, result);
                    break;
            }
            return result.Freeze();
        }
    }
}
