# Builds and runs the standalone (non-xUnit) intersection comparison-key perf scenarios.
# Example: pwsh ./eng/intersection-perf.ps1
[CmdletBinding()]
param(
    [switch]$NoBuild,
    [ValidateRange(1, 86400)]
    [int]$TimeoutSeconds = 600
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')
$project = [IO.Path]::Combine($repoRoot, 'tests', 'TypeScriptCS.Tests.Perf', 'TypeScriptCS.Tests.Perf.csproj')

Push-Location $repoRoot
try {
    if (-not $NoBuild) {
        $build = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
            'build', $project, '-c', 'Release', '--nologo', '-m:1'
        ) -WorkingDirectory $repoRoot -TimeoutSeconds $TimeoutSeconds -CaptureOutput
        if ($build.timedOut) {
            throw "Intersection perf project build timed out after $TimeoutSeconds seconds."
        }
        if ($build.exitCode -ne 0) {
            if (-not [string]::IsNullOrWhiteSpace($build.stdout)) {
                [Console]::Error.WriteLine($build.stdout.TrimEnd())
            }
            if (-not [string]::IsNullOrWhiteSpace($build.stderr)) {
                [Console]::Error.WriteLine($build.stderr.TrimEnd())
            }
            throw "Intersection perf project build failed with exit code $($build.exitCode)."
        }
    }

    $runTimeout = [Math]::Min($TimeoutSeconds, 300)
    $perf = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
        'run', '--project', $project, '-c', 'Release', '--no-build', '--no-restore'
    ) -WorkingDirectory $repoRoot -TimeoutSeconds $runTimeout -CaptureOutput
    if ($perf.timedOut) {
        throw "Intersection perf run timed out after $runTimeout seconds."
    }
    if ($perf.exitCode -ne 0) {
        if (-not [string]::IsNullOrWhiteSpace($perf.stdout)) {
            [Console]::Error.WriteLine($perf.stdout.TrimEnd())
        }
        if (-not [string]::IsNullOrWhiteSpace($perf.stderr)) {
            [Console]::Error.WriteLine($perf.stderr.TrimEnd())
        }
        throw "Intersection perf run failed with exit code $($perf.exitCode)."
    }

    if (-not [string]::IsNullOrWhiteSpace($perf.stderr)) {
        [Console]::Error.WriteLine($perf.stderr.TrimEnd())
    }
    Write-Output $perf.stdout.TrimEnd()
}
finally {
    Pop-Location
}
