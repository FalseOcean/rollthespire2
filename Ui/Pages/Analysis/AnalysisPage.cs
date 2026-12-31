using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Effects.Coverage;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Analysis;

/// <summary>
/// Player-facing Seed Report. Prediction semantics remain owned by the existing
/// SeedPredictionDocument; this page only owns Predictor context editing, report grouping,
/// Act navigation, and presentation.
/// </summary>
internal sealed partial class AnalysisPage : MarginContainer, IAppPage, IResponsiveAppPage
{
    private readonly ModRuntimeSnapshot _runtime;
    private readonly IGameIconResolver _icons;
    private readonly AnchoredTooltipHost _tooltipHost;
    private readonly AnalysisRequestBar _requestBar;
    private readonly Control _openingDonors = new() { Visible = false };
    private readonly NeowChoiceStrip _neowChoiceStrip;
    private readonly NeowChoiceDetailPanel _neowChoiceDetail;
    private AncientOptionConditionProfile _ancientPremises = AncientOptionConditionProfile.BroadDefault;
    private IUiTextProvider? _uiText;
    private IGameContentNameResolver? _contentNames;
    private SeedAnalysisViewModel? _viewModel;
    private ModelKey _selectedNeowRelicKey;
    private string _preferredOpeningRouteId = string.Empty;
    private int? _preferredOpeningChoiceSlotIndex;
    private string _preferredRewardRouteGroupId = string.Empty;
    private bool _openingPreselectionProvided;
    private bool _openingDetailsCollapsed;

    public AnalysisPage(
        ModRuntimeSnapshot runtime,
        IGameIconResolver icons,
        ICharacterPoolIconProvider characterPoolIcons,
        IReadOnlyList<ModelKey> characterKeys,
        AnchoredTooltipHost tooltipHost)
    {
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _tooltipHost = tooltipHost ?? throw new ArgumentNullException(nameof(tooltipHost));
        _tooltipHost.EnergyCharacter = () => _wbPage == 3 && _shopSection == ShopSection.PartyChest
            ? null : LastRequest?.Character.CharacterKey;
        UiTooltip.AttachScope(this, _tooltipHost);
        _runtime = runtime;
        Theme = MainPanelTheme.Create();
        _partyCharacters = characterKeys.ToArray();
        PageKey = AppPageKey.Analysis;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        string initialSeed = runtime.Profile.ProfileId == RuntimeProfileId.Stable107
            ? "H0T0Z0S23C" : "VADSEV23455G";
        _requestBar = new AnalysisRequestBar(initialSeed, runtime.Profile, characterPoolIcons, characterKeys,
            runtime.Compatibility.UsesLegacyPartyPickupOrder);
        AddChild(_requestBar);
        _requestBar.BindSeedLayout();
        AddChild(_openingDonors);
        _neowChoiceStrip = new NeowChoiceStrip(icons);
        _neowChoiceDetail = new NeowChoiceDetailPanel(icons);
        _openingDonors.AddChild(_neowChoiceStrip);
        _openingDonors.AddChild(_neowChoiceDetail);

        _requestBar.SubmitRequested += SubmitSeedDraft;
        _requestBar.ContextChanged += SubmitReactiveDraft;
        _requestBar.CopySeedRequested += seed => CopySeedRequested?.Invoke(seed);
        _requestBar.RandomSeedRequested += () =>
        {
            ClearFeedbackSource();
            ClearResultNavigation();
            RandomSeedRequested?.Invoke();
        };
        _neowChoiceStrip.SelectionRequested += ApplyOpeningSelection;
        BuildWorkbench(characterKeys);
        _requestBar.InvalidSeedEdited += text =>
        {
            ClearFeedbackSource();
            ClearResultNavigation();
            ClearWorkbenchResults(string.IsNullOrWhiteSpace(text) ? "" : "predictor.invalid_seed");
        };
        _requestBar.CommittedSeedRestored += () =>
        {
            ClearFeedbackSource();
            ClearResultNavigation();
            if (LastDocument?.CanonicalSeed == _requestBar.CommittedSeed) ReformatDocumentOnly();
            else SubmitSeedDraft(CurrentReactiveDraft);
        };
        _mapWorkspace = new MapWorkspace();
        _mapWorkspace.Closed += () => { EndMapWitness(); _workbenchRoot!.Show(); };
        _mapWorkspace.ActRequested += LoadMapAct;
        _mapWorkspace.RouteAdoptionRequested += AdoptMapWitness;
        AddChild(_mapWorkspace);
        VisibilityChanged += () =>
        {
            if (!IsVisibleInTree()) { ResetMaps(); ClosePartyConfiguration(); }
            else if (_liveJuzuPreview.HasValue)
            {
                _liveJuzuPreview = null;
                RefreshUnknownRoomPreview();
            }
        };
        TreeExiting += ResetMaps;
        ShowEmpty();
    }

