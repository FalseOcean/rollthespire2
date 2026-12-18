using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

// Each eligible entry appears once in the child shuffle. Several clauses about
// one identity restrict the same sale position, including wildcard prefixes.
internal sealed record RelicShopPosition(int Bucket, int Length, int InitialPosition, uint AllowedSlots)
{
    internal const string Revision = ".SingleShopPosition.v1";
    internal readonly record struct OrdinaryPrefix(int Bucket, int Length, int Depth, uint Mask);
    internal OrdinaryPrefix? Prefix { get; init; }
    internal int Depth => 32 - BitOperations.LeadingZeroCount(AllowedSlots);
    internal double Survival => (double)BitOperations.PopCount(AllowedSlots) / Length;
    internal double ExpectedDraws => Depth * (1 - (Depth - 1d) / (2 * Length));

    internal static RelicShopPosition? Prepare(RelicFamilyPlan plan)
    {
        if (plan.AlwaysReject || !plan.Pool.UsesChildShuffle || plan.ShopPredicates.Length == 0 ||
            plan.Predicates.Any(p => p.Lane == 3)) return null;
        var pool = plan.Pool;
        int bucket = UniquePersonalBucket(pool, 4);
        if (bucket < 0) return null;
        int offset = pool.BucketOffsets[bucket], length = pool.BucketLengths[bucket];
        ushort? identity = null;
        uint allowed = uint.MaxValue;
        foreach (var row in plan.ShopPredicates)
        {
            if (row.Count > length || row.Count > 32) return null;
            bool specified = false;
            for (int slot = 0; slot < row.Count; ++slot)
            {
                ushort id = row.TargetIds[slot];
                if (id == ushort.MaxValue) continue;
                if (specified || identity is not null && id != identity) return null;
                identity = id;
                specified = true;
                allowed &= row.OrderMode == 0 ? 1u << slot : uint.MaxValue >> (32 - row.Count);
            }
        }
        if (identity is null || allowed == 0) return null;
        int position = -1;
        for (int i = 0; i < length; ++i)
        {
            // An ineligible tail would advance the raw shuffle but not the sale
            // slot. The general matcher already accounts for both positions.
            if ((pool.EntryFlags[offset + i] & 1) == 0) return null;
            if (pool.DenseRelicIds[offset + i] != identity) continue;
            if (position >= 0) return null;
            position = i;
        }
        if (position < 0) return null;
        var result = new RelicShopPosition(bucket, length, position, allowed);
        if (plan.Predicates is not [var rowPredicate]) return result;
        int ordinary = UniquePersonalBucket(pool, rowPredicate.Lane + 1);
        if (ordinary < 0) return result;
        uint mask = (plan with { ShopPredicates = [], LastRequiredBucket = ordinary }).RequiredPrefixMask();
        return mask == 0 ? result : result with { Prefix = new(ordinary, pool.BucketLengths[ordinary], rowPredicate.RangeValue, mask) };
    }

    private static int UniquePersonalBucket(RelicFamilyPool pool, int kind)
    {
        int bucket = -1;
        for (int i = 0; i < pool.BucketCount; i++)
        {
            if (pool.BucketScopes[i] != 1 || pool.BucketKinds[i] != kind) continue;
            if (bucket >= 0) return -1;
            bucket = i;
        }
        return bucket;
    }

    internal bool Matches(ulong root)
    {
        var parent = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
        for (int i = 0; i < Bucket; ++i) parent.ConsumeShuffleSeed();
        var child = parent.ForkShuffle();
        int position = InitialPosition, length = Length;
        for (uint slots = AllowedSlots; slots != 0; slots >>= 1)
        {
            int selected = length > 1 ? child.NextInt(length) : 0;
            if (selected == position) return (slots & 1) != 0;
            if (--length == position) position = selected;
        }
        return false;
    }
}
