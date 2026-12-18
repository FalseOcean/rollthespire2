using System.Runtime.CompilerServices;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Prediction.Maps;

// StandardActMap consumes the Act's room count and GetMapPointTypes, not its
// event/Boss history. Both vanilla first Acts have the same law. A new Act
// at the same depth need not have either the same length or the same icons.
internal static class StandardMapLayout
{
    internal static ActKind? Kind(ModelKey key, int act) => (key.Category, key.Entry, act) switch
    {
        ("ACT", "OVERGROWTH", 1) => ActKind.Overgrowth,
        ("ACT", "UNDERDOCKS", 1) => ActKind.Underdocks,
        ("ACT", "HIVE" or "THINGS_DEPTHS", 2) => ActKind.Hive,
        ("ACT", "GLORY", 3) => ActKind.Glory,
        _ => null
    };

    internal static bool Supports(Beta109WorldGenerationSnapshot? generation, int act, ModelKey key, bool multiplayer)
    {
        if (Kind(key, act) is not { } kind) return false;
        if (key.Entry == "THINGS_DEPTHS" && generation?.OrderedActCatalog.Any(row => row.ActKey == key && row.ThingsAct) != true)
            return false;
        if (generation is null) return true;
        foreach (var row in generation.OrderedActCatalog)
            if (row.ActKey == key && (row.Act != act || row.MapRuleIntercepted || row.TotalNormalRooms !=
                Beta111StandardMapGenerator.GetNumberOfRooms(kind, multiplayer))) return false;
        return true;
    }

    internal const int All = 7;
    internal static int Scope(int act) => act == 0 ? All : 1 << (act - 1);

    private sealed record Layouts(int Mask);
    private static readonly ConditionalWeakTable<Beta109WorldGenerationSnapshot, Layouts> Solo = new();
    private static readonly ConditionalWeakTable<Beta109WorldGenerationSnapshot, Layouts> Party = new();

    // Cache by immutable authority, never by seed or global environment.
    internal static int Uniform(Beta109WorldGenerationSnapshot? source, bool multiplayer) =>
        source is null ? All : multiplayer
            ? Party.GetValue(source, static s => Inspect(s, true)).Mask
            : Solo.GetValue(source, static s => Inspect(s, false)).Mask;

    private static Layouts Inspect(Beta109WorldGenerationSnapshot source, bool multiplayer)
    {
        int mask = 0;
        for (int act = 1; act <= 3; act++)
        {
            var group = source.ActSelectionGroups.FirstOrDefault(g => g.Act == act);
            if (act == 1 && source.Act1OverrideExact && source.Act1OverrideResolvedKey is { IsValid: true } chosen)
            {
                if (Supports(source, act, chosen, multiplayer)) mask |= Scope(act);
                continue;
            }
            if (group is not null && (!group.EligibilityAndOrderExact || group.EligibleActsInSourceOrder.Count == 0 ||
                group.SelectionMode == Beta109ActSelectionMode.Unsupported)) continue;
            // Historical map-only snapshots may omit Act selection. Still
            // honor any contrary catalog evidence they actually contain.
            IEnumerable<ModelKey> eligible = group is null
                ? source.OrderedActCatalog.Where(a => a.Act == act).Select(a => a.ActKey)
                : group.SelectionMode == Beta109ActSelectionMode.DeterministicFirst
                    ? group.EligibleActsInSourceOrder.Take(1) : group.EligibleActsInSourceOrder;
            if (eligible.All(key => Supports(source, act, key, multiplayer))) mask |= Scope(act);
        }
        return new(mask);
    }

    internal static int ForSeed(Beta109WorldGenerationSnapshot? source, bool multiplayer, int required, string seed)
    {
        int known = Uniform(source, multiplayer);
        if (source is null || (known & required) == required) return known;
        ulong root = XxHash64.HashUtf8(seed, 0UL);
        for (int act = 1; act <= 3; act++)
            if ((required & ~known & Scope(act)) != 0 &&
                Beta109WorldSnapshotProjector.TryGetSelectedAct(source, root, seed, act, out var key) &&
                Supports(source, act, key, multiplayer)) known |= Scope(act);
        return known;
    }
}
