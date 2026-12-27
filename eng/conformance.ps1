[CmdletBinding()]
param(
    [ValidateSet('run', 'inventory', 'selfcheck')]
    [string]$Mode = 'run',
    [string]$Manifest = (Join-Path $PSScriptRoot '..\benchmarks\conformance\manifest.json'),
    [string]$Upstream = '',
    [string]$LockFile = (Join-Path $PSScriptRoot '..\upstream.lock.json'),
    [string]$Oracle = (Join-Path $PSScriptRoot '..\artifacts\tools\tsgo.exe'),
    [string]$Candidate = (Join-Path $PSScriptRoot '..\src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\conformance\latest'),
    [string]$Baseline = (Join-Path $PSScriptRoot '..\benchmarks\conformance\wave1-baseline.json'),
    [string]$GateBaseline = (Join-Path $PSScriptRoot '..\benchmarks\conformance\wave6-baseline.json'),
    [string]$Filter = '',
    [int]$TimeoutMs = 15000,
    # Generous outer bound for full curated/held-out gates; override for longer exploratory runs.
    [ValidateRange(1, 86400)]
    [int]$RunnerTimeoutSeconds = 7200,
    [switch]$NoBuild,
    [switch]$FailOnFailure,
    [switch]$Gate
)

# Exit codes: 0 success/gate pass; 1 gate violation or -FailOnFailure; 2 usage, setup, build, or baseline error; 3 unexpected runner failure.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'process-tree-job.ps1')
if (Test-Path variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'typescript-go-path.ps1')
$toolProject = Join-Path $repoRoot 'tools\Conformance\TypeScriptCS.Conformance.csproj'
$toolExe = Join-Path $repoRoot 'tools\Conformance\bin\Release\net11.0\tscs-conformance.exe'
$exitCode = 0

function Get-RequiredGitHead([string]$Path, [string]$Label) {
    $output = & git -C $Path rev-parse HEAD 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $output) {
        throw "Unable to read $Label commit from git checkout: $Path"
    }

    return ([string]($output | Select-Object -First 1)).Trim()
}

function Assert-GitClean([string]$Path, [string]$Label) {
    if (-not (Test-Path -LiteralPath (Join-Path $Path '.git'))) {
        throw "$Label is not a Git checkout: $Path"
    }

    $status = & git -C $Path status --porcelain --untracked-files=normal 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw "Unable to inspect $Label worktree status: $Path"
    }

    if ($status) {
        throw "$Label worktree is dirty; pinned-input evidence requires a clean tree: $Path"
    }
}

