<#
.SYNOPSIS
Runs one stable test tier (unit, integration, or full) and writes a new TRX file.

.DESCRIPTION
Unit        : Category!=Integration (pure in-process tests)
Integration : Category=Integration (tests that start external processes)
Full        : unfiltered; every test (including all Integration cases) runs

Runsettings per tier:
Unit        : eng/xunit.unit.runsettings (single testhost, xUnit collection
              parallelism enabled; test-tiers.ps1 derives an effective copy under
              the results directory with MaxParallelThreads=min(8, logical CPU count))
Integration : eng/xunit.serial.runsettings (single testhost, serial collections)
Full        : eng/xunit.unit.runsettings by default (single testhost, parallel
              collections; unfiltered; same min(8, logical CPU count) effective
              runsettings as Unit). Pass -Serial for strict serial collections.

All modes build and test through Invoke-HiddenProcess from process-tree-job.ps1,
which uses CreateNoWindow and a Windows Job Object (TerminateJobObject with a
Kill(true) fallback), so a failure, timeout, or interrupted run cannot leave an
orphaned dotnet/testhost process tree.

Filter strings are passed as individual process arguments through
ProcessStartInfo.ArgumentList, so '!=' and '=' reach dotnet verbatim without
cmd.exe or PowerShell interpolation.

Relative -ResultsDirectory paths are resolved against the repository root.
An existing results directory is rejected so earlier TRX files are never
overwritten.
#>
[CmdletBinding()]
param(
    [ValidateSet('unit', 'integration', 'full')]
    [string]$Mode = 'full',

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$NoBuild,

    [switch]$Serial,

    [string]$ResultsDirectory = '',

    [ValidateRange(1, 86400)]
    [int]$TimeoutSeconds = 1800,

    [ValidateRange(1, 86400)]
    [int]$BuildTimeoutSeconds = 600,

    # Prints the exact build/test argument vectors as JSON without starting dotnet.
    [switch]$PlanOnly
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solutionPath = Join-Path $repoRoot 'TypeScriptCS.slnx'
$testProjectPath = Join-Path $repoRoot 'tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj'
$unitRunSettingsPath = Join-Path $repoRoot 'eng/xunit.unit.runsettings'
$serialRunSettingsPath = Join-Path $repoRoot 'eng/xunit.serial.runsettings'
$tierMode = $Mode.ToLowerInvariant()
$configurationName = if ($Configuration -ieq 'debug') { 'Debug' } else { 'Release' }

function Resolve-NewResultsDirectory {
    param(
        [string]$Requested,
        [string]$TierMode,
        [string]$RepoRoot
    )

    $baseDirectory = Join-Path (Join-Path $RepoRoot 'artifacts') 'test-tiers'

    if ([string]::IsNullOrWhiteSpace($Requested)) {
        $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
        $baseLeaf = '{0}-{1}-{2}' -f $TierMode, $stamp, $PID
        $candidate = Join-Path $baseDirectory $baseLeaf
        $suffix = 1
        while (Test-Path -LiteralPath $candidate) {
            $candidate = Join-Path $baseDirectory ('{0}-{1}' -f $baseLeaf, $suffix)
            $suffix++
        }

        return [IO.Path]::GetFullPath($candidate)
    }

    $candidate = if ([IO.Path]::IsPathRooted($Requested)) {
        [IO.Path]::GetFullPath($Requested)
    }
    else {
        [IO.Path]::GetFullPath((Join-Path $RepoRoot $Requested))
    }

    if (Test-Path -LiteralPath $candidate) {
        throw "Results directory already exists; pass a new directory so earlier TRX output is not overwritten: $candidate"
    }

    return $candidate
}

function New-TestTierPlan {
    param(
        [string]$TierMode,
        [string]$ConfigurationName,
        [bool]$SkipBuild,
        [string]$ResultsDir,
        [string]$RepoRoot,
        [string]$TestProject,
        [string]$UnitRunSettings,
        [string]$SerialRunSettings,
        [bool]$SerialCollections,
        [int]$TestTimeoutSeconds,
        [int]$BuildTimeoutSeconds
    )

    $target = if ($TierMode -eq 'full') {
        'TypeScriptCS.slnx'
    }
    else {
        'tests/TypeScriptCS.Tests/TypeScriptCS.Tests.csproj'
    }

    $filter = $null
    if ($TierMode -eq 'unit') {
        $filter = 'Category!=Integration'
    }
    elseif ($TierMode -eq 'integration') {
        $filter = 'Category=Integration'
    }

    $parallelCollections = $TierMode -eq 'unit' -or ($TierMode -eq 'full' -and -not $SerialCollections)
    $runSettings = if ($parallelCollections) { $UnitRunSettings } else { $SerialRunSettings }
    $runSettingsKind = if ($parallelCollections) { 'unit-collection-parallel' } else { 'serial' }

    $buildArguments = @('build', 'TypeScriptCS.slnx', '-c', $ConfigurationName, '--nologo')

    $testArguments = [System.Collections.Generic.List[string]]::new()
    $testArguments.Add('test')
    $testArguments.Add($target)
    $testArguments.Add('-c')
    $testArguments.Add($ConfigurationName)
    if ($SkipBuild) {
        $testArguments.Add('--no-build')
    }
    $testArguments.Add('-m:1')
    $testArguments.Add('--settings')
    $testArguments.Add($runSettings)
    $testArguments.Add('--blame-hang-timeout')
    $testArguments.Add('30s')
    if ($null -ne $filter) {
        $testArguments.Add('--filter')
        $testArguments.Add($filter)
    }
    $trxFileName = "$TierMode.trx"
    $loggerArgument = "trx;LogFileName=$trxFileName"
    $testArguments.Add('--logger')
    $testArguments.Add($loggerArgument)
    $testArguments.Add('--results-directory')
    $testArguments.Add($ResultsDir)

    return [ordered]@{
        mode = $TierMode
        configuration = $ConfigurationName
        noBuild = [bool]$SkipBuild
        target = $target
        filter = $filter
        workingDirectory = $RepoRoot
        testProject = $TestProject
        runSettings = $runSettings
        runSettingsKind = $runSettingsKind
        unitRunSettings = $UnitRunSettings
        serialRunSettings = $SerialRunSettings
        serial = [bool]$SerialCollections
        buildRequired = -not [bool]$SkipBuild
        buildArguments = @($buildArguments)
        testArguments = @($testArguments)
        resultsDirectory = $ResultsDir
        trxPath = Join-Path $ResultsDir $trxFileName
        logger = $loggerArgument
        timeoutSeconds = $TestTimeoutSeconds
        buildTimeoutSeconds = $BuildTimeoutSeconds
    }
}

foreach ($required in @($solutionPath, $testProjectPath, $unitRunSettingsPath, $serialRunSettingsPath)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required file not found: $required"
    }
}

