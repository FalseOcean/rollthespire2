using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;

namespace RolltheSpire2.Ui.Persistence;

internal enum SearchEnvironmentComparisonStatus { Unknown, Same, Changed }
internal sealed record SearchEnvironmentComparison(SearchEnvironmentComparisonStatus Status, IReadOnlyList<string> Reasons, string CurrentCaptureIssue = "");

internal static class SearchEnvironmentIdentity
{
    internal const int CurrentVersion = 3;
    internal const string RngRulesChanged = "RngRulesChanged";

    internal static string RngRuleIdentity(RuntimeVersionResolution resolution)
    {
        // Before rule identity was saved, .113.0 used Modern113 and other
        // searchable versions used Modern110. Preserve those stored identities.
        var previous = resolution.GameVersionIdentity.ExactVersion == RuntimeVersionCompatibility.Beta113Version
            ? RngSemanticProfileId.Modern113 : RngSemanticProfileId.Modern110;
        return resolution.AllowsProductionSearch && resolution.SemanticProfileId != previous
            ? resolution.SemanticProfileId.ToString() : "";
    }

    internal static bool RngRulesDiffer(string? first, string? second) => (first ?? "") != (second ?? "");

    internal static bool IsComparable(SearchEnvironmentSignature? signature) => signature is
        { IdentityVersion: CurrentVersion, CaptureComplete: true, Fingerprint.Length: > 0 };

    internal static SearchEnvironmentComparison Compare(SearchEnvironmentSignature? previous, SearchEnvironmentSignature? current)
    {
        var reasons = new List<string>();
        var beforeVersion = GameVersionIdentity.From(previous?.GameVersionIdentity);
        var afterVersion = GameVersionIdentity.From(current?.GameVersionIdentity);
        if (beforeVersion.IsExact && afterVersion.IsExact)
        {
            if (beforeVersion != afterVersion) reasons.Add("GameVersionChanged");
            else if (previous is { IdentityVersion: CurrentVersion } && current is { IdentityVersion: CurrentVersion } &&
                RngRulesDiffer(previous.RngRuleIdentity, current.RngRuleIdentity)) reasons.Add(RngRulesChanged);
        }
        if (!IsComparable(previous) || !IsComparable(current))
        {
            if (!IsComparable(current)) reasons.Add("CurrentEnvironmentUnavailable");
            if (!IsComparable(previous)) reasons.Add("HistoricalEnvironmentUnavailable");
            bool knownDifference = reasons.Contains("GameVersionChanged") || reasons.Contains(RngRulesChanged);
            return new(knownDifference ? SearchEnvironmentComparisonStatus.Changed : SearchEnvironmentComparisonStatus.Unknown,
                [..reasons, "EnvironmentComponentsUnavailable"], current?.CaptureIssue ?? "");
        }
        void Difference(string before, string after, string reason)
        { if (before.Length > 0 && after.Length > 0 && before != after) reasons.Add(reason); }
        Difference(previous!.CharacterCatalogFingerprint, current!.CharacterCatalogFingerprint, "CharacterCatalogChanged");
        Difference(previous.CardCatalogFingerprint, current.CardCatalogFingerprint, "CardCatalogChanged");
        Difference(previous.RelicCatalogFingerprint, current.RelicCatalogFingerprint, "RelicCatalogChanged");
        Difference(previous.PotionCatalogFingerprint, current.PotionCatalogFingerprint, "PotionCatalogChanged");
        Difference(previous.WorldCatalogFingerprint, current.WorldCatalogFingerprint, "WorldCatalogChanged");
        Difference(previous.UnlockFingerprint, current.UnlockFingerprint, "UnlockStateChanged");
        if (previous.Fingerprint == current.Fingerprint && reasons.Count == 0) return new(SearchEnvironmentComparisonStatus.Same, []);
        if (reasons.Count == 0) reasons.Add("ContentCatalogChanged");
        return new(SearchEnvironmentComparisonStatus.Changed, reasons);
    }

