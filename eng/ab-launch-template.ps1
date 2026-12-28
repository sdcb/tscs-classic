[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Root,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Fa-f]{64}$')]
    [string]$ExpectedRunnerSha256,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Fa-f]{64}$')]
    [string]$ExpectedProcessTreeJobSha256,

    [string]$ExpectedLauncherSha256 = '',
    [string]$PwshPath = '',

    # Hidden self-test seams; defaults preserve production behavior.
    [Parameter(DontShow = $true)]
    [string]$SelfTestPidPath = '',

    [Parameter(DontShow = $true)]
    [ValidateRange(0, 10000)]
    [int]$SelfTestDelayBeforePidWriteMs = 0
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Core' -or [int]$PSVersionTable.PSVersion.Major -lt 7) {
    throw 'ab-launch-template.ps1 requires PowerShell 7 or newer.'
}

$rootFull = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
if ([IO.Path]::GetPathRoot($rootFull) -eq $rootFull) {
    throw "Refusing to launch with a filesystem root: $rootFull"
}

$launcherPath = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PSCommandPath))
$launcherDirectory = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetDirectoryName($launcherPath))
if (-not [string]::Equals($launcherDirectory, $rootFull, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Launcher must be staged in the run root. Script directory '$launcherDirectory' does not equal -Root '$rootFull'."
}

$runner = Join-Path $rootFull 'runner.ps1'
$processTreeJob = Join-Path $rootFull 'process-tree-job.ps1'

function ConvertTo-NormalizedSha256([string]$Name, [string]$Value) {
    if ($Value -notmatch '^[0-9A-Fa-f]{64}$') {
        throw "$Name must be a 64-hex SHA-256."
    }
    return $Value.ToUpperInvariant()
}

function Assert-FileSha256([string]$Name, [string]$Path, [string]$Expected) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Name not found: $Path"
    }
    if ((Get-Item -LiteralPath $Path).Length -le 0) {
        throw "$Name is empty: $Path"
    }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -cne $Expected) {
        throw "$Name SHA-256 mismatch: expected $Expected, actual $actual ($Path)"
    }
    return $actual
}

function Assert-PowerShellSyntax([string]$Name, [string]$Path) {
    $tokens = $null
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count -gt 0) {
        throw "$Name has PowerShell parse errors: $($parseErrors[0].Message)"
    }
}

function Resolve-PwshPath([string]$RequestedPath) {
    $candidates = [System.Collections.Generic.List[string]]::new()
    if (-not [string]::IsNullOrWhiteSpace($RequestedPath)) {
        $candidates.Add($RequestedPath)
    }
    else {
        if (-not [string]::IsNullOrWhiteSpace($env:TSCS_AB_PWSH)) {
            $candidates.Add($env:TSCS_AB_PWSH)
        }
        $processPath = [Environment]::ProcessPath
        if (-not [string]::IsNullOrWhiteSpace($processPath)) {
            $candidates.Add($processPath)
        }
        if (-not [string]::IsNullOrWhiteSpace($PSHOME)) {
            $candidates.Add((Join-Path $PSHOME 'pwsh.exe'))
        }
        $candidates.Add('C:\Program Files\PowerShell\7\pwsh.exe')
        try {
            $command = Get-Command -Name 'pwsh.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -ne $command -and -not [string]::IsNullOrWhiteSpace($command.Source)) {
                $candidates.Add([string]$command.Source)
            }
        }
        catch {
        }
    }

    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        if (-not [IO.Path]::IsPathRooted($candidate)) { continue }
        if (-not [string]::Equals([IO.Path]::GetFileName($candidate), 'pwsh.exe', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($candidate))
        }
    }
    throw 'PowerShell 7 pwsh.exe was not found; pass -PwshPath or set TSCS_AB_PWSH.'
}

