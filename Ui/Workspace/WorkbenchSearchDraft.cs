using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search.CombatReward;

namespace RolltheSpire2.Ui.Workspace;

internal sealed record WorkbenchPlayerDraft(int Slot, ModelKey Character,
    MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState? Unlocks, string UnlockSource)
{
    public AncientEditorStateSnapshot? AncientEditor { get; init; }
    public NeowEditorStateSnapshot? NeowEditor { get; init; }
    public EventEditorStateSnapshot? EventEditor { get; init; }
    public CombatRewardSearchDraft? CombatRewardEditor { get; init; }
    internal MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState RequireUnlocks() => Unlocks ??
        throw new InvalidOperationException($"Party.UnlocksUnread:P{Slot + 1}");
}

internal sealed record AncientEditorRowSnapshot(int Act, ModelKey Ancient,
    IReadOnlyList<ModelKey> Options, ModelKey? SeaGlassTarget);

internal sealed record AncientEditorModeSnapshot(IReadOnlyList<AncientEditorRowSnapshot> Rows,
    bool NeowEnabled, IReadOnlyList<ModelKey> NeowOptions, int SelectedAct);

internal sealed record AncientEditorStateSnapshot(int ActiveMode, int LastAdvancedMode,
    IReadOnlyList<AncientEditorModeSnapshot> Modes)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NeowOfferEditorStateSnapshot? NeowOffers { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AncientTransformationEditorSnapshot>? Transformations { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TransformationEditorStateSnapshot? PartyCombination { get; init; }
}

internal sealed record NeowOfferEditorStateSnapshot(bool Advanced, int Relation,
    IReadOnlyList<ModelKey> BasicSelection, IReadOnlyList<IReadOnlyList<ModelKey>> AdvancedSelections)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EmptyWhitelistEnabled { get; init; }
}

internal sealed record PartyAncientIdentitySnapshot(int Act, IReadOnlyList<ModelKey> Ancients);
internal sealed record PartyAncientEditorStateSnapshot(bool Advanced,
    IReadOnlyList<PartyAncientIdentitySnapshot> DefaultIdentities,
    IReadOnlyList<PartyAncientIdentitySnapshot> AdvancedIdentities);

