using RolltheSpire2.Search.FamilyExecution.TransformationCounts;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>
/// A single Ancient source with a fixed pool. An unpinned reward opening can
/// select one of several possible windows of the same personal stream.
/// All requirements in this shape observe the same draws. The Ancient offer
/// and final search disposition are established by their existing owners.
/// </summary>
internal sealed partial class TransformationAncientNumericalPlan
{
    private readonly record struct CandidateRule(int Counter, int Minimum, int Maximum, bool Rare);

    private static readonly TransformationAncientNumericalPlan Impossible = new(0, 0, [], 0, 0, 0, false);
    private readonly ulong _streamSeedOffset;
    private readonly int _openingDraws;
    private readonly int _drawCount, _counterCount, _minimumTargets, _minimumRare;
    private readonly CandidateRule[] _candidateRules;
    private readonly bool _requiresRareRemainder;

    private TransformationAncientNumericalPlan(ulong streamSeedOffset, int drawCount, CandidateRule[] candidateRules,
        int counterCount, int minimumTargets, int minimumRare, bool requiresRareRemainder, int openingDraws = 0)
    {
        _streamSeedOffset = streamSeedOffset;
        _openingDraws = openingDraws;
        _drawCount = drawCount;
        _candidateRules = candidateRules;
        _counterCount = counterCount;
        _minimumTargets = minimumTargets;
        _minimumRare = minimumRare;
        _requiresRareRemainder = requiresRareRemainder;
    }

    internal static TransformationAncientNumericalPlan? TryCreate(SearchModel model) =>
        TransformationAggregateCondition.UsesRewardOpening(model) ? null : CreateFixedPool(model);

    internal static Func<ulong, bool>? TryCreateOpeningUnion(SearchModel model)
    {
        if (!TransformationAggregateCondition.UsesRewardOpening(model)) return null;
        var windows = PandoraRewardOpening.PossibleWindows(model).ToArray();
        int capacity = windows.Max(w => w.Count);
        if (capacity > TransformationRelicProjector.ProjectionDrawBudget || CreateFixedPool(model, capacity) is not { } plan)
            return null;
        // In automatic mode every opening draw also spends one material.
        // All shorter windows fit in the longest prefix, so one test suffices
        // for targets and minimum rarity. Exact still selects the real opening.
        if (model.Evaluation.TransformationAggregate!.IsAutomaticPandora && !plan._requiresRareRemainder)
            return plan.Matches;
        // Compile counters for the largest legal quantity, then test each
        // actual length. Extra draws can invalidate a remaining-rare request.
        return root =>
        {
            foreach (var (offset, count) in windows)
                if (plan.Matches(root, offset, count)) return true;
            return false;
        };
    }

    private static TransformationAncientNumericalPlan? CreateFixedPool(SearchModel model, int? capacity = null)
    {
        var authority = model.Authority;
        var evaluation = model.Evaluation;
        if (evaluation.TransformationAggregate is not { } condition ||
            !ScopedTransformationPools.SupportsAncientOnly(model, condition))
            return null;

        // Explicit openings are already accounted for in the editor's quantity.
        int openingDraws = ScopedTransformationPools.OpeningDrawCount(model, evaluation.NeowRoute?.RouteRelicKey);
        int drawCount = capacity ?? condition.AncientOpportunityCount;
        if (drawCount == 0) return Impossible;

        var projector = TransformationRelicProjector.Capture(authority.EffectAuthority,
            assumeAuthoredBasics: true, multiplayer: authority.PlayersCount > 1);
        if (projector is null) return null;
        var ordered = projector.OrderedCandidates;
        var rarities = new Dictionary<ModelKey, bool>();
        foreach (var card in ordered)
        {
            bool rare = card.Rarity == EffectCardRarity.Rare;
            if (!rarities.TryAdd(card.CardKey, rare) && rarities[card.CardKey] != rare) return null;
        }

        var requirements = condition.ResultRequirements.Count == 0
            ? [new TransformationResultRequirement([], condition.Predicate, condition.MinimumRareCount, condition.TargetMultiset)]
            : condition.ResultRequirements;
        var minimums = new Dictionary<ModelKey, int>();
        var nonRareMaximums = new Dictionary<ModelKey, int>();
        int minimumRare = 0;
        bool requiresRareRemainder = false;
        foreach (var requirement in requirements)
        {
            var targets = new Dictionary<ModelKey, int>();
            foreach (ModelKey key in requirement.TargetMultiset)
            {
                if (!rarities.ContainsKey(key)) return Impossible;
                targets[key] = targets.GetValueOrDefault(key) + 1;
            }
            foreach (var (key, count) in targets)
                minimums[key] = Math.Max(count, minimums.GetValueOrDefault(key));
            minimumRare = Math.Max(minimumRare, requirement.MinimumRareCount);
            if (requirement.Predicate != TransformationAggregatePredicate.ContainsMultisetAndRemainingRare) continue;
            requiresRareRemainder = true;
            foreach (var (key, rare) in rarities)
                if (!rare)
                    nonRareMaximums[key] = Math.Min(targets.GetValueOrDefault(key), nonRareMaximums.GetValueOrDefault(key, drawCount));
        }

        long minimumTargets = minimums.Values.Sum(value => (long)value);
        if (minimumTargets > drawCount || minimumRare > drawCount) return Impossible;
        var byCard = new Dictionary<ModelKey, CandidateRule>();
        int counterCount = 0;
        foreach (var (key, rare) in rarities)
        {
            int minimum = minimums.GetValueOrDefault(key);
            int maximum = nonRareMaximums.GetValueOrDefault(key, drawCount);
            if (minimum > maximum) return Impossible;
            byCard.Add(key, new(minimum > 0 || maximum > 0 && maximum < drawCount ? counterCount++ : -1, minimum, maximum, rare));
        }

        var candidateRules = new CandidateRule[ordered.Length];
        for (int index = 0; index < candidateRules.Length; index++)
            candidateRules[index] = byCard[ordered[index].CardKey];
        // Beta111 named streams add their name hash to the player root.
        ulong streamSeedOffset = Beta111Profile.Instance.DeriveNamedStreamSeed((ulong)authority.PlayerSlotIndex, "transformations");
        return new(streamSeedOffset, drawCount, candidateRules, counterCount, (int)minimumTargets, minimumRare, requiresRareRemainder, openingDraws);
    }

