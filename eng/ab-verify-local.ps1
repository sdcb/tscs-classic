[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Root,

    [string]$ExpectedCandidate = '',
    [string]$Expected1c3fd91 = '',
    [string]$ExpectedD6 = '',
    [string]$Expected74 = '',
    [string]$ExpectedV040 = '',
    [string]$ExpectedRunnerSha256 = '',
    [string]$ExpectedProcessTreeJobSha256 = '',
    [string]$ExpectedLauncherSha256 = '',

    [string]$ExpectedHarness = '',
    [string]$ExpectedHarnessDll = '',
    [string]$ExpectedHarnessDeps = '',
    [string]$ExpectedHarnessRuntimeConfig = '',
    [string]$FreezeManifest = '',
    [string]$ExpectedRoot = '',
    [string]$ExpectedMachineName = '3800X',
    [int]$ExpectedLogicalProcessorCount = 32,
    [string]$LauncherPath = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$RequiredSamples = 31
$RequiredWarmups = 9
$RequiredHarnessSchemaVersion = 2
$RequiredTimingProtocolVersion = 2
$ExpectedTimeoutMs = [int64]120000
$ExpectedMaxRuntimeMs = [int64]1800000
$ExpectedProcessMemoryLimitBytes = [int64]2147483648
$ExpectedJobMemoryLimitBytes = [int64]4294967296
$ExpectedOuterTimeoutSeconds = [int64]1860
$ExpectedOuterProcessMemoryLimitBytes = [int64]2684354560
$ExpectedOuterJobMemoryLimitBytes = [int64]4831838208
$BaselineOrder = @('1c3fd91', 'd6', '74', 'v040')
$DirectionOrder = @('forward', 'reverse')
$WorkloadOrder = @('version', 'medium', 'declarations', 'huge-file')
$NoiseGroupWorkloads = @('version', 'medium', 'declarations', 'huge-file')
$ExpectedRunNames = @(
    '1c3fd91-forward',
    '1c3fd91-reverse',
    'd6-forward',
    'd6-reverse',
    '74-forward',
    '74-reverse',
    'v040-forward',
    'v040-reverse'
)
$HarnessFileNames = @(
    'tscs-harness.exe',
    'tscs-harness.dll',
    'tscs-harness.deps.json',
    'tscs-harness.runtimeconfig.json'
)
$WorkMetricsFields = @('Modules', 'Libraries', 'TopLevelStatements', 'TypeSymbols', 'ValueSymbols', 'Diagnostics', 'EmittedFiles')

$failures = [System.Collections.Generic.List[string]]::new()
function Fail([string]$Message) {
    [void]$failures.Add($Message)
}

function Sha([string]$Value) {
    if ($Value -notmatch '^[0-9A-Fa-f]{64}$') { return '' }
    return $Value.ToUpperInvariant()
}

function Normalize-PathForCompare([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    if (-not [IO.Path]::IsPathRooted($Path)) { return '' }
    try {
        return [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Path))
    }
    catch {
        return ''
    }
}

function Get-PropertyState {
    param([object]$Object, [string]$Name)
    if ($null -eq $Object) {
        return [pscustomobject]@{ Exists = $false; Value = $null }
    }
    foreach ($property in $Object.PSObject.Properties) {
        if ($property.Name -ieq $Name) {
            return [pscustomobject]@{ Exists = $true; Value = $property.Value }
        }
    }
    return [pscustomobject]@{ Exists = $false; Value = $null }
}

function Get-StrictInteger {
    param($Value)
    if ($null -eq $Value -or $Value -is [bool] -or $Value -is [string]) {
        return [pscustomobject]@{ Ok = $false; Value = [int64]0 }
    }
    try {
        $number = [decimal]$Value
    }
    catch {
        return [pscustomobject]@{ Ok = $false; Value = [int64]0 }
    }
    if ([decimal]::Truncate($number) -ne $number) {
        return [pscustomobject]@{ Ok = $false; Value = [int64]0 }
    }
    if ($number -lt [decimal][int64]::MinValue -or $number -gt [decimal][int64]::MaxValue) {
        return [pscustomobject]@{ Ok = $false; Value = [int64]0 }
    }
    return [pscustomobject]@{ Ok = $true; Value = [int64]$number }
}

function Get-FiniteNumber {
    param($Value)
    if ($null -eq $Value -or $Value -is [bool] -or $Value -is [string]) {
        return [pscustomobject]@{ Ok = $false; Value = [double]0 }
    }
    try {
        $number = [double]$Value
    }
    catch {
        return [pscustomobject]@{ Ok = $false; Value = [double]0 }
    }
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number)) {
        return [pscustomobject]@{ Ok = $false; Value = [double]0 }
    }
    return [pscustomobject]@{ Ok = $true; Value = $number }
}

function Get-PositiveIntOrNull {
    param($Value)
    $number = Get-StrictInteger $Value
    if (-not $number.Ok -or $number.Value -le 0 -or $number.Value -gt [int]::MaxValue) { return $null }
    return [int]$number.Value
}

function Test-NumbersClose {
    param([double]$Actual, [double]$Expected, [double]$AbsTolerance, [double]$RelTolerance)
    $scale = [Math]::Max(1.0, [Math]::Abs($Expected))
    return [Math]::Abs($Actual - $Expected) -le [Math]::Max($AbsTolerance, $RelTolerance * $scale)
}

function Get-MedianValue {
    param([System.Collections.Generic.List[double]]$SortedValues)
    $count = $SortedValues.Count
    $middle = [int][Math]::Floor($count / 2)
    if (($count % 2) -eq 1) { return $SortedValues[$middle] }
    return ($SortedValues[$middle - 1] + $SortedValues[$middle]) / 2.0
}

function Get-Hex64OrEmpty {
    param([string]$Scope, [string]$Name, $Value, [System.Collections.Generic.List[string]]$Errors)
    if ($null -eq $Value -or $Value -isnot [string] -or $Value -notmatch '^[0-9A-Fa-f]{64}$') {
        $Errors.Add("$Scope.$Name missing or invalid")
        return ''
    }
    return $Value.ToUpperInvariant()
}

function Get-ComputedMetricFromValues {
    param([System.Collections.Generic.List[double]]$Values)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = [System.Collections.Generic.List[double]]::new()
    $sum = 0.0
    foreach ($value in $Values) { $sorted.Add($value); $sum += $value }
    $sorted.Sort()
    return [pscustomobject]@{
        Median = Get-MedianValue $sorted
        Mean = $sum / [double]$Values.Count
        Min = $sorted[0]
        Max = $sorted[$sorted.Count - 1]
    }
}

function Test-MetricSummaryAgainstValues {
    param($Metric, [string]$Scope, [System.Collections.Generic.List[double]]$Values, [bool]$RequirePositiveMedian, [System.Collections.Generic.List[string]]$Errors)
    $expected = Get-ComputedMetricFromValues $Values
    if ($null -eq $expected) { $Errors.Add("$Scope has no raw samples"); return $null }
    if ($null -eq $Metric) { $Errors.Add("$Scope missing"); return $null }
    $claimed = @{}
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        $state = Get-PropertyState $Metric $field
        $number = if ($state.Exists) { Get-FiniteNumber $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]-1 } }
        if (-not $number.Ok -or $number.Value -lt 0.0) { $Errors.Add("$Scope.$field missing or invalid"); return $null }
        $claimed[$field] = $number.Value
    }
    if ($RequirePositiveMedian -and $claimed['Median'] -le 0.0) { $Errors.Add("$Scope.Median must be positive"); return $null }
    $expectedValues = @{ Median = $expected.Median; Mean = $expected.Mean; Min = $expected.Min; Max = $expected.Max }
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        if (-not (Test-NumbersClose $claimed[$field] $expectedValues[$field] 1e-6 1e-9)) {
            $Errors.Add("$Scope.$field=$($claimed[$field]) disagrees with raw recomputation $($expectedValues[$field])")
        }
    }
    return $claimed['Median']
}

function Get-NoisePairAnalysis {
    param($Sample, [int]$Index, [string]$ExpectedOrder, [string]$ExpectedPhase, [string]$Scope, [System.Collections.Generic.List[string]]$Errors)
    $sampleScope = "$Scope[$Index]"
    if ($null -eq $Sample) { $Errors.Add("$sampleScope is null"); return $null }
    $iterationState = Get-PropertyState $Sample 'Iteration'
    $iterationNumber = if ($iterationState.Exists) { Get-StrictInteger $iterationState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $iterationNumber.Ok -or $iterationNumber.Value -ne $Index) { $Errors.Add("$sampleScope.Iteration must be $Index") }
    $phaseState = Get-PropertyState $Sample 'Phase'
    if (-not $phaseState.Exists -or [string]$phaseState.Value -cne $ExpectedPhase) { $Errors.Add("$sampleScope.Phase must be $ExpectedPhase") }
    $orderState = Get-PropertyState $Sample 'Order'
    if (-not $orderState.Exists -or [string]$orderState.Value -cne $ExpectedOrder) { $Errors.Add("$sampleScope.Order must be $ExpectedOrder") }
    $firstBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'oracle' } else { 'control' }
    $secondBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'control' } else { 'oracle' }
    $firstBackendState = Get-PropertyState $Sample 'FirstBackend'
    $secondBackendState = Get-PropertyState $Sample 'SecondBackend'
    if (-not $firstBackendState.Exists -or [string]$firstBackendState.Value -cne $firstBackendExpected) { $Errors.Add("$sampleScope.FirstBackend must be $firstBackendExpected") }
    if (-not $secondBackendState.Exists -or [string]$secondBackendState.Value -cne $secondBackendExpected) { $Errors.Add("$sampleScope.SecondBackend must be $secondBackendExpected") }

    $numericFields = @('FirstElapsedMs', 'SecondElapsedMs', 'FirstCpuMs', 'SecondCpuMs', 'AbsoluteDifferenceMs', 'RelativeDifference')
    $numericValues = @{}
    foreach ($field in $numericFields) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0.0) {
            $Errors.Add("$sampleScope.$field missing or invalid")
        }
        else { $numericValues[$field] = $fieldNumber.Value }
    }
    foreach ($field in @('FirstPeakWorkingSetBytes', 'SecondPeakWorkingSetBytes')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) { $Errors.Add("$sampleScope.$field missing or invalid") }
    }
    foreach ($optionalField in @('FirstJobAttachMs', 'SecondJobAttachMs', 'FirstPostExitCleanupMs', 'SecondPostExitCleanupMs')) {
        $optionalState = Get-PropertyState $Sample $optionalField
        if ($optionalState.Exists -and $null -ne $optionalState.Value) {
            $optionalNumber = Get-FiniteNumber $optionalState.Value
            if (-not $optionalNumber.Ok -or $optionalNumber.Value -lt 0.0) { $Errors.Add("$sampleScope.$optionalField invalid") }
        }
    }
    if (-not ($numericValues.ContainsKey('FirstElapsedMs') -and $numericValues.ContainsKey('SecondElapsedMs') -and $numericValues.ContainsKey('AbsoluteDifferenceMs') -and $numericValues.ContainsKey('RelativeDifference'))) {
        return $null
    }
    $absoluteExpected = [Math]::Abs($numericValues['FirstElapsedMs'] - $numericValues['SecondElapsedMs'])
    $relativeExpected = $absoluteExpected / [Math]::Max($numericValues['FirstElapsedMs'], 0.001)
    if (-not (Test-NumbersClose $numericValues['AbsoluteDifferenceMs'] $absoluteExpected 0.001 1e-5)) {
        $Errors.Add("$sampleScope.AbsoluteDifferenceMs disagrees with elapsed pair")
    }
    if (-not (Test-NumbersClose $numericValues['RelativeDifference'] $relativeExpected 1e-5 1e-5)) {
        $Errors.Add("$sampleScope.RelativeDifference disagrees with elapsed pair")
    }
    return [pscustomobject]@{ Absolute = $numericValues['AbsoluteDifferenceMs']; Relative = $numericValues['RelativeDifference'] }
}

