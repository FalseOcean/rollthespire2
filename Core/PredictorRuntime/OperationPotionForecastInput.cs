using System.Collections.Immutable;
namespace RolltheSpire2.Core.PredictorRuntime;

// Only a held bottle can be aimed. Its slot belongs to the thrower, while the
// observation's inventory, unlocks and personal RNG belong to the recipient.
internal readonly record struct PotionAim(ulong Holder, ulong Recipient);
internal sealed record PredictorOperationPotionSource(PredictorPotion Potion, int? HeldSlot = null, long? RewardId = null,
    PotionAim? Aim = null);
internal sealed record PredictorOperationPotionObservation(PredictorContext Context, PredictorOperationPotionSource Source,
    ImmutableArray<PredictorPotion?> Inventory, PredictorStreamState PotionGenerationRng,
    bool InCombat, bool HasSozu, string Stamp);
