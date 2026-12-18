using System.Security.Cryptography;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.World.Beta109;

public static class Beta109WorldSnapshotProjector
{
    internal static bool TryGetStartingAct(
        Beta109WorldGenerationSnapshot source, ulong rootHash, string seedIdentity, out ModelKey actKey) =>
        TryGetSelectedAct(source, rootHash, seedIdentity, 1, out actKey);

    internal static bool TryGetSelectedAct(
        Beta109WorldGenerationSnapshot source, ulong rootHash, string seedIdentity, int act, out ModelKey actKey)
    {
        actKey = default;
        if (act < 1) return false;
        bool sameSeed = seedIdentity.StartsWith("root-hash:", StringComparison.Ordinal)
            ? source.ActSelectionRootExact && source.ActSelectionRoot == rootHash
            : string.Equals(source.CanonicalSeed, seedIdentity, StringComparison.Ordinal);
        if (sameSeed && source.SelectedActsExact && source.SelectedActs.Count >= act)
        {
            actKey = source.SelectedActs[act - 1];
            return actKey.IsValid;
        }

        // The captured group includes the GetRandomList hook, source order and candidate predicates.
        // Later groups cannot affect this selection. An Act 1 override replaces
        // the result but does not suppress the draw before subsequent Acts.
        if (!source.ActSelectionRootExact || !source.IsMultiplayerExact ||
            !source.TestModeFactExact || act == 1 && !source.Act1OverrideExact ||
            (!source.RandomCharacterAuthorityExact && source.LobbyPlayers.Any(player => player.IsRandomCharacter)))
            return false;
        var rng = Beta109WorldRng.CreateLobbyLocal(rootHash, "act_selection");
        for (int number = 1; number <= act; number++)
        {
            var group = source.ActSelectionGroups.FirstOrDefault(g => g.Act == number);
            if (group is not { EligibilityAndOrderExact: true, EligibleActsInSourceOrder.Count: > 0 } ||
                group.SelectionMode == Beta109ActSelectionMode.Unsupported) return false;
            ModelKey draw = SelectAct(group, rng);
            if (number == act) actKey = draw;
        }
        if (act == 1 && source.Act1OverrideResolvedKey is { IsValid: true } selected) actKey = selected;
        return actKey.IsValid;
    }

    private static ModelKey SelectAct(Beta109ActSelectionGroupSnapshot group, Beta109WorldRng rng)
    {
        var drawn = group.SelectionMode switch
        {
            Beta109ActSelectionMode.DeterministicFirst => group.EligibleActsInSourceOrder[0],
            Beta109ActSelectionMode.RandomNextItem => rng.NextModelKey(group.EligibleActsInSourceOrder, $"act-selection:act{group.Act}"),
            _ => throw new InvalidOperationException("UnsupportedActSelectionMode:Act" + group.Act)
        };
        return group.Replacement ?? drawn;
    }

