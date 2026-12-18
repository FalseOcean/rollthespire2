using System.Collections.Immutable;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Core.PredictorRuntime;

// Each continuation replays explicit inputs on the same detached snapshot.
// Combat rerolls keep the hovered offer last; legacy sequences retain their
// established semantics for other reward sources.
internal static partial class RewardSequenceForecast
{
    internal static OperationForecast BuildReroll(PredictorOperationSnapshot snapshot,
        PredictorOperationResult before,PredictorReward current,PredictorOperationResult firstResult,
        ModelKey source,CancellationToken token=default)
    {
        var worker = new Worker(snapshot);
        return worker.Finish(worker.BuildReroll(snapshot,before,current,firstResult,source,token)) with {Activity=OperationForecastActivity.Reroll};
    }
    internal static OperationForecast BuildSacrifice(PredictorOperationSnapshot snapshot,
        PredictorOperationResult before,PredictorReward current,PredictorOperationResult firstResult,
        PredictorRelic wing,CancellationToken token=default)
    {
        var worker = new Worker(snapshot);
        return worker.Finish(worker.BuildSacrifice(snapshot,before,current,firstResult,wing,token)) with {Activity=OperationForecastActivity.Sacrifice};
    }

    private sealed partial class Worker(PredictorOperationSnapshot captured)
    {
        private readonly OperationForecastExecution execution = new(captured);
        internal OperationForecast Finish(OperationForecast result) => result with
        { Fingerprint=captured.Fingerprint, Evaluations=result.Evaluations.AddRange(execution.Evaluations) };


