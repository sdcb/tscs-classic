[CmdletBinding()]
param(
    [switch]$PublishAot,
    [ValidateRange(1, 86400)]
    [int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')
Push-Location $repoRoot
try {
    $testResult = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
        'test', 'TypeScriptCS.slnx', '-c', 'Release', '--blame-hang-timeout', '30s'
    ) -WorkingDirectory $repoRoot -TimeoutSeconds $TimeoutSeconds
    if ($testResult.timedOut) { throw "Tests timed out after $TimeoutSeconds seconds." }
    if ($testResult.exitCode -ne 0) { throw 'Tests failed' }

    $selfcheckTimeout = [Math]::Min($TimeoutSeconds, 300)
    $selfcheck = Invoke-HiddenProcess -FilePath (Join-Path $repoRoot 'tools\Conformance\bin\Release\net11.0\tscs-conformance.exe') -Arguments @('selfcheck') -WorkingDirectory $repoRoot -TimeoutSeconds $selfcheckTimeout
    if ($selfcheck.timedOut) { throw "Conformance runner self-check timed out after $selfcheckTimeout seconds." }
    if ($selfcheck.exitCode -ne 0) { throw 'Conformance runner self-checks failed' }

    if ($PublishAot) {
        $publishTimeout = [Math]::Min($TimeoutSeconds, 600)
        $publish = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
            'publish', 'src\TypeScriptCS.Cli\TypeScriptCS.Cli.csproj', '-c', 'Release',
            '-r', 'win-x64', '-p:PublishAot=true', '--self-contained', 'true',
            '-o', 'artifacts\publish\win-x64-aot'
        ) -WorkingDirectory $repoRoot -TimeoutSeconds $publishTimeout
        if ($publish.timedOut) { throw "Native AOT publish timed out after $publishTimeout seconds." }
        if ($publish.exitCode -ne 0) { throw 'Native AOT publish failed' }

        $probeTimeout = [Math]::Min($TimeoutSeconds, 30)
        $probe = Invoke-HiddenProcess -FilePath (Join-Path $repoRoot 'artifacts\publish\win-x64-aot\tscs.exe') -Arguments @('--version') -WorkingDirectory $repoRoot -TimeoutSeconds $probeTimeout -CaptureOutput
        if ($probe.timedOut) { throw "Published executable smoke check timed out after $probeTimeout seconds." }
        if ($probe.exitCode -ne 0) { throw 'Published executable failed its smoke check' }
        if (-not [string]::IsNullOrEmpty($probe.stdout)) { Write-Output $probe.stdout.TrimEnd() }
    }
}
finally {
    Pop-Location
}