    internal static string PresetMarkerNoticeKey(SearchPresetDefinition preset, SearchEnvironmentSignature? current,
        out SearchEnvironmentSignature? marked)
    {
        marked = preset.MarkedEnvironment?.ToSignature();
        if (preset.Source != SearchPresetSource.User) return "";
        if (current is null) return "ui1.library.environment.current_unavailable";
        if (marked is null && string.IsNullOrWhiteSpace(preset.EnvironmentFingerprint) &&
            preset.Provenance is { FingerprintSchemaVersion: > 0, SemanticFingerprint.Length: > 0 } source)
        {
            // An opaque refreshed marker has no capture-time connection to the original query.
            // Only an unmarked legacy preset can use its original provenance as the comparison point.
            var baseline = VerifiedVanillaBaselineRegistry.GetAll().FirstOrDefault(b => b.GameVersion == source.GameVersion &&
                b.FingerprintSchemaVersion == source.FingerprintSchemaVersion &&
                string.Equals(b.OverallSemanticHash, source.SemanticFingerprint, StringComparison.OrdinalIgnoreCase));
            marked = new() { GameVersionIdentity = source.GameVersion, SemanticSchemaVersion = source.FingerprintSchemaVersion,
                SemanticOverallHash = source.SemanticFingerprint,
                SemanticDomains = baseline is null ? new() : new(baseline.DomainHashes) };
        }
        if (RecordDisplayEnvironment.ChangedDomains(marked, current).Count > 0)
            return "ui1.library.environment.preset_marker_different";
        if (RecordDisplayEnvironment.HaveSameDomains(marked, current) ||
            marked is { SemanticSchemaVersion: > 0, SemanticOverallHash.Length: > 0 } &&
            marked.SemanticSchemaVersion == current.SemanticSchemaVersion &&
            string.Equals(marked.SemanticOverallHash, current.SemanticOverallHash, StringComparison.OrdinalIgnoreCase) ||
            IsComparable(current) && current.Fingerprint == preset.EnvironmentFingerprint)
            return "ui1.library.environment.preset_marker_same";
        if (!IsComparable(current) && current.SemanticDomains is not { Count: > 0 } && string.IsNullOrEmpty(current.SemanticOverallHash))
            return "ui1.library.environment.current_unavailable";
        return "ui1.library.environment.preset_marker_missing";
    }

}

