using RolltheSpire2.Core.Effects.Snapshots;

namespace RolltheSpire2.Core.Effects.Shadow;

internal sealed class NeowEffectWorkingState
{
    // Forked acquisition routes read the same ordered bag until a Capsule
    // pulls from it. A pull obtains a private list before changing any entry.
    private sealed class OrderedBag(List<NeowEffectRelicSnapshot> entries)
    {
        internal readonly List<NeowEffectRelicSnapshot> Entries = entries;
        internal bool Shared;
        internal string? Descriptor;
    }
    private OrderedBag? _bag;

    public NeowEffectWorkingState(NeowEffectAuthoritySnapshot authority, NeowShadowDeck? deck,
        List<NeowEffectRelicSnapshot>? relicBag, NeowEffectRngContext rng)
    {
        Authority = authority;
        Deck = deck;
        _bag = relicBag is null ? null : new(relicBag);
        Rng = rng;
    }

    public NeowEffectAuthoritySnapshot Authority { get; }
    public NeowShadowDeck? Deck { get; }
    internal bool HasRelicBag => _bag is not null;
    public NeowEffectRngContext Rng { get; }

    // Forks share the original sorted descriptor until their first pull.
    internal string RelicBagDescriptor => _bag is null ? "bag:missing" :
        _bag.Descriptor ??= string.Join("|", _bag.Entries.OrderBy(relic => relic.BagOrder)
            .Select(relic => relic.RelicKey.Serialized + ":" + relic.BagOrder));

    internal NeowEffectRelicSnapshot? PullRelic(EffectRelicRarity rarity, Func<NeowEffectRelicSnapshot, bool?>? eligibility)
    {
        var bag = _bag ?? throw new InvalidOperationException("NeowEffectWorkingState.RelicBagMissing");
        if (bag.Shared) _bag = bag = new(new List<NeowEffectRelicSnapshot>(bag.Entries));
        bag.Descriptor = null;
        return NeowRewardGenerator.PullRelicWithFallback(bag.Entries, rarity, eligibility);
    }

    // Only the opening-local Tress / Coffer / Kaleidoscope interaction is tracked.
    public bool HasSilkenTress { get; set; }
    public bool SilkenTressConsumed { get; set; }

    public NeowEffectWorkingState Clone()
    {
        if (_bag is not null) _bag.Shared = true;
        return new(Authority, Deck?.Clone(), null, Rng.Clone())
        {
            _bag = _bag,
            HasSilkenTress = HasSilkenTress,
            SilkenTressConsumed = SilkenTressConsumed
        };
    }
}
