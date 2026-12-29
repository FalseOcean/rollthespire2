# Compare every root, including those rejected before the Exact stage.
param(
    [Parameter(Mandatory)][string]$Godot,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('d3d12','vulkan')][string]$Driver = 'd3d12',
    [switch]$CpuOnly,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$corpus = Join-Path $PSScriptRoot 'Corpus/v1'
$manifest = Get-Content -LiteralPath (Join-Path $corpus 'manifest.json') -Raw | ConvertFrom-Json
$context = Join-Path $corpus $manifest.Context
if ((Get-FileHash -LiteralPath $context).Hash -ne $manifest.ContextSha256) {
    throw 'This comparison needs the original v1 context.'
}
if (Test-Path -LiteralPath $Output) { throw 'Use a new output directory.' }
$out = (New-Item -ItemType Directory -Path $Output).FullName
$run = Join-Path $PSScriptRoot 'Run.ps1'
$devices = if ($CpuOnly) { 'cpu' } else { 'cpu','gpu' }
$cases = @(
    @{ Id = 'NC-silken'; Hits = 44; Families = 'N.Neow' }
    @{ Id = 'C-cards'; Hits = 2; Families = 'C.CombatReward' }
    # The first 1024 roots have zero hits. Include 0000000003CQ.
    @{ Id = 'NC-silken-cards'; Start = '000000000300'; Hits = 1; Families = 'N.Neow','C.CombatReward' }
)
foreach ($test in $cases) {
    $case = $manifest.Cases | Where-Object Id -eq $test.Id
    $source = Join-Path $corpus $case.Workload
    if ((Get-FileHash -LiteralPath $source).Hash -ne $case.Sha256) { throw "Changed v1 workload: $source" }
    $dir = if ($test.Id -eq 'NC-silken') { $out } else { (New-Item -ItemType Directory -Path (Join-Path $out $test.Id)).FullName }
    $workload = Join-Path $dir 'short.json'
    $inputData = Get-Content -LiteralPath $source -Raw | ConvertFrom-Json
    $inputData.Options.ScanCount = 1024
    if ($test.Start) { $inputData.Options.StartSeed = $test.Start }
    $inputData | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $workload -Encoding utf8
    foreach ($device in $devices) {
        $folder = Join-Path $dir $device
        $gpu = $device -eq 'gpu'
        & $run -Godot $Godot -Context $context -Workload $workload -CheckExact -Output $folder -Driver $Driver `
            -RequireGpu:$gpu -Headless:(!$gpu) -CpuOnly:(!$gpu) -SkipBuild:$SkipBuild
        $SkipBuild = $true
        $log = Join-Path $folder 'runtime.log'
        if (!(Select-String -LiteralPath $log -Pattern "^Recall checked 1024 consecutive seeds, matches $($test.Hits)$" -Quiet)) {
            throw "Unexpected $device result on the fixed v1 interval. Inspect $folder."
        }
        if ($gpu) {
            # A fused invocation owns its observations. Never count idle child declarations.
            $receipt = Get-Content -LiteralPath (Join-Path $folder 'run0.invocations.json') -Raw | ConvertFrom-Json
            $active = @($receipt.Invocations | Where-Object { $_.UsesGpu -and $_.Inputs -gt 0 -and $_.Faulted -eq $false })
            foreach ($family in $test.Families) {
                if (!($active | Where-Object { $_.Coverage -contains $family })) { throw "No observed GPU coverage of $family in $folder" }
            }
        }
        Write-Output "$($test.Id) $device matched all $($test.Hits) reference hits in 1024 seeds."
    }
}
