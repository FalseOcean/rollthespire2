using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Tests.FastSearch;

internal static class PartyFirstChestChecks
{
    public static async Task<int> RunAsync()
    {
        const string version = "0.115.0", first = "000000000111", path = "000000000006";
        NativeWorkbenchCheckEnvironment.RegisterCardScenes();
        var runtime = NativeWorkbenchCheckEnvironment.Initialize("PartyFirstChest", version);
        if (!OrdinarySearchData.TryGet(version, out var data)) throw new Exception("Ordinary data missing");
        var roles = new[] { BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad,
            new ModelKey("CHARACTER", "DEFECT"), new ModelKey("CHARACTER", "NECROBINDER") };
        int checks = 0;
        void Check(bool success, string reason)
        {
            checks++;
            if (!success) throw new InvalidOperationException("PartyFirstChest: " + reason);
        }
        WorkbenchSearchDraft Party(int count, string? target = null) => new(roles[0], 0, SearchQuery.Empty with
        {
            Players = Enumerable.Range(0, count).Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)).ToArray(),
            TreasureRelics = target == null ? null : new(1, 1, TreasureRelicOrderMode.Ordered, [new ModelKey("RELIC", target), null])
        }, AncientOptionConditionProfile.BroadDefault)
        {
            Version = 4, GameVersion = version, Profile = runtime.Profile.ProfileId, Mode = WorldGameMode.Multiplayer,
            Environment = SeedSearchEnvironment.Ordinary, UseFullUnlocks = true,
            Players = roles.Take(count).Select((role, slot) => new WorkbenchPlayerDraft(slot, role, data.FullUnlocks(), "AssumedFullyUnlocked")).ToArray()
        };
        WorkbenchSearchDraft Goals(WorkbenchSearchDraft draft, params string[] names) => draft with
        {
            Query = draft.Query with { TreasureRelics = TreasureRelicSearchCondition.SharedRow(
                names.Select(name => (ModelKey?)new ModelKey("RELIC", name))) }
        };
        (PreparedSearch Plan, SearchCandidate Hit) Evaluate(string seed, WorkbenchSearchDraft draft)
        {
            var compiled = draft.Compile(runtime, out _);
            var search = SearchPreparationCompiler.Compile(compiled, new(seed, 1, 1, 1));
            var plan = search.Plan ?? throw new InvalidOperationException(search.Issue);
            var result = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, seed));
            return (plan, result.ToCandidate(plan, seed));
        }
        ModelKey[] Native(string seed, int count, int largeCapsuleSeat = -1, bool firstRun = false, params ModelKey[] removed)
        {
            var players = roles.Take(count).Select((key, slot) => Player.CreateForNewRun(
                ModelDb.AllCharacters.Single(c => c.Id.Entry == key.Entry), firstRun && slot == 1 ? UnlockState.none : UnlockState.all, (ulong)(slot + 1))).ToArray();
            var run = RunState.CreateForTest(players, seed: seed);
            var bag = run.SharedRelicGrabBag;
            bag.Populate(ModelDb.RelicPool<SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            if (largeCapsuleSeat >= 0)
            {
                foreach (var player in players) player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
                for (int draw = 0; draw < 2; draw++) NativeGameFixture.PullRewardRelic(players[largeCapsuleSeat]);
            }
            foreach (var key in removed) bag.Remove(ModelDb.GetById<RelicModel>(new ModelId(key.Category, key.Entry)));
            var sync = new TreasureRoomRelicSynchronizer(run, 1UL, null!, bag, run.Rng.TreasureRoomRelics);
            sync.BeginRelicPicking();
            return sync.CurrentRelics!.Select(r => new ModelKey("RELIC", r.Id.Entry)).ToArray();
        }
        foreach (var count in new[] { 2, 3, 4 })
        {
            var party = Party(count).Compile(runtime, out _).Context.Party!;
            var generation = party.World.Beta109Generation!;
            int common = generation.SharedRelicBuckets.Single(b => PartyFirstChest.Lane(b) == 0)
                .OrderedRelics.Count(k => PartyFirstChest.Allowed(k, true));
            var price = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(Party(count, "BLOOD_VIAL").Compile(runtime, out _)));
            Check(price.Probability is { } p && Math.Abs(p - count * .50 / common) < 1e-10,
                $"one target can appear once in {count} draws {price.EvidenceCode} {price.Probability}");
            var two = Goals(Party(count), "BLOOD_VIAL", "PENDULUM");
            var joint = TreasureRelicProbability.Estimate(SearchSelectivityInput.From(two.Compile(runtime, out _)));
            Check(joint.Probability is { } probability &&
                Math.Abs(probability - count * (count - 1) * .25 / common / (common - 1)) < 1e-12,
                "two Common goals draw distinct positions from one bag");
            foreach (var seed in Enumerable.Range(0, 24).Select(i => i.ToString("D12")).Append(first))
            {
                var native = Native(seed, count);
                var row = PartyFirstChest.Predict(party, runtime.Profile.ComputeRootSeed(seed), []);
                Check(row.Issue == "" && row.Offers.SequenceEqual(native),
                    $"{count} seats {seed} {row.Issue} expected {string.Join(",", native.Select(k => k.Entry))} actual {string.Join(",", row.Offers.Select(k => k.Entry))}");
                if (seed != first && seed != path) continue;
                var reversed = Goals(Party(count), native.AsEnumerable().Reverse().Select(k => k.Entry).ToArray());
                var fullRow = Evaluate(seed, reversed);
                var proof = fullRow.Hit.MatchEvidence.Where(e => e.Code == "PartyFirstChestContains").ToArray();
                Check(fullRow.Hit.ValidationDisposition == SearchDisposition.Match && proof.Length == count &&
                    proof.All(e => e.OrderedOptionKeys!.SequenceEqual(native)) &&
                    native.All(k => proof.Count(e => e.RelatedKey == k) == 1), $"all targets in one {count}-seat row");
                Check(fullRow.Plan.Model.CompiledSearch.SemanticFingerprint ==
                    Goals(Party(count), native.Select(k => k.Entry).ToArray()).Compile(runtime, out _).SemanticFingerprint,
                    "goal order does not change query semantics");
                var wrong = native.Select(k => k.Entry).ToArray();
                wrong[^1] = new[] { "BLOOD_VIAL", "SHURIKEN", "PENDULUM", "VAJRA", "LETTER_OPENER" }.First(k => !wrong.Contains(k));
                Check(Evaluate(seed, Goals(Party(count), wrong)).Hit.ValidationDisposition == SearchDisposition.NoMatch,
                    "missing one of the goals rejects the row");
                var hit = Evaluate(seed, Party(count, native[^1].Entry)).Hit;
                Check(hit.Evaluation.Disposition == SearchDisposition.Match && hit.MatchEvidence.Single(e =>
                    e.Code == "PartyFirstChestContains").OrderedOptionKeys!.SequenceEqual(native),
                    $"Exact last option {seed} {hit.ValidationIssue} {hit.Evaluation.Disposition}");
                Console.WriteLine($"PartyFirstChest.Native seats={count} seed={seed} row={string.Join(",", native.Select(k => k.Entry))}");
            }
        }
        Check(Evaluate(first, Party(2, "SHURIKEN")).Hit.Evaluation.Disposition == SearchDisposition.NoMatch, "missing identity");
        // The two rolls for 111 are Common. Cross-check the lighter replay
        // against the existing full shared-order predictor for both shuffle eras.
        foreach (string game in new[] { "0.111.0", "0.111.1", "0.113.0", "0.113.1", "0.114.0", "0.115.0" })
        {
            if (!OrdinarySearchData.TryGet(game, out var ordinary)) throw new Exception("Missing ordinary profile " + game);
            var party = ordinary.Party(roles.Take(2).ToArray(), 0);
            var root = runtime.Profile.ComputeRootSeed(first);
            var world = party.World with { Beta109Generation = party.World.Beta109Generation! with { RunSeedRoot = root, RunSeedRootExact = true } };
            var sequence = RelicSequencePredictor.Predict(runtime.Profile, first, world);
            var expected = sequence.TreasureRoomLanes.Where(lane => lane.Kind == RelicSequenceKind.Common)
                .SelectMany(lane => lane.Entries).Select(e => e.RelicKey).Where(k => PartyFirstChest.Allowed(k, true)).Take(2).ToArray();
            var actual = PartyFirstChest.Predict(party, root, []);
            Check(expected.Length == 2 && actual.Offers.SequenceEqual(expected),
                $"full shared-order cross-check {game} {sequence.IssueCode} {actual.Issue}");
            var source = world.Beta109Generation!;
            OrderedPartyAuthority UnknownDrop(ModelKey key)
            {
                var affected = source with { SharedRelicBuckets = source.SharedRelicBuckets.Select(b => b with
                {
                    OrderedEntries = b.OrderedEntries.Select(e => e.RelicKey == key
                        ? e with { UnmodeledRunEligibility = true } : e).ToArray()
                }).ToArray() };
                return new(party.Players, party.UnlockProvenance, world with { Beta109Generation = affected }, party.UnlockSources);
            }
            var prefix = UnknownDrop(expected[1]);
            var result = PartyFirstChest.Predict(prefix, root, []);
            Check(result.Issue != "" && result.Offers.SequenceEqual(expected[..1]), $"known party prefix {game}");
            Check(PartyFirstChest.Predict(UnknownDrop(expected[0]), root, []) is { Offers.Length: 0, Issue.Length: > 0 },
                $"unknown first offer {game}");
            Check(PartyFirstChest.Predict(prefix, root, [], [expected[1]]).Offers
                .SequenceEqual(PartyFirstChest.Predict(party, root, [], [expected[1]]).Offers),
                $"opening removed the uncertain entry before draw {game}");
            var unrelated = source.SharedRelicBuckets.First(b => PartyFirstChest.Lane(b) < 0 && b.OrderedRelics.Count > 0);
            Check(PartyFirstChest.Predict(UnknownDrop(unrelated.OrderedRelics[0]), root, []).Offers.SequenceEqual(expected),
                $"other rarities consume shuffle calls but do not need a drop predicate {game}");

            // Earlier personal streams are complete even when P2 has no capture.
            var shortRoster = source with { CapturedPartyRelicBagSourcesExact = false, PersonalRelicProof = new(0, null),
                PartyRelicBuckets = [source.PartyRelicBuckets[0], []] };
            var earlier = RelicSequencePredictor.Predict(runtime.Profile, first, world with { Beta109Generation = shortRoster });
            Check(!shortRoster.HasExactPartyRelicBags && earlier.RngCallCount == sequence.RngCallCount &&
                earlier.Lanes.Count == 4 && earlier.Lanes.SelectMany(l => l.FullEntries)
                    .SequenceEqual(sequence.Lanes.SelectMany(l => l.FullEntries)), $"P1 unaffected by missing P2 {game}");
            var secondWorld = party.Players[1].WorldAuthority!;
            var secondSource = secondWorld.Beta109Generation!;
            Check(!RelicSequencePredictor.Predict(runtime.Profile, first, secondWorld with
            {
                Beta109Generation = secondSource with { CapturedPartyRelicBagSourcesExact = false,
                    PersonalRelicProof = null, PartyRelicBuckets = [[], secondSource.PartyRelicBuckets[1]] }
            }).Lanes.Any(), $"P2 must not guess an earlier shuffle {game}");
            Check(!RelicSequencePredictor.Predict(runtime.Profile, first, world with
            {
                Beta109Generation = shortRoster with { PersonalRelicProof = null }
            }).Lanes.Any(), $"legacy incomplete capture remains unproven {game}");
            var incomplete = source with { RelicInitializationExact = false,
                ObservedPersonalRelicBucketCount = source.PlayerRelicBuckets.Count, PlayerRelicBuckets = [] };
            var proof = PartyRuntimeAuthorityCapture.PersonalProof(source, [incomplete, secondSource], 1, 0);
            Check(PartyRuntimeAuthorityCapture.PersonalProof(source,
                [incomplete with { ObservedPersonalRelicBucketCount = null }, secondSource], 1, 0) == null,
                $"missing previous shuffle count cannot be replaced by zero {game}");
            if (game.StartsWith("0.111."))
                Check(proof == null, $"previous lane sizes matter on the old parent stream {game}");
            else
            {
                var counted = secondSource with { CapturedPartyRelicBagSourcesExact = false, PersonalRelicProof = proof,
                    PartyRelicBuckets = [[], secondSource.PartyRelicBuckets[1]] };
                var original = RelicSequencePredictor.Predict(runtime.Profile, first, secondWorld);
                var replay = RelicSequencePredictor.Predict(runtime.Profile, first, secondWorld with { Beta109Generation = counted });
                Check(proof != null && !counted.HasPersonalRelicShuffleInputs() && replay.Lanes.Count == 4 &&
                    replay.RngCallCount == original.RngCallCount && replay.Lanes.SelectMany(l => l.FullEntries)
                        .SequenceEqual(original.Lanes.SelectMany(l => l.FullEntries)), $"P2 counts P1 forks only {game}");
            }
            if (game == version)
            {
                void VerifyPrefix(ModelKey goal, SearchDisposition expectedStatus)
                {
                    var compiled = Party(2, goal.Entry).Compile(runtime, out _);
                    var scoped = SearchCompiler.Compile(compiled.NormalizedQuery, compiled.Context with { Party = prefix });
                    var search = SearchPreparationCompiler.Compile(scoped, new(first, 1, 1, 1)).Plan!;
                    var exact = ProductionExactSearchEvaluator.Evaluate(search.Model, TrustedRootHashInput.FromCanonicalSeed(runtime.Profile, first));
                    Check(exact.Evaluation.Disposition == expectedStatus &&
                        exact.Evaluation.Evidence.All(e => e.OrderedOptionKeys == null),
                        $"prefix evidence {goal} expected {expectedStatus} got {exact.Evaluation.Disposition} {exact.FailureCode}");
                }
                VerifyPrefix(expected[0], SearchDisposition.Match);
                VerifyPrefix(expected[1], SearchDisposition.Unknown);

                PartyFirstChest WithRunEvidence(bool? observed, string issue)
                {
                    var evidence = source with { NoUnknownHooksOrModifiers = false, WorldGenerationHooksExact = true,
                        CapturedOrdinaryRelicRun = observed, InitialRelicReplayAssumption = issue };
                    return PartyFirstChest.Predict(new(party.Players, party.UnlockProvenance,
                        world with { Beta109Generation = evidence }, party.UnlockSources), root, []);
                }
                Check(WithRunEvidence(true, "").Offers.SequenceEqual(expected) &&
                    WithRunEvidence(null, "").Issue != "" && WithRunEvidence(true, "UnknownHookOrModifier").Issue != "",
                    "a separate ordinary-run observation is required when the broader world check fails");
                int Lane(ModelKey key) => PartyFirstChest.Lane(source.SharedRelicBuckets.Single(b => b.OrderedRelics.Contains(key)));
                var mixed = Enumerable.Range(0, 24).Select(i => i.ToString("D12"))
                    .Select(seed => (Seed: seed, Keys: Native(seed, 2))).First(x => Lane(x.Keys[0]) < Lane(x.Keys[1]));
                var partial = PartyFirstChest.Predict(UnknownDrop(mixed.Keys[0]), runtime.Profile.ComputeRootSeed(mixed.Seed), []);
                Check(partial.Issue.Length > 0 && partial.Offers.SequenceEqual(mixed.Keys[1..]),
                    "guaranteed refresh in the earlier lane protects the later independent draw");
                Console.WriteLine($"PARTY_INDEPENDENT_PASS {mixed.Seed} unknown={mixed.Keys[0]} confirmed={mixed.Keys[1]}");
            }
            Console.WriteLine($"PARTY_RELIC_SCOPE_PASS {game} seed={first} prefix={expected[0]} unknown={expected[1]}");
        }
        await CheckBatch("SHURIKEN");
        await CheckBatch("LETTER_OPENER", "SHURIKEN");
        async Task CheckBatch(params string[] names)
        {
            var batch = SearchPreparationCompiler.Compile(Goals(Party(2), names).Compile(runtime, out _), new("000000000000", 32, 32, 1));
            var cpu = FamilyExecutionCoordinator.Plan(batch.Plan!, gpuAvailable: false);
            Check(cpu.FilterRemainders.Any(s => s.Contains("TreasureRelics") && s.Contains("ProductionExactOnly")), "Exact retains chest obligation");
            await using (var session = new ProductionSearchSession(batch.Plan!, cpu,
                FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(batch.Plan!, cpu), cpu), 8, 32, null, ""))
            {
                await session.Completion.WaitAsync(TimeSpan.FromSeconds(20));
                var found = new List<string>();
                while (session.TryReadCandidate(out var candidate))
                {
                    Check(candidate!.ValidationDisposition == SearchDisposition.Match, "candidate verified");
                    found.Add(candidate.Seed);
                }
                var expected = Enumerable.Range(0, 32).Select(i => Beta110SeedCodec.FormatOrdinal((ulong)i))
                    .Where(seed => !names.Except(Native(seed, 2).Select(k => k.Entry)).Any()).ToArray();
                Check(session.GetProgress().State == SearchRunState.Completed && expected.Contains(path) &&
                    found.Order().SequenceEqual(expected.Order()), "production session emits exactly the native hits");
            }
        }
        WorkbenchSearchDraft Capsule(string target, int slot = 0)
        {
            var draft = Party(2, target);
            var seats = draft.Query.Players.ToArray();
            seats[slot] = seats[slot] with { Conditions = SearchQuery.Empty with { OpeningRoute = new(BaseGameModelKeys.Relics.LargeCapsule) } };
            return draft with { Query = draft.Query with { Players = seats } };
        }
        const string capsule = "000000000221", juzu = "000000000018";
        var before = Native(capsule, 2);
        var after = Native(capsule, 2, largeCapsuleSeat: 0);
        Check(before[0].Entry == "BLOOD_VIAL" && after[0].Entry == "VAJRA", "native Capsule removes the front identity");
        Check(Evaluate(capsule, Party(2, "BLOOD_VIAL")).Hit.ValidationDisposition == SearchDisposition.Match &&
            Evaluate(capsule, Capsule("BLOOD_VIAL")).Hit.ValidationDisposition == SearchDisposition.NoMatch,
            "an opening grant cannot satisfy the shared row");
        var afterHit = Evaluate(capsule, Capsule("VAJRA")).Hit;
        Check(afterHit.MatchEvidence.Any(e => e.Code == "PartyFirstChestContains" && e.OrderedOptionKeys!.SequenceEqual(after)),
            "pinned opening row " + afterHit.ValidationDisposition + afterHit.ValidationIssue);
        Check(!TreasureRelicProbability.Estimate(SearchSelectivityInput.From(Capsule("VAJRA").Compile(runtime, out _))).IsPriced,
            "Capsule-conditioned bag cannot use the unmodified marginal");
        var collective = Party(2, "BLOOD_VIAL");
        WorkbenchSearchDraft WithPersonal(WorkbenchSearchDraft draft, SearchQuery personal) => draft with
        {
            Query = draft.Query with { Players = draft.Query.Players.Select(p => p.Slot == 0
                ? p with { Conditions = personal } : p).ToArray() }
        };
        var personalChest = SearchQuery.Empty with { TreasureRelics = collective.Query.TreasureRelics };
        var unsupported = Evaluate(first, WithPersonal(collective, personalChest)).Hit;
        Check(unsupported.ValidationDisposition == SearchDisposition.Unsupported &&
            unsupported.MatchEvidence.Any(e => e.Code == "PartyFirstChestContains"), "a known row cannot settle a personal award");
        Check(Evaluate(first, WithPersonal(Party(2, "SHURIKEN"), personalChest)).Hit.ValidationDisposition == SearchDisposition.NoMatch,
            "a known row mismatch survives an unresolved personal award");
        var queue = WithPersonal(collective, SearchQuery.Empty with { RelicSequenceConstraints =
            [new(RelicSequenceKind.Common, SearchSequenceRangeMode.FirstN, 3,
                new([new ModelKey("RELIC", "BLOOD_VIAL")], [], []))] });
        var mixedPrice = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(queue.Compile(runtime, out _)));
        Check(!mixedPrice.Probability.HasValue && mixedPrice.KnownComponents.Any(c =>
            c.Id == TreasureRelicProbability.ComponentId && c.Probability > 0), "retain the chest marginal without a bag joint");
        WorkbenchSearchDraft Custom(string target, string modifier)
        {
            var draft = Party(2, target);
            return draft with { Environment = SeedSearchEnvironment.Compatible,
                Query = draft.Query with { CustomRun = new("Standard", [new(modifier)]) } };
        }
        var changed = Native(juzu, 2, removed: [new ModelKey("RELIC", "JUZU_BRACELET")]);
        Check(Native(juzu, 2)[1].Entry == "JUZU_BRACELET" && changed[1].Entry != "JUZU_BRACELET" &&
            Evaluate(juzu, Custom(changed[1].Entry, "DEADLY_EVENTS")).Hit.MatchEvidence.Any(e =>
                e.Code == "PartyFirstChestContains" && e.OrderedOptionKeys!.SequenceEqual(changed)), "custom opening removes Juzu");
        var vintage = Evaluate(first, Custom("BLOOD_VIAL", "VINTAGE")).Hit;
        Check(vintage.IsUnverified && vintage.ValidationIssue.Contains("PartyTreasure.VintageNeedsPriorRewards"), "Vintage needs prior rewards");
        const string second = "000000000287", candy = "000000000073";
        var secondDraft = Capsule("SPARKLING_ROUGE", 1);
        var afterSecond = Native(second, 2, largeCapsuleSeat: 1);
        var secondHit = Evaluate(second, secondDraft);
        Check(secondHit.Hit.MatchEvidence.Any(e => e.Code == "PartyFirstChestContains" &&
            e.OrderedOptionKeys!.SequenceEqual(afterSecond)), "second player's opening changes the row");
        var pair = Goals(Party(2), "LETTER_OPENER", "SHURIKEN");
        Check(Evaluate(path, pair).Hit.ValidationDisposition == SearchDisposition.Match &&
            Evaluate(first, pair).Hit.ValidationDisposition == SearchDisposition.NoMatch, "same request on two saved seeds");
        var beforeSecond = Native(second, 2);
        Check(beforeSecond.Select(k => k.Entry).SequenceEqual(["HORN_CLEAT", "LETTER_OPENER"]) &&
            afterSecond.Select(k => k.Entry).SequenceEqual(["LETTER_OPENER", "SPARKLING_ROUGE"]), "native capsule fork");
        foreach (var origin in new[] { Party(2), secondDraft })
            Check(Evaluate(second, Goals(origin, "HORN_CLEAT", "SPARKLING_ROUGE")).Hit.ValidationDisposition == SearchDisposition.NoMatch,
                "cannot combine targets across two openings");
        var bothAfter = Goals(secondDraft, "SPARKLING_ROUGE", "LETTER_OPENER");
        Check(Evaluate(second, bothAfter).Hit.ValidationDisposition == SearchDisposition.Match &&
            Evaluate(second, Goals(Party(2), "SPARKLING_ROUGE", "LETTER_OPENER")).Hit.ValidationDisposition == SearchDisposition.NoMatch,
            "the second seat changes both seats' shared answer");
        // Any real opening may witness this common, non-restrictive reward
        // condition. The two goals are individually possible on different routes.
        WorkbenchSearchDraft AutoGoals(params string[] names)
        {
            var draft = Goals(Party(2), names);
            var players = draft.Query.Players.ToArray();
            players[1] = players[1] with { Conditions = SearchQuery.Empty with
            {
                AllowAnyCombatRewardOpening = true,
                CombatCardExclusion = new(1, [new ModelKey("CARD", "BLOOD_WALL")])
            } };
            return draft with { Query = draft.Query with { Players = players } };
        }
        var incompatible = Evaluate(second, AutoGoals("HORN_CLEAT", "SPARKLING_ROUGE")).Hit;
        Check(Evaluate(second, AutoGoals("HORN_CLEAT")).Hit.ValidationDisposition == SearchDisposition.Match &&
            Evaluate(second, AutoGoals("SPARKLING_ROUGE")).Hit.ValidationDisposition == SearchDisposition.Match &&
            incompatible.ValidationDisposition == SearchDisposition.NoMatch,
            "a single automatic opening must witness all goals");
        var gameText = MegaCrit.Sts2.Core.Localization.LocManager.Instance;
        string originalLanguage = gameText.Language;
        try
        {
            foreach (string language in new[] { "zh", "en" })
            {
                gameText.SetLanguage(language == "zh" ? "zhs" : "eng");
                var locale = JsonUiTextProvider.CreateUi13(language);
                var resolver = RuntimeGameContentNameResolver.Create(language);
                string explanation = SearchMismatchText.Describe(locale, incompatible.ValidationIssue);
                Check(explanation.StartsWith(locale.Get("workflow.mismatch.joint") + "\n") &&
                    new[] { "HORN_CLEAT", "SPARKLING_ROUGE" }.All(id => explanation.Contains(locale.Format(
                        "workflow.mismatch.branch", locale.Format("workflow.mismatch.chest_target",
                            resolver.Resolve(new("RELIC", id), GameContentKind.Relic))))),
                    "different openings miss different relics: " + incompatible.ValidationIssue + " / " + explanation);
                string missing = SearchMismatchText.Describe(locale, "LargeCapsuleMissingFromRoute");
                Check(missing == locale.Format("workflow.mismatch.opening_missing",
                    resolver.Resolve(BaseGameModelKeys.Relics.LargeCapsule, GameContentKind.Relic)), "use game relic names");
                Console.WriteLine("PARTY_MISMATCH " + explanation.Replace('\n', ' ') + " / " + missing);
            }
        }
        finally { if (gameText.Language != originalLanguage) gameText.SetLanguage(originalLanguage); }
        var autoPair = Evaluate(second, AutoGoals("LETTER_OPENER", "SPARKLING_ROUGE")).Hit;
        Check(autoPair.ValidationDisposition == SearchDisposition.Match &&
            autoPair.Party!.Transactions.Any(t => t.Slot == 1 && t.Option == BaseGameModelKeys.Relics.LargeCapsule),
            "continue past misses to the actual automatic opening");
        var pending = Evaluate(first, Goals(Custom("PENDULUM", "VINTAGE"), "PENDULUM", "BLOOD_VIAL")).Hit;
        Check(pending.IsUnverified && pending.ValidationIssue.Contains("PartyTreasure.VintageNeedsPriorRewards"),
            "two targets do not resolve missing prior rewards");
        Check(Evaluate(first, WithPersonal(pair, personalChest)).Hit.ValidationDisposition == SearchDisposition.NoMatch,
            "a shared mismatch survives unsupported personal awards");
        Check(Goals(Party(2), "PENDULUM", "BLOOD_VIAL", "SHURIKEN").Compile(runtime, out _).Status ==
            QueryNormalizationStatus.Impossible, "a smaller roster cannot satisfy more distinct targets than rolls");
        Check(!new TreasureRelicSearchCondition(1, 2, TreasureRelicOrderMode.Ordered,
            pair.Query.TreasureRelics!.Slots).IsPartyFirstChest, "never promote an old two-chest query");
        Check(Goals(Party(2), "SHURIKEN", "SHURIKEN").Query.TreasureRelics is { IsValid: false },
            "duplicate goals cannot reuse one offer");
        bool soloRejected = false;
        try { SearchCompiler.ValidateAuthoredShape(SearchQuery.Empty with { TreasureRelics = pair.Query.TreasureRelics }); }
        catch (ArgumentException ex) when (ex.Message == "TreasureRelics:InvalidShape") { soloRejected = true; }
        Check(soloRejected, "a shared row cannot be silently interpreted as a solo window");
        var firstRun = Party(2, "CANDELABRA") with { Environment = SeedSearchEnvironment.Compatible, UseFullUnlocks = false };
        firstRun = firstRun with { Players = firstRun.Players.Select(p => p with
        {
            Unlocks = (p.Slot == 1 ? UnlockState.none : UnlockState.all).ToSerializable(), UnlockSource = "CapturedLobbySlot"
        }).ToArray() };
        var withoutCandy = Native(candy, 2, firstRun: true);
        Check(Native(candy, 2)[0].Entry == "LASTING_CANDY" && withoutCandy[0].Entry == "GREMLIN_HORN" &&
            Evaluate(candy, firstRun).Hit.MatchEvidence.Any(e => e.Code == "PartyFirstChestContains" &&
                e.OrderedOptionKeys!.SequenceEqual(withoutCandy)), "new Ironclad excludes Lasting Candy despite full unlock union");

        Check(Evaluate(candy, Goals(firstRun, withoutCandy.Select(k => k.Entry).ToArray())).Hit.ValidationDisposition ==
            SearchDisposition.Match && Evaluate(candy, Goals(firstRun, "LASTING_CANDY", "CANDELABRA")).Hit.ValidationDisposition ==
            SearchDisposition.NoMatch, "compatible two-goal checks respect the second seat's first run");

        // Force a small bag to exercise the native empty-lane refresh rule.
        var full = collective.Compile(runtime, out _);
        var ordered = full.Context.Party!;
        var generationSource = ordered.World.Beta109Generation!;
        ModelKey vial = new("RELIC", "BLOOD_VIAL");
        var sparseWorld = ordered.World with { Beta109Generation = generationSource with
        {
            SharedRelicBuckets = generationSource.SharedRelicBuckets.Select(b => PartyFirstChest.Lane(b) == 0
                ? b with { OrderedRelics = [vial], OrderedEntries = [] } : b).ToArray()
        } };
        var sparse = new OrderedPartyAuthority(ordered.Players, ordered.UnlockProvenance, sparseWorld, ordered.UnlockSources);
        var sparseInput = SearchSelectivityInput.From(full with { Context = full.Context with { Party = sparse } });
        Check(!TreasureRelicProbability.Estimate(sparseInput).IsPriced &&
            PartyFirstChest.Predict(sparse, runtime.Profile.ComputeRootSeed(first), []).Offers.SequenceEqual([vial, vial]),
            "two Common draws can refresh a one-entry bucket, so the linear marginal does not apply");
        var tree = (SceneTree)Engine.GetMainLoop();
        var scene = new Control { Size = new(1600, 900) };
        tree.CurrentScene.AddChild(scene);
        string directory = Path.Combine(OS.GetUserDataDir(), Guid.NewGuid().ToString("N"));
        var store = SearchWorkspace.Open(directory);
        store.SetLanguageOverride("en");
        store.SetDisplayRange(RecordDisplayPage.Results, RecordDisplayRange.All);
        store.SetDisplayRange(RecordDisplayPage.Favorites, RecordDisplayRange.All);
        var shell = new WorkspaceShell();
        shell.InitializeWithPersistence(runtime, directory);
        scene.AddChild(shell);
        shell.Open();
        store.InitializeWorkbenchCursor();
        async Task Settle()
        {
            for (int frame = 0; frame < 8; frame++) await scene.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        T Field<T>(object instance, string name) => (T)AccessTools.Field(instance.GetType(), name).GetValue(instance)!;
        T Named<T>(string name) where T : Node => (T?)shell.FindChild(name, true, false)
            ?? throw new InvalidOperationException("Missing " + name);
        void Click(string name) => Named<Button>(name).EmitSignal(BaseButton.SignalName.Pressed);
        var names = RuntimeGameContentNameResolver.Create("en");
        string Relic(string id) => names.Resolve(new("RELIC", id), GameContentKind.Relic);
        async Task Open(SearchResultAction row)
        {
            AccessTools.Method(typeof(WorkspaceShell), "OpenSearchResult").Invoke(shell, [row]);
            await Settle();
        }
        string[] ChestNames() => Named<GridContainer>("PartyChestOffers").FindChildren("*", "Label", true, false)
            .OfType<Label>().Select(l => l.Text).ToArray();
        try
        {
            var frame = Field<QueryWorkbenchFrame>(shell, "_references");
            var editor = Field<RelicSequenceSearchEditor>(frame, "_relicEditor");
            frame.RestoreDraft(Party(2));
            frame.Refresh("en", JsonUiTextProvider.CreateUi13("en"));
            AccessTools.Method(typeof(QueryWorkbenchFrame), "SelectDomain").Invoke(frame, ["relics"]);
            await Settle();
            Click("TreasureRelicTab"); await Settle();
            Check(!Named<Button>("TreasureChooseTarget1").Disabled && editor.IsPartyChestPage, "shared picker available");
            Click("TreasureChooseTarget1"); await Settle();
            var picker = Field<ObjectPickerPanel>(editor, "_picker");
            Button? Pick(string id) => picker.FindChildren("*", "Button", true, false).OfType<Button>()
                .SingleOrDefault(button => button.GetChildren().OfType<Label>().Any(label => label.Text == Relic(id)));
            Check(picker.Visible && Pick("BLOOD_VIAL") != null && Pick("WINGED_BOOTS") == null && Pick("SILVER_CRUCIBLE") == null,
                "actual picker draws from eligible shared buckets");
            Pick("BLOOD_VIAL")!.EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            bool Captured() => frame.CaptureDraft().Query is { TreasureRelics.Slots: [{ Entry: "BLOOD_VIAL" }, null] } q &&
                q.Players.All(p => p.Conditions.TreasureRelics == null);
            Check(Captured(), "top-level authored chest");
            Click("SearchPlayer1"); await Settle();
            Check(Captured(), "retained across seat switch");
            frame.ClearCategoryConditions(); await Settle();
            Check(!Captured(), "clear only shared chest");
            frame.UndoClearConditions(); await Settle();
            Check(Captured(), "restore shared chest");
            var saved = store.Presets.SaveUserPreset("Party chest", "", [], frame.CapturePreset(frame.CaptureDraft()));
            var decoded = SearchPresetShare.Decode(SearchPresetShare.Encode(saved), "en");
            frame.ClearAllConditions(); await Settle();
            frame.ApplyPreset(decoded); await Settle();
            Check(Captured(), "save, share, apply");
            Click("TreasureChooseTarget2"); await Settle();
            Check(picker.Visible && Pick("BLOOD_VIAL") == null, "one distinct shared target per selection");
            Pick("PENDULUM")!.EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            bool Both() => frame.CaptureDraft().Query.TreasureRelics is
                { OrderMode: TreasureRelicOrderMode.PartyAll, Slots: [{ Entry: "BLOOD_VIAL" }, { Entry: "PENDULUM" }] };
            Check(Both() && shell.FindChild("TreasureChooseTarget3", true, false) == null, "two targets fit two seats");
            Click("SearchPlayer1"); await Settle();
            frame.ClearCategoryConditions(); await Settle();
            Check(frame.CaptureDraft().Query.TreasureRelics is null, "clear all row goals");
            frame.UndoClearConditions(); await Settle();
            Check(Both(), "undo restores both targets");
            var savedChecks = await frame.CheckSavedSeeds(pair, "party-pair", [path, first], CancellationToken.None);
            Check(savedChecks[path].EffectiveValidationDisposition == SearchDisposition.Match &&
                savedChecks[first].EffectiveValidationDisposition == SearchDisposition.NoMatch && Both(),
                "saved seed recheck uses the pair in the source, not the current editor");
            var sharedPair = store.Presets.SaveUserPreset("Shared pair", "", [], frame.CapturePreset(frame.CaptureDraft()));
            Click("TreasureClearTarget1"); await Settle();
            Check(frame.CaptureDraft().Query.TreasureRelics is
                { OrderMode: TreasureRelicOrderMode.Ordered, Slots: [{ Entry: "PENDULUM" }, null] },
                "deleting the first goal compacts back to the original one-target form");
            var four = Goals(Party(4), "PENDULUM", "BLOOD_VIAL", "UNSETTLING_LAMP", "GAMBLING_CHIP");
            frame.RestoreDraft(four);
            frame.Refresh("zh", JsonUiTextProvider.CreateUi13("zh"));
            await Settle();
            var fourPreset = store.Presets.SaveUserPreset("Four", "", [], frame.CapturePreset(frame.CaptureDraft()));
            frame.ApplyPreset(SearchPresetShare.Decode(SearchPresetShare.Encode(fourPreset), "zh")); await Settle();
            bool Four() => frame.CaptureDraft().Query.TreasureRelics is { Count: 4 } all &&
                all.Slots.SequenceEqual(four.Query.TreasureRelics!.Slots);
            Check(Four() && Named<Button>("TreasureChooseTarget4").IsVisibleInTree(), "all four goals in the restored editor");
            var rects = Enumerable.Range(1, 4).Select(i => Named<Control>("TreasureTargetSlot" + i).GetGlobalRect()).ToArray();
            Check(rects.Where((rect, i) => rects.Take(i).Any(other => rect.Intersects(other))).Count() == 0,
                "four targets have separate positions");
            Named<OptionButton>("PartyPlayerCount").EmitSignal(OptionButton.SignalName.ItemSelected, 0L); await Settle();
            Check(Four() && frame.CaptureDraft().Players.Count == 2 &&
                editor.FindChildren("*", "Label", true, false).OfType<Label>().Any(l =>
                    l.Text == JsonUiTextProvider.CreateUi13("zh").Get("query.treasure.party.capacity")),
                "party resize keeps excess goals visible and explains capacity");
            Named<OptionButton>("PartyPlayerCount").EmitSignal(OptionButton.SignalName.ItemSelected, 2L); await Settle();
            Check(Four() && frame.CaptureDraft().Players.Count == 4, "restore the party, not a truncated request");
            frame.Refresh("en", JsonUiTextProvider.CreateUi13("en"));
            frame.ApplyPreset(SearchPresetShare.Decode(SearchPresetShare.Encode(sharedPair), "en")); await Settle();
            Check(Both(), "two-goal share and restore");
            var draft = frame.CaptureDraft();
            Check(SearchConditionSummary.HistoryTitle(draft, "en", names).Contains("First party chest"), "shared title");
            var (plan, hit) = Evaluate(first, draft);
            Check(hit.ValidationDisposition == SearchDisposition.Match, "reused shared search");
            var prepared = store.PrepareSearchStart(draft, plan, SeedLibraryContextCapture.ForSearch(draft, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(hit, plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            frame.ShowCurrentSessionResults(); await Settle();
            var hitRow = frame.FindChildren("*", "Label", owned: false).Cast<Label>().Single(l => l.Name == "ResultSeed" && (l.Text == first || l.Text.StartsWith(first + " · "))).GetParent();
            hitRow.GetChildren().OfType<Button>().Single(b => b.Text == JsonUiTextProvider.CreateUi13("en").Get("integration.analyze"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            var tiles = Named<GridContainer>("PartyChestOffers");
            Check(tiles.IsVisibleInTree() && tiles.GetChildCount() == 2 && tiles.FindChildren("*", "Label", true, false)
                .OfType<Label>().Select(l => l.Text).SequenceEqual([Relic("PENDULUM"), Relic("BLOOD_VIAL")]) &&
                Named<Label>("PartyChestSearchScope").Text.Contains(Relic("BLOOD_VIAL")) &&
                Named<Label>("PartyChestSearchScope").Text.Contains(Relic("PENDULUM")) &&
                Named<Label>("PartyChestComparison").Text == JsonUiTextProvider.CreateUi13("en").Get("predictor.treasure.party.all"),
                "fresh result opens the complete shared row");
            await Open(store.ResultAction(store.DisplayResults.Single(r => r.Seed == first)) with { Live = null });
            Check(Named<Label>("PartyChestSearchScope").Text.Contains(Relic("PENDULUM")) &&
                Named<Label>("PartyChestSearchScope").Text.Contains(Relic("BLOOD_VIAL")), "history retains both goals");
            Named<OptionButton>("PredictorPlayer").EmitSignal(OptionButton.SignalName.ItemSelected, 1L); await Settle();
            Check(Named<GridContainer>("PartyChestOffers").GetChildCount() == 2, "second seat uses the same row");
            var pinned = Goals(Capsule("VAJRA"), after.Select(k => k.Entry).ToArray());
            var (pinnedPlan, pinnedHit) = Evaluate(capsule, pinned);
            prepared = store.PrepareSearchStart(pinned, pinnedPlan, SeedLibraryContextCapture.ForSearch(pinned, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(pinnedHit, pinnedPlan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            var row = store.ResultAction(store.DisplayResults.Single(r => r.Seed == capsule));
            await Open(row);
            Check(ChestNames().SequenceEqual(after.Select(k => Relic(k.Entry))) &&
                Named<Label>("PartyChestOpenings").Text.Contains("P1"), "clicked Capsule result includes the actual pickup");
            await Open(row with { Live = null });
            Check(ChestNames().SequenceEqual(after.Select(k => Relic(k.Entry))), "history reconstructs the same openings");
            var library = new SeedLibraryStore(PlayerDataFiles.StateDirectory(directory), []);
            var bookmark = library.Save(row.Result.Seed, row.Context!, "", association: row.Association,
                resultProvenance: row.Provenance, queryIntent: row.Draft);
            store.Workspace.QueryHistory.RemoveAll(h => h.Id == row.HistoryId);
            Field<Button>(shell, "_seeds").EmitSignal(BaseButton.SignalName.Pressed);
            var canvas = Named<SeedLibraryCanvas>("SeedLibraryCanvas");
            canvas.ShowSection(SeedLibraryCanvas.LibrarySection.Favorites);
            await Settle();
            for (int step = 0; step < 80 && !canvas.IsPresentationReady; step++) await Settle();
            canvas.FindChildren("LibraryItem*", "Button", owned: false).OfType<Button>()
                .Single(b => b.GetMeta("entry_id").AsString() == bookmark.Id).EmitSignal(BaseButton.SignalName.Pressed);
            await Settle();
            for (int step = 0; step < 80 && !canvas.IsPresentationReady; step++) await Settle();
            Click("PredictFavorite"); await Settle();
            Check(ChestNames().SequenceEqual(after.Select(k => Relic(k.Entry))) &&
                after.All(k => Named<Label>("PartyChestSearchScope").Text.Contains(Relic(k.Entry))), "favorite retains its source after history removal");
            prepared = store.PrepareSearchStart(secondDraft, secondHit.Plan, SeedLibraryContextCapture.ForSearch(secondDraft, runtime));
            store.BindPreparedResultWorkspace(prepared);
            store.AppendResult(secondHit.Hit, secondHit.Plan.Model.CompiledSearch.SemanticFingerprint, prepared.History, prepared.Batch);
            await Open(store.ResultAction(store.DisplayResults.Single(r => r.Seed == second)));
            Check(ChestNames().SequenceEqual(afterSecond.Select(k => Relic(k.Entry))) &&
                Named<Label>("PartyChestOpenings").Text.Contains("P2"), "P1 view replays P2's actual shared bag changes");
            var controller = Field<AnalysisPageController>(shell, "_predictorController");
            var page = Field<AnalysisPage>(shell, "_predictor");
            controller.ClearSeedLibraryOverrides();
            controller.SetPartyDraft(Party(2), capsule);
            await Settle();
            Check(ChestNames().SequenceEqual(before.Select(k => Relic(k.Entry))) &&
                shell.FindChild("PartyChestSearchScope", true, false) == null, "manual prediction ignores auto-selected openings and stale targets");
            Click("ShopPreviewTab"); await Settle();
            Check(Named<GridContainer>("RelicBagPreviews").GetChildCount() == 1 &&
                Named<Control>("PlayerRelicBagPreview").IsVisibleInTree(), "party shop keeps personal bag only");
            Click("FullRelicQueueTab"); await Settle();
            var sharedTitle = JsonUiTextProvider.CreateUi13("en").Get("predictor.chest_shared_bag");
            Check(!page.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.IsVisibleInTree() &&
                l.Text.Contains(sharedTitle)), "party queue must not display the shared bag");
            Click("PartyChestTab"); await Settle();
            Check(ChestNames().SequenceEqual(before.Select(k => Relic(k.Entry))), "first chest survives tab changes");
            var fullChest = page.PartyChest!;
            var partialChest = fullChest() with
            {
                Chest = new([before[0]], "PartyTreasure.DropEligibilityUnknown"),
                Targets = before.ToArray(),
                Verdict = SearchDisposition.Unknown
            };
            page.PartyChest = () => partialChest;
            // Refresh the cached pane as a new prediction would.
            AccessTools.Method(typeof(AnalysisPage), "RenderWorkbench").Invoke(page, null);
            await Settle();
            Check(ChestNames().SequenceEqual([Relic(before[0].Entry)]) &&
                shell.FindChild("PartyChestComparison", true, false) == null,
                "a known draw stays visible without ruling out a target on the unresolved lane");
            page.PartyChest = fullChest;
            AccessTools.Method(typeof(AnalysisPage), "RenderWorkbench").Invoke(page, null);
            await Settle();
            var tabs = Named<HBoxContainer>("PredictorPages");
            tabs.GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            var strip = Field<NeowChoiceStrip>(page, "_neowChoiceStrip");
            var preview = strip.GetChild(0).GetChildren().OfType<Button>().Single(b => b.AccessibilityName == Relic("LARGE_CAPSULE"));
            Check(preview.FindChild("OpeningPreviewOnly", owned: false) is Label { Text: "Preview" } &&
                ((StyleBoxFlat)preview.GetThemeStylebox("normal")).BorderWidthLeft == 0,
                "an automatic preview cannot look like a claimed pickup");
            ((Button)preview.FindChild("Disclosure", owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
            Click("PartyChestShortcut"); await Settle();
            Check(ChestNames().SequenceEqual(before.Select(k => Relic(k.Entry))), "folding a preview does not take a capsule");
            tabs.GetChild<Button>(0).EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            strip.GetChild(0).GetChildren().OfType<Button>().Single(b => b.AccessibilityName == Relic("LARGE_CAPSULE"))
                .EmitSignal(BaseButton.SignalName.Pressed);
            var chosen = strip.GetChild(0).GetChildren().OfType<Button>().Single(b => b.AccessibilityName == Relic("LARGE_CAPSULE"));
            Check(chosen.FindChild("OpeningPreviewOnly", owned: false) == null &&
                ((StyleBoxFlat)chosen.GetThemeStylebox("normal")).BorderWidthLeft == 2, "explicit pickup is framed");
            Click("PartyChestShortcut"); await Settle();
            Check(ChestNames().SequenceEqual(after.Select(k => Relic(k.Entry))), "manual Capsule selection updates the shared row");
            controller.SetPartyDraft(null);
            controller.AnalyzeAdjacentSeed("000000000469");
            await Settle();
            tabs.GetChild<Button>(3).EmitSignal(BaseButton.SignalName.Pressed); await Settle();
            Click("ShopPreviewTab"); await Settle();
            Check(Named<Control>("InitialTreasureRelicEntries").GetChildCount() == 9 &&
                Named<GridContainer>("RelicBagPreviews").GetChildCount() == 2, "solo still shows nine initial chest draws");
            Click("FullRelicQueueTab"); await Settle();
            Check(page.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.IsVisibleInTree() &&
                l.Text.Contains(sharedTitle)), "solo still shows the shared bag");
        }
        finally { shell.CleanupForTopLevelClose(); scene.Free(); }
        Console.WriteLine($"PARTY_FIRST_CHEST_PASS checks={checks} game={version}");
        return 0;
    }
}
