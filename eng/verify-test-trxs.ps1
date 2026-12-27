<#
.SYNOPSIS
Verifies after full/unit/integration TRX files against a baseline TRX by testId.

.DESCRIPTION
Primary key is UnitTestResult@testId (never testName: display names can be
truncated and collide). The script checks:
  * after full covers every baseline testId, except explicit additions,
    explicit removals, and explicit replacements;
  * every result in every input TRX is Passed and Counters report 0 skips /
    notExecuted (and no failed/error/timeout/aborted/notRunnable results);
  * after unit and after integration are disjoint and their union equals
    after full;
  * className, methodName, and testName agree per testId across baseline and
    after full/unit/integration.

Replacements are explicit testId pairs. A shorthand '-Replacements old=new'
is accepted only when the resolved class/method/testName mappings are
identical (for example a testId change caused by moving a file). Signature-
changing replacements (for example flaky -> deterministic) require
-MappingFile with explicit fromSignature/toSignature objects:
  { "className": "...", "methodName": "...", "parameterSignature": "..." }
parameterSignature is the suffix of TRX testName after className.methodName
(empty string for a non-parameterized Fact). The mapping is validated against
the TRX definitions; counts alone never authorize a change.

Writes JSON and Markdown reports, prints the difference list, and throws
(exit code 1) when any violation exists.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaselineTrx,

    [Parameter(Mandatory = $true)]
    [string]$AfterFullTrx,

    [Parameter(Mandatory = $true)]
    [string]$AfterUnitTrx,

    [Parameter(Mandatory = $true)]
    [string]$AfterIntegrationTrx,

    # TestIds present in after full but not in baseline (explicit additions).
    [string[]]$AllowAddedTestIds = @(),

    # Baseline testIds expected to be absent from after full (explicit removals).
    [string[]]$AllowRemovedTestIds = @(),

    # Shorthand replacements 'baselineTestId=afterTestId' (identical signature only).
    [string[]]$Replacements = @(),

    # JSON manifest with allowAddedTestIds, allowRemovedTestIds, and/or
    # replacements carrying explicit fromSignature/toSignature objects.
    [string]$MappingFile = '',

    [string]$ReportDirectory = '',
    [string]$JsonReportPath = '',
    [string]$MarkdownReportPath = ''
)

$ErrorActionPreference = 'Stop'

$script:ExpectedTrxNamespace = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
$script:RepoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$script:Violations = [System.Collections.Generic.List[object]]::new()
$script:Differences = [System.Collections.Generic.List[object]]::new()
$script:Warnings = [System.Collections.Generic.List[object]]::new()

function New-StringSet {
    param([string[]]$Values = @())
    $set = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($value in @($Values)) {
        if ($null -ne $value) { [void]$set.Add([string]$value) }
    }
    return ,$set
}

function Get-ChildElements {
    param($Node, [string]$LocalName)
    if ($null -eq $Node) { return }
    foreach ($child in $Node.ChildNodes) {
        if ($child.NodeType -eq [System.Xml.XmlNodeType]::Element -and $child.LocalName -eq $LocalName) {
            $child
        }
    }
}

function Get-FirstChildElement {
    param($Node, [string]$LocalName)
    if ($null -eq $Node) { return $null }
    foreach ($child in $Node.ChildNodes) {
        if ($child.NodeType -eq [System.Xml.XmlNodeType]::Element -and $child.LocalName -eq $LocalName) {
            return $child
        }
    }
    return $null
}

function Get-ParameterSignature {
    param([string]$ClassName, [string]$MethodName, [string]$TestName)
    if ([string]::IsNullOrEmpty($ClassName) -or [string]::IsNullOrEmpty($MethodName) -or [string]::IsNullOrEmpty($TestName)) {
        return $null
    }
    $prefix = $ClassName + '.' + $MethodName
    if ([string]::Equals($TestName, $prefix, [StringComparison]::Ordinal)) { return '' }
    if ($TestName.StartsWith($prefix + '(', [StringComparison]::Ordinal)) {
        return $TestName.Substring($prefix.Length)
    }
    return $null
}

function New-SignatureFromRecord {
    param($Record)
    if ($null -eq $Record) { return $null }
    return [pscustomobject]@{
        className = [string]$Record.className
        methodName = [string]$Record.methodName
        parameterSignature = if ($null -eq $Record.parameterSignature) { $null } else { [string]$Record.parameterSignature }
    }
}

function Test-SignatureEqual {
    param($Left, $Right)
    if ($null -eq $Left -or $null -eq $Right) { return $false }
    if ($null -eq $Left.parameterSignature -or $null -eq $Right.parameterSignature) { return $false }
    return [string]::Equals([string]$Left.className, [string]$Right.className, [StringComparison]::Ordinal) -and
        [string]::Equals([string]$Left.methodName, [string]$Right.methodName, [StringComparison]::Ordinal) -and
        [string]::Equals([string]$Left.parameterSignature, [string]$Right.parameterSignature, [StringComparison]::Ordinal)
}

function Format-Signature {
    param($Signature)
    if ($null -eq $Signature) { return '<missing>' }
    $parameterText = if ($null -eq $Signature.parameterSignature) { '<missing>' } else { [string]$Signature.parameterSignature }
    return ('{0}.{1}{2}' -f $Signature.className, $Signature.methodName, $parameterText)
}

function Add-Violation {
    param([string]$Code, [string]$Message, [string]$Source = '', [string]$TestId = '', $Details = $null)
    $entry = [ordered]@{ code = $Code; message = $Message; source = $Source; testId = $TestId }
    if ($null -ne $Details) { $entry.details = $Details }
    $script:Violations.Add([pscustomobject]$entry)
}

function Add-Difference {
    param(
        [string]$Category,
        [ValidateSet('error', 'allowed')]
        [string]$Severity,
        [string]$Source,
        [string]$TestId,
        $Record,
        [string]$Detail
    )
    $className = ''
    $methodName = ''
    $testName = ''
    if ($null -ne $Record) {
        if ($Record.PSObject.Properties.Name -contains 'className') { $className = [string]$Record.className }
        if ($Record.PSObject.Properties.Name -contains 'methodName') { $methodName = [string]$Record.methodName }
        if ($Record.PSObject.Properties.Name -contains 'testName') { $testName = [string]$Record.testName }
        elseif ($Record.PSObject.Properties.Name -contains 'name') { $testName = [string]$Record.name }
    }
    $script:Differences.Add([pscustomobject][ordered]@{
        category = $Category
        severity = $Severity
        source = $Source
        testId = $TestId
        className = $className
        methodName = $methodName
        testName = $testName
        detail = $Detail
    })
}

function Add-Warning {
    param([string]$Code, [string]$Message, [string]$TestId = '')
    $script:Warnings.Add([pscustomobject][ordered]@{ code = $Code; testId = $TestId; message = $Message })
}

function Add-ReplacementIssue {
    param([string]$Code, [string]$Message, [string]$FromId, [string]$ToId)
    Add-Violation -Code $Code -Message $Message -Source 'replacement' -TestId $FromId -Details @{ fromTestId = $FromId; toTestId = $ToId }
    Add-Difference -Category 'replacementViolation' -Severity 'error' -Source 'replacement' -TestId $FromId -Record $null -Detail "from=$FromId to=$ToId :: $Message"
}

