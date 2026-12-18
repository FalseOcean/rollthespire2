using System.Collections.Immutable;
using MegaCrit.Sts2.Core.Models;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Compatibility.ModPrediction.Things;

internal static class ThingsEncounters
{
    // One Niche draw per initial monster. Slots include future summons
    // (e.g. 7 for Chromatic Slime, 13 on the galleon), so counting slots
    // would quietly change later rolls. Never spawn monsters to count them.
    internal static ImmutableDictionary<ModelKey, int> Observe(IEnumerable<PredictorEncounterDefinition> encounters, int seats)
    {
        var counts = ImmutableDictionary.CreateBuilder<ModelKey, int>();
        foreach (var definition in encounters)
        {
            var key = definition.Key;
            if (!key.Entry.StartsWith("THINGS_", StringComparison.Ordinal)) continue;
            var type = ModelDb.GetById<EncounterModel>(new(key.Category, key.Entry)).GetType();
            if (type.Namespace == "STS2_Things.Encounters" && InitialCount(type.Name, seats) is { } n) counts[key] = n;
        }
        return counts.ToImmutable();
    }

    internal static int? InitialCount(string name, int seats) => name switch
    {
        "ThingsArsonistEncounter" or "ThingsBloodwingMothNormal" or "ThingsBrakeFiendEncounter" or
        "ThingsCaveMawWeak" or "ThingsChromaticSlimeWeak" or "ThingsCoalbellyFurnaceEncounter" or
        "ThingsEclipseDevourerEncounter" or "ThingsFleetingEchoWeak" or "ThingsFoghornSignalmanEncounter" or
        "ThingsGildedScarabEncounter" or "ThingsGreedyTomeElite" or "ThingsHangingCocoonWeak" or
        "ThingsLagavulinHatchlingWeak" or "ThingsLanternSnufferEncounter" or "ThingsLeechMotherEncounter" or
        "ThingsQuirkyHopperWeak" or "ThingsRadioJellyfishElite" or "ThingsReverseSalamanderElite" or
        "ThingsScalePeelerWeak" or "ThingsSoulRoesEncounter" or "ThingsTetraConstructWeak" or
        "ThingsTimewarpPocketwatchEncounter" or "ThingsTwinAstrolabeEncounter" => 1,
        "ThingsCaveMawLanternEncounter" or "ThingsCorridorMasonEncounter" or "ThingsDiningCarWaiterEncounter" or
        "ThingsHangingWormsWeak" or "ThingsLanternFishWeak" or "ThingsMisprintTypeImpsWeak" or
        "ThingsMycorrhizalTwinsElite" or "ThingsRobberyFakeMerchantEncounter" or "ThingsSanguineLeechWeak" or
        "ThingsSunMoonTotemsEncounter" or "ThingsTicketInspectorEncounter" or "ThingsUnframedPortraitEncounter" => 2,
        "ThingsCorsairGalleonEncounter" or "ThingsHumanFaceColumnEncounter" or "ThingsLanternFishEncounter" or
        "ThingsLanternSpongeEncounter" or "ThingsSanguineLeechEncounter" or "ThingsScalePeelerEncounter" or
        "ThingsSilkMothTrio" or "ThingsSilkSnailEncounter" or "ThingsSnailTrioWeak" or "ThingsSpongeLeechEncounter" or
        "ThingsStainedGlassSparrowsWeak" or "ThingsTeapotCrabSeagullEncounter" => 3,
        "ThingsVakuuRemnantElite" => Math.Clamp(seats, 1, 4),
        _ => null
    };
}
