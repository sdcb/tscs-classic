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

if (-not ('TypeScriptCS.WatchSmoke.BurstWriter' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Text;

namespace TypeScriptCS.WatchSmoke
{
    public static class BurstWriter
    {
        private static readonly byte[] Payload = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef");

        public static void CreateFiles(string directory, int count, string finalPath, string finalContent)
        {
            Directory.CreateDirectory(directory);
            for (var index = 0; index < count; index++)
            {
                File.WriteAllBytes(Path.Combine(directory, "f" + index.ToString("D5") + ".tmp"), Payload);
            }

            WriteFinal(finalPath, finalContent);
        }

        public static void RewriteFiles(
            string directory,
            int notificationCount,
            int fileCount,
            string finalPath,
            string finalContent)
        {
            Directory.CreateDirectory(directory);
            var streams = new FileStream[fileCount];
            try
            {
                for (var index = 0; index < fileCount; index++)
                {
                    streams[index] = new FileStream(
                        Path.Combine(directory, "live" + index.ToString("D3") + ".tmp"),
                        FileMode.OpenOrCreate,
                        FileAccess.ReadWrite,
                        FileShare.ReadWrite | FileShare.Delete,
                        256,
                        FileOptions.None);
                }

                for (var index = 0; index < notificationCount; index++)
                {
                    var stream = streams[index % fileCount];
                    var length = 8 + (index & 23);
                    stream.Position = 0;
                    stream.Write(Payload, 0, length);
                    stream.SetLength(length);
                    stream.Flush(flushToDisk: false);
                }
            }
            finally
            {
                foreach (var stream in streams)
                {
                    if (stream is not null)
                    {
                        stream.Dispose();
                    }
                }
            }

            WriteFinal(finalPath, finalContent);
        }

        private static void WriteFinal(string path, string content)
        {
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
'@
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

    # --events 0 compiles once and exits; --events 2 counts change-triggered rebuilds.
    $eventsZeroWatch = $null
    try {
        $eventsZeroWatch = Start-Watch $project @('--events', '0') 'events-zero'
        Wait-WatchExit $eventsZeroWatch 10000
        Assert-NoStderr $eventsZeroWatch
        Assert-True ($eventsZeroWatch.Process.ExitCode -eq 2) "events-0 watch exit code $($eventsZeroWatch.Process.ExitCode)"
        $eventsZeroStdout = [IO.File]::ReadAllText($eventsZeroWatch.OutFile)
        Assert-True ($eventsZeroStdout -match '=== snapshot 1 reason=initial exit=2') 'events-0 did not stop after the initial snapshot'
        Assert-True ($eventsZeroStdout -match '=== watch stopped snapshots=1 ===') 'events-0 stopped marker mismatch'
    }
    finally {
        Stop-Watch $eventsZeroWatch
        if ($null -ne $eventsZeroWatch) { $eventsZeroWatch.Process.Dispose() }
    }

    $eventsProject = Join-Path $root 'events'
    New-Item -ItemType Directory -Force -Path (Join-Path $eventsProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $eventsProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $eventsSource = Join-Path $eventsProject 'src\a.ts'
    [IO.File]::WriteAllText($eventsSource, 'export const x: number = 1;' + $nl, $utf8)
    $eventsTwoWatch = $null
    try {
        $eventsTwoWatch = Start-Watch $eventsProject @('--events', '2', '--debounce-ms', '100') 'events-two'
        $null = Wait-Marker $eventsTwoWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText($eventsSource, 'export const x: number = "bad";' + $nl, $utf8)
        $null = Wait-Marker $eventsTwoWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        Start-Sleep -Milliseconds 250
        [IO.File]::WriteAllText($eventsSource, 'export const x: number = 2;' + $nl, $utf8)
        $null = Wait-Marker $eventsTwoWatch.OutFile '=== snapshot 3 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $eventsTwoWatch 15000
        Assert-NoStderr $eventsTwoWatch
        Assert-True ($eventsTwoWatch.Process.ExitCode -eq 0) "events-2 watch exit code $($eventsTwoWatch.Process.ExitCode)"
        $eventsTwoStdout = [IO.File]::ReadAllText($eventsTwoWatch.OutFile)
        Assert-True ([regex]::Matches($eventsTwoStdout, '=== snapshot \d+ reason=').Count -eq 3) 'events-2 did not stop after exactly two change rebuilds'
        Assert-True ($eventsTwoStdout -match '=== watch stopped snapshots=3 ===') 'events-2 stopped marker mismatch'
    }
    finally {
        Stop-Watch $eventsTwoWatch
        if ($null -ne $eventsTwoWatch) { $eventsTwoWatch.Process.Dispose() }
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
        $lockTrigger = Join-Path $lockProject 'src\trigger.ts'
        [IO.File]::WriteAllText($lockTrigger, 'export const trigger = 2;' + $nl, $utf8)
        Start-Sleep -Milliseconds 350
        # The first batch is now in RefreshAsync's retry loop; this version must remain
        # pending and produce another snapshot after the locked read recovers.
        [IO.File]::WriteAllText((Join-Path $lockProject 'src\trigger-second.ts'), 'export const triggerSecond = 1;' + $nl, $utf8)
        Start-Sleep -Milliseconds 200
        Assert-True (-not $lockWatch.Process.HasExited) 'watch exited on transient sharing violation'
        $lockedStream.Dispose()
        $lockedStream = $null
        $null = Wait-Marker $lockWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        Wait-WatchExit $lockWatch 15000
        Assert-NoStderr $lockWatch
        Assert-True ($lockWatch.Process.ExitCode -eq 2) "lock watch exit code $($lockWatch.Process.ExitCode)"
        $lockStdout = [IO.File]::ReadAllText($lockWatch.OutFile)
        Assert-True ($lockStdout -match 'src/a\.ts\(1,14\): error TS2322: Type ''string'' is not assignable to type ''number''') 'missing post-lock diagnostic'
        $lockSnapshots = [regex]::Matches($lockStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($lockSnapshots -ge 3) "lock watch dropped an event received during rebuild (snapshots=$lockSnapshots)"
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

    # A 2500-notification burst must coalesce into a bounded number of rebuilds,
    # survive any watcher overflow, and converge on the final edit.
    $burstProject = Join-Path $root 'burst'
    New-Item -ItemType Directory -Force -Path (Join-Path $burstProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $burstProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $burstSource = Join-Path $burstProject 'src\a.ts'
    [IO.File]::WriteAllText($burstSource, 'export const burstValue: number = 1;' + $nl, $utf8)
    $burstWatch = $null
    try {
        $burstWatch = Start-Watch $burstProject @('--idle-exit-ms', '650', '--debounce-ms', '500') 'burst-2500'
        $null = Wait-Marker $burstWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [TypeScriptCS.WatchSmoke.BurstWriter]::CreateFiles(
            (Join-Path $burstProject 'burst-tmp'),
            2500,
            $burstSource,
            'export const burstValue: number = "bad";' + $nl)
        $null = Wait-Marker $burstWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:' 30000
        Wait-WatchExit $burstWatch 30000
        Assert-NoStderr $burstWatch
        Assert-True ($burstWatch.Process.ExitCode -eq 2) "burst-2500 watch exit code $($burstWatch.Process.ExitCode)"
        $burstStdout = [IO.File]::ReadAllText($burstWatch.OutFile)
        $burstSnapshots = [regex]::Matches($burstStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($burstSnapshots -ge 2) 'burst-2500 did not publish a reconciliation snapshot'
        Assert-True ($burstSnapshots -le 24) "burst-2500 was not coalesced: $burstSnapshots snapshots"
        Assert-True ($burstStdout -match '=== watch stopped snapshots=\d+ ===') 'burst-2500 stopped marker missing'
        Assert-True ($burstStdout -match 'src/a\.ts\(1,14\): error TS2322:') 'burst-2500 lost the final edit after overflow/coalescing'
    }
    finally {
        Stop-Watch $burstWatch
        if ($null -ne $burstWatch) { $burstWatch.Process.Dispose() }
    }

    # A 100,000-write burst must keep retained memory bounded while still converging.
    $memoryProject = Join-Path $root 'burst-memory'
    New-Item -ItemType Directory -Force -Path (Join-Path $memoryProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $memoryProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $memorySource = Join-Path $memoryProject 'src\a.ts'
    [IO.File]::WriteAllText($memorySource, 'export const burstValue: number = 1;' + $nl, $utf8)
    $memoryWatch = $null
    try {
        $memoryWatch = Start-Watch $memoryProject @('--idle-exit-ms', '600', '--debounce-ms', '2500') 'burst-memory'
        $null = Wait-Marker $memoryWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        $memoryWatch.Process.Refresh()
        $memoryWorkingSetBaseline = $memoryWatch.Process.WorkingSet64
        $memoryPeakBaseline = $memoryWatch.Process.PeakWorkingSet64
        [TypeScriptCS.WatchSmoke.BurstWriter]::RewriteFiles(
            (Join-Path $memoryProject 'burst-tmp'),
            100000,
            64,
            $memorySource,
            'export const burstValue: number = "bad";' + $nl)
        $null = Wait-Marker $memoryWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:' 60000
        $memoryWatch.Process.Refresh()
        $memoryWorkingSetAfter = $memoryWatch.Process.WorkingSet64
        $memoryPeakAfter = $memoryWatch.Process.PeakWorkingSet64
        Wait-WatchExit $memoryWatch 30000
        Assert-NoStderr $memoryWatch
        Assert-True ($memoryWatch.Process.ExitCode -eq 2) "burst-memory watch exit code $($memoryWatch.Process.ExitCode)"
        $memoryStdout = [IO.File]::ReadAllText($memoryWatch.OutFile)
        $memorySnapshots = [regex]::Matches($memoryStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($memorySnapshots -ge 2 -and $memorySnapshots -le 24) "burst-memory rebuilt $memorySnapshots times"
        Assert-True ($memoryStdout -match 'src/a\.ts\(1,14\): error TS2322:') 'burst-memory lost the final edit'
        $memoryPeakGrowth = $memoryPeakAfter - $memoryPeakBaseline
        if ($memoryPeakGrowth -lt 0) { $memoryPeakGrowth = 0 }
        $memoryWorkingSetGrowth = $memoryWorkingSetAfter - $memoryWorkingSetBaseline
        if ($memoryWorkingSetGrowth -lt 0) { $memoryWorkingSetGrowth = 0 }
        $memoryBoundBytes = 96MB
        Assert-True ($memoryPeakGrowth -le $memoryBoundBytes) ("burst-memory peak working set grew by {0:N1} MiB" -f ($memoryPeakGrowth / 1MB))
        Assert-True ($memoryWorkingSetGrowth -le $memoryBoundBytes) ("burst-memory end working set grew by {0:N1} MiB" -f ($memoryWorkingSetGrowth / 1MB))
    }
    finally {
        Stop-Watch $memoryWatch
        if ($null -ne $memoryWatch) { $memoryWatch.Process.Dispose() }
    }

    Write-Output ("WATCH_BURST_METRICS snapshots2500={0} snapshots100k={1} peakGrowthMiB={2:N1} workingSetGrowthMiB={3:N1}" -f $burstSnapshots, $memorySnapshots, ($memoryPeakGrowth / 1MB), ($memoryWorkingSetGrowth / 1MB))
    Write-Output 'WATCH_SMOKE_PASS changes=modify->fix->create->delete->rename->config regressions=idle0->events->external->lock->initial-race bursts=2500->large-memory'
}
finally {
    $resolved = [IO.Path]::GetFullPath($root)
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
    if ($resolved.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
