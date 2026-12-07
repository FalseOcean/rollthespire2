using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.PredictorRuntime;

// Explicit requested obligations, frozen by the consumer before computation.
// No live settings or another mod's state is consulted by these forecasts.
internal sealed record OperationSurfaceForecastScope(bool IncludeOriginEffect = true, bool IncludeBasicRestock = true,
    bool IncludeRewardAlternative = true, bool IncludeCardTransforms = true,
    bool IncludeRewardSequence = true, bool IncludeSacrificeProgress = true,
    bool IncludeConditionalRestock = true, bool IncludeRestockWhetstone = true,
    bool IncludeObtainContinuation = true)
{
    internal static readonly OperationSurfaceForecastScope All = new();
    internal bool AnyRestock => IncludeBasicRestock || IncludeConditionalRestock || IncludeRestockWhetstone;
}

// Settles explicit operations and their bounded continuations from one captured
// offer. Keeps child facts and originating faults independent of presentation.
internal static class SurfaceOperationForecast
{
    // Normal merchant inventory has no open card reward. Reward modifiers
    // still matter on reward pickup, where generated card offers can change.
    // These vanilla goods produce only public changes or a player-chosen target.
    internal static bool MayShowShopObtain(string? entry) => !IsShopDeckChoice(entry) && entry is not
        ("BELT_BUCKLE" or "LEES_WAFFLE" or "STRAWBERRY" or "PEAR" or "MANGO" or "POTION_BELT" or
         "LASTING_CANDY" or "LAVA_LAMP" or "WING_CHARM" or "FROZEN_EGG" or "MOLTEN_EGG" or "TOXIC_EGG");

    private static bool IsShopDeckChoice(string? entry) => entry is
        "DOLLYS_MIRROR" or "GNARLED_HAMMER" or "KIFUDA" or "PUNCH_DAGGER" or "ROYAL_STAMP";

    internal static OperationForecast BuildShop(PredictorOperationSnapshot snapshot,long entryId,
        CancellationToken token=default,OperationSurfaceForecastScope? demand=null)
    {
        var worker = new Worker(snapshot);
        return worker.Finish(worker.BuildShop(snapshot,entryId,token,demand)) with {Activity=OperationForecastActivity.ShopPurchase};
    }
    internal static OperationForecast BuildRest(PredictorOperationSnapshot snapshot,PredictorRestAction action,
        CancellationToken token=default,OperationSurfaceForecastScope? demand=null)
    {
        var worker = new Worker(snapshot);
        return worker.Finish(worker.BuildRest(snapshot,action,token,demand)) with {Activity=OperationForecastActivity.RestAction,RestAction=action};
    }
    internal static OperationForecast BuildPassiveDig(ModelKey relic, Exception? obtainIssue = null)
    {
        var source = new ModelKey("RELIC", "SHOVEL");
        var result = RelicIdentity(source, relic);
        return new(source, [], [], false, [new([], [result], [], 1, obtainIssue == null) { Faulted = obtainIssue != null }], [])
        { Activity = OperationForecastActivity.RestAction, RestAction = PredictorRestAction.Dig,
            Faults = obtainIssue == null ? [] : [new("DigObtainCapture", [new SelectRestAction(PredictorRestAction.Dig)], obtainIssue)] };
    }

    private static OperationOutcomeSource RelicIdentity(ModelKey source, ModelKey relic,
        OperationOutcomeCategory? category = null, string? featureId = null) =>
        new(source, [new(OperationOutcomeAction.ObtainRelic, [relic], [], false)], [])
        { Category = category, FeatureId = featureId };

