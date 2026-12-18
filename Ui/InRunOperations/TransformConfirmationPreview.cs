using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Core.PredictorRuntime;
using System.Collections.Immutable;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunConsole;
using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.InRunOperations;

internal static partial class TransformConfirmationPreview
{
    static TransformConfirmationPreview()
    {
        InRunFeaturePreferences.OperationChanged += RefreshCurrent;
        InRunFeaturePreferences.OperationPolicyChanged += () => RefreshCurrent(PredictionEnabled);
    }
    internal static bool PredictionEnabled => InRunFeaturePreferences.OperationPredictionEnabled;
    private static WeakReference<NTransformPreview>? _forecastOwner;

    private static void RefreshCurrent(bool enabled)
    {
        try
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            NTransformPreview? previous = null;
            if (_forecastOwner?.TryGetTarget(out var tracked) == true && GodotObject.IsInstanceValid(tracked)) previous = tracked;
            if (NOverlayStack.Instance?.Peek() is not NDeckTransformSelectScreen screen ||
                PredictorOperationCapture.ReadNullable(screen, "_transformPreview") is not NTransformPreview owner ||
                !owner.IsVisibleInTree()) return;
            bool useRt2 = enabled && PredictionEnabled && IsSupported(owner);
            if (!useRt2 && previous != null)
            {
                previous.Uninitialize();
                foreach (Node child in PredictorOperationCapture.Read<Control>(previous, "_after").GetChildren())
                    if (child is CanvasItem item) item.Hide();
                _forecastOwner = null;
            }
            if (!useRt2 && !ReferenceEquals(owner, previous)) return;
            var selected = PredictorOperationCapture.Read<IEnumerable<CardModel>>(screen, "_selectedCards").ToArray();
            if (useRt2 && CurrentSelection(owner) is { } selection &&
                selected.Any(card => !selection.Player.Deck.Cards.Contains(card)))
            {
                ShowUnavailable(owner);
                return;
            }
            var native = PredictorOperationCapture.Read<Func<CardModel, CardTransformation>>(screen, "_cardToTransformation");
            // Re-enter only the display initializer. Its patched prefix consults
            // the new preference: disabled restores vanilla's own preview;
            // enabled captures the current selection afresh. Never select,
            // confirm or invoke the real transformation completion callback.
            owner.Initialize(selected.Select(native));
        }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=transformConfirmationPreference", error); }
    }

    private static (NDeckTransformSelectScreen Screen, RunState Run, Player Player)? CurrentSelection(NTransformPreview owner)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (PredictorOperationCapture.TransformSelector(owner) is not { } screen ||
            !ReferenceEquals(NOverlayStack.Instance?.Peek(), screen) ||
            !PredictorOperationCapture.SelectionIsPending(screen) || OperationSurfaceHoverCapture.CurrentRun() is not { } run ||
            LocalContext.GetMe(run) is not { } player) return null;
        return (screen, run, player);
    }

    internal static bool IsSupported(NTransformPreview owner)
    {
        if (CurrentSelection(owner) is not { } selection) return false;
        var (screen, run, player) = selection;
        var obtain = PredictorOperationCapture.ObservedObtainOrigin(player, NGame.Instance);
        bool merchant = obtain == null && ReferenceEquals(PredictorOperationCapture.ActiveBlitzTransform(player), screen);
        string source = obtain?.Relic.Id.Entry ?? (run.CurrentRoom as EventRoom)?.LocalMutableEvent.Id.Entry ?? "";
        // A known event can still lack a trustworthy branch observation;
        // Prepare must fail closed before the native lazy display is evaluated.
        bool supported = obtain != null ? TransformSelectionForecast.SupportsRelicPicker(source) :
            merchant || TransformSelectionForecast.HasRandomEventTransform(source);
        if (!supported) return false;
        if (owner.GetNodeOrNull<PolicyObserver>("Rt2TransformPolicy") == null)
            owner.AddChild(new PolicyObserver { Name = "Rt2TransformPolicy" });
        if (InRunFeaturePreferences.CaptureOperationModes().FairOnly &&
            run.CurrentRoom is EventRoom { LocalMutableEvent: MegaCrit.Sts2.Core.Models.AncientEventModel }) return false;
        var rf = RandomForeseerCompatibility.Capture();
        string feature = merchant ? OperationPredictionCatalog.BlitzTransform : (obtain != null ? "relic:" : "event:") + source;
        bool transformEffects = InRunFeaturePreferences.GetOperationMode("extra:transform-effects") != OperationPredictionMode.Off &&
            NeowOperationHoverController.HasTransformExtras(player);
        bool chain = InRunFeaturePreferences.GetOperationMode("extra:obtain-chain") != OperationPredictionMode.Off &&
            obtain?.HasParentObtain == true;
        return OperationPredictionPolicy.Wants(InRunFeaturePreferences.GetOperationMode(feature), rf.Features.Transform(screen),
            transformEffects || chain);
    }

    private sealed partial class PolicyObserver : Node
    {
        private double _poll;
        private string? _signature;
        private RunState? _consoleChangedRun;

        public override void _EnterTree() => ConsoleActions.RunInputsChanged += OnConsoleInputsChanged;
        public override void _ExitTree() => ConsoleActions.RunInputsChanged -= OnConsoleInputsChanged;

        private void OnConsoleInputsChanged(RunState run)
        {
            if (_forecastOwner?.TryGetTarget(out var tracked) == true && ReferenceEquals(tracked, GetParent()) &&
                ReferenceEquals(OperationSurfaceHoverCapture.CurrentRun(), run)) _consoleChangedRun = run;
        }

        public override void _Process(double delta)
        {
            if (GetParent() is not NTransformPreview owner || !owner.IsVisibleInTree()) return;
            // The console can cover the picker while its selection remains
            // pending. Rebuild once when that same native owner is shown again.
            if (_consoleChangedRun is { } changed && CurrentSelection(owner) is { } selection)
            {
                _consoleChangedRun = null;
                if (ReferenceEquals(selection.Run, changed)) RefreshCurrent(PredictionEnabled);
                return;
            }
            if ((_poll -= delta) > 0) return;
            _poll = .5;
            string signature = RandomForeseerCompatibility.Capture().Signature;
            if (_signature != null && _signature != signature) RefreshCurrent(PredictionEnabled);
            _signature = signature;
        }
    }

    internal static void ShowUnavailable(NTransformPreview owner)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        _forecastOwner = new(owner);
        owner.Uninitialize();
        var after = PredictorOperationCapture.Read<Control>(owner, "_after");
        foreach (Node child in after.GetChildren())
            if (child is CanvasItem item) item.Hide();
        after.AddChild(new Label
        {
            Text = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode).Get("operation.transformUnavailable"),
            Position = new Vector2(80, -80), CustomMinimumSize = new Vector2(350, 80),
            MouseFilter = Control.MouseFilterEnum.Ignore, FocusMode = Control.FocusModeEnum.None
        });
    }

    // Called before native Initialize materializes its lazy transformation list.
    // Only this display argument changes: the selector's callback, selected
    // cards, completion result and real transformation remain owned by vanilla.
    internal static ImmutableDictionary<int, string> Prepare(NTransformPreview owner, ref IEnumerable<CardTransformation> transformations)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        _forecastOwner = new(owner);
        if (CurrentSelection(owner) is not { } selection)
            throw new InvalidOperationException("TransformConfirmationNativeSelectionChanged");
        var (screen, run, player) = selection;
        var selected = PredictorOperationCapture.Read<IEnumerable<CardModel>>(screen, "_selectedCards").ToArray();
        if (selected.Length == 0 || selected.Any(card => !player.Deck.Cards.Any(deck => ReferenceEquals(deck, card))))
            throw new InvalidOperationException("TransformConfirmationSelectedCardsInvalid");
        string version = ModRuntime.Snapshot.Detection.NormalizedVersion;
        var snapshot = PredictorOperationCapture.CaptureSelection(run, version,
            screen, NGame.Instance, out string selectionStamp, out bool direct);
        if (TransformSelectionForecast.Source(snapshot) == null)
            throw new InvalidOperationException("TransformConfirmationSupportedSourceNotCaptured");
        var ids = selected.Select(PredictorLiveRunCapture.Id).ToImmutableArray();
        var forecasts = TransformSelectionForecast.Build(snapshot, ids);
        var byId = forecasts.ToDictionary(item => item.OriginalId);
        var replacements = new CardTransformation[selected.Length];
        var labels = ImmutableDictionary.CreateBuilder<int, string>();
        string unavailable = JsonUiTextProvider.CreateUi13(UiLanguagePreferences.LanguageCode).Get("operation.transformUnavailable");
        for (int slot = 0; slot < selected.Length; slot++)
        {
            var original = selected[slot];
            // A non-null placeholder prevents vanilla's random demo. The postfix
            // replaces just this slot with text before the frame is presented.
            var display = original;
            if (!byId.TryGetValue(ids[slot], out var forecast)) labels[slot] = unavailable;
            else
            {
                try { display = OperationPreviewCardModel.Create(forecast.Card); }
                catch (Exception error)
                {
                    RuntimeLog.Fault("operationUiFailed=true;stage=transformCard;slot=" + slot, error);
                    try { labels[slot] = OperationNativeCardDisplay.CardName(forecast.Card); }
                    catch (Exception nameError)
                    {
                        RuntimeLog.Fault("operationUiFailed=true;stage=transformCardName;slot=" + slot, nameError);
                        labels[slot] = forecast.Card.Key.Entry;
                    }
                }
            }
            replacements[slot] = new(original, display);
        }
        // Display reconstruction executes native upgrade/enchantment methods.
        // Keep the complete post-reconstruction check: main-thread synchronous
        // execution alone does not establish that these cannot re-enter hooks.
        bool current = CurrentSelection(owner) == selection && (direct
            ? selectionStamp == PredictorOperationCapture.DirectTransformObservationStamp(snapshot, run, screen)
            : PredictorOperationCapture.IsCurrentSelection(snapshot, run, version, NGame.Instance));
        if (!current) throw new InvalidOperationException("TransformConfirmationSnapshotChanged");
        transformations = replacements;
        return labels.ToImmutable();
    }

    internal static void ShowSlotLabels(NTransformPreview owner, ImmutableDictionary<int, string> labels)
    {
        var after = PredictorOperationCapture.Read<Control>(owner, "_after");
        var holders = after.GetChildren().OfType<Control>().Where(child => !child.IsQueuedForDeletion()).ToArray();
        foreach (var (slot, label) in labels)
        {
            var holder = holders[slot];
            holder.Hide();
            after.AddChild(new Label
            {
                Text = label, HorizontalAlignment = HorizontalAlignment.Center,
                Position = holder.Position - new Vector2(125, 20), CustomMinimumSize = new Vector2(250, 40),
                MouseFilter = Control.MouseFilterEnum.Ignore, FocusMode = Control.FocusModeEnum.None
            });
        }
    }
}