        internal OperationForecast BuildReroll(PredictorOperationSnapshot snapshot,
            PredictorOperationResult before, PredictorReward current, PredictorOperationResult firstResult,
            ModelKey source, CancellationToken token = default)
        {
            var first = firstResult.Rewards.Single(r => r.Id == current.Id);
            var groups = ImmutableArray.CreateBuilder<OperationOutcomeChoices>();
            groups.Add(CardGroup(first, 1));
            var faults = ImmutableArray.CreateBuilder<OperationForecastFault>();
            ImmutableArray<PredictorInput> inputs = [new RerollCardReward(current.Id)];
            string? label = null;
            bool truncated = false;
            try
            {
                token.ThrowIfCancellationRequested();
                var available = before.Rewards.Where(CanReroll).ToImmutableArray();
                bool byPosition = available.Any(reward => reward.RerollRecipe?.RerollCursor != null);
                if (!byPosition && source == Driftwood && snapshot.Scene is PredictorOperationRewardsScene { CombatKind: not null } combat &&
                    CombatRerollIcon(snapshot, combat.CombatKind.Value, current) is { } targetIcon)
                {
                    if (current.RerollRecipe?.BlitzUpgradeCount == null || !NeedsBlitzPositions(snapshot, combat.CombatKind.Value, available))
                        return BuildCombatRerolls(snapshot, before, current, firstResult, source, targetIcon, token);
                    byPosition = true;
                }
                if (byPosition || snapshot.Scene is PredictorOperationEventScene { Event.Entry: "COLORFUL_PHILOSOPHERS" })
                {
                    label = "RewardRerollOrdinal";
                    if (source == Driftwood) groups[0] = groups[0] with { IconPaths = [new([[Driftwood]])] };
                    truncated = BuildPositionRerolls(before, current, available, groups, faults, source == Driftwood, byPosition, token);
                }
                else
                {
                    foreach (var missing in available.Where(r => r.RerollRecipe == null))
                        faults.Add(new("RewardRerollRecipeComparison:" + missing.Id, [],
                            new NotImplementedException("PredictorCardRewardRerollRecipeMissing")));
                    var matching = available.Where(r => SameRecipe(snapshot, current, r)).ToImmutableArray();
                    if (matching.Length != available.Length) label = "RewardRerollSameRecipe";
                    var result = firstResult;
                    foreach (var candidate in matching.Where(r => r.Id != current.Id))
                    {
                        token.ThrowIfCancellationRequested();
                        if (snapshot.Scene is PredictorOperationRewardsScene { CombatKind: not null } &&
                            groups.Count >= CombatRerollDisplayLimit)
                        { truncated = true; break; }
                        // Only this captured reward set participates. Never enter
                        // another obtain's rewards after a parent has completed.
                        if (!result.Rewards.Any(r => r.Id == candidate.Id && CanReroll(r))) continue;
                        inputs = inputs.Add(new ExitCardSelection()).Add(new EnterCardSelection(candidate.Id))
                            .Add(new RerollCardReward(candidate.Id));
                        result = RequireAccepted(execution.Evaluate(inputs, token), "RewardRerollSequence");
                        groups.Add(CardGroup(result.Rewards.Single(r => r.Id == candidate.Id), groups.Count + 1));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                faults.Add(new("RewardRerollSequence", inputs, ex));
            }
            // Retain the established one-off card presentation when no future
            // operation exists. Sequence labels belong to actual multi-step views.
            if (groups.Count == 1)
            {
                groups[0] = groups[0] with { Kind = null };
                label = null;
            }
            var section = new OperationOutcomeSource(source, [], groups.ToImmutable()) { Kind = label };
            return new(source, [], [], false, [new([], [section], [], 1, faults.Count == 0 && !truncated)], [])
            { OptionKey = "REROLL", Faults = faults.ToImmutable() };
        }

        // The caller keeps the existing first sacrifice's complete projection
        // (including its upgrades and optional Orrery restock). This adds only
        // subsequent relic identities and the currently visible Wing progress.
        internal OperationForecast BuildSacrifice(PredictorOperationSnapshot snapshot,
            PredictorOperationResult before, PredictorReward current, PredictorOperationResult firstResult,
            PredictorRelic wing, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var sections = ImmutableArray.CreateBuilder<OperationOutcomeSource>();
            var faults = ImmutableArray.CreateBuilder<OperationForecastFault>();
            ImmutableArray<PredictorInput> inputs = [new SacrificeCardReward(current.Id, wing.Id)];
            var result = firstResult;
            int step = 1;
            try
            {
                foreach (var candidate in before.Rewards.Where(r => r.Id != current.Id &&
                             r.Kind == PredictorRewardKind.Card && r.Status == PredictorRewardStatus.Open))
                {
                    token.ThrowIfCancellationRequested();
                    // Linked siblings may have retired; the last sacrifice can
                    // already have returned to the shop or to an outer reward set.
                    if (!result.Rewards.Any(r => r.Id == candidate.Id && r.Status == PredictorRewardStatus.Open)) continue;
                    if (result.Waiting.Phase != PredictorPhase.Rewards)
                        throw new InvalidOperationException("RewardSacrificeSequencePending:" + result.Waiting.Phase);
                    var previous = result;
                    inputs = inputs.Add(new EnterCardSelection(candidate.Id)).Add(new SacrificeCardReward(candidate.Id, wing.Id));
                    result = RequireAccepted(execution.Evaluate(inputs, token), "RewardSacrificeSequence");
                    step++;
                    var obtained = result.State.Relics.FirstOrDefault(r => !previous.State.Relics.Any(old => old.Id == r.Id));
                    if (obtained != null)
                        sections.Add(new(wing.Key, [new(OperationOutcomeAction.ObtainRelic, [obtained.Key], [], false)], [])
                        { Kind = "RewardSacrificeStep:" + step });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (ex is OperationForecastInterrupted stopped)
                    foreach (var section in stopped.Sections.Where(section => section.Source == wing.Key))
                        sections.Add(section with { Kind = "RewardSacrificeStep:" + (step + 1) });
                faults.Add(new("RewardSacrificeSequence", inputs, ex));
            }
            return new(wing.Key, [], [], false,
                sections.Count == 0 ? [] : [new([], sections.ToImmutable(), [], 1, faults.Count == 0)], [])
            { OptionKey = "SACRIFICE", Faults = faults.ToImmutable(),
                Notices = ["RewardSacrificeProgress:" + wing.RewardsSacrificed % 2] };
        }

        private bool CanReroll(PredictorReward reward) => reward.Kind == PredictorRewardKind.Card &&
            reward.Status == PredictorRewardStatus.Open && reward.CanReroll;

        private OperationOutcomeChoices CardGroup(PredictorReward reward, int step) =>
            new(reward.Id, reward.Cards, 1, 1, reward.CanSkip, false)
            { Kind = "RewardRerollStep:" + step, SequenceOrdinal = step };

        private PredictorOperationResult RequireAccepted(PredictorOperationResult result, string stage) =>
            result.Disposition == PredictorInputResult.Accepted ? result :
                throw new InvalidOperationException(stage + ":" + result.Disposition + ":" + result.Waiting.Phase);

        private bool SameRecipe(PredictorOperationSnapshot snapshot, PredictorReward left, PredictorReward right)
        {
            if (left.RerollIsCardReward != right.RerollIsCardReward) return false;
            if (left.RerollRecipe is not { } a || right.RerollRecipe is not { } b) return false;
            // Blitz's late upgrades are already captured in the plan. Only
            // Candy's active Power insertion still needs the combat flag here.
            a = EffectiveCombatFlag(snapshot, a, left.RerollIsCardReward);
            b = EffectiveCombatFlag(snapshot, b, right.RerollIsCardReward);
            return SamePlan(a, b);
        }

        private PredictorRewardPlan EffectiveCombatFlag(PredictorOperationSnapshot snapshot,
            PredictorRewardPlan plan, bool isCardReward)
        {
            if (!plan.IsFromCombat) return plan;
            bool candy = isCardReward && plan.EncounterSource && snapshot.State.Relics.Any(r => !r.Melted &&
                r.Key.Entry == "LASTING_CANDY" && r.CombatRewardsSeen % 2 == 1);
            if (candy)
            {
                var resolved = plan;
                candy = PredictorRewardGeneration.ResolveCardPool(snapshot.Context, snapshot.State, ref resolved, isCardReward)
                    .Any(c => c.CardType == EffectCardType.Power);
            }
            return candy ? plan : plan with { IsFromCombat = false };
        }

        private bool SamePlan(PredictorRewardPlan? a, PredictorRewardPlan? b)
        {
            if (a == null || b == null) return a == b;
            // Record equality alone compares ImmutableArray backing storage. Keep
            // ordered pool identity and every other authored recipe field instead.
            return SameKeys(a.CardPoolOverride, b.CardPoolOverride) && SameKeys(a.PrefilledCardKeys, b.PrefilledCardKeys) &&
                SamePlan(a.ManualRerollRecipe, b.ManualRerollRecipe) &&
                (a with { CardPoolOverride = default, PrefilledCardKeys = default, ManualRerollRecipe = null }) ==
                (b with { CardPoolOverride = default, PrefilledCardKeys = default, ManualRerollRecipe = null });
        }

        private bool SameKeys(ImmutableArray<ModelKey> a, ImmutableArray<ModelKey> b) =>
            a.IsDefault == b.IsDefault && (a.IsDefault || a.SequenceEqual(b));

        private bool BuildPositionRerolls(PredictorOperationResult before, PredictorReward target,
            ImmutableArray<PredictorReward> available, ImmutableArray<OperationOutcomeChoices>.Builder groups,
            ImmutableArray<OperationForecastFault>.Builder faults, bool showIcons, bool nameEveryPath, CancellationToken token)
        {
            var others = available.Where(r => r.Id != target.Id && r.RerollRecipe != null).ToImmutableArray();
            var missing = available.Where(r => r.Id != target.Id && r.RerollRecipe == null).ToArray();
            foreach (var reward in missing)
                faults.Add(new("RewardRerollRecipeComparison:" + reward.Id, [], new NotImplementedException("PredictorCardRewardRerollRecipeMissing")));
            var shown = before.Rewards.Where(r => r.Kind == PredictorRewardKind.Card &&
                r.Status == PredictorRewardStatus.Open).Select(r => r.Id).ToList();
            // Philosophers has three offers. Combat can have more. Keep
            // explicit orders bounded by the same whole-depth display limit.
            for (int length = 1; length <= others.Length; length++)
            {
                var alternatives = new List<ImmutableArray<PredictorCard>>();
                var orders = new List<string>();
                bool incomplete = missing.Length != 0;
                foreach (var prefix in Prefixes(others, length))
                {
                    ImmutableArray<PredictorInput> path = [new ExitCardSelection()];
                    try
                    {
                        foreach (var previous in prefix)
                            path = path.Add(new EnterCardSelection(previous.Id)).Add(new RerollCardReward(previous.Id))
                                .Add(new ExitCardSelection());
                        path = path.Add(new EnterCardSelection(target.Id)).Add(new RerollCardReward(target.Id));
                        var result = RequireAccepted(execution.Evaluate(path, token), "RewardRerollOrdinal");
                        alternatives.Add(result.Rewards.Single(r => r.Id == target.Id).Cards);
                        orders.Add(string.Join(" → ", prefix.Select(r => shown.IndexOf(r.Id) + 1)));
                        if (nameEveryPath && groups.Count + alternatives.Count > CombatRerollDisplayLimit) return true;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        faults.Add(new("RewardRerollOrdinal:" + (length + 1), path, ex));
                        incomplete = true;
                    }
                }
                if (alternatives.Count == 0) continue;
                var cards = alternatives[0];
                if (nameEveryPath || incomplete || alternatives.Any(other => other.Length != cards.Length ||
                    !other.Zip(cards).All(pair => pair.First.Key == pair.Second.Key &&
                        pair.First.UpgradeLevel == pair.Second.UpgradeLevel)))
                {
                    for (int pathIndex = 0; pathIndex < alternatives.Count; pathIndex++)
                        groups.Add(new(target.Id, alternatives[pathIndex], 1, 1, target.CanSkip, false)
                        { Kind = "RewardRerollAfter:" + orders[pathIndex], SequenceOrdinal = length + 1 });
                    continue;
                }
                bool sameCompleteResult = alternatives.All(other => SameDisplayedCards(cards, other));
                for (int slot = 0; slot < cards.Length; slot++)
                {
                    var first = cards[slot];
                    if (alternatives.Any(other => other[slot].Enchantment != first.Enchantment ||
                            other[slot].EnchantmentAmount != first.EnchantmentAmount))
                        cards = cards.SetItem(slot, first with { Enchantment = null, EnchantmentAmount = 0 });
                }
                groups.Add(new(target.Id, cards, 1, 1, target.CanSkip, false)
                    { Kind = "RewardRerollStep:" + (length + 1), SequenceOrdinal = length + 1,
                        IconPaths = showIcons && sameCompleteResult
                            ? [new(Enumerable.Repeat(ImmutableArray.Create(Driftwood), length + 1).ToImmutableArray())] : [] });
            }
            return false;
        }

        private IEnumerable<ImmutableArray<PredictorReward>> Prefixes(ImmutableArray<PredictorReward> rewards, int length)
        {
            foreach (var reward in rewards)
            {
                if (length == 1) yield return [reward];
                else
                    foreach (var tail in Prefixes(rewards.Remove(reward), length - 1))
                        yield return tail.Insert(0, reward);
            }
        }
    }
}
