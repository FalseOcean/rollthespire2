using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Controls.Pickers;

// A key may be offered by several captured pools. Keep one tile and all its
// sources. This is an authoring view, never the ordered input to a roll.
internal sealed record CardPickerMetadataCapture(
    IReadOnlyDictionary<ModelKey, CardPickerCandidateMetadata> Metadata,
    IReadOnlySet<ModelKey> MultiplayerOnly)
{
    internal static CardPickerMetadataCapture FromAuthority(NeowEffectAuthoritySnapshot effects, ModelKey character,
        IReadOnlyList<CharacterCardPoolSnapshot>? otherPools)
    {
        var builder = new Builder();
        builder.Add(effects.CharacterRewardPool, character);
        builder.Add(effects.TransformPool, character);
        builder.Add(effects.ColorlessRewardPool, colorless: true);
        // An effective draw may replace, rather than extend, the raw pool.
        // Only the caller knows which sources this picker is displaying.
        foreach (var pool in otherPools ?? []) builder.Add(pool.Cards, pool.CharacterKey);
        return builder.Finish();
    }

    // Reward-like openings (Draft and Sealed) and battle rewards read the
    // named additional pools. All Star and Insanity do not request them.
    internal static CardPickerMetadataCapture Rewards(NeowEffectAuthoritySnapshot effects,
        ModelKey? character, bool multiplayer, CustomRunSearchConfig? modifiers = null, bool colorless = false)
    {
        IEnumerable<NeowEffectCardSnapshot> Eligible(IReadOnlyList<NeowEffectCardSnapshot>? cards) =>
            CombatRewardPoolRules.Cards(cards ?? [], multiplayer);

        var builder = new Builder();
        if (colorless) builder.Add(Eligible(effects.ColorlessRewardPool), colorless: true);
        else
        {
            builder.Add(Eligible(effects.CharacterRewardPool), character);
            if (modifiers?.Has("CHARACTER_CARDS") == true)
                foreach (var pool in (effects.OtherCharacterPools ?? []).Concat(effects.CustomCharacterCardPools ?? []))
                    if (pool.CharacterKey != character && modifiers.Modifiers.Any(m =>
                        m.Id == "CHARACTER_CARDS" && m.Character == pool.CharacterKey.Entry))
                        builder.Add(Eligible(pool.Cards), pool.CharacterKey);
        }
        return builder.Finish();
    }

    private sealed class Builder
    {
        private readonly Dictionary<ModelKey, CardPickerCandidateMetadata> _cards = [];
        private readonly HashSet<ModelKey> _multiplayerOnly = [];

        internal void Add(IEnumerable<NeowEffectCardSnapshot>? cards, ModelKey? character = null, bool colorless = false)
        {
            if (cards is null) return;
            foreach (var card in cards)
            {
                var key = card.CardKey;
                if (!key.IsValid || key.Category != BaseGameModelKeys.Categories.Card) continue;
                if (!_cards.TryGetValue(key, out var metadata))
                {
                    metadata = new(key, [], card.Rarity, card.CardType);
                    if (card.IsMultiplayerOnly) _multiplayerOnly.Add(key);
                }
                else if (!card.IsMultiplayerOnly) _multiplayerOnly.Remove(key);
                if (character is { IsValid: true } owner && !metadata.CharacterKeys.Contains(owner))
                    metadata = metadata with { CharacterKeys = [..metadata.CharacterKeys, owner] };
                if (colorless) metadata = metadata with { IsColorlessPoolMember = true };
                _cards[key] = metadata;
            }
        }

        internal CardPickerMetadataCapture Finish() => new(_cards, _multiplayerOnly);
    }
}
