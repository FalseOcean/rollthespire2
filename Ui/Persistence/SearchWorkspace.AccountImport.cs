using System.Security.Cryptography;
using System.Text.Json;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    // A destination with its own search must keep its active cursor and batch.
    // Read each ledger with the normal checkpoint reader, then publish imported
    // histories through the same alternating record slots and atomic index.
    internal static int ImportHistoricalRecords(string sourceState, string targetState)
    {
        var source = new SearchWorkspace(false, sourceState, importing: true);
        var target = new SearchWorkspace(false, targetState, importing: true);
        if (!target.CanSaveQueryHistory || target._unreadableDocuments.Contains(RunFileName) ||
            target._unreadableHistories.Count != 0)
            throw new IOException("Existing search history must be readable before merging an older ledger.");
        int added = 0;
        foreach (var record in source.Workspace.QueryHistory)
        {
            var existing = target.Workspace.QueryHistory.FirstOrDefault(row => row.Id == record.Id);
            if (existing is not null)
            {
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(record, source._checkpointJson);
                if (JsonSerializer.SerializeToUtf8Bytes(existing, target._checkpointJson).AsSpan().SequenceEqual(bytes)) continue;
                string original = record.Id;
                record.Id = original + ":legacy:" + Convert.ToHexString(SHA256.HashData(bytes));
                if (target.Workspace.QueryHistory.Any(row => row.Id == record.Id)) continue;
                foreach (var result in record.Results.Concat(record.ManualValidationCandidates.Select(c => c.Original)))
                    if (result.SourceAssociation is { } association && association.SearchRecordId == original)
                        result.SourceAssociation = association with { SearchRecordId = record.Id };
            }
            target.Workspace.QueryHistory.Add(record);
            target.MarkHistoryDirty(record);
            added++;
        }
        if (added > 0)
        {
            target.FlushWorkspace();
            if (target.HasUnsavedSearchState || target._workspaceDirty)
                throw new IOException("Could not commit imported search history.", target.LastPersistenceFailure);
        }
        return added;
    }
}
