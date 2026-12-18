using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Authority;

public enum PredictionGameModeAuthority
{
    Unknown,
    ExplicitRequest,
    RuntimeValidation
}

/// <summary>
/// Immutable authority for one character/ascension/player context, shared by
/// Filter, Predictor and standalone replay. Distinct from the global runtime
/// catalog/unlock snapshot in Core.Authority.Runtime.
/// </summary>
public sealed class RuntimeContextAuthoritySnapshot
{
    // Projections can change the effective pools. Their original capture still owns
    // the observation used by diagnostics, including the order before projection.
    private readonly RuntimeContextAuthoritySnapshot? _captureOrigin;
    internal RuntimeContextAuthoritySnapshot CaptureOrigin => _captureOrigin ?? this;

    public RuntimeContextAuthoritySnapshot(
        CharacterIdentity character,
        int ascension,
        int playerSlotIndex,
        int playersCount,
        bool? noRunModifiers,
        bool? vanillaNeowCatalogExact,
        bool? allCharacterCardPoolsUnlocked,
        int? unlockedCommonCards,
        int? unlockedUncommonCards,
        string gameVersion,
        RuntimeProfileId profileId,
        bool isVanilla,
        string? sourceModId,
        string? sourceAssembly,
        SourceAuthority sourceAuthority,
        SnapshotCompleteness completeness,
        IdentityResolutionStatus resolutionStatus,
        NeowEffectAuthoritySnapshot? effectAuthority = null,
        WorldAuthoritySnapshot? worldAuthority = null,
        WorldGameMode predictionGameMode = WorldGameMode.Unknown,
        PredictionGameModeAuthority predictionGameModeAuthority = PredictionGameModeAuthority.Unknown,
        RequestSupportEvidence? supportEvidence = null,
        IReadOnlyList<ModelKey>? availableCardIdentities = null,
        NeowOfferCatalog? capturedNeowOffers = null)
    {
        AvailableCardIdentities = CopyCardIdentities(availableCardIdentities);
        Character = character;
        Ascension = ascension;
        PlayerSlotIndex = playerSlotIndex;
        PlayersCount = playersCount;
        NoRunModifiers = noRunModifiers;
        VanillaNeowCatalogExact = vanillaNeowCatalogExact;
        AllCharacterCardPoolsUnlocked = allCharacterCardPoolsUnlocked;
        UnlockedCommonCards = unlockedCommonCards;
        UnlockedUncommonCards = unlockedUncommonCards;
        GameVersion = gameVersion ?? string.Empty;
        VersionResolution = RuntimeVersionCompatibility.Resolve(GameVersion);
        ProfileId = profileId;
        IsVanilla = isVanilla;
        SourceModId = string.IsNullOrWhiteSpace(sourceModId) ? null : sourceModId;
        SourceAssembly = string.IsNullOrWhiteSpace(sourceAssembly) ? null : sourceAssembly;
        SourceAuthority = sourceAuthority;
        Completeness = completeness;
        ResolutionStatus = resolutionStatus;
        EffectAuthority = effectAuthority;
        WorldAuthority = worldAuthority;
        PredictionGameMode = predictionGameMode;
        PredictionGameModeAuthority = predictionGameModeAuthority;
        if (vanillaNeowCatalogExact == true && capturedNeowOffers?.MatchesDefaultInputs == true)
            capturedNeowOffers = null;
        CapturedNeowOffers = capturedNeowOffers;
        NeowPreparation = capturedNeowOffers != null
            ? ModernNeowIdentityRules.PrepareCatalog(capturedNeowOffers.Positives, capturedNeowOffers.Curses,
                playersCount, allCharacterCardPoolsUnlocked, IsScrollBoxesAllowed, capturedNeowOffers.UnresolvedEligibility, capturedNeowOffers.BinaryChoices)
            : ModernNeowIdentityRules.Prepare(playersCount, allCharacterCardPoolsUnlocked, IsScrollBoxesAllowed);
        SupportEvidence = supportEvidence ?? RequestSupportEvidence.Unknown;
        SupportScope = RequestSupportAssessment.Assess(this);
        UnlockSnapshotFingerprint = SnapshotFingerprint.BuildUnlockSnapshot(
            character,
            ascension,
            playerSlotIndex,
            playersCount,
            allCharacterCardPoolsUnlocked,
            unlockedCommonCards,
            unlockedUncommonCards,
            sourceAuthority,
            completeness);
        CatalogFingerprint = SnapshotFingerprint.BuildCatalog(
            profileId,
            GameVersion,
            vanillaNeowCatalogExact,
            isVanilla,
            SourceModId,
            SourceAssembly);
        if (capturedNeowOffers != null)
        {
            // Preserve the original content identity when older captures carried
            // only the two ordered pools. New facts distinguish changes to the
            // modeled draws or eligibility. Bones has its own effect fingerprint.
            CatalogFingerprint = OrderedPartyAuthority.Hash(CatalogFingerprint + "|" +
                string.Join(",", capturedNeowOffers.Curses) + "|" + string.Join(",", capturedNeowOffers.Positives));
            if (capturedNeowOffers.MenuGeneratorRewritten)
                CatalogFingerprint = OrderedPartyAuthority.Hash(CatalogFingerprint + "|MenuGeneratorRewritten");
            if (!capturedNeowOffers.PossibleExtraOffers.IsDefaultOrEmpty)
                CatalogFingerprint = OrderedPartyAuthority.Hash(CatalogFingerprint + "|PossibleExtraOffers|" +
                    string.Join(",", capturedNeowOffers.PossibleExtraOffers.Select(k => k.Serialized)));
            if (!capturedNeowOffers.BinaryChoices.SequenceEqual(ModernNeowIdentityRules.BinaryChoices) ||
                !capturedNeowOffers.UnresolvedEligibility.IsEmpty)
                CatalogFingerprint = OrderedPartyAuthority.Hash(CatalogFingerprint + "|" +
                    string.Join(",", capturedNeowOffers.BinaryChoices.Select(c => c.TrueCandidate.Serialized + "/" +
                        c.FalseCandidate.Serialized + "/" + c.SuppressedByCurse?.Serialized)) + "|" +
                    string.Join(",", capturedNeowOffers.UnresolvedEligibility.OrderBy(k => k.Serialized, StringComparer.Ordinal)));
        }
    }

