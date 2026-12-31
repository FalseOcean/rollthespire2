using Godot;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private MegaCrit.Sts2.Core.Runs.IRunState? _liveShopRun;
    private Infrastructure.Snapshots.LiveMerchantStock? _displayedShopStock;
    private LiveRunPredictionPremises? _liveRunPremises;
    private CustomRunSearchConfig? _searchRunConfiguration;
    private bool _configurationFromSearch;
    private LiveRunPredictionPremises? _searchRunPremises;
    private string? _dreadIssue;
    private IReadOnlyList<string> _progressSources = [];
    private bool HasDreadWorld => _liveRunPremises is { } live ? live.GameMode == "Dread" : _dreadIssue == "";
    private bool ShowsStandardMapReference => !HasDreadWorld && (_liveRunPremises ?? _searchRunPremises)?.IsStandardReference == true;
    private bool UsesHunterMap => AppliesMapModifier("BIG_GAME_HUNTER");

    // Both Dread and Standard generate act maps through the modifier hooks.
    // Live 0.111 runs expose Custom as a game mode.
    private bool AppliesMapModifier(string id) =>
        (_liveRunPremises ?? _searchRunPremises) is { } premises &&
        (string.Equals(premises.GameMode, "Standard", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(premises.GameMode, "Dread", StringComparison.OrdinalIgnoreCase) ||
            _liveRunPremises is { GameMode: "Custom" }) &&
        premises.Modifiers.Any(m => m.Key.Category == "MODIFIER" && m.Key.Entry == id);

    internal void SetSearchRunConfiguration(CustomRunSearchConfig? config, bool fromSearch = false,
        IReadOnlyList<string>? lobbySources = null)
    {
        if (ReferenceEquals(_searchRunConfiguration, config) && _configurationFromSearch == fromSearch &&
            lobbySources is null) return;
        bool wasHunter = UsesHunterMap;
        _searchRunConfiguration = config;
        _dreadIssue = null;
        _progressSources = lobbySources ?? [];
        _configurationFromSearch = fromSearch;
        _customOpening = null;
        _showStandardOpening = false;
        _searchRunPremises = config is null ? null : LiveRunPredictionPremises.FromSearch(config);
        if (wasHunter != UsesHunterMap) ClearOverviewMaps();
        RefreshLiveRunNotice();
    }

    private Label _liveRunNotice = null!;

    internal bool UseDreadWorld(int ascension, IReadOnlyList<RuntimeContextAuthoritySnapshot> players, IReadOnlyList<string> sources)
    {
        if (_liveRunPremises != null || _searchRunConfiguration is null) return false;
        _progressSources = sources;
        if (!DreadSearchRules.IsDread(_searchRunConfiguration)) return false;
        var rejection = DreadSearchRules.CheckSetup(_searchRunConfiguration!, players[0].VersionResolution.SemanticProfileId,
            ascension, players);
        _dreadIssue = rejection?.FailureCode ?? "";
        RefreshLiveRunNotice();
        return HasDreadWorld;
    }

    internal void SetLiveRunPredictionPremises(LiveRunPredictionPremises? premises)
    {
        bool wasLive = _liveRunPremises is not null;
        bool leavingRun = premises is null && wasLive;
        bool wasHunter = UsesHunterMap;
        bool wasDread = HasDreadWorld;
        bool hadFlight = AppliesMapModifier("FLIGHT");
        bool startedWithNeow = OverviewStartsWithNeow;
        _liveRunPremises = premises;
        RefreshEnvironmentPicker();
        bool mapChanged = wasHunter != UsesHunterMap || startedWithNeow != OverviewStartsWithNeow ||
            hadFlight != AppliesMapModifier("FLIGHT");
        if (leavingRun || mapChanged) ClearOverviewMaps();
        if (premises is not null) ClearResultNavigation();
        if (leavingRun)
        {
            _markedPrices.Clear();
            _liveShopRun = null;
            _displayedShopStock = null;
            _liveRouteKey = null;
            _liveRouteStamp = null;
            _observedNativeMap = null;
            _liveUnknownRooms = null;
            _liveJuzu = null;
            _liveJuzuPreview = null;
            _hasSpoilsCard = false;
            // ClearOverviewMaps retired both the live map and its question-mark
            // controls. Rebind the visible report to the offline seed, including
            // its own Juzu assumption and routes, before accepting further input.
            if (_wbHasResult) RenderWorkbench();
        }
        else if (wasLive && (mapChanged || wasDread != HasDreadWorld) && _wbHasResult && _wbPage is >= 0 and < 3)
            RenderWorkbench();
        RefreshLiveRunNotice();
        RefreshFavoriteSeed();
    }

    private string LiveRunNotice()
    {
        if ((_liveRunPremises ?? _searchRunPremises) is not { } premises || _uiText is null) return "";
        string WithModifiers(string title)
        {
            if (premises.Modifiers.IsEmpty) return title;
            string Name(Core.Identity.ModelKey key, GameContentKind kind) => _contentNames?.Resolve(key, kind) ?? key.Entry;
            var modifiers = premises.Modifiers.Select(m => Name(m.Key, GameContentKind.Modifier) +
                (m.Character is { } character ? " (" + Name(character, GameContentKind.Character) + ")" : ""));
            return title + " · " + string.Join(", ", modifiers);
        }
        string UnreadProgress()
        {
            var unread = LobbyUnlockReadout.SlotsWithSource(_progressSources, LobbyUnlockReadout.AssumedUnreadSlot);
            return unread.Length == 0 ? "" : " " + _uiText.Format("query.context.unread_assumed", unread);
        }
        if (string.Equals(premises.GameMode, "Dread", StringComparison.OrdinalIgnoreCase))
        {
            if (_liveRunPremises is null && _dreadIssue is { Length: > 0 } issue)
                return _uiText.Format("predictor.dread.reference", DreadSearchText.Issue(_uiText, issue) ??
                    Text("query.context.custom_unsupported")) + UnreadProgress();
            return WithModifiers(Text("query.context.base_mode.Dread")) +
                (premises.StartedWithNeow ? "" : " · " + Text("predictor.live.without_neow")) +
                (_liveRunPremises is null ? UnreadProgress() : "");
        }
        if (!premises.IsStandardReference) return Text("predictor.live.standard_current");
        string mode = premises.GameMode switch
        {
            "Standard" when premises.IsCustomGame => Text("predictor.live.mode.custom_standard"),
            "Standard" => Text("predictor.live.mode.standard"),
            "Custom" => Text("predictor.live.mode.custom"),
            "Daily" => Text("predictor.live.mode.daily"),
            "Blitz" => Text("predictor.live.mode.blitz"),
            _ => premises.GameMode
        };
        if (_liveRunPremises is null)
        {
            mode = WithModifiers(mode);
            if (!HasCustomCombatRewards) return _uiText.Format("predictor.search.standard_reference", mode);
            if (_configurationFromSearch) mode = _uiText.Format("predictor.custom.search_mode", mode);
            return _uiText.Format("predictor.custom.scope", mode) + UnreadProgress();
        }
        if (!premises.Modifiers.IsEmpty) mode += " · " + Text("predictor.live.with_modifiers");
        if (!premises.StartedWithNeow) mode += " · " + Text("predictor.live.without_neow");
        return _uiText.Format(HasCustomCombatRewards ? "predictor.custom.scope" : "predictor.live.standard_reference", mode);
    }

    private void RefreshLiveRunNotice()
    {
        _liveRunNotice.Text = LiveRunNotice();
        _liveRunNotice.Visible = _liveRunNotice.Text.Length > 0;
    }
}
