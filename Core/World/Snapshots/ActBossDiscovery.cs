using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.World.Snapshots;

// Only identities cross the capture boundary. The order need not equal the
// random boss pool and the first unseen encounter need not be its first member.
public sealed record ActBossDiscovery(IReadOnlyList<ModelKey>? Order, ModelKey? Replacement)
{
    internal static ModelKey? FirstUnseen(IEnumerable<ModelKey> order, IReadOnlySet<ModelKey> seen)
    {
        foreach (var id in order)
            if (!seen.Contains(id)) return id;
        return null;
    }
}

internal static class WorldRoomDiscovery
{
    internal static bool SkipsDiscovery(this Beta109WorldGenerationSnapshot source) =>
        source.CustomRunSkipsDiscovery || source.TestModeFactExact && !source.TestModeIsOff;

    // Legacy solo snapshots did not capture the discovery rule. Preserve the
    // existing explicitly qualified ordinary-flow projection in that case.
    internal static bool CanResolveBoss(this Beta109WorldGenerationSnapshot source, Beta109ActGenerationSnapshot act) =>
        source.SkipsDiscovery() || act.BossDiscovery switch
        {
            { Order: null } => false,
            { } => true,
            null => !source.IsMultiplayer || source.PartyBossDiscoveryExact
        };

    internal static ModelKey? ReplacementBoss(this Beta109WorldGenerationSnapshot source, Beta109ActGenerationSnapshot act)
    {
        if (source.SkipsDiscovery()) return null;
        if (act.BossDiscovery is { } current) return current.Replacement;
        return source.PartyBossDiscoveryOverrides.TryGetValue(act.ActKey.Serialized, out var old) ? old : null;
    }

    internal static bool IsDiscoveryQueue(this Beta109WorldGenerationSnapshot source, Beta109ActGenerationSnapshot act) =>
        !source.SkipsDiscovery() && act.ActKey == new ModelKey("ACT", "OVERGROWTH");

    internal static bool UsesFirstRunQueue(this Beta109WorldGenerationSnapshot source,
        Beta109ActGenerationSnapshot act, int? runs) => runs == 0 && source.IsDiscoveryQueue(act) &&
        source.Profile == Compatibility.RuntimeProfileId.Beta111 && source.ModeFactsExact && source.TestModeFactExact;

    // Older observations predate discovery evidence and retain their
    // qualified standard queue. A new incomplete capture must not look like
    // a veteran account. This affects the queue after, not before, shuffling.
    internal static bool EventOrderUnknown(this Beta109WorldGenerationSnapshot source,
        Beta109ActGenerationSnapshot act, int? runs) =>
        source.IsDiscoveryQueue(act) && source.StartedWithNeow.HasValue &&
        (runs is null || runs == 0 && !source.UsesFirstRunQueue(act, runs));

    internal static bool StartsAtMonster(this Beta109WorldGenerationSnapshot source, int act) =>
        act == 1 && source.StartedWithNeow == false;

    internal static bool HasStandardEventPrefix(this Beta109WorldGenerationSnapshot source, int act, int? runs) =>
        act != 1 || !source.StartsAtMonster(act) && !source.OrderedActCatalog.Any(a => a.Act == act &&
            (source.UsesFirstRunQueue(a, runs) || source.EventOrderUnknown(a, runs)));
}
