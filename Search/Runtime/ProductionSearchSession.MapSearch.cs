using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;

namespace RolltheSpire2.Search.Runtime;

public sealed partial class ProductionSearchSession
{
    private readonly string _mapAttemptId = Guid.NewGuid().ToString("N");
    private bool HasMapSearch
    {
        get
        {
            var query = _model.CompiledSearch.NormalizedQuery;
            return _plan.MapLossy.Enabled || query.StandardMaps.Count != 0 || query.StandardMapRoutes.Count != 0 || query.ElitePrefixResearch is not null;
        }
    }

    private MapSearchProvenance? CaptureMapSearch(ulong start, ulong end)
    {
        if (!HasMapSearch) return null;
        var observation = ExecutionPlan.ExecutionOrderUnits.Any(body=>body.Coverage.Contains("M.StandardMap"))
            ? _families.OfType<IMapProposalObservation>().FirstOrDefault()?.CaptureMapProposal() : null;
        var description = observation?.Description;
        return new(_plan.MapLossy, description?.Applied == true, description?.Backend ?? "FullFinal",
            description?.Strategy ?? "FullFinal", description?.Reason ?? "NoMapPrefilterSelected",
            description?.Scope ?? "", description?.FullFinalRemainders ?? [], start, end, _plan.SnapshotFingerprint + ":" + _mapAttemptId)
        {
            ObservedProposalCalls = observation?.ActualProposalCalls ?? 0,
            ObservedProposalInputs = observation?.ActualProposalInputs ?? 0
        };
    }
}
