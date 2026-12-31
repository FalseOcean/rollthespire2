using Godot;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private sealed record ResultCheckRow(string Seed, string Key, WorkbenchSearchDraft Draft, Label Label, string OriginalReward,
        bool OriginallyConfirmed, PersistedSearchResult Row);
    private readonly SavedSeedLobbyWatch _resultCheckLobby = new();
    private List<ResultCheckRow> _visibleChecks = [];
    private SearchEnvironmentSignature? _checkedEnvironment;
    private Task<Dictionary<string, PersistedSearchResult>>? _checkingResults;
    private CancellationTokenSource? _resultCheckCancel;
    private Dictionary<string, PersistedSearchResult>? _currentVerdicts;

    private bool EligibleForCurrentCheck(ResultGroup group, PersistedSearchResult saved)
    {
        string? source = RecordDisplayEnvironment.ParseVersion(group.Version) is not null ? group.Version : saved.Context?.GameVersion;
        var before = RecordDisplayEnvironment.ParseVersion(group.Environment?.GameVersionIdentity) ?? RecordDisplayEnvironment.ParseVersion(source);
        var now = RecordDisplayEnvironment.ParseVersion(_persistence.Environment.GameVersionIdentity);
        return RecordDisplayEnvironment.CheckWindow(before, now) == SavedSeedCheckWindow.Recent &&
            _persistence.InDisplayRange(RecordDisplayRange.SameRules, group.Environment, source);
    }

    private string CurrentCheckText(PersistedSearchResult? checkedSeed, bool attempted = false) => checkedSeed?.EffectiveValidationDisposition switch
    {
        SearchDisposition.Match => _text.Get("workbench.matches_now"),
        SearchDisposition.NoMatch => _text.Get("workbench.ruled_out_now"),
        null when !attempted => _text.Get("workbench.not_checked_in_this_environment"),
        _ => _text.Get("issues.result_check_unconfirmed")
    };

    private void SetVisibleResultChecks(List<ResultCheckRow> rows)
    {
        // All visible records have the same original condition identity. Equal seeds share one Exact check.
        if (!ReferenceEquals(_checkedEnvironment, _persistence.Environment) ||
            _visibleChecks.FirstOrDefault()?.Key != rows.FirstOrDefault()?.Key ||
            !_visibleChecks.Select(row => row.Seed).SequenceEqual(rows.Select(row => row.Seed)))
        {
            StopResultCheck();
            _currentVerdicts = null;
            _checkedEnvironment = _persistence.Environment;
        }
        _visibleChecks = rows;
        if (_currentVerdicts is not null) ApplyResultChecks();
    }

    private void StopResultCheck()
    {
        if (_checkingResults is { IsCompletedSuccessfully: false } pending)
            _ = pending.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _resultCheckCancel?.Cancel();
        _resultCheckCancel?.Dispose();
        _resultCheckCancel = null;
        _checkingResults = null;
    }

    private void PollResultChecks(double delta)
    {
        if (!_showResults || _persistence.Runtime.Receiving || _persistence.Runtime.HasSearchInFlight ||
            _persistence.Runtime.HasManualCandidateValidation)
        {
            if (_checkingResults is not null) StopResultCheck();
            return;
        }
        if (!ReferenceEquals(_checkedEnvironment, _persistence.Environment))
        {
            RenderResults();
            return;
        }
        if (_visibleChecks.Count == 0) return;
        var first = _visibleChecks[0];
        if (SavedSeedLobbyWatch.UsesLiveSeats(first.Draft) &&
            _resultCheckLobby.Changed(this, delta, _checkingResults?.IsCompleted == true))
        {
            StopResultCheck();
            _currentVerdicts = null;
            foreach (var row in _visibleChecks)
            {
                row.Label.Text = CurrentCheckText(null, attempted: false);
                row.Label.Visible = !row.OriginallyConfirmed;
            }
        }
        if (_currentVerdicts is not null) return;
        try
        {
            if (_checkingResults is null)
            {
                _resultCheckCancel = new();
                _checkingResults = CheckSavedSeeds(first.Draft, first.Key,
                    _visibleChecks.Select(row => row.Seed).Distinct(StringComparer.Ordinal).ToArray(), _resultCheckCancel.Token);
            }
            if (!_checkingResults.IsCompleted) return;
            _currentVerdicts = _checkingResults.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            _persistence.RecordPresentationFailure(exception, "VisibleResultRecheck", first.Key);
            _currentVerdicts = [];
        }
        StopResultCheck();
        ApplyResultChecks();
    }

    private void ApplyResultChecks()
    {
        foreach (var row in _visibleChecks)
        {
            var current = _currentVerdicts!.GetValueOrDefault(row.Seed);
            var verdict = current?.EffectiveValidationDisposition;
            string pick = verdict == SearchDisposition.Match
                ? SearchResultValidationDisplay.RewardText(current!, _text) : "";
            bool unchanged = verdict == SearchDisposition.Match && row.OriginallyConfirmed && pick == row.OriginalReward;
            row.Label.Visible = !unchanged;
            string detail = verdict == SearchDisposition.NoMatch
                ? SearchMismatchText.Describe(_text, current!.ValidationIssue)
                : pick != row.OriginalReward ? pick : "";
            row.Label.Text = CurrentCheckText(current, attempted: true) + (detail.Length > 0 ? " · " + detail : "");
            row.Label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
    }
}
