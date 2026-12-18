using RolltheSpire2.Search.Contracts;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Persistence;

// A query owns its accumulated results. Runs and presets refer to this record;
// no execution plan, authority, or real-game state is retained here.
internal sealed class QueryHistoryEntry
{
    public string Id { get; set; } = "";
    public string QueryKey { get; set; } = "";
    public string EnvironmentFingerprint { get; set; } = "";
    public string RuntimeEnvironmentFingerprint { get; set; } = "";
    public SearchEnvironmentSignature? EnvironmentSignature { get; set; }
    public int IdentityVersion { get; set; }
    public bool EnvironmentKnown { get; set; }
    public WorkbenchSearchDraft Draft { get; set; } = null!;
    public SeedLibraryContext? Context { get; set; }
    public DateTimeOffset LastUsedAtUtc { get; set; }
    public int RunCount { get; set; }
    public SeedScanCoverage? SeedCoverage { get; set; }
    public double ElapsedSeconds { get; set; }
    public List<PersistedSearchResult> Results { get; set; } = [];
    public SearchContinuationSnapshot? Continuation { get; set; }
    public List<SearchContinuationSnapshot> RetainedContinuations { get; set; } = [];
    public List<ManualValidationSourceIdentity> ManualValidationSources { get; set; } = [];
    public List<ManualValidationRecovery> ManualValidationCandidates { get; set; } = [];
    public SearchProgressSnapshot? Progress { get; set; }
    public List<MapSearchProvenance> MapScans { get; set; } = [];

    internal QueryHistoryEntry WithoutResults()
    {
        var copy = (QueryHistoryEntry)MemberwiseClone();
        copy.Results = [];
        return copy;
    }

    internal SearchPresetDefinition AsPreset(string title) =>
        SavedConditions("history:" + Id, title, Draft, LastUsedAtUtc, Context?.GameVersion);

    internal static SearchPresetDefinition SavedConditions(string id, string title, WorkbenchSearchDraft draft,
        DateTimeOffset when, string? gameVersion = null) => new(id, SearchPresetSource.Temporary,
        title, "", draft.Character, draft.Ascension, draft.ToPresetIntent(), SearchQueryProjection.CountConditions(draft.Query), [],
        SearchPresetProbabilitySnapshot.Unavailable(when),
        SearchPresetProvenance.Unknown(gameVersion ?? draft.GameVersion, when), when);
}
