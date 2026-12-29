param(
    [Parameter(Mandatory)][string]$Godot,
    [Parameter(Mandatory)][string]$Context,
    [Parameter(Mandatory)][string]$Workload,
    [Parameter(Mandatory)][string]$Output,
    [string]$DraftSnapshot,
    [ValidateSet('vulkan','d3d12')][string]$Driver = 'vulkan',
    [int]$Warmup = 0,
    [int]$Repeat = 1,
    [ValidateRange(1,2147483)][int]$TimeoutSeconds = 300,
    [int]$CancelAfterMs = 0,
    [switch]$CpuOnly, [switch]$CompatNoFp64, [switch]$RequireGpu,
    [switch]$CheckExact, [switch]$ProgressLog, [switch]$Headless,
    [switch]$SkipBuild, [string]$ReleaseBinaryDirectory
)
$ErrorActionPreference = 'Stop'
$hostRoot = $PSScriptRoot
if ($ReleaseBinaryDirectory -and !$SkipBuild) { throw 'An external Release requires -SkipBuild.' }
if ($RequireGpu -and $Headless) { throw 'A GPU run needs a rendering device.' }
$godotPath = (Resolve-Path -LiteralPath $Godot).Path
$contextPath = (Resolve-Path -LiteralPath $Context).Path
$workloadPath = (Resolve-Path -LiteralPath $Workload).Path
if ($CpuOnly -and ($RequireGpu -or $CompatNoFp64)) { throw 'CPU and GPU options conflict.' }
if ($CheckExact -and $CancelAfterMs) { throw 'An exhaustive comparison needs an uninterrupted search.' }
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
if (-not $SkipBuild) {
    dotnet build (Join-Path $hostRoot 'ProductionSearchHost.csproj') -c Release --nologo -p:Rt2ModsDir= -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
}
# The editor Godot executable resolves Debug; deploy the actual Release binaries there.
$releasePath = Join-Path $hostRoot '.godot/mono/temp/bin/Release'
if ($ReleaseBinaryDirectory) { $releasePath = (Resolve-Path -LiteralPath $ReleaseBinaryDirectory).Path }
$loadPath = Join-Path $hostRoot '.godot/mono/temp/bin/Debug'
if (-not (Test-Path -LiteralPath (Join-Path $releasePath 'ProductionSearchHost.dll') -PathType Leaf)) {
    throw 'Missing Release host output. Run without -SkipBuild to build ProductionSearchHost.'
}
New-Item -ItemType Directory -Path $loadPath -Force | Out-Null
Get-ChildItem -LiteralPath $releasePath | Copy-Item -Destination $loadPath -Recurse -Force
function Quote-Argument([string]$Value) {
    if ($Value.Contains('"')) { throw 'Argument contains an unsupported quote.' }
    return '"' + $Value.TrimEnd('\') + '"'
}
$arguments = @('--path',(Quote-Argument $hostRoot),'--rendering-method','mobile','--rendering-driver',$Driver,
    '--',
    '--output',(Quote-Argument $outputPath),'--warmup',$Warmup,'--repeat',$Repeat,'--cancel-after-ms',$CancelAfterMs)

$arguments += @('--context',(Quote-Argument $contextPath),'--workload',(Quote-Argument $workloadPath))
if ($Headless) { $arguments = @('--headless') + $arguments }
if ($CpuOnly) { $arguments += '--cpu-only' }
if ($CompatNoFp64) { $arguments += '--compat-no-fp64' }
if ($RequireGpu) { $arguments += '--require-gpu' }
if ($ProgressLog) { $arguments += '--progress-log' }
if ($CheckExact) { $arguments += '--check-exact' }
if ($DraftSnapshot) { $arguments += @('--draft-snapshot',(Quote-Argument (Resolve-Path -LiteralPath $DraftSnapshot).Path)) }

$old = @{}
try {
    foreach ($key in 'APPDATA','LOCALAPPDATA','RT2_PRIVATE_ORDINAL_SELECTION') {
        $old[$key] = [Environment]::GetEnvironmentVariable($key)
    }
    $env:APPDATA = [IO.Directory]::CreateDirectory((Join-Path $outputPath 'roaming')).FullName
    $env:LOCALAPPDATA = [IO.Directory]::CreateDirectory((Join-Path $outputPath 'local')).FullName
    $env:RT2_PRIVATE_ORDINAL_SELECTION = Join-Path $outputPath 'private-ordinal-candidate.json'
    $process = Start-Process -FilePath $godotPath -ArgumentList $arguments -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $outputPath 'runtime.log') -RedirectStandardError (Join-Path $outputPath 'stderr.log')
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key, $old[$key]) }
}
try {
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { throw 'Replay timeout.' }
    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath (Join-Path $outputPath 'runtime.log') -Pattern '^Replay complete$' -Quiet)) {
        throw "Replay failed ($($process.ExitCode)). See $outputPath/stderr.log"
    }
} finally {
    if (-not $process.HasExited) { $process.Kill() }
    $process.Dispose()
}
Write-Output "Replay complete: $outputPath"
