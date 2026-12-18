# Frozen map probability evidence

The data describe standard initial maps along printed edges up to the first Boss. A0 and A1+ select the ordinary and Swarming layouts. Mixed room sequences, Flight, Big Game Hunter and Spoils Map queries remain outside this evidence. A room maximum is an attribute of one map. Two maxima can come from different paths. No observed hits leaves the estimate unknown. Only a separate rule proof can establish impossibility.

## Paired frequency tables

The Mod embeds six `*.paired.br` tables and the original six solo histograms. It needs no local study database. [paired.json](paired.json) records versions, source, canonical interval, player counts, dimensions, byte counts and SHA-256 hashes.

| Map rules | Population | Canonical ordinal interval per population | Observations per table |
| --- | --- | --- | ---: |
| Modern113 | Solo and shared 2–4 player maps, each at A0 and A1+ | [0, 49152) | 49,152 |
| Modern110 | Shared 2–4 player maps at A0 and A1+ | [1146000000000, 1146000065536) | 65,536 |

An observation contains all 11 Final scalars of each of the three Acts of the **same seed**. Repeated triples count once per seed. Each condition and each three-Act sum is tested on this single row. All seats share the same map. Combining with unrelated domains retains the workbench's independence assumption. These are empirical frequencies over fixed contiguous windows. Neither the windows nor the different contexts are independent samples from the global seed space.

Modern113 uses RT2's standard generator and the first 49,152 canonical ordinals in the map study. It models the earlier eligible rest-site row in 0.113.0 through 0.115.0. The exporter generates maps in memory, extracts their Final attributes and drops the graphs. For Modern110 multiplayer, the exporter pairs the original MPS1 records by ordinal and preserves all 33 Final values with their multiplicities. The unused FastMask remains in the originals.

From the repository root, regenerate into a separate directory with the .NET 9 SDK and normal game references. Compare the outputs with the checked-in resources before replacing any of them.

```powershell
dotnet build tests/functional/Rt2FunctionalChecks -c Release -p:Rt2ModsDir= -m:1
dotnet tests/functional/Rt2FunctionalChecks/bin/Release/net9.0/Rt2FunctionalChecks.dll --export-paired-maps .build-evidence/paired-maps
dotnet tests/functional/Rt2FunctionalChecks/bin/Release/net9.0/Rt2FunctionalChecks.dll --map-route
```

[The exporter](../../../tests/functional/Rt2FunctionalChecks/PairedMapEvidenceChecks.cs) checks the complete multiset of triples after decoding each table. The stored format uses Brotli with quality 9 and window 22. Inside, BinaryWriter writes the schema and table name, uint64 begin and int32 count, then three dictionaries of 44-bit signatures. Frequency bands are in descending order. Within each band the signatures are sorted and delta encoded. A zero band length terminates each dictionary. The triples of dictionary indices are sorted as a unit, then written one column at a time. Deltas restart when an earlier column changes. Band sizes, signature deltas and rank deltas use 7-bit integers. A 32-byte SHA-256 digest covers all preceding uncompressed bytes. The sorted row position has no seed identity.

## Drawings and thresholds

Extra rooms may appear between any two requested rooms. If every room drawn for an Act has the same type, its first k eligible occurrences satisfy all groups containing k rooms in total. [MapSampleBound](../MapSampleBound.cs) converts that condition to a lower bound on the corresponding path maximum. Add one for the fixed first Monster or the fixed last Rest Site. For example, two groups of five Monsters require at least eleven Monster rooms on one path. Even a single unordered group of two different room types needs evidence of their joint occurrence on one path. The tables contain separate extrema and cannot establish that.

The workbench can compare the effect of relaxing one explicit bound by one step. Keep every other map requirement, including every projected drawing, on the same sample row. Count each seed once. The comparison excludes unrelated search criteria and leaves the query and witnesses untouched. Legacy solo histograms lack paired rows across Acts. Their supported cross-Act estimates still assume independence.

Use `--map-route-sequence` and `--map-drawing-integration` to compare the projection against complete paths and authored requests. The native `--paired-map-workbench` check also exercises editing and viewing the resulting route.

## Historical source files

Keep the twelve original gzip files, [manifest.json](manifest.json) and [provenance.json](provenance.json) together in the source package. The independent multiplayer check in ProductionSearchHost embeds the original MPS1 files. Legacy solo estimates retain the historical per-Act model and explicit independence approximation across Acts.

| Files | Source record | Sampling and interpretation |
| --- | --- | --- |
| Six `*.hist.gz` | `provenance.json` | 65,536 canonical roots drawn by the recorded Xoshiro rejection sampler, paired across contexts. Only Final histograms are shipped. Context variants are not independent extra samples. |
| Six `MP-*.signatures.gz` | `manifest.json` | 65,536 paired roots from the prospective contiguous range beginning at 1146000000000. Each root retains its joint scalar signature. The estimator ignores the legacy FastMask. |

The original game DLL SHA256 is `0861BFA1DF347538D932F22D580E75420F08082792EB914E53B4882764ACDBE9`. Solo `sourceSha256` identifies the earlier compressed Final/Stage/Both research file. The `finalOnlySha256` field identifies the current compressed Final-only file. Their hashes describe different artifacts. The current decompressed payloads were checked against the original Final prefixes. The precise trimming command and commit were not recorded. The data were never regenerated. The multiplayer names, sizes, hashes, range and encoding in `manifest.json` describe the original paired study files.

Solo encoding is gzip containing little-endian uint32 magic `0x4d354831`, uint64 sample count, then six families, each int32 size and repeated uint32 key + uint64 frequency. Family 0 packs six 4-bit guaranteed/prefix scalars. Each other family adds one reachable-maximum scalar. Multiplayer encoding is MPS1 as specified in its manifest. These records describe the original compressed bytes. Some historical sampling tools are unavailable.

The `A1plus` name describes the Swarming input class. Full A10 second-Boss coverage is outside this study. Phase10 reclassified the supported scope without changing these six solo numerical files. These are model observations with bounded independent native witnesses. Individual samples have not all been validated in the game. Zero observed hits do not prove impossibility. The estimator owns probability, independence and confidence rules.

The study names and paths in the JSON records identify the historical research. The solo summary is recorded in `docs/source_audits/SINGLEPLAYER_PROBABILITY_COVERAGE_20260922.md`. The manifest’s Evidence and Source fields identify the original multiplayer study. The source package may omit these internal documents. This source record does not assert additional permission to redistribute mirrored game expressions or resolve the project's outstanding permission scope.
