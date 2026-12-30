#requires -Version 7.0
<#
.SYNOPSIS
End-to-end smoke test for the minimal tscs-lsp stdio server.

.DESCRIPTION
Builds (unless -NoBuild is supplied) and launches tscs-lsp over stdio, then checks
JSON-RPC framing, initialize/shutdown/exit, unsaved Full document overlays, TS2322
diagnostics, incremental versions, didClose cleanup, exit status, leftover processes,
and that the on-disk source is never modified by overlay contents.

TODO(core-filesystem-boundary): Full overlay assertions require the Core filesystem
callsite boundary; they were validated on main commit 6106f60. On the older 8b1be4f
base (Session API only) the compiler still read through PhysicalFileSystem, so use
-LifecycleOnly there until 6106f60 or later is applied.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [switch]$NoBuild,

    [switch]$LifecycleOnly,

    [string]$ServerDll = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\eng\process-tree-job.ps1')

$script:Sequence = 0
$script:Notifications = [System.Collections.Generic.List[object]]::new()
$script:Process = $null
$script:Job = $null
$script:Stdout = $null
$script:StderrTask = $null
$script:MaxLspContentLength = 64 * 1024 * 1024

function Assert-True {
    param(
        [Parameter(Mandatory)][bool]$Condition,
        [Parameter(Mandatory)][string]$Message
    )

    if (-not $Condition) {
        throw "Assertion failed: $Message"
    }
}

function Test-JsonProperty {
    param([object]$Object, [string]$Name)

    return $null -ne $Object -and $null -ne $Object.PSObject.Properties[$Name]
}

function Get-JsonProperty {
    param(
        [object]$Object,
        [string]$Name,
        [object]$Default = $null
    )

    if ($null -eq $Object) {
        return $Default
    }

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $Default
    }

    return $property.Value
}

function ConvertTo-FileUri {
    param([Parameter(Mandatory)][string]$Path)

    return ([uri]::new([System.IO.Path]::GetFullPath($Path))).AbsoluteUri
}

function Write-LspFrame {
    param(
        [Parameter(Mandatory)][System.IO.Stream]$Stream,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Message
    )

    $json = $Message | ConvertTo-Json -Depth 32 -Compress
    $payload = [System.Text.UTF8Encoding]::new($false).GetBytes($json)
    $header = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($payload.Length)`r`n`r`n")
    $Stream.Write($header, 0, $header.Length)
    $Stream.Write($payload, 0, $payload.Length)
    $Stream.Flush()
}

function Read-StreamByte {
    param(
        [Parameter(Mandatory)][System.IO.Stream]$Stream,
        [Parameter(Mandatory)][int]$TimeoutMs,
        [int]$ReportedTimeoutMs = 0
    )

    $timeoutLabel = if ($ReportedTimeoutMs -gt 0) { $ReportedTimeoutMs } else { $TimeoutMs }
    $buffer = [byte[]]::new(1)
    $task = $Stream.ReadAsync($buffer, 0, 1)
    $completed = $false
    try {
        $completed = $task.Wait($TimeoutMs)
    }
    catch {
        if ($null -ne $task.Exception) {
            throw $task.Exception.GetBaseException()
        }
        throw
    }
    if (-not $completed) {
        $exceptionGetter = [System.Threading.Tasks.Task].GetProperty('Exception').GetMethod
        $faultObserver = [System.Delegate]::CreateDelegate(
            [System.Func[System.Threading.Tasks.Task, System.AggregateException]],
            $exceptionGetter)
        [void]$task.ContinueWith(
            $faultObserver,
            [System.Threading.CancellationToken]::None,
            [System.Threading.Tasks.TaskContinuationOptions]::OnlyOnFaulted -bor
                [System.Threading.Tasks.TaskContinuationOptions]::ExecuteSynchronously,
            [System.Threading.Tasks.TaskScheduler]::Default)
        throw "Timed out after $timeoutLabel ms waiting for data from tscs-lsp stdout."
    }
    if ($task.IsCanceled) {
        throw 'Reading from tscs-lsp stdout was canceled.'
    }
    if ($task.IsFaulted) {
        throw $task.Exception.GetBaseException()
    }

    if ($task.Result -eq 0) {
        return -1
    }

    return [int]$buffer[0]
}

function Get-LspRemainingTimeoutMs {
    param(
        [Parameter(Mandatory)][DateTime]$Deadline,
        [Parameter(Mandatory)][int]$TimeoutMs,
        [Parameter(Mandatory)][string]$Context
    )

    $remainingMs = ($Deadline - [DateTime]::UtcNow).TotalMilliseconds
    if ($remainingMs -le 0) {
        throw "Timed out after $TimeoutMs ms $Context."
    }

    return [int][Math]::Ceiling($remainingMs)
}

function Read-LspMessage {
    param([int]$TimeoutMs = 30000)

    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    $stream = $script:Stdout
    $headers = [System.Collections.Generic.List[byte]]::new()
    while ($true) {
        $remaining = Get-LspRemainingTimeoutMs -Deadline $deadline -TimeoutMs $TimeoutMs -Context 'waiting for data from tscs-lsp stdout'
        $next = Read-StreamByte -Stream $stream -TimeoutMs $remaining -ReportedTimeoutMs $TimeoutMs
        if ($next -lt 0) {
            if ($headers.Count -eq 0) {
                return $null
            }

            throw 'Unexpected EOF while reading a JSON-RPC header.'
        }

        $headers.Add([byte]$next)
        $count = $headers.Count
        if ($count -ge 4 -and
            $headers[$count - 4] -eq 13 -and
            $headers[$count - 3] -eq 10 -and
            $headers[$count - 2] -eq 13 -and
            $headers[$count - 1] -eq 10) {
            break
        }

        if ($count -ge 2 -and $headers[$count - 2] -eq 10 -and $headers[$count - 1] -eq 10) {
            break
        }

        if ($count -gt 65536) {
            throw 'JSON-RPC header exceeded 65536 bytes.'
        }
    }

    $headerText = [System.Text.Encoding]::ASCII.GetString($headers.ToArray())
    $contentLength = -1
    $seenContentLength = $false
    foreach ($line in ($headerText -split "`r?`n")) {
        if ($line -match '^Content-Length([ \t]*):(.*)$') {
            if ($Matches[1].Length -ne 0) {
                throw "Invalid Content-Length header: $headerText"
            }
            if ($seenContentLength) {
                throw "Duplicate Content-Length header: $headerText"
            }
            $seenContentLength = $true
            $headerValue = $Matches[2]
            if ($headerValue -notmatch '^[ \t]*-?[0-9]+[ \t]*$') {
                throw "Invalid Content-Length header value '$($headerValue.Trim())': $headerText"
            }
            $rawContentLength = $headerValue -replace '^[ \t]+|[ \t]+$', ''
            [long]$parsedContentLength = 0
            $parsed = [long]::TryParse(
                $rawContentLength,
                [System.Globalization.NumberStyles]::Integer,
                [System.Globalization.CultureInfo]::InvariantCulture,
                [ref]$parsedContentLength)
            if (-not $parsed) {
                throw "Invalid Content-Length header value '$rawContentLength': $headerText"
            }
            if ($parsedContentLength -le 0) {
                throw "Content-Length must be positive: $headerText"
            }
            if ($parsedContentLength -gt $script:MaxLspContentLength) {
                throw "Content-Length $parsedContentLength exceeds the $($script:MaxLspContentLength)-byte limit."
            }
            $contentLength = [int]$parsedContentLength
        }
    }

    if ($contentLength -lt 0) {
        throw "Missing Content-Length header: $headerText"
    }

    $payload = [byte[]]::new($contentLength)
    $offset = 0
    while ($offset -lt $contentLength) {
        $chunkSize = [Math]::Min(8192, $contentLength - $offset)
        $chunk = [byte[]]::new($chunkSize)
        $remaining = Get-LspRemainingTimeoutMs -Deadline $deadline -TimeoutMs $TimeoutMs -Context 'waiting for a JSON-RPC payload'
        $task = $stream.ReadAsync($chunk, 0, $chunkSize)
        $completed = $false
        try {
            $completed = $task.Wait($remaining)
        }
        catch {
            if ($null -ne $task.Exception) {
                throw $task.Exception.GetBaseException()
            }
            throw
        }
        if (-not $completed) {
            $exceptionGetter = [System.Threading.Tasks.Task].GetProperty('Exception').GetMethod
            $faultObserver = [System.Delegate]::CreateDelegate(
                [System.Func[System.Threading.Tasks.Task, System.AggregateException]],
                $exceptionGetter)
            [void]$task.ContinueWith(
                $faultObserver,
                [System.Threading.CancellationToken]::None,
                [System.Threading.Tasks.TaskContinuationOptions]::OnlyOnFaulted -bor
                    [System.Threading.Tasks.TaskContinuationOptions]::ExecuteSynchronously,
                [System.Threading.Tasks.TaskScheduler]::Default)
            throw "Timed out after $TimeoutMs ms waiting for a JSON-RPC payload."
        }
        if ($task.IsCanceled) {
            throw 'Reading a JSON-RPC payload was canceled.'
        }
        if ($task.IsFaulted) {
            throw $task.Exception.GetBaseException()
        }

        $read = $task.Result
        if ($read -eq 0) {
            throw 'Unexpected EOF while reading a JSON-RPC payload.'
        }

        [Array]::Copy($chunk, 0, $payload, $offset, $read)
        $offset += $read
    }

    $text = [System.Text.UTF8Encoding]::new($false, $true).GetString($payload)
    try {
        return ($text | ConvertFrom-Json -Depth 64 -ErrorAction Stop)
    }
    catch {
        throw "Server sent invalid JSON: $($_.Exception.Message)"
    }
}

