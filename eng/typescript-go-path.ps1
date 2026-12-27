# Shared resolver for the pinned typescript-go checkout used by engineering scripts.
# Precedence: explicit CLI path, TSCS_TYPESCRIPT_GO_ROOT, the official local
# checkout when present, then the repository-local bootstrap fallback. Relative
# configured paths resolve from RepoRoot instead of the caller's working directory.
function Resolve-TypeScriptGoRoot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [string]$ConfiguredPath = '',
        [string]$OfficialPath = 'C:\Users\sdfly\source\repos\typescript-go'
    )

    $repoFull = [IO.Path]::GetFullPath($RepoRoot)
    if (-not [string]::IsNullOrWhiteSpace($ConfiguredPath)) {
        $candidate = $ConfiguredPath.Trim()
    }
    else {
        $environmentOverride = [Environment]::GetEnvironmentVariable('TSCS_TYPESCRIPT_GO_ROOT', 'Process')
        if (-not [string]::IsNullOrWhiteSpace($environmentOverride)) {
            $candidate = $environmentOverride.Trim()
        }
        elseif (Test-Path -LiteralPath $OfficialPath -PathType Container) {
            $candidate = $OfficialPath
        }
        else {
            $candidate = Join-Path (Join-Path $repoFull '.reference') 'typescript-go'
        }
    }

    if (-not [IO.Path]::IsPathRooted($candidate)) {
        $candidate = Join-Path $repoFull $candidate
    }

    return [IO.Path]::GetFullPath($candidate)
}