    public CharacterIdentity Character { get; }
    public int Ascension { get; }
    public int PlayerSlotIndex { get; }
    public int PlayersCount { get; }
    public bool? NoRunModifiers { get; }
    public bool? VanillaNeowCatalogExact { get; }
    public NeowOfferCatalog? CapturedNeowOffers { get; }
    internal ModernNeowIdentityPreparation NeowPreparation { get; }
    public bool? AllCharacterCardPoolsUnlocked { get; }
    public int? UnlockedCommonCards { get; }
    public int? UnlockedUncommonCards { get; }
    public string GameVersion { get; }
    public GameVersionIdentity ExactGameVersionIdentity => RolltheSpire2.Compatibility.GameVersionIdentity.From(GameVersion);
    public RuntimeProfileId ProfileId { get; }
    public bool IsVanilla { get; }
    public bool UsesBestEffortModel => ProfileId == RuntimeProfileId.Beta111 &&
        (!IsVanilla || EffectAuthority?.UsesBestEffortModel == true);
    public bool CanUseCurrentModel => IsVanilla || UsesBestEffortModel;
    public string? SourceModId { get; }
    public string? SourceAssembly { get; }
    public SourceAuthority SourceAuthority { get; }
    public SnapshotCompleteness Completeness { get; }
    public IdentityResolutionStatus ResolutionStatus { get; }
    public NeowEffectAuthoritySnapshot? EffectAuthority { get; }
    public WorldAuthoritySnapshot? WorldAuthority { get; }
    public WorldGameMode PredictionGameMode { get; }
    public PredictionGameModeAuthority PredictionGameModeAuthority { get; }
    public RequestSupportEvidence SupportEvidence { get; }
    public RequestSupportAssessment SupportScope { get; }
    // null means no complete global identity observation, never an empty catalogue.
    // This contains all registered cards, independently of character/unlock/reward eligibility.
    public IReadOnlyList<ModelKey>? AvailableCardIdentities { get; }
    public string CardIdentityFingerprint => AvailableCardIdentities is null ? "Unknown" :
        OrderedPartyAuthority.Hash(string.Join("|", AvailableCardIdentities.Select(k => k.Serialized)));
    private static IReadOnlyList<ModelKey>? CopyCardIdentities(IReadOnlyList<ModelKey>? keys)
    {
        if (keys is null) return null;
        if (keys.Any(k => !k.IsValid || k.Category != BaseGameModelKeys.Categories.Card))
            throw new ArgumentException("CardIdentityAuthorityInvalid");
        return Array.AsReadOnly(keys.Distinct(ModelKeyComparer.Instance).OrderBy(k => k.Serialized, StringComparer.Ordinal).ToArray());
    }
    public string UnlockSnapshotFingerprint { get; }
    public string CatalogFingerprint { get; }
    public string EffectSnapshotFingerprint => EffectAuthority?.SnapshotFingerprint ?? string.Empty;
    public string WorldSnapshotFingerprint => WorldAuthority?.SnapshotFingerprint ?? string.Empty;

