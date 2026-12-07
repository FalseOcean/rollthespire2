param(
    [Parameter(Mandatory)][string]$Godot,
    [Parameter(Mandatory)][string]$GamePck,
    [Parameter(Mandatory)][string]$Output,
    [switch]$AnalysisMapCard
)
$ErrorActionPreference = 'Stop'
# Run after the host Release build. The analysis checks exercise the mod in standalone Godot processes.
$godotPath = (Resolve-Path -LiteralPath $Godot).Path
$pckPath = (Resolve-Path -LiteralPath $GamePck).Path
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$loadPath = Join-Path $PSScriptRoot '.godot/mono/temp/bin/Debug'
New-Item -ItemType Directory -Force -Path $outputPath,$loadPath | Out-Null
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '.godot/mono/temp/bin/Release') |
    Copy-Item -Destination $loadPath -Recurse -Force
function Quote([string]$value) {
    if ($value.Contains('"')) { throw 'Unexpected quote in path' }
    return '"' + $value.TrimEnd('\') + '"'
}
function Invoke-MapHost([string[]]$arguments, [string]$directory, [int]$timeoutMs) {
    $process = Start-Process -FilePath $godotPath -WindowStyle Hidden -PassThru -ArgumentList $arguments `
        -RedirectStandardOutput (Join-Path $directory 'stdout.log') -RedirectStandardError (Join-Path $directory 'stderr.log')
    try {
        if (-not $process.WaitForExit($timeoutMs)) { throw "Map host timed out: $directory" }
        if ($process.ExitCode -ne 0) { throw "Map host failed: see $directory/stderr.log" }
    } finally {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id }
        $process.Dispose()
    }
}
$project = @('--path',(Quote $PSScriptRoot))
if ($AnalysisMapCard) {
    $pages = (New-Item -ItemType Directory -Force (Join-Path $outputPath 'seed-pages')).FullName
    $device = @('--rendering-method','gl_compatibility')
    Invoke-MapHost ($project + $device + @('--','--predictor-surface-checks','--predictor-pages-only',
        '--game-pck',(Quote $pckPath),'--output',(Quote $pages))) $pages 160000
    Invoke-MapHost ($project + $device + @('res://MapViewerSpike.tscn','--','--analysis-map-card',
        '--game-pck',(Quote $pckPath),'--output',(Quote $outputPath))) $outputPath 160000
} else {
    Invoke-MapHost ($project + @('--rendering-method','gl_compatibility','res://MapViewerSpike.tscn','--',
        '--game-pck',(Quote $pckPath),'--output',(Quote $outputPath))) $outputPath 45000
}
Get-Content -LiteralPath (Join-Path $outputPath 'result.json')
