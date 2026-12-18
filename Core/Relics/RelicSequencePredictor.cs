using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Relics;

/// <summary>
/// Pure dual-profile replay of initial RelicGrabBag population. This type only
/// consumes canonical seed text and immutable authority DTOs. It never accesses
/// Godot, ModelDb, RunState, Player, game RNG, Obtain, or AfterObtained.
/// </summary>
public static class RelicSequencePredictor
{
    private const string UpFrontStream = "up_front";
    private static readonly string[] LaneRarities = { "Common", "Uncommon", "Rare", "Shop" };

    public static RelicSequencePredictionResult Predict(
        IRuntimeProfile profile,
        string canonicalSeed,
        WorldAuthoritySnapshot? worldAuthority,
        int previewCount = 5)
    {
        ArgumentNullException.ThrowIfNull(profile);
        previewCount = Math.Clamp(previewCount, 1, 10);

        if (!profile.SupportsSeedRng)
            return RelicSequencePredictionResult.Unsupported(profile.ProfileId, "RelicSequenceProfileRngUnsupported");
        if (worldAuthority is null)
            return RelicSequencePredictionResult.Unknown(profile.ProfileId, "MissingRelicSequenceWorldAuthority");
        if (worldAuthority.CapturedProfileId != profile.ProfileId)
            return RelicSequencePredictionResult.Unknown(
                profile.ProfileId,
                "RelicSequenceProfileMismatch",
                worldAuthority.SnapshotFingerprint,
                worldAuthority.CatalogFingerprint);
        if (string.IsNullOrWhiteSpace(canonicalSeed))
            return RelicSequencePredictionResult.Unknown(
                profile.ProfileId,
                "MissingCanonicalSeed",
                worldAuthority.SnapshotFingerprint,
                worldAuthority.CatalogFingerprint);

        return profile.ProfileId switch
        {
            RuntimeProfileId.Stable107 => PredictLegacy(profile, canonicalSeed, worldAuthority, previewCount),
            RuntimeProfileId.Beta109 or RuntimeProfileId.Beta110 or RuntimeProfileId.Beta111 =>
                PredictModern(profile, canonicalSeed, worldAuthority, previewCount),
            _ => RelicSequencePredictionResult.Unsupported(profile.ProfileId, "RelicSequenceProfileUnsupported")
        };
    }

    private static RelicSequencePredictionResult PredictLegacy(
        IRuntimeProfile profile,
        string canonicalSeed,
        WorldAuthoritySnapshot world,
        int previewCount)
    {
        if (!world.HasExactLegacyFoundation)
            return Unknown(world, profile.ProfileId, "MissingStable107RelicSequenceFoundation");
        if (world.SharedRelicPoolSource is null || world.CharacterRelicPoolSource is null)
            return Unknown(world, profile.ProfileId, "MissingStable107RelicSourcePools");

        RelicCatalogEntry[] shared = ConvertLegacySource(world.SharedRelicPoolSource, out string sharedIssue);
        if (sharedIssue.Length > 0) return Unknown(world, profile.ProfileId, sharedIssue);
        RelicCatalogEntry[] character = ConvertLegacySource(world.CharacterRelicPoolSource, out string characterIssue);
        if (characterIssue.Length > 0) return Unknown(world, profile.ProfileId, characterIssue);

        IReadOnlyList<RelicBucket> sharedBuckets = BuildBuckets(shared, filterPlayerRarities: false);
        IReadOnlyList<RelicBucket> playerBuckets = BuildBuckets(shared.Concat(character), filterPlayerRarities: true);
        return Replay(profile, canonicalSeed, world, sharedBuckets, playerBuckets, previewCount,
            "stable107.relic-grab-bag.direct-donor-audit");
    }