    // Only simulation DTOs differ in these copies. Request facts and their assessment
    // are shared internally; a public constructor cannot inject a different assessment.
    private RuntimeContextAuthoritySnapshot(RuntimeContextAuthoritySnapshot source,
        NeowEffectAuthoritySnapshot? effects, WorldAuthoritySnapshot? world,
        IReadOnlyList<ModelKey>? availableCardIdentities = null, bool replaceCardIdentities = false,
        bool assumeStandardOpening = false)
    {
        _captureOrigin = source.CaptureOrigin;
        AvailableCardIdentities = replaceCardIdentities ? CopyCardIdentities(availableCardIdentities) : source.AvailableCardIdentities;
        Character = source.Character;
        Ascension = source.Ascension;
        PlayerSlotIndex = source.PlayerSlotIndex;
        PlayersCount = source.PlayersCount;
        UsesStandardOpeningAssumption = source.UsesStandardOpeningAssumption || assumeStandardOpening;
        NoRunModifiers = UsesStandardOpeningAssumption ? true : source.NoRunModifiers;
        VanillaNeowCatalogExact = UsesStandardOpeningAssumption && source.CapturedNeowOffers is null
            ? true : source.VanillaNeowCatalogExact;
        CapturedNeowOffers = source.CapturedNeowOffers;
        NeowPreparation = source.NeowPreparation;
        AllCharacterCardPoolsUnlocked = source.AllCharacterCardPoolsUnlocked;
        UnlockedCommonCards = source.UnlockedCommonCards;
        UnlockedUncommonCards = source.UnlockedUncommonCards;
        GameVersion = source.GameVersion;
        VersionResolution = source.VersionResolution;
        ProfileId = source.ProfileId;
        IsVanilla = source.IsVanilla;
        SourceModId = source.SourceModId;
        SourceAssembly = source.SourceAssembly;
        SourceAuthority = source.SourceAuthority;
        Completeness = source.Completeness;
        ResolutionStatus = source.ResolutionStatus;
        EffectAuthority = effects;
        WorldAuthority = world;
        PredictionGameMode = source.PredictionGameMode;
        PredictionGameModeAuthority = source.PredictionGameModeAuthority;
        SupportEvidence = source.SupportEvidence;
        SupportScope = source.SupportScope;
        UnlockSnapshotFingerprint = source.UnlockSnapshotFingerprint;
        CatalogFingerprint = source.CatalogFingerprint;
    }

    public RuntimeContextAuthoritySnapshot WithAvailableCardIdentities(IReadOnlyList<ModelKey>? identities) =>
        new(this, EffectAuthority, WorldAuthority, identities, replaceCardIdentities: true);

    public RuntimeContextAuthoritySnapshot WithEffectAuthority(NeowEffectAuthoritySnapshot? effectAuthority) =>
        new(this, effectAuthority, WorldAuthority);

    public RuntimeContextAuthoritySnapshot WithWorldAuthority(WorldAuthoritySnapshot? worldAuthority) =>
        new(this, EffectAuthority, worldAuthority);

    // This copy is used only inside a conditional replay. Keep observed unlocks, catalog
    // order and player identity. Unknown eligibility stays represented in NeowPreparation.
    internal bool UsesStandardOpeningAssumption { get; }
    internal RuntimeContextAuthoritySnapshot AssumingStandardOpening() =>
        new(this, EffectAuthority, WorldAuthority, assumeStandardOpening: true);

    public bool HasCoreNoModifierCatalogAuthority =>
        (ResolutionStatus == IdentityResolutionStatus.Exact || UsesBestEffortModel) &&
        NoRunModifiers == true &&
        VanillaNeowCatalogExact == true;


    /// <summary>
    /// Exact authority for the Modern Neow identity generator only. Character origin is
    /// intentionally not part of this proof: the live Neow option catalog and the copied
    /// eligibility inputs are the relevant facts.
    /// </summary>
    public bool HasExactModernNeowIdentityInputs =>
        NoRunModifiers == true && CapturedNeowOffers?.MenuGeneratorRewritten != true &&
        (VanillaNeowCatalogExact == true && AllCharacterCardPoolsUnlocked.HasValue && IsScrollBoxesAllowed.HasValue &&
         !NeowPreparation.UnknownEligibilityAffectedPool ||
         CapturedNeowOffers != null && ProfileId == RuntimeProfileId.Beta111 &&
         !NeowPreparation.UnknownEligibilityAffectedPool && !NeowPreparation.EligibleCurses.IsEmpty);

