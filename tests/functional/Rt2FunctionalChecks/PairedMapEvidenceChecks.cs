using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;

internal static class PairedMapEvidenceChecks
{
    internal static int CheckEstimates()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidDataException("Paired map estimate: " + why);
        }
        const StandardMapComparison min = StandardMapComparison.AtLeast, max = StandardMapComparison.AtMost;
        const StandardMapMetric elite = StandardMapMetric.ReachableMaxElite;
        var one = new StandardMapSearchCondition(2, elite, min, 4);
        var solo = CombinationRegressionChecks.Ordinary(ascension: 0);
        WorkbenchProbabilityPreview Preview(SearchQuery q) =>
            WorkbenchProbabilityPreview.Compute(SearchCompiler.Compile(q, solo), 1, 1, cpuOnly: true);
        var query = SearchQuery.Empty with { StandardMaps = [one] };
        // This conjunction is absent from the paired interval, but has a
        // concrete out-of-sample witness in the original search path.
        var rare = query with { StandardMaps = [new(1, StandardMapMetric.ReachableMaxUnknown, max, 5),
            new(2, elite, min, 3), new(2, StandardMapMetric.GuaranteedMonster, min, 4),
            new(2, StandardMapMetric.GuaranteedUnknown, min, 2), new(3, elite, min, 4)] };
        var empty = Preview(rare);
        Check(empty.Map is { Probability: null, ExactlyImpossible: false } && empty.Map.MapSample == (0, 49152) &&
            empty.Joint.Probability is null && !empty.Joint.ExactlyImpossible &&
            QueryWorkbenchFrame.MapProbabilityDetail(rare.StandardMaps, empty.Map, "en").Contains("A match may still exist"),
            "zero observed seeds remain unknown");
        const string witness = "0VZQ7D2R85ZR";
        var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(rare, solo), new(witness, 1, 1, 1)).Plan!;
        var witnessInput = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, witness);
        Check(ProductionExactSearchEvaluator.Evaluate(prepared.Model, witnessInput).IsMatch,
            "zero-hit evidence does not invalidate an out-of-sample Production Exact match");
        Check(ProductionExactSearchEvaluator.Evaluate(prepared.Model, TrustedRootHashInput.RootOnly(witnessInput.RootHash)).IsMatch,
            "the same map matches before a mapped candidate has a seed spelling");
        Console.WriteLine($"PAIRED_MAP_UNSEEN hits=0/49152 probability=unknown exact={witness}");
        var impossible = Preview(query with { StandardMaps = [one, one with { Comparison = max, Value = 3 }] });
        Check(impossible.Map is { ExactlyImpossible: true, Probability: 0, MapSample: null } &&
            impossible.Joint.ExactlyImpossible, "proven scalar contradiction");
        var drawing = Preview(query with { StandardMapRoutes = [new(2, [new([StandardMapRoomType.Elite, StandardMapRoomType.Shop])])] });
        Check(drawing.Map?.Probability is null && drawing.Joint.Probability is null &&
            drawing.KnownConditionProbability == 782d / 49152, "mixed drawing left open, known counts retained");
        foreach (string modifier in new[] { "BIG_GAME_HUNTER", "FLIGHT" })
        {
            var changed = Preview(query with { CustomRun = new("Standard", [new(modifier)]) });
            Check(changed.Joint.Probability is null && changed.Map is { Probability: null, MapSample: null } &&
                changed.KnownConditionProbability is null, modifier + " must not borrow standard data");
        }
        var ordinary = Preview(query with { CustomRun = new("Standard", [new("HOARDER")]) });
        Check(ordinary.Map is { } unchanged && unchanged.MapSample == (782, 49152) && ordinary.Joint.Probability == 782d / 49152,
            "unchanged layout under Hoarder");
        return 0;
    }

    // Offline, from the repo root. Build code never samples a map.
    internal static int Export(string destination)
    {
        Directory.CreateDirectory(destination);
        var files = new List<object>();
        foreach (bool party in new[] { false, true })
        foreach (bool swarming in new[] { false, true })
        {
            if (party) Save(Legacy(swarming), 110, true, swarming, 1146000000000UL);
            Save(Generate(party, swarming, 49152), 113, party, swarming, 0);
        }
        var manifest = new
        {
            schema = "RT2.Maps.1",
            exporter = "tests/functional/Rt2FunctionalChecks/PairedMapEvidenceChecks.cs",
            sampling = "Contiguous canonical ordinals, end exclusive. No hit selection. One row per seed, all three Acts paired.",
            scope = "Standard initial maps through the first Boss. Printed edges, no Hunter, Flight or Spoils Map.",
            encoding = "Brotli q9 lgwin22, 3 dictionaries of 11 four-bit Final metrics, sorted triples with prefix deltas, SHA256 trailer.",
            dimensions = new[] { "GuaranteedMonster", "GuaranteedElite", "GuaranteedRest", "GuaranteedShop", "GuaranteedUnknown",
                "ForcedMonsterPrefix", "ReachableMaxMonster", "ReachableMaxElite", "ReachableMaxRest", "ReachableMaxShop", "ReachableMaxUnknown" },
            files
        };
        File.WriteAllText(Path.Combine(destination, "paired.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n");
        return 0;

        void Save(ulong[][] columns, int rules, bool mp, bool swarm, ulong begin)
        {
            string name = $"{rules}-{(mp ? "mp" : "sp")}-{(swarm ? "swarming" : "a0")}";
            var packed = Encode(columns, name, begin);
            using var input = new MemoryStream(packed, writable: false);
            var check = PairedMapCorpus.Decode(input, name, out ulong first);
            static IEnumerable<(ulong, ulong, ulong)> SortedRows(ulong[][] raw) =>
                raw[0].Zip(raw[1], raw[2]).Order();
            if (first != begin || !SortedRows(columns).SequenceEqual(SortedRows(check)))
                throw new InvalidDataException("Paired map round trip failed: " + name);
            string path = Path.Combine(destination, name + ".paired.br");
            File.WriteAllBytes(path, packed);
            string digest = Convert.ToHexString(SHA256.HashData(packed));
            files.Add(new
            {
                file = Path.GetFileName(path), bytes = packed.Length, sha256 = digest,
                rules = "Modern" + rules,
                versions = rules == 110 ? new[] { "0.111.0", "0.111.1", "0.112.0" } : ["0.113.0", "0.113.1", "0.114.0", "0.115.0"],
                source = rules == 110 ? "manifest.json" : "Core/Prediction/Maps/BoundedActMap.cs",
                sourceMethod = rules == 110 ? "MPS1 FinalSignatureBits from the three matching Act files" :
                    "VisibleSeedCandidateCodec.FormatOrdinal, Beta111Profile.ComputeRootSeed, ReplayRoot, EvaluateFinalScalars",
                players = mp ? new[] { 2, 3, 4 } : [1], swarming = swarm,
                begin, endExclusive = begin + (ulong)columns[0].Length, seeds = columns[0].Length
            });
            Console.WriteLine($"{Path.GetFileName(path)} {packed.Length} {digest}");
        }
    }

    private static ulong[][] Legacy(bool swarming)
    {
        var columns = new ulong[3][];
        for (int a = 0; a < 3; a++)
        {
            string law = new[] { "Overgrowth", "Hive", "Glory" }[a] + (swarming ? "-swarming" : "-a0");
            using var stream = File.OpenRead($"Search/Selectivity/MapEvidence/MP-{law}.signatures.gz");
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            using var reader = new BinaryReader(gzip);
            if (reader.ReadUInt32() != 0x4d505331 || !reader.ReadBoolean() || reader.ReadString() != law ||
                reader.ReadUInt64() != 1146000000000UL || reader.ReadInt32() != 65536)
                throw new InvalidDataException(law);
            columns[a] = new ulong[65536];
            for (int i = 0; i < columns[a].Length; i++)
            {
                columns[a][i] = reader.ReadUInt64();
                reader.ReadByte(); // Historical FastMask is not a map property.
            }
            if (gzip.ReadByte() != -1) throw new InvalidDataException(law);
        }
        return columns;
    }

    private static ulong[][] Generate(bool party, bool swarming, int n)
    {
        var maps = Enumerable.Range(1, 3).Select(act => new BoundedActMap(
            StandardMapFamily.Context(act, swarming ? 1 : 0, RngSemanticProfileId.Modern113) with
            { IsMultiplayer = party })).ToArray();
        var columns = new[] { new ulong[n], new ulong[n], new ulong[n] };
        for (int i = 0; i < n; i++)
        {
            string seed = VisibleSeedCandidateCodec.FormatOrdinal(Beta111Profile.Instance, (ulong)i);
            ulong root = Beta111Profile.Instance.ComputeRootSeed(seed);
            for (int a = 0; a < 3; a++)
            {
                maps[a].ReplayRoot(root);
                columns[a][i] = maps[a].EvaluateFinalScalars().Bits;
            }
        }
        return columns;
    }

    // Each column uses its own dictionary of the 11 packed Final scalars. Group
    // common signatures first so most ranks are short. Only the *triples* are
    // sorted. Equal triples repeat once per original seed.
    private static byte[] Encode(ulong[][] columns, string name, ulong begin)
    {
        int n = columns[0].Length;
        using var raw = new MemoryStream();
        using var writer = new BinaryWriter(raw);
        writer.Write("RT2.Maps.1");
        writer.Write(name);
        writer.Write(begin);
        writer.Write(n);
        var ranks = new int[3][];
        for (int a = 0; a < 3; a++)
        {
            var groups = columns[a].CountBy(x => x).GroupBy(k => BitOperations.Log2((uint)k.Value))
                .OrderByDescending(g => g.Key);
            var rank = new Dictionary<ulong, int>();
            foreach (var group in groups)
            {
                writer.Write7BitEncodedInt(group.Count());
                ulong previous = 0;
                foreach (var pair in group.OrderBy(v => v.Key))
                {
                    rank.Add(pair.Key, rank.Count);
                    writer.Write7BitEncodedInt64(checked((long)(pair.Key - previous)));
                    previous = pair.Key;
                }
            }
            writer.Write7BitEncodedInt(0);
            ranks[a] = columns[a].Select(key => rank[key]).ToArray();
        }
        var rows = Enumerable.Range(0, n).Select(i => (ranks[0][i], ranks[1][i], ranks[2][i])).ToArray();
        Array.Sort(rows);
        for (int a = 0; a < 3; a++)
        {
            (int x, int y, int z) prev = default;
            foreach (var (x, y, z) in rows)
            {
                writer.Write7BitEncodedInt(a switch
                {
                    0 => x - prev.x,
                    1 => y - (x == prev.x ? prev.y : 0),
                    _ => z - (x == prev.x && y == prev.y ? prev.z : 0)
                });
                prev = (x, y, z);
            }
        }
        writer.Write(SHA256.HashData(raw.GetBuffer().AsSpan(0, (int)raw.Length)));
        byte[] data = raw.ToArray();
        byte[] encoded = new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];
        if (!BrotliEncoder.TryCompress(data, encoded, out int size, 9, 22))
            throw new InvalidDataException("Brotli encode");
        return encoded[..size];
    }
}
