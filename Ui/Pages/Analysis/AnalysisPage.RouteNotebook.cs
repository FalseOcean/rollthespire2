using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Ui.InRunMap;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private readonly MapRouteNotebook _notebook = MapRouteNotebook.Local();
    private RouteBook? _routeBook;
    private RouteBookKey? _liveRouteKey;
    private readonly Dictionary<string, string> _routeSaveNotices = [];
    private bool _hasSpoilsCard;
    private string? _liveRouteStamp;
    private PredictorMapTravelAllowance _observedTravel;

    private RouteBook LoadRouteBook()
    {
        var r = LastRequest!;
        var key = _liveRouteKey ?? new RouteBookKey(LastFacts!.CanonicalSeed, r.Ascension, r.PlayersCount, "");
        if (_routeBook?.Key != key)
        {
            _routeSaveNotices.Clear();
            _routeBook = _notebook.Read(key);
        }
        return _routeBook;
    }

    private bool SpoilsPreview => LoadRouteBook().Spoils ?? _hasSpoilsCard;

    // Preview books share a seed, ascension and party size. Keep edits on different
    // generated maps separate, even if both can follow the same coordinates.
    private static string PreviewVariant(int act, bool spoils, bool hunter) =>
        (spoils ? "2/spoils" : act.ToString()) + (hunter ? "/hunter" : "");

    private string RouteVariant(int act) => SeenMap(act) is not null ? $"{act}/played" :
        PreviewVariant(act, act == 2 && SpoilsPreview, UsesHunterMap);

    private SeenAct? SeenMap(int act) => _liveRouteKey is null ? null : LoadRouteBook().Seen.GetValueOrDefault(act);

    private bool IsCurrentObservedAct(int act) => _liveRunPremises is not null &&
        _liveRouteKey is not null && _lastSeenAct == act && _liveUnknownRooms?.Act == act;

    private sealed record SavedPlayedRoute(MapPosition[] Coordinates, string? Shape);

    private SavedPlayedRoute? ReadSavedPlayedRoute(int act)
    {
        if (!IsCurrentObservedAct(act)) return null;
        var book = LoadRouteBook();
        string variant = $"{act}/played";
        return book.Drawn.GetValueOrDefault(variant) is { Length: > 0 } coords
            ? new(coords, book.MapShapes.GetValueOrDefault(variant)) : null;
    }

    private void ChangeOverviewRoute(int act, Action change)
    {
        var previousRoute = _overviewRoutes.GetValueOrDefault(act);
        var previousMetric = _overviewRouteMetrics.TryGetValue(act, out var metric) ? metric : (MapPointType?)null;
        var unavailable = previousRoute is null ? ReadSavedPlayedRoute(act) : null;
        change();
        var route = _overviewRoutes.GetValueOrDefault(act);
        if (unavailable is not null || !ReferenceEquals(previousRoute, route) &&
            (previousRoute is null || route is null || !previousRoute.Coordinates.SequenceEqual(route.Coordinates)))
            _overviewRouteUndo[act] = (previousRoute, previousMetric, unavailable);
        bool saved = StoreDrawnRoute(act);
        ObserveAction("EditMapRoute", new { Act = act, Before = previousRoute?.Coordinates,
            After = route?.Coordinates, Saved = saved });
    }

    private bool StoreDrawnRoute(int act, SavedPlayedRoute? unavailable = null)
    {
        var book = LoadRouteBook();
        var variant = RouteVariant(act);
        var route = _overviewRoutes.GetValueOrDefault(act);
        var coords = unavailable?.Coordinates ?? route?.Coordinates.ToArray();
        string? shape = unavailable is not null ? unavailable.Shape : route is null ? null : RouteBook.MapShape(route.Map);
        void Save(RouteBook b)
        {
            if (coords is null && SeenMap(act) is not null) b.Drawn[variant] = [];
            else if (coords is null) b.Drawn.Remove(variant);
            else b.Drawn[variant] = coords;
            if (shape is null) b.MapShapes.Remove(variant);
            else b.MapShapes[variant] = shape;
        }
        Save(book);
        bool saved = _notebook.Edit(book.Key, Save);
        if (saved) _routeSaveNotices.Remove(variant);
        else _routeSaveNotices[variant] = coords is null ? "predictor.map.clear_unsaved" : "predictor.map.route_unsaved";
        return saved;
    }

    private void RefreshRouteSaveNotice(int act, Godot.Label label, Godot.Button clear)
    {
        string? key = _routeSaveNotices.GetValueOrDefault(RouteVariant(act));
        label.Visible = key is not null;
        label.Text = key is null ? "" : Text(key);
        if (key == "predictor.map.clear_unsaved") clear.Disabled = false;
    }

    private void RestoreDrawnRoute(MapPrediction map)
    {
        int act = map.ActIndex + 1;
        if (_overviewRoutes.ContainsKey(act)) return;
        var book = LoadRouteBook();
        var drawn = book.Drawn;
        var saved = drawn.GetValueOrDefault(RouteVariant(act));
        if (saved is null && SeenMap(act) is not null)
        {
            var shape = RouteBook.MapShape(map);
            var variants = act == 2
                ? new[] { PreviewVariant(act, false, UsesHunterMap), PreviewVariant(act, true, UsesHunterMap) }
                : new[] { PreviewVariant(act, false, UsesHunterMap) };
            foreach (var variant in variants)
                if (book.MapShapes.GetValueOrDefault(variant) == shape) { saved = drawn.GetValueOrDefault(variant); break; }
        }
        if (saved is null) return;
        var walked = SeenMap(act)?.Walked ?? [];
        var routes = new MapRouteSet(map);
        if (IsCurrentObservedAct(act))
        {
            if (routes.AllowsObservedPrefix(saved, walked, _observedTravel.WingedBootsUsesLeft, _observedTravel.Flight))
                _overviewRoutes[act] = new(map, saved, walked, _observedTravel.WingedBootsUsesLeft, _observedTravel.Flight);
            // The whole-Act reference browser can save an ordinary route that differs from the real prefix.
            else if (routes.IsLegal(saved)) _overviewRoutes[act] = new(map, saved);
        }
        else if (routes.AllowsObservedPrefix(saved, walked)) _overviewRoutes[act] = new(map, saved, walked);
    }

    private void SetSpoilsPreview(bool enabled)
    {
        var book = LoadRouteBook();
        book.Spoils = enabled;
        _notebook.Edit(book.Key, b => b.Spoils = enabled);
        InvalidateRouteMap(2);
        RenderWorkbench();
    }

    private void InvalidateRouteMap(int act)
    {
        _overviewMaps.Remove(act);
        _overviewRoutes.Remove(act);
        _overviewRouteMetrics.Remove(act);
        _overviewRouteUndo.Remove(act);
        if (act is >= 1 and <= 3) _unknownMaximums[act - 1] = null;
    }

    internal void SyncLiveRoute(IRunState run)
    {
        if (_liveRunPremises is null || LastFacts is null || LastRequest?.OriginalSeed != run.Rng.StringSeed) return;
        bool boundShop = !ReferenceEquals(_liveShopRun, run);
        if (boundShop) _markedPrices.Clear();
        _liveShopRun = run;
        RefreshBlitzShopPreview();
        if (_wbPage == 3 && _shopSection == ShopSection.Stock &&
            _liveRunPremises.GameMode != "Blitz" && LastRequest.Authority.ProfileId == Compatibility.RuntimeProfileId.Beta111)
        {
            if (boundShop || _displayedShopStock is { } current &&
                ObservePreview("LiveShopStock", () => current.IsCurrent(run, LastRequest.PlayerSlotIndex)) == false)
                RenderWorkbench();
        }
        var key = RouteBookKey.ForRun(run);
        bool changedBinding = key != _liveRouteKey;
        bool juzuChanged = ReadJuzu(run, _liveRouteKey is not null && changedBinding);
        var cursor = LiveUnknownRooms.ReadCursor(run);
        if (run.Map is null or MegaCrit.Sts2.Core.Map.NullActMap)
        {
            if (juzuChanged || _liveUnknownRooms?.Act != run.CurrentActIndex + 1 || _liveUnknownRooms.Cursor != cursor)
            {
                _liveUnknownRooms = LiveUnknownRooms.Capture(run, cursor);
                RefreshUnknownRoomPreview();
            }
            return;
        }
        var travel = InRunMapSnapshot.Travel(run);
        if (run.Players.Count != 1) travel = new(Flight: travel.Flight);
        var stamp = $"{run.CurrentActIndex}/{SeenAct.VisitedCoords(run).Count}/{run.CurrentMapCoord}/{run.MapPointHistory.ElementAtOrDefault(run.CurrentActIndex)?.Count}/{run.CurrentMapPointHistoryEntry?.Rooms.Count}/{travel.WingedBootsUsesLeft}/{travel.Flight}/{travel.WingedBootsExhausted}";
        bool hasSpoils = run.Players.SelectMany(p => p.Deck.Cards).OfType<MegaCrit.Sts2.Core.Models.Cards.SpoilsMap>().Any(c => c.SpoilsActIndex == 1);
        if (key == _liveRouteKey && stamp == _liveRouteStamp && _hasSpoilsCard == hasSpoils &&
            ReferenceEquals(_observedNativeMap, run.Map))
        {
            if (_liveUnknownRooms is { } observed && (observed.Cursor != cursor || juzuChanged))
            {
                _liveUnknownRooms = observed with { Cursor = cursor };
                RefreshUnknownRoomPreview();
            }
            return;
        }
        if ((changedBinding || run.CurrentActIndex + 1 != _lastSeenAct && _wbPage == _lastSeenAct - 1) &&
            run.CurrentActIndex is > 0 and < 3)
            _wbPage = run.CurrentActIndex;
        if (changedBinding || run.CurrentActIndex + 1 != _lastSeenAct)
        {
            if (_routeBook?.Key != key) _routeSaveNotices.Clear();
            if (_routeSaveNotices.Count == 0) _routeBook = _notebook.Read(key);
            for (int i = 1; i <= 3; i++) InvalidateRouteMap(i);
        }
        _lastSeenAct = run.CurrentActIndex + 1;
        _observedNativeMap = run.Map;
        _observedTravel = travel;
        _liveRouteKey = key;
        _liveRouteStamp = stamp;
        var book = LoadRouteBook();
        int act = run.CurrentActIndex + 1;
        if (_hasSpoilsCard != hasSpoils) InvalidateRouteMap(2);
        _hasSpoilsCard = hasSpoils;
        var seen = SeenAct.Capture(run);
        book.Seen[act] = seen;
        _notebook.Edit(key, b => b.Seen[act] = seen);
        _liveUnknownRooms = LiveUnknownRooms.Capture(run, cursor);
        InvalidateRouteMap(act);
        RenderWorkbench();
    }
    private MegaCrit.Sts2.Core.Map.ActMap? _observedNativeMap;
    private int _lastSeenAct;
}
