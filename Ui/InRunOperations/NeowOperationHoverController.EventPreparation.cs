using System.Diagnostics;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

internal sealed partial class NeowOperationHoverController
{
    private static readonly ConditionalWeakTable<object, object> QueuedEventPreparations = new();

    internal static void PrepareOptionDisplay(NEventOptionButton button)
    {
        try
        {
            if (!InRunFeaturePreferences.OperationPredictionEnabled || button.Event is not { } ev ||
                button.Option is not { IsLocked: false, IsProceed: false } option ||
                ev is not AncientEventModel && !PredictorOperationEventCapture.Supports(ev)) return;
            var modes = InRunFeaturePreferences.CaptureOperationModes();
            string key = option.TextKey[(option.TextKey.LastIndexOf('.') + 1)..];
            bool combat = modes.Get("extra:event-combat") != OperationPredictionMode.Off;
            if (!combat && OperationPreviewEligibility.OnlyCombatPreview(ev.Id.Entry, key)) return;
            if (ev is not AncientEventModel && modes.Get("event:" + ev.Id.Entry) == OperationPredictionMode.Off) return;
            PredictorOperationCapture.PrepareHoverMetadata();
            if (ev is AncientEventModel && option.Relic is { } relic &&
                modes.Get(OperationPredictionPolicy.SourceFeature(PredictorLiveRunCapture.Key(relic))) != OperationPredictionMode.Off &&
                OperationSurfaceHoverCapture.MayDisplayRelicObtain(relic))
                PrepareOptionText(button, relic);
        }
        catch (Exception error) { RuntimeLog.WarnException("operationOptionDisplayPreparationFailed=true", error); }
    }

    // EnableButton runs for several choices together. Share one glyph per
    // process frame, and yield to a live hover before doing any font work.
    private static ulong _lastOptionTextFrame;
    private static readonly ConditionalWeakTable<NEventOptionButton, RelicModel> PreparedOptions = new();

    private static async void PrepareOptionText(NEventOptionButton button, RelicModel relic)
    {
        try
        {
            if (!button.IsInsideTree() || PreparedOptions.TryGetValue(button, out var prior) && prior == relic) return;
            PreparedOptions.AddOrUpdate(button, relic);
            var tree = button.GetTree();
            using var glyphs = NeowOperationOverlay.OptionGlyphs(PredictorLiveRunCapture.Key(relic)).GetEnumerator();
            while (true)
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (!IsInstanceValid(button) || !button.IsInsideTree() || button.IsQueuedForDeletion() ||
                    !button.IsVisibleInTree() || button.Option?.Relic != relic ||
                    !InRunFeaturePreferences.OperationPredictionEnabled) return;
                ulong frame = Engine.GetProcessFrames();
                if (_active?._owner is not null) return;
                if (frame == _lastOptionTextFrame) continue;
                _lastOptionTextFrame = frame;
                if (!glyphs.MoveNext()) return;
                var (font, character, size) = glyphs.Current;
                font.GetStringSize(character, fontSize: size);
            }
        }
        catch (Exception error) { RuntimeLog.WarnException("operationOptionTextPreparationFailed=true", error); }
    }

    internal static async void QueueEventHoverPreparation(Control owner)
    {
        try
        {
            if (!InRunFeaturePreferences.OperationPredictionEnabled || !owner.IsInsideTree() ||
                RunManager.Instance.DebugOnlyGetState() is not RunState run || run.CurrentRoom is not EventRoom room)
                return;
            var ev = room.LocalMutableEvent;
            if (LocalContext.GetMe(run) is not { } player || !ReferenceEquals(player, ev.Owner)) return;
            var selector = owner as NDeckTransformSelectScreen;
            if (selector != null ? !TransformSelectionForecast.HasRandomEventTransform(ev.Id.Entry)
                : owner is not NEventOptionButton button || !ReferenceEquals(button.Event, ev)) return;
            object source = (object?)selector ?? ev;
            if (QueuedEventPreparations.TryGetValue(source, out _)) return;
            QueuedEventPreparations.Add(source, new object());

            // Let the native surface finish attaching and give it an opportunity
            // to draw before doing one bounded main-thread preparation.
            var tree = owner.GetTree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(owner) || !owner.IsVisibleInTree() || owner.IsQueuedForDeletion() ||
                !InRunFeaturePreferences.OperationPredictionEnabled || !ReferenceEquals(run, RunManager.Instance.DebugOnlyGetState()) ||
                !ReferenceEquals(run.CurrentRoom, room)) return;
            var modes = InRunFeaturePreferences.CaptureOperationModes();
            var mode = modes.Get("event:" + ev.Id.Entry);
            var features = RandomForeseerCompatibility.Capture().Features;
            if (mode == OperationPredictionMode.Off ||
                mode == OperationPredictionMode.Auto &&
                (selector != null ? features.Transform(selector) : features.Event(owner as NEventOptionButton)) &&
                !(selector != null && modes.Get("extra:transform-effects") != OperationPredictionMode.Off && HasTransformExtras(player)))
                return;

            RuntimeSnapshotThreadGuard.BindCurrentThread();
            string version = ModRuntime.Snapshot.Detection.NormalizedVersion;
            var timing = new PredictorOperationCapture.CaptureTiming();
            long started = Stopwatch.GetTimestamp();
            if (PredictorOperationCapture.TryCaptureEventHover(run, version, selector, out _, out _, out _, timing) &&
                timing.ScopedEventCaptures != 0)
                RuntimeLog.Info("operationEventHoverPreparation=true;source=" + ev.Id + ";elapsedMs=" +
                    Elapsed(started).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + CapturePhases("prepare", timing));
        }
        catch (Exception error) { RuntimeLog.WarnException("operationEventHoverPreparationFailed=true", error); }
    }
}
