using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal static class SearchResultBrowse
{
    internal static PersistedSearchResult[] InDisplayOrder(IReadOnlyList<PersistedSearchResult> rows)
    {
        // Buttons retain the order of the displayed page even if the batch keeps growing.
        var ordered = new PersistedSearchResult[rows.Count];
        int next = 0;
        foreach (var row in rows)
            if (!row.IsUnverified) ordered[next++] = row;
        if (next < ordered.Length)
            foreach (var row in rows)
                if (row.IsUnverified) ordered[next++] = row;
        return ordered;
    }

    internal static SearchResultBrowse<T> FromRows<T>(T selected, PersistedSearchResult clicked,
        IEnumerable<PersistedSearchResult> orderedRows,
        Func<PersistedSearchResult, int, int, SearchResultFeedback>? source = null)
    {
        var rows = orderedRows.ToArray();
        int index = Array.IndexOf(rows, clicked);
        // A stale button can still open its own result after the group has replaced that row.
        if (index < 0) { rows = [clicked]; index = 0; }
        return new(selected, index, rows.Select(row => row.Seed).ToArray(),
            source is null ? null : rows.Select((row, i) => source(row, i, rows.Length)).ToArray());
    }
}
