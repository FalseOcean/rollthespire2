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
        Beta110SeedCodec.TryParseOrdinal(Plan.CanonicalStartSeed, out ulong start, out _, out _) ? start : null;
}

internal sealed record SearchLiveResult(SearchCandidate Candidate, SearchStartContext Start, PersistedSearchResult Observation);

internal sealed class SearchResultBatch(string id, string historyId, WorkbenchSearchDraft? draft,
    SeedLibraryContext? context, IEnumerable<PersistedSearchResult> results)
{
    internal string Id { get; } = id;
    internal string HistoryId { get; } = historyId;
    internal WorkbenchSearchDraft? Draft { get; } = draft;
    internal SeedLibraryContext? Context { get; } = context;
    internal SearchStartContext? Start { get; set; }
    internal List<PersistedSearchResult> Results { get; } = results.ToList();
    internal Dictionary<string, SearchLiveResult> LiveResults { get; } = new(StringComparer.Ordinal);
}

// The order and membership belong to the source list the player opened.
internal sealed record SearchResultBrowse<T>(T Selected, int Index, IReadOnlyList<string> Seeds);

// An action transports the original row and its source, rather than looking up
// today's active history, editor or batch after the button is pressed.
internal sealed record SearchResultAction(string BatchId, string HistoryId, PersistedSearchResult Result,
    WorkbenchSearchDraft? Draft, SeedLibraryContext? Context, SeedQueryAssociation? Association,
    SeedLibraryResultProvenance Provenance, SearchLiveResult? Live = null,
    SearchPendingCandidate? Pending = null, PreparedSearch? ValidationPlan = null);