// Typed player intent only. Captured event pools are rebound at compile, never persisted.
internal sealed record WorkbenchSearchDraft(ModelKey Character, int Ascension, SearchQuery Query,
    AncientOptionConditionProfile AncientPremises)
{
    public int Version { get; init; } = 3;
    // Only the auto-reopened editor can contain unfinished transformation groups.
    // The query omits their aggregate until the editor can build it again.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UnfinishedTransformation { get; init; }
    // Older execution records predate the player's environment choice.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SeedSearchEnvironment? Environment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresLobbyRead { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseFullUnlocks { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState? SoloLobbyUnlocks { get; init; }
    public IReadOnlyList<string>? ManualFamilyOrder { get; init; }
    public AncientEditorStateSnapshot? AncientEditor { get; init; }
    public NeowEditorStateSnapshot? NeowEditor { get; init; }
    public EventEditorStateSnapshot? EventEditor { get; init; }
    public TransformationEditorStateSnapshot? TransformationEditor { get; init; }
    public CombatRewardSearchDraft? CombatRewardEditor { get; init; }
    public PartyAncientEditorStateSnapshot? PartyAncientEditor { get; init; }
    public MapEditorStateSnapshot? MapEditor { get; init; }
    public IReadOnlyList<WorkbenchPlayerDraft> Players { get; init; } = Array.Empty<WorkbenchPlayerDraft>();
    public WorldGameMode Mode { get; init; } = WorldGameMode.Singleplayer;
    public string GameVersion { get; init; } = "";
    public RuntimeProfileId? Profile { get; init; }
    public string ObservationVersion { get; init; } = OrderedPartyAuthority.ObservationVersion;

    // Only the automatically reopened editor uses this projection. Presets and searches own their configuration.
    internal WorkbenchSearchDraft WithoutSessionConfiguration() => Query.CustomRun is null
        ? this : this with { Query = Query with { CustomRun = null } };

    // Running the workbench and checking one supplied seed must agree about which
    // conditions are active. Never turn a completely paused request into a match.
    internal WorkbenchSearchDraft ForExecution()
    {
        var active = ForNewSearch();
        if (SearchQueryProjection.CountConditions(active.Query) > 0) return active;
        if (Query.Players.Select(p => p.Conditions).Prepend(Query)
            .Any(q => q.CustomOpeningCardGoals?.Any(g => g.Source is null) == true))
            throw new InvalidOperationException("query.custom.legacy_combined_paused");
        bool paused = SearchQueryProjection.CountConditions(Query) > 0;
        if (active.Query.CustomRun?.PausesCombatRewardFilters == true && paused)
            throw new InvalidOperationException("query.combat.paused_only");
        if (paused || Query.CustomRun?.ClearsStarterDeck == true &&
            (TransformationEditor?.TakenOver.Count > 0 ||
             TransformationEditor?.AdditionalGroups?.Any(g => g.TakenOver.Count > 0) == true ||
             AncientEditor?.Transformations?.Any(t => t.Cards.Count > 0) == true))
            throw new InvalidOperationException("query.custom.paused_only");
        return active;
    }

    // Project editable conditions only. Historical validation compiles its frozen request directly.
    internal WorkbenchSearchDraft ForNewSearch()
    {
        if (UnfinishedTransformation is { } issue) throw new InvalidOperationException(issue);
        var config = Query.CustomRun;
        bool pauseNeow = config is { Modifiers.Length: > 0 };
        bool pauseRewards = config?.PausesCombatRewardFilters == true;
        if (!pauseNeow && Query.CustomOpeningCardGoals is null &&
            Query.Players.All(p => p.Conditions.CustomOpeningCardGoals is null)) return this;
        bool pauseStarter = config?.ClearsStarterDeck == true;
        AncientEditorStateSnapshot? ActiveAncient(AncientEditorStateSnapshot? editor) =>
            pauseStarter && editor != null ? editor with { Transformations = null } : editor;
        EventEditorStateSnapshot? ActiveEvent(EventEditorStateSnapshot? editor) =>
            pauseStarter && editor != null ? editor with { Results = editor.Results
                .Where(p => !EventResultTransformSemantics.IsTransform(p.Key)).ToDictionary() } : editor;
        SearchQuery ActiveConditions(SearchQuery query)
        {
            if (query.CustomOpeningCardGoals is { } goals)
            {
                var active = goals.Where(g => g.Source != null && CustomRunPredicates.HasOpeningSource(config, g)).ToArray();
                query = query with { CustomOpeningCardGoals = active.Length > 0 ? active : null };
            }
            if (pauseNeow)
            {
                // A combined transformation request belongs to the transformation page and must stay whole.
                var aggregate = query.TransformationAggregate;
                bool openingOnly = query.OpeningRoute is not null &&
                    aggregate is { Opening: TransformationOpening.BonesLeafyNewLeaf, UsesEvents: false, UsesAncient: false, UsesExtendedRequirements: false } &&
                    TransformationEditor?.TakenOver.Count is not > 0 && TransformationEditor?.AdditionalGroups?.Count is not > 0;
                query = query with { OpeningRoute = null, OpeningRouteRelicRequirement = null, StructuredOpeningEffects = [],
                    TransformationAggregate = openingOnly ? null : aggregate };
            }
            if (pauseStarter)
            {
                var results = query.EventResultConditions.Where(c => !EventResultTransformSemantics.IsTransform(c.Kind)).ToList();
                if (query.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains) &&
                    !results.Any(c => c.Kind == EventResultConditionKind.TrialCase && c.TrialCase == TrialCaseTarget.Nondescript))
                    results.Add(new(EventResultConditionKind.TrialCase, new("EVENT", "TRIAL")) { TrialCase = TrialCaseTarget.Nondescript });
                query = query with { EventResultConditions = results, TransformationAggregate = null };
            }
            return pauseRewards ? query with
            {
                CombatCardRewards = null, CombatPotionRewards = null, CombatCardExclusion = null,
                CombatRelicRewards = null, LegacyCombatRewardConstraints = [], AllowAnyCombatRewardOpening = false
            } : query;
        }
        return this with
        {
            Query = ActiveConditions(Query) with
            {
                Players = Query.Players.Select(p => (pauseNeow ? p with { Offers = ModelKeySetFilter.Empty,
                    SelectedOption = null, Results = [] } : p) with { Conditions = ActiveConditions(p.Conditions) }).ToArray()
            },
            AncientEditor = ActiveAncient(AncientEditor), EventEditor = ActiveEvent(EventEditor),
            TransformationEditor = pauseStarter ? null : TransformationEditor,
            NeowEditor = pauseNeow ? null : NeowEditor,
            CombatRewardEditor = pauseRewards ? null : CombatRewardEditor,
            Players = Players.Select(p => p with { AncientEditor = ActiveAncient(p.AncientEditor), EventEditor = ActiveEvent(p.EventEditor),
                NeowEditor = pauseNeow ? null : p.NeowEditor,
                CombatRewardEditor = pauseRewards ? null : p.CombatRewardEditor }).ToArray()
        };
    }

    // Version 5 is an unbound preset template. It must be rebound before compilation;
    // editor/runtime/history drafts retain their observed per-player unlock data.
    internal WorkbenchSearchDraft ToPresetIntent() => WithoutCapturedAuthority() with
    {
        Version = 5, GameVersion = "", Profile = null, RequiresLobbyRead = false, SoloLobbyUnlocks = null,
        Players = Players.Select(p => p with { Unlocks = null,
            UnlockSource = UseFullUnlocks || p.UnlockSource == "AssumedFullyUnlocked" ? "AssumedFullyUnlocked" : "CurrentContext" }).ToArray()
    };

    internal WorkbenchSearchDraft BindPresetIntent(ModRuntimeSnapshot runtime,
        Func<int, (MegaCrit.Sts2.Core.Unlocks.SerializableUnlockState Unlocks, string Source)> readCurrentUnlocks)
    {
        var intent = ToPresetIntent();
        return intent with
        {
            Version = intent.Players.Count > 0 ? 4 : 3,
            GameVersion = runtime.Detection.NormalizedVersion, Profile = runtime.Profile.ProfileId,
            Players = intent.Players.Select(p =>
            {
                var (unlocks, source) = Environment != SeedSearchEnvironment.Ordinary && p.UnlockSource == "AssumedFullyUnlocked"
                    ? (MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable(), p.UnlockSource)
                    : readCurrentUnlocks(p.Slot);
                return p with { Unlocks = LobbyUnlockReadout.Copy(unlocks), UnlockSource = source };
            }).ToArray()
        };
    }

    internal WorkbenchSearchDraft RefreshAssumedPartyUnlocks(ModRuntimeSnapshot runtime)
    {
        var saved = GameVersionIdentity.From(GameVersion);
        var current = GameVersionIdentity.From(runtime.Detection.NormalizedVersion);
        if (Players.Count == 0 || !saved.IsExact || !current.IsExact || saved == current ||
            Players.Any(p => p.UnlockSource != "AssumedFullyUnlocked"))
            return this;
        return this with
        {
            GameVersion = current.ExactVersion, Profile = runtime.Profile.ProfileId,
            Players = Players.Select(p => p with { Unlocks = SeedSearchEnvironmentInputs.Ordinary(Environment, runtime)?.FullUnlocks() ??
                MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable() }).ToArray()
        };
    }
    internal WorkbenchSearchDraft WithoutCapturedAuthority() => this with
    {
        Version = Math.Max(Version, Players.Count > 0 ? 4 : 3),
        Query = Query with
        {
            EventResultConditions = Query.EventResultConditions.Select(c => c with { MorphicGroveScenario = null }).ToArray(),
            Players = Query.Players.Select(p => p with { Conditions = p.Conditions with
            { EventResultConditions = p.Conditions.EventResultConditions.Select(c => c with { MorphicGroveScenario = null }).ToArray() } }).ToArray(),
            TransformationAggregate = Query.TransformationAggregate is { } t ? t with { EventScenario = null } : null
        }
    };

    internal bool HasEditorSnapshots => AncientEditor != null || NeowEditor != null || EventEditor != null ||
        TransformationEditor != null || CombatRewardEditor != null || PartyAncientEditor != null || MapEditor != null ||
        Players.Any(p => p.AncientEditor != null || p.NeowEditor != null || p.EventEditor != null || p.CombatRewardEditor != null);

    internal WorkbenchSearchDraft WithoutEditorSnapshots() => this with
    {
        AncientEditor = null, NeowEditor = null, EventEditor = null, TransformationEditor = null,
        CombatRewardEditor = null, PartyAncientEditor = null, MapEditor = null,
        Players = Players.Select(p => p with
            { AncientEditor = null, NeowEditor = null, EventEditor = null, CombatRewardEditor = null }).ToArray()
    };

    internal bool MatchesCapturedParty(OrderedPartyAuthority party, RuntimeProfileId profile, string version) =>
        party.Players.Count == Players.Count && !party.Players.Where((p, slot) =>
            Players[slot].Slot != slot || p.Character.CharacterKey != Players[slot].Character || p.Ascension != Ascension ||
            p.ProfileId != profile || p.GameVersion != version ||
            party.UnlockSources[slot] != Players[slot].UnlockSource ||
            party.UnlockProvenance[slot] != OrderedPartyAuthority.Hash(
                string.Join(",", Players[slot].RequireUnlocks().UnlockedEpochs.Order()) + "|" +
                string.Join(",", Players[slot].RequireUnlocks().EncountersSeen.Select(k => k.ToString()).Order()) + "|" +
                Players[slot].RequireUnlocks().NumberOfRuns)).Any();

    internal CompiledSearch Compile(ModRuntimeSnapshot runtime, out RuntimeContextAuthoritySnapshot authority,
        RuntimeContextAuthoritySnapshot? capturedAuthority = null, OrderedPartyAuthority? capturedParty = null)
    {
        if (UnfinishedTransformation is { } issue) throw new InvalidOperationException(issue);
        string probeSeed = RolltheSpire2.Compatibility.ProfileSeedGenerator.CreateProbeSeed(runtime.Profile);
        if (RequiresLobbyRead)
        {
            foreach (var player in Players) player.RequireUnlocks();
            throw new InvalidOperationException("Party.LobbyChangedReadUnlocksAgain");
        }
        if (Version == 5) throw new InvalidOperationException("Preset.CurrentEnvironmentRequired");
        if (Version is not (1 or 2 or 3 or 4)) throw new InvalidOperationException("integration.load_version");
        if (Mode is not (WorldGameMode.Singleplayer or WorldGameMode.Multiplayer) || (Mode == WorldGameMode.Multiplayer) != (Players.Count > 0))
            throw new InvalidOperationException("Party.DraftModeMismatch");
        var ordinary = SeedSearchEnvironmentInputs.Ordinary(Environment, runtime);
        if (ordinary is not null && Query.CustomRun is { ChangesRules: true })
            throw new InvalidOperationException("query.environment.requires_compatible");
        if (Players.Count == 0)
            return WorkbenchQueryCompiler.CompileAuthoredQuery(Query, AncientPremises, runtime, Character, Ascension,
                out authority, capturedAuthority, UseFullUnlocks, SoloLobbyUnlocks, ordinary);
        if (Version < 2 || (Version < 3 && PartyNeowQuery.HasTransactions(Query)) || ObservationVersion != (PartyNeowQuery.HasTransactions(Query) ? Core.Effects.PartyNeowAdmission.ObservationVersion : OrderedPartyAuthority.ObservationVersion) ||
            Character != Players[0].Character ||
            Players.Where((p, i) => p.Slot != i || string.IsNullOrWhiteSpace(p.UnlockSource)).Any())
            throw new InvalidOperationException("Party.InvalidDraft");
        if (GameVersion != runtime.Detection.NormalizedVersion || Profile != runtime.Profile.ProfileId)
            throw new InvalidOperationException("Party.StaleDraftVersion");
        var party = ordinary?.Party(Players.Select(p => p.Character).ToArray(), Ascension) ?? capturedParty ??
            Infrastructure.Snapshots.PartyRuntimeAuthorityCapture.Capture(runtime.Profile, probeSeed,
            Players.Select(p => p.Character).ToArray(), Players.Select(p => p.Unlocks ?? throw new InvalidOperationException("Party.UnlocksUnread")).ToArray(), Ascension, runtime.Detection.NormalizedVersion, Players.Select(p => p.UnlockSource).ToArray());
        if (!MatchesCapturedParty(party, runtime.Profile.ProfileId, runtime.Detection.NormalizedVersion))
            throw new InvalidOperationException("Workbench.CapturedPartyContextMismatch");
        if (ordinary is null && Query.Players.Any(p => p.Conditions.CombatCardExclusion is { IsEmpty: false }))
            party = new OrderedPartyAuthority(party.Players.Select((p, slot) =>
                Query.Players[slot].Conditions.CombatCardExclusion is { IsEmpty: false }
                    ? Infrastructure.Snapshots.RuntimeContextAuthorityCapture.AttachCardIdentityAuthority(p) : p).ToArray(),
                party.UnlockProvenance, party.World, party.UnlockSources);
        if (Query.CustomRun?.Has("CHARACTER_CARDS") == true)
            party = new OrderedPartyAuthority(party.Players.Select((p, slot) =>
                Infrastructure.Snapshots.CustomCharacterCardPoolCapture.Bind(p, Query.CustomRun, () =>
                    MegaCrit.Sts2.Core.Unlocks.UnlockState.FromSerializable(Players[slot].RequireUnlocks()))).ToArray(),
                party.UnlockProvenance, party.World, party.UnlockSources);
        authority = party.Players[0];
        var context = SearchContextFactory.From(runtime.Profile.ProfileId, authority.Character.CharacterKey, Ascension,
            authority, runtime.Detection, AncientPremises) with { Party = party };
        var query = Query with { Players = Query.Players.Select(p => p with
        {
            Conditions = p.Conditions with { EventResultConditions = p.Conditions.EventResultConditions.Select(c =>
                EventResultTransformSemantics.IsTransform(c.Kind)
                    ? c with { MorphicGroveScenario = Infrastructure.Snapshots.Beta111MorphicGroveAuthorityCapture.CaptureAuthoredEventResult(
                        party.Players[p.Slot], c.Kind, MegaCrit.Sts2.Core.Unlocks.UnlockState.FromSerializable(Players[p.Slot].Unlocks!), ordinary) }
                    : c).ToArray() }
        }).ToArray() };
        return SearchCompiler.Compile(query, context);
    }
}
