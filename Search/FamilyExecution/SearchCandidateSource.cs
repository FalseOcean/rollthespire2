using System.Numerics;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Contracts;
using Interval = RolltheSpire2.Search.FamilyExecution.NeowStaticDrawGateCompiler.Interval;

namespace RolltheSpire2.Search.FamilyExecution;

internal enum SearchCandidateKind { Text, Direct, FirstDraw }

// Immutable per search. Global ordinals name positions in this space, never
// positions in a compact buffer. Identity versions the enumeration, not its price.
internal sealed partial class SearchCandidateSource
{
    internal static SearchCandidateSource Text { get; } = new(SearchCandidateKind.Text, "text-v1");
    internal static SearchCandidateSource Direct { get; } = new(SearchCandidateKind.Direct, "direct-v1");
    internal SearchCandidateKind Kind { get; }
    internal string Identity { get; }
    internal ulong Count { get; }
    internal double Density => Kind == SearchCandidateKind.FirstDraw ? Math.ScaleB((double)Count, -64) : 1;
    internal bool LegacyEnumeration { get; }
    internal double RelativeCost { get; }
    internal string Family { get; }
    private const ulong Step = 0x9e3779b97f4a7c15UL;
    private readonly ulong _bias;
    internal bool ConditionsStream(ulong offset) =>
        Kind == SearchCandidateKind.FirstDraw && _bias == unchecked(offset + 2 * Step);
    private readonly Interval[] _ranges;
    private readonly ulong _striped;
    internal RequiredPair? Pair { get; }
    // The opening can still use its own cheap two-rank check after other
    // conditions are added. A preceding solo E may also reject on the pair.
    internal RequiredPair? OpeningPair => Family == "N.Neow" && Pair is { Rate: <= .05 } pair ? pair : null;
    internal RequiredPair? EventPair { get; }

