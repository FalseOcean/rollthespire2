using System.Numerics;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

// Darv picks from each group, shuffles the picks, then offers the first three
// or the first two plus Dusty Tome. A required option with one guaranteed group
// only needs that group's position in the child shuffle.
internal sealed class AncientOptionDarvDraw(ulong seedOffset, int groups, ulong requiredGroups, bool requiresTome)
{
    internal static AncientOptionDarvDraw? Compile(WorldFastActPlan row, WorldFastAncientOptionPlan menu)
    {
        if (menu.Generator != WorldFastAncientOptionGeneratorKind.Darv ||
            menu.RngSemantics != RngSemanticProfileId.Modern113 ||
            row.SeaGlassTargetPredicates.Length != 0 || row.AncientBranchOptionPredicates.Length > 1) return null;
        var required = new HashSet<ushort>();
        foreach (var branch in row.AncientBranchOptionPredicates)
        {
            if (branch.HasSeaGlassCondition || branch.OptionAlwaysReject || branch.OptionAny.Length > 1) return null;
            required.UnionWith(branch.OptionAny);
        }
        foreach (var condition in row.AncientOptionPredicates)
        {
            if (condition.AlwaysReject || condition.Any.Length > 1 || condition.Ban.Length != 0) return null;
            required.UnionWith(condition.Any);
            required.UnionWith(condition.All);
        }
        if (required.Count is 0 or > 3) return null;
        var groups = menu.Pools.Where(p => p.Role == WorldFastAncientOptionPoolRole.DarvValid).ToArray();
        var tome = menu.Pools.Single(p => p.Role == WorldFastAncientOptionPoolRole.DarvDustyTome).Values[0];
        if (groups.Length is < 3 or > 64) return null;
        bool needsTome = required.Remove(tome);
        if (needsTome && groups.Any(p => p.Values.Contains(tome))) return null;
        ulong mask = 0;
        foreach (ushort target in required)
        {
            int source = -1;
            for (int i = 0; i < groups.Length; i++)
            {
                var options = groups[i].Values;
                if (!options.Contains(target)) continue;
                if (source >= 0 || options.Any(id => id != target)) return null;
                source = i;
            }
            if (source < 0) return null;
            mask |= 1UL << source;
        }
        return new(unchecked(menu.EventEntryHash + (menu.IsShared ? 0UL : (ulong)menu.PlayerSlot)),
            groups.Length, mask, needsTome);
    }

    internal bool Matches(ulong root)
    {
        var parent = new Beta110FastRng(unchecked(root + seedOffset));
        for (int i = 0; i < groups; i++) _ = parent.NextUnit53();
        var shuffle = parent.ForkShuffle();
        bool dusty = parent.NextBool();
        int kept = dusty ? 2 : 3;
        if (requiresTome && !dusty || BitOperations.PopCount(requiredGroups) > kept) return false;
        ulong remaining = requiredGroups;
        for (int tail = groups - 1; tail >= kept && remaining != 0; tail--)
        {
            int pick = shuffle.NextInt(tail + 1);
            // This pick leaves the live prefix forever. A required tail group
            // moves into its place; higher bits no longer participate.
            if ((remaining & (1UL << pick)) != 0) return false;
            if ((remaining & (1UL << tail)) != 0)
                remaining = (remaining & ~(1UL << tail)) | (1UL << pick);
        }
        return true;
    }
}
