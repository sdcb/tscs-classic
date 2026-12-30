#requires -Version 7.0
<#
.SYNOPSIS
Independent protocol-level regression for tscs-lsp textDocument/signatureHelp.

.DESCRIPTION
Exercises the built LSP server over JSON-RPC stdio with the dedicated signature
fixture: basic/unfinished calls, parameter indexing, nested calls/brackets, string
commas, overloads, type parameters, unsaved overlays/version changes, concurrency,
cancellation, close/reopen, invalid params, and clean shutdown/exit.
#>
[CmdletBinding()]
param(
    [string]$ServerDll = '',
    [string]$FixtureRoot = '',
    [string]$ReportPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if ([string]::IsNullOrWhiteSpace($ServerDll)) {
    $ServerDll = Join-Path $repoRoot 'tools\Lsp\bin\Release\net11.0\tscs-lsp.dll'
}
elseif (-not [System.IO.Path]::IsPathRooted($ServerDll)) {
    $ServerDll = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $ServerDll))
}
else {
    $ServerDll = [System.IO.Path]::GetFullPath($ServerDll)
}

if ([string]::IsNullOrWhiteSpace($FixtureRoot)) {
    $FixtureRoot = Join-Path $repoRoot 'tools\Lsp\fixtures\lsp-signature'
}
elseif (-not [System.IO.Path]::IsPathRooted($FixtureRoot)) {
    $FixtureRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $FixtureRoot))
}
else {
    $FixtureRoot = [System.IO.Path]::GetFullPath($FixtureRoot)
}

if (-not (Test-Path -LiteralPath $ServerDll -PathType Leaf)) {
    throw "Server assembly not found: $ServerDll. Build tools/Lsp first."
}

$projectPath = Join-Path $FixtureRoot 'tsconfig.json'
$modelPath = Join-Path $FixtureRoot 'src\model.ts'
$mainPath = Join-Path $FixtureRoot 'src\main.ts'
$overlayPath = Join-Path $FixtureRoot 'overlays\main-v1.ts'
foreach ($requiredPath in @($projectPath, $modelPath, $mainPath, $overlayPath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Signature fixture file not found: $requiredPath"
    }
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
$script:Checks = [System.Collections.Generic.List[string]]::new()
$script:Sequence = 0
$script:Process = $null
$script:Stdout = $null
$script:StderrTask = $null

function Assert-True {
    param([Parameter(Mandatory)][bool]$Condition, [Parameter(Mandatory)][string]$Message)
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

function Pass-Check {
    param([Parameter(Mandatory)][string]$Name)
    $script:Checks.Add($Name)
}

function Get-Property {
    param([object]$Object, [Parameter(Mandatory)][string]$Name, [object]$Default = $null)
    if ($null -eq $Object) { return $Default }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}

function Test-Property {
    param([object]$Object, [Parameter(Mandatory)][string]$Name)
    return $null -ne $Object -and $null -ne $Object.PSObject.Properties[$Name]
}

function Get-FileUri {
    param([Parameter(Mandatory)][string]$Path)
    return ([System.Uri]::new([System.IO.Path]::GetFullPath($Path))).AbsoluteUri
}

function Write-RpcMessage {
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Message)
    $json = $Message | ConvertTo-Json -Depth 32 -Compress
    $payload = $utf8.GetBytes($json)
    $header = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($payload.Length)`r`n`r`n")
    $stream = $script:Process.StandardInput.BaseStream
    $stream.Write($header, 0, $header.Length)
    $stream.Write($payload, 0, $payload.Length)
    $stream.Flush()
}

function Read-ExactBytes {
    param([Parameter(Mandatory)][byte[]]$Buffer, [Parameter(Mandatory)][int]$TimeoutMs)
    $stream = $script:Stdout
    $offset = 0
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($offset -lt $Buffer.Length) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) { throw "Timed out reading $($Buffer.Length) LSP payload bytes." }
        $task = $stream.ReadAsync($Buffer, $offset, $Buffer.Length - $offset)
        try {
            if (-not $task.Wait($remaining)) { throw "Timed out reading $($Buffer.Length) LSP payload bytes." }
        }
        catch {
            if ($null -ne $task.Exception) { throw $task.Exception.GetBaseException() }
            throw
        }
        $read = $task.Result
        if ($read -le 0) { throw 'LSP server closed stdout before completing a frame.' }
        $offset += $read
    }
}

