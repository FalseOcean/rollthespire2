using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

// Process-only state. Plans/candidates retain their captured authority here; none
// of these objects are part of the workspace JSON contract.
internal sealed record SearchStartContext(WorkbenchSearchDraft Draft, PreparedSearch Plan,
    SearchEnvironmentSignature Environment, string QueryKey, string EnvironmentFingerprint,
    string HistoryId, string BatchId, DateTimeOffset StartedAtUtc, SeedLibraryContext? Context,
    SearchWorkspace.SearchStartResolution Resolution)
{
    internal ulong? ScanStartOrdinal { get; } =
        !Plan.IsMapped && Beta110SeedCodec.TryParseOrdinal(Plan.CanonicalStartSeed, out ulong start, out _, out _) ? start : null;
}

internal sealed record SearchLiveResult(SearchCandidate Candidate, SearchStartContext Start, PersistedSearchResult Observation);

internal sealed class SearchResultBatch
{
    private readonly List<PersistedSearchResult> _rows;
    private readonly HashSet<string> _seeds;
    private readonly bool _initialDuplicates;

    internal SearchResultBatch(string id, string historyId, WorkbenchSearchDraft? draft,
        SeedLibraryContext? context, IEnumerable<PersistedSearchResult> results)
    {
        Id = id;
        HistoryId = historyId;
        Draft = draft;
        Context = context;
        _rows = results.ToList();
        _seeds = _rows.Select(row => row.Seed).ToHashSet(StringComparer.Ordinal);
        _initialDuplicates = _rows.Count != _seeds.Count;
    }

    internal string Id { get; }
    internal string HistoryId { get; }
    internal WorkbenchSearchDraft? Draft { get; }
    internal SeedLibraryContext? Context { get; }
    internal SearchStartContext? Start { get; set; }
    internal IReadOnlyList<PersistedSearchResult> Results => _rows;
    internal Dictionary<string, SearchLiveResult> LiveResults { get; } = new(StringComparer.Ordinal);

    internal void Accumulate(PersistedSearchResult row)
    {
        if (_seeds.Add(row.Seed)) _rows.Add(row);
        else SearchWorkspace.Accumulate(_rows, row);
    }

    internal PersistedSearchResult? FindResult(string seed)
    {
        // Delivery records the live witness immediately after accumulating the row.
        // Older documents can contain duplicates; keep their first-row lookup.
        if (!_initialDuplicates && _rows.Count > 0 && _rows[^1].Seed == seed) return _rows[^1];
        return _seeds.Contains(seed) ? _rows.FirstOrDefault(row => row.Seed == seed) : null;
    }
}

// The order and membership belong to the source list the player opened.
internal sealed record SearchResultBrowse<T>(T Selected, int Index, IReadOnlyList<string> Seeds,
    IReadOnlyList<SearchResultFeedback>? Sources = null);

// An action transports the original row and its source, rather than looking up
// today's active history, editor or batch after the button is pressed.
internal sealed record SearchResultAction(string BatchId, string HistoryId, PersistedSearchResult Result,
    WorkbenchSearchDraft? Draft, SeedLibraryContext? Context, SeedQueryAssociation? Association,
    SeedLibraryResultProvenance Provenance, SearchLiveResult? Live = null,
    SearchPendingCandidate? Pending = null, PreparedSearch? ValidationPlan = null,
    SearchResultFeedback? Feedback = null);
