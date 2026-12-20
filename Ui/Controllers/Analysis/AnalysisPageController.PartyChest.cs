using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private bool HasPartyPickup(int slot) =>
        _partyExplicitSelections.Contains(slot) || _searchTargets?.ChestOpenings.Contains(slot) == true;

    // Evaluate lazily, in seat order, across the whole roster. A currently
    // displayed default is not evidence that this seat took an opening relic.
    private PartyChestPreview PreviewPartyChest(WorkbenchSearchDraft draft, OrderedPartyAuthority party,
        string seed, ulong root)
    {
        var source = _searchTargets;
        var config = _page.OpeningConfiguration;
        Dictionary<int, ModelKey> selected = [];
        PartyChestPreview Result(PartyFirstChest row) => new(row, selected, source?.ChestTargets ?? [], source?.Verdict);
        if (CustomRunPredicates.Unsupported(config) is not null) return Result(new([], "PartyTreasure.SharedBagUnavailable"));
        if (config?.Has("VINTAGE") == true) return Result(new([], "PartyTreasure.VintageNeedsPriorRewards"));
        var choices = new List<NeowChoiceResult>();
        // A Dread party without modifiers can still take the regular Neow
        // choices. Carry each selected pickup into the shared bag in seat order.
        if (config?.ReplacesNeow != true)
        {
            var rng = NeowEffectRngContext.CreateFromRootHash(_runtime.Profile, root, 0);
            bool known = true;
            foreach (var seat in draft.Query.Players)
            {
                int slot = seat.Slot;
                if (!HasPartyPickup(slot)) continue;
                var owner = party.Players[slot];
                if (!SeedPredictionRequest.TryCreate(seed, owner.Character, owner.Ascension, owner.PlayersCount, slot, owner,
                        seat.AncientPremises, SeedPredictionDomainSelection.Neow, 10, false, out var request, out _))
                    return Result(new([], "PartyTreasure.OpeningUnresolved"));
                var selection = _partySelections.GetValueOrDefault(slot);
                var offered = PartyNeowProjection.ProjectChoices(request!, root, rng.Niche, rng.CombatPotionGeneration, known,
                    PartyInitialQuery.CapsuleEffectPremise(seat.Conditions));
                var option = selection.Choice.HasValue ? offered.FirstOrDefault(c => c.SlotIndex == selection.Choice)
                    : offered.FirstOrDefault(c => c.RelicKey == seat.Conditions.OpeningRoute?.RouteRelicKey);
                if (option is null) return Result(new([], "PartyTreasure.OpeningUnresolved"));
                var routes = PartyNeowProjection.ConcreteRoutes(option).ToArray();
                var concrete = routes.Length == 1 ? routes[0] : routes.FirstOrDefault(c =>
                    c.OpeningRewardContinuations?.Routes.Any(r => r.Route.RouteId == selection.Route) == true);
                if (concrete is null) return Result(new([], "PartyTreasure.OpeningUnresolved"));
                selected.Add(slot, concrete.RelicKey);
                choices.Add(concrete);
                var continuation = concrete.OpeningRewardContinuations?.Routes.SingleOrDefault();
                known &= continuation?.NicheState is not null && continuation.CombatPotionGenerationState is not null;
                if (known) rng = rng.WithShared(continuation!.NicheState!.Restore(), continuation.CombatPotionGenerationState!.Restore());
            }
        }
        return Result(PartyFirstChest.Predict(party, root, choices, CustomWorldRules.OpeningBagRemovals(config)));
    }
}
