using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class MapWorkspace
{
    private (string Seed, IReadOnlyList<(PersistedMapRouteWitness? Witness, string Issue)> Acts)? _witnessSource;
    private MapPrediction? _routeMap;
    private bool _witnessFailed;
    private string _witnessSourceIssue = "";
    internal IReadOnlyList<MapPosition>? PreviewRoute { get; private set; }
    internal bool IsWitnessPreview => PreviewRoute is not null;

    private void ClearMap()
    {
        _routeMap = null;
        PreviewRoute = null;
        _witnessFailed = false;
        _witnessSourceIssue = "";
        _map.Clear();
        RefreshWitnessStatus();
    }

    private void RefreshWitnessStatus()
    {
        if (_text is null) return;
        _routeState.Text = _routeMap is null ? "" :
            IsWitnessPreview ? _text.Get("ui1.map.witness.preview") :
            _witnessFailed ? _text.Get("ui1.map.witness.failed") :
            _text.Get(_witnessSourceIssue.Length > 0 ? "ui1.map.witness." + _witnessSourceIssue : "ui1.map.witness.missing");
    }

    private void ApplyResultWitness()
    {
        if (_witnessSource is not { } source || _routeMap is null) return;
        var (witness, issue) = source.Acts[SelectedAct - 1];
        _witnessSourceIssue = issue;
        try
        {
            PreviewRoute = witness is not null ? MapRouteWitnessProjection.Read(witness, source.Seed, _routeMap) : null;
        }
        catch (Exception exception)
        {
            PreviewRoute = null;
            _witnessFailed = true;
            RuntimeIssueLedger.Current.Record(exception, "MapWitnessPreviewFailed", nameof(MapWorkspace),
                "ResultMapWitness", "ui1.map.witness.failed", correlationId: $"seed={source.Seed};act={SelectedAct}");
        }
        _map.SetRoute(PreviewRoute, false, true, showFlightJumps: witness?.Flight == true);
        RefreshWitnessStatus();
    }
}
