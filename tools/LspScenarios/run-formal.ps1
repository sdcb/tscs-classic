#requires -Version 7.0
<#
.SYNOPSIS
Run the already-built LSP editing-journey differential serially on an isolated host.

.DESCRIPTION
This script never builds, tests, cleans, installs, or uses the network. It verifies the pinned
Go checkout/binary, checks for existing tscs-lsp/tsgo processes, and invokes the Release harness
for a quiet formal run. Stop every other workload before running it on a dedicated machine.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$RunId,
    [ValidateRange(1, 10000)][int]$Iterations = 100,
    [ValidateRange(0, 10000)][int]$Warmup = 3,
    [ValidateRange(100, 3600000)][int]$TimeoutMs = 15000,
    [ValidateRange(0, 50000)][int]$CancelFillerLines = 15000,
    [ValidateRange(0, 60000)][int]$CancelDelayMs = 5,
    [ValidateRange(1, 256)][int]$RapidChars = 12,
    [string]$TscsLsp = '',
    [string]$Tsgo = '',
    [string]$GoTree = '',
    [string]$ArtifactRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$toolPath = Join-Path $repoRoot 'tools\LspScenarios\bin\Release\net11.0\tscs-lsp-scenarios.exe'
if (-not (Test-Path -LiteralPath $toolPath -PathType Leaf)) {
    throw "Release harness not found: $toolPath. Build it before starting a formal run."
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
    $ArtifactRoot = Join-Path $repoRoot 'artifacts\day\editLab'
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
    throw "Existing tscs-lsp/tsgo process(es) detected ($list). Stop them manually before a quiet formal run."
}

$arguments = @(
    '--tscs-lsp', $TscsLsp,
    '--tsgo', $Tsgo,
    '--go-tree', $GoTree,
    '--artifact-root', $ArtifactRoot,
    '--run-id', $RunId,
    '--iterations', $Iterations,
    '--warmup', $Warmup,
    '--timeout-ms', $TimeoutMs,
    '--cancel-filler-lines', $CancelFillerLines,
    '--cancel-delay-ms', $CancelDelayMs,
    '--rapid-chars', $RapidChars,
    '--quiet'
)

Write-Host "Formal sequential LSP run: $Iterations measured / $Warmup warmup (run id: $RunId)"
Write-Host 'Ensure this host is otherwise idle; no build, test, profiler, or other workload may run concurrently.'
& $toolPath @arguments
exit $LASTEXITCODE
