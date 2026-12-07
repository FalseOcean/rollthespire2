using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Bootstrap;
using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    private const string WorkspaceFileName = "search_workspace.json";
    private const string WorkspacePersistenceStage = "Persistence:" + WorkspaceFileName;
    private const string WorkspaceWriteStage = "PersistenceWrite:" + WorkspaceFileName;
    private readonly string _directory;
    private readonly JsonSerializerOptions _json;
    private readonly Dictionary<string, Exception> _documentFailures = new(StringComparer.OrdinalIgnoreCase);
    internal Exception? LastPersistenceFailure { get; private set; }
    private readonly HashSet<string> _unreadableDocuments = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _checkpointIssueCorrelation = RuntimeLog.SessionId + "/checkpoint/" + Guid.NewGuid().ToString("N");

    private static string WorkbenchFile(SeedSearchEnvironment? mode) =>
        mode == SeedSearchEnvironment.Ordinary ? "query_workbench.ordinary.json" : "query_workbench.json";

    internal WorkbenchSearchDraft? LoadWorkbench() => LoadWorkbench(SearchEnvironment);

    internal WorkbenchSearchDraft? LoadWorkbench(SeedSearchEnvironment mode)
    {
        string file = WorkbenchFile(mode);
        var prepared = _preparedWorkbenchRead;
        _preparedWorkbenchRead = null;
        string path = Path.Combine(_directory, file);
        var current = ReadWorkbenchBytes(path);
        // Always observe the complete current file, including same-size replacements.
        // Only parsing is reused; menu preparation never owns disk freshness.
        var read = prepared is not null && prepared.Path == path && prepared.Revision == Volatile.Read(ref _workbenchReadRevision) &&
            current.Error is null && prepared.SameBytes(current.Bytes)
            ? prepared : ParseWorkbenchRead(path, current.Bytes, current.Error, Volatile.Read(ref _workbenchReadRevision));
        if (read.Error is { } exception)
        {
            if (exception is InvalidDataException { Message: "integration.load_version" })
            {
                _unreadableDocuments.Add(file);
                throw exception;
            }
            if (exception is not InvalidDataException || !exception.Message.StartsWith("UnsupportedFutureSchema:", StringComparison.Ordinal))
                Quarantine(path);
            if (File.Exists(path)) _unreadableDocuments.Add(file);
            RememberDocumentFailure(file, exception);
            throw new InvalidDataException("integration.load_shape", exception);
        }
        return read.Draft;
    }

    internal void SaveWorkbench(global::RolltheSpire2.Ui.Workspace.WorkbenchSearchDraft draft)
    {
        InvalidatePreparedWorkbenchRead();
        bool dirty = true;
        double age = 0;
        string file = WorkbenchFile(draft.Environment ?? SearchEnvironment);
        FlushDocument(ref dirty, ref age, file, draft.WithoutSessionConfiguration().WithoutCapturedAuthority());
        if (dirty) throw new IOException("WorkbenchPersistenceWriteFailed", _documentFailures.GetValueOrDefault(file));
        ResolvePresentationFailure("DraftSave");
        ResolvePresentationFailure("Persistence:" + file);
    }

    internal void RecoverWorkbench(global::RolltheSpire2.Ui.Workspace.WorkbenchSearchDraft draft)
    {
        InvalidatePreparedWorkbenchRead();
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Version is not (1 or 2 or 3 or 4)) throw new InvalidDataException("integration.load_version");
        string file = WorkbenchFile(draft.Environment ?? SearchEnvironment);
        string path = Path.Combine(_directory, file);
        // Explicit recovery is the only operation allowed to replace protected
        // intent. Keep protection until both preservation and commit succeed.
        _unreadableDocuments.Add(file);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(draft.WithoutSessionConfiguration().WithoutCapturedAuthority(), _json);
        if (File.Exists(path))
        {
            string backup = path + ".recovery-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff") + "-" + Guid.NewGuid().ToString("N");
            AtomicFile.WriteAllBytes(backup, File.ReadAllBytes(path));
        }
        // Previously quarantined .corrupt files are deliberately left intact.
        AtomicFile.WriteAllBytes(path, payload);
        _unreadableDocuments.Remove(file);
        _documentFailures.Remove(file);
        LastPersistenceFailure = _documentFailures.Values.LastOrDefault();
        ResolvePresentationFailure("DraftSave");
        ResolvePresentationFailure("Persistence:" + file);
    }

    private T? Load<T>(string fileName, Func<string, T>? read = null) where T : class
    {
        string path = Path.Combine(_directory, fileName);
        if (!File.Exists(path)) return null;
        try
        {
            return read is null ? ReadDocument<T>(path, _json) : read(path);
        }
        catch (Exception ex)
        {
            // A future schema is not corruption. Preserve it in place; likewise
            // never overwrite a file whose failed read/quarantine left it intact.
            if (ex is not InvalidDataException || !ex.Message.StartsWith("UnsupportedFutureSchema:", StringComparison.Ordinal))
                Quarantine(path);
            if (File.Exists(path)) _unreadableDocuments.Add(fileName);
            RememberDocumentFailure(fileName, ex);
            return null;
        }
    }

    internal static UserPreferencesDocument ReadFeaturePreferences(string userDataDirectory)
    {
        string path = Path.Combine(userDataDirectory, "RolltheSpire2", "state", "user_preferences.json");
        if (!File.Exists(path)) return new();
        try { return ReadDocument<UserPreferencesDocument>(path, new() { PropertyNameCaseInsensitive = true }); }
        catch (Exception error)
        {
            RuntimeLog.WarnException("inRunPreferencesReadFailed=true", error);
            // The workspace owns quarantine and recovery of its persisted files.
            return new();
        }
    }

    private static T ReadDocument<T>(string path, JsonSerializerOptions options) where T : class
    {
        string json = File.ReadAllText(path);
        using var header = JsonDocument.Parse(json);
        ValidateDocumentVersion(header.RootElement);
        return JsonSerializer.Deserialize<T>(json, options) ?? throw new InvalidDataException("PersistenceDocumentNull");
    }

    private static void ValidateDocumentVersion(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return;
        foreach (var field in root.EnumerateObject())
            if (field.Name.Equals("SchemaVersion", StringComparison.OrdinalIgnoreCase) &&
                field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out int version) && version > SchemaVersion)
                throw new InvalidDataException($"UnsupportedFutureSchema:{version}");
    }

    private void Quarantine(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            string quarantined = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
            File.Move(path, quarantined, overwrite: false);
        }
        catch (Exception exception)
        {
            RecordPresentationFailure(exception, "PersistenceQuarantine");
        }
    }

    private void FlushDocument<T>(ref bool dirty, ref double age, string fileName, T document)
    {
        if (!dirty) return;
        if (WriteNow(fileName, document)) dirty = false;
        age = 0d;
    }

    private bool WriteNow<T>(string fileName, T document)
    {
        if (_unreadableDocuments.Contains(fileName))
        {
            if (!_documentFailures.ContainsKey(fileName))
                RememberDocumentFailure(fileName, new InvalidDataException("PersistenceDocumentProtected:" + fileName));
            return false;
        }
        try
        {
            string path = Path.Combine(_directory, fileName);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(document, _json);
            AtomicFile.WriteAllBytes(path, payload);
            _documentFailures.Remove(fileName);
            LastPersistenceFailure = _documentFailures.Values.LastOrDefault();
            return true;
        }
        catch (Exception ex)
        {
            RememberDocumentFailure(fileName, ex, fileName == WorkspaceFileName ? WorkspaceWriteStage : null);
            return false;
        }
    }

    internal static bool IsWorkspaceWriteIssue(string detail)
    {
        if (detail.StartsWith(WorkspaceWriteStage + ": ", StringComparison.Ordinal)) return true;
        // Older builds recorded writes and reads under one stage. Only the
        // outer call site identifies a write that this commit recovers.
        if (!detail.StartsWith(WorkspacePersistenceStage + ": ", StringComparison.Ordinal)) return false;
        var stack = detail.AsSpan().TrimEnd();
        return stack[(stack.LastIndexOf('\n') + 1)..].Contains(
            "RolltheSpire2.Ui.Workspace.SearchWorkspace.WriteNow[", StringComparison.Ordinal);
    }

    private void PersistenceNotice(Action write)
    { try { write(); } catch (Exception exception) { RecordPresentationFailure(exception, "PersistenceDiagnostics"); } }
    private void RememberDocumentFailure(string fileName, Exception exception, string? stage = null)
    {
        _documentFailures[fileName] = exception;
        LastPersistenceFailure = exception;
        RecordPresentationFailure(exception, stage ?? "Persistence:" + fileName);
    }
    internal void RecordPresentationFailure(Exception exception, string stage, string? seed = null)
    {
        // Diagnostics are evidence, never an additional admission or terminal owner.
        try
        {
            bool checkpoint = stage == WorkspaceWriteStage;
            string messageKey = stage switch
            {
                WorkspaceWriteStage => Runtime.Receiving ? "issues.progress_save_continues" : "issues.progress_save_failed",
                "DraftSave" => "issues.draft_save_failed",
                "WorkbenchRestore" => "integration.load_shape",
                "ManualValidationSetup" => "issues.manual_validation_setup_failed",
                "QueryAdmission" => "integration.rejected",
                _ => "workflow.auxiliary_issue"
            };
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(exception, "SearchWorkspaceAuxiliaryFailed",
                "SearchWorkspace", stage, messageKey,
                Infrastructure.Diagnostics.RuntimeIssueSeverity.Warning, checkpoint ? _checkpointIssueCorrelation : seed);
        }
        catch { /* The original exception remains in memory below if diagnostics fail. */ }
        string detail = stage + ": " + exception;
        if (_workspace is { } workspace && !workspace.AuxiliaryIssues.Contains(detail, StringComparer.Ordinal))
        {
            workspace.AuxiliaryIssues.Add(detail);
            ResultsRevision++;
            MarkWorkspaceDirty();
        }
        if (!_auxiliaryFailures.Contains(detail, StringComparer.Ordinal)) _auxiliaryFailures.Add(detail);
        try { RuntimeLog.Warn("searchWorkspaceAuxiliaryFailed=true;stage=" + stage + ";seed=" + seed + ";exception=" + exception); }
        catch { /* Logging cannot take ownership of a valid search. */ }
    }
    private readonly List<string> _auxiliaryFailures = [];
    internal IReadOnlyList<string> AuxiliaryFailures => _auxiliaryFailures;
    internal void ResolvePresentationFailure(string stage) => ResolvePresentationFailure(stage, _ => true);
    internal bool ResolvePresentationFailure(string stage, Predicate<string> recoveredByThisOperation)
    {
        if (_workspace is not { } workspace) return false;
        // AuxiliaryIssues is the saved unresolved notice, not an error history.
        // Recovery of one responsibility does not resolve another stage, pending
        // candidate, execution failure or an unsuccessful write.
        string prefix = stage + ": ";
        var recovered = workspace.AuxiliaryIssues.Where(detail => detail.StartsWith(prefix, StringComparison.Ordinal) &&
            recoveredByThisOperation(detail)).ToArray();
        foreach (string detail in recovered)
        {
            if (!_auxiliaryFailures.Contains(detail, StringComparer.Ordinal)) _auxiliaryFailures.Add(detail);
            // Preserve loaded legacy evidence in the existing operational log
            // before withdrawing its current-failure notice. Do not invent a new
            // exception or replace the original stage/stack with a recovery code.
            try { RuntimeLog.TryBackgroundInfo("searchWorkspaceAuxiliaryRecovered=true;stage=" + stage + ";originalJson=" + RuntimeLog.SafeJson(detail)); }
            catch { /* Original evidence remains in memory and its originating log. */ }
        }
        if (recovered.Length == 0) return false;
        if (stage == WorkspaceWriteStage)
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.MarkRecovered("SearchWorkspaceAuxiliaryFailed",
                "SearchWorkspace", stage, _checkpointIssueCorrelation);
        foreach (string detail in recovered) workspace.AuxiliaryIssues.Remove(detail);
        // A successful render may have included the old notice just before it
        // recovered. Give the existing projection poll a revision to withdraw it.
        ResultsRevision++;
        MarkWorkspaceDirty();
        return true;
    }
}
