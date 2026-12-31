using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Compatibility.ModPrediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation;
using RolltheSpire2.Ui.Settings;
using System.Diagnostics;

namespace RolltheSpire2.Ui.InRunOperations;

// A native hover owns a detached query; only main-thread verified results publish.
internal sealed partial class NeowOperationHoverController : Control
{
    internal const string NodeName = "RolltheSpire2_OperationHover";
    private enum Kind { Ancient, Event, Shop, ModOperation, Rest, RewardAlternative, Reward, Potion, CardTarget, HeldRelic }
    private sealed record Request(Kind Kind, ModelKey Source, long Id = 0, int Slot = 0,
        string Option = "", long? Wing = null, PredictorRestAction Rest = default,
        PredictorOperationPotionSource? PotionSource = null, IModOperationPrediction? Mod = null);
    private static NeowOperationHoverController? _active;
    private static WeakReference<Control>? _focusedOwner;
    private static string _focusedVersion = "";
    private sealed class RoyaltiesHypothesis { internal bool Played; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MegaCrit.Sts2.Core.Events.EventOption, RoyaltiesHypothesis>
        RoyaltiesChoices = new();
    private bool _swallowRightRelease;

    static NeowOperationHoverController()
    {
        InRunFeaturePreferences.OperationChanged += ApplyFeaturePreference;
        InRunFeaturePreferences.OperationPolicyChanged += ApplyOperationPolicy;
    }

