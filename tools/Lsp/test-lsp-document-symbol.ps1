#requires -Version 7.0
<#
.SYNOPSIS
Independent protocol regression for tscs-lsp textDocument/documentSymbol.

.DESCRIPTION
Exercises the built LSP server over real JSON-RPC stdio: capability negotiation,
hierarchical and flat responses, UTF-16 ranges, overlays, incomplete syntax,
stable ordering, cancellation, invalid params, and clean shutdown.
#>
[CmdletBinding()]
param(
    [string]$ServerDll = '',
    [string]$FixtureRoot = '',
    [string]$ReportPath = '',
    [string]$DumpPath = ''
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
    $FixtureRoot = Join-Path $repoRoot 'tools\Lsp\fixtures\lsp-document-symbol'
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

$mainPath = Join-Path $FixtureRoot 'src\main.ts'
$changedPath = Join-Path $FixtureRoot 'overlays\main-changed.ts'
$incompletePath = Join-Path $FixtureRoot 'overlays\main-incomplete.ts'
foreach ($requiredPath in @($mainPath, $changedPath, $incompletePath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Document-symbol fixture file not found: $requiredPath"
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
    $json = $Message | ConvertTo-Json -Depth 40 -Compress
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
    return ($utf8.GetString($payload) | ConvertFrom-Json -Depth 40)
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

function Wait-ForResponse {
    param([Parameter(Mandatory)][int]$Id, [int]$TimeoutMs = 30000)
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    while ($true) {
        $remaining = [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds
        if ($remaining -le 0) { throw "Timed out waiting for response id $Id." }
        $incoming = Read-RpcMessage -TimeoutMs $remaining
        if ((Test-Property $incoming 'id') -and -not (Test-Property $incoming 'method')) {
            $incomingId = [int](Get-Property $incoming 'id')
            if ($incomingId -eq $Id) { return $incoming }
        }
    }
}

function Invoke-Request {
    param([Parameter(Mandatory)][string]$Method, [object]$Parameters = $null, [int]$TimeoutMs = 30000)
    $id = Send-Request -Method $Method -Parameters $Parameters
    return Wait-ForResponse -Id $id -TimeoutMs $TimeoutMs
}

function Assert-RpcError {
    param([Parameter(Mandatory)][object]$Response, [Parameter(Mandatory)][int]$Code, [Parameter(Mandatory)][string]$Context)
    Assert-True (-not (Test-Property $Response 'result')) "$Context must not contain result."
    $errorObject = Get-Property $Response 'error'
    Assert-True ($null -ne $errorObject) "$Context must contain error."
    $actual = [int](Get-Property $errorObject 'code' -1)
    Assert-True ($actual -eq $Code) "$Context expected error $Code, got $actual."
}

function Start-LspProcess {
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
    $script:Sequence = 0
}

function Stop-LspProcess {
    param([bool]$Graceful = $true)
    if ($null -eq $script:Process) { return }
    $exitCode = -1
    try {
        if ($Graceful -and -not $script:Process.HasExited) {
            $shutdown = Invoke-Request -Method 'shutdown' -Parameters $null
            Assert-True (-not (Test-Property $shutdown 'error') -and (Test-Property $shutdown 'result') -and $null -eq (Get-Property $shutdown 'result')) 'shutdown must return null result.'
            Send-Notification -Method 'exit' -Parameters $null
            if (-not $script:Process.WaitForExit(10000)) { throw 'Server did not exit after exit notification.' }
            $exitCode = $script:Process.ExitCode
            Assert-True ($exitCode -eq 0) "Server exited with $exitCode."
        }
    }
    finally {
        if (-not $script:Process.HasExited) {
            try { $script:Process.Kill($true) } catch { }
        }
        $script:Process.Dispose()
        $script:Process = $null
        $script:Stdout = $null
        $script:StderrTask = $null
    }
}

function Initialize-Lsp {
    param([Parameter(Mandatory)][bool]$Hierarchical)
    $rootUri = Get-FileUri $FixtureRoot
    $response = Invoke-Request -Method 'initialize' -Parameters ([ordered]@{
        processId = $PID
        rootUri = $rootUri
        capabilities = [ordered]@{
            textDocument = [ordered]@{
                documentSymbol = [ordered]@{
                    hierarchicalDocumentSymbolSupport = $Hierarchical
                }
            }
        }
    })
    Assert-True (-not (Test-Property $response 'error')) 'initialize must succeed.'
    $capabilities = Get-Property (Get-Property $response 'result') 'capabilities'
    Assert-True ((Get-Property $capabilities 'positionEncoding') -eq 'utf-16') 'positionEncoding must be utf-16.'
    Assert-True ((Get-Property $capabilities 'documentSymbolProvider') -eq $true) 'documentSymbolProvider must be advertised.'
    Send-Notification -Method 'initialized' -Parameters ([ordered]@{})
    return $response
}

function Open-Document {
    param([Parameter(Mandatory)][string]$Uri, [Parameter(Mandatory)][int]$Version, [Parameter(Mandatory)][string]$Text)
    Send-Notification -Method 'textDocument/didOpen' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $Uri; languageId = 'typescript'; version = $Version; text = $Text }
    })
}

function Change-Document {
    param([Parameter(Mandatory)][string]$Uri, [Parameter(Mandatory)][int]$Version, [Parameter(Mandatory)][string]$Text)
    Send-Notification -Method 'textDocument/didChange' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $Uri; version = $Version }
        contentChanges = @([ordered]@{ text = $Text })
    })
}

