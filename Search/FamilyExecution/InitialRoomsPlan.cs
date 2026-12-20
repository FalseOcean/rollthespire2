using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// Unknown rooms use declared opening pickups; unspecified outcomes have no
// influence. Treasure retains its actual-acquisition, same-route Exact duties.
internal sealed partial class InitialRoomsPlan
{
    internal const string Revision = "InitialRooms.DeclaredUnknownJuzu.TrackedSharedFront.20261029.v2";
    internal const int Capacity = 1 << 20;
    internal PublicOrdinalGpuExecutor CreateGpu(Godot.RenderingDevice device) =>
        new(device, "InitialRooms", Buffers, ShaderSource(), Capacity);
    internal GpuNumericalVariant NumericalVariant { get; private init; }
    internal string ActualRevision => Revision + (UnknownMonster ? ".MonsterPrefix.20261105.v1" : "") +
        (NumericalVariant == GpuNumericalVariant.NativeFloat64 ? "" : ".IntegerRne.20261025.v1") +
        (_childShuffle ? ".Modern113" : "") + (_treasureAwardCalls > 0 ? ".TreasureClaimShuffle.v1" : "");
    internal GpuNumericRequirements NumericRequirements => GpuIntegerNumerics.Requirements(NumericalVariant);
    private static readonly ulong UnknownHash = XxHash64.Hash("unknown_map_point"u8, 0);
    private static readonly ulong TreasureHash = XxHash64.Hash("treasure_room_relics"u8, 0);
    private static readonly ulong UpFrontHash = XxHash64.Hash("up_front"u8, 0);
    private readonly IRuntimeProfile _referenceProfile;
    private readonly RngSemanticProfileId _semantics;
    private readonly RolltheSpire2.Core.World.Snapshots.WorldAuthoritySnapshot? _referenceWorld;
    private readonly bool _isParty;
    private readonly bool _childShuffle;
    private readonly int _treasureAwardCalls;
    private readonly int _players;
    private readonly TreasureRelicSearchCondition? _treasure;
    private readonly int[] _lengths, _bucketLanes, _effectiveLengths, _targetLanes, _targetPositions, _removedPositions;
    private readonly bool[] _circlet;
    private readonly int _lastBucket;
    internal int UnknownPrefixCount { get; }
    internal bool UnknownMonster { get; }
    internal bool UnknownJuzuAcquired { get; }
    internal bool CoversUnknownPrefix => UnknownPrefixCount > 0;
    internal bool CoversTreasure => _treasure is not null;
    internal bool UsesChildShuffle => _childShuffle;
    internal string TreasureRemainder { get; }
    internal uint[][] Buffers { get; }