function Send-LspMessage {
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Message)

    Write-LspFrame -Stream $script:Process.StandardInput.BaseStream -Message $Message
}

function Send-LspNotification {
    param(
        [Parameter(Mandatory)][string]$Method,
        [object]$Parameters = $null
    )

    $message = [ordered]@{
        jsonrpc = '2.0'
        method = $Method
    }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }

    Send-LspMessage -Message $message
}

function Send-RawLspStdin {
    param([Parameter(Mandatory)][byte[]]$Bytes)

    $stream = $script:Process.StandardInput.BaseStream
    $stream.Write($Bytes, 0, $Bytes.Length)
    $stream.Flush()
}

function Invoke-LspRequest {
    param(
        [Parameter(Mandatory)][string]$Method,
        [object]$Parameters = $null,
        [int]$TimeoutMs = 30000
    )

    $script:Sequence++
    $id = $script:Sequence
    $message = [ordered]@{
        jsonrpc = '2.0'
        id = $id
        method = $Method
    }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }

    Send-LspMessage -Message $message
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($true) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) {
            throw "Timed out waiting for a response to '$Method'."
        }

        $incoming = Read-LspMessage -TimeoutMs $remaining
        if ($null -eq $incoming) {
            throw "Server exited before responding to '$Method'."
        }

        if ((Test-JsonProperty $incoming 'id') -and
            (Get-JsonProperty $incoming 'id') -eq $id -and
            -not (Test-JsonProperty $incoming 'method')) {
            return $incoming
        }

        $script:Notifications.Add($incoming)
    }
}

function Send-LspRequest {
    param(
        [Parameter(Mandatory)][string]$Method,
        [object]$Parameters = $null
    )

    $script:Sequence++
    $id = $script:Sequence
    $message = [ordered]@{
        jsonrpc = '2.0'
        id = $id
        method = $Method
    }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }

    Send-LspMessage -Message $message
    return $id
}

function Send-LspRequestWithId {
    param(
        [Parameter(Mandatory)][int]$Id,
        [Parameter(Mandatory)][string]$Method,
        [object]$Parameters = $null
    )

    $message = [ordered]@{
        jsonrpc = '2.0'
        id = $Id
        method = $Method
    }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }

    Send-LspMessage -Message $message
}

function Wait-LspResponse {
    param(
        [Parameter(Mandatory)][int]$Id,
        [int]$TimeoutMs = 30000
    )

    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($true) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) {
            throw "Timed out waiting for a response to request id $Id."
        }

        $incoming = Read-LspMessage -TimeoutMs $remaining
        if ($null -eq $incoming) {
            throw "Server exited before responding to request id $Id."
        }

        if ((Test-JsonProperty $incoming 'id') -and
            (Get-JsonProperty $incoming 'id') -eq $Id -and
            -not (Test-JsonProperty $incoming 'method')) {
            return $incoming
        }

        $script:Notifications.Add($incoming)
    }
}

function Wait-PublishDiagnostics {
    param(
        [Parameter(Mandatory)][string]$Uri,
        [object]$ExpectedVersion = $null,
        [switch]$RequireEmpty,
        [int]$TimeoutMs = 15000
    )

    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($true) {
        for ($index = 0; $index -lt $script:Notifications.Count; $index++) {
            $message = $script:Notifications[$index]
            if (-not (Test-JsonProperty $message 'method') -or
                (Get-JsonProperty $message 'method') -ne 'textDocument/publishDiagnostics') {
                continue
            }

            $parameters = Get-JsonProperty $message 'params'
            if ((Get-JsonProperty $parameters 'uri') -ne $Uri) {
                continue
            }

            $versionMatches = $true
            if ($null -ne $ExpectedVersion) {
                $versionMatches = (Test-JsonProperty $parameters 'version') -and
                    (Get-JsonProperty $parameters 'version') -eq $ExpectedVersion
            }

            if (-not $versionMatches) {
                continue
            }

            if ($RequireEmpty) {
                $diagnostics = @(Get-JsonProperty $parameters 'diagnostics' @())
                if ($diagnostics.Count -ne 0) {
                    continue
                }
            }

            $script:Notifications.RemoveAt($index)
            return $message
        }

        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) {
            throw "Timed out waiting for publishDiagnostics for '$Uri' (version '$ExpectedVersion')."
        }

        $incoming = Read-LspMessage -TimeoutMs $remaining
        if ($null -eq $incoming) {
            throw "Server exited while waiting for publishDiagnostics for '$Uri'."
        }

        $script:Notifications.Add($incoming)
    }
}

function Start-LspServer {
    param([Parameter(Mandatory)][string]$DllPath)

    $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $dotnet
    $startInfo.ArgumentList.Add($DllPath)
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    if (-not $process.Start()) {
        throw 'Failed to start tscs-lsp.'
    }
    $job = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($process)

    $script:Sequence = 0
    $script:Notifications.Clear()
    $script:Process = $process
    $script:Job = $job
    $script:Stdout = $process.StandardOutput.BaseStream
    $script:StderrTask = $process.StandardError.ReadToEndAsync()
}

function Get-ServerStderr {
    if ($null -eq $script:StderrTask) {
        return ''
    }

    [void]$script:StderrTask.Wait(2000)
    if ($script:StderrTask.IsCompletedSuccessfully) {
        return $script:StderrTask.Result
    }

    return ''
}

function Stop-LspServer {
    if ($null -eq $script:Process -and $null -eq $script:Job) {
        return
    }

    try {
        if ($null -ne $script:Process) {
            [void](Stop-ProcessTreeBounded -Process $script:Process -Job $script:Job -TimeoutMs 5000)
        }
        elseif ($null -ne $script:Job) {
            try { $script:Job.Dispose() } catch { }
        }
    }
    catch {
        # Best-effort cleanup after an already-failed assertion.
    }
    finally {
        $script:Job = $null
        if ($null -ne $script:Process) {
            try {
                $script:Process.Dispose()
            }
            catch {
            }
        }

        $script:Process = $null
        $script:Stdout = $null
    }
}

function Get-MatchingServerProcessIds {
    param([Parameter(Mandatory)][string]$DllPath)

    try {
        return @(Get-CimInstance Win32_Process -ErrorAction Stop | Where-Object {
            $null -ne $_.CommandLine -and
                $_.CommandLine.IndexOf($DllPath, [StringComparison]::OrdinalIgnoreCase) -ge 0
        } | ForEach-Object { [int]$_.ProcessId })
    }
    catch {
        return @()
    }
}

