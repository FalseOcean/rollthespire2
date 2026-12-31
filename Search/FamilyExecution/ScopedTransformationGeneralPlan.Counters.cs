using RolltheSpire2.Search.FamilyExecution.TransformationCounts;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class ScopedTransformationGeneralPlan
{
    private enum Observation { Target, Rare, NonRareTarget }
    private sealed class Counter(IReadOnlyList<string> sources, Observation observation, ModelKey? key)
    {
        internal readonly IReadOnlyList<string> Sources = sources;
        internal readonly Observation Kind = observation;
        internal readonly ModelKey? Key = key;
        internal int Minimum;
        internal uint Maximum = uint.MaxValue;
        internal bool Observes(Card card) => Kind switch
        {
            Observation.Rare => card.Rare == true,
            Observation.Target => card.Key == Key,
            _ => card.Rare == false && card.Key == Key
        };
    }
    private uint[][] _packed = [];
    private Model? _counts;
    internal Model? Counts() => PartialCoverage is not null && _counts is { } m ? m with { Hidden = true } : _counts;

    internal int Draws { get; private set; }
    internal int StreamCount => _streams.Count;
    internal double CounterUpdates { get; private set; }
    internal bool NeedsAllDraws { get; private set; }
    internal uint[][] PackGpu() => _packed;

    internal TransformationCountPrefix? CompileRequiredDrawPrefix()
    {
        // Only use a single conjoined row. Other rows can reuse the same card.
        // A draw outside this row's sources advances its stream but cannot pay
        // this row's minimum. Credit all other eligible blocks in full.
        foreach (var row in _requirements)
        {
            bool Counts(Block b) => b.Source is not null && row.Sources.Contains(b.Source);
            int counted = _streams.SelectMany(s => s.Blocks).Where(Counts).Sum(b => b.Count);
            var targets = row.TargetMultiset.ToHashSet();
            foreach (var stream in _streams)
            {
                int skip = stream.PrefixRange == 0 ? 0 : 1;
                foreach (var block in stream.Blocks)
                {
                    if (Counts(block))
                    {
                        TransformationCountPrefix? Probe(int required, Func<Card, bool> accepts) =>
                            required < 2 ? null : TransformationCountPrefix.TryCompile(stream.Offset, block.Count, counted,
                                required, block.Pool.Length, i => accepts(block.Pool[i]), skip);

                        var prefix = Probe(row.TargetMultiset.Count, card => targets.Contains(card.Key))
                            ?? Probe(row.MinimumRareCount, card => card.Rare is not false);
                        if (row.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare)
                            prefix ??= Probe(counted, card => card.Rare is not false || targets.Contains(card.Key));
                        if (prefix is not null) return prefix;
                    }
                    skip += block.Count;
                }
            }
        }
        return null;
    }

    private string? CompileCounters()
    {
        var counters = new List<Counter>();
        var byKey = new Dictionary<(string Scope, Observation Kind, ModelKey? Key), Counter>();
        var remainders = new List<(IReadOnlyList<string> Sources, HashSet<ModelKey> Targets)>();
        foreach (var row in _requirements)
        {
            string scope = string.Join('|', row.Sources.Order(StringComparer.Ordinal));
            Counter Get(Observation kind, ModelKey? key)
            {
                var identity = (scope, kind, key);
                if (byKey.TryGetValue(identity, out var previous)) return previous;
                var counter = new Counter(row.Sources, kind, key);
                counters.Add(counter);
                return byKey[identity] = counter;
            }
            if (row.MinimumRareCount > 0)
            {
                var rare = Get(Observation.Rare, null);
                rare.Minimum = Math.Max(rare.Minimum, row.MinimumRareCount);
            }
            bool remainder = row.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare;
            if (remainder) remainders.Add((row.Sources, row.TargetMultiset.ToHashSet()));
            foreach (var group in row.TargetMultiset.GroupBy(key => key))
            {
                int required = group.Count();
                var target = Get(Observation.Target, group.Key);
                target.Minimum = Math.Max(target.Minimum, required);
                // All copies satisfy the identity minimum. Only non-Rare copies
                // must fit into the selected target slots.
                if (remainder)
                {
                    var nonRare = Get(Observation.NonRareTarget, group.Key);
                    nonRare.Maximum = Math.Min(nonRare.Maximum, (uint)required);
                }
            }
        }
        var meta = new List<uint> { (uint)counters.Count, (uint)_streams.Count, (uint)counters.Sum(c => c.Minimum) };
        foreach (var counter in counters) meta.AddRange([(uint)counter.Minimum, counter.Maximum]);
        var slotRules = new List<uint>();
        var updates = new List<uint>();
        var ruleOffsets = new Dictionary<string, uint>(StringComparer.Ordinal);
        List<Run>? runs = counters.Count <= CountProjection.Rows ? [] : null;
        NeedsAllDraws = remainders.Count != 0;
        foreach (var stream in _streams)
        {
            meta.AddRange([(uint)stream.Offset, (uint)(stream.Offset >> 32), (uint)stream.Blocks.Count,
                (uint)stream.PrefixRange, (uint)stream.RequiredPlusOne]);
            int skip = stream.PrefixRange == 0 ? 0 : 1;
            Draws += skip;
            foreach (var block in stream.Blocks)
            {
                if (block.Pool.Length == 0) return (block.Source ?? "N") + ".EmptyDrawPool";
                Draws += block.Count;
                meta.AddRange([(uint)slotRules.Count, (uint)block.Pool.Length, (uint)block.Count]);
                var relevant = counters.Select((c, i) => (Counter: c, Id: (uint)i))
                    .Where(item => block.Source is not null && item.Counter.Sources.Contains(block.Source)).ToArray();
                var remainderRows = remainders.Where(r => block.Source is not null && r.Sources.Contains(block.Source)).ToArray();
                bool readsRarity = remainderRows.Length != 0 || relevant.Any(item => item.Counter.Kind == Observation.Rare);
                var ranks = runs is null ? null : new ulong[block.Pool.Length];
                for (int index = 0; index < block.Pool.Length; index++)
                {
                    var card = block.Pool[index];
                    if (readsRarity && card.Rare is null) return block.Source + ".CardRarityUnknown";
                    if (card.Rare == false && remainderRows.Any(row => !row.Targets.Contains(card.Key)))
                    {
                        if (ranks is not null) ranks[index] = CountProjection.Blocked;
                        slotRules.Add(uint.MaxValue);
                        continue;
                    }
                    var increments = relevant.Where(item => item.Counter.Observes(card)).Select(item => item.Id).ToArray();
                    if (ranks is not null)
                        foreach (uint id in increments) ranks[index] |= CountProjection.Unit((int)id);
                    string signature = string.Join(',', increments);
                    if (!ruleOffsets.TryGetValue(signature, out uint offset))
                    {
                        offset = (uint)updates.Count;
                        updates.Add((uint)increments.Length);
                        updates.AddRange(increments);
                        ruleOffsets.Add(signature, offset);
                    }
                    slotRules.Add(offset);
                    CounterUpdates += (double)block.Count * increments.Length / block.Pool.Length;
                }
                if (ranks is not null) runs!.Add(new(stream.Offset, skip, block.Count, ranks));
                skip += block.Count;
            }
        }
        if (runs is not null)
            _counts = Model.Create(counters.Select(c => new Row(c.Minimum, (int)Math.Min(c.Maximum, int.MaxValue))).ToArray(),
                runs, _streams.Any(s => s.RequiredPlusOne != 0));
        uint slotCount = (uint)slotRules.Count;
        var table = slotRules.Select(pointer => pointer == uint.MaxValue ? pointer : slotCount + pointer).Concat(updates).ToArray();
        _packed = [meta.ToArray(), table];
        return null;
    }
}
