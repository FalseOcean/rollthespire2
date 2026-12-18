using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

// Author intent is the allowed set, never a persisted complement of today's catalog.
public sealed record NeowOfferWhitelistSearchCondition(IReadOnlyList<ModelKey> AllowedKeys);

internal static class NeowOfferWhitelist
{
    internal static bool Matches(NeowOfferWhitelistSearchCondition? condition, IEnumerable<ModelKey> offers) =>
        condition is null || offers.All(condition.AllowedKeys.Contains);

    internal static bool Matches(NeowOfferWhitelistSearchCondition? condition, ModelKey first, ModelKey second, ModelKey third) =>
        condition is null || condition.AllowedKeys.Contains(first) && condition.AllowedKeys.Contains(second) && condition.AllowedKeys.Contains(third);

    // Compare the visible prefix with the largest possible extension.
    // A positive needs one witness. Bans and whitelists range over the menu.
    internal static bool DependsOnExtra(IReadOnlyList<ModelKey> known, IReadOnlyList<ModelKey> extras,
        ModelKeySetFilter filter, NeowOfferWhitelistSearchCondition? whitelist, ModelKey? selected)
    {
        if (extras.Count == 0 || known.Any(filter.Ban.Contains) || !Matches(whitelist, known)) return false;
        bool Potential(ModelKey key) => !filter.Ban.Contains(key) && (whitelist is null || whitelist.AllowedKeys.Contains(key)) &&
            (known.Contains(key) || extras.Contains(key));
        if (selected is { } route && !Potential(route) || !filter.All.All(Potential) ||
            filter.Any.Count > 0 && !filter.Any.Any(Potential)) return false;
        return selected is { } target && !known.Contains(target) ||
            !QueryKeySetPredicate.MatchesKeySet(known, filter) ||
            extras.Any(filter.Ban.Contains) || !Matches(whitelist, extras);
    }

    internal static bool TryProject(NeowOfferWhitelistSearchCondition? condition,
        RuntimeContextAuthoritySnapshot authority, ModelKeySetFilter original, out ModelKeySetFilter projected)
    {
        projected = original;
        if (condition is null) return true;
        if (authority.CapturedNeowOffers is { PossibleExtraOffers.IsDefaultOrEmpty: false }) return false;
        if (!ModernNeowIdentityRules.TryGetEligibleCursePool(authority, out var curses)) return false;
        var preparation = authority.NeowPreparation;
        var universe = curses.Concat(curses.SelectMany(curse =>
        {
            var pool = preparation.ForCurse(curse);
            return pool.FixedCandidates.Concat(pool.AppendChoices.SelectMany(choice =>
                new[] { choice.TrueCandidate, choice.FalseCandidate }));
        })).Distinct();
        projected = original with { Ban = original.Ban.Concat(universe.Where(key =>
            !condition.AllowedKeys.Contains(key))).Distinct().ToArray() };
        return true;
    }
}