    private static void ApplyFeaturePreference(bool enabled)
    {
        try
        {
            RuntimeSnapshotThreadGuard.RequireMainThread();
            if (!enabled)
            {
                if (_active != null && IsInstanceValid(_active)) _active.Clear();
            }
            else if (_focusedOwner?.TryGetTarget(out var owner) == true && IsInstanceValid(owner))
                Focus(owner, _focusedVersion);
        }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=featurePreference", error); }
    }
    private Control? _owner;
    private Control? _nativeTextTip;
    private Vector2 _nativeTextTipPosition;
    private RunState? _run;
    private Request? _request;
    private string _version = "";
    private PredictorOperationSnapshot? _snapshot;
    internal static readonly bool TraceCardHover = System.Environment.GetEnvironmentVariable("RT2_TRACE_CARD_HOVER") == "1";
    private string? _stamp;
    private PredictorOperationPotionObservation? _potionObservation;
    private HeldRelicOperationResult? _heldRelicProgress;
    private HeldRelicOperationObservation? _heldRelicObservation;
    private RestDigOperationObservation? _restDigObservation;
    private PredictorOperationCapture.EventHoverSource? _eventHoverSource;
    private CancellationTokenSource? _cancellation;
    private Task<OperationPreview>? _work;
    // One detached, successful answer. The native target, ordered selection,
    // live inputs and display policy must all agree on a later focus.
    private sealed record PublishedAnswer(Request Request, string Fingerprint, bool Royalties,
        OperationDemand Demand, OperationPreview Preview);
    private PublishedAnswer? _lastAnswer;
    private bool _playRoyalties;
    private NeowOperationOverlay? _view;
    private OperationPreview? _preparedPreview;
    private ulong? _viewLayoutFrame;
    private sealed record Placement(Rect2 Viewport, Rect2? NativeTip, Vector2 Summary, List<Rect2> Occupied, Vector2 Shift);
    private Placement? _placement;
    private readonly OperationCardDisplayReuse _cardDisplays = new();
    private double _poll;
    private bool _captureQueued, _showingMainThreadFailure;
    private NDeckTransformSelectScreen? _directTransformSelector;
    internal sealed class HoverTiming
    {
        public double CaptureMs, InitialObservationMs, WorkerMs, PublishCaptureMs, RenderMs, PlacementMs;
        public double PollObservationMs;
        public int PollCount;
        public PredictorOperationCapture.CaptureTiming Capture = new(), Publication = new();
    }
    private HoverTiming _timing = new();
    private static double Elapsed(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    internal static void ObserveGridFocus(NGridCardHolder owner)
    {
        if (!InRunFeaturePreferences.OperationPredictionEnabled) return;
        bool admitted = OperationSurfaceHoverCapture.TryCardTarget(owner, out var run, out long cardId, out string reason);
        bool active = _active != null && IsInstanceValid(_active) && ReferenceEquals(_active._owner, owner);
        RuntimeLog.Info("operationCardHover=true;stage=native-grid-focus;admitted=" + admitted + ";reason=" + reason +
            ";card=" + owner.CardModel?.Id + ";cardId=" + cardId + ";deckCount=" + (run == null ? null : LocalContext.GetMe(run)?.Deck.Cards.Count) +
            ";baseFocusActive=" + active + ";topOverlay=" + NOverlayStack.Instance?.Peek()?.GetType().Name +
            ";mapOpen=" + (NMapScreen.Instance?.IsOpen == true) + ";capstone=" + (NCapstoneContainer.Instance?.InUse == true) +
            ";modal=" + NModalContainer.Instance?.OpenModal?.GetType().Name);
    }

    internal static void Focus(Control owner, string version)
    {
        RuntimeSnapshotThreadGuard.BindCurrentThread();
        _focusedOwner = new(owner); _focusedVersion = version;
        Activate(owner, version);
    }

    private static void Activate(Control owner, string version)
    {
        if (!InRunFeaturePreferences.OperationPredictionEnabled) return;
        if (!TryCurrent(owner, version, out var run, out var request)) return;
        if (TraceCardHover && request?.Kind == Kind.CardTarget) RuntimeLog.Info("operationCardHover=true;stage=base-focus;cardId=" + request.Id);
        if (_active != null && IsInstanceValid(_active) && ReferenceEquals(_active._owner, owner) && _active._request == request) return;
        if (NGame.Instance?.HoverTipsContainer is not { } parent) return;
        var controller = parent.GetNodeOrNull<NeowOperationHoverController>(NodeName);
        if (controller == null)
        {
            controller = new() { Name = NodeName, MouseFilter = MouseFilterEnum.Ignore, FocusMode = FocusModeEnum.None };
            parent.AddChild(controller);
        }
        if (_active != null && IsInstanceValid(_active) && !ReferenceEquals(_active, controller)) _active.Clear();
        _active = controller; controller.Clear();
        controller._owner = owner; controller._run = run; controller._request = request; controller._version = version;
        controller._captureQueued = true; controller._poll = .5; controller.SetProcess(true);
    }

    internal static void Leave(Control owner)
    {
        if (_focusedOwner?.TryGetTarget(out var focused) == true && ReferenceEquals(focused, owner)) _focusedOwner = null;
        if (_active != null && IsInstanceValid(_active) && ReferenceEquals(_active._owner, owner)) _active.Clear();
    }

    private static bool TryCurrent(Control owner, string version, out RunState? run, out Request? request)
    {
        run = null; request = null;
        if (!IsInstanceValid(owner) || !owner.IsInsideTree() || !owner.IsVisibleInTree() || owner.IsQueuedForDeletion()) return false;
        if (ModOperationPredictions.Match(owner) is { } mod)
        {
            run = mod.Run; request = new(Kind.ModOperation, mod.Source, mod.Identity, Mod: mod.Capability); return true;
        }
        switch (owner)
        {
            case NEventOptionButton button:
                if (!OperationSurfaceHoverCapture.TryEvent(button, out var actual, out var ev, out var option)) return false;
                if (ev is AncientEventModel)
                {
                    if (option.Relic == null || option.Relic.Id.Entry is "ROYAL_STAMP" or "PAELS_LEGION" or "PRECARIOUS_SHEARS" ||
                        ev.Id.Entry == "NEOW" && option.Relic.Id.Entry == "SILKEN_TRESS") return false;
                    if (!OperationSurfaceHoverCapture.MayDisplayRelicObtain(option.Relic)) return false;
                    request = new(Kind.Ancient, PredictorLiveRunCapture.Key(option.Relic), PredictorLiveRunCapture.Id(option));
                }
                else
                {
                    if (!PredictorOperationEventCapture.Supports(ev)) return false;
                    var eventOption = PredictorOperationEventCapture.Option(ev, option);
                    if (!OperationSurfaceHoverCapture.EventMayDisplay(ev, eventOption,
                        RuntimeVersionCompatibility.Resolve(version).SemanticProfileId == RngSemanticProfileId.Modern113)) return false;
                    request = new(Kind.Event, PredictorLiveRunCapture.Key(ev),
                        Id: ev.Id.Entry == "THE_FUTURE_OF_POTIONS" ? PredictorLiveRunCapture.Id(option) : 0, Option: eventOption.Key);
                }
                run = actual; return true;
            case NMerchantSlot merchant when OperationSurfaceHoverCapture.TryShop(merchant, out run, out long entryId, out var shopSource):
                request = new(Kind.Shop, shopSource, entryId); return true;
            case NRestSiteButton rest when OperationSurfaceHoverCapture.TryRest(rest, out run, out var action):
                request = new(Kind.Rest, new("RELIC", action == PredictorRestAction.Dig ? "SHOVEL" : "DREAM_CATCHER"),
                    PredictorLiveRunCapture.Id(rest.Option), Rest: action); return true;
            case NCardRewardAlternativeButton alternative when OperationSurfaceHoverCapture.TryRewardAlternative(alternative, out run,
                out long rewardId, out string optionId, out long? wingId):
                request = new(Kind.RewardAlternative, default, rewardId, Option: optionId, Wing: wingId); return true;
            case NRewardButton reward when OperationSurfaceHoverCapture.TryReward(reward, out run, out long actualReward, out var rewardSource):
                request = new(Kind.Reward, rewardSource, actualReward); return true;
            case NRewardButton reward when OperationSurfaceHoverCapture.TryPotionReward(reward, out run, out var offeredPotion):
                request = new(Kind.Potion, offeredPotion!.Potion.Key, PotionSource: offeredPotion); return true;
            case NPotionHolder potion when OperationSurfaceHoverCapture.TryPotion(potion, out run, out var potionSource):
                request = new(Kind.Potion, potionSource!.Potion.Key, PotionSource: potionSource); return true;
            case NRelicInventoryHolder holder when OperationSurfaceHoverCapture.TryHeldRelic(holder, out run, out var relic):
                request = new(Kind.HeldRelic, PredictorLiveRunCapture.Key(relic!), PredictorLiveRunCapture.Id(relic!)); return true;
            case NCardHolder card when OperationSurfaceHoverCapture.TryCardTarget(card, out run, out long cardId):
                request = new(Kind.CardTarget, default, cardId); return true;
            default: return false;
        }
    }

    public override void _Ready() => SetProcess(false);

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse) return;
        if (!mouse.Pressed)
        {
            if (_swallowRightRelease) { _swallowRightRelease = false; GetViewport().SetInputAsHandled(); }
            return;
        }
        if (_owner is NRelicInventoryHolder holder && holder.GetGlobalRect().HasPoint(GetGlobalMousePosition()) &&
            OperationSurfaceHoverCapture.TryHeldRelic(holder, out _, out var held) && held?.Id.Entry == "DELICATE_FROND" &&
            InRunFeaturePreferences.OperationPredictionEnabled &&
            !InRunFeaturePreferences.CaptureOperationModes().FairOnly &&
            InRunFeaturePreferences.GetOperationMode("relic:DELICATE_FROND") != OperationPredictionMode.Off)
        {
            try
            {
                const string id = "extra:frond-belt";
                var mode = InRunFeaturePreferences.GetOperationMode(id) == OperationPredictionMode.Off
                    ? OperationPredictionMode.Auto : OperationPredictionMode.Off;
                RolltheSpire2.Ui.Workspace.SearchWorkspace.Open(OS.GetUserDataDir()).SetOperationPredictionMode(id, mode);
                _swallowRightRelease = true;
                GetViewport().SetInputAsHandled();
            }
            catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=toggleFrondBelt", error); }
            return;
        }
        if (_owner is not NEventOptionButton button || !button.GetGlobalRect().HasPoint(GetGlobalMousePosition()) ||
            !TryCurrent(button, _version, out var run, out var request) || request?.Kind != Kind.Event ||
            !InRunFeaturePreferences.OperationPredictionEnabled) return;
        try
        {
            // Eligibility is already public on the actual option and deck.
            // The refreshed prediction captures once after changing this input.
            if (!OperationPreviewEligibility.RoyaltiesBattleOption(request.Source.Entry, request.Option) ||
                InRunFeaturePreferences.GetOperationMode("event:" + request.Source.Entry) == OperationPredictionMode.Off ||
                InRunFeaturePreferences.GetOperationMode("extra:event-combat") == OperationPredictionMode.Off ||
                LocalContext.GetMe(run!)?.Deck.Cards.Any(card => card.Id.Entry == "ROYALTIES") != true) return;
            var choice = RoyaltiesChoices.GetOrCreateValue(button.Option);
            choice.Played = !choice.Played;
            _swallowRightRelease = true;
            GetViewport().SetInputAsHandled();
            QueueRefresh();
        }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=royaltiesHypothesis", error); }
    }
    public override void _Process(double delta)
    {
        bool ownerConfirmed = false;
        try
        {
            if (!InRunFeaturePreferences.OperationPredictionEnabled) { Clear(); return; }
            if (_owner == null || !TryCurrent(_owner, _version, out var run, out var request) || !ReferenceEquals(run, _run) || request != _request ||
                _request?.Kind is not (Kind.Potion or Kind.HeldRelic) &&
                    (NCapstoneContainer.Instance?.InUse == true || NMapScreen.Instance?.IsOpen == true) ||
                NModalContainer.Instance?.OpenModal != null)
            {
                if (TraceCardHover && _request?.Kind == Kind.CardTarget)
                {
                    string reason = "OwnerMissing";
                    if (_owner is NCardHolder card) OperationSurfaceHoverCapture.TryCardTarget(card, out _, out _, out reason);
                    RuntimeLog.Info("operationCardHover=true;stage=clear;admission=" + reason +
                        ";mapOpen=" + (NMapScreen.Instance?.IsOpen == true) + ";capstone=" + (NCapstoneContainer.Instance?.InUse == true) +
                        ";modal=" + NModalContainer.Instance?.OpenModal?.GetType().Name);
                }
                Clear(); return;
            }
            ownerConfirmed = true;
            if (_showingMainThreadFailure)
            {
                PositionView();
                return;
            }
            if ((_policyPoll -= delta) <= 0)
            {
                _policyPoll = .5;
                var currentDemand = CaptureDemand();
                if (_demand == null || !_demand.SamePolicy(currentDemand)) QueueRefresh();
            }
            if (_captureQueued) BeginPrediction();
            if (_work is { IsCompleted: true } work)
            {
                _work = null;
                if (work.IsCanceled || work.IsFaulted) { HideView(); return; }
                var preview = work.Result;
                if (!NeowOperationOverlay.HasVisibleContent(preview))
                {
                    RecordFeedback("Empty", preview);
                    // No result is being published, so another complete capture
                    // cannot make this empty view safer. Keep observing changing
                    // inputs: an empty upgrade pool can later gain a target.
                    HideView();
                    _poll = .5;
                    if (TraceCardHover && _request?.Kind == Kind.CardTarget) LogTiming("empty");
                    return;
                }
                long rendering = Stopwatch.GetTimestamp();
                PrepareView(preview);
                _timing.RenderMs = Elapsed(rendering);
                if (!_view!.HasPendingCardFaces) PublishPreparedView();
                return;
            }
            if (_view is { HasPendingCardFaces: true } pending)
            {
                long rendering = Stopwatch.GetTimestamp();
                pending.BuildCardFaceBatch();
                _timing.RenderMs += Elapsed(rendering);
                if (!pending.HasPendingCardFaces) PublishPreparedView();
                return;
            }
            if (_preparedPreview != null)
            {
                PublishPreparedView();
                return;
            }
            // A pending worker cannot publish without the check above. Reading
            // the same scene while it computes would only duplicate that work.
            if (!_captureQueued && _work == null && _stamp != null && (_poll -= delta) <= 0)
            {
                _poll = .5;
                long checking = Stopwatch.GetTimestamp();
                string? current = TryObserveScopedOperation(null, out var stamp) ? stamp :
                    PredictorOperationCapture.ObservationStamp(_run!, _snapshot!.Context.Catalog!, NGame.Instance,
                        _snapshot.Context.VersionResolution.SemanticProfileId, (_snapshot.Scene as PredictorOperationShopScene)?.HoveredEntryId);
                _timing.PollObservationMs += Elapsed(checking); _timing.PollCount++;
                if (TraceCardHover && _request?.Kind == Kind.CardTarget && _timing.PollCount == 1) LogTiming("first-poll");
                if (current != _stamp) { QueueRefresh(); return; }
            }
            if (_view != null) PositionView();
        }
        catch (Exception error)
        {
            RuntimeLog.Fault("operationUiFailed=true;stage=main-thread-capture-or-publication;source=" + _request?.Source, error);
            RecordFeedback("Failed", _preparedPreview, error);
            if (_snapshot != null && _demand?.PublicSacrificeProgress is { } progress)
            {
                PrepareSacrificeProgress(progress);
                return;
            }
            if (ownerConfirmed && !_showingMainThreadFailure && _request is { } failedRequest)
            {
                try
                {
                    QueueRefresh();
                    _captureQueued = false;
                    _showingMainThreadFailure = true;
                    // The current native owner can display the failure even
                    // though there is no trustworthy result to publish.
                    PrepareView(new(failedRequest.Source, [], [], false, [], [])
                    { Faults = [new("MainThreadCaptureOrPublication", [], error)] });
                    _preparedPreview = null;
                    return;
                }
                catch (Exception displayError)
                {
                    RuntimeLog.Fault("operationUiFailed=true;stage=main-thread-failure-display;source=" + failedRequest.Source, displayError);
                }
            }
            Clear();
        }
    }

