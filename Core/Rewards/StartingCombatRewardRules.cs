using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.Rewards;

/// <summary>
/// Player.PopulateStartingRelics loads owned relics before Neow. A starting
/// listener is neither a Neow acquisition nor evidence of an offered option.
/// Only encounter effects with a known fresh state can enter this projection.
/// Card mutations may already have triggered on opening panels.
/// </summary>
internal static class StartingCombatRewardRules
{
    private static readonly HashSet<ModelKey> Listeners = OpeningCombatRewardImpactAdapterRegistry.SupportedRelicEntries
        .Select(entry => new ModelKey(BaseGameModelKeys.Categories.Relic, entry))
        .Where(key => OpeningCombatRewardImpactAdapterRegistry.TryResolve(RuntimeProfileId.Beta111, key, out var descriptor) &&
            descriptor.Operations.Count > 0 && descriptor.Operations.All(op => op.Kind is
                OpeningCombatRewardImpactOperationKind.ForcePotionReward or
                OpeningCombatRewardImpactOperationKind.AddCardReward or
                OpeningCombatRewardImpactOperationKind.AddFixedGoldReward or
                OpeningCombatRewardImpactOperationKind.AddPowerCardEveryOtherCombat))
        .ToHashSet();

    internal static bool Applies(ModelKey key) => Listeners.Contains(key);

    internal static bool HasListeners(NeowEffectAuthoritySnapshot? effects)
    {
        if (effects is not { CapturedProfileId: RuntimeProfileId.Beta111, StartingRelics: { } relics }) return false;
        for (int i = 0; i < relics.Count; i++)
            if (Applies(relics[i])) return true;
        return false;
    }

    internal static ModelKey[] Capture(NeowEffectAuthoritySnapshot? effects) =>
        HasListeners(effects) ? effects!.StartingRelics!.Where(Applies).ToArray() : [];

    // Apply only after choosing a legal continuation. A neutral Neow choice
    // can coexist with a non-neutral starting inventory.
    internal static OpeningRewardContinuation IncludeHeld(OpeningRewardContinuation route, ModelKey[] starters)
    {
        var combined = starters.Select(key => new RewardImpactSourceKey(RewardImpactSourceKind.Relic, key))
            .Concat(route.ActiveRewardImpactSources).ToArray();
        if (combined.Distinct().Count() != combined.Length)
            return route with { UnknownReasonCodes = [.. route.UnknownReasonCodes, "StartingRewardListenerMultiplicityUnknown"] };
        var fingerprint = OpeningCombatRewardImpactAdapterRegistry.BuildImpactFingerprint(RuntimeProfileId.Beta111, combined);
        return route with
        {
            ActiveRewardImpactSources = combined,
            RewardImpactFingerprint = fingerprint,
            ContinuationFingerprint = OpeningCombatRewardImpactAdapterRegistry.FingerprintParts(
                "starting-reward-listeners-v1", route.ContinuationFingerprint, fingerprint)
        };
    }
}
