using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.Effects;

internal abstract class NeowRelicBagSource
{
    internal abstract IReadOnlyList<NeowEffectRelicSnapshot> Shuffle(IRuntimeProfile profile, ulong rootHash);

    internal static NeowRelicBagSource Capture(RuntimeContextAuthoritySnapshot owner)
    {
        var effects = owner.EffectAuthority ?? throw new InvalidOperationException("RelicBag.EffectAuthorityMissing");
        var rules = owner.VersionResolution.SemanticProfileId;
        if (owner.PlayersCount == 1)
            return CaptureSolo(effects.SharedRelicPoolSource!, effects.CharacterRelicPoolSource!, rules);
        var party = owner.WorldAuthority?.Beta109Generation;
        if (party is not { HasExactPartyRelicBags: true } || party.PersonalPlayerSlot != owner.PlayerSlotIndex)
            throw new InvalidOperationException("RelicBag.OrderedPartyAuthorityMissing");
        var catalog = effects.SharedRelicPoolSource!.Concat(effects.CharacterRelicPoolSource!)
            .DistinctBy(r => r.RelicKey).ToDictionary(r => r.RelicKey);
        int[] preceding = party.SharedRelicBuckets.Concat(party.PartyRelicBuckets.Take(owner.PlayerSlotIndex).SelectMany(b => b))
            .Select(b => b.OrderedRelics.Count).ToArray();
        var buckets = party.PartyRelicBuckets[owner.PlayerSlotIndex].Select(b => b.OrderedRelics.ToArray()).ToArray();
        // Resolve keys in their actual shuffled order, including a missing
        // catalogue key in a malformed captured personal bag.
        return new Buckets<ModelKey>(preceding, buckets, rules, key => catalog[key]);
    }

    internal static NeowRelicBagSource CaptureSolo(IReadOnlyList<NeowEffectRelicSnapshot> shared,
        IReadOnlyList<NeowEffectRelicSnapshot> character, RngSemanticProfileId rules)
    {
        static string Rarity(NeowEffectRelicSnapshot relic) =>
            string.IsNullOrWhiteSpace(relic.RarityCode) ? relic.Rarity.ToString() : relic.RarityCode;

        var preceding = shared.GroupBy(Rarity, StringComparer.Ordinal).Select(b => b.Count()).ToArray();
        var entries = shared.Concat(character).Where(r => r.Rarity is
            EffectRelicRarity.Common or EffectRelicRarity.Uncommon or EffectRelicRarity.Rare or EffectRelicRarity.Shop);
        if (rules != RngSemanticProfileId.Modern113) entries = entries.DistinctBy(r => r.RelicKey);
        var buckets = entries.GroupBy(Rarity, StringComparer.Ordinal).Select(b => b.ToArray()).ToArray();
        return new Buckets<NeowEffectRelicSnapshot>(preceding, buckets, rules, static relic => relic);
    }

    private sealed class Buckets<T>(int[] precedingCounts, T[][] personal, RngSemanticProfileId semantics,
        Func<T, NeowEffectRelicSnapshot> resolve) : NeowRelicBagSource
    {
        private readonly int _count = personal.Sum(bucket => bucket.Length);

        internal override IReadOnlyList<NeowEffectRelicSnapshot> Shuffle(IRuntimeProfile profile, ulong rootHash)
        {
            var rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(rootHash, "up_front"));
            foreach (int count in precedingCounts) rng.ConsumeUnstableShuffle(count, semantics);
            var result = new NeowEffectRelicSnapshot[_count];
            int order = 0;
            foreach (var bucket in personal)
            {
                var shuffled = (T[])bucket.Clone();
                rng.UnstableShuffle(shuffled, semantics);
                foreach (var entry in shuffled)
                {
                    result[order] = resolve(entry) with { BagOrder = order };
                    order++;
                }
            }
            return result;
        }
    }
}
