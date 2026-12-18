using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.World.Beta109;

public static class Beta109WorldPredictionProvider
{
    // A copied Act owns the source-order pools. Each seeded queue still
    // creates a fresh GrabBag and applies its own encounter retry history.
    private sealed record EncounterPools(IReadOnlyList<Beta109EncounterEntrySnapshot> Weak,
        IReadOnlyList<Beta109EncounterEntrySnapshot> Regular, IReadOnlyList<Beta109EncounterEntrySnapshot> Elite,
        IReadOnlyList<ModelKey> Bosses);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Beta109ActGenerationSnapshot, EncounterPools> PoolsByAct = new();

    public static WorldPredictionResult Predict(
        string canonicalSeed,
        int ascension,
        int playerSlotIndex,
        ModelKey characterKey,
        WorldAuthoritySnapshot world,
        AncientOptionConditionProfile ancientOptionConditions)
    {
        Beta109WorldGenerationSnapshot? source = world.Beta109Generation;
        if (source is null)
        {
            return WorldPredictionResult.Unknown("ModernWorldGenerationSnapshotMissing");
        }

        Beta109WorldGenerationSnapshot snapshot = Beta109WorldSnapshotProjector.ProjectForSeed(
            source,
            canonicalSeed);
        return PredictProjected(
            snapshot,
            ascension,
            playerSlotIndex,
            characterKey,
            world,
            ancientOptionConditions);
    }

    internal static WorldPredictionResult PredictFromRootHash(
        ulong rootHash,
        string seedIdentity,
        int ascension,
        int playerSlotIndex,
        ModelKey characterKey,
        WorldAuthoritySnapshot world,
        AncientOptionConditionProfile ancientOptionConditions)
    {
        Beta109WorldGenerationSnapshot? source = world.Beta109Generation;
        if (source is null)
        {
            return WorldPredictionResult.Unknown("ModernWorldGenerationSnapshotMissing");
        }

        Beta109WorldGenerationSnapshot snapshot = Beta109WorldSnapshotProjector.ProjectForRootHash(
            source,
            rootHash,
            seedIdentity);
        return PredictProjected(
            snapshot,
            ascension,
            playerSlotIndex,
            characterKey,
            world,
            ancientOptionConditions);
    }

