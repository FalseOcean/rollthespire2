using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record RestDigOperationObservation(ModelKey Relic, string Stamp, bool MayHaveObtain = false)
{
    internal Exception? ObtainIssue { get; init; }
}

internal static partial class PredictorOperationCapture
{
    // A settled fire with a passive native result only needs the personal
    // pull. Shared bag removal and relic settlement happen after the identity
    // is chosen. Retain the complete capture for other native or modded paths.
    internal static RestDigOperationObservation? CapturePassiveDig(RunState run, long optionId, Node? root, bool includeActive = false)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (run.CurrentRoom is not RestSiteRoom rest ||
            LocalContext.GetMe(run) is not { } player ||
            !rest.Options.Any(option => option.GetType() == typeof(DigRestSiteOption) && option.IsEnabled && Id(option) == optionId) ||
            ObservedRestOrigin(player) != null || HasPendingNativeObtain(player) ||
            CurrentNativeRewards(run, player, root) != null ||
            Nodes<NCardGridSelectionScreen>(root).Any(node => node.IsVisibleInTree()))
            return null;

        var personal = Bag(player.RelicGrabBag);
        bool Allowed(ModelKey key)
        {
            var model = ModelDb.GetById<RelicModel>(new(key.Category, key.Entry));
            // The operation model includes opaque registrations as possible
            // contents while omitting their third-party behavior.
            return !IsNativeCanonical(model) || model.IsAllowed(run);
        }

        var rng = CrystalSphereLiveCapture.RngState(PredictorStream.Rewards, player.PlayerRng.Rewards).Restore();
        var (relic, _) = PredictorRewardGeneration.PullRewardRelicFromFront(personal, rng, Allowed);
        var acquired = ModelDb.GetById<RelicModel>(new(relic.Category, relic.Entry));
        bool mayHaveObtain = OperationSurfaceHoverCapture.MayDisplayRelicObtain(acquired);
        if (mayHaveObtain && !includeActive) return null;

        // The only published value is the identity. It stays current when a
        // fresh pull still yields that same relic for this player's same action.
        return new(relic, $"rest-dig:{Id(run)}:{Id(rest)}:{Id(player)}:{optionId}:{relic.Serialized}", mayHaveObtain);
    }
}
