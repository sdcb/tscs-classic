using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Tests;

[Trait("Category", "Integration")]
[Collection("ProcessSafety")]
public sealed class PowerShellProcessGuardTests
{
    private static readonly string[] RequiredDiagnosticFields =
    [
        "exitCode",
        "classifiedExitCode",
        "rawExitCode",
        "timedOut",
        "elapsedMs",
        "stdout",
        "stderr",
        "memoryLimitExceeded",
        "processMemoryLimitExceeded",
        "jobMemoryLimitExceeded",
        "memoryLimitFailureInferred",
        "hasMemoryLimits",
        "processMemoryLimitBytes",
        "jobMemoryLimitBytes",
        "peakProcessMemoryUsedBytes",
        "peakJobMemoryUsedBytes",
        "processMemoryLimitNotificationObserved",
        "jobMemoryLimitNotificationObserved",
        "completionMessageCount",
        "lastCompletionMessageId",
        "completionPortLastPollErrorCode",
        "peakQueryErrorCode",
        "jobAttachSucceeded",
        "jobAttachStage",
        "jobAttachErrorCode",
        "jobAttachProcessAlreadyExited",
        "jobAttachExceptionType",
        "jobAttachExceptionMessage",
        "jobAttachHResult",
        "stderrHasOutOfMemorySignature",
        "stderrConfirmedOutOfMemory",
        "stderrClassificationCharCount",
        "stdoutCaptured",
        "streamingOomSignatureObserved",
        "processExitedBeforeAttachCleanup",
        "exitCodeBeforeAttachCleanup",
        "exitCodeBeforeCleanup",
    ];

