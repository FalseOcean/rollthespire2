using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction.Maps;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    // Scoped to one seed/context, including captured authority and player slot.
    // Navigation and Ancient premise revisions share in-flight independent work;
    // only a full context replacement/clear/disposal cancels it.
    private readonly Dictionary<int, Task<MapPrediction>> _overviewMaps = [];
    private readonly Dictionary<int, MapRouteCommitment> _overviewRoutes = [];
    private readonly Dictionary<int, MapPointType> _overviewRouteMetrics = [];
    private CancellationTokenSource? _overviewLifetime;
    private Beta111ShopColorlessProjection? _merchantProjection;
    private Beta111EventResultProjection? _eventProjection;
    private bool _merchantProjectionReady, _eventProjectionReady;

    private void ClearWorkbenchProjections()
    {
        _overviewLifetime?.Cancel();
        _overviewLifetime?.Dispose();
        _overviewLifetime = null;
        _unknownSequenceRows = null;
        _juzuToggle = null;
        _refreshUnknownRoute = null;
        Array.Clear(_unknownMaximums);
        _overviewMaps.Clear();
        _overviewRoutes.Clear();
        _overviewRouteMetrics.Clear();
        _ancientPremiseVariants = null;
        _expandedAncientTransforms.Clear();
        _expandedEncounters.Clear();
        if (!_switchingResultSeed) _pandoraCountOverride = null;
        _merchantProjection = null;
        _eventProjection = null;
        _eventTransformUnlocks = null;
        _eventTransformResults.Clear();
        _stableEventResults.Clear();
        _merchantProjectionReady = _eventProjectionReady = false;
    }

    private Task<MapPrediction> GetOverviewMap(int act, ModelKey actKey, CancellationToken cancellation)
    {
        if (_overviewMaps.TryGetValue(act, out var cached) && !cached.IsFaulted && !cached.IsCanceled)
            return cached;

        var request = LastRequest!;
        string seed = LastFacts!.CanonicalSeed;
        bool secondBoss = LastFacts.World?.SelectedActs is { Count: > 0 } selectedActs
            ? request.Ascension >= 10 && act == selectedActs.Count
            : _viewModel!.BossDomain.Items.Any(b => b.Act == act && b.Ordinal == 2);
        bool spoils = act == 2 && actKey.Entry == "HIVE" && SpoilsPreview;
        var task = SeenMap(act) is { } seen ? Task.FromResult(seen.Map(seed, act)) :
            spoils ? Task.Run(() => Beta111StandardMapGenerator.GenerateSpoilsMap(seed, actKey, request.Ascension,
                cancellation, multiplayer: request.PlayersCount > 1, semantics: request.Authority.VersionResolution.SemanticProfileId), cancellation) :
            Task.Run(() => Beta111MapPredictor.Predict(seed, request.Authority.ProfileId,
            actKey, act - 1, request.Ascension, request.PlayersCount, secondBoss, cancellation,
            request.Authority.VersionResolution.SemanticProfileId), cancellation);
        _overviewMaps[act] = task;
        return task;
    }
}
