using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private readonly Queue<object> _feedbackEdits = new();

    private void RecordMapEdit(string action, object data)
    {
        // Game coordinates recognized at commit, never raw screen motion or
        // unrelated freehand annotations.
        var edit = new { Action = action, Act = _actIndex + 1, TimeUtc = DateTimeOffset.UtcNow,
            RunId = FeedbackPlayObservation.BoundRunId(_run), RevisionBeforeRefresh = _prediction.Revision, Data = data };
        if (_feedbackEdits.Count == 16) _feedbackEdits.Dequeue();
        _feedbackEdits.Enqueue(edit);
        RuntimeLog.Info("mapEditObserved=true;data=" + RuntimeLog.SafeJson(edit));
    }

    internal static object? CaptureFeedback(IRunState run)
    {
        var panel = NMapScreen.Instance?.GetNodeOrNull<InRunMapPredictionPanel>(NodeName);
        return panel?.CaptureRunFeedback(run);
    }

    internal object? CaptureRunFeedback(IRunState run)
    {
        if (!ReferenceEquals(_run, run)) return null;
        var panel = this;
        var session = panel._prediction;
        var observed = session.Snapshot;
        var forecast = session.Forecast;
        return new
        {
            panel.PredictionEnabled, DisplayedAct = panel._actIndex + 1, session.Revision,
            session.WaitingForBoundary, session.WaitingForSeat, session.WaitingForRoomChoice, session.RoomChoiceInterrupted,
            session.IsCurrentNodeReplay, Queued = panel._predictionQueued, Fault = panel._predictionFault,
            Message = panel._message, SaveNotice = panel._routeSaveNotice, Edits = panel._feedbackEdits.ToArray(),
            Drafts = panel._drafts.Select(d => new { Act = d.Key + 1, d.Value.Previous, d.Value.Selected,
                d.Value.ReadyPrefix, d.Value.Travel }),
            session.Plans,
            Input = observed is null ? null : new
            {
                observed.Fingerprint, observed.EntryPoint, observed.EntryActIndex, observed.CurrentHp, observed.MaximumHp,
                observed.Context.Character, observed.Context.CatalogFingerprint, observed.Context.UnlockFingerprint,
                observed.State.Position, observed.State.Deck, observed.State.Cards, observed.State.Relics,
                observed.State.Streams, observed.State.PersonalBag, observed.State.SharedBag, observed.State.Odds,
                observed.State.PotionSlots, observed.State.GoldBudget
            },
            Forecast = forecast is null ? null : new
            {
                forecast.Nodes, forecast.PendingCauses, forecast.ReachedLimit, forecast.TerminalBoundary,
                Fault = forecast.Fault is { } fault ? new { fault.Position, fault.Stage, Error = fault.Error.ToString() } : null
            },
            BoundAnnotations = panel._annotations.Keys, FailedNodes = panel._nodeInformationFailures
        };
    }
}
