$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'bin\Release\net11.0\tscs-watch.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw "Build tools/Watch first: missing $dll" }
$root = Join-Path $env:TEMP ('tscs-watch-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path (Join-Path $root 'src') | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $root 'tsconfig.json'), '{"compilerOptions":{"strict":true,"noEmit":true},"include":["src"]}', $utf8)
$a = Join-Path $root 'src\a.ts'
[IO.File]::WriteAllText($a, 'export const x: number = 1;' + [Environment]::NewLine, $utf8)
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

$proc = Start-Process -FilePath 'dotnet' -ArgumentList @($dll, $root, '--events', '3', '--debounce-ms', '120') -RedirectStandardOutput $outFile -RedirectStandardError $errFile -WindowStyle Hidden -PassThru
try {
    $null = Wait-Marker $outFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
    [IO.File]::WriteAllText($a, 'export const x: number = "bad";' + [Environment]::NewLine, $utf8)
    $null = Wait-Marker $outFile '=== snapshot 2 reason=change exit=2 diagnostics=1 ==='
    $null = Wait-Marker $outFile 'src/a\.ts\(1,14\): error TS2322:'
    [IO.File]::WriteAllText($a, 'export const x: number = 2;' + [Environment]::NewLine, $utf8)
    $null = Wait-Marker $outFile '=== snapshot 3 reason=change exit=0 diagnostics=0 ==='
    [IO.File]::WriteAllText((Join-Path $root 'src\newfile.ts'), 'export const y: string = 1;' + [Environment]::NewLine, $utf8)
    $null = Wait-Marker $outFile '=== snapshot 4 reason=change exit=2 diagnostics=1 ==='
    $null = Wait-Marker $outFile 'src/newfile\.ts\(1,14\): error TS2322:'
    if (-not $proc.WaitForExit(15000)) { try { $proc.Kill($true) } catch { }; throw 'watch process did not exit after --events 3' }
    $stdout = [IO.File]::ReadAllText($outFile)
    $stderr = [IO.File]::ReadAllText($errFile)
    if ($proc.ExitCode -ne 2) { throw "watch exit code $($proc.ExitCode): $stderr" }
    if ($stdout -notmatch '=== watch stopped snapshots=4 ===') { throw 'missing watch stopped marker' }
    if ($stdout -notmatch 'src/a\.ts\(1,14\): error TS2322: Type ''string'' is not assignable to type ''number''') { throw 'missing initial error diagnostic' }
    Write-Output 'WATCH_SMOKE_PASS snapshots=4 changes=modify->fix->create'
}
finally {
    if (-not $proc.HasExited) { try { $proc.Kill($true) } catch { } }
    $resolved = [IO.Path]::GetFullPath($root)
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
    if ($resolved.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