    private static WorldPredictionResult PredictProjected(
        Beta109WorldGenerationSnapshot snapshot,
        int ascension,
        int playerSlotIndex,
        ModelKey characterKey,
        WorldAuthoritySnapshot world,
        AncientOptionConditionProfile ancientOptionConditions)
    {
        if (!RuntimeProfilePolicies.IsModernCore(snapshot.Profile) ||
            snapshot.Ascension != ascension ||
            snapshot.CharacterKey != characterKey ||
            playerSlotIndex < 0 ||
            playerSlotIndex >= snapshot.PlayerCount)
        {
            return new WorldPredictionResult(
                SeedDomainEvaluationStatus.Unknown,
                SeedDomainEvaluationStatus.Unknown,
                Array.Empty<BossPredictionResult>(),
                Array.Empty<AncientPredictionResult>(),
                Diagnostics(snapshot, "ModernWorldRequestSnapshotMismatch"),
                "WorldRequestSnapshotMismatch",
                "WorldRequestSnapshotMismatch") { RoomGenerationIssueCode = "WorldRequestSnapshotMismatch" };
        }

        bool runtimeAuthorityExact =
            SourceAuthorityRules.SupportsExactIdentity(world.SourceAuthority) &&
            world.Completeness == SnapshotCompleteness.Complete;
        bool bossSearchReplayable =
            runtimeAuthorityExact &&
            snapshot.CanReplayBossIdentityForSearch;
        bool bossExact = runtimeAuthorityExact && snapshot.AllowsBossProductionExact;
        bool ancientIdentityExact = runtimeAuthorityExact && snapshot.AllowsAncientIdentityProductionExact;
        bool ExactBoss(Beta109ActGenerationSnapshot act) => bossExact ||
            bossSearchReplayable && snapshot.HasVerifiedBossVersionFixture &&
            (snapshot.SkipsDiscovery() || act.BossDiscovery?.Order is not null);

        if ((snapshot.ModeFactsExact && snapshot.GameMode is not (WorldGameMode.Singleplayer or WorldGameMode.Multiplayer)) ||
            !snapshot.IsVanilla ||
            snapshot.OldSeedBranchStatus == Beta109OldSeedBranchStatus.UnsupportedOldSeed)
        {
            string unsupported = !snapshot.IsVanilla
                ? "UnsupportedModdedWorldGeneration"
                : snapshot.OldSeedBranchStatus == Beta109OldSeedBranchStatus.UnsupportedOldSeed
                    ? "UnsupportedOldSeed"
                    : "UnsupportedMode";
            return new WorldPredictionResult(
                SeedDomainEvaluationStatus.Unsupported,
                SeedDomainEvaluationStatus.Unsupported,
                Array.Empty<BossPredictionResult>(),
                Array.Empty<AncientPredictionResult>(),
                Diagnostics(snapshot, unsupported),
                unsupported,
                unsupported) { RoomGenerationIssueCode = unsupported };
        }

        if (snapshot.SelectedActs.Count == 0)
        {
            string issue = DetermineSelectedActsIssue(snapshot);
            return new WorldPredictionResult(
                SeedDomainEvaluationStatus.Unknown,
                SeedDomainEvaluationStatus.Unknown,
                Array.Empty<BossPredictionResult>(),
                Array.Empty<AncientPredictionResult>(),
                Diagnostics(snapshot, issue),
                issue,
                issue) { RoomGenerationIssueCode = issue };
        }
        var selectedActs = snapshot.SelectedActsExact || snapshot.HasSelectedPrefix ? snapshot.SelectedActs : Array.Empty<ModelKey>();
        if (!snapshot.HasRoomReplayInputs)
        {
            string issue = DeterminePrecisionIssue(snapshot, snapshot.UpFrontPrefix.PriorInputsExact);
            return new WorldPredictionResult(
                SeedDomainEvaluationStatus.Unknown,
                SeedDomainEvaluationStatus.Unknown,
                Array.Empty<BossPredictionResult>(),
                Array.Empty<AncientPredictionResult>(),
                Diagnostics(snapshot, issue),
                issue,
                issue) { SelectedActs = selectedActs, TrainSeed = snapshot.RunSeedRootExact ? snapshot.RunSeedRoot : null, RoomGenerationIssueCode = issue };
        }

        Beta109WorldRng upFront = CreateUpFront(snapshot);
        bool prefixExact = snapshot.UpFrontPrefix.PriorInputsExact &&
                           snapshot.UpFrontPrefix.Kind != Beta109UpFrontPrefixAuthorityKind.Missing;
        Dictionary<int, List<ModelKey>> sharedByAct = AssignSharedAncients(
            snapshot.SelectedActs,
            snapshot.OrderedActCatalog,
            snapshot.SharedAncients,
            upFront, snapshot.SharedAncientReferenceIds, snapshot.HasSelectedPrefix ? snapshot.KnownActCount : null);
        var bosses = new List<BossPredictionResult>();
        void AddBoss(Beta109ActGenerationSnapshot act, int ordinal, ModelKey key, bool replayable, string evidence)
        {
            bool exact = replayable && ExactBoss(act);
            bosses.Add(new BossPredictionResult(act.Act, ordinal, key,
                exact ? PredictionPrecision.Exact : PredictionPrecision.Partial,
                exact ? SourceAuthority.OfficialRuntimeExact : SourceAuthority.Incomplete,
                exact ? SnapshotCompleteness.Complete : SnapshotCompleteness.Partial,
                "up_front", upFront.CallCount, Evidence(snapshot, evidence))
            {
                RngTrace = upFront.Trace.ToArray(),
                AuthorityFingerprint = snapshot.SnapshotFingerprint,
                GenerationRuleFingerprint = snapshot.GenerationRuleFingerprint,
                SearchIdentityReplayable = replayable,
                SearchCompatibilityIssueCode = BossSearchCompatibilityIssue(snapshot, exact, replayable)
            });
        }
        var ancients = new List<AncientPredictionResult>();
        var eventSequences = new List<EventPoolActSequenceResult>();
        Dictionary<int, string>? eventIssues = null;
        var encounterSequences = new List<ActEncounterSequenceResult>();
        string eventSequenceIssue = runtimeAuthorityExact
            ? string.Empty
            : "MissingModernEventSourceAuthority";

        string? interrupted = null;
        string? missingDiscovery = null;
        for (int index = 0; index < snapshot.SelectedActs.Count; index++)
        {
            ModelKey selectedActKey = snapshot.SelectedActs[index];
            Beta109ActGenerationSnapshot? act = snapshot.OrderedActCatalog
                .FirstOrDefault(candidate => candidate.ActKey == selectedActKey);
            if (act is null)
            {
                interrupted = "MissingRuntimeCatalog:" + selectedActKey.Serialized;
                break;
            }

            var ancientPool = act.OrderedAncients.ToList();
            if (sharedByAct.TryGetValue(act.Act, out List<ModelKey>? assignedSharedAncients))
            {
                ancientPool.AddRange(assignedSharedAncients);
            }
            bool ancientOrderExact = act.UnlockedAncientOrderExact ?? act.UnlockFilteringExact;
            bool monster = snapshot.StartsAtMonster(act.Act);
            bool openingAncientCursorAuthorityExact = monster || ancientOrderExact && ancientPool.Count > 0;
            int eventCallsBefore = upFront.CallCount;
            if (EventPoolSequenceProjector.TryPrepare(act.Act, act.ActKey, act.EventRngConsumptionExact,
                    act.OrderedRawEvents, snapshot.EventAuthority.OrderedSharedEventsRaw, snapshot.EventAuthority,
                    act.OrderedEligibleEvents, out var preparedEvents, out string eventIssue) && preparedEvents is not null)
            {
                upFront.UnstableShuffle(preparedEvents.Candidates, $"act{act.Act}:event-shuffle");
                var context = new EventEffectiveCandidateContext(monster ? 0 : 1, openingAncientCursorAuthorityExact,
                    monster ? "StartingMonster" : "NormalNeowStandardOpeningAncient", EventImmutableEligibilityContext.From(snapshot));
                var queue = snapshot.UsesFirstRunQueue(act, world.EncounterNumberOfRuns)
                    ? EventPoolSequenceProjector.FirstRunQueue(preparedEvents, act) : null;
                if (snapshot.EventOrderUnknown(act, world.EncounterNumberOfRuns) || queue is { Count: < 2 })
                    eventIssue = "EventDiscoveryContextMissing";
                else eventSequences.Add(EventPoolSequenceProjector.Complete(
                    snapshot.Profile, preparedEvents, context, world.SourceAuthority, SnapshotCompleteness.Complete,
                    eventCallsBefore, upFront.CallCount, Evidence(snapshot, queue is null
                        ? "event-pool.direct-source-shuffle" : "event-pool.first-run-discovery"), snapshot.EventAuthority, queue));
                if (!openingAncientCursorAuthorityExact) eventIssue = "MissingOpeningAncientCursorAuthority";
            }
            else if (snapshot.RngSemantics == RngSemanticProfileId.Modern113)
            {
                // The native shuffle always draws one child seed, even for an empty or singleton list.
                upFront.UnstableShuffle(Array.Empty<ModelKey>(), $"act{act.Act}:event-shuffle");
            }
            else if (eventIssue == "UnknownGeneratedRoomEventFilter" && snapshot.CanAdvanceEventShuffle(act))
            {
                // The filter runs after the legacy shuffle. Advance using the
                // pre-filter queue while leaving this act's event result unknown.
                upFront.UnstableShuffle(act.OrderedEligibleEvents.ToList(), $"act{act.Act}:event-shuffle");
            }
            else
            {
                interrupted = snapshot.CanAdvanceEventShuffle(act) ? eventIssue : DeterminePrecisionIssue(snapshot, prefixExact);
                eventSequenceIssue = eventIssue;
                break;
            }
            if (string.IsNullOrEmpty(eventSequenceIssue)) eventSequenceIssue = eventIssue;
            if (!string.IsNullOrEmpty(eventIssue)) (eventIssues ??= [])[act.Act] = eventIssue;

            if (!act.HasExactEncounterInputs)
            {
                interrupted = DeterminePrecisionIssue(snapshot, prefixExact);
                break;
            }

            var pools = PoolsByAct.GetValue(act, static a => new(a.WeakEncounters, a.RegularEncounters, a.EliteEncounters, a.Bosses));
            int regularSlots = Math.Max(0, act.TotalNormalRooms - act.WeakEncounterSlots);
            var normalHistory = new List<Beta109EncounterEntrySnapshot>();
            ConsumeEncounterQueue(
                pools.Weak,
                act.WeakEncounterSlots,
                upFront,
                normalHistory,
                $"act{act.Act}:weak");
            ConsumeEncounterQueue(
                pools.Regular,
                regularSlots,
                upFront,
                normalHistory,
                $"act{act.Act}:regular");
            var eliteHistory = new List<Beta109EncounterEntrySnapshot>();
            ConsumeEncounterQueue(
                pools.Elite,
                act.EliteEncounterSlots,
                upFront,
                eliteHistory,
                $"act{act.Act}:elite");

            encounterSequences.Add(Beta109EncounterSequenceProjection.Build(act, normalHistory, eliteHistory, snapshot, world));

            if (pools.Bosses.Count == 0)
            {
                interrupted = "EmptyBossPool:" + act.ActKey.Serialized;
                break;
            }
            ModelKey boss = upFront.NextModelKey(pools.Bosses, $"act{act.Act}:boss:first");
            // Discovery changes the result, never the draw. A missing rule
            // affects this boss and its A10 exclusion, not the next room rolls.
            boss = snapshot.ReplacementBoss(act) ?? boss;
            if (act.JourneyPair) boss = act.Bosses[0];
            if (!snapshot.CanResolveBoss(act))
                missingDiscovery ??= "MissingBossDiscovery:" + act.ActKey.Serialized;
            else
                AddBoss(act, 1, boss, bossSearchReplayable && prefixExact, "direct-source.boss.up-front");

            if (!ancientOrderExact)
            {
                interrupted = "MissingUnlockedAncientPool:" + act.ActKey.Serialized;
                break;
            }
            if (ancientPool.Count == 0)
            {
                ancients.Add(new AncientPredictionResult(
                    act.Act,
                    default,
                    PredictionPrecision.Unknown,
                    PredictionPrecision.Unknown,
                    SourceAuthority.Incomplete,
                    SnapshotCompleteness.Partial,
                    "up_front",
                    upFront.CallCount,
                    "event-local",
                    0,
                    Array.Empty<AncientOptionPredictionResult>(),
                    Evidence(snapshot, "ancient.identity-pool-empty"),
                    Evidence(snapshot, "ancient.options-not-generated"))
                {
                    IdentityRngTrace = upFront.Trace.ToArray(),
                    AuthorityFingerprint = snapshot.SnapshotFingerprint,
                    GenerationRuleFingerprint = snapshot.GenerationRuleFingerprint,
                    OptionsEvaluationStatus = AncientOptionsEvaluationStatus.UnknownMissingAuthority,
                    OptionIssueCode = "AncientIdentityPoolEmpty"
                });
                continue;
            }

            ModelKey ancient = upFront.NextModelKey(ancientPool, $"act{act.Act}:ancient:identity");
            PredictionPrecision ancientIdentityPrecision = ancientIdentityExact && prefixExact && act.HasExactGenerationInputs
                ? PredictionPrecision.Exact
                : PredictionPrecision.Partial;
            ancients.Add(PredictAncientMenu(snapshot, act.Act, ancient, playerSlotIndex, characterKey,
                ancientIdentityExact, ancientIdentityPrecision, upFront.CallCount, upFront.Trace.ToArray(), ancientOptionConditions));
        }

        if (snapshot.HasSelectedPrefix) interrupted ??= "ActSelectionGroupIncomplete:Act" + (snapshot.SelectedActs.Count + 1);
        if (interrupted is null && snapshot.SelectedActs.Count > 0 && ascension >= 10)
        {
            ModelKey finalActKey = snapshot.SelectedActs[^1];
            Beta109ActGenerationSnapshot? finalAct = snapshot.OrderedActCatalog
                .FirstOrDefault(candidate => candidate.ActKey == finalActKey);
            BossPredictionResult? first = bosses.LastOrDefault(candidate => candidate.Act == finalAct?.Act && candidate.Ordinal == 1);
            if (finalAct is not null && first is not null)
            {
                ModelKey[] secondPool = finalAct.Bosses.Where(candidate => candidate != first.BossKey).ToArray();
                if (secondPool.Length > 0)
                {
                    ModelKey second = upFront.NextModelKey(secondPool, $"act{finalAct.Act}:boss:second-a10");
                    bool secondBossIdentityReplayable =
                        bossSearchReplayable &&
                        prefixExact &&
                        finalAct.HasExactGenerationInputs;
                    AddBoss(finalAct, 2, second, secondBossIdentityReplayable, "direct-source.boss.a10-second-excludes-first");
                }
            }
        }

        // JourneyGenerateRoomsPatch reassigns corridor then rail after the
        // normal generation (including A10). Both default pools are singletons.
        if (interrupted is null && snapshot.SelectedActs.Count == 3 &&
            snapshot.OrderedActCatalog.FirstOrDefault(a => a.ActKey == snapshot.SelectedActs[2]) is { JourneyPair: true } journey)
        {
            upFront.NextInt(1, "journey:corridor-boss");
            upFront.NextInt(1, "journey:rail-boss");
            if (ascension < 10)
                AddBoss(journey, 2, journey.Bosses[1], bossSearchReplayable && prefixExact, "things.journey.rail");
        }

        string commonIssue = DeterminePrecisionIssue(snapshot, prefixExact);
        string bossIssue = interrupted ?? missingDiscovery ?? (bossExact ? string.Empty :
            bossSearchReplayable
                ? BossSearchCompatibilityIssue(snapshot, bossExact: false, replayable: true)
                : snapshot.HasExactReplayInputs && snapshot.TutorialBossOverrideWillApply
                    ? "UnsupportedTutorialBossOverride"
                    : commonIssue);
        string ancientIssue = interrupted ?? (ancientIdentityExact ? string.Empty :
            snapshot.HasExactReplayInputs && !snapshot.AllowsAncientIdentityProductionExact
                ? "PendingRealGameAncientIdentityFixture"
                : commonIssue);
        EventPoolSequencePredictionResult eventPrediction = runtimeAuthorityExact &&
            eventSequences.Count > 0
            ? EventPoolSequenceProjector.Build(
                snapshot.Profile,
                eventSequences,
                world.SourceAuthority,
                SnapshotCompleteness.Complete,
                snapshot.SnapshotFingerprint,
                Evidence(snapshot, "event-pool.raw-order.static-candidate-ordinal-exact"))
            : EventPoolSequencePredictionResult.Unknown(
                snapshot.Profile,
                string.IsNullOrWhiteSpace(eventSequenceIssue) ? "ModernEventPoolSequenceIncomplete" : eventSequenceIssue,
                snapshot.SnapshotFingerprint,
                snapshot.CatalogFingerprint);

        return new WorldPredictionResult(
            bosses.Count > 0 ? SeedDomainEvaluationStatus.Evaluated : SeedDomainEvaluationStatus.Unknown,
            ancients.Count > 0 ? SeedDomainEvaluationStatus.Evaluated : SeedDomainEvaluationStatus.Unknown,
            bosses,
            ancients,
            Diagnostics(snapshot, string.Join("|", new[] { bossIssue, ancientIssue }
                .Where(issue => !string.IsNullOrWhiteSpace(issue))
                .Distinct(StringComparer.Ordinal))),
            bossIssue,
            ancientIssue)
        {
            SelectedActs = selectedActs, TrainSeed = snapshot.RunSeedRootExact ? snapshot.RunSeedRoot : null,
            RoomGenerationIssueCode = interrupted ?? string.Empty,
            EventSequenceReplayAssumption = snapshot.EventSequenceReplayAssumption,
            EventSequenceIssues = eventIssues is null
                ? System.Collections.Immutable.ImmutableDictionary<int, string>.Empty : eventIssues,
            EventPoolSequencePrediction = eventPrediction,
            EncounterSequences = encounterSequences
        };
    }

