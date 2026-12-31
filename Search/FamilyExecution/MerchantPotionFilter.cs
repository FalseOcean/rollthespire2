using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// Initial inventories only. A slot in the captured ordered stock is the dense
// ID. That agrees with removing by key only when the keys are unique.
internal static class MerchantPotionFilter
{
    internal static FilterBodyDescription? TryPrepare(SearchModel model, FilterExecutionPreferences preferences)
    {
        const string id = MerchantPotionCondition.Domain;
        const string revision = id + ".Cpu.InitialStock.v2";
        var compiled = model.CompiledSearch;
        var authority = compiled.Context.Authority;
        if (compiled.NormalizedQuery.MerchantPotionConditions is not { Count: > 0 and <= 32 } rows ||
            authority.ProfileId != RuntimeProfileId.Beta111 || authority.PlayerSlotIndex < 0 ||
            authority.PlayerSlotIndex >= authority.PlayersCount ||
            NormalMerchantPotionProjector.Stock(authority) is not { Count: < ushort.MaxValue } stock ||
            !Beta111NormalMerchantShopsContinuation.HasUnconditionalPotionStock(stock) ||
            stock.DistinctBy(p => p.PotionKey).Count() != stock.Count) return null;

        int visits = rows.Max(r => r.LastMerchant);
        bool modern = authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        // In modern inventories only the first visit's bottles are independent of whether cards fill.
        if ((!modern || visits > 1) && (!NormalMerchantPotionProjector.KnowsCardConsumption(authority) ||
            !CustomWorldRules.HasMerchantCardStock(compiled.Context.AppliedCustomRun, authority))) return null;

        var calls = Beta111NormalMerchantShopsContinuation.For(modern);
        ulong salt = Beta111Profile.Instance.DeriveNamedStreamSeed((ulong)authority.PlayerSlotIndex, "shops");
        // Stable grouping preserves PotionFactory's order within each rarity.
        var ordered = stock.OrderBy(p => p.Rarity).ToArray();
        int size = ordered.Length;
        var lanes = new (int Offset, int Length)[3];
        int offset = 0;
        for (int r = 0; r < lanes.Length; r++)
        {
            int length = ordered.Count(p => (int)p.Rarity == r);
            lanes[r] = (offset, length);
            offset += length;
        }
        var offers = new uint[visits * size];
        var due = new uint[visits];
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            int target = Array.FindIndex(ordered, p => p.PotionKey == row.TargetPotionKey);
            if (target < 0 || (uint)ordered[target].Rarity >= (uint)lanes.Length) return null;
            for (int visit = row.FirstMerchant - 1; visit < row.LastMerchant; visit++)
                offers[visit * size + target] |= 1u << i;
            due[row.LastMerchant - 1] |= 1u << i;
        }

        // A fresh three-draw list per shop, but one continuing personal Shops stream.
        // Prices, sale and other items consume words without affecting these choices.
        uint required = uint.MaxValue >> (32 - rows.Count);
        bool Matches(ulong root)
        {
            var rng = new Beta110FastRng(unchecked(root + salt));
            uint found = 0;
            for (int visit = 0; visit < visits; visit++)
            {
                int skip = visit == 0 ? calls.FirstPotion - 1 : calls.Total - 6;
                for (; skip > 0; skip--) _ = rng.NextUnit53();
                int low = size, high = size;
                for (int i = 0; i < 3; i++)
                {
                    var (start, count) = lanes[(int)PotionRarityRules.Evaluate(rng.NextFloat())];
                    // Map the rank among remaining items back over up to two
                    // holes, in increasing order. Other rarities consume no space.
                    bool skipLow = (uint)(low - start) < (uint)count;
                    bool skipHigh = (uint)(high - start) < (uint)count;
                    int item = start + rng.NextInt(count - (skipLow ? 1 : 0) - (skipHigh ? 1 : 0));
                    if (skipLow && item >= low) item++;
                    if (skipHigh && item >= high) item++;
                    found |= offers[visit * size + item];
                    if (found == required) return true;
                    high = Math.Max(low, item);
                    low = Math.Min(low, item);
                }
                if ((due[visit] & ~found) != 0) return false;
            }
            return true;
        }

        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        // Bound planning cost independently of the number of overlapping windows.
        double? estimate = FamilyAuxiliaryEvidence.Read(id, "SingleWindowProbability",
            () => MerchantPotionProbability.Solve(stock, [rows.MinBy(r => r.LastMerchant - r.FirstMerchant)!]),
            null, model.SnapshotFingerprint);
        var filter = new PreparedFilter(id)
        {
            Obligations = [new(id)],
            Survival = estimate is > 0
                ? FamilySurvivalProjection.Resolved(id, estimate.Value, "MerchantPotion.SingleWindowEstimate")
                : FamilySurvivalProjection.Unresolved(id, "MerchantPotion.UnknownWindowEstimate")
        };
        return new(filter, revision, authority.ProfileId)
        {
            InputIdentity = model.SnapshotFingerprint, PlayersCount = authority.PlayersCount,
            CpuWorkers = workers, WindowCapacity = 65536, CpuChunkCapacity = CpuFilterExecution.Capacity,
            MaximumEntryRootWindowSize = Math.Min(16384, workers * 1024),
            PerformanceProjection = compact => CpuFilterExecution.Describe(id, revision, workers, 65536, authority.ProfileId, compact),
            Cost = new() { Quote = (_, geometry, _) => FamilyCoarsePricing.Cpu(id, "ThreeBottles",
                120 * visits, workers, geometry, $"Visits={visits};Stock={stock.Count};UpperVisitCount") },
            SmallTailCpuMatcher = Matches,
            CreateExecution = (body, _) => new CpuFilterExecution(body, Beta111Profile.Instance, Matches)
        };
    }
}