    private InitialRoomsPlan(SearchModel request, int unknown, TreasureRelicSearchCondition? treasure,
        int[] lengths, int[] lanes, int[] effectiveLengths, int[] targetLanes, int[] targetPositions,
        int[] removedPositions, bool[] circlet, int lastBucket, string remainder)
    {
        _referenceProfile = RuntimeProfileRegistry.Select(request.Detection);
        _referenceWorld = request.Authority.WorldAuthority;
        _semantics = request.Authority.VersionResolution.SemanticProfileId;
        _childShuffle = treasure is not null && RuntimeProfilePolicies.UsesChildStreamShuffle(_semantics);
        _treasureAwardCalls = treasure is null ? 0 :
            RuntimeProfilePolicies.SingleplayerTreasureAwardShuffleCalls(_semantics);
        _isParty = request.CompiledSearch.Context.Party is not null; _players = request.Authority.PlayersCount;
        UnknownPrefixCount = unknown; _treasure = treasure;
        UnknownMonster = UnknownRoomPrefixRequirements.MonsterCount(request.CompiledSearch.NormalizedQuery) > 0;
        UnknownJuzuAcquired = unknown > 0 && ExplicitOpeningRelicFacts.HasDeclaredJuzuForUnknownRooms(request.CompiledSearch.NormalizedQuery);
        _lengths = lengths; _bucketLanes = lanes; _effectiveLengths = effectiveLengths;
        _targetLanes = targetLanes; _targetPositions = targetPositions; _removedPositions = removedPositions;
        _circlet = circlet; _lastBucket = lastBucket; TreasureRemainder = remainder;
        var meta = new uint[32 + lengths.Length * 2];
        meta[0] = (uint)unknown; meta[1] = CoversTreasure ? 1u : 0u;
        meta[2] = (uint)(treasure?.StartOrdinal ?? 1); meta[3] = (uint)(treasure?.Count ?? 0);
        meta[4] = treasure?.OrderMode == TreasureRelicOrderMode.Unordered ? 1u : 0u;
        for (int slot = 0; slot < (treasure?.Count ?? 0); slot++)
            if (treasure!.Slots[slot].HasValue) meta[5] |= 1u << slot;
        meta[6] = (uint)lengths.Length; meta[7] = unchecked((uint)lastBucket);
        void Hash(int offset, ulong value) { meta[offset] = (uint)value; meta[offset + 1] = (uint)(value >> 32); }
        Hash(8, UnknownHash); Hash(10, TreasureHash); Hash(12, UpFrontHash);
        for (int i = 0; i < 3; i++) { meta[14 + i] = (uint)effectiveLengths[i]; meta[21 + i] = unchecked((uint)removedPositions[i]); }
        for (int i = 0; i < 2; i++)
        {
            meta[17 + i] = (uint)targetLanes[i]; meta[19 + i] = unchecked((uint)targetPositions[i]);
            if (circlet[i]) meta[25] |= 1u << i;
        }
        for (int i = 0; i < lengths.Length; i++) { meta[32 + i * 2] = (uint)lengths[i]; meta[33 + i * 2] = (uint)lanes[i]; }
        meta[27] = UnknownJuzuAcquired ? 1u : 0u;
        meta[28] = (uint)_treasureAwardCalls;
        Buffers = [meta, []];
    }

    internal static InitialRoomsPlan? TryCompileTreasure(SearchModel request,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64) => TryCompile(request, true, false, numericalVariant);
    internal static InitialRoomsPlan? TryCompileUnknown(SearchModel request,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64) => TryCompile(request, false, true, numericalVariant);

    internal static InitialRoomsPlan? TryCompile(SearchModel request, bool includeTreasure = true, bool includeUnknown = true,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64)
    {
        if (!CustomWorldRules.PreservesOrdinaryUnknownRooms(request.CompiledSearch.Context)) includeUnknown = false;
        if (request.CompiledSearch.Context.Party is not null)
        {
            if (!includeUnknown || !PartyInitialRooms.SupportsPrefix(request)) return null;
            int prefix = PartyInitialRooms.Prefixes(request).Select(r => r.Count).DefaultIfEmpty(0).Max();
            if (prefix == 0) return null;
            return new(request, prefix, null, [], [], new int[3], [4, 4], [-1, -1], [-1, -1, -1], new bool[2], -1,
                request.CompiledSearch.NormalizedQuery.TreasureRelics is { IsEmpty: false } ? "PartyTreasure.RetainedByExact" :
                PartyInitialRooms.HasTreasure(request) ? "InitialRooms.SinglePlayerOnly" : "") { NumericalVariant = numericalVariant };
        }
        if (request.ProfileId != RuntimeProfileId.Beta111 || request.Authority.PlayersCount != 1) return null;
        int unknown = includeUnknown ? Math.Max(request.Evaluation.FirstActUnknownEventPrefixCount,
            request.Evaluation.FirstActUnknownMonsterPrefixCount) : 0;
        var treasure = includeTreasure && request.Evaluation.TreasureRelics is { IsEmpty: false } condition ? condition : null;
        if (unknown == 0 && treasure is null) return null;
        int[] lengths = [], lanes = [], effective = new int[3], targetLanes = [4, 4], targets = [-1, -1], removed = [-1, -1, -1];
        bool[] circlet = new bool[2]; int last = -1; string remainder = "";
        if (treasure is not null)
        {
            if (ProductionQueryValidator.HasOpeningInitialRoomConditions(request.Evaluation))
            { treasure = null; remainder = "InitialRooms.OpeningTreasureRetainedByExact"; }
            else if (!TryTreasure(request, treasure, out lengths, out lanes, effective, targetLanes, targets, removed, circlet, out last, out remainder))
                treasure = null;
        }
        return unknown == 0 && treasure is null ? null : new(request, unknown, treasure,
            lengths, lanes, effective, targetLanes, targets, removed, circlet, last, remainder) { NumericalVariant = numericalVariant };
    }

