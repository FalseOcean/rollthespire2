using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Search.Contracts;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Workspace;

internal readonly record struct QueryHistoryKeys(string QueryKey, string? KnownEnvironment)
{
    internal static QueryHistoryKeys For(WorkbenchSearchDraft draft, SearchEnvironmentSignature environment) =>
        new(QueryHistoryIdentity.Key(draft), SearchEnvironmentIdentity.IsComparable(environment)
            ? QueryHistoryIdentity.EnvironmentKey(draft, environment) : null);

    internal string EnvironmentFor(string batchId) => KnownEnvironment ?? "unknown:" + batchId;
}

internal static class QueryHistoryIdentity
{
    // Only unordered predicates are sorted. Player order, pickup order, slots,
    // and other ordered observations are deliberately left intact.
    private static readonly HashSet<string> Sets = new(StringComparer.Ordinal)
    {
        "Any", "All", "Ban", "AllowedKeys", "OptionAny", "SeaGlassTargetAny", "EventSequenceConstraints",
        "EventResultConditions", "VariantBossBranches", "AncientBranches", "RelicSequenceConstraints",
        "RelicShopSequenceConditions", "MerchantRelicConditions", "MerchantPotionConditions", "MerchantColorlessSequenceConditions", "StandardMaps",
        "BossFilters", "BossOrdinalFilters", "AncientIdentityFilters", "AncientOptionFilters",
        "AncientSeaGlassTargetFilters", "StructuredOpeningEffects", "unlocked_epochs", "encounters_seen", "CardKeys"
    };

    internal static string Key(WorkbenchSearchDraft draft)
    {
        var clean = draft.ToPresetIntent();
        var query = clean.Query;
        if (query.Players.Count > 0)
        {
            try { query = PartyInitialQuery.BindSharedConditions(query); }
            // Saved presets may contain conflicting conditions. Keep their raw
            // identity; normalization failure here must never discard user intent.
            catch (ArgumentException) { }
        }
        if (query.StandardMapRoutes.All(route => route is { IsValid: true }) &&
            query.StandardMapRoutes.Select(route => route.Act).Distinct().Count() == query.StandardMapRoutes.Count)
            query = query with { StandardMapRoutes = query.StandardMapRoutes.Select(route => route.Normalize()).OrderBy(route => route.Act).ToArray() };
        if (query.FishingRodDrawRequirements is { } draws)
        {
            if (!query.FishingRodDrawResearch)
                query = query with { FishingRodDrawRequirements = null };
            else if (draws.Count > 0 && draws.All(row => row is { DrawOrdinal: > 0, PoolSize: > 0 }))
                query = query with { FishingRodDrawRequirements = FishingRodDrawResearch.NormalizeRequirements(draws) };
        }
        string key = Hash(new { IntentVersion = 2, clean.Character, clean.Ascension, clean.Mode, Query = query, clean.AncientPremises,
            Players = clean.Players.Select(p => new { p.Slot, p.Character, UnlockPolicy = p.UnlockSource }).ToArray() });
        return clean.UseFullUnlocks ? Hash(new { FullUnlockQuery = key }) : key;
    }

    internal static string EnvironmentKey(WorkbenchSearchDraft draft, SearchEnvironmentSignature signature)
    {
        string key = EnvironmentKey(draft, signature.Fingerprint);
        if (draft.Environment is { } environment)
            key = Hash(new { SearchEnvironment = environment, Snapshot = key });
        return UsesRevisedTreasureClaims(draft, signature.GameVersionIdentity)
            ? key + TreasureRelicSearchCondition.ClaimSequenceRevision : key;
    }

    internal static bool UsesPreviousTreasureRules(QueryHistoryEntry record) => record.EnvironmentKnown &&
        UsesRevisedTreasureClaims(record.Draft, record.EnvironmentSignature?.GameVersionIdentity) &&
        !record.EnvironmentFingerprint.EndsWith(TreasureRelicSearchCondition.ClaimSequenceRevision, StringComparison.Ordinal);

    private static bool UsesRevisedTreasureClaims(WorkbenchSearchDraft draft, string? version) =>
        draft.Mode == WorldGameMode.Singleplayer && draft.Players.Count == 0 && draft.Query.Players.Count == 0 &&
        draft.Query.TreasureRelics?.UsesPriorClaim(RuntimeVersionCompatibility.Resolve(version).SemanticProfileId) == true;

    internal static string EnvironmentKey(WorkbenchSearchDraft draft, string runtimeFingerprint) => Hash(new
    {
        EnvironmentVersion = 2, Runtime = runtimeFingerprint,
        // Only these seat facts change seed-filter results. Keep the persisted hash stable
        // when the native serialized unlock object gains unrelated fields such as Wongo points.
        Players = draft.Players.Select(p => new { p.Slot, Unlocks = p.Unlocks is not { } unlocks ? null :
            new {
                unlocked_epochs = unlocks.UnlockedEpochs, encounters_seen = unlocks.EncountersSeen,
                number_of_runs = unlocks.NumberOfRuns == 0 ? 0 : 1
            } }).ToArray()
    });
    internal static string RecordId(string queryKey, string environmentFingerprint) => Hash(new { Query = queryKey, Environment = environmentFingerprint });
    internal static string AvailableRecordId(string queryKey, string environment, IEnumerable<QueryHistoryEntry> records)
    {
        string original = RecordId(queryKey, environment), id = original;
        int suffix = 0;
        while (records.Any(record => record.Id == id)) id = original + ":environment-v2:" + ++suffix;
        return id;
    }

    private static string Hash(object value)
    {
        var node = JsonSerializer.SerializeToNode(value, SearchPresetStore.CreateJsonOptions());
        string canonical = Canonical(node, "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string Canonical(JsonNode? node, string name)
    {
        if (node is JsonObject obj)
            return "{" + string.Join(",", obj.Where(p => p.Key is not ("StandardMapRoutes" or "MerchantRelicConditions") || p.Value is not JsonArray { Count: 0 })
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value, p.Key))) + "}";
        if (node is JsonArray array)
        {
            IEnumerable<string> items = array.Select(item => Canonical(item, ""));
            if (Sets.Contains(name)) items = items.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            return "[" + string.Join(",", items) + "]";
        }
        return node?.ToJsonString() ?? "null";
    }
}