    internal static OperationForecast BuildRewardAlternative(PredictorOperationSnapshot snapshot,long rewardId,
        string optionId,long? wingId,CancellationToken token=default,OperationSurfaceForecastScope? demand=null)
    {
        var worker = new Worker(snapshot);
        demand ??= OperationSurfaceForecastScope.All;
        var wing = optionId == "SACRIFICE" && wingId.HasValue
            ? snapshot.State.Relics.FirstOrDefault(r => r.Id == wingId && !r.Melted && r.Key.Entry == "PAELS_WING") : null;
        OperationForecast preview;
        try { preview = worker.BuildRewardAlternative(snapshot,rewardId,optionId,wingId,token,demand); }
        catch (Exception ex) when (wing != null && ex is not OperationCanceledException)
        {
            preview = OperationKnownResults.Failure(wing.Key, [new SacrificeCardReward(rewardId, wing.Id)], ex, "RewardSacrifice");
            preview = preview with { Branches = preview.Branches.Select(branch => branch with
            {
                Sections = branch.Sections.Where(section => section.Source == wing.Key
                    ? demand.IncludeRewardAlternative || demand.IncludeRewardSequence : demand.IncludeOriginEffect)
                    .Select(section => section.Source == wing.Key ? section with
                    {
                        Category = OperationOutcomeCategory.RewardSacrifice,
                        FeatureId = demand.IncludeRewardSequence ? "extra:sacrifice-sequence" : "reward:sacrifice"
                    } : section).ToImmutableArray()
            }).ToImmutableArray() };
        }
        if (wing != null && demand.IncludeSacrificeProgress)
            preview = preview with { Notices = preview.Notices.Add("RewardSacrificeProgress:" + wing.RewardsSacrificed % 2) };
        return worker.Finish(preview) with { OptionKey = optionId,
            Activity = optionId == "REROLL" ? OperationForecastActivity.Reroll : OperationForecastActivity.Sacrifice };
    }

    private sealed class Worker(PredictorOperationSnapshot captured)
    {
        private readonly OperationForecastExecution execution = new(captured);
        internal OperationForecast Finish(OperationForecast result) => result with
        { Fingerprint=captured.Fingerprint, Evaluations=result.Evaluations.AddRange(execution.Evaluations) };

        private readonly ModelKey Courier = new("RELIC", "THE_COURIER");
        private readonly ModelKey Whetstone = new("RELIC", "WHETSTONE");

