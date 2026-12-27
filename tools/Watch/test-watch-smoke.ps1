$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\eng\process-tree-job.ps1')
$dll = Join-Path $PSScriptRoot 'bin\Release\net11.0\tscs-watch.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw "Build tools/Watch first: missing $dll" }
$root = Join-Path $env:TEMP ('tscs-watch-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$project = Join-Path $root 'project'
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force -Path (Join-Path $project 'src'), $logs | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
$nl = [Environment]::NewLine

function Read-SharedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    try {
        $reader = [IO.StreamReader]::new($stream)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Test-FilePattern([string]$Path, [string]$Pattern) {
    return (Read-SharedText $Path) -match $Pattern
}

function Wait-Marker([string]$Path, [string]$Pattern, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $text = Read-SharedText $Path
        if ($text -match $Pattern) { return $text }
        Start-Sleep -Milliseconds 50
    }
    throw "Timed out waiting for '$Pattern' in $Path"
}

function Wait-Pattern([string]$Path, [string]$Pattern, [int]$MinimumCount = 1, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $text = Read-SharedText $Path
        if ([regex]::Matches($text, $Pattern).Count -ge $MinimumCount) { return $text }
        Start-Sleep -Milliseconds 50
    }
    throw "Timed out waiting for $MinimumCount occurrence(s) of '$Pattern' in $Path"
}

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Write-SharedUtf8([string]$Path, [string]$Content) {
    $bytes = $utf8.GetBytes($Content)
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::Write, $share)
    try {
        $stream.SetLength(0)
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush($true)
    }
    finally { $stream.Dispose() }
}

function Start-Watch([string]$ProjectPath, [string[]]$WatchArguments, [string]$Name) {
    $outFile = Join-Path $logs ($Name + '.stdout.txt')
    $errFile = Join-Path $logs ($Name + '.stderr.txt')
    $arguments = @($dll, $ProjectPath) + $WatchArguments
    $process = Start-Process -FilePath 'dotnet' -ArgumentList $arguments -RedirectStandardOutput $outFile -RedirectStandardError $errFile -WindowStyle Hidden -PassThru
    $job = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($process)
    return [pscustomobject]@{
        Process = $process
        Job = $job
        OutFile = $outFile
        ErrFile = $errFile
    }
}

function Stop-Watch($Watch) {
    if ($null -eq $Watch) { return }
    [void](Stop-ProcessTreeBounded -Process $Watch.Process -Job $Watch.Job -TimeoutMs 5000)
    $Watch.Job = $null
}

function Wait-WatchExit($Watch, [int]$TimeoutMs = 15000) {
    if (-not $Watch.Process.WaitForExit($TimeoutMs)) {
        throw "watch process did not exit within $TimeoutMs ms"
    }
}

function Assert-NoStderr($Watch) {
    $stderr = [IO.File]::ReadAllText($Watch.ErrFile)
    if ($stderr.Trim().Length -ne 0) {
        throw "unexpected watch stderr: $stderr"
    }
}

