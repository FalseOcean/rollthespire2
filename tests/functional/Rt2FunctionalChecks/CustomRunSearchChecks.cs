using System.Text.Json;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class CustomRunSearchChecks
{
    internal static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("CustomRunSearch", "0.114.0");
        const string seed = "4CP88N3L2EHD";
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed);
        var query = SearchQuery.Empty with {
            CustomRun = new("Standard", [new("VINTAGE"), new("BIG_GAME_HUNTER")]),
            StandardMaps = [new(1, StandardMapMetric.ReachableMaxElite, StandardMapComparison.AtLeast, 1)]
        };
        var draft = new WorkbenchSearchDraft(BaseGameModelKeys.Characters.Silent, 0, query,
            AncientOptionConditionProfile.BroadDefault) { UseFullUnlocks = true };
        PreparedSearch Prepare(WorkbenchSearchDraft source)
        {
            var result = SearchPreparationCompiler.Compile(source.Compile(runtime, out _), new(seed, 1, 1, 1));
            return result.Plan ?? throw new InvalidOperationException("custom search admission: " + result.Issue);
        }
        WorkbenchSearchDraft Potion(CombatPotionSlotRequirement requirement) => draft with { Query = query with {
            CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new(requirement, null)])
        } };
        var positive = Potion(CombatPotionSlotRequirement.DropAny);
        var negative = Potion(CombatPotionSlotRequirement.NoDrop);
        var a = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(positive).Model, input);
        var b = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(negative).Model, input);
        if (b.IsMatch) (a, b, positive) = (b, a, negative);
        Check(a.IsMatch && b.Evaluation.Disposition == SearchDisposition.NoMatch,
            $"complementary potion targets: {a.Evaluation.Disposition} {a.FailureCode} / {b.Evaluation.Disposition} {b.FailureCode}");
        var first = a.Evaluation.Evidence.Single(e => e.Code == "CustomRun.CombatReward" && e.Ordinal == 1);
        var relic = first.OrderedOptionKeys!.Single(k => k.Category == "RELIC");
        var combined = positive with { Query = positive.Query with {
            CombatRelicRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [relic])
        } };
        var json = SearchPresetStore.CreateJsonOptions();
        var restored = JsonSerializer.Deserialize<WorkbenchSearchDraft>(JsonSerializer.Serialize(combined, json), json)!;
        var plan = Prepare(restored);
        var active = restored.ForNewSearch();
        var mapOnly = Prepare(active);
        var mapHit = ProductionExactSearchEvaluator.EvaluateCandidate(mapOnly.Model, input);
        Check(mapHit.IsMatch && mapHit.Evaluation.Evidence.Any(e => e.Code.StartsWith("StandardActMap.")) &&
            mapHit.Evaluation.Evidence.All(e => e.Code != "CustomRun.CombatReward") &&
            active.Query.CombatRelicRewards is null && active.Query.CombatPotionRewards is null &&
            mapOnly.Model.CompiledSearch.SemanticFingerprint != plan.Model.CompiledSearch.SemanticFingerprint,
            "new hunter search evaluates the modified map while the archived reward request keeps a separate identity");
        var eventAndRewards = restored with { Query = restored.Query with {
            FirstActUnknownEventPrefixCount = 1, CombatCardExclusion = new(3, [new("CARD", "ACROBATICS")]) } };
        var eventOnly = eventAndRewards.ForNewSearch();
        var eventReference = draft with { Query = query with { FirstActUnknownEventPrefixCount = 1 } };
        Check(eventOnly.Query.CombatCardExclusion == null && Prepare(eventOnly).Model.CompiledSearch.SemanticFingerprint ==
            Prepare(eventReference).Model.CompiledSearch.SemanticFingerprint,
            "the first question-mark event and map use the same plan as authoring both without any reward filters");
        Check(plan.Model.CompiledSearch.SemanticFingerprint == Prepare(combined).Model.CompiledSearch.SemanticFingerprint,
            "saved query restored the same map, relic, potion and configuration");
        Check(a.Evaluation.Evidence.Any(e => e.Code.StartsWith("StandardActMap.")), "map evidence retained with battle evidence");
        var session = FamilyExecutionCoordinator.Start(plan, gpuAvailable: false);
        SearchContinuationSnapshot checkpoint;
        try
        {
            session.Completion.GetAwaiter().GetResult();
            Check(session.TryReadCandidate(out var hit) && hit?.Evaluation.Disposition == SearchDisposition.Match &&
                hit.Seed == seed, "player search delivery: " + session.GetProgress().FailureCode);
            checkpoint = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(session.CaptureContinuation()))!;
        }
        finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var changed = Prepare(restored with { Query = restored.Query with { CustomRun = new("Standard", [new("VINTAGE")]) } });
        bool UsesStandardMap(PreparedSearch prepared) => FamilyExecutionCoordinator.CreateRegisteredFamilies(prepared, gpuAvailable: false)
            .Any(f => f.FamilyId == StandardMapFamily.Id);
        Check(!UsesStandardMap(plan) && UsesStandardMap(changed), "map fast filter requires ordinary map generation");
        var flight = Prepare(restored with { Query = restored.Query with { CustomRun = new("Standard", [new("VINTAGE"), new("FLIGHT")]) } });
        Check(!UsesStandardMap(flight), "ordinary route filter cannot reject a legal flight across printed paths");
        Check(SearchContinuationIdentity.For(changed) != checkpoint.ContinuationFingerprint, "mode changes separate cursor histories");
        var resume = FamilyExecutionCoordinator.Start(Prepare(restored), gpuAvailable: false, continuation: checkpoint);
        try
        {
            resume.Completion.GetAwaiter().GetResult();
            Check(resume.TryReadCandidate(out var again) && again!.Seed == seed && !resume.TryReadCandidate(out _),
                "saved custom query delivers the unacknowledged result once");
            resume.AcknowledgeCandidate(seed);
            Check(resume.CaptureContinuation()!.UnreceivedOrdinals!.Count == 0, "receipt clears the delivery obligation");
        }
        finally { resume.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        // These opening and first-battle cards were read from native RewardsSet for this seed.
        var roster = new[] { BaseGameModelKeys.Characters.Ironclad, BaseGameModelKeys.Characters.Silent };
        ModelKey[] opening = [new("CARD", "FIGHT_ME"), new("CARD", "SNAKEBITE")];
        ModelKey[] rewards = [new("CARD", "BREAKTHROUGH"), new("CARD", "ACROBATICS")];
        var both = draft with { Character = roster[0], Mode = RolltheSpire2.Core.World.Snapshots.WorldGameMode.Multiplayer,
            Version = 4, GameVersion = runtime.Detection.NormalizedVersion, Profile = runtime.Profile.ProfileId,
            Players = roster.Select((role, i) => new WorkbenchPlayerDraft(i, role,
                MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable(), "AssumedFullyUnlocked")).ToArray(),
            Query = query with { CustomRun = new("Standard", [new("DRAFT"), new("SPECIALIZED"), new("ALL_STAR"),
                new("CHARACTER_CARDS", "DEFECT"), new("HOARDER"), new("BIG_GAME_HUNTER")]),
                Players = roster.Select((role, i) => new PlayerOfferQuery(i, ModelKeySetFilter.Empty) {
                    Conditions = SearchQuery.Empty with { CustomOpeningCardGoals = [new("SPECIALIZED", false, [new(opening[i], 15)])],
                        CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[i]]) }
                }).ToArray() } };
        CheckOpeningCpuTwins(both, Prepare, input);
        var joint = ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(both).Model, input);
        var shelf = SearchQuery.Empty with { RelicShopSequenceConditions =
            [new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("RELIC", "BELT_BUCKLE")])] };
        var partyShelf = both with { Query = SearchQuery.Empty with { Players = roster.Select((_, i) =>
            new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = shelf }).ToArray() } };
        foreach (var source in new[] { draft with { Query = shelf }, partyShelf })
        {
            var ordinary = Prepare(source);
            var emptyLobby = Prepare(source with { Query = source.Query with { CustomRun = new("Standard", []) } });
            foreach (bool gpu in new[] { false, true })
            {
                string[] Filters(PreparedSearch request) => FamilyExecutionCoordinator.CreateRegisteredFamilies(request, gpu, true)
                    .Select(body => body.ConditionPerformance.PhysicalImplementationRevision).ToArray();
                var baseline = Filters(ordinary);
                Check(baseline.Length > 0 && baseline.SequenceEqual(Filters(emptyLobby)),
                    "empty Standard lobby retains the ordinary solo and party shelf filters");
            }
            Check(emptyLobby.Model.CompiledSearch.Context.Authority.WorldAuthority?.Beta109Generation?.CustomRunSkipsDiscovery == true,
                "an ordinary filter uses the observed lobby's boss discovery rules");
        }
        var prefix = shelf with { FirstActUnknownEventPrefixCount = 1, CustomRun = new("Standard", []) };
        var prefixBase = Prepare(draft with { Query = prefix }).Model.CompiledSearch.Context;
        foreach (int? runs in new int?[] { null, 0, 1 })
        {
            var world = prefixBase.Authority.WorldAuthority! with { EncounterNumberOfRuns = runs };
            var compiled = SearchCompiler.Compile(prefix, prefixBase with { Authority = prefixBase.Authority.WithWorldAuthority(world) });
            var request = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1)).Plan!;
            Check((InitialRoomsPlan.TryCompileUnknown(request.Model) != null) == (runs > 0) &&
                FamilyExecutionCoordinator.CreateRegisteredFamilies(request, false).Any(f => f.FamilyId == RelicFamily.Id),
                "first-run uncertainty affects only the ordinary question-room prefilter");
        }
        CheckModifiedFilters(draft, Prepare, runtime.Profile);
        CheckOpeningCpuSelection(draft, Prepare, input);
        var mixedParty = both.ForNewSearch();
        mixedParty = mixedParty with { Query = mixedParty.Query with { Players = mixedParty.Query.Players.Select(p => p with
            { Conditions = p.Conditions with { RelicShopSequenceConditions = shelf.RelicShopSequenceConditions } }).ToArray() } };
        var mixedRequest = Prepare(mixedParty);
        var mixedBodies = FamilyExecutionCoordinator.CreateRegisteredFamilies(mixedRequest, true, true);
        foreach (var (hasDevice, hasInt64) in new[] { (false, false), (true, false) })
        {
            var openingCpu = FamilyExecutionCoordinator.CreateRegisteredFamilies(mixedRequest, hasDevice, true, hasInt64)
                .Single(body => body.FamilyId == CustomOpeningCardFilter.Id);
            Check(!openingCpu.UsesGpu && openingCpu.SmallTailCpuMatcher!(input.RootHash),
                "Custom opening CPU preserves both native Specialized awards after Draft without an Int64 device");
            foreach (ulong ordinal in Enumerable.Range(0, 32).Select(i => (ulong)i))
            {
                var sample = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, Beta110SeedCodec.FormatOrdinal(ordinal));
                var expected = mixedRequest.Model.CompiledSearch.Context.Party!.Players.All(seat =>
                    CustomOpeningSearch.ForSeat(seat, both.Query.Players[seat.PlayerSlotIndex].Conditions with { CombatCardRewards = null },
                        both.Query.CustomRun!, sample, true, default).Disposition == SearchDisposition.Match);
                Check(openingCpu.SmallTailCpuMatcher!(sample.RootHash) == expected, "CPU seat rewards match isolated opening replay");
            }
        }
        var specializedPass = mixedBodies.Single(f => f.FamilyId == CustomOpeningCardFilter.Id)
            .ResolveSurvival(new HashSet<string>()).SurvivalProbability;
        double expectedPass = 1;
        foreach (var seat in mixedRequest.Model.CompiledSearch.Context.Party!.Players)
        {
            var pool = CustomOpeningSearch.PrepareFilterPools(seat, mixedRequest.Model.CompiledSearch.Context.AppliedCustomRun!)
                .Single(a => a.Source == "SPECIALIZED").Pool;
            expectedPass /= pool.Length;
        }
        Check(specializedPass is > 0 && Math.Abs(specializedPass.Value - expectedPass) < 1e-12,
            "each seat draws its Specialized identity once before Hoarder's copies");
        var uniformPool = CustomOpeningSearch.PrepareFilterPools(mixedRequest.Model.CompiledSearch.Context.Party!.Players[0],
            mixedRequest.Model.CompiledSearch.Context.AppliedCustomRun!).Single(a => a.Source == "SPECIALIZED").Pool;
        var rare = uniformPool.First(c => c.Rarity == RolltheSpire2.Core.Effects.Snapshots.EffectCardRarity.Rare);
        var common = uniformPool.First(c => c.Rarity == RolltheSpire2.Core.Effects.Snapshots.EffectCardRarity.Common);
        double Tiny(params CustomOpeningCardGoal[] goals) => CustomOpeningProbability.Awards([rare, common], 2, 3, goals);
        Check(Tiny(new CustomOpeningCardGoal("ALL_STAR", false, [new(rare.CardKey, 3)], MinimumRare: 3)) == .75 &&
            Tiny(new CustomOpeningCardGoal("ALL_STAR", false, [new(common.CardKey, 3)], MinimumRare: 3)) == .5 &&
            Tiny(new CustomOpeningCardGoal("ALL_STAR", false, [new(rare.CardKey, 4)], MinimumRare: 3)) == .25,
            "overlapping rare totals, distinct awards and copy minima match enumeration of four outcomes");
        var openingOnly = both.Query with { StandardMaps = [], Players = both.Query.Players.Select(p => p with
            { Conditions = SearchQuery.Empty with { CustomOpeningCardGoals = p.Conditions.CustomOpeningCardGoals } }).ToArray() };
        var partyOpening = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(
            Prepare(both with { Query = openingOnly }).Model.CompiledSearch));
        Check(partyOpening.Probability is { } pair && Math.Abs(pair - expectedPass) < 1e-12,
            "two seats with Specialized and Hoarder pay only for each distinct original card: " + partyOpening.EvidenceCode);
        var shopAndOpening = openingOnly with { Players = openingOnly.Players.Select(p => p with {
            Conditions = p.Conditions with { RelicShopSequenceConditions = shelf.RelicShopSequenceConditions } }).ToArray() };
        double? PartyTotal(SearchQuery q) => JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(
            Prepare(both with { Query = q }).Model.CompiledSearch)).Probability;
        double? shopOnly = PartyTotal(shopAndOpening with { Players = shopAndOpening.Players.Select(p => p with {
            Conditions = p.Conditions with { CustomOpeningCardGoals = null } }).ToArray() });
        Check(shopOnly is > 0 and < 1 && PartyTotal(shopAndOpening) is { } joined && Math.Abs(joined - expectedPass * shopOnly.Value) < 1e-12,
            "custom opening awards combine with the two personal shop-exclusive bags at their declared lobby settings");
        var soloContext = (draft with { Query = SearchQuery.Empty }).Compile(runtime, out _).Context;
        double? Total(SearchQuery q) => JointSelectivityEstimator.EstimateQuery(
            SearchSelectivityInput.From(SearchCompiler.Compile(q, soloContext))).Probability;
        double? Ordinary(params MerchantRelicCondition[] rows) => Total(SearchQuery.Empty with { MerchantRelicConditions = rows });
        ModelKey marbles = new("RELIC", "BAG_OF_MARBLES"), tea = new("RELIC", "VENERABLE_TEA_SET"), pantograph = new("RELIC", "PANTOGRAPH");
        var firstShop = Ordinary(new MerchantRelicCondition(1, 1, marbles));
        var wideShop = Ordinary(new MerchantRelicCondition(1, 3, marbles));
        var narrowShop = Ordinary(new(1,3,marbles),new(1,3,tea),new(1,3,pantograph));
        Check(firstShop is > 0 && wideShop > firstShop && narrowShop is > 0 && narrowShop < wideShop,
            $"native ordinary shop windows: first={firstShop}, wide={wideShop}, narrow={narrowShop}");
        var mapQuery = SearchQuery.Empty with { StandardMaps = [new(1, StandardMapMetric.GuaranteedRest, StandardMapComparison.AtLeast, 2)] };
        Check(Total(mapQuery) == 8805d / 49152, "current layout uses the paired solo A0 corpus");
        var mapAndShop = SearchCompiler.Compile(mapQuery with { MerchantRelicConditions = [new(1,1,marbles)] }, soloContext);
        var mapFull = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(mapAndShop));
        Check(mapFull.Probability is { } mapWithShop && Math.Abs(mapWithShop - firstShop!.Value * 8805d / 49152) < 1e-12,
            "modern paired map probability combines once with the normal shop");
        var drawn = SearchCompiler.Compile(mapAndShop.NormalizedQuery with { StandardMaps = [],
            StandardMapRoutes = [new(1, [new([StandardMapRoomType.Elite]), new([StandardMapRoomType.Shop])])] }, soloContext);
        var partial = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(drawn));
        Check(partial.Probability == null && PartialQueryProbability.Estimate(drawn, partial) == firstShop,
            "an unmodeled drawn route preserves the normal shop probability");
        var shops = Total(mapAndShop.NormalizedQuery with { StandardMaps = [],
            StandardMapRoutes = [new(2, [new(Enumerable.Repeat(StandardMapRoomType.Shop, 3).ToArray())])] });
        Check(shops is { } p && Math.Abs(p - firstShop!.Value * 5574 / 49152) < 1e-12,
            "three drawn shops are a map observation independent of the first inventory");
        int observed = 0;
        for (int i = 0; i < 4096; i++)
        {
            var root = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, Beta110SeedCodec.FormatOrdinal((ulong)i));
            var roll = MerchantRelicQueryEvaluator.Evaluate([new(1,1,marbles)], soloContext.Authority, root.RootHash);
            Check(roll.Disposition is SearchDisposition.Match or SearchDisposition.NoMatch, "ordinary shop replay fully resolved");
            if (roll.Disposition == SearchDisposition.Match) observed++;
        }
        Check(Math.Abs(observed - 4096 * firstShop!.Value) < 5 * Math.Sqrt(4096 * firstShop.Value * (1 - firstShop.Value)),
            "ordinary first shelf frequency agrees with native-context replay");
        Console.WriteLine($"CURRENT_PROBABILITY shop1={firstShop:R} observed={observed}/4096 shop1to3={wideShop:R} threeTargets={narrowShop:R} specializedParty={partyOpening.Probability:R}");
        Check(mixedBodies.Single(f => f.FamilyId == CustomOpeningCardFilter.Id).Preparation.EffectiveObligations
            .Where(c => c.Domain == CustomOpeningCardFilter.Domain("SPECIALIZED")).Select(c => c.PlayerSlot)
            .Order().SequenceEqual(new int?[] { 0, 1 }),
            "the opening-card filter retains both seats' Specialized minima after the earlier Draft");
        Check(mixedBodies.Single(f => f.FamilyId == RelicFamily.Id).Preparation.EffectiveObligations
            .Select(c => c.PlayerSlot).Order().SequenceEqual(new int?[] { 0, 1 }),
            "both original seats retain an independent shop relic filter with custom opening goals");
        var activeParty = both.ForNewSearch();
        var legacy = both with { Query = both.Query with { Players = both.Query.Players.Select(p => p with
            { Conditions = p.Conditions with { CustomOpeningCardGoals = [..p.Conditions.CustomOpeningCardGoals!,
                new(null, false, [new(opening[p.Slot], 1000)])] } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(legacy).Model, input).Evaluation.Disposition == SearchDisposition.NoMatch &&
            Prepare(legacy.ForNewSearch()).Model.CompiledSearch.SemanticFingerprint == Prepare(activeParty).Model.CompiledSearch.SemanticFingerprint,
            "archived combined targets still reject a mismatch; a new search uses only the two source-specific requests");
        Check(activeParty.Query.Players.All(p => p.Conditions.CombatCardRewards == null &&
                p.Conditions.CustomOpeningCardGoals is { Length: 1 }) &&
            ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(activeParty).Model, input).IsMatch &&
            both.Query.Players.All(p => p.Conditions.CombatCardRewards != null),
            "new hunter party search retains both seat-specific opening goals and the shared map");
        Check(joint.IsMatch, "two seats with different opening and battle cards, one shared map: " + joint.FailureCode);
        var shared = SharedSearchConditions.From(both).ToDraft().BindPresetIntent(runtime, _ =>
            (MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable(), "AssumedFullyUnlocked"));
        var sharedPlan = Prepare(shared);
        Check(sharedPlan.Model.CompiledSearch.SemanticFingerprint == Prepare(both).Model.CompiledSearch.SemanticFingerprint &&
            ProductionExactSearchEvaluator.EvaluateCandidate(sharedPlan.Model, input).IsMatch, "shared preset reproduces opening, map and battle");
        var partySession = FamilyExecutionCoordinator.Start(sharedPlan, gpuAvailable: false);
        try
        {
            partySession.Completion.GetAwaiter().GetResult();
            if (!partySession.TryReadCandidate(out var hit) || hit is null) throw new InvalidOperationException("missing party result");
            var row = SearchResultProjection.FromCandidate(hit, "custom-opening");
            var bookmark = SeedLibraryResultProvenance.From(row, null);
            var saved = JsonSerializer.Deserialize<SeedLibraryResultProvenance>(JsonSerializer.Serialize(bookmark, json), json)!;
            var awards = saved.CustomOpening ?? throw new InvalidOperationException("lost opening choices");
            foreach (int seat in new[] { 1, 2 })
            {
                var rounds = awards.Where(group => group.Seat == seat && group.Source == "DRAFT").ToArray();
                Check(rounds.Length == 10 && rounds.All(group => group.Offered is { Length: 3 } &&
                    group.Taken.Length == 3 && group.Taken.Distinct().Count() == 1 && group.Offered.Contains(group.Taken[0])),
                    "one legal choice, tripled by Hoarder, in every saved Draft round");
                Check(awards.Single(group => group.Seat == seat && group.Source == "SPECIALIZED").Taken
                    .SequenceEqual(Enumerable.Repeat(opening[seat - 1].Entry, 15)), "both saved seat-specific Specialized awards");
            }
            var detail = new Godot.VBoxContainer();
            try
            {
                var text = RolltheSpire2.Presentation.Localization.JsonUiTextProvider.CreateUi13("en");
                RolltheSpire2.Ui.Components.SearchResultValidationDisplay.AddReason(detail, saved, RolltheSpire2.Ui.Theme.WorkspacePalette.MainPanel, text);
                var button = detail.GetChildren().OfType<Godot.Button>().Single(b => b.Text == text.Get("query.custom.opening_result"));
                button.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                Check(detail.GetChildren().OfType<Godot.Label>().Any(l => l.Visible && l.Text.Contains("Round 10") &&
                    l.Text.Contains("P2") && l.Text.Contains("×15")), "the collapsed per-seat opening can be read from the saved favorite");
            }
            finally { detail.Free(); }
        }
        finally { partySession.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var wrong = both with { Query = both.Query with { Players = both.Query.Players.Select(p => p.Slot == 0 ? p :
            p with { Conditions = p.Conditions with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[0]]) } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(wrong).Model, input).Evaluation.Disposition == SearchDisposition.NoMatch,
            "P1's card cannot satisfy P2");
        var stale = SearchPreparationCompiler.Compile((combined with { Query = combined.Query with {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [rewards[0]]) } }).Compile(runtime, out _), new(seed, 1, 1, 1));
        Check(!stale.Success && stale.Issue.Contains("VintageReplacesCards"), "stale positive card requirement rejected before scanning");
        CombatCardExclusionSearchCondition AnyOffered(params ModelKey[] cards) =>
            new(1, cards) { Mode = CombatCardCollectionMode.AnyOffered };
        var vintage = combined with { Query = combined.Query with {
            CustomRun = new("Standard", [new("VINTAGE")]), CombatCardExclusion = AnyOffered(rewards[0]) } };
        var replaced = SearchPreparationCompiler.Compile(vintage.ForNewSearch().Compile(runtime, out _), new(seed, 1, 1, 1));
        Check(!replaced.Success && replaced.Issue.Contains("VintageReplacesCards"),
            "no card in the original generated group is visible after Vintage");
        foreach (var mode in new[] { CombatCardCollectionMode.Blacklist, CombatCardCollectionMode.Whitelist })
        {
            var vacuous = vintage with { Query = vintage.Query with {
                CombatCardExclusion = vintage.Query.CombatCardExclusion! with { Mode = mode } } };
            Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(vacuous).Model, input).IsMatch,
                "no visible Vintage offers continue to satisfy " + mode);
        }
        var missing = new ModelKey("CARD", "RT2_MISSING_OFFER");
        var offered = both with { Query = both.Query with { StandardMaps = [],
            CustomRun = new("Standard", both.Query.CustomRun!.Modifiers.Where(m => m.Id != "BIG_GAME_HUNTER").ToArray()),
            Players = both.Query.Players.Select(p => p with { Conditions = p.Conditions with {
                CombatCardRewards = null, CombatCardExclusion = AnyOffered(rewards[p.Slot], missing) } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(offered.ForNewSearch()).Model, input).IsMatch,
            "both seats keep their actual first offer alongside a missing identity and custom opening goals");
        var wrongSeat = offered with { Query = offered.Query with { Players = offered.Query.Players.Select(p => p.Slot == 0 ? p :
            p with { Conditions = p.Conditions with { CombatCardExclusion = AnyOffered(rewards[0]) } }).ToArray() } };
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(Prepare(wrongSeat).Model, input).Evaluation.Disposition == SearchDisposition.NoMatch,
            "a custom P2 collection cannot claim the actual P1 offer");
        Console.WriteLine($"CUSTOM_RUN_SEARCH_PASS seed={seed}; firstRelic={relic}; potion={positive.Query.CombatPotionRewards!.Slots[0].Requirement}; map=Act1ReachableElite; party={opening[0]}+{rewards[0]}/{opening[1]}+{rewards[1]}; sharedPreset=true");
        return 0;
    }

    private static void CheckOpeningCpuTwins(WorkbenchSearchDraft partyDraft, Func<WorkbenchSearchDraft, PreparedSearch> prepare,
        TrustedRootHashInput input)
    {
        var twins = partyDraft with { Players = partyDraft.Players!.Select(p => p with { Character = partyDraft.Character }).ToArray() };
        var party = prepare(twins).Model.CompiledSearch.Context.Party!;
        var config = twins.Query.CustomRun!;
        var awards = party.Players.Select(seat =>
        {
            var groups = CustomOpeningSearch.Preview(seat, config, input, true).Groups;
            return new[] { "SPECIALIZED", "ALL_STAR" }.Select(source =>
            {
                var group = groups.First(g => g.Source == source);
                return new CustomOpeningCardGoal(source, false, [new(group.Cards[0].Key, group.Copies)]);
            }).ToArray();
        }).ToArray();
        Check(awards[0][0].Cards[0].Card != awards[1][0].Cards[0].Card, "the same character draws different native Specialized identities by seat");
        foreach (bool swap in new[] { false, true })
        {
            var query = SearchQuery.Empty with { CustomRun = config, Players = twins.Query.Players.Select(p => p with {
                Conditions = SearchQuery.Empty with { CustomOpeningCardGoals = awards[swap ? 1 - p.Slot : p.Slot] } }).ToArray() };
            var request = prepare(twins with { Query = query });
            var cpu = FamilyExecutionCoordinator.CreateRegisteredFamilies(request, false).Single(b => b.FamilyId == CustomOpeningCardFilter.Id);
            Check(cpu.SmallTailCpuMatcher!(input.RootHash) == !swap &&
                ProductionExactSearchEvaluator.EvaluateCandidate(request.Model, input).IsMatch == !swap,
                "both identical characters retain the Specialized and All Star awards on their own reward streams");
        }
    }

    private static void CheckOpeningCpuSelection(WorkbenchSearchDraft draft, Func<WorkbenchSearchDraft, PreparedSearch> prepare,
        TrustedRootHashInput input)
    {
        foreach (string source in new[] { "DRAFT", "SEALED_DECK" })
        {
            var config = new CustomRunSearchConfig("Standard", [new(source)]);
            var opening = draft with { Query = SearchQuery.Empty with { CustomRun = config,
                CustomOpeningCardGoals = [new(source, false, [], MinimumRare: 1)] } };
            var authority = prepare(opening).Model.Authority;
            var groups = CustomOpeningSearch.Preview(authority, config, input, true).Groups;
            // Take a reachable set of ten. Duplicate identities need as many different Draft rounds as their count.
            var picked = groups.SelectMany(g => g.Cards.Take(g.Picks)).ToArray();
            Check(picked.Length == 10, source + " native opening draw count");
            var goals = picked.GroupBy(c => c.Key).Select(g => new CustomOpeningCardMinimum(g.Key, g.Count())).ToArray();
            var query = opening.Query with { CustomOpeningCardGoals = [new(source, false, goals)] };
            var model = prepare(opening with { Query = query });
            var filter = FamilyExecutionCoordinator.CreateRegisteredFamilies(model, false).Single(b => b.FamilyId == CustomOpeningCardFilter.Id);
            var matches = filter.SmallTailCpuMatcher!;
            Check(matches(input.RootHash), source + " resolves a positive ten-pick assignment");
            if (source == "DRAFT")
            {
                foreach (var sample in new[] { input, TrustedRootHashInput.FromCanonicalSeed(
                    RolltheSpire2.Compatibility.Beta111Profile.Instance, "000000000002") })
                {
                    var offers = CustomOpeningSearch.Preview(authority, config, sample, true).Groups;
                    var target = offers[0].Cards[1].Key;
                    foreach (bool displayed in new[] { false, true })
                    {
                        var one = query with { CustomOpeningCardGoals = [new(source, displayed, [new(target, 1)])] };
                        var check = CustomOpeningSearch.ForSeat(authority, one, config, sample, true, default);
                        var evidence = check.Evidence.Where(e => e.Code == "CustomRun.OpeningGroup").ToArray();
                        Check(check.Disposition == SearchDisposition.Match && evidence.Length == offers.Count,
                            "Draft returns a witness for every round on both seeds");
                        for (int i = 0; i < offers.Count; i++)
                        {
                            var offered = offers[i].Cards;
                            var expectedPick = i == 0 && !displayed ? target : offered[0].Key;
                            Check(evidence[i].OrderedOptionKeys!.SequenceEqual(offered.Select(c => c.Key)) &&
                                evidence[i].AcquisitionOrder!.SequenceEqual([expectedPick]),
                                "Draft preserves the ordered offer and the first legal pick after the acquisition is satisfied");
                        }
                    }
                }
            }
            foreach (ulong ordinal in Enumerable.Range(0, 48).Select(i => (ulong)i))
            {
                var sample = TrustedRootHashInput.FromCanonicalSeed(RolltheSpire2.Compatibility.Beta111Profile.Instance,
                    Beta110SeedCodec.FormatOrdinal(ordinal));
                bool exact = CustomOpeningSearch.ForSeat(authority, query, config, sample, true, default).Disposition == SearchDisposition.Match;
                Check(matches(sample.RootHash) == exact, source + " full legal assignment agrees with opening replay");
            }
        }
    }

    private static void CheckModifiedFilters(WorkbenchSearchDraft draft, Func<WorkbenchSearchDraft, PreparedSearch> prepare,
        RolltheSpire2.Compatibility.IRuntimeProfile profile)
    {
        const string knownShop = "000000000020";
        var input = TrustedRootHashInput.FromCanonicalSeed(profile, knownShop);
        var deadly = SearchQuery.Empty with
        {
            CustomRun = new("Standard", [new("DEADLY_EVENTS")]),
            MerchantRelicConditions = [
                new(2, 2, new("RELIC", "BOOK_OF_FIVE_RINGS")),
                new(2, 2, new("RELIC", "CAPTAINS_WHEEL"))],
            RelicShopSequenceConditions = [new(3, CombatRewardSequenceOrderMode.Ordered,
                [null, new ModelKey("RELIC", "SCREAMING_FLAGON"), null])]
        };
        var ironclad = draft with { Character = BaseGameModelKeys.Characters.Ironclad, Ascension = 10, Query = deadly };
        var shop = prepare(ironclad);
        var registered = FamilyExecutionCoordinator.CreateRegisteredFamilies(shop, true, true);
        Check(registered.Any(f => f.FamilyId == RelicFamily.Id && f.UsesGpu) &&
            registered.Any(f => f.FamilyId == MerchantRelicCondition.Domain && f.UsesGpu),
            "Deadly Events independently prepares ordinary and dedicated merchant stock on GPU");
        Check(NormalMerchantShelfPlan.TryCompile(shop.Model, out var shelfPlan, out _) &&
            shelfPlan!.Reference(input.RootHash) && ProductionExactSearchEvaluator.EvaluateCandidate(shop.Model, input).IsMatch &&
            ProductionExactSearchEvaluator.EvaluateCandidate(prepare(ironclad with { Query = deadly with { CustomRun = null } }).Model, input)
                .Evaluation.Disposition == SearchDisposition.NoMatch,
            "native second-merchant positive survives the post-shuffle removal and the ordinary run misses");

        var reward = SearchQuery.Empty with
        {
            CustomRun = new("Standard", [new("MIDAS")]),
            CombatPotionRewards = new(2, CombatRewardSequenceOrderMode.Ordered,
                [new(CombatPotionSlotRequirement.DropAny, null), new(CombatPotionSlotRequirement.NoDrop, null)])
        };
        var neutral = prepare(draft with { Query = reward });
        Check(CombatRewardFamily.TryPrepare(neutral.Model, FilterExecutionPreferences.From(neutral.RunOptions),
            out var combat) && combat!.GpuPlan is not null && !combat.Replay.UsesNeutralWitness,
            "Midas reuses the normal potion stream without an ordinary Neow witness");
        var matches = 0;
        for (int ordinal = 0; ordinal < 128; ordinal++)
        {
            var sample = TrustedRootHashInput.FromCanonicalSeed(profile, ordinal.ToString("D12"));
            var exact = ProductionExactSearchEvaluator.EvaluateCandidate(neutral.Model, sample);
            matches += exact.IsMatch ? 1 : 0;
            Check(combat!.Replay.Matches(sample.RootHash) == exact.IsMatch, "Midas potion replay agrees with Exact across two battles");
        }
        Check(matches is > 0 and < 128, "potion comparison includes matches and mismatches");
        foreach (string modifier in new[] { "DRAFT", "SEALED_DECK", "SPECIALIZED", "INSANITY", "ALL_STAR", "VINTAGE", "BIG_GAME_HUNTER" })
        {
            var changed = prepare(draft with { Query = reward with { CustomRun = new("Standard", [new(modifier)]) } });
            Check(!FamilyExecutionCoordinator.CreateRegisteredFamilies(changed, true, true)
                .Any(f => f.FamilyId == CombatRewardFamily.Id), modifier + " changes or disables the ordinary reward premise");
        }
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }
}