    internal Model? Counts()
    {
        int count = _counterCount + (_minimumRare > 0 ? 1 : 0);
        if (count > CountProjection.Rows || _drawCount == 0) return null;
        var rows = new Row[count];
        if (_minimumRare > 0) rows[^1] = new(_minimumRare, int.MaxValue);
        var rank = new ulong[_candidateRules.Length];
        for (int i = 0; i < rank.Length; i++)
        {
            var rule = _candidateRules[i];
            if (rule.Maximum == 0) { rank[i] = CountProjection.Blocked; continue; }
            if (rule.Counter >= 0)
            {
                rows[rule.Counter] = new(rule.Minimum, rule.Maximum);
                rank[i] = CountProjection.Unit(rule.Counter);
            }
            if (rule.Rare && _minimumRare > 0) rank[i] |= CountProjection.Unit(_counterCount);
        }
        return Model.Create(rows, [new Run(_streamSeedOffset, _openingDraws, _drawCount, rank)]);
    }

    internal (ulong Offset, int Count, Func<int, bool> Accept)? RequiredFirst()
    {
        if (_openingDraws != 0 || _drawCount == 0) return null;
        bool allTargets = _minimumTargets == _drawCount, allRare = _minimumRare == _drawCount;
        if (!allTargets && !allRare && !_requiresRareRemainder) return null;
        return (_streamSeedOffset, _candidateRules.Length, i => {
            var rule = _candidateRules[i];
            return rule.Maximum > 0 && (!allTargets || rule.Minimum > 0) && (!allRare || rule.Rare);
        });
    }

    internal TransformationCountPrefix? CompileRequiredDrawPrefix()
    {
        // A card can satisfy a target and a rarity constraint at the same
        // time. Use one necessary condition, never add their minimums.
        TransformationCountPrefix? Probe(int required, Func<CandidateRule, bool> accepts) =>
            required < 2 ? null : TransformationCountPrefix.TryCompile(_streamSeedOffset, _drawCount, _drawCount,
                required, _candidateRules.Length, i => accepts(_candidateRules[i]), _openingDraws);

        return Probe(_minimumTargets, card => card.Minimum > 0)
            ?? Probe(_minimumRare, card => card.Rare)
            ?? (_requiresRareRemainder ? Probe(_drawCount, card => card.Maximum > 0) : null);
    }

