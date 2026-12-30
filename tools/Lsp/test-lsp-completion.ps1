#requires -Version 7.0
<#
.SYNOPSIS
Independent protocol-level regression for tscs-lsp textDocument/completion.

.DESCRIPTION
Exercises the built LSP server over JSON-RPC stdio without mocks: capability
advertisement, UTF-16 ranges, scoped identifiers, empty/partial member access,
unsaved overlay edits, version isolation, concurrent requests, cancellation,
didClose, malformed requests, and unopened documents. The fixture is read-only;
overlays are supplied only through didOpen/didChange.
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
    $FixtureRoot = Join-Path $repoRoot 'tools\Lsp\fixtures\lsp-completion'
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
        throw "Completion fixture file not found: $requiredPath"
    }
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
$script:Checks = [System.Collections.Generic.List[string]]::new()
$script:Sequence = 0
$script:Process = $null
$script:Stdout = $null
$script:StderrTask = $null
$script:Notifications = [System.Collections.Generic.List[object]]::new()

function Assert-True {
    param([Parameter(Mandatory)][bool]$Condition, [Parameter(Mandatory)][string]$Message)
    if (-not $Condition) {
        throw "Assertion failed: $Message"
    }
}

function Pass-Check {
    param([Parameter(Mandatory)][string]$Name)
    $script:Checks.Add($Name)
}

function Get-Property {
    param([object]$Object, [Parameter(Mandatory)][string]$Name, [object]$Default = $null)
    if ($null -eq $Object) {
        return $Default
    }

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $Default
    }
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
        if ($remaining -le 0) {
            throw "Timed out reading $($Buffer.Length) LSP payload bytes."
        }

        $task = $stream.ReadAsync($Buffer, $offset, $Buffer.Length - $offset)
        try {
            if (-not $task.Wait($remaining)) {
                throw "Timed out reading $($Buffer.Length) LSP payload bytes."
            }
        }
        catch {
            if ($null -ne $task.Exception) {
                throw $task.Exception.GetBaseException()
            }
            throw
        }

        $read = $task.Result
        if ($read -le 0) {
            throw 'LSP server closed stdout before completing a frame.'
        }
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
        if ($headerBytes.Count -gt 65536) {
            throw 'LSP response header exceeded 64 KiB.'
        }
        if ($headerBytes.Count -ge 4 -and
            $headerBytes[$headerBytes.Count - 4] -eq 13 -and
            $headerBytes[$headerBytes.Count - 3] -eq 10 -and
            $headerBytes[$headerBytes.Count - 2] -eq 13 -and
            $headerBytes[$headerBytes.Count - 1] -eq 10) {
            break
        }
    }

    $headerText = [System.Text.Encoding]::ASCII.GetString($headerBytes.ToArray())
    $contentLength = -1
    foreach ($line in ($headerText -split "`r`n")) {
        if ($line -match '^Content-Length:\s*(\d+)\s*$') {
            $contentLength = [int]$Matches[1]
        }
    }
    if ($contentLength -lt 0) {
        throw "LSP response had no Content-Length header: $headerText"
    }

    $payload = [byte[]]::new($contentLength)
    Read-ExactBytes -Buffer $payload -TimeoutMs $TimeoutMs
    return ($utf8.GetString($payload) | ConvertFrom-Json -Depth 32)
}

function Send-Notification {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null)
    $message = [ordered]@{ jsonrpc = '2.0'; method = $Method }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }
    Write-RpcMessage -Message $message
}

function Send-Request {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null)
    $script:Sequence++
    $message = [ordered]@{ jsonrpc = '2.0'; id = $script:Sequence; method = $Method }
    if ($null -ne $Parameters) {
        $message['params'] = $Parameters
    }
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
        if ($remaining -le 0) {
            throw "Timed out waiting for response id $Id."
        }
        $incoming = Read-RpcMessage -TimeoutMs $remaining
        if (Test-Property $incoming 'id') {
            $incomingId = [int](Get-Property $incoming 'id')
            if ($incomingId -eq $Id -and -not (Test-Property $incoming 'method')) {
                return $incoming
            }
        }
        $script:Notifications.Add($incoming)
    }
}