    public event Action<AnalysisRequestDraft>? AnalyzeRequested;
    public event Action<string>? CopySeedRequested;
    public event Action? RandomSeedRequested;
    public event Action<AnalysisRequestDraft, string, int?, string>? PredictorContextChanged;
    internal event Action<int>? OpeningExplicitlySelected;
    internal event Action<int>? PartyPlayerSelected
    {
        add => _requestBar.PartyPlayerSelected += value;
        remove => _requestBar.PartyPlayerSelected -= value;
    }
    internal event Action<bool>? PartyModeSelected
    {
        add => _requestBar.PartyModeSelected += value;
        remove => _requestBar.PartyModeSelected -= value;
    }
    internal void ConfigureParty(int count) => _requestBar.ConfigureParty(count);
    internal void SetCapturedRunParty(int count)
    {
        _capturedRunParty = count > 0;
        _requestBar.SetCapturedRunParty(count);
        RefreshFavoriteSeed();
    }
    internal event Action? PartyConfigurationRequested
    {
        add => _requestBar.PartyConfigurationRequested += value;
        remove => _requestBar.PartyConfigurationRequested -= value;
    }

    public AppPageKey PageKey { get; }
    public Control View => this;
    public SeedPredictionRequest? LastRequest { get; private set; }
    public SeedPredictionFacts? LastFacts { get; private set; }
    public SeedPredictionDocument? LastDocument { get; private set; }
    public AnalysisRequestDraft CurrentDraft => _requestBar.CurrentDraft with { AncientOptionConditions = _ancientPremises };
    public AnalysisRequestDraft CurrentReactiveDraft => _requestBar.CurrentReactiveDraft with { AncientOptionConditions = _ancientPremises };
    public string PreferredOpeningRouteId => _preferredOpeningRouteId;
    public int? PreferredOpeningChoiceSlotIndex => _preferredOpeningChoiceSlotIndex;
    public string PreferredRewardRouteGroupId => _preferredRewardRouteGroupId;
    public bool? CurrentUnlockState => _requestBar.AllCharacterCardPoolsUnlocked;

    public string Text(string key) => _uiText?.Get(key) ?? key;

    public void ApplyLocalization(IUiTextProvider uiText, IGameContentNameResolver contentNames)
    {
        if (_contentNames?.LanguageCode != contentNames.LanguageCode) _markedPrices.Clear();
        _uiText = uiText;
        _contentNames = contentNames;
        _requestBar.ApplyLocalization(uiText, contentNames, uiText.Get(Ui1TextKey.MissingIconTooltip));
        RefreshEnvironmentPicker();
        _neowChoiceDetail.ApplyLocalization(uiText);
        _mapWorkspace.ApplyLocalization(uiText);
        RefreshWorkbenchLabels();

        if (_workbenchRoot is not null && !_wbHasResult)
        {
            ClearWorkbenchResults(_wbStatusKey);
            return;
        }

        if (LastDocument is null)
        {
            ShowEmpty();
        }
        else
        {
            ReformatDocumentOnly();
            RuntimeLog.Detail($"ui1LanguageReformatted=true;requestId={LastDocument.Context.RequestId.Serialized};language={contentNames.LanguageCode}");
        }
    }

    public void ApplyDisplayMode(AppDisplayMode mode)
    {
        // Ordinary Predictor presentation intentionally no longer exposes the historical
        // module diagnostic mode. Operational logs keep diagnostic evidence.
        _ = mode;
    }

    public void SetCompact(bool compact) { }

    public void SetSeedText(string seed, bool commit = false)
    {
        if (!_openingFeedbackSource) ClearFeedbackSource();
        ClearResultNavigation();
        _requestBar.SetSeedText(seed, commit);
        _requestBar.FitSeedText();
    }

    private bool _switchingResultSeed;