    private void PublishPreparedView()
    {
        // Keep the preview transparent until Godot has laid it out. Check the
        // current policy and game inputs on the frame that can actually show it.
        if (_viewLayoutFrame == Engine.GetProcessFrames())
        {
            PositionView();
            return;
        }
        long checking = Stopwatch.GetTimestamp();
        bool fresh = _demand is { } demand && demand.SamePolicy(CaptureDemand()) &&
            (demand.PublicSacrificeProgress != null && _snapshot == null || CurrentOperationInputs());
        _timing.PublishCaptureMs = Elapsed(checking);
        if (!fresh) { QueueRefresh(); return; }
        if (_snapshot != null && _request is { Kind: Kind.Event or Kind.CardTarget } request &&
            _preparedPreview is { Faults.IsEmpty: true } answer && !answer.Branches.Any(branch => branch.Faulted))
            _lastAnswer = new(request, _snapshot.Fingerprint, _playRoyalties, _demand!, answer);
        if (TraceCardHover && _request?.Kind == Kind.CardTarget && _preparedPreview is { } preview)
            RuntimeLog.Info("operationCardHover=true;stage=publication;visibleContent=true;paths=" +
                preview.Branches.Sum(branch => branch.PathsExamined) + ";faults=" + preview.Faults.Length);
        _poll = _policyPoll = .5;
        long placement = Stopwatch.GetTimestamp();
        PositionView(); _timing.PlacementMs = Elapsed(placement);
        RecordFeedback(_view?.Visible == true ? "Published" : "NoVisibleArea", _preparedPreview);
        _preparedPreview = null;
        if (TraceCardHover && (_request?.Kind == Kind.CardTarget || _request?.Source.Entry == "THE_FUTURE_OF_POTIONS")) LogTiming("published");
    }