    private static bool TryTreasure(SearchModel request, TreasureRelicSearchCondition condition,
        out int[] lengths, out int[] lanes, int[] effective, int[] targetLanes, int[] targets, int[] removed,
        bool[] circlet, out int last, out string issue)
    {
        lengths = []; lanes = []; last = -1;
        var world = request.Authority.WorldAuthority;
        if (world is null || !SourceAuthorityRules.SupportsExactIdentity(world.SourceAuthority) ||
            world.Completeness != SnapshotCompleteness.Complete || world.Beta109Generation?.HasOrdinaryRelicRun() != true)
        { issue = "InitialRooms.SharedBagExactAuthorityUnavailable"; return false; }
        // The fixed-position kernels cannot encode a per-run drop predicate.
        // Never drop the physical entry before the shuffle or assume it is allowed.
        if (world.Beta109Generation.SharedRelicBuckets.Any(bucket => PartyFirstChest.Lane(bucket) >= 0 &&
            bucket.OrderedEntries.Any(entry => entry.UnmodeledRunEligibility &&
                world.Beta109Generation.RemovedOpeningBagRelics?.Contains(entry.RelicKey) != true)))
        { issue = "InitialRooms.SharedDropEligibilityUnknown"; return false; }
        if (!RelicFamilyPlanCompiler.TryCompilePool(request, out var pool, out var dense, out _, out issue)) return false;
        var shared = Enumerable.Range(0, pool.BucketCount).Where(i => pool.BucketScopes[i] == 0).ToArray();
        lengths = shared.Select(i => pool.BucketLengths[i]).ToArray();
        lanes = shared.Select(i => pool.BucketKinds[i] is >= 1 and <= 3 ? pool.BucketKinds[i] - 1 : 3).ToArray();
        for (int lane = 0; lane < 3; lane++)
            if (lanes.Count(value => value == lane) != 1)
            { issue = "InitialRooms.SharedLaneMissingOrAmbiguous"; return false; }
        var removedByModifier = (world.Beta109Generation.RemovedOpeningBagRelics ?? [])
            .Where(dense.ContainsKey).Select(key => dense[key]).ToHashSet();
        var seen = new HashSet<ushort>();
        bool? allowsCandy = pool.UsesChildShuffle ? StandardOpeningRelicEligibility.AllowsLastingCandy(request.Authority) : true;
        for (int index = 0; index < shared.Length; index++)
        {
            int bucket = shared[index], lane = lanes[index];
            if (lane == 3) continue;
            effective[lane] = lengths[index];
            for (int position = 0; position < lengths[index]; position++)
            {
                ushort id = pool.DenseRelicIds[pool.BucketOffsets[bucket] + position];
                // One tracked position represents one identity. Keep duplicate
                // source identities on Exact rather than silently collapsing them.
                if (!seen.Add(id)) { issue = "InitialRooms.SharedIdentityNotUnique"; return false; }
                var entry = world.Beta109Generation.SharedRelicBuckets[index].OrderedEntries[position];
                bool? eligible = removedByModifier.Contains(id) ? false :
                    StandardOpeningRelicEligibility.AllowsEarly(entry.RelicKey, 1, allowsCandy, entry.UnmodeledRunEligibility);
                if (!eligible.HasValue)
                { issue = "InitialRooms.LastingCandyEligibilityUnavailable"; return false; }
                if (!eligible.Value)
                {
                    if (removed[lane] >= 0)
                    { issue = "InitialRooms.MultipleIneligibleRelicsInLane"; return false; }
                    removed[lane] = position; effective[lane]--;
                    continue;
                }
                for (int slot = 0; slot < condition.Count; slot++)
                    if (condition.Slots[slot] is { } target &&
                        dense.TryGetValue(target, out ushort targetId) && id == targetId)
                    { targetLanes[slot] = lane; targets[slot] = position; last = Math.Max(last, index); }
            }
        }
        for (int slot = 0; slot < condition.Count; slot++) circlet[slot] = condition.Slots[slot]?.Entry == "CIRCLET";
        issue = ""; return true;
    }