try {
    if ($Mode -ne 'run' -and $Gate) {
        throw '-Gate is only valid with -Mode run.'
    }

    if ($PSBoundParameters.ContainsKey('GateBaseline') -and -not $Gate) {
        throw '-GateBaseline requires -Gate.'
    }

    if (-not $NoBuild) {
        $toolBuildTimeout = [Math]::Min($RunnerTimeoutSeconds, 600)
        $toolBuild = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
            'build', $toolProject, '-c', 'Release', '--nologo'
        ) -WorkingDirectory $repoRoot -TimeoutSeconds $toolBuildTimeout
        if ($toolBuild.timedOut) { throw "Conformance runner build timed out after $toolBuildTimeout seconds." }
        if ($toolBuild.exitCode -ne 0) { throw 'Conformance runner build failed.' }
    }
    elseif (-not (Test-Path -LiteralPath $toolExe -PathType Leaf)) {
        throw "Conformance runner executable not built: $toolExe"
    }

    if ($Mode -eq 'selfcheck') {
        $selfcheckTimeout = [Math]::Min($RunnerTimeoutSeconds, 300)
        $selfcheck = Invoke-HiddenProcess -FilePath $toolExe -Arguments @('selfcheck') -WorkingDirectory $repoRoot -TimeoutSeconds $selfcheckTimeout
        if ($selfcheck.timedOut) {
            [Console]::Error.WriteLine("error: conformance selfcheck timed out after $selfcheckTimeout seconds.")
            $exitCode = 3
        }
        else {
            $exitCode = [int]$selfcheck.exitCode
        }
    }
    else {
        $Manifest = [IO.Path]::GetFullPath($Manifest)
        $Upstream = Resolve-TypeScriptGoRoot -RepoRoot $repoRoot -ConfiguredPath $Upstream
        $LockFile = [IO.Path]::GetFullPath($LockFile)
        $Oracle = [IO.Path]::GetFullPath($Oracle)
        $Candidate = [IO.Path]::GetFullPath($Candidate)
        $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
        if ($Baseline) {
            $Baseline = [IO.Path]::GetFullPath($Baseline)
        }
        if ($Gate) {
            $GateBaseline = [IO.Path]::GetFullPath($GateBaseline)
        }

        if (-not (Test-Path -LiteralPath $Upstream -PathType Container)) {
            throw "Pinned typescript-go checkout not found: $Upstream. Run ./eng/bootstrap-oracle.ps1 first."
        }

        if (-not (Test-Path -LiteralPath $LockFile -PathType Leaf)) {
            throw "Upstream lock file not found: $LockFile"
        }

        Assert-GitClean $repoRoot 'Repository'

        $lock = Get-Content -LiteralPath $LockFile -Raw | ConvertFrom-Json
        $expectedUpstream = [string]$lock.upstream.commit
        $expectedTypeScript = [string]$lock.upstream.submodule.commit
        $submodulePath = if ($lock.upstream.submodule.path) { [string]$lock.upstream.submodule.path } else { '_submodules/TypeScript' }
        $typeScriptRoot = [IO.Path]::GetFullPath((Join-Path $Upstream $submodulePath))

        $actualUpstream = Get-RequiredGitHead $Upstream 'typescript-go'
        if ($actualUpstream -ne $expectedUpstream) {
            throw "typescript-go checkout is $actualUpstream; upstream.lock.json requires $expectedUpstream."
        }
        Assert-GitClean $Upstream 'typescript-go'

        if (-not (Test-Path -LiteralPath $typeScriptRoot -PathType Container)) {
            throw "Pinned TypeScript submodule checkout not found: $typeScriptRoot. Initialize the submodule first."
        }

        $actualTypeScript = Get-RequiredGitHead $typeScriptRoot 'TypeScript submodule'
        if ($actualTypeScript -ne $expectedTypeScript) {
            throw "TypeScript submodule checkout is $actualTypeScript; upstream.lock.json requires $expectedTypeScript."
        }
        Assert-GitClean $typeScriptRoot 'TypeScript submodule'

        $arguments = [System.Collections.Generic.List[string]]::new()
        $arguments.Add($Mode)
        $arguments.Add('--manifest')
        $arguments.Add($Manifest)
        $arguments.Add('--upstream')
        $arguments.Add($Upstream)
        $arguments.Add('--lock')
        $arguments.Add($LockFile)
        $arguments.Add('--output')
        $arguments.Add($OutputDirectory)

        if ($Mode -eq 'run') {
            if (-not (Test-Path -LiteralPath $Oracle -PathType Leaf)) {
                throw "Oracle executable not found: $Oracle. Run ./eng/bootstrap-oracle.ps1 first."
            }

            $defaultCandidate = [IO.Path]::GetFullPath((Join-Path $repoRoot 'src\TypeScriptCS.Cli\bin\Release\net11.0\tscs.exe'))
            if ($Candidate -eq $defaultCandidate) {
                if ($NoBuild) {
                    if (-not (Test-Path -LiteralPath $Candidate -PathType Leaf)) {
                        throw "Candidate executable not found: $Candidate. Build the Release CLI or omit -NoBuild."
                    }
                }
                else {
                    $candidateBuildTimeout = [Math]::Min($RunnerTimeoutSeconds, 600)
                    $candidateBuild = Invoke-HiddenProcess -FilePath 'dotnet' -Arguments @(
                        'build', (Join-Path $repoRoot 'src\TypeScriptCS.Cli\TypeScriptCS.Cli.csproj'),
                        '-c', 'Release', '--nologo'
                    ) -WorkingDirectory $repoRoot -TimeoutSeconds $candidateBuildTimeout
                    if ($candidateBuild.timedOut) { throw "Release CLI candidate build timed out after $candidateBuildTimeout seconds." }
                    if ($candidateBuild.exitCode -ne 0) { throw 'Release CLI candidate build failed.' }
                }
            }
            elseif (-not (Test-Path -LiteralPath $Candidate -PathType Leaf)) {
                throw "Candidate executable not found: $Candidate"
            }

            $arguments.Add('--oracle')
            $arguments.Add($Oracle)
            $arguments.Add('--candidate')
            $arguments.Add($Candidate)
            $arguments.Add('--timeout-ms')
            $arguments.Add([string]$TimeoutMs)
            if ($Filter) {
                $arguments.Add('--filter')
                $arguments.Add($Filter)
            }
            if ($Baseline) {
                $arguments.Add('--baseline')
                $arguments.Add($Baseline)
            }
            else {
                $arguments.Add('--no-baseline')
            }
            if ($FailOnFailure) {
                $arguments.Add('--fail-on-failure')
            }
            if ($Gate) {
                if (-not (Test-Path -LiteralPath $GateBaseline -PathType Leaf)) {
                    throw "Pinned gate baseline not found: $GateBaseline"
                }

                $arguments.Add('--gate')
                $arguments.Add('--gate-baseline')
                $arguments.Add($GateBaseline)
            }
        }

        $runner = Invoke-HiddenProcess -FilePath $toolExe -Arguments $arguments.ToArray() -WorkingDirectory $repoRoot -TimeoutSeconds $RunnerTimeoutSeconds
        if ($runner.timedOut) {
            [Console]::Error.WriteLine("error: conformance runner timed out after $RunnerTimeoutSeconds seconds.")
            $exitCode = 3
        }
        else {
            $exitCode = [int]$runner.exitCode
        }
    }
}
catch {
    [Console]::Error.WriteLine("error: $($_.Exception.Message)")
    $exitCode = 2
}

if ($exitCode -notin 0, 1, 2, 3) {
    [Console]::Error.WriteLine("error: conformance runner exited unexpectedly with code $exitCode.")
    $exitCode = 3
}

exit $exitCode
