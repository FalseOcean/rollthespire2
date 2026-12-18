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
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.Pages.Search;

internal static class PairedMapEvidenceChecks
{
    internal static SearchContext Context(string version, int ascension, int players, bool vanilla = true)
    {
        var hero = vanilla ? BaseGameModelKeys.Characters.Ironclad : new ModelKey("CHARACTER", "RT2_ORACLE_MODDED");
        var seats = Enumerable.Range(0, players).Select(slot =>
            Beta110FastSearchFixtureAuthority.CreateBeta111(hero, ascension, slot, players, version)).ToArray();
        var context = SearchContextFactory.From(RuntimeProfileId.Beta111, hero, ascension, seats[0],
            new(version, version, "beta", "MapProbability", true, ""), AncientOptionConditionProfile.BroadDefault);
        if (players == 1) return context;
        var captured = Beta109WorldFixtureFactory.Create();
        // The general replay fixture uses two-room synthetic event IDs.
        // The paired corpus measures the native multiplayer Act layouts.
        ModelKey[] maps = [new("ACT", "OVERGROWTH"), new("ACT", "HIVE"), new("ACT", "GLORY")];
        var original = captured.Beta109Generation!;
        var world = captured with
        {
            CapturedProfileId = RuntimeProfileId.Beta111,
            Beta109Generation = original with
            {
                SelectedActs = maps,
                ActSelectionGroups = original.ActSelectionGroups.Select(group => group with
                    { EligibleActsInSourceOrder = [maps[group.Act - 1]] }).ToArray(),
                OrderedActCatalog = original.OrderedActCatalog.Select(a => a with
                    { ActKey = maps[a.Act - 1], TotalNormalRooms = 15 - a.Act }).ToArray(),
                Profile = RuntimeProfileId.Beta111, Ascension = ascension, GameMode = WorldGameMode.Multiplayer,
                IsMultiplayer = true, PlayerCount = players,
                LobbyPlayers = Enumerable.Range(0, players).Select(i => new Beta109LobbyPlayerSnapshot(i, hero, false, true)).ToArray()
            }
        };
        seats = seats.Select(seat => seat.WithWorldAuthority(world)).ToArray();
        return context with { Authority = seats[0], Party = new OrderedPartyAuthority(seats,
            Enumerable.Repeat("MapEvidenceFixture", players).ToArray(), world) };
    }