    internal void WithAdjacentSeed(string seed, Action predict)
    {
        // Only a player's manual assumption follows the next seed. An
        // automatic premise belongs to the query that supplied it.
        bool keepJuzu = _searchGoals.Unknown is null ? UsesJuzuInPreview : _unknownJuzuOverride == true;
        SetSeedText(seed, commit: true);
        if (keepJuzu) _offlineJuzuPreviewSeed = CurrentDraft.RawSeed;
        _openingPreselectionProvided = true;
        _switchingResultSeed = true;
        try { predict(); }
        finally { _switchingResultSeed = false; }
    }

    internal void SetResultNavigation(int index, int count, Action<int>? openIndex) =>
        _requestBar.SetResultNavigation(index, count, _liveRunPremises is null ? openIndex : null);

    private void ClearResultNavigation() => SetResultNavigation(0, 0, null);

    /// <summary>
    /// Restores the last-known Predictor unlock summary for UI continuity only.
    /// Runtime prediction still captures fresh immutable authority before analysis.
    /// </summary>
    public void SetUnlockState(bool? allCharacterCardPoolsUnlocked) =>
        _requestBar.SetUnlockState(allCharacterCardPoolsUnlocked);

    public void SetPredictorContext(
        ModelKey characterKey,
        int ascension,
        int playersCount,
        int playerSlotIndex,
        AncientOptionConditionProfile ancientConditions,
        string preferredOpeningRouteId,
        int? preferredOpeningChoiceSlotIndex,
        string preferredRewardRouteGroupId,
        bool notify)
    {
        _requestBar.SetContext(characterKey, ascension, playersCount, playerSlotIndex, notify: false);
        _ancientPremises = ancientConditions;
        _preferredOpeningRouteId = preferredOpeningRouteId?.Trim() ?? string.Empty;
        _preferredOpeningChoiceSlotIndex = preferredOpeningChoiceSlotIndex;
        _openingPreselectionProvided = _preferredOpeningChoiceSlotIndex.HasValue || !string.IsNullOrWhiteSpace(_preferredOpeningRouteId);
        // Reward route is a derived compatibility mirror. Persisted legacy reward-group
        // state is never allowed to choose an Opening branch.
        _ = preferredRewardRouteGroupId;
        _preferredRewardRouteGroupId = string.Empty;
        if (notify)
        {
            SubmitReactiveDraft(CurrentReactiveDraft);
        }
    }

    public void ShowLoading(AnalysisRequestDraft draft)
    {
        ClearWorkbenchResults(Ui1TextKey.Analyzing);
        ResetMaps();
        _requestBar.SetBusy(true);
    }

    public void ShowRequestError(SeedPredictionRequestError error)
    {
        ShowAnalysisFailure(UiTextKey.RequestError(error));
    }

    public void ShowUnhandledError() => ShowAnalysisFailure(Ui1TextKey.AnalysisFailed);

    internal void ShowAnalysisFailure(string key)
    {
        ForgetAnalysisResult();
        ClearWorkbenchResults(key);
        _requestBar.SetBusy(false);
    }

    public void ShowFacts(
        SeedPredictionRequest request,
        SeedPredictionFacts facts,
        MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState? eventUnlocks = null) =>
        ShowFacts(request, facts, eventUnlocks, null);