    private SearchCandidateSource(SearchCandidateKind kind, string id, string family = "",
        ulong stream = 0, Interval[]? ranges = null, DrawPair[]? pairs = null,
        bool original = true, double relativeCost = 1.12, bool solo = false)
    {
        Kind = kind;
        Family = family;
        _bias = unchecked(stream + 2 * Step);
        _ranges = ranges ?? [];
        LegacyEnumeration = original;
        Count = ulong.MaxValue;
        Identity = id;
        RelativeCost = 1;
        if (ranges is null) return;
        ulong width = 0;
        foreach (var r in ranges) width += r.UpperExclusive - r.LowerInclusive;
        if (width == 0 || width >= NeowStaticDrawGateCompiler.MantissaSpace)
            throw new ArgumentOutOfRangeException(nameof(ranges));
        Count = width << 11;
        _striped = (ranges.Min(r => r.UpperExclusive - r.LowerInclusive) << 11) * (ulong)ranges.Length;
        Identity = $"{id}:{stream:x16}:" + string.Join(",", ranges.Select(r => $"{r.LowerInclusive:x}-{r.UpperExclusive:x}"));
        if (pairs is { Length: > 0 })
        {
            Pair = new(stream, pairs, Density);
            _stripes = PairStripes(pairs);
        }
        EventPair = solo ? Pair : null;
        RelativeCost = relativeCost;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal ulong RootAt(ulong globalOrdinal)
    {
        if (globalOrdinal >= Count) throw new ArgumentOutOfRangeException(nameof(globalOrdinal));
        if (Kind == SearchCandidateKind.Direct) return globalOrdinal;
        if (Kind == SearchCandidateKind.Text) throw new InvalidOperationException("TextRootRequiresProfile");
        unchecked
        {
            // xoshiro256** emits s1, initialized by the second SplitMix step.
            return InputOf(StateAt(OutputAt(globalOrdinal))) - _bias;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static ulong StateAt(ulong y) => unchecked(BitOperations.RotateRight(y * 0x8e38e38e38e38e39UL, 7) * 0xcccccccccccccccdUL);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static ulong InputOf(ulong state)
    {
        unchecked
        {
            ulong w = (state ^ (state >> 31) ^ (state >> 62)) * 0x319642b2d24d8ec3UL;
            ulong u = (w ^ (w >> 27) ^ (w >> 54)) * 0x96de1b173f119089UL;
            return u ^ (u >> 30) ^ (u >> 60);
        }
    }

    // Stripe competing first cards even for short scans. Binary64 rounding
    // can give adjacent ranks unequal widths. Append every leftover word once.
    private ulong OutputAt(ulong i)
    {
        if (_ranges.Length == 1) return (_ranges[0].LowerInclusive << 11) + i;
        ulong n = (ulong)_ranges.Length;
        if (i < _striped)
        {
            // The common unordered pair alternates ranks, just as on GPU.
            if (n == 2) return (_ranges[i & 1].LowerInclusive << 11) + (i >> 1);
            return (_ranges[i % n].LowerInclusive << 11) + i / n;
        }
        i -= _striped;
        ulong common = _striped / n;
        foreach (var r in _ranges)
        {
            ulong extra = ((r.UpperExclusive - r.LowerInclusive) << 11) - common;
            if (i < extra) return (r.LowerInclusive << 11) + common + i;
            i -= extra;
        }
        throw new ArgumentOutOfRangeException(nameof(i));
    }

    internal static SearchCandidateSource? Select(SearchModel model, SearchRunOptions run, out bool bindSource)
    {
        bindSource = false;
        if (!run.AllowMappedCandidates || run.SkipExactValidation ||
            model.ProfileId != Compatibility.RuntimeProfileId.Beta111) return Text;
        bool extended = run.SeedRange == SearchSeedRange.Extended;
        var options = Options(model);
        if (run.MappedSourceIdentity is { } pinned)
        {
            bindSource = true;
            return options.FirstOrDefault(s => s != Text && (extended || s != Direct) && s.Identity == pinned);
        }

        // An ordinal from a workload predating explicit identity referred
        // to this exact v1 ordering, including its old event-presence price.
        // Never apply a new cost model to such a cursor.
        bool InRange(SearchCandidateSource s) => extended ? s != Text : s != Direct;
        double Work(SearchCandidateSource s, double cost) => s.Density * cost / DeliveryCoverage(s.Kind, extended);
        var prior = options.Where(s => InRange(s) && s.LegacyEnumeration)
            .MinBy(s => Work(s, s.EventPair is not null && model.Evaluation.EventResultConditions.Count > 0 ? 1.03 : s.RelativeCost))!;
        if (run.MappedStartOrdinal.HasValue) return prior;

        var best = options.Where(InRange).MinBy(s => Work(s, s.RelativeCost))!;
        if (best.Kind == SearchCandidateKind.FirstDraw && (!extended || best != prior))
        {
            double? probability = FamilyAuxiliaryEvidence.Read<double?>(nameof(SearchCandidateSource),
                "DeliveryCost", () => JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(model)).Probability,
                null, model.SnapshotFingerprint);
            if (probability is > 0 and <= 1)
            {
                if (extended)
                {
                    // Either root stream must recover text. Keep the existing
                    // stream if even one short window usually suffices.
                    if (prior.Density > best.Density && probability.Value * 65536 >= prior.Density) best = prior;
                }
                else if (!best.PaysForNaturalText(run, probability.Value))
                    best = Text;
            }
        }
        bindSource = best != prior && best != Text;
        return best;
    }

    // One confirmed natural spelling generally requires several matching
    // roots. Compare seconds to the same delivery, not input throughput.
    // The final bound Exact is common to both routes. The mapped route
    // also evaluates the root before every spelling attempt, including
    // failed attempts. Unmodeled rejections before that point can vary.
    private bool PaysForNaturalText(SearchRunOptions run, double probability)
    {
        // Reference envelopes, not a device probe. The GPU slope comes from
        // the December 0.115 windows. CPU uses the same worker scaling as
        // the physical quotes. Neither changes the predicate or cursor.
        double perSecond = run.CpuOnly || !FamilyExecutionCoordinator.GpuAvailability(null)
            ? 75e6 / FamilyCanonicalMeasuredCost.CpuWorkerRatio(Family, Math.Clamp(run.WorkerCount, 1, 32), false).Ratio
            : 20e9;
        double text = 1 / (DeliveryCoverage(SearchCandidateKind.Text, false) * perSecond);
        double scan = Density * RelativeCost / perSecond;
        // CPU P2 natural F2a/H140, warmed. About 4 ms to try a spelling
        // and 0.5 ms for a full matching candidate. Target count cancels.
        const double find = .004, exact = .0005;
        return scan + probability * (find + exact) < NaturalRootCoverage * text;
    }
}