    private const string ChunkOutOfMemoryScript = """
param(
    [Parameter(Mandatory)][string]$PidFile,
    [int]$ChunkMiB = 8,
    [int]$TotalMiB = 384
)

$ErrorActionPreference = 'Stop'
[IO.File]::WriteAllText($PidFile, [string]$PID)
$chunks = [Collections.Generic.List[byte[]]]::new()
$oomMessage = [Text.Encoding]::UTF8.GetBytes("System.OutOfMemoryException: PowerShell chunk allocation exceeded the process memory limit.`n")
$stderrStream = [Console]::OpenStandardError()
try {
    for ($offset = 0; $offset -lt $TotalMiB; $offset += $ChunkMiB) {
        $bytes = [byte[]]::new($ChunkMiB * 1024 * 1024)
        for ($index = 0; $index -lt $bytes.Length; $index += 4096) {
            $bytes[$index] = 1
        }
        $chunks.Add($bytes)
    }
}
catch {
    $exception = $_.Exception
    if ($exception -is [OutOfMemoryException] -or $exception.GetBaseException() -is [OutOfMemoryException]) {
        $stderrStream.Write($oomMessage, 0, $oomMessage.Length)
        $stderrStream.Flush()
        exit 1
    }
    throw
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

function ConvertTo-ProcessResultJson {
    param([Parameter(Mandatory)]$Result)
    return ($Result | ConvertTo-Json -Compress -Depth 8)
}

function Write-ProcessResultDiagnostic {
    param(
        [Parameter(Mandatory)]$Result,
        [Parameter(Mandatory)][string]$Label
    )
    $payload = [ordered]@{ label = $Label }
    foreach ($key in $Result.Keys) {
        $payload[$key] = $Result[$key]
    }
    [Console]::Out.WriteLine('HELPER_RESULT_DIAG=' + ($payload | ConvertTo-Json -Compress -Depth 8))
    [Console]::Out.Flush()
}

function New-ProcessResultFailure {
    param(
        [Parameter(Mandatory)][string]$Message,
        [Parameter(Mandatory)]$Result
    )
    return $Message + ' result=' + (ConvertTo-ProcessResultJson $Result)
}

switch ($Mode) {
    'chunk-capture' {
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $ChildScript, '-PidFile', $PidFile) -TimeoutSeconds 15 -CaptureOutput -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.timedOut -or -not $result.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "chunk-capture classification failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
        }
        if ($result.stderr -notmatch '(?i)OutOfMemory|out of memory|cannot allocate memory|bad_alloc') {
            throw (New-ProcessResultFailure -Message 'chunk-capture stderr lacks an OOM signature.' -Result $result)
        }
        Write-ProcessResultDiagnostic -Result $result -Label 'chunk-capture'
        Write-Output 'HELPER_CHUNK_CAPTURE_OK'
    }
    'chunk-visible' {
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $ChildScript, '-PidFile', $PidFile) -TimeoutSeconds 15 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.timedOut -or -not $result.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "chunk-visible classification failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
        }
        if ($result.stderr -ne '') {
            throw (New-ProcessResultFailure -Message 'chunk-visible unexpectedly returned captured stderr.' -Result $result)
        }
        Write-ProcessResultDiagnostic -Result $result -Label 'chunk-visible'
        Write-Output 'HELPER_CHUNK_VISIBLE_OK'
    }
    'normal-visible' {
        $okCommand = "Write-Output 'VISIBLE-OUT'; [Console]::Error.WriteLine('VISIBLE-ERR'); Start-Sleep -Milliseconds 100; exit 0"
        $ok = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $okCommand) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($ok.exitCode -ne 0 -or $ok.timedOut -or $ok.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "normal-visible ok failed: exit=$($ok.exitCode) timedOut=$($ok.timedOut) mem=$($ok.memoryLimitExceeded)" -Result $ok)
        }
        if ($ok.stdout -ne '' -or $ok.stderr -ne '') {
            throw (New-ProcessResultFailure -Message 'normal-visible ok unexpectedly returned captured output.' -Result $ok)
        }
        Write-ProcessResultDiagnostic -Result $ok -Label 'normal-visible-ok'

        $exitCommand = "Write-Output 'EXIT7-OUT'; [Console]::Error.WriteLine('EXIT7-ERR'); exit 7"
        $exit = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $exitCommand) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($exit.exitCode -ne 7 -or $exit.timedOut -or $exit.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "normal-visible exit7 failed: exit=$($exit.exitCode) timedOut=$($exit.timedOut) mem=$($exit.memoryLimitExceeded)" -Result $exit)
        }
        if ($exit.stdout -ne '' -or $exit.stderr -ne '') {
            throw (New-ProcessResultFailure -Message 'normal-visible exit7 unexpectedly returned captured output.' -Result $exit)
        }
        Write-ProcessResultDiagnostic -Result $exit -Label 'normal-visible-exit7'
        Write-Output 'HELPER_NORMAL_VISIBLE_OK'
    }
    'benign-signatures' {
        $benign0 = "Write-Output 'BENIGN0-OUT'; [Console]::Error.WriteLine('test log: out of memory test passed'); exit 0"
        $r0 = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $benign0) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($r0.exitCode -ne 0 -or $r0.timedOut -or $r0.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "benign exit0 misclassified: exit=$($r0.exitCode) timedOut=$($r0.timedOut) mem=$($r0.memoryLimitExceeded)" -Result $r0)
        }
        Write-ProcessResultDiagnostic -Result $r0 -Label 'benign-exit0'

        $benign2 = "Write-Output 'BENIGN2-OUT'; [Console]::Error.WriteLine('error: case name out of memory failed'); exit 2"
        $r2 = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $benign2) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($r2.exitCode -ne 2 -or $r2.timedOut -or $r2.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "benign exit2 misclassified: exit=$($r2.exitCode) timedOut=$($r2.timedOut) mem=$($r2.memoryLimitExceeded)" -Result $r2)
        }
        Write-ProcessResultDiagnostic -Result $r2 -Label 'benign-exit2'
        Write-Output 'HELPER_BENIGN_OK'
    }
    'early-visible' {
        $early = "[Console]::Error.WriteLine('Unhandled exception. System.OutOfMemoryException: early'); [Console]::Error.Write(('x' * 70000)); exit 1"
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $early) -TimeoutSeconds 15 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -1) {
            throw (New-ProcessResultFailure -Message "early OOM not classified: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
        }
        Write-ProcessResultDiagnostic -Result $result -Label 'early-visible'
        Write-Output 'HELPER_EARLY_OOM_OK'
    }
    'raw-oom' {
        $raw = '$bytes = [byte[]](0xD6,0xD0,0xCE,0xC4,0x0A) + [Text.Encoding]::ASCII.GetBytes("Unhandled exception. System.OutOfMemoryException: raw`n"); $s = [Console]::OpenStandardError(); $s.Write($bytes,0,$bytes.Length); $s.Flush(); exit 1'
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $raw) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]128 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if (-not $result.memoryLimitExceeded -or $result.timedOut -or $result.exitCode -ne -1) {
            throw (New-ProcessResultFailure -Message "raw OOM not classified: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
        }
        Write-ProcessResultDiagnostic -Result $result -Label 'raw-oom'
        Write-Output 'HELPER_RAW_OOM_OK'
    }
    'raw-normal' {
        $raw = '$bytes = [byte[]](0xD6,0xD0,0xCE,0xC4,0x0A) + [Text.Encoding]::ASCII.GetBytes("RAW-NORMAL`n"); $s = [Console]::OpenStandardError(); $s.Write($bytes,0,$bytes.Length); $s.Flush(); exit 0'
        $result = Invoke-HiddenProcess -FilePath $pwshPath -Arguments @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', $raw) -TimeoutSeconds 10 -ProcessMemoryLimitBytes ([int64]256 * 1MB) -JobMemoryLimitBytes ([int64]512 * 1MB)
        if ($result.exitCode -ne 0 -or $result.timedOut -or $result.memoryLimitExceeded) {
            throw (New-ProcessResultFailure -Message "raw normal failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
        }
        Write-ProcessResultDiagnostic -Result $result -Label 'raw-normal'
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
                throw (New-ProcessResultFailure -Message "linger-visible failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
            }
            Write-ProcessResultDiagnostic -Result $result -Label 'linger-visible'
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
                throw (New-ProcessResultFailure -Message "linger-capture failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
            }
            Write-ProcessResultDiagnostic -Result $result -Label 'linger-capture'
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
                throw (New-ProcessResultFailure -Message "real-linger failed: exit=$($result.exitCode) timedOut=$($result.timedOut) mem=$($result.memoryLimitExceeded)" -Result $result)
            }
            Write-ProcessResultDiagnostic -Result $result -Label 'real-linger'
        }
        finally {
            Remove-Item Env:TSCS_OOM_PROBE_MODE -ErrorAction SilentlyContinue
            Remove-Item Env:TSCS_OOM_PROBE_PIDFILE -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        Write-Output 'REAL_LINGER_OK'
    }
    'attach-diagnostics' {
        $exitedProcess = [Diagnostics.Process]::new()
        $exitStartInfo = [Diagnostics.ProcessStartInfo]::new()
        $exitStartInfo.FileName = $pwshPath
        $exitStartInfo.UseShellExecute = $false
        $exitStartInfo.CreateNoWindow = $true
        foreach ($argument in @('-NoLogo', '-NoProfile', '-NonInteractive', '-Command', 'exit 7')) {
            [void]$exitStartInfo.ArgumentList.Add($argument)
        }
        $exitedProcess.StartInfo = $exitStartInfo
        try {
            if (-not $exitedProcess.Start()) {
                throw 'attach-diagnostics exit child failed to start.'
            }
            if (-not $exitedProcess.WaitForExit(10000)) {
                try { $exitedProcess.Kill($true) } catch { }
                throw 'attach-diagnostics exit child timed out.'
            }

            $attach = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttachDetailed(
                $exitedProcess,
                [int64]128 * 1MB,
                [int64]512 * 1MB)
            $summary = [ordered]@{
                jobIsNull = $null -eq $attach.Job
                succeeded = [bool]$attach.Succeeded
                stage = [string]$attach.Stage
                errorCode = [int]$attach.ErrorCode
                processAlreadyExited = [bool]$attach.ProcessAlreadyExited
                observedExitCode = [int]$exitedProcess.ExitCode
            }
            if (-not $summary.jobIsNull -or $summary.succeeded -or $summary.stage -ne 'precheck:process-exited' -or -not $summary.processAlreadyExited -or $summary.errorCode -ne 0 -or $summary.observedExitCode -ne 7) {
                throw ('attach-diagnostics mismatch: ' + ($summary | ConvertTo-Json -Compress -Depth 6))
            }
            Write-Output ('HELPER_ATTACH_DIAG=' + ($summary | ConvertTo-Json -Compress -Depth 6))
            Write-Output 'HELPER_ATTACH_DIAG_OK'
        }
        finally {
            $exitedProcess.Dispose()
        }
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
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "HELPER_NORMAL_VISIBLE_OK");
        AssertOrchestratorStdOutContains(result, "VISIBLE-OUT");
        AssertOrchestratorStdErrContains(result, "VISIBLE-ERR");
        AssertOrchestratorStdOutContains(result, "EXIT7-OUT");
        AssertOrchestratorStdErrContains(result, "EXIT7-ERR");
    }

    [Fact]
    public async Task InvokeHiddenProcessEmitsStructuredResultDiagnostics()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("normal-visible");
        AssertOrchestratorExitCode(result, 0);

        const string diagnosticPrefix = "HELPER_RESULT_DIAG=";
        var diagnosticLines = result.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith(diagnosticPrefix, StringComparison.Ordinal))
            .ToArray();
        Assert.True(
            diagnosticLines.Length == 2,
            FormatOrchestratorResult(result, $"Expected 2 structured result diagnostic lines, got {diagnosticLines.Length}."));

        using var firstDocument = JsonDocument.Parse(diagnosticLines[0][diagnosticPrefix.Length..]);
        var first = firstDocument.RootElement;
        foreach (var field in RequiredDiagnosticFields)
        {
            Assert.True(
                first.TryGetProperty(field, out _),
                FormatOrchestratorResult(result, $"Structured result diagnostic is missing '{field}'."));
        }

        Assert.True(
            first.GetProperty("jobAttachSucceeded").GetBoolean() &&
                first.GetProperty("jobAttachStage").GetString() == "attached" &&
                first.GetProperty("jobAttachErrorCode").GetInt32() == 0,
            FormatOrchestratorResult(result, "Successful Job attachment was not reported with stage 'attached' and error code 0."));
        Assert.True(
            first.GetProperty("rawExitCode").GetInt32() == 0 &&
                first.GetProperty("classifiedExitCode").GetInt32() == 0 &&
                first.GetProperty("exitCode").GetInt32() == 0 &&
                !first.GetProperty("timedOut").GetBoolean(),
            FormatOrchestratorResult(result, "Normal child exit did not preserve raw/classified exit code and non-timeout state."));
        Assert.True(
            first.GetProperty("hasMemoryLimits").GetBoolean() &&
                first.GetProperty("processMemoryLimitBytes").GetInt64() == 256L * 1024 * 1024 &&
                first.GetProperty("jobMemoryLimitBytes").GetInt64() == 512L * 1024 * 1024,
            FormatOrchestratorResult(result, "Structured diagnostics did not preserve requested process/Job memory limits."));

        using var secondDocument = JsonDocument.Parse(diagnosticLines[1][diagnosticPrefix.Length..]);
        var second = secondDocument.RootElement;
        Assert.True(
            second.GetProperty("rawExitCode").GetInt32() == 7 &&
                second.GetProperty("classifiedExitCode").GetInt32() == 7 &&
                !second.GetProperty("memoryLimitExceeded").GetBoolean() &&
                !second.GetProperty("stderrConfirmedOutOfMemory").GetBoolean(),
            FormatOrchestratorResult(result, "Ordinary nonzero exit 7 was not reported as a non-OOM classified exit."));
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesPowerShellChunkAllocationOutOfMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var visible = await RunOrchestratorAsync("chunk-visible");
        AssertOrchestratorExitCode(visible, 0);
        AssertOrchestratorStdOutContains(visible, "HELPER_CHUNK_VISIBLE_OK");
        AssertOrchestratorStdErrMatches(visible, "(?i)OutOfMemory|out of memory|cannot allocate memory|bad_alloc");

        var captured = await RunOrchestratorAsync("chunk-capture");
        AssertOrchestratorExitCode(captured, 0);
        AssertOrchestratorStdOutContains(captured, "HELPER_CHUNK_CAPTURE_OK");
    }

    [Fact]
    public async Task InvokeHiddenProcessRejectsBenignOutOfMemoryText()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("benign-signatures");
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "HELPER_BENIGN_OK");
        AssertOrchestratorStdOutContains(result, "BENIGN0-OUT");
        AssertOrchestratorStdOutContains(result, "BENIGN2-OUT");
        AssertOrchestratorStdErrContains(result, "test log: out of memory test passed");
        AssertOrchestratorStdErrContains(result, "error: case name out of memory failed");
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesEarlyOutOfMemoryBeforeLargeTail()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("early-visible");
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "HELPER_EARLY_OOM_OK");
        AssertOrchestratorStdErrContains(result, "System.OutOfMemoryException");
    }

    [Fact]
    public async Task InvokeHiddenProcessPreservesRawNonUtf8ErrorBytesAndClassifiesAsciiOom()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var rawNormal = await RunOrchestratorRawAsync("raw-normal");
        AssertRawOrchestratorExitCode(rawNormal, 0);
        AssertRawOrchestratorStdOutContains(rawNormal, "HELPER_RAW_NORMAL_OK");
        AssertRawOrchestratorCondition(rawNormal, rawNormal.StdErrBytes.Length >= 4, "Raw normal stderr had fewer than 4 bytes.");
        AssertRawOrchestratorCondition(
            rawNormal,
            rawNormal.StdErrBytes.Length >= 4 && rawNormal.StdErrBytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0xD6, 0xD0, 0xCE, 0xC4 }),
            "Raw normal stderr did not preserve the non-UTF-8 prefix D6 D0 CE C4.");
        AssertRawOrchestratorCondition(
            rawNormal,
            Encoding.ASCII.GetString(rawNormal.StdErrBytes).Contains("RAW-NORMAL", StringComparison.Ordinal),
            "Raw normal stderr did not contain RAW-NORMAL.");

        var rawOom = await RunOrchestratorRawAsync("raw-oom");
        AssertRawOrchestratorExitCode(rawOom, 0);
        AssertRawOrchestratorStdOutContains(rawOom, "HELPER_RAW_OOM_OK");
        AssertRawOrchestratorCondition(rawOom, rawOom.StdErrBytes.Length >= 4, "Raw OOM stderr had fewer than 4 bytes.");
        AssertRawOrchestratorCondition(
            rawOom,
            rawOom.StdErrBytes.Length >= 4 && rawOom.StdErrBytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0xD6, 0xD0, 0xCE, 0xC4 }),
            "Raw OOM stderr did not preserve the non-UTF-8 prefix D6 D0 CE C4.");
        AssertRawOrchestratorCondition(
            rawOom,
            Encoding.ASCII.GetString(rawOom.StdErrBytes).Contains("OutOfMemoryException", StringComparison.Ordinal),
            "Raw OOM stderr did not contain OutOfMemoryException.");
    }

    [Fact]
    public async Task BoundedErrorCaptureRecordsSignatureBeforeBlockedForwarding()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunBackpressureAsync();
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "BACKPRESSURE_SIGNATURE_OK");
        Assert.True(result.StdErr.Length > 0, FormatOrchestratorResult(result, "Expected forwarded backpressure stderr to be non-empty."));
    }

    [Fact]
    public async Task InvokeHiddenProcessClassifiesRootOomWithLingeringDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var visible = await RunOrchestratorAsync("linger-visible", requireLingerCleanup: true);
        AssertOrchestratorExitCode(visible, 0);
        AssertOrchestratorStdOutContains(visible, "HELPER_LINGER_VISIBLE_OK");
        AssertOrchestratorStdErrContains(visible, "OutOfMemoryException");

        var captured = await RunOrchestratorAsync("linger-capture", requireLingerCleanup: true);
        AssertOrchestratorExitCode(captured, 0);
        AssertOrchestratorStdOutContains(captured, "HELPER_LINGER_CAPTURE_OK");
    }

    [Fact]
    public async Task RealProjectsInvokeCompilerClassifiesRootOomWithLingeringDescendant()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("real-linger", requireLingerCleanup: true);
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "REAL_LINGER_OK");
    }

    [Fact]
    public async Task ProcessTreeJobAttachDiagnosticsIdentifyAlreadyExitedProcess()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var result = await RunOrchestratorAsync("attach-diagnostics");
        AssertOrchestratorExitCode(result, 0);
        AssertOrchestratorStdOutContains(result, "HELPER_ATTACH_DIAG_OK");
        AssertOrchestratorStdOutContains(result, "\"stage\":\"precheck:process-exited\"");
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

    private static async Task<OrchestratorResult> RunOrchestratorAsync(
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
            var stopwatch = Stopwatch.StartNew();
            var result = await SafetyTestPaths.RunProcessAsync(startInfo, TimeSpan.FromSeconds(30));
            stopwatch.Stop();
            var orchestratorResult = new OrchestratorResult(
                result.ExitCode,
                result.StdOut,
                result.StdErr,
                stopwatch.Elapsed.TotalMilliseconds,
                ReadPidFileForDiagnostics(files.PidPath));
            if (requireLingerCleanup)
            {
                var lingerExited = await SafetyTestPaths.WaitForPidFileAndExitAsync(files.OomPidPath, TimeSpan.FromSeconds(5));
                Assert.True(
                    lingerExited,
                    FormatOrchestratorResult(
                        orchestratorResult,
                        $"Lingering descendant process did not exit after Job cleanup. OOM PID file: {ReadPidFileForDiagnostics(files.OomPidPath)}"));
            }

            return orchestratorResult;
        }
        finally
        {
            DeleteDirectoryQuietly(files.TempRoot);
        }
    }

    private static async Task<OrchestratorRawResult> RunOrchestratorRawAsync(string mode)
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
            var stopwatch = Stopwatch.StartNew();
            var result = await SafetyTestPaths.RunProcessRawErrorAsync(startInfo, TimeSpan.FromSeconds(30));
            stopwatch.Stop();
            return new OrchestratorRawResult(
                result.ExitCode,
                result.StdOut,
                result.StdErrBytes,
                stopwatch.Elapsed.TotalMilliseconds,
                ReadPidFileForDiagnostics(files.PidPath));
        }
        finally
        {
            DeleteDirectoryQuietly(files.TempRoot);
        }
    }

    private static async Task<OrchestratorResult> RunBackpressureAsync()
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
            var stopwatch = Stopwatch.StartNew();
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
                stopwatch.Stop();
                return new OrchestratorResult(
                    process.ExitCode,
                    string.Join(Environment.NewLine, stdoutLines) + remainingStdout,
                    stderr,
                    stopwatch.Elapsed.TotalMilliseconds,
                    ReadPidFileForDiagnostics(files.PidPath));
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

                throw new TimeoutException(
                    $"Backpressure orchestrator timed out after {stopwatch.Elapsed.TotalMilliseconds:F1} ms. Child PID file: {ReadPidFileForDiagnostics(files.PidPath)}");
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

    private static void AssertOrchestratorExitCode(OrchestratorResult result, int expected)
    {
        Assert.True(
            result.ExitCode == expected,
            FormatOrchestratorResult(result, $"Expected orchestrator exit code {expected}, actual {result.ExitCode}."));
    }

    private static void AssertOrchestratorStdOutContains(OrchestratorResult result, string expected)
    {
        Assert.True(
            result.StdOut.Contains(expected, StringComparison.Ordinal),
            FormatOrchestratorResult(result, $"Expected orchestrator stdout to contain '{expected}'."));
    }

    private static void AssertOrchestratorStdErrContains(OrchestratorResult result, string expected)
    {
        Assert.True(
            result.StdErr.Contains(expected, StringComparison.Ordinal),
            FormatOrchestratorResult(result, $"Expected orchestrator stderr to contain '{expected}'."));
    }

    private static void AssertOrchestratorStdErrMatches(OrchestratorResult result, string pattern)
    {
        Assert.True(
            Regex.IsMatch(result.StdErr, pattern, RegexOptions.CultureInvariant),
            FormatOrchestratorResult(result, $"Expected orchestrator stderr to match '{pattern}'."));
    }

    private static void AssertRawOrchestratorExitCode(OrchestratorRawResult result, int expected)
    {
        Assert.True(
            result.ExitCode == expected,
            FormatOrchestratorResult(result, $"Expected orchestrator exit code {expected}, actual {result.ExitCode}."));
    }

    private static void AssertRawOrchestratorStdOutContains(OrchestratorRawResult result, string expected)
    {
        Assert.True(
            result.StdOut.Contains(expected, StringComparison.Ordinal),
            FormatOrchestratorResult(result, $"Expected orchestrator stdout to contain '{expected}'."));
    }

    private static void AssertRawOrchestratorCondition(
        OrchestratorRawResult result,
        bool condition,
        string failure)
    {
        Assert.True(condition, FormatOrchestratorResult(result, failure));
    }

    private static string FormatOrchestratorResult(OrchestratorResult result, string failure)
    {
        return string.Concat(
            failure,
            Environment.NewLine,
            "Orchestrator exit code: ",
            result.ExitCode.ToString(CultureInfo.InvariantCulture),
            Environment.NewLine,
            "Orchestrator elapsed ms: ",
            result.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture),
            Environment.NewLine,
            "Child PID file: ",
            result.PidFile,
            Environment.NewLine,
            "----- orchestrator stdout (",
            result.StdOut.Length.ToString(CultureInfo.InvariantCulture),
            " chars) -----",
            Environment.NewLine,
            result.StdOut,
            Environment.NewLine,
            "----- orchestrator stderr (",
            result.StdErr.Length.ToString(CultureInfo.InvariantCulture),
            " chars) -----",
            Environment.NewLine,
            result.StdErr,
            Environment.NewLine,
            "----- end orchestrator output -----");
    }

    private static string FormatOrchestratorResult(OrchestratorRawResult result, string failure)
    {
        return string.Concat(
            failure,
            Environment.NewLine,
            "Orchestrator exit code: ",
            result.ExitCode.ToString(CultureInfo.InvariantCulture),
            Environment.NewLine,
            "Orchestrator elapsed ms: ",
            result.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture),
            Environment.NewLine,
            "Child PID file: ",
            result.PidFile,
            Environment.NewLine,
            "----- orchestrator stdout (",
            result.StdOut.Length.ToString(CultureInfo.InvariantCulture),
            " chars) -----",
            Environment.NewLine,
            result.StdOut,
            Environment.NewLine,
            "----- orchestrator stderr latin1 (",
            result.StdErrBytes.Length.ToString(CultureInfo.InvariantCulture),
            " bytes) -----",
            Environment.NewLine,
            Encoding.Latin1.GetString(result.StdErrBytes),
            Environment.NewLine,
            "----- orchestrator stderr hex -----",
            Environment.NewLine,
            Convert.ToHexString(result.StdErrBytes),
            Environment.NewLine,
            "----- end orchestrator output -----");
    }

    private static string ReadPidFileForDiagnostics(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "<missing>";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"<unreadable: {exception.GetType().Name}: {exception.Message}>";
        }
    }

    private sealed record OrchestratorResult(
        int ExitCode,
        string StdOut,
        string StdErr,
        double ElapsedMs,
        string PidFile);

    private sealed record OrchestratorRawResult(
        int ExitCode,
        string StdOut,
        byte[] StdErrBytes,
        double ElapsedMs,
        string PidFile);
}
