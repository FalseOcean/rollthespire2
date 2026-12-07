using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots.RuntimeAuthority;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("OrdinarySearchDataGenerator")]

namespace RolltheSpire2.Infrastructure.Snapshots;

// Only these versioned, native-captured resources supply ordinary search. No ModelDb,
// save-manager, mod, lobby or singleton access occurs when resolving a request.
internal sealed class OrdinarySearchData
{
    internal sealed record Header(string GameAssemblySha256, RuntimeAuthoritySnapshot RuntimeAuthority, RuntimeEncounterCatalogSnapshot Encounters,
        ModelKey[] Characters, CharacterStartingDeckSnapshot[] StartingDecks, string[] Epochs, ModelKey[] Seen,
        int Runs, string UnlockProvenance, Dictionary<string,MorphicGroveTarget[]> InitialTargets);
    internal sealed record Change(string[] Path, JsonElement Value);
    internal sealed record Variants(JsonElement Template, Dictionary<string,Change[]> Changes);

    private static readonly ConcurrentDictionary<string,OrdinarySearchData> Loaded = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(ModelKey,bool),Variants> _variants = new();
    // Switching seats or reopening estimates commonly asks for the same large DTO.
    // Keep a bounded number of immutable native captures, independently per version.
    private readonly Dictionary<(ModelKey,int,int,int),RuntimeContextAuthoritySnapshot> _recent = new();
    private readonly Queue<(ModelKey,int,int,int)> _order = new();
    private readonly Header _header;
    private readonly Func<string,Stream> _open;

    internal OrdinarySearchData(Header header, Func<string,Stream> open)
    {
        _header = header;
        _open = open;
    }

    internal static bool TryGet(string exactVersion, out OrdinarySearchData data)
    {
        data = null!;
        if (string.IsNullOrWhiteSpace(exactVersion)) return false;
        if (Loaded.TryGetValue(exactVersion, out data!)) return true;
        var assembly = typeof(OrdinarySearchData).Assembly;
        string prefix = "RolltheSpire2.OrdinarySearch." + exactVersion + "-";
        using var stream = assembly.GetManifestResourceStream(prefix + "header.br");
        if (stream is null) return false;
        var header = Read<Header>(stream);
        if (header.RuntimeAuthority.GameVersion != exactVersion) throw new InvalidDataException("Ordinary version mismatch");
        data = Loaded.GetOrAdd(exactVersion, new OrdinarySearchData(header,
            name => assembly.GetManifestResourceStream(prefix + name + ".br") ?? throw new InvalidDataException(prefix + name)));
        return true;
    }

    internal RuntimeAuthoritySnapshot RuntimeAuthority => _header.RuntimeAuthority;
    internal RuntimeEncounterCatalogSnapshot Encounters => _header.Encounters;
    internal IReadOnlyList<ModelKey> Characters => _header.Characters;
    internal IReadOnlyList<CharacterStartingDeckSnapshot> StartingDecks => _header.StartingDecks;
    internal SerializableUnlockState FullUnlocks() => new()
    {
        UnlockedEpochs = _header.Epochs.ToList(), EncountersSeen = _header.Seen.Select(k => new ModelId(k.Category,k.Entry)).ToList(),
        NumberOfRuns = _header.Runs
    };

    internal IReadOnlyList<MorphicGroveTarget> InitialBasicTargets(ModelKey character, int players, int count, bool assumeAuthoredOpportunities)
    {
        if (count is < 1 or > 2 || players is < 1 or > SeedPredictionInputLimits.MaximumPlayers)
            throw new ArgumentOutOfRangeException();
        return _header.InitialTargets[TargetKey(character, players, assumeAuthoredOpportunities)].Take(count).ToArray();
    }

    internal static string TargetKey(ModelKey character, int players, bool authored) => $"{character.Serialized}/{players > 1}/{authored}";
    internal RuntimeContextAuthoritySnapshot Solo(ModelKey character, int ascension) => Personal(character, ascension, 1, 0);

