using System.Numerics;

namespace RolltheSpire2.Core.Prediction.Maps;

internal sealed partial class BoundedActMap
{
    // A prefix names every slot reachable from one start by the same word of
    // room types. Distinct members cannot share an interior slot. Stop a word
    // when all paths converge on one column, after checking that column as an
    // endpoint. Multiple arrivals from one parent are never a disjoint pair.
    private void DiscoverEndpoints(int start, int nextRow, uint frontier, UInt128 prefix, UInt128 word, bool measure)
    {
        _token.ThrowIfCancellationRequested();
        uint children = 0, ends = 0;
        while (frontier != 0)
        {
            int node = nextRow - 7 + BitOperations.TrailingZeroCount(frontier);
            frontier &= frontier - 1;
            for (int i = 0; i < _degree[node]; i++)
            {
                int child = _children[node * 7 + i];
                int column = child - nextRow;
                if ((uint)column >= 7 || !Active(child))
                    throw new InvalidOperationException("Segment discovery requires an active adjacent-row map DAG.");
                uint bit = 1u << column;
                ends |= children & bit;
                children |= bit;
            }
        }

        while (ends != 0)
        {
            int end = nextRow + BitOperations.TrailingZeroCount(ends);
            ends &= ends - 1;
            CollectMembers(start, end, prefix, (word << 4) | _type[end], measure);
        }
        if (BitOperations.PopCount(children) < 2) return;

        Span<uint> types = stackalloc uint[9];
        types.Clear();
        while (children != 0)
        {
            int col = BitOperations.TrailingZeroCount(children);
            children &= children - 1;
            types[_type[nextRow + col]] |= 1u << col;
        }
        for (int type = 0; type < types.Length; type++)
        {
            uint same = types[type];
            if (BitOperations.PopCount(same) < 2) continue;
            DiscoverEndpoints(start, nextRow + 7, same, prefix | ((UInt128)same << nextRow),
                (word << 4) | (uint)type, measure);
        }
    }

    // Preserve the original first complete path through each child, including
    // a first path that blocks two later ones. Only a successful traversal
    // consumes the interior slots. The end can be used by all seven members.
    private bool FirstMember(int node, int end, int shift, ref UInt128 available, ref UInt128 sequence)
    {
        if (node == end)
        {
            sequence |= (UInt128)(uint)(node | 128) << shift; // sentinel after last slot
            return true;
        }
        if ((available & Bit(node)) == 0) return false;
        for (int i = 0; i < _degree[node]; i++)
        {
            if (!FirstMember(_children[node * 7 + i], end, shift + 7, ref available, ref sequence)) continue;
            available &= ~Bit(node);
            sequence |= (UInt128)(uint)node << shift;
            return true;
        }
        return false;
    }

    private void CollectMembers(int start, int end, UInt128 available, UInt128 word, bool measure)
    {
        Span<UInt128> paths = stackalloc UInt128[7];
        int count = 0;
        for (int lane = 0; lane < _degree[start]; lane++)
        {
            UInt128 sequence = (uint)start;
            if (FirstMember(_children[start * 7 + lane], end, 7, ref available, ref sequence))
                paths[count++] = sequence;
        }
        if (measure)
        {
            // Only complete paths materialized by the current discovery count as work.
            GroupVisits++;
            UniqueSegments += count;
            RetainedSegments += count;
            SegmentOccurrences += checked(count * (long)(_prefix[start] * _suffix[end]));
        }
        if (count < 2) return;
        if (_groupCount == _groups.Length)
        {
            if (_groups.Length >= GroupCapacity * 8) throw new InvalidOperationException("Map group workspace exhausted at research memory ceiling");
            Array.Resize(ref _groups, _groups.Length * 2);
        }
        if (_memberCount + count > _members.Length)
        {
            if (_members.Length >= MemberCapacity * 8) throw new InvalidOperationException("Map segment workspace exhausted at research memory ceiling");
            Array.Resize(ref _members, Math.Max(_members.Length * 2, _memberCount + count));
        }
        _groups[_groupCount++] = new Group(EndpointRank[end], word, _memberCount, count);
        paths[..count].CopyTo(_members.AsSpan(_memberCount));
        _memberCount += count;
    }
}
