using Godot;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private MegaCrit.Sts2.Core.Runs.IRunState? _liveShopRun;
    private Infrastructure.Snapshots.LiveMerchantStock? _displayedShopStock;
    private LiveRunPredictionPremises? _liveRunPremises;
    private CustomRunSearchConfig? _searchRunConfiguration;
    private LiveRunPredictionPremises? _searchRunPremises;
    private bool ShowsStandardMapReference => (_liveRunPremises ?? _searchRunPremises)?.IsStandardReference == true;

    internal void SetSearchRunConfiguration(CustomRunSearchConfig? config)
    {
        if (ReferenceEquals(_searchRunConfiguration, config)) return;
        _searchRunConfiguration = config;
        _customOpening = null;
        _showStandardOpening = false;
        _searchRunPremises = config is null ? null : LiveRunPredictionPremises.FromSearch(config);
        RefreshLiveRunNotice();
    }

    private Label _liveRunNotice = null!;

    internal void SetLiveRunPredictionPremises(LiveRunPredictionPremises? premises)
    {
        bool leavingRun = premises is null && _liveRunPremises is not null;
        _liveRunPremises = premises;
        if (premises is not null) ClearResultNavigation();
        if (leavingRun)
        {
            _liveShopRun = null;
            _displayedShopStock = null;
            _liveRouteKey = null;
            _liveRouteStamp = null;
            _observedNativeMap = null;
            _liveUnknownRooms = null;
            _liveJuzu = null;
            _liveJuzuPreview = null;
            _hasSpoilsCard = false;
            RefreshUnknownRoomPreview();
            if (_wbPage == 3) RenderWorkbench();
        }
        RefreshLiveRunNotice();
        RefreshFavoriteSeed();
    }

    private string LiveRunNotice()
    {
        if ((_liveRunPremises ?? _searchRunPremises) is not { } premises || _uiText is null) return "";
        if (premises.IsOrdinaryDreadOpening) return Text("predictor.live.dread_current");
        if (!premises.IsStandardReference) return Text("predictor.live.standard_current");
        string mode = premises.GameMode switch
        {
            "Standard" when premises.IsCustomGame => Text("predictor.live.mode.custom_standard"),
            "Standard" => Text("predictor.live.mode.standard"),
            "Custom" => Text("predictor.live.mode.custom"),
            "Daily" => Text("predictor.live.mode.daily"),
            "Dread" => Text("predictor.live.mode.dread"),
            "Blitz" => Text("predictor.live.mode.blitz"),
            _ => premises.GameMode
        };
        if (_liveRunPremises is null)
        {
            string Name(Core.Identity.ModelKey key, GameContentKind kind) => _contentNames?.Resolve(key, kind) ?? key.Entry;
            var modifiers = premises.Modifiers.Select(m => Name(m.Key, GameContentKind.Modifier) +
                (m.Character is { } character ? " (" + Name(character, GameContentKind.Character) + ")" : ""));
            if (!premises.Modifiers.IsEmpty) mode += " · " + string.Join(", ", modifiers);
            return _uiText.Format(HasCustomOpeningCards ? "predictor.custom.scope" : "predictor.search.standard_reference", mode);
        }
        if (!premises.Modifiers.IsEmpty) mode += " · " + Text("predictor.live.with_modifiers");
        if (!premises.StartedWithNeow) mode += " · " + Text("predictor.live.without_neow");
        return _uiText.Format(HasCustomOpeningCards ? "predictor.custom.scope" : "predictor.live.standard_reference", mode);
    }

    private void RefreshLiveRunNotice()
    {
        _liveRunNotice.Text = LiveRunNotice();
        _liveRunNotice.Visible = _liveRunNotice.Text.Length > 0;
    }
}
