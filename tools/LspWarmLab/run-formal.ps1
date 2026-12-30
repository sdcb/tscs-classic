#requires -Version 7.0
<#
.SYNOPSIS
Run the already-built long-lived single-process warm-lab LSP differential on a quiet host.

.DESCRIPTION
This wrapper never builds, tests, cleans, installs, or uses the network. It verifies the pinned
Go checkout/binary, checks for active tscs-lsp/tsgo processes, and invokes the Release harness
for a serial long-lived session. Stop all other workloads before a dedicated-host run.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$RunId,
    [ValidateRange(1, 10000)][int]$Rounds = 100,
    [ValidateRange(0, 10000)][int]$WarmupRounds = 0,
    [ValidateRange(100, 3600000)][int]$TimeoutMs = 15000,
    [ValidateSet('tscs-first', 'go-first')][string]$ServerOrder = 'tscs-first',
    [ValidateSet('', 'two-module', 'connected', 'components')][string]$Scenario = '',
    [switch]$TscsIncremental,
    [switch]$TscsIncrementalLocal,
    [switch]$NoGcProbe,
    [string]$TscsLsp = '',
    [string]$Tsgo = '',
    [string]$GoTree = '',
    [string]$ArtifactRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$toolPath = Join-Path $repoRoot 'tools\LspWarmLab\bin\Release\net11.0\tscs-lsp-warmlab.exe'
if (-not (Test-Path -LiteralPath $toolPath -PathType Leaf)) {
    throw "Release warm-lab harness not found: $toolPath. Build tools/LspWarmLab before starting."
}

if ([string]::IsNullOrWhiteSpace($TscsLsp)) {
    $candidates = @(
        (Join-Path $repoRoot 'tools\Lsp\bin\Release\net11.0\tscs-lsp.exe'),
        (Join-Path $repoRoot 'tools\Lsp\bin\Release\net11.0\tscs-lsp.dll')
    )
    $TscsLsp = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if ($null -eq $TscsLsp) {
        throw 'Release tscs-lsp not found. Build tools/Lsp or pass -TscsLsp.'
    }
}

if ([string]::IsNullOrWhiteSpace($Tsgo)) {
    $Tsgo = Join-Path $repoRoot '..\tscs\artifacts\tools\tsgo.exe'
}
if ([string]::IsNullOrWhiteSpace($GoTree)) {
    $GoTree = Join-Path $repoRoot '..\typescript-go'
}
if ([string]::IsNullOrWhiteSpace($ArtifactRoot)) {
    $ArtifactRoot = Join-Path $repoRoot 'artifacts\day\warmLab'
}

$TscsLsp = (Resolve-Path -LiteralPath $TscsLsp).Path
$Tsgo = (Resolve-Path -LiteralPath $Tsgo).Path
$GoTree = (Resolve-Path -LiteralPath $GoTree).Path

$expectedCommit = '89d5d5b2849a0db0957065889ca58536fa6d2e4a'
$expectedHash = '28FF1FEF62635E80A4F9FBDDFFDBE90904F703DB3447215F137BCDD9710936E5'
$actualCommit = (& git -C $GoTree rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actualCommit -ne $expectedCommit) {
    throw "Fixed Go checkout mismatch: expected $expectedCommit, got $actualCommit."
}
$actualHash = (Get-FileHash -LiteralPath $Tsgo -Algorithm SHA256).Hash.ToUpperInvariant()
if ($actualHash -ne $expectedHash) {
    throw "Fixed tsgo.exe hash mismatch: expected $expectedHash, got $actualHash."
}

$activeServers = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
    $_.ProcessName -in @('tscs-lsp', 'tsgo')
})
if ($activeServers.Count -ne 0) {
    $list = ($activeServers | ForEach-Object { "$($_.ProcessName)[$($_.Id)]" }) -join ', '
    throw "Existing tscs-lsp/tsgo process(es) detected ($list). Stop them manually before a quiet run."
}

$arguments = @(
    '--tscs-lsp', $TscsLsp,
    '--tsgo', $Tsgo,
    '--go-tree', $GoTree,
    '--artifact-root', $ArtifactRoot,
    '--run-id', $RunId,
    '--rounds', $Rounds,
    '--warmup-rounds', $WarmupRounds,
    '--timeout-ms', $TimeoutMs,
    '--server-order', $ServerOrder,
    '--quiet'
)
if ($TscsIncremental) {
    $arguments += '--incremental'
}
if ($TscsIncrementalLocal) {
    if ($TscsIncremental) {
        throw 'The -TscsIncremental and -TscsIncrementalLocal switches are mutually exclusive.'
    }

    $arguments += '--incremental-local'
}
if ($NoGcProbe) {
    $arguments += '--no-gc-probe'
}
if (-not [string]::IsNullOrWhiteSpace($Scenario)) {
    if ($Scenario -in @('connected', 'components') -and -not $TscsIncrementalLocal) {
        throw 'The connected/components scenarios require -TscsIncrementalLocal.'
    }

    $arguments += @('--scenario', $Scenario)
}

Write-Host "Long-lived single-process LSP run: $Rounds measured / $WarmupRounds warmup rounds (run id: $RunId)"
Write-Host 'Ensure this host is otherwise idle; no build, test, profiler, or other workload may run concurrently.'
& $toolPath @arguments
exit $LASTEXITCODE
