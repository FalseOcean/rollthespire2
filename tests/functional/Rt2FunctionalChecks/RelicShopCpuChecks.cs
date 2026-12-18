using System.Text.Json;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.FamilyExecution;

internal static class RelicShopCpuChecks
{
    internal static int Run()
    {
        string? prepare = Environment.GetEnvironmentVariable("RT2_CPU_R02_PREPARE_DIR");
        if (!string.IsNullOrWhiteSpace(prepare)) return PrepareMixedFixtures(prepare);
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>("tools/ProductionSearchHost/Corpus/v1/context.json");
        var w = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>("tools/ProductionSearchHost/Corpus/family-pricing-matrix-v1/R-shop.json");
        PreparedSearch Compile(SearchQuery q) => SearchPreparationCompiler.Compile(SearchCompiler.Compile(q, context.Context), w.Options).Plan
            ?? throw new InvalidDataException("shop query compile");
        var basis = Compile(w.Query);
        RelicFamilyPlanCompiler.TryCompilePool(basis.Model, out _, out var dense, out var lanes, out _);
        var keys = dense.Where(p => lanes[3].ContainsKey(p.Value)).Take(3).Select(p => p.Key).ToArray();
        var queries = new List<SearchQuery> { w.Query };
        foreach (int depth in new[] { 1, 2, 3, 5 })
        {
            ModelKey?[] slots = new ModelKey?[depth]; slots[^1] = keys[0];
            queries.Add(w.Query with { RelicShopSequenceConditions = [new(depth, CombatRewardSequenceOrderMode.Ordered, slots)] });
            if (depth >= 2)
            {
                slots = new ModelKey?[depth]; slots[0] = keys[0]; slots[1] = keys[1];
                queries.Add(w.Query with { RelicShopSequenceConditions = [new(depth, CombatRewardSequenceOrderMode.Unordered, slots)] });
            }
            foreach (var mode in new[] { SearchSequenceRangeMode.FirstN, SearchSequenceRangeMode.ExactSlot })
            foreach (var filter in new[] { new ModelKeySetFilter(keys, [], []), new ModelKeySetFilter([], [], [keys[1]]) })
                queries.Add(w.Query with { RelicShopSequenceConditions = [], RelicSequenceConstraints = [new(RelicSequenceKind.Shop, mode, depth, filter)] });
        }
        var ordinary = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>("tools/ProductionSearchHost/Corpus/v1/cases/R-common.json");
        queries.Add(w.Query with { RelicSequenceConstraints = ordinary.Query.RelicSequenceConstraints });
        queries.Add(w.Query with { RelicShopSequenceConditions = [], RelicSequenceConstraints =
            [new(RelicSequenceKind.Shop, SearchSequenceRangeMode.FirstN, 3, new ModelKeySetFilter([], keys.Take(2).ToArray(), []))] });
        var rare = w.Query with { RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Ordered, keys.Select(k => (ModelKey?)k).ToArray())] };
        queries.Add(rare);
        ProductionSearchReplay.Write(".build-evidence/cpu-n-shop/shop-three.json", w with { Query = rare,
            Options = w.Options with { ScanCount = 1048576, TargetMatchCount = int.MaxValue, WorkerCount = 4 } });
        int checks = 0;
        {
            var pool = RolltheSpire2.Core.Merchant.Beta111MerchantColorlessAuthority.From(basis.Model.Authority).UncommonPool;
            var joint = Compile(rare with { MerchantColorlessConditions = [new(3, MerchantColorlessSlot.Uncommon, pool[0])] });
            var preferences = FilterExecutionPreferences.From(joint.RunOptions);
            if (!RelicFamily.TryCreate(joint.Model, preferences, out var relic) ||
                relic is not { UsesGpu: true, MirrorsCpuTail: true } ||
                !MerchantShopColorlessFamily.TryPrepare(joint.Model, preferences, out var shelf) ||
                shelf?.Body is not { UsesGpu: true, SmallTailCpuMatcher: { } matcher })
                throw new InvalidDataException("Ordered shop and colorless shelf must expose the bounded private handoff");
            FilterBodyDescription[] pair = [relic, shelf.Body];
            if (SmallCandidateExactPolicy.EstimateCpuTail(pair, pair, 1, 8) ||
                !SmallCandidateExactPolicy.EstimateCpuTail(pair, pair, 1, 9) ||
                !SmallCandidateExactPolicy.EstimateCpuTail(pair, pair, 1, 1024) ||
                SmallCandidateExactPolicy.EstimateCpuTail(pair, pair, 1, 1025))
                throw new InvalidDataException("The quote must follow the actual private shelf limits");
            int hits = 0;
            for (ulong root = 0; root < 256; root++)
            {
                bool match = matcher(root);
                if (match != shelf.Inputs.Reference(root)) throw new InvalidDataException("Shop colorless replay mismatch");
                if (match) hits++;
                checks++;
            }
            if (hits is 0 or 256) throw new InvalidDataException("Colorless shelf fixture must contain matches and misses");
        }
        foreach (var q in queries)
        {
            var request = Compile(q);
            if (!RelicFamilyPlanCompiler.TryCompile(request.Model, out var plan, out string issue)) throw new InvalidDataException(issue);
            var fast = RelicShopCpuPlan.TryCompile(plan!) ?? throw new InvalidDataException("shop not admitted");
            var referencePlan = new RelicReferencePlan(RelicReferencePlan.ProjectEvaluation(request.Model),
                request.Model.Authority.WorldAuthority, RuntimeProfileRegistry.Select(request.Model.Detection));
            Func<ulong, bool> reference = referencePlan.Reference;
            var random = new Random(77);
            int kept = 0;
            for (int i = 0; i < 9217; i++)
            {
                ulong root = i < 8193 ? Beta111Profile.Instance.ComputeRootSeed(VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, (ulong)i))
                    : (ulong)random.NextInt64() ^ ((ulong)random.NextInt64() << 32);
                bool actual = fast.Matches(root);
                if (actual != reference(root)) throw new InvalidDataException($"shop population mismatch:{queries.IndexOf(q)}/{i}");
                checks++; if (actual) kept++;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (ulong root = 0; root < 32768; root++) if (fast.Matches(root)) kept++;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (bytes != 0) throw new InvalidDataException("shop numerical allocation");
            Console.WriteLine($"SHOP_CPU_CASE PASS index={queries.IndexOf(q)};kept={kept};allocatedBytes={bytes}");
        }
        // Confront filtered eligibility independently of the captured all-eligible
        // shop pool: shuffle the entire bag, filter, reverse, then inspect its head.
        RelicFamilyPlanCompiler.TryCompile(basis.Model, out var original, out _);
        int bucket = Enumerable.Range(0, original!.Pool.BucketCount).Single(i => original.Pool.BucketScopes[i] == 1 && original.Pool.BucketKinds[i] == 4);
        int offset = original.Pool.BucketOffsets[bucket], length = original.Pool.BucketLengths[bucket];
        ushort target = original.ShopPredicates[0].TargetIds[0];
        checks += CheckSingleShopPosition(original, bucket);
        foreach (bool singleton in new[] { false, true })
        {
            byte[] flags = (byte[])original.Pool.EntryFlags.Clone();
            for (int i = 0; i < length; i++) flags[offset + i] = original.Pool.DenseRelicIds[offset + i] == target || (!singleton && i % 3 == 0) ? (byte)1 : (byte)0;
            var plan = original with { Pool = original.Pool with { EntryFlags = flags } };
            var fast = RelicShopCpuPlan.TryCompile(plan)!;
            for (ulong root = 0; root < 8193; root++)
            {
                var rng = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
                for (int b = 0; b < bucket; b++) rng.ConsumeUnstableShuffle(plan.Pool.BucketLengths[b]);
                int[] entries = Enumerable.Range(offset, length).ToArray(); rng.UnstableShuffle(entries.AsSpan());
                ushort first = plan.Pool.DenseRelicIds[entries.AsEnumerable().Reverse().First(i => flags[i] != 0)];
                if (fast.Matches(root) != (first == target)) throw new InvalidDataException("filtered full-shuffle parity");
                checks++;
            }
        }
        var basisReferencePlan = new RelicReferencePlan(RelicReferencePlan.ProjectEvaluation(basis.Model),
            basis.Model.Authority.WorldAuthority, RuntimeProfileRegistry.Select(basis.Model.Detection));
        Func<ulong, bool> basisReference = basisReferencePlan.Reference;
        checks += RelicCpuChecks.CheckEnvelope(basis, RelicShopCpuPlan.TryCompile(original)!.Matches, basisReference);
        var colorless = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>("tools/ProductionSearchHost/Corpus/cpu-main-v1/S-three-slots.json");
        var mixed = Compile(w.Query with {
            RelicShopSequenceConditions = [new(1, CombatRewardSequenceOrderMode.Ordered, [keys[0]])],
            MerchantColorlessConditions = [colorless.Query.MerchantColorlessConditions[0]]
        });
        checks += CheckSmallTail(mixed).GetAwaiter().GetResult();
        // No-replacement unordered multiplicity: two copies of one identity cannot occur.
        var duplicateDepth = (byte[])original.PositiveDepthByLane.Clone(); duplicateDepth[3] = 2;
        var duplicates = RelicShopCpuPlan.TryCompile(original with { ShopPredicates = [new(2, 1, [target, target])], PositiveDepthByLane = duplicateDepth })!;
        for (ulong root = 0; root < 8193; root++) { if (duplicates.Matches(root)) throw new InvalidDataException("shop duplicate multiplicity"); checks++; }
        checks += CheckModernFirstRaw();
        Console.WriteLine($"SHOP_CPU_CHECKS PASS cases={queries.Count};checks={checks};filteredSynthetic=true");
        return 0;
    }

    private static int CheckSingleShopPosition(RelicFamilyPlan basis, int bucket)
    {
        int offset = basis.Pool.BucketOffsets[bucket], length = basis.Pool.BucketLengths[bucket];
        // Start at the tail: when a different entry is selected the target moves.
        ushort id = basis.Pool.DenseRelicIds[offset + length - 1];
        var flags = (byte[])basis.Pool.EntryFlags.Clone();
        flags.AsSpan(offset, length).Fill(1);
        var plan = basis with { Pool = basis.Pool with { RngSemantics = RngSemanticProfileId.Modern113, EntryFlags = flags },
            ShopPredicates = [new(3, 1, [id, ushort.MaxValue, ushort.MaxValue]), new(2, 0, [ushort.MaxValue, id])] };
        var fast = RelicShopCpuPlan.TryCompile(plan);
        if (fast?.TargetPosition?.AllowedSlots != 2) throw new InvalidDataException("ShopPosition.WindowIntersection");
        int hits = 0;
        for (ulong root = 0; root < 2048; root++)
        {
            var parent = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
            for (int i = 0; i < bucket; ++i) parent.ConsumeShuffleSeed();
            var child = parent.ForkShuffle();
            var entries = plan.Pool.DenseRelicIds.AsSpan(offset, length).ToArray();
            child.UnstableShuffle(entries.AsSpan());
            bool expected = entries[^2] == id;
            if (expected) hits++;
            if (fast.Matches(root) != expected) throw new InvalidDataException("ShopPosition.FullShuffle");
        }
        flags[offset] = 0;
        if (hits == 0 || RelicShopPosition.Prepare(plan) is not null)
            throw new InvalidDataException("ShopPosition.RequiresEligibleRawPositions");
        return 2048 + CheckShopAndOrdinaryBucketOrder();
    }

    private static int CheckShopAndOrdinaryBucketOrder()
    {
        foreach (bool shopFirst in new[] { true, false })
        {
            int ordinaryBucket = shopFirst ? 1 : 0;
            ushort[] ordinary = [10, 11, 12], shop = [20, 21, 22];
            var pool = new RelicFamilyPool(shopFirst ? [..shop, ..ordinary] : [..ordinary, ..shop],
                [1, 1, 1, 1, 1, 1], [0, 3], [3, 3], [1, 1], shopFirst ? [4, 1] : [1, 4],
                shopFirst ? [2, 1] : [1, 2], 3) { RngSemantics = RngSemanticProfileId.Modern113 };
            var plan = new RelicFamilyPlan(pool, [new(0, 0, 1, 0, 1, 0, 0, 0, 0)], [0],
                [new(2, 0, [ushort.MaxValue, 21])], [1, 0, 0, 2], new byte[4], [2], new int[4], [1, 0, 0, 0], 1, false);
            var fast = RelicShopCpuPlan.TryCompile(plan)!;
            if (fast.TargetPosition?.Prefix is not { Mask: 4 } prefix || prefix.Bucket != ordinaryBucket)
                throw new InvalidDataException("ShopAndOrdinaryPrefix.SourceBucket");
            for (ulong root = 0; root < 512; root++)
            {
                var parent = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
                var first = parent.ForkShuffle();
                var second = parent.ForkShuffle();
                ushort[] front = ordinary.ToArray(), back = shop.ToArray();
                if (shopFirst) { first.UnstableShuffle(back.AsSpan()); second.UnstableShuffle(front.AsSpan()); }
                else { first.UnstableShuffle(front.AsSpan()); second.UnstableShuffle(back.AsSpan()); }
                if (fast.Matches(root) != (front[0] == 12 && back[^2] == 21))
                    throw new InvalidDataException("ShopAndOrdinaryPrefix.FullShuffle");
            }
        }
        return 1024;
    }

    private static async Task<int> CheckSmallTail(PreparedSearch request)
    {
        const int count = 1024;
        var families = FamilyExecutionCoordinator.Plan(request, gpuAvailable: false).OrderedFamilies;
        if (families.Count != 2) throw new InvalidDataException("Expected both shop CPU filters");
        var profile = RuntimeProfileRegistry.Select(request.Model.Detection);
        var input = FamilyCandidateSet.Dense(new SearchBatch(0, count));
        await using var services = new FilterRuntimeServices(false);
        foreach (var body in families)
        {
            var matches = body.SmallTailCpuMatcher ?? throw new InvalidDataException("Missing shop CPU tail: " + body.FamilyId);
            var stage = body.CreateExecution!(body, services);
            try
            {
                var selected = (await stage.FilterAsync(services, input, default)).EnumerateLogicalOrdinals().ToHashSet();
                if (selected.Count is 0 or count) throw new InvalidDataException("Expected both shop dispositions");
                for (ulong i = 0; i < count; i++)
                    if (matches(profile.ComputeRootSeed(VisibleSeedCandidateCodec.FormatOrdinal(profile, i))) != selected.Contains(i))
                        throw new InvalidDataException("Shop CPU tail differs from its full stage: " + body.FamilyId);
            }
            finally { await stage.DisposeAsync(services); }
        }
        return count * families.Count;
    }

    private static int CheckModernFirstRaw()
    {
        // The first raw entry is not for sale and shares the required identity
        // with a sellable one. The second saleable observation still matters.
        var pool = new RelicFamilyPool([2, 2, 3, 4], [0, 1, 1, 1], [0], [4], [1], [4], [2], 4)
            { RngSemantics = RngSemanticProfileId.Modern113 };
        var plan = new RelicFamilyPlan(pool, [], [], [new(2, 0, [2, 3])], [0, 0, 0, 2], new byte[4],
            [], new int[4], new byte[4], 0, false);
        var matcher = RelicShopCpuPlan.TryCompile(plan)!;
        if (matcher.FirstRawRejectProbability != .5) throw new InvalidDataException("modern Shop gate eligibility");
        bool positiveAfterUnsellable = false, positiveAfterImmediate = false, laterRejection = false;
        for (ulong root = 0; root < 512; root++)
        {
            var parent = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
            var rng = parent.ForkShuffle();
            int[] order = [0, 1, 2, 3];
            rng.UnstableShuffle<int>(order);
            var seen = order.AsEnumerable().Reverse().Where(i => (pool.EntryFlags[i] & 1) != 0).Select(i => pool.DenseRelicIds[i]).ToArray();
            bool match = seen[0] == 2 && seen[1] == 3;
            if (match != matcher.Matches(root)) throw new InvalidDataException("modern first raw vs full Shop shuffle");
            positiveAfterUnsellable |= match && order[^1] == 0;
            positiveAfterImmediate |= match && order[^1] == 1;
            laterRejection |= seen[0] == 2 && !match;
        }
        if (!positiveAfterUnsellable || !positiveAfterImmediate || !laterRejection)
            throw new InvalidDataException("modern Shop parity samples missed a branch");
        var singleton = pool with { DenseRelicIds = [2], EntryFlags = [1], BucketLengths = [1], MaxBucketLength = 1 };
        if (!RelicShopCpuPlan.TryCompile(plan with { Pool = singleton, PositiveDepthByLane = [0, 0, 0, 1],
                ShopPredicates = [new(1, 0, [2])] })!.Matches(11))
            throw new InvalidDataException("singleton first Shop observation");
        return 515;
    }

    private static int PrepareMixedFixtures(string directory)
    {
        const string seed = "000000000000";
        string output = Path.GetFullPath(directory);
        Directory.CreateDirectory(output);
        var rows = new List<Dictionary<string, object?>>();
        var failures = new List<Exception>();
        int checks = 0;
        var profile = Beta111Profile.Instance;
        foreach (var specimen in new[] {
            (Name: "SP", Slot: 0, Players: 1, Path: "tools/ProductionSearchHost/Corpus/v1/context.json"),
            (Name: "2p-slot1", Slot: 1, Players: 2, Path: ".build-evidence/cpu-audit-followthrough-20261015/party-corpus-v3/2p/context.json"),
            (Name: "4p-slot3", Slot: 3, Players: 4, Path: ".build-evidence/cpu-audit-followthrough-20261015/party-corpus-v3/4p/context.json") })
        foreach (bool high in new[] { true, false })
        {
            string id = "R02-" + specimen.Name + (high ? "-high" : "-low");
            var row = new Dictionary<string, object?> {
                ["Id"] = id, ["Mode"] = specimen.Players == 1 ? "SP" : "MP",
                ["Context"] = Path.Combine(output, id + "-context.json"),
                ["Workload"] = Path.Combine(output, id + ".json"), ["SourceContext"] = specimen.Path,
                ["ActiveSlot"] = specimen.Slot, ["Players"] = specimen.Players,
                ["RequestedWorkers"] = 16, ["ExpectedFamilies"] = new[] { "R.Relic" },
                ["PositiveSeeds"] = new[] { seed }, ["NeedsNativePositiveAuthoring"] = false,
                ["IndependentBenchmark"] = true, ["PositiveExactValidated"] = false, ["positiveReady"] = false,
                ["PositiveRequirement"] = "Whole-table Production Exact Match and actual CPU-only plan survival; CPU parity alone is not Exact validation",
                ["Role"] = high ? "Mixed ordinary high survival plus ordered Shop3" : "Mixed ordinary low survival plus ordered Shop3"
            };
            rows.Add(row);
            try
            {
                var captured = ProductionSearchReplay.Read<ProductionSearchReplayContext>(specimen.Path);
                var context = captured.Context;
                if ((context.Party?.Players.Count ?? 1) != specimen.Players)
                    throw new InvalidDataException("R02 captured party count mismatch");
                var owner = context.Party is null ? context.Authority : context.Party.Players[specimen.Slot];
                var generation = owner.WorldAuthority?.Beta109Generation ?? throw new InvalidDataException("R02 owner world authority missing");
                if (owner.PlayerSlotIndex != specimen.Slot || owner.PlayersCount != specimen.Players ||
                    specimen.Players > 1 && (!generation.HasExactPartyRelicBags || generation.PersonalPlayerSlot != specimen.Slot))
                    throw new InvalidDataException("R02 requires the captured active owner and its real party buckets");
                ProductionSearchReplay.Write((string)row["Context"]!, captured);
                var projected = RelicSequencePredictor.Predict(profile, seed, owner.WorldAuthority, previewCount: 3);
                if (projected.Status != SeedDomainEvaluationStatus.Evaluated)
                    throw new InvalidDataException("R02 real pool projection unavailable: " + projected.IssueCode);
                var common = projected.Lanes.Single(l => l.Kind == RelicSequenceKind.Common);
                var shop = projected.Lanes.Single(l => l.Kind == RelicSequenceKind.Shop);
                if (common.Precision != PredictionPrecision.Exact || shop.Precision != PredictionPrecision.Exact ||
                    common.Entries.Count != 3 || shop.Entries.Count != 3 || common.Entries[1].RelicKey == common.Entries[0].RelicKey)
                    throw new InvalidDataException("R02 real Common/Shop projection lacks exact distinct entries");
                var personal = SearchQuery.Empty with {
                    RelicSequenceConstraints = [new(RelicSequenceKind.Common, SearchSequenceRangeMode.FirstN, high ? 1 : 3,
                        high ? new ModelKeySetFilter([], [], [common.Entries[1].RelicKey]) :
                            new ModelKeySetFilter([], common.Entries.Select(e => e.RelicKey).ToArray(), []))],
                    RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Ordered,
                        shop.Entries.Select(e => (ModelKey?)e.RelicKey).ToArray())]
                };
                var query = context.Party is null ? personal : SearchQuery.Empty with {
                    Players = Enumerable.Range(0, specimen.Players).Select(slot => new PlayerOfferQuery(slot,
                        ModelKeySetFilter.Empty) { Conditions = slot == specimen.Slot ? personal : SearchQuery.Empty }).ToArray()
                };
                var workload = new ProductionSearchReplayWorkload(ProductionSearchReplay.SchemaVersion, query,
                    new(seed, 1L << 34, int.MaxValue, 16));
                ProductionSearchReplay.Write((string)row["Workload"]!, workload);
                var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), workload.Options);
                var parent = compiled.Plan ?? throw new InvalidDataException("R02 compile: " + compiled.Issue);
                var request = context.Party is null ? parent.Model : SearchPreparationCompiler.ForPlayer(parent.Model,
                    parent.Model.CompiledSearch.PlayerSearches[specimen.Slot]);
                if (!RelicFamilyPlanCompiler.TryCompile(request, out var candidate, out string issue) || candidate is null)
                    throw new InvalidDataException("R02 personal R plan: " + issue);
                var plan = candidate;
                var expectedPrefix = generation.SharedRelicBuckets.Concat(specimen.Players > 1
                    ? generation.PartyRelicBuckets.Take(specimen.Slot).SelectMany(b => b) : []).ToArray();
                var expectedBuckets = expectedPrefix.Concat(generation.PlayerRelicBuckets).ToArray();
                if (plan.Pool.BucketCount != expectedBuckets.Length ||
                    !plan.Pool.BucketLengths.SequenceEqual(expectedBuckets.Select(b => b.OrderedEntries.Count)) ||
                    !plan.Pool.BucketScopes.SequenceEqual(Enumerable.Range(0, expectedBuckets.Length)
                        .Select(b => b < expectedPrefix.Length ? (byte)0 : (byte)1)))
                    throw new InvalidDataException("R02 compiled pool lost real shared/preceding-player bucket geometry");
                int shopBucket = Enumerable.Range(0, plan.Pool.BucketCount)
                    .Single(b => plan.Pool.BucketScopes[b] == 1 && plan.Pool.BucketKinds[b] == 4);
                int last = Enumerable.Range(0, plan.Pool.BucketCount).Where(b => plan.Pool.BucketScopes[b] == 1 &&
                    plan.Pool.BucketKinds[b] is >= 1 and <= 3 && plan.TrackedCountsByLane[plan.Pool.BucketKinds[b] - 1] > 0).Max();
                var ordinary = RelicCpuPlan.TryCompile(plan with {
                    Predicates = plan.Predicates.Where(p => p.Lane != 3).ToArray(), ShopPredicates = [], LastRequiredBucket = last
                }) ?? throw new InvalidDataException("R02 ordinary plan missing");
                var fast = RelicShopCpuPlan.TryCompile(plan) ?? throw new InvalidDataException("R02 mixed plan not admitted");
                if (!RelicFamily.TryCreate(request, FilterExecutionPreferences.From(parent.RunOptions), out _))
                    throw new InvalidDataException("R02 reference Family missing");
                var referencePlan = new RelicReferencePlan(RelicReferencePlan.ProjectEvaluation(request),
                    request.Authority.WorldAuthority, RuntimeProfileRegistry.Select(request.Detection));
                Func<ulong, bool> reference = referencePlan.Reference;
                var roots = Enumerable.Range(0, 1025).Select(i => profile.ComputeRootSeed(
                    VisibleSeedCandidateCodec.FormatOrdinal(profile, (ulong)i))).ToList();
                var random = new Random(2077);
                for (int i = 0; i < 32; i++) roots.Add((ulong)random.NextInt64() ^ ((ulong)random.NextInt64() << 32));
                int passed = 0, rejected = 0, kept = 0;
                foreach (ulong root in roots)
                {
                    bool actual = fast.Matches(root);
                    if (actual != reference(root)) throw new InvalidDataException("R02 full mixed population mismatch: " + id + "/" + root);
                    checks++; if (actual) kept++;
                    if (!ordinary.Matches(root, out var continuation)) { rejected++; continue; }
                    passed++;
                    var oracle = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
                    for (int b = 0; b <= last; b++) oracle.ConsumeUnstableShuffle(plan.Pool.BucketLengths[b]);
                    if (ordinary.NextBucket != last + 1 || continuation.CaptureCheckpoint() != oracle.CaptureCheckpoint() ||
                        continuation.NextDouble() != oracle.NextDouble())
                        throw new InvalidDataException("R02 successful ordinary continuation checkpoint mismatch: " + id);
                    checks++;
                }
                if (passed == 0 || !fast.Matches(profile.ComputeRootSeed(seed)) || !reference(profile.ComputeRootSeed(seed)))
                    throw new InvalidDataException("R02 projected seed is not a positive mixed CPU witness: " + id);
                row["PreparationStatus"] = "prepared-cpu-parity-pending-exact";
                row["PopulationRoots"] = roots.Count; row["CpuKept"] = kept;
                row["OrdinaryPassed"] = passed; row["OrdinaryRejected"] = rejected;
                row["PrefixBucketCount"] = expectedPrefix.Length; row["NextBucket"] = ordinary.NextBucket;
                row["ShopBucket"] = shopBucket; row["ReusesContinuation"] = ordinary.NextBucket <= shopBucket;
                row["CpuPopulationReferenceParity"] = true; row["SuccessfulCheckpointParity"] = true;
                row["CompileEvidence"] = "Prepared with complete captured context and real personal R pool; whole-table Exact remains pending";
            }
            catch (Exception ex)
            {
                row["PreparationStatus"] = "failed"; row["Exception"] = ex.ToString();
                failures.Add(new InvalidDataException("R02 fixture preparation failed: " + id, ex));
            }
            File.WriteAllText(Path.Combine(output, "validation-manifest.json"), JsonSerializer.Serialize(new {
                SchemaVersion = 1, SourceHead = (string?)null, Producer = "R02 invocation-local prefix experiment; RT2_CPU_R02_PREPARE_DIR opt-in",
                Cases = rows
            }, ProductionSearchReplay.JsonOptions));
            Console.WriteLine($"R02_FIXTURE id={id};status={row["PreparationStatus"]};positiveExact=false");
        }
        if (failures.Count > 0) throw new AggregateException("R02 fixture preparation remains incomplete", failures);
        Console.WriteLine($"R02_FIXTURES PASS cases={rows.Count};checks={checks};wholeTableExactPending=true;performanceMeasured=false");
        return 0;
    }
}
