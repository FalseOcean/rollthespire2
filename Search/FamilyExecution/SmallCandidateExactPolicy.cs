using System.Text.Json;

namespace RolltheSpire2.Search.FamilyExecution;

// The production caller enables this only when the complete original query will
// reach Exact. This records execution boundaries, never checked filter coverage.
internal sealed class SmallCandidateExactPolicy
{
    internal const int MaximumCandidates = 8;
    // Above eight, require an independent numerical CPU matcher for EVERY
    // remaining obligation. Keep the bounded copy within one 4 KiB transfer.
    internal const int MaximumCpuTail = 1024;
    private readonly IReadOnlyList<FilterBodyDescription> _cpuBodies;
    private string[]?[] _cpuTails = [];
    private long _cpuBatches, _cpuCandidates;
    private readonly object _gate = new();
    private readonly Dictionary<(string Prefix, string Tail, int Candidates), long> _stops = new();

    private readonly Action<IReadOnlyList<string>>? _onSmallHandoff;

    internal SmallCandidateExactPolicy(Action<IReadOnlyList<string>>? onSmallHandoff = null,
        IReadOnlyList<FilterBodyDescription>? cpuBodies = null)
    {
        _onSmallHandoff = onSmallHandoff;
        _cpuBodies = cpuBodies ?? [];
    }

    internal static SmallCandidateExactPolicy ForPrivateChain(SmallCandidateExactPolicy? session,
        IReadOnlyList<FilterBodyDescription> dispatches, IReadOnlyList<string> following)
    {
        var policy = new SmallCandidateExactPolicy(session?._onSmallHandoff);
        if (following.Count != 0 || session?._onSmallHandoff is null || session._cpuBodies.Count == 0)
            return policy;
        policy._cpuTails = new string[]?[dispatches.Count];
        for (int i = 1; i < dispatches.Count; i++)
        {
            var tail = dispatches.Skip(i).SelectMany(f => f.Coverage).ToArray();
            if (CanMatchAll(session._cpuBodies, tail))
                policy._cpuTails[i] = tail;
        }
        return policy;
    }

    internal static bool CanMatchRoot(FilterBodyDescription body) =>
        body.PlayersCount == 1 && body.SmallTailCpuMatcher is not null && body.RequiredPassedCoverage is null;

    internal static bool CanMatchAll(IReadOnlyList<FilterBodyDescription> bodies, IReadOnlyList<string> tail) =>
        tail.Count > 0 && tail.All(obligation => bodies.Any(body => CanMatchRoot(body) &&
            body.Coverage.Contains(obligation) && SkippedEntireBody(body.Coverage, tail)));

    internal static bool InCpuTailRange(double count, bool hasMirror, int remainingStages) =>
        count is > MaximumCandidates and <= MaximumCpuTail && (hasMirror || remainingStages > 1);

    // The mean population estimates work only. The executor still uses the
    // actual header count and an independently validated mirror.
    internal static bool EstimateCpuTail(IReadOnlyList<FilterBodyDescription> logical,
        IReadOnlyList<FilterBodyDescription> dispatches, int index, double population)
    {
        if (index <= 0 || index >= dispatches.Count ||
            !InCpuTailRange(population, dispatches[index - 1].MirrorsCpuTail, dispatches.Count - index)) return false;
        return CanMatchAll(logical, dispatches.Skip(index).SelectMany(body => body.Coverage).ToArray());
    }

    // Compact CPU estimates below 4,096 already use a single worker. Use
    // those arithmetic costs for the independent matchers without another
    // GPU submission. Sum constituent estimates for a fused stage.
    internal static double? CpuNanoseconds(IReadOnlyList<FilterBodyDescription> logical,
        IReadOnlyList<string> coverage, double population)
    {
        double ns = 0;
        foreach (var body in logical)
        {
            if (!CanMatchRoot(body) || !SkippedEntireBody(body.Coverage, coverage)) continue;
            var cpu = body.CpuAlternatives.Where(x => !x.UsesGpu && x.Coverage.SequenceEqual(body.Coverage))
                .MinBy(x => x.CpuWorkers);
            if (cpu is null) return null;
            var geometry = new FamilyPhysicalQuoteRequest(true, false, Math.Max(1, population));
            var price = FamilyAuxiliaryEvidence.Read<FamilyPhysicalQuote?>(body.FamilyId, "SmallCpuTailQuote",
                () => FamilyPhysicalQuote.Computation(cpu, geometry, null), null, body.InputIdentity);
            if (price is not { NanosecondsPerInput: > 0 } || !double.IsFinite(price.NanosecondsPerInput)) return null;
            ns += price.NanosecondsPerInput;
        }
        return ns > 0 && double.IsFinite(ns) ? ns : null;
    }

    // A separate readback costs a submission. Keep the last GPU dispatch
    // when it is already the only operation left and no mirror is available.
    internal bool ShouldFilterOnCpu(int stage, int count, bool hasMirror) =>
        (uint)stage < (uint)_cpuTails.Length && _cpuTails[stage] is not null &&
        InCpuTailRange(count, hasMirror, _cpuTails.Length - stage);

    internal void ObserveCpuTail(int stage, int count)
    {
        _onSmallHandoff!(_cpuTails[stage]!);
        _cpuBatches++;
        _cpuCandidates += count;
    }

    internal void ObserveSkippedCoverage(IReadOnlyList<string> coverage) => _onSmallHandoff?.Invoke(coverage);

    internal static bool ShouldHandoff(int count) => count is > 0 and <= MaximumCandidates;

    internal static bool SkippedEntireBody(IReadOnlyList<string> coverage, IReadOnlyList<string> skipped)
    {
        foreach (string obligation in coverage)
            if (!skipped.Contains(obligation)) return false;
        return coverage.Count > 0;
    }

    internal void Observe(string completedPrefix, IReadOnlyList<string> unexecutedCoverage, int count)
    {
        if (ShouldHandoff(count)) ObserveSkippedCoverage(unexecutedCoverage);
        FamilyAuxiliaryEvidence.Read(nameof(SmallCandidateExactPolicy), "ObserveHandoff", () =>
        {
            if (count is < 0 or > MaximumCandidates) throw new ArgumentOutOfRangeException(nameof(count));
            if (unexecutedCoverage.Count == 0) return true;
            var key = (completedPrefix, string.Join(',', unexecutedCoverage), count);
            lock (_gate) _stops[key] = _stops.GetValueOrDefault(key) + 1;
            return true;
        }, false);
    }

    internal string GetSummary()
    {
        lock (_gate)
        {
            long batches = 0, candidates = 0, zeroBatches = 0;
            foreach (var (key, occurrences) in _stops)
            {
                if (key.Candidates == 0) zeroBatches += occurrences;
                else { batches += occurrences; candidates += key.Candidates * occurrences; }
            }
            var stops = _stops.OrderBy(item => item.Key.Prefix, StringComparer.Ordinal)
                .ThenBy(item => item.Key.Tail, StringComparer.Ordinal).ThenBy(item => item.Key.Candidates)
                .Select(item => new { completedPrefix = item.Key.Prefix, unexecutedTail = item.Key.Tail,
                    candidates = item.Key.Candidates, batches = item.Value }).ToArray();
            return $"smallCandidateExactThreshold={MaximumCandidates};smallCandidateExactBatches={batches};" +
                $"smallCandidateExactCandidates={candidates};zeroCandidateTailBatches={zeroBatches};" +
                $"boundedCpuTailBatches={_cpuBatches};boundedCpuTailCandidates={_cpuCandidates};" +
                "smallCandidateExactStopsJson=" + JsonSerializer.Serialize(stops);
        }
    }
}
