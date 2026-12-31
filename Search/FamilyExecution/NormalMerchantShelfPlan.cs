using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed class NormalMerchantShelfPlan
{
    internal const int RowsOffset = 8 + 3 * 5;
    internal static int LaneOffset(int lane) => 8 + lane * 5;
    private static readonly ModelKey Circlet = new("RELIC", "CIRCLET");
    internal uint[][] Buffers { get; }
    internal bool MayRetainUnknown { get; }
    internal double? RawTailSurvival { get; }
    internal bool UsesRawTailGate { get; }
    private readonly RuntimeContextAuthoritySnapshot _authority;
    private readonly MerchantRelicCondition[] _rows;
    private readonly int _maximumLane;
    internal bool UsesShortTailShader { get; }

    private NormalMerchantShelfPlan(uint[][] buffers, int maximumLane, bool mayRetainUnknown, bool usesRawTailGate, bool shortTailShader, double? rawTailSurvival,
        RuntimeContextAuthoritySnapshot authority, MerchantRelicCondition[] rows)
    {
        Buffers = buffers;
        _maximumLane = maximumLane;
        MayRetainUnknown = mayRetainUnknown;
        UsesRawTailGate = usesRawTailGate;
        UsesShortTailShader = shortTailShader;
        RawTailSurvival = rawTailSurvival;
        _authority = authority;
        _rows = rows;
    }

    internal bool Reference(ulong root) =>
        MerchantRelicQueryEvaluator.Evaluate(_rows, _authority, root).Disposition != SearchDisposition.NoMatch;

    internal static bool TryCompile(SearchModel model, out NormalMerchantShelfPlan? plan, out string issue,
        bool allowPartyCpu = false)
    {
        plan = null;
        var authority = model.Authority;
        var rows = model.CompiledSearch.NormalizedQuery.MerchantRelicConditions.ToArray();
        issue = "NormalMerchantShelf.RequiresModernSeatRows";
        if (rows.Length == 0 || rows.Any(row => row.FirstMerchant < 1 || row.FirstMerchant > row.LastMerchant ||
            row.LastMerchant > NormalMerchantRelicProjector.MerchantCount || !row.TargetRelicKey.IsValid) ||
            !NormalMerchantRelicProjector.HasInitialSeat(authority) || authority.PlayersCount > 1 && !allowPartyCpu ||
            authority.WorldAuthority?.Beta109Generation is not { RngSemantics: RngSemanticProfileId.Modern113 } generation)
            return false;
        if (!RelicFamilyPlanCompiler.TryCompilePool(model, out var pool, out var ids, out _, out issue)) return false;

        // Eligibility and stock counts are root-independent attributes of the captured entries.
        // Recover them by key; the probe seed's shuffled positions are never used.
        var projection = RelicSequencePredictor.PredictFromRootHash(Beta111Profile.Instance, 0, "shelf-eligibility",
            authority.WorldAuthority);
        if (projection.Status != SeedDomainEvaluationStatus.Evaluated || projection.ShopStockCount is not { } shop)
        {
            issue = projection.IssueCode;
            return false;
        }
        // meta[0..7]: last shop, row count, certain/possible Shop stock, potion mode,
        // potion offset/count and shop call count. Each lane has offset, length,
        // personal bucket's UpFront fork index, possible stock and certain stock.
        uint[] meta = new uint[RowsOffset + 3 * rows.Length];
        var data = new List<uint>();
        meta[0] = (uint)rows.Max(row => row.LastMerchant);
        meta[1] = (uint)rows.Length;
        meta[2] = (uint)shop.Certain;
        meta[3] = (uint)shop.Possible;
        meta[7] = (uint)Beta111NormalMerchantShopsContinuation.For(true).Total;
        // An added character pool can blacklist colorless identities. If a
        // future inventory could fail to populate, its successor has no known
        // Shops cursor. The first visit rolls its two relics before cards.
        bool cardStockKnown = CustomWorldRules.HasMerchantCardStock(model.CompiledSearch.Context.AppliedCustomRun, authority);
        var potions = cardStockKnown ? authority.EffectAuthority?.MerchantPotionStock : null;
        bool shapeExact = cardStockKnown && (authority.EffectAuthority?.MerchantInitialInventoryShapeExact == true ||
            Beta111NormalMerchantShopsContinuation.HasUnconditionalPotionStock(potions));
        meta[4] = shapeExact ? 0u : potions is null ? 1u : 2u;
        bool uncertain = meta[0] > 1 && (!shapeExact || shop.Certain != shop.Possible && shop.Certain < meta[0] - 1);
        // The compiler prefixes this seat's buckets with the shared shuffle
        // and every preceding seat. Fork numbers stay absolute in UpFront.
        int firstPersonal = pool.BucketCount - generation.PlayerRelicBuckets.Count;
        var removed = generation.RemovedOpeningBagRelics;
        int maximumLane = 1;
        for (int lane = 0; lane < 3; lane++)
        {
            var contents = projection.GetPlayerLane((RelicSequenceKind)lane);
            if (contents is null || contents.IssueCode.Length > 0 || contents.FullEntries.Count != contents.TotalCount)
            {
                issue = "NormalMerchantShelf.MissingOrdinaryLaneEligibility";
                return false;
            }
            var eligible = contents.FullEntries.ToDictionary(entry => entry.RelicKey, entry =>
                NormalMerchantRelicProjector.Eligible(entry, authority.PlayersCount, projection.EarlyLastingCandyEligible), ModelKeyComparer.Instance);
            int bucket = Enumerable.Range(0, pool.BucketCount).FirstOrDefault(i =>
                pool.BucketScopes[i] == 1 && pool.BucketKinds[i] == lane + 1, -1);
            int at = LaneOffset(lane);
            meta[at] = (uint)data.Count;
            meta[at + 2] = bucket < 0 ? uint.MaxValue : (uint)bucket;
            if (bucket < 0) continue;
            var raw = generation.PlayerRelicBuckets[bucket - firstPersonal].OrderedEntries;
            if (raw.Count > 128) { issue = "NormalMerchantShelf.LocalLaneCapacity"; return false; }
            maximumLane = Math.Max(maximumLane, raw.Count);
            meta[at + 1] = (uint)raw.Count;
            foreach (var entry in raw)
            {
                // Custom modifiers remove from the populated deque, after the
                // original shuffle. Keep their original positions and consume
                // them as unavailable when they reach the end of a raw bag.
                bool? allowed;
                if (removed?.Contains(entry.RelicKey) == true)
                    allowed = false;
                else if (!eligible.TryGetValue(entry.RelicKey, out allowed))
                { issue = "NormalMerchantShelf.MissingOrdinaryLaneEligibility"; return false; }
                if (allowed != false) meta[at + 3]++;
                if (allowed == true) meta[at + 4]++;
                uncertain |= !allowed.HasValue;
                uint flags = allowed == true ? 3u : allowed == false ? 0u : 1u;
                uint id = entry.RelicKey == Circlet ? 0u : (uint)ids[entry.RelicKey] + 1u;
                data.Add(id * 4u + flags);
            }
        }
        meta[5] = (uint)data.Count;
        if (meta[4] == 2 && meta[0] > 1)
        {
            // The source removes the first stock entry with the selected key.
            // Distinct keys allow the shader to remove exactly the chosen index.
            if (potions!.Select(p => p.PotionKey).Distinct().Count() != potions!.Count)
            { issue = "NormalMerchantShelf.DuplicatePotionStockKeys"; return false; }
            foreach (var potion in potions)
                data.Add(((uint)potion.Rarity << 1) | (potion.MerchantCloneRuleExact ? 1u : 0u));
            meta[6] = (uint)potions.Count;
        }
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int at = RowsOffset + 3 * i;
            meta[at] = (uint)(row.FirstMerchant - 1);
            meta[at + 1] = (uint)row.LastMerchant;
            // A packed zero is reserved for the exhausted Rare fallback, Circlet.
            meta[at + 2] = row.TargetRelicKey == Circlet ? 0u :
                ids.TryGetValue(row.TargetRelicKey, out var target) ? (uint)target + 1u : uint.MaxValue;
        }
        double? rawTailSurvival = null;
        bool shortTailShader = false;
        uint[] tail = !uncertain && shapeExact && shop.Certain == shop.Possible
            ? PackRawTailGate(meta, data, RowsOffset, rows.Length, out rawTailSurvival, out shortTailShader) : [];
        if (tail.Length != 0) meta = [..meta, ..tail];
        plan = new([meta, data.ToArray()], maximumLane, uncertain, tail.Length != 0, shortTailShader, rawTailSurvival, authority, rows);
        issue = "";
        return true;
    }

    // For a target offered by its last allowed visit, at most two ordinary
    // draws per visit and one fallback draw per preceding depleted Shop can
    // have consumed its lane. All excluded entries may precede it in the raw
    // shuffle. A miss in this enlarged raw prefix proves the target cannot
    // appear. A hit still needs the complete Shops replay.
    private static uint[] PackRawTailGate(uint[] meta, List<uint> data, int rowsOffset, int rowCount, out double? gatePass, out bool shortTailShader)
    {
        gatePass = null;
        shortTailShader = false;
        const int maxTargets = 6, maxRawDraws = 12;
        var entries = new Dictionary<uint, (int Lane, int Position)>();
        var duplicates = new HashSet<uint>();
        for (int lane = 0; lane < 3; lane++)
        {
            int at = 8 + 5 * lane;
            for (int position = 0; position < meta[at + 1]; position++)
            {
                uint item = data[(int)meta[at] + position];
                if ((item & 1u) != 0 && !entries.TryAdd(item >> 2, (lane, position)))
                    duplicates.Add(item >> 2);
            }
        }

        var earliestDeadline = new Dictionary<uint, int>();
        for (int row = 0; row < rowCount; row++)
        {
            int at = rowsOffset + 3 * row;
            uint id = meta[at + 2];
            if (id == 0 || duplicates.Contains(id) || !entries.ContainsKey(id)) continue;
            int end = (int)meta[at + 1];
            if (!earliestDeadline.TryGetValue(id, out int prior) || end < prior)
                earliestDeadline[id] = end;
        }

        var targets = new Dictionary<(int Lane, int Position), int>();
        foreach (var (id, end) in earliestDeadline)
        {
            var entry = entries[id];
            int laneAt = 8 + entry.Lane * 5;
            int length = (int)meta[laneAt + 1], excluded = length - (int)meta[laneAt + 3];
            // Distinct targets from other lanes with deadlines no later than
            // this visit each reserve a different ordinary slot outside this
            // lane. A third-slot fallback still consumes a draw separately.
            int otherSlots = earliestDeadline.Count(target => target.Value <= end && entries[target.Key].Lane != entry.Lane);
            int ordinarySlots = 2 * end - otherSlots;
            if (ordinarySlots <= 0) continue;
            int rawDraws = ordinarySlots + Math.Max(0, end - 1 - (int)meta[2]) + excluded;
            if (rawDraws >= length || rawDraws > maxRawDraws) continue;
            targets.Add(entry, rawDraws);
        }
        if (targets.Count is 0 or > maxTargets) return [];

        var words = new List<uint>();
        var groups = targets.OrderBy(item => item.Value).GroupBy(item => item.Key.Lane).ToArray();
        words.Add((uint)groups.Length);
        shortTailShader = true;
        double pass = 1;
        // Distinct tracked entries occupy distinct ranks in a uniform permutation.
        // Earlier deadlines reserve ranks inside every later deadline in that lane.
        // Separate child shuffles use the usual independent-stream approximation.
        foreach (var group in groups)
        {
            words.Add(meta[10 + 5 * group.Key]);
            words.Add(meta[9 + 5 * group.Key]);
            var ordered = group.ToArray();
            words.Add((uint)ordered.Length);
            // When the deadline is shared, only membership matters. The full
            // shelf replay still decides which shop contains each identity.
            uint mask = 0;
            if (meta[9 + 5 * group.Key] <= 32 && ordered[0].Value == ordered[^1].Value)
                foreach (var item in ordered) mask |= 1u << item.Key.Position;
            shortTailShader &= ordered.Length == 1 || mask != 0;
            words.Add(mask);
            for (int i = 0; i < ordered.Length; i++)
            {
                var item = ordered[i];
                pass *= Math.Max(0, item.Value - i) / (meta[9 + 5 * group.Key] - (double)i);
                words.Add((uint)item.Key.Position);
                words.Add((uint)item.Value);
            }
        }
        gatePass = pass;
        return words.ToArray();
    }

    private static string NamedStream(string name)
    {
        ulong seed = Beta111Profile.Instance.DeriveNamedStreamSeed(0, name);
        return $"make_u64(0x{(uint)seed:x8}u,0x{(uint)(seed >> 32):x8}u)";
    }

    internal string ShaderSource()
    {
        string source = PublicOrdinalGpuExecutor.ShaderBody("NormalMerchantShelf.glsl", countByWorkgroup: true)
            .Replace("__LANE_CAPACITY__", _maximumLane.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__SHOPS_HASH__", NamedStream("shops"), StringComparison.Ordinal)
            .Replace("__UPFRONT_HASH__", NamedStream("up_front"), StringComparison.Ordinal);
        if (UsesRawTailGate)
        {
            string defines = UsesShortTailShader ? "#define SHELF_RAW_TAIL_GATE 1\n#define SHELF_SHORT_TAILS 1\n" : "#define SHELF_RAW_TAIL_GATE 1\n";
            source = source.Replace("const uint ROWS_OFFSET", defines + "const uint ROWS_OFFSET", StringComparison.Ordinal);
        }
        return GpuIntegerNumerics.BindRootDraws(source, GpuNumericalVariant.IntegerRne, "MerchantShelf", unitFloat: true);
    }
}