function Initialize-LspSession {
    param(
        [object]$RootUri = $null,
        [string]$WorkspaceName = 'smoke'
    )

    $initializeParameters = [ordered]@{
        processId = $PID
        clientInfo = [ordered]@{
            name = 'tscs-lsp-smoke'
            version = '1.0.0'
        }
        rootUri = $RootUri
        capabilities = [ordered]@{
            workspace = [ordered]@{
                workspaceFolders = $true
            }
        }
    }
    if ($null -ne $RootUri) {
        $initializeParameters['workspaceFolders'] = @([ordered]@{
            uri = $RootUri
            name = $WorkspaceName
        })
    }
    else {
        $initializeParameters['workspaceFolders'] = $null
    }

    $response = Invoke-LspRequest -Method 'initialize' -Parameters $initializeParameters
    Assert-True (Test-JsonProperty $response 'result') 'initialize response must contain a result.'
    $result = Get-JsonProperty $response 'result'
    $capabilities = Get-JsonProperty $result 'capabilities'
    Assert-True ($null -ne $capabilities) 'initialize result must contain capabilities.'

    $sync = Get-JsonProperty $capabilities 'textDocumentSync'
    $declaresFull = ($sync -is [ValueType]) -and ($sync -eq 1)
    if (-not $declaresFull -and $null -ne $sync) {
        $declaresFull = (Get-JsonProperty $sync 'change' -1) -eq 1
    }
    Assert-True $declaresFull 'textDocumentSync must declare Full (1).'

    $encoding = Get-JsonProperty $capabilities 'positionEncoding' 'utf-16'
    Assert-True ($encoding -eq 'utf-16') 'positionEncoding must be utf-16.'
    Assert-True ((Get-JsonProperty $capabilities 'hoverProvider' $false) -eq $true) 'hoverProvider must be true.'
    Assert-True ((Get-JsonProperty $capabilities 'definitionProvider' $false) -eq $true) 'definitionProvider must be true.'
    Assert-True ((Get-JsonProperty $capabilities 'typeDefinitionProvider' $false) -eq $true) 'typeDefinitionProvider must be true.'
    Assert-True ((Get-JsonProperty $capabilities 'referencesProvider' $false) -eq $true) 'referencesProvider must be true.'
    Assert-True ((Get-JsonProperty $capabilities 'renameProvider' $false) -eq $true) 'renameProvider must be true.'
    $completionProvider = Get-JsonProperty $capabilities 'completionProvider'
    Assert-True ($null -ne $completionProvider) 'completionProvider must be advertised.'
    $completionTriggers = @(Get-JsonProperty $completionProvider 'triggerCharacters' @())
    Assert-True ($completionTriggers -contains '.') 'completionProvider.triggerCharacters must include dot.'
    $signatureProvider = Get-JsonProperty $capabilities 'signatureHelpProvider'
    Assert-True ($null -ne $signatureProvider) 'signatureHelpProvider must be advertised.'
    $signatureTriggers = @(Get-JsonProperty $signatureProvider 'triggerCharacters' @())
    Assert-True ($signatureTriggers -contains '(' -and $signatureTriggers -contains ',') 'signatureHelpProvider.triggerCharacters must include ( and ,.'

    Send-LspNotification -Method 'initialized' -Parameters ([ordered]@{})
}

function Assert-LspError {
    param(
        [Parameter(Mandatory)][object]$Response,
        [Parameter(Mandatory)][int]$Code,
        [Parameter(Mandatory)][string]$Context
    )

    Assert-True (-not (Test-JsonProperty $Response 'result')) "$Context must not contain a result."
    $errorResponse = Get-JsonProperty $Response 'error'
    Assert-True ($null -ne $errorResponse) "$Context must contain an error object."
    $actualCode = Get-JsonProperty $errorResponse 'code'
    Assert-True ($actualCode -eq $Code) "$Context expected error code $Code, got $actualCode."
}

function Assert-NoLspMessage {
    param([int]$TimeoutMs = 1000)

    $buffer = [byte[]]::new(1)
    $cts = [System.Threading.CancellationTokenSource]::new($TimeoutMs)
    try {
        $task = $script:Stdout.ReadAsync($buffer, 0, 1, $cts.Token)
        try {
            [void]$task.Wait()
        }
        catch {
        }

        if ($task.IsCanceled) {
            return
        }

        if ($task.IsFaulted) {
            if ($script:Process.HasExited) {
                throw 'Server exited while asserting that no LSP message would be emitted.'
            }

            throw $task.Exception.GetBaseException()
        }

        if ($task.Result -eq 0) {
            throw 'Server exited while asserting that no LSP message would be emitted.'
        }

        throw "Unexpected LSP stdout byte received: 0x$($buffer[0].ToString('X2'))"
    }
    finally {
        $cts.Dispose()
    }
}

function Read-LspRemainingFrames {
    param(
        [int]$TimeoutMs = 2000,
        [int]$MaxFrames = 1024
    )

    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    $frameCount = 0
    while ($true) {
        $remainingMs = ($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remainingMs -le 0) {
            throw "Timed out after $TimeoutMs ms draining tscs-lsp stdout to EOF."
        }

        $frame = Read-LspMessage -TimeoutMs ([int][Math]::Ceiling($remainingMs))
        if ($null -eq $frame) {
            $unexpectedResponses = @($script:Notifications | Where-Object {
                (Test-JsonProperty $_ 'id') -and -not (Test-JsonProperty $_ 'method')
            })
            if ($unexpectedResponses.Count -gt 0) {
                $ids = @($unexpectedResponses | ForEach-Object { Get-JsonProperty $_ 'id' }) -join ', '
                throw "Unexpected LSP response frame(s) remained unread after exit (ids: $ids)."
            }
            return $frameCount
        }

        $frameCount++
        if ($frameCount -gt $MaxFrames) {
            throw "Exceeded $MaxFrames trailing LSP frames while draining tscs-lsp stdout."
        }
        $script:Notifications.Add($frame)

        $jsonRpc = Get-JsonProperty $frame 'jsonrpc'
        if ($jsonRpc -ne '2.0') {
            throw "Trailing LSP frame after exit has invalid jsonrpc version: $($frame | ConvertTo-Json -Compress -Depth 8)"
        }
        if (Test-JsonProperty $frame 'id') {
            $id = Get-JsonProperty $frame 'id'
            throw "Unexpected LSP message with id $id after exit."
        }

        $method = Get-JsonProperty $frame 'method'
        if (-not ($method -is [string]) -or [string]::IsNullOrWhiteSpace($method)) {
            throw "Invalid trailing LSP frame after exit: $($frame | ConvertTo-Json -Compress -Depth 8)"
        }
    }
}

function Send-LspExitAndWait {
    param(
        [int]$ExpectedExitCode = 0,
        [int]$TimeoutMs = 5000,
        [int]$DrainTimeoutMs = 2000
    )

    Send-LspNotification -Method 'exit' -Parameters $null
    try {
        $script:Process.StandardInput.BaseStream.Close()
    }
    catch {
    }

    if (-not $script:Process.WaitForExit($TimeoutMs)) {
        throw "tscs-lsp did not exit within $TimeoutMs ms after the exit notification."
    }

    $exitCode = $script:Process.ExitCode
    $stderr = Get-ServerStderr
    Assert-True ($exitCode -eq $ExpectedExitCode) "tscs-lsp exited with code $exitCode, expected $ExpectedExitCode. stderr: $stderr"
    Assert-True ($script:Process.HasExited) 'tscs-lsp process must have exited.'
    [void](Read-LspRemainingFrames -TimeoutMs $DrainTimeoutMs)
    return $exitCode
}

function Close-LspStdinAndWait {
    param(
        [int]$ExpectedExitCode = 1,
        [int]$TimeoutMs = 5000
    )

    try {
        $script:Process.StandardInput.BaseStream.Close()
    }
    catch {
    }

    if (-not $script:Process.WaitForExit($TimeoutMs)) {
        throw "tscs-lsp did not exit within $TimeoutMs ms after stdin closed."
    }

    $exitCode = $script:Process.ExitCode
    $stderr = Get-ServerStderr
    Assert-True ($exitCode -eq $ExpectedExitCode) "tscs-lsp exited with code $exitCode, expected $ExpectedExitCode. stderr: $stderr"
    Assert-True ($script:Process.HasExited) 'tscs-lsp process must have exited.'
    [void](Read-LspRemainingFrames -TimeoutMs 2000)
    return $exitCode
}

function Complete-LspSession {
    $shutdown = Invoke-LspRequest -Method 'shutdown' -Parameters $null
    Assert-True (Test-JsonProperty $shutdown 'result') 'shutdown response must contain result: null.'
    Assert-True ($null -eq (Get-JsonProperty $shutdown 'result')) 'shutdown result must be null.'

    [void](Send-LspExitAndWait -ExpectedExitCode 0)
}

function Invoke-LifecycleRegressions {
    param([Parameter(Mandatory)][string]$DllPath)

    Start-LspServer -DllPath $DllPath
    $preInitializeShutdown = Invoke-LspRequest -Method 'shutdown' -Parameters $null
    Assert-LspError $preInitializeShutdown -32002 'shutdown before initialize'

    Send-LspNotification -Method 'initialized' -Parameters ([ordered]@{})
    Assert-NoLspMessage -TimeoutMs 300

    Initialize-LspSession
    $secondInitialize = Invoke-LspRequest -Method 'initialize' -Parameters ([ordered]@{
        capabilities = [ordered]@{}
    })
    Assert-LspError $secondInitialize -32600 'second initialize'

    $shutdown = Invoke-LspRequest -Method 'shutdown' -Parameters $null
    Assert-True (Test-JsonProperty $shutdown 'result') 'shutdown response must contain result: null.'
    Assert-True ($null -eq (Get-JsonProperty $shutdown 'result')) 'shutdown result must be null.'

    $afterShutdown = Invoke-LspRequest -Method 'initialize' -Parameters ([ordered]@{
        capabilities = [ordered]@{}
    })
    Assert-LspError $afterShutdown -32600 'request after shutdown'
    [void](Send-LspExitAndWait -ExpectedExitCode 0)
    Stop-LspServer

    Start-LspServer -DllPath $DllPath
    Initialize-LspSession
    [void](Send-LspExitAndWait -ExpectedExitCode 1)
    Stop-LspServer
    Write-Host 'PASS: lifecycle state-machine and exit-code regressions.'
}