    private static string BossSearchCompatibilityIssue(
        Beta109WorldGenerationSnapshot snapshot,
        bool bossExact,
        bool replayable)
    {
        if (bossExact || !replayable)
        {
            return string.Empty;
        }

        var assumptions = new List<string>();
        if (!snapshot.TutorialBossOverrideAuthorityExact)
        {
            assumptions.Add("AssumedNormalFlowNoTutorialBossOverride");
        }
        if (!snapshot.HasVerifiedBossVersionFixture)
        {
            assumptions.Add("BossVersionFixtureUnverified");
        }
        if (snapshot.FixtureValidationStatus == Beta109FixtureValidationStatus.AssumedCompatibleLatestKnown)
        {
            assumptions.Add("AcceptedCompatibleLatestKnown");
        }
        return assumptions.Count == 0
            ? "BossSearchCompatibilityProjection"
            : string.Join("+", assumptions);
    }

    internal static Beta109WorldRng CreateUpFront(Beta109WorldGenerationSnapshot snapshot)
    {
        if (snapshot.UpFrontPrefix.Kind == Beta109UpFrontPrefixAuthorityKind.ExactCheckpoint &&
            snapshot.UpFrontPrefix.Checkpoint is not null)
        {
            return Beta109WorldRng.FromCheckpoint(snapshot.UpFrontPrefix.Checkpoint, semantics: snapshot.RngSemantics);
        }

        Beta109WorldRng rng = Beta109WorldRng.CreateNamed(snapshot.RunSeedRoot, "up_front", snapshot.RngSemantics);
        if (snapshot.HasCountedChildRelicShuffles)
        {
            for (int i = 0; i < snapshot.InitialRelicShuffleCount; i++)
                rng.UnstableShuffle(Array.Empty<ModelKey>(), "initialize:relic-bag-shuffle:" + i);
            return rng;
        }
        foreach (Beta109RelicBucketSnapshot bucket in snapshot.SharedRelicBuckets)
        {
            List<ModelKey> items = bucket.OrderedRelics.ToList();
            rng.UnstableShuffle(items, "initialize:shared-relic-bag:" + bucket.BucketId);
        }
        foreach (Beta109RelicBucketSnapshot bucket in snapshot.IsMultiplayer
            ? snapshot.PartyRelicBuckets.SelectMany(buckets => buckets)
            : snapshot.PlayerRelicBuckets)
        {
            List<ModelKey> items = bucket.OrderedRelics.ToList();
            rng.UnstableShuffle(items, "initialize:player-relic-bag:" + bucket.BucketId);
        }
        return rng;
    }