    internal static void CheckEstimates()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new InvalidDataException("Paired map estimate: " + why);
        }
        const StandardMapComparison min = StandardMapComparison.AtLeast, max = StandardMapComparison.AtMost;
        const StandardMapMetric elite = StandardMapMetric.ReachableMaxElite, rest = StandardMapMetric.ReachableMaxRest;
        var one = new StandardMapSearchCondition(2, elite, min, 4);
        StandardMapSearchCondition[] across = [new(1, elite, min, 4), one, new(3, rest, min, 3)];
        StandardMapSearchCondition[] combined = [new(0, elite, min, 10, true), new(0, rest, min, 8, true),
            new(1, elite, min, 3), new(2, elite, max, 4), new(3, StandardMapMetric.ForcedMonsterPrefix, max, 2)];
        // Independent counts from the fixed canonical intervals. The rows
        // distinguish seat multiplication, mixed laws and unpaired Act totals.
        foreach (var (version, ascension, players, n, second, all, same, totals) in new[]
        {
            ("0.111.0", 0, 2, 65536, 961, 12, 1154, 116),
            ("0.112.0", 1, 4, 65536, 9889, 967, 10835, 7761),
            ("0.113.0", 0, 1, 49152, 782, 33, 1996, 785),
            ("0.113.1", 10, 1, 49152, 8261, 2785, 16845, 24952),
            ("0.114.0", 0, 1, 49152, 782, 33, 1996, 785),
            ("0.115.0", 1, 1, 49152, 8261, 2785, 16845, 24952),
            ("0.115.0", 0, 2, 49152, 706, 13, 699, 103),
            ("0.114.0", 1, 3, 49152, 8459, 1333, 8034, 7816),
            ("0.115.0", 10, 4, 49152, 8459, 1333, 8034, 7816)
        })
        {
            var context = Context(version, ascension, players);
            string label = $"{version} A{ascension} x{players}";
            CompiledSearch Compile(StandardMapSearchCondition[] conditions)
            {
                var request = SearchQuery.Empty with { StandardMaps = conditions };
                if (players > 1)
                    request = SearchQuery.Empty with { Players = Enumerable.Range(0, players)
                        .Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                        { Conditions = request with { StandardMaps = slot == 0 ? conditions : [conditions[0]] } }).ToArray() };
                return SearchCompiler.Compile(request, context);
            }
            void Verify(int expected, params StandardMapSearchCondition[] conditions)
            {
                var compiled = Compile(conditions);
                var result = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(compiled));
                Check(result.Probability == (double)expected / n && result.Confidence == SearchSelectivityConfidence.Low &&
                    !result.ExactlyImpossible, $"{label} expected {expected}/{n}, got {result.Probability} ({result.EvidenceCode})");
            }
            Verify(second, one);
            Verify(all, across);
            Verify(same, across[0], new(1, rest, min, 3));
            Verify(totals, combined);
            Verify(n - second, one with { Comparison = max, Value = 3 });
            var preview = WorkbenchProbabilityPreview.Compute(Compile(across), 1, 1, cpuOnly: true);
            Check(preview.Map is { } displayed && displayed.MapSample == (all, n) && displayed.Probability == preview.Joint.Probability,
                label + " shared map row and whole query agree");
            var zh = QueryWorkbenchFrame.MapProbabilityDetail(across, preview.Map!, "zh");
            Check(!zh.Contains("命中") && !zh.Contains(FormattableString.Invariant($"{all:N0} / {n:N0}")), "cross-act summary omits sample counts");
            Console.WriteLine($"PAIRED_MAP {label} hits={second},{all},{same},{totals}/{n} preview={zh}");
        }

        var solo = Context("0.115.0", 0, 1);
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
        Check(ProductionExactSearchEvaluator.Evaluate(prepared.Model,
            TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, witness)).IsMatch,
            "zero-hit evidence does not invalidate an out-of-sample Production Exact match");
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
    }

    internal static int CheckOracle(string inputPath, string outputPath)
    {
        var observations = new List<object>();
        var failures = new List<string>();
        using var document = JsonDocument.Parse(File.ReadAllBytes(inputPath));
        foreach (var row in document.RootElement.EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            string version = row.GetProperty("game").GetString()!;
            int players = row.GetProperty("players").GetInt32();
            int ascension = row.GetProperty("ascension").GetInt32();
            bool vanilla = !row.TryGetProperty("vanilla", out var vanillaValue) || vanillaValue.GetBoolean();
            var conditions = row.GetProperty("conditions").EnumerateArray().Select(c => new StandardMapSearchCondition(
                c.GetProperty("scope").GetInt32(), Enum.Parse<StandardMapMetric>(c.GetProperty("metric").GetString()!),
                Enum.Parse<StandardMapComparison>(c.GetProperty("comparison").GetString()!),
                c.GetProperty("value").GetInt32(), c.GetProperty("routeObjective").GetBoolean())).ToArray();
            var request = SearchQuery.Empty with { StandardMaps = conditions };
            if (row.TryGetProperty("custom", out var modifiers))
                request = request with { CustomRun = new("Standard", modifiers.EnumerateArray()
                    .Select(m => new CustomRunModifier(m.GetString()!)).ToArray()) };
            if (row.TryGetProperty("routes", out var routes))
                request = request with { StandardMapRoutes = routes.EnumerateArray().Select(route => new StandardMapRouteCondition(
                    route.GetProperty("act").GetInt32(), route.GetProperty("groups").EnumerateArray().Select(group => new StandardMapRouteGroup(
                        group.EnumerateArray().Select(room => Enum.Parse<StandardMapRoomType>(room.GetString()!)).ToArray())).ToArray())).ToArray() };
            if (players > 1)
                request = SearchQuery.Empty with { Players = Enumerable.Range(0, players)
                    .Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                    { Conditions = slot == 0 ? request : SearchQuery.Empty }).ToArray() };
            var compiled = SearchCompiler.Compile(request, Context(version, ascension, players, vanilla));
            var input = SearchSelectivityInput.From(compiled);
            var joint = JointSelectivityEstimator.EstimateQuery(input);
            var preview = WorkbenchProbabilityPreview.Compute(compiled, 1, 1, cpuOnly: true);
            var map = preview.Map!;
            string kind = row.GetProperty("expected").GetString()!;
            double? expected = row.GetProperty("expectedEngineProbability").ValueKind == JsonValueKind.Number
                ? row.GetProperty("expectedEngineProbability").GetDouble() : null;
            int? hits = row.GetProperty("hits").ValueKind == JsonValueKind.Number ? row.GetProperty("hits").GetInt32() : null;
            int? seeds = row.GetProperty("denominator").ValueKind == JsonValueKind.Number ? row.GetProperty("denominator").GetInt32() : null;
            bool impossible = row.GetProperty("exactlyImpossible").GetBoolean();
            // Legacy solo scalar estimates expose the histogram probability without a paired sample count.
            bool legacySoloScalar = players == 1 && request.StandardMapRoutes.Count == 0 &&
                compiled.Context.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern110;
            bool Counts(JointSelectivityResult result) => kind switch
            {
                "outside-corpus" or "rule-impossible" => result.MapSample is null,
                _ when legacySoloScalar => result.MapSample is null,
                _ => result.MapSample is { } sample && sample.Hits == hits && sample.Seeds == seeds
            };
            bool Probability(JointSelectivityResult result) => result.ExactlyImpossible == impossible &&
                (expected is null ? result.Probability is null
                    : result.Probability is double p && Math.Abs(p - expected.Value) < 1e-14);
            bool shared = players > 1
                ? joint.KnownComponents.Count(term => term.Id == "party:map" && term.Probability == expected) == 1
                : Counts(joint);
            bool pass = Probability(joint) && Probability(map) && shared && Counts(map);
            if (!pass) failures.Add(id);
            observations.Add(new
            {
                id, pass, kind, version, ascension, players, expected, hits, seeds,
                probability = joint.Probability, joint.ExactlyImpossible, joint.EvidenceCode,
                jointHits = joint.MapSample?.Hits, jointSeeds = joint.MapSample?.Seeds,
                previewProbability = map.Probability, previewHits = map.MapSample?.Hits,
                previewSeeds = map.MapSample?.Seeds, previewCode = map.EvidenceCode,
                localizedZh = QueryWorkbenchFrame.MapProbabilityDetail(conditions, map, "zh"),
                localizedEn = QueryWorkbenchFrame.MapProbabilityDetail(conditions, map, "en")
            });
        }
        File.WriteAllText(outputPath, JsonSerializer.Serialize(new { observations, failures },
            new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"MAP_PAIRED_ORACLE {observations.Count - failures.Count}/{observations.Count}");
        foreach (string failed in failures) Console.Error.WriteLine("MAP_PAIRED_ORACLE_MISMATCH " + failed);
        return failures.Count == 0 ? 0 : 1;
    }

    internal static int CheckThresholds()
    {
        const StandardMapComparison min = StandardMapComparison.AtLeast, max = StandardMapComparison.AtMost;
        const StandardMapMetric elite = StandardMapMetric.ReachableMaxElite, rest = StandardMapMetric.ReachableMaxRest;
        var elite4 = new StandardMapSearchCondition(2, elite, min, 4);
        var rest4 = new StandardMapSearchCondition(2, rest, min, 4);
        var safe = new StandardMapSearchCondition(1, StandardMapMetric.GuaranteedElite, max, 0);
        var solo = Context("0.115.0", 0, 1);

        static void Require(bool ok, string why)
        {
            if (!ok) throw new InvalidDataException("Map threshold comparison: " + why);
        }

        CompiledSearch Compile(SearchContext context, StandardMapSearchCondition[] conditions,
            StandardMapRouteCondition[]? drawings = null)
        {
            var query = SearchQuery.Empty with { StandardMaps = conditions, StandardMapRoutes = drawings ?? [] };
            if (context.Party is { } party)
                query = SearchQuery.Empty with { Players = Enumerable.Range(0, party.Players.Count)
                    .Select(slot => new PlayerOfferQuery(slot, ModelKeySetFilter.Empty)
                    { Conditions = slot == 0 ? query : SearchQuery.Empty }).ToArray() };
            return SearchCompiler.Compile(query, context);
        }

        void Verify(SearchContext context, int hits, int n, (StandardMapSearchCondition Condition, int After)[] examples,
            StandardMapRouteCondition[]? drawings = null)
        {
            var compiled = Compile(context, examples.Select(x => x.Condition).ToArray(), drawings);
            var result = StandardMapProbabilityEstimator.CompareThresholds(compiled)
                ?? throw new InvalidDataException("Missing map comparison.");
            Require(result.Hits == hits && result.Seeds == n && result.Changes.Count == examples.Length,
                $"expected baseline {hits}/{n}, actual {result.Hits}/{result.Seeds}");
            Require(WorkbenchProbabilityPreview.Compute(compiled, 1, 1, cpuOnly: true).Map?.MapSample == (hits, n),
                "comparison must use the same population as the unedited map row");
            foreach (var (condition, after) in examples)
            {
                var change = result.Changes.Single(c => c.Condition == condition);
                int value = condition.Value + (condition.Comparison == min ? -1 : 1);
                Require(change.NewValue == value && change.Hits == after, $"{condition} expected {after}, actual {change.Hits}");
                var adjusted = examples.Select(x => x.Condition == condition
                    ? x.Condition with { Value = value } : x.Condition).ToArray();
                var independentRun = WorkbenchProbabilityPreview.Compute(Compile(context, adjusted, drawings), 1, 1, cpuOnly: true);
                Require(independentRun.Map?.MapSample == (after, n), $"{condition}: does not match edited draft.");
            }
            Console.WriteLine($"MAP_THRESHOLD {hits}/{n} drawings={drawings?.Length ?? 0} " +
                string.Join(",", result.Changes.Select(c => $"{c.NewValue}={c.Hits}")));
        }

        Verify(solo, 540, 49152, [(elite4, 16051), (rest4, 782)]);
        Verify(solo, 743, 49152, [(safe, 782), (elite4, 22255)]);
        Verify(Context("0.115.0", 1, 1), 3655, 49152,
            [(new(0, elite, min, 11, true), 13883), (new(2, rest, min, 3), 3655),
             (new(3, StandardMapMetric.GuaranteedUnknown, min, 1), 6520)]);
        Verify(Context("0.111.1", 0, 2), 903, 65536, [(safe, 961), (elite4, 24229)]);
        Verify(solo, 0, 49152,
            [(new(3, elite, min, 4), 8), (new(2, StandardMapMetric.GuaranteedUnknown, min, 2), 6),
             (new(1, StandardMapMetric.GuaranteedMonster, min, 5), 0),
             (new(2, StandardMapMetric.GuaranteedMonster, min, 4), 0),
             (new(2, elite, min, 3), 0), (new(1, elite, min, 3), 0)]);

        const StandardMapRoomType e = StandardMapRoomType.Elite, s = StandardMapRoomType.Shop;
        var fourElites = new StandardMapRouteCondition(2, [new([e, e]), new([e]), new([e])]);
        var fiveMonsters = new StandardMapRouteGroup(Enumerable.Repeat(StandardMapRoomType.Monster, 5).ToArray());
        Verify(solo, 698, 49152, [(elite4, 20745)], [new(2, [new([s, s])])]);
        Verify(solo, 696, 49152, [(elite4, 20671), (new(3, rest, min, 3), 698)], [new(2, [new([s, s])])]);
        Verify(solo, 782, 49152, [(elite4, 782)], [fourElites]);
        Verify(solo, 688, 49152, [(new(3, rest, min, 3), 691)], [new(1, [new([s, s])]), fourElites]);
        Verify(solo, 0, 49152, [(new(1, StandardMapMetric.ForcedMonsterPrefix, min, 5), 0)],
            [new(2, [fiveMonsters, fiveMonsters])]);

        var authored = SearchQuery.Empty with { StandardMaps = [elite4, rest4] };
        Require(StandardMapProbabilityEstimator.CompareThresholds(Compile(solo, [elite4, rest4],
            [new(1, [new([s]), new([e])]), fourElites])) is null,
            "one unprojectable drawing makes the comparison unknown, even alongside a projectable one");
        Require(StandardMapProbabilityEstimator.CompareThresholds(Compile(solo, [], [fourElites])) is null,
            "drawing-only requirements never become editable thresholds");
        var withReward = authored with
        {
            CombatCardRewards = new(3, CombatRewardSequenceOrderMode.Unordered,
                [new("CARD", "POMMEL_STRIKE"), null, null])
        };
        Require(StandardMapProbabilityEstimator.CompareThresholds(SearchCompiler.Compile(withReward, solo)) is
            { Hits: 540, Seeds: 49152 }, "non-map conditions do not enter the map sample");
        var legacy = Context("0.111.1", 0, 1);
        var legacyDrawn = Compile(legacy, [elite4], [fourElites]);
        Require(WorkbenchProbabilityPreview.Compute(legacyDrawn, 1, 1, cpuOnly: true).Map?.MapSample == (1147, 65536) &&
            StandardMapProbabilityEstimator.CompareThresholds(Compile(legacy, [elite4])) is null &&
            StandardMapProbabilityEstimator.CompareThresholds(legacyDrawn) is null,
            "legacy single-Act counts may be visible with drawings but do not provide paired rows");
        var withFlight = authored with { CustomRun = new("Standard", [new("FLIGHT")]) };
        Require(StandardMapProbabilityEstimator.CompareThresholds(SearchCompiler.Compile(withFlight, solo)) is null,
            "flight uses different links");
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var benchmark = Compile(solo, [elite4, rest4]);
        for (int i = 0; i < 20; i++) StandardMapProbabilityEstimator.CompareThresholds(benchmark);
        Console.WriteLine($"MAP_THRESHOLD_PASS on_demand_warm_ms={stopwatch.Elapsed.TotalMilliseconds / 20:F3}");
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
