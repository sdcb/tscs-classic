param(
    [ValidateSet('version', 'medium', 'declarations', 'huge-file')]
    [string]$Workload = 'huge-file',
    [string]$Oracle = (Join-Path $PSScriptRoot '..\artifacts\tools\tsgo.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\profiles\latest'),
    [ValidateRange(1, 2147483647)]
    [int]$ProcessTimeoutMs = 120000,
    [ValidateRange(1, 2147483647)]
    [int]$MaxRuntimeMs = 600000,
    [ValidateRange(1, 86400)]
    [int]$RunnerTimeoutSeconds = 900,
    [ValidateRange(1, 86400)]
    [int]$TraceTimeoutSeconds = 900,
    [ValidateRange(1, 86400)]
    [int]$BuildTimeoutSeconds = 900,
    [ValidateRange(0, 2147483647)]
    [int]$ProcessMemoryLimitMiB = 2048,
    [ValidateRange(0, 2147483647)]
    [int]$JobMemoryLimitMiB = 4096
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$oracle = [IO.Path]::GetFullPath($Oracle)
if (-not (Test-Path -LiteralPath $oracle -PathType Leaf)) {
    throw "Oracle executable not found: $oracle. Run eng/bootstrap-oracle.ps1 first."
}

$traceCommand = Get-Command dotnet-trace -ErrorAction SilentlyContinue
if (-not $traceCommand) {
    throw 'dotnet-trace is required. Install it with: dotnet tool install --global dotnet-trace'
}

Push-Location $repoRoot
try {
    $publishResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @('publish', 'src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-p:PublishAot=false', '-o', 'artifacts/publish/win-x64-coreclr', '--nologo') -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds
    if ($publishResult.exitCode -ne 0 -or $publishResult.timedOut -or $publishResult.memoryLimitExceeded) { throw 'CoreCLR candidate publish failed.' }
    $buildResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @('build', 'tools/Harness/TypeScriptCS.Harness.csproj', '-c', 'Release', '--nologo') -WorkingDirectory $repoRoot -TimeoutSeconds $BuildTimeoutSeconds
    if ($buildResult.exitCode -ne 0 -or $buildResult.timedOut -or $buildResult.memoryLimitExceeded) { throw 'Harness build failed.' }

    $fixtureRoot = Join-Path $OutputDirectory 'fixture'
    $harness = Join-Path $repoRoot 'tools\Harness\bin\Release\net11.0\tscs-harness.exe'
    $harnessArguments = @(
        '--oracle', $oracle,
        '--candidate', (Join-Path $repoRoot 'artifacts/publish/win-x64-coreclr/tscs.dll'),
        '--candidate-dotnet',
        '--samples', '1', '--warmups', '1',
        '--output', $fixtureRoot,
        '--filter', "^$Workload$",
        '--timeout-ms', $ProcessTimeoutMs,
        '--max-runtime-ms', $MaxRuntimeMs,
        '--process-memory-limit-mib', $ProcessMemoryLimitMiB,
        '--job-memory-limit-mib', $JobMemoryLimitMiB
    )
    # Reserve runner headroom above the nested child Job budget so the Harness
    # process itself is not terminated before the child limits enforce failure.
    $runnerMemoryHeadroomMiB = 512
    $harnessProcessMemoryLimitBytes = if ($ProcessMemoryLimitMiB -gt 0) { ([int64]$ProcessMemoryLimitMiB + $runnerMemoryHeadroomMiB) * 1MB } else { 0L }
    $harnessJobMemoryLimitBytes = if ($JobMemoryLimitMiB -gt 0) { ([int64]$JobMemoryLimitMiB + $runnerMemoryHeadroomMiB) * 1MB } else { 0L }
    $fixtureResult = Invoke-HiddenProcess -FilePath $harness -Arguments $harnessArguments -WorkingDirectory $repoRoot -TimeoutSeconds $RunnerTimeoutSeconds -ProcessMemoryLimitBytes $harnessProcessMemoryLimitBytes -JobMemoryLimitBytes $harnessJobMemoryLimitBytes
    if ($fixtureResult.exitCode -ne 0 -or $fixtureResult.timedOut -or $fixtureResult.memoryLimitExceeded) { throw 'Fixture generation or output gate failed.' }

    $dll = Join-Path $repoRoot 'artifacts/publish/win-x64-coreclr/tscs.dll'
    $fixtureDirectory = Join-Path $fixtureRoot "$Workload\candidate"
    $tracePath = Join-Path $OutputDirectory "$Workload.nettrace"
    $traceArguments = [System.Collections.Generic.List[string]]::new()
    $traceArguments.Add('dotnet')
    $traceArguments.Add($dll)
    if ($Workload -eq 'version') {
        $traceArguments.Add('--version')
    }
    else {
        $traceArguments.Add('--project')
        $traceArguments.Add('.')
        $traceArguments.Add('--pretty')
        $traceArguments.Add('false')
    }
    Push-Location $fixtureDirectory
    try {
        $collectArguments = [System.Collections.Generic.List[string]]::new()
        $collectArguments.Add('collect')
        $collectArguments.Add('--profile')
        $collectArguments.Add('dotnet-sampled-thread-time')
        $collectArguments.Add('--format')
        $collectArguments.Add('Speedscope')
        $collectArguments.Add('--output')
        $collectArguments.Add($tracePath)
        $collectArguments.Add('--')
        foreach ($traceArgument in $traceArguments) { $collectArguments.Add($traceArgument) }
        $processMemoryLimitBytes = if ($ProcessMemoryLimitMiB -gt 0) { [int64]$ProcessMemoryLimitMiB * 1MB } else { 0L }
        $jobMemoryLimitBytes = if ($JobMemoryLimitMiB -gt 0) { [int64]$JobMemoryLimitMiB * 1MB } else { 0L }
        $collectResult = Invoke-HiddenProcess -FilePath $traceCommand.Source -Arguments $collectArguments.ToArray() -WorkingDirectory $fixtureDirectory -TimeoutSeconds $TraceTimeoutSeconds -ProcessMemoryLimitBytes $processMemoryLimitBytes -JobMemoryLimitBytes $jobMemoryLimitBytes
        if ($collectResult.exitCode -ne 0 -or $collectResult.timedOut -or $collectResult.memoryLimitExceeded) { throw 'dotnet-trace collection failed.' }
    }
    finally {
        Pop-Location
    }

    $reportResult = Invoke-HiddenProcess -FilePath $traceCommand.Source -Arguments @('report', $tracePath, 'topN', '--number', '30') -WorkingDirectory $repoRoot -TimeoutSeconds $TraceTimeoutSeconds -ProcessMemoryLimitBytes $processMemoryLimitBytes -JobMemoryLimitBytes $jobMemoryLimitBytes
    if ($reportResult.exitCode -ne 0 -or $reportResult.timedOut -or $reportResult.memoryLimitExceeded) { throw 'dotnet-trace report failed.' }
}
finally {
    Pop-Location
}