    internal void ShowFacts(SeedPredictionRequest request, SeedPredictionFacts facts,
        MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState? eventUnlocks, Core.Authority.OrderedPartyAuthority? openingParty)
    {
        if (!ReferenceEquals(LastRequest, request) || !ReferenceEquals(LastFacts, facts))
            ClearWorkbenchProjections();
        // Copy the same player's unlock context used for this prediction. Never
        // substitute the local profile when inspecting another seat/favorite.
        _eventTransformUnlocks = UsesOrdinaryEnvironment || eventUnlocks is null ? null :
            MegaCrit.Sts2.Core.Unlocks.UnlockState.FromSerializable(LobbyUnlockReadout.Copy(eventUnlocks));
        BindRouteContext(request, facts.CanonicalSeed, eventUnlocks);
        bool isNewAnalysisContext = LastRequest is null || LastRequest.RequestId != request.RequestId;
        if (isNewAnalysisContext)
        {
            ResetMaps();
            _openingDetailsCollapsed = false;
        }
        if (isNewAnalysisContext && !_openingPreselectionProvided)
        {
            _selectedNeowRelicKey = default;
            _preferredOpeningRouteId = string.Empty;
            _preferredOpeningChoiceSlotIndex = null;
            _preferredRewardRouteGroupId = string.Empty;
        }
        _openingPreselectionProvided = false;
        LastRequest = request;
        LastFacts = facts;
        _unknownRunCount = openingParty?.World.EncounterNumberOfRuns ?? request.Authority.WorldAuthority?.EncounterNumberOfRuns;
        BindSearchGoals();
        ResetRewardPreview(request);
        _customOpening = ProjectCustomOpening(request, facts.CanonicalSeed, openingParty);
        if (_liveRunPremises is null && _offlineJuzuPreviewSeed != facts.CanonicalSeed)
            _offlineJuzuPreviewSeed = null;
        LastDocument = SeedPredictionDocument.FromFacts(facts);
        PrecomputeAncientPremises(request, facts);
        string committedSeed = string.IsNullOrWhiteSpace(facts.CanonicalSeed)
            ? request.OriginalSeed
            : facts.CanonicalSeed;
        _requestBar.CommitSeed(committedSeed);
        _requestBar.FitSeedText();
        _requestBar.SetContext(
            request.Character.CharacterKey,
            request.Ascension,
            request.PlayersCount,
            request.PlayerSlotIndex,
            notify: false);
        _requestBar.SetUnlockState(request.Authority.AllCharacterCardPoolsUnlocked);
        _ancientPremises = request.AncientOptionConditions;
        _requestBar.SetBusy(false);
        ReformatDocumentOnly();
        PredictorContextChanged?.Invoke(CurrentReactiveDraft, _preferredOpeningRouteId, _preferredOpeningChoiceSlotIndex, _preferredRewardRouteGroupId);
    }

    public void ShowEmpty()
    {
        ClearWorkbenchResults("");
    }

    private void ForgetAnalysisResult()
    {
        LastFacts = null;
        LastRequest = null;
        LastDocument = null;
        _viewModel = null;
    }

    private void ReformatDocumentOnly()
    {
        if (LastDocument is null || _uiText is null || _contentNames is null) return;

        _viewModel = SeedAnalysisPresentationBuilder.Build(LastDocument, _uiText, _contentNames, false);
        // A later Act may be the first visible result. Use the same branch for
        // transformations, the favorite and the eventual Act 1 presentation.
        if (_customOpening is null) ReconcileOpeningSelection();
        _wbHasResult = true;
        RenderWorkbench();
    }

    // Presentation-only observations share the captured seed but have separate
    // inputs. A projection failure leaves only that observation unavailable.
    private T? ObservePreview<T>(string stage, Func<T?> observe)
    {
        try { return observe(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            FeedbackAction?.Invoke(stage, LastRequest?.RequestId.Serialized ?? "", new { Error = ex.ToString() }, true);
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex, "AnalysisPreviewFailed",
                nameof(AnalysisPage), stage, "issues.prediction_failed",
                correlationId: $"request={LastRequest?.RequestId.Serialized};seed={LastFacts?.CanonicalSeed}");
            return default;
        }
    }

    private Beta111ShopColorlessProjection? BuildMerchantColorlessProjection()
    {
        if (!_merchantProjectionReady)
        {
            _merchantProjection = ProjectMerchantColorlessCards(null);
            _merchantProjectionReady = _merchantProjection is not null;
        }
        return _merchantProjection;
    }

    private Beta111ShopColorlessProjection? ProjectMerchantColorlessCards(Core.World.Snapshots.Beta109RngStateSnapshot? shops)
    {
        if (LastRequest?.Authority.ProfileId != RuntimeProfileId.Beta111 ||
            !TryGetProjectionRoot(out ulong rootHash))
            return null;
        return ObservePreview("ShopColorlessCards", () =>
        {
            var captured = LastRequest.Authority;
            var observed = Beta111NormalMerchantColorlessSequenceProjector.Project(rootHash,
                Beta111MerchantColorlessAuthority.From(captured), ShopPreviewCount, shops);
            if (observed.Precision != PredictionPrecision.Unknown ||
                !Beta111MerchantColorlessAuthority.TryAssumeStandardRules(captured, out var merchantEffects, out var assumptions))
                return observed;
            var modeled = Beta111NormalMerchantColorlessSequenceProjector.Project(rootHash,
                Beta111MerchantColorlessAuthority.From(captured.WithEffectAuthority(merchantEffects)),
                ShopPreviewCount, shops);
            return modeled.Merchants.Count == 0 ? modeled : modeled with
            {
                Precision = PredictionPrecision.Partial,
                ReplayAssumption = assumptions
            };
        }) ?? Beta111ShopColorlessProjection.Unknown("MerchantColorlessProjectionFailed");
    }