try {
    # Core source/config lifecycle: modify, fix, create, delete, rename, config.
    [IO.File]::WriteAllText((Join-Path $project 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $a = Join-Path $project 'src\a.ts'
    [IO.File]::WriteAllText($a, 'export const x: number = 1;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $project 'src\loose.ts'), 'export function f(x) { return x; }' + $nl, $utf8)

    $mainWatch = $null
    try {
        $mainWatch = Start-Watch $project @('--idle-exit-ms', '450', '--debounce-ms', '80') 'main'
        $null = Wait-Marker $mainWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText($a, 'export const x: number = "bad";' + $nl, $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        [IO.File]::WriteAllText($a, 'export const x: number = 2;' + $nl, $utf8)
        $null = Wait-Pattern $mainWatch.OutFile 'exit=0 diagnostics=0 ===' 2
        $newFile = Join-Path $project 'src\newfile.ts'
        [IO.File]::WriteAllText($newFile, 'export const y: string = 1;' + $nl, $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/newfile\.ts\(1,14\): error TS2322:'
        [IO.File]::Delete($newFile)
        $null = Wait-Pattern $mainWatch.OutFile 'exit=0 diagnostics=0 ===' 3
        $beforeRename = [regex]::Matches((Read-SharedText $mainWatch.OutFile), '=== snapshot (\d+) reason=').Count
        [IO.File]::Move($a, (Join-Path $project 'src\b.ts'))
        $null = Wait-Pattern $mainWatch.OutFile '=== snapshot (\d+) reason=' ($beforeRename + 1)
        [IO.File]::WriteAllText((Join-Path $project 'tsconfig.json'), '{"compilerOptions":{"strict":true,"noEmit":true},"include":["src"]}', $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/loose\.ts\(1,19\): error TS7006:'
        Wait-WatchExit $mainWatch 15000
        $stdout = [IO.File]::ReadAllText($mainWatch.OutFile)
        Assert-NoStderr $mainWatch
        Assert-True ($mainWatch.Process.ExitCode -eq 2) "main watch exit code $($mainWatch.Process.ExitCode)"
        Assert-True ($stdout -match '=== watch stopped snapshots=(\d+) ===') 'missing watch stopped marker'
        Assert-True ($stdout -match "src/a\.ts\(1,14\): error TS2322: Type 'string' is not assignable to type 'number'") 'missing initial error diagnostic'
        Assert-True ($stdout -match 'src/loose\.ts\(1,19\): error TS7006:') 'missing config-triggered strict diagnostic'
    }
    finally {
        Stop-Watch $mainWatch
        if ($null -ne $mainWatch) { $mainWatch.Process.Dispose() }
    }

    # --idle-exit-ms 0 disables idle exit.
    $idleZeroWatch = $null
    try {
        $idleZeroWatch = Start-Watch $project @('--idle-exit-ms', '0', '--debounce-ms', '30') 'idle-zero'
        $null = Wait-Marker $idleZeroWatch.OutFile '=== snapshot 1 reason=initial' 5000
        Start-Sleep -Milliseconds 350
        Assert-True (-not $idleZeroWatch.Process.HasExited) 'idle-exit-ms 0 exited unexpectedly'
    }
    finally {
        Stop-Watch $idleZeroWatch
        if ($null -ne $idleZeroWatch) { $idleZeroWatch.Process.Dispose() }
    }

    # Resolved dependency outside the project directory.
    $externalBase = Join-Path $root 'external'
    $externalProject = Join-Path $externalBase 'project'
    $externalShared = Join-Path $externalBase 'shared'
    New-Item -ItemType Directory -Force -Path (Join-Path $externalProject 'src'), $externalShared | Out-Null
    [IO.File]::WriteAllText((Join-Path $externalProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":false,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $externalProject 'src\main.ts'), 'import { outside } from "../../shared/outside";' + $nl + 'export const mainValue: number = outside;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $externalShared 'outside.ts'), 'export const outside: number = 1;' + $nl, $utf8)

    $externalWatch = $null
    try {
        $externalWatch = Start-Watch $externalProject @('--idle-exit-ms', '500', '--debounce-ms', '60') 'external'
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText((Join-Path $externalShared 'outside.ts'), 'export const outside: string = "bad";' + $nl, $utf8)
        $null = Wait-Marker $externalWatch.OutFile 'src/main\.ts\(2,14\): error TS2322:'
        Wait-WatchExit $externalWatch 15000
        Assert-NoStderr $externalWatch
        Assert-True ($externalWatch.Process.ExitCode -eq 2) "external watch exit code $($externalWatch.Process.ExitCode)"
        $externalStdout = [IO.File]::ReadAllText($externalWatch.OutFile)
        Assert-True ($externalStdout -match 'src/main\.ts\(2,14\): error TS2322:') 'missing external dependency diagnostic'
    }
    finally {
        Stop-Watch $externalWatch
        if ($null -ne $externalWatch) { $externalWatch.Process.Dispose() }
    }

    # Transient sharing violation during refresh must survive, retry, and converge.
    $lockProject = Join-Path $root 'lock'
    New-Item -ItemType Directory -Force -Path (Join-Path $lockProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $lockProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $lockedSource = Join-Path $lockProject 'src\a.ts'
    [IO.File]::WriteAllText($lockedSource, 'export const x: number = 1;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $lockProject 'src\trigger.ts'), 'export const trigger = 1;' + $nl, $utf8)

    $lockWatch = $null
    $lockedStream = $null
    try {
        $lockWatch = Start-Watch $lockProject @('--idle-exit-ms', '650', '--debounce-ms', '60') 'lock'
        $null = Wait-Marker $lockWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        $lockedStream = [IO.FileStream]::new($lockedSource, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $badBytes = $utf8.GetBytes('export const x: number = "bad";' + $nl)
        $lockedStream.SetLength(0)
        $lockedStream.Write($badBytes, 0, $badBytes.Length)
        $lockedStream.Flush($true)
        [IO.File]::WriteAllText((Join-Path $lockProject 'src\trigger.ts'), 'export const trigger = 2;' + $nl, $utf8)
        Start-Sleep -Milliseconds 420
        Assert-True (-not $lockWatch.Process.HasExited) 'watch exited on transient sharing violation'
        $lockedStream.Dispose()
        $lockedStream = $null
        $null = Wait-Marker $lockWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        Wait-WatchExit $lockWatch 15000
        Assert-NoStderr $lockWatch
        Assert-True ($lockWatch.Process.ExitCode -eq 2) "lock watch exit code $($lockWatch.Process.ExitCode)"
        $lockStdout = [IO.File]::ReadAllText($lockWatch.OutFile)
        Assert-True ($lockStdout -match 'src/a\.ts\(1,14\): error TS2322: Type ''string'' is not assignable to type ''number''') 'missing post-lock diagnostic'
    }
    finally {
        if ($null -ne $lockedStream) { $lockedStream.Dispose() }
        Stop-Watch $lockWatch
        if ($null -ne $lockWatch) { $lockWatch.Process.Dispose() }
    }

    # File event during the initial snapshot/compile window must trigger reconciliation.
    $startupProject = Join-Path $root 'startup'
    New-Item -ItemType Directory -Force -Path (Join-Path $startupProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $startupProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $heavyBuilder = [Text.StringBuilder]::new()
    for ($index = 0; $index -lt 500; $index++) {
        [void]$heavyBuilder.AppendLine("export function heavyFn$index(x: number): number { return x + $index; }")
    }
    [IO.File]::WriteAllText((Join-Path $startupProject 'src\heavy.ts'), $heavyBuilder.ToString(), $utf8)
    $startupMain = Join-Path $startupProject 'src\main.ts'
    [IO.File]::WriteAllText($startupMain, 'export const answer: number = 1;' + $nl, $utf8)

    $startupWatch = $null
    try {
        $startupWatch = Start-Watch $startupProject @('--events', '1', '--debounce-ms', '40') 'startup'
        $startupClock = [Diagnostics.Stopwatch]::StartNew()
        $mainWritten = $false
        $initialSeen = $false
        while ($startupClock.ElapsedMilliseconds -lt 10000) {
            if (Test-FilePattern $startupWatch.OutFile '=== snapshot 1 reason=initial') {
                $initialSeen = $true
                break
            }
            if (-not $mainWritten) {
                try {
                    Write-SharedUtf8 $startupMain ('export const answer: number = "bad";' + $nl)
                    $mainWritten = $true
                }
                catch [IO.IOException] { }
            }
            try {
                Write-SharedUtf8 (Join-Path $startupProject 'trigger.tmp') ([string]$startupClock.ElapsedMilliseconds)
            }
            catch [IO.IOException] { }
            Start-Sleep -Milliseconds 12
        }
        Assert-True $initialSeen 'startup initial snapshot did not appear'
        Assert-True $mainWritten 'could not write main.ts during startup'
        Wait-WatchExit $startupWatch 20000
        Assert-NoStderr $startupWatch
        Assert-True ($startupWatch.Process.ExitCode -eq 2) "startup watch exit code $($startupWatch.Process.ExitCode)"
        $startupStdout = [IO.File]::ReadAllText($startupWatch.OutFile)
        $startupSnapshots = [regex]::Matches($startupStdout, '=== snapshot (\d+) reason=')
        Assert-True ($startupSnapshots.Count -ge 2) 'startup event did not produce a reconciliation snapshot'
        Assert-True ($startupStdout -match 'src/main\.ts\(1,14\): error TS2322:') 'startup edit was not reflected in diagnostics'
    }
    finally {
        Stop-Watch $startupWatch
        if ($null -ne $startupWatch) { $startupWatch.Process.Dispose() }
    }

    Write-Output 'WATCH_SMOKE_PASS changes=modify->fix->create->delete->rename->config regressions=idle0->external->lock->initial-race'
}
finally {
    $resolved = [IO.Path]::GetFullPath($root)
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
    if ($resolved.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