    internal static RelicSequencePredictionResult PredictFromRootHash(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        WorldAuthoritySnapshot? worldAuthority,
        int previewCount = 5)
    {
        ArgumentNullException.ThrowIfNull(profile);
        previewCount = Math.Clamp(previewCount, 1, 10);
        if (!profile.SupportsSeedRng)
            return RelicSequencePredictionResult.Unsupported(profile.ProfileId, "RelicSequenceProfileRngUnsupported");
        if (!RuntimeProfilePolicies.IsModernCore(profile.ProfileId))
            return RelicSequencePredictionResult.Unsupported(profile.ProfileId, "RelicSequenceRootHashProfileUnsupported");
        if (worldAuthority is null)
            return RelicSequencePredictionResult.Unknown(profile.ProfileId, "MissingRelicSequenceWorldAuthority");
        if (worldAuthority.CapturedProfileId != profile.ProfileId)
            return RelicSequencePredictionResult.Unknown(
                profile.ProfileId,
                "RelicSequenceProfileMismatch",
                worldAuthority.SnapshotFingerprint,
                worldAuthority.CatalogFingerprint);
        return PredictModern(profile, rootHash, seedIdentity, worldAuthority, previewCount);
    }

    private static RelicSequencePredictionResult PredictModern(
        IRuntimeProfile profile,
        string canonicalSeed,
        WorldAuthoritySnapshot world,
        int previewCount) =>
        PredictModern(profile, profile.ComputeRootSeed(canonicalSeed), canonicalSeed, world, previewCount);

    private static RelicSequencePredictionResult PredictModern(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        WorldAuthoritySnapshot world,
        int previewCount)
    {
        Beta109WorldGenerationSnapshot? modern = world.Beta109Generation;
        if (modern is null || modern.Profile != profile.ProfileId ||
            !RuntimeProfilePolicies.IsModernCore(modern.Profile))
            return Unknown(world, profile.ProfileId, "MissingModernRelicSequenceGenerationAuthority");
        // ProjectForRootHash binds both modern streams to the supplied root.
        // The bag sources and their eligibility flags come from the unchanged capture.
        string fingerprint = Beta109WorldSnapshotProjector.FingerprintForRootHash(modern, rootHash, seedIdentity);
        if (!modern.AppliedReplayAssumptions && modern.InitialRelicReplayAssumption.Length != 0)
            return Unknown(world, profile.ProfileId, modern.InitialRelicReplayAssumption);
        bool bestEffort = profile.ProfileId == RuntimeProfileId.Beta111 &&
            (world.SourceAuthority == SourceAuthority.ModdedRuntimeBestEffort || !modern.NoUnknownHooksOrModifiers);
        // The enclosing world catalog may be partial solely because encounter
        // or event data is unavailable. Relics have their own captured sources.
        bool scopedRuntime = modern.RngSemantics == RngSemanticProfileId.Modern113 && modern.DirectSourceAudited &&
            world.SourceAuthority == SourceAuthority.Incomplete && modern.HasOrdinaryRelicRun();
        if (!bestEffort && !scopedRuntime && (!SourceAuthorityRules.SupportsExactIdentity(world.SourceAuthority) ||
            world.Completeness != SnapshotCompleteness.Complete))
            return Unknown(world, profile.ProfileId, "MissingModernRelicSequenceSourceAuthority");
        if (!(modern.GameMode == WorldGameMode.Singleplayer && !modern.IsMultiplayer && modern.PlayerCount == 1) &&
            !modern.HasPersonalRelicShuffleInputs(allowCountedPrefix: true))
            return Unknown(world, profile.ProfileId, "ModernRelicSequencePartyAuthorityMissing");
        // Shared bags are populated first. A missing personal pool cannot
        // change those shuffles. An unexplained initialization failure can.
        bool personalMissing = !modern.CharacterRelicPoolOrderExact || !modern.PlayerRelicPoolCompositionExact ||
            modern.PlayerRelicBuckets.Any(b => !b.OrderExact);
        if (!modern.SharedRelicPoolOrderExact || !modern.RelicRarityAuthorityExact ||
            !modern.RelicInitializationExact && !personalMissing)
            return Unknown(world, profile.ProfileId, "MissingModernRelicInitializationAuthority");
        if (!modern.NoUnknownHooksOrModifiers && !bestEffort)
            return Unknown(world, profile.ProfileId, "UnknownModernRelicSequenceHooksOrModifiers");
        IReadOnlyList<RelicBucket>? shared = ConvertModernBuckets(modern.SharedRelicBuckets, out string sharedIssue);
        if (shared is null) return Unknown(world, profile.ProfileId, sharedIssue);
        IReadOnlyList<RelicBucket>? player = ConvertModernBuckets(modern.PlayerRelicBuckets, out string playerIssue);
        if (personalMissing) playerIssue = "MissingModernPersonalRelicPool";
        if (playerIssue.Length != 0) player = [];

        bool validationAccepted = profile.ProfileId switch
        {
            RuntimeProfileId.Beta109 => true,
            RuntimeProfileId.Beta110 => Beta110ValidationAuthority.RelicEventSequenceAccepted,
            RuntimeProfileId.Beta111 => Beta111ValidationAuthority.RuntimeAccepted,
            _ => false
        };
        string evidenceCode = modern.RngSemantics == RngSemanticProfileId.Modern113
            ? "beta113.relic-grab-bag.child-stream-shuffle" : profile.ProfileId switch
        {
            RuntimeProfileId.Beta111 => "beta111.relic-grab-bag.shared-modern-semantic-compatible",
            RuntimeProfileId.Beta110 => "beta110.relic-grab-bag.shared-modern-source-audit",
            _ => "beta109.relic-grab-bag.direct-source-delta-audit"
        };
        return Replay(profile, seedIdentity, scopedRuntime ? world with { SourceAuthority = SourceAuthority.OfficialRuntimeExact } : world,
            shared, player ?? [], previewCount,
            evidenceCode,
            personalIssue: playerIssue,
            rootOverride: rootHash,
            authorityFingerprintOverride: fingerprint,
            productionValidated: validationAccepted);
    }

