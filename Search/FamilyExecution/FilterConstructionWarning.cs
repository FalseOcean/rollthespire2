using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Search.FamilyExecution;

// Plan is synchronous. A discarded speculative plan must not tell the player
// that its filters are unavailable. Execution faults still go straight to the
// ledger and diagnostic logging at each construction site remains immediate.
internal sealed record FilterConstructionWarning(string Code, string Source, string Detail)
{
    [ThreadStatic] private static List<FilterConstructionWarning>? _pending;

    internal static FamilyExecutionPlan Collect(Func<FamilyExecutionPlan> plan,
        out List<FilterConstructionWarning> warnings)
    {
        var previous = _pending;
        _pending = warnings = [];
        try { return plan(); }
        finally { _pending = previous; }
    }

    internal static void Report(string code, string source, object? cause, bool skipExact)
    {
        if (RuntimeLog.SessionId.Length == 0) return;
        var issue = new FilterConstructionWarning(code, source,
            $"cause={cause};predicatesRetained=true;finalValidationSkipped={skipExact};matchClaimed=false");
        if (_pending is null) issue.Publish();
        else _pending.Add(issue);
    }

    internal void Publish() => RuntimeIssueLedger.Current.RecordDegradation(Code, Source,
        "Filter.Construction", "issues.filter_incomplete", Detail);
}
