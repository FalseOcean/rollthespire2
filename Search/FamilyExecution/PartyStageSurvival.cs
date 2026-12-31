using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// Project only the predicates physically checked by the shared party stage.
// In particular M and personal A options never reduce W's input population.
internal static class PartyStageSurvival
{
    internal static FamilySurvivalProjection ProjectNeow(SearchModel request, IReadOnlyList<NeowPartyPlayer> checkedPlayers)
    {
        const string family = "N.Neow";
        var source = request.CompiledSearch.NormalizedQuery;
        var players = source.Players.Select(player => player with
        {
            SelectedOption = null,
            Results = [],
            Conditions = SearchQuery.Empty with
            {
                OpeningRoute = player.Conditions.OpeningRoute,
                NeowOfferWhitelist = player.Conditions.NeowOfferWhitelist,
                LegacyNeow = SearchQuery.Empty.LegacyNeow with { NeowRelics = player.Conditions.LegacyNeow.NeowRelics },
                LegacyWorld = SearchQuery.Empty.LegacyWorld with
                {
                    AncientOptionFilters = player.Conditions.LegacyWorld.AncientOptionFilters
                        .Where(filter => filter.Act == 1).ToArray()
                }
            }
        }).ToArray();
        var offers = SearchQuery.Empty with { Players = players };
        // Charge each seat only for observations retained by the N replay.
        // A different seat's Exact-only remainder does not erase this work.
        bool enriched = false;
        PlayerOfferQuery Project(PlayerOfferQuery player)
        {
            var parts = checkedPlayers.FirstOrDefault(p => p.Authority.PlayerSlotIndex == player.Slot)?.Predicates;
            if (parts is not [var plan, ..] || plan.Filter.NeowRoute is not { } route) return player;
            // All parts retain the same identity and order gates. Independent
            // route/arrival unions do not establish one joint result witness.
            var requirement = plan.Bones
                ? source.Players.First(p => p.Slot == player.Slot).Conditions.OpeningRouteRelicRequirement : null;
            var rows = plan.Filter.StructuredNeowEffects;
            bool local = parts.Length == 1 && plan.SharedArrivals.Length == 0 && !plan.HasFinalCurseFastProjection &&
                plan.StructuredConditions.Length != 0 && rows.Count == plan.StructuredConditions.Length;
            if (!local && requirement is null) return player;
            enriched = true;
            return player with { Conditions = player.Conditions with
            {
                OpeningRoute = route, OpeningRouteRelicRequirement = requirement,
                StructuredOpeningEffects = local ? rows : []
            } };
        }
        var projected = offers with { Players = players.Select(Project).ToArray() };
        if (enriched)
        {
            var estimate = FamilyAuxiliaryEvidence.Read<FamilySurvivalProjection?>(family, "RetainedNeowSurvival",
                () => Estimate(request, family, projected), null, request.SnapshotFingerprint);
            if (estimate?.SurvivalProbability is double survival)
                return FamilySurvivalProjection.Resolved(family, survival, "PartyN.CheckedLocalPredicates;" + estimate.Evidence);
        }
        var gate = Estimate(request, family, offers);
        return gate.SurvivalProbability is double p ? FamilySurvivalProjection.Resolved(family, p,
            "PartyN.OfferGateUpperEnvelope;ResultArrivalUnionsAndExactRemaindersNotPaid;" + gate.Evidence) :
            FamilySurvivalProjection.Unresolved(family, "PartyN.OfferProbabilityUnavailable;" + gate.Evidence);
    }

    internal static FamilySurvivalProjection Project(SearchModel request, string familyId)
    {
        SearchQuery source = request.CompiledSearch.NormalizedQuery;
        SearchQuery projected = familyId switch
        {
            "W.World" => SearchQuery.Empty with
            {
                Players = EmptyPlayers(source),
                VariantBossBranches = source.VariantBossBranches,
                EventSequenceConstraints = source.EventSequenceConstraints,
                LegacyWorld = SearchQuery.Empty.LegacyWorld with
                {
                    BossFilters = source.LegacyWorld.BossFilters,
                    BossOrdinalFilters = source.LegacyWorld.BossOrdinalFilters,
                    AncientIdentityFilters = source.LegacyWorld.AncientIdentityFilters
                }
            },
            "E.EventResult" => SearchQuery.Empty with
            {
                Players = source.Players.Select(player => player with
                {
                    Offers = ModelKeySetFilter.Empty,
                    Conditions = SearchQuery.Empty with
                    {
                        EventResultConditions = player.Conditions.EventResultConditions
                    }
                }).ToArray()
            },
            _ => throw new ArgumentOutOfRangeException(nameof(familyId))
        };
        return Estimate(request, familyId, projected);
    }

    private static FamilySurvivalProjection Estimate(SearchModel request, string familyId, SearchQuery projected)
    {
        CompiledSearch compiled = PartyInitialQuery.Compile(projected, request.CompiledSearch.Context);
        JointSelectivityResult estimate = PartyQueryProbability.Estimate(compiled);
        return estimate.Probability is double p && estimate.JointlyPriced
            ? FamilySurvivalProjection.Resolved(familyId, p,
                "PartyPhysicalPredicateProjection;" + estimate.EvidenceCode)
            : FamilySurvivalProjection.Unresolved(familyId,
                "PartyPhysicalPredicateProbabilityUnavailable;" + estimate.EvidenceCode);
    }

    private static PlayerOfferQuery[] EmptyPlayers(SearchQuery source) => source.Players
        .Select(player => player with
        {
            Offers = ModelKeySetFilter.Empty,
            Conditions = SearchQuery.Empty,
            SelectedOption = null,
            Results = []
        }).ToArray();
}
