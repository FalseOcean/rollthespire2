using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed class NormalMerchantShelfCpuPlan
{
    private sealed record Lane(int Offset, int Length, int Fork);
    private sealed record Row(int First, int Last, uint Target);
    private sealed record TailGate(int Fork, int Length, int[] Positions, int[] Deadlines);
    private static readonly ulong ShopsHash = Beta111Profile.Instance.DeriveNamedStreamSeed(0, "shops");
    private readonly ulong _personalShopsHash;
    private readonly uint[] _entries;
    private readonly Lane[] _lanes;
    private readonly Row[] _rows;
    private readonly TailGate[] _gates;
    private readonly int _shopStock, _shopCalls;
    private int Visits { get; }
    internal bool CoversAll { get; }
    private readonly double _gateWork, _replayReach;

    private NormalMerchantShelfCpuPlan(uint[] entries, Lane[] lanes, Row[] rows, TailGate[] gates,
        int shopStock, int shopCalls, bool coversAll, int playerSlot)
    {
        _entries = entries; _lanes = lanes; _rows = rows; _gates = gates;
        _shopStock = shopStock; _shopCalls = shopCalls; CoversAll = coversAll;
        _personalShopsHash = unchecked(ShopsHash + (ulong)playerSlot);
        Visits = rows.Max(row => row.Last);
        double reach = 1;
        foreach (var gate in gates)
        {
            _gateWork += reach * (7 + gate.Fork + gate.Deadlines[^1] * (1.7 + .9 * gate.Positions.Length));
            for (int i = 0; i < gate.Deadlines.Length; i++)
                reach *= Math.Max(0, gate.Deadlines[i] - i) / (double)(gate.Length - i);
        }
        _replayReach = reach;
    }

    internal FamilyPhysicalQuote? Quote(FamilyPhysicalQuoteRequest geometry, int workers)
    {
        double priorCalls = (Visits - 1) * (_shopCalls - 2);
        double shelfWork = 55 + 24 * Visits + .9 * priorCalls;
        double ns = 9 + _gateWork + _replayReach * shelfWork + (geometry.CompactInput ? 10 : 0);
        // CpuFilterExecution partitions the actual population within its root
        // window. Small compact calls do not acquire the configured dense speedup.
        int partitions = Math.Clamp((int)(Math.Min(65536, geometry.MeanInputPopulation) / 1024), 1, workers);
        double ratio = .12 + .88 / Math.Min(16, partitions);
        return FamilyCoarsePricing.Cpu("MerchantRelic", "MerchantShelf.BagTail", ns, workers, geometry,
            FormattableString.Invariant($"RawTailEstimatedNs={_gateWork:G6};FullReplayReach={_replayReach:G6};Visits={Visits};PriorShopsCalls={priorCalls};TwoOrdinarySlotsPerVisit"),
            measuredWorkerScale: (ratio, $"WorkerScale=ShelfPartitionEstimate;Partitions={partitions};Above16Capped"));
    }

    internal static NormalMerchantShelfCpuPlan? Prepare(uint[] meta, uint[] data, int playerSlot = 0)
    {
        var lanes = new Lane[3];
        for (int i = 0; i < lanes.Length; i++)
        {
            int offset = NormalMerchantShelfPlan.LaneOffset(i);
            if (meta[offset + 3] != meta[offset + 4]) return null;
            lanes[i] = new((int)meta[offset], (int)meta[offset + 1], (int)meta[offset + 2]);
        }
        // An unproven inventory transition affects later visits only. Keep
        // individually knowable windows and leave other rows to Exact.
        int known = meta[4] == 0 ? (int)meta[0] : 1;
        if (meta[2] != meta[3]) known = Math.Min(known, (int)meta[2] + 1);
        var rows = new List<Row>();
        for (int i = 0; i < meta[1]; i++)
        {
            int offset = NormalMerchantShelfPlan.RowsOffset + i * 3;
            if (meta[offset + 1] <= known)
                rows.Add(new((int)meta[offset], (int)meta[offset + 1], meta[offset + 2]));
        }
        if (rows.Count == 0) return null;
        int cursor = NormalMerchantShelfPlan.RowsOffset + (int)meta[1] * 3;
        var gates = cursor < meta.Length ? new TailGate[meta[cursor++]] : [];
        for (int i = 0; i < gates.Length; i++)
        {
            int fork = (int)meta[cursor++], length = (int)meta[cursor++], count = (int)meta[cursor++];
            cursor++; // GPU membership mask before the individual targets.
            var positions = new int[count]; var deadlines = new int[count];
            for (int j = 0; j < count; j++)
            {
                positions[j] = (int)meta[cursor++]; deadlines[j] = (int)meta[cursor++];
            }
            gates[i] = new(fork, length, positions, deadlines);
        }
        return new(data.AsSpan(0, (int)meta[5]).ToArray(), lanes, rows.ToArray(), gates,
            (int)meta[2], (int)meta[7], rows.Count == meta[1], playerSlot);
    }

    internal bool Matches(ulong root)
    {
        var parent = new Beta110FastRng(unchecked(root + RelicCpuPlan.UpFrontHash));
        foreach (var gate in _gates)
            if (!PassesRawTail(parent, gate)) return false;
        var shops = new Beta110FastRng(unchecked(root + _personalShopsHash));
        Span<Beta110FastRng> shuffles = stackalloc Beta110FastRng[3];
        Span<int> remaining = stackalloc int[3];
        // Fork indices include shared and empty allocated buckets and may
        // follow a nonstandard order in a captured runtime.
        int lastFork = -1;
        for (int lane = 0; lane < _lanes.Length; lane++)
        {
            remaining[lane] = _lanes[lane].Length;
            lastFork = Math.Max(lastFork, _lanes[lane].Fork);
        }
        for (int bucket = 0; bucket <= lastFork; bucket++)
        {
            var child = parent.ForkShuffle();
            for (int lane = 0; lane < _lanes.Length; lane++)
                if (_lanes[lane].Fork == bucket) shuffles[lane] = child;
        }
        Span<uint> entries = stackalloc uint[_entries.Length];
        _entries.CopyTo(entries);
        Span<uint> slots = stackalloc uint[2 * Visits];
        for (int shop = 0; shop < Visits; shop++)
        {
            for (int slot = 0; slot < 2; slot++)
            {
                float roll = shops.NextFloat();
                int rarity = roll < .5f ? 0 : roll < .83f ? 1 : 2;
                slots[shop * 2 + slot] = Draw(rarity, entries, remaining, shuffles);
            }
            if (shop + 1 == Visits) break;
            if (shop >= _shopStock) Draw(0, entries, remaining, shuffles);
            for (int call = 2; call < _shopCalls; call++) shops.ConsumeShuffleSeed();
        }
        foreach (var row in _rows)
            if (!slots[(2 * row.First)..(2 * row.Last)].Contains(row.Target)) return false;
        return true;
    }

    private static bool PassesRawTail(Beta110FastRng parent, TailGate gate)
    {
        for (int i = 0; i < gate.Fork; i++) parent.ConsumeShuffleSeed();
        var child = parent.ForkShuffle();
        // Each required item must be selected by its own last possible raw
        // draw. Previous deadlines include slots reserved for other rarities.
        Span<int> positions = stackalloc int[gate.Positions.Length];
        gate.Positions.CopyTo(positions);
        int pending = positions.Length;
        for (int draw = 1; pending != 0; draw++)
        {
            int tail = gate.Length - draw;
            int selected = child.NextInt(tail + 1);
            for (int i = 0; i < positions.Length; i++)
            {
                int position = positions[i];
                if (position < 0) continue;
                if (position == selected) { positions[i] = -1; pending--; }
                else if (draw >= gate.Deadlines[i]) return false;
                else if (position == tail) positions[i] = selected;
            }
        }
        return true;
    }

    private uint Draw(int rarity, Span<uint> entries, Span<int> remaining, Span<Beta110FastRng> shuffles)
    {
        for (int lane = rarity; lane < _lanes.Length; lane++)
        {
            int start = _lanes[lane].Offset;
            while (remaining[lane] > 0)
            {
                int count = remaining[lane]--;
                int chosen = start + (count == 1 ? 0 : shuffles[lane].NextInt(count));
                uint entry = entries[chosen];
                entries[chosen] = entries[start + count - 1];
                if ((entry & 1u) != 0) return entry >> 2;
            }
        }
        return 0; // Circlet after all eligible fallback bags are exhausted.
    }
}
