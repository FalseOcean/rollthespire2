using System.Text.Json;
using MegaCrit.Sts2.Core.Extensions;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.Persistence;

internal static class MerchantRelicSearchChecks
{
    internal static int Run()
    {
        const string version = "0.113.1";
        const string seed = "6Q8LL102Y4CF";
        var profile = Beta111Profile.Instance;
        var world = RelicSequenceFixtureFactory.CreateModern();
        var source = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Defect, 10, 0, 1, version);
        var authority = source.WithEffectAuthority(source.EffectAuthority! with { MerchantInitialInventoryShapeExact = true })
            .WithWorldAuthority(world with { CapturedProfileId = profile.ProfileId, Beta109Generation = world.Beta109Generation! with
                { Profile = profile.ProfileId, RngSemantics = RngSemanticProfileId.Modern113 } });
        SearchContext Context(RuntimeContextAuthoritySnapshot input) => SearchContextFactory.From(input.ProfileId,
            input.Character.CharacterKey, input.Ascension, input,
            new(version, version, "beta", "fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
        var context = Context(authority);
        // On this natural A1 map the same complete path pays all eight rooms.
        // Removing the independent shop inventory observation keeps the seed unresolved.
        const string mapSeed = "000000000020";
        var mapQuery = SearchQuery.Empty with { StandardMapRoutes = [new(1, [new(
            Enumerable.Repeat(StandardMapRoomType.RestSite, 4).Concat(Enumerable.Repeat(StandardMapRoomType.Elite, 4)).ToArray())])],
            MerchantRelicConditions = [new(1, 1, new("RELIC", "ANCHOR"))] };
        var mapContext = Context(Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Defect, 1, 0, 1, version).WithWorldAuthority(null));
        var mapPlan = SearchPreparationCompiler.Compile(SearchCompiler.Compile(mapQuery, mapContext), new(mapSeed, 1, 1, 1)).Plan!;
        var mapResult = ProductionExactSearchEvaluator.Evaluate(mapPlan.Model, TrustedRootHashInput.FromCanonicalSeed(profile, mapSeed));
        if (mapResult.Evaluation.Disposition != SearchDisposition.Unknown ||
            !mapResult.Evaluation.Evidence.Any(e => e.Code == StandardMapExactEvaluator.RouteEvidenceCode && e.Act == 1))
            throw new Exception("Expected independent four-rest/four-elite route and unresolved shop: " + mapResult.FailureCode);
        var root = TrustedRootHashInput.FromCanonicalSeed(profile, seed);
        var bags = RelicSequencePredictor.PredictFromRootHash(profile, root.RootHash, seed, authority.WorldAuthority);
        var offers = NormalMerchantRelicProjector.Project(root.RootHash, authority, bags, merchantCount: 2);
        if (offers.Merchants.Count < 2 || offers.Merchants[0].Left.RelicKey is not { } left ||
            offers.Merchants[0].Middle.RelicKey is not { } middle || offers.Merchants[1].Middle.RelicKey is not { } later)
            throw new InvalidDataException("Missing test offers: " + offers.IssueCode);
        var query = SearchQuery.Empty with { MerchantRelicConditions = [new(1, 1, left), new(1, 2, later)] };
        PreparedSearch Prepare(SearchQuery q, bool skip = false, SearchContext? ctx = null) =>
            SearchPreparationCompiler.Compile(SearchCompiler.Compile(q, ctx ?? context),
                new(seed, 1, 1, 1, SkipExactValidation: skip)).Plan ?? throw new InvalidDataException("Missing prepared plan");
        SearchQueryEvaluation Evaluate(SearchQuery q, SearchContext? ctx = null) =>
            ProductionExactSearchEvaluator.Evaluate(Prepare(q, ctx:ctx).Model, root).Evaluation;
        void Check(bool ok, string name) { if (!ok) throw new InvalidDataException("MerchantRelic: " + name); }
        var priced = NormalMerchantRelicProjector.ProjectForSeat(root.RootHash, authority, bags, 2, key => key == left ? null : 225);
        var nativeShops = new MegaCrit.Sts2.Core.Random.Rng(root.RootHash, "shops");
        foreach (var shop in priced.Merchants)
        {
            nativeShops.NextFloat(); nativeShops.NextFloat(); // left and middle rarities
            int? NativePrice(ModelKey? key)
            {
                int price = (int)Math.Round(225 * nativeShops.NextFloat(.85f, 1.15f));
                return key is null || key == left ? null : price;
            }
            var quotes = shop.Quotes!;
            Check(quotes.Left == NativePrice(shop.Left.RelicKey) && quotes.Middle == NativePrice(shop.Middle.RelicKey)
                && quotes.Right == NativePrice(quotes.RightRelic), "separate per-slot price rolls including unknown cost");
            for (int i = 5; i < 42; ++i) nativeShops.NextFloat();
        }
        Check113Bags(authority, root.RootHash);
        JointSelectivityResult Odds(SearchQuery q) => JointSelectivityEstimator.EstimateQuery(
            SearchSelectivityInput.From(SearchCompiler.Compile(q, context)));
        var firstOdds = Odds(SearchQuery.Empty with { MerchantRelicConditions = [new(1, 1, left)] });
        Check(firstOdds.Probability is > 0 and < 1, "first ordinary shelf has pool-based probability: " +
            string.Join(",", firstOdds.UnknownComponents));
        var windowOdds = Odds(SearchQuery.Empty with { MerchantRelicConditions = [new(1, 2, left)] });
        Check(windowOdds.Probability >= firstOdds.Probability, "enlarging an ordinary shop window preserves prior successes");
        var disjoint = Odds(SearchQuery.Empty with { MerchantRelicConditions = [new(1,1,left),new(3,3,left)] });
        Check(disjoint.ExactlyImpossible, "the same unique ordinary relic cannot reappear two shops later");
        CheckRawTailGate(authority);
        CheckRelicPoolCapture();
        Check113PotionStock();
        CheckColorlessPrefix(authority);
        var shelfGpu = SelectShelfGpu(Prepare(query));
        if (shelfGpu.MaximumRootWindowSize is not null || !shelfGpu.SupportsStandaloneLargeWindow)
            throw new InvalidDataException("GPU shelf should expose its dense root window");
        var dense = FamilyPhysicalQuote.Computation(shelfGpu, new(false, false, 1 << 20), null);
        var compact = FamilyPhysicalQuote.Computation(shelfGpu, new(true, false, 1 << 20), null);
        Check(dense?.NanosecondsPerInput is > 0 && compact?.NanosecondsPerInput > dense.NanosecondsPerInput &&
            shelfGpu.QuotePhysicalWork(new(true, true, 100, true)) is null, "public shelf computation and compact ordinal work");
        var positive = Evaluate(query);
        Check(positive.Disposition == SearchDisposition.Match &&
            positive.Evidence.Any(e => e.RelatedKey == left && e.Ordinal == 1 && e.OutcomeId == "Left") &&
            positive.Evidence.Any(e => e.RelatedKey == later && e.Ordinal == 2 && e.OutcomeId == "Middle"), "either slot and window evidence");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 1, middle)] }).Disposition == SearchDisposition.Match,
            "right boundary inclusive");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 1, later)] }).Disposition == SearchDisposition.NoMatch,
            "outside window rejected");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 1, middle), new(1, 1, left)] }).Disposition == SearchDisposition.Match,
            "shelf accepts both targets at one shop in either slot order");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 2, later), new(1, 2, left)] }).Disposition == SearchDisposition.Match,
            "shelf accepts targets from separate shops in either visit order");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 1, left), new(1, 1, later)] }).Disposition == SearchDisposition.NoMatch,
            "shelf requires all targets inside the shared window");
        var missing = Context(authority.WithWorldAuthority(null));
        Check(Evaluate(query, missing).Disposition == SearchDisposition.Unknown, "incomplete projection cannot confirm");
        Check(Evaluate(query with { FishingRodDrawResearch = true }).Disposition == SearchDisposition.Match, "combined exact");
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 1, later)], FishingRodDrawResearch = true }).Disposition ==
            SearchDisposition.NoMatch, "another matching domain cannot bypass missing target");
        var partial = authority.WithEffectAuthority(authority.EffectAuthority! with { MerchantInitialInventoryShapeExact = false });
        Check(Evaluate(query with { MerchantRelicConditions = [new(1, 2, left)] }, Context(partial)).Disposition == SearchDisposition.Match &&
            Evaluate(query with { MerchantRelicConditions = [new(1, 2, later)] }, Context(partial)).Disposition == SearchDisposition.Unknown &&
            Evaluate(query with { MerchantRelicConditions = [new(1, 2, later), new(1, 1, later)] }, Context(partial)).Disposition == SearchDisposition.NoMatch,
            "partial window retains witnesses and independent rejections");
        var five = NormalMerchantRelicProjector.Project(root.RootHash, authority, bags, merchantCount: 5);
        var fifth = five.Merchants.Single(shop => shop.MerchantOrdinal == 5);
        var fifthKey = fifth.Middle.RelicKey ?? throw new InvalidDataException("Missing fifth shelf witness");
        var legacy = query with { MerchantRelicConditions = [new(1, 1, middle), new(5, 5, fifthKey)] };
        var legacyHit = Evaluate(legacy);
        Check(legacyHit.Disposition == SearchDisposition.Match && legacyHit.Evidence.Any(e => e.RelatedKey == fifthKey && e.Ordinal == 5),
            "old independent windows retain the fifth visit and its Exact witness");
        var outside = new[] { left, middle, later }.First(key => key != fifth.Left.RelicKey && key != fifth.Middle.RelicKey);
        Check(Evaluate(query with { MerchantRelicConditions = [new(5, 5, outside)] }).Disposition == SearchDisposition.NoMatch,
            "a target in an earlier shop does not satisfy a legacy lower bound");
        var halfKnown = five with { Merchants = [
            five.Merchants[0] with { Middle = five.Merchants[0].Middle with { RelicKey = null } }, fifth
        ], IssueCode = "Fixture.UnknownOrdinarySlot" };
        SearchDisposition Partial(params MerchantRelicCondition[] rows) =>
            MerchantRelicQueryEvaluator.EvaluateProjection(rows, halfKnown, authority).Disposition;
        Check(Partial(new MerchantRelicCondition(1, 1, left)) == SearchDisposition.Match &&
            Partial(new MerchantRelicCondition(1, 1, later)) == SearchDisposition.Unknown &&
            Partial(new(1, 1, later), new(5, 5, outside)) == SearchDisposition.NoMatch &&
            Partial(new(5, 5, outside), new(1, 1, later)) == SearchDisposition.NoMatch,
            "one unknown slot preserves a witnessed match and independent rejections in either condition order");
        var options = SearchPresetStore.CreateJsonOptions();
        var restored = JsonSerializer.Deserialize<SearchQuery>(JsonSerializer.Serialize(query, options), options)!;
        Check(Prepare(restored).Model.CompiledSearch.SemanticFingerprint == Prepare(query).Model.CompiledSearch.SemanticFingerprint &&
            SearchContinuationIdentity.For(Prepare(query)) != SearchContinuationIdentity.For(Prepare(SearchQuery.Empty)), "preset and continuation identity");
        try
        {
            _ = Prepare(query with { MerchantRelicConditions = [new(4, 3, left)] });
            throw new InvalidDataException("Invalid window accepted");
        }
        catch (ArgumentException ex) when (ex.Message == "MerchantRelic:InvalidWindow") { }
        var partialRequest = Prepare(query, ctx: Context(partial));
        SelectShelfGpu(partialRequest);
        var customPartial = Prepare(query with { CustomRun = new("Standard", [new("VINTAGE")]) }, ctx: Context(partial));
        var partialCpu = FamilyExecutionCoordinator.Plan(customPartial, gpuAvailable: false).OrderedFamilies
            .Single(f => f.FamilyId == MerchantRelicCondition.Domain);
        Check(partialCpu.Preparation.Remainders.Contains("MerchantRelic:ProductionExactOnly") &&
            partialCpu.SmallTailCpuMatcher!(root.RootHash) &&
            ProductionExactSearchEvaluator.Evaluate(customPartial.Model, root).Evaluation.Disposition == SearchDisposition.Unknown,
            "custom shelf preserves an unknown second visit and its known first window");
        if (!NormalMerchantShelfPlan.TryCompile(partialRequest.Model, out var retained, out _) ||
            retained is null || !retained.MayRetainUnknown || !retained.Reference(root.RootHash))
            throw new InvalidDataException("GPU reference must retain the partial second-store candidate");
        var miss = Prepare(query with { MerchantRelicConditions = [new(1, 1, later), new(2, 2, left)] }, ctx: Context(partial));
        Check(NormalMerchantShelfPlan.TryCompile(miss.Model, out var rejecting, out _) && rejecting is not null &&
            !rejecting.Reference(root.RootHash), "known first-store mismatch still rejects with uncertain future inventory");
        foreach (var request in new[] { Prepare(query), Prepare(query with { MerchantRelicConditions = [new(5, 5, fifthKey)] }), partialRequest, miss })
        {
            var cpuPlan = FamilyExecutionCoordinator.Plan(request, gpuAvailable: false);
            var cpu = cpuPlan.OrderedFamilies.SingleOrDefault(f => f.FamilyId == MerchantRelicCondition.Domain);
            if (cpu is null)
            {
                Check(request == partialRequest && cpuPlan.FilterRemainders.Contains("MerchantRelic:ProductionExactOnly"),
                    "an unknown inventory transition keeps the complete obligation in Exact");
                continue;
            }
            Check(!cpu.UsesGpu && cpu.SmallTailCpuMatcher is not null, "CPU-only ordinary shelf uses the prepared numerical tail");
            bool full = !cpu.Preparation.Remainders.Any();
            int matches = 0;
            for (int index = 0; index < 192; index++)
            {
                ulong input = index == 0 ? root.RootHash : (ulong)index;
                var exact = MerchantRelicQueryEvaluator.Evaluate(request.Model.CompiledSearch.NormalizedQuery.MerchantRelicConditions,
                    request.Model.Authority, input);
                bool keep = exact.Disposition != SearchDisposition.NoMatch;
                bool actual = cpu.SmallTailCpuMatcher!(input);
                Check(full ? actual == keep : actual || !keep, "CPU shelf retains Exact candidates and independent known windows");
                if (keep) matches++;
            }
            if (full) Check(matches > 0, "CPU shelf parity includes positive rows");
        }
        if (Environment.GetEnvironmentVariable("RT2_SHELF_GPU_PARITY") == "1")
            foreach (var request in new[] { Prepare(query), partialRequest, miss })
                CheckGpuOrdinalsAsync(request).GetAwaiter().GetResult();
        foreach (bool skip in new[] { false, true })
        {
            var plan = Prepare(query, skip);
            var physical = FamilyExecutionCoordinator.Plan(plan, gpuAvailable: false);
            Check(physical.OrderedFamilies.Any(f => f.FamilyId == MerchantRelicCondition.Domain && !f.UsesGpu),
                "the complete CPU shelf prefilter is selected before final candidate validation");
            Scan().GetAwaiter().GetResult();
            async Task Scan()
            {
                await using var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable:false);
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                Check(session.TryReadCandidate(out var hit) && hit!.Seed == seed && !hit.IsUnfiltered && hit.IsUnverified == skip &&
                    hit.ValidationDisposition == (skip ? SearchDisposition.NotEvaluatedByPolicy : SearchDisposition.Match), "production candidate validation");
            }
        }
        Console.WriteLine($"MERCHANT_RELIC_SEARCH=PASS;seed={seed};left={left};middle={middle};laterMiddle={later};partialWindowsAndSkipVerified=true");
        return 0;
    }

    private static void CheckRawTailGate(RuntimeContextAuthoritySnapshot authority)
    {
        var generation = authority.WorldAuthority!.Beta109Generation!;
        var buckets = generation.PlayerRelicBuckets.Select((bucket, lane) =>
        {
            if (lane >= 2) return bucket;
            var extra = Enumerable.Range(0, 5).Select(i => new Beta109RelicBucketEntrySnapshot(
                new("RELIC", lane == 0 && i == 2 ? "JUZU_BRACELET" : $"TAIL_LANE{lane}_{i}"), lane != 0 || i != 0, true));
            var entries = bucket.OrderedEntries.Concat(extra).ToArray();
            return bucket with { OrderedRelics = entries.Select(entry => entry.RelicKey).ToArray(), OrderedEntries = entries };
        }).ToArray();
        var exact = authority.WithWorldAuthority(authority.WorldAuthority with
            { SourceAuthority = SourceAuthority.ModdedRuntimeBestEffort, Beta109Generation = generation with { PlayerRelicBuckets = buckets } });
        var query = SearchQuery.Empty with { MerchantRelicConditions =
            [new(1, 3, new("RELIC", "M_PLAYER_C0")), new(1, 3, new("RELIC", "M_PLAYER_C1")), new(1, 3, new("RELIC", "M_PLAYER_U0"))] };

        PreparedSearch Request(RuntimeContextAuthoritySnapshot input, SearchQuery criteria)
        {
            var context = SearchContextFactory.From(input.ProfileId, input.Character.CharacterKey, input.Ascension, input,
                new("0.113.1", "0.113.1", "beta", "fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
            return SearchPreparationCompiler.Compile(SearchCompiler.Compile(criteria, context),
                new("000000000000", 1, 1, 1)).Plan!;
        }

        NormalMerchantShelfPlan Prepare(RuntimeContextAuthoritySnapshot input)
        {
            var request = Request(input, query);
            if (!NormalMerchantShelfPlan.TryCompile(request.Model, out var plan, out string issue))
                throw new InvalidDataException("ShelfRawTailPrepare:" + issue);
            return plan!;
        }

        var body = Prepare(exact);
        var cpu = NormalMerchantShelfCpuPlan.Prepare(body.Buffers[0], body.Buffers[1])
            ?? throw new InvalidDataException("ShelfCpuCapturedExtendedBags");
        var custom = Request(exact, query with { CustomRun = new("Standard", [new("DEADLY_EVENTS")]) });
        var customCpu = FamilyExecutionCoordinator.Plan(custom, gpuAvailable: false).OrderedFamilies
            .Single(f => f.FamilyId == MerchantRelicCondition.Domain);
        if (customCpu.UsesGpu || customCpu.SmallTailCpuMatcher is null ||
            FamilyExecutionCoordinator.CreateRegisteredFamilies(custom, gpuAvailable: true)
                .Single(f => f.FamilyId == MerchantRelicCondition.Domain).UsesGpu)
            throw new InvalidDataException("ShelfCustomUsesCpu");
        var mod = Beta110FastSearchFixtureAuthority.CreateBeta111(new("CHARACTER", "SHELF_TEST"), 10, 0, 1, "0.113.1")
            .WithWorldAuthority(exact.WorldAuthority);
        var extraCards = query with { CustomRun = new("Standard", [new("CHARACTER_CARDS", "DEFECT")]) };
        var effects = exact.EffectAuthority!;
        var card = effects.CharacterRewardPool![0];
        var colors = Enumerable.Range(0, 12).Select(i => card with { CardKey = new("CARD", "SHELF_COLORLESS_" + i),
            Rarity = i < 6 ? EffectCardRarity.Uncommon : EffectCardRarity.Rare }).ToArray();
        var pools = effects with { MerchantColorlessOrderedPool = colors, MerchantColorlessOrderedPoolExact = true,
            MerchantColorlessPoolIdentityHooksExact = true, MerchantColorlessRarityIdentityHooksExact = true,
            OtherCharacterIdentityPoolsExact = false };
        bool Registered(PreparedSearch request) => FamilyExecutionCoordinator.Plan(request, gpuAvailable: false)
            .OrderedFamilies.Any(f => f.FamilyId == MerchantRelicCondition.Domain);
        var small = mod.WithEffectAuthority(pools with { MerchantColorlessOrderedPool = [colors[0], colors[6]] });
        if (!Registered(Request(mod.WithEffectAuthority(pools), extraCards)) || Registered(Request(small, extraCards)) ||
            !Registered(Request(small, extraCards with { MerchantRelicConditions = [new(1, 1, query.MerchantRelicConditions[0].TargetRelicKey)] })))
            throw new InvalidDataException("ShelfCustomExtraPoolContinuationDependsOnAvailableStock");
        var workshopExtra = extraCards with { CustomRun = new("Standard", [new("CHARACTER_CARDS", "SHELF_TEST")]) };
        if (Registered(Request(exact.WithEffectAuthority(small.EffectAuthority), workshopExtra)) ||
            !Registered(Request(exact.WithEffectAuthority(pools), workshopExtra)))
            throw new InvalidDataException("ShelfVanillaPlayerWorkshopExtraUsesActualPoolStock");
        var uncertainBuckets = buckets.ToArray();
        uncertainBuckets[0] = buckets[0] with { OrderedEntries = buckets[0].OrderedEntries
            .Select(entry => entry.IsAllowedInShops ? entry with { ShopEligibilityExact = false } : entry).ToArray() };
        var uncertain = Prepare(exact.WithWorldAuthority(exact.WorldAuthority! with
            { Beta109Generation = generation with { PlayerRelicBuckets = uncertainBuckets } }));
        if (NormalMerchantShelfCpuPlan.Prepare(uncertain.Buffers[0], uncertain.Buffers[1]) is not null)
            throw new InvalidDataException("ShelfCpuUncertainEligibilityMustKeepExact");
        if (!body.UsesRawTailGate || Prepare(exact.WithEffectAuthority(exact.EffectAuthority! with
                { MerchantInitialInventoryShapeExact = false, MerchantPotionStock = null })).UsesRawTailGate)
            throw new InvalidDataException("ShelfRawTailRequiresKnownStockAndShape");
        uint[] meta = body.Buffers[0];
        int cursor = 23 + (int)meta[1] * 3;
        int groupCount = (int)meta[cursor++];
        var groups = new List<(int Fork, int Length, (int Position, int Deadline)[] Targets)>();
        for (int group = 0; group < groupCount; group++)
        {
            int fork = (int)meta[cursor++], length = (int)meta[cursor++], count = (int)meta[cursor++];
            uint mask = meta[cursor++];
            var targets = new (int Position, int Deadline)[count];
            for (int i = 0; i < count; i++) targets[i] = ((int)meta[cursor++], (int)meta[cursor++]);
            uint expectedMask = length <= 32 && targets.All(t => t.Deadline == targets[0].Deadline)
                ? targets.Aggregate(0u, (bits, t) => bits | (1u << t.Position)) : 0;
            if (mask != expectedMask) throw new InvalidDataException("ShelfTailPositionMask");
            groups.Add((fork, length, targets));
        }
        if (groupCount != 2 || !groups.Any(g => g.Targets.Length == 2 && g.Targets.All(t => t.Deadline == 6)) ||
            !groups.Any(g => g.Targets is [{ Deadline: 4 }]))
            throw new InvalidDataException("ShelfRawTailCrossLaneAndExcludedEntryBound");

        var pairLane = groups.Single(g => g.Targets.Length == 2);
        var singleLane = groups.Single(g => g.Targets.Length == 1);
        double gatePass = 6d * 5 / (pairLane.Length * (pairLane.Length - 1)) * 4 / singleLane.Length;
        if (body.RawTailSurvival is not double estimated || Math.Abs(estimated - gatePass) > 1e-12)
            throw new InvalidDataException("ShelfRawTailPricesDistinctPositionsWithoutReplacement");

        bool CheckTail(ulong root)
        {
            bool keep = true;
            foreach (var group in groups)
            {
                var upfront = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(root, "up_front"));
                for (int i = 0; i < group.Fork; i++) upfront.NextUInt64();
                ulong seed = upfront.NextUInt64();
                var shuffled = Enumerable.Range(0, group.Length).ToArray();
                new Xoshiro256StarStar(seed).UnstableShuffle(shuffled);
                bool full = group.Targets.All(t => Array.IndexOf(shuffled, t.Position) >= group.Length - t.Deadline);

                var rng = new Xoshiro256StarStar(seed);
                var pending = group.Targets.ToArray();
                bool tracked = true;
                for (int draw = 1; draw <= pending.Max(t => t.Deadline); draw++)
                {
                    int last = group.Length - draw, chosen = rng.NextInt(last + 1);
                    for (int i = 0; i < pending.Length; i++)
                    {
                        var (position, deadline) = pending[i];
                        if (position < 0) continue;
                        if (position == chosen) pending[i].Position = -1;
                        else
                        {
                            if (draw == deadline) tracked = false;
                            if (position == last) pending[i].Position = chosen;
                        }
                    }
                }
                if (tracked != full) throw new InvalidDataException("ShelfRawTailTrackedPositionsDisagreeWithShuffle");
                keep &= tracked;
            }
            return keep;
        }

        int hits = 0, rejects = 0, customHits = 0, changed = 0;
        for (ulong root = 0; root < 1024; root++)
        {
            bool keep = CheckTail(root), reference = body.Reference(root);
            if (!keep && reference) throw new InvalidDataException("ShelfRawTailFalseReject:" + root);
            if (cpu.Matches(root) != reference) throw new InvalidDataException("ShelfCpuExtendedBagsDisagree:" + root);
            bool customKeep = MerchantRelicQueryEvaluator.Evaluate(query.MerchantRelicConditions,
                custom.Model.Authority, root).Disposition != SearchDisposition.NoMatch;
            if (customCpu.SmallTailCpuMatcher(root) != customKeep) throw new InvalidDataException("ShelfCustomRemovedAfterShuffle:" + root);
            if (customKeep) customHits++;
            if (customKeep != reference) changed++;
            if (reference) hits++;
            if (!keep) rejects++;
        }
        if (customHits == 0 || changed == 0) throw new InvalidDataException("ShelfCustomRemovalMustAffectSurvivors");
        Console.WriteLine($"SHELF_CUSTOM_CPU_PASS roots=1024;hits={customHits};changedByRemoval={changed}");
        if (hits == 0 || rejects == 0) throw new InvalidDataException("ShelfRawTailPositiveAndNegativeCoverage");
        Console.WriteLine($"SHELF_RAW_TAIL_CPU_PASS roots=1024;hits={hits};gateRejects={rejects};crossLane=true;unknownStockBypass=true");
    }

    private static FilterBodyDescription SelectShelfGpu(PreparedSearch request)
    {
        var stage = FamilyExecutionCoordinator.CreateRegisteredFamilies(request, gpuAvailable: true, gpuFloat64Available: false)
            .SingleOrDefault(family => family.Coverage.Contains(MerchantRelicCondition.Domain));
        if (stage?.UsesGpu != true || stage.NumericRequirements != GpuNumericRequirements.Int64)
            throw new InvalidDataException("Production plan must select the pure integer ordinary shelf GPU stage");
        return stage;
    }

    private static async Task CheckGpuOrdinalsAsync(PreparedSearch request)
    {
        const int count = 259;
        var batch = new SearchBatch(13, count);
        var body = SelectShelfGpu(request);
        await using var services = new FilterRuntimeServices(requiresGpu: true, failOnPhysicalRecovery: true);
        var execution = body.CreateExecution!(body, services);
        try
        {
            bool[] keep = Enumerable.Range(0, count).Select(i =>
            {
                var seed = Beta110SeedCodec.FormatOrdinal(batch.BatchBase + (ulong)i);
                var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
                return ProductionExactSearchEvaluator.Evaluate(request.Model, input).Evaluation.Disposition != SearchDisposition.NoMatch;
            }).ToArray();
            foreach (var input in new[] { FamilyCandidateSet.Dense(batch), FamilyCandidateSet.FromSortedAbi1(batch,
                Enumerable.Range(0, count).Where(i => i % 3 != 1).Select(i => (ulong)i).ToArray()) })
            {
                var actual = await execution.FilterAsync(services, input, CancellationToken.None);
                var expected = input.EnumerateLogicalOrdinals().Where(i => keep[(int)i]).ToArray();
                if (actual.Batch != batch || !actual.ExportAbi1().ToArray().SequenceEqual(expected))
                    throw new InvalidDataException("Ordinary shelf GPU ordered ordinals differ from full Production Exact");
                Console.WriteLine($"SHELF_GPU_ABI1_PASS dense={input.IsDense};base={batch.BatchBase};inputs={input.Count};kept={expected.Length}");
            }
        }
        finally { await execution.DisposeAsync(services); }
    }

    private sealed class ObservedPool(object? result)
    {
        public object? GetUnlockedRelics(object unlockState) => result;
    }

    private sealed class PrefixClonePotion : MegaCrit.Sts2.Core.Models.PotionModel
    {
        public override MegaCrit.Sts2.Core.Entities.Potions.PotionRarity Rarity => MegaCrit.Sts2.Core.Entities.Potions.PotionRarity.Rare;
        public override MegaCrit.Sts2.Core.Entities.Potions.PotionUsage Usage => MegaCrit.Sts2.Core.Entities.Potions.PotionUsage.AnyTime;
        public override MegaCrit.Sts2.Core.Entities.Cards.TargetType TargetType => MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyPlayer;
        protected override void AfterCloned() => base.AfterCloned();
    }

    private static void CheckColorlessPrefix(RuntimeContextAuthoritySnapshot source)
    {
        // A custom potion may clone successfully in-game while capture cannot
        // certify its override. Keep every rarity stocked; this is not the
        // different case where the native merchant itself cannot be created.
        var effects = source.EffectAuthority!;
        var nativePotion = new PrefixClonePotion();
        if (!nativePotion.ToMutable().IsMutable) throw new Exception("Native custom potion must clone successfully");
        var capturedPotion = (NeowEffectPotionSnapshot)typeof(ReflectionNeowEffectSnapshotAdapter)
            .GetMethod("ConvertPotionModel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [nativePotion, 0, "potion-prefix-clone"])!;
        if (capturedPotion.MerchantCloneRuleExact || capturedPotion.Rarity != EffectPotionRarity.Rare)
            throw new Exception("Normal custom clone must be captured as unverified, not impossible");
        var capturedPool = effects.MerchantColorlessOrderedPool ?? effects.ColorlessRewardPool!;
        // The compact shared fixture has only one rare. Two real candidate
        // positions are needed to distinguish a wrong offered identity.
        var pool = capturedPool.Concat([capturedPool.First(c => c.Rarity == EffectCardRarity.Rare) with {
            CardKey = new("CARD", "PREFIX_OTHER_RARE"), InstanceId = "prefix-other-rare", PoolOrder = capturedPool.Count
        }]).ToArray();
        var stock = Enum.GetValues<EffectPotionRarity>()
            .Where(r => r is EffectPotionRarity.Common or EffectPotionRarity.Uncommon or EffectPotionRarity.Rare)
            .SelectMany(r => Enumerable.Range(0, 3).Select(i => new NeowEffectPotionSnapshot(
                new("POTION", r + "_PREFIX_" + i), (int)r * 3 + i, r)
                { MerchantCloneRuleExact = r != EffectPotionRarity.Rare || capturedPotion.MerchantCloneRuleExact })).ToArray();
        var inputAuthority = source.WithEffectAuthority(effects with {
            MerchantColorlessOrderedPool = pool, MerchantColorlessOrderedPoolExact = true,
            MerchantColorlessPoolIdentityHooksExact = true, MerchantColorlessRarityIdentityHooksExact = true,
            MerchantInitialInventoryShapeExact = false, MerchantPotionStock = stock
        });
        var context = SearchContextFactory.From(source.ProfileId, source.Character.CharacterKey, source.Ascension,
            inputAuthority, new("0.113.1", "0.113.1", "beta", "fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
        var coveredPrefixes = new HashSet<int>();
        for (ulong ordinal = 0; ordinal < 128; ordinal++)
        {
            string seed = VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, ordinal);
            var root = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
            var projection = Beta111NormalMerchantColorlessSequenceProjector.Project(root.RootHash,
                Beta111MerchantColorlessAuthority.From(inputAuthority));
            if (projection.Merchants.Count is < 1 or >= 5) continue;
            int prefix = projection.Merchants.Count;
            if (!coveredPrefixes.Add(prefix)) continue;
            foreach (var slot in new[] { MerchantColorlessSlot.Uncommon, MerchantColorlessSlot.Rare })
            {
                var known = projection.Merchants.Select(m => slot == MerchantColorlessSlot.Uncommon
                    ? m.UncommonColorless : m.RareColorless).ToArray();
                SearchQuery Query(int count, CombatRewardSequenceOrderMode mode, params ModelKey?[] targets) =>
                    SearchQuery.Empty with { MerchantColorlessSequenceConditions = [new(count, mode, slot, targets)] };
                PreparedSearch Prepare(SearchQuery query) => SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
                    new(seed, 1, 2, 1)).Plan ?? throw new Exception("Colorless prefix compile");
                SearchDisposition Evaluate(SearchQuery query) => ProductionExactSearchEvaluator.Evaluate(Prepare(query).Model, root).Evaluation.Disposition;
                for (int count = prefix + 1; count <= 5; count++)
                {
                    var targets = new ModelKey?[count]; targets[0] = known[0];
                    var ordered = Query(count, CombatRewardSequenceOrderMode.Ordered, targets);
                    if (Evaluate(ordered) != SearchDisposition.Match ||
                        Evaluate(Query(count, CombatRewardSequenceOrderMode.Unordered, targets)) != SearchDisposition.Match)
                        throw new Exception("Known colorless prefix lost to unrelated later shop");
                    targets = new ModelKey?[count]; targets[^1] = known[0];
                    if (Evaluate(Query(count, CombatRewardSequenceOrderMode.Ordered, targets)) != SearchDisposition.Unknown)
                        throw new Exception("Specified later shop requires its observation");
                    var mismatch = pool.First(c => c.Rarity == (slot == MerchantColorlessSlot.Uncommon
                        ? EffectCardRarity.Uncommon : EffectCardRarity.Rare) && c.CardKey != known[0]).CardKey;
                    targets[0] = mismatch;
                    if (Evaluate(Query(count, CombatRewardSequenceOrderMode.Ordered, targets)) != SearchDisposition.NoMatch)
                        throw new Exception("Known ordered mismatch must reject despite unknown suffix");
                    var repeated = Enumerable.Repeat<ModelKey?>(mismatch, count).ToArray();
                    if (Evaluate(Query(count, CombatRewardSequenceOrderMode.Unordered, repeated)) != SearchDisposition.NoMatch)
                        throw new Exception("Unknown shops cannot fill more targets than remaining positions");
                    using var completion = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    Scan().GetAwaiter().GetResult();
                    async Task Scan()
                    {
                        var options = SearchPresetStore.CreateJsonOptions();
                        var restored = JsonSerializer.Deserialize<SearchQuery>(JsonSerializer.Serialize(ordered, options), options)!;
                        if (SearchContinuationIdentity.For(Prepare(restored)) != SearchContinuationIdentity.For(Prepare(ordered)))
                            throw new Exception("Colorless partial-window preset changed its continuation identity");
                        await using var session = FamilyExecutionCoordinator.Start(Prepare(restored), gpuAvailable: false);
                        await session.Completion.WaitAsync(completion.Token).ConfigureAwait(false);
                        if (!session.TryReadCandidate(out var hit) || hit!.Seed != seed || hit.ValidationDisposition != SearchDisposition.Match)
                            throw new Exception("Colorless prefix full search lost known positive");
                    }
                }
            }
            Console.WriteLine($"COLORLESS_PREFIX_PASS seed={seed};knownShops={prefix};bothSlots=true;orderedAndUnordered=true;fullSearch=true");
            if (coveredPrefixes.Count == 4) return;
        }
        throw new Exception("Colorless prefix fixture needs each successful prefix of one through four shops");
    }

    private class ExtraRelic : MegaCrit.Sts2.Core.Models.RelicModel
    {
        public override MegaCrit.Sts2.Core.Entities.Relics.RelicRarity Rarity => MegaCrit.Sts2.Core.Entities.Relics.RelicRarity.Common;
        public override bool IsMock => true;
    }

    private sealed class ConditionalRelic : ExtraRelic
    {
        public override bool IsAllowedInShops => throw new InvalidOperationException("External shop getter was invoked");
        protected override bool IsAllowedInternal(MegaCrit.Sts2.Core.Runs.IRunState runState) =>
            throw new InvalidOperationException("External drop rule was invoked");
    }

    private static void CheckRelicPoolCapture()
    {
        var method = typeof(RolltheSpire2.Infrastructure.Snapshots.ReflectionNeowEffectSnapshotAdapter)
            .GetMethod("CaptureBeta109WorldRelicPool", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        void Check(object? collection, bool expectedExact, int? expectedRarities)
        {
            var observation = method.Invoke(null, [new ObservedPool(collection), new object(), "fixture"])!;
            var type = observation.GetType();
            bool exact = (bool)type.GetProperty("Exact")!.GetValue(observation)!;
            var rarities = (IReadOnlySet<string>?)type.GetProperty("ObservedRarities")!.GetValue(observation);
            if (exact != expectedExact || rarities?.Count != expectedRarities)
                throw new Exception("Missing, empty and unreadable relic captures need distinct authority");
        }
        Check(Array.Empty<object>(), true, 0);
        Check(null, false, null);
        Check(new object?[] { null }, false, null);
        Check(new[] { new { Rarity = "Common" } }, false, 1);
        ExtraRelic Fixture(Type type, string id)
        {
            var relic = (ExtraRelic)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            typeof(MegaCrit.Sts2.Core.Models.AbstractModel).GetField("<Id>k__BackingField",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(relic, new MegaCrit.Sts2.Core.Models.ModelId("RELIC", id));
            return relic;
        }
        var extra = new[] { Fixture(typeof(ExtraRelic), "ADDED"), Fixture(typeof(ConditionalRelic), "CONDITIONAL") };
        var observed = method.Invoke(null, [new ObservedPool(extra), new object(), "extra"])!;
        var rows = (IReadOnlyList<RolltheSpire2.Core.World.Beta109.Beta109RelicSourceEntry>)observed.GetType()
            .GetProperty("Relics")!.GetValue(observed)!;
        if (rows.Count != 2 || rows[0] is not { RelicKey.Entry: "ADDED", ShopEligibilityExact: true,
                IsAllowedInShops: true, UnmodeledRunEligibility: false } ||
            rows[1] is not { RelicKey.Entry: "CONDITIONAL", ShopEligibilityExact: false, UnmodeledRunEligibility: true })
            throw new InvalidDataException("Extra relic identities, order, sale flag and run rule need distinct observations");
        Console.WriteLine("EXTRA_RELIC_CAPTURE_PASS inherited=allowed conditional=unknown callbacks=0");
    }

    private static void Check113Bags(RuntimeContextAuthoritySnapshot authority, ulong root)
    {
        var world = authority.WorldAuthority!;
        var inputs = world.Beta109Generation!;
        RelicSequencePredictionResult Project(Beta109WorldGenerationSnapshot generation) =>
            RelicSequencePredictor.PredictFromRootHash(Beta111Profile.Instance, root, "bag-reference",
                world with { Beta109Generation = generation });
        var absent = inputs with
        {
            SharedRelicBuckets = inputs.SharedRelicBuckets.Where(b => !b.BucketId.EndsWith(":Shop")).ToArray(),
            PlayerRelicBuckets = inputs.PlayerRelicBuckets.Where(b => !b.BucketId.EndsWith(":Shop")).ToArray()
        };
        var actual = Project(absent);
        var native = new MegaCrit.Sts2.Core.Random.Rng(root, "up_front");
        foreach (var bucket in absent.SharedRelicBuckets.Concat(absent.PlayerRelicBuckets))
        {
            var ordered = bucket.OrderedRelics.ToList().UnstableShuffle(native);
            var lanes = bucket.BucketId.StartsWith("shared:") ? actual.TreasureRoomLanes : actual.Lanes;
            var observed = lanes.Single(l => bucket.BucketId.EndsWith(":" + l.RarityCode));
            if (!ordered.SequenceEqual(observed.FullEntries.Select(e => e.RelicKey))) throw new Exception("Native missing-bucket shuffle order");
        }
        if (actual.RngCallCount != native.ToSerializable().counter || actual.Lanes.Single(l => l.Kind == RelicSequenceKind.Shop).TotalCount != 0)
            throw new Exception("Missing Shop deque consumed a shuffle or gained stock");
        var common = actual.GetPlayerLane(RelicSequenceKind.Common)!.FullEntries[0].RelicKey;
        var detached = NormalMerchantRelicProjector.Project(root, authority.WithWorldAuthority(null), actual, 3);
        var attached = NormalMerchantRelicProjector.Project(root, authority.WithWorldAuthority(world with { Beta109Generation = absent }), actual, 3);
        if (!detached.Merchants.SequenceEqual(attached.Merchants) || detached.Merchants.Any(m => m.Left.RelicKey is null || m.Middle.RelicKey is null))
            throw new Exception("Replaying an already projected bag required the source catalog again");
        var absentAuthority = authority.WithWorldAuthority(world with { Beta109Generation = absent });
        var context = SearchContextFactory.From(absentAuthority.ProfileId, absentAuthority.Character.CharacterKey, absentAuthority.Ascension, absentAuthority,
            new("0.113.1", "0.113.1", "beta", "fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
        var ordinaryQuery = SearchQuery.Empty with { RelicSequenceConstraints =
            [new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1, new([common], [], []))] };
        var preparation = SearchPreparationCompiler.Compile(SearchCompiler.Compile(ordinaryQuery, context), new("6Q8LL102Y4CF", 1, 1, 1));
        var prepared = preparation.Plan ?? throw new Exception(preparation.Issue);
        if (!RelicFamilyPlanCompiler.TryCompile(prepared.Model, out _, out var reason)) throw new Exception(reason);
        var empty = absent with { SharedRelicBuckets = [], PlayerRelicBuckets = [] };
        var zero = Project(empty);
        var emptyAuthorities = authority.WithWorldAuthority(world with { Beta109Generation = empty });
        if (zero.RngCallCount != 0 || zero.TreasureRoomLanes.Count != 3 ||
            NormalMerchantRelicProjector.Project(root, emptyAuthorities, zero, 1).Merchants[0].Left.RelicKey?.Entry != "CIRCLET" ||
            Project(empty with { RelicInitializationExact = false }).Status != SeedDomainEvaluationStatus.Unknown)
            throw new Exception("Known empty vs missing bag source");
        var before = Project(inputs);
        var left = NormalMerchantRelicProjector.Project(root, authority, before, 1).Merchants.Single().Left.RelicKey!.Value;
        var conditional = inputs with { PlayerRelicBuckets = inputs.PlayerRelicBuckets.Select(b => b with
        {
            OrderedEntries = b.OrderedEntries.Select(e => e.RelicKey == left
                ? e with { UnmodeledRunEligibility = true } : e).ToArray()
        }).ToArray() };
        var conditionalBags = Project(conditional);
        var uncertainSlots = NormalMerchantRelicProjector.Project(root, authority, conditionalBags, 1).Merchants.Single();
        if (uncertainSlots.Left.RelicKey != null || uncertainSlots.Middle.RelicKey is not { } middle ||
            !conditionalBags.Lanes.SelectMany(l => l.FullEntries).Any(e => e.RelicKey == left))
            throw new InvalidDataException("Conditional first ordinary slot must not remove physical stock or affect a different rarity");
        var conditionalAuthority = authority.WithWorldAuthority(world with { Beta109Generation = conditional });
        if (MerchantRelicQueryEvaluator.Evaluate([new(1, 1, middle)], conditionalAuthority, root).Disposition != SearchDisposition.Match ||
            MerchantRelicQueryEvaluator.Evaluate([new(1, 1, left)], conditionalAuthority, root).Disposition != SearchDisposition.Unknown)
            throw new InvalidDataException("Independent ordinary merchant observation lost");
        Console.WriteLine($"CONDITIONAL_MERCHANT_PASS unknown={left} confirmed={middle}");
        var shop = before.Lanes.Single(l => l.Kind == RelicSequenceKind.Shop).FullEntries;
        var partial = inputs with { RelicShopEligibilityAuthorityExact = false,
            PlayerRelicBuckets = inputs.PlayerRelicBuckets.Select(b => b with { OrderedEntries = b.OrderedEntries.Select(e =>
                e.RelicKey == shop[1].RelicKey ? e with { ShopEligibilityExact = false } : e).ToArray() }).ToArray() };
        var ordinaryTarget = Project(partial).GetPlayerLane(RelicSequenceKind.Common)!.Entries[0].RelicKey;
        var firstOrdinary = ExactSearchEvaluationProjection.Empty with { RelicSequenceConditions =
            [new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1, new([ordinaryTarget], [], []))] };
        var partialWorld = world with { Beta109Generation = partial };
        var ordinaryReference = new RelicReferencePlan(firstOrdinary, partialWorld, Beta111Profile.Instance);
        if (!ordinaryReference.Reference(root) || !ordinaryReference.Matches(root, code => throw new Exception(code)))
            throw new Exception("Unrelated Shop eligibility blocked the ordinary reference filter");
        var absentReference = new RelicReferencePlan(firstOrdinary with { RelicSequenceConditions =
            [new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1, new([common], [], []))] },
            world with { Beta109Generation = absent }, Beta111Profile.Instance);
        if (!absentReference.Reference(root)) throw new Exception("Absent Shop bucket blocked Common");
        var prefix = Project(partial).Lanes.Single(l => l.Kind == RelicSequenceKind.Shop);
        if (prefix.Precision != PredictionPrecision.Partial || prefix.FullEntries.Count != 1 || prefix.Entries[0].RelicKey != shop[0].RelicKey)
            throw new Exception("Uncertain eligibility erased or extended proven shop prefix");
        var observedFirst = shop[0].RelicKey;
        var contextual = inputs with { PlayerRelicBuckets = inputs.PlayerRelicBuckets.Select(bucket =>
            !bucket.BucketId.EndsWith(":Shop") ? bucket : bucket with { OrderedEntries = bucket.OrderedEntries.Select(entry =>
                entry.RelicKey == observedFirst ? entry with { UnmodeledRunEligibility = true } : entry).ToArray() }).ToArray() };
        var contextualBags = Project(contextual);
        var uncertain = NormalMerchantRelicProjector.ProjectForSeat(root, authority, contextualBags, 1, _ => 150).Merchants.Single();
        if (uncertain.Quotes?.RightRelic is not null || uncertain.Left.RelicKey is null || uncertain.Middle.RelicKey is null ||
            contextualBags.GetPlayerLane(RelicSequenceKind.Shop)!.Entries.Count != 0)
            throw new Exception("A contextual right-slot candidate must not shadow independent, observed slots");
        var denied = contextual with { PlayerRelicBuckets = contextual.PlayerRelicBuckets.Select(bucket => bucket with {
            OrderedEntries = bucket.OrderedEntries.Select(entry => entry.RelicKey == observedFirst ?
                entry with { IsAllowedInShops = false } : entry).ToArray() }).ToArray() };
        var next = NormalMerchantRelicProjector.ProjectForSeat(root, authority, Project(denied), 1, _ => 150).Merchants.Single();
        if (next.Quotes?.RightRelic != shop[1].RelicKey)
            throw new Exception("Denied sale must advance to the next eligible right-slot identity");
        var singleton = inputs with { PlayerRelicBuckets = inputs.PlayerRelicBuckets.Select(bucket =>
            !bucket.BucketId.EndsWith(":Shop") ? bucket : bucket with { OrderedRelics = [observedFirst],
                OrderedEntries = [bucket.OrderedEntries.Single(e => e.RelicKey == observedFirst)] }).ToArray() };
        void VerifySearch(Beta109WorldGenerationSnapshot generation, CombatRewardSequenceOrderMode mode,
            SearchDisposition expected, params ModelKey?[] targets)
        {
            const string seed = "6Q8LL102Y4CF";
            var captured = authority.WithWorldAuthority(world with { Beta109Generation = generation });
            var q = SearchQuery.Empty with { RelicShopSequenceConditions = [new(3, mode, targets)] };
            var search = SearchPreparationCompiler.Compile(SearchCompiler.Compile(q, context with { Authority = captured }),
                new(seed, 1, 1, 1)).Plan!;
            var exact = ProductionExactSearchEvaluator.Evaluate(search.Model, TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed));
            if (exact.Evaluation.Disposition != expected)
                throw new Exception($"Shop prefix Exact {mode}: {exact.Evaluation.Disposition}, {exact.FailureCode}, expected {expected}");
            async Task Scan()
            {
                await using var session = FamilyExecutionCoordinator.Start(search, gpuAvailable: false);
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                bool delivered = session.TryReadCandidate(out var candidate);
                if (delivered != (expected != SearchDisposition.NoMatch) || delivered && candidate!.ValidationDisposition != expected)
                    throw new Exception("Selected shop reference stage disagrees with Exact: " + expected);
            }
            Scan().GetAwaiter().GetResult();
        }
        VerifySearch(singleton, CombatRewardSequenceOrderMode.Ordered, SearchDisposition.Match, observedFirst, null, null);
        VerifySearch(singleton, CombatRewardSequenceOrderMode.Unordered, SearchDisposition.Match, null, null, observedFirst);
        VerifySearch(singleton, CombatRewardSequenceOrderMode.Unordered, SearchDisposition.NoMatch, observedFirst, observedFirst, null);
        VerifySearch(singleton, CombatRewardSequenceOrderMode.Ordered, SearchDisposition.NoMatch, shop[1].RelicKey, null, null);
        VerifySearch(contextual, CombatRewardSequenceOrderMode.Ordered, SearchDisposition.Unknown, observedFirst, null, null);
        VerifySearch(denied, CombatRewardSequenceOrderMode.Ordered, SearchDisposition.Match, shop[1].RelicKey, null, null);
        var ordinaryOnly = inputs with { RelicShopEligibilityAuthorityExact = false,
            PlayerRelicBuckets = inputs.PlayerRelicBuckets.Select(b => b.BucketId.EndsWith(":Common") ?
                b with { OrderedEntries = b.OrderedEntries.Select(e => e with { ShopEligibilityExact = false }).ToArray() } : b).ToArray() };
        if (!Project(ordinaryOnly).Lanes.Single(l => l.Kind == RelicSequenceKind.Shop).FullEntries.SequenceEqual(shop))
            throw new Exception("Ordinary shelf eligibility changed stocked Shop deque");
    }

    private static void Check113PotionStock()
    {
        var stock = new List<NeowEffectPotionSnapshot>();
        foreach (var rarity in new[] { EffectPotionRarity.Common, EffectPotionRarity.Uncommon, EffectPotionRarity.Rare })
            for (int i = 0; i < 3; i++)
                stock.Add(new(new("POTION", rarity + "_" + i), stock.Count, rarity) { MerchantCloneRuleExact = true });
        stock.Add(new(new("POTION", "CUSTOM_COMMON"), stock.Count, EffectPotionRarity.Common, SourceModId: "test")
            { MerchantCloneRuleExact = true });
        if (!Beta111NormalMerchantShopsContinuation.HasUnconditionalPotionStock(stock))
            throw new Exception("Inherited stock clone with custom potion should preserve fixed schedule");
        var authority = new Beta111MerchantColorlessAuthority(
            [new("CARD", "U1"), new("CARD", "U2")], [new("CARD", "R1"), new("CARD", "R2")],
            true, true, true, false, RuntimeProfileId.Beta111, 0, 1, "controlled-potion-stock")
            { UsesModern113 = true, PotionStock = stock };
        var sparse = stock.Where(p => p.Rarity != EffectPotionRarity.Rare).ToArray();
        bool sawLaterFailure = false;
        for (ulong root = 0; root < 32; root++)
        {
            var native = new MegaCrit.Sts2.Core.Random.Rng(root, "shops");
            var five = Beta111NormalMerchantColorlessSequenceProjector.Project(root, authority, 5);
            // The standalone stream exposes every draw. The private projection may
            // skip trace allocation, but must preserve both price rolls and states.
            var traced = RolltheSpire2.Core.World.Beta109.Beta109WorldRng.CreateNamed(root, "shops");
            for (int i = 1; i <= 5; i++)
            {
                var sequential = Beta111NormalMerchantShopsContinuation.AdvanceOne(
                    traced, i, authority.UncommonPool, authority.RarePool, authority.Calls);
                if (sequential != five.Merchants[i - 1] || traced.Trace.Count != i * authority.Calls.Total)
                    throw new Exception("Merchant state, price or public draw trace changed");
            }
            int firstIncomplete = 6;
            for (int ordinal = 1; ordinal <= 5; ordinal++)
            {
                for (int i = 0; i < 5; i++) native.NextUnsignedLong();
                for (int slot = 0; slot < 3; slot++)
                {
                    if (native.NextFloat() <= .1f) firstIncomplete = Math.Min(firstIncomplete, ordinal);
                    native.NextUnsignedLong();
                }
                // Three potion prices and five colored cards. Then U/upgrade/price, R/upgrade/price, sale/price.
                for (int i = 0; i < 23; i++) native.NextUnsignedLong();
                var uncommon = authority.UncommonPool[native.NextInt(authority.UncommonPool.Count)];
                native.NextUnsignedLong();
                int uncommonPrice = (int)MathF.Round(86 * native.NextFloat(.95f, 1.05f));
                var rare = authority.RarePool[native.NextInt(authority.RarePool.Count)];
                native.NextUnsignedLong();
                int rarePrice = (int)MathF.Round(172 * native.NextFloat(.95f, 1.05f));
                native.NextUnsignedLong(); native.NextUnsignedLong();
                var shop = five.Merchants[ordinal - 1];
                if (shop.UncommonColorless != uncommon || shop.RareColorless != rare ||
                    MerchantCardPrice.Calculate(EffectCardRarity.Uncommon, true, shop.UncommonPriceRoll) != uncommonPrice ||
                    MerchantCardPrice.Calculate(EffectCardRarity.Rare, true, shop.RarePriceRoll) != rarePrice ||
                    shop.OutgoingShopsState.CallCount != native.ToSerializable().counter)
                    throw new Exception("Native colorless identity, price or outgoing Shops stream disagrees");
            }
            var prefix = Beta111NormalMerchantColorlessSequenceProjector.Project(root, authority with { PotionStock = sparse }, 5);
            if (prefix.Merchants.Count != firstIncomplete - 1) throw new Exception("Seed-dependent potion stock prefix");
            sawLaterFailure |= firstIncomplete is >= 2 and <= 5;
        }
        if (!sawLaterFailure) throw new Exception("Fixture must cover successful first shop and failed later continuation");
    }
}
