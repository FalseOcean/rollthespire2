using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Ui.InRunOperations;

// Publication is the observable action. Do not sample mouse motion or the
// periodic freshness check. Retain detached values, never the owner control,
// a live run, a catalog, a player id, a callback or an Exception instance.
internal sealed partial class NeowOperationHoverController
{
    private sealed record RecentView(DateTimeOffset TimeUtc, string Stage, object Action, object? Input, object Output);
    private static Guid? _feedbackRun;
    private static readonly Queue<RecentView> _recentViews = [];
    private static RecentView? _problemView;

    internal static object? CaptureFeedback(Guid? runId) =>
        runId is not null && runId == _feedbackRun ? new { RunId = runId, Recent = _recentViews.ToArray(),
            PriorProblem = _problemView is not null && !_recentViews.Any(v => ReferenceEquals(v, _problemView))
                ? _problemView : null } : null;

    // Record the generated offers the player could act on. A party vote and
    // player identity are not interchangeable. Expose only the seat ordinal.
    private static object? SceneInput(PredictorOperationScene scene) => scene switch
    {
        PredictorOperationTreasurePartyScene t => new
        {
            LocalSlot = t.Players.IndexOf(t.LocalPlayerId), t.Relics, t.Opened, t.Rng, t.AllocationActive,
            Votes = t.Votes.Select(v => new { Slot = t.Players.IndexOf(v.PlayerId), v.Received, v.RelicIndex }).ToArray()
        },
        PredictorOperationRewardsScene r => new
        {
            r.Rewards, r.SelectedRewardId, r.CombatKind, r.EventRng, r.LinkedGroups, r.PendingRemoval
        },
        PredictorOperationShopScene s => new
        {
            s.Entries, s.InventoryOpen, s.Revision, s.HoveredEntryId, s.PendingRelic, s.PendingPurchase, s.PendingRemoval
        },
        PredictorOperationRestScene r => new { r.Options, r.Phase, r.MinimumCount,
            HatchSuppliers = r.HatchSuppliers.IsDefault ? null : r.HatchSuppliers.ToArray(),
            CandidateIds = r.CandidateIds.IsDefault ? null : r.CandidateIds.ToArray() },
        PredictorOperationAncientScene or PredictorOperationEventScene
            or PredictorOperationTreasureScene or PredictorOperationCrystalScene or PredictorOperationMerchantTransformScene => scene,
        _ => null
    };

    // The display metadata on these records is internal. Serialize it along
    // with the results, including orders and conditional/hidden sections.
    private static object Section(OperationPreviewSection section) => new
    {
        section.Source, section.Category, section.FeatureId, section.Label, section.EmptyReason, section.Refill,
        Rows = section.Rows.Select(r => new { r.Action, r.Models, r.Cards, r.Possible, r.Label, r.Price, r.ShowCards }),
        Groups = section.CardGroups.Select(g => new { g.Id, g.Cards, g.MinimumSelect, g.MaximumSelect, g.CanSkip,
            g.Possible, g.Label, g.Highlighted, g.SequenceOrdinal })
    };

    private static object Branch(OperationPreviewBranch branch) => new
    {
        branch.Order, branch.PendingReasons, branch.PathsExamined, branch.FullyEnumerated, branch.Faulted, branch.Label,
        Sections = branch.Sections.Select(Section),
        Hunt = branch.HuntOutcomes.Select(h => new { h.Triggers, Sections = h.Sections.Select(Section) })
    };

    private void RecordFeedback(string stage, OperationPreview? preview, Exception? failure = null)
    {
        try
        {
            if (_run is null || _request is not { } request || FeedbackPlayObservation.BoundRunId(_run) is not { } runId)
                return;
            if (_feedbackRun != runId)
            {
                _feedbackRun = runId;
                _recentViews.Clear();
                _problemView = null;
            }
            int? Seat(ulong? id)
            {
                if (id is null) return null;
                for (int i = 0; i < _run.Players.Count; i++)
                    if (_run.Players[i].NetId == id) return i;
                return null;
            }
            var action = new
            {
                Action = request.Kind.ToString(), request.Source, request.Id, request.Slot, request.Option, request.Wing,
                request.Rest, Potion = request.PotionSource is not { } p ? null : new
                {
                    p.Potion, p.HeldSlot, p.RewardId, HolderSlot = Seat(p.Aim?.Holder), RecipientSlot = Seat(p.Aim?.Recipient)
                }, Act = _run.CurrentActIndex + 1, Floor = _run.TotalFloor,
                PlayRoyalties = _playRoyalties, Feature = _demand?.PrimaryFeature
            };
            var input = _snapshot is not { } snap ? null : new
            {
                snap.Fingerprint, Scene = snap.Scene.GetType().Name, Offers = SceneInput(snap.Scene), snap.Context.Character,
                PlayerSlot = snap.Context.Operation?.PlayerSlot, PlayerCount = snap.Context.Operation?.PlayerCount, snap.Context.GameVersion,
                snap.Context.UnlockFingerprint, snap.Context.CatalogFingerprint, snap.CurrentHp, snap.MaximumHp,
                snap.SelectedCardIds, snap.State.GoldBudget, snap.State.Position, snap.State.Streams, snap.State.Odds,
                snap.State.Deck, snap.State.Cards, snap.State.Relics, snap.State.PotionSlots,
                snap.State.PersonalBag, snap.State.SharedBag
            };
            var output = new
            {
                OptionKey = preview?.OptionKey, ContainedRelics = preview?.ContainedRelics,
                CurseCandidates = preview?.CurseCandidates, CursesPossible = preview?.CursesPossible,
                Notices = preview?.Notices, PendingReasons = preview?.PendingReasons, BranchCount = preview?.Branches.Length,
                Branches = preview is null ? null :
                    (preview.Branches.Length > 32 ? preview.Branches[..32] : preview.Branches).Select(Branch),
                Faults = preview?.Faults.Select(f => new { f.Stage, Error = f.Exception.ToString() }).ToArray(),
                Error = failure?.ToString()
            };
            var view = new RecentView(DateTimeOffset.UtcNow, stage, action, input, output);
            if (_recentViews.Count >= 4) _recentViews.Dequeue();
            _recentViews.Enqueue(view);
            if (failure is not null || preview is { Faults.Length: > 0 } || stage is "Empty" or "NoVisibleArea")
                _problemView = view;
        }
        catch (Exception error)
        {
            RuntimeLog.WarnException("operationFeedbackFailed=true", error);
        }
    }
}
