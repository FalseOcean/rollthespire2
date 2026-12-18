using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private readonly Dictionary<int, (Control Row, Button Open, Label Status)> _mapWitnessEntries = [];
    private SeedPredictionRequest? _mapWitnessRequest;
    private SeedLibraryResultProvenance? _mapWitnessSource;

    private bool MapWitnessSourceChanged(SeedLibraryResultProvenance? next) =>
        _mapWitnessSource is { } source && !ReferenceEquals(source, next) &&
        (next is null || source.SourceSeed != next.SourceSeed || source.SourceQueryKey != next.SourceQueryKey ||
            source.SearchRecordId != next.SearchRecordId || source.SourceContextIdentity != next.SourceContextIdentity ||
            source.SourceEnvironmentFingerprint != next.SourceEnvironmentFingerprint ||
            source.AppliesToCurrentContext != next.AppliesToCurrentContext || source.IsUnverified != next.IsUnverified ||
            source.ValidationDisposition != next.ValidationDisposition ||
            !source.MapRouteWitnesses.SequenceEqual(next.MapRouteWitnesses));

    private void AddMapWitnessEntry(Node parent, int act)
    {
        var row = new VBoxContainer { Name = "MapWitnessEntry" + act, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var open = WAction("ui1.map.witness.open");
        open.Name = "OpenMapWitness" + act;
        var status = WNote(""); status.Name = "MapWitnessStatus" + act;
        row.AddChild(open); row.AddChild(status); parent.AddChild(row);
        _mapWitnessEntries[act] = (row, open, status);
        open.Pressed += () => OpenMapWitness(act, open);
        RefreshMapWitnessEntries();
    }

    private (PersistedMapRouteWitness? Witness, string Issue) MapWitnessForAct(int act)
    {
        if (_resultOrigin is not { } source) return (null, "");
        // Provenance alone is not a map witness. Ordinary results, legacy
        // results and receipts for another Act have no witness entry here.
        var matches = source.MapRouteWitnesses.Where(witness => witness.Act == act).Distinct().ToArray();
        if (matches.Length == 0) return (null, "");
        if (!source.AppliesToCurrentContext || LastFacts is null ||
            !string.Equals(source.SourceSeed, LastFacts.CanonicalSeed, StringComparison.OrdinalIgnoreCase))
            return (null, "context");
        return matches.Length switch
        {
            1 => (matches[0], ""),
            _ => (null, "conflicting")
        };
    }

    private void RefreshMapWitnessEntries()
    {
        foreach (var (act, entry) in _mapWitnessEntries)
        {
            if (!IsInstanceValid(entry.Row)) continue;
            var witness = MapWitnessForAct(act);
            entry.Row.Visible = witness.Witness is not null || witness.Issue.Length > 0;
            entry.Open.Text = Text("ui1.map.witness.open");
            entry.Open.Disabled = witness.Witness is null;
            string status = witness.Issue;
            if (witness.Witness is not null && _resultOrigin?.IsUnverified == true) status = "partial";
            entry.Status.Visible = status.Length > 0;
            entry.Status.Text = status.Length > 0 ? Text("ui1.map.witness." + status) : "";
        }
    }

    private void OpenMapWitness(int act, Control opener)
    {
        if (_resultOrigin is not { } source || LastRequest is not { } request || LastFacts is null || _uiText is null) return;
        var witnesses = Enumerable.Range(1, 3).Select(MapWitnessForAct).ToArray();
        if (witnesses[act - 1].Witness is null) return;
        _mapWitnessRequest = request;
        _mapWitnessSource = source;
        _workbenchRoot!.Hide();
        _mapWorkspace.OpenResultWitness(act, LastFacts.CanonicalSeed, _uiText, opener, witnesses);
    }

    private async void AdoptMapWitness(MapPrediction witnessMap, IReadOnlyList<MapPosition> path)
    {
        int act = witnessMap.ActIndex + 1;
        var request = _mapWitnessRequest;
        if (request is null || !ReferenceEquals(LastRequest, request) || MapWitnessForAct(act).Witness is null)
            return;

        var actKey = OverviewActKey(act);
        if (_liveRunPremises is not null || _liveRouteKey is not null ||
            request.Authority.ProfileId != Compatibility.RuntimeProfileId.Beta111 || !actKey.IsValid)
        {
            _mapWorkspace.SetAdoptionStatus("ui1.map.witness.no_editable_map");
            return;
        }
        CancelMapLoad();
        using var cancel = new CancellationTokenSource();
        _mapLoad = cancel;
        _mapWorkspace.SetAdoptionStatus("ui1.map.loading", pending: true);
        bool CanApply() => !cancel.IsCancellationRequested && IsInstanceValid(_mapWorkspace) &&
            _mapWorkspace.IsInsideTree() && _mapWorkspace.IsVisibleInTree() && _mapWorkspace.SelectedAct == act &&
            ReferenceEquals(_mapWorkspace.PreviewRoute, path) && ReferenceEquals(LastRequest, request) &&
            ReferenceEquals(_mapWitnessRequest, request) && _liveRunPremises is null && _liveRouteKey is null;
        try
        {
            // Reuse Analysis's map, including its current variant and actual
            // room types. Closing the witness cancels the adoption, not a
            // reusable overview map computation.
            var overview = GetOverviewMap(act, actKey, (_overviewLifetime ??= new CancellationTokenSource()).Token);
            var map = await overview.WaitAsync(cancel.Token);
            if (!CanApply()) return;
            if (!ReferenceEquals(_overviewMaps.GetValueOrDefault(act), overview) || map.Act != actKey ||
                !MapRouteWitnessProjection.MatchesPlanningMap(witnessMap, map))
            {
                _mapWorkspace.SetAdoptionStatus("ui1.map.witness.different_map");
                return;
            }
            if (!new MapRouteSet(map).IsLegal(path))
            {
                _mapWorkspace.SetAdoptionStatus("ui1.map.witness.requires_travel");
                return;
            }

            // An Act opened inside the witness panel need not have loaded its
            // saved planning route yet. Load it before recording undo.
            RestoreDrawnRoute(map);
            // Even identical coordinates may come from a drawing without a map
            // fingerprint. Save the verified graph, keeping undo tied to path changes.
            ChangeOverviewRoute(act, () =>
            {
                var previous = _overviewRoutes.GetValueOrDefault(act);
                _overviewRoutes[act] = new MapRouteCommitment(map, path);
                if (previous is null || !previous.Coordinates.SequenceEqual(path))
                    _overviewRouteMetrics.Remove(act);
            });
            _mapWorkspace.Close();
            OpenActOverview(act);
            OpenReport();
            _wbTabs[act - 1].GrabFocus();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            RuntimeIssueLedger.Current.Record(ex, "MapWitnessAdoptionFailed", nameof(AnalysisPage),
                "AdoptMapWitness", "ui1.map.witness.no_editable_map", correlationId: $"seed={witnessMap.Seed};act={act}");
            if (CanApply()) _mapWorkspace.SetAdoptionStatus("ui1.map.witness.no_editable_map");
        }
        finally { if (ReferenceEquals(_mapLoad, cancel)) _mapLoad = null; }
    }
}
