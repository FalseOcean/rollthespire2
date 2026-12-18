using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;
using Godot;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private string? _displayedAuxiliaryStatus;
    private Button? _retrySearchSave;
    private Button? _explainIssue;
    private Label? _issueExplanation;
    private string? _explainedBatch;

    private void TryAuxiliary(Action action, string stage)
    { try { action(); _persistence.ResolvePresentationFailure(stage); } catch (Exception exception) { AuxiliaryFailure(exception, stage); } }
    private void AuxiliaryFailure(Exception exception, string stage)
    {
        _persistence.RecordPresentationFailure(exception, stage);
        // Store the issue even if the label itself is no longer renderable.
        try { PresentSearchStatus(_lastProgress); } catch { }
    }
    private void PresentSearchStatus(SearchProgressSnapshot? progress)
    {
        if (_status is null) return;
        var lines = new List<string>();
        var details = new List<string>();
        void AddIssue(string key)
        {
            lines.Add(_text.Get(key));
            details.Add(PlayerIssueText.NoticeDetail(_text, key));
        }
        if (_showResults && progress is not null)
        {
            if (progress.State == SearchRunState.Faulted)
            {
                lines.Add(PlayerIssueText.SearchStopped(_text, progress));
                details.Add(PlayerIssueText.SearchStoppedDetail(_text, progress));
                if (IsVisibleInTree()) _persistence.Runtime.MarkSearchFailureViewed();
            }
            if (progress.ModeledNonHitCount > 0)
                lines.Add(_text.Format("workflow.replay_non_hits", progress.ModeledNonHitCount,
                    ReplayAssumptionPresentation.Describe(_text, progress.ReplayAssumptions)));
        }
        var saveKey = _persistence.UnsavedSearchMessageKey;
        if (saveKey is not null) AddIssue(saveKey);
        if (_retrySearchSave is not null) _retrySearchSave.Visible = saveKey is not (null or "issues.history_write_protected");
        var issues = _persistence.Workspace.AuxiliaryIssues;
        bool HasStage(string stage) => issues.Any(issue => issue.StartsWith(stage + ": ", StringComparison.Ordinal));
        if (HasStage("DraftSave")) AddIssue("issues.draft_save_failed");
        if (_showResults && HasStage("ResultPresentation")) AddIssue("issues.result_display_failed");
        if (_persistence.Runtime.Receiving && HasStage("ResultHandoff")) AddIssue("issues.result_handoff_pending");
        if (_explainIssue is not null && _issueExplanation is not null)
        {
            string body = string.Join("\n\n", details);
            string batch = _persistence.Workspace.ResultBatchId;
            if (_issueExplanation.Text != body || _explainedBatch != batch || !_showResults)
            {
                _issueExplanation.Visible = false;
                _issueExplanation.Text = body;
                _explainIssue.Text = _text.Get("issues.explain_action");
            }
            _explainedBatch = batch;
            _explainIssue.Visible = _showResults && body.Length > 0;
        }
        string status = string.Join("\n", lines);
        _displayedAuxiliaryStatus = status.Length == 0 ? null : status;
        _status.Text = status;
    }
    private void AddFailureDetails(VBoxContainer parent, string caption, string details, string evidence)
    {
        var toggle = _p.Button(caption + " · " + _text.Get("workflow.failure_details"));
        toggle.AddThemeFontSizeOverride("font_size", 14);
        var body = _p.Label(details, 14, true);
        body.Visible = false; body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        toggle.Pressed += () => body.Visible = !body.Visible;
        var copy = _p.Button(_text.Get("issues.copy"));
        copy.Visible = false;
        copy.Pressed += () => DisplayServer.ClipboardSet(evidence);
        toggle.Pressed += () => copy.Visible = body.Visible;
        parent.AddChild(toggle); parent.AddChild(body); parent.AddChild(copy);
    }
    private void RenderPendingCandidates(VBoxContainer parent)
    {
        // Pending execution faults are separate evidence, never results or target credit.
        var owner = _persistence.ActiveHistory;
        // Loading an earlier search may select today's batch for the same query.
        // Its manual retries still belong to the record the player opened, even
        // after that record's original row has fallen out of the last 30 results.
        bool showSource = false;
        if (_persistence.PreferredHistoryId is { } id && id != owner?.Id &&
            _persistence.Workspace.QueryHistory.FirstOrDefault(record => record.Id == id) is { } loaded &&
            (owner?.Draft ?? _persistence.ResultBatch?.Draft ?? _persistence.Workspace.ResultDraft) is { } draft &&
            loaded.QueryKey == (owner?.QueryKey ?? QueryHistoryIdentity.Key(draft)))
        {
            var manual = SearchWorkspace.PendingForHistory(loaded).Where(item => item.Stage == "ManualCandidateCheck").ToArray();
            if (manual.Length > 0)
            {
                showSource = true;
                RenderPendingList(parent, loaded, manual, _text.Get("workflow.pending_loaded_search"), loadedRecord: true);
            }
        }
        RenderPendingList(parent, owner, _persistence.DisplayPendingCandidates,
            showSource ? _text.Get("workflow.pending_current_search") : "");
    }

    private void RenderPendingList(VBoxContainer parent, QueryHistoryEntry? owner,
        IReadOnlyList<SearchPendingCandidate> candidates, string source, bool loadedRecord = false)
    {
        if (candidates.Count == 0) return;
        string caption = _text.Format("workflow.pending_count", candidates.Count);
        if (source.Length > 0 && owner is not null)
            caption = $"{source} · {owner.EnvironmentSignature?.GameVersionIdentity ?? owner.Draft.GameVersion} · " +
                $"{owner.LastUsedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {caption}";
        var title = _p.Label(caption, 18);
        parent.AddChild(title);
        foreach (var pending in candidates)
        {
            bool manual = pending.Stage == "ManualCandidateCheck";
            bool delivery = manual && owner is not null && _persistence.HasManualPendingObservation(owner.Id, pending);
            string history = owner is null ? "" : owner.QueryKey + " / " + owner.EnvironmentFingerprint;
            AddFailureDetails(parent, pending.Seed, _text.Get(delivery ? "issues.candidate_save_pending" :
                manual ? "issues.candidate_pending.detail" : "issues.candidate_resume"),
                pending.Stage + "\n" + pending.FailureCode + "\n" + history + "\n" + pending.ExceptionText + "\nquery=" + pending.QueryFingerprint +
                "\nsnapshot=" + pending.SnapshotFingerprint + "\nfirstFailed=" + pending.FirstFailedAtUtc.ToString("O") +
                "; attempts=" + pending.Attempts);
            if (!manual || owner is null) continue;
            var retry = _p.Button(delivery ? _text.Get("issues.retry_save") : _text.Get("workflow.validate"));
            retry.Name = (loadedRecord ? "RetrySavedManualPending_" : "RetryManualPending_") + pending.Ordinal;
            retry.AddThemeFontSizeOverride("font_size", 14);
            retry.Disabled = _persistence.Runtime.Receiving || _persistence.Runtime.HasManualCandidateValidation ||
                _persistence.Runtime.HasSearchInFlight || _persistence.Runtime.HasManualCandidateDelivery(owner.Id, pending.Seed);
            var action = _persistence.PendingResultAction(owner, pending);
            retry.Disabled |= action is null;
            if (action is not null) retry.Pressed += () => ValidateCandidate(action);
            parent.AddChild(retry);
        }
    }
}
