using System.Collections.Immutable;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Ui.InRunOperations;

internal static partial class PredictorOperationEventChecks
{
    private static void CheckEventProjection(PredictorContext context, PredictorState state, PredictorStreamState rng)
    {
        PredictorOperationSnapshot Snapshot(string entry, params PredictorEventOption[] options) =>
            new("event-projection:" + entry, context, state,
                new PredictorOperationEventScene(new("EVENT", entry), rng, options.ToImmutableArray(), new(60, 80)), 60, 80);
        static IEnumerable<OperationPreviewRow> Rows(OperationPreview preview) =>
            preview.Branches.SelectMany(b => b.Sections).SelectMany(s => s.Rows);
        static IEnumerable<OperationPreviewCardGroup> Groups(OperationPreview preview) =>
            preview.Branches.SelectMany(b => b.Sections).SelectMany(s => s.CardGroups);
        static PredictorCombatFacts NoExtraActions(PredictorState current) => new(AutomaticCardEffects: false)
        {
            CardTriggers = current.Deck.Select(current.Card).Where(PredictorCombatConsequences.IsTriggeredSource)
                .Select(c => new PredictorCardTrigger(c.Id, 0)).ToImmutableArray(),
            Potions = PredictorCombatPotionFacts.NoAdditional
        };
        static void CheckBattleRewards(OperationPreview preview, PredictorOperationResult expected)
        {
            var sections = preview.Branches.SelectMany(b => b.Sections).Where(s => s.Label == "EventCombatRewards").ToArray();
            var cards = sections.SelectMany(s => s.CardGroups).Where(g => g.Label?.StartsWith("EventHuntMinimum:", StringComparison.Ordinal) != true).SelectMany(g => g.Cards).Select(c => c with { Id = 0 });
            var wantedCards = expected.Rewards.Where(r => r.Kind == PredictorRewardKind.Card)
                .SelectMany(r => r.Cards).Select(c => c with { Id = 0 });
            var models = sections.SelectMany(s => s.Rows).SelectMany(r => r.Models).OrderBy(k => k.Serialized);
            var wantedModels = expected.Rewards.Where(r => r.Kind is PredictorRewardKind.Potion or PredictorRewardKind.Relic)
                .Select(r => r.Key).OrderBy(k => k.Serialized);
            Require(preview.Faults.IsEmpty && expected.Disposition == PredictorInputResult.Accepted &&
                cards.SequenceEqual(wantedCards) && models.SequenceEqual(wantedModels),
                "Stable-context battle forecast differs from explicit zero-action detached reward settlement");
        }
        void CheckTransformSourceRanks(PredictorOperationSnapshot snapshot, string option, bool requireCounterexample)
        {
            var root = ImmutableArray.Create<PredictorInput>(new ChooseEventOption(option));
            var picker = PredictorOperation.Preview(snapshot, root);
            var candidates = picker.State.Deck.Where(picker.Waiting.Selection.CandidateCardIds.Contains).ToImmutableArray();
            var observed = new[] { new List<(long Source, PredictorCard Card)>(), new List<(long Source, PredictorCard Card)>() };
            var exhaustive = System.Diagnostics.Stopwatch.StartNew();
            foreach (long first in candidates)
                foreach (long second in candidates.Where(id => id != first))
                {
                    var ids = ImmutableArray.Create(first, second);
                    var result = PredictorOperation.Preview(snapshot, root.Add(new SelectEventCards(ids)));
                    Require(result.Disposition == PredictorInputResult.Accepted, "source-ranked explicit event target input rejected");
                    var changes = result.Effects.Skip(picker.Effects.Length).SelectMany(effect => effect.Transformations).ToArray();
                    for (int slot = 0; slot < ids.Length; slot++)
                        observed[slot].Add((ids[slot], result.State.Card(changes.Single(change => change.OriginalId == ids[slot]).ReplacementId) with { Id = 0 }));
                }
            exhaustive.Stop();
            var wanted = observed.Select(slot => slot.OrderBy(item => picker.State.Deck.IndexOf(item.Source))
                .Select(item => item.Card).Distinct().ToArray()).ToArray();
            if (requireCounterexample) Require(!observed[1].Select(item => item.Card).Distinct().SequenceEqual(wanted[1]),
                "event source-order fixture did not expose tuple traversal's incorrect second-slot order");
            var timing = System.Diagnostics.Stopwatch.StartNew();
            var preview = EventOperationPreview.Build(snapshot, option);
            timing.Stop();
            var actual = Groups(preview).ToArray();
            int expectedChecks = 1 + 2 * candidates.Select(id => picker.State.Card(id).Key).Distinct().Count();
            Require(preview.Faults.IsEmpty && preview.PendingReasons.IsEmpty && actual.Length == 2 &&
                preview.Branches.Single().FullyEnumerated && preview.Branches.Single().PathsExamined == expectedChecks && actual.Select((group, slot) =>
                group.Cards.Select(card => card with { Id = 0 }).SequenceEqual(wanted[slot])).All(value => value),
                "event overview must project all originals by slot in deck order and agree with full settlement");
            Console.WriteLine($"EVENT_TRANSFORM_PREVIEW {option}; candidates={candidates.Length}; exhaustive={candidates.Length * (candidates.Length - 1)}; projected={expectedChecks}; exhaustiveMs={exhaustive.Elapsed.TotalMilliseconds:F2}; projectionMs={timing.Elapsed.TotalMilliseconds:F2}");
        }

        var cheese = Snapshot("ROOM_FULL_OF_CHEESE", new PredictorEventOption("GORGE"), new PredictorEventOption("SEARCH"));
        var cheeseResult = PredictorOperation.Preview(cheese, new ChooseEventOption("GORGE"));
        Require(cheeseResult.Waiting.Cards.Length == 8 && cheeseResult.Waiting.Cards.All(c => !state.Deck.Contains(c.Id)) &&
            cheeseResult.Waiting.Selection.RequiredCardCount == 2,
            "Event generated candidates were not exported separately from existing deck targets");
        var cheesePreview = EventOperationPreview.Build(cheese, "GORGE");
        Require(cheesePreview.Faults.IsEmpty && Groups(cheesePreview).Single().Cards.Length == 8 &&
            Groups(cheesePreview).Single().MinimumSelect == 2 &&
            cheesePreview.Style?.Cards == OperationCardLayout.Spread, "Cheese eight-card prototype lost selection relationship");
        var brain = EventOperationPreview.Build(Snapshot("BRAIN_LEECH", new PredictorEventOption("SHARE_KNOWLEDGE")), "SHARE_KNOWLEDGE");
        Require(Groups(brain).Single().Cards.Length == 5 && Groups(brain).Single().MaximumSelect == 1,
            "Brain Leech generated five-card selection not projected");

        var tinker = Snapshot("TINKER_TIME", new PredictorEventOption("CHOOSE_CARD_TYPE"));
        var tinkerPreview = EventOperationPreview.Build(tinker, "CHOOSE_CARD_TYPE");
        var science = Rows(tinkerPreview).Where(r => r.Action == OperationPreviewAction.AddCard)
            .SelectMany(r => r.Cards).Where(c => c.Key.Entry == "MAD_SCIENCE").ToArray();
        Require(tinkerPreview.Faults.IsEmpty && tinkerPreview.Branches.Length == 4 && science.Length == 4 &&
            science.All(c => c.TinkerTimeRider != PredictorMadScienceRider.None) &&
            science.GroupBy(c => c.TinkerTimeType).Count() == 2,
            "Tinker did not preserve two types with two rider results each");
        var catalog = context.Catalog!;
        var missingScience = tinker with { Context = context with { Catalog = catalog with {
            CardDefinitions = catalog.CardDefinitions.Where(def => def.Prototype.Key.Entry != "MAD_SCIENCE").ToImmutableArray() } } };
        var partialScience = EventOperationPreview.Build(missingScience, "CHOOSE_CARD_TYPE");
        Require(!partialScience.Faults.IsEmpty &&
            partialScience.Branches.SelectMany(branch => branch.Sections).Select(section => section.EmptyReason)
                .Order().SequenceEqual(tinkerPreview.Branches.Select(branch => branch.Label).Order()),
            "Missing final Tinker card hid the already generated types and riders");

        var pool = catalog.CharacterPools.First(p => p.PoolKey.HasValue && p.Character == context.Character);
        var commonAndUncommon = catalog.CharacterCards.Where(card => card.Rarity is
            RolltheSpire2.Core.Effects.Snapshots.EffectCardRarity.Common or
            RolltheSpire2.Core.Effects.Snapshots.EffectCardRarity.Uncommon).Select(card => card.CardKey).ToHashSet();
        var choice = new PredictorEventOption(pool.Character.Entry) { OfferedCardPool = pool.PoolKey };
        var philosophers = Snapshot("COLORFUL_PHILOSOPHERS", choice);
        var completeColors = EventOperationPreview.Build(philosophers, choice.Key);
        var shortPool = pool with { Cards = pool.Cards.Where(commonAndUncommon.Contains).ToImmutableArray() };
        var partialColors = EventOperationPreview.Build(philosophers with { Context = context with { Catalog = catalog with {
            CharacterPools = catalog.CharacterPools.Replace(pool, shortPool) } } }, choice.Key);
        Require(!partialColors.Faults.IsEmpty && Groups(completeColors).Count() == 3 && Groups(partialColors).Count() == 2 &&
            Groups(partialColors).SelectMany(group => group.Cards).Select(card => card with { Id = 0 })
                .SequenceEqual(Groups(completeColors).Take(2).SelectMany(group => group.Cards).Select(card => card with { Id = 0 })),
            $"Empty rare pool erased or changed the earlier Philosophers rewards: full={Groups(completeColors).Count()}, " +
            $"partial={Groups(partialColors).Count()}, errors={string.Join(';', partialColors.Faults.Select(f => f.Exception.Message))}");
        var tinkerTypes = PredictorOperation.Preview(tinker, new ChooseEventOption("CHOOSE_CARD_TYPE"));
        var tinkerTypeScene = (PredictorOperationEventScene)tinker.Scene;
        var typeSnapshot = tinker with { Scene = tinkerTypeScene with { Options = tinkerTypes.Waiting.EventOptions } };
        var typePreview = EventOperationPreview.Build(typeSnapshot, tinkerTypes.Waiting.EventOptions[0].Key);
        Require(typePreview.Faults.IsEmpty && typePreview.Branches.Length == 2 && Rows(typePreview)
            .Count(r => r.Action == OperationPreviewAction.AddCard) == 2,
            "Tinker type-stage two hidden rider outcomes were suppressed");
        var riderSnapshot = tinker with { Scene = tinkerTypeScene with
        { Options = [new("SAPPING"), new("VIOLENCE")], TinkerType = RolltheSpire2.Core.Effects.Snapshots.EffectCardType.Attack } };
        Require(EventOperationPreview.Build(riderSnapshot, "SAPPING").Branches.IsEmpty,
            "Tinker native final card preview was duplicated");

        var targets = state.Deck.Where(id => state.Card(id).Removable).Take(2).ToImmutableArray();
        var morphic = Snapshot("MORPHIC_GROVE") with { Scene = new PredictorOperationEventScene(
            new("EVENT", "MORPHIC_GROVE"), rng, [], new(60, 80))
            { Branch = "GROUP", AwaitingCards = true, CardCandidates = targets, CardsRequired = 2 } };
        var selector = PredictorOperation.Preview(morphic, ImmutableArray<PredictorInput>.Empty);
        Require(selector.Waiting.Cards.IsEmpty && selector.Waiting.Selection.CandidateCardIds.SequenceEqual(targets),
            "Existing deck target picker was mislabeled as generated card results");
        var transformed = EventOperationPreview.BuildSelected(morphic, targets);
        Require(transformed.Faults.IsEmpty && Groups(transformed).Count(g => g.Cards.Length == 1) == 2,
            "Selected Morphic per-slot transform results missing");
        var reverseTargets = targets.Reverse().ToImmutableArray();
        var reverseResult = PredictorOperation.Preview(morphic, new SelectEventCards(reverseTargets));
        var reverseChanges = reverseResult.Effects.SelectMany(e => e.Transformations).ToArray();
        var reversePreview = EventOperationPreview.BuildSelected(morphic, reverseTargets);
        Require(Groups(reversePreview).Select(g => g.Cards.Single().Id).SequenceEqual(reverseTargets.Select(id =>
            reverseChanges.Single(change => change.OriginalId == id).ReplacementId)),
            "Event transformation slots followed deck reinsert order instead of actual selection order");
        foreach (var (eventKey, branch) in new[] { ("MORPHIC_GROVE", "GROUP"), ("TRIAL", "NONDESCRIPT_INNOCENT") })
        {
            var input = morphic with { Scene = ((PredictorOperationEventScene)morphic.Scene) with
                { Event = new("EVENT", eventKey), Branch = branch } };
            foreach (bool copy in new[] { false, true })
            {
                var entry = input.State;
                if (copy) entry = entry with { Relics = [new(entry.NextInstanceId, new("RELIC", "BING_BONG"), entry.Position.Floor)],
                    NextInstanceId = entry.NextInstanceId + 1 };
                var result = PredictorOperation.Preview(input with { State = entry }, new SelectEventCards(reverseTargets));
                var changes = result.Effects.SelectMany(effect => effect.Transformations).ToArray();
                Require(result.Disposition == PredictorInputResult.Accepted && changes.Select(change => change.OriginalId).SequenceEqual(reverseTargets) &&
                    result.State.Streams.SequenceEqual(entry.Streams), $"{eventKey} preserves ordered OriginalId mapping and uses the event RNG");
                var unchanged = entry.Deck.Where(id => !reverseTargets.Contains(id)).ToArray();
                int stride = copy ? 2 : 1;
                var suffix = result.State.Deck.Skip(unchanged.Length).ToArray();
                Require(result.State.Deck.Take(unchanged.Length).SequenceEqual(unchanged) && suffix.Length == 2 * stride &&
                    suffix[0] == changes[0].ReplacementId && suffix[stride] == changes[1].ReplacementId &&
                    (!copy || suffix[1] != suffix[0] && suffix[3] != suffix[2] &&
                        result.State.Card(suffix[1]).Key == result.State.Card(suffix[0]).Key &&
                        result.State.Card(suffix[3]).Key == result.State.Card(suffix[2]).Key),
                    $"{eventKey} must append each replacement and its hooks before processing the next selected card");
            }
        }
        var morphicOverview = EventOperationPreview.Build(Snapshot("MORPHIC_GROVE", new PredictorEventOption("GROUP")), "GROUP");
        var overviewSlots = Groups(morphicOverview).ToArray();
        Require(morphicOverview.Faults.IsEmpty && morphicOverview.Branches.Length == 1 && overviewSlots.Length == 2 &&
            overviewSlots.Select(g => g.Label).SequenceEqual(["1", "2"]) && overviewSlots.All(g => g.Possible &&
                g.Cards.Select(c => c with { Id = 0 }).Distinct().Count() == g.Cards.Length) &&
            morphicOverview.Notices.Contains("EventTransformSlotAlternativesRelated"),
            "Morphic overview must group distinct full visible card states by transform slot, not target-order branches");
        // Different native transformation pools expose the second-slot
        // counterexample: tuple traversal visits source b before source a.
        var rankedState = state;
        var starterPool = PredictorCardChanges.Definition(context, state.Card(state.Deck[0]).Key).TransformationPool;
        var rankDefinitions = context.Catalog!.CardDefinitions.Where(definition => definition.Prototype.Removable && !definition.IsQuest &&
            definition.TransformationPool != starterPool && context.Catalog.TransformationPools.Any(pool =>
                pool.Key == definition.TransformationPool && pool.Cards.Count(key => key != definition.Prototype.Key) > 0))
            .DistinctBy(definition => definition.TransformationPool).Take(2).ToArray();
        Require(rankDefinitions.Length == 2, "event source-order fixture requires two additional native transform pools");
        foreach (var definition in rankDefinitions)
            rankedState = PredictorObtainSources.AddCard(context, rankedState, definition.Prototype);
        rankedState = rankedState with { Deck = rankedState.Deck.Reverse().ToImmutableArray() };
        var brokenPool = rankDefinitions[0].TransformationPool;
        var missingPoolContext = context with { Catalog = catalog with { TransformationPools = catalog.TransformationPools
            .Where(existing => existing.Key != brokenPool).ToImmutableArray() } };
        var partialMorphic = Snapshot("MORPHIC_GROVE", new PredictorEventOption("GROUP")) with
            { State = rankedState, Context = missingPoolContext };
        var partialOverview = EventOperationPreview.Build(partialMorphic, "GROUP");
        Require(!partialOverview.Faults.IsEmpty && Groups(partialOverview).Count(group => !group.Cards.IsEmpty) == 2,
            "One missing source pool erased successful event transform alternatives in both slots");
        long missingTarget = rankedState.Deck.First(id => rankedState.Card(id).Key == rankDefinitions[0].Prototype.Key);
        var rankedPicker = ((PredictorOperationEventScene)morphic.Scene) with { CardCandidates = rankedState.Deck };
        var mixedTargets = ImmutableArray.Create(targets[0], missingTarget);
        var completeOrder = EventOperationPreview.BuildSelected(partialMorphic with { Scene = rankedPicker, Context = context }, mixedTargets);
        var missingSecond = EventOperationPreview.BuildSelected(partialMorphic with { Scene = rankedPicker }, mixedTargets);
        Require(!missingSecond.Faults.IsEmpty && Groups(missingSecond).Single().Label == "1" &&
            Groups(missingSecond).Single().Cards.SequenceEqual(Groups(completeOrder).First().Cards),
            "Second missing transform erased the finished first target on event confirmation");
        CheckTransformSourceRanks(Snapshot("MORPHIC_GROVE", new PredictorEventOption("GROUP")) with { State = rankedState }, "GROUP", true);
        var largeState = rankedState;
        while (largeState.Deck.Count(id => largeState.Card(id).Removable) < 28)
            largeState = PredictorObtainSources.AddCard(context, largeState, state.Card(targets[0]));
        CheckTransformSourceRanks(Snapshot("MORPHIC_GROVE", new PredictorEventOption("GROUP")) with { State = largeState }, "GROUP", false);

        var tablet = Snapshot("TABLET_OF_TRUTH", new PredictorEventOption("DECIPHER"), new PredictorEventOption("SMASH"));
        var tabletPreview = EventOperationPreview.Build(tablet, "DECIPHER");
        var tabletCards = Rows(tabletPreview).Where(r => r.Action == OperationPreviewAction.UpgradeCard)
            .SelectMany(r => r.Cards).ToArray();
        var inputs = ImmutableArray<PredictorInput>.Empty;
        var expected = new List<long>();
        int seenEffects = 0;
        for (int i = 0; i < 4; i++)
        {
            inputs = inputs.Add(new ChooseEventOption("DECIPHER"));
            var result = PredictorOperation.Preview(tablet, inputs);
            expected.AddRange(result.Effects.Skip(seenEffects).Where(e => e.Action == "TabletUpgrade").Select(e => e.ObjectId));
            seenEffects = result.Effects.Length;
            if (!result.Waiting.EventOptions.Any(o => o.Key == "DECIPHER")) break;
        }
        Require(tabletPreview.Faults.IsEmpty && tabletCards.Select(c => c.Id).SequenceEqual(expected) &&
            tabletCards.All(c => c.UpgradeLevel > 0), "Tablet random upgrades were omitted, reordered or mixed with the public fifth upgrade");
        var fifthTablet = tablet with { Scene = ((PredictorOperationEventScene)tablet.Scene) with { TabletCount = 4 } };
        Require(EventOperationPreview.Build(fifthTablet, "DECIPHER").Branches.IsEmpty &&
            PredictorOperation.Preview(fifthTablet, new ChooseEventOption("DECIPHER")).Effects.Any(e => e.Action == "TabletUpgrade"),
            "Tablet fifth-step display suppression changed numerical settlement");

        var trialEntry = EventOperationPreview.Build(Snapshot("TRIAL", new PredictorEventOption("ACCEPT")), "ACCEPT");
        Require(trialEntry.Branches.IsEmpty && trialEntry.PendingReasons.IsEmpty,
            "Trial entrance exposed future case or retained the obsolete display deferral");
        var trialRewards = Snapshot("TRIAL", new PredictorEventOption("NONDESCRIPT_GUILTY"));
        var trialRewardResult = PredictorOperation.Preview(trialRewards, new ChooseEventOption("NONDESCRIPT_GUILTY"));
        var trialRewardPreview = EventOperationPreview.Build(trialRewards, "NONDESCRIPT_GUILTY");
        Require(trialRewardPreview.Faults.IsEmpty && Groups(trialRewardPreview).Count() == 2 &&
            Groups(trialRewardPreview).SelectMany(g => g.Cards).SequenceEqual(trialRewardResult.Rewards.SelectMany(r => r.Cards)),
            "Trial verdict did not preserve the two ordered card reward groups");
        var trialTransforms = Snapshot("TRIAL", new PredictorEventOption("NONDESCRIPT_INNOCENT"));
        var trialPicker = PredictorOperation.Preview(trialTransforms, new ChooseEventOption("NONDESCRIPT_INNOCENT"));
        var doubt = trialPicker.State.Deck.Single(id => !state.Deck.Contains(id) && trialPicker.State.Card(id).Key.Entry == "DOUBT");
        Require(trialPicker.Waiting.Selection.CandidateCardIds.Contains(doubt),
            "Trial excluded the newly added Doubt from legal transform targets");
        var trialTransformPreview = EventOperationPreview.Build(trialTransforms, "NONDESCRIPT_INNOCENT");
        Require(trialTransformPreview.Faults.IsEmpty && Groups(trialTransformPreview).Count() == 2,
            "Trial transform verdict did not expose two ordered transform slots");
        CheckTransformSourceRanks(trialTransforms with { State = rankedState }, "NONDESCRIPT_INNOCENT", false);
        var trialPickerScene = new PredictorOperationEventScene(new("EVENT", "TRIAL"), rng, [], new(60, 80))
        { Branch = "NONDESCRIPT_INNOCENT", AwaitingCards = true, CardsRequired = 2,
            CardCandidates = trialPicker.Waiting.Selection.CandidateCardIds };
        var selectedDoubt = EventOperationPreview.BuildSelected(trialTransforms with
            { State = trialPicker.State, Scene = trialPickerScene }, [doubt, targets[0]]);
        Require(selectedDoubt.Faults.IsEmpty && Groups(selectedDoubt).Count(g => g.Cards.Length == 1) == 2,
            "Trial newly added curse could not participate in an exact selected-target preview");
        var trialRelics = Snapshot("TRIAL", new PredictorEventOption("MERCHANT_GUILTY"));
        var trialRelicResult = PredictorOperation.Preview(trialRelics, new ChooseEventOption("MERCHANT_GUILTY"));
        var trialRelicPreview = EventOperationPreview.Build(trialRelics, "MERCHANT_GUILTY");
        Require(trialRelicPreview.Faults.IsEmpty && Rows(trialRelicPreview).Where(r => r.Action == OperationPreviewAction.ObtainRelic)
            .SelectMany(r => r.Models).SequenceEqual(trialRelicResult.State.Relics.Where(r => !state.Relics.Any(old => old.Id == r.Id)).Select(r => r.Key)),
            "Trial merchant verdict lost or reordered its hidden relics");

        var bridge = Snapshot("SLIPPERY_BRIDGE", new PredictorEventOption("OVERCOME", CardTargetId: targets[0]), new PredictorEventOption("HOLD_ON")) with
        { Scene = new PredictorOperationEventScene(new("EVENT", "SLIPPERY_BRIDGE"), rng,
            [new("OVERCOME", CardTargetId: targets[0]), new("HOLD_ON")], new(60, 80)) { BridgeCard = targets[0] } };
        var publicBridge = EventOperationPreview.Build(bridge, "OVERCOME");
        Require(publicBridge.Branches.IsEmpty && publicBridge.Notices.IsEmpty && publicBridge.Faults.IsEmpty,
            "Bridge public current removal should not create prediction content");
        var bridgePreview = EventOperationPreview.Build(bridge, "HOLD_ON");
        var proposals = Rows(bridgePreview).Where(r => r.Action == OperationPreviewAction.RemoveCard).SelectMany(r => r.Cards).ToArray();
        var afterHold = PredictorOperation.Preview(bridge, new ChooseEventOption("HOLD_ON"));
        Require(bridgePreview.Faults.IsEmpty && proposals.Length > 1 &&
            proposals[0].Id == afterHold.Waiting.EventOptions.Single(o => o.Key == "OVERCOME").CardTargetId &&
            bridgePreview.Notices.Contains("BridgeAlternativeRemovalProposals"),
            "Bridge successive alternatives were replaced by simulated repeated removals");
        var longBridge = bridge with { State = state with { Deck = targets }, CurrentHp = 1000, MaximumHp = 1000,
            Scene = ((PredictorOperationEventScene)bridge.Scene) with { Health = new(1000, 1000) } };
        var longBridgePreview = EventOperationPreview.Build(longBridge, "HOLD_ON");
        var longProposals = Rows(longBridgePreview).Where(r => r.Action == OperationPreviewAction.RemoveCard)
            .SelectMany(r => r.Cards).ToArray();
        Require(longBridgePreview.Faults.IsEmpty && longProposals.Length > 15 &&
            longProposals.Select(c => c.Id).Distinct().Count() < longProposals.Length &&
            longBridgePreview.Branches.Single().Sections.Select(s => s.Label)
                .SequenceEqual(Enumerable.Range(1, longProposals.Length).Select(n => n.ToString())),
            "Bridge producer truncated, deduplicated or reordered its sequence before the display limit");
        var longInputs = ImmutableArray<PredictorInput>.Empty;
        var longExpected = new List<long>();
        while (true)
        {
            longInputs = longInputs.Add(new ChooseEventOption("HOLD_ON"));
            var next = PredictorOperation.Preview(longBridge, longInputs);
            if (next.Waiting.EventOptions.FirstOrDefault(o => o.Key == "OVERCOME")?.CardTargetId is not { } id) break;
            longExpected.Add(id);
            if (!next.Waiting.EventOptions.Any(o => o.Key == "HOLD_ON" && o.Enabled)) break;
        }
        Require(longProposals.Select(card => card.Id).SequenceEqual(longExpected),
            "Bridge full future proposal sequence differs from explicit repeated HOLD_ON settlements");

        var mirrorState = state;
        foreach (long id in targets)
            mirrorState = mirrorState.WithCard(PredictorCardLevelEffects.Reconcile(context,
                mirrorState.Card(id) with { UpgradeLevel = 1 }));
        var mirror = EventOperationPreview.Build(Snapshot("REFLECTIONS", new PredictorEventOption("TOUCH_A_MIRROR")) with
            { State = mirrorState }, "TOUCH_A_MIRROR");
        Require(Rows(mirror).Where(r => r.Action == OperationPreviewAction.DowngradeCard)
            .SelectMany(r => r.Cards).Count(c => c.UpgradeLevel == 0) == 2 &&
            Rows(mirror).Any(r => r.Action == OperationPreviewAction.UpgradeCard),
            "Reflections lost the downgrade stage behind later final upgrade values");

        var dagger = state.Card(targets[0]) with { Key = new("CARD", "DINGY_DAGGER"), UpgradeLevel = 3 };
        var daggerDefinition = PredictorCardChanges.Definition(context, state.Card(targets[0]).Key) with { Prototype = dagger };
        var daggerCatalog = context.Catalog! with { CardDefinitions = context.Catalog.CardDefinitions
            .Where(d => d.Prototype.Key != dagger.Key).Append(daggerDefinition).ToImmutableArray() };
        foreach (var (version, expectedLevel) in new[] { ("0.113.1", 0), ("0.114.0", 2), ("0.115.0", 2) })
        {
            var rules = context with { GameVersion = version, Catalog = daggerCatalog };
            Require(PredictorCardLevelEffects.Downgrade(rules, dagger).UpgradeLevel == expectedLevel,
                "Dingy Dagger downgrade level for " + version);
        }

        var restState = state with { Relics = [new(state.NextInstanceId, new("RELIC", "TINY_MAILBOX"), 1),
            new(state.NextInstanceId + 1, new("RELIC", "DREAM_CATCHER"), 1),
            new(state.NextInstanceId + 2, new("RELIC", "WHITE_BEAST_STATUE"), 1)], NextInstanceId = state.NextInstanceId + 3 };
        var denseSnapshot = Snapshot("DENSE_VEGETATION", new PredictorEventOption("REST")) with { State = restState };
        var dense = EventOperationPreview.Build(denseSnapshot, "REST");
        var restRows = dense.Branches.SelectMany(b => b.Sections).Where(s => s.Label == "EventRestRewards").SelectMany(s => s.Rows);
        Require(dense.Faults.IsEmpty && restRows.Where(r => r.Action == OperationPreviewAction.GeneratePotion)
            .SelectMany(r => r.Models).Count() == 2 && Groups(dense).Any(g => g.Cards.Length == 3),
            "Dense rest reward hooks were omitted or confused with combat rewards");
        var denseExpected = PredictorOperation.Preview(denseSnapshot,
            [new ChooseEventOption("REST"), new LeaveRewards(), new ChooseEventOption("FIGHT"), new ResolveCombat(NoExtraActions(restState))]);
        Require(denseExpected.Rewards.Any(r => r.Kind == PredictorRewardKind.Card) &&
            denseExpected.Rewards.Any(r => r.Kind == PredictorRewardKind.Potion), "Dense expected stable relic rewards fixture empty");
        CheckBattleRewards(dense, denseExpected);
        var failedDreamCatcher = EventOperationPreview.Build(denseSnapshot with { Context = context with {
            Catalog = catalog with { CharacterCards = [] } } }, "REST");
        Require(!failedDreamCatcher.Faults.IsEmpty && failedDreamCatcher.Branches.Single().Sections.All(s =>
                s.Label == "EventRestRewards" && s.Source.Entry == "TINY_MAILBOX") &&
            Rows(failedDreamCatcher).SelectMany(row => row.Models).SequenceEqual(restRows.SelectMany(row => row.Models)) &&
            !Groups(failedDreamCatcher).Any(),
            "A failed Dream Catcher group in the rest step erased the previously generated Mailbox potions");
        var failedFight = EventOperationPreview.Build(denseSnapshot with { Context = context with {
            Catalog = catalog with { Encounters = catalog.Encounters.Where(encounter =>
                encounter.Key.Entry != "DENSE_VEGETATION_EVENT_ENCOUNTER").ToImmutableArray() } } }, "REST");
        Require(!failedFight.Faults.IsEmpty && failedFight.Branches.Single().Sections.All(s => s.Label == "EventRestRewards") &&
            Rows(failedFight).SelectMany(row => row.Models).SequenceEqual(restRows.SelectMany(row => row.Models)) &&
            Groups(failedFight).SelectMany(group => group.Cards).SequenceEqual(dense.Branches.SelectMany(branch => branch.Sections)
                .Where(section => section.Label == "EventRestRewards").SelectMany(section => section.CardGroups).SelectMany(group => group.Cards)),
            "A later encounter capture failure hid already generated Dense rest rewards");
        var punchSnapshot = Snapshot("PUNCH_OFF", new PredictorEventOption("I_CAN_TAKE_THEM")) with
        { Scene = new PredictorOperationEventScene(new("EVENT", "PUNCH_OFF"), rng,
            [new("I_CAN_TAKE_THEM")], new(60, 80)) { LayoutEncounter = new("ENCOUNTER", "PUNCH_OFF_EVENT_ENCOUNTER") } };
        var punch = EventOperationPreview.Build(punchSnapshot, "I_CAN_TAKE_THEM");
        var punchExpected = PredictorOperation.Preview(punchSnapshot, [new ChooseEventOption("I_CAN_TAKE_THEM"),
            new ChooseEventOption("FIGHT"), new ResolveCombat(NoExtraActions(state))]);
        Require(punchExpected.Rewards.Any(r => r.Kind == PredictorRewardKind.Card) &&
            punchExpected.Rewards.Any(r => r.Kind == PredictorRewardKind.Potion) &&
            punchExpected.Rewards.Any(r => r.Kind == PredictorRewardKind.Relic), "Punch expected card/potion/relic fixture empty");
        CheckBattleRewards(punch, punchExpected);
        Require(dense.Notices.Contains("EventCombatStableContextNoExtraActions") &&
            punch.Notices.Contains("EventCombatStableContextNoExtraActions"), "Combat forecast premise missing");

        var huntState = PredictorObtainSources.AddCard(context, state,
            new RolltheSpire2.Core.Identity.ModelKey("CARD", "THE_HUNT"));
        var huntSnapshot = punchSnapshot with { State = huntState };
        var noHunt = EventOperationPreview.Build(huntSnapshot, "I_CAN_TAKE_THEM");
        Require(noHunt.Faults.IsEmpty && noHunt.PendingReasons.IsEmpty,
            "Operation Hunt forecast must resolve its actual event child without using the forbidden route view: " +
            string.Join(";", noHunt.Faults.Select(fault => fault.Stage + ":" + fault.Exception)));
        var huntExpected = PredictorOperation.Preview(huntSnapshot, [new ChooseEventOption("I_CAN_TAKE_THEM"),
            new ChooseEventOption("FIGHT"), new ResolveCombat(NoExtraActions(huntState))]);
        Require(huntExpected.Effects.Single(e => e.Action == "CombatBoundary").CombatCardTriggers
            .Any(t => t.InstanceId == huntState.Deck[^1] && t.EffectiveTriggers == 0),
            "No-action premise fixture did not explicitly suppress relevant card trigger");
        CheckBattleRewards(noHunt, huntExpected);
        var huntFacts = NoExtraActions(huntState) with { CardTriggers = NoExtraActions(huntState).CardTriggers
            .Select(t => t.InstanceId == huntState.Deck[^1] ? t with { EffectiveTriggers = 1 } : t).ToImmutableArray() };
        var withHunt = PredictorOperation.Preview(huntSnapshot, [new ChooseEventOption("I_CAN_TAKE_THEM"),
            new ChooseEventOption("FIGHT"), new ResolveCombat(huntFacts)]);
        var marginal = Groups(noHunt).Single(g => g.Label == "EventHuntMinimum:1");
        var finalGroup = withHunt.Rewards.Where(r => r.Kind == PredictorRewardKind.Card).Last();
        Require(marginal.Possible && marginal.Cards.Select(c => c with { Id = 0 })
                .SequenceEqual(finalGroup.Cards.Select(c => c with { Id = 0 })) &&
                noHunt.Branches.SelectMany(branch => branch.Sections).All(section => section.Source.Entry != "THE_HUNT"),
            "Hunt minimum condition must name the marginal visible group without claiming its producer");

        // Replay every reachable count separately. Expanding the compact
        // minimum labels (or selecting one exact-count correlated section)
        // must reconstruct that settlement's full ordered card faces.
        void CheckHuntCounts(PredictorOperationSnapshot source, string option, ImmutableArray<PredictorInput> prefix, int maximum, bool royalties)
        {
            var forecast = EventOperationPreview.Build(source, option, playRoyalties: royalties);
            Require(forecast.Faults.IsEmpty && forecast.PendingReasons.IsEmpty, "Hunt count forecast failed");
            var forecastBranch = forecast.Branches.Single();
            var allSections = forecastBranch.Sections;
            Require(forecastBranch.HuntOutcomes.Select(outcome => outcome.Triggers).SequenceEqual(Enumerable.Range(0, maximum + 1)),
                "Exact Hunt outcomes lost a reachable count");
            var tree = OperationHuntTree.Build(forecastBranch);
            var nodePaths = new List<int[]>();
            bool correlated = allSections.Any(section => section.Label == "EventCombatNoHunt");
            Console.WriteLine($"EVENT_HUNT_COUNT_COMPARISON source={((PredictorOperationEventScene)source.Scene).Event.Entry};max={maximum};royalties={royalties};correlated={correlated}");
            for (int count = 0; count <= maximum; count++)
            {
                int triggersLeft = count;
                long? royal = source.State.Deck.Select(source.State.Card).FirstOrDefault(card => card.Key.Entry == "ROYALTIES")?.Id;
                var facts = NoExtraActions(source.State) with { CardTriggers = NoExtraActions(source.State).CardTriggers.Select(trigger =>
                    source.State.Card(trigger.InstanceId).Key.Entry == "THE_HUNT" && triggersLeft-- > 0 || royalties && trigger.InstanceId == royal
                        ? trigger with { EffectiveTriggers = 1 } : trigger).ToImmutableArray() };
                var exact = PredictorOperation.Preview(source, prefix.Add(new ResolveCombat(facts)));
                var relevant = allSections.Where(section => section.Label == "EventCombatRewards" ||
                    correlated && section.Label == (count == 0 ? "EventCombatNoHunt" : "EventHuntTriggers:" + count)).ToArray();
                var actualGroups = relevant.SelectMany(section => section.CardGroups).Where(group =>
                    group.Label?.StartsWith("EventHuntMinimum:", StringComparison.Ordinal) != true ||
                    int.Parse(group.Label[17..]) <= count).ToArray();
                var expectedGroups = exact.Rewards.Where(reward => reward.Kind == PredictorRewardKind.Card).ToArray();
                var models = relevant.SelectMany(section => section.Rows).SelectMany(row => row.Models).OrderBy(key => key.Serialized);
                var expectedModels = exact.Rewards.Where(reward => reward.Kind is PredictorRewardKind.Potion or PredictorRewardKind.Relic)
                    .Select(reward => reward.Key).OrderBy(key => key.Serialized);
                Require(actualGroups.Length == expectedGroups.Length && actualGroups.Select((group, index) =>
                    group.Cards.Select(card => card with { Id = 0 }).SequenceEqual(expectedGroups[index].Cards.Select(card => card with { Id = 0 })) &&
                    group.MinimumSelect == 1 && group.MaximumSelect == 1 && group.CanSkip == expectedGroups[index].CanSkip).All(value => value) &&
                    models.SequenceEqual(expectedModels),
                    $"Hunt visible reconstruction differs for {source.Scene} at {count} triggers, Royalties={royalties}");
                var ending = tree.Nodes.Single(node => node.EndingTriggerCounts.Contains(count));
                var route = new List<int>();
                for (var node = ending; node.Id != 0; node = tree.Nodes[node.ParentId])
                {
                    Require(node.ParentId < node.Id && node.TriggerCounts.Contains(count), "Hunt rendered route has an invalid parent or count");
                    route.Add(node.Id);
                }
                route.Reverse(); nodePaths.Add(route.ToArray());
                Require(route.Count == expectedGroups.Length && route.Select((id, index) =>
                {
                    var group = tree.Nodes[id].CardGroup!;
                    return group.Cards.Select(card => card with { Id = 0 }).SequenceEqual(expectedGroups[index].Cards.Select(card => card with { Id = 0 })) &&
                        group.MinimumSelect == 1 && group.MaximumSelect == 1 && group.CanSkip == expectedGroups[index].CanSkip;
                }).All(value => value), "Hunt tree route fails to reconstruct the independently settled ordered card groups");
                var retained = forecastBranch.HuntOutcomes.Single(outcome => outcome.Triggers == count);
                Require(retained.Sections.SelectMany(section => section.CardGroups).Count() == expectedGroups.Length,
                    "Hunt graph input must retain full independent settlements");
            }
            for (int first = 0; first < nodePaths.Count; first++)
            for (int second = first + 1; second < nodePaths.Count; second++)
            {
                var a = forecastBranch.HuntOutcomes[first].Sections.SelectMany(section => section.CardGroups.Select(group => (section, group))).ToArray();
                var b = forecastBranch.HuntOutcomes[second].Sections.SelectMany(section => section.CardGroups.Select(group => (section, group))).ToArray();
                int common = 0;
                while (common < Math.Min(a.Length, b.Length) && a[common].section.Source == b[common].section.Source &&
                    a[common].group.MinimumSelect == b[common].group.MinimumSelect && a[common].group.MaximumSelect == b[common].group.MaximumSelect &&
                    a[common].group.CanSkip == b[common].group.CanSkip && a[common].group.Possible == b[common].group.Possible &&
                    a[common].group.Cards.Select(card => card with { Id = 0 }).SequenceEqual(b[common].group.Cards.Select(card => card with { Id = 0 }))) common++;
                Require(nodePaths[first].Take(common).SequenceEqual(nodePaths[second].Take(common)) &&
                    (common == Math.Min(a.Length, b.Length) || nodePaths[first][common] != nodePaths[second][common]),
                    "Hunt graph must share every complete identical prefix and split at the first differing offer");
            }
            Require(!NeowOperationOverlay.CanRenderHuntTree(forecast, forecastBranch, true) &&
                !NeowOperationOverlay.CanRenderHuntTree(forecast with { Style = new(OperationTextMode.Complex, OperationCardLayout.Groups) }, forecastBranch, false) &&
                !NeowOperationOverlay.CanRenderHuntTree(forecast with { Style = new(OperationTextMode.CardRows, OperationCardLayout.Groups) }, forecastBranch, false),
                "Hunt graph must leave map and explicit full-text presentation unchanged");
            var hiddenPreferences = new RolltheSpire2.Ui.Settings.OperationPredictionPreferences()
                .With("event:" + forecast.Source.Entry, RolltheSpire2.Ui.Settings.OperationPredictionMode.Off);
            var hidden = OperationPredictionPolicy.Filter(forecast, new(hiddenPreferences, "event:" + forecast.Source.Entry,
                true, new(), "") { ShowPrimary = false });
            Require(hidden.Branches.All(branch => branch.HuntOutcomes.IsEmpty && branch.Sections.IsEmpty),
                "Hidden event results must not reappear through retained Hunt graph paths");
        }
        var twoHunts = PredictorObtainSources.AddCard(context, huntState, new RolltheSpire2.Core.Identity.ModelKey("CARD", "THE_HUNT"));
        twoHunts = PredictorObtainSources.AddCard(context, twoHunts, new RolltheSpire2.Core.Identity.ModelKey("CARD", "ROYALTIES"));
        foreach (string? relic in new string?[] { null, "PRAYER_WHEEL", "WHITE_STAR" })
        foreach (bool royalties in new[] { false, true })
        {
            var current = relic == null ? twoHunts : twoHunts with
            { Relics = [new(twoHunts.NextInstanceId, new("RELIC", relic), 1)], NextInstanceId = twoHunts.NextInstanceId + 1 };
            CheckHuntCounts(punchSnapshot with { State = current }, "I_CAN_TAKE_THEM",
                [new ChooseEventOption("I_CAN_TAKE_THEM"), new ChooseEventOption("FIGHT")], 2, royalties);
            CheckHuntCounts(Snapshot("DENSE_VEGETATION", new PredictorEventOption("FIGHT")) with { State = current }, "FIGHT",
                [new ChooseEventOption("FIGHT")], 2, royalties);
            CheckHuntCounts(Snapshot("THE_LANTERN_KEY", new PredictorEventOption("KEEP_THE_KEY")) with { State = current,
                Scene = new PredictorOperationEventScene(new("EVENT", "THE_LANTERN_KEY"), rng,
                    [new("KEEP_THE_KEY")], new(60, 80)) { LayoutEncounter = new("ENCOUNTER", "MYSTERIOUS_KNIGHT_EVENT_ENCOUNTER") } },
                "KEEP_THE_KEY", [new ChooseEventOption("KEEP_THE_KEY"), new ChooseEventOption("FIGHT")], 1, royalties);
        }
        var fourHunts = PredictorObtainSources.AddCard(context, twoHunts, new RolltheSpire2.Core.Identity.ModelKey("CARD", "THE_HUNT"));
        fourHunts = PredictorObtainSources.AddCard(context, fourHunts, new RolltheSpire2.Core.Identity.ModelKey("CARD", "THE_HUNT"));
        CheckHuntCounts(Snapshot("DENSE_VEGETATION", new PredictorEventOption("FIGHT")) with { State = fourHunts }, "FIGHT",
            [new ChooseEventOption("FIGHT")], 4, false);
        var graphOffer = noHunt.Branches.Single().HuntOutcomes[0].Sections.First(section => !section.CardGroups.IsEmpty);
        var graphGroup = graphOffer.CardGroups[0];
        var terminalFixture = new OperationPreviewBranch([], [], [], 0, true)
        {
            HuntOutcomes = [new(0, []), new(1, [graphOffer with { Rows = [], CardGroups = [graphGroup] }]),
                new(2, [graphOffer with { Rows = [], CardGroups = [graphGroup, graphGroup] }])]
        };
        var terminalTree = OperationHuntTree.Build(terminalFixture);
        Require(terminalTree.Nodes[0].EndingTriggerCounts.SequenceEqual([0]) &&
            terminalTree.Nodes[1].EndingTriggerCounts.SequenceEqual([1]) && terminalTree.Nodes[1].Children.Length == 1 &&
            terminalTree.Nodes[2].EndingTriggerCounts.SequenceEqual([2]),
            "Hunt graph must distinguish a zero-offer end and a shared prefix that can end or continue");
        var changedFace = graphGroup.Cards.SetItem(0, graphGroup.Cards[0] with { UpgradeLevel = graphGroup.Cards[0].UpgradeLevel + 1 });
        foreach (var different in new[]
        {
            graphOffer with { CardGroups = [graphGroup with { Cards = changedFace }] },
            graphOffer with { CardGroups = [graphGroup with { CanSkip = !graphGroup.CanSkip }] },
            graphOffer with { Source = new("CARD", "THE_HUNT") }
        })
        {
            var differentTree = OperationHuntTree.Build(terminalFixture with
                { HuntOutcomes = [new(0, [graphOffer with { Rows = [], CardGroups = [graphGroup] }]), new(1, [different])] });
            Require(differentTree.Nodes[0].Children.Length == 2,
                "Hunt graph must not share a changed face, selection condition or source");
        }
        var eventSection = noHunt.Branches.Single().Sections.First(section => !section.CardGroups.IsEmpty);
        Require(OperationDisplayPolicy.CompactEventCardNames(noHunt, eventSection, true, false) &&
            !OperationDisplayPolicy.CompactEventCardNames(noHunt, eventSection, false, false) &&
            !OperationDisplayPolicy.CompactEventCardNames(noHunt, eventSection, true, true) &&
            !OperationDisplayPolicy.CompactEventCardNames(noHunt with { Style = new(OperationTextMode.Complex, OperationCardLayout.Groups) }, eventSection, true, false) &&
            !OperationDisplayPolicy.CompactEventCardNames(noHunt with { Style = new(OperationTextMode.CardRows, OperationCardLayout.Groups) }, eventSection, true, false),
            "Event card-name compacting must preserve text-only, map, Complex and explicit CardRows presentations");

        var doll = Snapshot("DOLL_ROOM", new PredictorEventOption("TAKE_SOME_TIME"));
        var hiddenDolls = EventOperationPreview.Build(doll, "TAKE_SOME_TIME");
        Require(hiddenDolls.Faults.IsEmpty && Rows(hiddenDolls).Count(row => row.Action == OperationPreviewAction.Choose) == 2,
            "Doll hidden candidates lost their Choose action");
        var dollOffers = PredictorOperation.Preview(doll, new ChooseEventOption("TAKE_SOME_TIME"));
        var revealedDoll = doll with { State = dollOffers.State, CurrentHp = dollOffers.CurrentHp,
            Scene = ((PredictorOperationEventScene)doll.Scene) with { Options = dollOffers.Waiting.EventOptions,
                Health = new(dollOffers.CurrentHp, dollOffers.MaximumHp) } };
        Require(dollOffers.Waiting.EventOptions.All(o => EventOperationPreview.Build(revealedDoll, o.Key).Branches.IsEmpty),
            "Doll actual offered options must not repeat their public relic prediction");

        var lampState = state with { Relics = [new(state.NextInstanceId, new("RELIC", "LAVA_LAMP"), 1)],
            NextInstanceId = state.NextInstanceId + 1 };
        var lampSnapshot = punchSnapshot with { State = lampState };
        var lampPreview = EventOperationPreview.Build(lampSnapshot, "I_CAN_TAKE_THEM");
        Require(lampPreview.Faults.IsEmpty && lampPreview.Branches.Length == 2 && lampPreview.Branches
            .SelectMany(b => b.Sections).Where(s => s.Label == "EventCombatRewards").SelectMany(s => s.CardGroups)
            .All(g => g.Possible), "Unknown Lava Lamp damage was not retained as possible reward alternatives");
        foreach (bool damage in new[] { false, true })
        {
            var explicitLamp = PredictorOperation.Preview(lampSnapshot, [new ChooseEventOption("I_CAN_TAKE_THEM"),
                new ChooseEventOption("FIGHT"), new ResolveCombat(NoExtraActions(lampState) with { TookDamageThisCombat = damage })]);
            var branch = lampPreview.Branches.Single(b => b.Label == (damage ? "EventCombatDamageTaken" : "EventCombatNoDamage"));
            CheckBattleRewards(lampPreview with { Branches = [branch] }, explicitLamp);
        }

        var independentState = state with { Relics = [new(state.NextInstanceId, new("RELIC", "MEAT_ON_THE_BONE"), 1),
            new(state.NextInstanceId + 1, new("RELIC", "SEAL_OF_GOLD"), 1)], NextInstanceId = state.NextInstanceId + 2 };
        var independentSnapshot = punchSnapshot with { State = independentState,
            Context = context with { SealOfGoldFixedDeduction = null } };
        var independent = EventOperationPreview.Build(independentSnapshot, "I_CAN_TAKE_THEM");
        Require(independent.Faults.IsEmpty && independent.Branches.All(b => b.PendingReasons.IsEmpty) &&
            !Groups(independent).Any(g => g.Cards.IsEmpty),
            "Unknown healing or gold deduction incorrectly blocked independent reward identities");
        var punchEncounter = catalog.Encounters.Single(e => e.Key.Entry == "PUNCH_OFF_EVENT_ENCOUNTER");
        var summonerCatalog = catalog with { Encounters = catalog.Encounters.Replace(punchEncounter, punchEncounter with {
            EnemyCreationSources = [PredictorEnemyCreationSource.FabricatorBots] }) };
        var wingState = independentState with { Relics = independentState.Relics.Add(
            new(independentState.NextInstanceId, new("RELIC", "WING_CHARM"), 1)), NextInstanceId = independentState.NextInstanceId + 1 };
        foreach (string version in new[] { "0.111.0", "0.114.0" })
        {
            var streams = wingState.Streams.Where(stream => stream.Stream != PredictorStream.NonCombatGeneration).ToImmutableArray();
            if (version == "0.114.0") streams = streams.Add(rng with { Stream = PredictorStream.NonCombatGeneration });
            var forecast = EventOperationForecast.Build(independentSnapshot with { State = wingState with { Streams = streams }, Context = context with
                { Catalog = summonerCatalog, GameVersion = version, SealOfGoldFixedDeduction = null } }, "I_CAN_TAKE_THEM");
            var offers = forecast.CombatEvaluations.Single().Rewards.Rewards.Where(r => r.Kind == PredictorRewardKind.Card).ToArray();
            var projected = forecast.Branches.SelectMany(b => b.Sections).SelectMany(s => s.CardGroups).ToArray();
            Require(offers.Length > 0 && projected.Length == offers.Length &&
                projected.SelectMany(g => g.Cards).SequenceEqual(offers.SelectMany(r => r.CardOptions).Select(option => option.Value)),
                "Unknown enemy creation count hid known reward cards or lost known faces on " + version);
            Require(version == "0.111.0" ? projected.Any(g => g.Kind == "UiText:operation.pending.cardRewardEnchantment") :
                offers.All(r => r.IsKnown) && projected.All(g => g.Kind == null),
                "Wing Charm enchantment uncertainty followed the wrong stream on " + version);
        }
        // Both sides of the only conditional healing threshold and materially
        // different budget deductions must leave every displayed identity equal.
        foreach (int hp in new[] { 1, 80 })
        foreach (int deduction in new[] { 0, 137 })
        {
            var explicitIndependent = PredictorOperation.Preview(independentSnapshot with
                { Context = context with { SealOfGoldFixedDeduction = deduction } },
                [new ChooseEventOption("I_CAN_TAKE_THEM"), new ChooseEventOption("FIGHT"),
                    new ResolveCombat(NoExtraActions(independentState) with { VictoryHealth = new(hp, 80) })]);
            CheckBattleRewards(independent, explicitIndependent);
        }

        foreach (string setting in new[] { "SETTING_1", "SETTING_2", "SETTING_3" })
        {
            var dummy = Snapshot("BATTLEWORN_DUMMY", new PredictorEventOption(setting));
            var predicted = EventOperationPreview.Build(dummy, setting);
            var expectedDummy = PredictorOperation.Preview(dummy,
                [new ChooseEventOption(setting), new ResolveCombat(NoExtraActions(state), false)]);
            CheckBattleRewards(predicted, expectedDummy);
            var unknown = dummy with { State = independentState, Context = independentSnapshot.Context };
            var knownPrizes = EventOperationPreview.Build(unknown, setting);
            if (setting == "SETTING_2")
            {
                var meatOnly = unknown with { State = unknown.State with
                    { Relics = unknown.State.Relics.Where(r => r.Key.Entry == "MEAT_ON_THE_BONE").ToImmutableArray() } };
                var hover = EventOperationPreview.Build(meatOnly, setting);
                var dummyTargets = Rows(hover).Where(row => row.Action == OperationPreviewAction.UpgradeCard)
                    .SelectMany(row => row.Cards).ToArray();
                Require(hover.Faults.IsEmpty && dummyTargets.Select(card => card.Id).Distinct().Count() == 2 && dummyTargets.Length == 2,
                    "Meat on the Bone must leave both dummy upgrade targets visible before victory HP is known");
                foreach (int hp in new[] { 40, 41 })
                {
                    var victory = PredictorOperation.Preview(meatOnly, [new ChooseEventOption(setting),
                        new ResolveCombat(NoExtraActions(meatOnly.State) with { VictoryHealth = new(hp, 80) }, false)]);
                    Require(dummyTargets.Select(card => card.Id).SequenceEqual(victory.Effects
                        .Where(effect => effect.Action == "BattlewornDummyUpgrade").SelectMany(effect => effect.Targets)),
                        "Dummy hover targets differ from victory on either side of the healing threshold");
                }
                Console.WriteLine($"DUMMY_MEAT_ON_THE_BONE setting=2 victoryHP=40/80,41/80 upgrades={string.Join(",", dummyTargets.Select(c => $"{c.Key.Entry}#{c.Id}"))} PASS");
            }
            foreach (var (hp, deduction) in new[] { (1, 137), (80, 0) })
            {
                var explicitPrizes = PredictorOperation.Preview(unknown with
                    { Context = context with { SealOfGoldFixedDeduction = deduction } },
                    [new ChooseEventOption(setting), new ResolveCombat(NoExtraActions(independentState) with
                        { VictoryHealth = new(hp, 80) }, false)]);
                CheckBattleRewards(knownPrizes, explicitPrizes);
                if (setting == "SETTING_2") Require(Rows(knownPrizes).Where(row => row.Action == OperationPreviewAction.UpgradeCard)
                    .SelectMany(row => row.Cards).Select(card => card.Id).SequenceEqual(explicitPrizes.Effects
                        .Where(effect => effect.Action == "BattlewornDummyUpgrade").SelectMany(effect => effect.Targets)),
                    "Unrelated victory health or Seal budget erased dummy upgrades");
            }
            if (setting == "SETTING_2") Require(Rows(predicted).Where(r => r.Action == OperationPreviewAction.UpgradeCard)
                .SelectMany(r => r.Cards).Select(c => c.Id).SequenceEqual(expectedDummy.Effects
                    .Where(e => e.Action == "BattlewornDummyUpgrade").SelectMany(e => e.Targets)),
                "Dummy defeated branch upgrade targets missing");
        }
        Console.WriteLine("OPERATION_EVENT_PROJECTION grids + Tinker children + Tablet sequence + Bridge alternatives + stable-context Dense/Punch/Dummy exact rewards PASS");
    }
}
