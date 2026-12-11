using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal readonly record struct CombatPotionDrops(PotionModel? Monster, PotionModel? Elite, PotionModel? Boss, WhiteBeastStatue? Statue);

internal static class CombatPotionDropForecast
{
    internal static CombatPotionDrops Capture(RunState run, Player player, CombatRoom? current)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (current is { Encounter.ShouldGiveRewards: false }) return default;

        var rng = new Rng(player.PlayerRng.Rewards.ToSerializable());
        if (player.IsActiveForHooks)
            foreach (var tooth in player.Relics.OfType<PaelsTooth>())
                if (!tooth.IsMelted && tooth.SerializableCards.Count > 0) rng.NextInt(0, tooth.SerializableCards.Count);

        var statue = player.IsActiveForHooks ? player.Relics.OfType<WhiteBeastStatue>().FirstOrDefault(r => !r.IsMelted) : null;
        bool normalRoom = current == null || current.RoomType == RoomType.Monster;
        bool eliteRoom = current == null || current.RoomType == RoomType.Elite;
        bool bossRoom = current == null || current.RoomType == RoomType.Boss;
        if (run.GameMode.ToString() == "Blitz")
        {
            PotionModel? BlitzBottle(CardRarity rarity)
            {
                var branch = new Rng(rng.ToSerializable());
                AdvanceBlitzCardReward(run, player, branch, rarity);
                return PotionFactory.CreateRandomPotionOutOfCombat(player, branch);
            }
            var normal = normalRoom && !(current?.Encounter ?? run.Act.PullNextEncounter(RoomType.Monster)).IsWeak
                ? BlitzBottle(CardRarity.Common) : null;
            var bossDrop = bossRoom && run.CurrentActIndex < 2 ? BlitzBottle(CardRarity.Rare) : null;
            return normal == null && bossDrop == null ? default : new(normal, null, bossDrop, statue);
        }

        bool forced = statue != null;
        float roll = forced ? 0 : rng.NextFloat();
        float chance = player.PlayerOdds.PotionReward.CurrentValue;
        bool baseDrop = forced || PredictorRewardGeneration.DropsPotion(roll, chance, false);
        bool rollBoss = bossRoom && run.CurrentActIndex < run.Acts.Count - 1 && baseDrop;
        bool rollMonster = normalRoom && baseDrop;
        bool rollElite = eliteRoom && (forced || PredictorRewardGeneration.DropsPotion(roll, chance, true));
        PotionModel? monster = null, elite = null, boss = null;
        if (player.Character is Ironclad && player.UnlockState.NumberOfRuns == 0 && player.UnlockState.EpochUnlockCount() == 0)
        {
            var history = run.MapPointHistory.SelectMany(act => act);
            int next = current == null ? 1 : 0;
            if (rollBoss && history.Count(entry => entry.MapPointType == MapPointType.Boss) + next == 1) rollBoss = false;
            int normalCount = history.Count(entry => entry.Rooms.Any(r => r.RoomType == RoomType.Monster)) + next;
            if (normalRoom && PredictorRun.TutorialMonsterPlans(normalCount) is { } plans)
            {
                rollMonster = false;
                if (plans.FirstOrDefault(p => p.Kind == PredictorRewardKind.Potion)?.PrefilledPotionKey is { } key)
                    monster = ModelDb.GetById<PotionModel>(new(key.Category, key.Entry));
            }
            int eliteCount = history.Count(entry => entry.MapPointType == MapPointType.Elite) + next;
            if (eliteRoom && eliteCount is 1 or 2)
            {
                rollElite = false;
                if (eliteCount == 1) elite = ModelDb.Potion<BlockPotion>();
            }
        }

        if (rollMonster || rollElite || rollBoss)
        {
            // GoldReward.Populate consumes one sample for every integer range, even a fixed amount.
            // Only an ordinary encounter with zero gold proportion omits that reward altogether.
            bool givesGold = current is not { RoomType: RoomType.Monster } || current.CombatState.EscapedCreatures.Count == 0 ||
                current.Encounter.CalculateGoldProportion(current.CombatState) > 0;
            if (givesGold) rng.NextFloat();
            var bottle = PotionFactory.CreateRandomPotionOutOfCombat(player, rng);
            if (rollMonster) monster = bottle;
            if (rollElite) elite = bottle;
            if (rollBoss) boss = bottle;
        }
        return monster == null && elite == null && boss == null ? default : new(monster, elite, boss, statue);
    }

    private static void AdvanceBlitzCardReward(RunState run, Player player, Rng rng, CardRarity rarity)
    {
        // Three uniform choices without upgrade rolls precede the bottle.
        // Their identities only affect the reward cursor if Wing Charm can enchant a choice.
        var relics = player.Relics.Where(r => player.IsActiveForHooks && !r.IsMelted).ToArray();
        if (relics.Any(r => r is WingCharm))
        {
            var options = CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool], c => c.Rarity == rarity)
                .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.IsFromCombat);
            foreach (var relic in relics)
                if (relic is DingyRug or PrismaticGem) options = relic.ModifyCardRewardCreationOptions(player, options);
            foreach (var modifier in run.Modifiers.OfType<CharacterCards>())
                options = modifier.ModifyCardRewardCreationOptions(player, options);
            var pool = options.GetPossibleCards(player).Where(c => c.IsAllowedInRun(run)).Distinct().ToList();
            var choices = new List<CardModel>(3);
            for (int i = 0; i < 3; i++)
            {
                int index = rng.NextInt(pool.Count);
                choices.Add(pool[index]);
                pool.RemoveAt(index);
            }
            // Earlier enchantments occupy the same slot and can prevent the Wing Charm draw.
            foreach (var relic in relics)
                switch (relic)
                {
                    case Glitter or SilkenTress { IsUsedUp: false }:
                        choices.RemoveAll(ModelDb.Enchantment<Glam>().CanEnchant);
                        break;
                    case FresnelLens:
                        choices.RemoveAll(ModelDb.Enchantment<Nimble>().CanEnchant);
                        break;
                    case WingCharm:
                        if (rng.NextItem(choices.Where(ModelDb.Enchantment<Swift>().CanEnchant)) is { } enchanted)
                            choices.Remove(enchanted);
                        break;
                }
        }
        else
            for (int i = 0; i < 3; i++) rng.NextFloat();

        if (rarity == CardRarity.Rare) return; // Blitz skips its upgrade picker in a Boss room.
        // Act two picks one card. Act three seeds a local shuffle to pick two.
        if (run.CurrentActIndex == 1) rng.NextInt(3);
        else if (run.CurrentActIndex == 2) rng.NextUnsignedLong();
    }
}