function Read-TrxModel {
    param([string]$Path, [string]$Label)

    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "$Label TRX not found: $fullPath"
    }

    $sha256 = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $document = [System.Xml.XmlDocument]::new()
    try {
        $document.Load($fullPath)
    }
    catch {
        throw "Unable to parse $Label TRX '$fullPath': $($_.Exception.Message)"
    }

    $root = $document.DocumentElement
    if ($null -eq $root -or $root.LocalName -ne 'TestRun') {
        throw "$Label is not a TRX TestRun document: $fullPath"
    }
    if (-not [string]::Equals($root.NamespaceURI, $script:ExpectedTrxNamespace, [StringComparison]::Ordinal)) {
        throw "Unexpected TRX namespace '$($root.NamespaceURI)' in $Label ('$fullPath')."
    }

    $timesNode = Get-FirstChildElement $root 'Times'
    $startTime = if ($null -ne $timesNode) { $timesNode.GetAttribute('start') } else { '' }
    $finishTime = if ($null -ne $timesNode) { $timesNode.GetAttribute('finish') } else { '' }

    $definitions = @{}
    $duplicateDefinitionIds = [System.Collections.Generic.List[string]]::new()
    $definitionViolations = [System.Collections.Generic.List[object]]::new()
    $definitionCount = 0

    $definitionsNode = Get-FirstChildElement $root 'TestDefinitions'
    if ($null -eq $definitionsNode) {
        $definitionViolations.Add([pscustomobject]@{ testId = ''; kind = 'missingTestDefinitions'; detail = "TRX '$Label' has no TestDefinitions element." })
        Add-Violation -Code 'MISSING_TEST_DEFINITIONS' -Message "TRX '$Label' has no TestDefinitions element." -Source $Label
    }
    else {
        foreach ($unitTestNode in @(Get-ChildElements $definitionsNode 'UnitTest')) {
            $definitionCount++
            $id = $unitTestNode.GetAttribute('id')
            $name = $unitTestNode.GetAttribute('name')
            $methodNode = Get-FirstChildElement $unitTestNode 'TestMethod'
            $className = if ($null -ne $methodNode) { $methodNode.GetAttribute('className') } else { '' }
            $methodName = if ($null -ne $methodNode) { $methodNode.GetAttribute('name') } else { '' }
            if ([string]::IsNullOrEmpty($id)) {
                $definitionViolations.Add([pscustomobject]@{ testId = ''; kind = 'emptyDefinitionId'; detail = "Definition without id: $name" })
                Add-Violation -Code 'DEFINITION_WITHOUT_ID' -Message ("Definition without id in {0}: '{1}'." -f $Label, $name) -Source $Label
                continue
            }
            if ($definitions.ContainsKey($id)) {
                $duplicateDefinitionIds.Add($id)
                Add-Violation -Code 'DUPLICATE_DEFINITION_ID' -Message "Duplicate UnitTest definition testId '$id' in $Label." -Source $Label -TestId $id
                Add-Difference -Category 'duplicateTestId' -Severity 'error' -Source $Label -TestId $id -Record ([pscustomobject]@{ className = $className; methodName = $methodName; testName = $name }) -Detail 'Duplicate UnitTest definition id (testId is the primary key).'
                continue
            }
            $definition = [pscustomobject]@{
                testId = $id
                className = $className
                methodName = $methodName
                testName = $name
            }
            $definitions[$id] = $definition
            if ([string]::IsNullOrEmpty($className) -or [string]::IsNullOrEmpty($methodName) -or [string]::IsNullOrEmpty($name)) {
                $definitionViolations.Add([pscustomobject]@{ testId = $id; kind = 'incompleteDefinition'; detail = 'Missing className, methodName, or testName in TestMethod/UnitTest.' })
                Add-Violation -Code 'INCOMPLETE_DEFINITION' -Message "Incomplete definition for testId '$id' in $Label." -Source $Label -TestId $id
                Add-Difference -Category 'definitionViolation' -Severity 'error' -Source $Label -TestId $id -Record $definition -Detail 'Definition is missing className, methodName, or testName.'
            }
        }
    }

    $results = @{}
    $resultCount = 0
    $duplicateResultIds = [System.Collections.Generic.List[string]]::new()
    $outcomeCounts = @{}
    $nonPassed = [System.Collections.Generic.List[object]]::new()
    $skipOrNotExecutedCount = 0
    $resultViolations = [System.Collections.Generic.List[object]]::new()
    $nameMismatches = [System.Collections.Generic.List[object]]::new()

    $resultsNode = Get-FirstChildElement $root 'Results'
    if ($null -eq $resultsNode) {
        $resultViolations.Add([pscustomobject]@{ testId = ''; kind = 'missingResults'; detail = "TRX '$Label' has no Results element." })
        Add-Violation -Code 'MISSING_RESULTS' -Message "TRX '$Label' has no Results element." -Source $Label
    }
    else {
        foreach ($resultNode in @(Get-ChildElements $resultsNode 'UnitTestResult')) {
            $resultCount++
            $id = $resultNode.GetAttribute('testId')
            $testName = $resultNode.GetAttribute('testName')
            $outcome = $resultNode.GetAttribute('outcome')
            $duration = $resultNode.GetAttribute('duration')

            if (-not $outcomeCounts.ContainsKey($outcome)) { $outcomeCounts[$outcome] = 0 }
            $outcomeCounts[$outcome] = [int]$outcomeCounts[$outcome] + 1
            $isPassed = [string]::Equals($outcome, 'Passed', [StringComparison]::Ordinal)
            $isSkipOrNotExecuted = [string]::Equals($outcome, 'NotExecuted', [StringComparison]::OrdinalIgnoreCase) -or [string]::Equals($outcome, 'Skipped', [StringComparison]::OrdinalIgnoreCase)
            if ($isSkipOrNotExecuted) { $skipOrNotExecutedCount++ }
            if (-not $isPassed) {
                $nonPassed.Add([pscustomobject]@{
                    source = $Label
                    testId = $id
                    testName = $testName
                    outcome = $outcome
                    skipOrNotExecuted = $isSkipOrNotExecuted
                    duration = $duration
                })
                Add-Violation -Code 'NON_PASSED_OUTCOME' -Message "Non-Passed outcome '$outcome' for testId '$id' in $Label." -Source $Label -TestId $id -Details @{ outcome = $outcome; testName = $testName }
                $outcomeDetail = "outcome=$outcome"
                if ($isSkipOrNotExecuted) { $outcomeDetail += ' (skip/notExecuted)' }
                Add-Difference -Category 'nonPassedOutcome' -Severity 'error' -Source $Label -TestId $id -Record ([pscustomobject]@{ className = ''; methodName = ''; testName = $testName }) -Detail $outcomeDetail
            }

            if ([string]::IsNullOrEmpty($id)) {
                $resultViolations.Add([pscustomobject]@{ testId = ''; kind = 'emptyResultTestId'; detail = "UnitTestResult without testId (testName='$testName')." })
                Add-Violation -Code 'RESULT_WITHOUT_TESTID' -Message "UnitTestResult without testId in $Label (testName='$testName')." -Source $Label
                continue
            }
            if ($results.ContainsKey($id)) {
                $duplicateResultIds.Add($id)
                Add-Violation -Code 'DUPLICATE_RESULT_ID' -Message "Duplicate UnitTestResult testId '$id' in $Label." -Source $Label -TestId $id
                Add-Difference -Category 'duplicateTestId' -Severity 'error' -Source $Label -TestId $id -Record ([pscustomobject]@{ className = ''; methodName = ''; testName = $testName }) -Detail 'Duplicate UnitTestResult for the same testId.'
                continue
            }

            $definition = if ($definitions.ContainsKey($id)) { $definitions[$id] } else { $null }
            $className = if ($null -ne $definition) { [string]$definition.className } else { '' }
            $methodName = if ($null -ne $definition) { [string]$definition.methodName } else { '' }
            $parameterSignature = $null
            if ($null -eq $definition) {
                $resultViolations.Add([pscustomobject]@{ testId = $id; kind = 'resultWithoutDefinition'; detail = "UnitTestResult has no matching UnitTest definition (testName='$testName')." })
                Add-Violation -Code 'RESULT_WITHOUT_DEFINITION' -Message "UnitTestResult testId '$id' in $Label has no matching UnitTest definition." -Source $Label -TestId $id
                Add-Difference -Category 'definitionViolation' -Severity 'error' -Source $Label -TestId $id -Record ([pscustomobject]@{ className = ''; methodName = ''; testName = $testName }) -Detail 'Result has no matching UnitTest definition.'
            }
            else {
                if (-not [string]::Equals([string]$definition.testName, $testName, [StringComparison]::Ordinal)) {
                    $nameMismatches.Add([pscustomobject]@{ testId = $id; definitionName = [string]$definition.testName; resultName = $testName })
                    Add-Violation -Code 'DEFINITION_TESTNAME_MISMATCH' -Message "UnitTest@name and UnitTestResult@testName differ for testId '$id' in $Label." -Source $Label -TestId $id -Details @{ definitionName = [string]$definition.testName; resultName = $testName }
                    Add-Difference -Category 'definitionViolation' -Severity 'error' -Source $Label -TestId $id -Record $definition -Detail "UnitTest@name='$($definition.testName)' result@testName='$testName'"
                }
                $parameterSignature = Get-ParameterSignature -ClassName $className -MethodName $methodName -TestName $testName
                if ($null -eq $parameterSignature) {
                    $resultViolations.Add([pscustomobject]@{ testId = $id; kind = 'testNameFormat'; detail = "testName '$testName' does not start with '$className.$methodName'." })
                    Add-Violation -Code 'TESTNAME_FORMAT' -Message "testName '$testName' for testId '$id' in $Label does not start with className.methodName '$className.$methodName'." -Source $Label -TestId $id
                    Add-Difference -Category 'definitionViolation' -Severity 'error' -Source $Label -TestId $id -Record $definition -Detail "testName '$testName' does not match className.methodName '$className.$methodName'."
                }
            }

            $results[$id] = [pscustomobject]@{
                testId = $id
                testName = $testName
                className = $className
                methodName = $methodName
                parameterSignature = $parameterSignature
                outcome = $outcome
                duration = $duration
            }
        }
    }

    foreach ($definitionId in @($definitions.Keys)) {
        if (-not $results.ContainsKey($definitionId)) {
            $definition = $definitions[$definitionId]
            Add-Violation -Code 'DEFINITION_WITHOUT_RESULT' -Message "Definition testId '$definitionId' in $Label has no UnitTestResult (not executed or truncated run)." -Source $Label -TestId $definitionId
            Add-Difference -Category 'definitionViolation' -Severity 'error' -Source $Label -TestId $definitionId -Record $definition -Detail 'UnitTest definition has no UnitTestResult.'
        }
    }

    $summaryNode = Get-FirstChildElement $root 'ResultSummary'
    $summaryOutcome = if ($null -ne $summaryNode) { $summaryNode.GetAttribute('outcome') } else { '' }
    if (-not [string]::Equals($summaryOutcome, 'Completed', [StringComparison]::Ordinal)) {
        Add-Violation -Code 'SUMMARY_OUTCOME_NOT_COMPLETED' -Message "ResultSummary outcome is '$summaryOutcome' (expected 'Completed') in $Label." -Source $Label -Details @{ summaryOutcome = $summaryOutcome }
        Add-Difference -Category 'summaryOutcome' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail "ResultSummary outcome='$summaryOutcome' (expected 'Completed')."
    }

    $countersNode = Get-FirstChildElement $summaryNode 'Counters'
    $counters = [ordered]@{}
    $counterViolations = [System.Collections.Generic.List[object]]::new()
    $counterNames = @('total', 'executed', 'passed', 'failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted', 'notRunnable', 'notExecuted', 'disconnected')
    if ($null -eq $countersNode) {
        $counterViolations.Add([pscustomobject]@{ source = $Label; counter = '<Counters>'; expected = 'present'; actual = 'missing'; message = 'ResultSummary has no Counters element.' })
        Add-Violation -Code 'MISSING_COUNTERS' -Message "ResultSummary has no Counters element in $Label." -Source $Label
        Add-Difference -Category 'counterViolation' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail 'ResultSummary has no Counters element.'
    }
    else {
        foreach ($counterName in $counterNames) {
            $rawValue = $countersNode.GetAttribute($counterName)
            if ([string]::IsNullOrEmpty($rawValue)) {
                $counters[$counterName] = $null
                $counterViolations.Add([pscustomobject]@{ source = $Label; counter = $counterName; expected = 'integer'; actual = '<missing>'; message = "Counters attribute '$counterName' is missing." })
                Add-Violation -Code 'COUNTER_MISSING' -Message "Counters attribute '$counterName' is missing in $Label." -Source $Label
                Add-Difference -Category 'counterViolation' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail "Counters attribute '$counterName' is missing."
                continue
            }
            $parsed = [long]0
            if (-not [long]::TryParse($rawValue, [Globalization.NumberStyles]::Integer, [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed)) {
                $counters[$counterName] = $null
                $counterViolations.Add([pscustomobject]@{ source = $Label; counter = $counterName; expected = 'integer'; actual = $rawValue; message = "Counters attribute '$counterName' is not an integer." })
                Add-Violation -Code 'COUNTER_INVALID' -Message "Counters attribute '$counterName'='$rawValue' is not an integer in $Label." -Source $Label
                Add-Difference -Category 'counterViolation' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail "Counters attribute '$counterName'='$rawValue' is not an integer."
                continue
            }
            $counters[$counterName] = $parsed
        }

        $expectedCounters = @(
            @{ name = 'total'; expected = [long]$resultCount; reason = 'Counters total must equal UnitTestResult count' },
            @{ name = 'executed'; expected = [long]$resultCount; reason = 'Counters executed must equal UnitTestResult count' },
            @{ name = 'passed'; expected = [long]$resultCount; reason = 'Counters passed must equal UnitTestResult count' }
        )
        foreach ($expectation in $expectedCounters) {
            $actual = $counters[$expectation.name]
            if ($null -ne $actual -and $actual -ne $expectation.expected) {
                $message = "$($expectation.reason) in $Label ($($expectation.name)=$actual, expected $($expectation.expected))."
                $counterViolations.Add([pscustomobject]@{ source = $Label; counter = $expectation.name; expected = $expectation.expected; actual = $actual; message = $message })
                Add-Violation -Code 'COUNTER_MISMATCH' -Message $message -Source $Label
                Add-Difference -Category 'counterViolation' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail $message
            }
        }
        foreach ($zeroName in @('failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted', 'notRunnable', 'notExecuted', 'disconnected')) {
            $actual = $counters[$zeroName]
            if ($null -ne $actual -and $actual -ne 0) {
                $message = "Counters $zeroName must be 0 in $Label (actual $actual)."
                $counterViolations.Add([pscustomobject]@{ source = $Label; counter = $zeroName; expected = [long]0; actual = $actual; message = $message })
                Add-Violation -Code 'COUNTER_MISMATCH' -Message $message -Source $Label
                Add-Difference -Category 'counterViolation' -Severity 'error' -Source $Label -TestId '' -Record $null -Detail $message
            }
        }
    }

    $outcomeCountsOrdered = [ordered]@{}
    foreach ($key in @($outcomeCounts.Keys | Sort-Object)) {
        $outcomeCountsOrdered[$key] = $outcomeCounts[$key]
    }

    return [pscustomobject]@{
        Label = $Label
        Path = $fullPath
        Sha256 = $sha256
        Start = $startTime
        Finish = $finishTime
        Definitions = $definitions
        DefinitionCount = $definitionCount
        Results = $results
        ResultCount = $resultCount
        DuplicateDefinitionIds = $duplicateDefinitionIds
        DuplicateResultIds = $duplicateResultIds
        DefinitionViolations = $definitionViolations
        ResultViolations = $resultViolations
        NameMismatches = $nameMismatches
        OutcomeCounts = $outcomeCountsOrdered
        NonPassed = $nonPassed
        SkipOrNotExecutedCount = $skipOrNotExecutedCount
        Counters = $counters
        CounterViolations = $counterViolations
        SummaryOutcome = $summaryOutcome
    }
}