function Get-WorkloadPairAnalysis {
    param($Sample, [int]$Index, [string]$ExpectedOrder, [string]$ExpectedPhase, [string]$ExpectedFingerprint, [string]$Scope, [System.Collections.Generic.List[string]]$Errors)
    $sampleScope = "$Scope[$Index]"
    if ($null -eq $Sample) { $Errors.Add("$sampleScope is null"); return $null }
    $iterationState = Get-PropertyState $Sample 'Iteration'
    $iterationNumber = if ($iterationState.Exists) { Get-StrictInteger $iterationState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $iterationNumber.Ok -or $iterationNumber.Value -ne $Index) { $Errors.Add("$sampleScope.Iteration must be $Index") }
    $phaseState = Get-PropertyState $Sample 'Phase'
    if (-not $phaseState.Exists -or [string]$phaseState.Value -cne $ExpectedPhase) { $Errors.Add("$sampleScope.Phase must be $ExpectedPhase") }
    $orderState = Get-PropertyState $Sample 'Order'
    if (-not $orderState.Exists -or [string]$orderState.Value -cne $ExpectedOrder) { $Errors.Add("$sampleScope.Order must be $ExpectedOrder") }
    $firstBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'oracle' } else { 'candidate' }
    $secondBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'candidate' } else { 'oracle' }
    $firstBackendState = Get-PropertyState $Sample 'FirstBackend'
    $secondBackendState = Get-PropertyState $Sample 'SecondBackend'
    if (-not $firstBackendState.Exists -or [string]$firstBackendState.Value -cne $firstBackendExpected) { $Errors.Add("$sampleScope.FirstBackend must be $firstBackendExpected") }
    if (-not $secondBackendState.Exists -or [string]$secondBackendState.Value -cne $secondBackendExpected) { $Errors.Add("$sampleScope.SecondBackend must be $secondBackendExpected") }
    foreach ($exitField in @('FirstExitCode', 'SecondExitCode')) {
        $exitState = Get-PropertyState $Sample $exitField
        $exitNumber = if ($exitState.Exists) { Get-StrictInteger $exitState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $exitNumber.Ok -or $exitNumber.Value -ne 0) { $Errors.Add("$sampleScope.$exitField must be 0") }
    }
    $firstElapsed = 0.0; $secondElapsed = 0.0; $firstCpu = 0.0; $secondCpu = 0.0; $firstRss = 0.0; $secondRss = 0.0
    $slotValid = $true
    foreach ($field in @('FirstElapsedMs', 'SecondElapsedMs')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -le 0.0) { $Errors.Add("$sampleScope.$field must be finite and positive"); $slotValid = $false }
        elseif ($field -eq 'FirstElapsedMs') { $firstElapsed = $fieldNumber.Value }
        else { $secondElapsed = $fieldNumber.Value }
    }
    foreach ($field in @('FirstCpuMs', 'SecondCpuMs', 'FirstJobAttachMs', 'SecondJobAttachMs', 'FirstPostExitCleanupMs', 'SecondPostExitCleanupMs')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]-1 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0.0) { $Errors.Add("$sampleScope.$field missing or invalid"); $slotValid = $false }
        elseif ($field -eq 'FirstCpuMs') { $firstCpu = $fieldNumber.Value }
        elseif ($field -eq 'SecondCpuMs') { $secondCpu = $fieldNumber.Value }
    }
    foreach ($field in @('FirstPeakWorkingSetBytes', 'SecondPeakWorkingSetBytes')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) { $Errors.Add("$sampleScope.$field missing or invalid"); $slotValid = $false }
        elseif ($field -eq 'FirstPeakWorkingSetBytes') { $firstRss = [double]$fieldNumber.Value }
        else { $secondRss = [double]$fieldNumber.Value }
    }
    $firstFingerprint = Get-Hex64OrEmpty $sampleScope 'FirstOutputFingerprint' $(if ((Get-PropertyState $Sample 'FirstOutputFingerprint').Exists) { $Sample.FirstOutputFingerprint } else { $null }) $Errors
    $secondFingerprint = Get-Hex64OrEmpty $sampleScope 'SecondOutputFingerprint' $(if ((Get-PropertyState $Sample 'SecondOutputFingerprint').Exists) { $Sample.SecondOutputFingerprint } else { $null }) $Errors
    if ($firstFingerprint.Length -eq 64 -and $secondFingerprint.Length -eq 64 -and ($firstFingerprint -cne $secondFingerprint -or $firstFingerprint -cne $ExpectedFingerprint)) {
        $Errors.Add("$sampleScope output fingerprints disagree with summary")
    }
    foreach ($digestPair in @(
        @('FirstStdoutSha256', 'SecondStdoutSha256'),
        @('FirstStderrSha256', 'SecondStderrSha256'),
        @('FirstArtifactsDigest', 'SecondArtifactsDigest')
    )) {
        $firstState = Get-PropertyState $Sample $digestPair[0]
        $secondState = Get-PropertyState $Sample $digestPair[1]
        $firstDigest = Get-Hex64OrEmpty $sampleScope $digestPair[0] $(if ($firstState.Exists) { $firstState.Value } else { $null }) $Errors
        $secondDigest = Get-Hex64OrEmpty $sampleScope $digestPair[1] $(if ($secondState.Exists) { $secondState.Value } else { $null }) $Errors
        if ($firstDigest.Length -eq 64 -and $secondDigest.Length -eq 64 -and $firstDigest -cne $secondDigest) {
            $Errors.Add("$sampleScope $($digestPair[0]) disagrees with $($digestPair[1])")
        }
    }
    $equivalentState = Get-PropertyState $Sample 'PairEquivalent'
    if (-not $equivalentState.Exists -or $equivalentState.Value -isnot [bool] -or -not $equivalentState.Value) { $Errors.Add("$sampleScope.PairEquivalent must be true") }
    $oracleElapsed = if ($firstBackendExpected -eq 'oracle') { $firstElapsed } else { $secondElapsed }
    $candidateElapsed = if ($firstBackendExpected -eq 'candidate') { $firstElapsed } else { $secondElapsed }
    $oracleCpu = if ($firstBackendExpected -eq 'oracle') { $firstCpu } else { $secondCpu }
    $candidateCpu = if ($firstBackendExpected -eq 'candidate') { $firstCpu } else { $secondCpu }
    $oracleRss = if ($firstBackendExpected -eq 'oracle') { $firstRss } else { $secondRss }
    $candidateRss = if ($firstBackendExpected -eq 'candidate') { $firstRss } else { $secondRss }
    $semanticOracleState = Get-PropertyState $Sample 'OracleElapsedMs'
    $semanticOracle = if ($semanticOracleState.Exists) { Get-FiniteNumber $semanticOracleState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
    if (-not $semanticOracle.Ok -or -not (Test-NumbersClose $semanticOracle.Value $oracleElapsed 1e-9 1e-9)) { $Errors.Add("$sampleScope.OracleElapsedMs disagrees with slot mapping") }
    $semanticCandidateState = Get-PropertyState $Sample 'CandidateElapsedMs'
    $semanticCandidate = if ($semanticCandidateState.Exists) { Get-FiniteNumber $semanticCandidateState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
    if (-not $semanticCandidate.Ok -or -not (Test-NumbersClose $semanticCandidate.Value $candidateElapsed 1e-9 1e-9)) { $Errors.Add("$sampleScope.CandidateElapsedMs disagrees with slot mapping") }
    if (-not $slotValid) { return $null }
    return [pscustomobject]@{
        OracleElapsed = $oracleElapsed; CandidateElapsed = $candidateElapsed
        OracleCpu = $oracleCpu; CandidateCpu = $candidateCpu
        OracleRss = $oracleRss; CandidateRss = $candidateRss
    }
}

function Get-WorkloadRawAnalysis {
    param($Workload, [string]$WorkloadName, [string]$ExpectedFingerprint, [int]$ExpectedSamples, [int]$ExpectedWarmups, [string]$Scope)
    $errors = [System.Collections.Generic.List[string]]::new()
    $result = [ordered]@{
        Workload = $WorkloadName
        Valid = $false
        RawCount = 0
        WarmupCount = 0
        OracleElapsed = @()
        CandidateElapsed = @()
        Orders = @()
        Errors = @()
    }
    $rawState = Get-PropertyState $Workload 'RawSamples'
    $warmupState = Get-PropertyState $Workload 'WarmupSamples'
    if (-not $rawState.Exists -or $null -eq $rawState.Value) { $errors.Add("$Scope.RawSamples missing") }
    if (-not $warmupState.Exists -or $null -eq $warmupState.Value) { $errors.Add("$Scope.WarmupSamples missing") }
    if ($errors.Count -gt 0) { $result.Errors = @($errors.ToArray()); return [pscustomobject]$result }
    $rawSamples = @($rawState.Value)
    $warmupSamples = @($warmupState.Value)
    $result.RawCount = $rawSamples.Count
    $result.WarmupCount = $warmupSamples.Count
    if ($rawSamples.Count -ne $ExpectedSamples) { $errors.Add("$Scope.RawSamples count=$($rawSamples.Count), expected $ExpectedSamples") }
    if ($warmupSamples.Count -ne $ExpectedWarmups) { $errors.Add("$Scope.WarmupSamples count=$($warmupSamples.Count), expected $ExpectedWarmups") }
    if ($errors.Count -gt 0) { $result.Errors = @($errors.ToArray()); return [pscustomobject]$result }

    for ($index = 0; $index -lt $warmupSamples.Count; $index++) {
        $expectedOrder = if (($index % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
        [void](Get-WorkloadPairAnalysis $warmupSamples[$index] $index $expectedOrder 'warmup' $ExpectedFingerprint "$Scope.WarmupSamples" $errors)
    }
    $oracleElapsed = [System.Collections.Generic.List[double]]::new()
    $candidateElapsed = [System.Collections.Generic.List[double]]::new()
    $oracleCpu = [System.Collections.Generic.List[double]]::new()
    $candidateCpu = [System.Collections.Generic.List[double]]::new()
    $oracleRss = [System.Collections.Generic.List[double]]::new()
    $candidateRss = [System.Collections.Generic.List[double]]::new()
    $orders = [System.Collections.Generic.List[string]]::new()
    for ($index = 0; $index -lt $rawSamples.Count; $index++) {
        $expectedOrder = if ((($ExpectedWarmups + $index) % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
        $pair = Get-WorkloadPairAnalysis $rawSamples[$index] $index $expectedOrder 'measured' $ExpectedFingerprint "$Scope.RawSamples" $errors
        if ($null -eq $pair) { continue }
        $oracleElapsed.Add($pair.OracleElapsed); $candidateElapsed.Add($pair.CandidateElapsed)
        $oracleCpu.Add($pair.OracleCpu); $candidateCpu.Add($pair.CandidateCpu)
        $oracleRss.Add($pair.OracleRss); $candidateRss.Add($pair.CandidateRss)
        $orders.Add($expectedOrder)
    }
    if ($errors.Count -gt 0 -or $oracleElapsed.Count -ne $ExpectedSamples) {
        if ($oracleElapsed.Count -ne $ExpectedSamples -and $errors.Count -eq 0) { $errors.Add("$Scope could not derive $ExpectedSamples raw pairs") }
        $result.Errors = @($errors.ToArray()); return [pscustomobject]$result
    }

    $metricSpecs = @(
        @('OracleElapsedMs', $oracleElapsed, $true),
        @('CandidateElapsedMs', $candidateElapsed, $true),
        @('OracleCpuMs', $oracleCpu, $false),
        @('CandidateCpuMs', $candidateCpu, $false),
        @('OraclePeakWorkingSetBytes', $oracleRss, $false),
        @('CandidatePeakWorkingSetBytes', $candidateRss, $false)
    )
    $medians = @{}
    foreach ($spec in $metricSpecs) {
        $metricState = Get-PropertyState $Workload $spec[0]
        $metric = if ($metricState.Exists) { $metricState.Value } else { $null }
        $median = Test-MetricSummaryAgainstValues $metric "$Scope.$($spec[0])" $spec[1] $spec[2] $errors
        if ($null -ne $median) { $medians[$spec[0]] = [double]$median }
    }
    if ($medians.ContainsKey('OracleElapsedMs') -and $medians.ContainsKey('CandidateElapsedMs') -and $medians['OracleElapsedMs'] -gt 0.0) {
        $expectedRatio = $medians['CandidateElapsedMs'] / $medians['OracleElapsedMs']
        $ratioState = Get-PropertyState $Workload 'ElapsedRatio'
        $ratioNumber = if ($ratioState.Exists) { Get-FiniteNumber $ratioState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $ratioNumber.Ok -or $ratioNumber.Value -le 0.0 -or -not (Test-NumbersClose $ratioNumber.Value $expectedRatio 1e-9 1e-7)) {
            $errors.Add("$Scope.ElapsedRatio disagrees with raw elapsed medians")
        }
    }
    $result.OracleElapsed = @($oracleElapsed.ToArray())
    $result.CandidateElapsed = @($candidateElapsed.ToArray())
    $result.Orders = @($orders.ToArray())
    $result.Errors = @($errors.ToArray())
    $result.Valid = ($errors.Count -eq 0)
    return [pscustomobject]$result
}

function Get-NoiseGroupAnalysis {
    param($NoiseRoot, [string]$GroupName, [int]$ExpectedSamples, [int]$ExpectedWarmups, [string]$Scope, [string]$OracleExecutableSha256)
    $errors = [System.Collections.Generic.List[string]]::new()
    $result = [ordered]@{
        Group = $GroupName
        Valid = $false
        RawCount = 0
        WarmupCount = 0
        Samples = $null
        ControlRole = $null
        ExecutableSha256 = $null
        P95RelativeDifference = $null
        P95AbsoluteDifferenceMs = $null
        MedianRelativeDifference = $null
        MedianAbsoluteDifferenceMs = $null
        MaxAbsoluteDifferenceMs = $null
        ComputedP95RelativeDifference = $null
        ComputedP95AbsoluteDifferenceMs = $null
        Errors = @()
    }
    $groupState = Get-PropertyState $NoiseRoot $GroupName
    if (-not $groupState.Exists -or $null -eq $groupState.Value) {
        $errors.Add("$Scope NoiseControl.$GroupName missing")
        $result.Errors = @($errors.ToArray())
        return [pscustomobject]$result
    }
    $group = $groupState.Value
    $groupScope = "$Scope NoiseControl.$GroupName"

    $samplesState = Get-PropertyState $group 'Samples'
    $samplesNumber = if ($samplesState.Exists) { Get-StrictInteger $samplesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if ($samplesNumber.Ok) { $result.Samples = $samplesNumber.Value }
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $ExpectedSamples) {
        $errors.Add("$groupScope.Samples must be $ExpectedSamples")
    }
    $controlRoleState = Get-PropertyState $group 'ControlRole'
    if (-not $controlRoleState.Exists -or [string]$controlRoleState.Value -cne 'oracle') {
        $errors.Add("$groupScope.ControlRole must be oracle")
    }
    else { $result.ControlRole = [string]$controlRoleState.Value }
    $execShaState = Get-PropertyState $group 'ExecutableSha256'
    $execSha = Get-Hex64OrEmpty $groupScope 'ExecutableSha256' $(if ($execShaState.Exists) { $execShaState.Value } else { $null }) $errors
    if ($execSha.Length -eq 64 -and $execSha -cne $OracleExecutableSha256.ToUpperInvariant()) {
        $errors.Add("$groupScope.ExecutableSha256 disagrees with OracleExecutableSha256")
    }
    $result.ExecutableSha256 = $execSha

    $rawState = Get-PropertyState $group 'RawSamples'
    if (-not $rawState.Exists -or $null -eq $rawState.Value) {
        $errors.Add("$groupScope.RawSamples missing")
    }
    $warmupState = Get-PropertyState $group 'WarmupSamples'
    if (-not $warmupState.Exists -or $null -eq $warmupState.Value) {
        $errors.Add("$groupScope.WarmupSamples missing")
    }
    if (-not $rawState.Exists -or $null -eq $rawState.Value -or -not $warmupState.Exists -or $null -eq $warmupState.Value) {
        $result.Errors = @($errors.ToArray())
        return [pscustomobject]$result
    }
    $rawSamples = @($rawState.Value)
    $warmupSamples = @($warmupState.Value)
    $result.RawCount = $rawSamples.Count
    $result.WarmupCount = $warmupSamples.Count
    if ($rawSamples.Count -ne $ExpectedSamples) { $errors.Add("$groupScope.RawSamples count=$($rawSamples.Count), expected $ExpectedSamples") }
    if ($warmupSamples.Count -ne $ExpectedWarmups) { $errors.Add("$groupScope.WarmupSamples count=$($warmupSamples.Count), expected $ExpectedWarmups") }

    $absoluteValues = [System.Collections.Generic.List[double]]::new()
    $relativeValues = [System.Collections.Generic.List[double]]::new()
    if ($rawSamples.Count -eq $ExpectedSamples -and $warmupSamples.Count -eq $ExpectedWarmups) {
        for ($index = 0; $index -lt $warmupSamples.Count; $index++) {
            $expectedWarmupOrder = if (($index % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
            [void](Get-NoisePairAnalysis $warmupSamples[$index] $index $expectedWarmupOrder 'warmup' "$groupScope.WarmupSamples" $errors)
        }
        for ($index = 0; $index -lt $rawSamples.Count; $index++) {
            $expectedOrder = if ((($ExpectedWarmups + $index) % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
            $sampleValues = Get-NoisePairAnalysis $rawSamples[$index] $index $expectedOrder 'measured' "$groupScope.RawSamples" $errors
            if ($null -ne $sampleValues) {
                $absoluteValues.Add($sampleValues.Absolute)
                $relativeValues.Add($sampleValues.Relative)
            }
        }
    }

    if ($errors.Count -gt 0 -or $absoluteValues.Count -ne $ExpectedSamples) {
        if ($absoluteValues.Count -ne $ExpectedSamples -and $errors.Count -eq 0) {
            $errors.Add("$groupScope could not derive $ExpectedSamples paired samples")
        }
        $result.Errors = @($errors.ToArray())
        return [pscustomobject]$result
    }

    $absoluteValues.Sort()
    $relativeValues.Sort()
    $p95Index = [int]([Math]::Ceiling($absoluteValues.Count * 0.95) - 1)
    $computed = [ordered]@{
        P95RelativeDifference = $relativeValues[$p95Index]
        P95AbsoluteDifferenceMs = $absoluteValues[$p95Index]
        MedianRelativeDifference = Get-MedianValue $relativeValues
        MedianAbsoluteDifferenceMs = Get-MedianValue $absoluteValues
        MaxAbsoluteDifferenceMs = $absoluteValues[$absoluteValues.Count - 1]
    }
    foreach ($field in $computed.Keys) {
        $claimedState = Get-PropertyState $group $field
        $claimedNumber = if ($claimedState.Exists) { Get-FiniteNumber $claimedState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $claimedNumber.Ok -or $claimedNumber.Value -lt 0.0) {
            $errors.Add("$groupScope.$field missing or invalid")
            continue
        }
        $tolerance = if ($field.EndsWith('Ms')) { 1e-4 } else { 1e-6 }
        if (-not (Test-NumbersClose $claimedNumber.Value $computed[$field] $tolerance 1e-6)) {
            $errors.Add("$groupScope.$field=$($claimedNumber.Value) disagrees with raw-sample recomputation $($computed[$field])")
        }
        $result[$field] = $claimedNumber.Value
    }
    $result.ComputedP95RelativeDifference = $computed.P95RelativeDifference
    $result.ComputedP95AbsoluteDifferenceMs = $computed.P95AbsoluteDifferenceMs
    $result.Errors = @($errors.ToArray())
    $result.Valid = ($errors.Count -eq 0)
    return [pscustomobject]$result
}

function Read-MetricSummary {
    param($Metric, [string]$Scope, [switch]$RequirePositiveMedian)
    if ($null -eq $Metric) {
        Fail "$Scope missing"
        return $null
    }
    $values = @{}
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        $state = Get-PropertyState $Metric $field
        $number = if ($state.Exists) { Get-FiniteNumber $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $number.Ok -or $number.Value -lt 0.0) {
            Fail "$Scope.$field missing or invalid"
            return $null
        }
        $values[$field] = $number.Value
    }
    if ($RequirePositiveMedian -and $values['Median'] -le 0.0) {
        Fail "$Scope.Median must be positive"
        return $null
    }
    if ($values['Max'] -lt $values['Min']) {
        Fail "$Scope.Max < Min"
        return $null
    }
    $span = [Math]::Max(1.0, [Math]::Abs($values['Max']))
    foreach ($middle in @('Median', 'Mean')) {
        if ($values[$middle] -lt ($values['Min'] - 1e-9 * $span) -or $values[$middle] -gt ($values['Max'] + 1e-9 * $span)) {
            Fail "$Scope.$middle is outside Min/Max"
            return $null
        }
    }
    return [pscustomobject]$values
}

function Read-JsonDocument([string]$Path, [string]$Label) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        Fail "$Label missing: $Path"
        return $null
    }
    try {
        return (Get-Content -Raw -LiteralPath $Path -Encoding UTF8 | ConvertFrom-Json)
    }
    catch {
        Fail "$Label invalid JSON: $($_.Exception.Message)"
        return $null
    }
}

$script:HarnessMetadataTypeDefinition = @'
using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace TypeScriptCS.Ab
{
    public static class HarnessAssemblyMetadataV1
    {
        public static string[] Read(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!pe.HasMetadata)
            {
                throw new InvalidDataException("PE image has no managed metadata.");
            }

            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                throw new InvalidDataException("PE image is not a managed assembly.");
            }

            var mvid = reader.GetGuid(reader.GetModuleDefinition().Mvid).ToString("D");
            var assembly = reader.GetAssemblyDefinition();
            var version = assembly.Version.ToString();
            var informationalVersion = "";
            foreach (var handle in assembly.GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference)
                {
                    continue;
                }

                var member = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (!string.Equals(GetTypeName(reader, member.Parent), "System.Reflection.AssemblyInformationalVersionAttribute", StringComparison.Ordinal))
                {
                    continue;
                }

                var blob = reader.GetBlobReader(attribute.Value);
                if (blob.Length < 4 || blob.ReadUInt16() != 1)
                {
                    continue;
                }

                informationalVersion = blob.ReadSerializedString() ?? "";
                break;
            }

            return new[] { mvid, version, informationalVersion };
        }

        private static string GetTypeName(MetadataReader reader, EntityHandle parent)
        {
            if (parent.Kind == HandleKind.TypeReference)
            {
                var reference = reader.GetTypeReference((TypeReferenceHandle)parent);
                var ns = reader.GetString(reference.Namespace);
                var name = reader.GetString(reference.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }

            if (parent.Kind == HandleKind.TypeDefinition)
            {
                var definition = reader.GetTypeDefinition((TypeDefinitionHandle)parent);
                var ns = reader.GetString(definition.Namespace);
                var name = reader.GetString(definition.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }

            return "";
        }
    }
}
'@

function Get-PinnedHarnessIdentity([string]$DllPath) {
    if (-not ('TypeScriptCS.Ab.HarnessAssemblyMetadataV1' -as [type])) {
        Add-Type -TypeDefinition $script:HarnessMetadataTypeDefinition
    }
    $parts = [TypeScriptCS.Ab.HarnessAssemblyMetadataV1]::Read($DllPath)
    if ($null -eq $parts -or @($parts).Count -ne 3) {
        throw "Harness DLL metadata reader returned an invalid result for '$DllPath'."
    }
    $mvid = [Guid]::Parse([string]$parts[0]).ToString('D')
    $informationalVersion = [string]$parts[2]
    $delimiter = $informationalVersion.IndexOf('+')
    # Mirrors HarnessIdentity.ExtractSourceCommit in tools/Harness/Program.cs.
    $sourceCommit = if ($delimiter -ge 0 -and $delimiter + 1 -lt $informationalVersion.Length) {
        $informationalVersion.Substring($delimiter + 1).Trim()
    }
    else {
        'unknown'
    }
    return [pscustomobject]@{
        AssemblyMvid = $mvid
        AssemblyVersion = [string]$parts[1]
        InformationalVersion = $informationalVersion
        SourceCommit = $sourceCommit
        StopwatchFrequencyHz = [int64][Diagnostics.Stopwatch]::Frequency
    }
}

function Assert-PowerShellSyntax([string]$Name, [string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return }
    $tokens = $null
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count -gt 0) {
        Fail "$Name PowerShell parse error: $($parseErrors[0].Message)"
    }
}

function Get-ExplicitOptionalSha {
    param([string]$ParameterName, [string]$Value, [bool]$WasBound)
    if (-not $WasBound) { return '' }
    $normalized = Sha $Value
    if ($normalized.Length -ne 64) { throw "$ParameterName must be 64-hex." }
    return $normalized
}

$explicitCandidateSha = Get-ExplicitOptionalSha 'ExpectedCandidate' $ExpectedCandidate ($PSBoundParameters.ContainsKey('ExpectedCandidate'))
$explicitBaselinePins = @{}
foreach ($spec in @(
    @('1c3fd91', 'Expected1c3fd91', $Expected1c3fd91),
    @('d6', 'ExpectedD6', $ExpectedD6),
    @('74', 'Expected74', $Expected74),
    @('v040', 'ExpectedV040', $ExpectedV040)
)) {
    $normalized = Get-ExplicitOptionalSha $spec[1] ([string]$spec[2]) ($PSBoundParameters.ContainsKey($spec[1]))
    if ($normalized.Length -eq 64) { $explicitBaselinePins[$spec[0]] = $normalized }
}
$explicitRunnerSha = Get-ExplicitOptionalSha 'ExpectedRunnerSha256' $ExpectedRunnerSha256 ($PSBoundParameters.ContainsKey('ExpectedRunnerSha256'))
$explicitHelperSha = Get-ExplicitOptionalSha 'ExpectedProcessTreeJobSha256' $ExpectedProcessTreeJobSha256 ($PSBoundParameters.ContainsKey('ExpectedProcessTreeJobSha256'))
$explicitLauncherSha = Get-ExplicitOptionalSha 'ExpectedLauncherSha256' $ExpectedLauncherSha256 ($PSBoundParameters.ContainsKey('ExpectedLauncherSha256'))

if ([string]::IsNullOrWhiteSpace($ExpectedMachineName)) { throw 'ExpectedMachineName must not be empty.' }
if ($ExpectedLogicalProcessorCount -le 0) { throw 'ExpectedLogicalProcessorCount must be positive.' }

$rootFull = Normalize-PathForCompare $Root
if ($rootFull.Length -eq 0) { throw "Root is not a valid path: $Root" }
$expectedRootFull = if ([string]::IsNullOrWhiteSpace($ExpectedRoot)) { $rootFull } else { Normalize-PathForCompare $ExpectedRoot }
if ($expectedRootFull.Length -eq 0) { throw "ExpectedRoot is not a valid path: $ExpectedRoot" }

$verifierSelfPath = Normalize-PathForCompare $PSCommandPath
if ($verifierSelfPath.Length -eq 0) { throw "Unable to resolve verifier script path: $PSCommandPath" }
$scriptsDir = Normalize-PathForCompare ([IO.Path]::GetDirectoryName($verifierSelfPath))
if ($scriptsDir.Length -eq 0) { throw "Unable to resolve verifier script directory: $verifierSelfPath" }

$providedHarnessPins = @{}
foreach ($spec in @(
    @{ Parameter = 'ExpectedHarness'; Name = 'tscs-harness.exe'; Value = $ExpectedHarness },
    @{ Parameter = 'ExpectedHarnessDll'; Name = 'tscs-harness.dll'; Value = $ExpectedHarnessDll },
    @{ Parameter = 'ExpectedHarnessDeps'; Name = 'tscs-harness.deps.json'; Value = $ExpectedHarnessDeps },
    @{ Parameter = 'ExpectedHarnessRuntimeConfig'; Name = 'tscs-harness.runtimeconfig.json'; Value = $ExpectedHarnessRuntimeConfig }
)) {
    if (-not $PSBoundParameters.ContainsKey($spec.Parameter)) { continue }
    $sha = Sha ([string]$spec.Value)
    if ($sha.Length -ne 64) { throw "$($spec.Parameter) must be 64-hex." }
    $providedHarnessPins[$spec.Name] = $sha
}

$expectedHarnessPins = @{}
$expectedHarnessAfterPins = @{}

function Read-ManifestHarnessPins {
    param($Entries, [string]$Label)
    $map = @{}
    if ($null -eq $Entries) {
        Fail "$Label missing"
        return $map
    }
    $list = @($Entries)
    if ($list.Count -ne $HarnessFileNames.Count) {
        Fail "$Label must contain exactly $($HarnessFileNames.Count) entries; found $($list.Count)"
    }
    foreach ($entry in $list) {
        if ($null -eq $entry) { continue }
        $nameState = Get-PropertyState $entry 'name'
        $shaState = Get-PropertyState $entry 'sha256'
        $name = if ($nameState.Exists) { [string]$nameState.Value } else { '' }
        if ([string]::IsNullOrWhiteSpace($name) -or $name -notin $HarnessFileNames) {
            Fail "$Label contains unexpected/unnamed harness entry '$name'"
            continue
        }
        if ($map.ContainsKey($name)) {
            Fail "$Label contains duplicate harness entry $name"
            continue
        }
        $sha = if ($shaState.Exists) { Sha ([string]$shaState.Value) } else { '' }
        if ($sha.Length -ne 64) {
            Fail "$Label/$name invalid sha256"
            continue
        }
        $map[$name] = $sha
    }
    foreach ($requiredName in $HarnessFileNames) {
        if (-not $map.ContainsKey($requiredName)) { Fail "$Label missing $requiredName" }
    }
    return $map
}

function Read-ManifestScriptRecordMap {
    param($Entries, [string]$Label)
    $map = @{}
    if ($null -eq $Entries) {
        Fail "$Label missing"
        return $map
    }
    $list = @($Entries)
    if ($list.Count -eq 0) {
        Fail "$Label empty"
        return $map
    }
    foreach ($entry in $list) {
        if ($null -eq $entry) {
            Fail "$Label contains null entry"
            continue
        }
        $nameState = Get-PropertyState $entry 'name'
        $existsState = Get-PropertyState $entry 'exists'
        $shaState = Get-PropertyState $entry 'sha256'
        $name = if ($nameState.Exists) { [string]$nameState.Value } else { '' }
        if ([string]::IsNullOrWhiteSpace($name)) {
            Fail "$Label contains unnamed script record"
            continue
        }
        if (-not $existsState.Exists -or $existsState.Value -isnot [bool] -or -not $existsState.Value) {
            Fail "$Label/$name exists is not true"
        }
        $sha = if ($shaState.Exists) { Sha ([string]$shaState.Value) } else { '' }
        if ($sha.Length -ne 64) {
            Fail "$Label/$name invalid sha256"
            continue
        }
        if ($map.ContainsKey($name)) {
            Fail "$Label contains duplicate script record $name"
            continue
        }
        $map[$name] = $sha
    }
    return $map
}

function Test-ManifestStringArrayEquals {
    param($Value, [string[]]$Expected, [string]$Label)
    if ($null -eq $Value) {
        Fail "$Label missing or null"
        return
    }
    $actual = @($Value | ForEach-Object { [string]$_ })
    if ($actual.Count -ne $Expected.Count -or ($actual -join ',') -cne ($Expected -join ',')) {
        Fail "$Label mismatch: expected $($Expected -join ','), actual $($actual -join ',')"
    }
}

function Assert-ManifestIntValue {
    param($Object, [string]$Name, [int64]$Expected, [string]$Label)
    $state = Get-PropertyState $Object $Name
    $number = if ($state.Exists) { Get-StrictInteger $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $number.Ok -or $number.Value -ne $Expected) {
        Fail "$Label.$Name must be $Expected"
    }
}

function Get-DerivedRunnerSha256 {
    param(
        [string]$TemplatePath,
        [string]$TargetRoot,
        [string]$Candidate,
        [hashtable]$BaselinePins,
        [hashtable]$HarnessPins
    )
    $requiredShas = @(
        $Candidate,
        $BaselinePins['1c3fd91'],
        $BaselinePins['d6'],
        $BaselinePins['74'],
        $BaselinePins['v040'],
        $HarnessPins['tscs-harness.exe'],
        $HarnessPins['tscs-harness.dll'],
        $HarnessPins['tscs-harness.deps.json'],
        $HarnessPins['tscs-harness.runtimeconfig.json']
    )
    foreach ($requiredSha in $requiredShas) {
        if (([string]$requiredSha) -notmatch '^[0-9A-F]{64}$') { return '' }
    }
    if (-not (Test-Path -LiteralPath $TemplatePath -PathType Leaf)) { return '' }
    try {
        $templateText = [IO.File]::ReadAllText($TemplatePath, [Text.UTF8Encoding]::new($false, $true))
    }
    catch {
        Fail "Failed to read runner template for manifest binding: $($_.Exception.Message)"
        return ''
    }
    $replacements = [ordered]@{
        '__ROOT__' = $TargetRoot
        '__EXPECTED_CANDIDATE__' = $Candidate
        '__EXPECTED_BASED6__' = $BaselinePins['d6']
        '__EXPECTED_BASE74__' = $BaselinePins['74']
        '__EXPECTED_BASEV040__' = $BaselinePins['v040']
        '__EXPECTED_BASE1C3FD91__' = $BaselinePins['1c3fd91']
        '__EXPECTED_HARNESS__' = $HarnessPins['tscs-harness.exe']
        '__EXPECTED_HARNESS_DLL__' = $HarnessPins['tscs-harness.dll']
        '__EXPECTED_HARNESS_DEPS__' = $HarnessPins['tscs-harness.deps.json']
        '__EXPECTED_HARNESS_RUNTIMECONFIG__' = $HarnessPins['tscs-harness.runtimeconfig.json']
    }
    $expectedRunnerText = $templateText
    foreach ($token in $replacements.Keys) {
        $expectedRunnerText = $expectedRunnerText.Replace($token, [string]$replacements[$token])
    }
    if ($expectedRunnerText -match '__[A-Z0-9_]+__') {
        Fail 'Runner template still contains unresolved placeholders while deriving manifest runner SHA-256.'
        return ''
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes($expectedRunnerText)
        $hashBytes = $sha.ComputeHash($bytes)
        return ([BitConverter]::ToString($hashBytes)).Replace('-', '')
    }
    finally {
        $sha.Dispose()
    }
}

$manifestPresent = $false
$manifestCandidateSha = ''
$manifestBaselinePins = @{}
$manifestScriptPins = @{}
$manifestTemplateVerified = $false
$abManifestScriptRecordNames = [ordered]@{
    runnerTemplate = 'ab-runner-template'
    launcher = 'ab-launch-template'
    verifier = 'ab-verify-local'
    analyzer = 'ab-analyze'
    thresholds = 'ab-thresholds'
    processTreeJob = 'process-tree-job'
    selftest = 'ab-selftest'
}

if (-not [string]::IsNullOrWhiteSpace($FreezeManifest)) {
    $manifestPresent = $true
    if (-not (Test-Path -LiteralPath $FreezeManifest -PathType Leaf)) {
        throw "FreezeManifest not found: $FreezeManifest"
    }
    try {
        $manifest = Get-Content -Raw -LiteralPath $FreezeManifest -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        throw "FreezeManifest is not valid JSON: $FreezeManifest"
    }
    if ($null -eq $manifest -or $manifest -is [System.Array]) {
        throw 'FreezeManifest must contain a JSON object.'
    }

    $passedState = Get-PropertyState $manifest 'passed'
    if (-not $passedState.Exists -or $passedState.Value -isnot [bool] -or -not $passedState.Value) {
        Fail 'FreezeManifest passed must be true for A/B verification'
    }
    $fatalState = Get-PropertyState $manifest 'fatalError'
    if ($fatalState.Exists -and $null -ne $fatalState.Value -and -not [string]::IsNullOrWhiteSpace([string]$fatalState.Value)) {
        Fail "FreezeManifest fatalError=$($fatalState.Value)"
    }
    $failuresState = Get-PropertyState $manifest 'failures'
    if (-not $failuresState.Exists -or $null -eq $failuresState.Value -or @($failuresState.Value).Count -ne 0) {
        Fail 'FreezeManifest failures must be an empty array'
    }

    $manifestExpected = Get-PropertyState $manifest 'expected'
    $manifestAotValue = if ($manifestExpected.Exists) {
        $aotState = Get-PropertyState $manifestExpected.Value 'aotSha256'
        if ($aotState.Exists) { $aotState.Value } else { $null }
    }
    else { $null }
    $manifestCandidateSha = Sha ([string]$manifestAotValue)
    if ($manifestCandidateSha.Length -ne 64) {
        Fail 'FreezeManifest expected.aotSha256 missing or invalid.'
        $manifestCandidateSha = ''
    }
    if ($explicitCandidateSha.Length -eq 64 -and $manifestCandidateSha.Length -eq 64 -and $manifestCandidateSha -cne $explicitCandidateSha) {
        Fail 'FreezeManifest expected.aotSha256 mismatch with ExpectedCandidate'
    }

    $manifestHarness = Get-PropertyState $manifest 'harnessFiles'
    $expectedHarnessPins = Read-ManifestHarnessPins $(if ($manifestHarness.Exists) { $manifestHarness.Value } else { $null }) 'harnessFiles'
    $manifestAfter = Get-PropertyState $manifest 'harnessFilesAfter'
    if (-not $manifestAfter.Exists -or $null -eq $manifestAfter.Value) {
        Fail 'FreezeManifest harnessFilesAfter missing or null'
        $expectedHarnessAfterPins = @{}
    }
    else {
        $expectedHarnessAfterPins = Read-ManifestHarnessPins $manifestAfter.Value 'harnessFilesAfter'
    }
    foreach ($name in $HarnessFileNames) {
        if (-not $expectedHarnessPins.ContainsKey($name)) { $expectedHarnessPins[$name] = '' }
        if (-not $expectedHarnessAfterPins.ContainsKey($name)) { $expectedHarnessAfterPins[$name] = '' }
        if ($expectedHarnessPins[$name].Length -eq 64 -and $expectedHarnessAfterPins[$name].Length -eq 64 -and $expectedHarnessAfterPins[$name] -cne $expectedHarnessPins[$name]) {
            Fail "FreezeManifest harnessFilesAfter mismatch for $name"
        }
    }
    foreach ($name in $providedHarnessPins.Keys) {
        if ($expectedHarnessPins[$name].Length -ne 64 -or $providedHarnessPins[$name] -cne $expectedHarnessPins[$name]) {
            Fail "Expected harness pin $name disagrees with FreezeManifest"
        }
    }

    $abState = Get-PropertyState $manifest 'abPerformance'
    if (-not $abState.Exists -or $null -eq $abState.Value) {
        Fail 'FreezeManifest missing required abPerformance 31/9 toolchain record.'
    }
    else {
        $ab = $abState.Value
        $abScope = 'FreezeManifest abPerformance'
        Assert-ManifestIntValue $ab 'schemaVersion' 1 $abScope
        $completeState = Get-PropertyState $ab 'complete'
        if (-not $completeState.Exists -or $completeState.Value -isnot [bool] -or -not $completeState.Value) {
            Fail "$abScope.complete must be true"
        }
        $missingScriptsState = Get-PropertyState $ab 'missingScripts'
        if (-not $missingScriptsState.Exists -or $null -eq $missingScriptsState.Value -or @($missingScriptsState.Value).Count -ne 0) {
            Fail "$abScope.missingScripts must be an empty array"
        }

        $contractState = Get-PropertyState $ab 'contract'
        if (-not $contractState.Exists -or $null -eq $contractState.Value) {
            Fail "$abScope.contract missing"
        }
        else {
            $contract = $contractState.Value
            Assert-ManifestIntValue $contract 'samples' 31 "$abScope.contract"
            Assert-ManifestIntValue $contract 'warmups' 9 "$abScope.contract"
            $budgetState = Get-PropertyState $contract 'budget'
            if (-not $budgetState.Exists -or $null -eq $budgetState.Value) {
                Fail "$abScope.contract.budget missing"
            }
            else {
                Assert-ManifestIntValue $budgetState.Value 'timeoutMs' 120000 "$abScope.contract.budget"
                Assert-ManifestIntValue $budgetState.Value 'maxRuntimeMs' 1800000 "$abScope.contract.budget"
                Assert-ManifestIntValue $budgetState.Value 'processMemoryLimitMiB' 2048 "$abScope.contract.budget"
                Assert-ManifestIntValue $budgetState.Value 'jobMemoryLimitMiB' 4096 "$abScope.contract.budget"
            }
            Assert-ManifestIntValue $contract 'outerTimeoutSeconds' 1860 "$abScope.contract"
            Assert-ManifestIntValue $contract 'outerMemoryHeadroomMiB' 512 "$abScope.contract"
            $workloadState = Get-PropertyState $contract 'workloadOrder'
            Test-ManifestStringArrayEquals $(if ($workloadState.Exists) { $workloadState.Value } else { $null }) $WorkloadOrder "$abScope.contract.workloadOrder"
            $runState = Get-PropertyState $contract 'runOrder'
            Test-ManifestStringArrayEquals $(if ($runState.Exists) { $runState.Value } else { $null }) $ExpectedRunNames "$abScope.contract.runOrder"
        }

        $baselinesState = Get-PropertyState $ab 'baselines'
        if (-not $baselinesState.Exists -or $null -eq $baselinesState.Value) {
            Fail "$abScope.baselines missing"
        }
        else {
            $actualBaselineKeys = @($baselinesState.Value.PSObject.Properties | ForEach-Object { [string]$_.Name } | Sort-Object)
            $expectedBaselineKeys = @($BaselineOrder | Sort-Object)
            if (($actualBaselineKeys -join ',') -cne ($expectedBaselineKeys -join ',')) {
                Fail "$abScope.baselines keys mismatch: expected $($expectedBaselineKeys -join ', '), actual $($actualBaselineKeys -join ', ')"
            }
            foreach ($baseline in $BaselineOrder) {
                $baselineShaState = Get-PropertyState $baselinesState.Value $baseline
                $baselineSha = if ($baselineShaState.Exists) { Sha ([string]$baselineShaState.Value) } else { '' }
                if ($baselineSha.Length -ne 64) {
                    Fail "$abScope.baselines.$baseline missing or invalid"
                    $manifestBaselinePins[$baseline] = ''
                }
                else {
                    $manifestBaselinePins[$baseline] = $baselineSha
                }
            }
        }

        $expectedScriptKeys = @($abManifestScriptRecordNames.Keys | Sort-Object)
        $scriptsState = Get-PropertyState $ab 'scripts'
        if (-not $scriptsState.Exists -or $null -eq $scriptsState.Value) {
            Fail "$abScope.scripts missing"
        }
        else {
            $actualScriptKeys = @($scriptsState.Value.PSObject.Properties | ForEach-Object { [string]$_.Name } | Sort-Object)
            if (($actualScriptKeys -join ',') -cne ($expectedScriptKeys -join ',')) {
                Fail "$abScope.scripts keys mismatch: expected $($expectedScriptKeys -join ', '), actual $($actualScriptKeys -join ', ')"
            }
            foreach ($manifestKey in $abManifestScriptRecordNames.Keys) {
                $scriptShaState = Get-PropertyState $scriptsState.Value $manifestKey
                $scriptSha = if ($scriptShaState.Exists) { Sha ([string]$scriptShaState.Value) } else { '' }
                if ($scriptSha.Length -ne 64) {
                    Fail "$abScope.scripts.$manifestKey missing or invalid"
                    $manifestScriptPins[$manifestKey] = ''
                }
                else {
                    $manifestScriptPins[$manifestKey] = $scriptSha
                }
            }
        }

        $scriptsRecordState = Get-PropertyState $manifest 'scripts'
        $scriptsAfterRecordState = Get-PropertyState $manifest 'scriptsAfter'
        $manifestScriptsByName = Read-ManifestScriptRecordMap $(if ($scriptsRecordState.Exists) { $scriptsRecordState.Value } else { $null }) 'scripts'
        $manifestScriptsAfterByName = Read-ManifestScriptRecordMap $(if ($scriptsAfterRecordState.Exists) { $scriptsAfterRecordState.Value } else { $null }) 'scriptsAfter'
        foreach ($manifestKey in $abManifestScriptRecordNames.Keys) {
            $recordName = [string]$abManifestScriptRecordNames[$manifestKey]
            $expectedSha = if ($manifestScriptPins.ContainsKey($manifestKey)) { [string]$manifestScriptPins[$manifestKey] } else { '' }
            $beforeSha = if ($manifestScriptsByName.ContainsKey($recordName)) { [string]$manifestScriptsByName[$recordName] } else { '' }
            $afterSha = if ($manifestScriptsAfterByName.ContainsKey($recordName)) { [string]$manifestScriptsAfterByName[$recordName] } else { '' }
            if ($beforeSha.Length -ne 64) {
                Fail "FreezeManifest scripts missing required AB record $recordName"
            }
            if ($afterSha.Length -ne 64) {
                Fail "FreezeManifest scriptsAfter missing required AB record $recordName"
            }
            if ($expectedSha.Length -eq 64 -and $beforeSha.Length -eq 64 -and $beforeSha -cne $expectedSha) {
                Fail "FreezeManifest scripts record $recordName disagrees with abPerformance.scripts.$manifestKey"
            }
            if ($expectedSha.Length -eq 64 -and $afterSha.Length -eq 64 -and $afterSha -cne $expectedSha) {
                Fail "FreezeManifest scriptsAfter record $recordName disagrees with abPerformance.scripts.$manifestKey"
            }
            if ($beforeSha.Length -eq 64 -and $afterSha.Length -eq 64 -and $beforeSha -cne $afterSha) {
                Fail "FreezeManifest scripts/scriptsAfter differ for $recordName"
            }
        }

        foreach ($toolSpec in @(
            @{ ManifestKey = 'runnerTemplate'; Label = 'ab-runner-template.ps1'; Path = (Join-Path $scriptsDir 'ab-runner-template.ps1') },
            @{ ManifestKey = 'launcher'; Label = 'ab-launch-template.ps1'; Path = (Join-Path $scriptsDir 'ab-launch-template.ps1') },
            @{ ManifestKey = 'verifier'; Label = 'ab-verify-local.ps1'; Path = $verifierSelfPath },
            @{ ManifestKey = 'analyzer'; Label = 'ab-analyze.ps1'; Path = (Join-Path $scriptsDir 'ab-analyze.ps1') },
            @{ ManifestKey = 'thresholds'; Label = 'ab-thresholds.example.json'; Path = (Join-Path $scriptsDir 'ab-thresholds.example.json') },
            @{ ManifestKey = 'selftest'; Label = 'ab-selftest.ps1'; Path = (Join-Path $scriptsDir 'ab-selftest.ps1') }
        )) {
            $expectedSha = if ($manifestScriptPins.ContainsKey($toolSpec.ManifestKey)) { [string]$manifestScriptPins[$toolSpec.ManifestKey] } else { '' }
            if ($expectedSha.Length -ne 64) { continue }
            if (-not (Test-Path -LiteralPath $toolSpec.Path -PathType Leaf)) {
                Fail "FreezeManifest abPerformance.scripts.$($toolSpec.ManifestKey): local $($toolSpec.Label) is missing"
                continue
            }
            $actualSha = (Get-FileHash -LiteralPath $toolSpec.Path -Algorithm SHA256).Hash.ToUpperInvariant()
            if ($actualSha -cne $expectedSha) {
                Fail "FreezeManifest abPerformance.scripts.$($toolSpec.ManifestKey) disagrees with local $($toolSpec.Label)"
            }
            elseif ($toolSpec.ManifestKey -eq 'runnerTemplate') {
                $manifestTemplateVerified = $true
            }
        }
    }
}

if ($manifestPresent) {
    $candidateSha = if ($manifestCandidateSha.Length -eq 64) {
        $manifestCandidateSha
    }
    elseif ($explicitCandidateSha.Length -eq 64) {
        $explicitCandidateSha
    }
    else {
        ''
    }
}
else {
    if ($explicitCandidateSha.Length -ne 64) { throw 'ExpectedCandidate must be 64-hex (or supply -FreezeManifest).' }
    $candidateSha = $explicitCandidateSha
}

$baselineParameterNames = @{
    '1c3fd91' = 'Expected1c3fd91'
    d6 = 'ExpectedD6'
    '74' = 'Expected74'
    v040 = 'ExpectedV040'
}
$expectedBaselinePins = @{}
foreach ($baseline in $BaselineOrder) {
    $explicitSha = if ($explicitBaselinePins.ContainsKey($baseline)) { [string]$explicitBaselinePins[$baseline] } else { '' }
    $manifestSha = if ($manifestPresent -and $manifestBaselinePins.ContainsKey($baseline)) { [string]$manifestBaselinePins[$baseline] } else { '' }
    if ($manifestPresent) {
        if ($explicitSha.Length -eq 64 -and $manifestSha.Length -eq 64 -and $explicitSha -cne $manifestSha) {
            Fail "$($baselineParameterNames[$baseline]) disagrees with FreezeManifest abPerformance.baselines.$baseline"
        }
        $expectedBaselinePins[$baseline] = if ($manifestSha.Length -eq 64) {
            $manifestSha
        }
        elseif ($explicitSha.Length -eq 64) {
            $explicitSha
        }
        else {
            ''
        }
    }
    else {
        if ($explicitSha.Length -ne 64) {
            throw "$($baselineParameterNames[$baseline]) must be 64-hex (or supply -FreezeManifest)."
        }
        $expectedBaselinePins[$baseline] = $explicitSha
    }
}

if ($manifestPresent) {
    foreach ($name in $HarnessFileNames) {
        if (-not $expectedHarnessPins.ContainsKey($name)) { $expectedHarnessPins[$name] = '' }
        if (-not $expectedHarnessAfterPins.ContainsKey($name)) { $expectedHarnessAfterPins[$name] = '' }
    }
}
else {
    foreach ($name in $HarnessFileNames) {
        if (-not $providedHarnessPins.ContainsKey($name)) {
            throw "No FreezeManifest supplied; strong verification requires all four explicit -ExpectedHarness* pins (missing $name)."
        }
        $expectedHarnessPins[$name] = $providedHarnessPins[$name]
        $expectedHarnessAfterPins[$name] = $providedHarnessPins[$name]
    }
}

$manifestDerivedRunnerSha = ''
if ($manifestPresent -and $manifestTemplateVerified) {
    $manifestDerivedRunnerSha = Get-DerivedRunnerSha256 -TemplatePath (Join-Path $scriptsDir 'ab-runner-template.ps1') -TargetRoot $expectedRootFull -Candidate $candidateSha -BaselinePins $expectedBaselinePins -HarnessPins $expectedHarnessPins
}
if ($manifestPresent) {
    if ($explicitRunnerSha.Length -eq 64 -and $manifestDerivedRunnerSha.Length -eq 64 -and $explicitRunnerSha -cne $manifestDerivedRunnerSha) {
        Fail 'ExpectedRunnerSha256 disagrees with FreezeManifest template-derived runner SHA-256'
    }
    $expectedRunnerSha = if ($manifestDerivedRunnerSha.Length -eq 64) {
        $manifestDerivedRunnerSha
    }
    elseif ($explicitRunnerSha.Length -eq 64) {
        $explicitRunnerSha
    }
    else {
        ''
    }
}
else {
    if ($explicitRunnerSha.Length -ne 64) { throw 'ExpectedRunnerSha256 must be 64-hex (or supply -FreezeManifest).' }
    $expectedRunnerSha = $explicitRunnerSha
}

$manifestHelperSha = if ($manifestScriptPins.ContainsKey('processTreeJob')) { [string]$manifestScriptPins['processTreeJob'] } else { '' }
if ($manifestPresent) {
    if ($explicitHelperSha.Length -eq 64 -and $manifestHelperSha.Length -eq 64 -and $explicitHelperSha -cne $manifestHelperSha) {
        Fail 'ExpectedProcessTreeJobSha256 disagrees with FreezeManifest abPerformance.scripts.processTreeJob'
    }
    $expectedHelperSha = if ($manifestHelperSha.Length -eq 64) {
        $manifestHelperSha
    }
    elseif ($explicitHelperSha.Length -eq 64) {
        $explicitHelperSha
    }
    else {
        ''
    }
}
else {
    if ($explicitHelperSha.Length -ne 64) { throw 'ExpectedProcessTreeJobSha256 must be 64-hex (or supply -FreezeManifest).' }
    $expectedHelperSha = $explicitHelperSha
}

$manifestLauncherSha = if ($manifestScriptPins.ContainsKey('launcher')) { [string]$manifestScriptPins['launcher'] } else { '' }
if ($manifestPresent) {
    if ($explicitLauncherSha.Length -eq 64 -and $manifestLauncherSha.Length -eq 64 -and $explicitLauncherSha -cne $manifestLauncherSha) {
        Fail 'ExpectedLauncherSha256 disagrees with FreezeManifest abPerformance.scripts.launcher'
    }
    $expectedLauncherSha = if ($manifestLauncherSha.Length -eq 64) {
        $manifestLauncherSha
    }
    elseif ($explicitLauncherSha.Length -eq 64) {
        $explicitLauncherSha
    }
    else {
        ''
    }
}
else {
    if ($explicitLauncherSha.Length -ne 64) { throw 'ExpectedLauncherSha256 must be 64-hex (or supply -FreezeManifest).' }
    $expectedLauncherSha = $explicitLauncherSha
}

$runnerPath = Join-Path $rootFull 'runner.ps1'
$helperPath = Join-Path $rootFull 'process-tree-job.ps1'
$launcherPath = if (-not [string]::IsNullOrWhiteSpace($LauncherPath)) {
    Normalize-PathForCompare $LauncherPath
}
else {
    Normalize-PathForCompare (Join-Path $rootFull 'ab-launch-template.ps1')
}
if ($launcherPath.Length -eq 0) { throw "Invalid LauncherPath: $LauncherPath" }
$launcherDirectory = Normalize-PathForCompare ([IO.Path]::GetDirectoryName($launcherPath))
if (-not [string]::Equals($launcherDirectory, $rootFull, [StringComparison]::OrdinalIgnoreCase)) {
    Fail "Launcher must reside in Root: $launcherPath"
}

$expectedPaths = @{
    candidate = Join-Path $expectedRootFull 'bin\candidate.exe'
    '1c3fd91' = Join-Path $expectedRootFull 'bin\baseline-1c3fd91.exe'
    d6 = Join-Path $expectedRootFull 'bin\baseline-d6e723b.exe'
    '74' = Join-Path $expectedRootFull 'bin\baseline-74cf97b.exe'
    v040 = Join-Path $expectedRootFull 'bin\baseline-v040.exe'
}
$localPaths = @{
    candidate = Join-Path $rootFull 'bin\candidate.exe'
    '1c3fd91' = Join-Path $rootFull 'bin\baseline-1c3fd91.exe'
    d6 = Join-Path $rootFull 'bin\baseline-d6e723b.exe'
    '74' = Join-Path $rootFull 'bin\baseline-74cf97b.exe'
    v040 = Join-Path $rootFull 'bin\baseline-v040.exe'
}
$harnessLocalPaths = @{}
foreach ($name in $HarnessFileNames) {
    $harnessLocalPaths[$name] = Join-Path $rootFull ('harness\' + $name)
}

$pins = [System.Collections.Generic.List[object]]::new()
$pins.Add(@{ Name = 'candidate'; Path = $localPaths['candidate']; Expected = $candidateSha })
foreach ($baseline in $BaselineOrder) {
    $pins.Add(@{ Name = "baseline-$baseline"; Path = $localPaths[$baseline]; Expected = $expectedBaselinePins[$baseline] })
}
foreach ($name in $HarnessFileNames) {
    $pins.Add(@{ Name = "harness:$name"; Path = $harnessLocalPaths[$name]; Expected = $expectedHarnessPins[$name] })
}
$pins.Add(@{ Name = 'runner.ps1'; Path = $runnerPath; Expected = $expectedRunnerSha })
$pins.Add(@{ Name = 'process-tree-job.ps1'; Path = $helperPath; Expected = $expectedHelperSha })
$pins.Add(@{ Name = 'ab-launch-template.ps1'; Path = $launcherPath; Expected = $expectedLauncherSha })

$actualPinHashes = @{}
$fileSizes = @{}
foreach ($pin in $pins) {
    if (-not (Test-Path -LiteralPath $pin.Path -PathType Leaf)) {
        Fail "Pinned file missing ($($pin.Name)): $($pin.Path)"
        continue
    }
    $item = Get-Item -LiteralPath $pin.Path
    if ($item.Length -le 0) {
        Fail "Pinned file is empty ($($pin.Name)): $($pin.Path)"
        continue
    }
    $actual = (Get-FileHash -LiteralPath $pin.Path -Algorithm SHA256).Hash.ToUpperInvariant()
    $actualPinHashes[$pin.Name] = $actual
    $fileSizes[$pin.Name] = [int64]$item.Length
    if ($actual -cne $pin.Expected) {
        Fail "SHA-256 mismatch for $($pin.Name): expected $($pin.Expected), actual $actual"
    }
}

$trustedStopwatchFrequencyHz = [int64][Diagnostics.Stopwatch]::Frequency
if ($trustedStopwatchFrequencyHz -le 0) {
    Fail "Trusted host Stopwatch.Frequency is not positive: $trustedStopwatchFrequencyHz"
}
$expectedHarnessIdentity = $null
$pinnedHarnessDllPath = $harnessLocalPaths['tscs-harness.dll']
if (Test-Path -LiteralPath $pinnedHarnessDllPath -PathType Leaf) {
    try {
        $expectedHarnessIdentity = Get-PinnedHarnessIdentity $pinnedHarnessDllPath
    }
    catch {
        Fail "Unable to derive Harness identity from pinned DLL metadata: $($_.Exception.Message)"
    }
}

Assert-PowerShellSyntax 'runner.ps1' $runnerPath
Assert-PowerShellSyntax 'process-tree-job.ps1' $helperPath
Assert-PowerShellSyntax 'ab-launch-template.ps1' $launcherPath

if (Test-Path -LiteralPath $runnerPath -PathType Leaf) {
    $runnerText = Get-Content -Raw -LiteralPath $runnerPath -Encoding UTF8
    if ($runnerText -match '__[A-Z0-9_]+__') { Fail 'runner.ps1 still contains placeholder tokens' }
    $embeddedRootPattern = '(?m)^\s*\[string\]\$Root\s*=\s*''([^'']*)''\s*,?\s*$'
    $match = [regex]::Match($runnerText, $embeddedRootPattern)
    if (-not $match.Success) {
        Fail 'runner.ps1 does not declare a single-quoted default Root parameter'
    }
    else {
        $embeddedRoot = Normalize-PathForCompare $match.Groups[1].Value
        if ($embeddedRoot.Length -eq 0 -or -not [string]::Equals($embeddedRoot, $expectedRootFull, [StringComparison]::OrdinalIgnoreCase)) {
            Fail "runner.ps1 embedded Root '$($match.Groups[1].Value)' does not match '$expectedRootFull'"
        }
    }
    if ($runnerText -notmatch '\$requiredSamples\s*=\s*31\b' -or $runnerText -notmatch '\$requiredWarmups\s*=\s*9\b') {
        Fail 'runner.ps1 does not fix samples=31/warmups=9'
    }
    $warmupArgumentLiteral = "'--warmups', [string]" + '$' + 'requiredWarmups'
    $sampleArgumentLiteral = "'--samples', [string]" + '$' + 'requiredSamples'
    if ($runnerText -match "'--samples',\s*'15'" -or $runnerText -match "'--warmups',\s*'7'" -or $runnerText.IndexOf($warmupArgumentLiteral, [StringComparison]::Ordinal) -lt 0 -or $runnerText.IndexOf($sampleArgumentLiteral, [StringComparison]::Ordinal) -lt 0) {
        Fail 'runner.ps1 still carries old 15/7 Harness arguments'
    }
    if ($runnerText.IndexOf("'^(version|medium|declarations|huge-file)$'", [StringComparison]::Ordinal) -lt 0) {
        Fail 'runner.ps1 workload filter is missing or reordered'
    }
    $searchOffset = 0
    foreach ($runName in $ExpectedRunNames) {
        $token = "'" + $runName + "'"
        $foundAt = $runnerText.IndexOf($token, $searchOffset, [StringComparison]::Ordinal)
        if ($foundAt -lt 0) {
            Fail "runner.ps1 run order is missing '$runName'"
            break
        }
        $searchOffset = $foundAt + $token.Length
    }
    foreach ($needle in @('Invoke-HiddenProcess @invokeParameters', "Write-Status 'complete'", "Assert-NoResidual 'start'", "Assert-NoResidual 'final'")) {
        if ($runnerText.IndexOf($needle, [StringComparison]::Ordinal) -lt 0) {
            Fail "runner.ps1 missing required fragment: $needle"
        }
    }
    foreach ($embeddedPin in @(
        @('expectedCandidate', $candidateSha),
        @('expectedBaselineD6', $expectedBaselinePins['d6']),
        @('expectedBaseline74', $expectedBaselinePins['74']),
        @('expectedBaselineV040', $expectedBaselinePins['v040']),
        @('expectedBaseline1c3fd91', $expectedBaselinePins['1c3fd91']),
        @('expectedHarness', $expectedHarnessPins['tscs-harness.exe']),
        @('expectedHarnessDll', $expectedHarnessPins['tscs-harness.dll']),
        @('expectedHarnessDeps', $expectedHarnessPins['tscs-harness.deps.json']),
        @('expectedHarnessRuntimeConfig', $expectedHarnessPins['tscs-harness.runtimeconfig.json'])
    )) {
        $pinNeedle = '$' + $embeddedPin[0] + " = '" + $embeddedPin[1] + "'"
        if ($runnerText.IndexOf($pinNeedle, [StringComparison]::Ordinal) -lt 0) {
            Fail "runner.ps1 embedded pin $($embeddedPin[0]) does not match the expected SHA-256"
        }
    }
}

if (Test-Path -LiteralPath $helperPath -PathType Leaf) {
    $helperText = Get-Content -Raw -LiteralPath $helperPath -Encoding UTF8
    if ($helperText -notmatch 'CreateNoWindow\s*=\s*\$true') { Fail 'process-tree-job.ps1 lacks CreateNoWindow = $true' }
    if ($helperText -notmatch 'TerminateJobObject' -or $helperText -notmatch 'function\s+Stop-ProcessTreeBounded' -or $helperText -notmatch 'function\s+Invoke-HiddenProcess') {
        Fail 'process-tree-job.ps1 lacks the required whole-tree Job cleanup implementation'
    }
}

if (Test-Path -LiteralPath $launcherPath -PathType Leaf) {
    $launcherText = Get-Content -Raw -LiteralPath $launcherPath -Encoding UTF8
    foreach ($needle in @('UseShellExecute = $false', 'CreateNoWindow = $true', 'ProcessStartInfo', 'Stop-ProcessTreeBounded', 'ExpectedRunnerSha256', 'ExpectedProcessTreeJobSha256')) {
        if ($launcherText.IndexOf($needle, [StringComparison]::Ordinal) -lt 0) {
            Fail "launcher missing required fragment: $needle"
        }
    }
    if ($launcherText -match 'Win32_Process.*Create' -or $launcherText -match 'taskkill(\.exe)?') {
        Fail 'launcher still uses WMI startup or taskkill instead of hidden ProcessStartInfo/process-tree-job.ps1'
    }
}

$statusPath = Join-Path $rootFull 'status.json'
$statusPid = $null
$statusRunElapsed = @{}
$statusRunHarnessSnapshots = [System.Collections.Generic.List[object]]::new()
$status = Read-JsonDocument $statusPath 'status.json'
if ($null -ne $status) {
    $stateState = Get-PropertyState $status 'state'
    if (-not $stateState.Exists -or [string]$stateState.Value -cne 'complete') { Fail "status.state=$($stateState.Value), expected complete" }
    $schemaState = Get-PropertyState $status 'schemaVersion'
    $schemaNumber = if ($schemaState.Exists) { Get-StrictInteger $schemaState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $schemaNumber.Ok -or $schemaNumber.Value -ne 3) { Fail "status.schemaVersion=$($schemaState.Value), expected 3" }
    $errorState = Get-PropertyState $status 'error'
    if ($errorState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$errorState.Value)) { Fail "status.error=$($errorState.Value)" }

    $statusRootState = Get-PropertyState $status 'root'
    $statusRoot = if ($statusRootState.Exists) { Normalize-PathForCompare ([string]$statusRootState.Value) } else { '' }
    if ($statusRoot.Length -eq 0 -or -not [string]::Equals($statusRoot, $expectedRootFull, [StringComparison]::OrdinalIgnoreCase)) {
        Fail "status.root mismatch: expected $expectedRootFull, actual $($statusRootState.Value)"
    }
    $pidState = Get-PropertyState $status 'pid'
    $statusPid = if ($pidState.Exists) { Get-PositiveIntOrNull $pidState.Value } else { $null }
    if ($null -eq $statusPid) { Fail "status.pid invalid: $($pidState.Value)" }

    $statusHashSpecs = @(
        @('candidateSha256', $candidateSha),
        @('baseline1c3fd91Sha256', $expectedBaselinePins['1c3fd91']),
        @('baselineD6Sha256', $expectedBaselinePins['d6']),
        @('baseline74Sha256', $expectedBaselinePins['74']),
        @('baselineV040Sha256', $expectedBaselinePins['v040']),
        @('harnessSha256', $expectedHarnessPins['tscs-harness.exe']),
        @('harnessDllSha256', $expectedHarnessPins['tscs-harness.dll']),
        @('harnessDepsSha256', $expectedHarnessPins['tscs-harness.deps.json']),
        @('harnessRuntimeConfigSha256', $expectedHarnessPins['tscs-harness.runtimeconfig.json']),
        @('runnerSha256', $expectedRunnerSha),
        @('processTreeJobSha256', $expectedHelperSha)
    )
    foreach ($hashSpec in $statusHashSpecs) {
        $hashState = Get-PropertyState $status $hashSpec[0]
        $actualHash = if ($hashState.Exists) { Sha ([string]$hashState.Value) } else { '' }
        if ($actualHash -cne $hashSpec[1]) { Fail "status.$($hashSpec[0]) mismatch" }
    }

    $statusIntSpecs = @(
        @('samples', [int64]$RequiredSamples),
        @('warmups', [int64]$RequiredWarmups),
        @('harnessSchemaVersion', [int64]$RequiredHarnessSchemaVersion),
        @('timingProtocolVersion', [int64]$RequiredTimingProtocolVersion),
        @('timeoutMs', $ExpectedTimeoutMs),
        @('maxRuntimeMs', $ExpectedMaxRuntimeMs),
        @('processMemoryLimitBytes', $ExpectedProcessMemoryLimitBytes),
        @('jobMemoryLimitBytes', $ExpectedJobMemoryLimitBytes),
        @('outerTimeoutSeconds', $ExpectedOuterTimeoutSeconds),
        @('outerProcessMemoryLimitBytes', $ExpectedOuterProcessMemoryLimitBytes),
        @('outerJobMemoryLimitBytes', $ExpectedOuterJobMemoryLimitBytes)
    )
    foreach ($spec in $statusIntSpecs) {
        $state = Get-PropertyState $status $spec[0]
        $number = if ($state.Exists) { Get-StrictInteger $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $number.Ok -or $number.Value -ne $spec[1]) { Fail "status.$($spec[0]) must be $($spec[1])" }
    }

    $loadState = Get-PropertyState $status 'startLoadPercent'
    $loadNumber = if ($loadState.Exists) { Get-FiniteNumber $loadState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
    if (-not $loadNumber.Ok -or $loadNumber.Value -lt 0.0 -or $loadNumber.Value -gt 20.0) { Fail "status.startLoadPercent invalid: $($loadState.Value)" }
    foreach ($timeField in @('startedAt', 'completedAt')) {
        $timeState = Get-PropertyState $status $timeField
        $parsedTime = [DateTimeOffset]::MinValue
        if (-not $timeState.Exists -or -not [DateTimeOffset]::TryParse([string]$timeState.Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsedTime)) {
            Fail "status.$timeField missing or invalid"
        }
    }

    $workloadOrderState = Get-PropertyState $status 'workloadOrder'
    $statusWorkloadOrder = if ($workloadOrderState.Exists) { @($workloadOrderState.Value) } else { @() }
    if (($statusWorkloadOrder | ForEach-Object { [string]$_ }) -join ',' -cne ($WorkloadOrder -join ',')) {
        Fail "status.workloadOrder mismatch: $($statusWorkloadOrder -join ',')"
    }
    $runOrderState = Get-PropertyState $status 'runOrder'
    $statusRunOrder = if ($runOrderState.Exists) { @($runOrderState.Value) } else { @() }
    if (($statusRunOrder | ForEach-Object { [string]$_ }) -join ',' -cne ($ExpectedRunNames -join ',')) {
        Fail "status.runOrder mismatch: $($statusRunOrder -join ',')"
    }
    $noiseOrderState = Get-PropertyState $status 'noiseGroupOrder'
    $statusNoiseOrder = if ($noiseOrderState.Exists) { @($noiseOrderState.Value) } else { @() }
    if (($statusNoiseOrder | ForEach-Object { [string]$_ }) -join ',' -cne ($WorkloadOrder -join ',')) {
        Fail "status.noiseGroupOrder mismatch: $($statusNoiseOrder -join ',')"
    }

    $runsState = Get-PropertyState $status 'runs'
    $statusRuns = if ($runsState.Exists -and $null -ne $runsState.Value) { @($runsState.Value) } else { @() }
    if ($statusRuns.Count -ne $ExpectedRunNames.Count) {
        Fail "status.runs count=$($statusRuns.Count), expected $($ExpectedRunNames.Count)"
    }
    else {
        for ($index = 0; $index -lt $ExpectedRunNames.Count; $index++) {
            $run = $statusRuns[$index]
            $scope = "status.runs[$index]"
            if ($null -eq $run) { Fail "$scope is null"; continue }
            $nameState = Get-PropertyState $run 'name'
            if (-not $nameState.Exists -or [string]$nameState.Value -cne $ExpectedRunNames[$index]) { Fail "$scope.name mismatch" }
            $exitState = Get-PropertyState $run 'exitCode'
            $exitNumber = if ($exitState.Exists) { Get-StrictInteger $exitState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]1 } }
            if (-not $exitNumber.Ok -or $exitNumber.Value -ne 0) { Fail "$scope.exitCode must be 0" }
            foreach ($flag in @('timedOut', 'memoryLimitExceeded')) {
                $flagState = Get-PropertyState $run $flag
                if (-not $flagState.Exists -or $flagState.Value -isnot [bool] -or $flagState.Value) { Fail "$scope.$flag must be false" }
            }
            $elapsedState = Get-PropertyState $run 'elapsedMs'
            $elapsedNumber = if ($elapsedState.Exists) { Get-FiniteNumber $elapsedState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
            if (-not $elapsedNumber.Ok -or $elapsedNumber.Value -lt 0.0) { Fail "$scope.elapsedMs invalid" }
            elseif ($nameState.Exists) { $statusRunElapsed[[string]$nameState.Value] = $elapsedNumber.Value }
            $summaryStatusState = Get-PropertyState $run 'summaryStatus'
            if (-not $summaryStatusState.Exists -or [string]$summaryStatusState.Value -cne 'pass') { Fail "$scope.summaryStatus must be pass" }
            foreach ($pair in @(
                @('samples', $RequiredSamples), @('warmups', $RequiredWarmups),
                @('harnessSchemaVersion', $RequiredHarnessSchemaVersion), @('timingProtocolVersion', $RequiredTimingProtocolVersion),
                @('workloadRawSamplesVersion', $RequiredSamples), @('workloadRawSamplesMedium', $RequiredSamples),
                @('workloadRawSamplesDeclarations', $RequiredSamples), @('workloadRawSamplesHugeFile', $RequiredSamples),
                @('workloadWarmupSamplesVersion', $RequiredWarmups), @('workloadWarmupSamplesMedium', $RequiredWarmups),
                @('workloadWarmupSamplesDeclarations', $RequiredWarmups), @('workloadWarmupSamplesHugeFile', $RequiredWarmups),
                @('noiseRawSamplesVersion', $RequiredSamples), @('noiseRawSamplesMedium', $RequiredSamples),
                @('noiseRawSamplesDeclarations', $RequiredSamples), @('noiseRawSamplesHugeFile', $RequiredSamples),
                @('noiseWarmupSamplesVersion', $RequiredWarmups), @('noiseWarmupSamplesMedium', $RequiredWarmups),
                @('noiseWarmupSamplesDeclarations', $RequiredWarmups), @('noiseWarmupSamplesHugeFile', $RequiredWarmups)
            )) {
                $fieldState = Get-PropertyState $run $pair[0]
                $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
                if (-not $fieldNumber.Ok -or $fieldNumber.Value -ne $pair[1]) { Fail "$scope.$($pair[0]) must be $($pair[1])" }
            }
            $mvidState = Get-PropertyState $run 'harnessAssemblyMvid'
            $mvid = if ($mvidState.Exists) { [string]$mvidState.Value } else { '' }
            $parsedRunMvid = [Guid]::Empty
            if ([string]::IsNullOrWhiteSpace($mvid) -or -not [Guid]::TryParse($mvid, [ref]$parsedRunMvid)) { Fail "$scope.harnessAssemblyMvid missing or invalid" }
            foreach ($textField in @('harnessSourceCommit', 'harnessInformationalVersion', 'harnessAssemblyVersion')) {
                $textState = Get-PropertyState $run $textField
                if (-not $textState.Exists -or [string]::IsNullOrWhiteSpace([string]$textState.Value)) { Fail "$scope.$textField missing" }
            }
            $runFrequencyState = Get-PropertyState $run 'stopwatchFrequencyHz'
            $runFrequency = if ($runFrequencyState.Exists) { Get-StrictInteger $runFrequencyState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
            if (-not $runFrequency.Ok -or $runFrequency.Value -le 0) { Fail "$scope.stopwatchFrequencyHz invalid" }
            $runSourceState = Get-PropertyState $run 'harnessSourceCommit'
            $runInfoState = Get-PropertyState $run 'harnessInformationalVersion'
            $runVersionState = Get-PropertyState $run 'harnessAssemblyVersion'
            if ($null -ne $expectedHarnessIdentity) {
                $expectedMvid = [Guid]::Parse([string]$expectedHarnessIdentity.AssemblyMvid)
                if ($parsedRunMvid -ne [Guid]::Empty -and $parsedRunMvid -ne $expectedMvid) { Fail "$scope.harnessAssemblyMvid differs from pinned DLL metadata" }
                if ($runVersionState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runVersionState.Value) -and [string]$runVersionState.Value -cne [string]$expectedHarnessIdentity.AssemblyVersion) { Fail "$scope.harnessAssemblyVersion differs from pinned DLL metadata" }
                if ($runSourceState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runSourceState.Value) -and [string]$runSourceState.Value -cne [string]$expectedHarnessIdentity.SourceCommit) { Fail "$scope.harnessSourceCommit differs from pinned DLL metadata" }
                if ($runInfoState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runInfoState.Value) -and [string]$runInfoState.Value -cne [string]$expectedHarnessIdentity.InformationalVersion) { Fail "$scope.harnessInformationalVersion differs from pinned DLL metadata" }
                if ($runFrequency.Ok -and $runFrequency.Value -gt 0 -and $runFrequency.Value -ne $trustedStopwatchFrequencyHz) { Fail "$scope.stopwatchFrequencyHz differs from trusted host Stopwatch.Frequency" }
            }
            if ($mvidState.Exists -and -not [string]::IsNullOrWhiteSpace($mvid) -and $runSourceState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runSourceState.Value) -and $runInfoState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runInfoState.Value) -and $runVersionState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$runVersionState.Value) -and $runFrequency.Ok -and $runFrequency.Value -gt 0) {
                $statusRunHarnessSnapshots.Add([pscustomobject]@{
                    HarnessAssemblyMvid = $mvid
                    HarnessSourceCommit = [string]$runSourceState.Value
                    HarnessInformationalVersion = [string]$runInfoState.Value
                    HarnessAssemblyVersion = [string]$runVersionState.Value
                    StopwatchFrequencyHz = [int64]$runFrequency.Value
                })
            }
        }
        if ($statusRunHarnessSnapshots.Count -eq 8) {
            foreach ($field in @('HarnessAssemblyMvid', 'HarnessSourceCommit', 'HarnessInformationalVersion', 'HarnessAssemblyVersion', 'StopwatchFrequencyHz')) {
                $values = @($statusRunHarnessSnapshots | ForEach-Object { [string]$_.$field } | Sort-Object -Unique)
                if ($values.Count -ne 1) { Fail "status.runs Harness identity $field inconsistent: $($values -join ', ')" }
            }
        }
    }
}