    private static RelicSequencePredictionResult Replay(
        IRuntimeProfile profile,
        string canonicalSeed,
        WorldAuthoritySnapshot world,
        IReadOnlyList<RelicBucket> sharedBuckets,
        IReadOnlyList<RelicBucket> playerBuckets,
        int previewCount,
        string evidenceCode,
        ulong? rootOverride = null,
        string? authorityFingerprintOverride = null,
        bool productionValidated = true,
        string personalIssue = "")
    {
        ulong root = rootOverride ?? profile.ComputeRootSeed(canonicalSeed);
        var rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(root, UpFrontStream));
        var semantics = world.Beta109Generation?.RngSemantics ?? RngSemanticProfileId.Modern110;
        foreach (RelicBucket bucket in sharedBuckets)
        {
            rng.UnstableShuffle(bucket.Entries, semantics);
        }
        if (world.Beta109Generation is { IsMultiplayer: true } party)
        {
            // RunState populates every personal bag in slot order with the same UpFront stream.
            // These are initial snapshots; later pickups never mutate the displayed sequences.
            if (party.PersonalRelicProof?.PrecedingChildShuffles is int calls) rng.Advance(calls);
            else
                for (int slot = 0; slot < party.PersonalPlayerSlot; slot++)
                    foreach (var bucket in party.PartyRelicBuckets[slot])
                        rng.ConsumeUnstableShuffle(bucket.OrderedRelics.Count, semantics);
        }
        foreach (RelicBucket bucket in playerBuckets)
        {
            rng.UnstableShuffle(bucket.Entries, semantics);
        }

        // Native modifier removals operate on populated deques and preserve every prior shuffle.
        if (world.Beta109Generation?.RemovedOpeningBagRelics is { Count: > 0 } removed)
            foreach (var bucket in sharedBuckets.Concat(playerBuckets))
                bucket.Entries.RemoveAll(entry => removed.Contains(entry.RelicKey));