function Invoke-AbruptTerminationRegressions {
    param([Parameter(Mandatory)][string]$DllPath)

    Start-LspServer -DllPath $DllPath
    [void](Close-LspStdinAndWait -ExpectedExitCode 1)
    Stop-LspServer

    Start-LspServer -DllPath $DllPath
    $headerText = 'Content-Length: 40' + [char]13 + [char]10 + [char]13 + [char]10
    $header = [System.Text.Encoding]::ASCII.GetBytes($headerText)
    $body = [System.Text.Encoding]::UTF8.GetBytes('{"jsonrpc":"2.0","id":')
    $frame = [byte[]]::new($header.Length + $body.Length)
    [Array]::Copy($header, 0, $frame, 0, $header.Length)
    [Array]::Copy($body, 0, $frame, $header.Length, $body.Length)
    Send-RawLspStdin -Bytes $frame
    [void](Close-LspStdinAndWait -ExpectedExitCode 1)
    Stop-LspServer

    Start-LspServer -DllPath $DllPath
    Initialize-LspSession
    $shutdown = Invoke-LspRequest -Method 'shutdown' -Parameters $null
    Assert-True ($null -eq (Get-JsonProperty $shutdown 'result')) 'shutdown result must be null before EOF.'
    [void](Close-LspStdinAndWait -ExpectedExitCode 1)
    Stop-LspServer
    Write-Host 'PASS: abrupt EOF and truncated-frame exit-code regressions.'
}

function Invoke-DiskCloseRegressions {
    param(
        [Parameter(Mandatory)][string]$DllPath,
        [Parameter(Mandatory)][string]$ParentDirectory
    )

    $projectDirectory = Join-Path $ParentDirectory 'reg-disk-close'
    $sourceDirectory = Join-Path $projectDirectory 'src'
    [void][System.IO.Directory]::CreateDirectory($sourceDirectory)
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $tsconfigPath = Join-Path $projectDirectory 'tsconfig.json'
    $aPath = Join-Path $sourceDirectory 'a.ts'
    $bPath = Join-Path $sourceDirectory 'b.ts'
    $diskError = 'export const diskValue: number = "disk error";'
    $diskCleanB = 'export const other: number = 1;'
    $fixedOverlay = 'export const diskValue: number = 1;'
    $errorOverlayB = 'export const other: number = "overlay error";'
    [System.IO.File]::WriteAllText(
        $tsconfigPath,
        '{"compilerOptions":{"strict":true,"noEmit":true},"include":["src/**/*.ts"]}',
        $utf8NoBom)
    [System.IO.File]::WriteAllText($aPath, $diskError, $utf8NoBom)
    [System.IO.File]::WriteAllText($bPath, $diskCleanB, $utf8NoBom)
    $aHash = (Get-FileHash -LiteralPath $aPath -Algorithm SHA256).Hash
    $bHash = (Get-FileHash -LiteralPath $bPath -Algorithm SHA256).Hash

    $rootUri = ConvertTo-FileUri $projectDirectory
    $aUri = ConvertTo-FileUri $aPath
    $bUri = ConvertTo-FileUri $bPath

    Start-LspServer -DllPath $DllPath
    Initialize-LspSession -RootUri $rootUri -WorkspaceName 'disk-close-single'
    Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{
            uri = $aUri
            languageId = 'typescript'
            version = 1
            text = $fixedOverlay
        }
    })
    $openDiagnostics = Wait-PublishDiagnostics -Uri $aUri -ExpectedVersion 1
    Assert-True (@(Get-JsonProperty $openDiagnostics.params 'diagnostics' @()).Count -eq 0) 'Fixed overlay should hide disk TS2322.'
    Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $aUri }
    })
    $restored = Wait-PublishDiagnostics -Uri $aUri
    $restoredItems = @(Get-JsonProperty $restored.params 'diagnostics' @())
    $restoredTs2322 = @($restoredItems | Where-Object {
        $code = Get-JsonProperty $_ 'code'
        $code -eq 2322 -or "$code" -eq 'TS2322' -or "$code" -eq '2322'
    }) | Select-Object -First 1
    Assert-True ($null -ne $restoredTs2322) 'Last didClose must restore on-disk TS2322 diagnostics.'
    Assert-True (-not (Test-JsonProperty $restored.params 'version')) 'Closed-document disk diagnostics must not carry an open-document version.'
    Complete-LspSession
    Stop-LspServer

    Start-LspServer -DllPath $DllPath
    Initialize-LspSession -RootUri $rootUri -WorkspaceName 'disk-close-multi'
    Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{
            uri = $aUri
            languageId = 'typescript'
            version = 1
            text = $fixedOverlay
        }
    })
    $firstOpen = Wait-PublishDiagnostics -Uri $aUri -ExpectedVersion 1
    Assert-True (@(Get-JsonProperty $firstOpen.params 'diagnostics' @()).Count -eq 0) 'First overlay should start clean.'
    Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{
            uri = $bUri
            languageId = 'typescript'
            version = 1
            text = $errorOverlayB
        }
    })
    $secondOpen = Wait-PublishDiagnostics -Uri $bUri -ExpectedVersion 1
    Assert-True (@(Get-JsonProperty $secondOpen.params 'diagnostics' @()).Count -gt 0) 'Second overlay should report TS2322.'
    $script:Notifications.Clear()

    Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $aUri }
    })
    $multiRestored = Wait-PublishDiagnostics -Uri $aUri
    $multiItems = @(Get-JsonProperty $multiRestored.params 'diagnostics' @())
    Assert-True (@($multiItems | Where-Object { (Get-JsonProperty $_ 'code') -eq 2322 }).Count -gt 0) 'Closing one of two documents must restore its disk TS2322.'
    $script:Notifications.Clear()

    Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $bUri }
    })
    $lastDisk = Wait-PublishDiagnostics -Uri $aUri -RequireEmpty
    Assert-True (@(Get-JsonProperty $lastDisk.params 'diagnostics' @()).Count -eq 0) 'Retiring the last document must clear diagnostics previously published for other closed files.'
    $lastClosed = Wait-PublishDiagnostics -Uri $bUri -RequireEmpty
    Assert-True (@(Get-JsonProperty $lastClosed.params 'diagnostics' @()).Count -eq 0) 'Last closed clean file must publish empty disk diagnostics.'
    Complete-LspSession
    Stop-LspServer

    Assert-True ((Get-FileHash -LiteralPath $aPath -Algorithm SHA256).Hash -eq $aHash) 'Disk error source changed during didClose regressions.'
    Assert-True ((Get-FileHash -LiteralPath $bPath -Algorithm SHA256).Hash -eq $bHash) 'Disk second source changed during didClose regressions.'
    Write-Host 'PASS: single-document and multi-document didClose disk-restoration regressions.'
}

