using System.Diagnostics;
using System.Text;

namespace TypeScriptCS.Tests;

public sealed class PowerShellProcessGuardTests
{
    private const string ChunkOutOfMemoryScript = """
param(
    [Parameter(Mandatory)][string]$PidFile,
    [int]$ChunkMiB = 8,
    [int]$TotalMiB = 384
)

$ErrorActionPreference = 'Stop'
[IO.File]::WriteAllText($PidFile, [string]$PID)
$chunks = [Collections.Generic.List[byte[]]]::new()
for ($offset = 0; $offset -lt $TotalMiB; $offset += $ChunkMiB) {
    $bytes = [byte[]]::new($ChunkMiB * 1024 * 1024)
    for ($index = 0; $index -lt $bytes.Length; $index += 4096) {
        $bytes[$index] = 1
    }
    $chunks.Add($bytes)
}
Start-Sleep -Seconds 60
""";

    private const string OrchestratorScript = """
param(
    [Parameter(Mandatory)][string]$Repo,
    [Parameter(Mandatory)][string]$ChildScript,
    [Parameter(Mandatory)][string]$PidFile,
    [Parameter(Mandatory)][string]$Mode,
    [string]$OomProbe = '',
    [string]$OomPidFile = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $Repo 'eng\process-tree-job.ps1')
$pwshPath = (Get-Process -Id $PID).Path

switch ($Mode) {
    'chunk-capture' {
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $ChildScript, '-PidFile', $PidFile) -TimeoutSeconds 15 -CaptureOutput -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.timedOut -or -not $result.memoryLimitExceeded) {
            throw "chunk-capture classification failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded) stderr=$($result.stderr)"
        }
        if ($result.stderr -notmatch '(?i)OutOfMemory|out of memory|cannot allocate memory|bad_alloc') {
            throw "chunk-capture stderr lacks an OOM signature: $($result.stderr)"
        }
        Write-Output 'HELPER_CHUNK_CAPTURE_OK'
    }
    'chunk-visible' {
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $ChildScript, '-PidFile', $PidFile) -TimeoutSeconds 15 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.timedOut -or -not $result.memoryLimitExceeded) {
            throw "chunk-visible classification failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)"
        }
        if ($result.stderr -ne '') {
            throw "chunk-visible unexpectedly returned captured stderr: $($result.stderr)"
        }
        Write-Output 'HELPER_CHUNK_VISIBLE_OK'
    }
    'normal-visible' {
        $okCommand = "Write-Output 'VISIBLE-OUT'; [Console]::Error.WriteLine('VISIBLE-ERR'); Start-Sleep -Milliseconds 100; exit 0"
        $ok = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $okCommand) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($ok.exitCode -ne 0 -or $ok.timedOut -or $ok.memoryLimitExceeded) {
            throw "normal-visible ok failed: exit=$($ok.exitCode) timedOut=$($ok.timedOut) mem=$($ok.memoryLimitExceeded)"
        }
        if ($ok.stdout -ne '' -or $ok.stderr -ne '') {
            throw 'normal-visible ok unexpectedly returned captured output.'
        }

        $exitCommand = "Write-Output 'EXIT7-OUT'; [Console]::Error.WriteLine('EXIT7-ERR'); exit 7"
        $exit = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $exitCommand) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($exit.exitCode -ne 7 -or $exit.timedOut -or $exit.memoryLimitExceeded) {
            throw "normal-visible exit7 failed: exit=$($exit.exitCode) timedOut=$($exit.timedOut) mem=$($exit.memoryLimitExceeded)"
        }
        if ($exit.stdout -ne '' -or $exit.stderr -ne '') {
            throw 'normal-visible exit7 unexpectedly returned captured output.'
        }
        Write-Output 'HELPER_NORMAL_VISIBLE_OK'
    }
    'benign-signatures' {
        $benign0 = "Write-Output 'BENIGN0-OUT'; [Console]::Error.WriteLine('test log: out of memory test passed'); exit 0"
        $r0 = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $benign0) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($r0.exitCode -ne 0 -or $r0.timedOut -or $r0.memoryLimitExceeded) {
            throw "benign exit0 misclassified: exit=$($r0.exitCode) timedOut=$($r0.timedOut) mem=$($r0.memoryLimitExceeded)"
        }

        $benign2 = "Write-Output 'BENIGN2-OUT'; [Console]::Error.WriteLine('error: case name out of memory failed'); exit 2"
        $r2 = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $benign2) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($r2.exitCode -ne 2 -or $r2.timedOut -or $r2.memoryLimitExceeded) {
            throw "benign exit2 misclassified: exit=$($r2.exitCode) timedOut=$($r2.timedOut) mem=$($r2.memoryLimitExceeded)"
        }
        Write-Output 'HELPER_BENIGN_OK'
    }
    'early-visible' {
        $early = "[Console]::Error.WriteLine('Unhandled exception. System.OutOfMemoryException: early'); [Console]::Error.Write(('x' * 70000)); exit 1"
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $early) -TimeoutSeconds 15 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -1) {
            throw "early OOM not classified: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)"
        }
        Write-Output 'HELPER_EARLY_OOM_OK'
    }
    'raw-oom' {
        $raw = '$bytes = [byte[]](0xD6,0xD0,0xCE,0xC4,0x0A) + [Text.Encoding]::ASCII.GetBytes("Unhandled exception. System.OutOfMemoryException: raw`n"); $s = [Console]::OpenStandardError(); $s.Write($bytes,0,$bytes.Length); $s.Flush(); exit 1'
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $raw) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -1) {
            throw "raw OOM not classified: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)"
        }
        Write-Output 'HELPER_RAW_OOM_OK'
    }
    'raw-normal' {
        $raw = '$bytes = [byte[]](0xD6,0xD0,0xCE,0xC4,0x0A) + [Text.Encoding]::ASCII.GetBytes("RAW-NORMAL`n"); $s = [Console]::OpenStandardError(); $s.Write($bytes,0,$bytes.Length); $s.Flush(); exit 0'
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $raw) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.exitCode -ne 0 -or $result.timedOut -or $result.memoryLimitExceeded) {
            throw "raw normal failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)"
        }
        Write-Output 'HELPER_RAW_NORMAL_OK'
    }
    'backpressure' {
        $text = "Unhandled exception. System.OutOfMemoryException: backpressure`n" + ('x' * 200000)
        $bytes = [Text.Encoding]::ASCII.GetBytes($text)
        $stream = [IO.MemoryStream]::new($bytes)
        $capture = [TypeScriptCS.Eng.BoundedErrorCapture]::new(65536)
        $capture.Start($stream, $true)
        Start-Sleep -Milliseconds 300
        if (-not $capture.HasOutOfMemorySignature) { throw 'BoundedErrorCapture missed streamed OOM signature.' }
        if ($capture.GetClassificationText() -notmatch 'OutOfMemoryException') { throw 'BoundedErrorCapture head/tail missed OOM signature.' }
        [Console]::Out.WriteLine('BACKPRESSURE_SIGNATURE_OK')
        [Console]::Out.Flush()
        Start-Sleep -Milliseconds 200
    }
    'linger-visible' {
        if (-not (Test-Path -LiteralPath $OomProbe)) { throw "Missing OOM probe: $OomProbe" }
        $env:TSCS_OOM_PROBE_MODE = 'oom-lingering-child'
        if ($OomPidFile) { $env:TSCS_OOM_PROBE_PIDFILE = $OomPidFile }
        try {
            $result = Invoke-HiddenProcess -FilePath $OomProbe -Arguments @() -TimeoutSeconds 15 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
            if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -1 -or $result.stderr -ne '') {
                throw "linger-visible failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)"
            }
        }
        finally {
            Remove-Item Env:TSCS_OOM_PROBE_MODE -ErrorAction SilentlyContinue
            Remove-Item Env:TSCS_OOM_PROBE_PIDFILE -ErrorAction SilentlyContinue
        }
        Write-Output 'HELPER_LINGER_VISIBLE_OK'
    }
    'linger-capture' {
        if (-not (Test-Path -LiteralPath $OomProbe)) { throw "Missing OOM probe: $OomProbe" }
        $env:TSCS_OOM_PROBE_MODE = 'oom-lingering-child'
        if ($OomPidFile) { $env:TSCS_OOM_PROBE_PIDFILE = $OomPidFile }
        try {
            $result = Invoke-HiddenProcess -FilePath $OomProbe -Arguments @() -TimeoutSeconds 15 -CaptureOutput -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
            if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.stderr -notmatch 'OutOfMemoryException') {
                throw "linger-capture failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded) stderrLen=$($result.stderr.Length)"
            }
        }
        finally {
            Remove-Item Env:TSCS_OOM_PROBE_MODE -ErrorAction SilentlyContinue
            Remove-Item Env:TSCS_OOM_PROBE_PIDFILE -ErrorAction SilentlyContinue
        }
        Write-Output 'HELPER_LINGER_CAPTURE_OK'
    }
    'real-linger' {
        if (-not (Test-Path -LiteralPath $OomProbe)) { throw "Missing OOM probe: $OomProbe" }
        $realAst = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $Repo 'eng\real-projects.ps1'), [ref]$null, [ref]$null)
        $compilerAst = $realAst.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-Compiler' }, $true)
        if ($null -eq $compilerAst) { throw 'Invoke-Compiler function not found.' }
        function Remove-ArtifactDirectory([string]$Path) { if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force } }
        function Get-FileSha256([string]$Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant() }
        function Get-StringSha256([string]$Text) { return ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text)))).ToUpperInvariant() }
        Invoke-Expression $compilerAst.Extent.Text
        $workDir = Join-Path $env:TEMP ('tscs-real-linger-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        New-Item -ItemType Directory -Force -Path $workDir | Out-Null
        $env:TSCS_OOM_PROBE_MODE = 'oom-lingering-child'
        if ($OomPidFile) { $env:TSCS_OOM_PROBE_PIDFILE = $OomPidFile }
        try {
            $result = Invoke-Compiler $OomProbe $workDir 'check' 15 0 128 512
            if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -532462766 -or $result.stderr -notmatch 'OutOfMemoryException') {
                throw "real-linger failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded) stderrLen=$($result.stderr.Length)"
            }
        }
        finally {
            Remove-Item Env:TSCS_OOM_PROBE_MODE -ErrorAction SilentlyContinue
            Remove-Item Env:TSCS_OOM_PROBE_PIDFILE -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        Write-Output 'REAL_LINGER_OK'
    }
    default { throw "Unknown mode '$Mode'." }
}
""";

