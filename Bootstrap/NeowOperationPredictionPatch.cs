using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using RolltheSpire2.Ui.InRunOperations;

namespace RolltheSpire2.Bootstrap;

// Hover observers preserve native selection/acquisition. The confirmation
// prefix changes only NTransformPreview's display argument, never its caller.
internal static class NeowOperationPredictionPatch
{
    internal static void Install(StartupPatchInstallation group, Func<Type, string, MethodInfo?>? targetResolver = null)
    {
        targetResolver ??= (type, name) => AccessTools.Method(type, name);
        MethodInfo Target(Type type, string name) => targetResolver(type, name)
            ?? throw new MissingMethodException(type.FullName, name);

        Observe(typeof(NPotionContainer), "_Ready", nameof(PotionBeltReady));
        Observe(typeof(NTreasureRoomRelicHolder), "OnFocus", nameof(TreasureFocused));
        Observe(typeof(NTreasureRoomRelicHolder), "OnUnfocus", nameof(TreasureLeft));
        foreach (var type in new[] { typeof(NEventOptionButton), typeof(NMerchantSlot), typeof(NRestSiteButton),
            typeof(NRewardButton), typeof(NCardRewardAlternativeButton), typeof(NPotionHolder), typeof(NCardHolder),
            typeof(NRelicInventoryHolder) })
        {
            Observe(type, "OnFocus", nameof(Focused));
            Observe(type, "OnUnfocus", nameof(Left));
        }
        foreach (var type in new[] { typeof(NEventOptionButton), typeof(NRestSiteButton), typeof(NRewardButton), typeof(NPotionHolder) })
            Observe(type, "OnRelease", nameof(Left));
        Observe(typeof(NCardRewardAlternativeButton), "OnPress", nameof(Left));
        // The native merchant reuses a stocked slot after a Courier purchase.
        // OnSelected restores its hover tip after awaiting settlement, without
        // another OnFocus. Retire the old query before purchase starts, then
        // follow that native restoration for the replacement offer. A release
        // postfix could clear it again when settlement completes synchronously.
        group.Patch(Target(typeof(NMerchantSlot), "OnSelected"),
            prefix: new HarmonyMethod(typeof(NeowOperationPredictionPatch), nameof(Left)));
        foreach (var type in new[] { typeof(NMerchantCard), typeof(NMerchantPotion), typeof(NMerchantRelic) })
            Observe(type, "CreateHoverTip", nameof(Focused));
        Observe(typeof(NCardHolder), "OnMouseReleased", nameof(Left));
        // Observe the concrete native entry as well as the base observer. This
        // records admission without starting a second prediction or selection.
        if (NeowOperationHoverController.TraceCardHover)
            Observe(typeof(NGridCardHolder), "OnFocus", nameof(GridCardFocused));
        Observe(typeof(NDeckTransformSelectScreen), "_Ready", nameof(TransformSelectorReady));
        Observe(typeof(NEventOptionButton), nameof(NEventOptionButton.EnableButton), nameof(EventOptionReady));
        foreach (var type in new[] { typeof(NEventOptionButton), typeof(NRestSiteButton), typeof(NMerchantSlot), typeof(NPotionHolder),
            typeof(NGridCardHolder), typeof(NRelicInventoryHolder) })
            Observe(type, "_ExitTree", nameof(Left));
        group.Patch(Target(typeof(NTransformPreview), nameof(NTransformPreview.Initialize)),
            prefix: new HarmonyMethod(typeof(NeowOperationPredictionPatch), nameof(TransformConfirmation)),
            postfix: new HarmonyMethod(typeof(NeowOperationPredictionPatch), nameof(TransformConfirmationFinished)));
        void Observe(Type type, string native, string observer) => group.Patch(
            Target(type, native),
            postfix: new HarmonyMethod(typeof(NeowOperationPredictionPatch), observer));
    }

    private sealed record TransformDisplay(System.Collections.Immutable.ImmutableDictionary<int, string>? Labels);
    private static void TransformConfirmation(NTransformPreview __instance, ref IEnumerable<CardTransformation> cardTransformations,
        out TransformDisplay? __state)
    {
        __state = null;
        try
        {
            if (TransformConfirmationPreview.PredictionEnabled && TransformConfirmationPreview.IsSupported(__instance))
            {
                var labels = TransformConfirmationPreview.Prepare(__instance, ref cardTransformations);
                if (!labels.IsEmpty) __state = new(labels);
            }
        }
        catch (Exception error)
        {
            // Only a confirmed unsupported source keeps the native display.
            // Discovery failure must not enumerate its lazy demo delegate.
            __state = new(null);
            cardTransformations = [];
            RuntimeLog.Fault("operationUiFailed=true;stage=transformConfirmation;owner=NTransformPreview", error);
        }
    }

    private static void TransformConfirmationFinished(NTransformPreview __instance, TransformDisplay? __state)
    {
        if (__state == null) return;
        try
        {
            if (__state.Labels is { } labels) TransformConfirmationPreview.ShowSlotLabels(__instance, labels);
            else TransformConfirmationPreview.ShowUnavailable(__instance);
        }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=transformConfirmationNotice;owner=NTransformPreview", error); }
    }

    private static void PotionBeltReady(NPotionContainer __instance)
    {
        try
        {
            __instance.AddChild(new FrondPotionBelt());
            __instance.AddChild(new CombatPotionDropIcon());
            NeowOperationHoverController.ObservePotionTargets(__instance);
        }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=frondBeltReady", error); }
    }

    private static void TreasureFocused(NTreasureRoomRelicHolder __instance) => TreasureDecisionTip.Focus(__instance);
    private static void TreasureLeft(NTreasureRoomRelicHolder __instance) => TreasureDecisionTip.Leave(__instance);

    private static void Focused(Control __instance)
    {
        try { NeowOperationHoverController.Focus(__instance, ModRuntime.Snapshot.Detection.NormalizedVersion); }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=focus;owner=" + __instance.GetType().Name, error); }
    }
    private static void GridCardFocused(NGridCardHolder __instance)
    {
        try { NeowOperationHoverController.ObserveGridFocus(__instance); }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=gridFocusObservation", error); }
    }
    private static void TransformSelectorReady(NDeckTransformSelectScreen __instance)
    {
        NeowOperationHoverController.QueueEventHoverPreparation(__instance);
    }
    private static void EventOptionReady(NEventOptionButton __instance)
    {
        NeowOperationHoverController.PrepareOptionDisplay(__instance);
        if (__instance.Event?.Id.Entry == "THE_FUTURE_OF_POTIONS")
            NeowOperationHoverController.QueueEventHoverPreparation(__instance);
    }
    private static void Left(Control __instance)
    {
        try { NeowOperationHoverController.Leave(__instance); }
        catch (Exception error) { RuntimeLog.Fault("operationUiFailed=true;stage=leave;owner=" + __instance.GetType().Name, error); }
    }
}
