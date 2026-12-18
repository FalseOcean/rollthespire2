using System.Numerics;
using System.Runtime.Intrinsics.X86;

namespace RolltheSpire2.Search.FamilyExecution;

// Immutable CPU rank indexes. Every occurrence retains its original pool
// position; excluding a card identity removes all of its occurrences.
internal sealed class CombatRewardCardSelection(Beta110FastEffectCatalog catalog, bool enablePositionMasks = false)
{
    internal CardPool Normal { get; } = new(catalog.CombatRewardCardPool, enablePositionMasks);
    internal CardPool Power { get; } = new(catalog.CombatRewardPowerPool, enablePositionMasks);

    internal sealed class CardPool(Beta110FastCardPool source, bool enablePositionMasks = false)
    {
        private readonly Pool _common = new(source.Common, enablePositionMasks);
        private readonly Pool _uncommon = new(source.Uncommon, enablePositionMasks);
        private readonly Pool _rare = new(source.Rare, enablePositionMasks);
        private static readonly Pool Empty = new([], false);
        internal Pool Rarity(byte rarity) => rarity switch
        {
            1 => _common, 2 => _uncommon, 3 => _rare, _ => Empty
        };
        internal int CountAvailable(ReadOnlySpan<ushort> selected) =>
            _common.CountAvailable(selected) + _uncommon.CountAvailable(selected) + _rare.CountAvailable(selected);
    }

    internal sealed class Pool
    {
        private readonly ushort[] _source;
        private readonly (int Start, int Count)[] _ranges;
        private readonly int[] _positions;
        private readonly ulong[]? _positionsByCard;
        private readonly ulong _allPositions;

        internal Pool(ushort[] source, bool enablePositionMasks = false)
        {
            _source = source;
            int identities = 0;
            foreach (ushort id in source) identities = Math.Max(identities, (int)id + 1);
            if (enablePositionMasks && Bmi2.X64.IsSupported && source.Length is > 0 and <= 64)
            {
                _allPositions = ulong.MaxValue >> (64 - source.Length);
                _positionsByCard = new ulong[identities];
                for (int i = 0; i < source.Length; i++) _positionsByCard[source[i]] |= 1UL << i;
                _ranges = [];
                _positions = [];
                return;
            }
            _ranges = new (int, int)[identities];
            foreach (ushort id in source) _ranges[id].Count++;
            int offset = 0;
            for (int id = 0; id < _ranges.Length; id++)
            {
                _ranges[id].Start = offset;
                offset += _ranges[id].Count;
            }
            _positions = new int[source.Length];
            var written = new int[identities];
            for (int position = 0; position < source.Length; position++)
            {
                ushort id = source[position];
                _positions[_ranges[id].Start + written[id]++] = position;
            }
        }

        // The game rolls an ordinal in the remaining source positions. A card
        // can occupy several positions, all of which disappear after selection.
        internal bool TryDraw(ref Beta110FastRng rng, ReadOnlySpan<ushort> selected, out ushort card)
        {
            if (_positionsByCard is { } positions && Bmi2.X64.IsSupported)
            {
                if (selected.IsEmpty)
                {
                    card = _source[rng.NextInt(_source.Length)];
                    return true;
                }
                ulong remaining = AvailablePositions(positions, selected);
                if (remaining != 0)
                {
                    int rank = rng.NextInt(BitOperations.PopCount(remaining));
                    card = CardAtRank(remaining, rank);
                    return true;
                }
            }
            else
            {
                int count = CountAvailable(selected);
                if (count > 0)
                {
                    card = SelectAvailable(selected, rng.NextInt(count));
                    return true;
                }
            }
            card = Beta110FastDenseId.Invalid;
            return false;
        }

        private ushort CardAtRank(ulong remaining, int ordinal)
        {
            ulong position = Bmi2.X64.ParallelBitDeposit(1UL << ordinal, remaining);
            return _source[BitOperations.TrailingZeroCount(position)];
        }

        private ulong AvailablePositions(ulong[] positions, ReadOnlySpan<ushort> selected)
        {
            ulong remaining = _allPositions;
            foreach (ushort id in selected)
                if (id < positions.Length) remaining &= ~positions[id];
            return remaining;
        }

        internal int CountAvailable(ReadOnlySpan<ushort> selected)
        {
            if (_positionsByCard is { } positions)
                return BitOperations.PopCount(AvailablePositions(positions, selected));
            int available = _source.Length;
            for (int i = 0; i < selected.Length; i++)
            {
                ushort id = selected[i];
                if (id < _ranges.Length && !selected[..i].Contains(id)) available -= _ranges[id].Count;
            }
            return available;
        }

        internal ushort SelectAvailable(ReadOnlySpan<ushort> selected, int ordinal)
        {
            if (_positionsByCard is { } positions && Bmi2.X64.IsSupported)
            {
                ulong remaining = AvailablePositions(positions, selected);
                if ((uint)ordinal >= (uint)BitOperations.PopCount(remaining)) return Beta110FastDenseId.Invalid;
                return CardAtRank(remaining, ordinal);
            }
            int position = ordinal;
            // The available rank maps to rank + excluded positions before it.
            // Iterate that monotone equation until all intervening exclusions
            // are accounted for, including repeated source identities.
            while ((uint)position < (uint)_source.Length)
            {
                int excluded = 0;
                for (int i = 0; i < selected.Length; i++)
                {
                    ushort id = selected[i];
                    if (id >= _ranges.Length || selected[..i].Contains(id)) continue;
                    var range = _ranges[id];
                    if (range.Count == 1)
                    {
                        if (_positions[range.Start] <= position) excluded++;
                        continue;
                    }
                    int low = 0, high = range.Count;
                    while (low < high)
                    {
                        int middle = low + (high - low) / 2;
                        if (_positions[range.Start + middle] <= position) low = middle + 1;
                        else high = middle;
                    }
                    excluded += low;
                }
                int next = ordinal + excluded;
                if (next == position) return _source[position];
                position = next;
            }
            return Beta110FastDenseId.Invalid;
        }
    }
}
