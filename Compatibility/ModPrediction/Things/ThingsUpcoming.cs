using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World.Beta109;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static class ThingsUpcoming
{
    // Read the conditions, never invoke a mod's IsAllowed on the live game.
    // Quest/map-dependent choices stay on the normal approximate path.
    internal static bool? Eligible(EventModel candidate, RunState run, int offset)
    {
        var type = candidate.GetType();
        if (type.Namespace != "STS2_Things.Events") return null;
        var living = run.Players.Where(p => !p.Creature.IsDead).ToArray();
        bool any = living.Length > 0;
        string act = run.Act.GetType().Name;
        return type.Name switch
        {
            "ThingsAstrolabeFork" or "ThingsBilgeMines" or "ThingsCorridorLantern" or "ThingsCrackedArmillary" or
            "ThingsDawnDuskLine" or "ThingsDivingBell" or "ThingsEclipsedSundial" or "ThingsFadedMilestone" or
            "ThingsGrudgeVendingMachine" or "ThingsHalfStarryNight" or "ThingsMisfiledCatalog" or "ThingsMoonphaseWell" or
            "ThingsOverstuffedBrood" or "ThingsStackedDeck" or "ThingsSunDriedMoonlight" or "ThingsSunkenPostbox" or
            "ThingsTwinLecterns" or "ThingsWallCrackLedger" or "ThingsAfterHoursGalley" or "ThingsCoalTender" or
            "ThingsLuggageRack" or "ThingsPotionTasting" or "ThingsRealityAlignedHouses" or
            "ThingsRobberyFakeMerchant" or "ThingsUnclaimedFreight" => any,
            "ThingsGildedScarabEvent" or "ThingsPhilosopherStoneEvent" => any && act == "Hive",
            "ThingsThreeLyingCrows" => any && act == "Overgrowth",
            "ThingsLingeringAlembic" => any && act is "Hive" or "Glory",
            "ThingsBitterQuarrel" => any && run.TotalFloor + offset >= 4 && act is "Overgrowth" or "Hive",
            "ThingsSeaSignalSwitchbox" or "ThingsStarlightBarCar" => any && act == "ThingsJourney",
            "ThingsTrainAuction" or "ThingsCorridorAuction" => act == "ThingsJourney" && living.Any(p => p.Gold >= 15),
            "ThingsSilentBanquet" or "ThingsVolunteersBurden" => living.Length >= 2,
            "ThingsBronzeCauldron" => any && run.Players.Count > 1,
            "ThingsSpikedDoor" => run.Players.Count > 1 && run.Players.All(p => !p.Creature.IsDead && p.Creature.CurrentHp > 22),
            "ThingsClamClaw" => living.Any(p => p.Gold >= 15),
            "ThingsCrowdedWard" => living.Any(p => p.Creature.CurrentHp <= .75m * p.Creature.MaxHp),
            "ThingsForestPlinko" => living.Any(p => p.Creature.CurrentHp > 6),
            "ThingsOneItemCurio" => any && act is "Glory" or "ThingsJourney",
            "ThingsOpenSeaWindow" => living.Any(p => p.Deck.Cards.Any(c =>
                c.IsRemovable || c.Rarity != CardRarity.Basic && c.IsTransformable)),
            "ThingsPoliteMaw" => living.Any(p => p.Deck.Cards.Count > 1 && p.Deck.Cards.Any(c =>
                c.IsRemovable && c.Type is CardType.Attack or CardType.Skill or CardType.Power or CardType.Curse)),
            "ThingsRelicWorkshop" => living.Any(p => p.Relics.Any(r => r.IsTradable) ||
                p.Deck.Cards.Any(c => c.Type != CardType.Quest && c.IsTransformable)),
            "ThingsReturnsCounter" => living.Any(CanReturn),
            "ThingsRoadNotTaken" => any && run.TotalFloor + offset >= 6,
            "ThingsRotatingBindery" => act == "ThingsJourney" && living.Any(p => p.Deck.Cards.Count > 0),
            "ThingsScalesOfVanity" => living.Any(p => p.Creature.CurrentHp > 1 ||
                p.Gold >= 250 && p.Deck.Cards.Count(c => c.IsRemovable) >= 2),
            "ThingsWarmRoyalCell" => living.Any(p => !Has(p, "THINGS_AMBER_COMB_CORE")),
            "ThingsMycelialBank" => living.Any(p => !Has(p, "THINGS_MYCELIAL_DEPOSIT") &&
                (p.Creature.CurrentHp > 10 || p.Creature.MaxHp > 6)),
            "ThingsClockworkFinchEvent" when run.CurrentActIndex < 2 => living.Any(p =>
                !Has(p, "THINGS_CLOCKWORK_FINCH") && !Has(p, "THINGS_CLOCKWORK_FINCH_OVERCLOCKED") &&
                p.Deck.Cards.All(c => c.Id.Entry != "THINGS_BROKEN_FINCH_QUEST")),
            "ThingsBackrooms" => living.Any(p => p.Creature.CurrentHp > 2 || p.Creature.MaxHp > 2),
            "ThingsBackwardClock" => living.Any(p => p.Deck.Cards.Any(c => c.IsUpgraded || c.IsUpgradable)),
            "ThingsBitingChest" => living.Any(p => p.Potions.Any() || p.Gold >= 55 || p.Creature.CurrentHp > 10),
            "ThingsSiltWinch" => living.Any(p => p.Gold >= 30 || p.Creature.CurrentHp > 5),
            "ThingsNarrowGate" => living.Any(p => p.Deck.Cards.Count > 1 && p.Deck.Cards.Any(c => c.IsRemovable)),
            "ThingsLendingVine" => run.TotalFloor + offset >= 5 &&
                living.Any(p => p.Creature.CurrentHp > 2 && p.Deck.Cards.Any(c => c.IsRemovable)),
            "ThingsStarBlank" when run.CurrentActIndex < 2 =>
                living.Any(p => p.Deck.Cards.All(c => c.Id.Entry != "THINGS_STAR_BLANK_QUEST")),
            _ => null
        };
    }

    // Mail depends on the actual point. Do not assume that a later
    // hypothetical corridor event will still have the same exits.
    internal static bool MailHere(RunState run)
    {
        if (run.Map == null || !run.Players.Any(p => !p.Creature.IsDead &&
            p.Deck.Cards.All(c => c.Id.Entry != "THINGS_EXPRESS_MAIL"))) return false;
        var current = run.CurrentMapPoint;
        if (current?.PointType == MegaCrit.Sts2.Core.Map.MapPointType.Boss) return false;
        var visited = run.VisitedMapCoords.ToHashSet();
        var pending = new Queue<MegaCrit.Sts2.Core.Map.MapPoint>(current != null ? current.Children : run.Map.startMapPoints);
        while (pending.TryDequeue(out var p))
        {
            if (!visited.Add(p.coord) || p.PointType == MegaCrit.Sts2.Core.Map.MapPointType.Boss) continue;
            if (p.PointType == MegaCrit.Sts2.Core.Map.MapPointType.Shop) return true;
            foreach (var next in p.Children) pending.Enqueue(next);
        }
        return false;
    }

    private static bool Has(Player player, string entry) => player.Relics.Any(r => r.Id.Entry == entry);

    private static bool CanReturn(Player player)
    {
        bool receipt = Has(player, "THINGS_RETURN_RECEIPT");
        bool lens = Has(player, "THINGS_NARROW_VIEWFINDER");
        if (receipt && lens) return false;
        return player.Gold >= 60 || !receipt && player.Creature.MaxHp > 6 ||
            !lens && (player.Gold >= 45 || player.Deck.Cards.Any(c => c.IsRemovable &&
                c.Rarity is not (CardRarity.Basic or CardRarity.Curse or CardRarity.Status or CardRarity.Quest) &&
                c.Type is not (CardType.Curse or CardType.Status or CardType.Quest)));
    }

    internal static UnknownEventOffer? Offer(ModelKey key, RunState run, Player player,
        Func<PredictorRelicBag?> personal, Func<ModelKey, bool> allowed)
    {
        var model = ModelDb.GetById<EventModel>(new(key.Category, key.Entry));
        if (model.GetType().Namespace != "STS2_Things.Events") return null;
        Rng Local() => new(Beta109WorldRng.DeriveEventLocalSeed(run.Rng.Seed, run.GetPlayerSlotIndex(player),
            model.IsShared, key.Entry));
        bool Unowned(ModelKey k) => player.Relics.All(r => Key(r) != k);
        switch (key.Entry)
        {
            case "THINGS_UNCLAIMED_FREIGHT":
                ModelKey[] freight = [new("RELIC", "THINGS_BALLAST_SLEEPER"), new("RELIC", "THINGS_WHISTLE_BRASS"),
                    new("RELIC", "THINGS_ONE_WAY_TICKET")];
                var candidates = freight.Where(Unowned).ToArray();
                return new(Local().NextItem(candidates.Length == 0 ? freight : candidates));
            case "THINGS_TRAIN_AUCTION":
            case "THINGS_CORRIDOR_AUCTION":
                if (personal() is not { } bag) return new(null);
                var first = bag.Pull("Shop", false, allowed, Unowned);
                return new(first.Key);
            case "THINGS_POTION_TASTING":
            case "THINGS_GRUDGE_VENDING_MACHINE":
                var blacklist = PotionFactory.GetPotionOptions(player).Where(p =>
                    p.GetType().Assembly != typeof(PotionModel).Assembly && p.GetType().Assembly != model.GetType().Assembly);
                return new(ThingsDraws.Potion(player, Local(), blacklist) is { } firstPotion ? Key(firstPotion) : null);
            case "THINGS_SILT_WINCH":
            case "THINGS_DIVING_BELL":
            case "THINGS_ASTROLABE_FORK":
            case "THINGS_CHRONOMETER_RIG":
            case "THINGS_CRACKED_ARMILLARY":
                return new(ThingsDraws.Potion(player, Local()) is { } potion ? Key(potion) : null);
            default:
                return null;
        }
    }
}