    public bool IsBeta110NeowIdentityAuthorityExact =>
        IsBeta110Context &&
        HasExactModernNeowIdentityInputs &&
        Beta110ValidationAuthority.NeowAccepted &&
        VersionResolution.RuntimeAccepted;

    public bool IsBeta111NeowIdentityAuthorityExact =>
        IsBeta111Context &&
        HasExactModernNeowIdentityInputs &&
        Beta111ValidationAuthority.RuntimeAccepted &&
        VersionResolution.AllowsProductionSearch &&
        !VersionResolution.Blocks(CompatibilityDomainMask.Neow);

    public RuntimeVersionResolution VersionResolution { get; }

    public bool IsCompatibilityFallback => VersionResolution.IsFallback;

    public bool IsStable107Context =>
        ProfileId == RuntimeProfileId.Stable107 &&
        RuntimeVersionCompatibility.IsStable107(GameVersion);

    /// <summary>
    /// Historical donor context. This can authorize direct fixture/audit replay, but
    /// does not make Beta109 selectable through the production RuntimeProfileRegistry.
    /// </summary>
    public bool IsBeta109Context =>
        ProfileId == RuntimeProfileId.Beta109 &&
        (RuntimeVersionCompatibility.IsBeta109_0(GameVersion) || RuntimeVersionCompatibility.IsBeta109_1(GameVersion));

    public bool IsAuditedBeta109Context =>
        ProfileId == RuntimeProfileId.Beta109 &&
        (RuntimeVersionCompatibility.IsBeta109_0(GameVersion) || RuntimeVersionCompatibility.IsBeta109_1(GameVersion));

    public bool IsBeta110Context =>
        ProfileId == RuntimeProfileId.Beta110 &&
        RuntimeVersionCompatibility.UsesBeta110Profile(GameVersion);

    public bool IsAuditedBeta110Context =>
        ProfileId == RuntimeProfileId.Beta110 &&
        RuntimeVersionCompatibility.IsBeta110(GameVersion);

    public bool IsBeta111Context =>
        ProfileId == RuntimeProfileId.Beta111 &&
        RuntimeVersionCompatibility.UsesBeta111Profile(GameVersion);

    public bool IsAuditedBeta111SourceContext =>
        ProfileId == RuntimeProfileId.Beta111 &&
        RuntimeVersionCompatibility.UsesAccepted111Rules(GameVersion);

    public bool CanAnalyzeStable107 =>
        IsStable107Context &&
        HasCoreNoModifierCatalogAuthority &&
        PlayersCount == 1 &&
        PlayerSlotIndex == 0 &&
        AllCharacterCardPoolsUnlocked == true &&
        UnlockedCommonCards >= 4 &&
        UnlockedUncommonCards >= 2;

    public bool IsExactStable107 =>
        CanAnalyzeStable107 &&
        Completeness == SnapshotCompleteness.Complete &&
        ResolutionStatus == IdentityResolutionStatus.Exact &&
        SourceAuthorityRules.SupportsExactIdentity(SourceAuthority);

    public bool CanAnalyzeBeta109 =>
        IsBeta109Context &&
        HasCoreNoModifierCatalogAuthority &&
        PlayersCount >= 1 &&
        PlayerSlotIndex >= 0 &&
        PlayerSlotIndex < PlayersCount &&
        AllCharacterCardPoolsUnlocked.HasValue &&
        UnlockedCommonCards.HasValue &&
        UnlockedUncommonCards.HasValue;

    /// <summary>
    /// Audited game-version parity authority. Compatibility fallback never satisfies
    /// this property even when the selected profile can produce a deterministic result.
    /// </summary>
    public bool IsExactBeta109 =>
        IsAuditedBeta109Context &&
        CanAnalyzeBeta109 &&
        Completeness == SnapshotCompleteness.Complete &&
        ResolutionStatus == IdentityResolutionStatus.Exact &&
        SourceAuthorityRules.SupportsExactIdentity(SourceAuthority);

