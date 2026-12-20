using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

// Dread's dominions act in combat. Ascender's Bane enters the deck on
// later act entries, after all initial observations. The reward filters
// start at the opening and do not simulate crossing an act boundary.
internal static class DreadSearchRules
{
    internal const int Ascension = 10;
    internal static bool IsDread(CustomRunSearchConfig? run) =>
        string.Equals(run?.BaseMode, "Dread", StringComparison.OrdinalIgnoreCase);

    internal static SearchQueryEvaluation? Check(CompiledSearch search)
    {
        var context = search.Context;
        return CheckSetup(search.NormalizedQuery.CustomRun!, context.Detection.NormalizedVersion, context.Ascension,
            context.Party?.Players ?? [context.Authority]);
    }

    internal static SearchQueryEvaluation? CheckSetup(CustomRunSearchConfig config, string version,
        int ascension, IReadOnlyList<RuntimeContextAuthoritySnapshot> players)
    {
        if (version is not (RuntimeVersionCompatibility.Beta113Version or "0.113.1" or
            RuntimeVersionCompatibility.Beta114Version or RuntimeVersionCompatibility.Beta115Version))
            return SearchQueryEvaluation.Unsupported("query.dread.version");
        if (ascension != Ascension)
            return SearchQueryEvaluation.Unsupported("query.dread.ascension");
        if (CustomRunPredicates.Unsupported(config) is { } issue)
            return SearchQueryEvaluation.Unsupported(issue);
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
}
