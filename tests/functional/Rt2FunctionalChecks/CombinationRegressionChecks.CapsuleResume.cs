using System.Text.Json;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class CombinationRegressionChecks
{
    private static void CheckCapsuleOpeningContinuation(SearchContext released)
    {
        // The controlled bag fixes presence and absence of the affected hooks.
        // These donor snapshots do not stand in for a captured multiplayer run.
        const string version = "0.114.0";
        var raw = File.ReadAllText("tools/ProductionSearchHost/Corpus/v1/context.json");
        var modern = JsonSerializer.Deserialize<ProductionSearchReplayContext>(
            raw.Replace("0.111.0", version, StringComparison.Ordinal), ProductionSearchReplay.JsonOptions)!.Context;
        var small = BaseGameModelKeys.Relics.SmallCapsule;
        var whetstone = new NeowEffectRelicSnapshot(BaseGameModelKeys.OrdinaryRelics.Whetstone, 0, EffectRelicRarity.Common,
            NestedRelicEffectKind.Whetstone, SourceAssembly: "sts2");
        var mod = new NeowEffectRelicSnapshot(new("RELIC", "ORDINARY_MOD_RESUME_FIXTURE"), 1, EffectRelicRarity.Common,
            NestedRelicEffectKind.UnknownHook, SourceAssembly: "fixture-mod");
        SearchContext Context(SearchContext context, params NeowEffectRelicSnapshot[] bag) =>
            PartyContext(context, 2, [small, BaseGameModelKeys.Relics.Kaleidoscope], bag);

        var curse = new NeowStructuredEffectSearchCondition(Bones, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.FinalCurse, NeowStructuredOutputKind.Curse, [BaseGameModelKeys.Cards.Guilty]);
        var orderedBones = SearchQuery.Empty with { OpeningRoute = new(Bones),
            OpeningRouteRelicRequirement = new(Bones, [small, BaseGameModelKeys.Relics.Kaleidoscope], BonesRouteOrderMode.ExactOrder) };
        var watch = Table(2, (1, orderedBones with { StructuredOpeningEffects = [curse] }));
        var bagIdentity = new NeowStructuredEffectSearchCondition(small, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [whetstone.RelicKey]);
        var contents = Table(2, (1, orderedBones with { StructuredOpeningEffects = [bagIdentity] }));
        var unrelated = Table(2, (1, orderedBones));
        const ulong first = 12, next = 96;
        string start = Beta110SeedCodec.FormatOrdinal(first);
        var modernContext = Context(modern, whetstone);
        var oldRules = Compile(Context(released, whetstone, mod), watch, start);
        var watchPlan = Compile(modernContext, watch, start);
        var defaults = Compile(Context(modern, whetstone, mod with { UsesDefaultDropEligibility = true }), contents, start);
        var overridden = Compile(Context(modern, whetstone, mod with { UsesDefaultDropEligibility = false }), contents, start);
        var unknownDrop = Compile(Context(modern, whetstone, mod), contents, start);
        var unaffectedBefore = Compile(Context(modern, whetstone, mod), unrelated, start);
        var unaffectedNow = Compile(Context(modern, whetstone, mod with { UsesDefaultDropEligibility = true }), unrelated, start);

        string Prior(PreparedSearch plan) => SearchContinuationIdentity.For(plan.Model.CompiledSearch, plan.Model.CombatRewardRoutePolicy);
        string Current(PreparedSearch plan) => SearchContinuationIdentity.For(plan);
        Check(Current(watchPlan) != Prior(watchPlan) && Current(oldRules) == Prior(oldRules),
            "Only modern multiplayer opens a new scan identity for the Capsule stream");
        Check(Prior(unknownDrop) == Prior(defaults) && Current(unknownDrop) == Current(overridden) &&
            Current(defaults) != Current(unknownDrop),
            "Default eligibility changes the consuming Capsule source even if the Mod relic is not a requested target");
        Check(Current(unaffectedBefore) == Current(unaffectedNow) && Current(unaffectedNow) == Prior(unaffectedNow),
            "Bones order by itself keeps its old frontier in the same catalogue");

        SearchContext Solo(SearchContext context, params NeowEffectRelicSnapshot[] source) =>
            context with { Authority = context.Authority.WithEffectAuthority(context.Authority.EffectAuthority! with
            {
                SharedRelicPoolSource = source,
                CharacterRelicPoolSource = []
            }) };

        var direct = SearchQuery.Empty with { OpeningRoute = new(small), StructuredOpeningEffects = [bagIdentity] };
        var soloDuplicate = Compile(Solo(modern, whetstone, whetstone), direct, start);
        var soloUnknownDuplicate = Compile(Solo(modern, whetstone, mod, mod), direct, start);
        var oldSoloDuplicate = Compile(Solo(released, whetstone, whetstone), direct, start);
        var soloSingle = Compile(Solo(modern, whetstone, mod with { ModStackable = false }), direct, start);
        Check(Current(soloDuplicate) != Prior(soloDuplicate) && Current(soloUnknownDuplicate) != Prior(soloUnknownDuplicate) &&
            Current(oldSoloDuplicate) == Prior(oldSoloDuplicate) && Current(soloSingle) == Prior(soloSingle),
            "Only modern solo duplicate bag entries need a new identity regardless of captured stackability");

        var capturedDuplicates = Solo(modern, whetstone, mod, mod with { UsesDefaultDropEligibility = true });
        var worldOnly = Compile(capturedDuplicates, SearchQuery.Empty with
        {
            VariantBossBranches = [new(1, new("ACT", "OVERGROWTH"), ModelKeySetFilter.Empty, ModelKeySetFilter.Empty, false)]
        }, start);
        var shopOnly = Compile(capturedDuplicates, SearchQuery.Empty with
        {
            MerchantRelicConditions = [new(1, 1, whetstone.RelicKey)]
        }, start);
        Check(Current(worldOnly) == Prior(worldOnly) && Current(shopOnly) == Prior(shopOnly),
            "Boss and merchant searches preserve their old identity even beside a changed opening bag");

        var duplicateUnknown = Compile(Context(modern, whetstone, mod, mod), contents, start);
        var duplicateStackable = mod with { ModStackable = true };
        var duplicateNonStackable = mod with { ModStackable = false };
        var stackable = Compile(Context(modern, whetstone, duplicateStackable, duplicateStackable), contents, start);
        var nonStackable = Compile(Context(modern, whetstone, duplicateNonStackable, duplicateNonStackable), contents, start);
        Check(Prior(duplicateUnknown) == Prior(stackable) && Current(duplicateUnknown) == Prior(duplicateUnknown) &&
            Current(stackable) != Prior(stackable) && Current(stackable) != Current(nonStackable),
            "Party already retained duplicates; only newly proven stackability of this Mod key changes its identity");

        // The d516ac3d product DLL returned NoMatch for the same fixture and seed.
        const string witness = "000000000027";
        Check(Exact(modernContext, watch, witness).IsMatch,
            "The newly reachable final curse match lies inside the already scanned interval");

        var folder = Directory.CreateTempSubdirectory("rt2-capsule-resume-");
        try
        {
            var store = new SearchWorkspace(folder.FullName, false);
            store.EnsureEnvironment(new SearchEnvironmentSignature { GameVersionIdentity = version, CaptureComplete = true,
                Fingerprint = "capsule-resume-controlled-environment" });
            var draft = new WorkbenchSearchDraft(watchPlan.Model.CharacterKey, watchPlan.Model.Ascension,
                watch, modern.EvaluationAssumptions.AncientEligibilityAssumptions)
            {
                Mode = WorldGameMode.Multiplayer,
                Players = modernContext.Party!.Players.Select(player => new WorkbenchPlayerDraft(
                    player.PlayerSlotIndex, player.Character.CharacterKey, null, "CapturedProfile")).ToArray()
            };
            var oldRun = store.PrepareSearchStart(draft, watchPlan, null);
            store.BindPreparedResultWorkspace(oldRun);
            var old = new SearchContinuationSnapshot(watchPlan.Model.CompiledSearch.SemanticFingerprint, watchPlan.SnapshotFingerprint,
                next, [], []) { ContinuationFingerprint = Prior(watchPlan), UnreceivedOrdinals = [] };
            var pending = new SearchPendingCandidate(first + 1, Beta110SeedCodec.FormatOrdinal(first + 1), "Exact", "Fixture",
                "Old pending candidate", old.SemanticFingerprint, old.SnapshotFingerprint, DateTimeOffset.UtcNow)
                { ContinuationFingerprint = old.ContinuationFingerprint };
            old = old with { PendingCandidates = [pending] };
            int count = checked((int)(next - first));
            var progress = new SearchProgressSnapshot(SearchRunState.Completed, count, 0, count, count + 1, 0, 0,
                SearchDisposition.Unknown, "", false);
            store.SaveCheckpoint(progress, old, next, targetHistory: oldRun.History, targetBatch: oldRun.Batch);
            store.FlushAll();

            store = new(folder.FullName, false);
            var atCursor = Compile(modernContext, watch, store.CurrentNextCursorSeed);
            var restart = store.ResolveSearchStart(draft, atCursor);
            Check(atCursor.CanonicalStartSeed == Beta110SeedCodec.FormatOrdinal(next) && restart.Plan.CanonicalStartSeed == atCursor.CanonicalStartSeed &&
                restart.Continuation is null && restart.InitialContinuation is { NextOrdinal: next } &&
                SearchContinuationIdentity.UsesPreviousScanRules(old, restart.Plan) &&
                !SearchContinuationIdentity.UsesPreviousScanRules(restart.InitialContinuation, restart.Plan),
                "The new rules preserve the global entrance and install a revised identity");
            var restartedRun = store.PrepareSearchStart(draft, atCursor, null);
            store.BindPreparedResultWorkspace(restartedRun);
            store.FlushAll();
            store = new(folder.FullName, false);
            var durable = store.ResolveSearchStart(draft, atCursor);
            Check(durable.Continuation is null && durable.Plan.CanonicalStartSeed == atCursor.CanonicalStartSeed &&
                store.RecentQueries.Single().RetainedContinuations.Any(receipt =>
                    receipt.NextOrdinal == next && receipt.PendingCandidates.Single().ExceptionText == pending.ExceptionText),
                "Reopening keeps the revised frontier and the original pending evidence");
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine($"CAPSULE_OPENING_RESUME_PASS next={next};replayed=false;modernParty=true;modEligibility=true;duplicates=true;witness={witness}");
    }

}