function Read-RpcMessage {
    param([int]$TimeoutMs = 30000)
    $headerBytes = [System.Collections.Generic.List[byte]]::new()
    $one = [byte[]]::new(1)
    while ($true) {
        Read-ExactBytes -Buffer $one -TimeoutMs $TimeoutMs
        $headerBytes.Add($one[0])
        if ($headerBytes.Count -gt 65536) { throw 'LSP response header exceeded 64 KiB.' }
        if ($headerBytes.Count -ge 4 -and
            $headerBytes[$headerBytes.Count - 4] -eq 13 -and
            $headerBytes[$headerBytes.Count - 3] -eq 10 -and
            $headerBytes[$headerBytes.Count - 2] -eq 13 -and
            $headerBytes[$headerBytes.Count - 1] -eq 10) { break }
    }

    $headerText = [System.Text.Encoding]::ASCII.GetString($headerBytes.ToArray())
    $contentLength = -1
    foreach ($lineText in ($headerText -split "`r`n")) {
        if ($lineText -match '^Content-Length:\s*(\d+)\s*$') { $contentLength = [int]$Matches[1] }
    }
    if ($contentLength -lt 0) { throw "LSP response had no Content-Length header: $headerText" }
    $payload = [byte[]]::new($contentLength)
    Read-ExactBytes -Buffer $payload -TimeoutMs $TimeoutMs
    return ($utf8.GetString($payload) | ConvertFrom-Json -Depth 32)
}

function Send-Notification {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null)
    $message = [ordered]@{ jsonrpc = '2.0'; method = $Method }
    if ($null -ne $Parameters) { $message['params'] = $Parameters }
    Write-RpcMessage -Message $message
}

function Send-Request {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null)
    $script:Sequence++
    $message = [ordered]@{ jsonrpc = '2.0'; id = $script:Sequence; method = $Method }
    if ($null -ne $Parameters) { $message['params'] = $Parameters }
    Write-RpcMessage -Message $message
    return $script:Sequence
}

function Invoke-Request {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null, [int]$TimeoutMs = 30000)
    $id = Send-Request -Method $Method -Parameters $Parameters
    return Wait-ForResponse -Id $id -TimeoutMs $TimeoutMs
}

function Wait-ForResponse {
    param([Parameter(Mandatory)][int]$Id, [int]$TimeoutMs = 30000)
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($true) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) { throw "Timed out waiting for response id $Id." }
        $incoming = Read-RpcMessage -TimeoutMs $remaining
        if (Test-Property $incoming 'id') {
            $incomingId = [int](Get-Property $incoming 'id')
            if ($incomingId -eq $Id -and -not (Test-Property $incoming 'method')) { return $incoming }
        }
    }
}

function Wait-ForResponses {
    param([Parameter(Mandatory)][int[]]$Ids, [int]$TimeoutMs = 30000)
    $pending = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($id in $Ids) { [void]$pending.Add($id) }
    $received = @{}
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($pending.Count -gt 0) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) { throw "Timed out waiting for response ids: $($pending -join ', ')." }
        $incoming = Read-RpcMessage -TimeoutMs $remaining
        if ((Test-Property $incoming 'id') -and -not (Test-Property $incoming 'method')) {
            $incomingId = [int](Get-Property $incoming 'id')
            if ($pending.Remove($incomingId)) {
                $received[$incomingId] = $incoming
                continue
            }
        }
    }
    return $received
}

function Assert-RpcError {
    param([Parameter(Mandatory)][object]$Response, [Parameter(Mandatory)][int]$Code, [Parameter(Mandatory)][string]$Context)
    Assert-True (-not (Test-Property $Response 'result')) "$Context must not contain result."
    $errorObject = Get-Property $Response 'error'
    Assert-True ($null -ne $errorObject) "$Context must contain error."
    $actual = [int](Get-Property $errorObject 'code' -1)
    Assert-True ($actual -eq $Code) "$Context expected error $Code, got $actual."
}

function New-LinePosition {
    param([Parameter(Mandatory)][AllowEmptyString()][string[]]$Lines, [Parameter(Mandatory)][string]$Trimmed, [int]$Occurrence = 0)
    $found = 0
    for ($line = 0; $line -lt $Lines.Count; $line++) {
        if ($Lines[$line].Trim() -eq $Trimmed) {
            if ($found -eq $Occurrence) { return @{ line = $line; text = $Lines[$line] } }
            $found++
        }
    }
    throw "Fixture line '$Trimmed' occurrence $Occurrence was not found."
}

