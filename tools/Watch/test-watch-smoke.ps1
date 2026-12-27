$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'bin\Release\net11.0\tscs-watch.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw "Build tools/Watch first: missing $dll" }
$root = Join-Path $env:TEMP ('tscs-watch-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path (Join-Path $root 'src') | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $root 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
$a = Join-Path $root 'src\a.ts'
[IO.File]::WriteAllText($a, 'export const x: number = 1;' + [Environment]::NewLine, $utf8)
[IO.File]::WriteAllText((Join-Path $root 'src\loose.ts'), 'export function f(x) { return x; }' + [Environment]::NewLine, $utf8)
$outFile = Join-Path $root 'stdout.txt'
$errFile = Join-Path $root 'stderr.txt'

function Wait-Marker([string]$Path, [string]$Needle, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        if (Test-Path -LiteralPath $Path) {
            $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try {
                $reader = [IO.StreamReader]::new($stream)
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            }
            finally { $stream.Dispose() }
            if ($text -match $Needle) { return $text }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for '$Needle' in $Path"
}

function Wait-Pattern([string]$Path, [string]$Pattern, [int]$MinimumCount = 1, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        if (Test-Path -LiteralPath $Path) {
            $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try {
                $reader = [IO.StreamReader]::new($stream)
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            }
            finally { $stream.Dispose() }
            if ([regex]::Matches($text, $Pattern).Count -ge $MinimumCount) { return $text }
        }
        Start-Sleep -Milliseconds 100
    }
    throw "Timed out waiting for $MinimumCount occurrence(s) of '$Pattern' in $Path"
}

$proc = Start-Process -FilePath 'dotnet' -ArgumentList @($dll, $root, '--idle-exit-ms', '700', '--debounce-ms', '100') -RedirectStandardOutput $outFile -RedirectStandardError $errFile -WindowStyle Hidden -PassThru
try {
    $null = Wait-Marker $outFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
    [IO.File]::WriteAllText($a, 'export const x: number = "bad";' + [Environment]::NewLine, $utf8)
    $null = Wait-Marker $outFile 'src/a\.ts\(1,14\): error TS2322:'
    [IO.File]::WriteAllText($a, 'export const x: number = 2;' + [Environment]::NewLine, $utf8)
    $null = Wait-Pattern $outFile 'exit=0 diagnostics=0 ===' 2
    $newFile = Join-Path $root 'src\newfile.ts'
    [IO.File]::WriteAllText($newFile, 'export const y: string = 1;' + [Environment]::NewLine, $utf8)
    $null = Wait-Marker $outFile 'src/newfile\.ts\(1,14\): error TS2322:'
    [IO.File]::Delete($newFile)
    $null = Wait-Pattern $outFile 'exit=0 diagnostics=0 ===' 3
    $beforeRenameText = Wait-Pattern $outFile '=== snapshot' 1
    $beforeRename = [regex]::Matches($beforeRenameText, '=== snapshot (\d+) reason=').Count
    [IO.File]::Move($a, (Join-Path $root 'src\b.ts'))
    $null = Wait-Pattern $outFile '=== snapshot (\d+) reason=' ($beforeRename + 1)
    [IO.File]::WriteAllText((Join-Path $root 'tsconfig.json'), '{"compilerOptions":{"strict":true,"noEmit":true},"include":["src"]}', $utf8)
    $null = Wait-Marker $outFile 'src/loose\.ts\(1,19\): error TS7006:'
    if (-not $proc.WaitForExit(15000)) { try { $proc.Kill($true) } catch { }; throw 'watch process did not exit after idle timeout' }
    $stdout = [IO.File]::ReadAllText($outFile)
    $stderr = [IO.File]::ReadAllText($errFile)
    if ($proc.ExitCode -ne 2) { throw "watch exit code $($proc.ExitCode): $stderr" }
    if ($stdout -notmatch '=== watch stopped snapshots=(\d+) ===') { throw 'missing watch stopped marker' }
    if ($stdout -notmatch 'src/a\.ts\(1,14\): error TS2322: Type ''string'' is not assignable to type ''number''') { throw 'missing initial error diagnostic' }
    if ($stdout -notmatch 'src/loose\.ts\(1,19\): error TS7006:') { throw 'missing config-triggered strict diagnostic' }
    Write-Output 'WATCH_SMOKE_PASS changes=modify->fix->create->delete->rename->config'
}
finally {
    if (-not $proc.HasExited) { try { $proc.Kill($true) } catch { } }
    $resolved = [IO.Path]::GetFullPath($root)
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
    if ($resolved.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
