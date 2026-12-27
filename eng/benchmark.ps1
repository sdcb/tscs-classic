param(
    [string]$Oracle = (Join-Path $PSScriptRoot '..\artifacts\tools\tsgo.exe'),
    [int]$Samples = 5,
    [int]$Warmups = 3,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\benchmarks\latest'),
    [string]$Filter = '^(version|medium|declarations|huge-file)$',
    [ValidateRange(1, 2147483647)]
    [int]$ProcessTimeoutMs = 120000,
    [ValidateRange(1, 2147483647)]
    [int]$MaxRuntimeMs = 1800000,
    [ValidateRange(1, 86400)]
    [int]$RunnerTimeoutSeconds = 3600,
    [ValidateRange(1, 86400)]
    [int]$BuildTimeoutSeconds = 900,
    [ValidateRange(0, 2147483647)]
    [int]$ProcessMemoryLimitMiB = 2048,
    [ValidateRange(0, 2147483647)]
    [int]$JobMemoryLimitMiB = 4096,
    [switch]$ServerGc
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Push-Location $repoRoot
try {
    $publishResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @('publish', 'src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj', '-c', 'Release', '-r', 'win-x64', '-p:PublishAot=true', '--self-contained', 'true', '-o', 'artifacts/publish/win-x64-aot') -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds
    if ($publishResult.exitCode -ne 0 -or $publishResult.timedOut -or $publishResult.memoryLimitExceeded) { throw 'Native AOT publish failed' }
    $buildResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @('build', 'tools/Harness/TypeScriptCS.Harness.csproj', '-c', 'Release') -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds
    if ($buildResult.exitCode -ne 0 -or $buildResult.timedOut -or $buildResult.memoryLimitExceeded) { throw 'Harness build failed' }

    $arguments = @(
        '--oracle', [IO.Path]::GetFullPath($Oracle),
        '--candidate', (Join-Path $repoRoot 'artifacts\publish\win-x64-aot\tscs.exe'),
        '--samples', $Samples,
        '--warmups', $Warmups,
        '--output', [IO.Path]::GetFullPath($OutputDirectory),
        '--filter', $Filter,
        '--timeout-ms', $ProcessTimeoutMs,
        '--max-runtime-ms', $MaxRuntimeMs,
        '--process-memory-limit-mib', $ProcessMemoryLimitMiB,
        '--job-memory-limit-mib', $JobMemoryLimitMiB
    )
    if ($ServerGc) { $arguments += '--server-gc' }
    $harness = Join-Path $repoRoot 'tools\Harness\bin\Release\net11.0\tscs-harness.exe'
    # The outer Job contains the Harness process and its nested child Job. Reserve
    # 512 MiB above the child budget so the runner cannot be killed before the
    # configured child limit triggers, while 0 still disables that outer cap.
    $runnerMemoryHeadroomMiB = 512
    $harnessProcessMemoryLimitBytes = if ($ProcessMemoryLimitMiB -gt 0) { ([int64]$ProcessMemoryLimitMiB + $runnerMemoryHeadroomMiB) * 1MB } else { 0L }
    $harnessJobMemoryLimitBytes = if ($JobMemoryLimitMiB -gt 0) { ([int64]$JobMemoryLimitMiB + $runnerMemoryHeadroomMiB) * 1MB } else { 0L }
    $result = Invoke-HiddenProcess -FilePath $harness -Arguments $arguments -WorkingDirectory $repoRoot -TimeoutSeconds $RunnerTimeoutSeconds -ProcessMemoryLimitBytes $harnessProcessMemoryLimitBytes -JobMemoryLimitBytes $harnessJobMemoryLimitBytes
    if ($result.exitCode -ne 0 -or $result.timedOut -or $result.memoryLimitExceeded) { throw 'Differential benchmark failed' }
}
finally {
    Pop-Location
}
