using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Workspace;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Ui.Persistence;

internal enum SeedLibrarySource { Developer, User }
internal enum SeedQueryAssociationKind { UserAssigned, VerifiedFromSearch, LegacyUnspecified, UnverifiedFromSearch, HistoricalFromSearch }
internal enum FavoriteTrialEvidence { Unrecorded, Unaffected, ConflictingCase, SourceMatchOnly }
internal sealed record SeedQueryAssociation(string QueryKey, SeedQueryAssociationKind Kind,
    string EnvironmentFingerprint = "", string SearchRecordId = "");

internal sealed record SeedLibraryOpeningSelection(int? ChoiceSlot, string Route, bool Explicit);

internal sealed record SeedLibraryPlayer(int Slot, ModelKey Character, SerializableUnlockState Unlocks,
    string UnlockSource, AncientOptionConditionProfile AncientPremises, SearchQuery OpeningPremise,
    SeedLibraryOpeningSelection? Selection);

// Reopening captures current runtime authority from this intent. No predicted
// document, pool, worker/session, cursor or live RunState belongs in a library item.
internal sealed record SeedLibraryContext(string GameVersion, RuntimeProfileId Profile, WorldGameMode Mode,
    int Ascension, IReadOnlyList<SeedLibraryPlayer> Players, int SelectedSlot = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeedSearchEnvironment? SearchEnvironment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CustomRunSearchConfig? CustomRun { get; init; }

    // Call only after matching bookmark identities. Preserve the editor's
    // selected seat and explicit choices, but keep observations with their source.
    internal SeedLibraryContext WithAutomaticSelectionsFrom(SeedLibraryContext original) => this with
    {
        Players = Players.Select((player, slot) => player.Selection?.Explicit == true ? player :
            player with { Selection = original.Players[slot].Selection }).ToArray()
    };
}

