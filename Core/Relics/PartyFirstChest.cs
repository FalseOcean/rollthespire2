using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Relics;

// The first ordinary multiplayer chest, before floor 38, while every seat
// generates treasure. Stop at BeginRelicPicking, before voting touches the RNG.
// The order here is the row of options. No position belongs to a player.
internal sealed record PartyFirstChest(ModelKey[] Offers, string Issue = "")
{
    internal static bool Allowed(ModelKey key, bool? candy) =>
        StandardOpeningRelicEligibility.AllowsEarly(key, 2, candy) != false;

    internal static bool? AllowsCandy(OrderedPartyAuthority party)
    {
        if (StandardOpeningRelicEligibility.AllowsLastingCandy(party.World) is bool allowed) return allowed;
        bool? known = true;
        foreach (var player in party.Players)
        {
            if (player.Character.CharacterKey != BaseGameModelKeys.Characters.Ironclad) continue;
            if (player.SupportEvidence.Unlock.NumberOfRuns == 0) return false;
            if (player.SupportEvidence.Unlock.NumberOfRuns is not > 0) known = null;
        }
        return known;
    }

    internal static int Lane(Beta109RelicBucketSnapshot bucket) =>
        bucket.BucketId[(bucket.BucketId.LastIndexOf(':') + 1)..] switch
        {
            "Common" => 0, "Uncommon" => 1, "Rare" => 2, _ => -1
        };

    internal static Beta109WorldGenerationSnapshot? Source(OrderedPartyAuthority party)
    {
        if (party.World.CapturedProfileId != RuntimeProfileId.Beta111 ||
            party.World.Beta109Generation is not { HasExactPartyRoster: true, SharedRelicPoolOrderExact: true,
                RelicRarityAuthorityExact: true } source || !source.HasOrdinaryRelicRun() ||
            source.PlayerCount != party.Players.Count || source.PlayerCount is < 2 or > 4 ||
            source.RunSeedHashKind != Beta109RunSeedHashKind.ModernXxHash64 ||
            source.OldSeedBranchStatus != Beta109OldSeedBranchStatus.NewSeedHashed ||
            source.RngSemantics is not (RngSemanticProfileId.Modern110 or RngSemanticProfileId.Modern113) ||
            source.InitialRelicReplayAssumption.Length > 0 || source.SharedRelicBuckets.Count == 0 ||
            source.SharedRelicBuckets.Any(b => !b.OrderExact))
            return null;
        if (!SourceAuthorityRules.SupportsExactIdentity(party.World.SourceAuthority) &&
            !(source.DirectSourceAudited && party.World.SourceAuthority == SourceAuthority.Incomplete)) return null;
        return source;
    }

    internal static PartyFirstChest Predict(OrderedPartyAuthority party, ulong root,
        IEnumerable<NeowChoiceResult> selected, IReadOnlyCollection<ModelKey>? extraRemovals = null)
    {
        if (Source(party) is not { } source) return new([], "PartyTreasure.SharedBagUnavailable");
        var removed = new HashSet<ModelKey>(source.RemovedOpeningBagRelics ?? []);
        if (extraRemovals is not null) removed.UnionWith(extraRemovals);
        foreach (var choice in selected)
            if (!AddOpening(removed, choice)) return new([], "PartyTreasure.OpeningUnresolved");

        // RunManager populates the shared bag from the union of unlocks before
        // any personal bags. Only this prefix of UpFront is needed. Keep all
        // allocated buckets in native order, including the non-treasure ones.
        var profile = Beta111Profile.Instance;
        var shuffle = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(root, "up_front"));
        ModelKey[][] initial = [[], [], []];
        IReadOnlyList<ModelKey>[] original = [[], [], []];
        var conditional = new HashSet<ModelKey>();
        foreach (var bucket in source.SharedRelicBuckets)
        {
            var shuffled = bucket.OrderedRelics.ToArray();
            shuffle.UnstableShuffle(shuffled, source.RngSemantics);
            int lane = Lane(bucket);
            if (lane < 0) continue;
            if (initial[lane].Length != 0 || shuffled.Any(k => !k.IsValid || k.Category != "RELIC") ||
                bucket.OrderedEntries.Count != 0 && !bucket.OrderedEntries.Select(e => e.RelicKey).SequenceEqual(bucket.OrderedRelics))
                return new([], "PartyTreasure.SharedBagUnavailable");
            foreach (var entry in bucket.OrderedEntries)
                if (entry.UnmodeledRunEligibility) conditional.Add(entry.RelicKey);
            original[lane] = bucket.OrderedRelics;
            initial[lane] = shuffled;
        }
        bool? candy = AllowsCandy(party);
        var offers = Draw(candy ?? true);
        string issue = offers.Any(key => !key.HasValue) ? "PartyTreasure.DropEligibilityUnknown" : "";
        if (!candy.HasValue)
        {
            var alternate = Draw(false);
            for (int i = 0; i < offers.Length; i++)
            {
                if (offers[i] == alternate[i]) continue;
                offers[i] = null;
                issue = "PartyTreasure.FirstRunUnknown";
            }
        }
        // On partial rows these are witnesses only. Never present a compressed
        // list as a complete row or infer a seat from a position.
        return new(offers.Where(k => k.HasValue).Select(k => k!.Value).ToArray(), issue);