    internal static AncientPredictionResult PredictAncientMenu(Beta109WorldGenerationSnapshot snapshot,
        int act, ModelKey ancient, int playerSlotIndex, ModelKey characterKey, bool ancientIdentityExact,
        PredictionPrecision ancientIdentityPrecision, int identityRngCalls, IReadOnlyList<WorldRngTraceEntry> identityTrace,
        AncientOptionConditionProfile ancientOptionConditions)
    {
        Beta109AncientOptionPrediction optionPrediction = Beta109AncientOptionProvider.Predict(
            snapshot,
            act,
            ancient,
            playerSlotIndex,
            characterKey,
            runtimeAuthorityExact: ancientIdentityExact,
            conditions: ancientOptionConditions);
        return new AncientPredictionResult(
            act,
            ancient,
            ancientIdentityPrecision,
            optionPrediction.Precision,
            ancientIdentityExact ? SourceAuthority.OfficialRuntimeExact : SourceAuthority.Incomplete,
            ancientIdentityExact ? SnapshotCompleteness.Complete : SnapshotCompleteness.Partial,
            "up_front",
            identityRngCalls,
            "event-local",
            optionPrediction.RngCallCount,
            optionPrediction.Options,
            Evidence(snapshot, "direct-source.ancient.identity.up-front"),
            optionPrediction.EvidenceCode)
        {
            IdentityRngTrace = identityTrace,
            OptionRngTrace = optionPrediction.Trace,
            AuthorityFingerprint = snapshot.SnapshotFingerprint,
            GenerationRuleFingerprint = snapshot.GenerationRuleFingerprint,
            OptionsEvaluationStatus = optionPrediction.EvaluationStatus,
            OptionReplayAssumption = optionPrediction.OptionReplayAssumption,
            OptionIssueCode = optionPrediction.IssueCode
        };
    }