function ConvertTo-NormalizedIdList {
    param([string[]]$Ids, [string]$Name)
    $seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $list = [System.Collections.Generic.List[string]]::new()
    foreach ($item in @($Ids)) {
        if ($null -eq $item) { continue }
        $trimmed = ([string]$item).Trim()
        if ($trimmed.Length -eq 0) { throw "$Name contains an empty testId." }
        if ($seen.Add($trimmed)) { $list.Add($trimmed) }
    }
    return @($list.ToArray())
}

function ConvertTo-CliReplacements {
    param([string[]]$Entries)
    $list = [System.Collections.Generic.List[object]]::new()
    foreach ($raw in @($Entries)) {
        if ($null -eq $raw) { continue }
        $trimmed = ([string]$raw).Trim()
        if ($trimmed.Length -eq 0) { throw '-Replacements contains an empty entry.' }
        $separator = $trimmed.IndexOf('=')
        if ($separator -le 0 -or $separator -eq ($trimmed.Length - 1)) {
            throw "Invalid -Replacements entry '$raw'; expected 'baselineTestId=afterTestId'."
        }
        $fromId = $trimmed.Substring(0, $separator).Trim()
        $toId = $trimmed.Substring($separator + 1).Trim()
        if ($fromId.Length -eq 0 -or $toId.Length -eq 0 -or $toId.Contains('=')) {
            throw "Invalid -Replacements entry '$raw'; expected 'baselineTestId=afterTestId'."
        }
        $list.Add([pscustomobject]@{
            fromTestId = $fromId
            toTestId = $toId
            fromSignature = $null
            toSignature = $null
            origin = '-Replacements'
            reason = ''
        })
    }
    return @($list.ToArray())
}

