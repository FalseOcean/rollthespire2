using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

internal static partial class CombinationRegressionChecks
{
    // Fresh native Ironclad A10 runs. Tablet generates three cards before
    // skipping. The first ordinary battle then drops nothing / Flex Potion.
    private static void CheckFixedCompanion()
    {
        const string hit = "000000001VBA", miss = "000000000236";
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        var tablet = BaseGameModelKeys.Relics.HeftyTablet;
        var hammer = new ModelKey("CARD", "BLUDGEON");
        var ordered = CombatRewardSequenceOrderMode.Ordered;
        static SearchQuery Implied(SearchQuery query) => query with { OpeningRoute = null, OpeningRouteRelicRequirement = null };
        SearchQuery Pair(ModelKey other, ModelKey card) => SearchQuery.Empty with
        {
            OpeningRoute = new(Bones), OpeningRouteRelicRequirement = new(Bones, [leafy, other]),
            TransformationAggregate = new(TransformationOpening.BonesLeafyOther, TransformationPickupOrder.Any,
                false, false, false, TransformationAggregatePredicate.ContainsMultiset, 0, [card]) { CompanionRelic = other }
        };
        var aggregate = Pair(tablet, hammer) with
        {
            CombatPotionRewards = new(1, ordered, [new(CombatPotionSlotRequirement.NoDrop, null)])
        };
        var local = aggregate with
        {
            TransformationAggregate = null,
            StructuredOpeningEffects = [new(leafy, NeowStructuredConditionKind.ExactUnorderedPair,
                NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card, [hammer], AllowDuplicateOutputs: true)]
        };
        foreach (string version in new[] { "0.114.0", "0.115.0" })
        {
            if (!OrdinarySearchData.TryGet(version, out var data)) throw new InvalidOperationException(version);
            var authority = data.Solo(BaseGameModelKeys.Characters.Ironclad, 10);
            var context = new SearchContext(authority.ProfileId, authority.Character.CharacterKey, 10, authority,
                new(version, version, "beta", "fixed-companion", true, ""), SearchEvaluationAssumptions.BroadDefault);
            foreach (var order in new[] { TransformationPickupOrder.Any, TransformationPickupOrder.LeafyThenCompanion,
                         TransformationPickupOrder.CompanionThenLeafy })
            {
                bool both = order == TransformationPickupOrder.Any;
                ModelKey[] pair = order == TransformationPickupOrder.CompanionThenLeafy ? [tablet, leafy] : [leafy, tablet];
                var route = new OpeningRouteRelicRequirement(Bones, pair, both ? BonesRouteOrderMode.AnyOrder : BonesRouteOrderMode.ExactOrder);
                var q = aggregate with { OpeningRouteRelicRequirement = route,
                    TransformationAggregate = aggregate.TransformationAggregate! with { PickupOrder = order } };
                var a = Exact(context, q, hit);
                var b = Exact(context, local with { OpeningRouteRelicRequirement = route }, hit);
                Check(a.IsMatch && b.IsMatch && a.Evaluation.Witnesses.Count == (both ? 2 : 1) &&
                    a.Evaluation.Witnesses.All(w => (both || w.AcquisitionOrder.SequenceEqual(pair)) &&
                        w.MatchedConditions.Contains("transformation-aggregate") && w.MatchedBattleOrdinal == 1 &&
                        w.MatchedConditions.Contains("combat-potion-reward-slot-1") &&
                        w.RewardContinuationFingerprint.Length > 0 && b.Evaluation.Witnesses.Any(other =>
                            other.AcquisitionOrder.SequenceEqual(w.AcquisitionOrder) && other.OpeningRouteId == w.OpeningRouteId &&
                            other.RewardContinuationFingerprint == w.RewardContinuationFingerprint) &&
                        a.Evaluation.Evidence.Any(e => e.Code == "TransformationAggregateMatched" &&
                            e.AcquisitionOrder!.SequenceEqual(w.AcquisitionOrder) && e.OutcomeId == "CARD:BULLY,CARD:BLUDGEON")),
                    $"Both forms need the same Tablet continuation {version} {order} {a.FailureCode}");
                CheckCpuFamilies(context, q, hit, ["T.TransformationAggregate", "C.CombatReward"]);
                var canonical = SearchCompiler.Compile(q, context).SemanticFingerprint;
                foreach (var reduced in new[] { Implied(q), q with { OpeningRouteRelicRequirement = null },
                             q with { OpeningRouteRelicRequirement = new(Bones, [leafy]) },
                             q with { TransformationAggregate = aggregate.TransformationAggregate },
                             q with { OpeningRouteRelicRequirement = new(Bones, [leafy, tablet]) } })
                    Check(SearchCompiler.Compile(reduced, context).SemanticFingerprint == canonical,
                        $"One declaration fixes the pair and order for every consumer {version} {order}");
                Expect(context, Implied(q), hit, true, "The transform commits to taking Tablet without a duplicate route");
                Expect(context, Implied(q), miss, false, "A missing outer declaration must not permit a different route");
                CheckCpuFamilies(context, Implied(q), hit, ["T.TransformationAggregate", "C.CombatReward"]);
                Expect(context, q, miss, false, "Tablet advances Rewards before the potion roll");
                var drop = q with { CombatPotionRewards = new(1, ordered, [new(CombatPotionSlotRequirement.DropAny, null)]) };
                Expect(context, drop, hit, false, "No potion after skipping Tablet");
                Expect(context, drop, miss, true, "Potion after skipping Tablet");
            }

            // Both offer Anger after battle. Only 2150 transforms into one.
            var anger = new ModelKey("CARD", "ANGER");
            var sameCard = Pair(tablet, anger) with { CombatCardRewards = new(1, ordered, [anger]) };
            Expect(context, sameCard, "000000000933", false, "An offered card does not count as a transformation");
            Expect(context, sameCard, "000000002150", true, "The same card may occur independently in both streams");
            CheckCpuFamilies(context, sameCard, "000000002150", ["T.TransformationAggregate", "C.CombatReward"]);
            Expect(context, sameCard with { TransformationAggregate = sameCard.TransformationAggregate! with
                { TargetMultiset = [anger, anger] } }, "000000002150", false, "Never add a battle card to a transform multiset");

            var joint = Pair(tablet, hammer) with
            {
                CombatCardRewards = new(1, ordered, [new("CARD", "BURNING_PACT")]),
                RelicShopSequenceConditions = [new(1, ordered, [new("RELIC", "DRAGON_FRUIT")])]
            };
            Expect(context, joint, miss, true, "Transform, first battle and first shop relic");
            Expect(context, Implied(joint), miss, true, "One commitment reaches both battle and shop");
            CheckCpuFamilies(context, joint, miss, ["T.TransformationAggregate", "C.CombatReward", "R.Relic"]);
            Expect(context, joint with { CombatCardExclusion = new(1, [new("CARD", "MOLTEN_FIST")]) },
                miss, false, "The same battle must also pass exclusions");

            foreach (var (seed, other, card, first, next) in new[]
            {
                ("000000000468", BaseGameModelKeys.Relics.SmallCapsule, "JUGGLING", "BAG_OF_PREPARATION", "PENDULUM"),
                ("000000000992", BaseGameModelKeys.Relics.SmallCapsule, "HEADBUTT", "LANTERN", "POTION_BELT"),
                ("000000008614", Large, "UPPERCUT", "BAG_OF_PREPARATION", "ANCHOR")
            })
            {
                RelicSequenceSearchCondition Slot(string key) => new(RelicSequenceKind.Common, SearchSequenceRangeMode.ExactSlot,
                    1, new([new("RELIC", key)], [], []));
                var fixedPair = Pair(other, new("CARD", card)) with { RelicSequenceConstraints = [Slot(first)] };
                var declared = fixedPair with { StructuredOpeningEffects = [new(other, other == Large
                    ? NeowStructuredConditionKind.ExactUnorderedPair : NeowStructuredConditionKind.ExactSingle,
                    NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [new("RELIC", first)])] };
                var any = fixedPair with { OpeningRouteRelicRequirement = new(Bones, [leafy]),
                    TransformationAggregate = fixedPair.TransformationAggregate! with
                        { Opening = TransformationOpening.BonesLeafyAnyCompanion, CompanionRelic = null } };
                Expect(context, fixedPair, seed, true, "Unfilled Capsule slots preserve the initial bag");
                Expect(context, Implied(fixedPair), seed, true, "An implied fixed pair keeps the declared Capsule policy");
                Expect(context, Implied(declared), seed, false, "The actual Capsule output remains an obligation");
                CheckCpuFamilies(context, fixedPair, seed, ["T.TransformationAggregate", "R.Relic"]);
                foreach (var reduced in new[] { declared, any })
                {
                    Expect(context, reduced, seed, false, "Declared or actual Capsule removes the first relic");
                    var shifted = reduced with { RelicSequenceConstraints = [Slot(next)] };
                    Expect(context, shifted, seed, true, "Capsule advances this lane exactly once");
                    if (reduced == declared) CheckCpuFamilies(context, shifted, seed, ["T.TransformationAggregate", "R.Relic"]);
                }
            }
            if (version == "0.115.0") CheckFixedCompanionResume(context, aggregate, local);
        }
    }