    private bool CurrentOperationInputs()
    {
        if (TryObserveScopedOperation(_timing.Publication, out var stamp)) return stamp == _stamp;
        return _snapshot != null && (_request?.Kind == Kind.CardTarget && _owner is NCardHolder holder &&
            PredictorOperationCapture.TransformSelector(holder) != null
            ? PredictorOperationCapture.IsCurrentSelection(_snapshot, _run!, _version, NGame.Instance, _timing.Publication)
            : PredictorOperationCapture.IsCurrent(_snapshot, _run!, _version, NGame.Instance, _timing.Publication));
    }

    // A scoped observation with unavailable inputs is stale. An operation
    // captured in full instead uses its full/selection publication check.
    private bool TryObserveScopedOperation(PredictorOperationCapture.CaptureTiming? timing, out string? stamp)
    {
        if (_request?.Kind == Kind.ModOperation) stamp = ModOperationObservationStamp();
        else if (_request is { Kind: Kind.Ancient, Source.Entry: "FUR_COAT" })
            stamp = FurCoatPreview.Read(_run!, _version)?.Stamp;
        else if (_eventHoverSource is { } source) stamp = PredictorOperationCapture.EventHoverObservationStamp(_run!, source, timing);
        else if (_restDigObservation != null)
        {
            stamp = CurrentRestDig()?.Stamp;
            if (timing == null && _restDigObservation.ObtainIssue != null && stamp == _restDigObservation.Stamp)
            {
                try
                {
                    PredictorOperationCapture.Capture(_run!, _version, NGame.Instance);
                    stamp += ":obtain-ready";
                }
                catch (Exception error) when (error is not OperationCanceledException) { }
            }
        }
        else if (_directTransformSelector != null)
            stamp = PredictorOperationCapture.DirectTransformObservationStamp(_snapshot!, _run!, _directTransformSelector);
        else if (_request is { Kind: Kind.HeldRelic, Source.Entry: "DELICATE_FROND" })
            stamp = CurrentFrond().Stamp;
        else if (_heldRelicProgress != null) stamp = PredictorLiveRunCapture.FishingRodProgress(_run!, _request!.Id).Stamp;
        else if (_heldRelicObservation is { } held)
        {
            try { stamp = PredictorLiveRunCapture.HeldRelicObservationStamp(_run!, held); }
            catch (Exception error) when (error is not OperationCanceledException && _request!.Source.Entry == "FISHING_ROD")
            { stamp = PredictorLiveRunCapture.FishingRodProgress(_run!, held.RelicId).Stamp; }
        }
        else if (_potionObservation is { } potion)
            stamp = PredictorOperationPotionTargetCapture.ObservationStamp(_run!, potion.Context.Operation!.PlayerId, potion.Source, _demand!.Potion.IncludeOrder);
        else { stamp = null; return false; }
        return true;
    }