    // Allocate one bit per requested copy. A draw can clear one live bit for
    // its identity, even when several pool entries produce the same card.
    internal Func<ulong, bool>? CompileRepeatedCardMatcher()
    {
        if (_minimumTargets <= _counterCount || _minimumTargets > 64 || _minimumRare != 0 ||
            _requiresRareRemainder || _candidateRules.Any(rule => rule.Maximum < _drawCount)) return null;
        var byCounter = new ulong[_counterCount];
        int bits = 0;
        for (int i = 0; i < _candidateRules.Length; i++)
        {
            var rule = _candidateRules[i];
            if (rule.Counter < 0 || byCounter[rule.Counter] != 0) continue;
            ulong copies = rule.Minimum == 64 ? ulong.MaxValue : (1UL << rule.Minimum) - 1;
            byCounter[rule.Counter] = copies << bits;
            bits += rule.Minimum;
        }
        ulong all = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
        var supplies = _candidateRules.Select(rule => rule.Counter < 0 ? 0UL : byCounter[rule.Counter]).ToArray();
        return root =>
        {
            var rng = new Beta110FastRng(unchecked(root + _streamSeedOffset));
            for (int i = 0; i < _openingDraws; i++) rng.NextDouble();
            ulong missing = all;
            int slack = _drawCount - _minimumTargets;
            while (true)
            {
                ulong available = missing & supplies[rng.NextInt(supplies.Length)];
                if (available == 0)
                {
                    if (--slack < 0) return false;
                }
                else
                {
                    missing ^= available & unchecked(0UL - available);
                    if (missing == 0) return true;
                }
            }
        };
    }

    internal Func<ulong, bool>? CompileDistinctCardMatcher()
    {
        if (_counterCount is < 2 or > 32 || _minimumTargets != _counterCount || _minimumRare != 0 ||
            _requiresRareRemainder || _candidateRules.Any(rule => rule.Minimum > 1 || rule.Maximum < _drawCount))
            return null;
        var slots = _candidateRules.Select(rule => rule.Counter < 0 ? 0u : 1u << rule.Counter).ToArray();
        return root =>
        {
            var rng = new Beta110FastRng(unchecked(root + _streamSeedOffset));
            for (int i = 0; i < _openingDraws; i++) rng.NextDouble();
            uint seen = 0;
            int missing = _minimumTargets;
            for (int left = _drawCount; missing <= left; left--)
            {
                uint target = slots[rng.NextInt(slots.Length)];
                if (target == 0 || (seen & target) != 0) continue;
                seen |= target;
                if (--missing == 0) return true;
            }
            return false;
        };
    }

    internal bool Matches(ulong root) => Matches(root, _openingDraws, _drawCount);

    private bool Matches(ulong root, int openingDraws, int draws)
    {
        if (_drawCount == 0 || draws == 0) return false;
        var rng = new Beta110FastRng(unchecked(root + _streamSeedOffset));
        for (int i = 0; i < openingDraws; i++) rng.NextDouble();
        Span<int> occurrences = stackalloc int[_counterCount];
        occurrences.Clear();
        int targets = _minimumTargets, rare = _minimumRare;
        for (int remaining = draws; remaining > 0; remaining--)
        {
            if (targets > remaining || rare > remaining) return false;
            if (targets == 0 && rare <= 0 && !_requiresRareRemainder) return true;
            var candidate = _candidateRules[rng.NextInt(_candidateRules.Length)];
            if (candidate.Rare) rare--;
            if (candidate.Maximum == 0) return false;
            if (candidate.Counter < 0) continue;
            int count = ++occurrences[candidate.Counter];
            if (count > candidate.Maximum) return false;
            if (count <= candidate.Minimum) targets--;
        }
        return targets == 0 && rare <= 0;
    }

    // Keep one entry per draw index, even when several indices select the same card.
    // A shared counter belongs to the card identity and observes all its occurrences.
    internal uint[][] PackGpu()
    {
        uint[] meta = new uint[9 + 2 * _counterCount];
        meta[0] = (uint)_streamSeedOffset;
        meta[1] = (uint)(_streamSeedOffset >> 32);
        meta[2] = (uint)_drawCount;
        meta[3] = (uint)_candidateRules.Length;
        meta[4] = (uint)_minimumTargets;
        meta[5] = (uint)_minimumRare;
        meta[6] = _requiresRareRemainder ? 1u : 0u;
        meta[7] = (uint)_counterCount;
        meta[^1] = (uint)_openingDraws;
        var pool = new uint[_candidateRules.Length];
        for (int index = 0; index < pool.Length; index++)
        {
            var rule = _candidateRules[index];
            pool[index] = (rule.Rare ? 0x80000000u : 0u) | (rule.Maximum == 0 ? 0x40000000u : 0u) |
                (uint)(rule.Counter + 1);
            if (rule.Counter < 0) continue;
            meta[8 + 2 * rule.Counter] = (uint)rule.Minimum;
            meta[9 + 2 * rule.Counter] = (uint)rule.Maximum;
        }
        return [meta, pool];
    }
}
