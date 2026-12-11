using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    private SearchWorkspaceDocument ReadWorkspaceDocument(string path) => _historyFiles.WithLock(() => ReadWorkspaceIndexOrLegacy(path));

    private SearchWorkspaceDocument ReadWorkspaceIndexOrLegacy(string path)
    {
        // Keep the byte image that produced these rows, including its BOM and whitespace.
        byte[] original = PlayerDataFiles.ReadAllBytes(path);
        _historyFiles.Observe(path, original);
        using var reader = new StreamReader(new MemoryStream(original));
        using var document = JsonDocument.Parse(reader.ReadToEnd());
        var root = document.RootElement;
        ValidateDocumentVersion(root, maximum: 2);
        if (root.TryGetProperty("HistoryFiles", out var files) && files.ValueKind == JsonValueKind.Object)
            return ReadSearchIndex(root);
        ValidateDocumentVersion(root);
        var rows = root.EnumerateObject().LastOrDefault(p => p.Name.Equals("QueryHistory", StringComparison.OrdinalIgnoreCase)).Value;
        if (rows.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return root.Deserialize<SearchWorkspaceDocument>(_json) ?? throw new InvalidDataException("WorkspaceMissing");

        var records = new List<QueryHistoryEntry>();
        var aliases = new Dictionary<string, string>();
        var issues = new List<Exception>();
        int index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            try
            {
                var entry = row.Deserialize<QueryHistoryEntry>(_json) ?? throw new InvalidDataException("NullHistoryEntry");
                string oldKey = entry.QueryKey;
                bool migrateKey = entry.IdentityVersion < 2;
                NormalizeHistoryEntry(entry);
                if (migrateKey) aliases[oldKey] = entry.QueryKey;
                records.Add(entry);
            }
            catch (Exception error)
            {
                issues.Add(new InvalidDataException($"QueryHistory[{index}]", error));
            }
            index++;
        }

        // The latest batch mirrors the active row. An unreadable active row cannot
        // be restored as an independent legacy batch or supply another query's cursor.
        var envelope = JsonObject.Create(root, new JsonNodeOptions { PropertyNameCaseInsensitive = true })!;
        envelope.Remove("QueryHistory");
        string? activeId = envelope["ActiveHistoryId"]?.GetValue<string>();
        if (issues.Count > 0 && !string.IsNullOrEmpty(activeId) && !records.Any(r => r.Id == activeId))
            foreach (string field in new[] { "ActiveHistoryId", "QueryFingerprint", "Results", "ResultBatchId", "ResultsStartedAtUtc",
                "ResultDraft", "ResultContext", "ResultsSkipExactValidation", "ResultProgress", "ResultContinuation" })
                envelope.Remove(field);
        var workspace = envelope.Deserialize<SearchWorkspaceDocument>(_json) ?? throw new InvalidDataException("WorkspaceMissing");
        workspace.QueryHistory = records;
        workspace.LegacyQueryAliases ??= [];
        foreach (var (oldKey, key) in aliases) workspace.LegacyQueryAliases[oldKey] = key;
        if (issues.Count == 0) return workspace;

        QueryHistoryIssue = $"Unreadable search history entries: {issues.Count}";
        RecordPresentationFailure(new AggregateException(QueryHistoryIssue, issues), "QueryHistoryRead");
        try
        {
            string backup = path + ".recovery-" + Guid.NewGuid().ToString("N");
            PlayerDataFiles.WriteAllBytes(backup, original);
            MarkWorkspaceDirty();
        }
        catch (Exception error)
        {
            // Show readable rows even if storage is full. Do not replace the only original.
            _unreadableDocuments.Add(WorkspaceFileName);
            RememberDocumentFailure(WorkspaceFileName, error, "QueryHistoryBackup");
        }
        return workspace;
    }

    private SearchWorkspaceDocument ReadSearchIndex(JsonElement root)
    {
        var workspace = root.Deserialize<SearchWorkspaceDocument>(_json) ?? throw new InvalidDataException("WorkspaceMissing");
        foreach (var (id, slot) in workspace.HistoryFiles!)
        {
            try
            {
                var file = _historyFiles.Read(id, slot);
                NormalizeHistoryEntry(file.History);
                if (id == workspace.ActiveHistoryId)
                {
                    if (file.Run is not { } run || run.BatchId != workspace.ResultBatchId)
                        throw new InvalidDataException("SearchRecordBatchMismatch");
                    workspace.ResultContext = run.ResultContext;
                    workspace.ResultDraft = run.ResultDraft;
                    workspace.QueryFingerprint = run.QueryFingerprint;
                    workspace.LatestSearchFeedback = run.Feedback;
                    workspace.CommittedCursor = run.Cursor;
                    ProjectActiveHistory(workspace, file.History);
                }
                workspace.QueryHistory.Add(file.History);
            }
            catch (Exception error)
            {
                // Keep the record and all its files indexed for a subsequent reopen.
                _unreadableHistories[id] = slot;
                QueryHistoryIssue = $"Unreadable search history entries: {_unreadableHistories.Count}";
                RecordPresentationFailure(new InvalidDataException("SearchRecord:" + id, error), "QueryHistoryRead");
                if (workspace.ActiveHistoryId == id)
                {
                    ProjectActiveHistory(workspace, null);
                    workspace.ResultBatchId = "";
                    workspace.CommittedCursor = null;
                }
            }
        }
        return workspace;
    }
}