function Invoke-HoverRegressions {
    param(
        [Parameter(Mandatory)][string]$DllPath,
        [Parameter(Mandatory)][string]$ParentDirectory
    )

    $projectDirectory = Join-Path $ParentDirectory 'reg-hover'
    $sourceDirectory = Join-Path $projectDirectory 'src'
    [void][System.IO.Directory]::CreateDirectory($sourceDirectory)
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $tsconfigPath = Join-Path $projectDirectory 'tsconfig.json'
    $sourcePath = Join-Path $sourceDirectory 'a.ts'
    [System.IO.File]::WriteAllText(
        $tsconfigPath,
        '{"compilerOptions":{"strict":true,"noEmit":true,"lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}',
        $utf8NoBom)
    [System.IO.File]::WriteAllText($sourcePath, 'export const value: number = 1;', $utf8NoBom)

    $emoji = [char]::ConvertFromUtf32(0x1F600)
    $prefix = "/*$emoji*/ "
    $valueStart = $prefix.Length + 'export const '.Length
    $filler = (0..299 | ForEach-Object { 'const filler{0}: number = {0};' -f $_ }) -join "`n"
    $numberSource = $prefix + 'export const value: number = 1;' + "`n" + $filler + "`n"
    $stringSource = $prefix + 'export const value: string = "ok";' + "`n" + $filler + "`n"
    $rootUri = ConvertTo-FileUri $projectDirectory
    $sourceUri = ConvertTo-FileUri $sourcePath
    $hoverParameters = [ordered]@{
        textDocument = [ordered]@{ uri = $sourceUri }
        position = [ordered]@{ line = 0; character = $valueStart + 1 }
    }

    function Assert-HoverResult {
        param(
            [Parameter(Mandatory)][object]$Response,
            [Parameter(Mandatory)][string]$ExpectedText,
            [Parameter(Mandatory)][string]$Context
        )

        Assert-True (Test-JsonProperty $Response 'result') "$Context must contain result."
        $result = Get-JsonProperty $Response 'result'
        Assert-True ($null -ne $result) "$Context must return a hover object."
        $contents = Get-JsonProperty $result 'contents'
        Assert-True ((Get-JsonProperty $contents 'kind') -eq 'plaintext') "$Context must return plaintext MarkupContent."
        Assert-True ((Get-JsonProperty $contents 'value') -eq $ExpectedText) "$Context hover text mismatch."
        $range = Get-JsonProperty $result 'range'
        $start = Get-JsonProperty $range 'start'
        $end = Get-JsonProperty $range 'end'
        Assert-True ((Get-JsonProperty $start 'line' -1) -eq 0) "$Context range start line mismatch."
        Assert-True ((Get-JsonProperty $start 'character' -1) -eq $valueStart) "$Context range start character mismatch."
        Assert-True ((Get-JsonProperty $end 'line' -1) -eq 0) "$Context range end line mismatch."
        Assert-True ((Get-JsonProperty $end 'character' -1) -eq $valueStart + 5) "$Context range end character mismatch."
    }

    function Assert-NullHoverResult {
        param(
            [Parameter(Mandatory)][object]$Response,
            [Parameter(Mandatory)][string]$Context
        )

        Assert-True (Test-JsonProperty $Response 'result') "$Context must contain result."
        Assert-True ($null -eq (Get-JsonProperty $Response 'result')) "$Context must return null."
    }

    try {
        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'hover-frontier'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                languageId = 'typescript'
                version = 1
                text = $numberSource
            }
        })

        $numberHover = Invoke-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters
        Assert-HoverResult $numberHover 'value: number' 'initial open hover'

        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri; version = 2 }
            contentChanges = @([ordered]@{ text = $stringSource })
        })
        $stringHover = Invoke-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters
        Assert-HoverResult $stringHover 'value: string' 'post-didChange frontier hover'

        $endPosition = [ordered]@{ textDocument = [ordered]@{ uri = $sourceUri }; position = [ordered]@{ line = 0; character = $valueStart + 5 } }
        Assert-NullHoverResult (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $endPosition) 'exclusive range end hover'
        $outOfRange = [ordered]@{ textDocument = [ordered]@{ uri = $sourceUri }; position = [ordered]@{ line = 999; character = 0 } }
        Assert-NullHoverResult (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $outOfRange) 'out-of-range line hover'
        $negative = [ordered]@{ textDocument = [ordered]@{ uri = $sourceUri }; position = [ordered]@{ line = 0; character = -1 } }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $negative) -32602 'negative character hover'
        $malformed = [ordered]@{ textDocument = [ordered]@{ uri = $sourceUri } }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $malformed) -32602 'missing position hover'
        $missingTextDocument = [ordered]@{ position = [ordered]@{ line = 0; character = 0 } }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $missingTextDocument) -32602 'missing textDocument hover'
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $null) -32602 'missing params hover'

        [void](Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 2)
        Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri }
        })
        Assert-NullHoverResult (Invoke-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters) 'closed document hover'
        Complete-LspSession
        Stop-LspServer

        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'hover-cancel'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri; languageId = 'typescript'; version = 1; text = $numberSource }
        })
        [void](Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 1)
        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri; version = 3 }
            contentChanges = @([ordered]@{ text = $stringSource })
        })
        $cancelId = Send-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters
        Send-LspNotification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = $cancelId })
        $cancelResponse = Wait-LspResponse -Id $cancelId
        Assert-LspError $cancelResponse -32800 'cancelled hover'
        Send-LspNotification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = 999999 })
        $afterCancelHover = Invoke-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters
        Assert-HoverResult $afterCancelHover 'value: string' 'hover after cancellation'
        Complete-LspSession
        Stop-LspServer

        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'hover-shutdown'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri; languageId = 'typescript'; version = 1; text = $numberSource }
        })
        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $sourceUri; version = 2 }
            contentChanges = @([ordered]@{ text = $stringSource })
        })
        $pendingHoverId = Send-LspRequest -Method 'textDocument/hover' -Parameters $hoverParameters
        $shutdownId = Send-LspRequest -Method 'shutdown' -Parameters $null
        $shutdownResponse = Wait-LspResponse -Id $shutdownId
        Assert-True ($null -eq (Get-JsonProperty $shutdownResponse 'result')) 'shutdown during hover must return null result.'
        $lateHover = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and (Get-JsonProperty $_ 'id') -eq $pendingHoverId
        })
        Assert-True ($lateHover.Count -eq 0) 'hover response must be suppressed after shutdown.'
        [void](Send-LspExitAndWait -ExpectedExitCode 0)
        $lateHoverAfterExit = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and (Get-JsonProperty $_ 'id') -eq $pendingHoverId
        })
        Assert-True ($lateHoverAfterExit.Count -eq 0) 'hover response must remain suppressed through exit drain.'
        Stop-LspServer
    }
    finally {
        Stop-LspServer
    }

    Write-Host 'PASS: hover protocol, document-frontier, invalid/closed, cancel and shutdown regressions.'
}

