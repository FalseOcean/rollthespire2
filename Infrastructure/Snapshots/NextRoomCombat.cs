using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.PredictorRuntime;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Main thread only. PreFinished is set before saving, victory animation and
// generation. A resumed pre-finished room also goes through BeginRewardsSet.
// Remember the actual offer for this room and seat even after closing the UI.
internal readonly record struct NextRoomCombat(CombatRoom? Room, bool Waiting = false)
{
    private static readonly ConditionalWeakTable<CombatRoom, HashSet<ulong>> Offered = new();

    internal static void ObserveOffer(RewardsSet set)
    {
        if (set.Room is CombatRoom { IsPreFinished: true } room)
            Offered.GetOrCreateValue(room).Add(set.Player.NetId);
    }

    internal static NextRoomCombat Read(RunState run, Player player)
    {
        if (run.CurrentRoom is not CombatRoom room || !room.Encounter.ShouldGiveRewards ||
            room.IsPreFinished && Offered.TryGetValue(room, out var seats) && seats.Contains(player.NetId)) return default;
        if (!room.IsPreFinished && room.ParentEventId == null && (room.RoomType is RoomType.Monster or RoomType.Elite ||
            room.RoomType == RoomType.Boss && run.GameMode.ToString() != "Blitz" && run.CurrentActIndex + 1 < run.Acts.Count) &&
            CombatManager.Instance.IsInProgress && !CombatManager.Instance.IsAboutToLose &&
            CombatManager.Instance.DebugOnlyGetState() == room.CombatState &&
            (player.Creature.IsAlive || run.Players.Count > 1)) return new(room);
        return new(null, Waiting: true);
    }

    internal void AddRewardFacts(ref HashCode hash, Player player)
    {
        if (Room is not { } room) return;
        hash.Add(room.CombatState.EscapedCreatures.Count);
        if (room.CombatState.EscapedCreatures.Count != 0)
            hash.Add(room.Encounter.CalculateGoldProportion(room.CombatState));
        if (room.ExtraRewards.TryGetValue(player, out var rewards))
            foreach (var reward in rewards) hash.Add(RuntimeHelpers.GetHashCode(reward));
        foreach (var power in player.Creature.Powers)
            if (power is RoyaltiesPower or ForbiddenGrimoirePower) { hash.Add(power); hash.Add(power.Amount); }
        foreach (var enemy in room.CombatState.Enemies)
            foreach (var power in enemy.Powers)
                if (power is ThieveryPower or HeistPower or SwipePower && power.Target?.Player == player)
                {
                    hash.Add(enemy.IsAlive); hash.Add(power); hash.Add(power.Amount);
                    if (power is ThieveryPower theft)
                    {
                        hash.Add(theft.DynamicVars.Gold.IntValue);
                        hash.Add(enemy.HasPower<SurprisePower>());
                    }
                    if (power is SwipePower swipe) hash.Add(swipe.StolenCard);
                }
        foreach (var relic in player.Relics)
            if (relic is LavaLamp lamp) hash.Add(lamp.TookDamageThisCombat);
    }

    internal CurrentRoomVictory? Capture(Player player, Func<CardModel, long> returnedCard, bool blitz, int act)
    {
        if (Room is not { } room) return null;
        bool boss = room.RoomType == RoomType.Boss;
        bool elite = room.RoomType == RoomType.Elite;
        var encounter = room.Encounter;
        var definition = new PredictorEncounterDefinition(Key(encounter), encounter.MinGoldReward, encounter.MaxGoldReward)
            { IsMonsterEncounter = !elite && !boss };
        var extras = ImmutableArray.CreateBuilder<PredictorRewardPlan>();
        bool complete = true;
        if (room.ExtraRewards.TryGetValue(player, out var rewards))
            foreach (var reward in rewards)
            {
                // Do not probe third-party virtual getters or run a foreign
                // Populate. Fixed native rewards later in the list still show.
                if (reward.GetType().Assembly != typeof(Reward).Assembly) { complete = false; continue; }
                PredictorRewardPlan? plan = reward switch
                {
                    GoldReward { IsPopulated: true } gold when Personal(gold) => Gold(gold.Amount,
                        PredictorOperationCapture.Read<bool>(gold, "_wasGoldStolenBack")),
                    PotionReward { Potion: { } potion } => new(PredictorRewardKind.Potion, PrefilledPotionKey: Key(potion)),
                    PotionReward potion when complete && Personal(potion) => new(PredictorRewardKind.Potion),
                    CardRemovalReward => new(PredictorRewardKind.RemoveCard),
                    SpecialCardReward special => Returned(PredictorOperationCapture.Read<CardModel>(special, "_card")),
                    CardReward { IsPopulated: false } cards => ExtraCards(cards),
                    _ => null
                };
                if (plan == null) { complete = false; continue; }
                if (!complete && plan.Kind == PredictorRewardKind.Card) continue;
                extras.Add(plan);
            }

        // Already killed thieves registered their returns above. Include only
        // living targets that would die now, never one that already escaped.
        foreach (var enemy in room.CombatState.Enemies.Where(e => e.IsAlive))
            foreach (var power in enemy.Powers.Where(p => p.Target?.Player == player))
            {
                // The mercenary's Surprise transfers each seat's stolen balance
                // to the fat gremlin. The per-attack Amount is not that balance.
                if (power is ThieveryPower theft && enemy.HasPower<SurprisePower>() && theft.DynamicVars.Gold.IntValue > 0)
                    extras.Add(Gold(theft.DynamicVars.Gold.IntValue, true));
                if (power is HeistPower) extras.Add(Gold(power.Amount, true));
                if (power is SwipePower { StolenCard.DeckVersion: { } card }) extras.Add(Returned(card));
            }
        // AfterCombatEnd appends these powers, in owner order. The Hunt has
        // already registered its reward on a fatal hit, even for temporary cards.
        foreach (var power in player.Creature.Powers)
        {
            if (power is RoyaltiesPower) extras.Add(Gold(power.Amount, false));
            if (power is ForbiddenGrimoirePower)
                for (int i = 0; i < power.Amount; i++) extras.Add(new(PredictorRewardKind.RemoveCard));
        }
        var entry = new PredictorCombatEntry(boss ? PredictorCombatKind.Boss : elite ? PredictorCombatKind.Elite : PredictorCombatKind.Monster, definition, [])
        {
            ExtraRewards = extras.ToImmutable(),
            ReplacementRewards = blitz ? PredictorNextRoom.BlitzOriginals(elite, encounter.IsWeak, act) : null
        };
        float proportion = boss || elite || room.CombatState.EscapedCreatures.Count == 0 ? 1f :
            encounter.CalculateGoldProportion(room.CombatState);
        var lamps = player.Relics.OfType<LavaLamp>().Where(r => !r.IsMelted)
            .Select(r => new PredictorCombatRelicEffect(Id(r), !r.TookDamageThisCombat)).ToImmutableArray();
        return new(entry, proportion, lamps, complete);

        bool Personal(Reward reward) => PredictorOperationCapture.ReadNullable(reward, "_rngOverride") is not { } rng ||
            ReferenceEquals(rng, player.PlayerRng.Rewards);
        static PredictorRewardPlan Gold(int amount, bool recovered) =>
            new(PredictorRewardKind.Gold, amount, amount, PrefilledGold: true, WasGoldStolenBack: recovered);
        PredictorRewardPlan Returned(CardModel card) =>
            new(PredictorRewardKind.SpecialCard, PrefilledCardInstanceId: returnedCard(card));
        PredictorRewardPlan? ExtraCards(CardReward cards)
        {
            // The original generic constructor has the same creation options
            // for both populations. No subscription or Populate on the live set.
            var plan = PredictorOperationRewardRecipeCapture.Capture(cards);
            if (plan == null || plan.UseEventRng || plan.RerollCursor != null) return null;
            // The Hunt has not had its first pool modifications yet.
            return blitz && plan.BlitzUpgradeCount != null ? plan with { CardPoolOverride = default } : plan;
        }
    }
}