    /// <summary>
    /// Deterministic projection authority under the selected Beta109 ruleset.
    /// In fallback mode this is Exact only relative to the reference profile and must
    /// be accompanied by the persistent unverified-version warning.
    /// </summary>
    public bool IsBeta109ProjectionAuthorityExact =>
        CanAnalyzeBeta109 &&
        Completeness == SnapshotCompleteness.Complete &&
        ResolutionStatus == IdentityResolutionStatus.Exact &&
        SourceAuthorityRules.SupportsExactIdentity(SourceAuthority);

    public bool CanAnalyzeBeta110 =>
        IsBeta110Context &&
        HasCoreNoModifierCatalogAuthority &&
        PlayersCount >= 1 &&
        PlayerSlotIndex >= 0 &&
        PlayerSlotIndex < PlayersCount &&
        AllCharacterCardPoolsUnlocked.HasValue &&
        UnlockedCommonCards.HasValue &&
        UnlockedUncommonCards.HasValue &&
        EffectAuthority?.CapturedProfileId == RuntimeProfileId.Beta110 &&
        !string.IsNullOrWhiteSpace(EffectAuthority.CatalogFingerprint);

    /// <summary>
    /// Runtime DTO and source-audit authority for deterministic Beta110 projection.
    /// Product acceptance is tracked separately by Beta110ValidationAuthority.
    /// </summary>
    public bool IsBeta110ProjectionAuthorityExact =>
        CanAnalyzeBeta110 &&
        Completeness == SnapshotCompleteness.Complete &&
        ResolutionStatus == IdentityResolutionStatus.Exact &&
        SourceAuthorityRules.SupportsExactIdentity(SourceAuthority) &&
        EffectAuthority?.HasExactFoundation == true;

    public bool CanAnalyzeBeta111 =>
        IsBeta111Context &&
        HasCoreNoModifierCatalogAuthority &&
        PlayersCount >= 1 &&
        PlayerSlotIndex >= 0 &&
        PlayerSlotIndex < PlayersCount &&
        AllCharacterCardPoolsUnlocked.HasValue &&
        UnlockedCommonCards.HasValue &&
        UnlockedUncommonCards.HasValue &&
        EffectAuthority?.CapturedProfileId == RuntimeProfileId.Beta111 &&
        !string.IsNullOrWhiteSpace(EffectAuthority.CatalogFingerprint);

    public bool IsBeta111ProjectionAuthorityExact =>
        CanAnalyzeBeta111 &&
        (UsesBestEffortModel || Completeness == SnapshotCompleteness.Complete &&
        ResolutionStatus == IdentityResolutionStatus.Exact &&
        SourceAuthorityRules.SupportsExactIdentity(SourceAuthority)) &&
        EffectAuthority?.HasExactFoundation == true;

    public bool IsProductionBetaProjectionAuthorityExact => ProfileId switch
    {
        RuntimeProfileId.Beta110 => IsBeta110ProjectionAuthorityExact,
        RuntimeProfileId.Beta111 => IsBeta111ProjectionAuthorityExact,
        _ => false
    };

    public bool IsExactBeta110 =>
        IsAuditedBeta110Context &&
        IsBeta110ProjectionAuthorityExact &&
        Beta110ValidationAuthority.RuntimeAccepted;

    public bool IsExactBeta111 =>
        IsAuditedBeta111SourceContext &&
        IsBeta111ProjectionAuthorityExact &&
        Beta111ValidationAuthority.RuntimeAccepted;

    public string RuntimeAuthorityId => RuntimeProfilePolicies.AuthorityId(ProfileId);
    public string RuntimeAuditFingerprint
    {
        get
        {
            if (!VersionResolution.IsAuditedCompatible)
                return $"unverified-game-version:{VersionResolution.GameVersionIdentity};reuse={VersionResolution.ReferenceVersion};semantic={VersionResolution.SemanticProfileId}";
            // The adapter's source audit only covers its original RNG rules.
            return VersionResolution.SemanticProfileId == RuntimeProfilePolicies.RngSemanticProfile(ProfileId)
                ? RuntimeProfilePolicies.AuditFingerprint(ProfileId)
                : VersionResolution.EvidenceCode;
        }
    }
    public string RuntimeCardCatalogFingerprint => EffectAuthority?.CatalogFingerprint ?? string.Empty;

    public bool IsKaleidoscopeAllowed => AllCharacterCardPoolsUnlocked == true;

    public bool? IsScrollBoxesAllowed =>
        !UnlockedCommonCards.HasValue || !UnlockedUncommonCards.HasValue
            ? null
            : UnlockedCommonCards.Value >= 4 && UnlockedUncommonCards.Value >= 2;
}