function Invoke-CoreQueryRegressions {
    param(
        [Parameter(Mandatory)][string]$DllPath,
        [Parameter(Mandatory)][string]$ParentDirectory
    )

    $projectDirectory = Join-Path $ParentDirectory 'reg-core-query'
    $sourceDirectory = Join-Path $projectDirectory 'src'
    [void][System.IO.Directory]::CreateDirectory($sourceDirectory)
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $tsconfigPath = Join-Path $projectDirectory 'tsconfig.json'
    $modelPath = Join-Path $sourceDirectory 'model.ts'
    $mainPath = Join-Path $sourceDirectory 'main.ts'
    $modelSource = @'
export interface User { id: number; }
export const userCount: number = 2;
export function loadUser(user: User): User { return user; }
'@
    $mainSource = @'
import { User, userCount, loadUser } from "./model";
/*😀*/ const current: User = loadUser({ id: userCount });
current;
loadUser;
user
function hidden() {
    const localOnly = 1;
    lo
}
'@
    [System.IO.File]::WriteAllText(
        $tsconfigPath,
        '{"compilerOptions":{"strict":true,"noEmit":true,"module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}',
        $utf8NoBom)
    [System.IO.File]::WriteAllText($modelPath, $modelSource, $utf8NoBom)
    [System.IO.File]::WriteAllText($mainPath, $mainSource, $utf8NoBom)
    $originalModel = [System.IO.File]::ReadAllText($modelPath)
    $originalMain = [System.IO.File]::ReadAllText($mainPath)
    $rootUri = ConvertTo-FileUri $projectDirectory
    $modelUri = ConvertTo-FileUri $modelPath
    $mainUri = ConvertTo-FileUri $mainPath
    $lines = $mainSource -split "`n"
    $modelLines = $modelSource -split "`n"
    $countUse = @{ line = 1; character = $lines[1].IndexOf('userCount') + 2 }
    $currentUse = @{ line = 2; character = $lines[2].IndexOf('current') + 1 }
    $typeReference = @{ line = 1; character = $lines[1].IndexOf('User ') + 1 }

    function New-PositionParameters {
        param([string]$Uri, [hashtable]$Position)
        return [ordered]@{
            textDocument = [ordered]@{ uri = $Uri }
            position = [ordered]@{ line = $Position.line; character = $Position.character }
        }
    }

    function Assert-LocationRange {
        param([object]$Location, [string]$Uri, [int]$Line, [int]$Character, [int]$Length, [string]$Context)
        Assert-True ((Get-JsonProperty $Location 'uri') -eq $Uri) "$Context URI mismatch."
        $range = Get-JsonProperty $Location 'range'
        $start = Get-JsonProperty $range 'start'
        $end = Get-JsonProperty $range 'end'
        Assert-True ((Get-JsonProperty $start 'line' -1) -eq $Line) "$Context start line mismatch."
        Assert-True ((Get-JsonProperty $start 'character' -1) -eq $Character) "$Context start character mismatch."
        Assert-True ((Get-JsonProperty $end 'line' -1) -eq $Line) "$Context end line mismatch."
        Assert-True ((Get-JsonProperty $end 'character' -1) -eq $Character + $Length) "$Context end character mismatch."
    }

    try {
        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'core-query'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $mainUri
                languageId = 'typescript'
                version = 1
                text = $mainSource
            }
        })
        [void](Wait-PublishDiagnostics -Uri $mainUri -ExpectedVersion 1)

        $definition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters (New-PositionParameters $mainUri $countUse)
        $definitionLocations = @(Get-JsonProperty $definition 'result' @())
        Assert-True ($definitionLocations.Count -eq 1) 'definition must return one model location.'
        Assert-LocationRange $definitionLocations[0] $modelUri 1 ($modelLines[1].IndexOf('userCount')) 9 'userCount definition'

        $typeDefinition = Invoke-LspRequest -Method 'textDocument/typeDefinition' -Parameters (New-PositionParameters $mainUri $currentUse)
        $typeLocations = @(Get-JsonProperty $typeDefinition 'result' @())
        Assert-True ($typeLocations.Count -eq 1) 'typeDefinition must return one interface location.'
        Assert-LocationRange $typeLocations[0] $modelUri 0 ($modelLines[0].IndexOf('User')) 4 'current typeDefinition'

        $typeReferenceDefinition = Invoke-LspRequest -Method 'textDocument/typeDefinition' -Parameters (New-PositionParameters $mainUri $typeReference)
        $typeReferenceLocations = @(Get-JsonProperty $typeReferenceDefinition 'result' @())
        Assert-True ($typeReferenceLocations.Count -eq 1) 'typeDefinition on a type reference must return the interface.'
        Assert-LocationRange $typeReferenceLocations[0] $modelUri 0 ($modelLines[0].IndexOf('User')) 4 'type reference typeDefinition'

        $referencesWithoutDeclaration = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
            context = [ordered]@{ includeDeclaration = $false }
        }
        $referenceResult = Invoke-LspRequest -Method 'textDocument/references' -Parameters $referencesWithoutDeclaration
        $referenceLocations = @(Get-JsonProperty $referenceResult 'result' @())
        Assert-True ($referenceLocations.Count -eq 2) "references(includeDeclaration=false) must return 2 locations, got $($referenceLocations.Count)."

        $referencesWithoutDeclaration['context']['includeDeclaration'] = $true
        $referenceWithDeclarationResult = Invoke-LspRequest -Method 'textDocument/references' -Parameters $referencesWithoutDeclaration
        $referenceWithDeclaration = @(Get-JsonProperty $referenceWithDeclarationResult 'result' @())
        Assert-True ($referenceWithDeclaration.Count -eq 3) "references(includeDeclaration=true) must return 3 locations, got $($referenceWithDeclaration.Count)."

        $renameParameters = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
            newName = 'totalUsers'
        }
        $rename = Invoke-LspRequest -Method 'textDocument/rename' -Parameters $renameParameters
        $renameResult = Get-JsonProperty $rename 'result'
        $changes = Get-JsonProperty $renameResult 'changes'
        Assert-True ($null -ne $changes) 'rename must return WorkspaceEdit.changes.'
        $changeProperties = @($changes.PSObject.Properties)
        Assert-True ($changeProperties.Count -eq 2) "rename must touch two files, got $($changeProperties.Count)."
        $editCount = 0
        foreach ($property in $changeProperties) {
            $editCount += @($property.Value).Count
            foreach ($edit in @($property.Value)) {
                Assert-True ((Get-JsonProperty $edit 'newText') -eq 'totalUsers') 'rename edit newText mismatch.'
            }
        }
        Assert-True ($editCount -eq 3) "rename must return 3 edits, got $editCount."
        Assert-True ([System.IO.File]::ReadAllText($modelPath) -eq $originalModel) 'rename must not write model.ts to disk.'
        Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $originalMain) 'rename must not write main.ts to disk.'

        $completion = Invoke-LspRequest -Method 'textDocument/completion' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = 4; character = 4 }
        })
        $completionResult = Get-JsonProperty $completion 'result'
        Assert-True ($null -ne $completionResult) 'completion must return a CompletionList.'
        $completionItems = @(Get-JsonProperty $completionResult 'items' @())
        Assert-True ($completionItems.Count -eq 1) "completion must return one imported item, got $($completionItems.Count)."
        Assert-True ((Get-JsonProperty $completionItems[0] 'label') -eq 'userCount') 'completion label mismatch.'
        Assert-True ((Get-JsonProperty $completionItems[0] 'kind') -eq 21) 'imported const completion kind must be Constant (21).'
        $completionEdit = Get-JsonProperty $completionItems[0] 'textEdit'
        $completionRange = Get-JsonProperty $completionEdit 'range'
        Assert-True ((Get-JsonProperty (Get-JsonProperty $completionRange 'start') 'line') -eq 4) 'completion start line mismatch.'
        Assert-True ((Get-JsonProperty (Get-JsonProperty $completionRange 'start') 'character') -eq 0) 'completion start character mismatch.'
        Assert-True ((Get-JsonProperty (Get-JsonProperty $completionRange 'end') 'character') -eq 4) 'completion end character mismatch.'
        Assert-True ((Get-JsonProperty $completionEdit 'newText') -eq 'userCount') 'completion textEdit newText mismatch.'

        $signatureLine = $lines[1]
        $signatureCharacter = $signatureLine.IndexOf('loadUser') + 'loadUser('.Length
        $signature = Invoke-LspRequest -Method 'textDocument/signatureHelp' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = 1; character = $signatureCharacter }
        })
        $signatureResult = Get-JsonProperty $signature 'result'
        Assert-True ($null -ne $signatureResult) 'signatureHelp must return a result.'
        $signatureEntries = @(Get-JsonProperty $signatureResult 'signatures' @())
        Assert-True ($signatureEntries.Count -eq 1) "signatureHelp must return one signature, got $($signatureEntries.Count)."
        Assert-True (([string](Get-JsonProperty $signatureEntries[0] 'label' '')) -like 'loadUser(user: User)*') 'signatureHelp label mismatch.'
        Assert-True ((Get-JsonProperty $signatureResult 'activeParameter' -1) -eq 0) 'signatureHelp activeParameter must be 0.'

        $queryMethods = @(
            'textDocument/hover',
            'textDocument/definition',
            'textDocument/typeDefinition',
            'textDocument/references',
            'textDocument/rename',
            'textDocument/completion',
            'textDocument/signatureHelp'
        )
        foreach ($method in $queryMethods) {
            $missingDocumentParameters = [ordered]@{
                position = [ordered]@{ line = 0; character = 0 }
            }
            $negativePositionParameters = [ordered]@{
                textDocument = [ordered]@{ uri = $mainUri }
                position = [ordered]@{ line = -1; character = 0 }
            }
            if ($method -eq 'textDocument/references') {
                $missingDocumentParameters['context'] = [ordered]@{ includeDeclaration = $true }
                $negativePositionParameters['context'] = [ordered]@{ includeDeclaration = $true }
            }
            elseif ($method -eq 'textDocument/rename') {
                $missingDocumentParameters['newName'] = 'renamedUser'
                $negativePositionParameters['newName'] = 'renamedUser'
            }

            Assert-LspError (Invoke-LspRequest -Method $method -Parameters $missingDocumentParameters) -32602 "$method missing textDocument"
            Assert-LspError (Invoke-LspRequest -Method $method -Parameters $negativePositionParameters) -32602 "$method negative position"
        }

        $missingReferenceContext = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
        }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/references' -Parameters $missingReferenceContext) -32602 'references missing context'
        $invalidReferenceContext = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
            context = [ordered]@{ includeDeclaration = 'yes' }
        }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/references' -Parameters $invalidReferenceContext) -32602 'references non-boolean includeDeclaration'

        $missingRenameNewName = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
        }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/rename' -Parameters $missingRenameNewName) -32602 'rename missing newName'
        $nonStringRenameNewName = [ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
            newName = 42
        }
        Assert-LspError (Invoke-LspRequest -Method 'textDocument/rename' -Parameters $nonStringRenameNewName) -32602 'rename non-string newName'

        $invalidDefinition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = 999; character = 0 }
        })
        Assert-True ($null -eq (Get-JsonProperty $invalidDefinition 'result')) 'invalid definition position must return null.'
        Complete-LspSession
        Stop-LspServer

        $filler = (0..299 | ForEach-Object { 'const queryFiller{0}: number = {0};' -f $_ }) -join "`n"
        $slowSource = $mainSource + "`n" + $filler + "`n"
        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'core-query-cancel'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 1; text = $mainSource }
        })
        [void](Wait-PublishDiagnostics -Uri $mainUri -ExpectedVersion 1)
        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri; version = 2 }
            contentChanges = @([ordered]@{ text = $slowSource })
        })
        $cancelId = Send-LspRequest -Method 'textDocument/references' -Parameters $referencesWithoutDeclaration
        Send-LspNotification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = $cancelId })
        $cancelResponse = Wait-LspResponse -Id $cancelId
        Assert-LspError $cancelResponse -32800 'cancelled references request'
        $afterCancelDefinition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters (New-PositionParameters $mainUri $countUse)
        Assert-True (@(Get-JsonProperty $afterCancelDefinition 'result' @()).Count -eq 1) 'definition must work after cancelled query.'
        Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
        })
        $closedDefinition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters (New-PositionParameters $mainUri $countUse)
        Assert-True ($null -eq (Get-JsonProperty $closedDefinition 'result')) 'closed document definition must return null.'
        $closedRename = Invoke-LspRequest -Method 'textDocument/rename' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = $countUse.character }
            newName = 'renamedUser'
        })
        Assert-True ($null -eq (Get-JsonProperty $closedRename 'result')) 'closed document rename must return null.'
        $invalidClosedDefinition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri }
            position = [ordered]@{ line = $countUse.line; character = -1 }
        })
        Assert-LspError $invalidClosedDefinition -32602 'malformed closed document definition'

        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 3; text = $mainSource }
        })
        [void](Wait-PublishDiagnostics -Uri $mainUri -ExpectedVersion 3)
        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{ uri = $mainUri; version = 4 }
            contentChanges = @([ordered]@{ text = $slowSource })
        })
        $pendingReferenceId = Send-LspRequest -Method 'textDocument/references' -Parameters $referencesWithoutDeclaration
        $shutdownId = Send-LspRequest -Method 'shutdown' -Parameters $null
        $shutdownResponse = Wait-LspResponse -Id $shutdownId
        Assert-True ($null -eq (Get-JsonProperty $shutdownResponse 'result')) 'shutdown during query must return null result.'
        $afterShutdownDefinition = Invoke-LspRequest -Method 'textDocument/definition' -Parameters (New-PositionParameters $mainUri $countUse)
        Assert-LspError $afterShutdownDefinition -32600 'definition request after shutdown'
        $lateQuery = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and (Get-JsonProperty $_ 'id') -eq $pendingReferenceId
        })
        Assert-True ($lateQuery.Count -eq 0) 'query response must be suppressed after shutdown.'
        [void](Send-LspExitAndWait -ExpectedExitCode 0)
        $lateQueryAfterExit = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and (Get-JsonProperty $_ 'id') -eq $pendingReferenceId
        })
        Assert-True ($lateQueryAfterExit.Count -eq 0) 'query response must remain suppressed through exit drain.'
        Stop-LspServer
    }
    finally {
        Stop-LspServer
    }

    Write-Host 'PASS: Core query definition/typeDefinition/references/rename, completion, signatureHelp, and cancellation regressions.'
}