    internal static Dictionary<int, List<ModelKey>> AssignSharedAncients(
        IReadOnlyList<ModelKey> selectedActKeys,
        IReadOnlyList<Beta109ActGenerationSnapshot> catalog,
        IReadOnlyList<ModelKey> source,
        Beta109WorldRng rng,
        IReadOnlyList<int>? referenceIds = null, int? knownActCount = null)
    {
        var output = new Dictionary<int, List<ModelKey>>();
        var remaining = source.Select((key, i) => (Key: key, Reference: referenceIds?[i] ?? i)).ToList();
        rng.UnstableShuffle(remaining, "shared-ancient:shuffle");
        for (int index = 1; index < (knownActCount ?? selectedActKeys.Count); index++)
        {
            int actNumber = index < selectedActKeys.Count
                ? catalog.FirstOrDefault(item => item.ActKey == selectedActKeys[index])?.Act ?? index + 1 : index + 1;
            int count = rng.NextInt(remaining.Count + 1, $"shared-ancient:act{actNumber}:prefix-count");
            var selected = remaining.Take(count).ToList();
            output[actNumber] = selected.Select(item => item.Key).ToList();
            // RunManager uses Except, so repeated references also collapse when the selected prefix is empty.
            remaining = remaining.ExceptBy(selected.Select(item => item.Reference), item => item.Reference).ToList();
        }
        return output;
    }

