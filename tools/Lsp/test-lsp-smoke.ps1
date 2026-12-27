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

$script:Sequence = 0
$script:Notifications = [System.Collections.Generic.List[object]]::new()
$script:Process = $null
$script:Stdout = $null
$script:StderrTask = $null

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
        [Parameter(Mandatory)][int]$TimeoutMs
    )

    $buffer = [byte[]]::new(1)
    $task = $Stream.ReadAsync($buffer, 0, 1)
    if (-not $task.Wait($TimeoutMs)) {
        throw "Timed out after $TimeoutMs ms waiting for data from tscs-lsp stdout."
    }

    if ($task.Result -eq 0) {
        return -1
    }

    return [int]$buffer[0]
}

function Read-LspMessage {
    param([int]$TimeoutMs = 30000)

    $stream = $script:Stdout
    $headers = [System.Collections.Generic.List[byte]]::new()
    while ($true) {
        $next = Read-StreamByte -Stream $stream -TimeoutMs $TimeoutMs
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
    foreach ($line in ($headerText -split "`r?`n")) {
        if ($line -match '^Content-Length\s*:\s*(\d+)\s*$') {
            $contentLength = [int]$Matches[1]
        }
    }

    if ($contentLength -lt 0) {
        throw "Missing or invalid Content-Length header: $headerText"
    }

    $payload = [byte[]]::new($contentLength)
    $offset = 0
    while ($offset -lt $contentLength) {
        $chunkSize = [Math]::Min(8192, $contentLength - $offset)
        $chunk = [byte[]]::new($chunkSize)
        $task = $stream.ReadAsync($chunk, 0, $chunkSize)
        if (-not $task.Wait($TimeoutMs)) {
            throw "Timed out after $TimeoutMs ms waiting for a JSON-RPC payload."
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

function Wait-PublishDiagnostics {
    param(
        [Parameter(Mandatory)][string]$Uri,
        [object]$ExpectedVersion = $null,
        [switch]$RequireEmpty,
        [int]$TimeoutMs = 60000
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

    $script:Process = $process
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
    if ($null -eq $script:Process) {
        return
    }

    try {
        if (-not $script:Process.HasExited) {
            $script:Process.Kill($true)
            [void]$script:Process.WaitForExit(5000)
        }
    }
    catch {
        # Best-effort cleanup after an already-failed assertion.
    }

    try {
        $script:Process.Dispose()
    }
    catch {
    }

    $script:Process = $null
    $script:Stdout = $null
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

    Send-LspNotification -Method 'initialized' -Parameters ([ordered]@{})
}

function Complete-LspSession {
    $shutdown = Invoke-LspRequest -Method 'shutdown' -Parameters $null
    Assert-True (Test-JsonProperty $shutdown 'result') 'shutdown response must contain result: null.'
    Assert-True ($null -eq (Get-JsonProperty $shutdown 'result')) 'shutdown result must be null.'

    Send-LspNotification -Method 'exit' -Parameters $null
    try {
        $script:Process.StandardInput.BaseStream.Close()
    }
    catch {
    }

    if (-not $script:Process.WaitForExit(5000)) {
        throw 'tscs-lsp did not exit within 5000 ms after the exit notification.'
    }

    $exitCode = $script:Process.ExitCode
    $stderr = Get-ServerStderr
    Assert-True ($exitCode -eq 0) "tscs-lsp exited with code $exitCode. stderr: $stderr"
    Assert-True ($script:Process.HasExited) 'tscs-lsp process must have exited.'
}

$scriptDirectory = $PSScriptRoot
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptDirectory '../..'))
$projectPath = Join-Path $scriptDirectory 'TypeScriptCS.Lsp.csproj'
$dotnetExecutable = (Get-Command dotnet -ErrorAction Stop).Source

if (-not $NoBuild -and [string]::IsNullOrWhiteSpace($ServerDll)) {
    & $dotnetExecutable build $projectPath -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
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

        Send-LspNotification -Method 'textDocument/didClose' -Parameters ([ordered]@{
            textDocument = [ordered]@{
                uri = $sourceUri
            }
        })

        $closedDiagnostics = Wait-PublishDiagnostics -Uri $sourceUri -RequireEmpty
        $closedItems = @(Get-JsonProperty $closedDiagnostics.params 'diagnostics' @())
        Assert-True ($closedItems.Count -eq 0) 'didClose must leave an empty diagnostics notification.'

        Complete-LspSession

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