function Invoke-DuplicateRequestIdRegressions {
    param(
        [Parameter(Mandatory)][string]$DllPath,
        [Parameter(Mandatory)][string]$ParentDirectory
    )

    $projectDirectory = Join-Path $ParentDirectory 'reg-duplicate-id'
    $sourceDirectory = Join-Path $projectDirectory 'src'
    [void][System.IO.Directory]::CreateDirectory($sourceDirectory)
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $tsconfigPath = Join-Path $projectDirectory 'tsconfig.json'
    $sourcePath = Join-Path $sourceDirectory 'main.ts'
    $source = "export const shared: number = 1;`nshared;`nshared;`n"
    $filler = (0..4999 | ForEach-Object { 'const duplicateFiller{0}: number = {0};' -f $_ }) -join "`n"
    [System.IO.File]::WriteAllText(
        $tsconfigPath,
        '{"compilerOptions":{"strict":true,"noEmit":true,"module":"esnext","moduleResolution":"bundler","lib":["es2022"],"types":[]},"include":["src/**/*.ts"]}',
        $utf8NoBom)
    [System.IO.File]::WriteAllText($sourcePath, $source, $utf8NoBom)
    $rootUri = ConvertTo-FileUri $projectDirectory
    $mainUri = ConvertTo-FileUri $sourcePath
    $lines = $source -split "`n"
    $use = @{ line = 1; character = $lines[1].IndexOf('shared') + 1 }
    $positionParameters = [ordered]@{
        textDocument = [ordered]@{ uri = $mainUri }
        position = [ordered]@{ line = $use.line; character = $use.character }
    }
    $referenceParameters = [ordered]@{
        textDocument = [ordered]@{ uri = $mainUri }
        position = [ordered]@{ line = $use.line; character = $use.character }
        context = [ordered]@{ includeDeclaration = $true }
    }

    try {
        Start-LspServer -DllPath $DllPath
        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'duplicate-request-id'
        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $mainUri
                languageId = 'typescript'
                version = 1
                text = $source
            }
        })
        [void](Wait-PublishDiagnostics -Uri $mainUri -ExpectedVersion 1)

        $duplicateIds = @(90001, 90002)
        for ($round = 1; $round -le 2; $round++) {
            $version = $round + 1
            $duplicateId = 90000 + $round
            $slowSource = $source + "`nconst duplicateRound$round = $round;`n" + $filler + "`n"
            Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
                textDocument = [ordered]@{ uri = $mainUri; version = $version }
                contentChanges = @([ordered]@{ text = $slowSource })
            })
            Send-LspRequestWithId -Id $duplicateId -Method 'textDocument/references' -Parameters $referenceParameters
            [System.Threading.Thread]::Sleep(40)
            Send-LspRequestWithId -Id $duplicateId -Method 'textDocument/references' -Parameters $referenceParameters

            $firstDuplicate = Wait-LspResponse -Id $duplicateId -TimeoutMs 45000
            $barrier = Invoke-LspRequest -Method 'textDocument/definition' -Parameters $positionParameters
            Assert-True (@(Get-JsonProperty $barrier 'result' @()).Count -eq 1) "duplicate round $round barrier definition must return one location."
            $duplicateFrames = @($firstDuplicate) + @($script:Notifications | Where-Object {
                (Test-JsonProperty $_ 'id') -and
                    (Get-JsonProperty $_ 'id') -eq $duplicateId -and
                    -not (Test-JsonProperty $_ 'method')
            })
            Assert-True ($duplicateFrames.Count -eq 1) "duplicate request id $duplicateId must receive exactly one frame, got $($duplicateFrames.Count)."
            $duplicateResult = Get-JsonProperty $duplicateFrames[0] 'result'
            Assert-True ($null -ne $duplicateResult) "duplicate request id $duplicateId surviving frame must be the replacement result."
            Assert-True (@($duplicateResult).Count -eq 3) "duplicate request id $duplicateId must return 3 reference locations, got $(@($duplicateResult).Count)."
            Assert-NoLspMessage -TimeoutMs 250
        }

        $lateDuplicateResponses = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and
                -not (Test-JsonProperty $_ 'method') -and
                ($duplicateIds -contains (Get-JsonProperty $_ 'id'))
        })
        Assert-True ($lateDuplicateResponses.Count -eq 0) 'duplicate request id received an extra response after its barrier.'
        Complete-LspSession
        $lateDuplicateResponsesAfterExit = @($script:Notifications | Where-Object {
            (Test-JsonProperty $_ 'id') -and
                -not (Test-JsonProperty $_ 'method') -and
                ($duplicateIds -contains (Get-JsonProperty $_ 'id'))
        })
        Assert-True ($lateDuplicateResponsesAfterExit.Count -eq 0) 'duplicate request id received an extra response during exit drain.'
        Stop-LspServer
    }
    finally {
        Stop-LspServer
    }

    Write-Host 'PASS: duplicate request ID replacement suppresses the superseded cancellation response.'
}

$scriptDirectory = $PSScriptRoot
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDirectory '../..'))
$projectPath = Join-Path $scriptDirectory 'TypeScriptCS.Lsp.csproj'
$dotnetExecutable = (Get-Command dotnet -ErrorAction Stop).Source

if (-not $NoBuild -and [string]::IsNullOrWhiteSpace($ServerDll)) {
    $buildResult = Invoke-HiddenProcess -FilePath $dotnetExecutable -Arguments @(
        'build', $projectPath, '-c', $Configuration, '--nologo'
    ) -WorkingDirectory $repoRoot -TimeoutSeconds 600
    if ($buildResult.timedOut) {
        throw 'dotnet build timed out after 600 seconds.'
    }
    if ($buildResult.exitCode -ne 0) {
        throw "dotnet build failed with exit code $($buildResult.exitCode)."
    }
}

if ([string]::IsNullOrWhiteSpace($ServerDll)) {
    $ServerDll = Join-Path $scriptDirectory "bin/$Configuration/net11.0/tscs-lsp.dll"
}
$ServerDll = [System.IO.Path]::GetFullPath($ServerDll)
if (-not (Test-Path -LiteralPath $ServerDll -PathType Leaf)) {
    throw "Server assembly not found at '$ServerDll'. Build tools/Lsp/TypeScriptCS.Lsp.csproj first."
}

