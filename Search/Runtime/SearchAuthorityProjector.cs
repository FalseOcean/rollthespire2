using RolltheSpire2.Core.Authority;
using System.Security.Cryptography;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Runtime;

/// <summary>
/// Pure worker-side reprojection of seed-dependent copied authority. It never reads
/// ModelDb, RunState, Player, Godot objects, or a live game RNG.
/// </summary>
public static class SearchAuthorityProjector
{
    public static bool TryProjectForSeed(
        SearchModel plan,
        string canonicalSeed,
        out RuntimeContextAuthoritySnapshot projected,
        out SearchDisposition disposition,
        out string issue)
    {
        IRuntimeProfile profile = RuntimeProfileRegistry.Select(plan.Detection);
        if (profile.ProfileId != plan.ProfileId)
        {
            projected = plan.Authority;
            disposition = SearchDisposition.Unsupported;
            issue = "ProfileSelectionMismatch";
            return false;
        }
        return TryProjectForRootHash(
            plan,
            profile.ComputeRootSeed(canonicalSeed),
            canonicalSeed,
            out projected,
            out disposition,
            out issue);
    }

    internal static bool TryProjectForRootHash(
        SearchModel plan,
        ulong rootHash,
        string seedIdentity,
        out RuntimeContextAuthoritySnapshot projected,
        out SearchDisposition disposition,
        out string issue,
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? preparedRelicBag = null)
        => TryProjectForRootHash(plan, rootHash, seedIdentity, out projected, out disposition, out issue,
            out _, preparedRelicBag);

    internal static bool TryProjectForRootHash(
        SearchModel plan,
        ulong rootHash,
        string seedIdentity,
        out RuntimeContextAuthoritySnapshot projected,
        out SearchDisposition disposition,
        out string issue,
        out Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? projectedBag,
        Lazy<IReadOnlyList<NeowEffectRelicSnapshot>>? preparedRelicBag = null)
    {
        projectedBag = null;
        projected = plan.Authority;
        disposition = SearchDisposition.Unknown;
        issue = string.Empty;

        IRuntimeProfile profile = RuntimeProfileRegistry.Select(plan.Detection);
        if (profile.ProfileId != plan.ProfileId)
        {
            disposition = SearchDisposition.Unsupported;
            issue = "ProfileSelectionMismatch";
            return false;
        }

        if (plan.Evaluation.RequiresEffectColdPath)
        {
            NeowEffectAuthoritySnapshot? source = projected.EffectAuthority;

            // A generated-card-only opening effect (for example Arcane Scroll) does
            // not consume the RelicGrabBag. Do not make an unrelated Mod relic-pool
            // uncertainty reject every Production Exact candidate. Rebuild the bag
            // only for query shapes whose exact opening route can actually consume it.
            if (plan.Evaluation.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones &&
                RuntimeProfilePolicies.IsModernCore(plan.ProfileId))
            {
                // The offer itself consumes no bag. Its Capsule projection
                // (if present) owns the root-local order for both pickups.
                projected = PreserveSeedIndependentEffectFoundation(projected);
                projectedBag = preparedRelicBag ?? new(() => NeowRewardGenerator.BuildSearchRelicBag(
                    profile, rootHash, plan.Authority), LazyThreadSafetyMode.None);
            }
            else if (RequiresPerSeedRelicBagProjection(plan.Evaluation) && source is { HasExactRelicBagSourcePools: true } &&
                (projected.PlayersCount == 1 || projected.WorldAuthority?.Beta109Generation is { HasExactPartyRelicBags: true }))
            {
                IReadOnlyList<NeowEffectRelicSnapshot> ordered = preparedRelicBag?.Value ??
                    NeowRewardGenerator.BuildSearchRelicBag(profile, rootHash, projected);
                projectedBag = preparedRelicBag ?? new(ordered);
                string relicFingerprint = RelicBagFingerprint(ordered);
                string snapshotFingerprint = Fingerprint(new[]
                {
                    source.SnapshotFingerprint,
                    seedIdentity,
                    relicFingerprint,
                    "search-per-seed-relic-bag-v1"
                });
                NeowEffectAuthoritySnapshot projectedEffects = source with
                {
                    OrderedRelicBag = ordered,
                    RelicBagExact = true,
                    RelicBagFingerprint = relicFingerprint,
                    SnapshotFingerprint = snapshotFingerprint,
                    CapturedAtUtc = source.CapturedAtUtc,
                    CaptureDiagnosticCode = "SearchPerSeedRelicBagProjected"
                };
                projected = projected.WithEffectAuthority(projectedEffects);
            }
            else
            {
                // Missing bag authority is domain-local. For example, Bones pair
                // identity can still be predicted; requested Capsule outputs will
                // remain Unknown in their own Predictor/validation boundary.
                projected = PreserveSeedIndependentEffectFoundation(projected);
            }
        }
        else
        {
            projected = PreserveSeedIndependentEffectFoundation(projected);
        }

        if (plan.Evaluation.RequiresWorldAuthority && RuntimeProfilePolicies.IsModernCore(plan.ProfileId))
        {
            WorldAuthoritySnapshot? world = projected.WorldAuthority;
            Beta109WorldGenerationSnapshot? source = world?.Beta109Generation;
            // Missing World facts stay with their required observations. N and
            // root-local predicates may still be computable from this request.
            if (world is not null && source is not null)
                projected = projected.WithWorldAuthority(
                    Beta109WorldSnapshotProjector.ProjectAuthorityForRootHash(world, rootHash, seedIdentity));
        }

        disposition = SearchDisposition.NoMatch;
        return true;
    }