    internal bool Matches(ulong root)
    {
        if (!MatchesUnknownCategory(root, UnknownPrefixCount, UnknownJuzuAcquired, UnknownMonster)) return false;
        if (_treasure is null) return true;
        var rarity = new Beta110FastRng(unchecked(root + TreasureHash));
        Span<int> encounterLanes = stackalloc int[2], ranks = stackalloc int[2], taken = stackalloc int[3];
        taken.Clear();
        int end = _treasure.StartOrdinal + _treasure.Count - 1;
        for (int i = 0; i < end; i++)
        {
            float roll = rarity.NextFloat(); int lane = roll < .5f ? 0 : roll < .83f ? 1 : 2;
            while (lane < 3 && taken[lane] == _effectiveLengths[lane]) lane++;
            encounterLanes[i] = lane; ranks[i] = lane == 3 ? 0 : taken[lane]++;
            if (i + 1 < end && _treasureAwardCalls != 0) rarity.ConsumeShuffleSeed();
        }
        // Rarity is independent of the shared shuffle. Impossible lanes need no UpFront replay.
        for (int slot = 0; slot < _treasure.Count; slot++)
        {
            if (_treasure.Slots[slot] is null) continue;
            bool possible = false;
            for (int i = _treasure.StartOrdinal - 1; i < end; i++)
                if ((_treasure.OrderMode == TreasureRelicOrderMode.Unordered || i == _treasure.StartOrdinal - 1 + slot) &&
                    (encounterLanes[i] == _targetLanes[slot] || encounterLanes[i] == 3 && _circlet[slot])) possible = true;
            if (!possible) return false;
        }
        Span<int> positions = stackalloc int[2]; _targetPositions.AsSpan().CopyTo(positions);
        var rng = new Beta110FastRng(unchecked(root + UpFrontHash));
        for (int bucket = 0; bucket <= _lastBucket; bucket++)
        {
            int lane = _bucketLanes[bucket], removal = lane < 3 ? _removedPositions[lane] : -1;
            bool tracks = _targetLanes.Contains(lane) && lane < 3;
            if (!tracks)
            {
                if (_childShuffle) rng.ConsumeShuffleSeed();
                else rng.ConsumeUnstableShuffle(_lengths[bucket]);
                continue;
            }
            var child = _childShuffle ? rng.ForkShuffle() : default;
            ref var shuffle = ref (_childShuffle ? ref child : ref rng);
            for (int count = _lengths[bucket]; count > 1; count--)
            {
                int selected = shuffle.NextInt(count), tail = count - 1;
                for (int slot = 0; slot < 2; slot++)
                    if (_targetLanes[slot] == lane) positions[slot] = SwapPosition(positions[slot], selected, tail);
                removal = SwapPosition(removal, selected, tail);
            }
            for (int slot = 0; slot < 2; slot++)
                if (_targetLanes[slot] == lane && removal >= 0 && removal < positions[slot]) positions[slot]--;
        }
        int used = 0;
        for (int slot = 0; slot < _treasure.Count; slot++)
        {
            if (_treasure.Slots[slot] is null) continue;
            bool found = false;
            for (int i = _treasure.StartOrdinal - 1; i < end; i++)
                if ((used & (1 << i)) == 0 &&
                    (_treasure.OrderMode == TreasureRelicOrderMode.Unordered || i == _treasure.StartOrdinal - 1 + slot) &&
                    (encounterLanes[i] == 3 ? _circlet[slot] :
                        encounterLanes[i] == _targetLanes[slot] && ranks[i] == positions[slot]))
                { used |= 1 << i; found = true; break; }
            if (!found) return false;
        }
        return true;
    }
    private static int SwapPosition(int position, int selected, int tail) => position == selected ? tail : position == tail ? selected : position;

