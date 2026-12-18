using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Effects.Snapshots;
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
    private readonly ConcurrentDictionary<(ModelKey,bool),PersonalTemplate> _variants = new();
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

    internal string GameAssemblySha256 => _header.GameAssemblySha256;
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
            return new PersonalTemplate(Read<Variants>(input));
        });
        var authority = variants.Read(VariantKey(players, slot, ascension))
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

    // The same template serves many ascensions and seats. Only share ordered lists
    // inside that resource. Version, character, mode and native source never cross
    // this boundary, even if their counts and catalogue fingerprints happen to agree.
    private sealed class PersonalTemplate(Variants source)
    {
        private static readonly string[] PoolNames =
        [
            nameof(NeowEffectAuthoritySnapshot.CharacterRewardPool),
            nameof(NeowEffectAuthoritySnapshot.TransformPool),
            nameof(NeowEffectAuthoritySnapshot.ColorlessRewardPool),
            nameof(NeowEffectAuthoritySnapshot.MerchantColorlessOrderedPool),
            nameof(NeowEffectAuthoritySnapshot.OtherCharacterPools)
        ];
        private static readonly Change[] OmitPools = PoolNames.Select(name =>
            new Change(["EffectAuthority", name], JsonSerializer.SerializeToElement<object?>(null))).ToArray();

        private CardPools? _pools;

        private sealed record CardPools(
            IReadOnlyList<NeowEffectCardSnapshot> Character,
            IReadOnlyList<NeowEffectCardSnapshot> Transform,
            IReadOnlyList<NeowEffectCardSnapshot> Colorless,
            IReadOnlyList<NeowEffectCardSnapshot> Merchant,
            IReadOnlyList<CharacterCardPoolSnapshot> Others);

        private static CardPools? Capture(NeowEffectAuthoritySnapshot effects)
        {
            if (effects.CharacterRewardPool is not { } own || effects.TransformPool is not { } transform ||
                effects.ColorlessRewardPool is not { } neutral || effects.MerchantColorlessOrderedPool is not { } merchant ||
                effects.OtherCharacterPools is not { } others || others.Any(p => p?.Cards is null)) return null;
            // Only share complete ordered records. A different instance ID or a
            // changed eligibility flag also makes two projections distinct.
            var character = Freeze(own);
            var colorless = Freeze(neutral);
            return new CardPools(character, own.SequenceEqual(transform) ? character : Freeze(transform),
                colorless, neutral.SequenceEqual(merchant) ? colorless : Freeze(merchant),
                Array.AsReadOnly(others.Select(p => p with { Cards = Freeze(p.Cards) }).ToArray()));

            static IReadOnlyList<NeowEffectCardSnapshot> Freeze(IReadOnlyList<NeowEffectCardSnapshot> cards) =>
                Array.AsReadOnly(cards.ToArray());
        }

        private static bool ChangesPoolInputs(Change change) => change.Path switch
        {
            [] or ["EffectAuthority"] => true,
            ["EffectAuthority", var field, ..] => PoolNames.Contains(field) || field == "UnlockFingerprint",
            ["SupportEvidence" or "AllCharacterCardPoolsUnlocked" or "SourceAuthority" or "IsVanilla", ..] => true,
            _ => false
        };

        public RuntimeContextAuthoritySnapshot? Read(string key)
        {
            var changes = source.Changes[key];
            if (changes.Any(ChangesPoolInputs))
                return ReadPlayer(source.Template, changes);

            // Decode a first seat normally. Later seats can omit the same five
            // unchanged arrays when applying their native differences.
            var pools = Volatile.Read(ref _pools);
            var seat = ReadPlayer(source.Template, pools is null ? changes : [.. changes, .. OmitPools]);
            if (seat?.EffectAuthority is not { } effects) return seat;
            if (pools is null)
            {
                if (!seat.IsVanilla || Capture(effects) is not { } observed) return seat;
                pools = Interlocked.CompareExchange(ref _pools, observed, null) ?? observed;
            }
            effects = effects with
            {
                CharacterRewardPool = pools.Character, TransformPool = pools.Transform,
                ColorlessRewardPool = pools.Colorless, MerchantColorlessOrderedPool = pools.Merchant,
                OtherCharacterPools = pools.Others
            };
            // This is the original capture. WithEffectAuthority would instead retain a
            // projection origin with missing pools for diagnostics and later replay.
            return new RuntimeContextAuthoritySnapshot(seat.Character, seat.Ascension, seat.PlayerSlotIndex,
                seat.PlayersCount, seat.NoRunModifiers, seat.VanillaNeowCatalogExact, seat.AllCharacterCardPoolsUnlocked,
                seat.UnlockedCommonCards, seat.UnlockedUncommonCards, seat.GameVersion, seat.ProfileId, seat.IsVanilla,
                seat.SourceModId, seat.SourceAssembly, seat.SourceAuthority, seat.Completeness, seat.ResolutionStatus,
                effects, seat.WorldAuthority, seat.PredictionGameMode, seat.PredictionGameModeAuthority,
                seat.SupportEvidence, seat.AvailableCardIdentities, seat.CapturedNeowOffers);
        }
    }

    private static RuntimeContextAuthoritySnapshot? ReadPlayer(JsonElement template, Change[] changes)
    {
        ReadOnlySpan<byte> original = JsonMarshal.GetRawUtf8Value(template);
        var options = ProductionSearchReplay.JsonOptions;
        if (changes.Length == 0) return JsonSerializer.Deserialize<RuntimeContextAuthoritySnapshot>(original, options);

        // The pack generator replaces disjoint members of the template. Locate
        // their encoded ranges before copying, so unchanged pools pass through
        // as UTF-8 and the serializer reads the requested native capture once.
        var patches = new (int Offset, int Length, JsonElement Value)[changes.Length];
        int size = original.Length;
        for (int i = 0; i < changes.Length; i++)
        {
            var change = changes[i];
            var member = template;
            foreach (var name in change.Path) member = member.GetProperty(name);
            var old = JsonMarshal.GetRawUtf8Value(member);
            if (!original.Overlaps(old, out int offset))
                throw new InvalidDataException("Ordinary change outside its template");
            patches[i] = (offset, old.Length, change.Value);
            size = checked(size - old.Length + JsonMarshal.GetRawUtf8Value(change.Value).Length);
        }
        Array.Sort(patches, static (left, right) => left.Offset.CompareTo(right.Offset));
        var encoded = GC.AllocateUninitializedArray<byte>(size);
        Span<byte> destination = encoded;
        int copied = 0;
        foreach (var patch in patches)
        {
            if (patch.Offset < copied) throw new InvalidDataException("Overlapping ordinary snapshot changes");
            var unchanged = original[copied..patch.Offset];
            unchanged.CopyTo(destination);
            var replacement = JsonMarshal.GetRawUtf8Value(patch.Value);
            replacement.CopyTo(destination[unchanged.Length..]);
            destination = destination[(unchanged.Length + replacement.Length)..];
            copied = patch.Offset + patch.Length;
        }
        original[copied..].CopyTo(destination);
        return JsonSerializer.Deserialize<RuntimeContextAuthoritySnapshot>(encoded, options);
    }

    internal static string VariantFile(ModelKey key, bool party) => key.Entry + (party ? "-party" : "-solo");
    internal static string VariantKey(int players, int slot, int ascension) => $"{players}/{slot}/{ascension}";
    internal static T Read<T>(Stream input)
    {
        using var br = new BrotliStream(input, CompressionMode.Decompress, leaveOpen:true);
        return JsonSerializer.Deserialize<T>(br, ProductionSearchReplay.JsonOptions) ?? throw new InvalidDataException(typeof(T).Name);
    }
}
