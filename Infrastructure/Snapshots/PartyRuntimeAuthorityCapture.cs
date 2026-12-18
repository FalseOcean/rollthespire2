using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Core.World.Beta109;

namespace RolltheSpire2.Infrastructure.Snapshots;

public static class PartyRuntimeAuthorityCapture
{
    public static OrderedPartyAuthority Capture(IRuntimeProfile profile, string seed, IReadOnlyList<ModelKey> characters,
        IReadOnlyList<SerializableUnlockState> unlocks, int ascension, string version, IReadOnlyList<string>? unlockSources = null)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (profile.ProfileId != RuntimeProfileId.Beta111 || characters.Count < 2 || unlocks.Count != characters.Count ||
            unlocks.Any(u => u is null) || characters.Any(k => !CharacterIdentity.FromKey(k).IsValid))
            throw new ArgumentException("Party.MissingOrUnsupportedAuthority");
        // Runtime capture resolves each supplied identity and its actual pools.
        // A registered Mod character is not missing authority merely by origin.
        var states = unlocks.Select(UnlockState.FromSerializable).ToArray();
        var partyRoster = characters.Select((character, slot) => (Character: character, Unlocks: states[slot])).ToArray();
        // Supplied profiles are retained. The UI may explicitly supply the full-unlock assumption; missing profiles never default here.
        var players = characters.Select((key, slot) => RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(
            profile, seed, CharacterIdentity.FromKey(key), ascension, version, characters.Count, slot,
            WorldGameMode.Multiplayer, PredictionGameModeAuthority.ExplicitRequest, states[slot], characters,
            explicitDiscoveredActs: null, partyRoster: partyRoster)).ToArray();
        var union = new UnlockState(states);
        var world = ReflectionNeowEffectSnapshotAdapter.CaptureWorld(profile, seed, CharacterIdentity.FromKey(characters[0]),
            ascension, characters.Count, 0, true, players[0].EffectAuthority, WorldGameMode.Multiplayer,
            PredictionGameModeAuthority.ExplicitRequest, version, explicitUnlockState: union, orderedCharacters: characters);
        PredictionInputObservations.Worlds.TryGetValue(world, out var unionObservation);
        var generation = world.Beta109Generation ?? throw new InvalidOperationException("Party.WorldCaptureMissing");
        var bags = players.Select(p => p.WorldAuthority?.Beta109Generation?.PlayerRelicBuckets ??
            throw new InvalidOperationException("Party.PersonalBagCaptureMissing")).ToArray();
        var provenance = unlocks.Select(u => OrderedPartyAuthority.Hash(string.Join(",", u.UnlockedEpochs.Order()) + "|" +
            string.Join(",", u.EncountersSeen.Select(k => k.ToString()).Order()) + "|" + u.NumberOfRuns)).ToArray();
        // The shared snapshot above was captured with the union of seen encounters.
        var discovery = generation.PartyBossDiscoveryOverrides;
        int exactBagPrefix = generation.SharedRelicPoolOrderExact
            ? players.TakeWhile(p => p.WorldAuthority?.Beta109Generation?.RelicInitializationExact == true).Count()
            : 0;
        generation = generation with
        {
            PartyRelicBuckets = Array.AsReadOnly(bags),
            CapturedPartyRelicBagSourcesExact = exactBagPrefix == players.Length,
            InitialRelicShuffleCount = null,
            PlayerRelicBuckets = bags[0],
            PartyHasFirstRunIronclad = characters.Select((character, slot) =>
                character == BaseGameModelKeys.Characters.Ironclad && states[slot].NumberOfRuns == 0).Any(first => first),
            SnapshotFingerprint = OrderedPartyAuthority.Hash(generation.SnapshotFingerprint + "|" + string.Join("|", provenance) + "|" +
                string.Join("|", players.Select(p => p.WorldSnapshotFingerprint)) + "|" +
                string.Join("|", discovery.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value.Serialized)))
        };
        world = world with { Beta109Generation = generation, SnapshotFingerprint = generation.SnapshotFingerprint };
        // A captured roster can carry incomplete World observations. The actual
        // requested domains decide their status; missing Boss facts must not
        // prevent independent opening information for the same party.
        // Existing shared-W compiler projection reads Context.Authority.WorldAuthority.
        // Bind the separately captured union world there, retaining P1's personal N inputs.
        // Capture all prefix facts before replacing any seat's original world.
        var initial = players.Select(p => p.WorldAuthority!.Beta109Generation!).ToArray();
        for (int slot = 0; slot < players.Length; slot++)
        {
            var personalWorld = players[slot].WorldAuthority!;
            var personal = personalWorld.Beta109Generation!;
            // The union determines which Ancient can appear. That Ancient's
            // options are evaluated against this player's deck, pools and slot.
            var contexts = ReflectionNeowEffectSnapshotAdapter.BuildBeta109AncientEventContexts(
                profile.ProfileId, generation.OrderedActCatalog, generation.SharedAncients, generation.IsVanilla,
                players[slot].EffectAuthority, personalWorld.AncientOptionRelicCatalog ?? [],
                personalWorld.AncientOptionRelicCatalogExact, generation.RunSeedRoot, generation.RunSeedRootExact,
                players[slot].Character, slot, true, personal.UnlockedCharacters, personal.UnlockedCharactersExact, generation.AncientRules);
            var proof = PersonalProof(generation, initial, slot, exactBagPrefix);
            var bound = generation with
            {
                PersonalPlayerSlot = slot,
                CharacterKey = players[slot].Character.CharacterKey,
                UnlockedCharacters = personal.UnlockedCharacters,
                UnlockedCharactersExact = personal.UnlockedCharactersExact,
                PlayerRelicBuckets = bags[slot],
                PersonalRelicProof = proof,
                CharacterRelicPoolOrderExact = personal.CharacterRelicPoolOrderExact,
                PlayerRelicPoolCompositionExact = generation.SharedRelicPoolOrderExact && personal.PlayerRelicPoolCompositionExact,
                RelicInitializationExact = generation.SharedRelicPoolOrderExact && personal.RelicInitializationExact,
                RelicShopEligibilityAuthorityExact = personal.RelicShopEligibilityAuthorityExact,
                AncientEventContexts = contexts,
                SnapshotFingerprint = OrderedPartyAuthority.Hash(generation.SnapshotFingerprint + "|owner=" + slot + "|" +
                    personal.SnapshotFingerprint + (proof is null ? "" : "|personalRelicProof=" + proof) + "|" + string.Join("|", contexts.Select(context => context.ContextFingerprint)))
            };
            players[slot] = players[slot].WithWorldAuthority(personalWorld with
            {
                // Shared world generation was captured and verified against the party
                // unlock union above. Do not relabel it with P1's partial solo-world
                // confidence; personal pools and their exactness flags stay personal.
                ActGroups = world.ActGroups,
                SharedEvents = world.SharedEvents,
                SharedAncients = world.SharedAncients,
                EncounterNumberOfRuns = world.EncounterNumberOfRuns,
                CatalogOrderExact = world.CatalogOrderExact,
                SourceAuthority = world.SourceAuthority,
                Completeness = world.Completeness,
                CaptureDiagnosticCode = world.CaptureDiagnosticCode,
                Beta109Generation = bound,
                SnapshotFingerprint = bound.SnapshotFingerprint
            });
        }
        world = players[0].WorldAuthority!;
        if (unionObservation is not null) PredictionInputObservations.Worlds.Add(world, unionObservation);
        return new OrderedPartyAuthority(players, provenance, world, unlockSources);
    }

    internal static PersonalRelicShuffleProof? PersonalProof(Beta109WorldGenerationSnapshot shared,
        IReadOnlyList<Beta109WorldGenerationSnapshot> sources, int slot, int exactPrefix)
    {
        if (exactPrefix == sources.Count || !shared.SharedRelicPoolOrderExact || !sources[slot].RelicInitializationExact)
            return null;
        if (slot < exactPrefix) return new(slot, null);
        if (shared.RngSemantics != RngSemanticProfileId.Modern113) return null;
        int calls = 0;
        for (int before = 0; before < slot; before++)
        {
            var source = sources[before];
            if (source.RelicInitializationExact) calls += source.PlayerRelicBuckets.Count;
            else if (source.ObservedPersonalRelicBucketCount is >= 0 and <= 4)
                calls += source.ObservedPersonalRelicBucketCount.Value;
            else return null;
        }
        return new(slot, calls);
    }
}