    internal static void ConsumeEncounterQueue(
        IReadOnlyList<Beta109EncounterEntrySnapshot> source,
        int slots,
        Beta109WorldRng rng,
        List<Beta109EncounterEntrySnapshot>? history,
        string stage)
    {
        if (slots <= 0) return;
        history ??= new List<Beta109EncounterEntrySnapshot>();
        var bag = new Beta109EncounterGrabBag(source);
        for (int slot = 0; slot < slots; slot++)
        {
            if (bag.Count == 0 && source.Count > 0)
            {
                bag = new Beta109EncounterGrabBag(source);
            }

            Beta109EncounterEntrySnapshot? previous = history.Count == 0 ? null : history[^1];
            Beta109EncounterGrabResult predicateResult = bag.GrabAndRemove(
                rng,
                candidate => Beta109EncounterReplayRules.DoesNotRepeat(candidate, previous),
                $"{stage}:slot{slot}:predicate",
                WorldRngConsumptionShape.PredicateAttempt);

            Beta109EncounterEntrySnapshot? selected = predicateResult.Item;
            if (selected is null)
            {
                Beta109EncounterGrabResult fallbackResult = bag.GrabAndRemove(
                    rng,
                    predicate: null,
                    $"{stage}:slot{slot}:fallback",
                    WorldRngConsumptionShape.Fallback);
                selected = fallbackResult.Item;
            }

            // ActModel keeps executing the fixed slot loop even when an empty
            // source bag produces no encounter. The no-predicate fallback has
            // already consumed the source-equivalent NextDouble call, so moving
            // to the next slot preserves the real cursor shape.
            if (selected is null) continue;
            history.Add(selected);
        }
    }