    private Beta111EventResultProjection? BuildEventResultProjection()
    {
        if (_eventProjectionReady) return _eventProjection;
        if (LastRequest?.Authority.ProfileId != RuntimeProfileId.Beta111 ||
            !TryGetProjectionRoot(out ulong rootHash))
            return null;
        _eventProjection = ObservePreview("EventOptionResults", () => Beta111EventResultProjector.Project(
            rootHash,
            LastRequest.PlayerSlotIndex,
            Beta111EventResultAuthority.From(LastRequest.Authority)));
        _eventProjectionReady = true;
        return _eventProjection;
    }

    private bool TryGetProjectionRoot(out ulong rootHash)
    {
        rootHash = 0UL;
        if (LastRequest is null) return false;
        if (LastRequest.TrustedRootHashInput is { } trusted)
        {
            rootHash = trusted.RootHash;
            return true;
        }

        string canonicalSeed = LastFacts is not null && !string.IsNullOrWhiteSpace(LastFacts.CanonicalSeed)
            ? LastFacts.CanonicalSeed
            : LastRequest.OriginalSeed;
        IRuntimeProfile profile = LastRequest.Authority.ProfileId == RuntimeProfileId.Beta111
            ? Beta111Profile.Instance
            : _runtime.Profile;
        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(profile, canonicalSeed, out string normalized, out _)) return false;
        rootHash = profile.ComputeRootSeed(normalized);
        return true;
    }


    internal Core.Neow.NeowChoiceResult? DefaultPartyOpening(Core.Authority.RuntimeContextAuthoritySnapshot authority,
        IReadOnlyList<Core.Neow.NeowChoiceResult> choices)
    {
        // Resolve before advancing the next seat's shared streams.
        var curse = choices.FirstOrDefault(choice => authority.NeowPreparation.EligibleCurses.Contains(choice.RelicKey));
        return curse is not null && NeowPredictedResultPresentationPolicy.PreferForPreview(authority,
            SeedAnalysisPresentationBuilder.BuildChoice(curse, _uiText!, _contentNames!, false))
            ? curse : choices.FirstOrDefault();
    }

    private void ReconcileOpeningSelection()
    {
        if (_viewModel is null || _viewModel.NeowChoices.Count == 0)
        {
            _selectedNeowRelicKey = default;
            if (_viewModel?.NeowIdentityStatus != RolltheSpire2.Core.World.SeedDomainEvaluationStatus.Evaluated) return;
            _preferredOpeningRouteId = string.Empty;
            _preferredOpeningChoiceSlotIndex = null;
            _preferredRewardRouteGroupId = string.Empty;
            return;
        }

        OpeningRoutePresentationViewModel? selectedRoute = FindOpeningRoute(
            _preferredOpeningRouteId,
            _preferredOpeningChoiceSlotIndex);

        NeowChoiceViewModel? selectedChoice = _preferredOpeningChoiceSlotIndex.HasValue
            ? _viewModel.NeowChoices.FirstOrDefault(choice => choice.SlotIndex == _preferredOpeningChoiceSlotIndex.Value)
            : _selectedNeowRelicKey.IsValid
                ? _viewModel.NeowChoices.FirstOrDefault(choice => choice.RelicKey == _selectedNeowRelicKey)
                : null;

        // A missing projection is not permission to replace a frozen requested route.
        if (selectedRoute is null && !string.IsNullOrWhiteSpace(_preferredOpeningRouteId) &&
            (LastFacts?.ModelAssumptions.ContainsKey(SeedPredictionDomainSelection.Neow) == true ||
             _viewModel.NeowIdentityStatus != RolltheSpire2.Core.World.SeedDomainEvaluationStatus.Evaluated ||
             selectedChoice?.ProductRelevantProjectionPrecision is PredictionPrecision.Unknown or PredictionPrecision.Unsupported))
        {
            _selectedNeowRelicKey = selectedChoice?.RelicKey ?? default;
            return;
        }

        // Only choose a default when neither a restored route nor a seat/choice was supplied.
        if (selectedRoute is null && selectedChoice is null)
        {
            selectedChoice = _viewModel.NeowChoices.FirstOrDefault(choice =>
                NeowPredictedResultPresentationPolicy.PreferForPreview(LastRequest!.Authority, choice))
                ?? _viewModel.NeowChoices.MinBy(choice => choice.SlotIndex);
            _selectedNeowRelicKey = selectedChoice?.RelicKey ?? default;
        }

        if (selectedRoute is null && selectedChoice is not null)
        {
            selectedRoute = ResolveUniqueSelectableRoute(selectedChoice);
            if (selectedRoute is null)
            {
                selectedRoute = selectedChoice.OpeningRoutes
                    .OrderBy(route => route.RouteOrder)
                    .ThenBy(route => route.RouteId, StringComparer.Ordinal)
                    .FirstOrDefault();
            }
        }

        if (selectedRoute is not null)
        {
            _preferredOpeningRouteId = selectedRoute.RouteId;
            _selectedNeowRelicKey = selectedRoute.RootRelicKey;
            _preferredOpeningChoiceSlotIndex = _viewModel.NeowChoices
                .FirstOrDefault(choice => choice.RelicKey == selectedRoute.RootRelicKey &&
                                          choice.OpeningRoutes.Any(route => ReferenceEquals(route, selectedRoute)))?.SlotIndex;
            _preferredRewardRouteGroupId = FindRewardRouteGroupId(selectedRoute);
            return;
        }

        // No route is available in this projection. Keep the selected identity for the
        // effect panel, but clear derived continuation state so rewards fail closed.
        _preferredOpeningRouteId = string.Empty;
        _preferredOpeningChoiceSlotIndex = selectedChoice?.SlotIndex;
        _preferredRewardRouteGroupId = string.Empty;
    }

    private void ApplyOpeningSelection(ModelKey rootRelicKey, string openingRouteId)
    {
        if (_viewModel is null)
        {
            return;
        }

        NeowChoiceViewModel? choice = _viewModel.NeowChoices
            .FirstOrDefault(candidate => candidate.RelicKey == rootRelicKey);
        if (choice is null)
        {
            return;
        }

        _openingDetailsCollapsed = false;
        if (_preferredOpeningChoiceSlotIndex != choice.SlotIndex || _preferredOpeningRouteId != openingRouteId)
            _pandoraCountOverride = null;
        _selectedNeowRelicKey = rootRelicKey;
        _preferredOpeningChoiceSlotIndex = choice.SlotIndex;
        _openingPreselectionProvided = false;
        OpeningRoutePresentationViewModel? requestedRoute = choice.OpeningRoutes
            .FirstOrDefault(route => string.Equals(
                route.RouteId,
                openingRouteId?.Trim() ?? string.Empty,
                StringComparison.Ordinal));

        if (requestedRoute is null)
        {
            requestedRoute = ResolveUniqueSelectableRoute(choice);
            // Information prediction always has a concrete displayed default in a party.
            if (CurrentReactiveDraft.PlayersCount > 1)
                requestedRoute ??= choice.OpeningRoutes.OrderBy(route => route.RouteOrder)
                    .ThenBy(route => route.RouteId, StringComparer.Ordinal).FirstOrDefault();
        }

        if (requestedRoute is null)
        {
            // Split/indeterminate Bones primary cannot become a fake route selection.
            _preferredOpeningRouteId = string.Empty;
            _preferredRewardRouteGroupId = string.Empty;
        }
        else
        {
            _preferredOpeningRouteId = requestedRoute.RouteId;
            _preferredRewardRouteGroupId = FindRewardRouteGroupId(requestedRoute);
        }

        ObserveAction("ChooseOpening", new { CurrentReactiveDraft.PlayerSlotIndex, rootRelicKey,
            RequestedRoute = openingRouteId, SelectedRoute = _preferredOpeningRouteId,
            Choice = _preferredOpeningChoiceSlotIndex, RewardGroup = _preferredRewardRouteGroupId });
        OpeningExplicitlySelected?.Invoke(CurrentReactiveDraft.PlayerSlotIndex);
        _requestBar.SetCurrentPartyOpeningChoice(_contentNames!.Resolve(rootRelicKey, GameContentKind.Relic));
        PredictorContextChanged?.Invoke(
            CurrentReactiveDraft,
            _preferredOpeningRouteId,
            _preferredOpeningChoiceSlotIndex,
            _preferredRewardRouteGroupId);
        // Selection reads another route from the same immutable document.
        RenderWorkbench();
    }

    private static OpeningRoutePresentationViewModel? ResolveUniqueSelectableRoute(NeowChoiceViewModel choice)
    {
        if (!NeowChoiceStrip.IsBonesPrimarySelectable(choice))
        {
            return null;
        }

        if (choice.BonesOutcome is { OutcomeGroups.Count: 1 } bones)
        {
            string representativeRouteId = bones.OutcomeGroups[0].RepresentativeRouteId;
            return choice.OpeningRoutes.FirstOrDefault(route =>
                       string.Equals(route.RouteId, representativeRouteId, StringComparison.Ordinal))
                   ?? choice.OpeningRoutes.OrderBy(route => route.RouteOrder).FirstOrDefault();
        }

        return choice.OpeningRoutes.OrderBy(route => route.RouteOrder).FirstOrDefault();
    }

    private OpeningRoutePresentationViewModel? FindOpeningRoute(string? routeId, int? choiceSlotIndex)
    {
        if (_viewModel is null || string.IsNullOrWhiteSpace(routeId))
        {
            return null;
        }

        IEnumerable<NeowChoiceViewModel> choices = choiceSlotIndex.HasValue
            ? _viewModel.NeowChoices.Where(choice => choice.SlotIndex == choiceSlotIndex.Value)
            : _viewModel.NeowChoices;
        return choices
            .SelectMany(choice => choice.OpeningRoutes)
            .FirstOrDefault(route => string.Equals(route.RouteId, routeId, StringComparison.Ordinal));
    }

    private string FindRewardRouteGroupId(OpeningRoutePresentationViewModel? openingRoute)
    {
        if (_viewModel is null || openingRoute is null || string.IsNullOrWhiteSpace(openingRoute.RouteId))
        {
            return string.Empty;
        }

        // NormalCombatRewardSequencePredictor prefixes each already-produced opening
        // continuation with `choice.{slot}.` so route IDs remain globally unique across
        // the three Neow choices. The Neow presentation intentionally keeps the original
        // canonical route ID from the choice-local continuation. Match those two immutable
        // identities here instead of requiring string equality between the two projections.
        return _viewModel.NormalCombatRewardDomain.Items
            .FirstOrDefault(group => group.EquivalentRouteBindings.Any(binding =>
                binding.RootRelicKey == openingRoute.RootRelicKey &&
                RewardBindingMatchesOpeningRoute(binding.RouteId, openingRoute.RouteId)))?
            .RouteGroupId ?? string.Empty;
    }

    private static bool RewardBindingMatchesOpeningRoute(string rewardBindingRouteId, string openingRouteId)
    {
        if (string.Equals(rewardBindingRouteId, openingRouteId, StringComparison.Ordinal))
        {
            return true;
        }

        const string prefix = "choice.";
        if (!rewardBindingRouteId.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        // Expected Reward projection shape: choice.{slot}.{original opening route ID}.
        int originalRouteSeparator = rewardBindingRouteId.IndexOf('.', prefix.Length);
        if (originalRouteSeparator < 0 || originalRouteSeparator + 1 >= rewardBindingRouteId.Length)
        {
            return false;
        }

        return string.Equals(
            rewardBindingRouteId[(originalRouteSeparator + 1)..],
            openingRouteId,
            StringComparison.Ordinal);
    }

    private void SubmitSeedDraft(AnalysisRequestDraft requestBarDraft)
    {
        // AnalysisRequestBar emits only after the active runtime profile has accepted
        // a complete legal Seed. Intermediate edit states never reach prediction.
        ClearFeedbackSource();
        ClearResultNavigation();
        AnalysisRequestDraft draft = requestBarDraft with { AncientOptionConditions = _ancientPremises };
        SubmitDraft(draft);
    }

    private void SubmitReactiveDraft(AnalysisRequestDraft requestBarDraft)
    {
        AnalysisRequestDraft draft = requestBarDraft with { AncientOptionConditions = _ancientPremises };
        PredictorContextChanged?.Invoke(draft, _preferredOpeningRouteId, _preferredOpeningChoiceSlotIndex, _preferredRewardRouteGroupId);
        if (!_requestBar.HasValidVisibleSeed)
        {
            ForgetAnalysisResult();
            return;
        }
        SubmitDraft(draft);
    }

    private void SubmitDraft(AnalysisRequestDraft draft)
    {
        if (!draft.CharacterKey.IsValid)
        {
            ShowRequestError(SeedPredictionRequestError.MissingCharacter);
            return;
        }
        AnalyzeRequested?.Invoke(draft);
    }

}