function Read-MappingManifest {
    param([string]$Path)

    $fullPath = [IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
        throw "Mapping file not found: $fullPath"
    }
    try {
        $document = Get-Content -LiteralPath $fullPath -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        throw "Unable to parse mapping file '$fullPath': $($_.Exception.Message)"
    }
    if ($null -eq $document -or $document -isnot [pscustomobject] -or $document -is [System.Array]) {
        throw "Mapping file '$fullPath' must contain a JSON object."
    }
    $allowedTop = @('allowAddedTestIds', 'allowRemovedTestIds', 'replacements')
    foreach ($property in $document.PSObject.Properties) {
        if ($allowedTop -cnotcontains $property.Name) {
            throw "Unknown key '$($property.Name)' in mapping file '$fullPath'."
        }
    }

    $added = [System.Collections.Generic.List[string]]::new()
    $removed = [System.Collections.Generic.List[string]]::new()
    $replacementList = [System.Collections.Generic.List[object]]::new()

    foreach ($listName in @('allowAddedTestIds', 'allowRemovedTestIds')) {
        $property = $document.PSObject.Properties[$listName]
        if ($null -eq $property -or $null -eq $property.Value) { continue }
        if ($property.Value -isnot [System.Array]) {
            throw "Mapping file '$fullPath': '$listName' must be a JSON array of testId strings."
        }
        foreach ($item in $property.Value) {
            if ($item -isnot [string]) {
                throw "Mapping file '$fullPath': '$listName' entries must be strings."
            }
            if ($listName -eq 'allowAddedTestIds') { $added.Add($item) } else { $removed.Add($item) }
        }
    }

    $replacementProperty = $document.PSObject.Properties['replacements']
    if ($null -ne $replacementProperty -and $null -ne $replacementProperty.Value) {
        if ($replacementProperty.Value -isnot [System.Array]) {
            throw "Mapping file '$fullPath': 'replacements' must be a JSON array."
        }
        foreach ($entry in $replacementProperty.Value) {
            if ($null -eq $entry -or $entry -isnot [pscustomobject] -or $entry -is [System.Array]) {
                throw "Mapping file '$fullPath': each replacement must be a JSON object."
            }
            $allowedEntry = @('fromTestId', 'toTestId', 'fromSignature', 'toSignature', 'reason')
            foreach ($property in $entry.PSObject.Properties) {
                if ($allowedEntry -cnotcontains $property.Name) {
                    throw "Mapping file '$fullPath': unknown replacement key '$($property.Name)'."
                }
            }
            foreach ($requiredName in @('fromTestId', 'toTestId', 'fromSignature', 'toSignature')) {
                $requiredProperty = $entry.PSObject.Properties[$requiredName]
                if ($null -eq $requiredProperty -or $null -eq $requiredProperty.Value) {
                    throw "Mapping file '$fullPath': replacement is missing required '$requiredName'."
                }
            }
            foreach ($idName in @('fromTestId', 'toTestId')) {
                if ($entry.$idName -isnot [string] -or [string]::IsNullOrWhiteSpace($entry.$idName)) {
                    throw "Mapping file '$fullPath': replacement '$idName' must be a non-empty string."
                }
            }
            $signatures = @{}
            foreach ($signatureName in @('fromSignature', 'toSignature')) {
                $signature = $entry.$signatureName
                if ($null -eq $signature -or $signature -isnot [pscustomobject] -or $signature -is [System.Array]) {
                    throw "Mapping file '$fullPath': replacement '$signatureName' must be a JSON object."
                }
                $allowedSignature = @('className', 'methodName', 'parameterSignature')
                foreach ($property in $signature.PSObject.Properties) {
                    if ($allowedSignature -cnotcontains $property.Name) {
                        throw "Mapping file '$fullPath': unknown '$signatureName' key '$($property.Name)'."
                    }
                }
                foreach ($requiredName in $allowedSignature) {
                    $sigProperty = $signature.PSObject.Properties[$requiredName]
                    if ($null -eq $sigProperty -or $null -eq $sigProperty.Value -or $sigProperty.Value -isnot [string]) {
                        throw "Mapping file '$fullPath': '$signatureName.$requiredName' must be a string."
                    }
                }
                $signatures[$signatureName] = [pscustomobject]@{
                    className = [string]$signature.className
                    methodName = [string]$signature.methodName
                    parameterSignature = [string]$signature.parameterSignature
                }
            }
            $reason = ''
            $reasonProperty = $entry.PSObject.Properties['reason']
            if ($null -ne $reasonProperty -and $null -ne $reasonProperty.Value) {
                $reason = [string]$reasonProperty.Value
            }
            $replacementList.Add([pscustomobject]@{
                fromTestId = $entry.fromTestId.Trim()
                toTestId = $entry.toTestId.Trim()
                fromSignature = $signatures['fromSignature']
                toSignature = $signatures['toSignature']
                origin = 'mappingFile'
                reason = $reason
            })
        }
    }

    return [pscustomobject]@{
        Path = $fullPath
        AllowAddedTestIds = [string[]]$added.ToArray()
        AllowRemovedTestIds = [string[]]$removed.ToArray()
        Replacements = @($replacementList.ToArray())
    }
}

function Compare-RecordMapping {
    param(
        $Expected,
        [string]$ExpectedSource,
        $Actual,
        [string]$ActualSource,
        $MismatchList
    )
    foreach ($field in @('className', 'methodName', 'testName')) {
        $expectedValue = [string]$Expected.$field
        $actualValue = [string]$Actual.$field
        if (-not [string]::Equals($expectedValue, $actualValue, [StringComparison]::Ordinal)) {
            $detail = "field=$field expected='$expectedValue' (from $ExpectedSource) actual='$actualValue'"
            Add-Violation -Code 'MAPPING_MISMATCH' -Message "Mapping mismatch for testId '$($Actual.testId)' in $ActualSource vs $ExpectedSource ($detail)." -Source $ActualSource -TestId ([string]$Actual.testId) -Details @{ field = $field; expected = $expectedValue; actual = $actualValue; expectedSource = $ExpectedSource }
            Add-Difference -Category 'mappingMismatch' -Severity 'error' -Source $ActualSource -TestId ([string]$Actual.testId) -Record $Actual -Detail $detail
            $MismatchList.Add([pscustomobject]@{ testId = [string]$Actual.testId; actualSource = $ActualSource; expectedSource = $ExpectedSource; field = $field; expected = $expectedValue; actual = $actualValue })
        }
    }
}

function Get-AnyResultRecord {
    param([string]$Id, $Baseline, $Full, $Unit, $Integration)
    if ($Full.Results.ContainsKey($Id)) { return $Full.Results[$Id] }
    if ($Unit.Results.ContainsKey($Id)) { return $Unit.Results[$Id] }
    if ($Integration.Results.ContainsKey($Id)) { return $Integration.Results[$Id] }
    if ($Baseline.Results.ContainsKey($Id)) { return $Baseline.Results[$Id] }
    return $null
}


$baselineModel = Read-TrxModel -Path $BaselineTrx -Label 'baseline'
$fullModel = Read-TrxModel -Path $AfterFullTrx -Label 'afterFull'
$unitModel = Read-TrxModel -Path $AfterUnitTrx -Label 'afterUnit'
$integrationModel = Read-TrxModel -Path $AfterIntegrationTrx -Label 'afterIntegration'
$modelList = @($baselineModel, $fullModel, $unitModel, $integrationModel)

$cliAdded = @(ConvertTo-NormalizedIdList -Ids $AllowAddedTestIds -Name '-AllowAddedTestIds')
$cliRemoved = @(ConvertTo-NormalizedIdList -Ids $AllowRemovedTestIds -Name '-AllowRemovedTestIds')
$cliReplacements = @(ConvertTo-CliReplacements -Entries $Replacements)

$manifestAdded = @()
$manifestRemoved = @()
$manifestReplacements = @()
$manifestPath = ''
if (-not [string]::IsNullOrWhiteSpace($MappingFile)) {
    $manifest = Read-MappingManifest -Path $MappingFile
    $manifestPath = $manifest.Path
    $manifestAdded = @($manifest.AllowAddedTestIds)
    $manifestRemoved = @($manifest.AllowRemovedTestIds)
    $manifestReplacements = @($manifest.Replacements)
}

$allowAdded = @(ConvertTo-NormalizedIdList -Ids (@($cliAdded) + @($manifestAdded)) -Name 'allowAddedTestIds')
$allowRemoved = @(ConvertTo-NormalizedIdList -Ids (@($cliRemoved) + @($manifestRemoved)) -Name 'allowRemovedTestIds')
$allowAddedSet = New-StringSet -Values $allowAdded
$allowRemovedSet = New-StringSet -Values $allowRemoved
$replacementEntries = @($manifestReplacements) + @($cliReplacements)