$resolvedResultsDirectory = Resolve-NewResultsDirectory -Requested $ResultsDirectory -TierMode $tierMode -RepoRoot $repoRoot
$skipBuild = [bool]$NoBuild
$plan = New-TestTierPlan -TierMode $tierMode -ConfigurationName $configurationName -SkipBuild $skipBuild -ResultsDir $resolvedResultsDirectory -RepoRoot $repoRoot -TestProject $testProjectPath -UnitRunSettings $unitRunSettingsPath -SerialRunSettings $serialRunSettingsPath -SerialCollections ([bool]$Serial) -TestTimeoutSeconds $TimeoutSeconds -BuildTimeoutSeconds $BuildTimeoutSeconds

if ($plan.runSettingsKind -eq 'unit-collection-parallel') {
    $effectiveParallelThreads = [Math]::Max(1, [Math]::Min(8, [Environment]::ProcessorCount))
    $plan['maxParallelThreads'] = $effectiveParallelThreads
    $plan['effectiveRunSettings'] = Join-Path $plan.resultsDirectory 'xunit.effective.runsettings'

    $testArguments = [string[]]$plan.testArguments
    $settingsIndex = [Array]::IndexOf($testArguments, '--settings')
    if ($settingsIndex -lt 0 -or $settingsIndex + 1 -ge $testArguments.Length) {
        throw 'Test tier plan is missing the --settings argument pair.'
    }
    $testArguments[$settingsIndex + 1] = $plan.effectiveRunSettings
    $plan['testArguments'] = $testArguments
}
else {
    $plan['maxParallelThreads'] = 1
    $plan['effectiveRunSettings'] = $plan.runSettings
}

if ($PlanOnly) {
    $plan | ConvertTo-Json -Depth 6
    return
}

function Write-CapturedProcessOutput($Result) {
    if (-not [string]::IsNullOrEmpty($Result.stdout)) {
        Write-Output $Result.stdout.TrimEnd()
    }
    if (-not [string]::IsNullOrEmpty($Result.stderr)) {
        [Console]::Error.WriteLine($Result.stderr.TrimEnd())
    }
}

if (-not $skipBuild) {
    $buildResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments $plan.buildArguments -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds -CaptureOutput
    Write-CapturedProcessOutput $buildResult
    if ($buildResult.timedOut) {
        throw "Build timed out after $BuildTimeoutSeconds seconds; the process tree was terminated."
    }
    if ($buildResult.exitCode -ne 0) {
        throw "Build failed with exit code $($buildResult.exitCode)."
    }
}

[void][IO.Directory]::CreateDirectory($plan.resultsDirectory)

if ($plan.runSettingsKind -eq 'unit-collection-parallel') {
    $templateText = [IO.File]::ReadAllText($plan.runSettings)
    $marker = '<MaxParallelThreads>8</MaxParallelThreads>'
    $markerCount = ([regex]::Matches($templateText, [regex]::Escape($marker))).Count
    if ($markerCount -ne 1) {
        throw "Parallel unit runsettings must contain exactly one $marker marker; found $markerCount."
    }

    $effectiveText = $templateText.Replace(
        $marker,
        "<MaxParallelThreads>$($plan.maxParallelThreads)</MaxParallelThreads>")
    [IO.File]::WriteAllText($plan.effectiveRunSettings, $effectiveText, [Text.UTF8Encoding]::new($false))
}

$testResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments $plan.testArguments -WorkingDirectory $repoRoot -TimeoutSeconds $TimeoutSeconds -CaptureOutput
Write-CapturedProcessOutput $testResult
if ($testResult.timedOut) {
    throw "Test tier '$tierMode' timed out after $TimeoutSeconds seconds; the process tree was terminated."
}
if ($testResult.exitCode -ne 0) {
    throw "Test tier '$tierMode' failed with exit code $($testResult.exitCode)."
}
if (-not (Test-Path -LiteralPath $plan.trxPath -PathType Leaf)) {
    throw "dotnet test exited 0 for tier '$tierMode' but did not create the expected TRX: $($plan.trxPath)"
}

Write-Output ("mode={0}; configuration={1}; noBuild={2}; resultsDirectory={3}; trx={4}" -f $tierMode, $configurationName, $skipBuild.ToString().ToLowerInvariant(), $plan.resultsDirectory, $plan.trxPath)