    internal OrderedPartyAuthority Party(IReadOnlyList<ModelKey> characters, int ascension)
    {
        if (characters.Count is < 2 or > SeedPredictionInputLimits.MaximumPlayers)
            throw new ArgumentOutOfRangeException(nameof(characters));
        var players = characters.Select((key, slot) => Personal(key, ascension, characters.Count, slot)).ToArray();
        var lobby = characters.Select((key, slot) => new Beta109LobbyPlayerSnapshot(slot, key, false, true)).ToArray();
        var bags = players.Select(p => p.WorldAuthority!.Beta109Generation!.PlayerRelicBuckets).ToArray();
        var shared = players[0].WorldAuthority!.Beta109Generation!;
        string rosterIdentity = OrderedPartyAuthority.Hash(string.Join("|", players.Select(p => p.WorldSnapshotFingerprint)));
        for (int slot = 0; slot < players.Length; slot++)
        {
            var world = players[slot].WorldAuthority!;
            var own = world.Beta109Generation!;
            // Full unlocks make the union identical in every seat. Source order remains
            // significant for lobby selection and initializing each personal relic bag.
            var bound = shared with
            {
                LobbyPlayers = lobby, PartyRelicBuckets = bags, PlayerRelicBuckets = bags[slot],
                UnlockFingerprint = OrderedPartyAuthority.Hash(shared.UnlockFingerprint + "|" + rosterIdentity),
                PersonalPlayerSlot = slot, CharacterKey = own.CharacterKey, AncientEventContexts = own.AncientEventContexts,
                UnlockedCharacters = own.UnlockedCharacters, UnlockedCharactersExact = own.UnlockedCharactersExact,
                SnapshotFingerprint = OrderedPartyAuthority.Hash(rosterIdentity + "|" + slot)
            };
            players[slot] = players[slot].WithWorldAuthority(world with { Beta109Generation = bound, SnapshotFingerprint = bound.SnapshotFingerprint });
        }
        return new(players, Enumerable.Repeat(_header.UnlockProvenance, players.Length).ToArray(), players[0].WorldAuthority!,
            Enumerable.Repeat("AssumedFullyUnlocked", players.Length).ToArray());
    }

    private RuntimeContextAuthoritySnapshot Personal(ModelKey character, int ascension, int players, int slot)
    {
        if (!Characters.Contains(character) || ascension is < 0 or > SeedPredictionInputLimits.MaximumAscension)
            throw new ArgumentOutOfRangeException();
        var request = (character,ascension,players,slot);
        lock (_recent)
            if (_recent.TryGetValue(request, out var hit)) return hit;
        var variants = _variants.GetOrAdd((character,players > 1), key =>
        {
            using var input = _open(VariantFile(key.Item1, key.Item2));
            return Read<Variants>(input);
        });
        var node = JsonNode.Parse(variants.Template.GetRawText())!;
        foreach (var change in variants.Changes[VariantKey(players, slot, ascension)])
        {
            var parent = node;
            foreach (string member in change.Path[..^1]) parent = parent[member]!;
            parent[change.Path[^1]] = JsonNode.Parse(change.Value.GetRawText());
        }
        var authority = node.Deserialize<RuntimeContextAuthoritySnapshot>(ProductionSearchReplay.JsonOptions)
            ?? throw new InvalidDataException("Missing ordinary player authority");
        if (authority.Character.CharacterKey != character || authority.Ascension != ascension || authority.PlayersCount != players ||
            authority.PlayerSlotIndex != slot || authority.GameVersion != RuntimeAuthority.GameVersion)
            throw new InvalidDataException("Ordinary capture does not match the requested seat");
        lock (_recent)
        {
            if (_recent.TryGetValue(request, out var hit)) return hit;
            if (_recent.Count >= 16) _recent.Remove(_order.Dequeue());
            _recent.Add(request,authority);
            _order.Enqueue(request);
        }
        return authority;
    }

    internal static string VariantFile(ModelKey key, bool party) => key.Entry + (party ? "-party" : "-solo");
    internal static string VariantKey(int players, int slot, int ascension) => $"{players}/{slot}/{ascension}";
    internal static T Read<T>(Stream input)
    {
        using var br = new BrotliStream(input, CompressionMode.Decompress, leaveOpen:true);
        return JsonSerializer.Deserialize<T>(br, ProductionSearchReplay.JsonOptions) ?? throw new InvalidDataException(typeof(T).Name);
    }
}