$pidRecordPath = Join-Path $rootFull 'runner.pid'
$launcherPid = $null
$pidRecord = Read-JsonDocument $pidRecordPath 'runner.pid'
if ($null -ne $pidRecord) {
    $processIdState = Get-PropertyState $pidRecord 'ProcessId'
    $launcherPid = if ($processIdState.Exists) { Get-PositiveIntOrNull $processIdState.Value } else { $null }
    if ($null -eq $launcherPid) { Fail 'runner.pid ProcessId missing or invalid' }
    $pidAliasState = Get-PropertyState $pidRecord 'pid'
    if ($pidAliasState.Exists) {
        $pidAlias = Get-PositiveIntOrNull $pidAliasState.Value
        if ($null -eq $pidAlias -or ($null -ne $launcherPid -and $pidAlias -ne $launcherPid)) { Fail 'runner.pid pid disagrees with ProcessId' }
    }
    $returnState = Get-PropertyState $pidRecord 'ReturnValue'
    if ($returnState.Exists) {
        $returnNumber = Get-StrictInteger $returnState.Value
        if (-not $returnNumber.Ok -or $returnNumber.Value -ne 0) { Fail 'runner.pid ReturnValue must be 0' }
    }
    foreach ($hashSpec in @(
        @('runnerSha256', $expectedRunnerSha),
        @('processTreeJobSha256', $expectedHelperSha),
        @('launcherSha256', $expectedLauncherSha)
    )) {
        $state = Get-PropertyState $pidRecord $hashSpec[0]
        $actual = if ($state.Exists) { Sha ([string]$state.Value) } else { '' }
        if ($actual -cne $hashSpec[1]) { Fail "runner.pid.$($hashSpec[0]) mismatch" }
    }
    foreach ($flag in @('createNoWindow', 'detached')) {
        $state = Get-PropertyState $pidRecord $flag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or -not $state.Value) { Fail "runner.pid.$flag must be true" }
    }
    $recordedLauncherState = Get-PropertyState $pidRecord 'launcherPath'
    $recordedLauncher = if ($recordedLauncherState.Exists) { Normalize-PathForCompare ([string]$recordedLauncherState.Value) } else { '' }
    $expectedLauncherRemote = Normalize-PathForCompare (Join-Path $expectedRootFull ([IO.Path]::GetFileName($launcherPath)))
    if ($recordedLauncher.Length -eq 0 -or -not [string]::Equals($recordedLauncher, $expectedLauncherRemote, [StringComparison]::OrdinalIgnoreCase)) {
        Fail "runner.pid.launcherPath mismatch: expected $expectedLauncherRemote, actual $($recordedLauncherState.Value)"
    }
    if ($null -ne $statusPid -and $null -ne $launcherPid -and $launcherPid -ne $statusPid) {
        Fail "runner.pid ProcessId=$launcherPid differs from status.pid=$statusPid"
    }
}

