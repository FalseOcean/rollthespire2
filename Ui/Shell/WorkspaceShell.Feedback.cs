using System.Runtime.InteropServices;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private const string FeedbackEmail = "rollthespire2@outlook.com";
    private const string FeedbackReleasesUrl = "https://github.com/FalseOcean/rollthespire2/releases";
    private Button _feedback = null!;
    private Control _feedbackPage = null!;
    private Button _feedbackExport = null!, _feedbackFolder = null!, _feedbackCopy = null!;
    private Button? _feedbackRecover;
    private Label _feedbackOrigin = null!;
    private Button _feedbackIssue = null!, _feedbackCopyIssue = null!;
    private Label _feedbackStatus = null!, _feedbackFileName = null!, _feedbackFileSize = null!, _feedbackWarnings = null!;
    private Label _feedbackExportReceipt = null!, _feedbackSubmitReceipt = null!, _feedbackVersionReceipt = null!;
    private Control _feedbackArtifact = null!, _feedbackDetails = null!;
    private Button _feedbackDetailsToggle = null!;
    private LineEdit _feedbackPath = null!;
    private readonly List<(Label Label, string Key)> _feedbackLabels = [];
    private readonly List<(Button Button, string Key)> _feedbackButtons = [];
    private Task<FeedbackBundleResult>? _feedbackTask;
    private FeedbackBundleResult? _feedbackResult;
    private Task<FeedbackBundleRecoveryResult>? _feedbackRecovery;
    private RecoveredFeedbackBundle? _feedbackPrevious;
    private (Task<FileStream?> Check, Action Use)? _feedbackAttachmentAction;
    private string? FeedbackPath => _feedbackResult?.Path ?? _feedbackPrevious?.Path;
    private string _feedbackExportMessage = "", _feedbackSubmitMessage = "", _feedbackVersionMessage = "";
    private bool _feedbackShowGitHubLimit;
    private string _feedbackAfterExport = "";

    private void ClearFeedbackSelection()
    {
        _feedbackRecovery = null;
        CancelFeedbackAttachmentAction();
        _feedbackPrevious = null;
        _feedbackResult = null;
        _feedbackExportMessage = _feedbackSubmitMessage = "";
        _feedbackShowGitHubLimit = false;
    }

    private bool CheckFeedbackSelection()
    {
        if (FeedbackPath is not { } path) return true;
        if (!PlayerDataFiles.CanShowFolder && _feedbackPrevious is null) return true;
        try
        {
            if (Path.GetDirectoryName(path) == Path.Combine(PlayerDataFiles.DataRoot, "feedback")) return true;
        }
        catch (Exception ex) { RecordFeedbackReadFailure(ex, "CheckAccount"); }
        ClearFeedbackSelection();
        _feedbackExportMessage = "feedback.account_changed";
        return false;
    }

    private void CheckFeedbackAttachment(string path, Action use)
    {
        if (_feedbackAttachmentAction is not null) return;
        var attachment = _feedbackResult?.Attachment ?? _feedbackPrevious?.Attachment;
        _feedbackExportMessage = _feedbackSubmitMessage = "";
        _feedbackShowGitHubLimit = false;
        _feedbackAttachmentAction = (Task.Run(() => attachment?.OpenMatching(path)), use);
        RefreshFeedback();
    }

    private void CancelFeedbackAttachmentAction()
    {
        if (_feedbackAttachmentAction is not { } action) return;
        _feedbackAttachmentAction = null;
        // A page exit or a new export can drop the request before the worker returns its file.
        _ = action.Check.ContinueWith(static check =>
        {
            if (check.IsCompletedSuccessfully) check.Result?.Dispose();
            else _ = check.Exception;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void CopyFeedbackPath()
    {
        if (!CheckFeedbackSelection() || FeedbackPath is not { } path) { RefreshFeedback(); return; }
        CheckFeedbackAttachment(path, () =>
        {
            DisplayServer.ClipboardSet(path);
            _feedbackExportMessage = "feedback.copied";
        });
    }

    private void StartFeedbackExport()
    {
        if (_feedbackTask is not null) return;
        EditDescription();
        // Retire the attachment and any pending read before capture. A failed
        // capture or ZIP write must never leave an earlier report selected.
        ClearFeedbackSelection();
        try
        {
            FeedbackBundleRequest request = CaptureFeedbackRequest();
            _exportRevision = _feedbackRevision;
            _feedbackTask = Task.Run(() =>
            {
                try { return FeedbackBundle.Export(request); }
                catch (Exception ex)
                {
                    RuntimeIssueLedger.Current.Record(ex, "FeedbackExportFailed", "WorkspaceShell.Feedback", "ExportWorker",
                        "runtime.issue.feedback_export_failed");
                    throw;
                }
            });
            // The worker records and this observer consumes task failure even if
            // the shell is closed before its main-thread poll can show a receipt.
            _ = _feedbackTask.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        catch (Exception ex) { _feedbackAfterExport = ""; RecordFeedbackFailure(ex); }
        RefreshFeedback();
    }

    private void RecoverFeedbackBundle()
    {
        if (!PlayerDataFiles.CanShowFolder || _feedbackTask is not null || _feedbackRecovery is not null ||
            FeedbackPath is not null) return;
        ClearFeedbackSelection();
        try
        {
            string root = PlayerDataFiles.DataRoot;
            _feedbackRecovery = Task.Run(() =>
            {
                try { return FeedbackBundleRecovery.ReadLatest(root); }
                catch (Exception ex)
                {
                    RecordFeedbackReadFailure(ex, "ReadArchive");
                    return new FeedbackBundleRecoveryResult(FeedbackBundleRecoveryStatus.Unavailable);
                }
            });
        }
        catch (Exception ex)
        {
            RecordFeedbackReadFailure(ex, "ResolveAccount");
            _feedbackExportMessage = "feedback.previous.failed";
        }
        RefreshFeedback();
    }

    private static void RecordFeedbackReadFailure(Exception ex, string stage) =>
        RuntimeIssueLedger.Current.Record(ex, "FeedbackArchiveRecoveryFailed", "WorkspaceShell.Feedback",
            stage, "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);

    // Copy existing UI and gameplay observations on the main thread before starting the ZIP worker.
    private FeedbackBundleRequest CaptureFeedbackRequest()
    {
        var warnings = new List<string>();
        var assembly = _runtime.AssemblyEvidence;
        var environment = new Dictionary<string, object?> { ["CapturedUtc"] = DateTime.UtcNow,
            ["Rt2Build"] = assembly.Build.Length > 0 ? assembly.Build : null,
            ["Rt2LoadedModuleId"] = assembly.LoadedModuleId != Guid.Empty ? assembly.LoadedModuleId.ToString("D") : null,
            ["Rt2StartupFileSha256"] = assembly.HasStartupFileHash ? assembly.StartupFileSha256 : null,
            ["Rt2HashIssue"] = assembly.FailureReason,
            ["GameVersion"] = _runtime.Detection.DisplayVersion, ["Profile"] = _runtime.Profile.ProfileId.ToString(),
            ["OS"] = RuntimeInformation.OSDescription, ["Architecture"] = RuntimeInformation.ProcessArchitecture.ToString(),
            ["DotNet"] = RuntimeInformation.FrameworkDescription, ["SearchRunning"] = _references?.HasActiveSearch == true };
        void Capture(string name, Func<object?> capture)
        {
            try { environment[name] = capture(); }
            catch (Exception ex) { CaptureIssue(name, ex); }
        }
        void CaptureIssue(string name, Exception ex)
        {
            warnings.Add(name + ": " + ex.ToString());
            RuntimeIssueLedger.Current.Record(ex, "FeedbackMetadataCaptureFailed", "WorkspaceShell.Feedback", name,
                "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning);
        }
        Capture("Godot", () => Engine.GetVersionInfo()["string"].AsString());
        Capture("ConfiguredRenderingMethod", () => RenderingEnvironmentEvidence.ConfiguredRenderingMethod());
        Capture("RenderingMethod", () => RenderingServer.GetCurrentRenderingMethod());
        Capture("RenderingDriver", () => RenderingServer.GetCurrentRenderingDriverName());
        Capture("GPU", () => RenderingServer.GetVideoAdapterName());
        Capture("HostHardware", RenderingEnvironmentEvidence.CaptureHostHardware);
        Capture("AdapterApiVersion", () => RenderingServer.GetVideoAdapterApiVersion());
        Capture("AdapterDriver", () => RenderingEnvironmentEvidence.CaptureDriver());
        Capture("SearchModePreference", () => _persistence?.Preferences.SearchMode);
        Capture("GpuInitialization", () => Search.FamilyExecution.FamilyDeviceProfileFoundation.Initialization.Capture());
        Capture("SearchDiagnostics", () => _references?.CaptureSearchDiagnostics());
        Capture("OperationalLog", () => new { RuntimeLog.CurrentLogPath, RuntimeLog.LastFailureCode, RuntimeLog.LastFailureDetail });
        Capture("Mods", () => MegaCrit.Sts2.Core.Modding.ModManager.Mods.Select(m => new {
            Id = m.manifest?.id, Name = m.manifest?.name, Version = m.manifest?.version,
            State = m.state.ToString(), Source = m.modSource.ToString() }).ToArray());
        string? Optional(string name, Func<string?> read)
        {
            try { return read(); }
            catch (Exception ex) { CaptureIssue(name, ex); return null; }
        }
        var subject = _reportedResult;
        if (subject is not null) warnings.AddRange(subject.Warnings);
        string? editor = subject is not null ? null : Optional("CurrentEditor", () => _references is null ? null :
            JsonSerializer.Serialize(_references.CaptureDraft().WithoutCapturedAuthority()));
        string? search = subject is not null ? subject.Search : Optional("SearchEvidence", () => _persistence?.CaptureSearchFeedbackJson());
        string? seedCheck = subject is not null ? null : _persistence?.CaptureSeedCheckFeedbackJson(warnings);
        string? analysis = subject is not null ? subject.Analysis : Optional("AnalysisEvidence", () =>
            _predictor?.CaptureFeedbackEvidence(detailed: true) is { } view
                ? JsonSerializer.Serialize(view, RolltheSpire2.Ui.Workspace.SearchFeedbackAttempt.Json) : null);
        string? play = subject is not null ? null : Optional("PlayEvidence", () =>
        {
            var observed = FeedbackPlayObservation.Capture(_liveRun);
            var operations = InRunOperations.NeowOperationHoverController.CaptureFeedback(observed.RunId);
            if (_liveRun is null && observed.Status == "NoRecentObservation" && operations is null) return null;
            var active = _liveRun;
            // Observe only the native facts needed for comparison. Never
            // serialize the run, save, platform ids or the users' names.
            var live = new Dictionary<string, JsonElement>();
            void Add(string name, Func<object?> read)
            {
                try { live[name] = JsonSerializer.SerializeToElement(read(), Ui.Workspace.SearchFeedbackAttempt.Json); }
                catch (Exception error) { CaptureIssue("LiveRun." + name, error); }
            }
            if (operations is not null) Add("OperationPredictions", () => operations);
            if (active is not null)
            {
                Add("Seats", () => active.Players.Select((p, slot) => new
                {
                    Slot = slot, Character = p.Character.Id.ToString(), RelicsAtCapture = p.Relics.Select(r => r.Id.ToString())
                }));
                Add("Location", () => new { Act = active.CurrentActIndex + 1, Floor = active.TotalFloor,
                    Room = active.CurrentRoom?.GetType().Name, Ascension = active.AscensionLevel });
                Add("GeneratedRoomsAndMenus", () => LiveRunPredictionPremises.Capture(active));
                Add("MapPrediction", () => InRunMap.InRunMapPredictionPanel.CaptureFeedback(active));
                if (active is MegaCrit.Sts2.Core.Runs.RunState native)
                {
                    Add("Walked", () => native.VisitedMapCoords.Select(c => new { Column = c.col, Row = c.row }));
                    if (native.Map is not null)
                        Add("GeneratedMap", () => Infrastructure.Snapshots.PredictorLiveRunCapture.Map(native));
                }
            }
            return JsonSerializer.Serialize(new { observed.Status, observed.Selection, observed.RunId, observed.RequestedSeed,
                observed.Records, AtExport = live }, Ui.Workspace.SearchFeedbackAttempt.Json);
        });
        string godotLog = "";
        bool? godotFileLoggingEnabled = null;
        bool usesGameLogApi = GameModHelper.CanReadGameLog;
        string? gameLogText = null;
        if (usesGameLogApi)
            gameLogText = Optional("GameLog", GameModHelper.GetLogText);
        else
        {
            try
            {
                godotLog = ProjectSettings.GlobalizePath(ProjectSettings.GetSettingWithOverride("debug/file_logging/log_path").AsString());
                godotFileLoggingEnabled = ProjectSettings.GetSettingWithOverride("debug/file_logging/enable_file_logging").AsBool();
                environment["GodotFileLoggingEnabled"] = godotFileLoggingEnabled;
                if (godotFileLoggingEnabled == false)
                    warnings.Add("Godot file logging is disabled; files may be from an earlier run.");
            }
            catch (Exception ex) { CaptureIssue("GodotLogPath", ex); }
        }
        environment["RuntimeIssues"] = RuntimeIssueLedger.Current.Snapshot();
        OperationalFileLog.Flush();
        if (RuntimeLog.LastFailureCode.Length > 0) warnings.Add(RuntimeLog.LastFailureCode);
        string userData = OS.GetUserDataDir();
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        paths[System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)] = "<USER_HOME>";
        paths[userData] = "<GAME_USER_DATA>";
        paths[PlayerDataFiles.DataRoot] = "<RT2_DATA>";
        var batchId = subject is not null ? subject.Focus.BatchId : _persistence?.Workspace.LatestSearchFeedback?.BatchId;
        var analysisId = subject is not null ? subject.Focus.RequestId : _predictorController?.LastAttemptedRequestId;
        bool explicitAnalysis = subject is not null || _predictorController?.LastAnalysisAttempt is not null;
        FeedbackInputAttachment[] inputs = _persistence is null ? [] : [
            subject is null ? _persistence.SearchInputsForExport() :
                SelectedInput(_persistence.SearchInputs, "search", batchId, subject.LinkIssue),
            explicitAnalysis ? SelectedInput(_persistence.AnalysisInputs, "analysis", analysisId, "NoInputsForAttempt") :
                _persistence.AnalysisInputs.ForExport(_predictor?.LastRequest?.RequestId.Serialized)];
        return new(Path.Combine(PlayerDataFiles.DataRoot, "feedback"), RuntimeLog.LogDirectory,
            RuntimeLog.CurrentLogPath, godotLog, JsonSerializer.Serialize(environment, new JsonSerializerOptions { WriteIndented = true }),
            editor, paths, warnings) { SearchEvidenceJson = search, AnalysisEvidenceJson = analysis, PlayEvidenceJson = play,
                SeedCheckEvidenceJson = seedCheck,
                UsesGameLogApi = usesGameLogApi, GameLogText = gameLogText, GodotFileLoggingEnabled = godotFileLoggingEnabled,
                Description = FeedbackDescription, ComparisonJson = subject?.Comparison, Focus = subject?.Focus,
                History = _persistence?.Feedback.ForExport(_persistence.SearchInputs, _persistence.AnalysisInputs,
                    subject?.Focus, inputs[0].PinnedId, inputs[1].PinnedId),
                PredictionInputs = inputs };
    }

    // Polling keeps every Godot operation on the main thread, including after a tab switch.
    private void PollFeedbackExport()
    {
        if (_feedbackAttachmentAction is { Check.IsCompleted: true } action)
        {
            _feedbackAttachmentAction = null;
            FileStream? file = null;
            try { file = action.Check.GetAwaiter().GetResult(); }
            catch (Exception ex) { RecordFeedbackReadFailure(ex, "VerifyAttachment"); }
            using (file)
            {
                if (CheckFeedbackSelection())
                {
                    if (file is not null) action.Use();
                    else
                    {
                        ClearFeedbackSelection();
                        _feedbackExportMessage = "feedback.attachment_unavailable";
                    }
                }
            }
            RefreshFeedback();
            return;
        }
        if (_feedbackRecovery is { IsCompletedSuccessfully: true } read)
        {
            _feedbackRecovery = null;
            var outcome = read.Result;
            if (outcome is { Status: FeedbackBundleRecoveryStatus.Recovered, Bundle: { } previous })
                _feedbackPrevious = previous;
            else
                _feedbackExportMessage = outcome.Status == FeedbackBundleRecoveryStatus.NotFound
                    ? "feedback.previous.missing" : "feedback.previous.failed";
            RefreshFeedback();
            return;
        }
        if (_feedbackTask is not { IsCompleted: true } task) return;
        _feedbackTask = null;
        if (_exportRevision != _feedbackRevision) { RefreshFeedback(); return; }
        string afterExport = _feedbackAfterExport; _feedbackAfterExport = "";
        try { _feedbackResult = task.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            RecordFeedbackFailure(ex);
            RefreshFeedback();
            return;
        }
        if (afterExport.Length > 0) RequestFeedbackIssue(afterExport);
        else if (PlayerDataFiles.CanShowFolder) OpenFeedbackFolder();
        else RefreshFeedback();
    }

    private void RecordFeedbackFailure(Exception ex)
    {
        _feedbackExportMessage = "feedback.failed";
        RuntimeIssueLedger.Current.Record(ex, "FeedbackExportFailed", "WorkspaceShell.Feedback", "CompletionOrStart",
            "runtime.issue.feedback_export_failed");
    }
    private void OpenFeedbackFolder()
    {
        if (!CheckFeedbackSelection() || FeedbackPath is null) { RefreshFeedback(); return; }
        _feedbackExportMessage = PlayerDataFiles.TryShowFolder() ? "feedback.folder_location" : "feedback.open_failed";
        RefreshFeedback();
    }

    private void OpenFeedbackReleases()
    {
        _feedbackVersionMessage = "";
        if (!GameModHelper.TryOpenLink(FeedbackReleasesUrl, "FeedbackVersions"))
        {
            DisplayServer.ClipboardSet(FeedbackReleasesUrl);
            _feedbackVersionMessage = "feedback.versions.link_copied";
        }
        RefreshFeedback();
    }

    private void RequestFeedbackIssue(string action)
    {
        if (_feedbackTask is not null || _feedbackRecovery is not null) return;
        EditDescription();
        if (!CheckFeedbackSelection()) { RefreshFeedback(); return; }
        if (action == "github" && !GameModHelper.CanOpenLink)
        {
            CopyFeedbackIssueLink();
            RefreshFeedback();
            return;
        }
        if (FeedbackPath is not { } path)
        {
            _feedbackAfterExport = action;
            StartFeedbackExport();
            return;
        }
        CheckFeedbackAttachment(path, () => SubmitFeedbackIssue(action));
    }

    private void SubmitFeedbackIssue(string action)
    {
        if (action == "github")
        {
            if (GameModHelper.TryOpenLink(FeedbackIssueTemplate.PublicUrl(_languageCode), "FeedbackIssue"))
                _feedbackSubmitMessage = "feedback.issue_opened";
            else CopyFeedbackIssueLink();
            return;
        }
        _feedbackShowGitHubLimit = _feedbackResult?.Oversized == true || _feedbackPrevious?.Oversized == true;
        if (action == "copy")
        {
            DisplayServer.ClipboardSet(_feedbackPrevious is { } previous
                ? FeedbackIssueTemplate.RecoveredSummary(_languageCode, previous)
                : _feedbackResult!.Issue(_languageCode).Body);
            _feedbackSubmitMessage = "feedback.issue_copied";
            return;
        }
    }

    private void CopyFeedbackIssueLink()
    {
        DisplayServer.ClipboardSet(FeedbackIssueTemplate.NewIssueUrl);
        _feedbackSubmitMessage = "feedback.issue_link_copied";
    }
}