        internal OperationForecast BuildShop(PredictorOperationSnapshot snapshot, long entryId,
            CancellationToken token = default, OperationSurfaceForecastScope? demand = null)
        {
            demand ??= OperationSurfaceForecastScope.All;
            if (snapshot.Scene is not PredictorOperationShopScene scene)
                throw new ArgumentException("ShopPreviewRequiresCurrentInventory", nameof(snapshot));
            var entry = scene.Entries.SingleOrDefault(e => e.Id == entryId)
                ?? throw new ArgumentException("ShopPreviewEntryMissing", nameof(entryId));
            var source = entry.Key ?? default;
            if (entry.Kind == PredictorShopEntryKind.CardRemoval) return Empty(source);
            bool projectOrigin = entry.Kind == PredictorShopEntryKind.Relic && MayShowShopObtain(source.Entry) &&
                WantsRelicProjection(source, demand);
            bool wantsRestock = scene.IsMerchantRoom &&
                (demand.IncludeBasicRestock || demand.IncludeRestockWhetstone && entry.Kind == PredictorShopEntryKind.Relic) &&
                (source == Courier || snapshot.State.Relics.Any(r => !r.Melted && r.Key == Courier));
            bool drink = entry.Kind == PredictorShopEntryKind.Potion && demand.IncludeOriginEffect &&
                PotionOperationForecast.SupportsShopUse(source);
            if (drink) return ShopPotion(snapshot, scene, entry, source, wantsRestock, token, demand);
            if (!projectOrigin && !wantsRestock) return Empty(source);
            ImmutableArray<PredictorInput> inputs = [new BuyShopEntry(entryId, scene.Revision)];
            PredictorOperationResult result;
            try { result = execution.Evaluate(inputs, token); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                var partial = OperationKnownResults.Failure(projectOrigin ? source : Courier, inputs, error, "ShopPurchase");
                return partial with { PurchasedEntryKind = entry.Kind, Branches = partial.Branches.Select(branch => branch with
                { Sections = branch.Sections.Where(section => section.Source == Courier ? wantsRestock : projectOrigin).ToImmutableArray() }).ToImmutableArray() };
            }
            if (result.Disposition != PredictorInputResult.Accepted)
            {
                // An invalid purchase is not necessarily missing input. Use the
                // model's actual quoted offer (including discounts), not base cost.
                var offer = result.ShopOffers.SingleOrDefault(item => item.EntryId == entryId);
                return Empty(projectOrigin ? source : Courier) with { Notices = [offer is { Stocked: true, Affordable: false }
                    ? "Purchase:InsufficientGold" : "Purchase:" + result.Disposition] };
            }

            bool courier = wantsRestock && result.State.Relics.Any(r => !r.Melted && r.Key == Courier);
            var preview = projectOrigin
                ? RelicOperationForecast.Build(snapshot, inputs, source, token, demand.IncludeObtainContinuation) : Empty(source);
            // Preserve the purchased offer's kind separately from child relic facts.
            preview = preview with { PurchasedEntryKind = entry.Kind };
            if (!courier) return preview;
            if (entry.Kind == PredictorShopEntryKind.Relic && IsShopDeckChoice(source.Entry) &&
                result.Waiting.Phase == PredictorPhase.ObtainDeckCards)
            {
                try
                {
                    var replacement = PredictorRun.PreviewRelicRefill(snapshot, scene, result, entryId);
                    return AppendShopRestock(snapshot, inputs, preview, result, entryId, token,
                        deckChoice: result.Waiting.Selection, demand: demand, observedOffer: replacement);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                { return KeepInterruptedRestock(preview, error, inputs, "CourierDeckChoiceRestock", demand); }
            }
            if (source.Entry is "ORRERY" or "CAULDRON" && result.Waiting.Phase == PredictorPhase.Rewards)
            {
                // Ordinary taking/skipping leaves the replacement unchanged.
                // Cauldron's potions are already populated; vanilla procurement
                // only changes potion inventory (Belt Buckle's hook is combat-only).
                // This does not assume using a potion before finishing the purchase.
                bool reroll = result.Rewards.Any(reward => reward.Kind == PredictorRewardKind.Card &&
                    reward.Status == PredictorRewardStatus.Open && reward.CanReroll);
                bool sacrifice = source.Entry == "ORRERY" && result.State.Relics.Any(relic => !relic.Melted && relic.Key.Entry == "PAELS_WING");
                string? label = reroll && sacrifice ? "OrreryPurchaseRestockNoAlternatives" :
                    reroll ? "OrreryPurchaseRestockNoReroll" : sacrifice ? "OrreryPurchaseRestockNoSacrifice" : null;
                var continuation = inputs.Add(new LeaveRewards());
                try
                {
                    var settled = execution.Evaluate(continuation, token);
                    if (settled.Disposition != PredictorInputResult.Accepted || settled.Waiting.Phase != PredictorPhase.Shop)
                        throw new InvalidOperationException("CourierPurchaseContinuation:" + source.Entry + ":" + settled.Disposition + ":" + settled.Waiting.Phase);
                    return AppendShopRestock(snapshot, continuation, preview, settled, entryId, token, label,
                        source.Entry == "ORRERY" ? "WhetstoneAfterSkippingCardRewards" : null, demand: demand);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return KeepInterruptedRestock(preview, ex, continuation, "CourierPurchaseRestock:" + source.Entry, demand, label);
                }
            }
            // A relic transaction owns post-obtain restock. A paused child still
            // exposes the purchased slot; that public item is not its replacement.
            if (result.Waiting.Phase != PredictorPhase.Shop)
                return preview with { PendingReasons = preview.PendingReasons.Add(
                    "CourierRestockAwaitingPlayerChoice:" + result.Waiting.Phase) };
            return AppendShopRestock(snapshot, inputs, preview, result, entryId, token, demand: demand);
        }

        private OperationForecast ShopPotion(PredictorOperationSnapshot snapshot, PredictorOperationShopScene scene,
            PredictorShopEntry entry, ModelKey source, bool wantsRestock, CancellationToken token, OperationSurfaceForecastScope demand)
        {
            var offer = execution.Evaluate([], token).ShopOffers.Single(item => item.EntryId == entry.Id);
            var preview = Empty(source) with { PurchasedEntryKind = entry.Kind };
            if (!offer.Selectable) return preview with
                { Notices = offer.Stocked && !offer.Affordable ? ["Purchase:InsufficientGold"] : [] };
            if (PredictorSettlementEffects.Has(snapshot.State, "SOZU"))
                return preview with { Notices = ["PotionAcquisitionBlocked"] };
            if (snapshot.State.PotionSlots.Length == 0)
                return preview with { Notices = ["Purchase:TooFull"] };
            try { preview = PotionOperationForecast.ShopUse(snapshot, source, token) with { PurchasedEntryKind = entry.Kind }; }
            catch (Exception error) when (error is not OperationCanceledException)
            { preview = preview with { Faults = [new("ShopPotionUse", [], error)] }; }

            // A full belt can still establish the drink after discarding one bottle.
            // Restock belongs to a successful purchase from the current inventory.
            if (!wantsRestock || snapshot.State.PotionSlots.All(slot => slot != null)) return preview;
            ImmutableArray<PredictorInput> inputs = [new BuyShopEntry(entry.Id, scene.Revision)];
            try
            {
                var bought = execution.Evaluate(inputs, token);
                if (bought.Disposition == PredictorInputResult.Accepted)
                    return AppendShopRestock(snapshot, inputs, preview, bought, entry.Id, token, demand: demand);
                return preview with { Notices = preview.Notices.Add("Purchase:" + bought.Disposition) };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            { return KeepInterruptedRestock(preview, error, inputs, "CourierPotionRestock", demand); }
        }

        private OperationForecast AppendShopRestock(PredictorOperationSnapshot snapshot, ImmutableArray<PredictorInput> inputs,
            OperationForecast preview, PredictorOperationResult result, long entryId,
            CancellationToken token, string? label = null, string? whetstoneKind = null, PredictorSelection? deckChoice = null,
            bool showPrice = true, OperationSurfaceForecastScope? demand = null, bool isConditional = false,
            PredictorShopOffer? observedOffer = null)
        {
            demand ??= OperationSurfaceForecastScope.All;
            if (!demand.AnyRestock) return preview;
            var replacement = observedOffer ?? result.ShopOffers.SingleOrDefault(o => o.EntryId == entryId);
            if (replacement is not { Stocked: true, Key: not null })
                throw new InvalidOperationException("CourierRestockOfferMissing");
            // Even when RF owns a simple replacement, its identity must be settled
            // once to discover a Whetstone supplement. Conditional replacements
            // also retain the offer as the context for their explicit premise.
            bool whetstone = demand.IncludeRestockWhetstone && replacement.Key == Whetstone;
            if (RestockFeature(whetstone, isConditional, demand) is not { } feature) return preview;
            var row = replacement.Card is { } card
                ? new OperationOutcome(OperationOutcomeAction.Restock, [], [card], false)
                : new OperationOutcome(OperationOutcomeAction.Restock, [replacement.Key.Value], [], false);
            row = row with { Price = showPrice ? replacement.Cost : null };
            var section = new OperationOutcomeSource(Courier, [row], [])
            {
                Kind = label, Category = OperationOutcomeCategory.ShopRestock,
                FeatureId = feature
            };
            bool hasOriginEffect = !preview.ContainedRelics.IsEmpty || !preview.CurseCandidates.IsEmpty ||
                preview.Notices.Any(value => value.StartsWith("RewardSacrificeProgress:", StringComparison.Ordinal)) ||
                preview.Branches.Any(branch => branch.Sections.Any(effect => !effect.Rows.IsEmpty || !effect.CardGroups.IsEmpty));
            var purchaseSource = preview.Source;
            preview = Append(preview with { Source = hasOriginEffect ? purchaseSource : Courier }, section);
            if (!whetstone) return preview;
            var effectInputs = inputs;
            try
            {
                var outcomes = new List<ImmutableArray<PredictorCard>>();
                bool incomplete = false;
                if (deckChoice != null)
                {
                    // Modern Whetstone sorts equal card names by enchantment.
                    // A multi-target enchant can change the upgrade result even
                    // when every singleton appeared to give the same cards.
                    bool pickOne = deckChoice.MinimumCardCount == 1 && deckChoice.MaximumCardCount == 1;
                    var choices = pickOne
                        ? deckChoice.CandidateCardIds.Select(id => ImmutableArray.Create(id))
                        : RelicOperationForecast.Combinations(deckChoice.CandidateCardIds,
                            deckChoice.MinimumCardCount, deckChoice.MaximumCardCount);
                    int examined = 0;
                    foreach (var ids in choices)
                    {
                        if (!pickOne && examined++ >= RelicOperationForecast.MaximumEvaluations)
                        {
                            incomplete = true;
                            break;
                        }
                        effectInputs = inputs.Add(new ChooseObtainDeckCards(ids));
                        try
                        {
                            var settled = execution.Evaluate(effectInputs, token);
                            if (settled.Disposition != PredictorInputResult.Accepted || settled.Waiting.Phase != PredictorPhase.Shop)
                                throw new InvalidOperationException("CourierWhetstoneContinuation:" + purchaseSource.Entry + ":" + settled.Disposition);
                            outcomes.Add(WhetstoneTargets(snapshot, settled, token));
                        }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            incomplete = true;
                            preview = preview with { Faults = preview.Faults.Add(new("CourierWhetstoneChoice", effectInputs, error)) };
                        }
                    }
                }
                else outcomes.Add(WhetstoneTargets(snapshot, result, token));
                bool possible = incomplete || outcomes.Skip(1).Any(cards => !cards.SequenceEqual(outcomes[0]));
                if (possible) whetstoneKind = purchaseSource.Entry == "DOLLYS_MIRROR"
                    ? "WhetstoneAfterMirrorChoice" : "WhetstoneAfterEnchantChoice";
                var targets = outcomes.SelectMany(cards => cards).Distinct().ToImmutableArray();
                var effect = new OperationOutcomeSource(Whetstone,
                    targets.IsEmpty ? [] : [new(OperationOutcomeAction.UpgradeCard, [], targets, possible)], [])
                {
                    Kind = whetstoneKind, Category = OperationOutcomeCategory.ShopRestock,
                    FeatureId = "extra:restock-whetstone",
                    EmptyReason = incomplete ? "WhetstoneEnchantChoicesPending" : targets.IsEmpty ? "WhetstoneNoUpgradeTargets" :
                        outcomes.Any(cards => cards.IsEmpty) ? "WhetstonePossibleNoUpgradeTargets" : null
                };
                return Append(preview, effect);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return preview with { Faults = preview.Faults.Add(new("CourierWhetstoneEffect", effectInputs, ex)) };
            }
        }

        private static string? RestockFeature(bool whetstone, bool conditional, OperationSurfaceForecastScope demand)
        {
            if (conditional && demand.IncludeConditionalRestock) return "extra:conditional-restock";
            if (!conditional && demand.IncludeBasicRestock) return "shop:restock";
            return whetstone && demand.IncludeRestockWhetstone ? "extra:restock-whetstone" : null;
        }

        private OperationForecast KeepInterruptedRestock(OperationForecast preview, Exception error,
            ImmutableArray<PredictorInput> inputs, string stage, OperationSurfaceForecastScope demand,
            string? label = null, bool conditional = false)
        {
            if (error is OperationForecastInterrupted interrupted)
                foreach (var section in interrupted.Sections.Where(section => section.Category == OperationOutcomeCategory.ShopRestock))
                {
                    bool whetstone = section.Rows.Any(row => row.Models.Contains(Whetstone));
                    if (RestockFeature(whetstone, conditional, demand) is not { } feature) continue;
                    if (preview.Branches.All(branch => branch.Sections.IsEmpty) && preview.ContainedRelics.IsEmpty &&
                        preview.CurseCandidates.IsEmpty && preview.Notices.IsEmpty) preview = preview with { Source = Courier };
                    preview = Append(preview, section with { Kind = label, FeatureId = feature, Rows = conditional
                        ? section.Rows.Select(row => row with { Price = null }).ToImmutableArray() : section.Rows });
                }
            return preview with { Faults = preview.Faults.Add(new(stage, inputs, error)), Branches = preview.Branches
                .Select(branch => branch with { FullyEnumerated = false, Faulted = true }).ToImmutableArray() };
        }

        private ImmutableArray<PredictorCard> WhetstoneTargets(PredictorOperationSnapshot original,
            PredictorOperationResult settled, CancellationToken token)
        {
            // This is explicitly the effect *if obtained*, irrespective of whether
            // a second purchase is affordable. Restore the final detached state and
            // obtain the offered relic through the existing pure operation handler.
            // An already-open treasure offer adds no room generation or shop reroll.
            long id = settled.State.NextInstanceId;
            var hypothetical = original with
            {
                State = settled.State with { NextInstanceId = id + 1 },
                CurrentHp = settled.CurrentHp, MaximumHp = settled.MaximumHp,
                Scene = new PredictorOperationTreasureScene(new(id, Whetstone, settled.State.Position.Floor), true, true),
                SelectedCardIds = []
            };
            var obtained = execution.Evaluate(hypothetical, [new TakeTreasureRelic(id)], token,
                "IfOfferedWhetstoneObtained;CurrentPurchaseSettled");
            if (obtained.Disposition != PredictorInputResult.Accepted)
                throw new InvalidOperationException("CourierWhetstoneObtain:" + obtained.Disposition);
            return obtained.RandomUpgrades.Where(upgrade => upgrade.Source == Whetstone)
                .SelectMany(upgrade => upgrade.After).ToImmutableArray();
        }

        internal OperationForecast BuildRest(PredictorOperationSnapshot snapshot, PredictorRestAction action,
            CancellationToken token = default, OperationSurfaceForecastScope? demand = null)
        {
            demand ??= OperationSurfaceForecastScope.All;
            if (action is not (PredictorRestAction.Heal or PredictorRestAction.Dig))
                throw new ArgumentException("RestPreviewActionHasNoRequestedDisplay", nameof(action));
            var source = new ModelKey("RELIC", action == PredictorRestAction.Dig ? "SHOVEL" : "DREAM_CATCHER");
            if (!demand.IncludeOriginEffect && (action != PredictorRestAction.Dig || !demand.IncludeCardTransforms))
                return Empty(source);
            ImmutableArray<PredictorInput> inputs = [new SelectRestAction(action)];
            PredictorOperationResult result;
            try { result = execution.Evaluate(inputs, token); }
            catch (Exception error) when (error is not OperationCanceledException)
            { return OperationKnownResults.Failure(source, inputs, error, "RestAction"); }
            if (result.Disposition != PredictorInputResult.Accepted)
                return Empty(source) with { Notices = ["RestAction:" + result.Disposition] };
            if (action == PredictorRestAction.Dig)
                return GeneratedRelic(snapshot, inputs, source, result, token, demand, demand.IncludeOriginEffect);

            var sections = ImmutableArray.CreateBuilder<OperationOutcomeSource>();
            var potions = result.Rewards.Where(r => r.Status == PredictorRewardStatus.Open && r.Kind == PredictorRewardKind.Potion)
                .Select(r => r.Key).ToImmutableArray();
            bool mailboxAdded = false;
            foreach (var reward in result.Rewards.Where(r => r.Status == PredictorRewardStatus.Open))
            {
                if (reward.Kind == PredictorRewardKind.Card)
                    sections.Add(new(new("RELIC", "DREAM_CATCHER"), [],
                        [new(reward.Id, reward.Cards, 1, 1, reward.CanSkip, false)])
                        { FeatureId = "relic:DREAM_CATCHER" });
                else if (reward.Kind == PredictorRewardKind.Potion && !mailboxAdded)
                {
                    sections.Add(new(new("RELIC", "TINY_MAILBOX"),
                        [new(OperationOutcomeAction.GeneratePotion, potions, [], false)], [])
                        { FeatureId = "relic:TINY_MAILBOX" });
                    mailboxAdded = true;
                }
            }
            if (mailboxAdded) source = new("RELIC", "TINY_MAILBOX");
            return Empty(source) with { Branches = [new([], sections.ToImmutable(), [], 1, true)] };
        }

        internal OperationForecast BuildRewardAlternative(PredictorOperationSnapshot snapshot, long rewardId,
            string optionId, long? wingId, CancellationToken token = default, OperationSurfaceForecastScope? demand = null)
        {
            demand ??= OperationSurfaceForecastScope.All;
            bool linkedRestock = demand.IncludeConditionalRestock || demand.IncludeRestockWhetstone;
            // A reroll has no separate relic/transform projection. If neither its
            // own result nor a linked restock is requested, do not execute it.
            if (optionId == "REROLL" && !demand.IncludeRewardAlternative && !demand.IncludeRewardSequence && !linkedRestock)
                return Empty(default) with { OptionKey = optionId };
            if (!demand.IncludeRewardAlternative && !demand.IncludeRewardSequence && !demand.IncludeSacrificeProgress &&
                !demand.IncludeOriginEffect && !demand.IncludeCardTransforms && !linkedRestock)
                return Empty(default) with { OptionKey = optionId };
            if (optionId == "SACRIFICE" && wingId != null && demand.IncludeSacrificeProgress &&
                !demand.IncludeRewardAlternative && !demand.IncludeRewardSequence && !demand.IncludeOriginEffect &&
                !demand.IncludeCardTransforms && !linkedRestock)
            {
                return Empty(snapshot.State.Relics.Single(r => r.Id == wingId && !r.Melted && r.Key.Entry == "PAELS_WING").Key);
            }
            var before = execution.Evaluate(ImmutableArray<PredictorInput>.Empty, token);
            var current = before.Rewards.SingleOrDefault(r => r.Id == rewardId)
                ?? throw new ArgumentException("RewardAlternativeSourceMissing", nameof(rewardId));
            if (optionId == "REROLL")
            {
                var source = snapshot.State.Relics.FirstOrDefault(r => !r.Melted && r.Key.Entry == "DRIFTWOOD")?.Key
                    ?? current.Cards.First().Key;
                var result = execution.Evaluate([new RerollCardReward(rewardId)], token);
                if (result.Disposition != PredictorInputResult.Accepted)
                    return Empty(source) with { Notices = ["Reroll:" + result.Disposition] };
                var preview = Empty(source) with { OptionKey = optionId };
                if (demand.IncludeRewardSequence)
                    preview = WithCategory(RewardSequenceForecast.BuildReroll(snapshot, before, current, result, source, token),
                        OperationOutcomeCategory.RewardReroll, "extra:reroll-sequence");
                else if (demand.IncludeRewardAlternative)
                {
                    var reward = result.Rewards.Single(r => r.Id == rewardId);
                    var section = new OperationOutcomeSource(source, [],
                        [new(reward.Id, reward.Cards, 1, 1, reward.CanSkip, false)])
                    { Category = OperationOutcomeCategory.RewardReroll, FeatureId = "reward:reroll" };
                    preview = preview with { Branches = [new([], [section], [], 1, true)] };
                }
                return WithOrreryFinalActionRestock(snapshot, new RerollCardReward(rewardId), result, preview, token, demand);
            }
            if (optionId != "SACRIFICE" || wingId == null)
                throw new ArgumentException("RewardAlternativeNotRequested", nameof(optionId));
            var wing = snapshot.State.Relics.Single(r => r.Id == wingId && !r.Melted && r.Key.Entry == "PAELS_WING");
            ImmutableArray<PredictorInput> inputs = [new SacrificeCardReward(rewardId, wing.Id)];
            var sacrifice = execution.Evaluate(inputs, token);
            if (sacrifice.Disposition != PredictorInputResult.Accepted)
                return Empty(wing.Key) with { Notices = ["Sacrifice:" + sacrifice.Disposition] };
            var sacrificePreview = GeneratedRelic(snapshot, inputs, wing.Key, sacrifice, token, demand,
                demand.IncludeRewardAlternative || demand.IncludeRewardSequence, OperationOutcomeCategory.RewardSacrifice,
                demand.IncludeRewardSequence ? "extra:sacrifice-sequence" : "reward:sacrifice") with { OptionKey = optionId };
            if (demand.IncludeRewardSequence)
            {
                var sequence = WithCategory(RewardSequenceForecast.BuildSacrifice(snapshot, before, current, sacrifice, wing, token),
                    OperationOutcomeCategory.RewardSacrifice, "extra:sacrifice-sequence");
                foreach (var section in sequence.Branches.SelectMany(branch => branch.Sections))
                    sacrificePreview = Append(sacrificePreview, section);
                sacrificePreview = sacrificePreview with
                {
                    Faults = sacrificePreview.Faults.AddRange(sequence.Faults),
                    PendingReasons = sacrificePreview.PendingReasons.AddRange(sequence.PendingReasons),
                    Evaluations = sacrificePreview.Evaluations.AddRange(sequence.Evaluations),
                    CombatEvaluations = sacrificePreview.CombatEvaluations.AddRange(sequence.CombatEvaluations)
                };
            }
            return WithOrreryFinalActionRestock(snapshot, inputs[0], sacrifice, sacrificePreview, token, demand);
        }

        private OperationForecast WithOrreryFinalActionRestock(PredictorOperationSnapshot snapshot,
            PredictorInput action, PredictorOperationResult result, OperationForecast preview, CancellationToken token,
            OperationSurfaceForecastScope demand)
        {
            if (!(demand.IncludeConditionalRestock || demand.IncludeRestockWhetstone) || snapshot.Scene is not PredictorOperationObtainScene
                {
                    Source.Entry: "ORRERY", Kind: PredictorOperationObtainChildKind.Rewards,
                    Destination: PredictorObtainReturn.Shop,
                    Parent: PredictorOperationShopScene { IsMerchantRoom: true, PendingPurchase: { } purchase }
                } || !result.State.Relics.Any(relic => !relic.Melted && relic.Key == Courier)) return preview;

            bool reroll = action is RerollCardReward;
            string label = reroll ? "OrreryFinalRerollRestock" : "OrreryFinalSacrificeRestock";
            if (result.State.Relics.Any(relic => !relic.Melted && relic.Key.Entry == (reroll ? "PAELS_WING" : "DRIFTWOOD")))
                label += reroll ? "NoSacrifice" : "NoReroll";
            // Ordinary taking/skipping is equivalent for restock. Vanilla Wing's
            // Common/Uncommon/Rare pickups complete automatically (including random
            // upgrades), so only the remaining Orrery rewards need finishing.
            // The final sacrifice may already have completed the paid shop parent.
            ImmutableArray<PredictorInput> inputs = [action];
            try
            {
                var settled = result;
                if (settled.Waiting.Phase != PredictorPhase.Shop)
                {
                    if (settled.Waiting.Phase != PredictorPhase.Rewards)
                        throw new InvalidOperationException("CourierOrreryContinuationPending:" + settled.Waiting.Phase);
                    // Reroll leaves the current picker open; sacrifice closes it.
                    if (reroll) inputs = inputs.Add(new SkipCardReward());
                    inputs = inputs.Add(new LeaveRewards());
                    settled = execution.Evaluate(inputs, token);
                }
                if (settled.Disposition != PredictorInputResult.Accepted || settled.Waiting.Phase != PredictorPhase.Shop)
                    throw new InvalidOperationException("CourierOrreryContinuation:" + settled.Disposition + ":" + settled.Waiting.Phase);
                var replacement = settled.ShopOffers.SingleOrDefault(offer => offer.EntryId == purchase.EntryId);
                if (replacement is not { Stocked: true, Kind: PredictorShopEntryKind.Relic, Key: { } key })
                    throw new InvalidOperationException("CourierOrreryRestockOfferMissing");
                return AppendShopRestock(snapshot, inputs, preview, settled, purchase.EntryId, token, label,
                    "WhetstoneAfterSkippingCardRewards", showPrice: false, demand: demand, isConditional: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A continuation failure must not erase the independently known
                // action results. Existing display/diagnostics retain its cause.
                return KeepInterruptedRestock(preview, ex, inputs, label, demand, label, conditional: true);
            }
        }

        private OperationForecast GeneratedRelic(PredictorOperationSnapshot snapshot,
            ImmutableArray<PredictorInput> inputs, ModelKey source, PredictorOperationResult result, CancellationToken token,
            OperationSurfaceForecastScope demand, bool includeIdentity, OperationOutcomeCategory? category = null, string? featureId = null)
        {
            // The first newly acquired relic is the direct pull. Descendant relics
            // remain the obtain projection's responsibility and keep their source.
            var generated = result.State.Relics.FirstOrDefault(r => !snapshot.State.Relics.Any(old => old.Id == r.Id));
            if (generated == null) return Empty(source);
            var child = Empty(source);
            if (WantsRelicProjection(generated.Key, demand))
            {
                try { child = RelicOperationForecast.Build(snapshot, inputs, generated.Key, token, demand.IncludeObtainContinuation); }
                catch (Exception error) when (error is not OperationCanceledException)
                { child = OperationKnownResults.Failure(generated.Key, inputs, error, "GeneratedRelicObtain"); }
            }
            if (!includeIdentity) return child with { Source = source };
            return Prepend(child with { Source = source }, RelicIdentity(source, generated.Key, category, featureId));
        }

        private bool WantsRelicProjection(ModelKey source, OperationSurfaceForecastScope demand) =>
            demand.IncludeOriginEffect || demand.IncludeCardTransforms && source.Entry is
                "ASTROLABE" or "NEW_LEAF" or "PANDORAS_BOX" or "LEAFY_POULTICE" or "NEOWS_BONES" or "LARGE_CAPSULE";

        private OperationForecast WithCategory(OperationForecast preview, OperationOutcomeCategory category, string featureId) => preview with
        {
            Branches = preview.Branches.Select(branch => branch with
            { Sections = branch.Sections.Select(section => section with { Category = category, FeatureId = featureId }).ToImmutableArray() }).ToImmutableArray()
        };

        private OperationForecast Empty(ModelKey source) => new(source, [], [], false, [], []);

        private OperationForecast Append(OperationForecast preview, OperationOutcomeSource section) => preview with
        {
            Branches = preview.Branches.IsEmpty ? [new([], [section], [], 1, true)] :
                preview.Branches.Select(b => b with { Sections = b.Sections.Add(section) }).ToImmutableArray()
        };

        private OperationForecast Prepend(OperationForecast preview, OperationOutcomeSource section) => preview with
        {
            Branches = preview.Branches.IsEmpty ? [new([], [section], [], 1, true)] :
                preview.Branches.Select(b => b with { Sections = b.Sections.Insert(0, section) }).ToImmutableArray()
        };
    }
}
