using System.Text.Json.Serialization;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Persistence;

internal sealed class UserPreferencesDocument
{
    public bool? ProfessionalInterface { get; set; }
    public bool SearchModeIntroSeen { get; set; }
    public bool HideWorkbenchHints { get; set; }
    public HashSet<string>? DismissedWorkbenchHints { get; set; }
    public string? SeedSearchEnvironment { get; set; }
    public RecordDisplayRange SearchResultsRange { get; set; } = RecordDisplayRange.SameRules;
    public RecordDisplayRange FavoriteSeedsRange { get; set; } = RecordDisplayRange.SameRules;
    public RecordDisplayRange SearchHistoryRange { get; set; } = RecordDisplayRange.SameRules;
    public bool RecordRangesUseRuleDefault { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UiColorPreferences? Appearance { get; set; }
    public string FontChoice { get; set; } = "game-serif";
    public Dictionary<string, bool> WorkbenchFlags { get; set; } = new();
    public string WorkbenchPage { get; set; } = "neow";
    public int SchemaVersion { get; set; } = SearchWorkspace.SchemaVersion;
    // Last observed Workshop UI language only. The workspace deliberately does not use this
    // as localization authority; live TranslationServer locale wins on startup and hot reload.
    public string Language { get; set; } = string.Empty;
    // Explicit UI choice; missing/empty preserves existing follow-game behavior.
    public string LanguageOverride { get; set; } = string.Empty;
    public float? MainMenuLauncherX { get; set; }
    public float? MainMenuLauncherY { get; set; }
    public bool MainMenuLauncherHidden { get; set; }
    public Godot.Key MainMenuLauncherShortcut { get; set; } = SearchWorkspace.DefaultMainMenuLauncherShortcut;
    public float PanelWidth { get; set; }
    public float PanelHeight { get; set; }
    public string SearchMode { get; set; } = "Auto";
    public int? SearchWorkerBudget { get; set; }
    public int GpuRootBatchSize { get; set; }
    public bool ShowBlockedSeeds { get; set; }
    public SearchSeedRange SeedRange { get; set; }
    public int ProfessionalSearchTarget { get; set; } = SearchWorkspace.DefaultSearchTarget;
    public bool UseCompatibleSeedHash { get; set; }
    public bool LowerSearchFrameRate { get; set; }
    public int QueryHistoryLimit { get; set; } = 30;
    public bool ShowOfficialPresets { get; set; } = true;
    public bool ShowDeadSeedResearch { get; set; }
    // Opt-in, including preferences saved before the in-run entry was introduced.
    public bool PersistentSearch { get; set; }
    public bool ShowInRunPredictionEntry { get; set; }
    public bool CrystalSphereAvoidCurse { get; set; } = true;
    public bool CrystalSphereIncludeDriftwood { get; set; } = true;
    public bool CrystalSphereIncludeEnchantments { get; set; }
    public bool CrystalSphereTransparentMask { get; set; }
    // In-run features are opt-in; explicit saved choices still take precedence.
    // The original fields keep the solo tier and any legacy per-source choices.
    // A document saved before separate co-op settings has no multiplayer opt-in.
    public bool OperationPredictionEnabled { get; set; }
    public bool MultiplayerOperationPredictionEnabled { get; set; }
    public bool MultiplayerOperationPredictionFairOnly { get; set; }
    [JsonIgnore] internal OperationTier MultiplayerOperationTier => !MultiplayerOperationPredictionEnabled ? OperationTier.Off :
        MultiplayerOperationPredictionFairOnly ? OperationTier.Fair : OperationTier.Full;
    [JsonIgnore] internal OperationTier OperationTier => !OperationPredictionEnabled ? OperationTier.Off :
        OperationPredictionModes.FairOnly ? OperationTier.Fair : OperationTier.Full;
    public OperationPredictionPreferences OperationPredictionModes { get; set; } = new();
    public bool MapPredictionEnabled { get; set; }
    public bool ShowInRunConsole { get; set; }
    public double InRunConsoleVerticalPercent { get; set; } = 50;
    public double InRunConsoleScalePercent { get; set; } = 100;
    public bool AllowAnyCombatRewardOpening { get; set; }
    public bool SkipExactValidation { get; set; }
    public bool MapLossyEnabled { get; set; }
    public int MapLossyGpuBatchSize { get; set; } = MapLossyOptions.DefaultGpuBatchSize;
    public string ReadReleaseNotesVersion { get; set; } = string.Empty;
    public Dictionary<string, string> ReadNotesVersions { get; set; } = new();
    public string LastPage { get; set; } = "Analysis";
    public bool ActInformationGuideExpanded { get; set; }
    public bool ActInformationIdentityGuideExpanded { get; set; }
    public bool? ActInformationMapGuideExpanded { get; set; }
}

// The legacy top-level context used the live game. Keeping its shape also lets
// actual runs restore only choices made with live content.
internal sealed class PredictorContextsDocument : PredictorContextDocument
{
    public PredictorContextDocument? Ordinary { get; set; }
}

internal class PredictorContextDocument
{
    public SeedLibraryContext? Party { get; set; }
    public string PartySeed { get; set; } = "";
    public bool PartyActive { get; set; }
    public int SchemaVersion { get; set; } = SearchWorkspace.SchemaVersion;
    public string Seed { get; set; } = string.Empty;
    public string CharacterKey { get; set; } = BaseGameModelKeys.Characters.Silent.Serialized;
    public int Ascension { get; set; } = SeedPredictionInputLimits.MaximumAscension;
    public int PlayersCount { get; set; } = SeedPredictionInputLimits.MinimumPlayers;
    public int PlayerSlotIndex { get; set; }
    // Last-known display value; never a substitute for runtime authority capture.
    public bool? AllCharacterCardPoolsUnlocked { get; set; }
    public bool TezcataraHasBasicStrike { get; set; } = true;
    public bool NonupeipeSwiftEnchantableAtLeast4 { get; set; } = true;
    public bool TanxInstinctEnchantableAtLeast3 { get; set; } = true;
    public bool PaelGoopyDefendCardsAtLeast3 { get; set; } = true;
    public bool PaelAllowLegionNoEventPet { get; set; } = true;
    public bool PaelRemovableCardsAtLeast5 { get; set; } = true;
    public bool OrobasArchaicToothConditionMet { get; set; } = true;
    public bool OrobasTouchOfOrobasConditionMet { get; set; } = true;
    public bool DarvAllowPandorasBoxRelicSet { get; set; } = true;
    public string PreferredOpeningRouteId { get; set; } = string.Empty;
    public int PreferredOpeningChoiceSlotIndex { get; set; } = -1;
    public string PreferredRewardRouteGroupId { get; set; } = string.Empty;

