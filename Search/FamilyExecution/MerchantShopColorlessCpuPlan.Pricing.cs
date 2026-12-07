using System.Numerics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed partial class MerchantShopColorlessCpuPlan
{
    internal readonly record struct PreparedWork(double Calls, double Observations, double Probes,
        bool FixedPositionsOnly, bool FullUnorderedWork);

    // Price the same absolute observation schedule that Matches reads. Shop identities
    // use replacement draws, so planning can model each call by its pool multiplicity.
    // Search itself keeps the observed order and evaluates each seed's actual RNG.
    internal PreparedWork EstimatePreparedWork()
    {
        double calls = 0, observations = 0, probes = 0;
        int previousCall = 0;

        if (_predicates.Length > 0)
        {
            double reach = 1;
            foreach (var predicate in _predicates)
            {
                calls += reach * (predicate.Call - previousCall);
                observations += reach;
                probes += reach;
                reach *= (double)predicate.AcceptedIndexes.Count(static accepted => accepted) /
                    predicate.PoolLength;
                previousCall = predicate.Call;
            }
            return new(calls, observations, probes, FixedPositionsOnly: true, FullUnorderedWork: false);
        }

        var uncommon = _sequences.Where(sequence => sequence.Uncommon).ToArray();
        var rare = _sequences.Where(sequence => !sequence.Uncommon).ToArray();
        var uncommonReach = new LaneReach(uncommon);
        var rareReach = new LaneReach(rare);
        foreach (var observation in _observations)
        {
            double reach = uncommonReach.Probability * rareReach.Probability;
            calls += reach * (observation.Call - previousCall);
            observations += reach;
            if (observation.FixedAcceptedIndexes is not null) probes += reach;
            if (observation.CanonicalIndexes is not null) probes += reach;

            var lane = observation.Uncommon ? uncommonReach : rareReach;
            var sequences = observation.Uncommon ? uncommon : rare;
            double fixedPass = observation.FixedAcceptedIndexes is { } allowed
                ? (double)allowed.Count(static accepted => accepted) / observation.PoolLength : 1d;
            probes += reach * fixedPass * (_sequences.Length +
                sequences.Sum(sequence => UnorderedProbes(sequence, observation.Merchant)));
            lane.Advance(observation, fixedPass);
            previousCall = observation.Call;
        }

        return new(calls, observations, probes, _sequences.Length == 0, uncommon.Length > 1 || rare.Length > 1);
    }

    private static int UnorderedProbes(Sequence sequence, int merchant)
    {
        if (merchant > sequence.Count) return 0;
        if (merchant == sequence.Count)
            return sequence.Count * (1 + 2 * sequence.RequiredCount);
        return sequence.Count - merchant >= sequence.RequiredCount ? 0 :
            (merchant + 1) * sequence.Required.Length;
    }

    private sealed class LaneReach
    {
        // A lane with one authored unordered row needs one bit per requested
        // copy, at most five. Multiple historical rows use a conservative bound
        // that still discounts actual fixed-slot misses.
        private readonly Sequence? _sequence;
        private readonly Dictionary<ushort, int> _targetMasks = [];
        private double[] _states;
        internal double Probability { get; private set; } = 1d;

        internal LaneReach(Sequence[] sequences)
        {
            _sequence = sequences is [var row] ? row : null;
            int size = 1 << (_sequence?.RequiredCount ?? 0);
            _states = new double[size];
            _states[0] = 1d;
            int offset = 0;
            foreach (var required in _sequence?.Required ?? [])
            {
                _targetMasks.Add(required.Target, ((1 << required.Count) - 1) << offset);
                offset += required.Count;
            }
        }

        internal void Advance(Observation observation, double fixedPass)
        {
            if (_sequence is not { } sequence || observation.Merchant > sequence.Count)
            {
                Probability *= fixedPass;
                return;
            }

            int remaining = sequence.Count - observation.Merchant;
            var weights = new Dictionary<int, int>();
            for (int index = 0; index < observation.PoolLength; index++)
            {
                if (observation.FixedAcceptedIndexes is { } allowed && !allowed[index]) continue;
                ushort key = observation.CanonicalIndexes is { } canonical ? canonical[index] : (ushort)index;
                int mask = _targetMasks.GetValueOrDefault(key);
                weights[mask] = weights.GetValueOrDefault(mask) + 1;
            }

            var next = new double[_states.Length];
            for (int state = 0; state < _states.Length; state++)
            {
                if (_states[state] == 0) continue;
                foreach (var (mask, count) in weights)
                {
                    int available = mask & ~state;
                    int updated = state | (available & -available);
                    if (BitOperations.PopCount((uint)updated) + remaining >= sequence.RequiredCount)
                        next[updated] += _states[state] * ((double)count / observation.PoolLength);
                }
            }
            _states = next;
            Probability = next.Sum();
        }
    }
}