    private RestDigOperationObservation? CurrentRestDig()
    {
        try { return PredictorOperationCapture.CapturePassiveDig(_run!, _request!.Id, NGame.Instance, includeActive: true); }
        catch (Exception error)
        {
            RuntimeLog.WarnException("operationDigIdentityCaptureFailed=true;fullCaptureAvailable=true;option=" + _request?.Id, error);
            return null;
        }
    }

    private void BeginPrediction()
    {
        if (!InRunFeaturePreferences.OperationPredictionEnabled) { Clear(); return; }
        _timing = new(); var timing = _timing;
        _captureQueued = false;
        _demand = CaptureDemand(); _policyPoll = .5;
        var demand = _demand;
        if (!demand.MayPredict) { HideView(); return; }
        if (demand.PublicSacrificeProgress is { } progress && !demand.Surface.IncludeRewardAlternative &&
            !demand.Surface.IncludeRewardSequence && !demand.Surface.IncludeConditionalRestock && !demand.Surface.IncludeRestockWhetstone)
        {
            // Only a public Wing counter remains visible. Its value is part of
            // the lightweight demand observation; no RNG snapshot is needed.
            PrepareSacrificeProgress(progress);
            return;
        }
        var request = _request!;
        long capture = Stopwatch.GetTimestamp();
        if (request is { Kind: Kind.Ancient, Source.Entry: "FUR_COAT" })
        {
            var coat = FurCoatPreview.Read(_run!, _version);
            if (coat == null) { HideView(); return; }
            _stamp = coat.Stamp;
            PrepareView(coat.Summary(request.Source));
            return;
        }
        if (request.Kind == Kind.ModOperation)
        {
            if (!CaptureModOperation()) return;
            timing.CaptureMs = Elapsed(capture);
        }
        else if (request.Kind == Kind.Potion)
        {
            ulong recipient = request.PotionSource!.Aim?.Recipient ?? LocalContext.GetMe(_run!)!.NetId;
            _potionObservation = PredictorOperationPotionTargetCapture.CaptureLive(_run!, recipient,
                _version, request.PotionSource!, _potionObservation, demand.Potion.IncludeOrder);
            _snapshot = null;
            _stamp = _potionObservation.Stamp;
            timing.CaptureMs = Elapsed(capture);
        }
        else if (request is { Kind: Kind.HeldRelic, Source.Entry: "DELICATE_FROND" })
        {
            var forecast = CurrentFrond();
            _stamp = forecast.Stamp;
            if (forecast.Error != null) RuntimeLog.Fault("operationPredictionFailed=true;stage=heldFrond;source=" + request.Id, forecast.Error);
            PrepareView(HeldRelicOperationPreview.Frond(request.Source, forecast));
            return;
        }
        else if (request.Kind == Kind.HeldRelic)
        {
            _heldRelicProgress = null;
            try
            {
                _heldRelicObservation = PredictorLiveRunCapture.CaptureHeldRelic(_run!, _version, request.Id, _heldRelicObservation);
                _stamp = _heldRelicObservation.Stamp;
            }
            catch (Exception error) when (error is not OperationCanceledException && request.Source.Entry == "FISHING_ROD")
            {
                var rodTiming = PredictorLiveRunCapture.FishingRodProgress(_run!, request.Id);
                if (rodTiming.Combat == HeldRelicCombat.Transition) throw;
                _heldRelicObservation = null;
                _heldRelicProgress = new([], rodTiming.Remaining,
                    rodTiming.Remaining == 1 && rodTiming.Combat == HeldRelicCombat.Monster, TargetIssue: error);
                _stamp = rodTiming.Stamp;
            }
            timing.CaptureMs = Elapsed(capture);
        }
        else if (request is { Kind: Kind.Rest, Rest: PredictorRestAction.Dig } &&
            CurrentRestDig() is { } dig)
        {
            if (dig.MayHaveObtain)
            {
                try
                {
                    _snapshot = PredictorOperationCapture.Capture(_run!, _version, NGame.Instance, out _stamp, timing.Capture);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    _restDigObservation = dig with { ObtainIssue = error };
                    _stamp = dig.Stamp;
                }
            }
            else
            {
                _restDigObservation = dig;
                _stamp = dig.Stamp;
            }
            timing.CaptureMs = Elapsed(capture);
        }
        else
        {
            _directTransformSelector = null;
            var selector = request.Kind == Kind.CardTarget && _owner is NCardHolder holder
                ? PredictorOperationCapture.TransformSelector(holder) : null;
            bool scopedEvent = (selector != null || request.Source.Entry == "THE_FUTURE_OF_POTIONS") &&
                PredictorOperationCapture.TryCaptureEventHover(_run!, _version, selector,
                    out _eventHoverSource, out _snapshot, out _stamp, timing.Capture);
            if (!scopedEvent && selector != null)
            {
                _snapshot = PredictorOperationCapture.CaptureSelection(_run!, _version, selector, NGame.Instance,
                    out var stamp, out bool direct, timing.Capture);
                _stamp = stamp;
                if (direct) _directTransformSelector = selector;
            }
            else if (!scopedEvent)
            {
                try { _snapshot = PredictorOperationCapture.Capture(_run!, _version, NGame.Instance, out _stamp, timing.Capture,
                    request.Kind == Kind.Shop ? request.Id : null); }
                catch (Exception error) when (error is not OperationCanceledException && demand.PublicSacrificeProgress.HasValue)
                {
                    RuntimeLog.WarnException("operationSacrificeCaptureFailed=true;reward=" + request.Id, error);
                    PrepareSacrificeProgress(demand.PublicSacrificeProgress.Value);
                    return;
                }
            }
            timing.CaptureMs = Elapsed(capture);
        }
        var snapshot = _snapshot;
        var potionObservation = _potionObservation;
        var heldRelicProgress = _heldRelicProgress;
        var heldRelicObservation = _heldRelicObservation;
        var modSnapshot = _modSnapshot;
        var restDigObservation = _restDigObservation;
        string? fingerprint = modSnapshot?.Fingerprint ?? snapshot?.Fingerprint ?? heldRelicObservation?.Stamp ?? restDigObservation?.Stamp;
        bool playRoyalties = _playRoyalties = _owner is NEventOptionButton eventButton &&
            RoyaltiesChoices.TryGetValue(eventButton.Option, out var hypothesis) && hypothesis.Played;
        if (_lastAnswer is { } last && _snapshot != null && last.Request == request &&
            last.Fingerprint == _snapshot.Fingerprint && last.Royalties == playRoyalties && last.Demand.SamePolicy(demand))
        {
            _work = Task.FromResult(last.Preview);
            return;
        }
        if (TraceCardHover && request.Kind == Kind.CardTarget) RuntimeLog.Info("operationCardHover=true;stage=capture;scene=" + snapshot?.Scene.GetType().Name +
            ";selected=" + snapshot?.SelectedCardIds.Length + ";deckCount=" + snapshot?.State.Deck.Length + ";fingerprint=" + snapshot?.Fingerprint);
        _cancellation = new(); var token = _cancellation.Token;
        _work = Task.Run(() =>
        {
            long calculating = Stopwatch.GetTimestamp();
            try
            {
                var result = request.Kind switch
                {
                    Kind.Ancient => RelicOperationPreview.Build(snapshot!, request.Id, token, demand.IncludeChain),
                    Kind.Event => EventOperationPreview.Build(snapshot!, request.Option, token, playRoyalties,
                        demand.IncludeEventContinuation, demand.IncludeEventCombat),
                    Kind.Shop => SurfaceOperationPreview.BuildShop(snapshot!, request.Id, token, demand.Surface),
                    Kind.ModOperation => modSnapshot!.Predict(token),
                    Kind.Rest when restDigObservation != null => OperationForecastProjection.Project(
                        SurfaceOperationForecast.BuildPassiveDig(restDigObservation.Relic, restDigObservation.ObtainIssue)),
                    Kind.Rest => SurfaceOperationPreview.BuildRest(snapshot!, request.Rest, token, demand.Surface),
                    Kind.RewardAlternative => SurfaceOperationPreview.BuildRewardAlternative(snapshot!, request.Id, request.Option, request.Wing, token, demand.Surface),
                    Kind.Reward => RelicOperationPreview.Build(snapshot!, [new TakeReward(request.Id)], request.Source, token, demand.IncludeChain),
                    Kind.Potion => PotionOperationPreview.Build(potionObservation!, token, demand.Potion),
                    Kind.HeldRelic when heldRelicProgress != null => HeldRelicOperationPreview.Build(request.Source, heldRelicProgress),
                    Kind.HeldRelic => HeldRelicOperationPreview.Build(request.Source, heldRelicObservation!),
                    Kind.CardTarget => CardTargetOperationPreview.Build(snapshot!, request.Id, token,
                        demand.IncludeEventContinuation, demand.IncludeEventCombat),
                    _ => throw new InvalidOperationException("OperationHoverKindMissing")
                };
                result = OperationPredictionPolicy.Filter(result, demand);
                foreach (var failure in result.Faults)
                    RuntimeLog.Fault("operationPredictionFailed=true;stage=" + failure.Stage + ";source=" + request.Source +
                        ";fingerprint=" + fingerprint + ";inputs=" + string.Join(" -> ", failure.InputPath), failure.Exception);
                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                RuntimeLog.Fault("operationPredictionFailed=true;stage=detached-projection;source=" + request.Source +
                    ";fingerprint=" + fingerprint, error);
                return new OperationPreview(request.Source, [], [], false, [], [])
                    { Faults = [new("DetachedProjection", [], error)],
                        Notices = demand.PublicSacrificeProgress is { } known ? ["RewardSacrificeProgress:" + known] : [] };
            }
            finally { timing.WorkerMs = Elapsed(calculating); }
        }, token);
        _ = _work.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void LogTiming(string phase) => RuntimeLog.Info("operationCardHover=true;stage=timing;phase=" + phase +
        ";captureMs=" + _timing.CaptureMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        CapturePhases("capture", _timing.Capture) + CapturePhases("publish", _timing.Publication) +
        ";initialStampMs=" + _timing.InitialObservationMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";workerMs=" + _timing.WorkerMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";publishCaptureMs=" + _timing.PublishCaptureMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";nativeViewMs=" + _timing.RenderMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";placementMs=" + _timing.PlacementMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";nativeCardCreateMs=" + (_view?.NativeCardCreateMilliseconds ?? 0).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";nativeCardReadyMs=" + (_view?.NativeCardReadyMilliseconds ?? 0).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";nativeCardCount=" + (_view?.NativeCardCount ?? 0) +
        ";nativeCardReused=" + (_view?.NativeCardReuseCount ?? 0) +
        ";pollStampMs=" + _timing.PollObservationMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";publicationValidation=" + (_eventHoverSource != null ? "EventHoverInputs" :
            _directTransformSelector != null ? "DirectAstrolabeDynamicStamp" :
            _timing.Publication.SelectionCatalogReuses > 0 ? "RecheckedSelectionCatalog" :
            _timing.Publication.SelectionCatalogDigestReuses > 0 ? "RecheckedSelectionDigest" : "FullCapture") +
        ";pollCount=" + _timing.PollCount);

    private static string CapturePhases(string prefix, PredictorOperationCapture.CaptureTiming timing) =>
        ";" + prefix + "NativeStampMs=" + timing.NativeStampMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";" + prefix + "CatalogMs=" + timing.CatalogMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";" + prefix + "CompleteCatalogMs=" + timing.CompleteCatalogMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";" + prefix + "HashMs=" + timing.HashMs.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        ";" + prefix + "AllocatedBytes=" + timing.AllocatedBytes +
        ";" + prefix + "PoolReads=" + timing.PoolReads + ";" + prefix + "PoolReuses=" + timing.PoolReuses +
        ";" + prefix + "PoolProjectionReuses=" + timing.PoolProjectionReuses +
        ";" + prefix + "CatalogLevelReads=" + timing.CatalogLevelReads +
        ";" + prefix + "CatalogLevelReuses=" + timing.CatalogLevelReuses +
        ";" + prefix + "SnapshotReuses=" + timing.SnapshotReuses +
        ";" + prefix + "FullCaptures=" + timing.FullCaptures +
        ";" + prefix + "ScopedEventCaptures=" + timing.ScopedEventCaptures +
        ";" + prefix + "DirectPoolReads=" + timing.DirectPoolReads +
        ";" + prefix + "ContentObservationReads=" + timing.ContentObservationReads;

    private void QueueRefresh()
    {
        _showingMainThreadFailure = false;
        _cancellation?.Cancel(); _cancellation?.Dispose(); _cancellation = null; _work = null;
        _snapshot = null; _modSnapshot = null; _stamp = null; _directTransformSelector = null; _eventHoverSource = null; _restDigObservation = null; HideView(); _captureQueued = true;
    }

    private void PositionView()
    {
        if (_view == null || _owner == null || _view.HasPendingCardFaces) return;
        var viewport = GetViewportRect();
        // Card and merchant holders are centered on their visible hitbox;
        // their nominal root rectangle is not the region the player operates.
        var anchor = _owner switch
        {
            NMerchantSlot slot => slot.Hitbox.GetGlobalRect(),
            NCardHolder card => card.Hitbox.GetGlobalRect(),
            _ => _owner.GetGlobalRect()
        };
        var occupied = new List<Rect2> { anchor };
        if (_owner is NCardRewardAlternativeButton && NOverlayStack.Instance?.Peek() is NCardRewardSelectionScreen screen)
        {
            if (screen.GetNodeOrNull<Control>("UI/CardRow") is { } cardRow)
                occupied.AddRange(cardRow.GetChildren().OfType<NGridCardHolder>()
                    .Where(holder => holder.IsVisibleInTree()).Select(holder => holder.Hitbox.GetGlobalRect()));
            occupied.AddRange(_owner.GetParent().GetChildren().OfType<NCardRewardAlternativeButton>()
                .Where(button => button != _owner && button.IsVisibleInTree()).Select(button => button.GetGlobalRect()));
        }
        RestoreNativeTip();
        var nativeTipSet = NGame.Instance?.HoverTipsContainer?.GetChildren().OfType<NHoverTipSet>()
            .FirstOrDefault(t => ReferenceEquals(PredictorOperationCapture.ReadNullable(t, "_owner"), _owner));
        var nativeTip = nativeTipSet?.GetNodeOrNull<Control>("textHoverTipContainer");
        if (nativeTipSet?.GetNodeOrNull<Control>("cardHoverTipContainer") is { } nativeCards &&
            nativeCards.IsVisibleInTree() && nativeCards.Size.X > 0 && nativeCards.Size.Y > 0)
            occupied.Add(nativeCards.GetGlobalRect());
        Rect2? nativeTipRect = null;
        if (nativeTip is { } tip && tip.IsVisibleInTree() && tip.Size.X > 0 && tip.Size.Y > 0)
        {
            _nativeTextTip = tip; _nativeTextTipPosition = tip.Position;
            nativeTipRect = tip.GetGlobalRect();
        }
        _view.MatchCourierTooltip(nativeTipRect.HasValue ? nativeTip : null);
        if (NRun.Instance?.GlobalUi is { } global)
        {
            if (global.TopBar is { } top && top.IsVisibleInTree())
                foreach (string name in new[] { "BgImage", "LeftAlignedStuff", "RightAlignedStuff" })
                    if (top.GetNodeOrNull<Control>(name) is { } part && part.IsVisibleInTree()) occupied.Add(part.GetGlobalRect());
            if (global.RelicInventory is { } relics)
                occupied.AddRange(relics.RelicNodes.Where(c => c.IsVisibleInTree()).Select(c => c.GetGlobalRect()));
        }
        // This view's card groups are immutable after its last face is built.
        // Keep tracking native motion and delayed text wrapping, but do not
        // measure every card dock and arrange every node on each idle frame.
        var summary = _view.SummaryDesiredSize;
        if (_placement is { } last && last.Viewport == viewport && last.NativeTip == nativeTipRect &&
            last.Summary == summary && last.Occupied.SequenceEqual(occupied))
        {
            if (_nativeTextTip != null && last.Shift != Vector2.Zero) _nativeTextTip.GlobalPosition += last.Shift;
            return;
        }
        _placement = null;
        if (_view.PlanPotionGroupRegions(viewport, anchor, occupied, nativeTipRect, out var groupSummary) is { } potionRegions)
        {
            _view.SetLayout(groupSummary, viewport, potionRegions);
            if (_viewLayoutFrame == Engine.GetProcessFrames()) return;
            _viewLayoutFrame = null;
            _view.Modulate = Colors.White; _view.Show();
            _placement = new(viewport, nativeTipRect, summary, occupied, Vector2.Zero);
            return;
        }
        var areas = _view.PlanNativeHuntAreas(viewport, anchor, occupied, nativeTipRect) ??
            NeowHoverPlacement.Plan(viewport, anchor, [anchor], occupied,
            summary, _view.CardsDesiredSize, _view.IsBones, _view.CardsSizeForWidth, nativeTipRect, _view.HasHuntTree);
        if (areas.Summary.Size.X <= 0 && areas.Cards.Size.X <= 0) { _view.Hide(); return; }
        _view.SetLayout(areas.Summary, areas.Cards);
        // Wrapped containers need a visible-tree layout pass; hiding the tree
        // postpones that pass until Show and merely delays the same jump.
        // Prepare transparently before exposing its height or moving native text.
        if (_viewLayoutFrame == Engine.GetProcessFrames()) return;
        _viewLayoutFrame = null;
        if (_nativeTextTip != null) _nativeTextTip.GlobalPosition += areas.NativeTipShift;
        _view.Modulate = Colors.White; _view.Show();
        _placement = new(viewport, nativeTipRect, summary, occupied, areas.NativeTipShift);
    }

    private void HideView()
    {
        RestoreNativeTip();
        _preparedPreview = null;
        _placement = null;
        _viewLayoutFrame = null;
        if (_view == null) return;
        if (IsInstanceValid(_view)) { _view.Hide(); _view.ReleaseCardDisplays(); RemoveChild(_view); _view.QueueFree(); }
        _view = null;
    }
    private void PrepareSacrificeProgress(int progress)
    {
        _snapshot = null;
        _stamp = null;
        PrepareView(new(new("RELIC", "PAELS_WING"), [], [], false, [], [])
        { OptionKey = "SACRIFICE", Notices = ["RewardSacrificeProgress:" + progress] });
    }

    private void PrepareView(OperationPreview preview)
    {
        HideView();
        _view = new() { Modulate = new Color(1, 1, 1, 0), StageCardFaces = _request != null };
        _view.UseCardDisplays(_cardDisplays);
        if (_request?.Kind == Kind.HeldRelic && _owner is NRelicInventoryHolder { Relic.Model: { } held })
            preview = preview with { Heading = held.Title.GetFormattedText() };
        if (_request?.PotionSource?.Aim is { } aim && _potionObservation?.Context.Operation is { } op &&
            _run!.Players[op.PlayerSlot] is { } player && player.NetId == aim.Recipient &&
            _owner is NPotionHolder { Potion.Model: { } bottle })
            preview = preview with { Heading = $"P{op.PlayerSlot + 1} · {player.Character.Title.GetFormattedText()} · {bottle.Title.GetFormattedText()}" };
        AddChild(_view); _view.SetPreview(preview);
        _preparedPreview = preview;
        _viewLayoutFrame = _view.SummaryDesiredSize.Y > 0 ? Engine.GetProcessFrames() : null;
    }
    private FrondPotionForecast CurrentFrond() => FrondPotionForecast.Capture(_run!, LocalContext.GetMe(_run!)!, includeDiscards: true,
        refillRoute: InRunFeaturePreferences.GetOperationMode("extra:brew-route") != OperationPredictionMode.Off);

    private void RestoreNativeTip()
    {
        if (_nativeTextTip != null && IsInstanceValid(_nativeTextTip)) _nativeTextTip.Position = _nativeTextTipPosition;
        _nativeTextTip = null;
    }
    private void Clear()
    {
        _showingMainThreadFailure = false;
        _cancellation?.Cancel(); _cancellation?.Dispose(); _cancellation = null; _work = null;
        _snapshot = null; _modSnapshot = null; _stamp = null; _directTransformSelector = null; _eventHoverSource = null; _captureQueued = false;
        _potionObservation = null; _heldRelicObservation = null; _heldRelicProgress = null; _restDigObservation = null;
        _demand = null; _policyPoll = 0;
        _owner = null; _run = null; _request = null; HideView(); SetProcess(false);
    }
    public override void _ExitTree() { Clear(); _cardDisplays.Clear(); if (ReferenceEquals(_active, this)) _active = null; }
}
