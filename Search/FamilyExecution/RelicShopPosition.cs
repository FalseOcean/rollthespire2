using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

// A shop child can be tested separately from other bags. Either the
// selected indexes of an ordered prefix are known, or several clauses
// locate one identity within a set of sale slots.
internal sealed record RelicShopPosition(int Bucket, int Length)
{
    internal readonly record struct OrdinaryPrefix(int Bucket, int Length, int Depth, uint Mask);
    internal OrdinaryPrefix? Prefix { get; private init; }
    internal int InitialPosition { get; private init; }
    internal uint AllowedSlots { get; private init; }
    internal int[]? OrderedDraws { get; private init; }
    internal double Survival { get; private init; }
    internal double ExpectedDraws { get; private init; }
    internal int Depth => OrderedDraws?.Length ?? 32 - BitOperations.LeadingZeroCount(AllowedSlots);
    internal string Revision => OrderedDraws is not null ? ".OrderedShopDraws.v2" : ".SingleShopPosition.v2";

    internal static RelicShopPosition? Prepare(RelicFamilyPlan plan)
    {
        if (plan.AlwaysReject || !plan.Pool.UsesChildShuffle || plan.ShopPredicates.Length == 0 ||
            plan.Predicates.Any(p => p.Lane == 3)) return null;
        var pool = plan.Pool;
        int bucket = UniquePersonalBucket(pool, 4);
        if (bucket < 0) return null;
        int offset = pool.BucketOffsets[bucket], length = pool.BucketLengths[bucket];
        // An unsellable entry advances the shuffle, but not the sale slot.
        foreach (byte flags in pool.EntryFlags.AsSpan(offset, length))
            if ((flags & 1) == 0) return null;
        var entries = pool.DenseRelicIds.AsSpan(offset, length);
        var result = Ordered(plan, bucket, entries) ?? Single(plan, bucket, entries);
        if (result is null) return null;
        if (plan.Predicates is not [var rowPredicate]) return result;
        int ordinary = UniquePersonalBucket(pool, rowPredicate.Lane + 1);
        if (ordinary < 0) return result;
        uint mask = (plan with { ShopPredicates = [], LastRequiredBucket = ordinary }).RequiredPrefixMask();
        return mask == 0 ? result : result with { Prefix = new(ordinary, pool.BucketLengths[ordinary], rowPredicate.RangeValue, mask) };
    }

    private static RelicShopPosition? Ordered(RelicFamilyPlan plan, int bucket, ReadOnlySpan<ushort> ids)
    {
        if (plan.ShopPredicates is not [{ OrderMode: 0 } row] || row.Count > ids.Length) return null;
        int count = Array.FindLastIndex(row.TargetIds, id => id != ushort.MaxValue) + 1;
        if (count == 0 || row.TargetIds.AsSpan(0, count).Contains(ushort.MaxValue)) return null;
        int length = ids.Length;
        double pass = 1, expected = 0;
        // Conditional on earlier draws matching, every future target has a known
        // position. Simulate just those required swaps once in the immutable plan.
        var entries = ids.ToArray();
        var draws = new int[count];
        for (int i = 0; i < draws.Length; i++)
        {
            int selected = Array.IndexOf(entries, row.TargetIds[i], 0, length);
            // A second copy could satisfy the same slot through a different swap.
            if (selected < 0 || entries.AsSpan(selected + 1, length - selected - 1).Contains(row.TargetIds[i])) return null;
            if (length > 1) expected += pass;
            pass /= length;
            draws[i] = selected;
            entries[selected] = entries[--length];
        }
        return new(bucket, ids.Length) { OrderedDraws = draws, Survival = pass, ExpectedDraws = expected };
    }

    private static RelicShopPosition? Single(RelicFamilyPlan plan, int bucket, ReadOnlySpan<ushort> ids)
    {
        ushort? identity = null;
        uint allowed = uint.MaxValue;
        foreach (var row in plan.ShopPredicates)
        {
            if (row.Count > ids.Length || row.Count > 32) return null;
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
        int position = ids.IndexOf(identity.Value);
        if (position < 0 || position != ids.LastIndexOf(identity.Value)) return null;
        int depth = 32 - BitOperations.LeadingZeroCount(allowed);
        return new(bucket, ids.Length)
        {
            InitialPosition = position, AllowedSlots = allowed,
            Survival = (double)BitOperations.PopCount(allowed) / ids.Length,
            ExpectedDraws = depth * (1 - (depth - 1d) / (2 * ids.Length))
        };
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
        int length = Length;
        if (OrderedDraws is { } draws)
        {
            foreach (int target in draws)
            {
                if (length > 1 && child.NextInt(length) != target) return false;
                length--;
            }
            return true;
        }
        int position = InitialPosition;
        for (uint slots = AllowedSlots; slots != 0; slots >>= 1)
        {
            int selected = length > 1 ? child.NextInt(length) : 0;
            if (selected == position) return (slots & 1) != 0;
            if (--length == position) position = selected;
        }
        return false;
    }
}