function Wait-ForResponses {
    param([Parameter(Mandatory)][int[]]$Ids, [int]$TimeoutMs = 30000)
    $pending = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($id in $Ids) {
        [void]$pending.Add($id)
    }
    $received = @{}
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($pending.Count -gt 0) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) {
            throw "Timed out waiting for response ids: $($pending -join ', ')."
        }
        $incoming = Read-RpcMessage -TimeoutMs $remaining
        if ((Test-Property $incoming 'id') -and -not (Test-Property $incoming 'method')) {
            $incomingId = [int](Get-Property $incoming 'id')
            if ($pending.Remove($incomingId)) {
                $received[$incomingId] = $incoming
                continue
            }
        }
        $script:Notifications.Add($incoming)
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
    $found = -1
    for ($line = 0; $line -lt $Lines.Count; $line++) {
        if ($Lines[$line].Trim() -eq $Trimmed) {
            if ($found -lt 0) { $found = 0 }
            if ($found -eq $Occurrence) {
                return @{ line = $line; text = $Lines[$line] }
            }
            $found++
        }
    }
    throw "Fixture line '$Trimmed' occurrence $Occurrence was not found."
}

function New-CompletionParameters {
    param([Parameter(Mandatory)][string]$Uri, [Parameter(Mandatory)][int]$Line, [Parameter(Mandatory)][int]$Character)
    return [ordered]@{
        textDocument = [ordered]@{ uri = $Uri }
        position = [ordered]@{ line = $Line; character = $Character }
        context = [ordered]@{ triggerKind = 1 }
    }
}

function Get-CompletionLabels {
    param([Parameter(Mandatory)][object]$Response)
    $result = Get-Property $Response 'result'
    Assert-True ($null -ne $result) 'Completion response must contain a CompletionList result.'
    return @((Get-Property $result 'items' @()) | ForEach-Object { [string](Get-Property $_ 'label') })
}

function Get-CompletionItems {
    param([Parameter(Mandatory)][object]$Response)
    $result = Get-Property $Response 'result'
    Assert-True ($null -ne $result) 'Completion response must contain a CompletionList result.'
    return @(Get-Property $result 'items' @())
}

function Assert-ContainsLabel {
    param([Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]]$Labels, [Parameter(Mandatory)][string]$Label, [Parameter(Mandatory)][string]$Context)
    Assert-True ($Labels -contains $Label) "$Context expected label '$Label' in [$($Labels -join ', ')]."
}

function Assert-NotContainsLabel {
    param([Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]]$Labels, [Parameter(Mandatory)][string]$Label, [Parameter(Mandatory)][string]$Context)
    Assert-True ($Labels -notcontains $Label) "$Context must not contain label '$Label'."
}

