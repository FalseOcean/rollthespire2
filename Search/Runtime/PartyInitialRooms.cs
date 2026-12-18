using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using System.Runtime.CompilerServices;

namespace RolltheSpire2.Search.Runtime;

// Run-global observations. Only a selected opening branch may supply removals
// to the first chest. Never compare a per-seat award to a shared offer.
internal static class PartyInitialRooms
{
    internal const string ChestEvidence = "PartyFirstChestContains";
    private static readonly ConditionalWeakTable<SearchModel, Lazy<SearchModel>> IndependentProjections = new();
    internal readonly record struct PrefixRequirement(int? Slot, int Count, UnknownRoomCategory Category = UnknownRoomCategory.Event)
    {
        internal string ConditionId => (Slot is int slot ? $"P{slot + 1}." : "") +
            (Category == UnknownRoomCategory.Monster ? "FirstActUnknownMonsterPrefix" : "FirstActUnknownEventPrefix");
    }
    internal static PrefixRequirement[] Prefixes(SearchModel request)
    {
        var query = request.CompiledSearch.NormalizedQuery;
        return (query.FirstActUnknownEventPrefixCount > 0 ? new[] { new PrefixRequirement(null, query.FirstActUnknownEventPrefixCount) } : [])
            .Concat(query.Players.Where(player => player.Conditions.FirstActUnknownEventPrefixCount > 0)
                .Select(player => new PrefixRequirement(player.Slot, player.Conditions.FirstActUnknownEventPrefixCount)))
            .Concat(query.FirstActUnknownMonsterPrefixCount > 0 ? new[] { new PrefixRequirement(null, query.FirstActUnknownMonsterPrefixCount, UnknownRoomCategory.Monster) } : [])
            .Concat(query.Players.Where(player => player.Conditions.FirstActUnknownMonsterPrefixCount > 0)
                .Select(player => new PrefixRequirement(player.Slot, player.Conditions.FirstActUnknownMonsterPrefixCount, UnknownRoomCategory.Monster))).ToArray();
    }
    internal static bool HasTreasure(SearchModel request)
    {
        var query = request.CompiledSearch.NormalizedQuery;
        return query.TreasureRelics is { IsEmpty: false } || query.Players.Any(player => player.Conditions.TreasureRelics is { IsEmpty: false });
    }
    internal static bool HasConditions(SearchModel request)
    {
        var query = request.CompiledSearch.NormalizedQuery;
        return UnknownRoomPrefixRequirements.HasConditions(query) || query.TreasureRelics is { IsEmpty: false } ||
            query.Players.Any(static player =>
                player.Conditions.TreasureRelics is { IsEmpty: false });
    }

    internal static bool TryOrdinaryUnknown(SearchModel request, out int prefix, out string cause)
    {
        prefix = Prefixes(request).Select(requirement => requirement.Count).DefaultIfEmpty(0).Max();
        var party = request.CompiledSearch.Context.Party;
        if (prefix == 0) { cause = "FirstActUnknownEventPrefix.NotRequested"; return false; }
        if (request.ProfileId != RuntimeProfileId.Beta111 || party is null || party.Players.Count is < 2 or > 4)
        { cause = "FirstActUnknownEventPrefix.PartyProfileUnsupported"; return false; }
        if (party.Players.Any(owner => !owner.IsBeta111Context || !owner.CanUseCurrentModel) ||
            party.World.Beta109Generation is not { HasExactPartyRoster: true, NoUnknownHooksOrModifiers: true })
        { cause = "FirstActUnknownEventPrefix.PartyOrdinaryAuthorityUnavailable"; return false; }
        cause = ""; return true;
    }