        PredictionPrecision precision = productionValidated
            ? PredictionPrecision.Exact
            : PredictionPrecision.Partial;
        SourceAuthority resultAuthority = productionValidated
            ? world.SourceAuthority
            : SourceAuthority.Incomplete;
        SnapshotCompleteness resultCompleteness = productionValidated
            ? SnapshotCompleteness.Complete
            : SnapshotCompleteness.Partial;

        (int Certain, int Possible)? shopStockCount = null;
        var lanes = new List<RelicSequenceLaneResult>(LaneRarities.Length);
        foreach (string rarity in personalIssue.Length == 0 ? LaneRarities : Array.Empty<string>())
        {
            RelicBucket? bucket = playerBuckets.FirstOrDefault(item => RarityEquals(item.RarityCode, rarity));
            bool isShop = RarityEquals(rarity, "Shop");
            // Missing rarity in a completely observed source means no allocated
            // deque. Only the allocated buckets above consumed shuffle calls.
            List<RelicCatalogEntry> physical = bucket?.Entries ?? [];
            if (isShop)
                shopStockCount = (
                    physical.Count(entry => entry.ShopEligibilityExact && entry.IsAllowedInShops && !entry.UnmodeledRunEligibility),
                    physical.Count(entry => !entry.ShopEligibilityExact || entry.IsAllowedInShops));
            static bool ShopEligibilityKnown(RelicCatalogEntry entry) =>
                entry.ShopEligibilityExact && (!entry.IsAllowedInShops || !entry.UnmodeledRunEligibility);
            bool incomplete = isShop && physical.Any(entry => !ShopEligibilityKnown(entry));
            RelicCatalogEntry[] effectiveEntries = isShop
                ? physical.AsEnumerable().Reverse().TakeWhile(ShopEligibilityKnown)
                    .Where(entry => entry.IsAllowedInShops).ToArray()
                : physical.ToArray();
            var primaryPullOrder = effectiveEntries;
            string entryEvidence = evidenceCode + "." + rarity.ToLowerInvariant();
            string tailEvidence = entryEvidence + ".tail";
            RelicSequenceEntryResult[] entries = primaryPullOrder
                .Take(previewCount)
                .Select((entry, index) => new RelicSequenceEntryResult(
                    index + 1,
                    entry.RelicKey,
                    precision,
                    entryEvidence))
                .ToArray();

            // Analysis may present Common/Uncommon/Rare from both physical ends.
            // Do not overlap the head preview on short bags: every physical slot is
            // represented at most once even though duplicate relic identities remain
            // legal when source multiplicity contains them.
            int tailCount = isShop
                ? 0
                : Math.Min(previewCount, Math.Max(0, effectiveEntries.Length - entries.Length));
            RelicSequenceEntryResult[] tailEntries = isShop
                ? Array.Empty<RelicSequenceEntryResult>()
                : effectiveEntries
                    .AsEnumerable()
                    .Reverse()
                    .Take(tailCount)
                    .Select((entry, index) => new RelicSequenceEntryResult(
                        index + 1,
                        entry.RelicKey,
                        precision,
                        tailEvidence))
                    .ToArray();

            lanes.Add(new RelicSequenceLaneResult(
                ParseKind(rarity),
                rarity,
                isShop ? RelicSequencePullDirection.Back : RelicSequencePullDirection.Front,
                entries,
                incomplete ? (entries.Length > 0 ? PredictionPrecision.Partial : PredictionPrecision.Unknown) : precision,
                resultAuthority,
                incomplete ? SnapshotCompleteness.Partial : resultCompleteness,
                entryEvidence)
            {
                TotalCount = effectiveEntries.Length,
                IssueCode = incomplete ? "MissingModernRelicShopEligibilityAuthority" : string.Empty,
                FullEntries = primaryPullOrder.Select((entry, index) => new RelicSequenceEntryResult(
                    index + 1, entry.RelicKey, precision, entryEvidence)
                    { UnmodeledRunEligibility = entry.UnmodeledRunEligibility,
                      ShopEligible = entry.ShopEligibilityExact && !entry.IsAllowedInShops ? false :
                        entry.ShopEligibilityExact && !entry.UnmodeledRunEligibility ? true : null }).ToArray(),
                TailEntries = tailEntries
            });
        }