$baselineServerPids = @(Get-MatchingServerProcessIds -DllPath $ServerDll)
$tempProject = $null
$failure = $null
$failureStderr = ''

try {
    Start-LspServer -DllPath $ServerDll

    if ($LifecycleOnly) {
        Initialize-LspSession
        Complete-LspSession

        $leftover = @(Get-MatchingServerProcessIds -DllPath $ServerDll |
            Where-Object { $baselineServerPids -notcontains $_ })
        Assert-True ($leftover.Count -eq 0) "Residual tscs-lsp/dotnet processes: $($leftover -join ', ')"
        Write-Host 'PASS: initialize/initialized/shutdown/exit lifecycle smoke.'
        Write-Host 'TODO(core-filesystem-boundary): overlay assertions were skipped; full mode requires Core commit 6106f60 or later.'
    }
    else {
        $tempRoot = [System.IO.Path]::GetTempPath()
        $tempProject = Join-Path $tempRoot ("tscs lsp smoke " + [guid]::NewGuid().ToString('N').Substring(0, 8))
        $sourceDirectory = Join-Path $tempProject 'src'
        [void][System.IO.Directory]::CreateDirectory($sourceDirectory)

        $tsconfigPath = Join-Path $tempProject 'tsconfig.json'
        $sourcePath = Join-Path $sourceDirectory 'a.ts'
        $emitPath = Join-Path $sourceDirectory 'a.js'
        $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
        $cleanSource = "export const value: number = 1;`n"
        $errorSource = "export const value: number = `"bad`";`n"
        $fixedSource = "export const value: number = 2;`n"
        $secondErrorSource = "export const value: number = `"still bad`";`n"

        [System.IO.File]::WriteAllText(
            $tsconfigPath,
            "{`n  `"compilerOptions`": { `"strict`": true, `"noEmit`": true },`n  `"include`": [`"src/**/*.ts`"]`n}`n",
            $utf8NoBom)
        [System.IO.File]::WriteAllText($sourcePath, $cleanSource, $utf8NoBom)
        $originalBytes = [System.IO.File]::ReadAllBytes($sourcePath)
        $originalHash = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash

        $rootUri = ConvertTo-FileUri $tempProject
        $sourceUri = ConvertTo-FileUri $sourcePath
        Assert-True ($sourceUri -match '%20') 'Smoke path should exercise percent-encoded file URIs.'

        Initialize-LspSession -RootUri $rootUri -WorkspaceName 'tscs-lsp-smoke'

        Send-LspNotification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                languageId = 'typescript'
                version = 1
                text = $errorSource
            }
        })

        $openDiagnostics = Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 1
        $openItems = @(Get-JsonProperty $openDiagnostics.params 'diagnostics' @())
        $openTs2322 = @($openItems | Where-Object {
            $code = Get-JsonProperty $_ 'code'
            $code -eq 2322 -or "$code" -eq 'TS2322' -or "$code" -eq '2322'
        }) | Select-Object -First 1
        if ($null -eq $openTs2322) {
            throw 'Expected TS2322 from the unsaved didOpen buffer. TODO(core-filesystem-boundary): this overlay assertion requires Core commit 6106f60 (callsite boundary); on base 8b1be4f use -LifecycleOnly.'
        }

        Assert-True ((Get-JsonProperty $openTs2322 'severity') -eq 1) 'TS2322 diagnostic must have Error severity (1).'
        Assert-True ((Get-JsonProperty $openTs2322 'source') -eq 'tscs') 'TS2322 diagnostic source must be tscs.'
        Assert-True (-not [string]::IsNullOrWhiteSpace([string](Get-JsonProperty $openTs2322 'message' ''))) 'TS2322 diagnostic must include a message.'
        $openRange = Get-JsonProperty $openTs2322 'range'
        $openStart = Get-JsonProperty $openRange 'start'
        $openEnd = Get-JsonProperty $openRange 'end'
        Assert-True ((Get-JsonProperty $openStart 'line' -1) -ge 0) 'Diagnostic start line must be zero-based non-negative.'
        Assert-True ((Get-JsonProperty $openStart 'character' -1) -ge 0) 'Diagnostic start character must be zero-based non-negative.'
        Assert-True ((Get-JsonProperty $openEnd 'line' -1) -ge 0) 'Diagnostic end line must be zero-based non-negative.'
        Assert-True ((Get-JsonProperty $openEnd 'character' -1) -ge 0) 'Diagnostic end character must be zero-based non-negative.'

        Assert-True ([System.IO.File]::ReadAllText($sourcePath) -eq $cleanSource) 'didOpen overlay must not modify the disk file.'

        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                version = 2
            }
            contentChanges = @([ordered]@{
                text = $fixedSource
            })
        })

        $fixedDiagnostics = Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 2
        $fixedItems = @(Get-JsonProperty $fixedDiagnostics.params 'diagnostics' @())
        Assert-True ($fixedItems.Count -eq 0) "Expected no diagnostics after didChange version 2, got $($fixedItems.Count)."
        Assert-True ([System.IO.File]::ReadAllText($sourcePath) -eq $cleanSource) 'didChange overlay must not modify the disk file.'

        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                version = 3
            }
            contentChanges = @([ordered]@{
                text = $secondErrorSource
            })
        })

        $secondDiagnostics = Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 3
        $secondItems = @(Get-JsonProperty $secondDiagnostics.params 'diagnostics' @())
        $secondTs2322 = @($secondItems | Where-Object {
            $code = Get-JsonProperty $_ 'code'
            $code -eq 2322 -or "$code" -eq 'TS2322' -or "$code" -eq '2322'
        }) | Select-Object -First 1
        Assert-True ($null -ne $secondTs2322) 'Expected TS2322 again at version 3.'

        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                version = 2
            }
            contentChanges = @([ordered]@{
                text = $errorSource
            })
        })
        Assert-NoLspMessage -TimeoutMs 900

        Send-LspNotification -Method 'textDocument/didChange' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
                version = 4
            }
            contentChanges = @([ordered]@{
                text = $fixedSource
            })
        })
        $v4Diagnostics = Wait-PublishDiagnostics -Uri $sourceUri -ExpectedVersion 4
        Assert-True (@(Get-JsonProperty $v4Diagnostics.params 'diagnostics' @()).Count -eq 0) 'Version 4 fix should publish empty diagnostics.'
        Write-Host 'PASS: out-of-order didChange version regression.'

        Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
            }
        })

        $closedDiagnostics = Wait-PublishDiagnostics -Uri $sourceUri -RequireEmpty
        $closedItems = @(Get-JsonProperty $closedDiagnostics.params 'diagnostics' @())
        Assert-True ($closedItems.Count -eq 0) 'didClose must leave an empty diagnostics notification.'

        Complete-LspSession
        Stop-LspServer

        Invoke-DiskCloseRegressions -DllPath $ServerDll -ParentDirectory $tempProject
        Invoke-HoverRegressions -DllPath $ServerDll -ParentDirectory $tempProject
        Invoke-CoreQueryRegressions -DllPath $ServerDll -ParentDirectory $tempProject
        Invoke-DuplicateRequestIdRegressions -DllPath $ServerDll -ParentDirectory $tempProject
        Invoke-LifecycleRegressions -DllPath $ServerDll
        Invoke-AbruptTerminationRegressions -DllPath $ServerDll

        $leftover = @(Get-MatchingServerProcessIds -DllPath $ServerDll |
            Where-Object { $baselineServerPids -notcontains $_ })
        Assert-True ($leftover.Count -eq 0) "Residual tscs-lsp/dotnet processes: $($leftover -join ', ')"

        Assert-True ([System.IO.File]::ReadAllText($sourcePath) -eq $cleanSource) 'Disk source content changed during overlay smoke.'
        Assert-True ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -eq $originalHash) 'Disk source hash changed during overlay smoke.'
        $afterBytes = [System.IO.File]::ReadAllBytes($sourcePath)
        Assert-True ([System.Linq.Enumerable]::SequenceEqual($originalBytes, $afterBytes)) 'Disk source bytes changed during overlay smoke.'
        Assert-True (-not (Test-Path -LiteralPath $emitPath)) 'noEmit project must not emit src/a.js.'

        Write-Host 'PASS: full tscs-lsp stdio overlay/diagnostics smoke.'
    }
}
catch {
    $failure = $_
}
finally {
    Stop-LspServer
    $failureStderr = Get-ServerStderr
    if ($null -ne $tempProject -and (Test-Path -LiteralPath $tempProject)) {
        Remove-Item -LiteralPath $tempProject -Recurse -Force
    }
}

if ($null -ne $failure) {
    if (-not [string]::IsNullOrWhiteSpace($failureStderr)) {
        Write-Host '--- tscs-lsp stderr ---'
        Write-Host $failureStderr
    }

    throw $failure
}