    public AncientOptionConditionProfile AncientOptionConditions => new(
        TezcataraHasBasicStrike,
        NonupeipeSwiftEnchantableAtLeast4,
        TanxInstinctEnchantableAtLeast3,
        PaelGoopyDefendCardsAtLeast3,
        PaelAllowLegionNoEventPet,
        PaelRemovableCardsAtLeast5,
        OrobasArchaicToothConditionMet,
        OrobasTouchOfOrobasConditionMet,
        DarvAllowPandorasBoxRelicSet);
}

internal sealed class SearchWorkspaceDocument
{
    public int SchemaVersion { get; set; } = SearchWorkspace.SchemaVersion;
    public string CharacterKey { get; set; } = BaseGameModelKeys.Characters.Silent.Serialized;
    public int Ascension { get; set; } = SeedPredictionInputLimits.MaximumAscension;
    public SearchDraft? Draft { get; set; }
    public SearchRunDraft? RunDraft { get; set; }
    public string QueryFingerprint { get; set; } = string.Empty;
    public List<PersistedSearchResult> Results { get; set; } = new();
    public Dictionary<string, string> LegacyPresetQueryKeys { get; set; } = [];
    public Dictionary<string, string> LegacyQueryAliases { get; set; } = [];
    public List<QueryHistoryEntry> QueryHistory { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int>? HistoryFiles { get; set; }
    public string ActiveHistoryId { get; set; } = "";
    public string ResultBatchId { get; set; } = string.Empty;
    public DateTimeOffset? ResultsStartedAtUtc { get; set; }
    public global::RolltheSpire2.Ui.Workspace.WorkbenchSearchDraft? ResultDraft { get; set; }
    public SeedLibraryContext? ResultContext { get; set; }
    public bool ResultsSkipExactValidation { get; set; }
    public SearchProgressSnapshot? ResultProgress { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SearchFeedbackAttempt? LatestSearchFeedback { get; set; }
    public SearchContinuationSnapshot? ResultContinuation { get; set; }
    public SearchCursorDocument? CommittedCursor { get; set; }
    public List<string> AuxiliaryIssues { get; set; } = [];

    internal SearchWorkspaceDocument ForCheckpoint(Predicate<string> resolves)
    {
        var checkpoint = (SearchWorkspaceDocument)MemberwiseClone();
        checkpoint.AuxiliaryIssues = AuxiliaryIssues.FindAll(issue => !resolves(issue));
        return checkpoint;
    }
    internal SearchWorkspaceDocument ForDisplay() => (SearchWorkspaceDocument)MemberwiseClone();
}

internal sealed record PersistedTreasureSource(string RelicKey, int TargetSlot, int? EncounterOrdinal, bool ObtainedAtOpening);
internal sealed record CustomOpeningAward(int Seat, string Source, string[] Taken, string[]? Offered);
internal sealed record CombatRewardOpeningChoice(int? Player, string Relic, string[] Order);

internal sealed class PersistedSearchResult
{
    // Optional for old rows. The enclosing query accumulates multiple runs and
    // cannot identify which request actually produced this observation.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SearchRowReceipt? Delivery { get; set; }

    internal PersistedSearchResult WithoutDelivery()
    {
        var copy = (PersistedSearchResult)MemberwiseClone();
        copy.Delivery = null;
        return copy;
    }
    // A visible recheck has no durable history of its own.
    [JsonIgnore] internal SearchQueryEvaluation? RecheckEvaluation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? SearchStartedAtUtc { get; set; }
    public SearchReplayEstimate? ReplayEstimate { get; set; }
    public MapSearchProvenance? MapSearch { get; set; }
    public SeedQueryAssociation? SourceAssociation { get; set; }
    private bool _legacyIsUnverified;
    public SeedLibraryContext? Context { get; set; }
    public bool IsUnverified
    {
        get => ValidationDisposition is { } state ? state != SearchDisposition.Match : _legacyIsUnverified;
        set => _legacyIsUnverified = value;
    }
    public bool IsUnfiltered { get; set; }
    public SearchDisposition? ValidationDisposition { get; set; }
    public string ValidationIssue { get; set; } = string.Empty;
    public IReadOnlyList<string> ExecutionWarnings { get; set; } = [];
    public RequestSupportAssessment? SupportScope { get; set; }
    [JsonIgnore] public RequestSupportScopeState SupportScopeState => SupportScope?.State ?? RequestSupportScopeState.Unknown;
    [JsonIgnore] public SearchDisposition EffectiveValidationDisposition => ValidationDisposition ??
        (IsUnverified ? SearchDisposition.NotEvaluatedByPolicy : SearchDisposition.Match);
    [JsonIgnore] public bool HasIncompleteValidation => EffectiveValidationDisposition is SearchDisposition.Unknown or SearchDisposition.Unsupported;
    public PartySeedInformation? Party { get; set; }
    public string Seed { get; set; } = string.Empty;
    public string CharacterKey { get; set; } = string.Empty;
    public int Ascension { get; set; }
    public string QueryFingerprint { get; set; } = string.Empty;
    public string WitnessOpeningRouteId { get; set; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatRewardOpeningChoice[]? RewardOpenings { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatRewardHit[]? RewardHits { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CustomOpeningAward[]? CustomOpening { get; set; }
    // Only the affected profile's aggregate could have skipped the Trial case.
    // Unrecognized or missing fingerprints do not prove which check ran.
    internal static bool? HasUnrevisedTrialAggregate(string? fingerprint) =>
        fingerprint?.StartsWith("profile=Beta111|", StringComparison.Ordinal) == true
            ? fingerprint.Contains("|transformationAggregate=", StringComparison.Ordinal) &&
                !fingerprint.EndsWith("|" + TransformationAggregateCondition.IndependentTrialCaseRevision, StringComparison.Ordinal)
            : null;
    public IReadOnlyList<PersistedMapRouteWitness> MapRouteWitnesses { get; set; } = [];
    private IReadOnlyList<PersistedTreasureSource> _treasureSources = [];
    public IReadOnlyList<PersistedTreasureSource> TreasureSources
    {
        get => EffectiveValidationDisposition == SearchDisposition.Match ? _treasureSources : [];
        set => _treasureSources = value ?? [];
    }
}

internal sealed class SearchCursorDocument
{
    public int SchemaVersion { get; set; } = SearchWorkspace.SchemaVersion;
    public bool Initialized { get; set; }
    public ulong PersistentOrigin { get; set; }
    public ulong NextCursor { get; set; }
    public long WrapCount { get; set; }
    public Dictionary<string, ulong> MappedCursors { get; set; } = new();
    public string PendingOriginChangeId { get; set; } = "";
    public string GameVersionIdentity { get; set; } = "";
    public string RngRuleIdentity { get; set; } = "";
    public string CheckpointId { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SearchScanPosition? Position { get; set; }
}

internal sealed record SearchScanPosition(ulong? NextOrdinal, ulong? Start, ulong? ScannedThrough,
    long ScannedCount, double ElapsedSeconds, double HistorySeconds, long MapCalls, long MapInputs);

// Changes to the current batch since the last structural workspace save.
// The cursor in this file is safe even if the subsequent bookmark write fails.
internal sealed record SearchRunUpdate(string WorkspaceId, string BatchId, string HistoryId, SearchCursorDocument Cursor,
    List<PersistedSearchResult> Received, SearchContinuationSnapshot? Continuation, SearchProgressSnapshot? Progress,
    SeedScanCoverage? SeedCoverage, double ElapsedSeconds, SearchFeedbackAttempt? Feedback)
{
    public int SchemaVersion { get; init; } = SearchWorkspace.SchemaVersion;
}

internal sealed class SearchEnvironmentSignature
{
    public SearchEnvironmentSignature() { IdentityVersion = SearchEnvironmentIdentity.CurrentVersion; }
    // JSON without this new component belongs to the old mixed module/content
    // algorithm. Never reinterpret its hash as the current environment identity.
    [JsonConstructor]
    public SearchEnvironmentSignature(int identityVersion) { IdentityVersion = identityVersion; }
    public int IdentityVersion { get; set; }
    public int SchemaVersion { get; set; } = SearchWorkspace.SchemaVersion;
    public string GameVersionIdentity { get; set; } = string.Empty;
    public string RngRuleIdentity { get; set; } = string.Empty;
    public string CharacterCatalogFingerprint { get; set; } = string.Empty;
    public string CardCatalogFingerprint { get; set; } = string.Empty;
    public string RelicCatalogFingerprint { get; set; } = string.Empty;
    public string PotionCatalogFingerprint { get; set; } = string.Empty;
    public string WorldCatalogFingerprint { get; set; } = string.Empty;
    public string UnlockFingerprint { get; set; } = string.Empty;
    public string CatalogFingerprint { get; set; } = string.Empty;
    public string RuntimeContentFingerprint { get; set; } = string.Empty;
    // Null on older records and on game versions without a comparable vanilla capture.
    public bool? VanillaData { get; set; }
    public int SemanticSchemaVersion { get; set; }
    public Dictionary<string, string> SemanticDomains { get; set; } = new(StringComparer.Ordinal);
    public string SemanticOverallHash { get; set; } = string.Empty;
    public string RuntimeModuleDiagnostics { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public int CharacterCount { get; set; }
    public int CardCount { get; set; }
    public int RelicCount { get; set; }
    public int PotionCount { get; set; }
    public int AncientCount { get; set; }
    public bool CaptureComplete { get; set; }
    public string CaptureIssue { get; set; } = string.Empty;
    // Compare persisted fields without serializing an unchanged capture on the UI thread.
    internal bool HasSameStoredContent(SearchEnvironmentSignature other) =>
        IdentityVersion == other.IdentityVersion &&
        SchemaVersion == other.SchemaVersion &&
        GameVersionIdentity == other.GameVersionIdentity &&
        RngRuleIdentity == other.RngRuleIdentity &&
        CharacterCatalogFingerprint == other.CharacterCatalogFingerprint &&
        CardCatalogFingerprint == other.CardCatalogFingerprint &&
        RelicCatalogFingerprint == other.RelicCatalogFingerprint &&
        PotionCatalogFingerprint == other.PotionCatalogFingerprint &&
        WorldCatalogFingerprint == other.WorldCatalogFingerprint &&
        UnlockFingerprint == other.UnlockFingerprint &&
        CatalogFingerprint == other.CatalogFingerprint &&
        RuntimeContentFingerprint == other.RuntimeContentFingerprint &&
        VanillaData == other.VanillaData &&
        SemanticSchemaVersion == other.SemanticSchemaVersion && SemanticOverallHash == other.SemanticOverallHash &&
        (SemanticDomains?.Count ?? 0) == (other.SemanticDomains?.Count ?? 0) &&
        (SemanticDomains is null || SemanticDomains.All(pair =>
            other.SemanticDomains?.TryGetValue(pair.Key, out var hash) == true && pair.Value == hash)) &&
        RuntimeModuleDiagnostics == other.RuntimeModuleDiagnostics &&
        Fingerprint == other.Fingerprint &&
        CharacterCount == other.CharacterCount &&
        CardCount == other.CardCount &&
        RelicCount == other.RelicCount &&
        PotionCount == other.PotionCount &&
        AncientCount == other.AncientCount &&
        CaptureComplete == other.CaptureComplete &&
        CaptureIssue == other.CaptureIssue;

    internal SearchEnvironmentSignature Snapshot()
    {
        var copy = (SearchEnvironmentSignature)MemberwiseClone();
        copy.SemanticDomains = SemanticDomains is null ? new(StringComparer.Ordinal) : new(SemanticDomains, StringComparer.Ordinal);
        return copy;
    }
}