    [Fact]
    public async Task InvokeHiddenProcessPreservesVisibleOutputAndExitCodeWithMemoryLimits()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("normal-visible");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("HELPER_NORMAL_VISIBLE_OK", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("VISIBLE-OUT", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("VISIBLE-ERR", result.StdErr, StringComparison.Ordinal);
        Assert.Contains("EXIT7-OUT", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("EXIT7-ERR", result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesPowerShellChunkAllocationOutOfMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var visible = await RunOrchestratorAsync("chunk-visible");
        Assert.Equal(0, visible.ExitCode);
        Assert.Contains("HELPER_CHUNK_VISIBLE_OK", visible.StdOut, StringComparison.Ordinal);
        Assert.Matches("(?i)OutOfMemory|out of memory|cannot allocate memory|bad_alloc", visible.StdErr);

        var captured = await RunOrchestratorAsync("chunk-capture");
        Assert.Equal(0, captured.ExitCode);
        Assert.Contains("HELPER_CHUNK_CAPTURE_OK", captured.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeHiddenProcessRejectsBenignOutOfMemoryText()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("benign-signatures");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("HELPER_BENIGN_OK", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("BENIGN0-OUT", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("BENIGN2-OUT", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("test log: out of memory test passed", result.StdErr, StringComparison.Ordinal);
        Assert.Contains("error: case name out of memory failed", result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesEarlyOutOfMemoryBeforeLargeTail()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("early-visible");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("HELPER_EARLY_OOM_OK", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("System.OutOfMemoryException", result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeHiddenProcessPreservesRawNonUtf8ErrorBytesAndClassifiesAsciiOom()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var rawNormal = await RunOrchestratorRawAsync("raw-normal");
        Assert.Equal(0, rawNormal.ExitCode);
        Assert.Contains("HELPER_RAW_NORMAL_OK", rawNormal.StdOut, StringComparison.Ordinal);
        Assert.True(rawNormal.StdErrBytes.Length >= 4);
        Assert.Equal(new byte[] { 0xD6, 0xD0, 0xCE, 0xC4 }, rawNormal.StdErrBytes[..4]);
        Assert.Contains("RAW-NORMAL", Encoding.ASCII.GetString(rawNormal.StdErrBytes), StringComparison.Ordinal);

        var rawOom = await RunOrchestratorRawAsync("raw-oom");
        Assert.Equal(0, rawOom.ExitCode);
        Assert.Contains("HELPER_RAW_OOM_OK", rawOom.StdOut, StringComparison.Ordinal);
        Assert.True(rawOom.StdErrBytes.Length >= 4);
        Assert.Equal(new byte[] { 0xD6, 0xD0, 0xCE, 0xC4 }, rawOom.StdErrBytes[..4]);
        Assert.Contains("OutOfMemoryException", Encoding.ASCII.GetString(rawOom.StdErrBytes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BoundedErrorCaptureRecordsSignatureBeforeBlockedForwarding()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (exitCode, stdout, stderr) = await RunBackpressureAsync();
        Assert.Equal(0, exitCode);
        Assert.Contains("BACKPRESSURE_SIGNATURE_OK", stdout, StringComparison.Ordinal);
        Assert.True(stderr.Length > 0);
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesRootOomWithLingeringDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var visible = await RunOrchestratorAsync("linger-visible", requireLingerCleanup: true);
        Assert.Equal(0, visible.ExitCode);
        Assert.Contains("HELPER_LINGER_VISIBLE_OK", visible.StdOut, StringComparison.Ordinal);
        Assert.Contains("OutOfMemoryException", visible.StdErr, StringComparison.Ordinal);

        var captured = await RunOrchestratorAsync("linger-capture", requireLingerCleanup: true);
        Assert.Equal(0, captured.ExitCode);
        Assert.Contains("HELPER_LINGER_CAPTURE_OK", captured.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealProjectsInvokeCompilerClassifiesRootOomWithLingeringDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("real-linger", requireLingerCleanup: true);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("REAL_LINGER_OK", result.StdOut, StringComparison.Ordinal);
    }

    private static ProcessStartInfo CreateOrchestratorStartInfo(
        string orchestratorPath,
        string childScriptPath,
        string pidPath,
        string oomPidPath,
        string mode)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = SafetyTestPaths.FindPowerShell(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(orchestratorPath);
        startInfo.ArgumentList.Add("-Repo");
        startInfo.ArgumentList.Add(SafetyTestPaths.RepoRoot);
        startInfo.ArgumentList.Add("-ChildScript");
        startInfo.ArgumentList.Add(childScriptPath);
        startInfo.ArgumentList.Add("-PidFile");
        startInfo.ArgumentList.Add(pidPath);
        startInfo.ArgumentList.Add("-Mode");
        startInfo.ArgumentList.Add(mode);
        startInfo.ArgumentList.Add("-OomProbe");
        startInfo.ArgumentList.Add(SafetyTestPaths.OomProbeExecutable);
        startInfo.ArgumentList.Add("-OomPidFile");
        startInfo.ArgumentList.Add(oomPidPath);
        return startInfo;
    }

    private static (string TempRoot, string ChildScriptPath, string OrchestratorPath, string PidPath, string OomPidPath) WriteOrchestratorFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "tscs-safety-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var childScriptPath = Path.Combine(tempRoot, "chunk-oom.ps1");
        var orchestratorPath = Path.Combine(tempRoot, "orchestrator.ps1");
        var pidPath = Path.Combine(tempRoot, "chunk.pid");
        var oomPidPath = Path.Combine(tempRoot, "oom-child.pid");
        File.WriteAllText(childScriptPath, ChunkOutOfMemoryScript, encoding);
        File.WriteAllText(orchestratorPath, OrchestratorScript, encoding);
        return (tempRoot, childScriptPath, orchestratorPath, pidPath, oomPidPath);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunOrchestratorAsync(
        string mode,
        bool requireLingerCleanup = false)
    {
        var files = WriteOrchestratorFiles();
        try
        {
            var startInfo = CreateOrchestratorStartInfo(
                files.OrchestratorPath,
                files.ChildScriptPath,
                files.PidPath,
                files.OomPidPath,
                mode);
            var result = await SafetyTestPaths.RunProcessAsync(startInfo, TimeSpan.FromSeconds(30));
            if (requireLingerCleanup)
            {
                Assert.True(
                    await SafetyTestPaths.WaitForPidFileAndExitAsync(files.OomPidPath, TimeSpan.FromSeconds(5)),
                    "Lingering descendant process did not exit after Job cleanup.");
            }

            return result;
        }
        finally
        {
            DeleteDirectoryQuietly(files.TempRoot);
        }
    }

    private static async Task<(int ExitCode, string StdOut, byte[] StdErrBytes)> RunOrchestratorRawAsync(string mode)
    {
        var files = WriteOrchestratorFiles();
        try
        {
            var startInfo = CreateOrchestratorStartInfo(
                files.OrchestratorPath,
                files.ChildScriptPath,
                files.PidPath,
                files.OomPidPath,
                mode);
            return await SafetyTestPaths.RunProcessRawErrorAsync(startInfo, TimeSpan.FromSeconds(30));
        }
        finally
        {
            DeleteDirectoryQuietly(files.TempRoot);
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunBackpressureAsync()
    {
        var files = WriteOrchestratorFiles();
        try
        {
            var startInfo = CreateOrchestratorStartInfo(
                files.OrchestratorPath,
                files.ChildScriptPath,
                files.PidPath,
                files.OomPidPath,
                "backpressure");
            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start backpressure orchestrator.");
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var stdoutLines = new List<string>();
                while (true)
                {
                    var line = await process.StandardOutput.ReadLineAsync(timeoutCts.Token);
                    if (line is null)
                    {
                        break;
                    }

                    stdoutLines.Add(line);
                    if (line.Contains("BACKPRESSURE_SIGNATURE_OK", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                // Keep stderr unread for a moment after the marker proves the
                // signature was latched while forwarding is under backpressure.
                await Task.Delay(150, timeoutCts.Token);
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync(timeoutCts.Token);
                var remainingStdout = await process.StandardOutput.ReadToEndAsync();
                var stderr = await stderrTask;
                return (process.ExitCode, string.Join(Environment.NewLine, stdoutLines) + remainingStdout, stderr);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }

                throw new TimeoutException("Backpressure orchestrator timed out.");
            }
        }
        finally
        {
            DeleteDirectoryQuietly(files.TempRoot);
        }
    }

    private static void DeleteDirectoryQuietly(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
