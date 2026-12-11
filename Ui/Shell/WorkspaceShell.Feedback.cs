using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Persistence;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private const string FeedbackEmail = "rollthespire2@outlook.com";
    private const string FeedbackReleasesUrl = "https://github.com/FalseOcean/rollthespire2/releases";
    private Button _feedback = null!;
    private Control _feedbackPage = null!;
    private Button _feedbackExport = null!, _feedbackFolder = null!, _feedbackCopy = null!;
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
    private string _feedbackExportMessage = "", _feedbackSubmitMessage = "", _feedbackVersionMessage = "";
    private bool _feedbackShowGitHubLimit;
    private string _feedbackAfterExport = "";

    private void StartFeedbackExport()
    {
        if (_feedbackTask is not null) return;
        _feedbackExportMessage = _feedbackSubmitMessage = "";
        _feedbackShowGitHubLimit = false;
        try
        {
            FeedbackBundleRequest request = CaptureFeedbackRequest();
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

    // Copy existing UI and gameplay observations on the main thread before starting the ZIP worker.
    private FeedbackBundleRequest CaptureFeedbackRequest()
    {
        var warnings = new List<string>();
        var environment = new Dictionary<string, object?> { ["CapturedUtc"] = DateTime.UtcNow,
            ["Rt2Build"] = typeof(WorkspaceShell).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            ["Rt2LoadedAssemblySha256"] = _runtime.AssemblyEvidence.IsExact ? _runtime.AssemblyEvidence.Sha256 : null,
            ["Rt2HashIssue"] = _runtime.AssemblyEvidence.FailureReason,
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
        string? editor = Optional("CurrentEditor", () => _references is null ? null :
            JsonSerializer.Serialize(_references.CaptureDraft().WithoutCapturedAuthority()));
        string? search = Optional("SearchEvidence", () => _persistence?.CaptureSearchFeedbackJson());
        string? analysis = Optional("AnalysisEvidence", () => _predictor?.CaptureFeedbackEvidence() is { } view
            ? JsonSerializer.Serialize(view) : null);
        string? play = Optional("PlayEvidence", () =>
        {
            var observed = FeedbackPlayObservation.Capture(_liveRun);
            return observed.Status == "NoRecentObservation" ? null : JsonSerializer.Serialize(observed);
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
        return new(Path.Combine(PlayerDataFiles.DataRoot, "feedback"), RuntimeLog.LogDirectory,
            RuntimeLog.CurrentLogPath, godotLog, JsonSerializer.Serialize(environment, new JsonSerializerOptions { WriteIndented = true }),
            editor, paths, warnings) { SearchEvidenceJson = search, AnalysisEvidenceJson = analysis, PlayEvidenceJson = play,
                UsesGameLogApi = usesGameLogApi, GameLogText = gameLogText, GodotFileLoggingEnabled = godotFileLoggingEnabled,
                PredictionInputs = _persistence is null ? [] : [_persistence.SearchInputsForExport(),
                    _persistence.AnalysisInputs.ForExport(_predictorController?.LastAttemptedRequestId ?? _predictor?.LastRequest?.RequestId.Serialized)] };
    }

    // Polling keeps every Godot operation on the main thread, including after a tab switch.
    private void PollFeedbackExport()
    {
        if (_feedbackTask is not { IsCompleted: true } task) return;
        _feedbackTask = null;
        string action = _feedbackAfterExport; _feedbackAfterExport = "";
        try { _feedbackResult = task.GetAwaiter().GetResult(); }
        catch (Exception ex)
        {
            RecordFeedbackFailure(ex);
            RefreshFeedback();
            return;
        }
        if (action.Length > 0) RequestFeedbackIssue(action);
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
        if (_feedbackResult is null) return;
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
        if (_feedbackTask is not null) return;
        if (action == "github" && !GameModHelper.CanOpenLink)
        {
            CopyFeedbackIssueLink();
            RefreshFeedback();
            return;
        }
        if (_feedbackResult is not { } result)
        {
            _feedbackAfterExport = action;
            StartFeedbackExport();
            return;
        }
        // The result owns both languages from the exported snapshot. Never recapture the editor here.
        FeedbackIssueText issue = _languageCode == "zh" ? result.ChineseIssue : result.EnglishIssue;
        _feedbackShowGitHubLimit = action == "github" && result.Oversized;
        if (action == "copy")
        {
            DisplayServer.ClipboardSet(issue.Body);
            _feedbackSubmitMessage = "feedback.issue_copied"; RefreshFeedback();
            return;
        }
        string? url = FeedbackIssueTemplate.PrefillUrl(issue);
        if (url is not null && GameModHelper.TryOpenLink(url, "FeedbackIssuePrefill"))
            _feedbackSubmitMessage = "feedback.issue_opened";
        else
        {
            url = FeedbackIssueTemplate.NewIssueUrl + "?title=" + Uri.EscapeDataString(issue.Title);
            if (GameModHelper.TryOpenLink(url, "FeedbackIssueTitle"))
            {
                DisplayServer.ClipboardSet(issue.Body);
                _feedbackSubmitMessage = "feedback.issue_paste";
            }
            else CopyFeedbackIssueLink();
        }
        RefreshFeedback();
    }

    private void CopyFeedbackIssueLink()
    {
        DisplayServer.ClipboardSet(FeedbackIssueTemplate.NewIssueUrl);
        _feedbackSubmitMessage = "feedback.issue_link_copied";
    }
}