$logPath = Join-Path $rootFull 'run.log'
if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
    Fail "run.log missing: $logPath"
}
else {
    $logText = Get-Content -Raw -LiteralPath $logPath -Encoding UTF8
    if ([string]::IsNullOrWhiteSpace($logText)) {
        Fail 'run.log is empty'
    }
    else {
        foreach ($forbidden in @('Harness failed:', 'Invoke-HiddenProcess failed:', 'Unhandled exception', 'Unhandled Exception')) {
            if ($logText.IndexOf($forbidden, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                Fail "run.log contains failure marker: $forbidden"
            }
        }
        $runLinePattern = '(?m)^\[(?<name>[^\]]+)\] exitCode=(?<exit>-?\d+) timedOut=(?<timedOut>True|False) memoryLimitExceeded=(?<mem>True|False) elapsedMs=(?<elapsed>[0-9]+(?:\.[0-9]+)?)\s*$'
        $matches = [regex]::Matches($logText, $runLinePattern)
        if ($matches.Count -ne $ExpectedRunNames.Count) {
            Fail "run.log harness completion count=$($matches.Count), expected $($ExpectedRunNames.Count)"
        }
        else {
            for ($index = 0; $index -lt $ExpectedRunNames.Count; $index++) {
                $match = $matches[$index]
                $name = $match.Groups['name'].Value
                if ($name -cne $ExpectedRunNames[$index]) { Fail ('run.log completion order mismatch at index {0}: {1}' -f $index, $name) }
                if ($match.Groups['exit'].Value -ne '0') { Fail "run.log [$name] exitCode is not 0" }
                if ($match.Groups['timedOut'].Value -ne 'False') { Fail "run.log [$name] timedOut is not False" }
                if ($match.Groups['mem'].Value -ne 'False') { Fail "run.log [$name] memoryLimitExceeded is not False" }
                $loggedElapsed = 0.0
                if ([double]::TryParse($match.Groups['elapsed'].Value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$loggedElapsed)) {
                    if ($statusRunElapsed.ContainsKey($name) -and -not (Test-NumbersClose $loggedElapsed $statusRunElapsed[$name] 0.01 1e-6)) {
                        Fail "run.log [$name] elapsedMs disagrees with status.runs"
                    }
                }
                else {
                    Fail "run.log [$name] elapsedMs is not numeric"
                }
            }
        }
    }
}

$machineSnapshots = [System.Collections.Generic.List[object]]::new()
$harnessSnapshots = [System.Collections.Generic.List[object]]::new()
$summaryRecords = @{}
$payloadDigestBySha = @{}

function Validate-SummaryDocument {
    param(
        [string]$GroupName,
        [string]$Baseline,
        [string]$Direction,
        [object]$Summary
    )
    $scope = "$GroupName summary"
    if ($null -eq $Summary) { Fail "$scope is null"; return }

    $statusState = Get-PropertyState $Summary 'Status'
    if (-not $statusState.Exists -or [string]$statusState.Value -cne 'pass') { Fail "$scope Status must be pass" }
    $passedState = Get-PropertyState $Summary 'Passed'
    if (-not $passedState.Exists -or $passedState.Value -isnot [bool] -or -not $passedState.Value) { Fail "$scope Passed must be true" }
    $failureState = Get-PropertyState $Summary 'Failure'
    if ($failureState.Exists -and $null -ne $failureState.Value -and -not [string]::IsNullOrWhiteSpace([string]$failureState.Value)) {
        Fail "$scope Failure is non-empty: $($failureState.Value)"
    }
    foreach ($flag in @('TimedOut', 'RuntimeBudgetExceeded', 'MemoryLimitExceeded', 'ServerGc', 'CandidateUsesDotnet')) {
        $state = Get-PropertyState $Summary $flag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or $state.Value) { Fail "$scope $flag must be false" }
    }
    foreach ($flag in @('OraclePayloadUnchangedDuringRun', 'CandidatePayloadUnchangedDuringRun')) {
        $state = Get-PropertyState $Summary $flag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or -not $state.Value) { Fail "$scope $flag must be true" }
    }

    $samplesState = Get-PropertyState $Summary 'Samples'
    $samplesNumber = if ($samplesState.Exists) { Get-StrictInteger $samplesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $RequiredSamples) { Fail "$scope Samples must be $RequiredSamples" }
    $warmupsState = Get-PropertyState $Summary 'Warmups'
    $warmupsNumber = if ($warmupsState.Exists) { Get-StrictInteger $warmupsState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $warmupsNumber.Ok -or $warmupsNumber.Value -ne $RequiredWarmups) { Fail "$scope Warmups must be $RequiredWarmups" }
    foreach ($spec in @(
        @('TimeoutMs', $ExpectedTimeoutMs),
        @('MaxRuntimeMs', $ExpectedMaxRuntimeMs),
        @('ProcessMemoryLimitBytes', $ExpectedProcessMemoryLimitBytes),
        @('JobMemoryLimitBytes', $ExpectedJobMemoryLimitBytes)
    )) {
        $state = Get-PropertyState $Summary $spec[0]
        $number = if ($state.Exists) { Get-StrictInteger $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $number.Ok -or $number.Value -ne $spec[1]) { Fail "$scope $($spec[0]) must be $($spec[1])" }
    }

    $timestampState = Get-PropertyState $Summary 'TimestampUtc'
    $parsedTimestamp = [DateTimeOffset]::MinValue
    if (-not $timestampState.Exists -or -not [DateTimeOffset]::TryParse([string]$timestampState.Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsedTimestamp)) {
        Fail "$scope TimestampUtc missing or invalid"
    }

    $schemaState = Get-PropertyState $Summary 'HarnessSchemaVersion'
    $schemaNumber = if ($schemaState.Exists) { Get-StrictInteger $schemaState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $schemaNumber.Ok -or $schemaNumber.Value -ne $RequiredHarnessSchemaVersion) {
        Fail "$scope.HarnessSchemaVersion=$($schemaState.Value), expected $RequiredHarnessSchemaVersion (legacy v1 summary is unsupported for raw/CI verification)"
    }
    $timingState = Get-PropertyState $Summary 'TimingProtocolVersion'
    $timingNumber = if ($timingState.Exists) { Get-StrictInteger $timingState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $timingNumber.Ok -or $timingNumber.Value -ne $RequiredTimingProtocolVersion) {
        Fail "$scope.TimingProtocolVersion=$($timingState.Value), expected $RequiredTimingProtocolVersion"
    }
    $harnessIdentity = @{}
    foreach ($spec in @(
        @('HarnessExecutableSha256', 'tscs-harness.exe'),
        @('HarnessDllSha256', 'tscs-harness.dll'),
        @('HarnessDepsSha256', 'tscs-harness.deps.json'),
        @('HarnessRuntimeConfigSha256', 'tscs-harness.runtimeconfig.json')
    )) {
        $shaState = Get-PropertyState $Summary $spec[0]
        $reportedSha = if ($shaState.Exists) { Sha ([string]$shaState.Value) } else { '' }
        $expectedSha = if ($expectedHarnessPins.ContainsKey($spec[1])) { [string]$expectedHarnessPins[$spec[1]] } else { '' }
        if ($reportedSha.Length -ne 64) { Fail "$scope.$($spec[0]) missing or invalid" }
        elseif ($expectedSha.Length -eq 64 -and $reportedSha -cne $expectedSha) { Fail "$scope.$($spec[0]) disagrees with pinned harness file $($spec[1])" }
        $items = @($spec[0].Split('Sha256'))
        $bytesField = $items[0] + 'Bytes'
        $bytesState = Get-PropertyState $Summary $bytesField
        $bytesNumber = if ($bytesState.Exists) { Get-StrictInteger $bytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        $expectedSize = if ($fileSizes.ContainsKey('harness:' + $spec[1])) { [int64]$fileSizes['harness:' + $spec[1]] } else { [int64]-1 }
        if (-not $bytesNumber.Ok -or $bytesNumber.Value -ne $expectedSize) { Fail "$scope.$bytesField mismatch" }
        $harnessIdentity[$spec[1]] = $reportedSha
    }
    $mvidState = Get-PropertyState $Summary 'HarnessAssemblyMvid'
    $mvid = if ($mvidState.Exists) { [string]$mvidState.Value } else { '' }
    $parsedMvid = [Guid]::Empty
    if ([string]::IsNullOrWhiteSpace($mvid) -or -not [Guid]::TryParse($mvid, [ref]$parsedMvid)) { Fail "$scope.HarnessAssemblyMvid missing or invalid" }
    foreach ($textField in @('HarnessSourceCommit', 'HarnessInformationalVersion', 'HarnessAssemblyVersion')) {
        $textState = Get-PropertyState $Summary $textField
        if (-not $textState.Exists -or [string]::IsNullOrWhiteSpace([string]$textState.Value)) { Fail "$scope.$textField missing" }
    }
    $frequencyState = Get-PropertyState $Summary 'StopwatchFrequencyHz'
    $frequencyNumber = if ($frequencyState.Exists) { Get-StrictInteger $frequencyState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $frequencyNumber.Ok -or $frequencyNumber.Value -le 0) { Fail "$scope.StopwatchFrequencyHz missing or invalid" }
    $unchangedState = Get-PropertyState $Summary 'HarnessIdentityUnchangedDuringRun'
    if (-not $unchangedState.Exists -or $unchangedState.Value -isnot [bool] -or -not $unchangedState.Value) { Fail "$scope.HarnessIdentityUnchangedDuringRun must be true" }
    $harnessSnapshots.Add([pscustomobject]@{
        Group = $GroupName
        HarnessSchemaVersion = if ($schemaNumber.Ok) { [int64]$schemaNumber.Value } else { [int64]0 }
        TimingProtocolVersion = if ($timingNumber.Ok) { [int64]$timingNumber.Value } else { [int64]0 }
        ExecutableSha256 = if ($harnessIdentity.ContainsKey('tscs-harness.exe')) { [string]$harnessIdentity['tscs-harness.exe'] } else { '' }
        DllSha256 = if ($harnessIdentity.ContainsKey('tscs-harness.dll')) { [string]$harnessIdentity['tscs-harness.dll'] } else { '' }
        DepsSha256 = if ($harnessIdentity.ContainsKey('tscs-harness.deps.json')) { [string]$harnessIdentity['tscs-harness.deps.json'] } else { '' }
        RuntimeConfigSha256 = if ($harnessIdentity.ContainsKey('tscs-harness.runtimeconfig.json')) { [string]$harnessIdentity['tscs-harness.runtimeconfig.json'] } else { '' }
        AssemblyMvid = $mvid
        SourceCommit = if ((Get-PropertyState $Summary 'HarnessSourceCommit').Exists) { [string]$Summary.HarnessSourceCommit } else { '' }
        InformationalVersion = if ((Get-PropertyState $Summary 'HarnessInformationalVersion').Exists) { [string]$Summary.HarnessInformationalVersion } else { '' }
        AssemblyVersion = if ((Get-PropertyState $Summary 'HarnessAssemblyVersion').Exists) { [string]$Summary.HarnessAssemblyVersion } else { '' }
        StopwatchFrequencyHz = if ($frequencyNumber.Ok) { [int64]$frequencyNumber.Value } else { [int64]0 }
    })
    if ($null -ne $expectedHarnessIdentity) {
        $expectedMvid = [Guid]::Parse([string]$expectedHarnessIdentity.AssemblyMvid)
        if ($parsedMvid -ne [Guid]::Empty -and $parsedMvid -ne $expectedMvid) {
            Fail "$scope HarnessAssemblyMvid '$mvid' differs from pinned DLL metadata '$($expectedHarnessIdentity.AssemblyMvid)'"
        }
        $reportedVersion = [string]$harnessSnapshots[$harnessSnapshots.Count - 1].AssemblyVersion
        if (-not [string]::IsNullOrWhiteSpace($reportedVersion) -and $reportedVersion -cne [string]$expectedHarnessIdentity.AssemblyVersion) {
            Fail "$scope HarnessAssemblyVersion '$reportedVersion' differs from pinned DLL metadata '$($expectedHarnessIdentity.AssemblyVersion)'"
        }
        $reportedCommit = [string]$harnessSnapshots[$harnessSnapshots.Count - 1].SourceCommit
        if (-not [string]::IsNullOrWhiteSpace($reportedCommit) -and $reportedCommit -cne [string]$expectedHarnessIdentity.SourceCommit) {
            Fail "$scope HarnessSourceCommit '$reportedCommit' differs from pinned DLL metadata '$($expectedHarnessIdentity.SourceCommit)'"
        }
        $reportedInfo = [string]$harnessSnapshots[$harnessSnapshots.Count - 1].InformationalVersion
        if (-not [string]::IsNullOrWhiteSpace($reportedInfo) -and $reportedInfo -cne [string]$expectedHarnessIdentity.InformationalVersion) {
            Fail "$scope HarnessInformationalVersion '$reportedInfo' differs from pinned DLL metadata '$($expectedHarnessIdentity.InformationalVersion)'"
        }
        if ($frequencyNumber.Ok -and $frequencyNumber.Value -gt 0 -and $frequencyNumber.Value -ne $trustedStopwatchFrequencyHz) {
            Fail "$scope StopwatchFrequencyHz '$($frequencyNumber.Value)' differs from trusted host Stopwatch.Frequency '$trustedStopwatchFrequencyHz'"
        }
    }

    $machineState = Get-PropertyState $Summary 'Machine'
    if (-not $machineState.Exists -or $null -eq $machineState.Value) {
        Fail "$scope Machine missing"
    }
    else {
        $machine = $machineState.Value
        $machineNameState = Get-PropertyState $machine 'MachineName'
        $logicalState = Get-PropertyState $machine 'LogicalProcessorCount'
        $logicalNumber = if ($logicalState.Exists) { Get-StrictInteger $logicalState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        $osState = Get-PropertyState $machine 'OperatingSystem'
        $archState = Get-PropertyState $machine 'ProcessArchitecture'
        $dotnetState = Get-PropertyState $machine 'DotnetVersion'
        $machineName = if ($machineNameState.Exists) { [string]$machineNameState.Value } else { '' }
        $os = if ($osState.Exists) { [string]$osState.Value } else { '' }
        $arch = if ($archState.Exists) { [string]$archState.Value } else { '' }
        $dotnet = if ($dotnetState.Exists) { [string]$dotnetState.Value } else { '' }
        if ([string]::IsNullOrWhiteSpace($machineName)) { Fail "$scope Machine.MachineName missing" }
        if (-not $logicalNumber.Ok -or $logicalNumber.Value -le 0) { Fail "$scope Machine.LogicalProcessorCount missing/invalid" }
        if ([string]::IsNullOrWhiteSpace($os)) { Fail "$scope Machine.OperatingSystem missing" }
        if ([string]::IsNullOrWhiteSpace($arch)) { Fail "$scope Machine.ProcessArchitecture missing" }
        if ([string]::IsNullOrWhiteSpace($dotnet)) { Fail "$scope Machine.DotnetVersion missing" }
        $machineSnapshots.Add([pscustomobject]@{
            Group = $GroupName
            MachineName = $machineName
            LogicalProcessorCount = if ($logicalNumber.Ok) { $logicalNumber.Value } else { [int64]0 }
            OperatingSystem = $os
            ProcessArchitecture = $arch
            DotnetVersion = $dotnet
        })
    }

    $oracleRole = if ($Direction -eq 'forward') { $Baseline } else { 'candidate' }
    $candidateRole = if ($Direction -eq 'forward') { 'candidate' } else { $Baseline }
    $oracleExpectedPath = $expectedPaths[$oracleRole]
    $candidateExpectedPath = $expectedPaths[$candidateRole]
    $oracleExpectedSha = if ($oracleRole -eq 'candidate') { $candidateSha } else { $expectedBaselinePins[$oracleRole] }
    $candidateExpectedSha = if ($candidateRole -eq 'candidate') { $candidateSha } else { $expectedBaselinePins[$candidateRole] }
    $oraclePinKey = if ($oracleRole -eq 'candidate') { 'candidate' } else { "baseline-$oracleRole" }
    $candidatePinKey = if ($candidateRole -eq 'candidate') { 'candidate' } else { "baseline-$candidateRole" }
    $oracleLocalBytes = if ($fileSizes.ContainsKey($oraclePinKey)) { $fileSizes[$oraclePinKey] } else { [int64]-1 }
    $candidateLocalBytes = if ($fileSizes.ContainsKey($candidatePinKey)) { $fileSizes[$candidatePinKey] } else { [int64]-1 }

    foreach ($spec in @(
        @('OracleExecutable', $oracleExpectedPath, 'OracleExecutableBytes', $oracleLocalBytes, 'OracleExecutableSha256', $oracleExpectedSha, 'OraclePayload', 'OraclePayloadDigest'),
        @('CandidateExecutable', $candidateExpectedPath, 'CandidateExecutableBytes', $candidateLocalBytes, 'CandidateExecutableSha256', $candidateExpectedSha, 'CandidatePayload', 'CandidatePayloadDigest')
    )) {
        $pathState = Get-PropertyState $Summary $spec[0]
        $reportedPath = if ($pathState.Exists) { Normalize-PathForCompare ([string]$pathState.Value) } else { '' }
        $normalizedExpectedPath = Normalize-PathForCompare $spec[1]
        if ($reportedPath.Length -eq 0 -or -not [string]::Equals($reportedPath, $normalizedExpectedPath, [StringComparison]::OrdinalIgnoreCase)) {
            Fail "$scope $($spec[0]) path mismatch: expected $normalizedExpectedPath, actual $($pathState.Value)"
        }
        $bytesState = Get-PropertyState $Summary $spec[2]
        $bytesNumber = if ($bytesState.Exists) { Get-StrictInteger $bytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $bytesNumber.Ok -or $bytesNumber.Value -ne $spec[3]) {
            Fail "$scope $($spec[2]) mismatch: expected $($spec[3]), actual $($bytesState.Value)"
        }
        $shaState = Get-PropertyState $Summary $spec[4]
        $reportedSha = if ($shaState.Exists) { Sha ([string]$shaState.Value) } else { '' }
        if ($reportedSha -cne $spec[5]) { Fail "$scope $($spec[4]) mismatch" }

        $digestState = Get-PropertyState $Summary $spec[7]
        $digest = if ($digestState.Exists) { Sha ([string]$digestState.Value) } else { '' }
        if ($digest.Length -ne 64) {
            Fail "$scope $($spec[7]) missing or invalid"
        }
        elseif ($spec[5].Length -eq 64) {
            if ($payloadDigestBySha.ContainsKey($spec[5])) {
                if ($payloadDigestBySha[$spec[5]] -cne $digest) { Fail "$scope $($spec[7]) disagrees with the same executable payload digest in another report" }
            }
            else {
                $payloadDigestBySha[$spec[5]] = $digest
            }
        }

        $payloadState = Get-PropertyState $Summary $spec[6]
        if (-not $payloadState.Exists -or $null -eq $payloadState.Value) {
            Fail "$scope $($spec[6]) missing"
        }
        else {
            $entries = @($payloadState.Value)
            if ($entries.Count -lt 1) { Fail "$scope $($spec[6]) empty" }
            $executableLeaf = [IO.Path]::GetFileName($spec[1])
            foreach ($entry in $entries) {
                $entryNameState = Get-PropertyState $entry 'Name'
                $entrySizeState = Get-PropertyState $entry 'SizeBytes'
                $entryShaState = Get-PropertyState $entry 'Sha256'
                $entryName = if ($entryNameState.Exists) { [string]$entryNameState.Value } else { '' }
                $entrySize = if ($entrySizeState.Exists) { Get-StrictInteger $entrySizeState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
                $entrySha = if ($entryShaState.Exists) { Sha ([string]$entryShaState.Value) } else { '' }
                if ([string]::IsNullOrWhiteSpace($entryName) -or -not $entrySize.Ok -or $entrySize.Value -lt 0 -or $entrySha.Length -ne 64) {
                    Fail "$scope $($spec[6]) contains an incomplete entry"
                }
                elseif ([string]::Equals($entryName, $executableLeaf, [StringComparison]::OrdinalIgnoreCase)) {
                    if ($entrySize.Value -ne $spec[3] -or $entrySha -cne $spec[5]) {
                        Fail "$scope $($spec[6]) executable entry disagrees with reported executable file"
                    }
                }
            }
        }
    }

    if (-not $summaryRecords.ContainsKey($GroupName)) {
        $summaryRecords[$GroupName] = @{
            Fingerprints = @{}
            WorkMetricsKeys = @{}
            WorkloadRaw = @{}
        }
    }
    $workloadsState = Get-PropertyState $Summary 'Workloads'
    if (-not $workloadsState.Exists -or $null -eq $workloadsState.Value) {
        Fail "$scope Workloads missing"
    }
    else {
        $workloads = @($workloadsState.Value)
        if ($workloads.Count -ne $WorkloadOrder.Count) {
            Fail "$scope Workloads count=$($workloads.Count), expected $($WorkloadOrder.Count)"
        }
        else {
            for ($index = 0; $index -lt $WorkloadOrder.Count; $index++) {
                $workload = $workloads[$index]
                $workloadName = $WorkloadOrder[$index]
                $workloadScope = "$scope/$workloadName"
                if ($null -eq $workload) { Fail "$workloadScope is null"; continue }
                $nameState = Get-PropertyState $workload 'Name'
                if (-not $nameState.Exists -or [string]$nameState.Value -cne $workloadName) {
                    Fail "$scope workloads[$index].Name must be $workloadName"
                }
                $oracleMetricState = Get-PropertyState $workload 'OracleElapsedMs'
                $candidateMetricState = Get-PropertyState $workload 'CandidateElapsedMs'
                $oracleElapsed = Read-MetricSummary $(if ($oracleMetricState.Exists) { $oracleMetricState.Value } else { $null }) "$workloadScope.OracleElapsedMs" -RequirePositiveMedian
                $candidateElapsed = Read-MetricSummary $(if ($candidateMetricState.Exists) { $candidateMetricState.Value } else { $null }) "$workloadScope.CandidateElapsedMs" -RequirePositiveMedian
                foreach ($metricName in @('OracleCpuMs', 'CandidateCpuMs', 'OraclePeakWorkingSetBytes', 'CandidatePeakWorkingSetBytes')) {
                    $metricState = Get-PropertyState $workload $metricName
                    [void](Read-MetricSummary $(if ($metricState.Exists) { $metricState.Value } else { $null }) "$workloadScope.$metricName")
                }
                if ($null -ne $oracleElapsed -and $null -ne $candidateElapsed) {
                    $expectedRatio = $candidateElapsed.Median / $oracleElapsed.Median
                    $ratioState = Get-PropertyState $workload 'ElapsedRatio'
                    $ratioNumber = if ($ratioState.Exists) { Get-FiniteNumber $ratioState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
                    if (-not $ratioNumber.Ok -or $ratioNumber.Value -le 0.0 -or -not (Test-NumbersClose $ratioNumber.Value $expectedRatio 1e-9 1e-7)) {
                        Fail "$workloadScope.ElapsedRatio disagrees with candidate/oracle medians"
                    }
                }
                $fingerprintState = Get-PropertyState $workload 'OutputFingerprint'
                $fingerprint = if ($fingerprintState.Exists) { Sha ([string]$fingerprintState.Value) } else { '' }
                if ($fingerprint.Length -ne 64) { Fail "$workloadScope.OutputFingerprint missing or invalid" }
                $rawAnalysis = Get-WorkloadRawAnalysis $workload $workloadName $fingerprint $RequiredSamples $RequiredWarmups $workloadScope
                foreach ($rawError in @($rawAnalysis.Errors)) { Fail $rawError }
                $workMetricsState = Get-PropertyState $workload 'WorkMetrics'
                $workMetricsKey = ''
                if ($workloadName -eq 'version') {
                    if ($workMetricsState.Exists -and $null -ne $workMetricsState.Value) { Fail "$workloadScope.WorkMetrics must be absent for version" }
                }
                elseif (-not $workMetricsState.Exists -or $null -eq $workMetricsState.Value) {
                    Fail "$workloadScope.WorkMetrics missing"
                }
                else {
                    $metricParts = [System.Collections.Generic.List[string]]::new()
                    foreach ($field in $WorkMetricsFields) {
                        $fieldState = Get-PropertyState $workMetricsState.Value $field
                        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
                        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) {
                            Fail "$workloadScope.WorkMetrics.$field missing or invalid"
                            continue
                        }
                        if ($field -eq 'Diagnostics' -and $fieldNumber.Value -ne 0) { Fail "$workloadScope.WorkMetrics.Diagnostics must be 0" }
                        if ($field -eq 'EmittedFiles' -and $fieldNumber.Value -le 0) { Fail "$workloadScope.WorkMetrics.EmittedFiles must be > 0" }
                        $metricParts.Add($field + '=' + $fieldNumber.Value)
                    }
                    if ($metricParts.Count -eq $WorkMetricsFields.Count) {
                        $workMetricsKey = $metricParts -join ';'
                    }
                }
                $summaryRecords[$GroupName].Fingerprints[$workloadName] = $fingerprint
                $summaryRecords[$GroupName].WorkMetricsKeys[$workloadName] = $workMetricsKey
                $summaryRecords[$GroupName].WorkloadRaw[$workloadName] = $rawAnalysis
            }
        }
    }

    $noiseState = Get-PropertyState $Summary 'NoiseControl'
    if (-not $noiseState.Exists -or $null -eq $noiseState.Value) {
        Fail "$scope NoiseControl missing"
    }
    else {
        foreach ($noiseGroup in @('Version', 'Medium', 'Declarations', 'HugeFile')) {
            $analysis = Get-NoiseGroupAnalysis $noiseState.Value $noiseGroup $RequiredSamples $RequiredWarmups $scope $oracleExpectedSha
            foreach ($noiseError in @($analysis.Errors)) { Fail $noiseError }
            $summaryRecords[$GroupName][$noiseGroup] = $analysis
        }
    }
}

$reportRoot = Join-Path $rootFull 'report'
foreach ($baseline in $BaselineOrder) {
    foreach ($direction in $DirectionOrder) {
        $groupName = "$baseline-$direction"
        $summaryPath = Join-Path $reportRoot "$groupName\summary.json"
        $summary = Read-JsonDocument $summaryPath "$groupName summary.json"
        if ($null -ne $summary) {
            Validate-SummaryDocument $groupName $baseline $direction $summary
        }
    }
}

if ($machineSnapshots.Count -ne 8) {
    Fail "report Machine metadata count=$($machineSnapshots.Count), expected 8"
}
else {
    $machineNames = @($machineSnapshots | ForEach-Object { $_.MachineName } | Sort-Object -Unique)
    if ($machineNames.Count -ne 1) { Fail "Machine.MachineName inconsistent across reports: $($machineNames -join ', ')" }
    elseif (-not [string]::Equals($machineNames[0], $ExpectedMachineName, [StringComparison]::OrdinalIgnoreCase)) { Fail "Machine.MachineName=$($machineNames[0]), expected $ExpectedMachineName" }
    $logicalCounts = @($machineSnapshots | ForEach-Object { $_.LogicalProcessorCount } | Sort-Object -Unique)
    if ($logicalCounts.Count -ne 1) { Fail "Machine.LogicalProcessorCount inconsistent across reports: $($logicalCounts -join ', ')" }
    elseif ([int64]$logicalCounts[0] -ne [int64]$ExpectedLogicalProcessorCount) { Fail "Machine.LogicalProcessorCount=$($logicalCounts[0]), expected $ExpectedLogicalProcessorCount" }
    foreach ($field in @('OperatingSystem', 'ProcessArchitecture', 'DotnetVersion')) {
        $values = @($machineSnapshots | ForEach-Object { [string]$_.$field } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
        if ($values.Count -ne 1) { Fail "Machine.$field inconsistent or missing across reports: $($values -join ', ')" }
    }
}

if ($harnessSnapshots.Count -ne 8) {
    Fail "report Harness identity metadata count=$($harnessSnapshots.Count), expected 8"
}
else {
    foreach ($field in @(
        'HarnessSchemaVersion', 'TimingProtocolVersion',
        'ExecutableSha256', 'DllSha256', 'DepsSha256', 'RuntimeConfigSha256',
        'AssemblyMvid', 'SourceCommit', 'InformationalVersion', 'AssemblyVersion', 'StopwatchFrequencyHz'
    )) {
        $values = @($harnessSnapshots | ForEach-Object { [string]$_.$field } | Sort-Object -Unique)
        if ($values.Count -ne 1) { Fail "Harness identity $field inconsistent across reports: $($values -join ', ')" }
    }
    if ($harnessSnapshots | Where-Object { $_.HarnessSchemaVersion -ne $RequiredHarnessSchemaVersion -or $_.TimingProtocolVersion -ne $RequiredTimingProtocolVersion }) {
        Fail 'Harness schema/timing version mismatch across reports'
    }
    if ($statusRunHarnessSnapshots.Count -eq 8) {
        foreach ($spec in @(
            @('HarnessAssemblyMvid', 'AssemblyMvid'),
            @('HarnessSourceCommit', 'SourceCommit'),
            @('HarnessInformationalVersion', 'InformationalVersion'),
            @('HarnessAssemblyVersion', 'AssemblyVersion'),
            @('StopwatchFrequencyHz', 'StopwatchFrequencyHz')
        )) {
            if ([string]$statusRunHarnessSnapshots[0].($spec[0]) -cne [string]$harnessSnapshots[0].($spec[1])) {
                Fail "status.runs Harness identity $($spec[0]) disagrees with summary reports"
            }
        }
    }
}

if ($summaryRecords.Count -ne 8) {
    Fail "loaded report count=$($summaryRecords.Count), expected 8"
}
foreach ($workloadName in $WorkloadOrder) {
    $fingerprints = [System.Collections.Generic.List[string]]::new()
    $workMetrics = [System.Collections.Generic.List[string]]::new()
    foreach ($groupName in $ExpectedRunNames) {
        if ($summaryRecords.ContainsKey($groupName)) {
            $fp = $summaryRecords[$groupName].Fingerprints[$workloadName]
            if (-not [string]::IsNullOrWhiteSpace($fp)) { $fingerprints.Add($fp) }
            if ($workloadName -ne 'version') {
                $wm = $summaryRecords[$groupName].WorkMetricsKeys[$workloadName]
                if (-not [string]::IsNullOrWhiteSpace($wm)) { $workMetrics.Add($wm) }
            }
        }
    }
    $uniqueFingerprints = @($fingerprints | Sort-Object -Unique)
    if ($fingerprints.Count -eq 8 -and $uniqueFingerprints.Count -ne 1) {
        Fail "OutputFingerprint differs across reports for $workloadName"
    }
    if ($workloadName -ne 'version') {
        $uniqueWorkMetrics = @($workMetrics | Sort-Object -Unique)
        if ($workMetrics.Count -eq 8 -and $uniqueWorkMetrics.Count -ne 1) {
            Fail "WorkMetrics differ across reports for $workloadName"
        }
    }
}

$residualPath = Join-Path $rootFull 'residual-check.txt'
$residual = Read-JsonDocument $residualPath 'residual-check.txt'
if ($null -ne $residual) {
    $residualRootState = Get-PropertyState $residual 'root'
    $residualRoot = if ($residualRootState.Exists) { Normalize-PathForCompare ([string]$residualRootState.Value) } else { '' }
    if ($residualRoot.Length -eq 0 -or -not [string]::Equals($residualRoot, $expectedRootFull, [StringComparison]::OrdinalIgnoreCase)) {
        Fail "residual-check root mismatch: expected $expectedRootFull, actual $($residualRootState.Value)"
    }
    $residualPidState = Get-PropertyState $residual 'runnerPid'
    $residualPid = if ($residualPidState.Exists) { Get-PositiveIntOrNull $residualPidState.Value } else { $null }
    if ($null -eq $residualPid) { Fail "residual-check runnerPid missing or invalid: $($residualPidState.Value)" }
    elseif ($null -ne $statusPid -and $residualPid -ne $statusPid) { Fail "residual-check runnerPid=$residualPid differs from status.pid=$statusPid" }
    elseif ($null -ne $launcherPid -and $residualPid -ne $launcherPid) { Fail "residual-check runnerPid=$residualPid differs from runner.pid=$launcherPid" }
    $schemaState = Get-PropertyState $residual 'schemaVersion'
    $schemaNumber = if ($schemaState.Exists) { Get-StrictInteger $schemaState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $schemaNumber.Ok -or $schemaNumber.Value -ne 2) { Fail "residual-check schemaVersion=$($schemaState.Value), expected 2" }
    $passedState = Get-PropertyState $residual 'passed'
    if (-not $passedState.Exists -or $passedState.Value -isnot [bool] -or -not $passedState.Value) { Fail 'residual-check passed must be true' }
    $countState = Get-PropertyState $residual 'rootRefProcessCount'
    $countNumber = if ($countState.Exists) { Get-StrictInteger $countState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
    if (-not $countNumber.Ok -or $countNumber.Value -ne 0) { Fail "residual-check rootRefProcessCount=$($countState.Value), expected 0" }
    $processesState = Get-PropertyState $residual 'processes'
    if (-not $processesState.Exists -or $null -eq $processesState.Value -or @($processesState.Value).Count -ne 0) {
        Fail 'residual-check processes must exist and be empty'
    }
    $scanErrorState = Get-PropertyState $residual 'scanError'
    if ($scanErrorState.Exists -and -not [string]::IsNullOrWhiteSpace([string]$scanErrorState.Value)) { Fail "residual-check scanError=$($scanErrorState.Value)" }
    $checksState = Get-PropertyState $residual 'checks'
    if (-not $checksState.Exists -or $null -eq $checksState.Value) {
        Fail 'residual-check checks missing'
    }
    else {
        $checks = @($checksState.Value)
        $requiredPhases = [System.Collections.Generic.List[string]]::new()
        $requiredPhases.Add('start')
        foreach ($runName in $ExpectedRunNames) { $requiredPhases.Add("after-$runName") }
        $requiredPhases.Add('final')
        if ($checks.Count -ne $requiredPhases.Count) {
            Fail "residual-check checks count=$($checks.Count), expected $($requiredPhases.Count)"
        }
        else {
            for ($index = 0; $index -lt $requiredPhases.Count; $index++) {
                $check = $checks[$index]
                $phase = if ($null -ne $check) {
                    $phaseState = Get-PropertyState $check 'phase'
                    if ($phaseState.Exists) { [string]$phaseState.Value } else { '' }
                }
                else { '' }
                if ($phase -cne $requiredPhases[$index]) {
                    Fail "residual-check phase[$index]='$phase', expected '$($requiredPhases[$index])'"
                }
                if ($null -eq $check) { continue }
                $checkCountState = Get-PropertyState $check 'rootRefProcessCount'
                $checkCount = if ($checkCountState.Exists) { Get-StrictInteger $checkCountState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
                if (-not $checkCount.Ok -or $checkCount.Value -ne 0) { Fail "residual check '$phase' rootRefProcessCount must be 0" }
                $checkProcesses = Get-PropertyState $check 'processes'
                if (-not $checkProcesses.Exists -or $null -eq $checkProcesses.Value -or @($checkProcesses.Value).Count -ne 0) { Fail "residual check '$phase' processes must be empty" }
                $checkError = Get-PropertyState $check 'error'
                if ($checkError.Exists -and -not [string]::IsNullOrWhiteSpace([string]$checkError.Value)) { Fail "residual check '$phase' error=$($checkError.Value)" }
            }
        }
    }
}

if ($failures.Count -gt 0) {
    foreach ($failure in $failures) { Write-Output "AB_ADAPTED_VERIFY_FAIL: $failure" }
    Write-Output "AB_ADAPTED_VERIFY_FAIL count=$($failures.Count)"
    exit 1
}

Write-Output "AB_ADAPTED_VERIFY_PASS reports=8 baselines=4 samples=$RequiredSamples warmups=$RequiredWarmups pins=$($pins.Count) schema=$RequiredHarnessSchemaVersion workload_raw=992 noise_groups=4 noise_raw=992 raw_p95=verified residual=0 machine=1 identity=metadata+host_clock"
exit 0

