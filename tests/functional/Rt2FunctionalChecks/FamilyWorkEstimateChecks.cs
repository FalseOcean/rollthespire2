using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static class FamilyWorkEstimateChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message) { checks++; if (!ok) throw new InvalidOperationException("FamilyWorkEstimate: " + message); }
        var old = SearchPerformanceProfileFoundation.CaptureKnownDeviceIdentity();
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>("tools/ProductionSearchHost/Corpus/owner-nwae-v1/context.json").Context;
        var variantContext = VariantOpeningPreparationChecks.CreateContext();
        PreparedSearch Request(SearchQuery query, SearchContext? actual = null) => SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(query, actual ?? context), new("000000000000", 65536, 16, 4)).Plan!
            ?? throw new InvalidOperationException("FamilyWorkEstimate.Compile");
        SearchQuery Read(string path) => ProductionSearchReplay.Read<ProductionSearchReplayWorkload>("tools/ProductionSearchHost/Corpus/" + path).Query;
        var cases = new List<(string Id, SearchQuery Query)> {
            ("N.Neow", Read("n-cost-v1/Leafy.json")),
            ("R.Relic", Read("pricing-hole-v1/R-seven-tracked.json")),
            ("R.Relic", Read("family-cost-closure-v1/Shop-U3.json")),
            ("R.Relic", Read("v1/cases/NR-small-capsule.json")),
            ("S.MerchantShopColorless", Read("pricing-hole-v1/S-mixed.json")),
            ("C.CombatReward", Read("pricing-hole-v1/C-two-targets.json")),
            ("E.EventResult", Read("pricing-hole-v1/E-three-operators.json")),
            ("A.AncientOption", Read("pricing-hole-v1/A-two-generators.json")),
            ("W.World", Read("pricing-hole-v1/W-event-mix.json")),
            (VariantOpeningFamily.Id, SearchQuery.Empty with { VariantBossBranches = [
                new(1, VariantOpeningPreparationChecks.A, ModelKeySetFilter.Empty, ModelKeySetFilter.Empty, false),
                new(1, VariantOpeningPreparationChecks.B, ModelKeySetFilter.Empty, ModelKeySetFilter.Empty, false)] }),
            (VariantOpeningFamily.Id, SearchQuery.Empty with { FirstActUnknownEventPrefixCount = 2 }),
            ("T.TransformationAggregate", SearchQuery.Empty with {
                OpeningRoute = new(BaseGameModelKeys.Relics.LeafyPoultice),
                TransformationAggregate = new(TransformationOpening.LeafyPoultice, TransformationPickupOrder.Any,
                    false, false, false, TransformationAggregatePredicate.RareCountAtLeast, 1, []) })
        };
        try
        {
            // No measured key for this device. Models must serve the actual
            // compiler/registration without asserting a current-device measure.
            SearchPerformanceProfileFoundation.ObserveGpuIdentity("UnmeasuredEstimateDevice", "vulkan");
            foreach (var c in cases)
            {
                var request = Request(c.Query, c.Id == VariantOpeningFamily.Id ? variantContext : null);
                var families = FamilyExecutionCoordinator.CreateRegisteredFamilies(request);
                var family = families.SingleOrDefault(f => f.FamilyId == c.Id)
                    ?? throw new InvalidOperationException("FamilyWorkEstimate.MissingFixtureFamily:" + c.Id +
                        ";registered=" + string.Join(',', families.Select(f => f.FamilyId)));
                foreach (bool compact in new[] { false, true })
                {
                    var geometry = new FamilyPhysicalQuoteRequest(compact, false, 65536);
                    var quote = family.QuotePhysicalWork(geometry);
                    Check(quote is { NanosecondsPerInput: > 0 } && FamilyCoarsePricing.IsEstimate(quote),
                        c.Id + " compiled " + family.GetType().Name + " has honest device/shape-independent estimate " + compact);
                    var cpu = family.CpuAlternatives.FirstOrDefault();
                    if (cpu is not null)
                    {
                        var cpuQuote = cpu.QuotePhysicalWork(geometry, new HashSet<string>());
                        Check(cpuQuote is { NanosecondsPerInput: > 0 } &&
                            (FamilyCoarsePricing.IsEstimate(cpuQuote) || FamilyCanonicalMeasuredCost.IsCanonicalQuote(cpuQuote)),
                            c.Id + " configured CPU and actual Compact role retain measured priority or honest estimate");
                    }
                }
                var plan = FamilyExecutionCoordinator.Plan(request, true, gpuFloat64Available: false);
                Check(family.Coverage.All(plan.ExecutionOrderUnits.SelectMany(f => f.Coverage).Contains) && plan.AllowSmallCandidateExact,
                    c.Id + " restricted backend retains its obligation and ordinary Exact handoff");
                Check(plan.Stages.Where(stage => stage.Coverage.Any(family.Coverage.Contains)).All(stage => stage.PerInputTimeMs > 0),
                    c.Id + " actual restricted-body plan consumes a usable time reference");
            }
            var effects = context.Authority.EffectAuthority!;
            var pool = effects.MerchantColorlessOrderedPool ?? effects.ColorlessRewardPool!;
            var expanded = context with { Authority = context.Authority.WithEffectAuthority(effects with {
                MerchantColorlessOrderedPool = [..pool, pool[0]], SnapshotFingerprint = effects.SnapshotFingerprint + ":price-expanded-weighted-shop" }) };
            var expandedRequest = SearchPreparationCompiler.Compile(SearchCompiler.Compile(
                cases.Single(c => c.Id == "S.MerchantShopColorless").Query, expanded), new("000000000000", 65536, 16, 4)).Plan!;
            var expandedShop = FamilyExecutionCoordinator.CreateRegisteredFamilies(expandedRequest).Single(f => f.FamilyId == "S.MerchantShopColorless");
            Check(FamilyCoarsePricing.IsEstimate(expandedShop.QuotePhysicalWork(new(false, false, 65536))),
                "an executable weighted shop-pool expansion does not need another exact pool-layout price");
            var leafy = Read("n-cost-v1/Leafy.json");
            var ordinaryN = FamilyExecutionCoordinator.CreateRegisteredFamilies(Request(leafy)).Single(f => f.FamilyId == "N.Neow");
            var expandedNRequest = SearchPreparationCompiler.Compile(SearchCompiler.Compile(leafy, expanded),
                new("000000000000", 65536, 16, 4)).Plan!;
            var expandedN = FamilyExecutionCoordinator.CreateRegisteredFamilies(expandedNRequest).Single(f => f.FamilyId == "N.Neow");
            Check(ordinaryN.QuotePhysicalWork(new(false, false, 65536))!.NanosecondsPerInput ==
                expandedN.QuotePhysicalWork(new(false, false, 65536))!.NanosecondsPerInput,
                "unread merchant content cannot split the N Leafy work estimate");

            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var captured = ProductionSearchReplay.Read<ProductionSearchReplayContext>("tools/ProductionSearchHost/Corpus/v1/context.json").Context;
            var party = (SearchContext)typeof(CombinationRegressionChecks).GetMethod("PartyContext", flags)!
                .Invoke(null, [captured, 2, null, null])!;
            const string seed = "000000000000";
            var table = SearchQuery.Empty with { Players = party.Party!.Players.Select(owner =>
                new PlayerOfferQuery(owner.PlayerSlotIndex, new([], RolltheSpire2.Core.Neow.ModernNeowIdentityPredictor.PredictModernCore(
                    seed, owner, RolltheSpire2.Compatibility.Beta111Profile.Instance, true).RelicKeys, [])) {
                    Conditions = cases.Single(c => c.Id == "S.MerchantShopColorless").Query }).ToArray() };
            var tableRequest = SearchPreparationCompiler.Compile(SearchCompiler.Compile(table, party), new(seed, 65536, 16, 4)).Plan!;
            var partyPreferences = FilterExecutionPreferences.From(tableRequest.RunOptions);
            const string residentRevision = ".BulkResidentOrdinalPrefix.v1";
            string Revision(string first, string second, bool gpu, bool compact = false, bool privateChain = false)
            {
                FilterBodyDescription Stage(string revision) => new(new PreparedFilter("R.Relic"), "test", tableRequest.Model.ProfileId)
                {
                    UsesGpu = gpu,
                    BindPrivate = privateChain ? (_, _, _) => throw new NotSupportedException() : null,
                    Cost = new() { PartyChild = revision == residentRevision ? new(ResidentInputRevision: revision) :
                        new(NumericalRevision: revision) }
                };
                return PartyFamily.Prepare(tableRequest.Model, partyPreferences, [new(0, Stage(first)), new(1, Stage(second))])
                    .ResolveConditionPerformance(compact).PhysicalImplementationRevision;
            }
            string integerRevision = ".IntegerRne.20261025.v1", maskRevision = ".RequiredPrefixMask.v1";
            string originalParty = Revision("", "", true);
            Check(Revision(integerRevision, integerRevision, true).Replace(integerRevision, "") == originalParty &&
                Revision(integerRevision, "", true) == Revision("", integerRevision, true),
                "legacy integer numerical modes retain the existing table-level revision");
            Check(Revision(integerRevision + maskRevision, integerRevision, true)
                    .Replace(".Slot0" + maskRevision, "") == Revision(integerRevision, integerRevision, true),
                "a personal kernel can carry its arithmetic shape and the shared integer numerical mode together");
            Check(Revision(maskRevision, "", true).Replace(".Slot0" + maskRevision, "") == originalParty &&
                Revision("", maskRevision, true).Contains(".Slot1" + maskRevision) &&
                Revision(maskRevision, "", false).Contains(".Slot0" + maskRevision),
                "changed personal GPU and CPU arithmetic is identified by seat in the wrapper revision");
            Check(Revision(residentRevision, residentRevision, true) == originalParty &&
                Revision(residentRevision, residentRevision, true, privateChain: true)
                    .Replace(".Slot1" + residentRevision, "") == Revision("", "", true, privateChain: true) &&
                Revision(residentRevision, residentRevision, true, true, true)
                    .Replace(".Slot0" + residentRevision, "").Replace(".Slot1" + residentRevision, "") ==
                    Revision("", "", true, true, true) &&
                Revision(residentRevision, residentRevision, true, true, true).Contains(".Slot0" + residentRevision) &&
                Revision(residentRevision, residentRevision, true, privateChain: true).Contains(".Slot1" + residentRevision),
                "only the resolved private-input seats split the dense/compact historical wrappers");
            foreach (bool gpu in new[] { false, true })
            {
                var plan = FamilyExecutionCoordinator.Plan(tableRequest, gpu);
                foreach (var unit in plan.ExecutionOrderUnits)
                    Check(FamilyCoarsePricing.IsEstimate(unit.QuotePhysicalWork(new(false, false, 65536))),
                        "party same-family wrapper is quoted as an estimate for current CPU/GPU " + unit.FamilyId);
                Check(plan.OrderedFamilies.Any(unit => unit.FamilyId == "N.Neow" && unit.PlayersCount == 2 &&
                        unit.Preparation.Obligations.All(obligation => obligation.Domain == "N.Neow" && obligation.PlayerSlot.HasValue)) &&
                    plan.OrderedFamilies.Any(unit => unit.FamilyId == "S.MerchantShopColorless" && unit.PhysicalBodies.Count == 2 &&
                        unit.Preparation.Obligations.Select(obligation => obligation.PlayerSlot).Order().SequenceEqual(new int?[] { 0, 1 })), "both shared N and personal S are actually present");
            }
            var ratio = FamilyCanonicalMeasuredCost.CpuWorkerRatio("S.MerchantShopColorless", 4, false);
            Check(ratio.Ratio > 0 && double.IsFinite(ratio.Ratio) && ratio.Evidence.Contains("SameFamilyHistoricalMedian", StringComparison.Ordinal),
                "CPU budget estimate is derived from paired same-family anchors");
            Check(FamilyCanonicalMeasuredCost.CpuWorkerRatio("S.MerchantShopColorless", 32, false).Ratio ==
                FamilyCanonicalMeasuredCost.CpuWorkerRatio("S.MerchantShopColorless", 16, false).Ratio,
                "unmeasured larger budgets do not invent additional linear speedup");
            var leafyRequest = Request(Read("n-cost-v1/Leafy.json"));
            _ = FamilyExecutionCoordinator.CreateRegisteredFamilies(leafyRequest).Single(f => f.FamilyId == "N.Neow");
            Check(NeowWorkEstimate.Describe(NeowReplayPlan.Compile(leafyRequest.Model, false)).PoolVisits == 0,
                "direct-index Leafy does not acquire a whole transform-pool traversal cost");
            var source = FamilyCoarsePricing.Gpu("S", "Fixture", 1, 1024, new(false, false, 2048), "fixture")!;
            var full = source with { PublicTransportClass = "CompleteCanonicalAbi1", OutputAlreadyOrdered = true };
            Check(FamilyCoarsePricing.PublicMilliseconds(full, new(false, false, 2048), .5) == 2048d / 1e6,
                "an already complete wrapper does not pay output/submit twice");

            // Shared lane initialization lives outside the two Bones routes in mc_matches.
            var emptyPool = new RelicFamilyPool([], [], [], [], [], [], [], 1);
            var capsuleOnly = new RelicFamilyPlan(emptyPool, [], [], [], new byte[4], new byte[4], [],
                new int[4], new byte[4], 0, false);
            var metadata = new uint[58];
            metadata[3] = byte.MaxValue; metadata[7] = 3; metadata[25] = 15;
            metadata[38] = 40; metadata[39] = 39; metadata[48] = 2;
            var unpinned = new ModernCapsuleGpuPlan(metadata, GpuNumericalVariant.NativeFloat64, 40, true, true, false)
                { CapsuleOnly = true };
            var fixedMetadata = (uint[])metadata.Clone();
            fixedMetadata[3] = 1;
            double CapsuleCost(ModernCapsuleGpuPlan gpu) => RelicWorkEstimate.ModernCapsule(capsuleOnly, gpu,
                new(false, false, 65536))!.NanosecondsPerInput;
            Check(Math.Abs(CapsuleCost(unpinned) - CapsuleCost(unpinned with { Metadata = fixedMetadata }) - .05 * metadata[7]) < 1e-10,
                "unfixed Bones Capsule repeats outcome draws but shares initialized lane heads across orders");
            var integer = unpinned with { NumericalVariant = GpuNumericalVariant.IntegerRne };
            foreach (var variant in new[] { unpinned, integer })
            foreach (bool only in new[] { true, false })
            {
                string shader = (variant with { CapsuleOnly = only }).ShaderSource(64);
                int filter = shader.IndexOf("if (!mc_matches(root)) return;", StringComparison.Ordinal);
                int emit = shader.IndexOf("append_output(logical);", StringComparison.Ordinal);
                Check(filter > 0 && emit > filter && !shader.Contains("/*__RT2_RFULL_", StringComparison.Ordinal),
                    "ordinary shop reinitialization must not hide the modern capsule before emission");
            }
            Check(CapsuleCost(integer) > 0 &&
                RelicWorkEstimate.ModernCapsule(capsuleOnly, integer, new(true, true, 65536)) is null,
                "IntegerRne has an ordinary Capsule quote and does not advertise a private chain");

            CheckRelicCpuWork(Check);
            checks += FamilyWorkEstimateReplayChecks.Run();
            checks += FamilyWorkEstimateCombatPoolChecks.Run();
            checks += FamilyWorkEstimateWorldPoolChecks.Run();
            checks += FamilyComputationBoundaryChecks.Run();
            checks += FamilyComputationWrapperChecks.Run();

            // Actual Production session + JSON continuation, using the ordinary
            // multi-queue CPU choice. Cancellation is driven by received matches,
            // not a timing assumption, and bounded delivery forces a partial run.
            var merchant = RolltheSpire2.Core.Merchant.Beta111MerchantColorlessAuthority.From(context.Authority);
            var resumeQuery = SearchQuery.Empty with { MerchantColorlessSequenceConditions = [
                new(3, CombatRewardSequenceOrderMode.Unordered, MerchantColorlessSlot.Uncommon, [merchant.UncommonPool[0], null, null]),
                new(3, CombatRewardSequenceOrderMode.Unordered, MerchantColorlessSlot.Rare, [merchant.RarePool[0], null, null])] };
            var resumeRequest = SearchPreparationCompiler.Compile(SearchCompiler.Compile(resumeQuery, context),
                new("000000000000", 16384, int.MaxValue, 4)).Plan!;
            async Task<(Dictionary<string, string> Records, SearchContinuationSnapshot? Continuation, ulong Cursor)> Collect(
                SearchContinuationSnapshot? continuation, bool cancel)
            {
                // The production caller compiles the saved frontier into the
                // next request; the continuation owns pending/ACK, not StartSeed.
                var activeRequest = continuation is null ? resumeRequest : SearchPreparationCompiler.Compile(
                    SearchCompiler.Compile(resumeQuery, context), new(Beta110SeedCodec.FormatOrdinal(continuation.NextOrdinal),
                        16384 - (long)continuation.NextOrdinal, int.MaxValue, 4)).Plan!;
                var session = FamilyExecutionCoordinator.Start(activeRequest, queueCapacity: 2,
                    failOnPhysicalRecovery: true, gpuAvailable: false, continuation: continuation);
                var records = new Dictionary<string, string>(StringComparer.Ordinal);
                bool cancelled = false;
                void Drain()
                {
                    while (session.TryReadCandidate(out var candidate))
                        if (candidate is not null)
                        {
                            Check(candidate.SnapshotFingerprint == activeRequest.SnapshotFingerprint ||
                                candidate.SnapshotFingerprint.StartsWith(activeRequest.SnapshotFingerprint + "|", StringComparison.Ordinal),
                                "each delivered record retains its actual attempt/window identity");
                            string row = System.Text.Json.JsonSerializer.Serialize(new {
                                candidate.Seed, candidate.MatchEvidence, candidate.MatchedRouteIds, candidate.Witnesses,
                                candidate.ProfileId, candidate.CharacterKey, candidate.Ascension,
                                // Only the separately checked scan-window digest
                                // is normalized for comparison across attempts.
                                SnapshotFingerprint = resumeRequest.SnapshotFingerprint + candidate.SnapshotFingerprint[activeRequest.SnapshotFingerprint.Length..],
                                candidate.ValidationDisposition, candidate.ValidationIssue, candidate.ExecutionWarnings,
                                candidate.SupportScope, candidate.IsUnverified, candidate.IsUnfiltered }, ProductionSearchReplay.JsonOptions);
                            Check(records.TryAdd(candidate.Seed, row), "one session publishes each received record once");
                            session.AcknowledgeCandidate(candidate.Seed);
                            if (cancel && !cancelled && records.Count >= 8) { cancelled = true; session.Cancel(); }
                        }
                }
                try
                {
                    while (!session.Completion.IsCompleted) { Drain(); await Task.WhenAny(session.Completion, Task.Delay(1)); }
                    await session.Completion;
                    Drain();
                    Check(session.GetProgress().State != SearchRunState.Faulted, "real multi-queue session completes without physical recovery/fault");
                    return (records, session.CaptureContinuation(), session.GetSafeNextOrdinal());
                }
                finally { await session.DisposeAsync(); }
            }
            var uninterrupted = Collect(null, false).GetAwaiter().GetResult();
            var partial = Collect(null, true).GetAwaiter().GetResult();
            Check(partial.Records.Count >= 8 && partial.Records.Count < uninterrupted.Records.Count && partial.Continuation is { NextOrdinal: < 16384 },
                "cancelled real search retains a nonempty partial result set and continuation");
            string saved = System.Text.Json.JsonSerializer.Serialize(partial.Continuation, ProductionSearchReplay.JsonOptions);
            var restored = System.Text.Json.JsonSerializer.Deserialize<SearchContinuationSnapshot>(saved, ProductionSearchReplay.JsonOptions)!;
            var resumed = Collect(restored, false).GetAwaiter().GetResult();
            foreach (var row in resumed.Records) Check(partial.Records.TryAdd(row.Key, row.Value), "ACK survives JSON save/resume without duplicate delivery");
            Check(partial.Records.Count == uninterrupted.Records.Count && partial.Records.All(row =>
                uninterrupted.Records.TryGetValue(row.Key, out string? record) && record == row.Value) && resumed.Cursor == uninterrupted.Cursor,
                "JSON resume preserves complete semantic result fields, checked attempt identity and final safe frontier");
            Console.WriteLine($"FamilyWorkEstimate actualResumeRecords={uninterrupted.Records.Count};safeNext={resumed.Cursor};partialAckPreserved=true");
        }
        finally
        {
            SearchPerformanceProfileFoundation.ObserveGpuIdentity(old.GpuIdentity.Length == 0 ? "Unknown" : old.GpuIdentity,
                old.RenderingBackend.Length == 0 ? "unknown" : old.RenderingBackend);
        }
        Console.WriteLine($"FamilyWorkEstimate checks={checks};PASS");
        return 0;
    }

    private static void CheckRelicCpuWork(Action<bool, string> check)
    {
        // Shared ordinary bag, personal Shop, then a personal ordinary bag.
        // This order also exercises the successful ordinary -> Shop restart.
        var pool = new RelicFamilyPool([0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7], [0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1],
            [0, 4, 8], [4, 4, 3], [0, 1, 1], [1, 4, 1], [0, 2, 1], 4)
            { RngSemantics = RolltheSpire2.Compatibility.RngSemanticProfileId.Modern113 };
        var plan = new RelicFamilyPlan(pool, [], [], [new(3, 0, [1, 2, 3])], [0, 0, 0, 3], new byte[4],
            [], new int[4], new byte[4], 1, false);
        RelicCpuWorkEstimate Work(RelicFamilyPlan p)
        {
            var shop = RelicShopCpuPlan.TryCompile(p);
            return RelicCpuWorkEstimate.Describe(p, shop?.OrdinaryBucketCount ?? RelicCpuPlan.TryCompile(p)!.NextBucket,
                shop?.Bucket, null);
        }
        var modern = Work(plan);
        var old = Work(plan with { Pool = pool with { RngSemantics = RolltheSpire2.Compatibility.RngSemanticProfileId.Modern110 } });
        check(modern.ParentSteps == 2 && modern.ChildInitializations == 1 && old.ParentSteps == 3 && old.ChildInitializations == 0,
            "R charges one parent advance per modern skipped bucket and one fork at the observed Shop");
        check(modern.DirectShop && modern.ShopEntries == 0 && Math.Abs(modern.ShopDraws - (1 + .25 + 1d / 12)) < 1e-10,
            "R prices only the surviving direct draw positions for an all-sellable ordered Shop");
        var expanded = pool with { DenseRelicIds = [0, ..pool.DenseRelicIds], EntryFlags = [0, ..pool.EntryFlags],
            BucketOffsets = [0, 5, 9], BucketLengths = [5, 4, 3], MaxBucketLength = 5 };
        check(Work(plan with { Pool = expanded }) == modern &&
            Work(plan with { Pool = expanded with { RngSemantics = RolltheSpire2.Compatibility.RngSemanticProfileId.Modern110 } })
                .ParentSteps == old.ParentSteps + 1,
            "an extra item in a skipped bag costs a parent step only in the old continuous stream");
        var swapped = plan with { ShopPredicates = [new(3, 0, [1, 4, 3])] };
        check(swapped.CompileOrderedShopDraws()!.SequenceEqual(new[] { 0, 0, 0 }),
            "earlier required Shop tails relocate the later required identities");
        check((swapped with { ShopPredicates = [new(3, 0, [1, 4, ushort.MaxValue])] }).CompileOrderedShopDraws()!
                .SequenceEqual(new[] { 0, 0 }), "trailing wildcard shops need no observation");
        var selective = plan with { Pool = pool with { EntryFlags = [0, 0, 0, 0, 1, 1, 1, 0, 1, 1, 1] } };
        var gated = RelicShopCpuPlan.TryCompile(selective)!;
        var gatedWork = RelicCpuWorkEstimate.Describe(selective, gated.OrdinaryBucketCount, gated.Bucket, null,
            gated.FirstRawRejectProbability);
        var genericWork = Work(selective);
        check(gated.FirstRawRejectProbability == .5 && gatedWork.FirstRawChecks == 1 && gatedWork.ShopEntries == 2 &&
            Math.Abs(gatedWork.ShopDraws - (genericWork.ShopDraws - .5)) < 1e-10 &&
            Math.Abs(gatedWork.Probes - (genericWork.Probes - .5)) < 1e-10,
            "an ineligible Shop entry retains first-raw rejection and the filtered permutation");
        check(RelicShopCpuPlan.TryCompile(plan with { Pool = pool with {
                RngSemantics = RolltheSpire2.Compatibility.RngSemanticProfileId.Modern110 } })!.FirstRawRejectProbability == 0 &&
            RelicShopCpuPlan.TryCompile(plan with { ShopPredicates = [new(3, 0, [ushort.MaxValue, 1, 2])] })!
                .FirstRawRejectProbability == 0, "old and unspecified-first Shop execution retain their ordinary path");
        var widePrefix = Work(plan with { ShopPredicates = [new(3, 0, [ushort.MaxValue, 1, 2])] });
        var unordered = Work(plan with { ShopPredicates = [new(3, 1, [1, 2, 3])] });
        var masked = Work(plan with { Pool = pool with { EntryFlags = [0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1] },
            ShopPredicates = [new(2, 0, [2, 3])], PositiveDepthByLane = [0, 0, 0, 2] });
        check(widePrefix.ShopDraws == 2.25 && unordered.ShopDraws == 3 && masked.ShopDraws > modern.ShopDraws,
            "R respects holes, late unordered matching and ineligible draws");
        var mixed = Work(plan with { Predicates = [new(0, 0, 1, 0, 1, 0, 0, 0, 0)], PredicateTargetIndexes = [0],
            PositiveDepthByLane = [1, 0, 0, 3], TrackedCountsByLane = [1, 0, 0, 0], TrackedInitialPositions = [0],
            LastRequiredBucket = 2 });
        check(mixed.ParentSteps == 5 && mixed.ChildInitializations == 2 && mixed.ActiveShuffleSteps == 2 &&
            mixed.PositionUpdates == 2, "R charges the actual tracked child and restarts for an earlier Shop");
        var ordinary = Work(plan with { Predicates = [new(0, 0, 1, 0, 1, 0, 0, 0, 0)], PredicateTargetIndexes = [0],
            ShopPredicates = [], PositiveDepthByLane = [1, 0, 0, 0], TrackedCountsByLane = [1, 0, 0, 0],
            TrackedInitialPositions = [0], LastRequiredBucket = 2 });
        check(ordinary.ParentSteps == 3 && Math.Abs(ordinary.MaskDraws - (1 + 2d / 3)) < 1e-10 && ordinary.ShopEntries == 0,
            "ordinary tracked CPU work skips the unobserved Shop in one parent step");
        var sparse = modern.Quote(new(true, false, 65536), 1)!;
        var dense = modern.Quote(new(false, false, 65536), 1)!;
        check(sparse.NanosecondsPerInput > dense.NanosecondsPerInput && FamilyCoarsePricing.IsEstimate(dense),
            "R compact roots reconstruct each ordinal and the historical anchor remains an estimate");
    }
}