internal static partial class SearchEnvironmentSignatureBuilder
{
    // Captured prediction inputs and their RNG rules participate. Module/build
    // identities and confidence/evidence labels remain diagnostics.
    internal static SearchEnvironmentSignature FromCapturedInputs(string gameVersion, RuntimeAuthoritySnapshot runtime,
        NeowEffectAuthoritySnapshot? effect, Beta109WorldGenerationSnapshot? world, SerializableUnlockState unlocks,
        string moduleDiagnostics = "", IReadOnlyList<CharacterStartingDeckSnapshot>? startingDecks = null,
        NeowOfferCatalog? neowOffers = null, bool? vanillaNeowCatalogExact = true,
        IReadOnlyList<NeowEffectPotionSnapshot>? potionStock = null)
    {
        var semantic = runtime.Fingerprint;
        object? Cards(IReadOnlyList<NeowEffectCardSnapshot>? cards) => cards?.Select(c => new {
            c.CardKey, c.PoolOrder, c.Rarity, c.CardType, c.IsBasic, c.IsStrike, c.IsDefend,
            c.CanUpgrade, c.CanRemove, c.UpgradeLevel, c.MaxUpgradeLevel, c.UpgradeTargetKey, c.PoolId,
            c.CanBeGeneratedByModifiers, c.IsMultiplayerOnly, c.CanBeGeneratedInCombat,
            c.IsUnlockedInCapturedPool, c.IsDiscovered, c.EligibleForPostCombatRewardByPoolMembership
        }).ToArray();
        object? Relics(IReadOnlyList<NeowEffectRelicSnapshot>? relics) => relics?.Select(r => new {
            r.RelicKey, r.BagOrder, r.Rarity, r.NestedEffectKind, r.IsMultiplayerOnly, r.RarityCode, r.IsAllowedInShops
        }).ToArray();
        object Buckets(IReadOnlyList<Beta109RelicBucketSnapshot> buckets) => buckets.Select(b => new {
            b.BucketId, b.OrderedRelics, Entries = b.OrderedEntries.Select(e => new { e.RelicKey, e.IsAllowedInShops }).ToArray()
        }).ToArray();
        string characters = IdentityHash(new { Semantic = semantic.GetDomainHash(RuntimeAuthorityDomains.Characters),
            Order = world?.AllCharactersInSourceOrder,
            StartingDecks = startingDecks?.OrderBy(d => d.CharacterKey.Serialized, StringComparer.Ordinal)
                .Select(d => new { d.CharacterKey, Deck = Cards(d.OrderedDeck) }).ToArray() });
        if (startingDecks?.Any(d => d.StartingRewardRelics is { Count: > 0 }) == true)
            characters = IdentityHash(new { Characters = characters, StartingRewards = startingDecks
                .Where(d => d.StartingRewardRelics is { Count: > 0 })
                .OrderBy(d => d.CharacterKey.Serialized, StringComparer.Ordinal)
                .Select(d => new { d.CharacterKey, d.StartingRewardRelics }) });
        string cards = IdentityHash(new { Semantic = semantic.GetDomainHash(RuntimeAuthorityDomains.Cards),
            Deck = Cards(effect?.OrderedDeck), Character = Cards(effect?.CharacterRewardPool),
            Colorless = Cards(effect?.ColorlessRewardPool), Merchant = Cards(effect?.MerchantColorlessOrderedPool),
            Transform = Cards(effect?.TransformPool), Other = effect?.OtherCharacterPools?.Select(p => new {
                p.CharacterKey, p.PoolId, p.PoolOrder, Cards = Cards(p.Cards) }).ToArray(),
            effect?.GeneratedCursePool, effect?.CharacterStrikeKey, effect?.CharacterDefendKey, effect?.ClawKey });
        if (effect?.KaleidoscopePools is not null || effect?.KaleidoscopePoolIssue is not null)
            cards = IdentityHash(new { Cards = cards, effect.KaleidoscopePoolIssue, Kaleidoscope = effect.KaleidoscopePools?.Select(p =>
                new { p.CharacterKey, p.PoolId, p.PoolOrder, p.CandidateCaptureIssue, Cards = Cards(p.Cards) }).ToArray() });
        if (effect is not null && world is not null)
            cards = IncludeCharacterPoolOrder(cards, effect, world);
        string relics = IdentityHash(new { Semantic = semantic.GetDomainHash(RuntimeAuthorityDomains.Relics),
            Bag = Relics(effect?.OrderedRelicBag), Shared = Relics(effect?.SharedRelicPoolSource),
            Character = Relics(effect?.CharacterRelicPoolSource), effect?.BonesEligibleRelics,
            SharedBuckets = world is null ? null : Buckets(world.SharedRelicBuckets),
            PersonalBuckets = world is null ? null : Buckets(world.PlayerRelicBuckets) });
        // The same relic universe and Bones pool can deal different opening menus.
        // Keep the ordinary v3 bytes when no extra inputs are needed. The eligible
        // Bones sequence above already accounts for AllPossibleRelics separately.
        if (neowOffers is not null || vanillaNeowCatalogExact != true)
            relics = IdentityHash(new {
                Relics = relics,
                Neow = neowOffers is null ? null : new {
                    neowOffers.Positives, neowOffers.Curses,
                    Choices = neowOffers.BinaryChoices.Select(c => new { c.TrueCandidate, c.FalseCandidate, c.SuppressedByCurse }),
                    Unresolved = neowOffers.UnresolvedEligibility.Distinct().OrderBy(k => k.Serialized, StringComparer.Ordinal)
                }
            });
        if (neowOffers is { PossibleExtraOffers.IsDefaultOrEmpty: false })
            relics = IdentityHash(new { Relics = relics, neowOffers.PossibleExtraOffers });
        if (neowOffers?.MenuGeneratorRewritten == true)
            relics = IdentityHash(new { Relics = relics, neowOffers.MenuGeneratorRewritten });
        if (HasDropFacts(effect?.OrderedRelicBag) || HasDropFacts(effect?.SharedRelicPoolSource) ||
            HasDropFacts(effect?.CharacterRelicPoolSource))
            relics = IdentityHash(new { Relics = relics, Bag = DropFacts(effect?.OrderedRelicBag),
                Shared = DropFacts(effect?.SharedRelicPoolSource), Character = DropFacts(effect?.CharacterRelicPoolSource) });
        if (world is not null && (HasRunPredicates(world.SharedRelicBuckets) || HasRunPredicates(world.PlayerRelicBuckets)))
            relics = IdentityHash(new { Relics = relics, SharedPredicates = Predicates(world.SharedRelicBuckets),
                PersonalPredicates = Predicates(world.PlayerRelicBuckets) });
        string potions = IdentityHash(new { Semantic = semantic.GetDomainHash(RuntimeAuthorityDomains.Potions),
            Pool = effect?.PotionPool?.Select(p => new { p.PotionKey, p.PoolOrder, p.Rarity,
                p.AllowedOutOfCombat, p.IsMultiplayerOnly }).ToArray() });
        if (effect is not null)
            potions = IncludePotionStock(potions, effect.PotionPool, potionStock);
        if (effect?.RewardCardOptionsUnobserved == true)
            cards = IdentityHash(new { Catalog = cards, effect.RewardCardOptionsUnobserved });
        if (effect?.PotionOptionsUnobserved == true)
            potions = IdentityHash(new { Catalog = potions, effect.PotionGap });
        string worldCatalog = IdentityHash(new {
            Events = semantic.GetDomainHash(RuntimeAuthorityDomains.Events),
            Ancients = semantic.GetDomainHash(RuntimeAuthorityDomains.Ancients),
            Bosses = semantic.GetDomainHash(RuntimeAuthorityDomains.Bosses),
            Groups = world?.ActSelectionGroups.Select(g => new { g.Act, g.EligibleActsInSourceOrder, g.SelectionMode,
                Candidates = g.Candidates.Select(c => new { c.SourceActIndex, c.CandidateOrdinal, c.ActKey, c.IsDefault }).ToArray() }).ToArray(),
            Acts = world?.OrderedActCatalog.Select(a => new {
                a.Act, a.ActKey, a.WeakEncounterSlots, a.TotalNormalRooms, a.EliteEncounterSlots,
                a.OrderedRawEvents, a.OrderedEligibleEvents, a.OrderedEvents, a.OrderedAncients,
                Encounters = a.OrderedGenerateAllEncounters.Select(e => new { e.EncounterKey, e.RoomType, e.IsWeak,
                    e.Tags, e.Weight, e.SharesTagsWith, e.SourceOrdinal, e.ReferenceIdentityId, e.SharesTagsWithSourceOrdinals }).ToArray()
            }).ToArray(),
            world?.AllSharedAncients, world?.SharedAncients, world?.SharedEvents,
            SharedEventsRaw = world?.EventAuthority.OrderedSharedEventsRaw,
            Epochs = world?.EventAuthority.EpochsInFilterOrder.Select(e => new { e.EpochId, e.OrderedMemberKeys, e.IsRevealed }).ToArray(),
            Options = world?.AncientEventContexts.Select(c => new { c.Act, c.AncientKey, c.IsShared,
                Pools = c.Catalog?.Pools.Select(p => new { p.PoolId, p.SourceOrdinal, p.FilterPredicateId,
                    p.IsDynamicProjection, p.OrderedOptions }).ToArray(),
                Variants = c.Catalog?.VariantData.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray() }).ToArray()
        });
        // AssignSharedAncients removes by object identity after taking a prefix.
        // Only equality between occurrences matters; numeric IDs are capture-local.
        if (world is not null && (!world.HasUnambiguousSharedAncientAllocation ||
            world.SharedAncients.Distinct().Count() != world.SharedAncients.Count))
            worldCatalog = IdentityHash(new { World = worldCatalog, SharedAncientGroups = ReferenceGroups(world) });
        // A rarity can allocate a child stream even when its items couldn't be copied.
        if (world is { HasCountedChildRelicShuffles: true } &&
            world.InitialRelicShuffleCount != world.SharedRelicBuckets.Count + world.PlayerRelicBuckets.Count)
            worldCatalog = IdentityHash(new { World = worldCatalog, world.InitialRelicShuffleCount });
        string unlock = IdentityHash(new { semantic.UnlockUniverseHash,
            State = runtime.CurrentUnlockState.OrderBy(d => d.Domain, StringComparer.Ordinal).Select(d => new {
                d.Domain, Values = d.CurrentUnlocked.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() }).ToArray(),
            Epochs = unlocks.UnlockedEpochs.Order().ToArray(),
            Seen = unlocks.EncountersSeen.Select(k => k.ToString()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            FirstRun = unlocks.NumberOfRuns == 0 });
        string content = IdentityHash(new { semantic.SchemaVersion, Domains = semantic.DomainHashes.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray(),
            semantic.UnlockUniverseHash, characters, cards, relics, potions, worldCatalog });
        string catalog = IdentityHash(new { characters, cards, relics, potions, worldCatalog, content });
        bool decksComplete = world is not null && startingDecks is { Count: > 0 } &&
            startingDecks.All(d => d.CharacterKey.IsValid && d.OrderedDeck.Count > 0) &&
            startingDecks.Select(d => d.CharacterKey).Distinct().Count() == startingDecks.Count &&
            startingDecks.Select(d => d.CharacterKey).ToHashSet().SetEquals(world.AllCharactersInSourceOrder);
        bool startersUnavailable = startingDecks?.Any(d => d.StartingRelicsUnavailable) == true;
        bool complete = GameVersionIdentity.From(gameVersion).IsExact && semantic.Complete && effect is not null && world is not null && decksComplete && !startersUnavailable &&
            runtime.CurrentUnlockState.Count > 0 && runtime.CurrentUnlockState.All(d => d.StateComplete);
        string rngRuleIdentity = SearchEnvironmentIdentity.RngRuleIdentity(RuntimeVersionCompatibility.Resolve(gameVersion));
        string fingerprint = !complete ? "" : rngRuleIdentity.Length == 0
            ? IdentityHash(new { IdentityVersion = SearchEnvironmentIdentity.CurrentVersion, gameVersion, catalog, unlock })
            : IdentityHash(new { IdentityVersion = SearchEnvironmentIdentity.CurrentVersion, gameVersion, catalog, unlock, rngRuleIdentity });
        var signature = new SearchEnvironmentSignature {
            GameVersionIdentity = gameVersion, RngRuleIdentity = rngRuleIdentity,
            CharacterCatalogFingerprint = characters, CardCatalogFingerprint = cards,
            RelicCatalogFingerprint = relics, PotionCatalogFingerprint = potions, WorldCatalogFingerprint = worldCatalog,
            UnlockFingerprint = unlock, CatalogFingerprint = catalog, RuntimeContentFingerprint = content,
            Fingerprint = fingerprint,
            RuntimeModuleDiagnostics = moduleDiagnostics, CaptureComplete = complete,
            CaptureIssue = complete ? "" : !decksComplete ? "CharacterStartingDecksIncomplete" :
                startersUnavailable ? "CharacterStartingRelicsIncomplete" :
                semantic.Complete ? "CapturedEnvironmentInputsIncomplete" : semantic.EvidenceCode
        };
        RecordSemanticContent(signature, runtime);
        return signature;
    }

    private static string IncludeCharacterPoolOrder(string cards, NeowEffectAuthoritySnapshot effect,
        Beta109WorldGenerationSnapshot world)
    {
        // The old signature already binds the roster and individual card pools.
        // Prismatic Gem visits unlocked characters in native order. Colorful
        // selects from the unlocked colors, which can differ from characters.
        var members = (effect.OtherCharacterPools ?? []).Select(p => p.CharacterKey).ToHashSet();
        members.Add(world.CharacterKey);
        if (effect.NativeCharacterPoolOrder is not { } order ||
            !order.SequenceEqual(world.AllCharactersInSourceOrder.Where(members.Contains)))
            cards = IdentityHash(new { Cards = cards, effect.NativeCharacterPoolOrder });
        var colors = effect.ColorfulCandidateColors ?? Beta111EventRules.ColorfulCandidates(world.CharacterKey,
            effect.UnlockedCharacterCardPoolKeys ?? [], world.RngSemantics);
        if (!colors.SequenceEqual(Beta111EventRules.ColorfulCandidates(world.CharacterKey, members, world.RngSemantics)))
            cards = IdentityHash(new { Cards = cards, Colors = colors });
        return cards;
    }

    private static string IncludePotionStock(string potions, IReadOnlyList<NeowEffectPotionSnapshot>? pool,
        IReadOnlyList<NeowEffectPotionSnapshot>? stock)
    {
        // Legacy ordinary captures use the reward pool. A separate shop source
        // can preserve duplicate bottles and a different order within a rarity.
        if (stock is not null && pool is not null && stock.Count == pool.Count &&
            stock.Zip(pool).All(p => p.First.PotionKey == p.Second.PotionKey &&
                p.First.Rarity == p.Second.Rarity && p.First.MerchantCloneRuleExact)) return potions;
        return IdentityHash(new { Potions = potions, Stock = stock?.Select(p => new {
            p.PotionKey, p.Rarity, p.MerchantCloneRuleExact }) });
    }

    private static int[]? ReferenceGroups(Beta109WorldGenerationSnapshot world)
    {
        if (!world.HasUnambiguousSharedAncientAllocation || world.SharedAncientReferenceIds is not { } ids) return null;
        var first = new Dictionary<int, int>();
        var groups = new int[ids.Count];
        for (int i = 0; i < ids.Count; ++i)
        {
            first.TryAdd(ids[i], i);
            groups[i] = first[ids[i]];
        }
        return groups;
    }

    // Keep per-occurrence facts in source order, including duplicate copies.
    // A custom eligibility predicate remains unresolved. Never invoke it here.
    private static bool HasDropFacts(IReadOnlyList<NeowEffectRelicSnapshot>? relics) =>
        relics?.Any(r => r.UsesDefaultDropEligibility.HasValue || r.ModStackable.HasValue) == true;

    private static object? DropFacts(IReadOnlyList<NeowEffectRelicSnapshot>? relics) =>
        relics?.Select(r => new { r.UsesDefaultDropEligibility, r.ModStackable });

    private static bool HasRunPredicates(IReadOnlyList<Beta109RelicBucketSnapshot> buckets) =>
        buckets.Any(b => b.OrderedEntries.Any(e => e.UnmodeledRunEligibility));

    private static object Predicates(IReadOnlyList<Beta109RelicBucketSnapshot> buckets) =>
        buckets.Select(b => b.OrderedEntries.Select(e => e.UnmodeledRunEligibility));

    internal static void RecordSemanticContent(SearchEnvironmentSignature signature, RuntimeAuthoritySnapshot runtime)
    {
        var version = GameVersionIdentity.From(signature.GameVersionIdentity);
        if (!version.IsExact || version != GameVersionIdentity.From(runtime.GameVersion)) return;
        var semantic = runtime.Fingerprint;
        signature.SemanticSchemaVersion = semantic.SchemaVersion;
        signature.SemanticOverallHash = semantic.OverallSemanticHash;
        signature.SemanticDomains = RuntimeAuthorityDomains.Schema1SemanticDomains
            .Where(domain => !string.IsNullOrWhiteSpace(semantic.GetDomainHash(domain)))
            .ToDictionary(domain => domain, semantic.GetDomainHash, StringComparer.Ordinal);
        var comparison = RuntimeAuthorityInterpreter.InterpretVanillaContent(version.ExactVersion,
            semantic.SchemaVersion, signature.SemanticDomains);
        signature.VanillaData = comparison.SameGameVersionBaselineKnown ? comparison.Status switch
        {
            SemanticEnvironmentStatus.VerifiedVanillaMatch => true,
            SemanticEnvironmentStatus.SemanticMismatch => false,
            _ => null
        } : null;
    }

    private static string IdentityHash(object value) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)))).ToLowerInvariant();
}