$replacementFromIds = New-StringSet
$replacementToIds = New-StringSet
$seenReplacementFrom = New-StringSet
$seenReplacementTo = New-StringSet
foreach ($entry in $replacementEntries) {
    $entry.fromTestId = ([string]$entry.fromTestId).Trim()
    $entry.toTestId = ([string]$entry.toTestId).Trim()
    if ($entry.fromTestId.Length -eq 0 -or $entry.toTestId.Length -eq 0) {
        throw 'Replacement entries require non-empty fromTestId and toTestId values.'
    }
    if ([string]::Equals($entry.fromTestId, $entry.toTestId, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Replacement must map two different testIds: '$($entry.fromTestId)'."
    }
    if (-not $seenReplacementFrom.Add($entry.fromTestId)) {
        throw "Duplicate replacement source testId '$($entry.fromTestId)'."
    }
    if (-not $seenReplacementTo.Add($entry.toTestId)) {
        throw "Duplicate replacement target testId '$($entry.toTestId)'."
    }
    if ($allowAddedSet.Contains($entry.fromTestId) -or $allowAddedSet.Contains($entry.toTestId) -or $allowRemovedSet.Contains($entry.fromTestId) -or $allowRemovedSet.Contains($entry.toTestId)) {
        throw "Ambiguous allowance: testId '$($entry.fromTestId)' or '$($entry.toTestId)' is both in an allow list and in a replacement."
    }
    [void]$replacementFromIds.Add($entry.fromTestId)
    [void]$replacementToIds.Add($entry.toTestId)
}

$replacementReports = [System.Collections.Generic.List[object]]::new()
$replacementByFrom = @{}
$replacementByTo = @{}
$validReplacementFrom = New-StringSet
$validReplacementTo = New-StringSet
foreach ($entry in $replacementEntries) {
    $fromId = [string]$entry.fromTestId
    $toId = [string]$entry.toTestId
    $fromBaseline = if ($baselineModel.Results.ContainsKey($fromId)) { $baselineModel.Results[$fromId] } else { $null }
    $fromAfter = if ($fullModel.Results.ContainsKey($fromId)) { $fullModel.Results[$fromId] } else { $null }
    $toBaseline = if ($baselineModel.Results.ContainsKey($toId)) { $baselineModel.Results[$toId] } else { $null }
    $toAfter = if ($fullModel.Results.ContainsKey($toId)) { $fullModel.Results[$toId] } else { $null }
    $entryValid = $true

    if ($null -eq $fromBaseline) {
        Add-ReplacementIssue -Code 'REPLACEMENT_SOURCE_NOT_IN_BASELINE' -Message "Replacement source testId '$fromId' is not present in baseline." -FromId $fromId -ToId $toId
        $entryValid = $false
    }
    if ($null -ne $fromAfter) {
        Add-ReplacementIssue -Code 'REPLACEMENT_SOURCE_STILL_PRESENT' -Message "Replacement source testId '$fromId' is still present in afterFull; if both old and new tests are kept, use -AllowAddedTestIds for the new testId instead of a replacement." -FromId $fromId -ToId $toId
        $entryValid = $false
    }
    if ($null -eq $toAfter) {
        Add-ReplacementIssue -Code 'REPLACEMENT_TARGET_NOT_IN_AFTER_FULL' -Message "Replacement target testId '$toId' is missing from afterFull." -FromId $fromId -ToId $toId
        $entryValid = $false
    }
    if ($null -ne $toBaseline) {
        Add-ReplacementIssue -Code 'REPLACEMENT_TARGET_ALREADY_IN_BASELINE' -Message "Replacement target testId '$toId' already exists in baseline; replacements must map a removed baseline testId to a new testId." -FromId $fromId -ToId $toId
        $entryValid = $false
    }

    $actualFromSignature = if ($null -ne $fromBaseline) { New-SignatureFromRecord -Record $fromBaseline } else { $null }
    $actualToSignature = if ($null -ne $toAfter) { New-SignatureFromRecord -Record $toAfter } else { $null }
    $declaredFromSignature = $entry.fromSignature
    $declaredToSignature = $entry.toSignature

    if ($null -eq $declaredFromSignature -and $null -eq $declaredToSignature) {
        if ($null -ne $actualFromSignature -and $null -ne $actualToSignature) {
            if (-not (Test-SignatureEqual -Left $actualFromSignature -Right $actualToSignature)) {
                Add-ReplacementIssue -Code 'REPLACEMENT_SIGNATURE_UNEXPLICIT' -Message "Replacement '$fromId=$toId' changes class/method/parameterSignature ($(Format-Signature $actualFromSignature) => $(Format-Signature $actualToSignature)); -Replacements shorthand only accepts identical signatures. Use -MappingFile with explicit fromSignature/toSignature." -FromId $fromId -ToId $toId
                $entryValid = $false
            }
            else {
                $declaredFromSignature = $actualFromSignature
                $declaredToSignature = $actualToSignature
            }
        }
        else {
            $entryValid = $false
        }
    }
    elseif ($null -ne $declaredFromSignature -and $null -ne $declaredToSignature) {
        if ($null -eq $actualFromSignature -or -not (Test-SignatureEqual -Left $declaredFromSignature -Right $actualFromSignature)) {
            Add-ReplacementIssue -Code 'REPLACEMENT_FROM_SIGNATURE_MISMATCH' -Message "Replacement fromSignature does not match baseline testId '$fromId': declared $(Format-Signature $declaredFromSignature), actual $(Format-Signature $actualFromSignature)." -FromId $fromId -ToId $toId
            $entryValid = $false
        }
        if ($null -eq $actualToSignature -or -not (Test-SignatureEqual -Left $declaredToSignature -Right $actualToSignature)) {
            Add-ReplacementIssue -Code 'REPLACEMENT_TO_SIGNATURE_MISMATCH' -Message "Replacement toSignature does not match afterFull testId '$toId': declared $(Format-Signature $declaredToSignature), actual $(Format-Signature $actualToSignature)." -FromId $fromId -ToId $toId
            $entryValid = $false
        }
    }
    else {
        throw "Replacement for '$fromId' must declare both fromSignature and toSignature or neither."
    }

    $signatureChanged = ($null -ne $actualFromSignature -and $null -ne $actualToSignature -and -not (Test-SignatureEqual -Left $actualFromSignature -Right $actualToSignature))
    if ($entryValid) {
        [void]$validReplacementFrom.Add($fromId)
        [void]$validReplacementTo.Add($toId)
    }
    $replacementReport = [pscustomobject][ordered]@{
        fromTestId = $fromId
        toTestId = $toId
        origin = [string]$entry.origin
        reason = [string]$entry.reason
        valid = $entryValid
        signatureChanged = $signatureChanged
        declaredFromSignature = $declaredFromSignature
        declaredToSignature = $declaredToSignature
        actualFromSignature = $actualFromSignature
        actualToSignature = $actualToSignature
        fromDisplay = Format-Signature $actualFromSignature
        toDisplay = Format-Signature $actualToSignature
    }
    $replacementReports.Add($replacementReport)
    $replacementByFrom[$fromId] = $replacementReport
    $replacementByTo[$toId] = $replacementReport
}

$baselineIds = New-StringSet
foreach ($key in $baselineModel.Results.Keys) { [void]$baselineIds.Add([string]$key) }
$fullIds = New-StringSet
foreach ($key in $fullModel.Results.Keys) { [void]$fullIds.Add([string]$key) }
$unitIds = New-StringSet
foreach ($key in $unitModel.Results.Keys) { [void]$unitIds.Add([string]$key) }
$integrationIds = New-StringSet
foreach ($key in $integrationModel.Results.Keys) { [void]$integrationIds.Add([string]$key) }

$missingIdList = [System.Collections.Generic.List[string]]::new()
foreach ($id in $baselineIds) {
    if (-not $fullIds.Contains($id)) { $missingIdList.Add($id) }
}
$missingIds = @($missingIdList | Sort-Object)
$missingSet = New-StringSet -Values $missingIds

$addedIdList = [System.Collections.Generic.List[string]]::new()
foreach ($id in $fullIds) {
    if (-not $baselineIds.Contains($id)) { $addedIdList.Add($id) }
}
$addedIds = @($addedIdList | Sort-Object)
$addedSet = New-StringSet -Values $addedIds

$unexpectedMissing = [System.Collections.Generic.List[string]]::new()
$allowedRemovedUsed = [System.Collections.Generic.List[string]]::new()
$replacementSources = [System.Collections.Generic.List[string]]::new()
$unexpectedAdded = [System.Collections.Generic.List[string]]::new()
$allowedAddedUsed = [System.Collections.Generic.List[string]]::new()
$replacementTargets = [System.Collections.Generic.List[string]]::new()

foreach ($id in $missingIds) {
    $record = $baselineModel.Results[$id]
    if ($replacementFromIds.Contains($id)) {
        $replacement = $replacementByFrom[$id]
        $severity = if ($replacement.valid) { 'allowed' } else { 'error' }
        $detail = if ($replacement.valid) {
            "Explicit replacement -> $($replacement.toTestId) [$($replacement.fromDisplay) => $($replacement.toDisplay)]"
        }
        else {
            "Invalid explicit replacement -> $($replacement.toTestId); see replacement violations."
        }
        Add-Difference -Category 'replacementSource' -Severity $severity -Source 'baseline->afterFull' -TestId $id -Record $record -Detail $detail
        $replacementSources.Add($id)
    }
    elseif ($allowRemovedSet.Contains($id)) {
        Add-Difference -Category 'allowedRemoved' -Severity 'allowed' -Source 'baseline' -TestId $id -Record $record -Detail 'Explicitly allowed removal (-AllowRemovedTestIds).'
        $allowedRemovedUsed.Add($id)
    }
    else {
        $unexpectedMissing.Add($id)
        Add-Violation -Code 'MISSING_BASELINE_TEST' -Message "Baseline testId '$id' ($($record.className).$($record.methodName)) is missing from after full and is not covered by an explicit removal or replacement." -Source 'afterFull' -TestId $id
        Add-Difference -Category 'missingBaseline' -Severity 'error' -Source 'afterFull' -TestId $id -Record $record -Detail 'Baseline testId is missing from after full.'
    }
}

foreach ($id in $addedIds) {
    $record = $fullModel.Results[$id]
    if ($replacementToIds.Contains($id)) {
        $replacement = $replacementByTo[$id]
        $severity = if ($replacement.valid) { 'allowed' } else { 'error' }
        $detail = if ($replacement.valid) {
            "Explicit replacement from $($replacement.fromTestId) [$($replacement.fromDisplay) => $($replacement.toDisplay)]"
        }
        else {
            "Invalid explicit replacement from $($replacement.fromTestId); see replacement violations."
        }
        Add-Difference -Category 'replacementTarget' -Severity $severity -Source 'afterFull' -TestId $id -Record $record -Detail $detail
        $replacementTargets.Add($id)
    }
    elseif ($allowAddedSet.Contains($id)) {
        Add-Difference -Category 'allowedAdded' -Severity 'allowed' -Source 'afterFull' -TestId $id -Record $record -Detail 'Explicitly allowed addition (-AllowAddedTestIds).'
        $allowedAddedUsed.Add($id)
    }
    else {
        $unexpectedAdded.Add($id)
        Add-Violation -Code 'UNEXPECTED_ADDED_TEST' -Message "after full contains testId '$id' ($($record.className).$($record.methodName)) that is not in baseline and not covered by an explicit addition or replacement." -Source 'afterFull' -TestId $id
        Add-Difference -Category 'unexpectedAdded' -Severity 'error' -Source 'afterFull' -TestId $id -Record $record -Detail 'TestId is absent from baseline and not explicitly allowed.'
    }
}

$unusedAllowAdded = [System.Collections.Generic.List[string]]::new()
foreach ($id in $allowAdded) {
    if (-not $addedSet.Contains($id)) {
        $unusedAllowAdded.Add($id)
        Add-Warning -Code 'UNUSED_ALLOW_ADDED' -Message "AllowAddedTestId '$id' is not an added testId in after full (already in baseline or absent)." -TestId $id
    }
}
$unusedAllowRemoved = [System.Collections.Generic.List[string]]::new()
foreach ($id in $allowRemoved) {
    if (-not $missingSet.Contains($id)) {
        $unusedAllowRemoved.Add($id)
        Add-Warning -Code 'UNUSED_ALLOW_REMOVED' -Message "AllowRemovedTestId '$id' is not missing from after full." -TestId $id
    }
}

$unionIds = New-StringSet
foreach ($id in $unitIds) { [void]$unionIds.Add($id) }
foreach ($id in $integrationIds) { [void]$unionIds.Add($id) }
$intersectionIds = @($unitIds | Where-Object { $integrationIds.Contains($_) } | Sort-Object)
$onlyInFull = @($fullIds | Where-Object { -not $unionIds.Contains($_) } | Sort-Object)
$onlyInUnit = @($unitIds | Where-Object { -not $fullIds.Contains($_) } | Sort-Object)
$onlyInIntegration = @($integrationIds | Where-Object { -not $fullIds.Contains($_) } | Sort-Object)
$disjoint = (-not $unitIds.Overlaps($integrationIds))
$unionEqualsFull = $unionIds.SetEquals($fullIds)

foreach ($id in $intersectionIds) {
    $record = Get-AnyResultRecord -Id $id -Baseline $baselineModel -Full $fullModel -Unit $unitModel -Integration $integrationModel
    Add-Violation -Code 'TIER_INTERSECTION' -Message "testId '$id' is present in both after unit and after integration." -Source 'afterUnit+afterIntegration' -TestId $id
    Add-Difference -Category 'unitIntegrationIntersection' -Severity 'error' -Source 'afterUnit+afterIntegration' -TestId $id -Record $record -Detail 'testId appears in both unit and integration TRX files.'
}
foreach ($id in $onlyInFull) {
    $record = $fullModel.Results[$id]
    Add-Violation -Code 'UNION_MISSING_FROM_TIERS' -Message "after full testId '$id' is absent from both after unit and after integration." -Source 'afterFull' -TestId $id
    Add-Difference -Category 'fullNotInUnitOrIntegration' -Severity 'error' -Source 'afterFull' -TestId $id -Record $record -Detail 'Full testId is not covered by unit union integration.'
}
foreach ($id in $onlyInUnit) {
    $record = $unitModel.Results[$id]
    Add-Violation -Code 'UNIT_NOT_IN_FULL' -Message "after unit testId '$id' is absent from after full." -Source 'afterUnit' -TestId $id
    Add-Difference -Category 'unitNotInFull' -Severity 'error' -Source 'afterUnit' -TestId $id -Record $record -Detail 'Unit testId is not present in after full.'
}
foreach ($id in $onlyInIntegration) {
    $record = $integrationModel.Results[$id]
    Add-Violation -Code 'INTEGRATION_NOT_IN_FULL' -Message "after integration testId '$id' is absent from after full." -Source 'afterIntegration' -TestId $id
    Add-Difference -Category 'integrationNotInFull' -Severity 'error' -Source 'afterIntegration' -TestId $id -Record $record -Detail 'Integration testId is not present in after full.'
}

$mappingMismatches = [System.Collections.Generic.List[object]]::new()
$afterModels = @(
    @{ Source = 'afterFull'; Model = $fullModel },
    @{ Source = 'afterUnit'; Model = $unitModel },
    @{ Source = 'afterIntegration'; Model = $integrationModel }
)
foreach ($id in $baselineIds) {
    $expected = $baselineModel.Results[$id]
    foreach ($pair in $afterModels) {
        if ($pair.Model.Results.ContainsKey($id)) {
            Compare-RecordMapping -Expected $expected -ExpectedSource 'baseline' -Actual $pair.Model.Results[$id] -ActualSource $pair.Source -MismatchList $mappingMismatches
        }
    }
}
foreach ($id in $fullIds) {
    if ($baselineIds.Contains($id)) { continue }
    $expected = $fullModel.Results[$id]
    foreach ($pair in @(
        @{ Source = 'afterUnit'; Model = $unitModel },
        @{ Source = 'afterIntegration'; Model = $integrationModel }
    )) {
        if ($pair.Model.Results.ContainsKey($id)) {
            Compare-RecordMapping -Expected $expected -ExpectedSource 'afterFull' -Actual $pair.Model.Results[$id] -ActualSource $pair.Source -MismatchList $mappingMismatches
        }
    }
}
foreach ($id in $unitIds) {
    if (-not $fullIds.Contains($id) -and -not $baselineIds.Contains($id) -and $integrationIds.Contains($id)) {
        Compare-RecordMapping -Expected $unitModel.Results[$id] -ExpectedSource 'afterUnit' -Actual $integrationModel.Results[$id] -ActualSource 'afterIntegration' -MismatchList $mappingMismatches
    }
}



$outcomeViolations = [System.Collections.Generic.List[object]]::new()
$counterViolations = [System.Collections.Generic.List[object]]::new()
$definitionViolations = [System.Collections.Generic.List[object]]::new()
$duplicateTestIds = [System.Collections.Generic.List[object]]::new()
foreach ($model in $modelList) {
    foreach ($entry in $model.NonPassed) { $outcomeViolations.Add($entry) }
    foreach ($entry in $model.CounterViolations) { $counterViolations.Add($entry) }
    foreach ($entry in $model.DefinitionViolations) {
        $definitionViolations.Add([pscustomobject]@{ source = $model.Label; kind = $entry.kind; testId = $entry.testId; detail = $entry.detail })
    }
    foreach ($entry in $model.ResultViolations) {
        $definitionViolations.Add([pscustomobject]@{ source = $model.Label; kind = $entry.kind; testId = $entry.testId; detail = $entry.detail })
    }
    foreach ($entry in $model.NameMismatches) {
        $definitionViolations.Add([pscustomobject]@{ source = $model.Label; kind = 'definitionTestNameMismatch'; testId = $entry.testId; detail = "definition='$($entry.definitionName)' result='$($entry.resultName)'" })
    }
    foreach ($id in $model.DuplicateDefinitionIds) {
        $duplicateTestIds.Add([pscustomobject]@{ source = $model.Label; kind = 'definition'; testId = $id })
    }
    foreach ($id in $model.DuplicateResultIds) {
        $duplicateTestIds.Add([pscustomobject]@{ source = $model.Label; kind = 'result'; testId = $id })
    }
}

$skipOrNotExecutedResultCount = 0
$notExecutedCounterCount = 0
foreach ($model in $modelList) {
    $skipOrNotExecutedResultCount += [int]$model.SkipOrNotExecutedCount
    $counterValue = $model.Counters['notExecuted']
    if ($null -ne $counterValue) { $notExecutedCounterCount += [long]$counterValue }
}

$violationsArray = @($script:Violations.ToArray())
$differencesArray = @($script:Differences.ToArray())
$warningsArray = @($script:Warnings.ToArray())
$passed = ($violationsArray.Count -eq 0)

function ConvertTo-ModelSummary {
    param($Model)
    $countersCopy = [ordered]@{}
    foreach ($key in $Model.Counters.Keys) { $countersCopy[$key] = $Model.Counters[$key] }
    return [ordered]@{
        label = $Model.Label
        path = $Model.Path
        sha256 = $Model.Sha256
        start = $Model.Start
        finish = $Model.Finish
        resultCount = $Model.ResultCount
        definitionCount = $Model.DefinitionCount
        summaryOutcome = $Model.SummaryOutcome
        outcomeCounts = $Model.OutcomeCounts
        nonPassedCount = $Model.NonPassed.Count
        skipOrNotExecutedResultCount = $Model.SkipOrNotExecutedCount
        counters = $countersCopy
        counterViolationCount = $Model.CounterViolations.Count
        definitionViolationCount = ($Model.DefinitionViolations.Count + $Model.ResultViolations.Count + $Model.NameMismatches.Count)
        duplicateDefinitionTestIds = @($Model.DuplicateDefinitionIds.ToArray())
        duplicateResultTestIds = @($Model.DuplicateResultIds.ToArray())
    }
}

$validReplacementCount = 0
foreach ($replacement in $replacementReports) {
    if ($replacement.valid) { $validReplacementCount++ }
}

$defaultReportDirectory = if (-not [string]::IsNullOrWhiteSpace($ReportDirectory)) {
    if ([IO.Path]::IsPathRooted($ReportDirectory)) { [IO.Path]::GetFullPath($ReportDirectory) } else { [IO.Path]::GetFullPath((Join-Path $script:RepoRoot $ReportDirectory)) }
}
else {
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
    [IO.Path]::GetFullPath((Join-Path (Join-Path $script:RepoRoot 'artifacts') ("test-tier-verification/verify-$stamp-$PID")))
}

function Resolve-ReportPath {
    param([string]$Requested, [string]$FallbackDirectory, [string]$FileName)
    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        if ([IO.Path]::IsPathRooted($Requested)) { return [IO.Path]::GetFullPath($Requested) }
        return [IO.Path]::GetFullPath((Join-Path $script:RepoRoot $Requested))
    }
    return [IO.Path]::GetFullPath((Join-Path $FallbackDirectory $FileName))
}

