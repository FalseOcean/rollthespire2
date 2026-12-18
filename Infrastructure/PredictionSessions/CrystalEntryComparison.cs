using System.Collections.Immutable;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;

namespace RolltheSpire2.Infrastructure.PredictionSessions;

// One frozen payment option and one ordered selection. Only solve the joint
// question here. The main session continues to discover additional candidates.
internal sealed class CrystalEntryComparison
{
    private readonly PredictorCrystalSnapshot _source;
    private readonly ImmutableArray<CrystalRewardOption> _targets;
    private readonly bool _avoidCurse, _rerolls, _enchantments;
    private PredictorCrystalGoldSearch? _search;
    private CancellationTokenSource? _cancel;
    private bool _resume;
    private sealed record Result(CrystalOptionProjection Projection, Exception? Error = null);
    // Every publication is cumulative. One producer owns this revision, and
    // stale workers can publish only to their own abandoned comparison.
    private volatile Result _latest;
    private Result _shown;
    internal int Branch { get; }
    internal PredictorCrystalSnapshot Source => _source;
    internal bool Available { get; }
    internal bool Paused { get; private set; }
    internal CrystalOptionProjection Projection => _shown.Projection;
    internal Exception? Fault => _shown.Error;
    internal Task? Worker { get; private set; }
    internal bool CanRun => Available && !Projection.GoldComplete && Fault == null;

    internal CrystalEntryComparison(CrystalSphereLiveSnapshot live, int branch, ImmutableArray<CrystalRewardOption> targets,
        bool avoidCurse, bool rerolls, bool enchantments, CrystalOptionProjection? verified)
    {
        Branch = branch;
        var (mode, source) = live.Branches[branch];
        Available = live.Entry!.Available(mode);
        _source = source;
        _targets = targets;
        _avoidCurse = avoidCurse;
        _rerolls = rerolls;
        _enchantments = enchantments;
        _latest = _shown = new(verified ?? new(ImmutableDictionary<CrystalRewardOption, PredictorCrystalSolution>.Empty, null, 0));
        Start();
    }

    private void Start()
    {
        _resume = false;
        if (!CanRun || Paused) return;
        if (Worker is { IsCompleted: false }) { _resume = true; return; }
        _cancel?.Dispose();
        _cancel = new();
        var token = _cancel.Token;
        Worker = Task.Run(() => Solve(token));
    }

    private void Solve(CancellationToken token)
    {
        void Log(Exception ex, string stage) => RuntimeIssueLedger.Current.Record(ex, "CrystalEntryComparisonFailed",
            nameof(CrystalEntryComparison), stage, "runtime.issue.crystal_discovery_failed",
            correlationId: $"entry={Branch},targets={string.Join(',', _targets.Select(t => t.CacheKey))}");
        try
        {
            if (_search == null)
            {
                token.ThrowIfCancellationRequested();
                var search = new PredictorCrystalGoldSearch(_source, _targets, _avoidCurse, _rerolls, Log);
                if (!_targets.IsEmpty)
                    search.UseRewardTable(new(_source, token, includeRerolls: _rerolls, includeEnchantments: _enchantments));
                _search = search;
            }
            while (!_search.Complete)
            {
                token.ThrowIfCancellationRequested();
                var known = _latest.Projection;
                var next = _search.Advance(TimeSpan.FromMilliseconds(75), known, token);
                if (next.GoldComplete || !ReferenceEquals(next.SelectedPlan, known.SelectedPlan) || next.GoldUpperBound != known.GoldUpperBound)
                    _latest = new(next);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _latest = new(_latest.Projection, ex);
            Log(ex, "CompareEntry");
        }
    }

    internal bool Advance(bool visible)
    {
        var current = _latest;
        bool changed = !ReferenceEquals(_shown, current);
        _shown = current;
        if (_resume && visible && Worker is not { IsCompleted: false }) Start();
        return changed;
    }

    internal void SetPaused(bool paused)
    {
        Paused = paused;
        if (paused) Suspend();
        else Start();
    }

    internal void Suspend()
    {
        _resume = !Paused && CanRun;
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
    }
}