        var treasureRoomLanes = new List<RelicSequenceLaneResult>(3);
        foreach (string rarity in LaneRarities.Take(3))
        {
            RelicBucket? bucket = sharedBuckets.FirstOrDefault(item => RarityEquals(item.RarityCode, rarity));
            string treasureEvidence = evidenceCode + ".treasure." + rarity.ToLowerInvariant();
            RelicSequenceEntryResult[] fullEntries = (bucket?.Entries ?? [])
                .Select((entry, index) => new RelicSequenceEntryResult(index + 1, entry.RelicKey,
                    precision, treasureEvidence) { UnmodeledRunEligibility = entry.UnmodeledRunEligibility })
                .ToArray();
            treasureRoomLanes.Add(new RelicSequenceLaneResult(
                ParseKind(rarity), rarity, RelicSequencePullDirection.Front,
                fullEntries.Take(previewCount).ToArray(), precision, resultAuthority,
                resultCompleteness, treasureEvidence)
            {
                TotalCount = fullEntries.Length,
                FullEntries = fullEntries
            });
        }

        string authorityFingerprint = string.IsNullOrWhiteSpace(authorityFingerprintOverride)
            ? world.SnapshotFingerprint
            : authorityFingerprintOverride;
        string catalogFingerprint = Fingerprint(
            RuntimeProfilePolicies.CatalogFingerprintPrefix(profile.ProfileId) + "-relic-sequence-v2",
            sharedBuckets, playerBuckets);
        return new RelicSequencePredictionResult(
            profile.ProfileId,
            SeedDomainEvaluationStatus.Evaluated,
            lanes,
            personalIssue.Length == 0 && lanes.All(lane => lane.IssueCode.Length == 0) ? precision : PredictionPrecision.Partial,
            resultAuthority,
            personalIssue.Length == 0 ? resultCompleteness : SnapshotCompleteness.Partial,
            personalIssue,
            authorityFingerprint,
            catalogFingerprint,
            UpFrontStream,
            rng.CallCount,
            evidenceCode,
            new[]
            {
                new PredictionDiagnostic("relic-sequence-profile", profile.ProfileId.ToString()),
                new PredictionDiagnostic("relic-sequence-authority-fingerprint", authorityFingerprint),
                new PredictionDiagnostic("relic-sequence-catalog-fingerprint", catalogFingerprint),
                new PredictionDiagnostic("relic-sequence-rng-stream", UpFrontStream),
                new PredictionDiagnostic("relic-sequence-rng-calls", rng.CallCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new PredictionDiagnostic("relic-sequence-preview-count", previewCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new PredictionDiagnostic("relic-sequence-scope", "InitialRelicGrabBagSequences"),
                new PredictionDiagnostic("relic-sequence-validation-status",
                    productionValidated ? "Accepted" : profile.ProfileId == RuntimeProfileId.Beta111
                        ? Beta111ValidationAuthority.RuntimeSupportStatus
                        : Beta110ValidationAuthority.RuntimeSupportStatus)
            })
        {
            TreasureRoomLanes = treasureRoomLanes,
            ShopStockCount = shopStockCount,
            RngSemantics = semantics,
            EarlyLastingCandyEligible = RuntimeProfilePolicies.UsesChildStreamShuffle(semantics)
                ? StandardOpeningRelicEligibility.AllowsLastingCandy(world)
                : true
        };
    }

    private static RelicCatalogEntry[] ConvertLegacySource(
        IReadOnlyList<NeowEffectRelicSnapshot> source,
        out string issue)
    {
        issue = string.Empty;
        var output = new List<RelicCatalogEntry>(source.Count);
        foreach (NeowEffectRelicSnapshot relic in source)
        {
            string rarity = string.IsNullOrWhiteSpace(relic.RarityCode)
                ? relic.Rarity.ToString()
                : relic.RarityCode;
            if (!relic.RelicKey.IsValid || string.IsNullOrWhiteSpace(rarity))
            {
                issue = "InvalidStable107RelicSequenceCatalogEntry";
                return Array.Empty<RelicCatalogEntry>();
            }
            if (!relic.ShopEligibilityExact)
            {
                issue = "MissingStable107RelicShopEligibilityAuthority";
                return Array.Empty<RelicCatalogEntry>();
            }
            output.Add(new RelicCatalogEntry(relic.RelicKey, rarity, relic.IsAllowedInShops));
        }
        if (output.Count == 0) issue = "EmptyStable107RelicSequenceCatalog";
        return output.ToArray();
    }

    // The world projector keeps the captured bucket lists when changing roots. Cache
    // only those immutable inputs, never the order after shuffling or removing relics.
    private sealed record Catalog(IReadOnlyList<RelicBucket>? Buckets, string Issue);
    private static readonly ConditionalWeakTable<IReadOnlyList<Beta109RelicBucketSnapshot>, Catalog> Catalogs = new();

    private static IReadOnlyList<RelicBucket>? ConvertModernBuckets(
        IReadOnlyList<Beta109RelicBucketSnapshot> source,
        out string issue)
    {
        var catalog = Catalogs.GetValue(source, static list => new Catalog(ReadBuckets(list, out var error), error));
        issue = catalog.Issue;
        if (catalog.Buckets is not { } original) return null;
        var copy = new RelicBucket[original.Count];
        for (int i = 0; i < copy.Length; ++i)
            copy[i] = original[i] with { Entries = new List<RelicCatalogEntry>(original[i].Entries) };
        return copy;
    }

    private static IReadOnlyList<RelicBucket>? ReadBuckets(
        IReadOnlyList<Beta109RelicBucketSnapshot> source,
        out string issue)
    {
        issue = string.Empty;
        var output = new List<RelicBucket>(source.Count);
        foreach (Beta109RelicBucketSnapshot bucket in source)
        {
            string rarity = RarityFromBucketId(bucket.BucketId);
            if (!bucket.OrderExact || string.IsNullOrWhiteSpace(rarity) ||
                bucket.OrderedEntries.Count != bucket.OrderedRelics.Count)
            {
                issue = "InvalidModernRelicSequenceBucket:" + bucket.BucketId;
                return null;
            }
            var entries = new List<RelicCatalogEntry>(bucket.OrderedEntries.Count);
            for (int index = 0; index < bucket.OrderedEntries.Count; index++)
            {
                var entry = bucket.OrderedEntries[index];
                if (!entry.RelicKey.IsValid || entry.RelicKey != bucket.OrderedRelics[index])
                {
                    issue = "ModernRelicBucketEntryAlignmentMismatch:" + bucket.BucketId;
                    return null;
                }
                entries.Add(new RelicCatalogEntry(entry.RelicKey, rarity, entry.IsAllowedInShops,
                    entry.ShopEligibilityExact, entry.UnmodeledRunEligibility));
            }
            output.Add(new RelicBucket(rarity, entries));
        }
        return output;
    }

    private static IReadOnlyList<RelicBucket> BuildBuckets(
        IEnumerable<RelicCatalogEntry> source,
        bool filterPlayerRarities)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, List<RelicCatalogEntry>>(StringComparer.Ordinal);
        foreach (RelicCatalogEntry relic in source)
        {
            if (filterPlayerRarities && !LaneRarities.Contains(relic.RarityCode, StringComparer.Ordinal))
                continue;
            if (!groups.TryGetValue(relic.RarityCode, out List<RelicCatalogEntry>? bucket))
            {
                bucket = new List<RelicCatalogEntry>();
                groups.Add(relic.RarityCode, bucket);
                order.Add(relic.RarityCode);
            }
            bucket.Add(relic);
        }
        return order.Select(rarity => new RelicBucket(rarity, groups[rarity])).ToArray();
    }

