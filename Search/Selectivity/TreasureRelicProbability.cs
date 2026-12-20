using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

// Initial shared bags are uniform permutations. Only the first two ordinary
// treasure encounters are modeled, with the existing upward rarity fallback.
internal static class TreasureRelicProbability
{
    internal const string ComponentId = "R.InitialTreasure";
    internal static SearchSelectivityEstimate Estimate(SearchSelectivityInput input)
    {
        var condition = input.CompiledSearch.NormalizedQuery.TreasureRelics;
        SearchSelectivityEstimate Unknown(string issue) => SearchSelectivityEstimate.Unpriced(
            "Probability.Treasure." + issue, "The initial shared relic bags or supported treasure context are unavailable.");
        if (condition is null || condition.IsEmpty) return Result(1);
        if (!condition.IsValid) return Unknown("InvalidCondition");
        if (input.ProfileId != RuntimeProfileId.Beta111) return Unknown("ProfileUnsupported");
        if (input.CompiledSearch.Context.Party is not null)
            return EstimateParty(input, condition);
        if (input.Authority.PlayersCount != 1)
            return Unknown("PartyAllocationUnmodeled");
        var acquired = ExplicitOpeningRelicFacts.EnumerateGuaranteed(input.CompiledSearch.NormalizedQuery).ToHashSet();
        var required = condition.RemainingAfterOpening(acquired);
        // Exact accepts each actual opening acquisition as one goal witness,
        // even when unrelated future treasure observations are unavailable.
        if (required.All(key => key is null)) return Result(1);
        bool suppression = TreasureRelicPredictor.SuppressesFirstEncounter(acquired);
        if (suppression && condition.NeedsFirstEncounter(required)) return Result(0);
        var generation = input.Authority.WorldAuthority?.Beta109Generation;
        if (generation is null || generation.SharedRelicBuckets.Count == 0 ||
            generation.SharedRelicBuckets.Any(bucket => !bucket.OrderExact)) return Unknown("SharedBagAuthorityMissing");
        acquired.UnionWith(generation.RemovedOpeningBagRelics ?? []);
        string[] rarities = ["Common", "Uncommon", "Rare"];
        var bags = new ModelKey[3][];
        var seen = new HashSet<ModelKey>();
        bool? allowsCandy = RuntimeProfilePolicies.UsesChildStreamShuffle(generation.RngSemantics)
            ? StandardOpeningRelicEligibility.AllowsLastingCandy(input.Authority) : true;
        for (int lane = 0; lane < 3; lane++)
        {
            var candidates = generation.SharedRelicBuckets.Where(bucket =>
                bucket.BucketId.Split(':').Last().Equals(rarities[lane], StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length != 1) return Unknown("SharedLaneMissingOrAmbiguous:" + rarities[lane]);
            if (candidates[0].OrderedEntries.Any(e => e.UnmodeledRunEligibility && !acquired.Contains(e.RelicKey)))
                return Unknown("SharedDropEligibilityUnknown");
            var candy = StandardOpeningRelicEligibility.LastingCandy;
            if (allowsCandy is null && candidates[0].OrderedRelics.Contains(candy) && !acquired.Contains(candy))
                return Unknown("LastingCandyEligibilityUnavailable");
            bags[lane] = candidates[0].OrderedRelics.Where(key => !acquired.Contains(key) &&
                StandardOpeningRelicEligibility.AllowsEarly(key, 1, allowsCandy) == true).ToArray();
            if (bags[lane].Any(key => !key.IsValid || !seen.Add(key))) return Unknown("SharedIdentityInvalidOrDuplicated");
        }
        ModelKey[] targets = required.Where(key => key.HasValue).Select(key => key!.Value).Distinct().ToArray();
        int[] targetLanes = targets.Select(key => Array.FindIndex(bags, bag => bag.Contains(key))).ToArray();
        int circlet = Array.FindIndex(targets, key => key.Entry == "CIRCLET");
        int end = condition.StartOrdinal + condition.Count - 1;
        var outputs = new int[end];
        var taken = new int[3];
        double Visit(int ordinal, int used)
        {
            if (ordinal == end)
            {
                int windowStart = condition.StartOrdinal - 1;
                if (condition.OrderMode == TreasureRelicOrderMode.Ordered)
                    return Enumerable.Range(0, condition.Count).All(slot => required[slot] is not { } target ||
                        outputs[windowStart + slot] == Array.IndexOf(targets, target)) ? 1 : 0;
                int assigned = 0;
                foreach (var target in required.Where(key => key.HasValue))
                {
                    int wanted = Array.IndexOf(targets, target!.Value);
                    int index = Enumerable.Range(windowStart, condition.Count).FirstOrDefault(i =>
                        (assigned & (1 << i)) == 0 && outputs[i] == wanted, -1);
                    if (index < 0) return 0;
                    assigned |= 1 << index;
                }
                return 1;
            }
            if (suppression && ordinal == 0) { outputs[ordinal] = -2; return Visit(ordinal + 1, used); }
            double total = 0;
            double[] mass = [.5, .33, .17];
            for (int rolled = 0; rolled < 3; rolled++)
            {
                int lane = rolled;
                while (lane < 3 && taken[lane] == bags[lane].Length) lane++;
                if (lane == 3) { outputs[ordinal] = circlet; total += mass[rolled] * Visit(ordinal + 1, used); continue; }
                int remaining = bags[lane].Length - taken[lane];
                var available = Enumerable.Range(0, targets.Length).Where(index => targetLanes[index] == lane && (used & (1 << index)) == 0).ToArray();
                taken[lane]++;
                foreach (int index in available)
                { outputs[ordinal] = index; total += mass[rolled] / remaining * Visit(ordinal + 1, used | (1 << index)); }
                int others = remaining - available.Length;
                if (others > 0) { outputs[ordinal] = -1; total += mass[rolled] * others / remaining * Visit(ordinal + 1, used); }
                taken[lane]--;
            }
            return total;
        }
        return Result(Visit(0, 0));
    }

    private static SearchSelectivityEstimate EstimateParty(SearchSelectivityInput input, TreasureRelicSearchCondition condition)
    {
        var compiled = input.CompiledSearch;
        var party = compiled.Context.Party!;
        SearchSelectivityEstimate Unknown(string reason) => SearchSelectivityEstimate.Unpriced(
            "Probability.Treasure.Party." + reason, "The first shared row cannot be priced from the initial bag alone.");
        if (!condition.IsPartyFirstChest ||
            PartyFirstChest.Source(party) is not { } source || compiled.Context.AppliedCustomRun is { Modifiers.Length: > 0 })
            return Unknown("SharedBagUnavailable");
        var removed = new HashSet<ModelKey>(source.RemovedOpeningBagRelics ?? []);
        foreach (var seat in compiled.NormalizedQuery.Players)
        {
            if (seat.Conditions.TreasureRelics is { IsEmpty: false }) return Unknown("PersonalAward");
            if (seat.Conditions.OpeningRoute is { } opening)
            {
                var key = opening.RouteRelicKey;
                if (key == BaseGameModelKeys.Relics.NeowsBones || key == BaseGameModelKeys.Relics.SmallCapsule ||
                    key == BaseGameModelKeys.Relics.LargeCapsule || key == BaseGameModelKeys.Relics.SilverCrucible)
                    return Unknown("OpeningDependent");
                removed.Add(key);
            }
            else if (seat.Conditions.HasCombatRewardConstraints && compiled.PlayerSearches[seat.Slot]
                         .ResolvedRouteSemantics.CombatReward.Kind == ResolvedCombatRewardRouteKind.AnyRealOpeningRoute)
                return Unknown("OpeningDependent");
        }
        var seen = new HashSet<ModelKey>();
        bool? candy = PartyFirstChest.AllowsCandy(party);
        double[] mass = [.50, .33, .17];
        // Assign distinct targets to distinct rolls. Each occupied roll pays its
        // rarity mass and uses one fewer remaining identity of that rarity.
        double probability = 1;
        int assigned = 0;
        for (int lane = 0; lane < 3; lane++)
        {
            var buckets = source.SharedRelicBuckets.Where(b => PartyFirstChest.Lane(b) == lane).ToArray();
            if (buckets.Length != 1) return Unknown("MissingRarity");
            if (buckets[0].OrderedEntries.Any(e => e.UnmodeledRunEligibility && !removed.Contains(e.RelicKey)))
                return Unknown("SharedDropEligibilityUnknown");
            var keys = buckets[0].OrderedRelics.Where(k => !removed.Contains(k) && PartyFirstChest.Allowed(k, candy)).ToArray();
            if (keys.Any(k => !k.IsValid || k.Category != "RELIC" || !seen.Add(k))) return Unknown("AmbiguousIdentity");
            bool uncertain = candy is null && keys.Contains(StandardOpeningRelicEligibility.LastingCandy);
            // Even if all rolls use this rarity, no refresh or spillover may
            // affect any slot. The target then has only one possible position.
            if (keys.Length - (uncertain ? 1 : 0) < source.PlayerCount) return Unknown("MayRefresh");
            int needed = condition.Slots.Take(condition.Count).Count(k => keys.Contains(k!.Value));
            if (needed == 0) continue;
            if (uncertain) return Unknown("FirstRunUnknown");
            for (int i = 0; i < needed; i++)
                probability *= (source.PlayerCount - assigned++) * mass[lane] / (keys.Length - i);
        }
        if (assigned != condition.Count) return Unknown("TargetUnavailable");
        return SearchSelectivityEstimate.Exact(probability, SearchSelectivityMethod.WithoutReplacement,
            SearchSelectivityCoverage.ExactRequestedConjunction, SearchSelectivityDependencyClass.AssumedIndependent,
            "Probability.Treasure.PartyFirstRow", "All requested identities in one shared row, with distinct rolls and no replacement per rarity.",
            ["FirstOrdinaryChestBeforeVote=true", "NoInterveningSharedBagDraws=true", "NoRefreshOrFallback=true"]);
    }

    private static SearchSelectivityEstimate Result(double p) => SearchSelectivityEstimate.Exact(p,
        SearchSelectivityMethod.WithoutReplacement, SearchSelectivityCoverage.ExactRequestedConjunction,
        SearchSelectivityDependencyClass.AssumedIndependent, "Probability.Treasure.InitialSharedBag",
        "First two ordinary encounters; rarity mass .5/.33/.17, upward empty-lane fallback, shared front without replacement.",
        ["UnspecifiedOpeningOutcomesHaveNoInfluence=OwnerApproved", "OnlyExplicitAcquisitionsRemoved=true",
            "TreasureAndOtherConditions=OwnerApprovedIndependentApproximation", "ExactReplayAndHeldStateUnchanged=true"]);

    internal static JointSelectivityComponent EstimateComponent(SearchSelectivityInput input)
    {
        var estimate = Estimate(input);
        return new(ComponentId, "TreasureRelics", "Initial shared bags", estimate.Probability, estimate.EvidenceCode,
            JointSelectivityCombinationMethod.IndependentProduct, SearchSelectivityDependencyClass.AssumedIndependent,
            estimate.IsPriced, estimate.Probability > 0, estimate.Notes, estimate.Assumptions);
    }

    internal static JointSelectivityResult Compose(SearchSelectivityInput input, Func<SearchSelectivityInput, JointSelectivityResult> other)
    {
        var query = input.CompiledSearch.NormalizedQuery;
        if (input.CompiledSearch.Context.Party is not null)
        {
            var rest = query with { TreasureRelics = null, Players = query.Players.Select(player => player with
                { Conditions = player.Conditions with { TreasureRelics = null } }).ToArray() };
            var baseline = other(SearchSelectivityInput.From(SearchCompiler.Compile(rest, input.CompiledSearch.Context)));
            if (query.TreasureRelics is not { IsEmpty: false })
            {
                const string evidence = "Probability.Treasure.PartyAllocationUnmodeled";
                return JointSelectivityEstimator.WithUnpricedBlock(baseline, evidence,
                    "Only offers before voting are modeled.", evidence, []);
            }
            var row = EstimateComponent(input);
            if (!baseline.ExactlyImpossible && row.Probability.HasValue && query.Players.Any(p =>
                    p.Conditions.RelicSequenceConstraints.Count > 0 || p.Conditions.RelicShopSequenceConditions.Count > 0))
                return JointSelectivityResult.Partial("Probability.Treasure.PartyJointUnknown",
                    "Personal bag constraints also depend on the initial shuffle stream.",
                    "Retain the chest marginal only.", [..baseline.KnownComponents, row],
                    [..baseline.UnknownComponents, "Party.InitialBagJoint"], baseline.DependencyGraph, baseline.Branches,
                    [..baseline.Assumptions, ..row.Assumptions]);
            return FirstActUnknownEventProbability.Combine(baseline, row, "PartyFirstChest");
        }
        var remainder = SearchCompiler.Compile(query with { TreasureRelics = null }, input.CompiledSearch.Context);
        return FirstActUnknownEventProbability.Combine(other(SearchSelectivityInput.From(remainder)), EstimateComponent(input), "Treasure");
    }
}