$jsonReportPath = Resolve-ReportPath -Requested $JsonReportPath -FallbackDirectory $defaultReportDirectory -FileName 'verify-test-trxs.json'
$markdownReportPath = Resolve-ReportPath -Requested $MarkdownReportPath -FallbackDirectory $defaultReportDirectory -FileName 'verify-test-trxs.md'
foreach ($outputPath in @($jsonReportPath, $markdownReportPath)) {
    $parentDirectory = [IO.Path]::GetDirectoryName($outputPath)
    if (-not [string]::IsNullOrEmpty($parentDirectory)) { [void][IO.Directory]::CreateDirectory($parentDirectory) }
}

$report = [ordered]@{
    schemaVersion = 1
    script = 'eng/verify-test-trxs.ps1'
    generatedAtUtc = [DateTime]::UtcNow.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
    passed = $passed
    inputs = [ordered]@{
        baseline = ConvertTo-ModelSummary -Model $baselineModel
        afterFull = ConvertTo-ModelSummary -Model $fullModel
        afterUnit = ConvertTo-ModelSummary -Model $unitModel
        afterIntegration = ConvertTo-ModelSummary -Model $integrationModel
    }
    allowances = [ordered]@{
        allowAddedTestIds = @($allowAdded)
        allowRemovedTestIds = @($allowRemoved)
        mappingFile = $manifestPath
        replacements = @($replacementReports.ToArray())
    }
    summary = [ordered]@{
        baselineResultCount = $baselineModel.ResultCount
        afterFullResultCount = $fullModel.ResultCount
        afterUnitResultCount = $unitModel.ResultCount
        afterIntegrationResultCount = $integrationModel.ResultCount
        unitCount = $unitIds.Count
        integrationCount = $integrationIds.Count
        fullCount = $fullIds.Count
        unionCount = $unionIds.Count
        intersectionCount = $intersectionIds.Count
        disjoint = $disjoint
        unionEqualsFull = $unionEqualsFull
        missingBaselineCount = $missingIds.Count
        unexpectedMissingBaselineCount = $unexpectedMissing.Count
        unexpectedAddedCount = $unexpectedAdded.Count
        allowedAddedCount = $allowedAddedUsed.Count
        allowedRemovedCount = $allowedRemovedUsed.Count
        replacementCount = $replacementReports.Count
        validReplacementCount = $validReplacementCount
        replacementSignatureChangedCount = @($replacementReports | Where-Object { $_.signatureChanged }).Count
        mappingMismatchCount = $mappingMismatches.Count
        nonPassedOutcomeCount = $outcomeViolations.Count
        skipOrNotExecutedResultCount = $skipOrNotExecutedResultCount
        notExecutedCounterCount = $notExecutedCounterCount
        counterViolationCount = $counterViolations.Count
        definitionViolationCount = $definitionViolations.Count
        duplicateTestIdCount = $duplicateTestIds.Count
        violationCount = $violationsArray.Count
        warningCount = $warningsArray.Count
    }
    coverage = [ordered]@{
        missingBaselineTestIds = @($missingIds)
        unexpectedMissingBaselineTestIds = @($unexpectedMissing.ToArray())
        allowedRemovedTestIds = @($allowedRemovedUsed.ToArray())
        replacementSourceTestIds = @($replacementSources.ToArray())
        replacementTargetTestIds = @($replacementTargets.ToArray())
        unexpectedAddedTestIds = @($unexpectedAdded.ToArray())
        allowedAddedTestIds = @($allowedAddedUsed.ToArray())
        unusedAllowAddedTestIds = @($unusedAllowAdded.ToArray())
        unusedAllowRemovedTestIds = @($unusedAllowRemoved.ToArray())
        replacements = @($replacementReports.ToArray())
    }
    partition = [ordered]@{
        fullCount = $fullIds.Count
        unitCount = $unitIds.Count
        integrationCount = $integrationIds.Count
        unionCount = $unionIds.Count
        intersectionCount = $intersectionIds.Count
        disjoint = $disjoint
        unionEqualsFull = $unionEqualsFull
        intersectionTestIds = @($intersectionIds)
        onlyInFullTestIds = @($onlyInFull)
        onlyInUnitTestIds = @($onlyInUnit)
        onlyInIntegrationTestIds = @($onlyInIntegration)
    }
    mappingMismatches = @($mappingMismatches.ToArray())
    outcomeViolations = @($outcomeViolations.ToArray())
    counterViolations = @($counterViolations.ToArray())
    definitionViolations = @($definitionViolations.ToArray())
    duplicateTestIds = @($duplicateTestIds.ToArray())
    differences = $differencesArray
    violations = $violationsArray
    warnings = $warningsArray
}