function Complete-Session {
    $shutdown = Invoke-Request -Method 'shutdown' -Parameters $null
    Assert-True ((Test-Property $shutdown 'result') -and $null -eq (Get-Property $shutdown 'result')) 'shutdown result must be null.'
    Send-Notification -Method 'exit' -Parameters $null
    try { $script:Process.StandardInput.BaseStream.Close() } catch { }
    if (-not $script:Process.WaitForExit(10000)) {
        throw 'tscs-lsp did not exit after shutdown/exit.'
    }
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
    if (-not $script:Process.Start()) {
        throw 'Failed to start tscs-lsp.'
    }
    $script:Stdout = $script:Process.StandardOutput.BaseStream
    $script:StderrTask = $script:Process.StandardError.ReadToEndAsync()

    $initialize = Invoke-Request -Method 'initialize' -Parameters ([ordered]@{
        processId = $PID
        clientInfo = [ordered]@{ name = 'tscs-lsp-completion-regression'; version = '1.0.0' }
        rootUri = $rootUri
        workspaceFolders = @([ordered]@{ uri = $rootUri; name = 'lsp1-completion' })
        capabilities = [ordered]@{ textDocument = [ordered]@{ completion = [ordered]@{ completionItem = [ordered]@{ snippetSupport = $false } } } }
    })
    $capabilities = Get-Property (Get-Property $initialize 'result') 'capabilities'
    Assert-True ((Get-Property $capabilities 'positionEncoding') -eq 'utf-16') 'positionEncoding must be utf-16.'
    $completionProvider = Get-Property $capabilities 'completionProvider'
    Assert-True ($null -ne $completionProvider) 'completionProvider must be advertised.'
    $triggers = @(Get-Property $completionProvider 'triggerCharacters' @())
    Assert-True ($triggers -contains '.') 'completionProvider.triggerCharacters must include dot.'
    Send-Notification -Method 'initialized' -Parameters ([ordered]@{})
    Pass-Check 'initialize-advertises-completion-utf16-and-dot-trigger'

    $unopened = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $modelUri 0 0)
    Assert-True ((Test-Property $unopened 'result') -and $null -eq (Get-Property $unopened 'result')) 'unopened document completion must return null.'
    Assert-RpcError (Invoke-Request -Method 'textDocument/completion' -Parameters ([ordered]@{ position = [ordered]@{ line = 0; character = 0 } })) -32602 'missing textDocument'
    Assert-RpcError (Invoke-Request -Method 'textDocument/completion' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri }; position = [ordered]@{ line = -1; character = 0 } })) -32602 'negative completion line'
    Assert-RpcError (Invoke-Request -Method 'textDocument/completion' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = 'untitled:test.ts' }; position = [ordered]@{ line = 0; character = 0 } })) -32602 'non-file completion URI'
    Pass-Check 'negative-invalid-params-and-unopened-uri'

    Send-Notification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 1; text = $overlayV1 }
    })

    $lines = $overlayV1 -split "`n"
    $memberLine = New-LinePosition $lines 'user.;'
    $memberChar = $memberLine.text.IndexOf('.') + 1
    $memberEmpty = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $memberLine.line $memberChar)
    $memberLabels = @(Get-CompletionLabels $memberEmpty)
    Assert-True (($memberLabels -join ',') -eq 'id,name') "user. labels mismatch: $($memberLabels -join ',')"
    $memberItems = @(Get-CompletionItems $memberEmpty)
    $range = Get-Property (Get-Property $memberItems[0] 'textEdit') 'range'
    Assert-True ((Get-Property (Get-Property $range 'start') 'line') -eq $memberLine.line) 'user. replacement start line mismatch.'
    Assert-True ((Get-Property (Get-Property $range 'start') 'character') -eq $memberChar) 'user. replacement start character mismatch.'
    Assert-True ((Get-Property (Get-Property $range 'end') 'character') -eq $memberChar) 'user. replacement end character mismatch.'
    Assert-True ([int](Get-Property $memberItems[0] 'kind') -eq 10) 'user.id must map to LSP Property kind 10.'
    Pass-Check 'member-empty-prefix-on-incomplete-syntax'

    $partialLine = New-LinePosition $lines 'user.na;'
    $partialStart = $partialLine.text.IndexOf('na')
    $partial = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $partialLine.line ($partialStart + 2))
    $partialLabels = @(Get-CompletionLabels $partial)
    Assert-True (($partialLabels -join ',') -eq 'name') "user.na labels mismatch: $($partialLabels -join ',')"
    $partialItem = @(Get-CompletionItems $partial)[0]
    $partialRange = Get-Property (Get-Property $partialItem 'textEdit') 'range'
    Assert-True ((Get-Property (Get-Property $partialRange 'start') 'character') -eq $partialStart) 'partial member replacement start mismatch.'
    Assert-True ((Get-Property (Get-Property $partialRange 'end') 'character') -eq $partialStart + 2) 'partial member replacement end mismatch.'
    Pass-Check 'member-partial-prefix-filters-and-replaces-range'

    $existingMemberLine = New-LinePosition $lines 'user.id;'
    $existingMemberStart = $existingMemberLine.text.IndexOf('id')
    $existingMember = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $existingMemberLine.line $existingMemberStart)
    $existingMemberLabels = @(Get-CompletionLabels $existingMember)
    Assert-True (($existingMemberLabels -join ',') -eq 'id,name') "existing member access labels mismatch: $($existingMemberLabels -join ',')"
    Pass-Check 'member-completion-on-existing-member-name'

    $unknownLine = New-LinePosition $lines 'unknownValue.;'
    $unknownMember = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $unknownLine.line ($unknownLine.text.IndexOf('.') + 1))
    Assert-True (@(Get-CompletionLabels $unknownMember).Count -eq 0) 'unknown receiver member completion must not leak lexical identifiers.'
    Pass-Check 'unknown-receiver-member-completion-is-empty-negative'

    $counterLine = New-LinePosition $lines 'counter.;'
    $counter = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $counterLine.line ($counterLine.text.IndexOf('.') + 1))
    $counterLabels = @(Get-CompletionLabels $counter)
    Assert-True (($counterLabels -join ',') -eq 'count,increment') "counter. labels mismatch: $($counterLabels -join ',')"
    $counterPartialLine = New-LinePosition $lines 'counter.in;'
    $counterPartialStart = $counterPartialLine.text.IndexOf('in')
    $counterPartial = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $counterPartialLine.line ($counterPartialStart + 2))
    Assert-True ((@(Get-CompletionLabels $counterPartial) -join ',') -eq 'increment') 'counter.in must filter to increment.'
    Pass-Check 'class-member-property-and-method-completion'

    $inlineLine = New-LinePosition $lines 'inline.;'
    $inline = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $inlineLine.line ($inlineLine.text.IndexOf('.') + 1))
    $inlineItems = @(Get-CompletionItems $inline)
    $inlineLabels = @($inlineItems | ForEach-Object { [string](Get-Property $_ 'label') })
    Assert-True (($inlineLabels -join ',') -eq 'inlineAlpha,inlineBeta') "inline. labels mismatch: $($inlineLabels -join ',')"
    Assert-True ([int](Get-Property $inlineItems[0] 'kind') -eq 10) 'inlineAlpha must be Property.'
    Assert-True ([int](Get-Property $inlineItems[1] 'kind') -eq 2) 'inlineBeta must be Method.'
    Pass-Check 'object-literal-member-property-and-method-completion'

    $shapeLine = New-LinePosition $lines 'shape.;'
    $shape = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $shapeLine.line ($shapeLine.text.IndexOf('.') + 1))
    $shapeLabels = @(Get-CompletionLabels $shape)
    Assert-True (($shapeLabels -join ',') -eq 'label,overlayField,size') "shape. labels mismatch: $($shapeLabels -join ',')"
    $shapePartialLine = New-LinePosition $lines 'shape.la;'
    $shapePartialStart = $shapePartialLine.text.IndexOf('la')
    $shapePartial = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $shapePartialLine.line ($shapePartialStart + 2))
    Assert-True ((@(Get-CompletionLabels $shapePartial) -join ',') -eq 'label') 'shape.la must filter to label.'
    Pass-Check 'overlay-interface-member-and-partial-completion'

    $emojiLine = New-LinePosition $lines '/*😀*/ localCount;'
    $localStart = $emojiLine.text.IndexOf('localCount')
    $emojiResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $emojiLine.line ($localStart + 5))
    $emojiLabels = @(Get-CompletionLabels $emojiResult)
    Assert-True (($emojiLabels -join ',') -eq 'localCount') "UTF-16 scope completion mismatch: $($emojiLabels -join ',')"
    $emojiItem = @(Get-CompletionItems $emojiResult)[0]
    $emojiRange = Get-Property (Get-Property $emojiItem 'textEdit') 'range'
    Assert-True ((Get-Property (Get-Property $emojiRange 'start') 'character') -eq $localStart) 'UTF-16 replacement start mismatch.'
    Assert-True ((Get-Property (Get-Property $emojiRange 'end') 'character') -eq $localStart + 'localCount'.Length) 'UTF-16 replacement end mismatch.'
    Pass-Check 'utf16-emoji-prefix-and-replacement-range'

    $scopeLine = New-LinePosition $lines ';'
    $scopeResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $scopeLine.line 4)
    $scopeLabels = @(Get-CompletionLabels $scopeResult)
    foreach ($expected in @('modelTag', 'User', 'Counter', 'formatUser', 'greet', 'LocalShape', 'user', 'suffix', 'localCount', 'overlayOnly', 'innerAlias', 'message', 'innerHelper', 'hoistedBlock', 'laterLocal', 'stringMarker', 'templateMarker', 'templateExprMarker', 'regexMarker', 'counter', 'inline', 'shape', 'overlayTopMarker')) {
        Assert-ContainsLabel $scopeLabels $expected 'lexical scope completion'
    }
    foreach ($excluded in @('hiddenInBlock', 'diskOnlyMarker')) {
        Assert-NotContainsLabel $scopeLabels $excluded 'lexical scope completion'
    }
    $scopeItems = @(Get-CompletionItems $scopeResult)
    $localItem = @($scopeItems | Where-Object { (Get-Property $_ 'label') -eq 'localCount' })[0]
    $localRange = Get-Property (Get-Property $localItem 'textEdit') 'range'
    Assert-True ((Get-Property (Get-Property $localRange 'start') 'character') -eq 4) 'empty-prefix scope replacement start must be cursor.'
    Assert-True ((Get-Property (Get-Property $localRange 'end') 'character') -eq 4) 'empty-prefix scope replacement end must be cursor.'
    Pass-Check 'lexical-scope-top-level-import-parameter-local-nested-function'

    $hoistedLine = New-LinePosition $lines 'hoistedBlock;'
    $hoistedResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $hoistedLine.line ($hoistedLine.text.IndexOf('hoistedBlock') + 3))
    Assert-ContainsLabel @(Get-CompletionLabels $hoistedResult) 'hoistedBlock' 'var after nested block'

    $laterLine = New-LinePosition $lines 'laterLocal;'
    $laterResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $laterLine.line ($laterLine.text.IndexOf('laterLocal') + 3))
    Assert-ContainsLabel @(Get-CompletionLabels $laterResult) 'laterLocal' 'declaration later in same scope'
    Pass-Check 'var-function-scope-and-later-declaration-in-scope'

    $defaultParamLine = New-LinePosition $lines 'function defaultParamProbe(firstParam: number, firstCurrent = fir, firstLater: string): void {}'
    $defaultParamResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $defaultParamLine.line ($defaultParamLine.text.IndexOf('fir,') + 3))
    $defaultParamLabels = @(Get-CompletionLabels $defaultParamResult)
    Assert-ContainsLabel $defaultParamLabels 'firstParam' 'function parameter default'
    Assert-NotContainsLabel $defaultParamLabels 'firstCurrent' 'function parameter default'
    Assert-NotContainsLabel $defaultParamLabels 'firstLater' 'function parameter default'
    $arrowDefaultLine = New-LinePosition $lines 'const arrowDefaultProbe = (arrowFirst: number, arrowSecond = ar) => arrowFirst;'
    $arrowDefaultResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $arrowDefaultLine.line ($arrowDefaultLine.text.IndexOf('ar)') + 2))
    $arrowDefaultLabels = @(Get-CompletionLabels $arrowDefaultResult)
    Assert-ContainsLabel $arrowDefaultLabels 'arrowFirst' 'arrow parameter default'
    Assert-NotContainsLabel $arrowDefaultLabels 'arrowSecond' 'arrow parameter default'
    Pass-Check 'parameter-defaults-see-only-earlier-parameters'

    $commentLine = New-LinePosition $lines '// comment local'
    $commentResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $commentLine.line $commentLine.text.Length)
    Assert-True (@(Get-CompletionLabels $commentResult).Count -eq 0) 'line comment must not return identifiers.'
    $blockCommentLine = New-LinePosition $lines '/* block local */'
    $blockCommentResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $blockCommentLine.line ($blockCommentLine.text.IndexOf('local') + 5))
    Assert-True (@(Get-CompletionLabels $blockCommentResult).Count -eq 0) 'block comment must not return identifiers.'
    $stringLine = New-LinePosition $lines 'const stringMarker = "local";'
    $stringResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $stringLine.line ($stringLine.text.IndexOf('"local"') + 6))
    Assert-True (@(Get-CompletionLabels $stringResult).Count -eq 0) 'string literal must not return identifiers.'
    $templateLine = New-LinePosition $lines 'const templateMarker = `local`;'
    $templateResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $templateLine.line ($templateLine.text.IndexOf('`local`') + 6))
    Assert-True (@(Get-CompletionLabels $templateResult).Count -eq 0) 'template literal text must not return identifiers.'
    $regexLine = New-LinePosition $lines 'const regexMarker = /local/;'
    $regexResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $regexLine.line ($regexLine.text.IndexOf('/local/') + 6))
    Assert-True (@(Get-CompletionLabels $regexResult).Count -eq 0) 'regular expression literal must not return identifiers.'
    $templateExprLine = New-LinePosition $lines 'const templateExprMarker = `x ${localCount}`;'
    $templateExprResult = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $templateExprLine.line ($templateExprLine.text.IndexOf('localCount') + 5))
    Assert-ContainsLabel @(Get-CompletionLabels $templateExprResult) 'localCount' 'template substitution expression'
    Pass-Check 'comments-and-literals-block-identifiers-while-template-expression-allows'

    $hiddenInLine = New-LinePosition $lines 'hiddenInBlock;' 0
    $hiddenOutLine = New-LinePosition $lines 'hiddenInBlock;' 1
    $hiddenIn = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $hiddenInLine.line ($hiddenInLine.text.IndexOf('hiddenInBlock') + 3))
    $hiddenInLabels = @(Get-CompletionLabels $hiddenIn)
    Assert-ContainsLabel $hiddenInLabels 'hiddenInBlock' 'inner-block scope completion'
    $hiddenOut = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $hiddenOutLine.line ($hiddenOutLine.text.IndexOf('hiddenInBlock') + 3))
    $hiddenOutLabels = @(Get-CompletionLabels $hiddenOut)
    Assert-True ($hiddenOutLabels.Count -eq 0) "out-of-scope block binding leaked: $($hiddenOutLabels -join ',')"
    Pass-Check 'lexical-shadow-and-out-of-scope-negative'

    Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $diskMain) 'overlay completion must not modify disk source.'
    Pass-Check 'unsaved-overlay-does-not-write-disk'

    $v2 = $overlayV1.Replace('overlayField', 'versionTwoField').Replace('overlayOnly', 'changedOnly').Replace('overlayTopMarker', 'editedTopMarker')
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 2 }
        contentChanges = @([ordered]@{ text = $v2 })
    })
    $linesV2 = $v2 -split "`n"
    $changedLine = [Array]::FindIndex([string[]]$linesV2, [Predicate[string]]{ param($line) $line.Contains('return message') })
    $changedStart = $linesV2[$changedLine].IndexOf('changedOnly')
    $v2Scope = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $changedLine ($changedStart + 7))
    $v2ScopeLabels = @(Get-CompletionLabels $v2Scope)
    Assert-True (($v2ScopeLabels -join ',') -eq 'changedOnly') "post-edit scope labels mismatch: $($v2ScopeLabels -join ',')"
    $v2ShapeLine = New-LinePosition $linesV2 'shape.;'
    $v2Shape = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v2ShapeLine.line ($v2ShapeLine.text.IndexOf('.') + 1))
    $v2ShapeLabels = @(Get-CompletionLabels $v2Shape)
    Assert-ContainsLabel $v2ShapeLabels 'versionTwoField' 'post-edit member completion'
    Assert-NotContainsLabel $v2ShapeLabels 'overlayField' 'post-edit member completion'
    Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $diskMain) 'didChange completion must not modify disk source.'
    Pass-Check 'didChange-version-two-refreshes-scope-and-member'

    $v3 = $v2.Replace('versionTwoField', 'versionThreeField').Replace("    const changedOnly", "    const versionThreeLocal = 9;`n    const changedOnly")
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 3 }
        contentChanges = @([ordered]@{ text = $v3 })
    })
    $linesV3 = $v3 -split "`n"
    $v3Marker = New-LinePosition $linesV3 ';'
    $v3ShapeLine = New-LinePosition $linesV3 'shape.;'
    $v3ScopeId = Send-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3Marker.line 4)
    $v3MemberId = Send-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3ShapeLine.line ($v3ShapeLine.text.IndexOf('.') + 1))
    $concurrent = Wait-ForResponses -Ids @($v3ScopeId, $v3MemberId)
    $v3ScopeLabels = @(Get-CompletionLabels $concurrent[$v3ScopeId])
    Assert-ContainsLabel $v3ScopeLabels 'versionThreeLocal' 'concurrent scope completion'
    Assert-NotContainsLabel $v3ScopeLabels 'overlayOnly' 'concurrent scope completion'
    $v3MemberLabels = @(Get-CompletionLabels $concurrent[$v3MemberId])
    Assert-ContainsLabel $v3MemberLabels 'versionThreeField' 'concurrent member completion'
    Assert-NotContainsLabel $v3MemberLabels 'versionTwoField' 'concurrent member completion'
    Pass-Check 'concurrent-completions-on-version-three-are-coherent'

    $filler = ((0..1199 | ForEach-Object { "const filler$_ = $_;" }) -join "`n")
    $v4 = $v3 + "`n" + $filler + "`n"
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 4 }
        contentChanges = @([ordered]@{ text = $v4 })
    })
    $cancelId = Send-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3Marker.line 4)
    Send-Notification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = $cancelId })
    $cancelResponse = Wait-ForResponse -Id $cancelId
    Assert-RpcError $cancelResponse -32800 'cancelled completion request'
    Pass-Check 'cancellation-while-waiting-for-edit-snapshot'

    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; version = 5 }
        contentChanges = @([ordered]@{ text = $v3 })
    })
    $afterCancel = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3Marker.line 4)
    $afterCancelLabels = @(Get-CompletionLabels $afterCancel)
    Assert-ContainsLabel $afterCancelLabels 'versionThreeLocal' 'completion after cancellation'
    Pass-Check 'completion-usable-after-cancellation'

    Send-Notification -Method 'textDocument/didClose' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri } })
    $closed = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3Marker.line 4)
    Assert-True ((Test-Property $closed 'result') -and $null -eq (Get-Property $closed 'result')) 'closed document completion must return null.'
    Assert-RpcError (Invoke-Request -Method 'textDocument/completion' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri }; position = [ordered]@{ line = $v3Marker.line; character = -1 } })) -32602 'malformed completion after close'
    Pass-Check 'didClose-drops-completion-and-keeps-validation'

    Send-Notification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $mainUri; languageId = 'typescript'; version = 6; text = $v3 }
    })
    $reopened = Invoke-Request -Method 'textDocument/completion' -Parameters (New-CompletionParameters $mainUri $v3Marker.line 4)
    $reopenedLabels = @(Get-CompletionLabels $reopened)
    Assert-ContainsLabel $reopenedLabels 'versionThreeLocal' 'reopened document completion'
    Assert-True ([System.IO.File]::ReadAllText($mainPath) -eq $diskMain) 'reopened overlay completion must not modify disk source.'
    Pass-Check 'reopen-after-close-completes-from-new-overlay'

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
    Write-Host "PASS: completion protocol regression ($($script:Checks.Count) checks)."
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
