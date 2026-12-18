using RolltheSpire2.Core.Effects.Coverage;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Pages.Search.Neow;

/// <summary>
/// UI-shape registry audited from the production Neow projector. It contains no
/// RNG, no display-name inference, and no prediction logic.
/// </summary>
internal static class NeowEffectCardRegistry
{
    private static readonly IReadOnlyDictionary<ModelKey, NeowEffectCardDefinition> Definitions = Build();

    public static NeowEffectCardDefinition Get(ModelKey key) =>
        Definitions.TryGetValue(key, out NeowEffectCardDefinition? value)
            ? value
            : None(key, "Pending", "neow-ui-definition-pending");

    public static IReadOnlyList<NeowEffectCardDefinition> All => Definitions.Values.ToArray();

    private static IReadOnlyDictionary<ModelKey, NeowEffectCardDefinition> Build()
    {
        var values = BaseGameModelKeys.Relics.AllNeow.ToDictionary(
            key => key,
            DefaultDefinition,
            ModelKeyComparer.Instance);

        values[BaseGameModelKeys.Relics.ArcaneScroll] = Generic(
            BaseGameModelKeys.Relics.ArcaneScroll,
            One("generated-card", "neow.component.random_rare_card", NeowStructuredEffectScope.ProductRelevantEffects,
                NeowStructuredOutputKind.Card, NeowCandidatePoolKind.RareCharacterCards),
            "ProjectArcaneScroll");
        values[BaseGameModelKeys.Relics.HeftyTablet] = Generic(
            BaseGameModelKeys.Relics.HeftyTablet,
            One("chosen-card", "neow.component.choice_of_three", NeowStructuredEffectScope.SelectableOfferGroups,
                NeowStructuredOutputKind.Card, NeowCandidatePoolKind.RareCharacterCards),
            "ProjectHeftyTablet");
        values[BaseGameModelKeys.Relics.LeadPaperweight] = Generic(
            BaseGameModelKeys.Relics.LeadPaperweight,
            One("chosen-card", "neow.component.colorless_card_choice", NeowStructuredEffectScope.SelectableOfferGroups,
                NeowStructuredOutputKind.Card, NeowCandidatePoolKind.ColorlessCards),
            "ProjectLeadPaperweight");
        values[BaseGameModelKeys.Relics.LostCoffer] = Generic(
            BaseGameModelKeys.Relics.LostCoffer,
            new[]
            {
                One("chosen-card", "neow.component.card_result", NeowStructuredEffectScope.SelectableOfferGroups,
                    NeowStructuredOutputKind.Card, NeowCandidatePoolKind.CharacterCards),
                One("potion", "neow.component.potion_result", NeowStructuredEffectScope.SelectableOfferGroups,
                    NeowStructuredOutputKind.Potion, NeowCandidatePoolKind.Potions)
            },
            "ProjectLostCoffer");
        values[BaseGameModelKeys.Relics.MassiveScroll] = Generic(
            BaseGameModelKeys.Relics.MassiveScroll,
            One("chosen-card", "neow.component.multiplayer_card_choice", NeowStructuredEffectScope.SelectableOfferGroups,
                NeowStructuredOutputKind.Card, NeowCandidatePoolKind.MultiplayerCards),
            "MassiveScroll.AfterObtained");
        values[BaseGameModelKeys.Relics.Kaleidoscope] = Generic(
            BaseGameModelKeys.Relics.Kaleidoscope,
            new[]
            {
                new NeowEffectComponentDefinition(
                    "independent-offers", "neow.component.two_independent_choices_of_three", NeowStructuredConditionKind.IndependentOfferGroupTargets,
                    NeowStructuredEffectScope.SelectableOfferGroups, NeowStructuredOutputKind.Card,
                    NeowCandidatePoolKind.OtherCharacterCards, 2, Unordered: true, AllowDuplicateOutputs: true, SupportsOrderSelection: true)
            },
            "ProjectKaleidoscope");
        values[BaseGameModelKeys.Relics.ScrollBoxes] = new NeowEffectCardDefinition(
            BaseGameModelKeys.Relics.ScrollBoxes,
            NeowEffectCardTemplate.ScrollBoxes,
            Array.Empty<NeowEffectComponentDefinition>(),
            "DirectSourceConfirmed",
            "ProjectScrollBoxes");
        values[BaseGameModelKeys.Relics.PhialHolster] = Generic(
            BaseGameModelKeys.Relics.PhialHolster,
            new[]
            {
                new NeowEffectComponentDefinition(
                    "potions", "neow.component.two_potions", NeowStructuredConditionKind.ExactUnorderedPair,
                    NeowStructuredEffectScope.GeneratedPotions, NeowStructuredOutputKind.Potion,
                    NeowCandidatePoolKind.Potions, 2, Unordered: true)
            },
            "ProjectPhialHolster");
        values[BaseGameModelKeys.Relics.LeafyPoultice] = Generic(
            BaseGameModelKeys.Relics.LeafyPoultice,
            new[]
            {
                new NeowEffectComponentDefinition(
                    "transforms", "neow.component.two_transformations", NeowStructuredConditionKind.ExactUnorderedPair,
                    NeowStructuredEffectScope.TransformResults, NeowStructuredOutputKind.Card,
                    NeowCandidatePoolKind.TransformCards, 2, Unordered: true, AllowDuplicateOutputs: true)
            },
            "ProjectLeafyPoultice");
        values[BaseGameModelKeys.Relics.NewLeaf] = Generic(
            BaseGameModelKeys.Relics.NewLeaf,
            One("transform", "neow.component.transformation", NeowStructuredEffectScope.TransformResults,
                NeowStructuredOutputKind.Card, NeowCandidatePoolKind.NewLeafTransformCards),
            "ProjectNewLeaf");
        values[BaseGameModelKeys.Relics.SmallCapsule] = Generic(
            BaseGameModelKeys.Relics.SmallCapsule,
            One("nested-relic", "neow.component.nested_relic", NeowStructuredEffectScope.NestedRelics,
                NeowStructuredOutputKind.Relic, NeowCandidatePoolKind.OrdinaryRelics),
            "ProjectCapsule(count=1)");
        values[BaseGameModelKeys.Relics.LargeCapsule] = Generic(
            BaseGameModelKeys.Relics.LargeCapsule,
            new[]
            {
                new NeowEffectComponentDefinition(
                    "nested-relics", "neow.component.two_nested_relics", NeowStructuredConditionKind.ExactUnorderedPair,
                    NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic,
                    NeowCandidatePoolKind.OrdinaryRelics, 2, Unordered: true)
            },
            "ProjectCapsule(count=2)");
        values[BaseGameModelKeys.Relics.NeowsBones] = new NeowEffectCardDefinition(
            BaseGameModelKeys.Relics.NeowsBones,
            NeowEffectCardTemplate.Bones,
            Array.Empty<NeowEffectComponentDefinition>(),
            "DirectSourceConfirmed",
            "ProjectBones+PlayerChoiceRouteSet");

        return values;
    }