function New-SignatureParameters {
    param(
        [Parameter(Mandatory)][string]$Uri,
        [Parameter(Mandatory)][int]$Line,
        [Parameter(Mandatory)][int]$Character,
        [string]$TriggerCharacter = '',
        [bool]$IsRetrigger = $false
    )
    $parameters = [ordered]@{
        textDocument = [ordered]@{ uri = $Uri }
        position = [ordered]@{ line = $Line; character = $Character }
    }
    if (-not [string]::IsNullOrEmpty($TriggerCharacter)) {
        $parameters['context'] = [ordered]@{
            triggerKind = 2
            triggerCharacter = $TriggerCharacter
            isRetrigger = $IsRetrigger
        }
    }
    return $parameters
}

function Get-SignatureResult {
    param([Parameter(Mandatory)][object]$Response, [Parameter(Mandatory)][string]$Context)
    $result = Get-Property $Response 'result'
    Assert-True ($null -ne $result) "$Context must return a SignatureHelp result."
    return $result
}

function Assert-Signature {
    param(
        [Parameter(Mandatory)][object]$Response,
        [Parameter(Mandatory)][string]$Context,
        [int]$SignatureCount = 1,
        [int]$ActiveSignature = 0,
        [int]$ActiveParameter = 0,
        [string]$LabelContains = '',
        [AllowEmptyCollection()][string[]]$ParameterNames = @()
    )
    $result = Get-SignatureResult $Response $Context
    $signatures = @(Get-Property $result 'signatures' @())
    Assert-True ($signatures.Count -eq $SignatureCount) "$Context expected $SignatureCount signatures, got $($signatures.Count)."
    Assert-True ([int](Get-Property $result 'activeSignature' -1) -eq $ActiveSignature) "$Context activeSignature mismatch."
    Assert-True ([int](Get-Property $result 'activeParameter' -1) -eq $ActiveParameter) "$Context activeParameter mismatch."
    if (-not [string]::IsNullOrEmpty($LabelContains)) {
        $label = [string](Get-Property ($signatures[$ActiveSignature]) 'label' '')
        Assert-True ($label.IndexOf($LabelContains, [StringComparison]::Ordinal) -ge 0) "$Context label '$label' must contain '$LabelContains'."
    }
    if ($ParameterNames.Count -gt 0) {
        $parameters = @(Get-Property ($signatures[$ActiveSignature]) 'parameters' @())
        $actual = @($parameters | ForEach-Object { [string](Get-Property $_ 'label') })
        Assert-True (($actual -join ',') -eq ($ParameterNames -join ',')) "$Context parameter labels mismatch: $($actual -join ',')."
    }
}

function Assert-NullResult {
    param([Parameter(Mandatory)][object]$Response, [Parameter(Mandatory)][string]$Context)
    Assert-True ((Test-Property $Response 'result') -and $null -eq (Get-Property $Response 'result')) "$Context must return null result."
}

function Complete-Session {
    $shutdown = Invoke-Request -Method 'shutdown' -Parameters $null
    Assert-True ((Test-Property $shutdown 'result') -and $null -eq (Get-Property $shutdown 'result')) 'shutdown result must be null.'
    Send-Notification -Method 'exit' -Parameters $null
    try { $script:Process.StandardInput.BaseStream.Close() } catch { }
    if (-not $script:Process.WaitForExit(10000)) { throw 'tscs-lsp did not exit after shutdown/exit.' }
    $stderr = if ($script:StderrTask.Wait(3000)) { $script:StderrTask.Result } else { '' }
    Assert-True ($script:Process.ExitCode -eq 0) "tscs-lsp exited with code $($script:Process.ExitCode). stderr: $stderr"
    Assert-True ([string]::IsNullOrWhiteSpace($stderr)) "tscs-lsp wrote unexpected stderr: $stderr"
    Pass-Check 'protocol-shutdown-exit-clean'
}

$diskMain = [System.IO.File]::ReadAllText($mainPath)
$overlayV1 = [System.IO.File]::ReadAllText($overlayPath)
$mainUri = Get-FileUri $mainPath
$modelUri = Get-FileUri $modelPath
$rootUri = Get-FileUri $FixtureRoot