function Write-Utf8FileAtomic([string]$Path, [string]$Text) {
    $temporaryPath = $Path + '.tmp'
    try {
        [IO.File]::WriteAllText($temporaryPath, $Text, [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($temporaryPath, $Path)
    }
    finally {
        if (Test-Path -LiteralPath $temporaryPath) {
            try { Remove-Item -LiteralPath $temporaryPath -Force -ErrorAction SilentlyContinue } catch { }
        }
    }
}

$expectedRunner = ConvertTo-NormalizedSha256 'ExpectedRunnerSha256' $ExpectedRunnerSha256
$expectedProcessTreeJob = ConvertTo-NormalizedSha256 'ExpectedProcessTreeJobSha256' $ExpectedProcessTreeJobSha256
if ($PSBoundParameters.ContainsKey('ExpectedLauncherSha256')) {
    $expectedLauncher = ConvertTo-NormalizedSha256 'ExpectedLauncherSha256' $ExpectedLauncherSha256
}
else {
    $expectedLauncher = ''
}

[void](Assert-FileSha256 'Detached runner' $runner $expectedRunner)
[void](Assert-FileSha256 'Process-tree helper' $processTreeJob $expectedProcessTreeJob)
$launcherSha256 = (Get-FileHash -LiteralPath $launcherPath -Algorithm SHA256).Hash.ToUpperInvariant()
if ($expectedLauncher.Length -gt 0 -and $launcherSha256 -cne $expectedLauncher) {
    throw "Launcher SHA-256 mismatch: expected $expectedLauncher, actual $launcherSha256 ($launcherPath)"
}

$runnerText = Get-Content -Raw -LiteralPath $runner -Encoding UTF8
if ($runnerText -match '__[A-Z0-9_]+__') {
    throw "Detached runner still contains unreplaced placeholder token(s): $runner"
}
Assert-PowerShellSyntax 'Detached runner' $runner
Assert-PowerShellSyntax 'Process-tree helper' $processTreeJob
Assert-PowerShellSyntax 'Launcher' $launcherPath

$embeddedRootPattern = '(?m)^\s*\[string\]\$Root\s*=\s*''([^'']*)''\s*,?\s*$'
$embeddedRootMatch = [regex]::Match($runnerText, $embeddedRootPattern)
if (-not $embeddedRootMatch.Success) {
    throw "Detached runner does not declare a single-quoted default Root parameter: $runner"
}
$embeddedRootRaw = $embeddedRootMatch.Groups[1].Value
try {
    $embeddedRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($embeddedRootRaw))
}
catch {
    throw "Detached runner has an invalid embedded Root: $embeddedRootRaw"
}
if (-not [string]::Equals($embeddedRoot, $rootFull, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing stale/archived runner: embedded Root '$embeddedRoot' does not match launch root '$rootFull'."
}

if ($runnerText -notmatch '\$requiredSamples\s*=\s*31\b' -or $runnerText -notmatch '\$requiredWarmups\s*=\s*9\b') {
    throw 'Detached runner does not declare the required 31 samples and 9 warmups.'
}
$warmupArgumentLiteral = "'--warmups', [string]" + '$' + 'requiredWarmups'
$sampleArgumentLiteral = "'--samples', [string]" + '$' + 'requiredSamples'
if ($runnerText -match "'--samples',\s*'15'" -or $runnerText -match "'--warmups',\s*'7'" -or $runnerText.IndexOf($warmupArgumentLiteral, [StringComparison]::Ordinal) -lt 0 -or $runnerText.IndexOf($sampleArgumentLiteral, [StringComparison]::Ordinal) -lt 0) {
    throw 'Detached runner does not use the required 9/31 Harness arguments.'
}
if ($runnerText.IndexOf("'^(version|medium|declarations|huge-file)$'", [StringComparison]::Ordinal) -lt 0) {
    throw 'Detached runner workload filter/order is missing.'
}
$orderedGroupTokens = @('1c3fd91-forward', '1c3fd91-reverse', 'd6-forward', 'd6-reverse', '74-forward', '74-reverse', 'v040-forward', 'v040-reverse')
$searchOffset = 0
foreach ($groupToken in $orderedGroupTokens) {
    $token = "'" + $groupToken + "'"
    $foundAt = $runnerText.IndexOf($token, $searchOffset, [StringComparison]::Ordinal)
    if ($foundAt -lt 0) {
        throw "Detached runner is missing the ordered group '$groupToken'."
    }
    $searchOffset = $foundAt + $token.Length
}

$helperText = Get-Content -Raw -LiteralPath $processTreeJob -Encoding UTF8
if ($helperText -notmatch 'CreateNoWindow\s*=\s*\$true') {
    throw 'process-tree-job.ps1 does not explicitly set CreateNoWindow = $true.'
}
if ($helperText -notmatch 'function\s+Stop-ProcessTreeBounded' -or $helperText -notmatch 'function\s+Invoke-HiddenProcess' -or $helperText -notmatch 'TerminateJobObject') {
    throw 'process-tree-job.ps1 does not expose the required whole-tree Job cleanup implementation.'
}
. $processTreeJob
foreach ($requiredFunction in @('Stop-ProcessTreeBounded', 'Invoke-HiddenProcess')) {
    if ($null -eq (Get-Command -Name $requiredFunction -CommandType Function -ErrorAction SilentlyContinue)) {
        throw "process-tree-job.ps1 did not define $requiredFunction."
    }
}

foreach ($staleName in @('status.json', 'run.log', 'runner.pid', 'runner.pid.tmp', 'residual-check.txt')) {
    $stalePath = Join-Path $rootFull $staleName
    if (Test-Path -LiteralPath $stalePath) {
        throw "Refusing to launch into a non-fresh root (found $staleName): $rootFull"
    }
}
$reportRoot = Join-Path $rootFull 'report'
if (Test-Path -LiteralPath $reportRoot) {
    if (@(Get-ChildItem -LiteralPath $reportRoot -Force).Count -gt 0) {
        throw "Refusing to launch into a root with existing report data: $reportRoot"
    }
}

# The detached runner is created with CreateNoWindow=true and private redirected stdio.
# Clear HANDLE_FLAG_INHERIT on the launcher's own standard handles before Process.Start so
# .NET's inheritance path cannot leak the SSH/parent stdout or stderr pipes into the
# detached grandchild. The runner persists its state only through status.json/run.log.
if (-not ('TypeScriptCS.Ab.HandleInheritance' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace TypeScriptCS.Ab
{
    public static class HandleInheritance
    {
        private const uint HandleFlagInherit = 1;
        private static readonly int[] StandardHandleIds = new[] { -10, -11, -12 };

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetHandleInformation(IntPtr hObject, out uint lpdwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        public static bool[] ClearStandardHandleInheritance()
        {
            bool[] cleared = new bool[StandardHandleIds.Length];
            for (int index = 0; index < StandardHandleIds.Length; index++)
            {
                IntPtr handle = GetStdHandle(StandardHandleIds[index]);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                {
                    continue;
                }

                uint flags;
                if (GetHandleInformation(handle, out flags) && (flags & HandleFlagInherit) != 0)
                {
                    if (SetHandleInformation(handle, HandleFlagInherit, 0))
                    {
                        cleared[index] = true;
                    }
                }
            }
            return cleared;
        }

        public static void RestoreStandardHandleInheritance(bool[] cleared)
        {
            if (cleared == null)
            {
                return;
            }
            for (int index = 0; index < StandardHandleIds.Length && index < cleared.Length; index++)
            {
                if (!cleared[index])
                {
                    continue;
                }
                IntPtr handle = GetStdHandle(StandardHandleIds[index]);
                if (handle != IntPtr.Zero && handle != new IntPtr(-1))
                {
                    SetHandleInformation(handle, HandleFlagInherit, HandleFlagInherit);
                }
            }
        }
    }
}
'@
}

function Get-DescendantProcessRecords {
    param(
        [int]$RootProcessId,
        [DateTime]$NotBeforeUtc,
        [int[]]$KnownProcessIds = @()
    )
    $allProcesses = @(Get-CimInstance -ClassName Win32_Process -ErrorAction Stop)
    if ($allProcesses.Count -eq 0) {
        throw 'Win32_Process query returned no processes.'
    }
    $byParent = @{}
    foreach ($processRecord in $allProcesses) {
        $processId = [int]$processRecord.ProcessId
        if ($processId -eq $RootProcessId) { continue }
        $parentId = [int]$processRecord.ParentProcessId
        if (-not $byParent.ContainsKey($parentId)) {
            $byParent[$parentId] = [System.Collections.Generic.List[object]]::new()
        }
        [void]$byParent[$parentId].Add($processRecord)
    }

    $queue = [System.Collections.Generic.Queue[object]]::new()
    $seen = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($seedId in @($RootProcessId) + @($KnownProcessIds)) {
        $normalizedSeed = [int]$seedId
        if ($normalizedSeed -gt 0 -and $seen.Add($normalizedSeed)) {
            $queue.Enqueue([pscustomobject]@{ Id = $normalizedSeed; Depth = 0 })
        }
    }

    $descendants = [System.Collections.Generic.List[object]]::new()
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        $currentId = [int]$current.Id
        if (-not $byParent.ContainsKey($currentId)) { continue }
        foreach ($childRecord in $byParent[$currentId]) {
            $childId = [int]$childRecord.ProcessId
            if (-not $seen.Add($childId)) { continue }
            $createdUtc = $null
            try {
                if ($null -ne $childRecord.CreationDate) {
                    $createdUtc = ([DateTime]$childRecord.CreationDate).ToUniversalTime()
                }
            }
            catch {
                $createdUtc = $null
            }
            if ($null -ne $createdUtc -and $createdUtc -lt $NotBeforeUtc.AddSeconds(-2)) {
                continue
            }
            $depth = [int]$current.Depth + 1
            $descendants.Add([pscustomobject]@{
                ProcessId = $childId
                ParentProcessId = $currentId
                Depth = $depth
                CreationUtc = $createdUtc
                Name = [string]$childRecord.Name
            })
            $queue.Enqueue([pscustomobject]@{ Id = $childId; Depth = $depth })
        }
    }
    return $descendants.ToArray()
}

function Stop-ProcessByIdentityBounded {
    param(
        [int]$ProcessId,
        $CreationUtc,
        [ValidateRange(100, 10000)]
        [int]$TimeoutMs = 2000
    )
    $candidate = $null
    try {
        $candidate = [Diagnostics.Process]::GetProcessById($ProcessId)
    }
    catch [System.ArgumentException] {
        return $true
    }
    catch {
        return $false
    }
    try {
        if ($candidate.HasExited) { return $true }
        if ($null -ne $CreationUtc) {
            try {
                $expectedCreation = ([DateTime]$CreationUtc).ToUniversalTime()
                $actualCreation = $candidate.StartTime.ToUniversalTime()
                if ([Math]::Abs(($actualCreation - $expectedCreation).TotalSeconds) -gt 2.0) {
                    # The original process is gone and this PID was reused.
                    return $true
                }
            }
            catch {
            }
        }
        $candidate.Kill()
        if ($candidate.WaitForExit($TimeoutMs)) { return $true }
        try { $candidate.Kill() } catch { }
        return [bool]$candidate.WaitForExit($TimeoutMs)
    }
    catch {
        try {
            return [bool]$candidate.HasExited
        }
        catch {
            return $false
        }
    }
    finally {
        try { $candidate.Dispose() } catch { }
    }
}

function Stop-LaunchedTreeFallback {
    param(
        [int]$RootProcessId,
        [DateTime]$NotBeforeUtc,
        [AllowNull()][Diagnostics.Process]$RootProcess = $null
    )
    $stopped = [System.Collections.Generic.List[int]]::new()
    $errors = [System.Collections.Generic.List[string]]::new()
    if ($RootProcessId -le 0) {
        return [pscustomobject]@{ Stopped = @(); Errors = @() }
    }

    # Stop the exact root handle first (never by reused PID), then recursively
    # collect live descendants through Win32_Process ParentProcessId links.
    if ($null -ne $RootProcess) {
        try {
            $RootProcess.Refresh()
            if (-not $RootProcess.HasExited) {
                $RootProcess.Kill()
                if (-not $RootProcess.WaitForExit(2000)) {
                    try { $RootProcess.Kill() } catch { }
                    [void]$RootProcess.WaitForExit(2000)
                }
                if ($RootProcess.HasExited) {
                    [void]$stopped.Add($RootProcessId)
                }
                else {
                    $errors.Add("root PID $RootProcessId remained alive after bounded force termination")
                }
            }
        }
        catch {
            $rootStillAlive = $false
            try {
                $RootProcess.Refresh()
                $rootStillAlive = -not $RootProcess.HasExited
            }
            catch {
            }
            if ($rootStillAlive) {
                $errors.Add("root PID $RootProcessId cleanup error: $($_.Exception.Message)")
            }
        }
    }

    $knownProcessIds = [System.Collections.Generic.List[int]]::new()
    for ($round = 0; $round -lt 6; $round++) {
        $records = @()
        try {
            $records = @(Get-DescendantProcessRecords -RootProcessId $RootProcessId -NotBeforeUtc $NotBeforeUtc -KnownProcessIds @($knownProcessIds.ToArray()))
        }
        catch {
            $errors.Add("Win32_Process descendant scan failed: $($_.Exception.Message)")
            break
        }
        if ($records.Count -eq 0) { break }
        foreach ($record in $records) {
            if (-not $knownProcessIds.Contains([int]$record.ProcessId)) {
                [void]$knownProcessIds.Add([int]$record.ProcessId)
            }
        }
        $orderedRecords = @($records | Sort-Object Depth -Descending)
        foreach ($record in $orderedRecords) {
            if (Stop-ProcessByIdentityBounded -ProcessId ([int]$record.ProcessId) -CreationUtc $record.CreationUtc) {
                if (-not $stopped.Contains([int]$record.ProcessId)) {
                    [void]$stopped.Add([int]$record.ProcessId)
                }
            }
            else {
                $errors.Add("failed to force-terminate descendant PID $($record.ProcessId) ($($record.Name))")
            }
        }
        Start-Sleep -Milliseconds 100
    }

    try {
        $remaining = @(Get-DescendantProcessRecords -RootProcessId $RootProcessId -NotBeforeUtc $NotBeforeUtc -KnownProcessIds @($knownProcessIds.ToArray()))
        if ($remaining.Count -gt 0) {
            $remainingIds = @($remaining | ForEach-Object { [string]$_.ProcessId }) -join ','
            $errors.Add("descendant process(es) remain after cleanup: $remainingIds")
        }
    }
    catch {
        $errors.Add("final Win32_Process descendant scan failed: $($_.Exception.Message)")
    }

    return [pscustomobject]@{
        Stopped = @($stopped.ToArray())
        Errors = @($errors.ToArray())
    }
}

$pwsh = Resolve-PwshPath $PwshPath
$launchUtc = [DateTimeOffset]::UtcNow
$launchStartedAt = $launchUtc.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
$startInfo = [Diagnostics.ProcessStartInfo]::new()
$startInfo.FileName = $pwsh
$startInfo.WorkingDirectory = $rootFull
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.RedirectStandardInput = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
foreach ($argument in @(
    '-NoProfile',
    '-NonInteractive',
    '-ExecutionPolicy',
    'Bypass',
    '-File',
    $runner,
    '-Root',
    $rootFull,
    '-ExpectedRunnerSha256',
    $expectedRunner,
    '-ExpectedProcessTreeJobSha256',
    $expectedProcessTreeJob
)) {
    [void]$startInfo.ArgumentList.Add($argument)
}

$process = [Diagnostics.Process]::new()
$process.StartInfo = $startInfo
$started = $false
$launchedPid = 0
try {
    $clearedInheritance = [TypeScriptCS.Ab.HandleInheritance]::ClearStandardHandleInheritance()
    try {
        $started = $process.Start()
    }
    finally {
        [TypeScriptCS.Ab.HandleInheritance]::RestoreStandardHandleInheritance($clearedInheritance)
    }
    if (-not $started -or $process.Id -le 0) {
        throw "Failed to launch detached runner from '$pwsh'."
    }
    $launchedPid = [int]$process.Id
    try { $process.StandardInput.Close() } catch { }

    if ($SelfTestDelayBeforePidWriteMs -gt 0) {
        Start-Sleep -Milliseconds $SelfTestDelayBeforePidWriteMs
    }
    $pidPath = if ([string]::IsNullOrWhiteSpace($SelfTestPidPath)) {
        Join-Path $rootFull 'runner.pid'
    }
    else {
        [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SelfTestPidPath))
    }
    $pidPayload = [ordered]@{
        schemaVersion = 1
        ProcessId = $launchedPid
        ReturnValue = 0
        pid = $launchedPid
        runnerSha256 = $expectedRunner
        processTreeJobSha256 = $expectedProcessTreeJob
        launcherSha256 = $launcherSha256
        launcherPath = $launcherPath
        startedAtUtc = $launchStartedAt
        createNoWindow = $true
        detached = $true
    }
    $pidJson = $pidPayload | ConvertTo-Json -Depth 6
    Write-Utf8FileAtomic $pidPath $pidJson

    Write-Output $launchedPid
    try { $process.Dispose() } catch { }
}
catch {
    $launchFailure = $_.Exception.Message
    $cleanupNotes = [System.Collections.Generic.List[string]]::new()
    if ($started -and $launchedPid -gt 0) {
        try {
            [void](Stop-ProcessTreeBounded -Process $process -Job $null -TimeoutMs 5000)
        }
        catch {
            $cleanupNotes.Add("helper cleanup error: $($_.Exception.Message)")
        }
        try {
            $fallbackResult = Stop-LaunchedTreeFallback -RootProcessId $launchedPid -NotBeforeUtc $launchUtc.UtcDateTime -RootProcess $process
            foreach ($cleanupError in @($fallbackResult.Errors)) {
                $cleanupNotes.Add([string]$cleanupError)
            }
        }
        catch {
            $cleanupNotes.Add("descendant fallback cleanup error: $($_.Exception.Message)")
        }
    }
    if ($null -ne $process) {
        try { $process.Dispose() } catch { $cleanupNotes.Add("process dispose error: $($_.Exception.Message)") }
    }
    $cleanupSuffix = if ($cleanupNotes.Count -gt 0) {
        '; cleanup notes: ' + ($cleanupNotes -join '; ')
    }
    else {
        '; launched tree cleanup completed'
    }
    throw "Failed to launch detached runner: $launchFailure$cleanupSuffix"
}