    internal static bool RequiresPerSeedRelicBagProjection(ExactSearchEvaluationProjection filter)
    {
        bool bones =
            filter.RequireNeowsBones ||
            !filter.BonesRelics.IsEmpty ||
            filter.RequiredBonesCombination.Count > 0 ||
            filter.RequiredBonesAcquisitionOrder.Count > 0 ||
            filter.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones;
        if (bones) return true;

        if (filter.RequireSmallCapsule || filter.RequireLargeCapsule || !filter.CapsuleContainedRelics.IsEmpty)
            return true;
        if ((ProductionQueryValidator.HasOpeningInitialRoomConditions(filter) || filter.TransformationAggregate is { UsesAncient: true }) &&
            (filter.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.SmallCapsule ||
             filter.NeowRoute?.RouteRelicKey == BaseGameModelKeys.Relics.LargeCapsule)) return true;

        return filter.StructuredNeowEffects.Any(condition =>
            condition.SourceRelicKey == BaseGameModelKeys.Relics.SmallCapsule ||
            condition.SourceRelicKey == BaseGameModelKeys.Relics.LargeCapsule);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        RuntimeContextAuthoritySnapshot, RuntimeContextAuthoritySnapshot> IndependentEffectFoundations = new();

    public static RuntimeContextAuthoritySnapshot PreserveSeedIndependentEffectFoundation(
        RuntimeContextAuthoritySnapshot authority)
    {
        ArgumentNullException.ThrowIfNull(authority);
        NeowEffectAuthoritySnapshot? source = authority.EffectAuthority;
        if (source is null)
        {
            return authority;
        }

        if (source.OrderedRelicBag is null && !source.RelicBagExact)
        {
            return authority;
        }

        // Dropping a captured bag has no seed input. Key the whole owner by
        // reference so replacement worlds, seats and observations stay distinct.
        return IndependentEffectFoundations.GetValue(authority, static snapshot =>
        {
            var effects = snapshot.EffectAuthority!;
            string snapshotFingerprint = Fingerprint(new[]
            {
                effects.SnapshotFingerprint,
                effects.CatalogFingerprint,
                effects.UnlockFingerprint,
                "search-seed-independent-effect-foundation-v1"
            });
            return snapshot.WithEffectAuthority(effects with
            {
                OrderedRelicBag = null,
                RelicBagExact = false,
                RelicBagFingerprint = string.Empty,
                SnapshotFingerprint = snapshotFingerprint,
                CaptureDiagnosticCode = "SearchSeedIndependentEffectFoundation"
            });
        });
    }

    private static string RelicBagFingerprint(IReadOnlyList<NeowEffectRelicSnapshot> ordered)
    {
        var descriptors = new StringBuilder();
        foreach (var relic in ordered)
        {
            if (descriptors.Length > 0) descriptors.Append('\n');
            descriptors.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"{relic.RelicKey.Category}:{relic.RelicKey.Entry}|{relic.BagOrder}|{relic.Rarity.ToString()}|{relic.RarityCode}|{relic.NestedEffectKind.ToString()}|{relic.NestedClassificationExact}");
        }
        return HashText(descriptors.ToString());
    }

    private static string Fingerprint(IEnumerable<string> values)
        => HashText(string.Join("\n", values));

    private static string HashText(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