$jsonText = $report | ConvertTo-Json -Depth 12
[IO.File]::WriteAllText($jsonReportPath, $jsonText + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))

function ConvertTo-MarkdownCell {
    param([string]$Text)
    if ($null -eq $Text) { return '' }
    $value = [string]$Text
    $value = $value.Replace('|', '\|')
    $crlf = [string][char]13 + [string][char]10
    $value = $value.Replace($crlf, '<br>').Replace([string][char]10, '<br>').Replace([string][char]13, '<br>')
    return $value
}

function Format-IdList {
    param($Ids)
    if ($null -eq $Ids) { return 'None' }
    $items = @($Ids)
    if ($items.Count -eq 0) { return 'None' }
    return ($items -join ', ')
}

$verdictText = if ($passed) { 'PASS' } else { 'FAIL' }
$markdown = [Text.StringBuilder]::new()
[void]$markdown.AppendLine('# TRX verification report')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine("- Verdict: **$verdictText** ($($violationsArray.Count) violation(s), $($warningsArray.Count) warning(s))")
[void]$markdown.AppendLine("- Generated (UTC): $($report.generatedAtUtc)")
[void]$markdown.AppendLine("- Script: $($report.script)")
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Summary')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('| Metric | Value |')
[void]$markdown.AppendLine('| --- | ---: |')
[void]$markdown.AppendLine("| Baseline results | $($baselineModel.ResultCount) |")
[void]$markdown.AppendLine("| After full results | $($fullModel.ResultCount) |")
[void]$markdown.AppendLine("| After unit results | $($unitModel.ResultCount) |")
[void]$markdown.AppendLine("| After integration results | $($integrationModel.ResultCount) |")
[void]$markdown.AppendLine("| Missing baseline testIds | $($missingIds.Count) |")
[void]$markdown.AppendLine("| Unexpected missing baseline testIds | $($unexpectedMissing.Count) |")
[void]$markdown.AppendLine("| Unexpected added testIds | $($unexpectedAdded.Count) |")
[void]$markdown.AppendLine("| Allowed added testIds | $($allowedAddedUsed.Count) |")
[void]$markdown.AppendLine("| Allowed removed testIds | $($allowedRemovedUsed.Count) |")
[void]$markdown.AppendLine("| Replacements (valid / total) | $validReplacementCount / $($replacementReports.Count) |")
[void]$markdown.AppendLine("| Unit and Integration intersection | $($intersectionIds.Count) |")
[void]$markdown.AppendLine("| Unit union Integration | $($unionIds.Count) |")
[void]$markdown.AppendLine("| Full count | $($fullIds.Count) |")
[void]$markdown.AppendLine("| Disjoint | $disjoint |")
[void]$markdown.AppendLine("| Union equals full | $unionEqualsFull |")
[void]$markdown.AppendLine("| Mapping mismatches | $($mappingMismatches.Count) |")
[void]$markdown.AppendLine("| Non-Passed outcomes | $($outcomeViolations.Count) |")
[void]$markdown.AppendLine("| Skip / NotExecuted results | $skipOrNotExecutedResultCount |")
[void]$markdown.AppendLine("| notExecuted counter sum | $notExecutedCounterCount |")
[void]$markdown.AppendLine("| Counter violations | $($counterViolations.Count) |")
[void]$markdown.AppendLine("| Definition violations | $($definitionViolations.Count) |")
[void]$markdown.AppendLine("| Duplicate testIds | $($duplicateTestIds.Count) |")
[void]$markdown.AppendLine("| Violations | $($violationsArray.Count) |")
[void]$markdown.AppendLine("| Warnings | $($warningsArray.Count) |")
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Inputs')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('| Role | Path | SHA-256 | Results | Definitions | Summary | Outcomes | total | executed | passed | notExecuted |')
[void]$markdown.AppendLine('| --- | --- | --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: |')
foreach ($model in $modelList) {
    $outcomesText = (@($model.OutcomeCounts.Keys | ForEach-Object { "$_=$($model.OutcomeCounts[$_])" }) -join ', ')
    $counters = $model.Counters
    [void]$markdown.AppendLine("| $($model.Label) | $(ConvertTo-MarkdownCell $model.Path) | $($model.Sha256) | $($model.ResultCount) | $($model.DefinitionCount) | $($model.SummaryOutcome) | $(ConvertTo-MarkdownCell $outcomesText) | $($counters['total']) | $($counters['executed']) | $($counters['passed']) | $($counters['notExecuted']) |")
}

