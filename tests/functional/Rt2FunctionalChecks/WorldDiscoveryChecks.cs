using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class WorldDiscoveryChecks
{
    public static int Run()
    {
        var runtime = NativeWorkbenchCheckEnvironment.InitializeFromGamePack("WorldDiscovery", "0.115.0");
        var version = runtime.Detection.NormalizedVersion;
        int checks = 0;
        void Check(bool passed, string reason)
        {
            if (!passed) throw new InvalidOperationException("WorldDiscovery." + reason);
            checks++;
        }
        var hero = BaseGameModelKeys.Characters.Ironclad;
        var acts = ModelDb.ActsByIndex.SelectMany(group => group).ToArray();
        ((HashSet<ModelId>)SaveManager.Instance.Progress.DiscoveredActs).UnionWith(acts.Select(a => a.Id));
        const string seed = "000000000001";
        var input = TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed);
        static ModelKey Key(ModelId id) => new(id.Category, id.Entry);
        static SearchQuery Boss(int act, ModelKey key, int ordinal = 1) => SearchQuery.Empty with
        {
            LegacyWorld = LegacyWorldSemanticConstraints.Empty with
            { BossOrdinalFilters = [new(act, ordinal, new([key], [], []))] }
        };
        WorkbenchSearchDraft Draft(SerializableUnlockState unlock, SearchQuery query, bool custom = false, int ascension = 10) =>
            new(hero, ascension, query with { CustomRun = custom ? new("Standard", []) : null }, AncientOptionConditionProfile.BroadDefault)
            {
                Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId,
                Environment = SeedSearchEnvironment.Compatible, SoloLobbyUnlocks = unlock, UseFullUnlocks = false
            };
        PreparedSearch Prepare(WorkbenchSearchDraft request,
            RolltheSpire2.Core.Authority.RuntimeContextAuthoritySnapshot? captured = null)
        {
            var result = SearchPreparationCompiler.Compile(request.Compile(runtime, out _, captured), new(seed, 1, 1, 1));
            return result.Plan ?? throw new InvalidOperationException("WorldDiscovery.Prepare " + result.Issue);
        }
        WorldPredictionResult Predict(PreparedSearch plan, WorldAuthoritySnapshot? overrideWorld = null) =>
            WorldPredictionEngine.Predict(runtime.Profile, seed, plan.Model.Ascension, 0, hero,
                overrideWorld ?? plan.Model.Authority.WorldAuthority, plan.Model.Authority.EffectAuthority);
        void Verdict(PreparedSearch plan, bool expected, string stage, bool requireFast = false)
        {
            var decision = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, input).ToCandidate(plan, seed);
            Check(decision.ValidationDisposition == (expected ? SearchDisposition.Match : SearchDisposition.NoMatch),
                $"{stage} exact={decision.ValidationDisposition} {decision.ValidationIssue}");
            var fast = WorldFamilyReplay.Compile(plan.Model);
            Check(!requireFast || fast.Enabled, $"{stage} fast={fast.DisableReason}");
            if (fast.Enabled)
                Check(new WorldFamilyReplay(plan.Model, fast).Matches(input.RootHash) == expected, stage + " fast decision");
        }
        var progress = UnlockState.all.ToSerializable();
        progress.NumberOfRuns = 4;
        progress.EncountersSeen.Clear();
        foreach (var model in acts)
            progress.EncountersSeen.Add(model.BossDiscoveryOrder.First().Id);
        var ordinary = Generate(progress, seed, 10, false);
        var custom = Generate(progress, seed, 10, true);
        var first = Key(ordinary[0].BossEncounter.Id);
        int changed = Enumerable.Range(0, ordinary.Length).FirstOrDefault(i => ordinary[i].BossEncounter.Id != custom[i].BossEncounter.Id, -1);
        Check(changed >= 0, "seed must distinguish at least one replacement");
        var probe = Prepare(Draft(progress, Boss(1, first)));
        var snapshot = probe.Model.Authority.WorldAuthority!;
        var generation = snapshot.Beta109Generation!;
        var expectedWorld = Predict(probe);
        var normalWorld = Predict(Prepare(Draft(progress, Boss(1, Key(custom[0].BossEncounter.Id)), true)));
        for (int i = 0; i < 3; i++)
        {
            var act = ordinary[i];
            var boss = Key(act.BossEncounter.Id);
            Check(boss == Key(act.BossDiscoveryOrder.Skip(1).First().Id), "next unseen " + act.Id);
            Check(expectedWorld.Bosses.Single(b => b.Act == i + 1 && b.Ordinal == 1).BossKey == boss, "prediction " + act.Id);
            Check(normalWorld.Bosses.Single(b => b.Act == i + 1 && b.Ordinal == 1).BossKey == Key(custom[i].BossEncounter.Id),
                "custom skips " + act.Id);
            Check(expectedWorld.Ancients.Single(a => a.Act == i + 1).AncientKey == Key(act.Ancient.Id) &&
                normalWorld.Ancients.Single(a => a.Act == i + 1).AncientKey == Key(act.Ancient.Id), "same cursor " + act.Id);
        }
        Console.WriteLine($"WORLD_DISCOVERY game={version} seed={seed} actual={string.Join(',', ordinary.Select(a => a.BossEncounter.Id.Entry))} " +
            $"custom={string.Join(',', custom.Select(a => a.BossEncounter.Id.Entry))} second={ordinary[2].SecondBossEncounter!.Id.Entry}");
        var changedBoss = Key(ordinary[changed].BossEncounter.Id);
        var fixedBoss = Prepare(Draft(progress, Boss(changed + 1, changedBoss)));
        Verdict(fixedBoss, true, "first unseen", true);
        var fixedOdds = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(fixedBoss.Model.CompiledSearch));
        // A replacement in one first-Act variant still pays its selection
        // probability. In Act 2 the fixture has only one eligible Act.
        Check(fixedOdds.Probability == (changed == 0 ? 0.5 : 1d),
            $"discovery probability {fixedOdds.Probability} {fixedOdds.EvidenceCode}");
        Verdict(Prepare(Draft(progress, Boss(changed + 1, Key(custom[changed].BossEncounter.Id)))), false, "raw roll", true);
        Verdict(Prepare(Draft(progress, Boss(changed + 1, Key(custom[changed].BossEncounter.Id)), true)), true, "custom");
        var second = Key(ordinary[2].SecondBossEncounter!.Id);
        Check(second != Key(ordinary[2].BossEncounter.Id) && expectedWorld.Bosses.Single(b => b.Ordinal == 2).BossKey == second,
            "A10 excludes the actual first");
        Verdict(Prepare(Draft(progress, Boss(3, second, 2))), true, "A10 second", true);
        var unseen = UnlockState.all.ToSerializable();
        unseen.NumberOfRuns = 4;
        unseen.EncountersSeen.Clear();
        foreach (var item in custom[2].BossDiscoveryOrder.TakeWhile(b => b.Id == custom[2].BossEncounter.Id))
            unseen.EncountersSeen.Add(item.Id);
        var forced = Generate(unseen, seed, 10, false)[2];
        Check(forced.BossEncounter.Id != custom[2].BossEncounter.Id, "fixture must change first Act 3 Boss");
        var next = Key(forced.SecondBossEncounter!.Id);
        var pair = Prepare(Draft(unseen, Boss(3, next, 2)));
        var last = Predict(pair).Bosses.Where(b => b.Act == 3).OrderBy(b => b.Ordinal).ToArray();
        Check(last.Length == 2 && last[0].BossKey == Key(forced.BossEncounter.Id) && last[1].BossKey == next &&
            next != last[0].BossKey, "replacement changes exclusion before final draw");
        Verdict(pair, true, "forced A10", true);
        Console.WriteLine($"WORLD_PAIR rolled={custom[2].BossEncounter.Id.Entry} replacement={last[0].BossKey} second={next}");
        var missing = generation with
        {
            PartyBossDiscoveryExact = false, TutorialBossOverrideAuthorityExact = false,
            OrderedActCatalog = generation.OrderedActCatalog.Select(a => a.Act == 2
                ? a with { BossDiscovery = new(null, null) } : a).ToArray()
        };
        var partial = Predict(probe, snapshot with { Beta109Generation = missing });
        Check(partial.Bosses.All(b => b.Act != 2) && partial.Bosses.Any(b => b.Ordinal == 2 && b.BossKey == second) &&
            partial.Ancients.Count == 3 && partial.EventPoolSequencePrediction?.Acts.Count == 3, "act-local unknown discovery");
        var incompleteAuthority = probe.Model.Authority.WithWorldAuthority(snapshot with { Beta109Generation = missing });
        Verdict(Prepare(Draft(progress, Boss(1, first)), incompleteAuthority), true, "unrelated discovery");
        var unknown = Prepare(Draft(progress, Boss(2, Key(ordinary[1].BossEncounter.Id))), incompleteAuthority);
        Check(ProductionExactSearchEvaluator.EvaluateCandidate(unknown.Model, input).ToCandidate(unknown, seed)
            .ValidationDisposition == SearchDisposition.Unknown && !WorldFamilyReplay.Compile(unknown.Model).Enabled,
            "unknown Boss cannot be rejected by the original draw");
        Check(ActBossDiscovery.FirstUnseen([new("ENCOUNTER", "EXTENSION"), first], new HashSet<ModelKey> { first }) ==
            new ModelKey("ENCOUNTER", "EXTENSION"), "extension identity and native order");
        Check(ActBossDiscovery.FirstUnseen([], new HashSet<ModelKey>()) == null, "empty order means keep roll");

        var partner = UnlockState.all.ToSerializable();
        partner.NumberOfRuns = 0;
        partner.EncountersSeen.Clear();
        foreach (var model in acts) partner.EncountersSeen.Add(model.BossDiscoveryOrder.Skip(1).First().Id);
        var together = Generate(progress, seed, 10, false, partner);
        var party = PartyRuntimeAuthorityCapture.Capture(runtime.Profile, seed, [hero, BaseGameModelKeys.Characters.Silent],
            [progress, partner], 10, version);
        var partyWorld = WorldPredictionEngine.Predict(runtime.Profile, seed, 10, 0, hero,
            party.World, party.Players[0].EffectAuthority);
        Check(party.World.EncounterNumberOfRuns == 4, "union keeps maximum runs");
        for (int i = 0; i < together.Length; i++)
        {
            var act = together[i];
            Check(partyWorld.Bosses.Any(b => b.Act == i + 1 && b.Ordinal == 1 &&
                b.BossKey == Key(act.BossEncounter.Id)), $"union {act.Id} {partyWorld.RoomGenerationIssueCode}");
            Check(StandardMapLayout.Supports(party.World.Beta109Generation, i + 1, Key(act.Id), true),
                "observed party room counts");
        }
        Check(partyWorld.Bosses.Any(b => b.Ordinal == 2 && b.BossKey == Key(together[2].SecondBossEncounter!.Id)),
            "union A10 second");
        Console.WriteLine($"WORLD_PARTY actual={string.Join(',', together.Select(a => a.BossEncounter.Id.Entry))} " +
            $"second={together[2].SecondBossEncounter!.Id.Entry} runs={party.World.EncounterNumberOfRuns}");

        // Synthetic catalog. Repeated references have weight in the first
        // roll. On the second roll, the game excludes all references by ID.
        var row = generation.OrderedActCatalog.Single(a => a.Act == 3);
        var entries = row.OrderedGenerateAllEncounters.Where(e => e.RoomType == Beta109RoomType.Boss).Take(3).ToArray();
        var heavy = entries[0].EncounterKey;
        var weighted = generation with { CustomRunSkipsDiscovery = true,
            OrderedActCatalog = generation.OrderedActCatalog.Select(a => a.Act != 3 ? a : a with
                { OrderedGenerateAllEncounters = [.. entries, entries[0], entries[0]], UnlockedAncientOrderExact = false }).ToArray() };
        double? Odds(Beta109WorldGenerationSnapshot source, int ordinal)
        {
            var compiled = Draft(progress, Boss(3, heavy, ordinal)).Compile(runtime, out _,
                probe.Model.Authority.WithWorldAuthority(snapshot with { Beta109Generation = source }));
            return WorldProbabilityEstimator.Estimate(SearchSelectivityInput.From(compiled))?.Probability;
        }
        var p1 = Odds(weighted, 1);
        var p2 = Odds(weighted, 2);
        Check(p1.HasValue && p2.HasValue && Math.Abs(p1.Value - 0.6) < 1e-10 && Math.Abs(p2.Value - 0.3) < 1e-10,
            $"weighted {p1} {p2}");
        Check(Odds(weighted with { OrderedActCatalog = weighted.OrderedActCatalog.Select(a =>
            a with { EncounterClassificationExact = false }).ToArray() }, 1) is null, "boss classification missing");
        Console.WriteLine($"WORLD_WEIGHTED first={p1} second={p2}");

        static StandardMapRouteCondition Elite(int act, int count = 1) =>
            new(act, [new(Enumerable.Repeat(StandardMapRoomType.Elite, count).ToArray())]);
        PreparedSearch Map(Beta109WorldGenerationSnapshot world, params StandardMapRouteCondition[] routes) =>
            Prepare(Draft(progress, SearchQuery.Empty with { StandardMapRoutes = routes }),
                probe.Model.Authority.WithWorldAuthority(snapshot with { Beta109Generation = world }));
        void MapVerdict(PreparedSearch plan, SearchDisposition expected, bool quick, string why)
        {
            var exact = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, input).ToCandidate(plan, seed);
            Check(exact.ValidationDisposition == expected, $"map {why} {exact.ValidationDisposition} {exact.ValidationIssue}");
            Check(StandardMapFamily.SupportsRequest(plan.Model.CompiledSearch) == quick, "map quick " + why);
            if (expected == SearchDisposition.Unknown)
                Check(JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(plan.Model.CompiledSearch))
                    .Probability is null, "unsupported map cannot use vanilla probability");
        }
        MapVerdict(Map(generation, Elite(1), Elite(2)), SearchDisposition.Match, true, "ordinary");
        var longer = generation with { OrderedActCatalog = generation.OrderedActCatalog
            .Select(a => a.Act == 2 ? a with { TotalNormalRooms = a.TotalNormalRooms + 1 } : a).ToArray() };
        MapVerdict(Map(longer, Elite(1)), SearchDisposition.Match, true, "different Act layout");
        MapVerdict(Map(longer, Elite(1), Elite(2)), SearchDisposition.Unknown, false, "same id changed length");
        MapVerdict(Map(longer, Elite(1, 8), Elite(2)), SearchDisposition.NoMatch, false, "known rejection wins");
        Check(!StandardMapLayout.Supports(generation, 1, new("OTHER", "OVERGROWTH"), false) &&
            !StandardMapLayout.Supports(generation, 2, new("ACT", "EXTENSION"), false), "unknown map law");
        var extended = generation with
        {
            CanonicalSeed = "", SelectedActs = [], SelectedActsExact = false,
            ActSelectionGroups = generation.ActSelectionGroups.Select(g => g.Act == 2 ?
                g with { EligibleActsInSourceOrder = [new("ACT", "EXTENSION")],
                    SelectionMode = Beta109ActSelectionMode.DeterministicFirst } : g).ToArray()
        };
        MapVerdict(Map(extended, Elite(2)), SearchDisposition.Unknown, false, "unrecognized Act");
        var split = extended with
        {
            ActSelectionGroups = extended.ActSelectionGroups.Select(g => g.Act == 2 ?
                g with { EligibleActsInSourceOrder = [new("ACT", "HIVE"), new("ACT", "EXTENSION")],
                    SelectionMode = Beta109ActSelectionMode.RandomNextItem } : g).ToArray()
        };
        var splitPlan = Map(split, Elite(2));
        Check(!StandardMapFamily.SupportsRequest(splitPlan.Model.CompiledSearch), "mixed family not uniformly standard");
        var both = new HashSet<SearchDisposition>();
        for (int i = 1; i <= 50 && both.Count < 2; i++)
        {
            string sample = i.ToString("D12");
            var projected = RolltheSpire2.Core.World.Beta109.Beta109WorldSnapshotProjector.ProjectForSeed(split, sample);
            var result = StandardMapExactEvaluator.Evaluate(splitPlan.Model, sample);
            Check(result.Disposition == (projected.SelectedActs[1].Entry == "HIVE"
                ? SearchDisposition.Match : SearchDisposition.Unknown), "selected mixed Act " + sample);
            both.Add(result.Disposition);
        }
        Check(both.Count == 2, "both reachable Act layouts");
        if (version == "0.115.0")
        {
            var control = Key(ordinary[0].ToSave().SerializableRooms.NormalEncounterIds[0]);
            var four = Generate(progress, seed, 10, false, extraAct: true);
            var actual = Key(four[0].ToSave().SerializableRooms.NormalEncounterIds[0]);
            Check(control != actual, $"fourth split must distinguish first draw from {control}");
            var harmony = new HarmonyLib.Harmony("rt2.check.selection.scope");
            var selector = typeof(ActModel).GetMethod(nameof(ActModel.GetRandomList))!;
            var groups = typeof(ModelDb).GetProperty(nameof(ModelDb.ActsByIndex))!.GetMethod!;
            var single = new ModelKey("ACT", "OPAQUE_EXTRA");
            var secondChoice = new ModelKey("ACT", "OTHER_OPAQUE_EXTRA");
            SearchQuery Weak(ModelKey monster) => SearchQuery.Empty with
            {
                EncounterQueues = [new(1, EncounterQueueKind.Weak, SearchSequenceRangeMode.ExactSlot, 1, [monster])]
            };
            RolltheSpire2.Core.Authority.RuntimeContextAuthoritySnapshot Capture() =>
                RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(runtime.Profile, seed, CharacterIdentity.FromKey(hero),
                    10, version, predictionGameMode: WorldGameMode.Singleplayer,
                    predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest,
                    explicitUnlockState: UnlockState.FromSerializable(progress),
                    explicitDiscoveredActs: [.. acts.Select(a => Key(a.Id)), .. _extra.Select(a => Key(a.Id))]);
            try
            {
                _extra = [Opaque(single)];
                harmony.Patch(groups, postfix: new HarmonyLib.HarmonyMethod(typeof(WorldDiscoveryChecks), nameof(AppendGroup)));
                harmony.Patch(selector, postfix: new HarmonyLib.HarmonyMethod(typeof(WorldDiscoveryChecks), nameof(Observe)));
                foreach (bool ambiguous in new[] { false, true })
                {
                    if (ambiguous) _extra = [Opaque(single), Opaque(secondChoice)];
                    var captured = Capture();
                    var plan = Prepare(Draft(progress, Weak(actual)), captured);
                    var result = Predict(plan);
                    Check(result.SelectedActs.Count == (ambiguous ? 3 : 4) &&
                        (ambiguous || result.SelectedActs[3] == single) &&
                        result.Bosses.All(b => b.Ordinal != 2) && _executed == 0,
                        $"count={result.SelectedActs.Count} calls={_executed} {result.RoomGenerationIssueCode}");
                    Check(result.EncounterSequences.Single(s => s.Act == 1).Normal[0].EncounterKey == actual, "fourth split");
                    Verdict(plan, true, "fourth split positive");
                    Verdict(Prepare(Draft(progress, Weak(control)), captured), false, "fourth split negative");
                    Console.WriteLine($"WORLD_PREFIX count=4 known={result.SelectedActs.Count} ordinary={control} extra={actual} calls={_executed}");
                }
                _extra = [];
                harmony.Patch(selector, prefix: new HarmonyLib.HarmonyMethod(typeof(WorldDiscoveryChecks), nameof(Redirect)));
                var takeover = Prepare(Draft(progress, Weak(control)), Capture());
                var rejected = ProductionExactSearchEvaluator.EvaluateCandidate(takeover.Model, input).ToCandidate(takeover, seed);
                Check(Predict(takeover).SelectedActs.Count == 0 && rejected.ValidationDisposition == SearchDisposition.Unknown
                    && !WorldFamilyReplay.Compile(takeover.Model).Enabled, "controlled selector cannot assume three Acts");
            }
            finally
            {
                _extra = [];
                harmony.Unpatch(selector, HarmonyLib.HarmonyPatchType.All, harmony.Id);
                harmony.Unpatch(groups, HarmonyLib.HarmonyPatchType.All, harmony.Id);
            }
            Check(Predict(Prepare(Draft(progress, Weak(control)), Capture())).SelectedActs.Count == 3, "removed selector patch");
            var hive = ordinary[1].GetType();
            var observers = new[]
            {
                hive.GetProperty(nameof(ActModel.AllEvents))!.GetMethod!,
                hive.GetProperty(nameof(ActModel.BossDiscoveryOrder))!.GetMethod!,
                typeof(ActModel).GetMethod(nameof(ActModel.CreateMap))!
            };
            try
            {
                foreach (var method in observers)
                    harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(WorldDiscoveryChecks), nameof(Observe)));
                var captured = Capture().WorldAuthority!.Beta109Generation!;
                var observedHive = captured.OrderedActCatalog.Single(a => a.ActKey == Key(ordinary[1].Id));
                Check(observedHive.EventRngConsumptionExact && observedHive.OrderedRawEvents.SequenceEqual(ordinary[1].AllEvents.Select(e => Key(e.Id))),
                    "observed act events remain readable");
                Check(observedHive.BossDiscovery?.Order?.SequenceEqual(ordinary[1].BossDiscoveryOrder.Select(b => Key(b.Id))) == true,
                    "observed discovery order remains readable");
                Check(StandardMapLayout.Supports(captured, 2, observedHive.ActKey, false), "observer keeps standard map layout");
            }
            finally
            {
                foreach (var method in observers)
                    harmony.Unpatch(method, HarmonyLib.HarmonyPatchType.All, harmony.Id);
            }
            Console.WriteLine("WORLD_SELECTOR active=Unknown removed=3");
        }
        var hooked = generation with { OrderedActCatalog = generation.OrderedActCatalog.Select(a =>
            a with { MapRuleIntercepted = a.Act == 2 }).ToArray() };
        MapVerdict(Map(hooked, Elite(2)), SearchDisposition.Unknown, false, "modified point types");
        MapVerdict(Map(hooked, Elite(1)), SearchDisposition.Match, true, "other point types");
        Console.WriteLine("WORLD_LAYOUT changed=Act2 unrelated=Match mixed=Unknown contradicted=NoMatch extension=Unknown");

        var fresh = UnlockState.all.ToSerializable();
        fresh.EncountersSeen.Clear();
        fresh.NumberOfRuns = 0;
        fresh.UnlockedEpochs.Remove("UNDERDOCKS_EPOCH");
        fresh.UnlockedEpochs.Remove("NEOW_EPOCH");
        var native = Generate(fresh, seed, 0, false);
        var raw = native[0].ToSave().SerializableRooms.EventIds.Select(Key).ToArray();
        Check(native[0].Id.Entry == "OVERGROWTH" && raw[0].Entry == "BYRDONIS_NEST" &&
            raw[1].Entry == "SAPPHIRE_SEED", "native first-run order");
        static SearchQuery Event(ModelKey key) => SearchQuery.Empty with
        { EventSequenceConstraints = [new(1, null, SearchSequenceRangeMode.ExactSlot, 1, new([key], [], []))] };
        var tutorial = Prepare(Draft(fresh, Event(raw[0]), ascension: 0));
        var queue = Predict(tutorial).EventPoolSequencePrediction!.Acts.First(a => a.Act == 1);
        Check(queue.OpeningAncientCursorOffset == 0 && queue.RawEntries.Select(e => e.EventKey).SequenceEqual(raw) &&
            queue.Entries[0].EventKey == raw[0], "monster start consumes no ordinary event");
        Verdict(tutorial, true, "first run");
        var noRuns = Predict(tutorial, tutorial.Model.Authority.WorldAuthority! with { EncounterNumberOfRuns = null });
        Check(noRuns.EventPoolSequencePrediction?.Acts.Any(a => a.Act == 1) == false &&
            noRuns.EventPoolSequencePrediction.Acts.Count == 2 && noRuns.Bosses.Count == 3, "missing runs only affect local queue");
        Verdict(Prepare(Draft(fresh, Event(raw[1]), ascension: 0)), false, "tutorial position two");
        var start = Beta111MapPredictor.Predict(seed, runtime.Profile.ProfileId, Key(native[0].Id),
            0, 0, 1, false, default, tutorial.Model.Authority.VersionResolution.SemanticProfileId);
        var changedMap = start.WithStartingRoom(tutorial.Model.Authority.WorldAuthority!.Beta109Generation!.StartedWithNeow!.Value);
        Check(changedMap.Points.Single(p => p.Position.Row == 0).Type == MapPointType.Monster &&
            start.Points.Single(p => p.Position.Row == 0).Type == MapPointType.Ancient &&
            changedMap.Points.Where(p => p.Position.Row != 0).SequenceEqual(start.Points.Where(p => p.Position.Row != 0)),
            "map only changes its start");
        Console.WriteLine($"WORLD_EVENTS act={native[0].Id.Entry} cursor={queue.OpeningAncientCursorOffset} " +
            $"raw={string.Join(',', raw.Take(4))} first={queue.Entries[0].EventKey}");
        Console.WriteLine($"WORLD_DISCOVERY_PASS game={version} checks={checks}");
        return 0;
    }

    // A private native run, independent of the copied-data replay above.
    private static ActModel[] Generate(SerializableUnlockState state, string seed, int ascension, bool custom,
        SerializableUnlockState? partner = null, bool extraAct = false)
    {
        var unlock = UnlockState.FromSerializable(state);
        var player = Player.CreateForNewRun(ModelDb.Character<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(), unlock, 1);
        Player[] players = partner is null ? [player] : [player, Player.CreateForNewRun(
            ModelDb.Character<MegaCrit.Sts2.Core.Models.Characters.Silent>(), UnlockState.FromSerializable(partner), 2)];
        var union = partner is null ? unlock : new UnlockState([unlock, UnlockState.FromSerializable(partner)]);
        var acts = ActModel.GetRandomList(new Rng(StringHelper.GetDeterministicHashCode(seed), "act_selection"),
            union, partner is not null).Select(a => a.ToMutable()).ToArray();
        if (extraAct) acts = [.. acts, ModelDb.ActsByIndex.Last().First().ToMutable()];
        var create = typeof(RunState).GetMethod(nameof(RunState.CreateForNewRun))!;
        var run = (RunState)create.Invoke(null, create.GetParameters().Length == 7
            ? [players, acts, Array.Empty<ModifierModel>(), GameMode.Standard, custom, ascension, seed]
            : [players, acts, Array.Empty<ModifierModel>(), custom ? Enum.Parse<GameMode>("Custom") : GameMode.Standard, ascension, seed])!;
        run.ExtraFields.StartedWithNeow = union.ToSerializable().UnlockedEpochs.Contains("NEOW_EPOCH");
        run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<MegaCrit.Sts2.Core.Models.RelicPools.SharedRelicPool>()
            .GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
        foreach (var seat in players) seat.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
        if (typeof(RunState).GetProperty("RunModels")?.GetValue(run) is IEnumerable<AbstractModel> runModels)
            foreach (var model in runModels) model.GetType().GetMethod("OnRunCreated", [typeof(RunState)])?.Invoke(model, [run]);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var manager = RunManager.Instance;
        var current = typeof(RunManager).GetProperty("State", flags)!;
        var level = typeof(RunManager).GetProperty("AscensionManager", flags)!;
        var old = current.GetValue(manager);
        var previous = level.GetValue(manager);
        try
        {
            current.SetValue(manager, run);
            level.SetValue(manager, NativeGameFixture.StandardAscension(ascension));
            manager.GenerateRooms();
        }
        finally { current.SetValue(manager, old); level.SetValue(manager, previous); }
        return run.Acts.ToArray();
    }

    private static ActModel[] _extra = [];
    private static int _executed;
    private static void AppendGroup(ref IReadOnlyList<IReadOnlyList<ActModel>> __result)
    {
        if (_extra.Length != 0) __result = [.. __result, _extra];
    }
    private static void Observe() { }
    private static bool Redirect() => false;
    private static ActModel Opaque(ModelKey key)
    {
        var act = (OpaqueAct)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(OpaqueAct));
        HarmonyLib.AccessTools.Field(typeof(AbstractModel), "<Id>k__BackingField").SetValue(act, new ModelId(key.Category, key.Entry));
        return act;
    }

    private sealed class OpaqueAct : ActModel
    {
        private static Exception Access() { _executed++; return new InvalidOperationException("Unexpected virtual dispatch"); }
        public override int Index => throw Access();
        public override bool IsDefault => throw Access();
        public override Godot.Color MapTraveledColor => throw Access();
        public override Godot.Color MapUntraveledColor => throw Access();
        public override Godot.Color MapBgColor => throw Access();
        public override string[] BgMusicOptions => throw Access();
        public override string[] MusicBankPaths => throw Access();
        public override string AmbientSfx => throw Access();
        protected override int BaseNumberOfRooms => throw Access();
        public override string ChestSpineSkinNameNormal => throw Access();
        public override string ChestSpineSkinNameStroke => throw Access();
        public override string ChestOpenSfx => throw Access();
        public override IEnumerable<EncounterModel> BossDiscoveryOrder => throw Access();
        public override IEnumerable<AncientEventModel> AllAncients => throw Access();
        public override IEnumerable<EventModel> AllEvents => throw Access();
        public override IEnumerable<EncounterModel> GenerateAllEncounters() => throw Access();
        public override bool IsUnlocked(UnlockState unlockState) => throw Access();
        public override IEnumerable<AncientEventModel> GetUnlockedAncients(UnlockState state) => throw Access();
        protected override void ApplyActDiscoveryOrderModifications(UnlockState state) => throw Access();
        public override MegaCrit.Sts2.Core.Map.MapPointTypeCounts GetMapPointTypes(Rng rng) => throw Access();
    }
}