function Request-Symbols {
    param([Parameter(Mandatory)][string]$Uri)
    return Invoke-Request -Method 'textDocument/documentSymbol' -Parameters ([ordered]@{
        textDocument = [ordered]@{ uri = $Uri }
    })
}

function Get-Symbol-Result {
    param([Parameter(Mandatory)][object]$Response, [Parameter(Mandatory)][string]$Context)
    Assert-True (-not (Test-Property $Response 'error')) "$Context must not return an error."
    Assert-True (Test-Property $Response 'result') "$Context must contain a result."
    return @(Get-Property $Response 'result')
}

function Get-ChildNames {
    param([Parameter(Mandatory)][object]$Symbol)
    return @(@(Get-Property $Symbol 'children') | ForEach-Object { [string](Get-Property $_ 'name') })
}

function Find-Symbol {
    param([Parameter(Mandatory)][object[]]$Symbols, [Parameter(Mandatory)][string]$Name, [int]$Occurrence = 0)
    $found = 0
    foreach ($symbol in $Symbols) {
        if ((Get-Property $symbol 'name') -ceq $Name) {
            if ($found -eq $Occurrence) { return $symbol }
            $found++
        }
    }
    throw "Symbol '$Name' occurrence $Occurrence not found."
}

function Assert-Names-In-Order {
    param([Parameter(Mandatory)][object[]]$Symbols, [Parameter(Mandatory)][string[]]$Expected, [Parameter(Mandatory)][string]$Context)
    $actual = @($Symbols | ForEach-Object { [string](Get-Property $_ 'name') })
    Assert-True (($actual -join '|') -ceq ($Expected -join '|')) "$Context names mismatch: expected $($Expected -join ', '); got $($actual -join ', ')."
}

function Assert-Hierarchical-Node {
    param([Parameter(Mandatory)][object]$Symbol, [Parameter(Mandatory)][string]$Context)
    Assert-True (Test-Property $Symbol 'name') "$Context must have name."
    Assert-True (Test-Property $Symbol 'kind') "$Context must have kind."
    Assert-True (Test-Property $Symbol 'range') "$Context must have range."
    Assert-True (Test-Property $Symbol 'selectionRange') "$Context must have selectionRange."
    Assert-True (Test-Property $Symbol 'children') "$Context must have children."
    Assert-True (-not (Test-Property $Symbol 'location')) "$Context hierarchical symbol must not carry flat location."
    $range = Get-Property $Symbol 'range'
    $selection = Get-Property $Symbol 'selectionRange'
    $rangeStart = Get-Property $range 'start'
    $rangeEnd = Get-Property $range 'end'
    $selectionStart = Get-Property $selection 'start'
    $selectionEnd = Get-Property $selection 'end'
    Assert-True ([int](Get-Property $selectionStart 'line') -ge [int](Get-Property $rangeStart 'line')) "$Context selection starts before range."
    if ([int](Get-Property $selectionStart 'line') -eq [int](Get-Property $rangeStart 'line')) {
        Assert-True ([int](Get-Property $selectionStart 'character') -ge [int](Get-Property $rangeStart 'character')) "$Context selection starts before range character."
    }
    Assert-True ([int](Get-Property $selectionEnd 'line') -le [int](Get-Property $rangeEnd 'line')) "$Context selection ends after range."
    foreach ($child in @(Get-Property $Symbol 'children')) {
        Assert-Hierarchical-Node -Symbol $child -Context "$Context/$([string](Get-Property $child 'name'))"
    }
}