        ModelKey?[] Draw(bool allowCandy)
        {
            var rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(root, TreasureRelicPredictionResult.RngStream));
            var output = new ModelKey?[source.PlayerCount];
            var position = new int[3];
            var refreshed = new bool[3];
            var uncertain = new bool[3];
            bool? Eligible(ModelKey key) => StandardOpeningRelicEligibility.AllowsEarly(key, source.PlayerCount,
                allowCandy, conditional.Contains(key));
            ModelKey? Pull(int lane)
            {
                if (uncertain[lane]) return null;
                var items = refreshed[lane] ? original[lane] : initial[lane];
                while (position[lane] < items.Count)
                {
                    var key = items[position[lane]++];
                    if (!refreshed[lane] && removed.Contains(key)) continue;
                    bool? allowed = Eligible(key);
                    if (!allowed.HasValue) { uncertain[lane] = true; return null; }
                    if (allowed.Value) return key;
                }
                return null;
            }
            for (int i = 0; i < output.Length; i++)
            {
                float roll = rng.NextFloat();
                int rolled = roll < .5f ? 0 : roll < .83f ? 1 : 2;
                int lane = rolled;
                var drawn = Pull(lane);
                if (drawn is null && !uncertain[lane])
                {
                    // Only the rolled rarity refreshes in original unshuffled
                    // order. A fallback to a higher rarity never refreshes it.
                    refreshed[lane] = true;
                    position[lane] = 0;
                    drawn = Pull(lane);
                }
                while (drawn is null && !uncertain[lane] && lane < 2) drawn = Pull(++lane);
                if (uncertain[lane])
                {
                    // A guaranteed refill confines the uncertainty to the
                    // rolled lane. Otherwise this pull could use a higher one.
                    if (lane != rolled || !original[lane].Any(k => Eligible(k) == true))
                        for (int higher = lane + 1; higher < 3; higher++) uncertain[higher] = true;
                    continue;
                }
                output[i] = drawn ?? new ModelKey("RELIC", "CIRCLET");
            }
            return output;
        }
    }

    // The offered Capsule relic has already left the shared bag, even if a
    // Small Capsule reward is skipped. Only this concrete Bones order counts.
    private static bool AddOpening(HashSet<ModelKey> removed, NeowChoiceResult choice)
    {
        if (choice.IdentityPrecision != PredictionPrecision.Exact) return false;
        removed.Add(choice.RelicKey);
        var bones = choice.BonesOutcome?.OriginalRoutes;
        if (choice.RelicKey == BaseGameModelKeys.Relics.NeowsBones && bones?.Count != 1) return false;
        var grants = bones is { Count: 1 } ? bones[0].AcquisitionOrder : [choice.RelicKey];
        removed.UnionWith(grants);
        int expected = grants.Sum(k => k == BaseGameModelKeys.Relics.SmallCapsule ? 1 :
            k == BaseGameModelKeys.Relics.LargeCapsule ? 2 : 0);
        if (expected == 0) return true;
        var groups = bones is { Count: 1 } ? bones[0].RelicScopedResults.SelectMany(r => r.EffectGroups) : choice.EffectGroups;
        foreach (var effect in groups.SelectMany(g => g.OrderedItems).Where(e =>
            e.Kind == PredictedEffectKind.AddRelic && e.Relation == PredictedEffectRelation.NestedRelic))
        {
            if (effect.Precision != PredictionPrecision.Exact || effect.TargetKey is not { IsValid: true, Category: "RELIC" } key)
                return false;
            removed.Add(key);
            expected--;
        }
        return expected == 0;
    }
}
