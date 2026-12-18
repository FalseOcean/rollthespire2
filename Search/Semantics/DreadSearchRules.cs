using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

// Custom Dread shares the initial world with a modifier-free custom A10
// game. This equivalence ends before applying any opening choice.
internal static class DreadSearchRules
{
    internal const int Ascension = 10;
    internal static bool IsDread(CustomRunSearchConfig? run) =>
        string.Equals(run?.BaseMode, "Dread", StringComparison.OrdinalIgnoreCase);

    internal static SearchQueryEvaluation? Check(CompiledSearch search)
    {
        var context = search.Context;
        var query = search.NormalizedQuery;
        if (CheckSetup(query.CustomRun!, context.Detection.NormalizedVersion, context.Ascension,
            context.Party?.Players ?? [context.Authority]) is { } rejection) return rejection;
        if (!InitialOnly(query) || query.Players.Any(p =>
                p.SelectedOption != null || p.Results.Count != 0 || !InitialOnly(p.Conditions)))
            return SearchQueryEvaluation.Unsupported("query.dread.conditions");
        return null;
    }

    internal static SearchQueryEvaluation? CheckSetup(CustomRunSearchConfig config, string version,
        int ascension, IReadOnlyList<RuntimeContextAuthoritySnapshot> players)
    {
        if (version is not (RuntimeVersionCompatibility.Beta113Version or "0.113.1" or
            RuntimeVersionCompatibility.Beta114Version or RuntimeVersionCompatibility.Beta115Version))
            return SearchQueryEvaluation.Unsupported("query.dread.version");
        if (ascension != Ascension)
            return SearchQueryEvaluation.Unsupported("query.dread.ascension");
        if (config.Modifiers.Length != 0)
            return SearchQueryEvaluation.Unsupported("query.dread.modifiers");
        return CheckUnlocks(players.Select(player => player.SupportEvidence.Unlock));
    }

    internal static SearchQueryEvaluation? CheckUnlocks(IEnumerable<RequestUnlockEvidence> players)
    {
        // The lobby checks this epoch for *each* player, before combining
        // unlocks for the world. Use that player's declared facts only.
        int seat = 0;
        int? unread = null;
        foreach (var facts in players)
        {
            seat++;
            if (facts.Source == RequestFactSource.Unknown || !facts.Complete || facts.RevealedEpochs.IsDefault)
                unread ??= seat;
            else if (!facts.RevealedEpochs.Contains("DREAD_EPOCH"))
                return SearchQueryEvaluation.Unsupported("query.dread.locked:P" + seat);
        }
        return unread.HasValue ? SearchQueryEvaluation.Unknown("query.dread.unread:P" + unread) : null;
    }

    // Strip only the observations checked against native Custom Dread.
    // A newly added condition must not silently acquire Standard semantics.
    private static readonly string Empty = JsonSerializer.Serialize(SearchQuery.Empty);
    private static bool InitialOnly(SearchQuery q) => JsonSerializer.Serialize(q with
    {
        CustomRun = null, Players = [], VariantBossBranches = [],
        LegacyWorld = q.LegacyWorld with { BossFilters = [], BossOrdinalFilters = [] },
        StandardMaps = [], StandardMapRoutes = [], ElitePrefixResearch = null,
        LegacyNeow = q.LegacyNeow with { NeowRelics = ModelKeySetFilter.Empty },
        NeowOfferWhitelist = null, OpeningRoute = null
    }) == Empty;
}