    public static Beta109WorldGenerationSnapshot ProjectForSeed(
        Beta109WorldGenerationSnapshot source,
        string canonicalSeed)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalSeed);
        ulong rootHash = XxHash64.HashUtf8(canonicalSeed, 0UL);
        return ProjectForRootHash(source, rootHash, canonicalSeed);
    }

    internal static Beta109WorldGenerationSnapshot ProjectForRootHash(
        Beta109WorldGenerationSnapshot source,
        ulong rootHash,
        string seedIdentity)
    {
        ArgumentNullException.ThrowIfNull(source);
        var contexts = new Beta109AncientEventContextSnapshot[source.AncientEventContexts.Count];
        var projection = Prepare(source, rootHash, seedIdentity, contexts);
        return source with
        {
            OriginalSeed = seedIdentity,
            CanonicalSeed = seedIdentity,
            ActSelectionRoot = rootHash,
            ActSelectionRootExact = true,
            RunSeedRoot = rootHash,
            RunSeedRootExact = true,
            RunSeedHashKind = Beta109RunSeedHashKind.ModernXxHash64,
            OldSeedBranchStatus = Beta109OldSeedBranchStatus.NewSeedHashed,
            SelectedActs = projection.SelectedActs,
            SelectedActProvenance = projection.Provenance,
            SelectedActsExact = projection.SelectedExact,
            UpFrontPrefix = projection.Prefix,
            AncientEventContexts = contexts,
            SnapshotFingerprint = projection.Fingerprint
        };
    }

    // The world fingerprint uses each Ancient's root. Only a full world prediction
    // needs the individual option contexts and their separate fingerprints.
    internal static string FingerprintForRootHash(
        Beta109WorldGenerationSnapshot source, ulong rootHash, string seedIdentity) =>
        Prepare(source, rootHash, seedIdentity, null).Fingerprint;

    private readonly record struct SeedProjection(IReadOnlyList<ModelKey> SelectedActs,
        SelectedActProvenance Provenance, bool SelectedExact, Beta109UpFrontPrefixSnapshot Prefix, string Fingerprint);

    private static SeedProjection Prepare(Beta109WorldGenerationSnapshot source, ulong rootHash,
        string seedIdentity, Beta109AncientEventContextSnapshot[]? contexts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedIdentity);
        if (!RuntimeProfilePolicies.IsModernCore(source.Profile))
            throw new InvalidOperationException("ModernWorldSnapshotProfileMismatch");

        // Modern visible seeds use the same xxHash64 root for lobby act selection
        // and RunRngSet. Keeping the authority fields separate still preserves the
        // audited old-seed branch boundary without requiring visible-seed recovery.
        ulong actSelectionRoot = rootHash;
        ulong runSeedRoot = rootHash;
        IReadOnlyList<ModelKey> selectedActs = source.SelectedActs;
        bool selectedExact = source.SelectedActsExact;
        SelectedActProvenance provenance = source.SelectedActProvenance;

        bool rootChanged = !source.RunSeedRootExact || source.RunSeedRoot != rootHash ||
                           !source.ActSelectionRootExact || source.ActSelectionRoot != rootHash;
        // A visible-seed-bound call must preserve the Clean Baseline's
        // seed-identity projection boundary. Root-only internal calls have no
        // visible identity and therefore use the trusted RootHash boundary.
        bool projectionIdentityChanged = seedIdentity.StartsWith("root-hash:", StringComparison.Ordinal)
            ? rootChanged
            : !string.Equals(source.CanonicalSeed, seedIdentity, StringComparison.Ordinal);
        bool selectedActsNeedProjection = projectionIdentityChanged || !source.SelectedActsExact || source.SelectedActs.Count == 0;
        if (selectedActsNeedProjection)
        {
            if (source.CanReconstructSelectedActs)
            {
                var actSelection = Beta109WorldRng.CreateLobbyLocal(actSelectionRoot, "act_selection");
                ModelKey[] projected = source.ActSelectionGroups
                    .OrderBy(group => group.Act)
                    .Select(group => SelectAct(group, actSelection))
                    .ToArray();

                // BeginRunLocally consumes the normal Act 1 selection first and only
                // then applies the explicit overgrowth/underdocks override.
                if (projected.Length > 0 && source.Act1OverrideResolvedKey is ModelKey overrideKey && overrideKey.IsValid)
                {
                    projected[0] = overrideKey;
                }

                selectedActs = projected;
                selectedExact = true;
                provenance = SelectedActProvenance.ReconstructedActSelection;
            }
            else if (source.KnownActCount is > 0 && source.KnownActCount == source.ActSelectionGroups.Count)
            {
                var prefix = new List<ModelKey>();
                for (int act = 1; act <= source.KnownActCount; act++)
                {
                    if (!TryGetSelectedAct(source, actSelectionRoot, seedIdentity, act, out var key)) break;
                    prefix.Add(key);
                }
                selectedActs = prefix.AsReadOnly();
                selectedExact = false;
                provenance = prefix.Count == 0 ? SelectedActProvenance.Missing : SelectedActProvenance.ReconstructedActSelection;
            }
            else if (projectionIdentityChanged)
            {
                selectedActs = Array.Empty<ModelKey>();
                selectedExact = false;
                provenance = SelectedActProvenance.Missing;
            }
        }

        Beta109UpFrontPrefixSnapshot projectedPrefix = source.UpFrontPrefix;
        if (projectionIdentityChanged && source.UpFrontPrefix.Kind == Beta109UpFrontPrefixAuthorityKind.ExactCheckpoint)
        {
            bool canReplayFromRunStart = source.CanReplayInitialRelicDraws;
            projectedPrefix = canReplayFromRunStart
                ? new Beta109UpFrontPrefixSnapshot(
                    Beta109UpFrontPrefixAuthorityKind.ReplayFromRunStart,
                    Beta109UpFrontReplayOrigin.RunStartBeforeRelicInitialization,
                    Checkpoint: null,
                    PriorInputsExact: true,
                    EvidenceCode: "PerSeedProjectionUsesExactReplayInputs")
                : Beta109UpFrontPrefixSnapshot.Missing("ExactCheckpointBoundToDifferentSeed");
        }

        var roots = new StringBuilder();
        for (int i = 0; i < source.AncientEventContexts.Count; i++)
        {
            var context = source.AncientEventContexts[i];
            ulong eventRoot = Beta109WorldRng.DeriveEventLocalSeed(
                runSeedRoot, context.PlayerSlot, context.IsShared, context.EventIdEntry);
            string eventRootText = eventRoot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (i > 0) roots.Append(',');
            roots.Append(context.AncientKey.Serialized).Append('@').Append(context.Act).Append('=').Append(eventRootText);
            if (contexts is null) continue;
            string contextFingerprint = Fingerprint(new[]
            {
                context.ContextFingerprint,
                seedIdentity,
                eventRootText,
                source.Profile switch
                {
                    RuntimeProfileId.Beta111 => "beta111-ancient-option-context-per-seed-v1",
                    RuntimeProfileId.Beta110 => "beta110-ancient-option-context-per-seed-v1",
                    _ => "beta109-ancient-option-context-per-seed-v1"
                }
            });
            contexts[i] = context with
            {
                EventRngRoot = eventRoot,
                EventRngRootExact = true,
                ContextFingerprint = contextFingerprint
            };
        }

        string fingerprint = Fingerprint(new[]
        {
            source.SnapshotFingerprint,
            seedIdentity,
            actSelectionRoot.ToString(System.Globalization.CultureInfo.InvariantCulture),
            runSeedRoot.ToString(System.Globalization.CultureInfo.InvariantCulture),
            provenance.ToString(),
            selectedExact.ToString(),
            string.Join(",", selectedActs.Select(key => key.Serialized)),
            roots.ToString(),
            projectedPrefix.Kind.ToString(),
            projectedPrefix.Origin.ToString(),
            projectedPrefix.EvidenceCode,
            source.Profile switch
            {
                RuntimeProfileId.Beta111 => "beta111-world-per-seed-v1",
                RuntimeProfileId.Beta110 => "beta110-world-per-seed-v1",
                _ => "beta109-world-per-seed-v3"
            }
        });

        return new(selectedActs, provenance, selectedExact, projectedPrefix, fingerprint);
    }

    internal static WorldAuthoritySnapshot ProjectAuthorityForRootHash(
        WorldAuthoritySnapshot world, ulong rootHash, string seedIdentity)
    {
        var source = world.Beta109Generation ?? throw new InvalidOperationException("ModernWorldGenerationSnapshotMissing");
        Beta109WorldGenerationSnapshot projectedModern =
            ProjectForRootHash(source, rootHash, seedIdentity);
        string worldFingerprint = Fingerprint(new[]
        {
            world.SnapshotFingerprint,
            projectedModern.SnapshotFingerprint,
            seedIdentity,
            "search-per-seed-modern-world-v2",
            source.Profile.ToString(),
            RuntimeProfilePolicies.AuditFingerprint(source.Profile)
        });
        return world with
        {
            Beta109Generation = projectedModern,
            SnapshotFingerprint = worldFingerprint,
            CapturedAtUtc = world.CapturedAtUtc,
            CaptureDiagnosticCode = string.IsNullOrWhiteSpace(projectedModern.CaptureDiagnosticCode)
                ? "SearchPerSeedModernWorldProjected"
                : projectedModern.CaptureDiagnosticCode
        };
    }

    private static string Fingerprint(IEnumerable<string> values)
    {
        string joined = string.Join("\n", values);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(joined)));
    }
}