[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Allowances and replacements')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine("- AllowAddedTestIds: $(Format-IdList $allowAdded)")
[void]$markdown.AppendLine("- AllowRemovedTestIds: $(Format-IdList $allowRemoved)")
if ([string]::IsNullOrEmpty($manifestPath)) {
    [void]$markdown.AppendLine('- MappingFile: None')
}
else {
    [void]$markdown.AppendLine("- MappingFile: $(ConvertTo-MarkdownCell $manifestPath)")
}
[void]$markdown.AppendLine('')
if ($replacementReports.Count -eq 0) {
    [void]$markdown.AppendLine('Replacements: None.')
}
else {
    [void]$markdown.AppendLine('| From testId | To testId | Valid | Signature changed | From signature | To signature | Origin | Reason |')
    [void]$markdown.AppendLine('| --- | --- | --- | --- | --- | --- | --- | --- |')
    foreach ($replacement in $replacementReports) {
        [void]$markdown.AppendLine("| $($replacement.fromTestId) | $($replacement.toTestId) | $($replacement.valid) | $($replacement.signatureChanged) | $(ConvertTo-MarkdownCell $replacement.fromDisplay) | $(ConvertTo-MarkdownCell $replacement.toDisplay) | $(ConvertTo-MarkdownCell $replacement.origin) | $(ConvertTo-MarkdownCell $replacement.reason) |")
    }
}

[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Differences')
[void]$markdown.AppendLine('')
if ($differencesArray.Count -eq 0) {
    [void]$markdown.AppendLine('No differences.')
}
else {
    foreach ($difference in $differencesArray) {
        $subject = ("{0}.{1} {2}" -f $difference.className, $difference.methodName, $difference.testName).Trim()
        if ([string]::IsNullOrEmpty($difference.testId)) {
            [void]$markdown.AppendLine("- [$($difference.severity)/$($difference.category)] source=$($difference.source) $(ConvertTo-MarkdownCell $difference.detail)")
        }
        else {
            [void]$markdown.AppendLine("- [$($difference.severity)/$($difference.category)] source=$($difference.source) testId=$($difference.testId) $(ConvertTo-MarkdownCell $subject) :: $(ConvertTo-MarkdownCell $difference.detail)")
        }
    }
}

[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Violations')
[void]$markdown.AppendLine('')
if ($violationsArray.Count -eq 0) {
    [void]$markdown.AppendLine('None.')
}
else {
    foreach ($violation in $violationsArray) {
        [void]$markdown.AppendLine("- $($violation.code) [source=$($violation.source) testId=$($violation.testId)]: $(ConvertTo-MarkdownCell $violation.message)")
    }
}

[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Partition detail')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine("- Unit and Integration intersection: $(Format-IdList $intersectionIds)")
[void]$markdown.AppendLine("- Full minus (Unit union Integration): $(Format-IdList $onlyInFull)")
[void]$markdown.AppendLine("- Unit minus Full: $(Format-IdList $onlyInUnit)")
[void]$markdown.AppendLine("- Integration minus Full: $(Format-IdList $onlyInIntegration)")
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine('## Coverage detail')
[void]$markdown.AppendLine('')
[void]$markdown.AppendLine("- Unexpected missing baseline testIds: $(Format-IdList $unexpectedMissing.ToArray())")
[void]$markdown.AppendLine("- Allowed removed testIds: $(Format-IdList $allowedRemovedUsed.ToArray())")
[void]$markdown.AppendLine("- Replacement source testIds: $(Format-IdList $replacementSources.ToArray())")
[void]$markdown.AppendLine("- Replacement target testIds: $(Format-IdList $replacementTargets.ToArray())")
[void]$markdown.AppendLine("- Unexpected added testIds: $(Format-IdList $unexpectedAdded.ToArray())")
[void]$markdown.AppendLine("- Allowed added testIds: $(Format-IdList $allowedAddedUsed.ToArray())")
[void]$markdown.AppendLine("- Unused allowAdded testIds: $(Format-IdList $unusedAllowAdded.ToArray())")
[void]$markdown.AppendLine("- Unused allowRemoved testIds: $(Format-IdList $unusedAllowRemoved.ToArray())")

if ($mappingMismatches.Count -gt 0) {
    [void]$markdown.AppendLine('')
    [void]$markdown.AppendLine('## Mapping mismatches')
    [void]$markdown.AppendLine('')
    [void]$markdown.AppendLine('| testId | Actual source | Expected source | Field | Expected | Actual |')
    [void]$markdown.AppendLine('| --- | --- | --- | --- | --- | --- |')
    foreach ($mismatch in $mappingMismatches) {
        [void]$markdown.AppendLine("| $($mismatch.testId) | $($mismatch.actualSource) | $($mismatch.expectedSource) | $($mismatch.field) | $(ConvertTo-MarkdownCell $mismatch.expected) | $(ConvertTo-MarkdownCell $mismatch.actual) |")
    }
}

if ($warningsArray.Count -gt 0) {
    [void]$markdown.AppendLine('')
    [void]$markdown.AppendLine('## Warnings')
    [void]$markdown.AppendLine('')
    foreach ($warning in $warningsArray) {
        [void]$markdown.AppendLine("- $($warning.code) (testId=$($warning.testId)): $(ConvertTo-MarkdownCell $warning.message)")
    }
}

[IO.File]::WriteAllText($markdownReportPath, $markdown.ToString() + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))

Write-Output "verify-test-trxs: $verdictText"
Write-Output ("inputs: baseline={0}; afterFull={1}; afterUnit={2}; afterIntegration={3}" -f $baselineModel.ResultCount, $fullModel.ResultCount, $unitModel.ResultCount, $integrationModel.ResultCount)
Write-Output ("partition: unit={0}; integration={1}; full={2}; union={3}; intersection={4}; disjoint={5}; unionEqualsFull={6}" -f $unitIds.Count, $integrationIds.Count, $fullIds.Count, $unionIds.Count, $intersectionIds.Count, $disjoint, $unionEqualsFull)
Write-Output ("coverage: missing={0}; unexpectedMissing={1}; unexpectedAdded={2}; allowedAdded={3}; allowedRemoved={4}; replacements={5} (valid {6})" -f $missingIds.Count, $unexpectedMissing.Count, $unexpectedAdded.Count, $allowedAddedUsed.Count, $allowedRemovedUsed.Count, $replacementReports.Count, $validReplacementCount)
Write-Output ("outcomes: nonPassed={0}; skipOrNotExecuted={1}; notExecutedCounter={2}; counterViolations={3}; mappingMismatches={4}" -f $outcomeViolations.Count, $skipOrNotExecutedResultCount, $notExecutedCounterCount, $counterViolations.Count, $mappingMismatches.Count)
Write-Output ("violations: {0}; warnings: {1}" -f $violationsArray.Count, $warningsArray.Count)
if ($differencesArray.Count -eq 0) {
    Write-Output 'differences: none'
}
else {
    Write-Output ("differences ({0}):" -f $differencesArray.Count)
    foreach ($difference in $differencesArray) {
        $subject = ("{0}.{1} {2}" -f $difference.className, $difference.methodName, $difference.testName).Trim()
        if ([string]::IsNullOrEmpty($difference.testId)) {
            Write-Output ("  [{0}/{1}] source={2} :: {3}" -f $difference.severity, $difference.category, $difference.source, $difference.detail)
        }
        else {
            Write-Output ("  [{0}/{1}] source={2} testId={3} {4} :: {5}" -f $difference.severity, $difference.category, $difference.source, $difference.testId, $subject, $difference.detail)
        }
    }
}
foreach ($warning in $warningsArray) {
    Write-Output ("  [warning/{0}] testId={1} :: {2}" -f $warning.code, $warning.testId, $warning.message)
}
Write-Output "JSON report: $jsonReportPath"
Write-Output "Markdown report: $markdownReportPath"
if (-not $passed) {
    throw "TRX verification failed with $($violationsArray.Count) violation(s). See '$jsonReportPath' and '$markdownReportPath'."
}