    internal static bool MatchesUnknownCategory(ulong root, int count, bool juzuAcquired, bool requireMonster) =>
        requireMonster ? MatchesUnknownMonster(root, count, juzuAcquired) : MatchesUnknown(root, count, juzuAcquired);

    private static bool MatchesUnknownMonster(ulong root, int count, bool juzuAcquired)
    {
        if (count == 0) return true;
        if (juzuAcquired) return false;
        var rng = new Beta110FastRng(unchecked(root + UnknownHash));
        for (int i = 0; i < count; i++) if (rng.NextFloat() > .1f) return false;
        return true;
    }

    internal static bool MatchesUnknown(ulong root, int count, bool juzuAcquired = false)
    {
        if (count == 0) return true;
        var rng = new Beta110FastRng(unchecked(root + UnknownHash));
        float monster = .1f, treasure = .02f, shop = .03f;
        for (int i = 0; i < count; i++)
        {
            float total = juzuAcquired ? 0f : monster; total += treasure; total += shop;
            if (rng.NextFloat() <= total) return false;
            if (!juzuAcquired) monster += .1f;
            treasure += .02f; shop += .03f;
        }
        return true;
    }

    internal bool Reference(ulong root)
    {
        if (CoversUnknownPrefix && !OrdinaryUnknownRoomPredictor.ForAct1Filter(root, UnknownPrefixCount, UnknownJuzuAcquired, _semantics)
                .Steps.All(s => s.Room == (UnknownMonster ? UnknownRoomCategory.Monster : UnknownRoomCategory.Event))) return false;
        if (_treasure is null) return true;
        var profile = _referenceProfile;
        var bags = RelicSequencePredictor.PredictFromRootHash(profile, root, "root-hash:" + root, _referenceWorld);
        var prediction = TreasureRelicPredictor.Predict(profile, root, bags, [], _treasure.StartOrdinal + _treasure.Count - 1);
        if (prediction.Status != SeedDomainEvaluationStatus.Evaluated || prediction.Precision != PredictionPrecision.Exact)
            throw new InvalidDataException("InitialRooms.CompiledReferenceAuthorityChanged:" + prediction.IssueCode);
        int used = 0;
        for (int slot = 0; slot < _treasure.Count; slot++)
        {
            if (_treasure.Slots[slot] is not { } target) continue;
            var found = prediction.Entries.FirstOrDefault(e => e.RelicKey == target && e.EncounterOrdinal >= _treasure.StartOrdinal &&
                e.EncounterOrdinal < _treasure.StartOrdinal + _treasure.Count &&
                (_treasure.OrderMode == TreasureRelicOrderMode.Unordered || e.EncounterOrdinal == _treasure.StartOrdinal + slot) &&
                (used & (1 << e.EncounterOrdinal)) == 0);
            if (found is null) return false;
            used |= 1 << found.EncounterOrdinal;
        }
        return true;
    }

    internal string ShaderSource()
    {
        string source = PublicOrdinalGpuExecutor.ShaderSource("InitialRoomsFamily.comp.glsl");
        if (_childShuffle) source = source.Replace("#version 450", "#version 450\n#define RT2_TREASURE_CHILD_SHUFFLE 1", StringComparison.Ordinal);
        if (UnknownMonster) source = UnknownRoomPrefixGpuSource.RequireMonster(source, 27);
        return NumericalVariant == GpuNumericalVariant.NativeFloat64 ? source : InitialRoomsGpuNumericalSource.Adapt(source);
    }
}
