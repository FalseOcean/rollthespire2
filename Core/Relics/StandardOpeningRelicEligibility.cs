using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Relics;

internal static class StandardOpeningRelicEligibility
{
    internal static readonly ModelKey LastingCandy = new("RELIC", "LASTING_CANDY");

    // Standard early-run RelicModel.IsAllowedInternal. Filtering happens on
    // draw, after shuffling. The shop filter is an additional predicate.
    internal static bool? AllowsEarly(ModelKey key, int players, bool? candy, bool unknownRule = false)
    {
        if (unknownRule) return null;
        if (key == LastingCandy) return candy;
        if (key == BaseGameModelKeys.Relics.MassiveScroll) return players > 1;
        if (key == BaseGameModelKeys.Relics.SilverCrucible || key == BaseGameModelKeys.Relics.WingedBoots)
            return players == 1;
        return true;
    }

    internal static bool? AllowsCapsuleDrop(Core.Effects.Snapshots.NeowEffectRelicSnapshot relic, RuntimeContextAuthoritySnapshot authority)
    {
        if (!string.IsNullOrWhiteSpace(relic.SourceModId) || !string.Equals(relic.SourceAssembly, "sts2", StringComparison.OrdinalIgnoreCase))
            return relic.UsesDefaultDropEligibility == true ? true : null;
        return relic.RelicKey == LastingCandy ? AllowsLastingCandy(authority) : true;
    }

    // Lasting Candy's 0.113 opening eligibility depends on the roster.
    // Raw bag order is independent of the eligibility check.
    internal static bool? AllowsLastingCandy(RuntimeContextAuthoritySnapshot authority) =>
        authority.PlayersCount == 1
            ? AllowsLastingCandy(authority.Character.CharacterKey, authority.SupportEvidence.Unlock.NumberOfRuns)
            : InParty(authority.WorldAuthority?.Beta109Generation, authority.PlayerSlotIndex,
                authority.Character.CharacterKey, authority.SupportEvidence.Unlock.NumberOfRuns);

    internal static bool? AllowsLastingCandy(WorldAuthoritySnapshot world)
    {
        if (world.Beta109Generation is not { } generation) return null;
        // The shared maximum provides no first-run fact for an individual seat.
        return generation.IsMultiplayer
            ? InParty(generation, generation.PersonalPlayerSlot, generation.CharacterKey, null)
            : AllowsLastingCandy(generation.CharacterKey, world.EncounterNumberOfRuns);
    }

    private static bool? AllowsLastingCandy(ModelKey character, int? runs) =>
        character == BaseGameModelKeys.Characters.Ironclad ? runs.HasValue ? runs > 0 : null : true;

    private static bool? InParty(Beta109WorldGenerationSnapshot? generation, int slot, ModelKey character, int? runs)
    {
        if (generation?.PartyHasFirstRunIronclad is bool any) return !any;
        bool? own = AllowsLastingCandy(character, runs);
        if (own == false) return false;
        return generation is { HasExactPartyRoster: true } && generation.LobbyPlayers.All(p =>
            p.Slot == slot || p.CharacterKey != BaseGameModelKeys.Characters.Ironclad) ? own : null;
    }
}
