using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Core.Prediction.Profiles;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using System.Text.Json;

internal static class ExactBoundaryChecks
{
    internal static int RunWorldAncientIndependent()
    {
        NativeWorkbenchCheckEnvironment.Initialize("WorldAncientIndependent");
        const string seed = "89D9QQXRLHSR";
        var detection = new GameVersionDetection("0.113.1", "0.113.1", "beta", "native-world-conjunction", true, "");
        var hero = BaseGameModelKeys.Characters.Ironclad;
        int checks = 0;
        void Check(bool pass, string reason)
        {
            checks++;
            if (!pass) throw new InvalidOperationException("WorldAncientIndependent." + reason);
        }
        RuntimeContextAuthoritySnapshot Capture() => RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(
            Beta111Profile.Instance, seed, CharacterIdentity.FromKey(hero), 10, detection.NormalizedVersion,
            predictionGameMode: WorldGameMode.Singleplayer,
            predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest,
            explicitUnlockState: MegaCrit.Sts2.Core.Unlocks.UnlockState.all);
        WorldPredictionResult World(RuntimeContextAuthoritySnapshot authority) => WorldPredictionEngine.Predict(
            Beta111Profile.Instance, seed, 10, 0, hero, authority.WorldAuthority, authority.EffectAuthority);
        var baseline = Capture();
        var before = World(baseline);
        var second = before.Ancients.Single(a => a.Act == 2);
        var third = before.Ancients.Single(a => a.Act == 3);
        Check(second.IdentityPrecision == PredictionPrecision.Exact && third.IdentityPrecision == PredictionPrecision.Exact,
            "Native capture supplies both actual Ancient identities");
        Check(second.AncientKey != third.AncientKey, "The two acts have different generators");
        var option = second.Options.First(o => o.IsVisible && o.OptionPrecision == PredictionPrecision.Exact).OptionKey;
        var native = CreateNativeRun();
        Check(new ModelKey(native.Acts[1].Ancient.Id.Category, native.Acts[1].Ancient.Id.Entry) == second.AncientKey &&
            new ModelKey(native.Acts[2].Ancient.Id.Category, native.Acts[2].Ancient.Id.Entry) == third.AncientKey,
            "Both identities agree with native ordinary run generation");
        var method = HarmonyLib.AccessTools.DeclaredMethod(native.Acts[1].Ancient.GetType(), "GenerateInitialOptions")
            ?? throw new MissingMethodException("Native Ancient generator");
        var harmony = new HarmonyLib.Harmony("rt2.check.world-ancient-independent");
        harmony.Patch(method, postfix: new HarmonyLib.HarmonyMethod(typeof(ExactBoundaryChecks), nameof(ReverseAncientOptions)));
        var actSelection = HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Models.ActModel), "GetRandomList");
        var initialization = HarmonyLib.AccessTools.Method(typeof(MegaCrit.Sts2.Core.Runs.RunManager), "InitializeNewRun");
        var observation = new HarmonyLib.HarmonyMethod(typeof(ExactBoundaryChecks), nameof(ObserveGeneration));
        try
        {
            harmony.Patch(actSelection, postfix: observation);
            harmony.Patch(initialization, postfix: observation);
            var captured = Capture();
            var observed = World(captured);
            var menu = observed.Ancients.Single(a => a.Act == 2);
            Check(menu.IdentityPrecision == PredictionPrecision.Exact && menu.AncientKey == second.AncientKey &&
                menu.Options.Where(o => o.IsVisible).Select(o => o.OptionKey)
                    .SequenceEqual(second.Options.Where(o => o.IsVisible).Select(o => o.OptionKey)),
                "The model uses the readable menu inputs with its own generation rules");
            Check(observed.Ancients.Single(a => a.Act == 3).AncientKey == third.AncientKey,
                "The other Ancient identity remains independently exact");
            var context = new SearchContext(RuntimeProfileId.Beta111, hero, 10, captured, detection,
                SearchEvaluationAssumptions.BroadDefault);
            var secondCondition = new AncientSearchBranchCondition(2, second.AncientKey, [option], []);
            var wrong = baseline.WorldAuthority!.Beta109Generation!.OrderedActCatalog
                .Where(a => a.Act == 3).SelectMany(a => a.OrderedAncients)
                .Concat(baseline.WorldAuthority.Beta109Generation.SharedAncients)
                .First(key => key != third.AncientKey && key != second.AncientKey);
            SearchQuery Query(ModelKey requiredThird) => SearchQuery.Empty with
            {
                AncientBranches = [secondCondition, new(3, requiredThird, [], [])]
            };
            PreparedSearch Prepare(SearchQuery query)
            {
                var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new(seed, 1, 1, 1));
                Check(prepared.Success, "Authored two-act query prepares: " + prepared.Issue);
                return prepared.Plan!;
            }
            var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
            var complete = ProductionExactSearchEvaluator.Evaluate(Prepare(Query(third.AncientKey)).Model, input);
            Check(complete.IsMatch, "Exact confirms the whole request in the model with the generator patch installed");

            // Control for a genuinely unreadable catalog at the same second-act menu.
            var world = captured.WorldAuthority!;
            var generation = world.Beta109Generation!;
            context = context with { Authority = captured.WithWorldAuthority(world with
            {
                Beta109Generation = generation with
                {
                    AncientEventContexts = generation.AncientEventContexts.Select(c =>
                        c.Act == 2 && c.AncientKey == second.AncientKey ? c with { Catalog = null } : c).ToArray()
                }
            }) };
            var only = ProductionExactSearchEvaluator.Evaluate(Prepare(SearchQuery.Empty with { AncientBranches = [secondCondition] }).Model, input);
            var matching = ProductionExactSearchEvaluator.Evaluate(Prepare(Query(third.AncientKey)).Model, input);
            Check(only.Evaluation.Disposition == SearchDisposition.Unknown &&
                matching.Evaluation.Disposition == only.Evaluation.Disposition && matching.FailureCode == only.FailureCode &&
                matching.Evaluation.Witnesses.Count == 0,
                "A matching later identity keeps the actual unresolved menu cause without confirming the group");
            var authored = Query(wrong);
            var json = RolltheSpire2.Ui.Persistence.SearchPresetStore.CreateJsonOptions();
            var restored = JsonSerializer.Deserialize<SearchQuery>(JsonSerializer.Serialize(authored, json), json)!;
            Check(restored.AncientBranches.Count == 2 && restored.AncientBranches[0].OptionAny.SequenceEqual([option]),
                "Reopened query retains both acts and the unresolved authored option");
            var plan = Prepare(restored);
            var rejected = ProductionExactSearchEvaluator.Evaluate(plan.Model, input);
            Console.WriteLine($"WORLD_ANCIENT_CONJUNCTION seed={seed};act2={second.AncientKey};option={option};act3={third.AncientKey};required3={wrong};only={only.Evaluation.Disposition};combined={rejected.Evaluation.Disposition};reason={rejected.FailureCode}");
            var noFilters = FamilyPlanner.InOrder([]);
            var session = new ProductionSearchSession(plan, noFilters,
                FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, noFilters), noFilters), 8, 8, null, "");
            try
            {
                Check(session.Completion.Wait(15000), "Direct Exact search completes");
                bool emitted = session.TryReadCandidate(out var candidate);
                Console.WriteLine($"WORLD_ANCIENT_SESSION emitted={emitted};disposition={candidate?.ValidationDisposition};state={session.GetProgress().State}");
                Check(rejected.Evaluation.Disposition == SearchDisposition.NoMatch &&
                    rejected.FailureCode == "AncientBranchIdentityRejected:Act3", "A known later mismatch rejects the original conjunction");
                Check(!emitted && session.GetProgress().State == SearchRunState.Completed,
                    "The actual unfiltered search does not deliver the disproven seed as unverified");
            }
            finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        }
        finally
        {
            foreach (var target in new[] { method, actSelection, initialization })
                harmony.Unpatch(target, HarmonyLib.HarmonyPatchType.Postfix, harmony.Id);
        }
        Console.WriteLine($"WorldAncientIndependent checks={checks};PASS;input=native-capture+ordinary-run+generator-postfix");
        return 0;

        MegaCrit.Sts2.Core.Runs.RunState CreateNativeRun()
        {
            var character = MegaCrit.Sts2.Core.Models.ModelDb.Character<MegaCrit.Sts2.Core.Models.Characters.Ironclad>();
            var player = MegaCrit.Sts2.Core.Entities.Players.Player.CreateForNewRun(character, MegaCrit.Sts2.Core.Unlocks.UnlockState.all, 1);
            var runType = typeof(MegaCrit.Sts2.Core.Runs.RunState);
            var run = (MegaCrit.Sts2.Core.Runs.RunState)runType.GetMethod("CreateForNewRun")!.Invoke(null,
                [new[] { player }, MegaCrit.Sts2.Core.Models.ActModel.GetDefaultList().Select(a => a.ToMutable()).ToArray(),
                    Array.Empty<MegaCrit.Sts2.Core.Models.ModifierModel>(), MegaCrit.Sts2.Core.Runs.GameMode.Standard, false, 10, seed])!;
            run.ExtraFields.StartedWithNeow = true;
            run.SharedRelicGrabBag.Populate(MegaCrit.Sts2.Core.Models.ModelDb.RelicPool<MegaCrit.Sts2.Core.Models.RelicPools.SharedRelicPool>()
                .GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
            player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            foreach (var model in (IEnumerable<MegaCrit.Sts2.Core.Models.AbstractModel>)runType.GetProperty("RunModels")!.GetValue(run)!)
                model.GetType().GetMethod("OnRunCreated", [runType])!.Invoke(model, [run]);
            // RunManager owns the shared-Ancient allocation before each act's
            // rooms. Calling ActModel.GenerateRooms alone skips that real RNG.
            const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var manager = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            var state = manager.GetType().GetProperty("State", members)!;
            var ascension = manager.GetType().GetProperty("AscensionManager", members)!;
            var oldState = state.GetValue(manager);
            var oldAscension = ascension.GetValue(manager);
            try
            {
                state.SetValue(manager, run);
                ascension.SetValue(manager, NativeGameFixture.StandardAscension(10));
                manager.GenerateRooms();
            }
            finally { state.SetValue(manager, oldState); ascension.SetValue(manager, oldAscension); }
            return run;
        }
    }

    private static void ReverseAncientOptions(ref IReadOnlyList<MegaCrit.Sts2.Core.Events.EventOption> __result) =>
        __result = __result.Reverse().ToArray();

    private static void ObserveGeneration() { }

    internal static int RunReplayNonHitSample()
    {
        string start = "000000000000";
        var basis = Beta109WorldFixtureFactory.Create();
        var complete = basis with { CapturedProfileId = RuntimeProfileId.Beta111,
            Beta109Generation = basis.Beta109Generation! with
            {
                Profile = RuntimeProfileId.Beta111, RngSemantics = RngSemanticProfileId.Modern113,
                WorldGenerationHooksExact = true, FixtureValidationStatus = Beta109FixtureValidationStatus.VerifiedRealGame,
                VerifiedRealGameFixtureIds = ["ancient-identity:synthetic"],
                OrderedActCatalog = basis.Beta109Generation!.OrderedActCatalog.Select(act => act.Act switch
                {
                    1 => act with { OrderedAncients = [] },
                    2 => act with { OrderedAncients = [new("EVENT", "DARV"), ..act.OrderedAncients] },
                    _ => act
                }).ToArray()
            } };
        var fixture = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Defect, 10, 0, 1, "0.113.1");
        var context = new SearchContext(RuntimeProfileId.Beta111, fixture.Character.CharacterKey, 10,
            fixture.WithWorldAuthority(complete),
            new("0.113.1", "0.113.1", "beta", "model-sample", true, ""), SearchEvaluationAssumptions.BroadDefault);
        var query = SearchQuery.Empty with
        {
            AncientBranches = [new(2, new("EVENT", "PAEL"), [new("RELIC", "PAELS_GROWTH")], [])]
        };
        PreparedSearch Compile(WorldAuthoritySnapshot world, string seed, long count)
        {
            var compiled = SearchCompiler.Compile(query, context with { Authority = fixture.WithWorldAuthority(world) });
            var preparation = SearchPreparationCompiler.Compile(compiled, new(seed, count, 1, 1));
            return preparation.Plan ?? throw new InvalidOperationException(preparation.Issue);
        }
        void Check(bool condition, string issue)
        {
            if (!condition) throw new InvalidOperationException(issue);
        }
        var unknown = complete with { Beta109Generation = complete.Beta109Generation! with
        {
            WorldGenerationHooksExact = false, RoomReplayAssumption = "RoomGenerationMethodPatched:RunManager.GenerateRooms"
        } };
        var basisPlan = Compile(unknown, start, 3);
        const int initialCount = 3;
        const int resumedCount = 2;
        var consecutiveNonHits = 0;
        ulong startOrdinal = 0;
        for (ulong ordinal = 0; ordinal < 256 && consecutiveNonHits < initialCount + resumedCount; ordinal++)
        {
            var seed = Beta110SeedCodec.FormatOrdinal(ordinal);
            var result = ProductionExactSearchEvaluator.EvaluateCandidate(basisPlan.Model,
                TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed));
            if (result.Evaluation is { Disposition: SearchDisposition.Unknown, ReplayEstimate.Disposition: SearchDisposition.NoMatch })
            {
                if (consecutiveNonHits++ == 0) startOrdinal = ordinal;
            }
            else consecutiveNonHits = 0;
        }
        Check(consecutiveNonHits == initialCount + resumedCount, "Fixture requires a contiguous all-model-negative scan");
        start = Beta110SeedCodec.FormatOrdinal(startOrdinal);
        var plan = Compile(unknown, start, initialCount);
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, start);
        var evaluated = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model, input);
        Console.WriteLine($"strict={evaluated.Evaluation.Disposition};model={evaluated.Evaluation.ReplayEstimate?.Disposition};" +
            $"strictReason={evaluated.Evaluation.FailureCode};modelReason={evaluated.Evaluation.ReplayEstimate?.Issue}");
        Check(evaluated.Evaluation is { Disposition: SearchDisposition.Unknown, ReplayEstimate.Disposition: SearchDisposition.NoMatch },
            "Fixture requires a real strict Unknown and conditional NoMatch");
        var exactDraws = Enumerable.Range(1, 8).Select(ordinal => new FishingRodDrawRequirement(ordinal, 2)).ToArray();
        Check(!FishingRodDrawResearch.Matches(input.RootHash, exactDraws), "Fixture requires an independent root-local rejection");
        var withContradiction = query with { FishingRodDrawResearch = true, FishingRodDrawRequirements = exactDraws };
        var contradicted = SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(withContradiction, plan.Model.CompiledSearch.Context), plan.RunOptions).Plan!;
        var strictReject = ProductionExactSearchEvaluator.EvaluateCandidate(contradicted.Model, input);
        Check(strictReject.Evaluation.Disposition == SearchDisposition.NoMatch && strictReject.Evaluation.ReplayEstimate is null &&
            strictReject.FailureCode == FishingRodDrawResearch.Id + ".DrawsRejected",
            "An independent strict rejection of the original request cannot be retained as a model non-hit sample");
        var session = FamilyExecutionCoordinator.Start(plan, queueCapacity: 8, gpuAvailable: false);
        Check(session.Completion.Wait(10000), "Finite scan completes without a model hit");
        Check(session.TryReadCandidate(out var sample) && sample!.IsUnverified &&
            sample.Evaluation.ReplayEstimate?.Disposition == SearchDisposition.NoMatch,
            "Actual coordinator delivers an inspectable sample for an all-model-negative scan");
        Check(!session.TryReadCandidate(out _) &&
            session.GetProgress() is { ScannedCount: 3, ModeledNonHitCount: 3, TargetCandidateCount: 0, ModeledNonHitSampleCount: 1 },
            "Sample neither fills target nor hides scanning progress");
        var withoutReceipt = session.CaptureContinuation()!;
        Check(withoutReceipt.UnreceivedOrdinals?.Count == 1 && !withoutReceipt.ModeledNonHitSampleReceived,
            "Checkpoint retains undelivered sample before receipt");
        var interruptedPlan = Compile(unknown, Beta110SeedCodec.FormatOrdinal(withoutReceipt.NextOrdinal), initialCount);
        var interrupted = FamilyExecutionCoordinator.Start(interruptedPlan, queueCapacity: 8, gpuAvailable: false, continuation: withoutReceipt);
        Check(interrupted.Completion.Wait(10000) && interrupted.TryReadCandidate(out var redelivered) &&
            redelivered!.Seed == sample!.Seed && !interrupted.TryReadCandidate(out _),
            "Resumption re-delivers an outstanding sample exactly once");
        interrupted.DisposeAsync().AsTask().GetAwaiter().GetResult();
        session.AcknowledgeCandidate(sample!.Seed);
        var checkpoint = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(session.CaptureContinuation()))!;
        Check(checkpoint.ModeledNonHitSampleReceived && checkpoint.NextOrdinal == startOrdinal + initialCount,
            "Receipt commits the sample and the finite scan frontier");
        session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        var resumedPlan = Compile(unknown, Beta110SeedCodec.FormatOrdinal(checkpoint.NextOrdinal), resumedCount);
        var resumed = FamilyExecutionCoordinator.Start(resumedPlan, queueCapacity: 8, gpuAvailable: false, continuation: checkpoint);
        Check(resumed.Completion.Wait(10000) && !resumed.TryReadCandidate(out _) &&
            resumed.GetProgress() is { ScannedCount: 2, ModeledNonHitCount: 2, ModeledNonHitSampleReceived: true },
            "Resuming continues searching without accumulating sample rows");
        resumed.DisposeAsync().AsTask().GetAwaiter().GetResult();
        // This deliberately malformed optional premise is a controlled fault, not an observed game capture.
        var failedReplay = unknown with { Beta109Generation = unknown.Beta109Generation! with { RoomReplayAssumption = null! } };
        var failedPlan = Compile(failedReplay, start, 1);
        var failed = FamilyExecutionCoordinator.Start(failedPlan, queueCapacity: 8, gpuAvailable: false);
        Check(failed.Completion.Wait(10000) && failed.TryReadCandidate(out var retained) &&
            retained!.Evaluation is { Disposition: SearchDisposition.Unknown, ReplayEstimate.Disposition: SearchDisposition.Unknown } &&
            retained.Evaluation.ReplayEstimate.Issue.Contains(nameof(NullReferenceException), StringComparison.Ordinal) &&
            failed.GetProgress().PendingCandidateCount == 0,
            "A failure inside optional replay preserves the original strict unknown and carries its cause");
        failed.DisposeAsync().AsTask().GetAwaiter().GetResult();
        var damaged = fixture.WithWorldAuthority(failedReplay);
        Check(SeedPredictionRequest.TryCreate(start, damaged.Character, 10, 1, 0, damaged,
            AncientOptionConditionProfile.BroadDefault, SeedPredictionDomainSelection.All, false, out var analysis, out _),
            "The seed-analysis request can use the same damaged optional premise");
        var facts = Beta111PredictionProfile.Instance.Observe(analysis!, failedPlan.Model.Detection);
        var openingOnly = Beta111PredictionProfile.Instance.Observe(
            analysis!.ForModelReplay(damaged, SeedPredictionDomainSelection.Neow), failedPlan.Model.Detection);
        Check(facts.Neow?.Choices.Count == 3 && facts.Diagnostics.Any(d => d.Value.Contains("AnalysisModelReplay:") &&
            d.Value.Contains("NullReferenceException")) && openingOnly.Neow?.Choices.Count == 3 &&
            !openingOnly.Diagnostics.Any(d => d.Value.Contains("AnalysisModelReplay:")),
            "A failed world replay preserves independent analysis results and is never prepared for opening-only analysis");
        Console.WriteLine("ReplayNonHitSample PASS");
        return 0;
    }

    internal static int RunCancellation()
    {
        int checks = 0;
        void Check(bool value, string name) { checks++; if (!value) throw new InvalidOperationException(name); }
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(Path.Combine(
            Environment.CurrentDirectory, "tools/ProductionSearchHost/Corpus/v1/context.json")).Context;
        var plan = SearchPreparationCompiler.Compile(SearchCompiler.Compile(SearchQuery.Empty, context),
            new("000000000000", 2, 1, 2)).Plan!;
        var positive = ProductionExactSearchEvaluator.Evaluate(plan.Model,
            TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, plan.CanonicalStartSeed));
        Check(positive.IsMatch, "Cancellation fixture uses a real Exact Match");
        CheckExactCancellationWindow(plan, Check);
        CheckStoppedExact(plan, positive, Check);
        CheckCandidatePublication(plan, positive, 0, Check);
        Console.WriteLine($"ExactCancellation checks={checks};PASS");
        return 0;
    }

    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string name) { checks++; if (!value) throw new InvalidOperationException(name); }
        var packed = Enumerable.Range(0, 65536).Select(i => unchecked((uint)(i * 2654435761L))).Concat(new uint[] { 0, 0, uint.MaxValue }).ToArray();
        var sortedReference = packed.Order().ToArray();
        NeowFamilyGpuExecutor.SortLargePackedOrdinals(packed);
        Check(packed.SequenceEqual(sortedReference), "Packed N boundary preserves every ordinal, duplicate and out-of-range value");
        string corpus = Path.Combine(Environment.CurrentDirectory, "tools/ProductionSearchHost/Corpus");
        var context = ProductionSearchReplay.Read<ProductionSearchReplayContext>(Path.Combine(corpus,"v1/context.json")).Context;
        var workload = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(Path.Combine(corpus,"classic-product-v1/B-SourceCapsules-positive.json"));
        var plan = SearchPreparationCompiler.Compile(SearchCompiler.Compile(workload.Query, context),
            workload.Options with { ScanCount=8, TargetMatchCount=100, WorkerCount=4 }).Plan!;
        TrustedRootHashInput Input(string seed) => TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,seed);
        var positive = ProductionExactSearchEvaluator.Evaluate(plan.Model,Input(plan.CanonicalStartSeed));
        Check(positive.IsMatch && positive.Evaluation.Witnesses.Count>0,"Real Exact positive fixture");
        CheckPreparedOpeningReuse(context, plan.CanonicalStartSeed, corpus, Check);
        var bonesChoice = positive.Facts!.Neow!.Choices.First(c => c.BonesOutcome is not null);
        CheckMissingBonesOutcome(context, bonesChoice, Check);
        var actualOpening = bonesChoice.BonesOutcome!.OriginalRoutes.Last();
        var authoredOpening = SearchQuery.Empty with { OpeningRoute = new(bonesChoice.RelicKey),
            OpeningRouteRelicRequirement = new(bonesChoice.RelicKey, actualOpening.AcquisitionOrder, BonesRouteOrderMode.ExactOrder) };
        var selection = RolltheSpire2.Ui.Controllers.AnalysisPageController.ResolveSearchOpening(positive.Facts, authoredOpening);
        Check(selection.Available && selection.ChoiceSlot == bonesChoice.SlotIndex &&
            selection.Route == (actualOpening.OpeningRewardContinuation?.Route.RouteId ?? actualOpening.RouteId),
            "Unverified opening navigation selects the actual requested Bones order");
        var missingOpening = authoredOpening with { OpeningRoute = new(new ModelKey("RELIC", "MISSING_OPENING")) };
        Check(!RolltheSpire2.Ui.Controllers.AnalysisPageController.ResolveSearchOpening(positive.Facts, missingOpening).Available,
            "Absent authored opening is reported unavailable, never manufactured");
        var injected = new Beta111PredictionProfile((_,_,_,_) => throw new InvalidOperationException("InjectedAnalyzerFailure"));
        var failed = injected.Observe(positive.Request!,plan.Model.Detection);
        var quietPlan = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch, plan.RunOptions with { IncludeDiagnostics=false }).Plan!;
        var quietPositive = ProductionExactSearchEvaluator.Evaluate(quietPlan.Model,Input(plan.CanonicalStartSeed));
        var quietFailed = injected.Observe(quietPositive.Request!,plan.Model.Detection);
        Check(!quietPositive.Request!.IncludeDiagnostics && quietFailed.Diagnostics.Any(d=>d.Value.Contains("InjectedAnalyzerFailure")),"Failure evidence survives diagnostics off");
        var semanticUnknown = SeedPredictionFactsFactory.Create(positive.Request!,plan.Model.Detection,plan.Model.ProfileId,"UnknownFixture",plan.CanonicalStartSeed,[],
            [new PredictionWarning(PredictionWarningCode.SnapshotAuthorityIncomplete)],[],SeedPredictionInputStatus.Unknown);
        ProductionExactSearchEvaluator.ThrowIfPredictionFailed(semanticUnknown);checks++;
        Check(failed.Warnings.Any(w=>w.Code==PredictionWarningCode.AnalysisFailed),"Typed analyzer failure document");
        var all = positive.Request!.ForModelReplay(positive.Request.Authority, SeedPredictionDomainSelection.All);
        var ordinary = Beta111PredictionProfile.Instance.Observe(all, plan.Model.Detection);
        var partial = injected.Observe(all, plan.Model.Detection);
        Check(partial.InputStatus == SeedPredictionInputStatus.Ready && partial.Neow?.IssueCode == "AnalysisDomainFailed:Neow" &&
            partial.CombatRewards?.IssueCode == "NeowPrerequisite:AnalysisDomainFailed:Neow" &&
            partial.World is not null && partial.World.Bosses.Select(b => b.BossKey).SequenceEqual(ordinary.World!.Bosses.Select(b => b.BossKey)) &&
            partial.Relics is not null && partial.Relics.Status == ordinary.Relics!.Status &&
            partial.Diagnostics.Any(d => d.Value.Contains("InjectedAnalyzerFailure")),
            "Analysis isolates a throwing opening observation and keeps world, relics and the original cause");
        try { ProductionExactSearchEvaluator.ThrowIfPredictionFailed(failed); throw new Exception("Missing fatal"); }
        catch(InvalidOperationException ex) { Check(ex.Message.Contains("InjectedAnalyzerFailure") && ex.Message.Contains("ExactBoundaryChecks"),"Original exception and stack retained"); }
        var cancelled = new Beta111PredictionProfile((_,_,_,_) => throw new OperationCanceledException("InjectedCancellation"));
        try { cancelled.Observe(positive.Request!,plan.Model.Detection); throw new Exception("Cancellation swallowed"); }
        catch(OperationCanceledException) { checks++; }
        var preparedChoices = positive.Facts.Neow!.Choices.ToArray();
        var reusedFailure = injected.ObserveFromRootHash(positive.Request!, plan.Model.Detection, Input(plan.CanonicalStartSeed), preparedChoices);
        Check(reusedFailure.Warnings.Any(w => w.Code == PredictionWarningCode.AnalysisFailed) &&
            reusedFailure.Diagnostics.Any(d => d.Value.Contains("InjectedAnalyzerFailure")),
            "Prepared openings retain the original identity failure and evidence");
        try { cancelled.ObserveFromRootHash(positive.Request!, plan.Model.Detection, Input(plan.CanonicalStartSeed), preparedChoices); throw new Exception("Prepared opening swallowed cancellation"); }
        catch(OperationCanceledException) { checks++; }

        ulong start=0; foreach(char c in plan.CanonicalStartSeed) start=checked(start*34+(uint)"0123456789ABCDEFGHJKLMNPQRSTUVWXYZ".IndexOf(c));
        CheckCandidatePublication(plan, positive, start, Check);
        var unknown=positive with {Evaluation=SearchQueryEvaluation.Unknown("SemanticDetailUnknown")};
        var negativeWorkload=ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(Path.Combine(corpus,"classic-product-v1/B-small-first-positive.json"));
        var negativePlan=SearchPreparationCompiler.Compile(SearchCompiler.Compile(negativeWorkload.Query,context),negativeWorkload.Options).Plan!;
        var noMatch=ProductionExactSearchEvaluator.Evaluate(negativePlan.Model,Input(negativePlan.CanonicalStartSeed));
        Check(noMatch.Evaluation.Disposition==SearchDisposition.NoMatch,"Real source-constrained NoMatch");
        Check(noMatch.Evaluation.RouteRejections.Count > 0 && noMatch.Evaluation.RouteRejections.All(r => r.Reason.Length > 0),
            "Rejected openings preserve actual condition reasons");
        CheckDomainAndRouteUncertainty(context, corpus, Check);
        CheckPartyUnverifiedAuthority(context, Check);
        CheckPartyIndependentMismatch(context, Check);
        // Two four-root windows exercise the public cutoff, concurrent consumer
        // ownership, failure retention and final Exact authority without a GPU.
        var tailRequest = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch, plan.RunOptions with {
            ScanCount = 8, TargetMatchCount = 8, WorkerCount = 1 }).Plan!;
        var tailRoots = Enumerable.Range(0, 8).Select(i => Input(Beta110SeedCodec.FormatOrdinal(start + (ulong)i)).RootHash).ToArray();
        int tailCalls = 0, exactCalls = 0;
        var tailBody = SelectedWorldFault.Describe(plan.Model.ProfileId) with { SmallTailCpuMatcher = root => {
            Interlocked.Increment(ref tailCalls);
            if (root == tailRoots[1]) throw new InvalidOperationException("InjectedTailCheckFailure");
            return root == tailRoots[2];
        }};
        var tailExecution = FamilyPlanner.InOrder([tailBody]) with { AllowSmallCandidateExact = true };
        var issues = RolltheSpire2.Infrastructure.Diagnostics.RuntimeIssueLedger.Current;
        var priorIssueRevision = issues.Revision;
        var tailSession = new ProductionSearchSession(tailRequest, tailExecution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(tailRequest, tailExecution), tailExecution),
            4, 8, null, "", exactEvaluator: (_, input) => {
                Interlocked.Increment(ref exactCalls);
                if (input.RootHash == tailRoots[1]) throw new InvalidOperationException("InjectedFullExactFailure");
                return unknown; });
        try
        {
            Check(tailSession.Completion.Wait(10000) && tailSession.GetProgress().State == SearchRunState.Completed,
                "Small-tail filtering keeps independent candidates after a matcher failure");
            Check(tailCalls == 8 && exactCalls == 2 && tailSession.GetSafeNextOrdinal() == start + 8 &&
                tailSession.TryReadCandidate(out var kept) && kept!.ValidationDisposition == SearchDisposition.Unknown &&
                !tailSession.TryReadCandidate(out _) && tailSession.GetProgress().MatchCount == 0,
                "Full Exact evaluates the failed fast check and the surviving root, retaining the semantic Unknown");
            Check(tailSession.CaptureContinuation()!.PendingCandidates is [var pendingRoot] &&
                pendingRoot.Ordinal == start + 1 && pendingRoot.ExceptionText.Contains("InjectedFullExactFailure"),
                "Only the root whose complete Exact also failed remains pending with the actual cause");
            Check(issues.Snapshot().All(issue => issue.Code != "SearchValidationIncomplete") && issues.Revision > priorIssueRevision,
                "a genuine candidate failure is recorded while the semantic Unknown stays on its result row");
        }
        finally { tailSession.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        var bypassPlan = plan with { RunOptions = plan.RunOptions with { SkipExactValidation = true, TargetMatchCount = 3, WorkerCount = 1 } };
        // This low-level session fixture bypasses Coordinator's plan metadata.
        // Its authored predicates have no selected filtering stage and no Exact.
        var bypassExecution = FamilyPlanner.InOrder([]) with { AllConditionsUnfiltered = true, FinalValidationSkipped = true };
        var bypass = new ProductionSearchSession(bypassPlan, bypassExecution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(bypassPlan, bypassExecution), bypassExecution), 8, 8, null, "",
            exactEvaluator: (_, _) => throw new Exception("Bypass must not invoke Exact"));
        Check(bypass.Completion.Wait(10000), "Candidate mode terminates at its target");
        var unverified = new List<SearchCandidate>();
        while (bypass.TryReadCandidate(out var item)) unverified.Add(item!);
        Check(unverified.Count == 3 && unverified.All(c => c.IsUnverified && c.IsUnfiltered && c.Facts is null && c.Witnesses.Count == 0 && c.MatchEvidence.Count == 0),
            "Raw unfiltered outputs have no manufactured proof or prediction document");
        Check(bypass.GetProgress() is { MatchCount: 0, UnverifiedCandidateCount: 3, TargetCandidateCount: 3, State: SearchRunState.Completed },
            "Explicitly skipping validation stops at the raw candidate target");
        Check(bypass.GetSafeNextOrdinal() == start + 3, "Unverified output advances only the consumed prefix");
        Check(bypass.GetDiagnosticSummary().DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.Match)) == 0,
            "Candidate mode never records a Match");
        bypass.DisposeAsync().AsTask().GetAwaiter().GetResult();
        var diagnosticExecution = FamilyPlanner.InOrder([]);
        var replayPlan = plan with { RunOptions = plan.RunOptions with { TargetMatchCount = 1, WorkerCount = 1 } };
        var replaySession = new ProductionSearchSession(replayPlan, diagnosticExecution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(replayPlan, diagnosticExecution), diagnosticExecution),
            8, 32, null, "", exactEvaluator: (_, input) => unknown with { Evaluation = unknown.Evaluation with {
                ReplayEstimate = new(input.CanonicalSeed == replayPlan.CanonicalStartSeed ? SearchDisposition.NoMatch : SearchDisposition.Match,
                    "UncheckedRoomHook", "", [], []) } });
        Check(replaySession.Completion.Wait(10000), "Conditional model search scans its finite interval");
        Check(replaySession.TryReadCandidate(out var replayMiss) && replayMiss!.Seed == replayPlan.CanonicalStartSeed &&
            replayMiss.IsUnverified && replayMiss.Evaluation.ReplayEstimate?.Disposition == SearchDisposition.NoMatch,
            "A conditional non-hit can be inspected without claiming a strict rejection");
        replaySession.AcknowledgeCandidate(replayMiss!.Seed);
        Check(replaySession.TryReadCandidate(out var replayHit) && replayHit!.Seed != replayPlan.CanonicalStartSeed &&
            replayHit.IsUnverified && replayHit.ValidationIssue == "SemanticDetailUnknown" && replayHit.Witnesses.Count == 0 &&
            replayHit.Evaluation.ReplayEstimate?.Disposition == SearchDisposition.Match, "A conditional hit remains available for inspection");
        Check(replaySession.GetProgress() is { ModeledNonHitCount: 1, ModeledNonHitSampleCount: 1,
            MatchCount: 0, UnverifiedCandidateCount: 2, TargetCandidateCount: 0, ScannedCount: 8 } &&
            replaySession.GetDiagnosticSummary().DispositionCounts.GetValueOrDefault(nameof(SearchDisposition.NoMatch)) == 0,
            "Conditional non-hit stays Unknown and distinct from proven rejections");
        Check(replaySession.CaptureContinuation()?.ModeledNonHitSampleReceived == true,
            "Receiving a conditional non-hit sample records its delivery across continuation");
        replaySession.DisposeAsync().AsTask().GetAwaiter().GetResult();
        var diagnosticSession = new ProductionSearchSession(plan, diagnosticExecution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, diagnosticExecution), diagnosticExecution), 8, 32, null, "",
            exactEvaluator: (_, input) => positive with { Evaluation = SearchQueryEvaluation.NoMatch("seed:" + input.CanonicalSeed) });
        Check(diagnosticSession.Completion.Wait(10000), "Concurrent rejection diagnostics complete");
        var diagnostic = diagnosticSession.GetDiagnosticSummary();
        Check(diagnostic.FirstFailureCode == "seed:" + diagnostic.FirstFailureSeed,
            "First failure code and seed describe the same worker observation");
        diagnosticSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
        foreach(string mode in new[]{"unknown","nomatch","fatal","cancel","cancel-fatal"})
        {
            using var later=new ManualResetEventSlim(); using var entered=new ManualResetEventSlim(); using var release=new ManualResetEventSlim();
            CancellationToken exactToken = default;
            ProductionExactSearchResult Evaluate(SearchModel p,TrustedRootHashInput input)
            {
                ulong ordinal=0; foreach(char c in input.CanonicalSeed) ordinal=checked(ordinal*34+(uint)"0123456789ABCDEFGHJKLMNPQRSTUVWXYZ".IndexOf(c));
                int index=checked((int)(ordinal-start));
                if(mode=="unknown") return unknown;
                if(mode=="nomatch") return noMatch;
                if(index==0) return positive;
                if(index==1)
                {
                    entered.Set();
                    if(!release.Wait(10000)) throw new TimeoutException("Release");
                    if(mode=="fatal" && !later.Wait(10000)) throw new TimeoutException("Later worker");
                    if(mode=="cancel") throw new OperationCanceledException(exactToken);
                    ProductionExactSearchEvaluator.ThrowIfPredictionFailed(failed);
                }
                later.Set(); return unknown;
            }
            var execution=FamilyPlanner.InOrder([]);
            var session=new ProductionSearchSession(plan,execution,FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(plan, execution), execution),8,32,null,"",exactEvaluator:Evaluate,
                beforeExactEvaluate: token => exactToken = token);
            var emitted=new List<SearchCandidate>();
            if(mode is not ("unknown" or "nomatch"))
            {
                Check(entered.Wait(10000),"Concurrent Exact entered");
                Check(SpinWait.SpinUntil(()=>
                {
                    while(session.TryReadCandidate(out var item))
                    {
                        emitted.Add(item!);
                        if(!item!.IsUnverified) return true;
                    }
                    return false;
                },10000),"Positive emitted before failure");
                Check(SpinWait.SpinUntil(()=>session.GetProgress().ScannedCount>=2,10000),"Later ordinal completed while earlier Exact blocked");
                if(mode.StartsWith("cancel")) session.Cancel();
                release.Set();
            }
            Check(session.Completion.Wait(15000),"Session terminates");
            var progress=session.GetProgress();
            bool fatal=mode.Contains("fatal");
            if(mode=="unknown") Check(progress.LastDisposition==SearchDisposition.Unknown,"Semantic Unknown not relabeled NoMatch");
            Check(progress.State==(mode.StartsWith("cancel",StringComparison.Ordinal)?SearchRunState.Cancelled:SearchRunState.Completed),"State "+mode);
            ulong frontier=session.GetSafeNextOrdinal();
            if(mode=="cancel") Check(frontier==start+1,"Actual cancellation leaves the unfinished Exact prefix resumable");
            else if(mode=="cancel-fatal") Check(frontier>=start+2 && frontier<=start+8,
                "Concurrent real failure is accounted as pending; cancellation may leave later publications unfinished");
            else Check(frontier==start+8,"Completed scanning retains the full in-memory frontier "+mode);
            var continuation=session.CaptureContinuation()!;
            Check(continuation.PendingCandidates.Count==(fatal?1:0) && progress.PendingCandidateCount==(fatal?1:0),
                "Only actual candidate faults remain pending "+mode);
            if(fatal)
            {
                var pending=continuation.PendingCandidates.Single();
                Check(pending.Ordinal==start+1 && pending.Seed==Beta110SeedCodec.FormatOrdinal(start+1) &&
                    pending.Stage=="CandidateCheck" && pending.Attempts==1 &&
                    pending.ExceptionText.Contains("InjectedAnalyzerFailure",StringComparison.Ordinal) &&
                    pending.QueryFingerprint==plan.Model.CompiledSearch.SemanticFingerprint && pending.SnapshotFingerprint==plan.SnapshotFingerprint,
                    "Real analyzer failure retains its original cause and seed/context as pending "+mode);
                Check(string.IsNullOrEmpty(progress.FailureCode),"Recoverable candidate fault is not a session execution fault "+mode);
                Check(session.GetDiagnosticSummary().DispositionCounts.Values.Sum()==progress.ScannedCount-1,
                    "Pending failure is not recorded as Match, NoMatch or ordinary Unknown "+mode);
            }
            while(session.TryReadCandidate(out var candidate)) emitted.Add(candidate!);
            foreach(var candidate in emitted)
            {
                if(candidate.ValidationDisposition==SearchDisposition.Unknown)
                    Check(candidate.IsUnverified && ReferenceEquals(candidate.Facts, unknown.Facts) && candidate.Witnesses.Count==0 &&
                        candidate.MatchEvidence.Count==0 && candidate.MatchedRouteIds.Count==0 && candidate.ValidationIssue=="SemanticDetailUnknown",
                        "Checked Unknown delivery retains observed facts and the actual disposition without a Match witness");
                else Check(!candidate.IsUnverified && candidate.ValidationDisposition==SearchDisposition.Match && candidate.Witnesses.Count>0,
                    "Confirmed delivery retains its real Match witness");
            }
            int confirmed=emitted.Count(c=>!c.IsUnverified),unverifiedCount=emitted.Count(c=>c.IsUnverified);
            Check(confirmed==(mode is "unknown" or "nomatch"?0:1),"Already emitted confirmed result preserved");
            Check(progress.MatchCount==confirmed && progress.UnverifiedCandidateCount==unverifiedCount &&
                progress.DeliveredCandidateCount==emitted.Count,"Separate confirmed/unverified/delivered counts "+mode);
            if(mode=="unknown") Check(emitted.Count==8 && unverifiedCount==8,"Checked Unknown seeds are delivered unconfirmed");
            if(mode=="nomatch") Check(emitted.Count==0,"Proven NoMatch seeds remain excluded");
            if(mode=="fatal") Check(unverifiedCount==6 && emitted.Count==7,
                "Later successful checks remain published while the earlier genuine failure stays outside delivery/target counts");
            Check(continuation.NextOrdinal==(emitted.Count==0?frontier:start),
                "Durable frontier remains behind unacknowledged publications "+mode);
            foreach(var candidate in emitted) session.AcknowledgeCandidate(candidate.Seed);
            var received=session.CaptureContinuation()!;
            Check(received.NextOrdinal==frontier && received.PendingCandidates.Count==(fatal?1:0),
                "ACK advances the durable frontier without deleting a different seed's pending failure "+mode);
            session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        // Capacity probes pad immutable catalogs only; no GPU execution and no
        // claims about new content semantics. The actual selected act is retained.
        var aw=ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(Path.Combine(corpus,"classic-product-v1/A-positive-tail.json"));
        var gen=context.Authority.WorldAuthority!.Beta109Generation!;
        var impossibleBranch=new VariantScopedBossBranch(1,gen.OrderedActCatalog[0].ActKey,
            new ModelKeySetFilter([gen.OrderedActCatalog[0].Bosses[0]],[],[gen.OrderedActCatalog[0].Bosses[0]]),ModelKeySetFilter.Empty,false);
        var variantProbe=SearchCompiler.Compile(SearchQuery.Empty with {VariantBossBranches=[impossibleBranch,impossibleBranch with {FirstBoss=ModelKeySetFilter.Empty}]},context);
        Console.WriteLine($"VariantRobustnessProbe={variantProbe.Status};canonicalQuery=true;editorUnchanged=true");
        PreparedSearch? oversizedWorld=null;
        foreach(string dimension in new[]{"acts","groups","ancients"})
        foreach(int delta in new[]{-1,0,1})
        {
            int limit=dimension=="acts"?64:dimension=="groups"?8:512;
            var g=dimension switch {
                "acts" => gen with {OrderedActCatalog=Enumerable.Range(0,limit+delta).Select(i=>i<gen.OrderedActCatalog.Count?gen.OrderedActCatalog[i]:gen.OrderedActCatalog[0] with {ActKey=new ModelKey("ACT","CAPACITY_"+i)}).ToArray()},
                "groups" => gen with {ActSelectionGroups=Enumerable.Range(0,limit+delta).Select(i=>gen.ActSelectionGroups[i%gen.ActSelectionGroups.Count]).ToArray()},
                _ => gen with {SharedAncients=Enumerable.Range(0,limit+delta).Select(i=>gen.SharedAncients[i%gen.SharedAncients.Count]).ToArray(),
                    SharedAncientReferenceIds=Enumerable.Range(0,limit+delta).ToArray()}
            };
            var authority=context.Authority.WithWorldAuthority(context.Authority.WorldAuthority with {Beta109Generation=g});
            var c=context with {Authority=authority};
            var request=SearchPreparationCompiler.Compile(SearchCompiler.Compile(aw.Query,c),aw.Options with {ScanCount=1}).Plan!;
            Check(request is not null,"Capacity Query still admitted");
            Check(WorldFamily.TryCreate(request!.Model,FilterExecutionPreferences.From(request.RunOptions),out var w)==(delta<=0),"W capacity boundary "+dimension+delta);
            if(delta>0)
            {
                Check(w is null,"No false W coverage");
                Check(request!.Model.CompiledSearch.NormalizedQuery.AncientBranches.Count==aw.Query.AncientBranches.Count,"Exact World predicates retained");
                var actual=ProductionExactSearchEvaluator.Evaluate(request.Model,Input(request.CanonicalStartSeed));
                Check(actual.Evaluation.Disposition != SearchDisposition.Unknown,"Oversized authority reaches Exact");
                if(dimension=="acts")
                {
                    var baseline=SearchPreparationCompiler.Compile(SearchCompiler.Compile(aw.Query,context),aw.Options with {ScanCount=1}).Plan!;
                    var baselineResult=ProductionExactSearchEvaluator.Evaluate(baseline.Model,Input(baseline.CanonicalStartSeed));
                    Check(actual.IsMatch && baselineResult.IsMatch && System.Text.Json.JsonSerializer.Serialize(actual.Evaluation.Witnesses)==
                        System.Text.Json.JsonSerializer.Serialize(baselineResult.Evaluation.Witnesses),"Mixed oversized catalog preserves positive Exact/Witness");
                    var wq=LegacySearchQueryAdapter.FromFilter(NeowSearchFilter.Empty with {
                        BossOrdinalFilters=[new(1,1,new ModelKeySetFilter([gen.OrderedActCatalog[0].Bosses[0]],[],[]))] });
                    oversizedWorld=SearchPreparationCompiler.Compile(SearchCompiler.Compile(wq,c),aw.Options with {ScanCount=67,TargetMatchCount=1000,WorkerCount=4}).Plan!;
                    var registered=FamilyExecutionCoordinator.Plan(request);
                    Check(!registered.Stages.Any(s=>s.Coverage.Contains("W.World")) && registered.Stages.Count>0,"Mixed allocation keeps other Families, no fabricated W coverage");
                    var corrupt=c with {Authority=authority.WithWorldAuthority(authority.WorldAuthority! with {Beta109Generation=g with {RelicInitializationExact=false}})};
                    var bad=request with {Model=request.Model with {CompiledSearch=SearchCompiler.Compile(aw.Query,corrupt)}};
                    Check(!WorldFamily.TryCreate(bad.Model,FilterExecutionPreferences.From(bad.RunOptions),out var unavailableRelicWorld) && unavailableRelicWorld is null,
                        "Missing actual World initialization facts retire W coverage");
                    var incompleteRelicResult=ProductionExactSearchEvaluator.Evaluate(bad.Model,Input(bad.CanonicalStartSeed));
                    Check(incompleteRelicResult.Evaluation.Disposition==SearchDisposition.Unknown && incompleteRelicResult.Evaluation.Witnesses.Count==0,
                        "Missing World initialization stays unresolved in final model");
                    var empty=c with {Authority=authority.WithWorldAuthority(authority.WorldAuthority! with {Beta109Generation=g with {ActSelectionGroups=[]}})};
                    var missingSelection=request with {Model=request.Model with {CompiledSearch=SearchCompiler.Compile(aw.Query,empty)}};
                    Check(!WorldFamily.TryCreate(missingSelection.Model,FilterExecutionPreferences.From(missingSelection.RunOptions),out var unavailableSelectionWorld) && unavailableSelectionWorld is null,
                        "Missing actual Act-selection facts retire W coverage");
                    var incompleteSelectionResult=ProductionExactSearchEvaluator.Evaluate(missingSelection.Model,Input(missingSelection.CanonicalStartSeed));
                    Check(incompleteSelectionResult.Evaluation.Disposition==SearchDisposition.Unknown && incompleteSelectionResult.Evaluation.Witnesses.Count==0,
                        "Missing Act-selection observation stays unresolved in final model");
                }
            }
        }
        var only=oversizedWorld!;
        var selected=FamilyExecutionCoordinator.Plan(only);
        Check(selected.Stages.Count==0,"Oversized W-only legally selects direct Exact");
        var expected=new List<string>();
        ulong wStart=0;foreach(char c in only.CanonicalStartSeed)wStart=checked(wStart*34+(uint)"0123456789ABCDEFGHJKLMNPQRSTUVWXYZ".IndexOf(c));
        for(ulong i=0;i<67;i++) {
            var exact=ProductionExactSearchEvaluator.Evaluate(only.Model,Input(RolltheSpire2.Search.FamilyExecution.Beta110SeedCodec.FormatOrdinal(wStart+i)));
            if(exact.IsMatch) expected.Add(System.Text.Json.JsonSerializer.Serialize(exact.Evaluation.Witnesses));
        }
        var worldSession=FamilyExecutionCoordinator.Start(only,queueCapacity:128);
        Check(worldSession.Completion.Wait(15000),"W Exact-only completes");
        var found=new List<string>();while(worldSession.TryReadCandidate(out var candidate))found.Add(System.Text.Json.JsonSerializer.Serialize(candidate!.Witnesses));
        Check(expected.Count>0 && expected.Order().SequenceEqual(found.Order()),"Oversized W complete positive Exact/Witness multiset");
        Check(worldSession.GetProgress().State==SearchRunState.Completed && worldSession.GetSafeNextOrdinal()==wStart+67,"W Exact-only safe tail");
        worldSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
        using(var stopped=new ManualResetEventSlim())
        using(var resume=new ManualResetEventSlim())
        {
            var serial=only with {RunOptions=only.RunOptions with {WorkerCount=1}};
            CancellationToken exactToken = default;
            var cancelSession=new ProductionSearchSession(serial,selected,FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(serial, selected), selected),8,128,null,"",
                exactEvaluator:(p,i)=>{
                    if(i.CanonicalSeed==RolltheSpire2.Search.FamilyExecution.Beta110SeedCodec.FormatOrdinal(wStart+8)) {
                        stopped.Set();if(!resume.Wait(10000))throw new TimeoutException();throw new OperationCanceledException(exactToken);
                    }
                    return ProductionExactSearchEvaluator.Evaluate(p,i);
                }, beforeExactEvaluate: token => exactToken = token);
            Check(stopped.Wait(10000),"W cancellation at next batch");cancelSession.Cancel();resume.Set();
            Check(cancelSession.Completion.Wait(10000) && cancelSession.GetProgress().State==SearchRunState.Cancelled && cancelSession.GetSafeNextOrdinal()==wStart+8,"W cancellation preserves committed prefix");
            var combined=new List<string>();while(cancelSession.TryReadCandidate(out var candidate))combined.Add(System.Text.Json.JsonSerializer.Serialize(candidate!.Witnesses));
            cancelSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
            var remaining=SearchPreparationCompiler.Compile(only.Model.CompiledSearch,only.RunOptions with {
                StartSeed=RolltheSpire2.Search.FamilyExecution.Beta110SeedCodec.FormatOrdinal(wStart+8),ScanCount=59}).Plan!;
            var resumed=FamilyExecutionCoordinator.Start(remaining,queueCapacity:128);
            Check(resumed.Completion.Wait(10000),"W resumed completes");
            while(resumed.TryReadCandidate(out var candidate))combined.Add(System.Text.Json.JsonSerializer.Serialize(candidate!.Witnesses));
            Check(expected.Order().SequenceEqual(combined.Order()) && resumed.GetSafeNextOrdinal()==wStart+67,"W cancel/resume Exact/Witness and cursor parity");
            resumed.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        var faultPlan=FamilyPlanner.InOrder([SelectedWorldFault.Describe(only.Model.ProfileId)]);
        var faultSession=new ProductionSearchSession(only,faultPlan,FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(only, faultPlan), faultPlan),8,32,null,"");
        Check(faultSession.Completion.Wait(15000) && faultSession.GetProgress().State==SearchRunState.Faulted &&
            faultSession.GetProgress().FailureCode.Contains("InjectedSelectedWFailure") && faultSession.GetSafeNextOrdinal()==wStart,"Selected W fault never becomes inapplicability");
        faultSession.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Console.WriteLine($"ExactBoundary checks={checks};PASS");return 0;
    }

    private static void CheckPreparedOpeningReuse(SearchContext context, string bonesSeed, string corpus, Action<bool, string> check)
    {
        string otherSeed = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(
            Path.Combine(corpus, "v1/cases/C-three-potions.json")).Options.StartSeed;
        check(otherSeed != bonesSeed, "Opening reuse A/B fixtures use different roots");
        var beta110 = Beta110FastSearchFixtureAuthority.Create(context.CharacterKey, context.Ascension, 0, 1);
        var beta110Detection = new GameVersionDetection(beta110.GameVersion, beta110.GameVersion, "beta", "reuse-fixture", true, "");
        foreach (var (source, detection) in new[] { (context.Authority, context.Detection), (beta110, beta110Detection) })
        foreach (bool complex in new[] { false, true })
        foreach (bool missingEffects in new[] { false, true })
        {
            var authority = missingEffects ? source.WithEffectAuthority(null) : source;
            var profile = RuntimeProfileRegistry.Select(detection);
            var fixtures = new[] { bonesSeed, otherSeed }.Select(seed =>
            {
                var input = TrustedRootHashInput.FromCanonicalSeed(profile, seed);
                SeedPredictionRequest Request(SeedPredictionDomainSelection domains)
                {
                    check(SeedPredictionRequest.TryCreateFromRootHash(input, authority.Character, authority.Ascension,
                        authority.PlayersCount, authority.PlayerSlotIndex, authority, AncientOptionConditionProfile.BroadDefault,
                        domains, SeedPredictionInputLimits.DefaultRelicSequencePreviewCount, true,
                        NormalCombatRewardProjectionRequest.RichAnalysis, out var request, out _), "Opening reuse fixture request");
                    return request!.WithComplexBonesDeckInteractions(complex);
                }
                var cheapRequest = Request(SeedPredictionDomainSelection.Neow);
                var rewardRequest = Request(SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards);
                var cheapDocument = RuntimeProfileRegistry.ObserveFromRootHash(detection, cheapRequest, input);
                var choices = cheapDocument.Neow!.Choices.ToArray();
                // Include internal shared RNG snapshots as well as the entire wire payload.
                // They are intentionally absent from ordinary JSON serialization.
                string SourceSignature() => JsonSerializer.Serialize(new
                {
                    cheapRequest, rewardRequest, cheapDocument, choices,
                    continuationRng = choices.Select(c => new
                    {
                        c.SlotIndex,
                        direct = c.OpeningRewardContinuations?.Routes.Select(r => new
                            { r.RewardsRngState, r.NicheState, r.CombatPotionGenerationState }),
                        bones = c.BonesOutcome?.OriginalRoutes.Select(r => new
                            { rewards = r.OpeningRewardContinuation?.RewardsRngState, niche = r.OpeningRewardContinuation?.NicheState,
                                potions = r.OpeningRewardContinuation?.CombatPotionGenerationState })
                    })
                });
                string sourceJson = SourceSignature();
                var original = RuntimeProfileRegistry.ObserveFromRootHash(detection, rewardRequest, input);
                check(SourceSignature() == sourceJson, "Original reward projection preserves opening inputs and all continuation RNG states");
                var rewards = original.CombatRewards!;
                if (missingEffects) check(rewards.Status == SeedDomainEvaluationStatus.Unknown, "Missing reward authority remains Unknown before reuse");
                if (!missingEffects && source.ProfileId == RuntimeProfileId.Beta111 && seed == bonesSeed)
                {
                    check(choices.Any(c => c.BonesOutcome is not null), "Opening reuse exercises actual Bones outcomes in both complexity modes");
                    check(choices.Any(c => c.OpeningRewardContinuations?.Routes.Any(r => r.Route.RouteKind == OpeningRewardRouteKind.DirectNeowChoice) == true),
                        "Opening reuse also exercises ordinary direct Neow continuations");
                    check(rewards.Routes.Any(r => r.Battles.Count == 3), "Opening reuse fixture retains full three-battle observations");
                }
                return (input, rewardRequest, choices, originalJson: JsonSerializer.Serialize(original), sourceJson,
                    sourceSignature: (Func<string>)SourceSignature);
            }).ToArray();
            foreach (int index in new[] { 0, 1, 0 })
            {
                var fixture = fixtures[index];
                var reused = RuntimeProfileRegistry.ObserveFromRootHash(detection, fixture.rewardRequest, fixture.input, fixture.choices);
                check(JsonSerializer.Serialize(reused) == fixture.originalJson,
                    $"{source.ProfileId} full same-request reward document parity A/B/A; complex={complex};missingEffects={missingEffects};root={index}");
                foreach (var observed in fixtures)
                    check(observed.sourceSignature() == observed.sourceJson,
                        "Reused rewards preserve both roots' cheap documents, choices, requests and every continuation RNG state");
            }
        }
    }

    private static void CheckMissingBonesOutcome(SearchContext context, NeowChoiceResult knownBones, Action<bool, string> check)
    {
        // Typed reduction of the saved two-seat 0000000002TN repro: P2's exact
        // Bones identity survives, but the unknown P1 shared cursor prevents its
        // outcome projection. This exercises the validator boundary, not native
        // multiplayer pool/RNG parity, and needs no ignored captured context.
        const string seed = "0000000002TN";
        const string cause = "party.earlier-player-shared-opening-unresolved";
        var bones = BaseGameModelKeys.Relics.NeowsBones;
        var phial = BaseGameModelKeys.Relics.PhialHolster;
        var kalei = BaseGameModelKeys.Relics.Kaleidoscope;
        check(SeedPredictionRequest.TryCreate(seed, context.Authority.Character, context.Ascension,
            context.Authority.PlayersCount, context.Authority.PlayerSlotIndex, context.Authority, false, out var request, out _),
            "Missing Bones typed fixture request");
        SearchModel Compile(SearchQuery query) => SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(query, context), new(seed, 1, int.MaxValue, 1)).Plan?.Model
            ?? throw new InvalidOperationException("MissingBonesFixture.Compile");
        var query = SearchQuery.Empty with { OpeningRoute = new(bones),
            OpeningRouteRelicRequirement = new(bones, [kalei, phial], BonesRouteOrderMode.AnyOrder),
            StructuredOpeningEffects = [
                new(phial, NeowStructuredConditionKind.ExactUnorderedPair, NeowStructuredEffectScope.GeneratedPotions,
                    NeowStructuredOutputKind.Potion, [new("POTION", "CUNNING_POTION")]),
                new(kalei, NeowStructuredConditionKind.IndependentOfferGroupTargets, NeowStructuredEffectScope.SelectableOfferGroups,
                    NeowStructuredOutputKind.Card, [new("CARD", "WROUGHT_IN_WAR")])] };
        var plan = Compile(query);
        var sibling = NeowChoiceFacts.Choice(1, phial, request!, PredictionPrecision.Exact, "fixture.exact-offer",
            NeowEffectProjection.ProductExactNoVisibleEffects(phial, "fixture.independent-effect"));
        SeedPredictionFacts Document(params NeowChoiceResult[] choices) => SeedPredictionFactsFactory.Create(
            request!, context.Detection, context.ProfileId, "MissingBonesTypedBoundary", seed, choices, [], [], SeedPredictionInputStatus.Ready);
        foreach (var projection in new[] { NeowEffectProjection.UnknownAuthority(bones, cause),
            NeowEffectProjection.Unsupported(bones, "fixture.bones-projection-unsupported") })
        {
            var missing = NeowChoiceFacts.Choice(3, bones, request!, PredictionPrecision.Exact, "fixture.exact-offer", projection);
            check(missing.BonesOutcome is null && missing.OpeningRewardContinuations is null,
                "Actual missing-authority producer retains no invented Bones outcome or continuation");
            var document = Document(missing, sibling);
            var result = ProductionQueryValidator.EvaluateCheap(plan, document);
            check(result.Disposition == SearchDisposition.Unknown && result.FailureCode == projection.EvidenceCode.Value &&
                result.Witnesses.Count == 0 && result.RouteRejections.Any(r => r.Disposition == SearchDisposition.Unknown && r.Reason == projection.EvidenceCode.Value),
                "Missing Unknown/Unsupported Bones preserves its original cause without a false rejection");
            var banSibling = Compile(query with { LegacyNeow = query.LegacyNeow with { NeowRelics = new([], [], [phial]) } });
            check(ProductionQueryValidator.EvaluateCheap(banSibling, document).Disposition == SearchDisposition.NoMatch,
                "Known forbidden offer still rejects independently of a missing Bones observation");
            check(ProductionQueryValidator.EvaluateCheap(Compile(SearchQuery.Empty with { OpeningRoute = new(phial) }), document).Disposition == SearchDisposition.Match,
                "Unselected unknown Bones does not taint a different selected identity");
            check(ProductionQueryValidator.EvaluateCheap(Compile(SearchQuery.Empty with { OpeningRoute = new(bones) }), document).Disposition == SearchDisposition.Match,
                "Selected Bones identity alone does not require its missing outcome");
            // The normal compiler can prove this impossible before Exact. Keep
            // the validator's existing optional-choice contradiction decisive too.
            var conflict = plan with { Evaluation = plan.Evaluation with { StructuredNeowEffects = [
                new(kalei, NeowStructuredConditionKind.IndependentOfferGroupTargets, NeowStructuredEffectScope.SelectableOfferGroups,
                    NeowStructuredOutputKind.Card, [new("CARD", "ANGER"), new("CARD", "ARMAMENTS"), new("CARD", "BASH")])] } };
            var contradiction = ProductionQueryValidator.EvaluateCheap(conflict, document);
            check(contradiction.Disposition == SearchDisposition.NoMatch && contradiction.RouteRejections.Any(r => r.Reason == "OptionalChoiceCommitmentConflict"),
                "Known impossible optional-card commitment remains NoMatch with a missing Bones outcome");
        }
        check(ProductionQueryValidator.EvaluateCheap(plan, Document(sibling)).Disposition == SearchDisposition.NoMatch,
            "Actually absent selected Bones remains a proved identity mismatch");
        var missingRelic = new[] { kalei, phial, BaseGameModelKeys.Relics.SmallCapsule }.First(k => !knownBones.BonesOutcome!.OfferedRelics.Contains(k));
        var wrongPair = Compile(SearchQuery.Empty with { OpeningRoute = new(bones), OpeningRouteRelicRequirement = new(bones, [missingRelic]) });
        check(ProductionQueryValidator.EvaluateCheap(wrongPair, Document(knownBones)).Disposition == SearchDisposition.NoMatch,
            "Known actual Bones offer mismatch remains NoMatch");
    }

    private static void CheckDomainAndRouteUncertainty(SearchContext context, string corpus, Action<bool,string> check)
    {
        var workload=ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(Path.Combine(corpus,"v1/cases/C-three-potions.json"));
        SearchModel Compile(SearchQuery query) => SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(query,context),workload.Options with {ScanCount=1,WorkerCount=1}).Plan!.Model;
        var input=TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,workload.Options.StartSeed);
        // An unpinned C request permits only proven-neutral openings; the first
        // seed need not contain any. Obtain real route facts from the existing
        // rich information projection, then pin the actual offered opening.
        check(SeedPredictionRequest.TryCreate(input.CanonicalSeed,context.Authority.Character,context.Ascension,
            context.Authority.PlayersCount,context.Authority.PlayerSlotIndex,context.Authority,true,out var request,out _),
            "Full captured reward-route fixture request");
        var document=RuntimeProfileRegistry.Observe(context.Detection,request!);
        var sequence=document.CombatRewards!;
        // Successful reward projections are deliberately Partial: default Monster
        // rewards and no intervening consumers are declared model assumptions.
        // The validator accepts these evaluated facts; this precedence check does
        // not assert unconditional real-game parity or upgrade their precision.
        check(sequence.Routes.Any(r=>r.Status==SeedDomainEvaluationStatus.Evaluated && r.Precision==PredictionPrecision.Partial && r.Battles.Count>0),
            "Rich conditional reward fixture must have evaluated route facts: "+sequence.Status+":"+sequence.IssueCode+":"+
            string.Join("|",sequence.Routes.Select(r=>r.RouteGroupId+":"+r.Status+":"+r.IssueCode)));
        var route=sequence.Routes.First(r=>r.Status==SeedDomainEvaluationStatus.Evaluated && r.Precision==PredictionPrecision.Partial && r.Battles.Count>0);
        var opening=route.RepresentativeContinuation.Route;
        var pinnedQuery=workload.Query with {OpeningRoute=new(opening.RootRelicKey),OpeningRouteRelicRequirement=
            opening.RootRelicKey==BaseGameModelKeys.Relics.NeowsBones
                ? new(opening.RootRelicKey,opening.AcquisitionOrder,BonesRouteOrderMode.ExactOrder) : null};
        var sourcePlan=Compile(pinnedQuery);
        var potion=route.Battles[0].Potion;
        var slot=new CombatPotionRewardSlotSearchCondition(potion.Generated?CombatPotionSlotRequirement.DropSpecific:CombatPotionSlotRequirement.NoDrop,
            potion.Generated?potion.PotionKey:null);
        var matchedPlan=Compile(pinnedQuery with {CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[slot])});
        var cheap=ProductionQueryValidator.EvaluateCheap(matchedPlan,document);
        check(cheap.Disposition==SearchDisposition.Match && cheap.Witnesses.Any(w=>route.EquivalentRoutes.Any(d=>d.RouteId==w.OpeningRouteId)),
            "Actual offered opening supplies a compatible cheap witness for the reward-route fixture");
        SeedPredictionFacts Document(params NormalCombatRewardRoutePredictionResult[] routes) => SeedPredictionFactsFactory.Create(
            request!,sourcePlan.Detection,sourcePlan.ProfileId,"RewardRouteUncertaintyFixture",input.CanonicalSeed,
            [],[],[],SeedPredictionInputStatus.Ready,normalCombatRewardPrediction:sequence with {Routes=routes});
        var unsupported=route with {RouteGroupId="unsupported-first",Status=SeedDomainEvaluationStatus.Unsupported,IssueCode="UnsupportedFixture"};
        var unresolved=ProductionQueryValidator.EvaluateRewards(matchedPlan,Document(unsupported),cheap);
        check(unresolved.Disposition==SearchDisposition.Unsupported && unresolved.FailureCode=="NoSupportedNormalCombatRewardRouteMatched" &&
            unresolved.RouteRejections.Single().Reason=="RewardRouteUnsupported:UnsupportedFixture",
            "Unsupported reward alternative remains unresolved with machine reason");
        var matched=ProductionQueryValidator.EvaluateRewards(matchedPlan,Document(unsupported,route),cheap);
        check(matched.Disposition==SearchDisposition.Match && matched.Witnesses.Count>0 &&
            matched.Witnesses.All(w=>w.RewardRouteGroupId==route.RouteGroupId),
            "Unsupported first reward alternative cannot block later common Match witness");
        var opposite=new CombatPotionRewardSlotSearchCondition(potion.Generated?CombatPotionSlotRequirement.NoDrop:CombatPotionSlotRequirement.DropAny,null);
        var rejectedPlan=Compile(pinnedQuery with {CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[opposite])});
        check(ProductionQueryValidator.EvaluateRewards(rejectedPlan,Document(route),cheap).Disposition==SearchDisposition.NoMatch,
            "All known reward alternatives still prove NoMatch");
        check(ProductionQueryValidator.EvaluateRewards(rejectedPlan,Document(unsupported,route),cheap).Disposition==SearchDisposition.Unsupported,
            "Known failed reward route cannot disprove an unsupported alternative");

        var emptyPolicy=sequence with {Routes=[],NoEligibleSearchRewardRoute=true,
            RealOpeningRewardRouteCount=3,EligibleOpeningRewardRouteCount=0,IgnoredPerturbingRouteCount=2,IgnoredUnknownRouteCount=1};
        var policyDocument=SeedPredictionFactsFactory.Create(request!,sourcePlan.Detection,sourcePlan.ProfileId,"EmptyPolicyFixture",
            input.CanonicalSeed,[],[],[],SeedPredictionInputStatus.Ready,normalCombatRewardPrediction:emptyPolicy);
        var unpinnedPlan=Compile(workload.Query);
        var policyResult=ProductionQueryValidator.EvaluateRewards(unpinnedPlan,policyDocument,SearchQueryEvaluation.Match());
        check(policyResult.Disposition==SearchDisposition.Unknown && policyResult.FailureCode=="NoEligibleUnpinnedRewardRoute" && policyResult.Witnesses.Count==0,
            "An unreadable third opening can still be neutral and earns no witness");
        var allChanged = SeedPredictionFactsFactory.Create(request!,sourcePlan.Detection,sourcePlan.ProfileId,"AllChangedFixture",
            input.CanonicalSeed,[],[],[],SeedPredictionInputStatus.Ready,normalCombatRewardPrediction:
            emptyPolicy with {IgnoredPerturbingRouteCount=3,IgnoredUnknownRouteCount=0});
        var ruledOut = ProductionQueryValidator.EvaluateRewards(unpinnedPlan,allChanged,SearchQueryEvaluation.Match());
        check(ruledOut.Disposition==SearchDisposition.NoMatch && ruledOut.FailureCode=="AllOpeningsChangeCombatRewards" && ruledOut.Witnesses.Count==0,
            "Three known perturbing options disprove the required existence of an unchanged opening");
        check(ProductionQueryValidator.EvaluateRewards(matchedPlan,policyDocument,cheap).Disposition==SearchDisposition.NoMatch,
            "Pinned empty eligibility retains its concrete route mismatch");

        var unknownCards=route with {Battles=route.Battles.Select(b=>b with {
            Cards=b.Cards.Select(c=>c with {Precision=PredictionPrecision.Unknown}).ToArray(),
            CardRewards=b.CardRewards.Select(r=>r with {Cards=r.Cards.Select(c=>c with {Precision=PredictionPrecision.Unknown}).ToArray()}).ToArray()
        }).ToArray()};
        check(ProductionQueryValidator.EvaluateRewards(matchedPlan,Document(unknownCards),cheap).Disposition==SearchDisposition.Match,
            "Known potion obligation does not consume unrelated card precision");

        // An existential legacy row binds every field to one battle. Separate
        // card and potion/gold successes must not be stitched into that row.
        var card=route.Battles[0].Cards[0] with {Precision=PredictionPrecision.Exact};
        var otherCard=card with {CardKey=context.Authority.EffectAuthority!.CharacterRewardPool!.First(c=>c.CardKey!=card.CardKey).CardKey};
        var targetPotion=route.Battles[0].Potion with {
            Generated=true,PotionKey=context.Authority.EffectAuthority!.PotionPool![0].PotionKey,Precision=PredictionPrecision.Exact};
        var cardBattle=route.Battles[0] with {BattleOrdinal=1,Cards=[card],CardRewards=[],
            Gold=13,GoldRewards=[],GoldStatus=NormalCombatGoldProjectionStatus.ConditionalDefaultMonsterFullKill,
            Potion=targetPotion with {Generated=false,PotionKey=null}};
        var potionBattle=cardBattle with {BattleOrdinal=2,Cards=[otherCard],Gold=14,Potion=targetPotion};
        // A legacy any-battle row searches three fights. Cover the entire window
        // when proving that the card and potion never occur in the same fight.
        var splitRoute=route with {Battles=[cardBattle,potionBattle,cardBattle with {BattleOrdinal=3}]};
        var jointRow=new NormalCombatRewardSearchCondition(0,new([], [card.CardKey], []),
            NormalCombatPotionRequirement.MustDrop,new([targetPotion.PotionKey!.Value],[],[]),14,14);
        SearchQueryEvaluation RewardRow(NormalCombatRewardSearchCondition row,NormalCombatRewardRoutePredictionResult facts) =>
            ProductionQueryValidator.EvaluateRewards(Compile(pinnedQuery with {CombatCardRewards=null,CombatPotionRewards=null,
                LegacyCombatRewardConstraints=[row]}),Document(facts),cheap);
        check(RewardRow(jointRow with {PotionRequirement=NormalCombatPotionRequirement.Any,Potions=ModelKeySetFilter.Empty,
                MinimumGold=null,MaximumGold=null},splitRoute).Disposition==SearchDisposition.Match &&
            RewardRow(jointRow with {Cards=ModelKeySetFilter.Empty},splitRoute).Disposition==SearchDisposition.Match,
            "Split fixture separately satisfies the card and potion/gold obligations");
        check(RewardRow(jointRow,splitRoute).Disposition==SearchDisposition.NoMatch,
            "One reward row cannot combine card and potion/gold across battles");
        check(RewardRow(jointRow,splitRoute with {Battles = [cardBattle,potionBattle]}).Disposition==SearchDisposition.Unknown,
            "An unresolved third fight can still provide the same-battle witness");
        check(RewardRow(jointRow,route with {Battles=[cardBattle with {Gold=14,Potion=targetPotion}]}).Disposition==SearchDisposition.Match,
            "One battle satisfying every reward field supplies a real row witness");
        check(ProductionExactSearchEvaluator.CombineIndependentEvaluations(SearchQueryEvaluation.Unknown("UnobservedCanonical"),
            SearchQueryEvaluation.NoMatch("KnownWorldMismatch")).Disposition==SearchDisposition.NoMatch,
            "Independent known mismatch decides conjunction after unknown canonical obligation");
        var unresolvedCanonical=ProductionExactSearchEvaluator.CombineIndependentEvaluations(SearchQueryEvaluation.Match(),
            SearchQueryEvaluation.Unsupported("UnsupportedCanonical"));
        check(unresolvedCanonical.Disposition==SearchDisposition.Unsupported && unresolvedCanonical.Witnesses.Count==0,
            "Independent Match cannot manufacture an unsupported canonical witness");

        var allOffers=document.Neow!.Choices;
        var identityPlan=Compile(SearchQuery.Empty with {OpeningRoute=new(opening.RootRelicKey)});
        var identityResult=ProductionExactSearchEvaluator.Evaluate(identityPlan,input);
        var identities=identityResult.Facts!.Neow!.Choices;
        check(identityResult.IsMatch && identities.Select(c=>c.RelicKey).SequenceEqual(allOffers.Select(c=>c.RelicKey)) &&
            identities.All(c=>c.OpeningRewardContinuations is null && c.EffectGroups.Count==0),
            "Identity-only Exact retains all offers without projecting unrequested effects or continuation");
        var pinnedResult=ProductionExactSearchEvaluator.Evaluate(matchedPlan,input);
        var projectedChoices=pinnedResult.Facts!.Neow!.Choices;
        check(projectedChoices.Where(c=>c.RelicKey!=opening.RootRelicKey).All(c=>c.OpeningRewardContinuations is null) &&
            projectedChoices.Single(c=>c.RelicKey==opening.RootRelicKey).OpeningRewardContinuations is not null,
            "Pinned reward Exact observes selected opening continuation while retaining sibling identities");

        check(SearchAuthorityProjector.TryProjectForRootHash(sourcePlan,input.RootHash,input.CanonicalSeed,
            out var projectedAuthority,out _,out _),"Typed Variant fixture authority projected for actual root");
        var generation=projectedAuthority.WorldAuthority!.Beta109Generation!;
        var firstBoss=document.World!.Bosses.First(b=>b.Ordinal==1);
        var worldPredicate=LegacyWorldSemanticConstraints.Empty with {BossFilters=[new(firstBoss.Act,new([firstBoss.BossKey],[],[]))]};
        var knownRewardWithUnknownWorld=SeedPredictionFactsFactory.Create(request!,sourcePlan.Detection,sourcePlan.ProfileId,"IndependentRewardFixture",
            input.CanonicalSeed,allOffers,[],[],SeedPredictionInputStatus.Ready,
            worldPrediction:WorldPredictionResult.Unknown("MissingWorldFixture"),normalCombatRewardPrediction:sequence with {Routes=[route]});
        var matchedWithWorld=Compile(pinnedQuery with {CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[slot]),LegacyWorld=worldPredicate});
        var rejectedWithWorld=Compile(pinnedQuery with {CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[opposite]),LegacyWorld=worldPredicate});
        var partialCheap=ProductionQueryValidator.EvaluateCheap(matchedWithWorld,knownRewardWithUnknownWorld,null,out var actualOpeningWitness);
        check(partialCheap.Disposition==SearchDisposition.Unknown && partialCheap.Witnesses.Count==0 &&
            actualOpeningWitness.Disposition==SearchDisposition.Match && actualOpeningWitness.Witnesses.Count>0 &&
            actualOpeningWitness.Witnesses.All(w=>!string.IsNullOrWhiteSpace(w.OpeningRouteId)),
            "Cheap unknown keeps actual N witness internally without attaching it to unresolved query");
        check(ProductionQueryValidator.Evaluate(rejectedWithWorld,knownRewardWithUnknownWorld).Disposition==SearchDisposition.NoMatch,
            "Known C mismatch on actual N witness decides query despite independent World unknown");
        var stillUnknown=ProductionQueryValidator.Evaluate(matchedWithWorld,knownRewardWithUnknownWorld);
        check(stillUnknown.Disposition==SearchDisposition.Unknown && stillUnknown.Witnesses.Count==0 &&
            stillUnknown.FailureCode==partialCheap.FailureCode,"C Match cannot clear independent World unknown or supply a final witness");
        var unknownN=SeedPredictionFactsFactory.Create(request!,sourcePlan.Detection,sourcePlan.ProfileId,"UnknownOpeningFixture",
            input.CanonicalSeed,allOffers,[],[],SeedPredictionInputStatus.Ready,normalCombatRewardPrediction:sequence with {Routes=[route]},
            neowStatus:SeedDomainEvaluationStatus.Unknown,neowIssueCode:"MissingNFixture");
        var noBorrowedRoute=ProductionQueryValidator.Evaluate(rejectedPlan,unknownN);
        check(noBorrowedRoute.Disposition==SearchDisposition.Unknown && noBorrowedRoute.FailureCode=="NeowDomainUnknown:MissingNFixture" &&
            noBorrowedRoute.Witnesses.Count==0,"Unknown N cannot borrow a reward-route payload to establish C mismatch");

        var incompleteEventWorld=context.Authority.WorldAuthority! with {Beta109Generation=context.Authority.WorldAuthority.Beta109Generation! with {
            EventAuthority=context.Authority.WorldAuthority.Beta109Generation.EventAuthority with {SharedRawOrderExact=false}
        }};
        var incompleteEventContext=context with {Authority=context.Authority.WithWorldAuthority(incompleteEventWorld)};
        SearchModel MissingWorldPlan(SearchQuery q)=>SearchPreparationCompiler.Compile(
            SearchCompiler.Compile(q,incompleteEventContext),workload.Options with {ScanCount=1,WorkerCount=1}).Plan!.Model;
        var e2eMismatch=ProductionExactSearchEvaluator.Evaluate(MissingWorldPlan(pinnedQuery with {
            CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[opposite]),LegacyWorld=worldPredicate}),input);
        check(e2eMismatch.Evaluation.Disposition==SearchDisposition.NoMatch && e2eMismatch.Evaluation.FailureCode=="NoNormalCombatRewardRouteMatched",
            "Production Exact evaluates known real C after unknown required World event-prefix observation");
        var e2eUnresolved=ProductionExactSearchEvaluator.Evaluate(MissingWorldPlan(pinnedQuery with {
            CombatPotionRewards=new(1,CombatRewardSequenceOrderMode.Ordered,[slot]),LegacyWorld=worldPredicate}),input);
        check(e2eUnresolved.Evaluation.Disposition==SearchDisposition.Unknown && e2eUnresolved.Evaluation.Witnesses.Count==0 &&
            e2eUnresolved.Evaluation.FailureCode.Contains("MissingSharedEventCatalog",StringComparison.Ordinal),
            "Production C Match preserves actual unresolved World cause without confirmed proof");
        var variant=generation.SelectedActs[firstBoss.Act-1];
        var acceptedBoss=new ModelKeySetFilter([firstBoss.BossKey],[],[]);
        var rejectedBoss=new ModelKeySetFilter([],[],[firstBoss.BossKey]);
        SearchQueryEvaluation Branches(params VariantScopedBossBranch[] rows) => ProductionQueryValidator.EvaluateCheap(
            sourcePlan with {Evaluation=ExactSearchEvaluationProjection.Empty with {VariantBossBranches=rows}},document,projectedAuthority);
        check(Branches(new VariantScopedBossBranch(firstBoss.Act,variant,rejectedBoss,ModelKeySetFilter.Empty,false),
            new VariantScopedBossBranch(firstBoss.Act,variant,ModelKeySetFilter.Empty,ModelKeySetFilter.Empty,false)).Disposition==SearchDisposition.Match,
            "Typed Variant OR keeps wildcard sibling after known child mismatch");
        check(Branches(new VariantScopedBossBranch(firstBoss.Act,variant,rejectedBoss,ModelKeySetFilter.Empty,false)).Disposition==SearchDisposition.NoMatch,
            "Typed Variant child predicate retains proven mismatch");
        check(Branches(new VariantScopedBossBranch(firstBoss.Act,variant,acceptedBoss,rejectedBoss,true),
            new VariantScopedBossBranch(firstBoss.Act,variant,rejectedBoss,acceptedBoss,true)).Disposition!=SearchDisposition.Match,
            "Typed Variant Boss1/Boss2 cannot combine children from different rows");
        var finalBossFacts = document.World!.Bosses
            .Where(b => b.Act == 3).OrderBy(b => b.Ordinal).ToArray();
        check(finalBossFacts.Length == 2 && finalBossFacts[0].BossKey != finalBossFacts[1].BossKey,
            "Captured A10 fixture supplies two distinct final Boss identities");
        var orderedFinal = new VariantScopedBossBranch(3, generation.SelectedActs[2],
            new([finalBossFacts[0].BossKey], [], []), new([finalBossFacts[1].BossKey], [], []), true);
        check(Branches(orderedFinal).Disposition == SearchDisposition.Match &&
            Branches(orderedFinal with { FirstBoss = orderedFinal.SecondBoss, SecondBoss = orderedFinal.FirstBoss }).Disposition == SearchDisposition.NoMatch,
            "Production Exact distinguishes the two final Boss positions instead of matching an unordered pair");
        var presenceFinal = orderedFinal with { FirstBoss = ModelKeySetFilter.Empty, SecondBoss = ModelKeySetFilter.Empty };
        check(Branches(presenceFinal).Disposition == SearchDisposition.Match,
            "Presence-only second Boss declaration accepts a real second Boss observation");
        var missingSecondDocument = document with
        { World = document.World! with { Bosses = document.World.Bosses.Where(b => b.Act != 3 || b.Ordinal != 2).ToArray() } };
        var missingSecond = ProductionQueryValidator.EvaluateCheap(sourcePlan with
            { Evaluation = ExactSearchEvaluationProjection.Empty with { VariantBossBranches = [presenceFinal] } }, missingSecondDocument, projectedAuthority);
        check(missingSecond.Disposition == SearchDisposition.Unknown && missingSecond.FailureCode == "VariantBossNotReplayable:Act3:Ordinal2",
            "Solo presence-only second Boss retains the missing observation cause instead of fabricating Match");
        var presenceFinalQuery = SearchQuery.Empty with { VariantBossBranches = [presenceFinal] };
        check(SearchFeasibilityAnalyzer.Analyze(SearchCompiler.Compile(presenceFinalQuery, context with { Ascension = 9 })).IsImpossible &&
            !SearchFeasibilityAnalyzer.Analyze(SearchCompiler.Compile(presenceFinalQuery, context)).IsImpossible,
            "Exact catalog proves second Boss presence impossible below A10 while preserving the A10 declaration");
        var missingWorld=projectedAuthority.WithWorldAuthority(null);
        var unresolvedVariant=ProductionQueryValidator.EvaluateCheap(sourcePlan with {
            Evaluation=ExactSearchEvaluationProjection.Empty with {VariantBossBranches=[new(firstBoss.Act,variant,ModelKeySetFilter.Empty,ModelKeySetFilter.Empty,false)]}},document,missingWorld);
        check(unresolvedVariant.Disposition==SearchDisposition.Unknown && unresolvedVariant.Witnesses.Count==0,
            "Missing Variant parent observation remains unresolved without child catalog guesses");

        var relics=RelicSequencePredictor.PredictFromRootHash(Beta111Profile.Instance,input.RootHash,input.CanonicalSeed,projectedAuthority.WorldAuthority);
        var shopUnknown=projectedAuthority.WorldAuthority with {Beta109Generation=generation with {
            RelicShopEligibilityAuthorityExact=false,
            SharedRelicBuckets=generation.SharedRelicBuckets.Select(b=>b with {OrderedEntries=b.OrderedEntries.Select(e=>e with {ShopEligibilityExact=false}).ToArray()}).ToArray(),
            PlayerRelicBuckets=generation.PlayerRelicBuckets.Select(b=>b with {OrderedEntries=b.OrderedEntries.Select(e=>e with {ShopEligibilityExact=false}).ToArray()}).ToArray()
        }};
        var partialRelics=RelicSequencePredictor.PredictFromRootHash(Beta111Profile.Instance,input.RootHash,input.CanonicalSeed,shopUnknown);
        check(relics.Status==SeedDomainEvaluationStatus.Evaluated && partialRelics.Status==SeedDomainEvaluationStatus.Evaluated &&
            partialRelics.RngCallCount==relics.RngCallCount && partialRelics.Lanes.Where(l=>l.Kind!=RelicSequenceKind.Shop).All(l=>
                l.Precision==PredictionPrecision.Exact && l.Entries.SequenceEqual(relics.Lanes.Single(r=>r.Kind==l.Kind).Entries)),
            "Unknown shop eligibility preserves actual shuffle consumption and exact ordinary relic lanes");
        check(partialRelics.Lanes.Single(l=>l.Kind==RelicSequenceKind.Shop) is {Precision:PredictionPrecision.Unknown,Entries.Count:0,
            IssueCode:"MissingModernRelicShopEligibilityAuthority"},"Unknown Shop lane keeps its concrete missing prerequisite");

        var bagEffects = context.Authority.EffectAuthority! with { OrderedRelicBag = [], RelicBagExact = true };
        var firstOwner = context.Authority.WithEffectAuthority(bagEffects);
        var revisedOwner = firstOwner.WithWorldAuthority(null).WithEffectAuthority(bagEffects with { SnapshotFingerprint = "revised" });
        var firstFoundation = SearchAuthorityProjector.PreserveSeedIndependentEffectFoundation(firstOwner);
        var revisedFoundation = SearchAuthorityProjector.PreserveSeedIndependentEffectFoundation(revisedOwner);
        check(firstFoundation.WorldAuthority == firstOwner.WorldAuthority && revisedFoundation.WorldAuthority is null &&
            firstFoundation.EffectAuthority is { OrderedRelicBag: null, RelicBagExact: false } &&
            revisedFoundation.EffectAuthority is { OrderedRelicBag: null, RelicBagExact: false } &&
            firstFoundation.EffectAuthority.SnapshotFingerprint != revisedFoundation.EffectAuthority.SnapshotFingerprint &&
            firstOwner.EffectAuthority!.RelicBagExact,
            "Clearing a captured bag preserves each actual owner's world, evidence and original bag");
        var missingSnapshots=context.Authority.WithEffectAuthority(null).WithWorldAuthority(null);
        var missingPlan=sourcePlan with {CompiledSearch=sourcePlan.CompiledSearch with {Context=sourcePlan.CompiledSearch.Context with {Authority=missingSnapshots}}};
        check(SearchAuthorityProjector.TryProjectForRootHash(missingPlan,input.RootHash,input.CanonicalSeed,out var preservedMissing,out _,out _) &&
            preservedMissing.EffectAuthority is null && preservedMissing.WorldAuthority is null,
            "Missing observed snapshots are preserved without discarding independent obligations");
        var missingObservation=ProductionExactSearchEvaluator.Evaluate(missingPlan,input);
        check(missingObservation.Evaluation.Disposition==SearchDisposition.Unknown && missingObservation.Evaluation.Witnesses.Count==0,
            "Missing required opening snapshot propagates semantic Unknown rather than projection failure or fake Match");

        var partyObservation=new PartySeedInformation(input.CanonicalSeed,input.RootHash,"0.111.0",context.Ascension,"fixture",generation.SelectedActs,[],
            [new(0,context.CharacterKey,[opening.RootRelicKey])]) {BossStatus=SeedDomainEvaluationStatus.Unknown,BossIssueCode="MissingPartyWorldFixture"};
        var partyOffers=SearchQuery.Empty with {Players=[new(0,new([opening.RootRelicKey],[],[]))]};
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(partyOffers,partyObservation).Disposition==SearchDisposition.Match,
            "Party initial N obligation does not consume unresolved World envelope");
        var partyWorld=partyOffers with {LegacyWorld=LegacyWorldSemanticConstraints.Empty with {
            BossFilters=[new(firstBoss.Act,new([firstBoss.BossKey],[],[]))]}};
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(partyWorld,partyObservation).Disposition==SearchDisposition.Unknown,
            "Required party World observation retains returned Unknown instead of a thrown fault");
        var partialPartyWorld = partyObservation with { BossStatus = SeedDomainEvaluationStatus.Evaluated, Bosses = [firstBoss] };
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(partyWorld, partialPartyWorld).Disposition == SearchDisposition.Match,
            "An observed first-act Boss survives an interrupted later act");
        var missingLaterBoss = partyWorld with { LegacyWorld = LegacyWorldSemanticConstraints.Empty with {
            BossFilters = [new(2, new([firstBoss.BossKey], [], []))] } };
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(missingLaterBoss, partialPartyWorld).Disposition == SearchDisposition.Unknown,
            "Missing later Boss does not reject a required identity when another act was observed");
        var incompleteSelection = generation with { SelectedActsExact = false, ActSelectionAuthorityExact = false,
            ActSelectionGroups = generation.ActSelectionGroups.Select(g => g.Act == 2 ? g with { EligibilityAndOrderExact = false } : g).ToArray() };
        check(CoreStartingAct(incompleteSelection, out var firstAct) && firstAct == generation.SelectedActs[0],
            "Starting act selection is independent of later uncertain groups");
        check(!CoreStartingAct(incompleteSelection with { ActSelectionGroups = incompleteSelection.ActSelectionGroups
            .Select(g => g with { EligibilityAndOrderExact = false }).ToArray() }, out _),
            "Starting act keeps the first group's source and selection hook authority");
        bool CoreStartingAct(Beta109WorldGenerationSnapshot source, out ModelKey act) =>
            RolltheSpire2.Core.World.Beta109.Beta109WorldSnapshotProjector.TryGetStartingAct(source, input.RootHash, "other-seed", out act);
        var missingFirstAncient = projectedAuthority.WorldAuthority with { Beta109Generation = generation with {
            OrderedActCatalog = generation.OrderedActCatalog.Select(a => a.Act == 1
                ? a with { UnlockedAncientOrderExact = false } : a).ToArray() } };
        var partialWorld = RolltheSpire2.Core.World.Beta109.Beta109WorldPredictionProvider.Predict(input.CanonicalSeed,
            context.Ascension, 0, context.CharacterKey, missingFirstAncient, AncientOptionConditionProfile.BroadDefault);
        var rawOnly = partialWorld.EventPoolSequencePrediction!.Acts.Single(a => a.Act == 1);
        var expectedRaw = document.World.EventPoolSequencePrediction!.Acts.Single(a => a.Act == 1).RawEntries;
        check(expectedRaw.Count > 0 && rawOnly.RawEntries.Select(e => e.EventKey).SequenceEqual(expectedRaw.Select(e => e.EventKey)) && rawOnly.OpeningAncientCursorOffset == null &&
            rawOnly.Entries.Count == 0 && rawOnly.Precision == PredictionPrecision.Unknown,
            "Production World retains the first raw event queue when its effective cursor and later acts are unknown");
        var secondBossPresence=partyOffers with {VariantBossBranches=[new(3,generation.SelectedActs[2],
            ModelKeySetFilter.Empty,ModelKeySetFilter.Empty,true)]};
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(secondBossPresence,partyObservation).Disposition==SearchDisposition.Unknown,
            "IncludesSecondBoss requires a Boss observation even when both child identity filters are empty");
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(partyWorld with {Players=[new(0,new([],[],[opening.RootRelicKey]))]},
            partyObservation).Disposition==SearchDisposition.NoMatch,"Known party offer mismatch decides conjunction after unknown World");
        check(ProductionExactSearchEvaluator.EvaluatePartyObservations(partyOffers,partyObservation with {
            Players=[partyObservation.Players[0] with {IdentityPrecision=PredictionPrecision.Unknown,IssueCode="Party.NeowAuthorityIncomplete"}]
        }).Disposition==SearchDisposition.Unknown,"Unknown party offer identity cannot prove its predicate");

        var residualQuery=SearchQuery.Empty with {
            TransformationAggregate=new(TransformationOpening.BonesLeafyNewLeaf,TransformationPickupOrder.Any,false,false,false,
                TransformationAggregatePredicate.RareCountAtLeast,1,[]),
            RelicSequenceConstraints=[new(RelicSequenceKind.Common,SearchSequenceRangeMode.ExactSlot,1,
                new([relics.Lanes.Single(l=>l.Kind==RelicSequenceKind.Common).Entries.First().RelicKey],[],[]))]
        };
        var residualResult=ProductionExactSearchEvaluator.Evaluate(Compile(residualQuery),
            TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,"0000000001FA"));
        var bound=Compile(residualQuery with { OpeningRoute=new(BaseGameModelKeys.Relics.NeowsBones),
            OpeningRouteRelicRequirement=new(BaseGameModelKeys.Relics.NeowsBones,
                [BaseGameModelKeys.Relics.LeafyPoultice, BaseGameModelKeys.Relics.NewLeaf]) });
        check(residualResult.Evaluation.Disposition is SearchDisposition.Match or SearchDisposition.NoMatch &&
            residualResult.Evaluation.Disposition==ProductionExactSearchEvaluator.Evaluate(bound,
                TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,"0000000001FA")).Evaluation.Disposition,
            "The pair named by the transform alone must resolve the same relic bag");

        // Keep real World facts and one real N predicate; change only the observed
        // Neow domain to incomplete. No route-specific negations are combined.
        var boss=document.World!.Bosses.First();
        var offer=document.Neow!.Choices.First().RelicKey;
        SearchQuery Query(bool rejectBoss) => LegacySearchQueryAdapter.FromFilter(NeowSearchFilter.Empty with {
            NeowRelics=new([offer],[],[]),BossFilters=[new(boss.Act,rejectBoss?new([],[],[boss.BossKey]):new([boss.BossKey],[],[]))]});
        var unknownDocument=SeedPredictionFactsFactory.Create(request!,context.Detection,context.Authority.ProfileId,"DomainUncertaintyFixture",
            input.CanonicalSeed,[],[],[],SeedPredictionInputStatus.Ready,
            neowStatus:SeedDomainEvaluationStatus.Unknown,neowIssueCode:"SnapshotAuthorityIncomplete");
        // Copy the independent immutable section payloads; no simulated state changes.
        var independent = unknownDocument with { World = document.World, Relics = document.Relics, CombatRewards = document.CombatRewards };
        var mismatch=ProductionQueryValidator.EvaluateCheap(Compile(Query(true)),independent);
        check(mismatch.Disposition==SearchDisposition.NoMatch && mismatch.FailureCode=="BossFilterRejected:Act"+boss.Act,
            "Independent proven World mismatch decides conjunction after unknown Neow");
        var unknown=ProductionQueryValidator.EvaluateCheap(Compile(Query(false)),independent);
        check(unknown.Disposition==SearchDisposition.Unknown && unknown.FailureCode=="NeowDomainUnknown:SnapshotAuthorityIncomplete" && unknown.Witnesses.Count==0,
            "Independent World Match cannot manufacture a missing Neow witness");
    }

    internal static int RunPartyIndependentMismatch()
    {
        int checks = 0;
        var captured = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context;
        CheckPartyIndependentMismatch(captured, (pass, reason) =>
        {
            if (!pass) throw new InvalidOperationException(reason);
            checks++;
        });
        Console.WriteLine($"PartyExactIndependent checks={checks};PASS");
        return 0;
    }

    private static void CheckPartyIndependentMismatch(SearchContext captured, Action<bool, string> check)
    {
        const string seed = "000000000KL6";
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
        // A typed partial-authority fixture for reachable authored MP requests,
        // not a claim that a native capture has encountered these missing facts.
        SearchContext Context(bool missingWorld, bool missingRewards)
        {
            var source = captured.Authority;
            var world = source.WorldAuthority!;
            var generation = world.Beta109Generation!;
            var players = Enumerable.Range(0, 2).Select(slot => new RuntimeContextAuthoritySnapshot(
                source.Character, source.Ascension, slot, 2, source.NoRunModifiers, source.VanillaNeowCatalogExact,
                source.AllCharacterCardPoolsUnlocked, source.UnlockedCommonCards, source.UnlockedUncommonCards,
                source.GameVersion, source.ProfileId, source.IsVanilla, source.SourceModId, source.SourceAssembly,
                source.SourceAuthority, source.Completeness, source.ResolutionStatus,
                missingRewards && slot == 0 ? source.EffectAuthority! with { CharacterRewardPool = null,
                    CharacterRewardPoolExact = false, CharacterRewardIdentityPoolExact = false } : source.EffectAuthority,
                world with { Beta109Generation = generation with {
                    GameMode = WorldGameMode.Multiplayer, IsMultiplayer = true, PlayerCount = 2, PersonalPlayerSlot = slot,
                    PartyBossDiscoveryExact = true, RelicInitializationExact = !missingWorld && generation.RelicInitializationExact,
                    LobbyPlayers = Enumerable.Range(0, 2).Select(i => new Beta109LobbyPlayerSnapshot(i, source.Character.CharacterKey, false, true)).ToArray(),
                    PartyRelicBuckets = Enumerable.Repeat(generation.PlayerRelicBuckets, 2).ToArray()
                } }, WorldGameMode.Multiplayer, PredictionGameModeAuthority.ExplicitRequest)).ToArray();
            return captured with { Authority = players[0], Party = new OrderedPartyAuthority(players,
                ["CapturedSoloPools.FixedSlotFixture", "CapturedSoloPools.FixedSlotFixture"], players[0].WorldAuthority!) };
        }
        SearchQuery Table(SearchQuery first, SearchQuery last) => SearchQuery.Empty with { Players =
            [new(0, ModelKeySetFilter.Empty) { Conditions = first }, new(1, ModelKeySetFilter.Empty) { Conditions = last }] };
        PreparedSearch Plan(SearchContext context, SearchQuery query)
        {
            var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new(seed, 1, 1, 1));
            check(compiled.Success, "Independent party repro compiles the actual authored request: " + compiled.Issue);
            return compiled.Plan!;
        }
        ProductionExactSearchResult Exact(SearchContext context, SearchQuery query) =>
            ProductionExactSearchEvaluator.Evaluate(Plan(context, query).Model, input);
        var healthy = Context(false, false);
        var owner = healthy.Party!.Players[1];
        int actualTrial = Beta111TrialTinkerProjector.TrialCase(input.RootHash, 1);
        SearchQuery Event(bool match) => SearchQuery.Empty with { EventResultConditions =
            [new(EventResultConditionKind.TrialCase, new("EVENT", "TRIAL")) {
                TrialCase = (TrialCaseTarget)(match ? actualTrial : (actualTrial + 1) % 3) }] };
        var merchantAuthority = Beta111MerchantColorlessAuthority.From(owner);
        var shop = Beta111NormalMerchantColorlessSequenceProjector.Project(input.RootHash, merchantAuthority, 1);
        check(shop.Precision == PredictionPrecision.Exact && merchantAuthority.UncommonPool.Count > 1,
            "Independent Shop repro has actual exact copied pool authority");
        var actualShop = shop.Merchants.Single().UncommonColorless;
        SearchQuery Shop(bool match) => SearchQuery.Empty with { MerchantColorlessConditions =
            [new(1, MerchantColorlessSlot.Uncommon, match ? actualShop : merchantAuthority.UncommonPool.First(k => k != actualShop))] };
        foreach (var canonical in new Func<bool, SearchQuery>[] { Event, Shop })
        {
            check(Exact(healthy, Table(SearchQuery.Empty, canonical(true))).IsMatch,
                "Matching canonical-only party request remains confirmed");
            var single = Plan(healthy, Table(SearchQuery.Empty, canonical(false)));
            var child = SearchPreparationCompiler.ForPlayer(single.Model, single.Model.CompiledSearch.PlayerSearches[1]);
            check(ProductionExactSearchEvaluator.Evaluate(child, input).Evaluation.Disposition == SearchDisposition.NoMatch,
                "Actual standalone P2 Exact proves the independent contradiction");
        }
        var incompleteWorld = Context(true, false);
        var initial = PartySeedInformation.Project(seed, healthy.Party!);
        var worldPredicate = SearchQuery.Empty with { LegacyWorld = LegacyWorldSemanticConstraints.Empty with {
            BossFilters = [new(1, new([initial.Bosses.First(b => b.Act == 1).BossKey], [], []))] } };
        var missingRelics = SearchQuery.Empty with { RelicSequenceConstraints =
            [new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot, 1,
                new([BaseGameModelKeys.OrdinaryRelics.Whetstone], [], []))] };
        var missingCards = SearchQuery.Empty with { CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered,
            [captured.Authority.EffectAuthority!.CharacterRewardPool!.First().CardKey]) };
        foreach (var (name, context, first, shared) in new[] {
            ("shared World", incompleteWorld, SearchQuery.Empty, worldPredicate),
            ("unselected P1 relic", incompleteWorld, missingRelics, SearchQuery.Empty),
            ("selected-continuation P1 reward", Context(false, true), missingCards, SearchQuery.Empty) })
        {
            SearchQuery Query(SearchQuery last) => Table(first, last) with { LegacyWorld = shared.LegacyWorld };
            // Keep the family projection entry point identical in the baseline;
            // a shared-W-only request uses the separate initial-information path.
            var unresolved = Exact(context, Query(Event(true)));
            check(unresolved.Evaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported,
                name + " baseline is unresolved through the real evaluator: " + unresolved.Evaluation.FailureCode);
            string before = JsonSerializer.Serialize(context.Party!.Players);
            foreach (var canonical in new Func<bool, SearchQuery>[] { Event, Shop })
            {
                var matching = Exact(context, Query(canonical(true)));
                check(matching.Evaluation.Disposition == unresolved.Evaluation.Disposition &&
                    matching.FailureCode == unresolved.FailureCode && matching.Evaluation.Witnesses.Count == 0,
                    name + ": local Match retains the original unresolved cause and cannot manufacture a joint witness");
                var mismatch = Exact(context, Query(canonical(false)));
                check(mismatch.Evaluation.Disposition == SearchDisposition.NoMatch && !mismatch.IsMatch &&
                    ReferenceEquals(mismatch.Authority, context.Authority),
                    name + ": independent P2 contradiction rejects the whole request after unresolved predecessor");
                var scope = mismatch.Evaluation.Evidence.Single(e => e.Code == "Party.ChildEvaluationScope");
                check(scope.Ordinal == 2 && scope.RelatedKey == owner.Character.CharacterKey,
                    name + ": rejection provenance identifies the actual P2 observation");
            }
            check(JsonSerializer.Serialize(context.Party.Players) == before,
                name + ": independent checks preserve copied authority inputs");
        }
    }

    private static void CheckPartyUnverifiedAuthority(SearchContext captured, Action<bool, string> check)
    {
        const string seed = "000000000KL6"; // The real four-player P4 failure at ordinal 22650.
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
        var characters = BaseGameModelKeys.Characters.All.Take(4).ToArray();
        var world = RelicSequenceFixtureFactory.CreateModern();
        // Always-available typed boundary fixture. Its missing C pool is explicit;
        // it is not represented as a native captured multiplayer reward model.
        var players = characters.Select((character, slot) =>
        {
            var owner = Beta110FastSearchFixtureAuthority.CreateBeta111(character, 10, slot, 4);
            var effects = owner.EffectAuthority! with { CharacterRewardPool = null,
                CharacterRewardPoolExact = false, CharacterRewardIdentityPoolExact = false };
            return owner.WithEffectAuthority(effects).WithWorldAuthority(world with {
                CapturedProfileId = RuntimeProfileId.Beta111,
                Beta109Generation = world.Beta109Generation! with { Profile = RuntimeProfileId.Beta111,
                    CharacterKey = character, GameMode = WorldGameMode.Multiplayer, IsMultiplayer = true,
                    PlayerCount = 4, PersonalPlayerSlot = slot, PartyBossDiscoveryExact = true,
                    LobbyPlayers = characters.Select((key, index) => new Beta109LobbyPlayerSnapshot(index, key, false, true)).ToArray(),
                    PartyRelicBuckets = Enumerable.Repeat(world.Beta109Generation.PlayerRelicBuckets, 4).ToArray() }
            });
        }).ToArray();
        var party = new OrderedPartyAuthority(players, Enumerable.Repeat("ControlledMissingCForBoundary", 4).ToArray(), players[0].WorldAuthority!);
        var context = captured with { Authority = players[0], CharacterKey = characters[0], Party = party };
        foreach (int activeSlot in new[] { 0, 3 })
        {
            var query = SearchQuery.Empty with { Players = Enumerable.Range(0, 4).Select(slot =>
                new PlayerOfferQuery(slot, ModelKeySetFilter.Empty) { Conditions = slot == activeSlot
                    ? SearchQuery.Empty with { CombatCardRewards = new(6, CombatRewardSequenceOrderMode.Unordered,
                        [new ModelKey("CARD", "BETA111_TRANSFORM_19"), null, null, null, null, null]) }
                    : SearchQuery.Empty }).ToArray() };
            var compiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new(seed, 1, int.MaxValue, 1));
            check(compiled.Success, "Controlled mixed-character party request preserves a missing C observation");
            var request = compiled.Plan!;
            var unknown = ProductionExactSearchEvaluator.Evaluate(request.Model, input);
            check((unknown.Evaluation.Disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported) && !unknown.IsMatch,
                "Missing personal C remains an actual unresolved model outcome");
            check(ReferenceEquals(unknown.Authority, request.Model.Authority), "P1 and P4 non-Match return the parent authority");
            if (activeSlot == 3)
            {
                var scope = unknown.Evaluation.Evidence.Single(e => e.Code == "Party.ChildEvaluationScope");
                check(scope.Ordinal == 4 && scope.RelatedKey == characters[3] && scope.AuthorityFingerprint!.Length > 0,
                    "Whole-table unresolved result preserves its actual child slot/character provenance");
                CheckPartyUnknownPublication(request, unknown.Evaluation, check);
            }
        }
        // An explicit native-capture regression can be supplied by the existing
        // Host exporter. The committed check never depends on an ignored path.
        string? nativeContext = Environment.GetEnvironmentVariable("RT2_PARTY_EXACT_REPRO_CONTEXT");
        string? nativeWorkload = Environment.GetEnvironmentVariable("RT2_PARTY_EXACT_REPRO_WORKLOAD");
        if (nativeContext is null && nativeWorkload is null) return;
        if (string.IsNullOrWhiteSpace(nativeContext) || string.IsNullOrWhiteSpace(nativeWorkload))
            throw new ArgumentException("Native party Exact repro needs both context and workload paths");
        var realContext = ProductionSearchReplay.Read<ProductionSearchReplayContext>(nativeContext).Context;
        var realWorkload = ProductionSearchReplay.Read<ProductionSearchReplayWorkload>(nativeWorkload);
        check(realContext.Party is { Players.Count: 4 } realParty && realParty.Players[3].Character.CharacterKey == BaseGameModelKeys.Characters.Regent,
            "Native regression retains the actual four-player Regent P4 owner");
        var realCompiled = SearchPreparationCompiler.Compile(SearchCompiler.Compile(realWorkload.Query, realContext),
            realWorkload.Options with { StartSeed = seed, ScanCount = 1, TargetMatchCount = int.MaxValue });
        check(realCompiled.Success, "Native four-player ordinal 22650 request remains admissible");
        var real = realCompiled.Plan!;
        var result = ProductionExactSearchEvaluator.Evaluate(real.Model, input);
        check(result.Evaluation.Disposition == SearchDisposition.Unknown && result.Evaluation.FailureCode == "NoEligibleUnpinnedRewardRoute" &&
            result.FailureCode == "NoEligibleUnpinnedRewardRoute" && ReferenceEquals(result.Authority, real.Model.Authority),
            "Native ordinal 22650 preserves the original Unknown cause in the parent envelope");
        var provenance = result.Evaluation.Evidence.Single(e => e.Code == "Party.ChildEvaluationScope");
        check(provenance.Ordinal == 4 && provenance.RelatedKey == BaseGameModelKeys.Characters.Regent && result.Evaluation.Witnesses.Count == 0,
            "Native unresolved child has scoped provenance without a fabricated Match witness");
        CheckPartyUnknownPublication(real, result.Evaluation, check);
    }

    private static void CheckPartyUnknownPublication(PreparedSearch request, SearchQueryEvaluation evaluation,
        Action<bool, string> check)
    {
        var execution = FamilyPlanner.InOrder([]); // Exercise the one actual terminal root; filtering is not under test.
        var session = new ProductionSearchSession(request, execution, FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), 1, 4, null, "");
        try
        {
            check(session.Completion.Wait(15000), "Party unresolved terminal publication completes");
            var progress = session.GetProgress();
            var outputs = new List<SearchCandidate>();
            while (session.TryReadCandidate(out var candidate)) outputs.Add(candidate!);
            check(progress.State == SearchRunState.Completed && progress.MatchCount == 0 && progress.UnverifiedCandidateCount == 1 &&
                progress.PendingCandidateCount == 0 && outputs.Count == 1 && string.IsNullOrEmpty(progress.FailureCode),
                "A real unresolved child is delivered once unverified, without a session fault or fake pending work");
            var output = outputs.Single();
            check(output.CharacterKey == request.Model.CharacterKey && ReferenceEquals(output.Authority, request.Model.Authority) &&
                output.Authority.PlayerSlotIndex == 0,
                "Party candidate metadata retains the parent identity without an invented analysis request");
            string issue = evaluation.FailureCode;
            if (evaluation.RouteRejections.Count > 0)
                issue += "\n" + string.Join("\n", evaluation.RouteRejections.Select(r =>
                    $"route={r.RouteId};disposition={r.Disposition};reason={r.Reason}"));
            foreach (var scope in evaluation.Evidence.Where(e => e.Code == "Party.ChildEvaluationScope").Take(4))
                issue += $"\nsource=P{scope.Ordinal};character={scope.RelatedKey}";
            check(output.ValidationIssue.Contains("source=P4;character=CHARACTER:REGENT", StringComparison.Ordinal),
                "Persisted unresolved output names its actual P4 Regent child source");
            check(output.ValidationDisposition == evaluation.Disposition && output.ValidationIssue == issue &&
                JsonSerializer.Serialize(output.Evaluation) == JsonSerializer.Serialize(evaluation) && output.Witnesses.Count == 0,
                "Unverified publication retains the original cause and scoped evidence without a Match witness");
            const ulong ordinal = 22650;
            check(session.GetSafeNextOrdinal() == ordinal + 1 && session.CaptureContinuation()!.PendingCandidates.Count == 0,
                "Completed unresolved root advances the trustworthy scan frontier without pending loss");
            check(session.CaptureContinuation()!.NextOrdinal == ordinal, "Unacknowledged unresolved output remains durable work");
            session.AcknowledgeCandidate(output.Seed);
            check(session.CaptureContinuation()!.NextOrdinal == ordinal + 1,
                "Acknowledged unresolved output advances the durable cursor once");
        }
        finally { session.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    private static void CheckExactCancellationWindow(PreparedSearch request, Action<bool, string> check)
    {
        using var heldEntered = new ManualResetEventSlim();
        using var targetEntered = new ManualResetEventSlim();
        using var releaseHeld = new ManualResetEventSlim();
        using var releaseTarget = new ManualResetEventSlim();
        int entered = 0;
        CancellationToken heldToken = default;
        void BeforeExact(CancellationToken token)
        {
            if (Interlocked.Increment(ref entered) == 1)
            {
                heldToken = token;
                heldEntered.Set();
                if (!releaseHeld.Wait(10000)) throw new TimeoutException("Held Exact release");
            }
            else
            {
                targetEntered.Set();
                if (!releaseTarget.Wait(10000)) throw new TimeoutException("Target Exact release");
            }
        }
        var execution = FamilyPlanner.InOrder([]);
        var session = new ProductionSearchSession(request, execution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), 2, 2, null, "", beforeExactEvaluate: BeforeExact);
        try
        {
            check(heldEntered.Wait(10000) && targetEntered.Wait(10000), "Both real Exact workers reach the synchronous boundary");
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var lifetime = (CancellationTokenSource)typeof(ProductionSearchSession).GetField("_lifetime", fields)!.GetValue(session)!;
            var completed = typeof(ProductionSearchSession).GetField("_completedExactAttempts", fields)!;
            bool observedWindow = false;
            // CTS callbacks run LIFO. Register after ForEach has linked its child,
            // so target completion cannot propagate to that child until this exits.
            using var registration = lifetime.Token.Register(() =>
            {
                observedWindow = lifetime.IsCancellationRequested && !heldToken.IsCancellationRequested;
                releaseHeld.Set();
                if (!SpinWait.SpinUntil(() => (long)completed.GetValue(session)! == 2 ||
                        session.GetProgress().PendingCandidateCount != 0, 10000))
                    throw new TimeoutException("Held Exact did not finish inside the propagation window");
            });
            releaseTarget.Set();
            check(session.Completion.Wait(15000), "Target cancellation finishes after deterministic propagation window");
            check(observedWindow, "Parent is cancelled while the actual candidate token remains uncancelled");
            var progress = session.GetProgress();
            check(progress.State == SearchRunState.Completed && progress.MatchCount == 1 &&
                progress.PendingCandidateCount == 0 && !progress.CancellationRequested && string.IsNullOrEmpty(progress.FailureCode),
                "Target stop does not manufacture a candidate failure or a user cancellation");
            var results = new List<SearchCandidate>();
            while (session.TryReadCandidate(out var candidate)) results.Add(candidate!);
            check(results.Count == 1 && results[0].ValidationDisposition == SearchDisposition.Match,
                "Only the real target publication is delivered");
            ulong delivered = results[0].Seed == Beta110SeedCodec.FormatOrdinal(0) ? 0UL : 1UL;
            ulong unfinished = 1UL - delivered;
            check(session.GetSafeNextOrdinal() == unfinished, "Unpublished candidate remains at the safe scan frontier");
            var beforeAck = session.CaptureContinuation()!;
            var saved = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(beforeAck))!;
            check(saved.PendingCandidates.Count == 0 && saved.NextOrdinal == Math.Min(delivered, unfinished) &&
                saved.UnreceivedOrdinals!.SequenceEqual(new[] { delivered }) &&
                saved.ContinuationFingerprint == beforeAck.ContinuationFingerprint,
                "Saved continuation preserves the unreceived result, identity and unfinished work");
            session.AcknowledgeCandidate(results[0].Seed);
            var received = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(session.CaptureContinuation()))!;
            check(received.NextOrdinal == unfinished && received.UnreceivedOrdinals!.Count == 0 &&
                received.PendingCandidates.Count == 0, "ACK advances only the received result and retains the unfinished candidate");

            var remaining = SearchPreparationCompiler.Compile(request.Model.CompiledSearch, request.RunOptions with
            { StartSeed = Beta110SeedCodec.FormatOrdinal(received.NextOrdinal), ScanCount = 2 - (long)received.NextOrdinal,
                TargetMatchCount = 2, WorkerCount = 1 }).Plan!;
            var resumed = new ProductionSearchSession(remaining, execution,
                FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(remaining, execution), execution), 2, 2, null, "", continuation: received);
            try
            {
                check(resumed.Completion.Wait(10000), "Saved target cancellation resumes to completion");
                var resumedResults = new List<SearchCandidate>();
                while (resumed.TryReadCandidate(out var candidate)) resumedResults.Add(candidate!);
                check(resumedResults.Count == 1 && resumedResults[0].Seed == Beta110SeedCodec.FormatOrdinal(unfinished) &&
                    results.Concat(resumedResults).Select(c => c.Seed).Distinct().Count() == 2,
                    "Resume checks the unfinished candidate without duplicating the acknowledged result");
                foreach (var result in resumedResults) resumed.AcknowledgeCandidate(result.Seed);
                var final = resumed.CaptureContinuation()!;
                check(resumed.GetProgress().State == SearchRunState.Completed && final.NextOrdinal == 2 &&
                    final.PendingCandidates.Count == 0 && final.UnreceivedOrdinals!.Count == 0,
                    "Resumed ACK commits the full prefix without losing pending or delivery obligations");
            }
            finally { resumed.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        }
        finally
        {
            releaseHeld.Set();
            releaseTarget.Set();
            session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void CheckStoppedExact(PreparedSearch fixture, ProductionExactSearchResult positive,
        Action<bool, string> check)
    {
        // A cancelled session does not make an unrelated OCE a normal stop.
        foreach (string mode in new[] { "normal", "tokenless", "foreign", "unsignalled" })
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var foreign = new CancellationTokenSource();
            foreign.Cancel();
            CancellationToken candidateToken = default;
            var original = mode == "foreign"
                ? new OperationCanceledException("InjectedForeignCancellation", new IOException("OriginalCancellationCause"), foreign.Token)
                : new OperationCanceledException("InjectedTokenlessCancellation", new IOException("OriginalCancellationCause"));
            var request = fixture with { RunOptions = fixture.RunOptions with { WorkerCount = 1, TargetMatchCount = 3 } };
            var execution = FamilyPlanner.InOrder([]);
            int attempts = 0;
            void BeforeExact(CancellationToken token)
            {
                candidateToken = token;
                if (Interlocked.Increment(ref attempts) != 1) return;
                entered.Set();
                if (!release.Wait(10000)) throw new TimeoutException("Stopped Exact release");
            }
            ProductionExactSearchResult Evaluate(SearchModel _, TrustedRootHashInput input)
            {
                if (input.CanonicalSeed != request.CanonicalStartSeed) return positive;
                if (mode == "unsignalled")
                    throw new OperationCanceledException("InjectedCandidateCancellation", new IOException("OriginalCancellationCause"), candidateToken);
                throw original;
            }
            var session = new ProductionSearchSession(request, execution,
                FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), 2, 2, null, "", exactEvaluator: mode == "normal" ? null : Evaluate,
                beforeExactEvaluate: BeforeExact);
            try
            {
                check(entered.Wait(10000), "Stopped Exact entered: " + mode);
                if (mode != "unsignalled") session.Cancel();
                release.Set();
                check(session.Completion.Wait(10000), "Stopped Exact finishes: " + mode);
                var progress = session.GetProgress();
                var saved = JsonSerializer.Deserialize<SearchContinuationSnapshot>(JsonSerializer.Serialize(session.CaptureContinuation()))!;
                check(progress.State == (mode == "unsignalled" ? SearchRunState.Completed : SearchRunState.Cancelled) &&
                    string.IsNullOrEmpty(progress.FailureCode), "Only requested stops classify the session as cancelled: " + mode);
                if (mode == "normal")
                    check(saved.NextOrdinal == 0 && saved.PendingCandidates.Count == 0 && progress.ScannedCount == 0 &&
                        !session.TryReadCandidate(out _), "Same requested token leaves cancelled Exact unfinished without an error");
                else
                {
                    var pending = saved.PendingCandidates.Single();
                    check(progress.PendingCandidateCount == 1 && pending.Ordinal == 0 && pending.Stage == "CandidateCheck" &&
                        pending.Attempts == 1 && pending.ExceptionText.Contains("OriginalCancellationCause", StringComparison.Ordinal) &&
                        pending.ExceptionText.Contains(mode == "foreign" ? "InjectedForeignCancellation" :
                            mode == "tokenless" ? "InjectedTokenlessCancellation" : "InjectedCandidateCancellation", StringComparison.Ordinal) &&
                        pending.QueryFingerprint == request.Model.CompiledSearch.SemanticFingerprint &&
                        pending.SnapshotFingerprint == request.SnapshotFingerprint,
                        "Unexpected cancellation retains original cause and candidate identity as pending: " + mode);
                    check(session.GetDiagnosticSummary().DispositionCounts.Values.Sum() == progress.ScannedCount - 1,
                        "Unexpected cancellation is never a semantic disposition: " + mode);
                }
            }
            finally
            {
                release.Set();
                session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }

    private static void CheckCandidatePublication(
        PreparedSearch fixture,
        ProductionExactSearchResult positive,
        ulong start,
        Action<bool, string> check)
    {
        // Reuse one already verified Exact result. Only two synthetic publications
        // run per case; no seed search or native/GPU execution is needed.
        var request = fixture with { RunOptions = fixture.RunOptions with
            { ScanCount = 2, TargetMatchCount = 2, WorkerCount = 2 } };
        var execution = FamilyPlanner.InOrder([]);
        var firstReserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask BeforePublish(int reservation, CancellationToken token)
        {
            if (reservation == 1)
            {
                firstReserved.TrySetResult();
                await releaseFirst.Task.WaitAsync(token).ConfigureAwait(false);
            }
            else
                await firstReserved.Task.WaitAsync(token).ConfigureAwait(false);
        }
        var reordered = new ProductionSearchSession(request, execution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), 2, 1, null, "",
            exactEvaluator: (_, _) => positive, beforeCandidatePublish: BeforePublish);
        try
        {
            check(firstReserved.Task.Wait(10000), "First match reservation is paused");
            SearchCandidate? publishedFirst = null;
            check(SpinWait.SpinUntil(() => reordered.TryReadCandidate(out publishedFirst), 10000),
                "Later reservation publishes while the first is paused");
            check(SpinWait.SpinUntil(() => reordered.GetProgress().MatchCount >= 1, 10000),
                "Published candidate becomes visible in progress");
            check(reordered.GetProgress().MatchCount == 1,
                "Reserved but unpublished candidate is not counted");
            check(!reordered.Completion.IsCompleted && reordered.GetProgress().State == SearchRunState.Running,
                "Last reservation cannot finish or cancel an earlier publication");
            check(reordered.GetSafeNextOrdinal() == start,
                "In-flight Exact batch does not advance the safe cursor");
            releaseFirst.TrySetResult();
            check(reordered.Completion.Wait(10000), "All reserved candidates finish publishing");
            var emitted = new List<SearchCandidate> { publishedFirst! };
            while (reordered.TryReadCandidate(out var candidate)) emitted.Add(candidate!);
            var progress = reordered.GetProgress();
            check(progress.State == SearchRunState.Completed && progress.MatchCount == 2 && emitted.Count == 2,
                "Automatic completion counts exactly the published target");
            check(emitted.Select(candidate => candidate.Seed).Distinct().Count() == 2,
                "Reordered publications retain both distinct candidates");
            check(reordered.GetSafeNextOrdinal() == start + 2,
                "Successful reordered publications commit the complete prefix");
        }
        finally
        {
            releaseFirst.TrySetResult();
            reordered.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        // Leave a capacity-one result queue full. The second reservation must
        // remain cancellable and must not inflate the count or safe cursor.
        request = request with { RunOptions = request.RunOptions with { WorkerCount = 1 } };
        var secondReserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ValueTask ObserveReservation(int reservation, CancellationToken _)
        {
            if (reservation == 2) secondReserved.TrySetResult();
            return ValueTask.CompletedTask;
        }
        var cancelled = new ProductionSearchSession(request, execution,
            FamilySearchEtaProjectorV1.Project(SearchEstimationPreparation.ForRun(request, execution), execution), 2, 1, null, "",
            exactEvaluator: (_, _) => positive, beforeCandidatePublish: ObserveReservation);
        try
        {
            check(secondReserved.Task.Wait(10000), "Full result queue has a second reserved match");
            check(cancelled.GetProgress().MatchCount == 1 && !cancelled.Completion.IsCompleted,
                "Full result queue only counts the first published match");
            cancelled.Cancel();
            check(cancelled.Completion.Wait(10000), "Cancellation terminates with a full result queue");
            int emitted = 0;
            while (cancelled.TryReadCandidate(out _)) emitted++;
            var progress = cancelled.GetProgress();
            check(progress.State == SearchRunState.Cancelled && progress.MatchCount == 1 && emitted == 1,
                "Cancellation preserves the published count and buffered candidate");
            check(cancelled.GetSafeNextOrdinal() == start + 1,
                "Unpublished cancelled candidate remains resumable");
            var continuation = cancelled.CaptureContinuation()!;
            check(continuation.NextOrdinal == start && continuation.PendingCandidates.Count == 0 &&
                continuation.UnreceivedOrdinals!.SequenceEqual(new[] { start }),
                "Cancellation abandons the blocked publication while retaining the actual buffered result for delivery");
        }
        finally
        {
            cancelled.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private sealed class SelectedWorldFault(FilterBodyDescription body) : IFilterExecution
    {
        internal static FilterBodyDescription Describe(RuntimeProfileId profile) => new(
            new PreparedFilter("W.World")
            {
                AnalyticalCost = new("W.World", 8, [], "Injected"),
                Survival = FamilySurvivalProjection.Resolved("W.World", .5, "Injected")
            }, "InjectedW", profile)
        {
            CreateExecution = static (description, _) => new SelectedWorldFault(description)
        };
        public FilterBodyDescription Body { get; } = body;
        public bool ExecutionFaulted { get; private set; }
        public ValueTask<FamilyCandidateSet> FilterAsync(FilterRuntimeServices services,FamilyCandidateSet input,CancellationToken token)
        {
            ExecutionFaulted = true;
            return ValueTask.FromException<FamilyCandidateSet>(new InvalidOperationException("InjectedSelectedWFailure"));
        }
        public ValueTask DisposeAsync(FilterRuntimeServices services) => ValueTask.CompletedTask;
    }
}
