using System.Collections.Immutable;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapNodePresenter
{
    // The room where a dependency is first read can be far from the input.
    // Redirect only when one earlier source is identified on the same route.
    internal PredictorPosition? EarlierInput()
    {
        var forecast = _session.Forecast;
        if (forecast?.Nodes.LastOrDefault() is not { } last || forecast.Fault != null) return null;
        var pending = forecast.TerminalBoundary is { } boundary
            ? PredictorRouteCauseEvidence.OriginalCauses(boundary.PendingCauses).AsEnumerable()
            : last is { Advanced: false, Shop: { } shop }
                ? InRunMapPrerequisiteProjection.AutomaticPurchaseInputs(shop) : [];
        var sources = pending.Where(c => c.Code == "StolenCardIdentity" ||
                c.ReasonKind is PredictorPendingReasonKind.UserChoice or PredictorPendingReasonKind.PlanBinding)
            .Select(c => c.NodeId).Distinct().Take(2).ToArray();
        if (sources.Length != 1 || sources[0] == null) return null;
        return forecast.Nodes.FirstOrDefault(n => n.Position.Act == last.Position.Act &&
            n.Position.NodeId == sources[0])?.Position;
    }

    // A presentation receipt for an uncomputed drawn suffix. It is not a
    // simulated room, encounter, RNG state or actionable node plan.
    internal ImmutableDictionary<(int ActIndex, MapPosition Point), InRunMapNodeDetailData> DeferredDetails(
        int actIndex, ImmutableArray<MapPosition> readyPrefix)
    {
        Synchronize();
        var forecast = _session.Forecast;
        var result = ImmutableDictionary.CreateBuilder<(int, MapPosition), InRunMapNodeDetailData>();
        if (forecast == null || readyPrefix.IsEmpty || forecast.ReachedLimit) return result.ToImmutable();
        var last = forecast.Nodes.LastOrDefault();
        var terminal = forecast.TerminalBoundary;
        var fault = forecast.Fault;
        if (fault == null && terminal == null && (last == null || last.Advanced)) return result.ToImmutable();
        var source = fault?.Position ?? terminal?.DeparturePosition ?? last!.Position;
        if (source.Act != actIndex + 1) return result.ToImmutable();
        int after = -1;
        if (PredictorMapNodeIdentity.TryParse(source.NodeId, out var sourceIdentity))
            after = readyPrefix.IndexOf(sourceIdentity.Point);
        // The failed coordinate needs its own fault surface; only its suffix
        // is a waiting receipt. No failed simulation is published as a node.
        if (fault != null) after--;
        var pending = fault != null ? [] : terminal?.PendingCauses ?? last!.PendingCauses.Where(cause =>
            (cause.AffectedDomains & PredictorCombatDomain.Continuation) != 0).ToImmutableArray();
        var reasons = PendingLines(pending).Distinct().ToArray();
        string sourceLabel = Source(EarlierInput()?.NodeId ?? source.NodeId);
        string waiting = fault != null ? _text.Format("predictor.map.forecast_fault_source", fault.Position.Floor) :
            _text.Format("predictor.map.deferred_source", sourceLabel);
        long revision = _session.Revision, localization = _localizationRevision;
        foreach (var point in readyPrefix.Skip(after + 1))
        {
            var location = (actIndex, point);
            if (_session.Nodes.ContainsKey(location) || _session.TerminalBoundaries.ContainsKey(location)) continue;
            if (fault != null && FaultDetail(location) is { } failed)
            { result[location] = failed; continue; }
            result[location] = new($"deferred-view:{actIndex}:{point.Column}:{point.Row}:{revision}",
                M("deferred_title"), "", [waiting, .. reasons], [], [])
            {
                PrerequisiteSummary = fault != null ? waiting : _text.Format("predictor.map.deferred_short", sourceLabel),
                IsCurrent = () => revision == _session.Revision && localization == _localizationRevision &&
                    ReferenceEquals(forecast, _session.Forecast)
            };
        }
        return result.ToImmutable();
    }
}
