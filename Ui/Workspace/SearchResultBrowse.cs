using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal static class SearchResultBrowse
{
    internal static SearchResultBrowse<T> FromRows<T>(T selected, PersistedSearchResult clicked,
        IEnumerable<PersistedSearchResult> orderedRows)
    {
        var seeds = new List<string>();
        int index = -1;
        foreach (var row in orderedRows)
        {
            if (ReferenceEquals(row, clicked)) index = seeds.Count;
            seeds.Add(row.Seed);
        }
        // A stale button can still open its own result after the group has replaced that row.
        return index < 0 ? new(selected, 0, [clicked.Seed]) : new(selected, index, seeds);
    }
}
