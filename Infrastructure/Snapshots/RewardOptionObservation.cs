using RolltheSpire2.Core.Effects.Snapshots;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Infrastructure.Diagnostics;

namespace RolltheSpire2.Infrastructure.Snapshots;

// Read hook metadata once on capture. Do not construct a Player or call a
// selector to discover the eligibility of a hypothetical run. A registered
// model remains a valid request even when the effective selection is unknown.
internal static class RewardOptionObservation
{
    internal static bool CardsUnobserved() =>
        // A post-roll callback alone does not invalidate a copied candidate
        // source. The selector itself is what detached capture must not run.
        Intercepted(typeof(CardCreationOptions), "GetPossibleCards", [typeof(Player)]);

    internal static PotionGenerationGap PotionGap()
    {
        var factory = typeof(PotionFactory);
        if (!Intercepted(factory, "GetPotionOptions", [typeof(Player)])) return PotionGenerationGap.None;
        if (Intercepted(factory, "CreateRandomPotions") || Intercepted(factory, "CreateRandomPotionsOutOfCombat") ||
            Intercepted(factory, "CreateRandomPotionOutOfCombat"))
            return PotionGenerationGap.Generator;
        return PotionGenerationGap.Options;
    }

    private static bool Intercepted(Type type, string name, Type[]? parameters = null)
    {
        try
        {
            // Harmony retains unpatched methods in its registry.
            if (parameters is not null)
                return type.GetMethod(name, parameters) is not { } method || Active(method);
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name == name).ToArray();
            return methods.Length == 0 || methods.Any(Active);
        }
        catch (Exception error)
        {
            RuntimeIssueLedger.Current.Record(error, "RewardOptionsObservationFailed",
                nameof(NeowEffectRuntimeSnapshotCapture), type.FullName + "." + name, "issues.capture_failed");
            return true;
        }
    }

    private static bool Active(MethodInfo method) => Harmony.GetPatchInfo(method)?.Owners.Count > 0;
}