    private static NeowEffectCardDefinition DefaultDefinition(ModelKey key)
    {
        if (!NeowEffectCoverageRegistry.TryGet(key, out NeowEffectCoverageEntry entry))
        {
            return None(key, "Pending", "neow-ui-definition-pending");
        }
        return entry.Family switch
        {
            NeowEffectFamily.MultiplayerOnly =>
                None(key, "SingleplayerNotApplicable", entry.Beta109EvidenceCode),
            NeowEffectFamily.FutureRuntime =>
                None(key, "IdentityOnlyFutureRuntime", entry.Beta109EvidenceCode),
            NeowEffectFamily.FinitePlayerChoice =>
                None(key, "PlayerChoiceCapabilityOnly", entry.Beta109EvidenceCode),
            _ => None(key, "ConfirmedNoConfigurableOutput", entry.Beta109EvidenceCode)
        };
    }

    private static NeowEffectCardDefinition Generic(
        ModelKey key,
        NeowEffectComponentDefinition component,
        string evidence) => Generic(key, new[] { component }, evidence);

    private static NeowEffectCardDefinition Generic(
        ModelKey key,
        IReadOnlyList<NeowEffectComponentDefinition> components,
        string evidence) => new(
            key,
            NeowEffectCardTemplate.Generic,
            components,
            "DirectSourceConfirmed",
            evidence);

    private static NeowEffectComponentDefinition One(
        string id,
        string descriptionKey,
        NeowStructuredEffectScope scope,
        NeowStructuredOutputKind output,
        NeowCandidatePoolKind pool) => new(
            id,
            descriptionKey,
            NeowStructuredConditionKind.ExactSingle,
            scope,
            output,
            pool,
            1);

    private static NeowEffectCardDefinition None(ModelKey key, string status, string evidence) => new(
        key,
        NeowEffectCardTemplate.None,
        Array.Empty<NeowEffectComponentDefinition>(),
        status,
        evidence);
}