    private static IReadOnlyList<PredictionDiagnostic> Diagnostics(
        Beta109WorldGenerationSnapshot snapshot,
        string issue)
    {
        string prefix = snapshot.Profile switch
        {
            RuntimeProfileId.Beta111 => "world-beta111-",
            RuntimeProfileId.Beta110 => "world-beta110-",
            _ => "world-beta109-historical-donor-"
        };
        return new[]
        {
            new PredictionDiagnostic(prefix + "source-audit", snapshot.RngSemantics == RngSemanticProfileId.Modern113
                ? Beta109AcceptedRuntimeValidationAuthority.Beta113WorldFixture : RuntimeProfilePolicies.AuditFingerprint(snapshot.Profile)),
            new PredictionDiagnostic(prefix + "snapshot", snapshot.SnapshotFingerprint),
            new PredictionDiagnostic(prefix + "catalog", snapshot.CatalogFingerprint),
            new PredictionDiagnostic(prefix + "unlock", snapshot.UnlockFingerprint),
            new PredictionDiagnostic(prefix + "generation-rules", snapshot.GenerationRuleFingerprint),
            new PredictionDiagnostic(prefix + "capture", snapshot.CaptureDiagnosticCode),
            new PredictionDiagnostic(prefix + "selected-acts", string.Join(",", snapshot.SelectedActs.Select(key => key.Serialized))),
            new PredictionDiagnostic(prefix + "act-selection-root", snapshot.ActSelectionRootExact ? snapshot.ActSelectionRoot.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing"),
            new PredictionDiagnostic(prefix + "run-root", snapshot.RunSeedRootExact ? snapshot.RunSeedRoot.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing"),
            new PredictionDiagnostic(prefix + "fixture-status", snapshot.FixtureValidationStatus.ToString()),
            new PredictionDiagnostic(prefix + "fixture-ids", string.Join(",", snapshot.VerifiedRealGameFixtureIds)),
            new PredictionDiagnostic(prefix + "precision-issue", issue)
        };
    }

    private static string Evidence(Beta109WorldGenerationSnapshot snapshot, string suffix) => snapshot.Profile switch
    {
        RuntimeProfileId.Beta111 => (snapshot.RngSemantics == RngSemanticProfileId.Modern113 ? "beta113." : "beta111.") + suffix,
        RuntimeProfileId.Beta110 => "beta110." + suffix,
        _ => "beta109-historical-donor." + suffix
    };

    private static string ProfileIssue(Beta109WorldGenerationSnapshot snapshot, string suffix) => snapshot.Profile switch
    {
        RuntimeProfileId.Beta111 => "Beta111" + suffix,
        RuntimeProfileId.Beta110 => "Beta110" + suffix,
        _ => "Beta109HistoricalDonor" + suffix
    };

    private static string DetermineSelectedActsIssue(Beta109WorldGenerationSnapshot snapshot)
    {
        if (!snapshot.ActSelectionRootExact) return "MissingActSelectionRoot";
        if (!snapshot.ActSelectionAuthorityExact)
        {
            string[] priority =
            {
                "MissingActCatalog",
                "MissingActsByIndexOrder",
                "MissingUnlockState",
                "MissingDiscoveredActs",
                "MissingMultiplayerMode",
                "MissingTestMode",
                "MissingAct1Override",
                "MissingLobbyPlayerAuthority"
            };
            foreach (string code in priority)
            {
                if (snapshot.CaptureDiagnosticCode.Contains(code, StringComparison.Ordinal)) return code;
            }
            if (snapshot.CaptureDiagnosticCode.Contains("ActSelectionGroupIncomplete", StringComparison.Ordinal))
                return "ActSelectionGroupIncomplete";
            return "MissingActSelectionAuthority";
        }
        if (!snapshot.CanReconstructSelectedActs) return "MissingActSelectionReplayInputs";
        return "MissingSelectedActs";
    }

    private static string DeterminePrecisionIssue(
        Beta109WorldGenerationSnapshot snapshot,
        bool prefixExact)
    {
        if (!RuntimeProfilePolicies.IsModernCore(snapshot.Profile)) return "WorldProfileMismatch";
        if (!snapshot.DirectSourceAudited) return "DirectSourceAuditMissing";
        if (!snapshot.ActSelectionRootExact) return "MissingActSelectionRoot";
        if (!snapshot.RunSeedRootExact ||
            snapshot.RunSeedHashKind != Beta109RunSeedHashKind.ModernXxHash64 ||
            snapshot.OldSeedBranchStatus != Beta109OldSeedBranchStatus.NewSeedHashed)
            return snapshot.OldSeedBranchStatus == Beta109OldSeedBranchStatus.UnsupportedOldSeed
                ? "UnsupportedOldSeedRunRoot"
                : "MissingRunSeedRoot";
        if (!snapshot.ActSelectionAuthorityExact) return "MissingActSelectionAuthority";
        if (!snapshot.SelectedActsExact || snapshot.SelectedActs.Count == 0) return "MissingSelectedActs";
        if (!snapshot.IsMultiplayerExact) return "MissingMultiplayerMode";
        if (!snapshot.TestModeFactExact) return "MissingTestMode";
        if (!snapshot.Act1OverrideExact) return "MissingAct1Override";
        if (!snapshot.ModeFactsExact) return "MissingModeFacts";
        if (!(snapshot.GameMode == WorldGameMode.Singleplayer && !snapshot.IsMultiplayer && snapshot.PlayerCount == 1) &&
            !snapshot.HasExactPartyRelicBags) return "MissingOrderedPartyWorldAuthority";
        if (snapshot.LobbyPlayers.Count != snapshot.PlayerCount || snapshot.LobbyPlayers.Any(player => !player.Exact))
            return "MissingLobbyPlayerAuthority";
        if (snapshot.LobbyPlayers.Any(player => player.IsRandomCharacter))
            return "UnsupportedRandomCharacterWorldReplay";
        if (!snapshot.WorldGenerationHooksExact) return "UnknownWorldGenerationHookOrModifier";
        if (!snapshot.SharedAncientCatalogExact) return "MissingUnlockedSharedAncientCatalog";
        if (!snapshot.HasUnambiguousSharedAncientAllocation) return "MissingSharedAncientReferenceIdentity";
        if (snapshot.OrderedActCatalog.Count == 0) return "MissingActCatalog";
        foreach (ModelKey selectedAct in snapshot.SelectedActs)
        {
            Beta109ActGenerationSnapshot? act = snapshot.OrderedActCatalog
                .FirstOrDefault(candidate => candidate.ActKey == selectedAct);
            if (act is null) return "MissingActCatalog";
            if (!snapshot.CanAdvanceEventShuffle(act))
            {
                if (!snapshot.EventAuthority.SharedRawOrderExact) return "MissingSharedEventCatalog";
                if (!act.RawEventCatalogOrderExact) return "MissingActEventCatalogOrder";
                if (!snapshot.EventAuthority.RequiredEpochMembershipExact || !act.EventEpochMembershipExact) return "MissingEventEpochMembership";
                if (!snapshot.EventAuthority.EpochRevealFactsExact || !act.EventEpochRevealFactsExact) return "MissingEventEpochAuthority";
                return "MissingEventEligibleOrder";
            }
            if (act.OrderedGenerateAllEncounters is null) return "MissingEncounterCatalog";
            if (string.Equals(
                    act.EncounterAuthorityEvidenceCode,
                    "VanillaEncounterSourceShapeMismatch",
                    StringComparison.Ordinal))
                return "EncounterCatalogShapeMismatch";
            if (!act.GenerateAllEncountersOrderExact) return "MissingGenerateAllEncountersOrder";
            if (!act.EncounterClassificationExact) return "MissingEncounterClassificationAuthority";
            if (!act.EncounterTagIdentityExact) return "MissingEncounterTagAuthority";
            if (!act.EncounterTagComparerExact) return "MissingEncounterTagComparer";
            if (!act.EncounterReferenceIdentityExact) return "MissingEncounterReferenceIdentity";
            if (!act.EncounterWeightModelExact) return "MissingEncounterWeightAuthority";
            if (!act.EncounterRetryShapeExact) return "MissingEncounterRetryCallShape";
            if (!act.RoomShapeExact) return "MissingRoomShapeAuthority";
            if (!act.UnlockFilteringExact) return "MissingEventOrAncientUnlockFacts";
            if (!act.CatalogOrderExact) return "MissingCatalog";
        }
        if (!snapshot.UnlockFactsExact) return "MissingUnlockAuthority";
        if (!snapshot.SharedRelicPoolOrderExact) return "MissingSharedRelicPoolOrder";
        if (!snapshot.CharacterRelicPoolOrderExact) return "MissingCharacterRelicPoolOrder";
        if (!snapshot.RelicRarityAuthorityExact) return "MissingRelicRarityAuthority";
        if (!snapshot.PlayerRelicPoolCompositionExact) return "MissingPlayerRelicPoolComposition";
        if (!snapshot.RelicInitializationExact) return "MissingRelicInitialization";
        if (!prefixExact || !snapshot.HasExactUpFrontPrefix)
            return snapshot.UpFrontPrefix.EvidenceCode is { Length: > 0 }
                ? snapshot.UpFrontPrefix.EvidenceCode
                : "MissingPriorUpFront";
        if (snapshot.FixtureValidationStatus is not (
                Beta109FixtureValidationStatus.VerifiedRealGame or
                Beta109FixtureValidationStatus.AssumedCompatibleLatestKnown) ||
            snapshot.VerifiedRealGameFixtureIds.Count == 0)
            return "PendingRealGameFixture";
        return ProfileIssue(snapshot, "AuthorityPartial");
    }

}
