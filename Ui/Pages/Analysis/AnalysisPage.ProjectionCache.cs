using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    // Scoped to one seed/context, including captured authority and player slot.
    // Navigation and Ancient premise revisions share in-flight independent work.
    // A map rule change invalidates the maps and their derived routes together.
    private readonly Dictionary<int, Task<MapPrediction>> _overviewMaps = [];
    private readonly Dictionary<int, MapRouteCommitment> _overviewRoutes = [];
    private readonly Dictionary<int, MapPointType> _overviewRouteMetrics = [];
    private readonly Dictionary<int, (MapRouteCommitment? Route, MapPointType? Metric, SavedPlayedRoute? Unavailable)> _overviewRouteUndo = [];
    private CancellationTokenSource? _overviewLifetime;
    private Beta111ShopColorlessProjection? _merchantProjection;
    private Beta111EventResultProjection? _eventProjection;
    private bool _merchantProjectionReady, _eventProjectionReady;

    private void ClearOverviewMaps()
    {
        _overviewLifetime?.Cancel();
        _overviewLifetime?.Dispose();
        _overviewLifetime = null;
        _unknownSequenceRows = null;
        _juzuToggle = null;
        _refreshUnknownRoute = null;
        Array.Clear(_unknownMaximums);
        _overviewMaps.Clear();
        _mapComparison = null;
        _overviewRoutes.Clear();
        _overviewRouteMetrics.Clear();
        _overviewRouteUndo.Clear();
    }

    private void ClearWorkbenchProjections()
    {
        ClearOverviewMaps();
        _ancientPremiseVariants = null;
        _expandedAncientTransforms.Clear();
        _expandedEncounters.Clear();
        if (!_switchingResultSeed) _pandoraCountOverride = null;
        _merchantProjection = null;
        _markedPrices.Clear();
        _moreShops = false;
        _eventProjection = null;
        _eventTransformUnlocks = null;
        _eventTransformResults.Clear();
        _stableEventResults.Clear();
        _merchantProjectionReady = _eventProjectionReady = false;
    }

    private bool OverviewStartsWithNeow => _liveRunPremises?.StartedWithNeow ??
        LastRequest?.Authority.WorldAuthority?.Beta109Generation?.StartedWithNeow ?? true;

    private Task<MapPrediction> GetOverviewMap(int act, ModelKey actKey, CancellationToken cancellation)
    {
        if (_overviewMaps.TryGetValue(act, out var cached) && !cached.IsFaulted && !cached.IsCanceled)
            return cached;

        var request = LastRequest!;
        string seed = LastFacts!.CanonicalSeed;
        bool secondBoss = LastFacts.World?.SelectedActs is { Count: > 0 } selectedActs
            ? request.Ascension >= 10 && act == (request.Authority.WorldAuthority?.Beta109Generation?.KnownActCount ?? selectedActs.Count)
            : _viewModel!.BossDomain.Items.Any(b => b.Act == act && b.Ordinal == 2);
        bool spoils = act == 2 && actKey.Entry == "HIVE" && SpoilsPreview;
        var generation = request.Authority.WorldAuthority?.Beta109Generation;
        bool startedWithNeow = OverviewStartsWithNeow;
        bool hunter = UsesHunterMap;
        var task = SeenMap(act) is { } seen ? Task.FromResult(seen.Map(seed, act)) : Task.Run(() =>
        {
            if (!StandardMapLayout.Supports(generation, act, actKey, request.PlayersCount > 1))
                throw new NotSupportedException("StandardMap.ActLayoutUnknown:" + actKey);
            var semantics = request.Authority.VersionResolution.SemanticProfileId;
            var map = hunter ? PredictorMapProjection.Generate(seed, actKey, act - 1, request.Ascension,
                request.PlayersCount, secondBoss, goldenCompass: false, spoilsMap: spoils, bigGameHunter: true,
                cancellation, semantics) :
                spoils ? Beta111StandardMapGenerator.GenerateSpoilsMap(seed, actKey, request.Ascension,
                    cancellation, multiplayer: request.PlayersCount > 1, semantics: semantics) :
                Beta111MapPredictor.Predict(seed, request.Authority.ProfileId, actKey, act - 1, request.Ascension,
                    request.PlayersCount, secondBoss, cancellation, semantics);
            return map.WithStartingRoom(startedWithNeow);
        }, cancellation);
        _overviewMaps[act] = task;
        return task;
    }
}
