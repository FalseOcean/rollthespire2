> PublicSource: internal decision records and full captured datasets are omitted. See the public development guide in DEVELOPMENT.md at the source root for available checks and input requirements.

# Production search replay

Use this Godot .NET host to replay one search, compare short intervals against
Exact, or time the same workload across builds. The headless game checks live in
[AuthoredEventChecks](../AuthoredEventChecks/Run.ps1). See [BUILDING](../../BUILDING.md#validation)
for other entry points. The old UI, feature-probe and hardware-matrix switches
were retired. Use the original commit when reproducing a historical report.

## Local replay

Use the matching game assemblies and a compatible Godot .NET editor. From the
repository root choose a new output directory. The example assumes PowerShell 7
and variables for the editor executable and the two captured inputs.

```powershell
./tools/ProductionSearchHost/Run.ps1 -Godot $godot -Context $context -Workload $workload -Output $out -Headless -CpuOnly
```

Use `-Driver d3d12 -RequireGpu` in place of `-Headless -CpuOnly` for a measured GPU
path. Vulkan is also available. A device declaration alone cannot satisfy
`-RequireGpu`. The host builds Release without installing the mod. `-SkipBuild`
uses a prepared Release. Keep the workload, context and binary identity with
any before/after result. Each repeat recompiles and starts a new search session.
`-Warmup`, `-Repeat`, `-ProgressLog` and `-CancelAfterMs` are optional.

`runtime.log` and `stderr.log` identify the run and its errors. Compare
`run0.matches.jsonl`, `run0.summary.json`, `run0.continuation.json` and
`run0.invocations.json` for results, total work, safe cursor and measured stage
inputs. Compare complete matching records independently of worker arrival order.
Observe end-to-end time separately from a filter's throughput.

For a fresh capture, [RequestCapture.ps1](RequestCapture.ps1) writes a one-shot
request to the game profile. Only use it when collecting a local search on purpose.
Open Search on the next normal game launch and use the matching context and
workload together. A capture is specific to its environment.

## Detecting missed seeds

On a fully decidable workload with 1–8192 roots, a target at least as high as the
root count, and validation enabled, add `-CheckExact`. The reference evaluates
**each seed** in the interval independently of the fast filters. The comparison
requires the same confirmed seeds, no duplicates, no pending or unverified
candidates, and a completed cursor. It detects lost results even if both CPU and
GPU share the same filter bug. It cannot independently establish the game rules.

For a mapped search the interval starts at `scanStart` in the reported
`SourceIdentity`. The reference finds a playable seed for each candidate
before calling Exact. Start with a short window because spelling every run
can take much longer than filtering it. Natural searches exclude blocked
spellings from the target count even when a rare search shows extra results.

With the internal [Corpus v1](Corpus/README.md) including the original context,
check three intervals of 1024 roots each. Expect 44 hits for `NC-silken`, 2 for
`C-cards` and 1 for `NC-silken-cards` starting at `000000000300`. The GPU checks
require measured work on the requested filters. A combined dispatch counts for
its declared coverage, with no separate count inferred for either child.
Use `-CpuOnly` to run the same intervals without a GPU.

```powershell
./tools/ProductionSearchHost/CheckRecall.ps1 -Godot $godot -Output $out
```

[RunCorpus.ps1](RunCorpus.ps1) still supports frozen performance inputs and
reference results. The public subset omits the full context. Use your own pair
for local replay. A short recall check does not measure sustained performance.

## Optional measurements

[Resident.ps1](Resident.ps1) supports repeated warm-process measurements with a
fresh session per submitted workload. [RunInGameMapMeasurement.ps1](RunInGameMapMeasurement.ps1)
launches the game with a temporary measurement mod. [SetPrivateOrdinalCandidate.ps1](SetPrivateOrdinalCandidate.ps1)
changes the profile used for allocation experiments. These are separate experiments
with side effects. None runs during the checks above.
