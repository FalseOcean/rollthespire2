using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Selectivity;

internal sealed record MapThresholdComparison(int Hits, int Seeds, IReadOnlyList<MapThresholdChange> Changes);

internal readonly record struct MapThresholdChange(StandardMapSearchCondition Condition, int NewValue, int Hits);

// Each row represents one seed in the stated interval. Compression reorders
// whole rows, so the row index is deliberately never exposed as a seed ordinal.
internal sealed class PairedMapCorpus
{
    private static readonly ConcurrentDictionary<string, PairedMapCorpus> Cache = new();
    private readonly ulong[][] _acts;
    internal ulong Begin { get; }
    internal int Count => _acts[0].Length;

    private PairedMapCorpus(ulong begin, ulong[][] acts) => (Begin, _acts) = (begin, acts);

    internal static PairedMapCorpus Load(string law) => Cache.GetOrAdd(law, static name =>
    {
        using var source = typeof(PairedMapCorpus).Assembly.GetManifestResourceStream(
            "RolltheSpire2.MapEvidence." + name + ".paired.br") ?? throw new InvalidDataException("Missing map sample: " + name);
        var columns = Decode(source, name, out ulong begin);
        return new(begin, columns);
    });

    internal static ulong[][] Decode(Stream source, string law, out ulong begin)
    {
        using var brotli = new BrotliStream(source, CompressionMode.Decompress, leaveOpen: true);
        using var raw = new MemoryStream();
        brotli.CopyTo(raw);
        int length = checked((int)raw.Length - SHA256.HashSizeInBytes);
        if (length < 0 || !SHA256.HashData(raw.GetBuffer().AsSpan(0, length))
            .AsSpan().SequenceEqual(raw.GetBuffer().AsSpan(length, SHA256.HashSizeInBytes)))
            throw new InvalidDataException("Damaged map sample: " + law);

        raw.Position = 0;
        using var reader = new BinaryReader(raw);
        bool legacy = law.StartsWith("110-", StringComparison.Ordinal);
        if (reader.ReadString() != "RT2.Maps.1" || reader.ReadString() != law)
            throw new InvalidDataException("Map sample context mismatch: " + law);
        begin = reader.ReadUInt64();
        int n = reader.ReadInt32();
        if (begin != (legacy ? 1146000000000UL : 0UL) || n != (legacy ? 65536 : 49152))
            throw new InvalidDataException("Map sample coverage mismatch: " + law);

        var keys = new List<ulong>[3];
        for (int a = 0; a < 3; a++)
        {
            keys[a] = [];
            for (int size; (size = reader.Read7BitEncodedInt()) != 0;)
            {
                if (size < 0 || size > n - keys[a].Count) throw new InvalidDataException("Map dictionary size");
                ulong key = 0;
                for (int j = 0; j < size; j++)
                {
                    key = checked(key + (ulong)reader.Read7BitEncodedInt64());
                    if (key >> 44 != 0) throw new InvalidDataException("Map signature");
                    keys[a].Add(key);
                }
            }
        }
        var acts = new[] { new ulong[n], new ulong[n], new ulong[n] };
        for (int a = 0; a < 3; a++)
        {
            int rank = 0;
            for (int i = 0; i < n; i++)
            {
                // Each rank delta restarts when any preceding column changes.
                if (i > 0 && (a > 0 && acts[0][i] != acts[0][i - 1] || a > 1 && acts[1][i] != acts[1][i - 1]))
                    rank = 0;
                int delta = reader.Read7BitEncodedInt();
                if (delta < 0 || delta >= keys[a].Count - rank) throw new InvalidDataException("Map signature rank");
                rank += delta;
                acts[a][i] = keys[a][rank];
            }
        }
        if (raw.Position != length) throw new InvalidDataException("Map sample length: " + law);
        return acts;
    }

    internal int CountMatches(MapSampleBound[] conditions)
    {
        // Resolve the projection once. Explicit and drawn bounds must pass
        // together on one seed, including any three-Act totals.
        var tests = conditions.Select(c => (Act: c.Scope - 1, Shift: c.Dimension * 4, Bound: c)).ToArray();
        int hits = 0;
        for (int i = 0; i < Count; i++)
        {
            bool match = true;
            foreach (var t in tests)
            {
                int actual = t.Act >= 0 ? (int)(_acts[t.Act][i] >> t.Shift & 15) :
                    (int)((_acts[0][i] >> t.Shift & 15) + (_acts[1][i] >> t.Shift & 15) + (_acts[2][i] >> t.Shift & 15));
                if (!t.Bound.Accepts(actual))
                {
                    match = false;
                    break;
                }
            }
            if (match) hits++;
        }
        return hits;
    }

    internal static bool CanRelax(StandardMapSearchCondition condition) => condition.Comparison == StandardMapComparison.AtLeast
        ? condition.Value > 0
        : condition.Value < int.MaxValue;

    internal MapThresholdComparison CompareThresholds(IReadOnlyList<StandardMapSearchCondition> conditions,
        MapSampleBound[] drawings)
    {
        var tests = conditions.Select(c => ScalarTest.From(MapSampleBound.From(c))).ToArray();
        var required = drawings.Select(ScalarTest.From).ToArray();
        var addedHits = new int[tests.Length];
        int hits = 0;
        for (int row = 0; row < Count; row++)
        {
            // A drawn condition stays in force even if it projects to the same bound as an authored number.
            bool satisfiesDrawings = true;
            foreach (var drawing in required)
                if (Shortfall(ReadValue(row, drawing), drawing) > 0)
                {
                    satisfiesDrawings = false;
                    break;
                }
            if (!satisfiesDrawings) continue;

            // A new match can miss exactly one bound, and only by one.
            int missed = -1;
            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];
                int shortfall = Shortfall(ReadValue(row, test), test);
                if (shortfall <= 0) continue;
                if (shortfall != 1 || missed >= 0)
                {
                    missed = -2;
                    break;
                }
                missed = i;
            }
            if (missed == -1) hits++;
            else if (missed >= 0) addedHits[missed]++;
        }

        var changes = new List<MapThresholdChange>();
        for (int i = 0; i < tests.Length; i++)
            if (CanRelax(conditions[i]))
                changes.Add(new(conditions[i], tests[i].Value + (tests[i].AtLeast ? -1 : 1), hits + addedHits[i]));
        return new(hits, Count, changes);
    }

    private int ReadValue(int row, ScalarTest test) =>
        test.Act >= 0 ? (int)(_acts[test.Act][row] >> test.Shift & 15) :
            (int)((_acts[0][row] >> test.Shift & 15) + (_acts[1][row] >> test.Shift & 15) + (_acts[2][row] >> test.Shift & 15));

    private static int Shortfall(int actual, ScalarTest test) => test.AtLeast ? test.Value - actual : actual - test.Value;

    private readonly record struct ScalarTest(int Act, int Shift, bool AtLeast, int Value)
    {
        internal static ScalarTest From(MapSampleBound bound) => new(bound.Scope - 1,
            bound.Dimension * 4, bound.Comparison == StandardMapComparison.AtLeast, bound.Value);
    }
}
