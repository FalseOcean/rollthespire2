using Godot;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private CancellationTokenSource? _mapLoad;
    private readonly MapWorkspace _mapWorkspace;
    private void ResetMaps() { EndMapWitness(); _mapWorkspace.Close(); }

    private void EndMapWitness()
    {
        CancelMapLoad();
        _mapWitnessRequest = null;
        _mapWitnessSource = null;
    }
    private void CancelMapLoad() { _mapLoad?.Cancel(); _mapLoad = null; }

    private async void LoadMapAct(int act)
    {
        CancelMapLoad();
        if (LastRequest is not { } request || !ReferenceEquals(_mapWitnessRequest, request) || LastFacts is null || _uiText is null) return;
        using var cancel = new CancellationTokenSource();
        _mapLoad = cancel;
        _mapWorkspace.SetStatus(_uiText!.Get("ui1.map.loading"));
        string seed = LastFacts.CanonicalSeed;
        bool bigGameHunter = _mapWitnessSource?.MapRouteWitnesses.Any(w => w.BigGameHunter) == true;
        bool CanPublish() => !cancel.IsCancellationRequested && IsInstanceValid(_mapWorkspace) && _mapWorkspace.IsInsideTree() &&
            _mapWorkspace.Visible && _mapWorkspace.SelectedAct == act &&
            ReferenceEquals(LastRequest, request) && ReferenceEquals(_mapWitnessRequest, request);
        try
        {
            var map = await Task.Run(() => MapRouteWitnessProjection.CreateMap(seed, act, request.Ascension,
                request.PlayersCount, request.Authority.VersionResolution.SemanticProfileId, cancel.Token,
                bigGameHunter).WithStartingRoom(request.Authority.WorldAuthority?.Beta109Generation?.StartedWithNeow ?? true),
                cancel.Token);
            if (CanPublish()) _mapWorkspace.ShowMap(map);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception exception)
        {
            RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception,
                "MapWitnessGraphFailed", nameof(AnalysisPage), "ResultMapWitness", "ui1.map.witness.failed", correlationId: $"seed={seed};act={act}");
            if (CanPublish()) _mapWorkspace.SetStatus(_uiText!.Get("ui1.map.witness.failed"));
        }
        finally { if (ReferenceEquals(_mapLoad, cancel)) _mapLoad = null; }
    }
}
