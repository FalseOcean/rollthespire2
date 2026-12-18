using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal static class CustomCharacterCardPoolCapture
{
    // A host can enable a character another seat has not unlocked. Read the named
    // pool under that seat's unlocks without adding it to the ordinary character pools.
    internal static RuntimeContextAuthoritySnapshot Bind(RuntimeContextAuthoritySnapshot authority,
        CustomRunSearchConfig? config, Func<UnlockState> unlocks)
    {
        if (config == null || authority.EffectAuthority is not { } effects) return authority;
        var missing = config.Modifiers.Where(m => m.Id == "CHARACTER_CARDS" && m.Character != authority.Character.CharacterKey.Entry &&
            !(effects.OtherCharacterPools ?? []).Any(p => p.CharacterKey.Entry == m.Character) &&
            !(effects.CustomCharacterCardPools ?? []).Any(p => p.CharacterKey.Entry == m.Character)).ToArray();
        if (missing.Length == 0) return authority;
        RuntimeSnapshotThreadGuard.RequireMainThread();
        UnlockState? seatUnlocks = null;
        var constraint = authority.PlayersCount > 1 ? CardMultiplayerConstraint.MultiplayerOnly : CardMultiplayerConstraint.SingleplayerOnly;
        var pools = (effects.CustomCharacterCardPools ?? []).ToList();
        foreach (var modifier in missing)
        {
            var character = ModelDb.AllCharacters.FirstOrDefault(c => c.Id.Entry == modifier.Character);
            // The observed snapshots above already include external pools. A
            // missing one does not authorize calling an unknown character getter
            // or unlock implementation to manufacture an additional pool.
            if (character == null || character.GetType().Assembly != typeof(CharacterModel).Assembly) continue;
            var pool = character.CardPool;
            if (pool.GetType().Assembly != typeof(CharacterModel).Assembly) continue;
            var cards = pool.GetUnlockedCards(seatUnlocks ??= unlocks(), constraint).Select((card, index) =>
                ReflectionNeowEffectSnapshotAdapter.ConvertCardModel(card, index, pool.Id.ToString(), pool.Id + ":" + index)).ToArray();
            if (cards.Any(c => c == null)) continue;
            pools.Add(new(new ModelKey(character.Id.Category, character.Id.Entry), pool.Id.ToString(), pools.Count,
                cards.Select(c => c! with { IsUnlockedInCapturedPool = true, CatalogProfileId = authority.ProfileId }).ToArray()));
        }
        if (pools.Count == (effects.CustomCharacterCardPools?.Count ?? 0)) return authority;
        return authority.WithEffectAuthority(effects with { CustomCharacterCardPools = pools });
    }
}
