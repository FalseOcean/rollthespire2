using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Contracts;

public enum SearchSeedRange { Natural, Extended }

public sealed record SearchRunOptions(
    string StartSeed,
    long ScanCount,
    int TargetMatchCount,
    int WorkerCount,
    bool IncludeDiagnostics = true,
    bool SkipExactValidation = false,
    IReadOnlyList<string>? ManualFamilyOrder = null,
    MapLossyOptions? MapLossy = null,
    int GpuRootBatchSize = 0,
    bool UseCompatibleSeedHash = false,
    SearchSeedRange SeedRange = SearchSeedRange.Natural,
    bool AllowMappedCandidates = false,
    ulong? MappedStartOrdinal = null,
    bool ShowBlockedSeeds = false)
{
    // A hint for pricing new scans only. Saved work binds its actual
    // source, independently of the device available on resume.
    internal bool CpuOnly { get; init; }

    // Bind an explicit ordinal or an outstanding receipt to its original enumeration.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? MappedSourceIdentity { get; init; }
}

public static class GpuRootBatchSizes
{
    public static IReadOnlyList<int> Supported { get; } =
        Array.AsReadOnly(new[] { 0, 1 << 24, 1 << 25, 1 << 26, 1 << 27 });

    public static int Normalize(int value) => Supported.Contains(value) ? value : 0;
}

/// <summary>Frozen authored requirements and domain computation inputs, independent of a scan schedule.</summary>
public sealed record SearchModel(
    CompiledSearch CompiledSearch,
    ExactSearchEvaluationProjection Evaluation,
    CombatRewardRoutePolicyContract CombatRewardRoutePolicy,
    string SnapshotFingerprint)
{
    internal IReadOnlyList<RolltheSpire2.Core.Neow.NeowChoiceResult>? PartyOpeningChoices { get; init; }
    internal RolltheSpire2.Core.Rewards.CombatRewardPoolPreparation? RewardPoolPreparation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal RolltheSpire2.Search.FamilyExecution.VariantOpeningPreparation? VariantOpening { get; init; }
    internal RolltheSpire2.Search.Runtime.ShionExactTrialOptions ExactOptions { get; init; } =
        RolltheSpire2.Search.Runtime.ShionExactTrialOptions.Default;
    public bool IncludeDiagnostics { get; init; } = true;
    public RuntimeProfileId ProfileId => CompiledSearch.Context.ProfileId;
    public ModelKey CharacterKey => CompiledSearch.Context.CharacterKey;
    public int Ascension => CompiledSearch.Context.Ascension;
    public RuntimeContextAuthoritySnapshot Authority => CompiledSearch.Context.Authority;
    public GameVersionDetection Detection => CompiledSearch.Context.Detection;
}

/// <summary>The admitted model and a separately owned scan schedule. Only the session receives both.</summary>
public sealed record PreparedSearch(
    SearchModel Model,
    SearchRunOptions RunOptions,
    string CanonicalStartSeed,
    long ResolvedScanCount,
    string SnapshotFingerprint)
{
    internal FamilyExecution.SearchCandidateSource CandidateSource { get; init; } = FamilyExecution.SearchCandidateSource.Text;
    internal ulong MappedStartOrdinal { get; init; }
    internal bool IsMapped => CandidateSource.Kind != FamilyExecution.SearchCandidateKind.Text;
    internal bool ShowBlockedSeeds => RunOptions.SeedRange == SearchSeedRange.Extended && RunOptions.ShowBlockedSeeds;
    internal bool ExtendedDelivery => RunOptions.SeedRange == SearchSeedRange.Extended && (IsMapped || ShowBlockedSeeds);
    // Display in ordinary text trials with the same expected number of deliverable results.
    // A text scan already uses that unit. Never scale the actual cursor or the ETA input.
    internal double EquivalentScanFactor => !IsMapped ? 1d :
        FamilyExecution.SearchCandidateSource.DeliveryCoverage(CandidateSource.Kind, ExtendedDelivery) /
        FamilyExecution.SearchCandidateSource.DeliveryCoverage(FamilyExecution.SearchCandidateKind.Text, ExtendedDelivery) /
        CandidateSource.Density;
    internal string SourceIdentity => IsMapped || RunOptions.SeedRange == SearchSeedRange.Extended
        ? RunOptions.SeedRange + (ShowBlockedSeeds ? ":all:" : ":clean:") + CandidateSource.Identity : "";
    internal ulong OrdinalLimit => IsMapped ? CandidateSource.Count : FamilyExecution.Beta110SeedCodec.SpaceSize;
    public long ScanCount => ResolvedScanCount;
    public int TargetMatchCount => RunOptions.TargetMatchCount;
    public int WorkerCount => RunOptions.WorkerCount;
    public MapLossyOptions MapLossy => RunOptions.MapLossy ?? MapLossyOptions.Default;
}

/// <summary>Physical preferences are captured once; they contain no authored query or scan range.</summary>
internal sealed record FilterExecutionPreferences(int WorkerCount, bool SkipExactValidation,
    MapLossyOptions MapLossy, int GpuRootBatchSize = 0, bool UseCompatibleSeedHash = false)
{
    internal FamilyExecution.SearchCandidateSource Source { get; init; } = FamilyExecution.SearchCandidateSource.Text;
    internal static FilterExecutionPreferences From(PreparedSearch plan) =>
        From(plan.RunOptions) with { Source = plan.CandidateSource };
    internal static FilterExecutionPreferences From(SearchRunOptions options) =>
        new(options.WorkerCount, options.SkipExactValidation, options.MapLossy ?? MapLossyOptions.Default,
            GpuRootBatchSizes.Normalize(options.GpuRootBatchSize), options.UseCompatibleSeedHash);
}

public sealed record SearchPreparationResult(
    bool Success,
    PreparedSearch? Plan,
    SearchDisposition Disposition,
    string Issue)
{
    public static SearchPreparationResult Accepted(PreparedSearch plan) =>
        new(true, plan, SearchDisposition.NoMatch, string.Empty);

    public static SearchPreparationResult Rejected(SearchDisposition disposition, string issue) =>
        new(false, null, disposition, issue);
}
