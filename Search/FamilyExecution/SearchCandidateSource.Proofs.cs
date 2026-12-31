using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using Interval = RolltheSpire2.Search.FamilyExecution.NeowStaticDrawGateCompiler.Interval;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class SearchCandidateSource
{
    internal bool Covers(IReadOnlyList<string> coverage) =>
        Kind == SearchCandidateKind.FirstDraw && coverage.Contains(Family);

    // Price only work left on this population. If a preceding filter
    // already checked both ranks, charge that reduction there exactly once.
    // None of these estimates participates in accepting or rejecting a seed.
    internal double? Conditional(IReadOnlyList<string> coverage, double? survival, IReadOnlySet<string>? passed = null,
        bool pairedEntry = false)
    {
        if (Kind != SearchCandidateKind.FirstDraw || survival is not double p) return survival;
        bool owner = Covers(coverage);
        if (owner) p /= Density;
        if (Pair is { Rate: > 0 and < 1 } pair)
        {
            // A numerical CPU decoder checks the pair at entry. An E
            // replay with a separate precheck can also supply it later.
            bool earlier = pairedEntry && passed?.Count > 0 ||
                EventPair is not null && passed?.Contains(EventResultFamily.Id) == true;
            bool here = pairedEntry || EventPair is not null && coverage.Contains(EventResultFamily.Id);
            if (owner && earlier) p /= pair.Rate;
            if (!owner && here && !earlier && passed?.Contains(Family) != true) p *= pair.Rate;
        }
        return Math.Min(1, p);
    }

    // NextInt is monotone in the 53-bit input. This remains valid for
    // unequal rank widths, disjoint stripes and their residual words.
    internal int? FixedRank(ulong stream, int bound)
    {
        if (!ConditionsStream(stream) || bound <= 0) return null;
        int first = Beta110FastRng.Rank(_ranges[0].LowerInclusive, bound);
        return first == Beta110FastRng.Rank(_ranges[^1].UpperExclusive - 1, bound) ? first : null;
    }

    // Enumerated ranks must imply the *complete* predicate. An estimate
    // close to one is never sufficient evidence to discard a predicate.
    internal bool SuppliesBody(FilterBodyDescription body) =>
        body.RequiredPassedCoverage is null && body.Coverage is [var id] && id == Family && Supplies(body.FirstDraw);

    internal bool Supplies(FamilyFirstDraw? draw) =>
        draw is not null && ConditionsStream(draw.StreamOffset) && _ranges.All(range =>
            draw.AcceptedRanks.Intervals.Any(i =>
                i.LowerInclusive <= range.LowerInclusive && range.UpperExclusive <= i.UpperExclusive));

    // Vanilla 0.115 alphabet and blocked-word count from the December
    // natural-seed study. Uniform hash occupancy is a planning estimate.
    // Twelve through fourteen characters give >150 spellings per root in
    // expectation, so the extended occupancy rounds to 1 in binary64.
    private const double EligibleTextCount = 2_324_504_194_531_282_196d;
    private static readonly double NaturalRootCoverage = 1 - Math.Exp(-Math.ScaleB(EligibleTextCount, -64));
    internal static double DeliveryCoverage(SearchCandidateKind kind, bool extended) =>
        extended ? 1 : kind == SearchCandidateKind.Text
            ? EligibleTextCount / Beta110SeedCodec.SpaceSize : NaturalRootCoverage;

    internal static IReadOnlyList<SearchCandidateSource> Options(SearchModel model)
    {
        if (model.ProfileId != RuntimeProfileId.Beta111) return [Text];
        var choices = new List<SearchCandidateSource> { Text, Direct };
        if (model.CompiledSearch.Context.Party is { } party)
        {
            // Only authored seat predicates are conjunctions. Never promote
            // an any-seat alternative to a necessary observation for one seat.
            foreach (var player in model.CompiledSearch.PlayerSearches.Take(party.Players.Count))
                Add(SearchPreparationCompiler.ForPlayer(model, player));
        }
        else Add(model);
        return choices;

        void Add(SearchModel child)
        {
            if (child.Authority.NoRunModifiers != true || !child.Authority.IsVanilla ||
                child.Authority.UsesBestEffortModel || !child.Authority.CanUseCurrentModel) return;
            if (child.Evaluation.TransformationAggregate is not null)
                AddDraws(TransformationAggregateFamily.Id, draws => TransformationAggregateFamily.OfferDraws(child, draws));
            if (child.Evaluation.HasNeowConstraints)
                AddDraws("N.Neow", draws => NeowReplayPlan.Compile(child, false).OfferDraws(child, draws));
            if (child.Evaluation.EventResultConditions.Count != 0)
                AddDraws(EventResultFamily.Id, draws => new EventResultFamilyPlan(child, prepareGpu: false).OfferDraws(draws));
            if (child.VariantOpening is { HasVariantRestrictions: true } variants)
                AddDraws(VariantOpeningFamily.Id, draws =>
                {
                    if (VariantOpeningPlan.TryCompile(child, variants, GpuNumericalVariant.NativeFloat64)?.CompileSelection() is { } draw)
                        draws.Require(draw.StreamOffset, draw.AcceptedRanks);
                });
        }

        void AddDraws(string family, Action<Draws> offer)
        {
            // An optional proposal failure cannot invalidate the generic sources.
            try { offer(new(family, choices)); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            { FamilyAuxiliaryEvidence.Report(ex, "CandidateSource", family, model.SnapshotFingerprint); }
        }
    }

    // Owners supply numerical facts, including the actual slot and stream.
    // Only the enumeration knows word layout, cursor versions and price.
    internal readonly struct Draws(string family, List<SearchCandidateSource> choices)
    {
        internal static Interval[] Ranks(int count, Func<int, bool> accept) =>
            NeowStaticDrawGateCompiler.TryCompileRanks(count, accept, count, out var gate)
                ? gate!.Intervals.ToArray() : [];

        internal void Require(ulong stream, int count, Func<int, bool> accept, bool original = false,
            double relativeCost = 1.12, Func<int, Func<int, bool>>? afterFirst = null)
        {
            if (NeowStaticDrawGateCompiler.TryCompileRanks(count, accept, count, out var gate))
                Require(stream, gate!, original, afterFirst is null ? null : CompilePairs(gate!, afterFirst), relativeCost);
        }

        // The dense decoder checks two intervals per stripe. When the
        // second word has more disjoint possibilities keep the largest
        // internal gap and admit the rest to the original matcher. Never
        // approximate the first word: it defines the actual enumeration.
        private static DrawPair[]? CompilePairs(NeowStaticDrawGateCompiler.Gate gate, Func<int, Func<int, bool>> after)
        {
            var result = new List<DrawPair>();
            foreach (var first in Individual(gate))
            {
                int rank = Beta110FastRng.Rank(first.LowerInclusive, gate.Bound);
                var ranges = Ranks(gate.Bound, after(rank));
                if (ranges.Length == 0) return null;
                if (ranges.Length == 1) result.Add(new(first, ranges[0]));
                else
                {
                    int split = Enumerable.Range(1, ranges.Length - 1)
                        .MaxBy(j => ranges[j].LowerInclusive - ranges[j - 1].UpperExclusive);
                    result.Add(new(first, new(ranges[0].LowerInclusive, ranges[split - 1].UpperExclusive)));
                    result.Add(new(first, new(ranges[split].LowerInclusive, ranges[^1].UpperExclusive)));
                }
            }
            return result.ToArray();
        }

        internal void Require(ulong stream, NeowStaticDrawGateCompiler.Gate gate, bool original = false,
            DrawPair[]? pairs = null, double relativeCost = 1.12)
        {
            // Adjacent ranks collapse for a Boolean gate but have to take turns in
            // a short scan. A whole rank may span 10^17 consecutive outputs.
            if (gate.Intervals.Any(i => Beta110FastRng.Rank(i.LowerInclusive, gate.Bound) !=
                                         Beta110FastRng.Rank(i.UpperExclusive - 1, gate.Bound)))
                Require(stream, Individual(gate), pairs: pairs, relativeCost: relativeCost);
            Require(stream, gate.Intervals, original, pairs, relativeCost);
        }

        private static IEnumerable<Interval> Individual(NeowStaticDrawGateCompiler.Gate gate)
        {
            foreach (var interval in gate.Intervals)
            {
                ulong start = interval.LowerInclusive;
                for (int rank = Beta110FastRng.Rank(start, gate.Bound); start < interval.UpperExclusive; rank++)
                {
                    ulong end = NeowStaticDrawGateCompiler.Binary64Boundary(rank + 1, gate.Bound);
                    yield return new(start, end);
                    start = end;
                }
            }
        }

        internal void Require(ulong stream, IEnumerable<Interval> intervals, bool original = false,
            DrawPair[]? pairs = null, double relativeCost = 1.12, bool solo = false)
        {
            var union = new List<Interval>();
            foreach (var interval in intervals.OrderBy(i => i.LowerInclusive))
            {
                // Even adjacent ranges keep their stripes for the v1 cursor.
                if (union.Count == 0 || interval.LowerInclusive >= union[^1].UpperExclusive) union.Add(interval);
                else union[^1] = new(union[^1].LowerInclusive, Math.Max(union[^1].UpperExclusive, interval.UpperExclusive));
            }
            if (union.Count == 0 || union.Sum(i => (long)(i.UpperExclusive - i.LowerInclusive)) >=
                (long)NeowStaticDrawGateCompiler.MantissaSpace) return;
            var source = new SearchCandidateSource(SearchCandidateKind.FirstDraw, "draw-v1-" + family[0], family, stream,
                union.ToArray(), pairs, original, relativeCost, solo);
            int index = choices.FindIndex(s => s.Identity == source.Identity);
            if (index < 0) choices.Add(source);
            else if (choices[index] is { Pair: null } previous && source.ScansPair)
            {
                // A later joint proof can strengthen an existing decoder.
                // Neither its position nor a pre-existing cursor changes.
                choices[index] = new(SearchCandidateKind.FirstDraw, "draw-v1-" + family[0], family, stream,
                    previous._ranges, pairs, previous.LegacyEnumeration, previous.RelativeCost, solo);
            }
        }
    }
}