    // Only an internal execution projection. The caller retains the original
    // request, fingerprint and all obligations for delivery and final combination.
    internal static SearchModel IndependentDomains(SearchModel request)
        => IndependentProjections.GetValue(request, static key => new Lazy<SearchModel>(
            () => CompileIndependentDomains(key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static SearchModel CompileIndependentDomains(SearchModel request)
    {
        SearchQuery Strip(SearchQuery query) => query with { TreasureRelics = null, FirstActUnknownEventPrefixCount = 0, FirstActUnknownMonsterPrefixCount = 0 };
        var query = Strip(request.CompiledSearch.NormalizedQuery) with {
            Players = request.CompiledSearch.NormalizedQuery.Players.Select(player => player with { Conditions = Strip(player.Conditions) }).ToArray() };
        var compiled = SearchCompiler.Compile(query, request.CompiledSearch.Context);
        return SearchPreparationCompiler.ForPlayer(request,compiled) with
        { PartyOpeningChoices=request.PartyOpeningChoices,ExactOptions=request.ExactOptions };

    }

    internal static bool ChestNeedsOpening(SearchModel request) =>
        request.CompiledSearch.NormalizedQuery is { TreasureRelics.IsEmpty: false } query &&
        query.Players.Any(p => p.Conditions.OpeningRoute is not null ||
            p.Conditions.HasCombatRewardConstraints && request.CompiledSearch.PlayerSearches[p.Slot]
                .ResolvedRouteSemantics.CombatReward.Kind == ResolvedCombatRewardRouteKind.AnyRealOpeningRoute);

    internal static SearchQueryEvaluation EvaluateChest(SearchModel request, ulong root, IEnumerable<NeowChoiceResult> selected)
    {
        var party = request.CompiledSearch.Context.Party!;
        var goals = request.CompiledSearch.NormalizedQuery.TreasureRelics!;
        if (request.CompiledSearch.Context.AppliedCustomRun?.Has("VINTAGE") == true)
            return SearchQueryEvaluation.Unknown("PartyTreasure.VintageNeedsPriorRewards");
        var chest = PartyFirstChest.Predict(party, root, selected);
        // Party goals are distinct identities in the same row. Independent
        // offers can witness them, but unknown seats cannot count twice.
        if (chest.Issue.Length != 0)
        {
            int missing = goals.Slots.Take(goals.Count).Count(k => !chest.Offers.Contains(k!.Value));
            if (missing > party.Players.Count - chest.Offers.Length)
                return SearchQueryEvaluation.NoMatch("PartyTreasure.TooFewRemainingOffers");
            if (missing > 0) return SearchQueryEvaluation.Unknown(chest.Issue);
        }
        // One draw per concrete opening, never a union of separate branches.
        for (int i = 0; i < goals.Count; i++)
            if (!chest.Offers.Contains(goals.Slots[i]!.Value))
                return SearchQueryEvaluation.NoMatch("PartyTreasure.NotOffered:" + goals.Slots[i]!.Value.Serialized);
        var evidence = new SearchMatchEvidence[goals.Count];
        for (int i = 0; i < goals.Count; i++)
            evidence[i] = new(ChestEvidence, goals.Slots[i]!.Value,
                EvidenceCode: new("search.treasure.shared-first-ordinary-before-vote"), ProfileId: request.ProfileId,
                StreamDomain: TreasureRelicPredictionResult.RngStream, AuthorityFingerprint: party.Fingerprint,
                OrderedOptionKeys: chest.Issue.Length == 0 ? chest.Offers : null, Ordinal: 1, ConditionId: i == 0 ? "PartyTreasure" : $"PartyTreasure.{i + 1}");
        return SearchQueryEvaluation.Match(evidence);
    }

    internal static SearchQueryEvaluation Evaluate(SearchModel request, ulong root, bool chestCheckedAtOpening = false)
    {
        var requirements = Prefixes(request);
        SearchQueryEvaluation unknown = SearchQueryEvaluation.Match();
        if (requirements.Length > 0)
        {
            if (!TryOrdinaryUnknown(request, out int count, out string cause)) unknown = cause == "FirstActUnknownEventPrefix.PartyProfileUnsupported"
                ? SearchQueryEvaluation.Unsupported(cause) : SearchQueryEvaluation.Unknown(cause);
            else
            {
                bool juzu = ExplicitOpeningRelicFacts.HasDeclaredJuzuForUnknownRooms(request.CompiledSearch.NormalizedQuery);
                var matches = CustomWorldRules.MatchesUnknownPrefix(request.CompiledSearch.Context, root, juzu, count,
                    (i, room) => requirements.All(r => i >= r.Count || room == r.Category));
                var evidence = requirements.Select(requirement =>
                    new SearchMatchEvidence(requirement.ConditionId + "Matched",
                        EvidenceCode: new("search.initial-rooms.standard-multiplayer-shared"),
                        ProfileId: request.ProfileId, Act: 1, StreamDomain: "unknown_map_point",
                        AuthorityFingerprint: request.CompiledSearch.Context.Party!.Fingerprint,
                        Ordinal: requirement.Count, ConditionId: requirement.ConditionId)).ToArray();
                if (matches == true) unknown = SearchQueryEvaluation.Match(evidence);
                else if (matches is null) unknown = SearchQueryEvaluation.Unknown("UnknownRoomPrefix.MissingFirstRunFact");
                else
                {
                    var failed = requirements.FirstOrDefault(r => CustomWorldRules.MatchesUnknownPrefix(request.CompiledSearch.Context,
                        root, juzu, r.Count, (_, room) => room == r.Category) == false);
                    unknown = SearchQueryEvaluation.NoMatch(failed.Count == 0 ? "UnknownRoomPrefix.EventMonsterConflict" :
                        failed.ConditionId + (failed.Category == UnknownRoomCategory.Monster ? ".NonMonsterEncounter" : ".NonEventEncounter"));
                }
            }
        }
        var query = request.CompiledSearch.NormalizedQuery;
        if (query.Players.Any(p => p.Conditions.TreasureRelics is { IsEmpty: false }))
            unknown = ProductionExactSearchEvaluator.CombineIndependentEvaluations(unknown,
                SearchQueryEvaluation.Unsupported("InitialRooms.SinglePlayerOnly"));
        if (chestCheckedAtOpening || query.TreasureRelics is not { IsEmpty: false }) return unknown;
        return ProductionExactSearchEvaluator.CombineIndependentEvaluations(unknown, ChestNeedsOpening(request)
            ? SearchQueryEvaluation.Unknown("PartyTreasure.OpeningUnresolved") : EvaluateChest(request, root, []));
    }
}
