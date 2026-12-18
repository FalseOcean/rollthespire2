using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

internal static class SearchQueryProjection
{
    // Old saved requests can still be rechecked and shared without passing through
    // today's editor. Count their actual predicates, including a selected party option.
    internal static int CountConditions(SearchQuery q) =>
        (q.CustomOpeningCardGoals?.Length ?? 0) +
        (q.CombatRelicRewards is { } relics && relics.Slots.Take(relics.Count).Any(k => k.HasValue) ? 1 : 0) +
        (q.OpeningRoute is null ? 0 : 1) + (q.OpeningRouteRelicRequirement is null ? 0 : 1) + q.StructuredOpeningEffects.Count +
        q.RelicSequenceConstraints.Count + (q.TreasureRelics is { } treasure ? treasure.Slots.Take(treasure.Count).Count(k => k.HasValue) : 0) +
        (q.FirstActUnknownEventPrefixCount > 0 ? 1 : 0) + (q.FirstActUnknownMonsterPrefixCount > 0 ? 1 : 0) +
        (q.ElitePrefixResearch is null ? 0 : 1) +
        (q.FishingRodDrawResearch ? 1 : 0) +
        q.EncounterQueues.Count +
        (q.CombatCardRewards is { IsEmpty: false } ? 1 : 0) + (q.CombatPotionRewards is { IsEmpty: false } ? 1 : 0) +
        (q.CombatCardExclusion is { IsEmpty: false } ? 1 : 0) + q.LegacyCombatRewardConstraints.Count(c => !c.IsEmpty) +
        q.AncientBranches.Count + q.LegacyNeow.NeowRelics.Any.Count + q.LegacyNeow.NeowRelics.All.Count +
        q.LegacyNeow.NeowRelics.Ban.Count + (q.NeowOfferWhitelist is null ? 0 : 1) +
        (TransformationAggregateCondition.HasLegacyNeow(q.LegacyNeow with { NeowRelics = ModelKeySetFilter.Empty }) ? 1 : 0) +
        q.LegacyWorld.AncientSeaGlassTargetFilters.Count + q.LegacyWorld.BossFilters.Count +
        q.LegacyWorld.AncientIdentityFilters.Count + q.LegacyWorld.AncientOptionFilters.Count + q.EventResultConditions.Count +
        q.EventSequenceConstraints.Count + q.VariantBossBranches.Count + q.LegacyWorld.BossOrdinalFilters.Count + q.StandardMaps.Count + q.StandardMapRoutes.Count +
        (q.MerchantPotionConditions?.Count ?? 0) + q.MerchantRelicConditions.Count + q.MerchantColorlessConditions.Count +
        q.MerchantColorlessSequenceConditions.Count +
        q.RelicShopSequenceConditions.Count + (q.TransformationAggregate is null ? 0 : 1) +
        q.Players.Sum(p => CountConditions(p.Conditions) + (p.Offers.IsEmpty ? 0 : 1) +
            (p.SelectedOption is null ? 0 : 1) + p.Results.Count);

    internal static QueryHistoryEntry? Find(IEnumerable<QueryHistoryEntry> records, string key, string environment,
        SearchEnvironmentSignature signature, bool known, string? preferred = null) => records.Where(record =>
            record.QueryKey == key && record.EnvironmentFingerprint == environment &&
            (known ? SearchEnvironmentIdentity.Compare(record.EnvironmentSignature, signature).Status == SearchEnvironmentComparisonStatus.Same
                : !record.EnvironmentKnown)).OrderByDescending(record => record.Id == preferred)
            .ThenByDescending(record => record.LastUsedAtUtc).FirstOrDefault();

    internal static QueryHistoryEntry Create(WorkbenchSearchDraft draft, SeedLibraryContext? context,
        SearchEnvironmentSignature signature, string batchId, IEnumerable<QueryHistoryEntry> records, string? recordId = null) =>
        Create(draft, context, signature, batchId, records, recordId, QueryHistoryKeys.For(draft, signature));

    internal static QueryHistoryEntry Create(WorkbenchSearchDraft draft, SeedLibraryContext? context,
        SearchEnvironmentSignature signature, string batchId, IEnumerable<QueryHistoryEntry> records, string? recordId,
        QueryHistoryKeys keys)
    {
        string key = keys.QueryKey, environment = keys.EnvironmentFor(batchId);
        bool known = keys.KnownEnvironment is not null;
        return new QueryHistoryEntry
        {
            Id = recordId ?? QueryHistoryIdentity.AvailableRecordId(key, environment, records), QueryKey = key, IdentityVersion = 2,
            EnvironmentKnown = known, EnvironmentFingerprint = environment,
            RuntimeEnvironmentFingerprint = known ? signature.Fingerprint : "",
            EnvironmentSignature = signature.Snapshot(), Draft = draft.ToPresetIntent(), Context = context
        };
    }
}