try {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = (Get-Command dotnet -ErrorAction Stop).Source
    $startInfo.ArgumentList.Add($ServerDll)
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    $script:Process = [System.Diagnostics.Process]::new()
    $script:Process.StartInfo = $startInfo
    if (-not $script:Process.Start()) { throw 'Failed to start tscs-lsp.' }
    $script:Stdout = $script:Process.StandardOutput.BaseStream
    $script:StderrTask = $script:Process.StandardError.ReadToEndAsync()

    $initialize = Invoke-Request -Method 'initialize' -Parameters ([ordered]@{
        processId = $PID
        clientInfo = [ordered]@{ name = 'tscs-lsp-signature-regression'; version = '1.0.0' }
        rootUri = $rootUri
        workspaceFolders = @([ordered]@{ uri = $rootUri; name = 'lsp3-signature' })
        capabilities = [ordered]@{ textDocument = [ordered]@{ signatureHelp = [ordered]@{ signatureInformation = [ordered]@{ parameterInformation = [ordered]@{ labelOffsetSupport = $false } } } } }
    })
    $capabilities = Get-Property (Get-Property $initialize 'result') 'capabilities'
    Assert-True ((Get-Property $capabilities 'positionEncoding') -eq 'utf-16') 'positionEncoding must be utf-16.'
    $provider = Get-Property $capabilities 'signatureHelpProvider'
    Assert-True ($null -ne $provider) 'signatureHelpProvider must be advertised.'
    $triggers = @(Get-Property $provider 'triggerCharacters' @())
    Assert-True ($triggers -contains '(' -and $triggers -contains ',' -and $triggers -contains '<') 'signatureHelpProvider triggerCharacters must include (, , and <.'
    $retriggers = @(Get-Property $provider 'retriggerCharacters' @())
    Assert-True ($retriggers -contains ')') 'signatureHelpProvider retriggerCharacters must include ).'
    Send-Notification -Method 'initialized' -Parameters ([ordered]@{})
    Pass-Check 'initialize-advertises-signature-help-capability'

    Assert-NullResult (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $modelUri 0 0)) 'unopened document signatureHelp'
    Assert-RpcError (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters ([ordered]@{ position = [ordered]@{ line = 0; character = 0 } })) -32602 'missing textDocument signatureHelp'
    Assert-RpcError (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri }; position = [ordered]@{ line = -1; character = 0 } })) -32602 'negative signatureHelp position'
    Assert-RpcError (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri }; position = [ordered]@{ line = 0; character = 0 }; context = 'bad' })) -32602 'malformed signatureHelp context'
    Pass-Check 'negative-invalid-params-and-unopened-uri'

    Send-Notification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 1; text = $overlayV1 }
    })
    $lines = $overlayV1 -split "`n"

    $basicLine = New-LinePosition $lines 'add(1, 2);'
    $basicOpen = $basicLine.text.IndexOf('add') + 4
    $basic = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $basicLine.line $basicOpen '(')
    Assert-Signature $basic 'basic call active parameter 0' -ActiveParameter 0 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    $basicLast = $basicLine.text.LastIndexOf('2') + 1
    $basic = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $basicLine.line $basicLast)
    Assert-Signature $basic 'basic call active parameter 1' -ActiveParameter 1 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    $basicAfterClose = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $basicLine.line ($basicLine.text.LastIndexOf(')') + 1))
    Assert-NullResult $basicAfterClose 'top-level position after completed close paren'
    Pass-Check 'basic-complete-call-and-parameter-index'

    $unfinishedNoArgLine = New-LinePosition $lines 'add(;'
    $unfinishedNoArg = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $unfinishedNoArgLine.line $unfinishedNoArgLine.text.IndexOf(';'))
    Assert-Signature $unfinishedNoArg 'unfinished add(' -ActiveParameter 0 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    $unfinishedArgLine = New-LinePosition $lines 'add(1, ;'
    $unfinishedArg = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $unfinishedArgLine.line $unfinishedArgLine.text.IndexOf(';'))
    Assert-Signature $unfinishedArg 'unfinished add(1, ' -ActiveParameter 1 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    $eofCallLine = New-LinePosition $lines 'add('
    $eofCall = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $eofCallLine.line $eofCallLine.text.Length)
    Assert-Signature $eofCall 'unfinished add( at EOF' -ActiveParameter 0 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    Pass-Check 'unfinished-calls-return-signatures-and-index'

    $nestedLine = New-LinePosition $lines 'outer((1 + 2), "a,b", true);'
    $nested = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $nestedLine.line ($nestedLine.text.IndexOf('true') + 4))
    Assert-Signature $nested 'outer nested-parens/string-comma' -ActiveParameter 2 -LabelContains 'outer(a: number, b: string, c: boolean)' -ParameterNames @('a', 'b', 'c')
    $stringComma = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $nestedLine.line ($nestedLine.text.IndexOf('"a,b"') + 3))
    Assert-Signature $stringComma 'outer inside string argument' -ActiveParameter 1 -LabelContains 'outer(a: number, b: string, c: boolean)' -ParameterNames @('a', 'b', 'c')
    $stringTypedTrigger = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $nestedLine.line ($nestedLine.text.IndexOf('"a,b"') + 3) ',')
    Assert-NullResult $stringTypedTrigger 'character-typed signatureHelp inside string literal'
    $nestedUnfinishedLine = New-LinePosition $lines 'outer((1 + 2), "a,b", ;'
    $nestedUnfinished = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $nestedUnfinishedLine.line $nestedUnfinishedLine.text.IndexOf(';'))
    Assert-Signature $nestedUnfinished 'outer unfinished nested args' -ActiveParameter 2 -LabelContains 'outer(a: number, b: string, c: boolean)' -ParameterNames @('a', 'b', 'c')
    Pass-Check 'nested-parentheses-and-string-comma-parameter-index'

    $callChainLine = New-LinePosition $lines 'outer(inner(1, 2), "a,b", true);'
    $innerPosition = $callChainLine.text.LastIndexOf('2') + 1
    $insideInner = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $callChainLine.line $innerPosition)
    Assert-Signature $insideInner 'innermost nested call wins' -ActiveParameter 1 -LabelContains 'inner(x: number, y: number)' -ParameterNames @('x', 'y')
    $outerArgPosition = $callChainLine.text.IndexOf('"a,b"') + 1
    $outerAfterInner = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $callChainLine.line $outerArgPosition)
    Assert-Signature $outerAfterInner 'outer call after nested call' -ActiveParameter 1 -LabelContains 'outer(a: number, b: string, c: boolean)' -ParameterNames @('a', 'b', 'c')
    $innerClose = $callChainLine.text.IndexOf(')', $callChainLine.text.IndexOf('inner')) + 1
    $outerAtInnerClose = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $callChainLine.line $innerClose)
    Assert-Signature $outerAtInnerClose 'completed inner close paren returns outer' -ActiveParameter 0 -LabelContains 'outer(a: number, b: string, c: boolean)' -ParameterNames @('a', 'b', 'c')
    Pass-Check 'nested-call-context-selection'

    $configureLine = New-LinePosition $lines 'configure({ a: 1, b: 2 });'
    $objectComma = $configureLine.text.IndexOf(',') + 1
    $typedObjectComma = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $configureLine.line $objectComma ',')
    Assert-NullResult $typedObjectComma 'character-triggered object-literal comma'
    $manualObjectComma = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $configureLine.line $objectComma)
    Assert-Signature $manualObjectComma 'manual object-literal comma context' -ActiveParameter 0 -LabelContains 'configure(cfg:'
    Pass-Check 'character-trigger-requires-call-owned-syntactic-separator'

    $overloadOneLine = New-LinePosition $lines 'overloaded("x");'
    $overloadOne = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $overloadOneLine.line ($overloadOneLine.text.LastIndexOf('"x"') + 3))
    Assert-Signature $overloadOne 'complete string overload' -SignatureCount 2 -ActiveSignature 0 -ActiveParameter 0 -LabelContains 'overloaded(value: string)'
    $overloadTwoLine = New-LinePosition $lines 'overloaded(1, true);'
    $overloadTwo = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $overloadTwoLine.line ($overloadTwoLine.text.IndexOf('true') + 4))
    Assert-Signature $overloadTwo 'complete number overload' -SignatureCount 2 -ActiveSignature 1 -ActiveParameter 1 -LabelContains 'overloaded(value: number, strict: boolean)' -ParameterNames @('value', 'strict')
    $overloadPartialLine = New-LinePosition $lines 'overloaded(1, ;'
    $overloadPartial = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $overloadPartialLine.line $overloadPartialLine.text.IndexOf(';'))
    Assert-Signature $overloadPartial 'partial number overload' -SignatureCount 2 -ActiveSignature 1 -ActiveParameter 1 -LabelContains 'overloaded(value: number, strict: boolean)' -ParameterNames @('value', 'strict')
    Pass-Check 'overload-signatures-and-active-selection'

    $genericLine = New-LinePosition $lines 'identity<string>("ok", ;'
    $generic = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $genericLine.line $genericLine.text.IndexOf(';'))
    Assert-Signature $generic 'generic unfinished call' -ActiveParameter 1 -LabelContains 'identity<T extends string>(value: T, repeat: number)' -ParameterNames @('value', 'repeat')
    $genericCompleteLine = New-LinePosition $lines 'identity<string>("ok", 2);'
    $genericComplete = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $genericCompleteLine.line ($genericCompleteLine.text.IndexOf('2') + 1))
    Assert-Signature $genericComplete 'generic complete call' -ActiveParameter 1 -LabelContains '<T extends string>' -ParameterNames @('value', 'repeat')
    Pass-Check 'type-parameter-signature-label'

    $emojiLine = New-LinePosition $lines 'add(/*😀*/ 1, 2);'
    $emoji = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $emojiLine.line ($emojiLine.text.LastIndexOf('2') + 1))
    Assert-Signature $emoji 'UTF-16 emoji argument' -ActiveParameter 1 -LabelContains 'add(left: number, right: number)' -ParameterNames @('left', 'right')
    Pass-Check 'utf16-position-active-parameter'

    $importLine = New-LinePosition $lines 'formatUser(user, "pre");'
    $imported = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $importLine.line ($importLine.text.IndexOf('"pre"') + 1))
    Assert-Signature $imported 'imported function signature' -ActiveParameter 1 -LabelContains 'formatUser(user: User, prefix?: string' -ParameterNames @('user', 'prefix')
    Pass-Check 'imported-function-signature'

    $overlayCompleteLine = New-LinePosition $lines 'overlayTarget("x", 1);'
    $overlay = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $overlayCompleteLine.line ($overlayCompleteLine.text.LastIndexOf('1') + 1))
    Assert-Signature $overlay 'overlay complete call' -ActiveParameter 1 -LabelContains 'overlayTarget(alpha: string, beta: number)' -ParameterNames @('alpha', 'beta')
    $overlayOpenLine = New-LinePosition $lines 'overlayTarget("x", ;'
    $overlayOpen = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $overlayOpenLine.line $overlayOpenLine.text.IndexOf(';'))
    Assert-Signature $overlayOpen 'overlay unfinished call' -ActiveParameter 1 -LabelContains 'overlayTarget(alpha: string, beta: number)' -ParameterNames @('alpha', 'beta')
    Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $diskMain) 'signatureHelp overlay must not modify disk source.'
    Pass-Check 'unsaved-overlay-signature-help'

    $noCallLine = New-LinePosition $lines 'const noCall = 1;'
    Assert-NullResult (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $noCallLine.line ($noCallLine.text.LastIndexOf('1') + 1))) 'no call context'
    $missingLine = New-LinePosition $lines 'missingTarget(;'
    Assert-NullResult (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $missingLine.line $missingLine.text.IndexOf(';'))) 'unresolved callee'
    Pass-Check 'negative-no-call-and-unresolved-callee'

    $v2 = $overlayV1.Replace(
        "function overlayTarget(alpha: string, beta: number): boolean {`n    return beta > 0;`n}",
        "function overlayTarget(first: number, second: string, third: boolean): boolean {`n    return third;`n}"
    ).Replace('overlayTarget("x", 1);', 'overlayTarget(1, "x", true);').Replace('overlayTarget("x", ;', 'overlayTarget(1, "x", ;')
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 2 }
        contentChanges = @([ordered]@{ text = $v2 })
    })
    $linesV2 = $v2 -split "`n"
    $v2CallLine = New-LinePosition $linesV2 'overlayTarget(1, "x", ;'
    $v2Result = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2CallLine.line $v2CallLine.text.IndexOf(';'))
    Assert-Signature $v2Result 'didChange signature refresh' -ActiveParameter 2 -LabelContains 'overlayTarget(first: number, second: string, third: boolean)' -ParameterNames @('first', 'second', 'third')
    Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $diskMain) 'didChange signatureHelp must not modify disk source.'
    Pass-Check 'didChange-refreshes-signature'

    $v2BasicLine = New-LinePosition $linesV2 'add(1, 2);'
    $v2OverloadLine = New-LinePosition $linesV2 'overloaded(1, ;'
    $concurrentIds = @(
        (Send-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2BasicLine.line ($v2BasicLine.text.LastIndexOf('2') + 1))),
        (Send-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2OverloadLine.line $v2OverloadLine.text.IndexOf(';')))
    )
    $concurrent = Wait-ForResponses -Ids $concurrentIds
    Assert-Signature $concurrent[$concurrentIds[0]] 'concurrent basic call' -ActiveParameter 1 -LabelContains 'add(left: number, right: number)'
    Assert-Signature $concurrent[$concurrentIds[1]] 'concurrent overload' -SignatureCount 2 -ActiveSignature 1 -ActiveParameter 1 -LabelContains 'overloaded(value: number, strict: boolean)'
    Pass-Check 'concurrent-signature-requests'

    $filler = ((0..1199 | ForEach-Object { "const signatureFiller$_ = $_;" }) -join "`n")
    $v3 = $v2 + "`n" + $filler + "`n"
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 3 }
        contentChanges = @([ordered]@{ text = $v3 })
    })
    $cancelId = Send-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2CallLine.line $v2CallLine.text.IndexOf(';'))
    Send-Notification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = $cancelId })
    $cancelResponse = Wait-ForResponse -Id $cancelId
    Assert-RpcError $cancelResponse -32800 'cancelled signatureHelp'
    Pass-Check 'cancellation-while-waiting-for-edit-snapshot'

    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 4 }
        contentChanges = @([ordered]@{ text = $v2 })
    })
    $afterCancel = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2CallLine.line $v2CallLine.text.IndexOf(';'))
    Assert-Signature $afterCancel 'signatureHelp after cancellation' -ActiveParameter 2 -LabelContains 'overlayTarget(first: number, second: string, third: boolean)'
    Pass-Check 'signature-help-usable-after-cancellation'

    Send-Notification -Method 'textDocument/didClose' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri } })
    Assert-NullResult (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2CallLine.line $v2CallLine.text.IndexOf(';'))) 'closed document signatureHelp'
    Assert-RpcError (Invoke-Request -Method 'textDocument/signatureHelp' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri }; position = [ordered]@{ line = 0; character = -1 } })) -32602 'malformed signatureHelp after close'
    Pass-Check 'didClose-drops-signature-help-and-keeps-validation'

    Send-Notification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 5; text = $v2 }
    })
    $reopened = Invoke-Request -Method 'textDocument/signatureHelp' -Parameters (New-SignatureParameters $mainUri $v2CallLine.line $v2CallLine.text.IndexOf(';'))
    Assert-Signature $reopened 'reopened overlay signatureHelp' -ActiveParameter 2 -LabelContains 'overlayTarget(first: number, second: string, third: boolean)'
    Pass-Check 'reopen-after-close-signature-help'

    Complete-Session

    $report = [ordered]@{
        passed = $true
        serverDll = $ServerDll
        fixtureRoot = $FixtureRoot
        checks = @($script:Checks)
        checkCount = $script:Checks.Count
    }
    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $reportFullPath = if ([System.IO.Path]::IsPathRooted($ReportPath)) { $ReportPath } else { Join-Path $repoRoot $ReportPath }
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($reportFullPath))) | Out-Null
        [System.IO.File]::WriteAllText($reportFullPath, ($report | ConvertTo-Json -Depth 20), $utf8)
    }
    Write-Host "PASS: signatureHelp protocol regression ($($script:Checks.Count) checks)."
}
catch {
    $failure = $_.Exception.Message
    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $reportFullPath = if ([System.IO.Path]::IsPathRooted($ReportPath)) { $ReportPath } else { Join-Path $repoRoot $ReportPath }
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($reportFullPath))) | Out-Null
        $report = [ordered]@{
            passed = $false
            failure = $failure
            serverDll = $ServerDll
            fixtureRoot = $FixtureRoot
            checks = @($script:Checks)
            checkCount = $script:Checks.Count
        }
        [System.IO.File]::WriteAllText($reportFullPath, ($report | ConvertTo-Json -Depth 20), $utf8)
    }
    if ($null -ne $script:Process -and -not $script:Process.HasExited) {
        try { $script:Process.Kill($true) } catch { }
    }
    throw
}
finally {
    if ($null -ne $script:Process) {
        if (-not $script:Process.HasExited) {
            try { $script:Process.Kill($true) } catch { }
        }
        $script:Process.Dispose()
        $script:Process = $null
        $script:Stdout = $null
    }
}