    private static void CheckFixedCompanionResume(SearchContext context, SearchQuery aggregate, SearchQuery local)
    {
        const ulong start = 73210, hit = 73212, end = 73214;
        string Format(ulong n) => Beta110SeedCodec.FormatOrdinal(n);
        static string Prior(PreparedSearch plan) => SearchContinuationIdentity.For(plan.Model.CompiledSearch);
        foreach (var unaffected in new[] { local, aggregate with { CombatPotionRewards = null } })
        {
            var plan = Compile(context, unaffected, Format(start));
            Check(Prior(plan) == SearchContinuationIdentity.For(plan), "Unrelated cursors stay valid");
        }
        var original = Compile(context, aggregate, Format(start));
        // Frozen 0.115 A10 pre-binding identity. Its pending ledger belongs
        // to a different model, even though its attempted range is relevant.
        var implicitPlan = Compile(context, aggregate with { OpeningRoute = null, OpeningRouteRelicRequirement = null }, Format(start));
        var unbound = new SearchContinuationSnapshot("", "", hit, [], [])
            { ContinuationFingerprint = "v1:B950B0CBD488D24978B071057CEFCD061E30807DD6024FAE8242E23B4D4929F5" };
        Check(SearchContinuationIdentity.UsesPreviousScanRules(unbound, implicitPlan) &&
            !SearchContinuationIdentity.MatchesBeforeFixedCompanion(unbound, implicitPlan) &&
            !SearchContinuationIdentity.Matches(unbound, implicitPlan, SearchContinuationIdentity.For(implicitPlan)) &&
            !SearchContinuationIdentity.UsesPreviousScanRules(unbound, Compile(context, local, Format(start))),
            "An older implicit commitment can supply only its attempted range to this query");
        var old = new SearchContinuationSnapshot(original.Model.CompiledSearch.SemanticFingerprint, original.SnapshotFingerprint,
            hit - 1, [], [hit, hit + 1]) { ContinuationFingerprint = Prior(original), UnreceivedOrdinals = [hit - 1] };
        Check(SearchContinuationIdentity.UsesPreviousScanRules(old, original) &&
            !SearchContinuationIdentity.Matches(old, original, SearchContinuationIdentity.For(original)),
            "The old transform cursor is evidence of an attempted range, not verified coverage");
        var folder = Directory.CreateTempSubdirectory("rt2-fixed-companion-");
        try
        {
            var store = new SearchWorkspace(folder.FullName, false);
            store.EnsureEnvironment(new SearchEnvironmentSignature { GameVersionIdentity = context.Authority.GameVersion,
                RngRuleIdentity = SearchEnvironmentIdentity.RngRuleIdentity(context.Authority.VersionResolution),
                CaptureComplete = true, Fingerprint = "fixed-companion-test" });
            var draft = new WorkbenchSearchDraft(context.CharacterKey, context.Ascension, aggregate,
                context.EvaluationAssumptions.AncientEligibilityAssumptions);
            var prior = store.PrepareSearchStart(draft, original, null);
            store.BindPreparedResultWorkspace(prior);
            // The receipt reached the old workspace before that batch's safe
            // frontier advanced. A different row was manually verified.
            prior.History!.Results.Add(new() { Seed = Format(hit), QueryFingerprint = old.SemanticFingerprint,
                ValidationDisposition = SearchDisposition.Unknown,
                ValidationIssue = "TransformationAggregate.NeowDependentCombatRewardContinuationNotSupported" });
            prior.History.Results.Add(new() { Seed = Format(start), QueryFingerprint = old.SemanticFingerprint,
                ValidationDisposition = SearchDisposition.Match });
            var progress = new SearchProgressSnapshot(SearchRunState.Completed, 4, 0, 4, 1, 0, 0, SearchDisposition.Unknown, "", false);
            store.SaveCheckpoint(progress, old, hit - 1, targetHistory: prior.History, targetBatch: prior.Batch, scannedFrontier: end);
            store.FlushAll();
            store = new(folder.FullName, false);
            var atCursor = Compile(context, aggregate, store.CurrentNextCursorSeed);
            var replay = store.PrepareSearchStart(draft, atCursor, null);
            var resolution = replay.Batch.Start!.Resolution;
            Check(resolution.Plan.CanonicalStartSeed == Format(hit - 1) && resolution.Continuation is null,
                "The old rule does not trigger a rescan or lend receipts to the revised rule");
            store.BindPreparedResultWorkspace(replay);
            store.FlushAll();
            store = new(folder.FullName, false);
            var preserved = store.RecentQueries.Single(h => h.Id == prior.History.Id);
            Check(preserved.RetainedContinuations.Any(c => c.PublishedOrdinals is [hit, hit + 1] &&
                    c.UnreceivedOrdinals is [hit - 1]) && preserved.Results.Count == 2,
                "The original receipts, outstanding delivery and both saved verdicts survive the new start");
            store.PreferredHistoryId = prior.History.Id;
            store.ObserveSafeNextCursor(end);
            Check(store.PrepareSearchStart(draft, atCursor, null).Batch.Start!.ScanStartOrdinal == end,
                "Selecting the original record cannot reset an advanced global cursor");
        }
        finally { folder.Delete(recursive: true); }
    }
}