    // Keep the exact v2 payload, including the shuffled positions. The immutable
    // UTF-8 fragments are copied once per entry in its final physical order.
    private static string Fingerprint(string prefix, IReadOnlyList<RelicBucket> shared,
        IReadOnlyList<RelicBucket> player)
    {
        int capacity = Encoding.UTF8.GetByteCount(prefix) + 1;
        foreach (var bucket in shared) capacity = checked(capacity + bucket.MaximumBytes);
        foreach (var bucket in player) capacity = checked(capacity + bucket.MaximumBytes);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(capacity);
        try
        {
            int offset = Encoding.UTF8.GetBytes(prefix, buffer);
            offset += WriteBuckets(buffer.AsSpan(offset), shared, "\nshared:"u8);
            offset += WriteBuckets(buffer.AsSpan(offset), player, "\nplayer:"u8);
            if (shared.Count == 0 && player.Count == 0) buffer[offset++] = (byte)'\n';
            return Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, offset)));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static int WriteBuckets(Span<byte> output, IReadOnlyList<RelicBucket> buckets, ReadOnlySpan<byte> side)
    {
        int written = 0;
        for (int i = 0; i < buckets.Count; ++i)
        {
            var bucket = buckets[i];
            side.CopyTo(output[written..]);
            written += side.Length;
            bucket.Header.CopyTo(output[written..]);
            written += bucket.Header.Length;
            for (int index = 0; index < bucket.Entries.Count; ++index)
            {
                side.CopyTo(output[written..]);
                written += side.Length;
                if (!Utf8Formatter.TryFormat(index, output[written..], out int digits))
                    throw new InvalidOperationException("RelicSequencePositionEncodingFailed");
                written += digits;
                var entry = bucket.Entries[index].Description;
                entry.CopyTo(output[written..]);
                written += entry.Length;
            }
        }
        return written;
    }

    private static RelicSequencePredictionResult Unknown(
        WorldAuthoritySnapshot world,
        RuntimeProfileId profileId,
        string issue) => RelicSequencePredictionResult.Unknown(
        profileId,
        issue,
        world.SnapshotFingerprint,
        world.CatalogFingerprint);

    private static RelicSequenceKind ParseKind(string rarity) => rarity.ToUpperInvariant() switch
    {
        "COMMON" => RelicSequenceKind.Common,
        "UNCOMMON" => RelicSequenceKind.Uncommon,
        "RARE" => RelicSequenceKind.Rare,
        "SHOP" => RelicSequenceKind.Shop,
        _ => throw new InvalidOperationException("UnsupportedRelicSequenceRarity:" + rarity)
    };

    private static bool RarityEquals(string left, string right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    private static string RarityFromBucketId(string bucketId)
    {
        int separator = bucketId.LastIndexOf(':');
        return separator >= 0 && separator < bucketId.Length - 1
            ? bucketId[(separator + 1)..]
            : string.Empty;
    }

    private sealed record RelicCatalogEntry(ModelKey RelicKey, string RarityCode, bool IsAllowedInShops,
        bool ShopEligibilityExact = true, bool UnmodeledRunEligibility = false)
    {
        internal readonly byte[] Description = Encoding.UTF8.GetBytes(
            $":{RelicKey.Serialized}:{IsAllowedInShops}:{ShopEligibilityExact}:{UnmodeledRunEligibility}");
    }

    private sealed record RelicBucket(string RarityCode, List<RelicCatalogEntry> Entries)
    {
        internal readonly byte[] Header = Encoding.UTF8.GetBytes("bucket:" + RarityCode);
        // 8 bytes for newline + shared:/player: and at most 10 decimal digits per position.
        internal int MaximumBytes => checked(8 + Header.Length + EntryBytes);
        private readonly int EntryBytes = Entries.Sum(entry => checked(18 + entry.Description.Length));
    }
}