// A bookmark records the source attempt; reopening independently recomputes prediction.
internal sealed record SeedLibraryResultProvenance(bool IsUnverified, bool IsUnfiltered,
    SearchDisposition ValidationDisposition, string ValidationIssue, RequestSupportAssessment? SupportScope,
    string SourceQueryKey, string SearchRecordId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsHistoricalTrialMatch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FavoriteTrialEvidence TrialEvidence { get; init; }
    public SearchReplayEstimate? ReplayEstimate { get; init; }
    public string SourceEnvironmentFingerprint { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SearchEnvironmentSignature? RecordedEnvironment { get; init; }
    public string SourceSeed { get; init; } = "";
    public string SourceContextIdentity { get; init; } = "";
    public bool AppliesToCurrentContext { get; init; } = true;
    public MapSearchProvenance? MapSearch { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CustomOpeningAward[]? CustomOpening { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatRewardOpeningChoice[]? RewardOpenings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatRewardHit[]? RewardHits { get; init; }
    public IReadOnlyList<PersistedMapRouteWitness> MapRouteWitnesses { get; init; } = [];
    private IReadOnlyList<PersistedTreasureSource> _treasureSources = [];
    public IReadOnlyList<PersistedTreasureSource> TreasureSources
    {
        get => ValidationDisposition == SearchDisposition.Match ? _treasureSources : [];
        init => _treasureSources = value ?? [];
    }
    internal static SeedLibraryResultProvenance From(PersistedSearchResult result, SeedQueryAssociation? origin) => new(
        result.IsUnverified, result.IsUnfiltered, result.EffectiveValidationDisposition, result.ValidationIssue,
        result.SupportScope, origin?.QueryKey ?? result.QueryFingerprint, origin?.SearchRecordId ?? "")
        { IsHistoricalTrialMatch = origin?.Kind == SeedQueryAssociationKind.HistoricalFromSearch,
            TrialEvidence = result.EffectiveValidationDisposition == SearchDisposition.Match &&
                PersistedSearchResult.HasUnrevisedTrialAggregate(result.QueryFingerprint) == false
                ? FavoriteTrialEvidence.Unaffected : FavoriteTrialEvidence.Unrecorded,
            ReplayEstimate = result.ReplayEstimate, MapSearch = result.MapSearch, SourceSeed = result.Seed, SourceEnvironmentFingerprint = origin?.EnvironmentFingerprint ?? "",
            SourceContextIdentity = result.Context is { } context ? SeedLibraryStore.ContextIdentity(result.Seed, context) : "",
            TreasureSources = result.TreasureSources.ToArray(), MapRouteWitnesses = result.MapRouteWitnesses.ToArray(),
            CustomOpening = result.CustomOpening, RewardOpenings = result.RewardOpenings, RewardHits = result.RewardHits };
    internal static SeedLibraryResultProvenance From(SearchCandidate result, SeedQueryAssociation? origin) =>
        From(SearchResultProjection.FromCandidate(result, ""), origin) with
        { TrialEvidence = result.IsUnverified ? FavoriteTrialEvidence.Unrecorded : FavoriteTrialEvidence.Unaffected };
    internal SeedLibraryResultProvenance ForContext(string seed, SeedLibraryContext context) => this with
    {
        AppliesToCurrentContext = AppliesToCurrentContext &&
            (SourceSeed.Length == 0 || string.Equals(SourceSeed, seed, StringComparison.OrdinalIgnoreCase)) &&
            (SourceContextIdentity.Length == 0 || SourceContextIdentity == SeedLibraryStore.ContextIdentity(seed, context))
    };
}

internal sealed record SeedLibraryEntry(string Id, SeedLibrarySource Source, string Seed, string Note,
    SeedLibraryContext? Context, DateTimeOffset SavedAtUtc)
{
    public string Title { get; init; } = "";
    public DeveloperSeedDetails? DeveloperDetails { get; init; }
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Seed : Title;
    public string TitleFor(string language) => DeveloperDetails?.Title.Resolve(language) is { Length: > 0 } title ? title : DisplayTitle;
    public string NoteFor(string language) => DeveloperDetails?.Description.Resolve(language) is { Length: > 0 } note ? note : Note;
    public string FavoriteNote(string language)
    {
        string instructions = DeveloperDetails?.Instructions.Resolve(language) ?? "";
        return instructions.Length == 0 ? NoteFor(language) : string.Join("\n\n", new[] { NoteFor(language),
            JsonUiTextProvider.CreateUi13(language).Format("library.how_to_play", instructions) }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }
    public IReadOnlyList<string> QueryKeys { get; init; } = [];
    public IReadOnlyList<SeedQueryAssociation> QueryAssociations { get; init; } = [];
    public IReadOnlyDictionary<string, JsonElement> SavedQueries { get; init; } = new Dictionary<string, JsonElement>();
    public SeedLibraryResultProvenance? ResultProvenance { get; init; }
    public SearchEnvironmentSignature? ManualSaveEnvironment { get; init; }
    public string RawContextJson { get; init; } = string.Empty;
    public string Issue { get; init; } = string.Empty;
    public bool CanOpen => Context is not null && string.IsNullOrEmpty(Issue);
}

/// <summary>Player notes and developer recommendations share one context contract.</summary>
internal sealed class SeedLibraryStore
{
    internal const int SchemaVersion = 3;
    private readonly string _directory;
    private readonly List<SeedLibraryEntry> _user = [];
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly List<string> _issues = [];
    private readonly IReadOnlyList<SeedLibraryEntry> _developer;
    private static readonly JsonSerializerOptions Json = CreateJsonOptions();

    public SeedLibraryStore(string stateDirectory)
        : this(stateDirectory, new DeveloperSeedLibraryProvider()) { }

    private SeedLibraryStore(string stateDirectory, DeveloperSeedLibraryProvider developer)
        : this(stateDirectory, developer.GetEntries()) => _issues.AddRange(developer.LoadIssues);

    internal SeedLibraryStore(string stateDirectory, IReadOnlyList<SeedLibraryEntry> developer)
    {
        _directory = Path.Combine(stateDirectory, "seed_library");
        _developer = developer;
        Load();
    }

    public IReadOnlyList<string> LoadIssues => _issues.ToArray();
    public IReadOnlyList<SeedLibraryEntry> GetAll() => _developer.Concat(_user)
        .OrderBy(e => e.Source).ThenByDescending(e => e.SavedAtUtc).ThenBy(e => e.Seed, StringComparer.Ordinal).ToArray();

    public bool TryFind(string seed, SeedLibraryContext context, out SeedLibraryEntry entry)
    {
        int index = FindUserEntry(CanonicalSeed(seed, context.Profile), context);
        entry = index < 0 ? null! : _user[index];
        return index >= 0;
    }

    public SeedLibraryEntry Save(string seed, SeedLibraryContext context, string note, string? queryKey = null, SeedQueryAssociation? association = null, string? title = null,
        SeedLibraryResultProvenance? resultProvenance = null, WorkbenchSearchDraft? queryIntent = null,
        SearchEnvironmentSignature? manualSaveEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        SeedLibraryContext savedContext = CloneContext(context);
        string canonical = CanonicalSeed(seed, savedContext.Profile);
        if (resultProvenance is { } provenance)
        {
            provenance = provenance.ForContext(canonical, savedContext);
            resultProvenance = provenance.SourceContextIdentity.Length == 0 && provenance.AppliesToCurrentContext
                ? provenance with { SourceSeed = canonical, SourceContextIdentity = ContextIdentity(canonical, savedContext) }
                : provenance;
        }
        // A historical source remains visible, but cannot associate a different
        // seed/configuration with its original query as search evidence.
        if (resultProvenance is { AppliesToCurrentContext: false }) { association = null; queryKey = null; queryIntent = null; }
        if (resultProvenance is { ValidationDisposition: not SearchDisposition.Match } && association is { Kind: SeedQueryAssociationKind.VerifiedFromSearch })
            association = association with { Kind = SeedQueryAssociationKind.UnverifiedFromSearch };
        int index = FindUserEntry(canonical, savedContext);
        if (index >= 0 && _user[index] is { ResultProvenance: { } original, Context: { } previous } &&
            (resultProvenance is null || resultProvenance.SearchRecordId.Length == 0 && original.SearchRecordId.Length > 0))
        {
            resultProvenance = original;
            // Automatic picks do not distinguish bookmarks. When a one-off
            // check adds a link, keep the original result and its picks together.
            if (original.AppliesToCurrentContext)
                savedContext = savedContext.WithAutomaticSelectionsFrom(previous);
        }
        string id = index >= 0 ? _user[index].Id : "user:" + Guid.NewGuid().ToString("N");
        var queries = index >= 0 ? new Dictionary<string, JsonElement>(_user[index].SavedQueries) : new();
        if ((association?.QueryKey ?? queryKey) is { Length: > 0 } keyForIntent && queryIntent is not null)
            queries[keyForIntent] = JsonSerializer.SerializeToElement(queryIntent.WithoutEditorSnapshots().ToPresetIntent(), Json);
        var saved = new SeedLibraryEntry(id, SeedLibrarySource.User, canonical, (note ?? string.Empty).Trim(),
            savedContext, DateTimeOffset.UtcNow) { RawContextJson = JsonSerializer.Serialize(savedContext, Json),
                Title = title?.Trim() ?? (index >= 0 ? _user[index].Title : ""),
                ResultProvenance = resultProvenance ?? (index >= 0 ? _user[index].ResultProvenance : null), SavedQueries = queries,
                ManualSaveEnvironment = resultProvenance?.AppliesToCurrentContext == true ? null :
                    index >= 0 ? _user[index].ManualSaveEnvironment : manualSaveEnvironment?.Snapshot(),
                QueryKeys = (index >= 0 ? _user[index].QueryKeys : []).Concat(string.IsNullOrEmpty(queryKey) ? [] : new[] { queryKey }).Distinct().ToArray(),
                QueryAssociations = (index >= 0 ? _user[index].QueryAssociations : [])
                    .Concat(association is not null ? new[] { association } : !string.IsNullOrEmpty(queryKey)
                        ? new[] { new SeedQueryAssociation(queryKey, SeedQueryAssociationKind.UserAssigned) } : [])
                    .Distinct().ToArray() };
        Write(saved);
        if (index >= 0) _user[index] = saved;
        else _user.Add(saved);
        return saved;
    }

    public void SetQueryLinks(string id, IEnumerable<string> keys)
    {
        int index = _user.FindIndex(e => e.Id == id);
        if (index < 0) throw new KeyNotFoundException("SeedLibraryUserEntryMissing");
        var linked = keys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToArray();
        var updated = _user[index] with { QueryKeys = linked,
            QueryAssociations = _user[index].QueryAssociations
                .Where(a => a.Kind != SeedQueryAssociationKind.UserAssigned || linked.Contains(a.QueryKey))
                .Concat(linked.Where(k => !_user[index].QueryAssociations.Any(a => a.QueryKey == k))
                    .Select(k => new SeedQueryAssociation(k, SeedQueryAssociationKind.UserAssigned))).ToArray() };
        Write(updated); _user[index] = updated;
    }

    public SeedLibraryEntry UpdateNote(string id, string note)
    {
        var entry = _user.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException("SeedLibraryUserEntryMissing");
        return UpdateInformation(id, entry.Title, note);
    }

    public SeedLibraryEntry UpdateInformation(string id, string title, string note)
    {
        int index = _user.FindIndex(e => e.Id == id);
        if (index < 0) throw new KeyNotFoundException("SeedLibraryUserEntryMissing");
        var updated = _user[index] with { Title = (title ?? "").Trim(), Note = (note ?? string.Empty).Trim() };
        Write(updated);
        _user[index] = updated;
        return updated;
    }

    public bool DeleteUser(string id)
    {
        int index = _user.FindIndex(e => e.Id == id);
        if (index < 0) return false;
        string path = PathFor(id);
        try { if (PlayerDataFiles.Exists(path)) PlayerDataFiles.Delete(path); }
        catch (Exception ex)
        {
            RuntimeLog.WarnException("seedLibraryDeleteFailed=true;path=" + path, ex);
            return false;
        }
        _user.RemoveAt(index);
        _paths.Remove(id);
        return true;
    }

    private void Load()
    {
        if (!PlayerDataFiles.DirectoryExists(_directory)) return;
        var identities = new HashSet<string>(StringComparer.Ordinal);
        string[] paths;
        try
        {
            paths = PlayerDataFiles.GetFiles(_directory, "*.json").OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }
        catch (Exception ex)
        {
            string issue = "seed_library: " + SearchPresetStore.Compact(ex.Message);
            _issues.Add(issue);
            RuntimeLog.WarnException("seedLibraryDirectoryReadFailed=true;preservedOriginal=true;path=" + _directory, ex);
            return;
        }
        foreach (string path in paths)
        {
            try
            {
                SeedLibraryEntry entry = Read(PlayerDataFiles.ReadAllText(path), SeedLibrarySource.User);
                if (_paths.ContainsKey(entry.Id)) throw new InvalidDataException("SeedLibraryDuplicateId");
                if (entry.Context is not null && !identities.Add(Identity(entry.Seed, entry.Context)))
                    throw new InvalidDataException("SeedLibraryDuplicateContext");
                _user.Add(entry);
                _paths.Add(entry.Id, path);
            }
            catch (Exception ex)
            {
                string issue = Path.GetFileName(path) + ": " + SearchPresetStore.Compact(ex.Message);
                _issues.Add(issue);
                RuntimeLog.WarnException("seedLibraryEntrySkipped=true;preservedOriginal=true;path=" + path, ex);
            }
        }
    }

    private string PathFor(string id)
    {
        // Loaded file names are retained; external IDs never become path segments.
        if (_paths.TryGetValue(id, out string? loaded)) return loaded;
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant();
        return Path.Combine(_directory, name + ".json");
    }

    private void Write(SeedLibraryEntry entry)
    {
        string raw = !string.IsNullOrWhiteSpace(entry.RawContextJson) ? entry.RawContextJson : JsonSerializer.Serialize(entry.Context, Json);
        using JsonDocument context = JsonDocument.Parse(raw);
        int schema = entry.SavedQueries.Count > 0 || entry.ResultProvenance?.RecordedEnvironment is not null ||
            entry.ManualSaveEnvironment is not null ? SchemaVersion : 2;
        var document = new PersistedEntry(schema, entry.Id, entry.Seed, entry.Note,
            context.RootElement.Clone(), entry.SavedAtUtc) { Title = entry.Title, QueryKeys = entry.QueryKeys, QueryAssociations = entry.QueryAssociations,
                ResultProvenance = entry.ResultProvenance, ManualSaveEnvironment = entry.ManualSaveEnvironment,
                SavedQueries = entry.SavedQueries.Count == 0 ? null : entry.SavedQueries };
        string path = PathFor(entry.Id);
        PlayerDataFiles.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(document, Json));
        _paths[entry.Id] = path;
    }

    internal static SeedLibraryEntry Read(string text, SeedLibrarySource source, string? developerId = null)
    {
        PersistedEntry document = JsonSerializer.Deserialize<PersistedEntry>(text, Json)
            ?? throw new InvalidDataException("SeedLibraryDocumentMissing");
        if (document.SchemaVersion is not (1 or 2 or SchemaVersion))
            throw new InvalidDataException("SeedLibrarySchemaUnsupported:" + document.SchemaVersion);
        string id = developerId ?? document.Id;
        string prefix = source == SeedLibrarySource.User ? "user:" : "developer:";
        if (!id.StartsWith(prefix, StringComparison.Ordinal) || id.Length <= prefix.Length)
            throw new InvalidDataException("SeedLibraryIdInvalid");
        if (source == SeedLibrarySource.Developer) document.DeveloperDetails?.Validate();
        if (document.Context.ValueKind is not JsonValueKind.Object)
            throw new InvalidDataException("SeedLibraryContextMissing");
        string raw = document.Context.GetRawText();
        SeedLibraryContext? context = null;
        RuntimeProfileId seedProfile = RuntimeProfileId.Beta110;
        string issue = string.Empty;
        try
        {
            context = JsonSerializer.Deserialize<SeedLibraryContext>(raw, Json)
                ?? throw new InvalidDataException("SeedLibraryContextMissing");
            seedProfile = context.Profile;
            ValidateContext(context);
        }
        catch (Exception ex)
        {
            context = null;
            issue = "SeedLibraryContextUnsupported:" + SearchPresetStore.Compact(ex.Message);
        }
        string seed = CanonicalSeed(document.Seed, seedProfile);
        var keys = (document.QueryKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToArray();
        var associations = (document.QueryAssociations ?? []).Where(a => a is not null && !string.IsNullOrWhiteSpace(a.QueryKey))
            .Select(a => !Enum.IsDefined(a.Kind) || a.Kind == SeedQueryAssociationKind.VerifiedFromSearch &&
                (string.IsNullOrWhiteSpace(a.EnvironmentFingerprint) || string.IsNullOrWhiteSpace(a.SearchRecordId))
                    ? a with { Kind = SeedQueryAssociationKind.LegacyUnspecified } : a).Distinct().ToList();
        associations.AddRange(keys.Where(k => !associations.Any(a => a.QueryKey == k))
            .Select(k => new SeedQueryAssociation(k, SeedQueryAssociationKind.LegacyUnspecified)));
        return new(id, source, seed, document.Note, context, document.SavedAtUtc)
        { Title = (document.Title ?? "").Trim(), RawContextJson = raw, Issue = issue, QueryKeys = keys, QueryAssociations = associations,
            ResultProvenance = document.ResultProvenance, ManualSaveEnvironment = document.ManualSaveEnvironment,
            SavedQueries = document.SavedQueries ?? new Dictionary<string, JsonElement>(),
            DeveloperDetails = source == SeedLibrarySource.Developer ? document.DeveloperDetails : null };
    }

    // Decode the optional conditions separately. An unreadable query must not cost
    // the player the original seed, note, or the ability to retain their raw data.
    internal static WorkbenchSearchDraft ReadSavedQuery(JsonElement query) =>
        query.Deserialize<WorkbenchSearchDraft>(Json) ?? throw new JsonException("Saved query is empty");

    internal static SeedLibraryContext CloneContext(SeedLibraryContext context)
    {
        ValidateContext(context);
        var cloned = JsonSerializer.Deserialize<SeedLibraryContext>(JsonSerializer.Serialize(context, Json), Json)
            ?? throw new InvalidDataException("SeedLibraryContextMissing");
        ValidateContext(cloned);
        return cloned;
    }

    internal static void ValidateContext(SeedLibraryContext context)
    {
        if (context.Players is null || context.Players.Count > SeedPredictionInputLimits.MaximumPlayers)
            throw new InvalidDataException("SeedLibraryContextInvalid");
        ValidatePredictionContextShape(context);
    }

    // A real run may contain more players than the offline authoring/library range.
    // Share identity and premise validation, without granting offline persistence admission.
    internal static void ValidateCapturedRunContext(SeedLibraryContext context, RuntimeAuthoritySnapshot authority)
    {
        ValidatePredictionContextShape(context);
        if (context.Players.Any(player => player.UnlockSource != "CapturedRunSlot"))
            throw new InvalidDataException("RunPredictionContextNotCaptured");
        ValidateContextReferences(context, authority);
    }

    private static void ValidatePredictionContextShape(SeedLibraryContext context)
    {
        if (string.IsNullOrWhiteSpace(context.GameVersion) || !Enum.IsDefined(context.Profile) ||
            context.Profile == RuntimeProfileId.Unsupported ||
            context.Mode is not (WorldGameMode.Singleplayer or WorldGameMode.Multiplayer) ||
            context.Players is null || context.Players.Count < 1 ||
            (context.Mode == WorldGameMode.Singleplayer) != (context.Players.Count == 1) ||
            context.SelectedSlot < 0 || context.SelectedSlot >= context.Players.Count ||
            context.Ascension is < SeedPredictionInputLimits.MinimumAscension or > SeedPredictionInputLimits.MaximumAscension)
            throw new InvalidDataException("SeedLibraryContextInvalid");
        context.CustomRun?.Validate();
        foreach (var (player, index) in context.Players.Select((p, i) => (p, i)))
        {
            if (player is null || player.Slot != index || !player.Character.IsValid || player.Unlocks is null ||
                string.IsNullOrWhiteSpace(player.UnlockSource) || player.AncientPremises is null || player.OpeningPremise is null ||
                player.Selection is { ChoiceSlot: <= 0 } || player.Selection is { Route: null })
                throw new InvalidDataException("SeedLibraryPlayerInvalid");
            SearchPresetCompatibilityResolver.ValidateWorkbenchShape(new WorkbenchSearchDraft(player.Character,
                context.Ascension, player.OpeningPremise, player.AncientPremises));
            var nonOpening = player.OpeningPremise with { OpeningRoute = null, OpeningRouteRelicRequirement = null,
                StructuredOpeningEffects = [] };
            if (JsonSerializer.Serialize(nonOpening, Json) != JsonSerializer.Serialize(SearchQuery.Empty, Json))
                throw new InvalidDataException("SeedLibraryOnlyOpeningPremisesAllowed");
        }
    }

    internal static void ValidateRuntimeReferences(SeedLibraryContext context, RuntimeAuthoritySnapshot authority)
    {
        ValidateContext(context);
        ValidateContextReferences(context, authority);
    }

    private static void ValidateContextReferences(SeedLibraryContext context, RuntimeAuthoritySnapshot authority)
    {
        var missing = SearchPresetCompatibilityResolver.FindUnresolvedIntentReferences(context, authority, "SeedLibrary");
        if (missing.Count > 0)
            throw new InvalidDataException("SeedLibrary.ReferenceUnavailable:" + string.Join("; ",
                missing.Take(6).Select(item => item.Path + "=" + item.StableIdentity + " (" + item.Reason + ")")));
    }

    private static string CanonicalSeed(string seed, RuntimeProfileId profile)
    {
        IRuntimeProfile seedRules = profile == RuntimeProfileId.Beta111 ? Beta111Profile.Instance : Beta110Profile.Instance;
        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(seedRules, seed, out string canonical, out string issue))
            throw new InvalidDataException("SeedLibrarySeedInvalid:" + issue);
        return canonical;
    }

    private int FindUserEntry(string canonical, SeedLibraryContext context)
    {
        // Save and Read both canonicalize user entry seeds. Only equal seeds can
        // refer to the same favorite; their full context still decides identity.
        string key = IdentityContext(context);
        return _user.FindIndex(entry => entry.Seed == canonical && entry.Context is { } saved &&
            IdentityContext(saved) == key);
    }

    private static string Identity(string seed, SeedLibraryContext context) =>
        CanonicalSeed(seed, context.Profile) + "\n" + IdentityContext(context);

    private static string IdentityContext(SeedLibraryContext context) =>
        JsonSerializer.Serialize(context with
        {
            SelectedSlot = 0,
            Players = context.Players.Select(player => player with
            {
                Selection = player.Selection is { } selection
                    ? !selection.Explicit ? null
                        : !string.IsNullOrEmpty(selection.Route) ? selection with { ChoiceSlot = null } : selection
                    : null
            }).ToArray()
        }, Json);

    // Automatic display selections are observations of the authored premise;
    // explicit player selections are part of the prediction configuration.
    internal static string ContextIdentity(string seed, SeedLibraryContext context) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Identity(seed, context))));

    internal static JsonSerializerOptions CreateJsonOptions() => new(SearchPresetStore.CreateJsonOptions())
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    internal sealed record PersistedEntry(int SchemaVersion, string Id, string Seed, string Note,
        JsonElement Context, DateTimeOffset SavedAtUtc)
    {
        public string Title { get; init; } = "";
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DeveloperSeedDetails? DeveloperDetails { get; init; }
        public IReadOnlyList<string> QueryKeys { get; init; } = [];
        public IReadOnlyList<SeedQueryAssociation> QueryAssociations { get; init; } = [];
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyDictionary<string, JsonElement>? SavedQueries { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SeedLibraryResultProvenance? ResultProvenance { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public SearchEnvironmentSignature? ManualSaveEnvironment { get; init; }
    }
}

internal sealed class DeveloperSeedLibraryProvider
{
    internal const string ResourcePrefix = "RolltheSpire2.DeveloperSeeds.";
    private readonly IReadOnlyList<SeedLibraryEntry> _entries;
    public IReadOnlyList<string> LoadIssues { get; }

    public DeveloperSeedLibraryProvider() : this(typeof(DeveloperSeedLibraryProvider).Assembly) { }
    internal DeveloperSeedLibraryProvider(Assembly assembly) : this(assembly.GetManifestResourceNames().Where(n =>
        n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        .OrderBy(n => n, StringComparer.Ordinal).Select(resource => (resource, (Func<string>)(() =>
        {
            using Stream stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException("SeedLibraryDeveloperResourceMissing");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }))), assembly == typeof(DeveloperSeedLibraryProvider).Assembly ? JsonLocalizationCatalog.LoadEntries("seed_recommendations", "zh") : null,
        assembly == typeof(DeveloperSeedLibraryProvider).Assembly ? JsonLocalizationCatalog.LoadEntries("seed_recommendations", "en") : null) { }

    internal DeveloperSeedLibraryProvider(IEnumerable<(string Resource, Func<string> Read)> resources,
        IReadOnlyDictionary<string, Dictionary<string, string>>? chineseTexts = null,
        IReadOnlyDictionary<string, Dictionary<string, string>>? englishTexts = null)
    {
        var entries = new List<SeedLibraryEntry>();
        var issues = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (resource, read) in resources)
        {
            try
            {
                if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !resource.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SeedLibraryDeveloperResourceNameInvalid");
                string id = "developer:" + resource[ResourcePrefix.Length..^5];
                string text = read();
                if (chineseTexts is not null && englishTexts is not null)
                    text = ApplyBundledTexts(text, id, chineseTexts, englishTexts);
                var entry = SeedLibraryStore.Read(text, SeedLibrarySource.Developer, id);
                if (chineseTexts is not null && englishTexts is not null && entry.DeveloperDetails is { } details)
                    entry = entry with
                    {
                        DeveloperDetails = details with
                        {
                            Title = details.Title.WithTranslations("seed_recommendations", id, "title"),
                            Description = details.Description.WithTranslations("seed_recommendations", id, "description"),
                            Instructions = details.Instructions.WithTranslations("seed_recommendations", id, "instructions")
                        }
                    };
                if (!ids.Add(id)) throw new InvalidDataException("SeedLibraryDeveloperDuplicateId");
                entries.Add(entry);
            }
            catch (Exception ex)
            {
                issues.Add(resource + ": " + SearchPresetStore.Compact(ex.Message));
                RuntimeLog.WarnException("developerSeedLibraryEntrySkipped=true;resource=" + resource, ex);
            }
        }
        _entries = entries;
        LoadIssues = issues;
    }
    public IReadOnlyList<SeedLibraryEntry> GetEntries() => _entries;

    private static string ApplyBundledTexts(string text, string id,
        IReadOnlyDictionary<string, Dictionary<string, string>> chineseTexts,
        IReadOnlyDictionary<string, Dictionary<string, string>> englishTexts)
    {
        JsonObject document = JsonNode.Parse(text)?.AsObject()
            ?? throw new InvalidDataException("SeedLibraryDocumentMissing");
        // Recreate the ordinary persistence DTO before strict Read validation. The raw
        // Chinese title/note and all bilingual details retain their existing values.
        var chinese = chineseTexts[id];
        var english = englishTexts[id];
        document["Title"] = chinese["title"];
        document["Note"] = chinese.GetValueOrDefault("note", "");
        JsonObject details = document["DeveloperDetails"]?.AsObject()
            ?? throw new InvalidDataException("SeedLibraryDeveloperDetailsMissing");
        foreach (string field in new[] { "Title", "Description", "Instructions" })
            details[field] = new JsonObject
            {
                ["Zh"] = field == "Instructions" ? chinese.GetValueOrDefault("instructions", "") : chinese[field.ToLowerInvariant()],
                ["En"] = field == "Instructions" ? english.GetValueOrDefault("instructions", "") : english[field.ToLowerInvariant()]
            };
        return document.ToJsonString();
    }
}