$mainText = [System.IO.File]::ReadAllText($mainPath)
$changedText = [System.IO.File]::ReadAllText($changedPath)
$incompleteText = [System.IO.File]::ReadAllText($incompletePath)
$mainUri = Get-FileUri $mainPath
$mainLines = $mainText -split "`n"

try {
    Start-LspProcess
    Initialize-Lsp -Hierarchical $true | Out-Null
    Open-Document -Uri $mainUri -Version 1 -Text $mainText

    $hierarchical = Get-Symbol-Result (Request-Symbols $mainUri) 'initial hierarchical request'
    if (-not [string]::IsNullOrWhiteSpace($DumpPath)) {
        $dumpFullPath = if ([System.IO.Path]::IsPathRooted($DumpPath)) { $DumpPath } else { Join-Path $repoRoot $DumpPath }
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($dumpFullPath))) | Out-Null
        [System.IO.File]::WriteAllText($dumpFullPath, ($hierarchical | ConvertTo-Json -Depth 40), $utf8)
    }
    Assert-Names-In-Order $hierarchical @('Demo', 'afterEmoji', 'objectValue') 'top-level hierarchy'
    foreach ($symbol in $hierarchical) { Assert-Hierarchical-Node -Symbol $symbol -Context ([string](Get-Property $symbol 'name')) }
    Pass-Check 'hierarchical-shape-and-top-level-order'

    $demo = Find-Symbol $hierarchical 'Demo'
    Assert-True ([int](Get-Property $demo 'kind') -eq 3) 'Demo must be Namespace kind 3.'
    Assert-Names-In-Order @(Get-Property $demo 'children') @('Shape', 'Color', 'Box', 'Alias', 'helper') 'Demo children'
    $shape = Find-Symbol @(Get-Property $demo 'children') 'Shape'
    Assert-True ([int](Get-Property $shape 'kind') -eq 11) 'Shape must be Interface kind 11.'
    Assert-Names-In-Order @(Get-Property $shape 'children') @('label', 'area', '()', 'new()', '[]') 'Shape members'
    $color = Find-Symbol @(Get-Property $demo 'children') 'Color'
    Assert-True ([int](Get-Property $color 'kind') -eq 10) 'Color must be Enum kind 10.'
    Assert-Names-In-Order @(Get-Property $color 'children') @('Red', 'Blue') 'Enum members'
    $alias = Find-Symbol @(Get-Property $demo 'children') 'Alias'
    Assert-True ([int](Get-Property $alias 'kind') -eq 5) 'Type alias kind matches the pinned Go outline mapping.'
    Pass-Check 'namespace-interface-enum-type-alias-hierarchy'

    $box = Find-Symbol @(Get-Property $demo 'children') 'Box'
    Assert-True ([int](Get-Property $box 'kind') -eq 5) 'Box must be Class kind 5.'
    Assert-Names-In-Order @(Get-Property $box 'children') @('label', 'count', 'constructor', 'value', 'hidden', 'current', 'current', 'area') 'Box children'
    $boxConstructor = Find-Symbol @(Get-Property $box 'children') 'constructor'
    Assert-True ([int](Get-Property $boxConstructor 'kind') -eq 9) 'constructor kind must be 9.'
    Assert-Names-In-Order @(Get-Property $boxConstructor 'children') @('local') 'constructor body children'
    $area = Find-Symbol @(Get-Property $box 'children') 'area'
    Assert-True ([int](Get-Property $area 'kind') -eq 6) 'area kind must be Method 6.'
    Assert-Names-In-Order @(Get-Property $area 'children') @('inner') 'method body children'
    $innerVariable = Find-Symbol @(Get-Property $area 'children') 'inner'
    Assert-True ([int](Get-Property $innerVariable 'kind') -eq 13) 'inner must be Variable 13.'
    Assert-True (@(Get-Property $innerVariable 'children').Count -eq 0) 'variable initializer root must not add a duplicate arrow symbol.'
    Pass-Check 'class-method-accessor-parameter-property-and-assigned-arrow'

    $helper = Find-Symbol @(Get-Property $demo 'children') 'helper'
    Assert-Names-In-Order @(Get-Property $helper 'children') @('nested') 'helper body children'
    $nested = Find-Symbol @(Get-Property $helper 'children') 'nested'
    Assert-True (@(Get-Property $nested 'children').Count -eq 0) 'function initializer root must not add a duplicate function symbol.'
    Pass-Check 'function-body-and-initializer-root-exclusion'

    $objectValue = Find-Symbol $hierarchical 'objectValue'
    Assert-Names-In-Order @(Get-Property $objectValue 'children') @('property', 'method') 'object literal children'
    $method = Find-Symbol @(Get-Property $objectValue 'children') 'method'
    Assert-True ([int](Get-Property $method 'kind') -eq 6) 'object method kind must be Method 6.'
    Assert-Names-In-Order @(Get-Property $method 'children') @('local') 'object method body'
    Pass-Check 'object-literal-property-and-method-children'

    $afterEmoji = Find-Symbol $hierarchical 'afterEmoji'
    $emojiLineIndex = -1
    for ($i = 0; $i -lt $mainLines.Count; $i++) { if ($mainLines[$i].Contains('afterEmoji')) { $emojiLineIndex = $i; break } }
    Assert-True ($emojiLineIndex -ge 0) 'fixture must contain afterEmoji line.'
    $emojiLine = $mainLines[$emojiLineIndex]
    $afterRangeStart = Get-Property (Get-Property $afterEmoji 'range') 'start'
    $afterSelectionStart = Get-Property (Get-Property $afterEmoji 'selectionRange') 'start'
    Assert-True ([int](Get-Property $afterRangeStart 'line') -eq $emojiLineIndex) 'afterEmoji range line mismatch.'
    Assert-True ([int](Get-Property $afterRangeStart 'character') -eq $emojiLine.IndexOf('export')) 'afterEmoji range must start at export after UTF-16-aware comment.'
    Assert-True ([int](Get-Property $afterSelectionStart 'character') -eq $emojiLine.IndexOf('afterEmoji')) 'afterEmoji selection must use UTF-16 characters.'
    Pass-Check 'utf16-ranges-and-selection'

    Change-Document -Uri $mainUri -Version 2 -Text $changedText
    $overlayOutline = Get-Symbol-Result (Request-Symbols $mainUri) 'changed overlay request'
    Assert-Names-In-Order $overlayOutline @('Demo', 'overlayOnly') 'overlay top-level symbols'
    Assert-Names-In-Order @(Get-Property (Find-Symbol $overlayOutline 'Demo') 'children') @('Box') 'overlay namespace children'
    Assert-Names-In-Order @(Get-Property (Find-Symbol @(Get-Property (Find-Symbol $overlayOutline 'Demo') 'children') 'Box') 'children') @('constructor', 'value') 'overlay class children'
    Pass-Check 'overlay-change-replaces-outline'

    Change-Document -Uri $mainUri -Version 3 -Text $incompleteText
    $incompleteOutline = Get-Symbol-Result (Request-Symbols $mainUri) 'incomplete syntax request'
    Assert-Names-In-Order $incompleteOutline @('Partial', 'stillVisible') 'incomplete syntax top-level symbols'
    $partial = Find-Symbol $incompleteOutline 'Partial'
    $partialChildNames = @(Get-Property $partial 'children' | ForEach-Object { [string](Get-Property $_ 'name') })
    Assert-True ($partialChildNames -contains 'constructor') 'incomplete file must retain constructor symbol.'
    Assert-True ($partialChildNames -contains 'value') 'incomplete file must retain parameter property symbol.'
    Assert-True ($partialChildNames -contains 'method') 'incomplete file must retain method symbol.'
    Pass-Check 'incomplete-syntax-preserves-available-symbols'

    Change-Document -Uri $mainUri -Version 4 -Text $mainText
    $stableA = Get-Symbol-Result (Request-Symbols $mainUri) 'stable request A'
    $stableB = Get-Symbol-Result (Request-Symbols $mainUri) 'stable request B'
    Assert-True (($stableA | ConvertTo-Json -Depth 40 -Compress) -ceq ($stableB | ConvertTo-Json -Depth 40 -Compress)) 'Repeated documentSymbol responses must be stable.'
    Pass-Check 'stable-repeat-order-and-content'

    $filler = ((0..1499 | ForEach-Object { "export const cancelFiller$_ = $_;" }) -join "`n")
    $hugeText = $mainText + "`n" + $filler + "`n"
    Change-Document -Uri $mainUri -Version 5 -Text $hugeText
    $cancelId = Send-Request -Method 'textDocument/documentSymbol' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = $mainUri } })
    Send-Notification -Method '$/cancelRequest' -Parameters ([ordered]@{ id = $cancelId })
    $cancelResponse = Wait-ForResponse -Id $cancelId -TimeoutMs 30000
    Assert-RpcError $cancelResponse -32800 'cancelled documentSymbol'
    Pass-Check 'cancellation-while-waiting-for-edit-snapshot'

    Change-Document -Uri $mainUri -Version 6 -Text $mainText
    $afterCancel = Get-Symbol-Result (Request-Symbols $mainUri) 'request after cancellation'
    Assert-Names-In-Order $afterCancel @('Demo', 'afterEmoji', 'objectValue') 'outline after cancellation recovery'
    Pass-Check 'outline-recovers-after-cancellation'

    $invalidDocument = Invoke-Request -Method 'textDocument/documentSymbol' -Parameters ([ordered]@{})
    Assert-RpcError $invalidDocument -32602 'missing textDocument'
    $invalidUri = Invoke-Request -Method 'textDocument/documentSymbol' -Parameters ([ordered]@{ textDocument = [ordered]@{ uri = 'untitled:Untitled-1' } })
    Assert-RpcError $invalidUri -32602 'non-file documentSymbol uri'
    Pass-Check 'invalid-params-fail-closed'

    Stop-LspProcess -Graceful $true
    Pass-Check 'hierarchical-stdio-shutdown-exit'

    Start-LspProcess
    Initialize-Lsp -Hierarchical $false | Out-Null
    Open-Document -Uri $mainUri -Version 1 -Text $mainText
    $flat = Get-Symbol-Result (Request-Symbols $mainUri) 'flat documentSymbol request'
    Assert-True ($flat.Count -gt $hierarchical.Count) 'flat response must expand nested symbols.'
    foreach ($item in $flat) {
        Assert-True (Test-Property $item 'location') 'flat item must have location.'
        Assert-True (-not (Test-Property $item 'selectionRange')) 'flat item must not have selectionRange.'
        Assert-True (-not (Test-Property $item 'children')) 'flat item must not have children.'
        $location = Get-Property $item 'location'
        Assert-True ([string](Get-Property $location 'uri') -ceq $mainUri) 'flat location uri mismatch.'
        Assert-True (Test-Property $location 'range') 'flat location must have range.'
    }
    $flatDemo = Find-Symbol $flat 'Demo'
    Assert-True (-not (Test-Property $flatDemo 'containerName')) 'root flat symbol must omit containerName.'
    $flatShape = Find-Symbol $flat 'Shape'
    Assert-True ((Get-Property $flatShape 'containerName') -ceq 'Demo') 'Shape containerName must be Demo.'
    $flatLabel = Find-Symbol $flat 'label'
    Assert-True ((Get-Property $flatLabel 'containerName') -ceq 'Shape') 'label containerName must be Shape.'
    $flatConstructor = Find-Symbol $flat 'constructor'
    Assert-True ((Get-Property $flatConstructor 'containerName') -ceq 'Box') 'constructor containerName must be Box.'
    $flatLocal = Find-Symbol $flat 'local'
    Assert-True ((Get-Property $flatLocal 'containerName') -ceq 'constructor') 'local containerName must be constructor.'
    Assert-True ($flat.IndexOf($flatDemo) -lt $flat.IndexOf($flatShape)) 'flat response must preserve preorder.'
    Pass-Check 'flat-symbol-information-fallback-and-container-names'

    Stop-LspProcess -Graceful $true
    Pass-Check 'flat-stdio-shutdown-exit'

    $summary = "documentSymbol LSP stdio regression PASS ($($script:Checks.Count) checks)."
    Write-Host $summary
    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $reportFullPath = if ([System.IO.Path]::IsPathRooted($ReportPath)) { $ReportPath } else { Join-Path $repoRoot $ReportPath }
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($reportFullPath))) | Out-Null
        $report = [ordered]@{
            passed = $true
            checks = @($script:Checks)
            checkCount = $script:Checks.Count
            serverDll = $ServerDll
            fixtureRoot = $FixtureRoot
        }
        [System.IO.File]::WriteAllText($reportFullPath, ($report | ConvertTo-Json -Depth 20), $utf8)
    }
}
catch {
    $failure = $_.Exception.Message
    if ($null -ne $script:Process -and -not $script:Process.HasExited) {
        try { $script:Process.Kill($true) } catch { }
    }
    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $reportFullPath = if ([System.IO.Path]::IsPathRooted($ReportPath)) { $ReportPath } else { Join-Path $repoRoot $ReportPath }
        [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName([System.IO.Path]::GetFullPath($reportFullPath))) | Out-Null
        $report = [ordered]@{
            passed = $false
            failure = $failure
            checks = @($script:Checks)
            serverDll = $ServerDll
            fixtureRoot = $FixtureRoot
        }
        [System.IO.File]::WriteAllText($reportFullPath, ($report | ConvertTo-Json -Depth 20), $utf8)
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
