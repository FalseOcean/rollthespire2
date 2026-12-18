using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Ui.InRunOperations;
using static RolltheSpire2.Compatibility.ModPrediction.Things.ThingsDraws;
using static RolltheSpire2.Infrastructure.Snapshots.PredictorLiveRunCapture;
using static RolltheSpire2.Ui.InRunOperations.OperationPreviewAction;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static partial class ThingsEvents
{
    // Option.TextKey is stable across languages and across pages with the
    // same action. Already rolled prizes must not be drawn a second time.
    internal static void Read(EventModel ev, string option, ThingsPreview preview)
    {
        var p = ev.Owner!;
        var run = (RunState)p.RunState;
        var rng = new Rng(ev.Rng.ToSerializable());
        var deck = p.Deck.Cards;
        T? Stored<T>(string name) where T : class => PredictorOperationCapture.ReadNullable(ev, name) as T;
        void Grant(string rarity) => preview.Relic(Pull(p, rarity));
        void StoredPotion(string name) => preview.Potions([Stored<PotionModel>(name)]);
        void RandomPotion() => preview.Potions([Potion(p, rng)]);
        void Upgrade(IEnumerable<CardModel> candidates)
        {
            if (rng.NextItem(candidates) is { } card) preview.Cards(UpgradeCard, [card], true);
        }
        switch (ev.Id.Entry + "." + option)
        {
            case "THINGS_BACKROOMS.SEARCH_EXIT":
                Search(ev, rng, preview); break;
            case "THINGS_BITING_CHEST.REACH":
            case "THINGS_BITING_CHEST.REACH_AGAIN":
                Reach(ev, rng, option == "REACH", preview); break;
            case "THINGS_BITING_CHEST.WEDGE":
            case "THINGS_BITING_CHEST.WEDGE_GOLD":
            case "THINGS_BITING_CHEST.WEDGE_POTION":
            case "THINGS_BITING_CHEST.USE_POTION":
            case "THINGS_TIDAL_SMUGGLER_TUNNEL.SEAL_FOR_CACHE":
            case "THINGS_WALL_CRACK_LEDGER.PAWN_RELIC":
            case "THINGS_BRONZE_CAULDRON.SHARE":
                Grant("Common"); break;
            case "THINGS_THREE_LYING_CROWS.LIFT_GOLD":
            case "THINGS_THREE_LYING_CROWS.LIFT_SILVER":
            case "THINGS_THREE_LYING_CROWS.LIFT_COPPER":
                Bowl(p, Stored<Array>("_bowls"), option, preview); break;
            case "THINGS_TRAIN_AUCTION.BID_START":
            case "THINGS_TRAIN_AUCTION.BID_RAISE":
            case "THINGS_CORRIDOR_AUCTION.BID_START":
            case "THINGS_CORRIDOR_AUCTION.BID_RAISE":
                Auction(ev, rng, preview); break;
            case "THINGS_BITTER_QUARREL.LOOT_AND_SLIP":
                preview.Note(Ambush(run) ? "ambush" : "escape"); break;
            case "THINGS_BITTER_QUARREL.WAIT_VICTOR":
                var extra = Pull(p, "Uncommon");
                if (extra.Entry == "CIRCLET") preview.Note("gold", 110);
                else preview.Relic(extra);
                preview.Note("battle"); break;
            case "THINGS_BITTER_QUARREL.BACK_UNDERDOG":
                RandomPotion(); preview.Note("battle"); break;
            case "THINGS_ROBBERY_FAKE_MERCHANT.BEGINFIGHT":
                preview.Models(ObtainRelic, Counterfeits(run, p, ev.DynamicVars["FakeRelicsCount"].IntValue));
                preview.Note("battle"); break;
            case "THINGS_SPIKED_DOOR.DRAW_LOTS":
                Lots(run, p, rng, preview); break;
            case "THINGS_SPIKED_DOOR.SQUEEZE_PAST":
                if (rng.NextItem(deck.Where(c => c.IsUpgraded)) is { } down)
                    preview.Cards(DowngradeCard, [down]);
                break;
            case "THINGS_SPIKED_DOOR.PUSH_TOGETHER":
            case "THINGS_WALL_CRACK_LEDGER.SIGN_LOAN":
                preview.Relic(Pull(p, RelicFactory.RollRarity(rng).ToString(), false)); break;
            case "THINGS_POTION_TASTING.SAMPLE":
            case "THINGS_POTION_TASTING.BUY":
            case "THINGS_POTION_TASTING.BARTER":
            case "THINGS_POTION_TASTING.GIVE":
                preview.Potions((Stored<PotionModel[]>("_rolledPotions") ?? []).Take(option == "SAMPLE" ? 1 : 2)); break;
            case "THINGS_GRUDGE_VENDING_MACHINE.INSERT_COIN":
                preview.Potions(Stored<PotionModel[]>("_vendingPotions") ?? [], true); break;
            case "THINGS_GRUDGE_VENDING_MACHINE.KICK_TWICE_POTION":
            case "THINGS_GRUDGE_VENDING_MACHINE.KICK_TWICE_DEBT":
                Grant("Common");
                if (option == "KICK_TWICE_POTION") preview.Lose(rng.NextItem(p.Potions));
                break;
            case "THINGS_GRUDGE_VENDING_MACHINE.KICK_THRICE":
            case "THINGS_OVERSTUFFED_BROOD.REACH_CORE":
            case "THINGS_COAL_TENDER.SHOVEL_3":
            case "THINGS_SILVERED_GALLERY.PAWN":
            case "THINGS_SCALES_OF_VANITY.EMPTY_PURSE":
                Grant("Rare"); break;
            case "THINGS_MISFILED_CATALOG.RAID_SHELF":
                Grant("Rare"); preview.Note("battle"); break;
            case "THINGS_CRACKED_BRAZIER.BURN_CARD":
                if (deck.Any(c => c.Rarity == CardRarity.Rare && c.IsRemovable) && Available(p, "Common"))
                { Grant("Common"); preview.Note("burnRare"); }
                break;
            case "THINGS_ASTROLABE_FORK.WORKSHOP_PASSAGE":
            case "THINGS_DRAFTY_WINDOW.SEAL_IN_FROST":
                Grant("Uncommon"); break;
            case "THINGS_SILT_WINCH.HAUL_3":
                bool uncommon = Available(p, "Uncommon");
                bool rare = Available(p, "Rare");
                if (rare || uncommon) Grant(rare && (!uncommon || rng.NextFloat() < .35f) ? "Rare" : "Uncommon");
                break;
            case "THINGS_SILT_WINCH.HAUL_2_POTION": StoredPotion("_mudPotion"); break;
            case "THINGS_CRACKED_ARMILLARY.NIGHTFALL": StoredPotion("_nightfallPotion"); break;
            case "THINGS_ASTROLABE_FORK.LANTERN_ROAD": StoredPotion("_lanternPotion"); break;
            case "THINGS_CHRONOMETER_RIG.OIL_POTION": StoredPotion("_oilPotion"); break;
            case "THINGS_DIVING_BELL.DIVE_1":
            case "THINGS_DIVING_BELL.SURFACE_1":
            case "THINGS_DIVING_BELL.DIVE_2":
                StoredPotion("_depth1Potion");
                if (option == "DIVE_2") preview.Relic(Stored<RelicModel>("_depth2Relic"));
                if (option == "DIVE_1") preview.Note("surface");
                break;
            case "THINGS_FADED_MILESTONE.REPACK": preview.Potions(Repack(p, rng)); break;
            case "THINGS_HOT_WAX_BOX.PRY_OPEN":
                preview.Potions([Potion(p, new Rng(p.PlayerRng.Rewards.ToSerializable()))]);
                if (p.Creature.CurrentHp <= 8) preview.Note("survive");
                break;
            case "THINGS_LINGERING_ALEMBIC.COLLECT_POTION":
            case "THINGS_STARLIGHT_BAR_CAR.SOBER_SODA":
            case "THINGS_LUGGAGE_RACK.CHECK_COAT":
            case "THINGS_SUNKEN_POSTBOX.TAKE_SATCHEL":
                RandomPotion(); break;
            case "THINGS_SUNKEN_POSTBOX.SWAP_BOTTLE":
                if (run.Players.Count == 1 && Stored<CardModel>("_soloBottleCard") is { } bottle)
                    preview.Cards(AddCard, [bottle]);
                break;
            case "THINGS_AFTER_HOURS_GALLEY.PACK_CLOCHE":
                preview.Lose(Stored<PotionModel>("_targetPotion")); break;
            case "THINGS_LUGGAGE_RACK.TAKE_SHOP":
            case "THINGS_LUGGAGE_RACK.TAKE_RARE":
                if (Stored<RelicModel>("_selectedOwnedRelic") is { } owned)
                    preview.Note("loseRelic", owned.Title.GetFormattedText());
                preview.Relic(Stored<RelicModel>(option == "TAKE_SHOP" ? "_shopOffer" : "_rareOffer")); break;
            case "THINGS_LUGGAGE_RACK.SWAP_SUITCASE":
            case "THINGS_LUGGAGE_RACK.PICK":
                preview.Models(Choose, new[] { Stored<RelicModel>("_shopOffer"), Stored<RelicModel>("_rareOffer") }
                    .OfType<RelicModel>().Select(Key)); break;
            case "THINGS_LUGGAGE_RACK.OPEN_PARCEL":
            case "THINGS_LUGGAGE_RACK.OPEN_PARCEL_GOLD":
                Parcel(p, Stored<List<CardModel>>("_parcelOfferedCards"), rng, option == "OPEN_PARCEL", preview); break;
            case "THINGS_RELIC_WORKSHOP.TRADE": preview.Relic(Stored<RelicModel>("_offer")); break;
            case "THINGS_ONE_ITEM_CURIO.PAY_GOLD":
            case "THINGS_ONE_ITEM_CURIO.TRADE_CARD":
            case "THINGS_ONE_ITEM_CURIO.SMASH_GLASS":
                preview.Relic(Stored<RelicModel>("_featuredRelic")); break;
            case "THINGS_POLITE_MAW.POWER":
                preview.Relic(Stored<RelicModel>("_offeredRelic")); break;
            case "THINGS_ROAD_NOT_TAKEN.RECOVER_SKIPPED":
            case "THINGS_ROAD_NOT_TAKEN.RECOVER_SKIPPED_FALLBACK":
                preview.Cards(Choose, (Stored<List<CardModel>>("_recoveryPreviews") ?? []).Take(3)); break;
            case "THINGS_MOONPHASE_WELL.SWITCH_RELIC":
                if (Stored<RelicModel>("_targetRelic") is { } current &&
                    rng.NextItem(p.Relics.Where(r => r.IsTradable && r != current)) is { } next)
                    preview.Note("trade", next.Title.GetFormattedText());
                break;
            case "THINGS_NARROW_GATE.REROLL":
                if (Stored<HashSet<CardModel>>("_seenCandidates") is { } seen)
                {
                    var removable = deck.Where(c => c.IsRemovable).ToArray();
                    var fresh = removable.Where(c => !seen.Contains(c)).ToList().StableShuffle(rng);
                    var previous = removable.Where(seen.Contains).ToList().StableShuffle(rng);
                    preview.Cards(Choose, fresh.Concat(previous).Take(3));
                }
                break;
            case "THINGS_STACKED_DECK.FLIP_COMPARTMENT":
                if (Stored<CardModel>("_compartmentCard") is { } card) preview.Cards(AddCard, [card]);
                break;
            case "THINGS_LENDING_VINE.ESCAPE_POTION": preview.Lose(rng.NextItem(p.Potions)); break;
            case "THINGS_LENDING_VINE.PULL":
                if (Stored<CardModel>("_grabbedCard") is { } held)
                {
                    var skipped = Stored<HashSet<CardModel>>("_skippedCards");
                    var all = deck.Where(c => c.IsRemovable).ToArray();
                    var unseen = all.Where(c => c != held && skipped?.Contains(c) != true).ToArray();
                    var other = unseen.Where(c => c.GetType() != held.GetType()).ToArray();
                    if (rng.NextItem(other.Length > 0 ? other : unseen.Length > 0 ? unseen : all) is { } grabbed)
                        preview.Note("grab", grabbed.Title);
                }
                break;
            case "THINGS_LENDING_VINE.GIVE":
                var removed = Stored<CardModel>("_grabbedCard");
                Upgrade(deck.Where(c => c != removed && c.IsUpgradable)); break;
            case "THINGS_STAR_BLANK.SHATTER_SCRAP":
            case "THINGS_DAWN_DUSK_LINE.WALK_THRESHOLD":
                preview.Cards(UpgradeCard, UpgradePair(p, rng, option == "WALK_THRESHOLD"), true); break;
            case "THINGS_BACKWARD_CLOCK.WIND_FORWARD":
                preview.Cards(UpgradeCard, deck.Where(c => c.IsUpgradable).ToList().StableShuffle(rng).Take(2), true); break;
            case "THINGS_SILVERED_GALLERY.POLISH_UPGRADE": Upgrade(deck.Where(c => c.IsUpgradable)); break;
            case "THINGS_CROOKED_COUNTERWEIGHT.SHIM_UPGRADE":
                Upgrade(deck.Where(c => c.IsUpgradable && c.Rarity is CardRarity.Basic or CardRarity.Common)); break;
            case "THINGS_CRACKED_ARMILLARY.DAYLIGHT":
                bool attacks = deck.Any(c => c.IsUpgradable && c.Type == CardType.Attack);
                Upgrade(deck.Where(c => c.IsUpgradable && (!attacks || c.Type == CardType.Attack))); break;
            case "THINGS_WARM_ROYAL_CELL.REFORGE":
                Reforge(p, rng, preview); break;
            case "THINGS_COAL_TENDER.TAKE_CHARRED":
                var pool = ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(p.UnlockState, p.RunState.CardMultiplayerConstraint)
                    .Where(c => c.Rarity != CardRarity.Token).OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToList();
                if (rng.NextItem(pool.Where(c => c.CanBeGeneratedByModifiers)) is { } chosen)
                    preview.Cards(AddCard, [chosen], true);
                else if (rng.NextItem(pool) is { } fallback) preview.Cards(AddCard, [fallback], true);
                break;
            case "THINGS_UNCLAIMED_FREIGHT.PRY_SEAL":
                if (Stored<RelicModel>("_offeredRelic") is { } offered) preview.Models(Choose, [Key(offered)]);
                break;
            case "THINGS_UNCLAIMED_FREIGHT.TAKE_RELIC":
                Freight(p, Stored<RelicModel>("_offeredRelic"), rng, preview); break;
        }
    }
}
