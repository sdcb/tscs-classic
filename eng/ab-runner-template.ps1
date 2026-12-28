param(
    [string]$Root = '__ROOT__',
    [string]$ExpectedRunnerSha256 = '',
    [string]$ExpectedProcessTreeJobSha256 = ''
)

$ErrorActionPreference = 'Stop'
$expectedCandidate = '__EXPECTED_CANDIDATE__'
$expectedBaselineD6 = '__EXPECTED_BASED6__'
$expectedBaseline74 = '__EXPECTED_BASE74__'
$expectedBaselineV040 = '__EXPECTED_BASEV040__'
$expectedBaseline1c3fd91 = '__EXPECTED_BASE1C3FD91__'
$expectedHarness = '__EXPECTED_HARNESS__'
$expectedHarnessDll = '__EXPECTED_HARNESS_DLL__'
$expectedHarnessDeps = '__EXPECTED_HARNESS_DEPS__'
$expectedHarnessRuntimeConfig = '__EXPECTED_HARNESS_RUNTIMECONFIG__'

$requiredSamples = 31
$requiredWarmups = 9
$requiredHarnessSchemaVersion = 2
$requiredTimingProtocolVersion = 2
$expectedTimeoutMs = 120000
$expectedMaxRuntimeMs = 1800000
$expectedProcessMemoryLimitBytes = [int64]2147483648
$expectedJobMemoryLimitBytes = [int64]4294967296
$workloadOrder = @('version', 'medium', 'declarations', 'huge-file')
$expectedRunNames = @(
    '1c3fd91-forward',
    '1c3fd91-reverse',
    'd6-forward',
    'd6-reverse',
    '74-forward',
    '74-reverse',
    'v040-forward',
    'v040-reverse'
)

# Keep the outer Job and watchdog aligned with the original bounded A/B runner:
# 1860 s watchdog, and 512 MiB headroom above each Harness child-process limit.
$outerTimeoutSeconds = 1860
$outerMemoryHeadroomMiB = 512
$outerProcessMemoryLimitBytes = [int64](2048 + $outerMemoryHeadroomMiB) * [int64]1MB
$outerJobMemoryLimitBytes = [int64](4096 + $outerMemoryHeadroomMiB) * [int64]1MB

$startedAt = (Get-Date).ToString('o')
$rootFull = $null
$statusPath = $null
$logPath = $null
$residualPath = $null
$processTreeJob = $null
$candidate = $null
$baselineD6 = $null
$baseline74 = $null
$baselineV040 = $null
$baseline1c3fd91 = $null
$harness = $null
$harnessDll = $null
$harnessDeps = $null
$harnessRuntimeConfig = $null
$startLoad = $null
$runnerSha256 = $null
$processTreeJobSha256 = $null
$writeStatusAllowed = $true
$writeLogAllowed = $true
$residualChecks = [System.Collections.Generic.List[object]]::new()
$runResults = [System.Collections.Generic.List[object]]::new()
$trackedExecutablePaths = @()
$trackedExecutableNames = @()

function Get-Sha256OrNull([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $null }
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    }
    return $null
}

function Assert-Sha256Text([string]$Name, [string]$Value) {
    if ($Value -notmatch '^[0-9A-Fa-f]{64}$') {
        throw "$Name expected SHA-256 is not normalized 64-hex."
    }
    return $Value.ToUpperInvariant()
}

function Get-RequiredFileSha256([string]$Name, [string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Name not found: $Path"
    }
    if ((Get-Item -LiteralPath $Path).Length -le 0) {
        throw "$Name is empty: $Path"
    }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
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

function Get-RequiredProperty {
    param([object]$Object, [string]$Name, [string]$Scope)
    $state = Get-PropertyState $Object $Name
    if (-not $state.Exists -or $null -eq $state.Value) {
        throw "$Scope.$Name missing"
    }
    return $state.Value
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

function Test-NumbersClose {
    param([double]$Actual, [double]$Expected, [double]$AbsTolerance, [double]$RelTolerance)
    $scale = [Math]::Max(1.0, [Math]::Abs($Expected))
    return [Math]::Abs($Actual - $Expected) -le [Math]::Max($AbsTolerance, $RelTolerance * $scale)
}

function Assert-CloseNumber {
    param([string]$Scope, [string]$Name, $ActualValue, [double]$Expected, [double]$AbsTolerance, [double]$RelTolerance)
    $actual = Get-FiniteNumber $ActualValue
    if (-not $actual.Ok) {
        throw "$Scope.$Name is missing or not finite"
    }
    if (-not (Test-NumbersClose $actual.Value $Expected $AbsTolerance $RelTolerance)) {
        throw "$Scope.$Name=$($actual.Value) disagrees with recomputed $Expected"
    }
}

function Get-MedianValue {
    param([System.Collections.Generic.List[double]]$SortedValues)
    $count = $SortedValues.Count
    $middle = [int][Math]::Floor($count / 2)
    if (($count % 2) -eq 1) {
        return $SortedValues[$middle]
    }
    return ($SortedValues[$middle - 1] + $SortedValues[$middle]) / 2.0
}

function Assert-Hex64Text {
    param([string]$Scope, [string]$Name, $Value)
    if ($null -eq $Value -or $Value -isnot [string] -or $Value -notmatch '^[0-9A-Fa-f]{64}$') {
        throw "$Scope.$Name must be 64-hex"
    }
    return $Value.ToUpperInvariant()
}

function Assert-MetricFromValues {
    param($Workload, [string]$MetricName, [System.Collections.Generic.List[double]]$Values, [string]$Scope, [switch]$RequirePositiveMedian)
    $claimed = Assert-MetricSummary (Get-RequiredProperty $Workload $MetricName $Scope) "$Scope.$MetricName" -RequirePositiveMedian:$RequirePositiveMedian
    $sorted = [System.Collections.Generic.List[double]]::new()
    $sum = 0.0
    foreach ($value in $Values) {
        $sorted.Add($value)
        $sum += $value
    }
    $sorted.Sort()
    $expected = @{
        Median = Get-MedianValue $sorted
        Mean = $sum / [double]$Values.Count
        Min = $sorted[0]
        Max = $sorted[$sorted.Count - 1]
    }
    $claimedValues = @{
        Median = [double]$claimed.Median
        Mean = [double]$claimed.Mean
        Min = [double]$claimed.Min
        Max = [double]$claimed.Max
    }
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        Assert-CloseNumber "$Scope.$MetricName" $field $claimedValues[$field] $expected[$field] 1e-6 1e-9
    }
    return [double]$claimedValues['Median']
}

function Assert-WorkloadPairSequence {
    param($Samples, [int]$ExpectedCount, [string]$Phase, [int]$OrderOffset, [string]$ExpectedFingerprint, [string]$Scope)
    if ($null -eq $Samples) { throw "$Scope missing" }
    $list = @($Samples)
    if ($list.Count -ne $ExpectedCount) {
        throw "$Scope count=$($list.Count), expected $ExpectedCount"
    }
    $values = [ordered]@{
        OracleElapsed = [System.Collections.Generic.List[double]]::new()
        CandidateElapsed = [System.Collections.Generic.List[double]]::new()
        OracleCpu = [System.Collections.Generic.List[double]]::new()
        CandidateCpu = [System.Collections.Generic.List[double]]::new()
        OracleRss = [System.Collections.Generic.List[double]]::new()
        CandidateRss = [System.Collections.Generic.List[double]]::new()
    }
    for ($index = 0; $index -lt $list.Count; $index++) {
        $sample = $list[$index]
        $sampleScope = "$Scope[$index]"
        if ($null -eq $sample) { throw "$sampleScope is null" }

        $iterationState = Get-PropertyState $sample 'Iteration'
        $iterationNumber = if ($iterationState.Exists) { Get-StrictInteger $iterationState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $iterationNumber.Ok -or $iterationNumber.Value -ne $index) {
            throw "$sampleScope.Iteration must be $index"
        }
        $phaseState = Get-PropertyState $sample 'Phase'
        if (-not $phaseState.Exists -or [string]$phaseState.Value -cne $Phase) {
            throw "$sampleScope.Phase must be $Phase"
        }
        $expectedOrder = if ((($OrderOffset + $index) % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
        $orderState = Get-PropertyState $sample 'Order'
        if (-not $orderState.Exists -or [string]$orderState.Value -cne $expectedOrder) {
            throw "$sampleScope.Order must be $expectedOrder"
        }
        $firstBackendExpected = if ($expectedOrder -eq 'oracle-first') { 'oracle' } else { 'candidate' }
        $secondBackendExpected = if ($expectedOrder -eq 'oracle-first') { 'candidate' } else { 'oracle' }
        $firstBackendState = Get-PropertyState $sample 'FirstBackend'
        $secondBackendState = Get-PropertyState $sample 'SecondBackend'
        if (-not $firstBackendState.Exists -or [string]$firstBackendState.Value -cne $firstBackendExpected) {
            throw "$sampleScope.FirstBackend must be $firstBackendExpected"
        }
        if (-not $secondBackendState.Exists -or [string]$secondBackendState.Value -cne $secondBackendExpected) {
            throw "$sampleScope.SecondBackend must be $secondBackendExpected"
        }

        foreach ($exitField in @('FirstExitCode', 'SecondExitCode')) {
            $exitState = Get-PropertyState $sample $exitField
            $exitNumber = if ($exitState.Exists) { Get-StrictInteger $exitState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
            if (-not $exitNumber.Ok -or $exitNumber.Value -ne 0) {
                throw "$sampleScope.$exitField must be 0"
            }
        }

        foreach ($field in @('FirstElapsedMs', 'SecondElapsedMs')) {
            $fieldState = Get-PropertyState $sample $field
            $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
            if (-not $fieldNumber.Ok -or $fieldNumber.Value -le 0.0) {
                throw "$sampleScope.$field must be finite and positive"
            }
        }
        foreach ($field in @('FirstCpuMs', 'SecondCpuMs', 'FirstJobAttachMs', 'SecondJobAttachMs', 'FirstPostExitCleanupMs', 'SecondPostExitCleanupMs')) {
            $fieldState = Get-PropertyState $sample $field
            $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]-1 } }
            if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0.0) {
                throw "$sampleScope.$field missing or invalid"
            }
        }
        foreach ($field in @('FirstPeakWorkingSetBytes', 'SecondPeakWorkingSetBytes')) {
            $fieldState = Get-PropertyState $sample $field
            $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
            if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) {
                throw "$sampleScope.$field missing or invalid"
            }
        }

        $firstFingerprint = Assert-Hex64Text $sampleScope 'FirstOutputFingerprint' (Get-RequiredProperty $sample 'FirstOutputFingerprint' $sampleScope)
        $secondFingerprint = Assert-Hex64Text $sampleScope 'SecondOutputFingerprint' (Get-RequiredProperty $sample 'SecondOutputFingerprint' $sampleScope)
        if ($firstFingerprint -cne $secondFingerprint -or $firstFingerprint -cne $ExpectedFingerprint) {
            throw "$sampleScope output fingerprints disagree"
        }
        foreach ($digestPair in @(
            @('FirstStdoutSha256', 'SecondStdoutSha256'),
            @('FirstStderrSha256', 'SecondStderrSha256'),
            @('FirstArtifactsDigest', 'SecondArtifactsDigest')
        )) {
            $firstDigest = Assert-Hex64Text $sampleScope $digestPair[0] (Get-RequiredProperty $sample $digestPair[0] $sampleScope)
            $secondDigest = Assert-Hex64Text $sampleScope $digestPair[1] (Get-RequiredProperty $sample $digestPair[1] $sampleScope)
            if ($firstDigest -cne $secondDigest) {
                throw "$sampleScope $($digestPair[0]) disagrees with $($digestPair[1])"
            }
        }
        $equivalentState = Get-PropertyState $sample 'PairEquivalent'
        if (-not $equivalentState.Exists -or $equivalentState.Value -isnot [bool] -or -not $equivalentState.Value) {
            throw "$sampleScope.PairEquivalent must be true"
        }

        $firstElapsed = [double](Get-RequiredProperty $sample 'FirstElapsedMs' $sampleScope)
        $secondElapsed = [double](Get-RequiredProperty $sample 'SecondElapsedMs' $sampleScope)
        $firstCpu = [double](Get-RequiredProperty $sample 'FirstCpuMs' $sampleScope)
        $secondCpu = [double](Get-RequiredProperty $sample 'SecondCpuMs' $sampleScope)
        $firstRss = [double](Get-RequiredProperty $sample 'FirstPeakWorkingSetBytes' $sampleScope)
        $secondRss = [double](Get-RequiredProperty $sample 'SecondPeakWorkingSetBytes' $sampleScope)
        $oracleElapsed = if ($firstBackendExpected -eq 'oracle') { $firstElapsed } else { $secondElapsed }
        $candidateElapsed = if ($firstBackendExpected -eq 'candidate') { $firstElapsed } else { $secondElapsed }
        $oracleCpu = if ($firstBackendExpected -eq 'oracle') { $firstCpu } else { $secondCpu }
        $candidateCpu = if ($firstBackendExpected -eq 'candidate') { $firstCpu } else { $secondCpu }
        $oracleRss = if ($firstBackendExpected -eq 'oracle') { $firstRss } else { $secondRss }
        $candidateRss = if ($firstBackendExpected -eq 'candidate') { $firstRss } else { $secondRss }

        $semanticOracleState = Get-PropertyState $sample 'OracleElapsedMs'
        $semanticOracle = if ($semanticOracleState.Exists) { Get-FiniteNumber $semanticOracleState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $semanticOracle.Ok -or -not (Test-NumbersClose $semanticOracle.Value $oracleElapsed 1e-9 1e-9)) {
            throw "$sampleScope.OracleElapsedMs disagrees with slot mapping"
        }
        $semanticCandidateState = Get-PropertyState $sample 'CandidateElapsedMs'
        $semanticCandidate = if ($semanticCandidateState.Exists) { Get-FiniteNumber $semanticCandidateState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $semanticCandidate.Ok -or -not (Test-NumbersClose $semanticCandidate.Value $candidateElapsed 1e-9 1e-9)) {
            throw "$sampleScope.CandidateElapsedMs disagrees with slot mapping"
        }

        $values['OracleElapsed'].Add($oracleElapsed)
        $values['CandidateElapsed'].Add($candidateElapsed)
        $values['OracleCpu'].Add($oracleCpu)
        $values['CandidateCpu'].Add($candidateCpu)
        $values['OracleRss'].Add($oracleRss)
        $values['CandidateRss'].Add($candidateRss)
    }
    return [pscustomobject]$values
}

function Assert-WorkloadRawSamples {
    param($Workload, [string]$ExpectedFingerprint, [string]$Scope)
    $rawState = Get-PropertyState $Workload 'RawSamples'
    if (-not $rawState.Exists -or $null -eq $rawState.Value) { throw "$Scope.RawSamples missing" }
    $rawSamples = @($rawState.Value)
    if ($rawSamples.Count -ne $requiredSamples) {
        throw "$Scope.RawSamples count=$($rawSamples.Count), expected $requiredSamples"
    }
    $warmupState = Get-PropertyState $Workload 'WarmupSamples'
    if (-not $warmupState.Exists -or $null -eq $warmupState.Value) { throw "$Scope.WarmupSamples missing" }
    $warmupSamples = @($warmupState.Value)
    if ($warmupSamples.Count -ne $requiredWarmups) {
        throw "$Scope.WarmupSamples count=$($warmupSamples.Count), expected $requiredWarmups"
    }

    [void](Assert-WorkloadPairSequence $warmupSamples $requiredWarmups 'warmup' 0 $ExpectedFingerprint "$Scope.WarmupSamples")
    $measured = Assert-WorkloadPairSequence $rawSamples $requiredSamples 'measured' $requiredWarmups $ExpectedFingerprint "$Scope.RawSamples"
    foreach ($spec in @(
        @('OracleElapsedMs', 'OracleElapsed', $true),
        @('CandidateElapsedMs', 'CandidateElapsed', $true),
        @('OracleCpuMs', 'OracleCpu', $false),
        @('CandidateCpuMs', 'CandidateCpu', $false),
        @('OraclePeakWorkingSetBytes', 'OracleRss', $false),
        @('CandidatePeakWorkingSetBytes', 'CandidateRss', $false)
    )) {
        [void](Assert-MetricFromValues $Workload $spec[0] $measured.($spec[1]) "$Scope" -RequirePositiveMedian:$spec[2])
    }
    $oracleSorted = [System.Collections.Generic.List[double]]::new()
    foreach ($value in $measured.OracleElapsed) { $oracleSorted.Add([double]$value) }
    $oracleSorted.Sort()
    $candidateSorted = [System.Collections.Generic.List[double]]::new()
    foreach ($value in $measured.CandidateElapsed) { $candidateSorted.Add([double]$value) }
    $candidateSorted.Sort()
    $oracleMedian = Get-MedianValue $oracleSorted
    $candidateMedian = Get-MedianValue $candidateSorted
    $expectedRatio = $candidateMedian / $oracleMedian
    $ratioState = Get-PropertyState $Workload 'ElapsedRatio'
    $ratioNumber = if ($ratioState.Exists) { Get-FiniteNumber $ratioState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
    if (-not $ratioNumber.Ok -or $ratioNumber.Value -le 0.0 -or -not (Test-NumbersClose $ratioNumber.Value $expectedRatio 1e-9 1e-7)) {
        throw "$Scope.ElapsedRatio disagrees with raw elapsed medians"
    }
}

function Assert-NoiseRawSample {
    param($Sample, [int]$Index, [string]$ExpectedOrder, [string]$ExpectedPhase, [string]$Scope)
    $sampleScope = "$Scope[$Index]"
    if ($null -eq $Sample) { throw "$sampleScope is null" }
    $iterationState = Get-PropertyState $Sample 'Iteration'
    $iterationNumber = if ($iterationState.Exists) { Get-StrictInteger $iterationState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $iterationNumber.Ok -or $iterationNumber.Value -ne $Index) { throw "$sampleScope.Iteration must be $Index" }
    $phaseState = Get-PropertyState $Sample 'Phase'
    if (-not $phaseState.Exists -or [string]$phaseState.Value -cne $ExpectedPhase) { throw "$sampleScope.Phase must be $ExpectedPhase" }
    $orderState = Get-PropertyState $Sample 'Order'
    if (-not $orderState.Exists -or [string]$orderState.Value -cne $ExpectedOrder) { throw "$sampleScope.Order must be $ExpectedOrder" }
    $firstBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'oracle' } else { 'control' }
    $secondBackendExpected = if ($ExpectedOrder -eq 'oracle-first') { 'control' } else { 'oracle' }
    $firstBackendState = Get-PropertyState $Sample 'FirstBackend'
    $secondBackendState = Get-PropertyState $Sample 'SecondBackend'
    if (-not $firstBackendState.Exists -or [string]$firstBackendState.Value -cne $firstBackendExpected) { throw "$sampleScope.FirstBackend must be $firstBackendExpected" }
    if (-not $secondBackendState.Exists -or [string]$secondBackendState.Value -cne $secondBackendExpected) { throw "$sampleScope.SecondBackend must be $secondBackendExpected" }

    $numericFields = @('FirstElapsedMs', 'SecondElapsedMs', 'FirstCpuMs', 'SecondCpuMs', 'AbsoluteDifferenceMs', 'RelativeDifference')
    $numericValues = @{}
    foreach ($field in $numericFields) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-FiniteNumber $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0.0) {
            throw "$sampleScope.$field missing or invalid"
        }
        $numericValues[$field] = $fieldNumber.Value
    }
    foreach ($field in @('FirstPeakWorkingSetBytes', 'SecondPeakWorkingSetBytes')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) {
            throw "$sampleScope.$field missing or invalid"
        }
    }
    foreach ($optionalField in @('FirstJobAttachMs', 'SecondJobAttachMs', 'FirstPostExitCleanupMs', 'SecondPostExitCleanupMs')) {
        $optionalState = Get-PropertyState $Sample $optionalField
        if ($optionalState.Exists -and $null -ne $optionalState.Value) {
            $optionalNumber = Get-FiniteNumber $optionalState.Value
            if (-not $optionalNumber.Ok -or $optionalNumber.Value -lt 0.0) {
                throw "$sampleScope.$optionalField invalid"
            }
        }
    }
    $absoluteExpected = [Math]::Abs($numericValues['FirstElapsedMs'] - $numericValues['SecondElapsedMs'])
    $relativeExpected = $absoluteExpected / [Math]::Max($numericValues['FirstElapsedMs'], 0.001)
    if (-not (Test-NumbersClose $numericValues['AbsoluteDifferenceMs'] $absoluteExpected 0.001 1e-5)) {
        throw "$sampleScope.AbsoluteDifferenceMs disagrees with elapsed pair"
    }
    if (-not (Test-NumbersClose $numericValues['RelativeDifference'] $relativeExpected 1e-5 1e-5)) {
        throw "$sampleScope.RelativeDifference disagrees with elapsed pair"
    }
    return [pscustomobject]@{
        Absolute = $numericValues['AbsoluteDifferenceMs']
        Relative = $numericValues['RelativeDifference']
    }
}

function Assert-NoiseGroup {
    param($NoiseRoot, [string]$GroupName, [int]$ExpectedSamples, [int]$ExpectedWarmups, [string]$Scope, [string]$OracleSha256)
    $groupState = Get-PropertyState $NoiseRoot $GroupName
    if (-not $groupState.Exists -or $null -eq $groupState.Value) {
        throw "$Scope NoiseControl.$GroupName missing"
    }
    $group = $groupState.Value
    $groupScope = "$Scope NoiseControl.$GroupName"

    $samplesState = Get-PropertyState $group 'Samples'
    $samplesNumber = if ($samplesState.Exists) { Get-StrictInteger $samplesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $ExpectedSamples) {
        throw "$groupScope.Samples must be $ExpectedSamples"
    }
    $controlRoleState = Get-PropertyState $group 'ControlRole'
    if (-not $controlRoleState.Exists -or [string]$controlRoleState.Value -cne 'oracle') {
        throw "$groupScope.ControlRole must be oracle"
    }
    $executableSha = Assert-Hex64Text $groupScope 'ExecutableSha256' (Get-RequiredProperty $group 'ExecutableSha256' $groupScope)
    if ($executableSha -cne $OracleSha256.ToUpperInvariant()) {
        throw "$groupScope.ExecutableSha256 disagrees with OracleExecutableSha256"
    }

    foreach ($aggregateName in @('P95RelativeDifference', 'P95AbsoluteDifferenceMs', 'MedianRelativeDifference', 'MedianAbsoluteDifferenceMs', 'MaxAbsoluteDifferenceMs')) {
        $aggregateState = Get-PropertyState $group $aggregateName
        $aggregateNumber = if ($aggregateState.Exists) { Get-FiniteNumber $aggregateState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $aggregateNumber.Ok -or $aggregateNumber.Value -lt 0.0) {
            throw "$groupScope.$aggregateName missing or invalid"
        }
    }

    $rawState = Get-PropertyState $group 'RawSamples'
    if (-not $rawState.Exists -or $null -eq $rawState.Value) {
        throw "$groupScope.RawSamples missing"
    }
    $rawSamples = @($rawState.Value)
    if ($rawSamples.Count -ne $ExpectedSamples) {
        throw "$groupScope.RawSamples count=$($rawSamples.Count), expected $ExpectedSamples"
    }
    $warmupState = Get-PropertyState $group 'WarmupSamples'
    if (-not $warmupState.Exists -or $null -eq $warmupState.Value) {
        throw "$groupScope.WarmupSamples missing"
    }
    $warmupSamples = @($warmupState.Value)
    if ($warmupSamples.Count -ne $ExpectedWarmups) {
        throw "$groupScope.WarmupSamples count=$($warmupSamples.Count), expected $ExpectedWarmups"
    }
    for ($index = 0; $index -lt $warmupSamples.Count; $index++) {
        $expectedWarmupOrder = if (($index % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
        [void](Assert-NoiseRawSample $warmupSamples[$index] $index $expectedWarmupOrder 'warmup' "$groupScope.WarmupSamples")
    }

    $absoluteValues = [System.Collections.Generic.List[double]]::new()
    $relativeValues = [System.Collections.Generic.List[double]]::new()
    for ($index = 0; $index -lt $rawSamples.Count; $index++) {
        $expectedOrder = if ((($ExpectedWarmups + $index) % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
        $sampleValues = Assert-NoiseRawSample $rawSamples[$index] $index $expectedOrder 'measured' "$groupScope.RawSamples"
        $absoluteValues.Add($sampleValues.Absolute)
        $relativeValues.Add($sampleValues.Relative)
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
        $tolerance = if ($field.EndsWith('Ms')) { 1e-4 } else { 1e-6 }
        Assert-CloseNumber $groupScope $field (Get-RequiredProperty $group $field $groupScope) $computed[$field] $tolerance 1e-6
    }
    if ($computed['P95AbsoluteDifferenceMs'] -gt $computed['MaxAbsoluteDifferenceMs']) {
        throw "$groupScope p95 exceeds max"
    }
}

function Assert-MetricSummary {
    param([object]$Metric, [string]$Scope, [switch]$RequirePositiveMedian)
    if ($null -eq $Metric) { throw "$Scope missing" }
    $values = @{}
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        $state = Get-PropertyState $Metric $field
        $number = if ($state.Exists) { Get-FiniteNumber $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $number.Ok -or $number.Value -lt 0.0) { throw "$Scope.$field missing or invalid" }
        $values[$field] = $number.Value
    }
    if ($RequirePositiveMedian -and $values['Median'] -le 0.0) { throw "$Scope.Median must be positive" }
    if ($values['Max'] -lt $values['Min']) { throw "$Scope.Max < Min" }
    $span = [Math]::Max(1.0, [Math]::Abs($values['Max']))
    foreach ($middle in @('Median', 'Mean')) {
        if ($values[$middle] -lt ($values['Min'] - 1e-9 * $span) -or $values[$middle] -gt ($values['Max'] + 1e-9 * $span)) {
            throw "$Scope.$middle is outside Min/Max"
        }
    }
    return [pscustomobject]$values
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

function Assert-HarnessIdentity {
    param([object]$Summary, [string]$Scope)
    $schemaState = Get-PropertyState $Summary 'HarnessSchemaVersion'
    $schemaNumber = if ($schemaState.Exists) { Get-StrictInteger $schemaState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $schemaNumber.Ok -or $schemaNumber.Value -ne $requiredHarnessSchemaVersion) {
        throw "$Scope.HarnessSchemaVersion must be $requiredHarnessSchemaVersion"
    }
    $timingState = Get-PropertyState $Summary 'TimingProtocolVersion'
    $timingNumber = if ($timingState.Exists) { Get-StrictInteger $timingState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $timingNumber.Ok -or $timingNumber.Value -ne $requiredTimingProtocolVersion) {
        throw "$Scope.TimingProtocolVersion must be $requiredTimingProtocolVersion"
    }
    foreach ($spec in @(
        @('HarnessExecutableSha256', $expectedHarness, $harness),
        @('HarnessDllSha256', $expectedHarnessDll, $harnessDll),
        @('HarnessDepsSha256', $expectedHarnessDeps, $harnessDeps),
        @('HarnessRuntimeConfigSha256', $expectedHarnessRuntimeConfig, $harnessRuntimeConfig)
    )) {
        $sha = Assert-Hex64Text $Scope $spec[0] (Get-RequiredProperty $Summary $spec[0] $Scope)
        if ($sha -cne $spec[1].ToUpperInvariant()) { throw "$Scope.$($spec[0]) mismatch" }
        $bytesField = $spec[0].Replace('Sha256', 'Bytes')
        $bytesState = Get-PropertyState $Summary $bytesField
        $bytesNumber = if ($bytesState.Exists) { Get-StrictInteger $bytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $bytesNumber.Ok -or $bytesNumber.Value -ne (Get-Item -LiteralPath $spec[2]).Length) {
            throw "$Scope.$bytesField mismatch"
        }
    }
    $mvidState = Get-PropertyState $Summary 'HarnessAssemblyMvid'
    $mvid = if ($mvidState.Exists) { [string]$mvidState.Value } else { '' }
    $parsedGuid = [Guid]::Empty
    if ([string]::IsNullOrWhiteSpace($mvid) -or -not [Guid]::TryParse($mvid, [ref]$parsedGuid)) {
        throw "$Scope.HarnessAssemblyMvid invalid"
    }
    foreach ($textField in @('HarnessSourceCommit', 'HarnessInformationalVersion', 'HarnessAssemblyVersion')) {
        $textState = Get-PropertyState $Summary $textField
        if (-not $textState.Exists -or [string]::IsNullOrWhiteSpace([string]$textState.Value)) {
            throw "$Scope.$textField missing"
        }
    }
    $frequencyState = Get-PropertyState $Summary 'StopwatchFrequencyHz'
    $frequencyNumber = if ($frequencyState.Exists) { Get-StrictInteger $frequencyState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $frequencyNumber.Ok -or $frequencyNumber.Value -le 0) {
        throw "$Scope.StopwatchFrequencyHz invalid"
    }
    $unchangedState = Get-PropertyState $Summary 'HarnessIdentityUnchangedDuringRun'
    if (-not $unchangedState.Exists -or $unchangedState.Value -isnot [bool] -or -not $unchangedState.Value) {
        throw "$Scope.HarnessIdentityUnchangedDuringRun must be true"
    }
    $reportedSourceCommit = [string](Get-RequiredProperty $Summary 'HarnessSourceCommit' $Scope)
    $reportedInformationalVersion = [string](Get-RequiredProperty $Summary 'HarnessInformationalVersion' $Scope)
    $reportedAssemblyVersion = [string](Get-RequiredProperty $Summary 'HarnessAssemblyVersion' $Scope)
    $expectedIdentity = Get-PinnedHarnessIdentity $harnessDll
    if ($parsedGuid -ne [Guid]::Parse([string]$expectedIdentity.AssemblyMvid)) {
        throw "$Scope.HarnessAssemblyMvid differs from pinned DLL metadata"
    }
    if ($reportedAssemblyVersion -cne [string]$expectedIdentity.AssemblyVersion) {
        throw "$Scope.HarnessAssemblyVersion differs from pinned DLL metadata"
    }
    if ($reportedSourceCommit -cne [string]$expectedIdentity.SourceCommit) {
        throw "$Scope.HarnessSourceCommit differs from pinned DLL metadata"
    }
    if ($reportedInformationalVersion -cne [string]$expectedIdentity.InformationalVersion) {
        throw "$Scope.HarnessInformationalVersion differs from pinned DLL metadata"
    }
    if ([int64]$frequencyNumber.Value -ne [int64]$expectedIdentity.StopwatchFrequencyHz) {
        throw "$Scope.StopwatchFrequencyHz differs from trusted host Stopwatch.Frequency"
    }
    return [pscustomobject]@{
        HarnessSchemaVersion = [int]$schemaNumber.Value
        TimingProtocolVersion = [int]$timingNumber.Value
        HarnessAssemblyMvid = $mvid
        HarnessSourceCommit = $reportedSourceCommit
        HarnessInformationalVersion = $reportedInformationalVersion
        HarnessAssemblyVersion = $reportedAssemblyVersion
        StopwatchFrequencyHz = [int64]$frequencyNumber.Value
    }
}

function Assert-HarnessSummary {
    param(
        [object]$Summary,
        [string]$GroupName,
        [string]$OracleExe,
        [string]$CandidateExe,
        [string]$OracleSha,
        [string]$CandidateSha
    )
    if ($null -eq $Summary) { throw "$GroupName summary contains null" }
    $scope = "$GroupName summary"

    $identity = Assert-HarnessIdentity $Summary $scope

    $statusState = Get-PropertyState $Summary 'Status'
    if (-not $statusState.Exists -or [string]$statusState.Value -cne 'pass') { throw "$scope Status must be pass" }
    $passedState = Get-PropertyState $Summary 'Passed'
    if (-not $passedState.Exists -or $passedState.Value -isnot [bool] -or -not $passedState.Value) { throw "$scope Passed must be true" }
    $failureState = Get-PropertyState $Summary 'Failure'
    if ($failureState.Exists -and $null -ne $failureState.Value -and -not [string]::IsNullOrWhiteSpace([string]$failureState.Value)) {
        throw "$scope Failure is non-empty: $($failureState.Value)"
    }
    foreach ($falseFlag in @('TimedOut', 'RuntimeBudgetExceeded', 'MemoryLimitExceeded', 'ServerGc', 'CandidateUsesDotnet')) {
        $state = Get-PropertyState $Summary $falseFlag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or $state.Value) { throw "$scope $falseFlag must be false" }
    }
    foreach ($trueFlag in @('OraclePayloadUnchangedDuringRun', 'CandidatePayloadUnchangedDuringRun')) {
        $state = Get-PropertyState $Summary $trueFlag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or -not $state.Value) { throw "$scope $trueFlag must be true" }
    }

    $samplesState = Get-PropertyState $Summary 'Samples'
    $samplesNumber = if ($samplesState.Exists) { Get-StrictInteger $samplesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $requiredSamples) { throw "$scope Samples must be $requiredSamples" }
    $warmupsState = Get-PropertyState $Summary 'Warmups'
    $warmupsNumber = if ($warmupsState.Exists) { Get-StrictInteger $warmupsState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $warmupsNumber.Ok -or $warmupsNumber.Value -ne $requiredWarmups) { throw "$scope Warmups must be $requiredWarmups" }

    foreach ($budgetSpec in @(
        @('TimeoutMs', [int64]$expectedTimeoutMs),
        @('MaxRuntimeMs', [int64]$expectedMaxRuntimeMs),
        @('ProcessMemoryLimitBytes', $expectedProcessMemoryLimitBytes),
        @('JobMemoryLimitBytes', $expectedJobMemoryLimitBytes)
    )) {
        $state = Get-PropertyState $Summary $budgetSpec[0]
        $number = if ($state.Exists) { Get-StrictInteger $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        if (-not $number.Ok -or $number.Value -ne $budgetSpec[1]) { throw "$scope $($budgetSpec[0]) must be $($budgetSpec[1])" }
    }

    $timestampState = Get-PropertyState $Summary 'TimestampUtc'
    if (-not $timestampState.Exists -or $null -eq $timestampState.Value) { throw "$scope TimestampUtc missing" }
    try { [void][DateTimeOffset]::Parse([string]$timestampState.Value, [Globalization.CultureInfo]::InvariantCulture) }
    catch { throw "$scope TimestampUtc invalid" }

    foreach ($pathSpec in @(
        @('OracleExecutable', $OracleExe, 'OracleExecutableSha256', $OracleSha),
        @('CandidateExecutable', $CandidateExe, 'CandidateExecutableSha256', $CandidateSha)
    )) {
        $pathState = Get-PropertyState $Summary $pathSpec[0]
        if (-not $pathState.Exists -or [string]::IsNullOrWhiteSpace([string]$pathState.Value)) { throw "$scope $($pathSpec[0]) missing" }
        $reportedPath = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([string]$pathState.Value))
        $expectedPath = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($pathSpec[1]))
        if (-not [string]::Equals($reportedPath, $expectedPath, [StringComparison]::OrdinalIgnoreCase)) { throw "$scope $($pathSpec[0]) path mismatch" }
        $shaState = Get-PropertyState $Summary $pathSpec[2]
        $reportedSha = if ($shaState.Exists) { Assert-Sha256Text "$scope $($pathSpec[2])" ([string]$shaState.Value) } else { throw "$scope $($pathSpec[2]) missing" }
        if ($reportedSha -cne $pathSpec[3].ToUpperInvariant()) { throw "$scope $($pathSpec[2]) mismatch" }
    }
    $oracleBytesState = Get-PropertyState $Summary 'OracleExecutableBytes'
    $oracleBytesNumber = if ($oracleBytesState.Exists) { Get-StrictInteger $oracleBytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $oracleBytesNumber.Ok -or $oracleBytesNumber.Value -ne (Get-Item -LiteralPath $OracleExe).Length) { throw "$scope OracleExecutableBytes mismatch" }
    $candidateBytesState = Get-PropertyState $Summary 'CandidateExecutableBytes'
    $candidateBytesNumber = if ($candidateBytesState.Exists) { Get-StrictInteger $candidateBytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $candidateBytesNumber.Ok -or $candidateBytesNumber.Value -ne (Get-Item -LiteralPath $CandidateExe).Length) { throw "$scope CandidateExecutableBytes mismatch" }

    foreach ($digestName in @('OraclePayloadDigest', 'CandidatePayloadDigest')) {
        $digestState = Get-PropertyState $Summary $digestName
        if (-not $digestState.Exists) { throw "$scope $digestName missing" }
        [void](Assert-Sha256Text "$scope $digestName" ([string]$digestState.Value))
    }
    foreach ($payloadSpec in @(
        @('OraclePayload', $OracleExe),
        @('CandidatePayload', $CandidateExe)
    )) {
        $payloadState = Get-PropertyState $Summary $payloadSpec[0]
        if (-not $payloadState.Exists -or $null -eq $payloadState.Value) { throw "$scope $($payloadSpec[0]) missing" }
        $payloadEntries = @($payloadState.Value)
        if ($payloadEntries.Count -lt 1) { throw "$scope $($payloadSpec[0]) empty" }
        $executableLeaf = [IO.Path]::GetFileName($payloadSpec[1])
        foreach ($entry in $payloadEntries) {
            $entryNameState = Get-PropertyState $entry 'Name'
            $entrySizeState = Get-PropertyState $entry 'SizeBytes'
            $entryShaState = Get-PropertyState $entry 'Sha256'
            if (-not $entryNameState.Exists -or [string]::IsNullOrWhiteSpace([string]$entryNameState.Value)) { throw "$scope $($payloadSpec[0]) entry Name missing" }
            $entrySize = if ($entrySizeState.Exists) { Get-StrictInteger $entrySizeState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
            if (-not $entrySize.Ok -or $entrySize.Value -lt 0) { throw "$scope $($payloadSpec[0]) entry SizeBytes invalid" }
            $entrySha = if ($entryShaState.Exists) { Assert-Sha256Text "$scope $($payloadSpec[0]) entry Sha256" ([string]$entryShaState.Value) } else { throw "$scope $($payloadSpec[0]) entry Sha256 missing" }
            if ([string]::Equals([string]$entryNameState.Value, $executableLeaf, [StringComparison]::OrdinalIgnoreCase)) {
                $item = Get-Item -LiteralPath $payloadSpec[1]
                $actualSha = (Get-FileHash -LiteralPath $payloadSpec[1] -Algorithm SHA256).Hash.ToUpperInvariant()
                if ($entrySize.Value -ne $item.Length -or $entrySha -cne $actualSha) { throw "$scope $($payloadSpec[0]) executable entry disagrees with file" }
            }
        }
    }

    $workloadsState = Get-PropertyState $Summary 'Workloads'
    if (-not $workloadsState.Exists -or $null -eq $workloadsState.Value) { throw "$scope Workloads missing" }
    $workloads = @($workloadsState.Value)
    if ($workloads.Count -ne $workloadOrder.Count) { throw "$scope Workloads count must be $($workloadOrder.Count)" }
    for ($index = 0; $index -lt $workloadOrder.Count; $index++) {
        $workload = $workloads[$index]
        if ($null -eq $workload) { throw "$scope Workloads[$index] null" }
        $nameState = Get-PropertyState $workload 'Name'
        if (-not $nameState.Exists -or [string]$nameState.Value -cne $workloadOrder[$index]) { throw "$scope Workloads[$index].Name must be $($workloadOrder[$index])" }
        $workloadScope = "$scope/$($workloadOrder[$index])"
        $oracleElapsed = Assert-MetricSummary (Get-RequiredProperty $workload 'OracleElapsedMs' $workloadScope) "$workloadScope.OracleElapsedMs" -RequirePositiveMedian
        $candidateElapsed = Assert-MetricSummary (Get-RequiredProperty $workload 'CandidateElapsedMs' $workloadScope) "$workloadScope.CandidateElapsedMs" -RequirePositiveMedian
        foreach ($metricName in @('OracleCpuMs', 'CandidateCpuMs', 'OraclePeakWorkingSetBytes', 'CandidatePeakWorkingSetBytes')) {
            [void](Assert-MetricSummary (Get-RequiredProperty $workload $metricName $workloadScope) "$workloadScope.$metricName")
        }
        $expectedRatio = $candidateElapsed.Median / $oracleElapsed.Median
        $ratioState = Get-PropertyState $workload 'ElapsedRatio'
        $ratioNumber = if ($ratioState.Exists) { Get-FiniteNumber $ratioState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $ratioNumber.Ok -or $ratioNumber.Value -le 0.0 -or -not (Test-NumbersClose $ratioNumber.Value $expectedRatio 1e-9 1e-7)) { throw "$workloadScope.ElapsedRatio disagrees with medians" }
        $fingerprintState = Get-PropertyState $workload 'OutputFingerprint'
        if (-not $fingerprintState.Exists) { throw "$workloadScope.OutputFingerprint missing" }
        $workloadFingerprint = Assert-Sha256Text "$workloadScope.OutputFingerprint" ([string]$fingerprintState.Value)
        Assert-WorkloadRawSamples $workload $workloadFingerprint $workloadScope
        $workMetricsState = Get-PropertyState $workload 'WorkMetrics'
        if ($workloadOrder[$index] -eq 'version') {
            if ($workMetricsState.Exists -and $null -ne $workMetricsState.Value) { throw "$workloadScope.WorkMetrics must be absent for version" }
        }
        else {
            if (-not $workMetricsState.Exists -or $null -eq $workMetricsState.Value) { throw "$workloadScope.WorkMetrics missing" }
            foreach ($metricField in @('Modules', 'Libraries', 'TopLevelStatements', 'TypeSymbols', 'ValueSymbols', 'Diagnostics', 'EmittedFiles')) {
                $fieldState = Get-PropertyState $workMetricsState.Value $metricField
                $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
                if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) { throw "$workloadScope.WorkMetrics.$metricField invalid" }
                if ($metricField -eq 'Diagnostics' -and $fieldNumber.Value -ne 0) { throw "$workloadScope.WorkMetrics.Diagnostics must be 0" }
                if ($metricField -eq 'EmittedFiles' -and $fieldNumber.Value -le 0) { throw "$workloadScope.WorkMetrics.EmittedFiles must be > 0" }
            }
        }
    }

    $noiseState = Get-PropertyState $Summary 'NoiseControl'
    if (-not $noiseState.Exists -or $null -eq $noiseState.Value) { throw "$scope NoiseControl missing" }
    foreach ($noiseGroup in @('Version', 'Medium', 'Declarations', 'HugeFile')) {
        Assert-NoiseGroup $noiseState.Value $noiseGroup $requiredSamples $requiredWarmups $scope $OracleSha
    }
    return [pscustomobject]@{
        Identity = $identity
        WorkloadRawSamples = @{
            version = $requiredSamples; medium = $requiredSamples; declarations = $requiredSamples; 'huge-file' = $requiredSamples
        }
        WorkloadWarmupSamples = @{
            version = $requiredWarmups; medium = $requiredWarmups; declarations = $requiredWarmups; 'huge-file' = $requiredWarmups
        }
        NoiseRawSamples = @{
            version = $requiredSamples; medium = $requiredSamples; declarations = $requiredSamples; 'huge-file' = $requiredSamples
        }
        NoiseWarmupSamples = @{
            version = $requiredWarmups; medium = $requiredWarmups; declarations = $requiredWarmups; 'huge-file' = $requiredWarmups
        }
    }
}

function Write-AtomicUtf8File([string]$Path, [string]$Text) {
    $temporaryPath = Join-Path ([IO.Path]::GetDirectoryName($Path)) (([IO.Path]::GetFileName($Path)) + '.' + $PID + '.tmp')
    try {
        [IO.File]::WriteAllText($temporaryPath, $Text, [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($temporaryPath, $Path, $true)
    }
    finally {
        if (Test-Path -LiteralPath $temporaryPath) {
            try { Remove-Item -LiteralPath $temporaryPath -Force -ErrorAction SilentlyContinue } catch { }
        }
    }
}

function Write-Status([string]$State, [hashtable]$Extra = @{}) {
    if ([string]::IsNullOrWhiteSpace($statusPath)) { return }
    $rootValue = if ($null -ne $rootFull) { $rootFull } else { $Root }
    $payload = [ordered]@{
        schemaVersion = 3
        state = $State
        pid = $PID
        updatedAt = (Get-Date).ToString('o')
        root = $rootValue
        candidateSha256 = Get-Sha256OrNull $candidate
        baselineD6Sha256 = Get-Sha256OrNull $baselineD6
        baseline74Sha256 = Get-Sha256OrNull $baseline74
        baselineV040Sha256 = Get-Sha256OrNull $baselineV040
        baseline1c3fd91Sha256 = Get-Sha256OrNull $baseline1c3fd91
        harnessSha256 = Get-Sha256OrNull $harness
        harnessDllSha256 = Get-Sha256OrNull $harnessDll
        harnessDepsSha256 = Get-Sha256OrNull $harnessDeps
        harnessRuntimeConfigSha256 = Get-Sha256OrNull $harnessRuntimeConfig
        runnerSha256 = $runnerSha256
        processTreeJobSha256 = $processTreeJobSha256
        samples = $requiredSamples
        warmups = $requiredWarmups
        harnessSchemaVersion = $requiredHarnessSchemaVersion
        timingProtocolVersion = $requiredTimingProtocolVersion
        noiseGroupOrder = @($workloadOrder)
        timeoutMs = $expectedTimeoutMs
        maxRuntimeMs = $expectedMaxRuntimeMs
        processMemoryLimitBytes = $expectedProcessMemoryLimitBytes
        jobMemoryLimitBytes = $expectedJobMemoryLimitBytes
        outerTimeoutSeconds = $outerTimeoutSeconds
        outerProcessMemoryLimitBytes = $outerProcessMemoryLimitBytes
        outerJobMemoryLimitBytes = $outerJobMemoryLimitBytes
        workloadOrder = @($workloadOrder)
        runOrder = @($expectedRunNames)
        runs = @($runResults.ToArray())
    }
    foreach ($key in $Extra.Keys) { $payload[$key] = $Extra[$key] }
    $json = $payload | ConvertTo-Json -Depth 10
    Write-AtomicUtf8File $statusPath $json
}

function Test-BoundedToken([string]$Text, [string]$Token) {
    if ([string]::IsNullOrEmpty($Text) -or [string]::IsNullOrEmpty($Token)) { return $false }
    $pattern = '(?i)(?<![A-Za-z0-9_.-])' + [regex]::Escape($Token) + '(?![A-Za-z0-9_.-])'
    return [regex]::IsMatch($Text, $pattern)
}

function Get-AncestorProcessIds([object[]]$Processes, [int]$StartPid) {
    $byPid = @{}
    foreach ($proc in $Processes) {
        if ($null -ne $proc.ProcessId) {
            $byPid[[int]$proc.ProcessId] = $proc
        }
    }
    $ancestors = [System.Collections.Generic.List[int]]::new()
    $seen = [System.Collections.Generic.HashSet[int]]::new()
    [void]$seen.Add($StartPid)
    $currentPid = $StartPid
    for ($depth = 0; $depth -lt 64; $depth++) {
        if (-not $byPid.ContainsKey($currentPid)) { break }
        $parentPid = [int]$byPid[$currentPid].ParentProcessId
        if ($parentPid -le 0 -or -not $seen.Add($parentPid)) { break }
        [void]$ancestors.Add($parentPid)
        $currentPid = $parentPid
    }
    return $ancestors.ToArray()
}

function Assert-NoResidual([string]$Phase) {
    $scanError = $null
    $matchedProcesses = [System.Collections.Generic.List[object]]::new()
    $ignoredPids = @([int]$PID)
    try {
        $processes = @(Get-CimInstance -ClassName Win32_Process -ErrorAction Stop)
        if ($processes.Count -eq 0) { throw 'Win32_Process query returned no processes.' }
        $ancestorPids = @(Get-AncestorProcessIds -Processes $processes -StartPid $PID)
        $ignoredPids = @([int]$PID) + $ancestorPids
        $ignoredSet = [System.Collections.Generic.HashSet[int]]::new()
        foreach ($ignoredPid in $ignoredPids) { [void]$ignoredSet.Add([int]$ignoredPid) }

        foreach ($proc in $processes) {
            $procId = [int]$proc.ProcessId
            if ($ignoredSet.Contains($procId)) { continue }
            $name = if ($null -eq $proc.Name) { '' } else { [string]$proc.Name }
            $executablePath = if ($null -eq $proc.ExecutablePath) { '' } else { [string]$proc.ExecutablePath }
            $commandLine = if ($null -eq $proc.CommandLine) { '' } else { [string]$proc.CommandLine }
            $reasons = [System.Collections.Generic.List[string]]::new()

            if (Test-BoundedToken $commandLine $rootFull) { [void]$reasons.Add('commandLine:root') }
            if (Test-BoundedToken $executablePath $rootFull) { [void]$reasons.Add('executablePath:root') }
            foreach ($trackedPath in $trackedExecutablePaths) {
                if ([string]::Equals($executablePath, $trackedPath, [StringComparison]::OrdinalIgnoreCase)) {
                    [void]$reasons.Add("executablePath:$trackedPath")
                }
                if (Test-BoundedToken $commandLine $trackedPath) {
                    [void]$reasons.Add("commandLine:$trackedPath")
                }
            }
            foreach ($trackedName in $trackedExecutableNames) {
                if ([string]::Equals($name, $trackedName, [StringComparison]::OrdinalIgnoreCase)) {
                    $reason = "name:$trackedName"
                    if (-not $reasons.Contains($reason)) { [void]$reasons.Add($reason) }
                }
                if (Test-BoundedToken $commandLine $trackedName) {
                    $reason = "commandLine:$trackedName"
                    if (-not $reasons.Contains($reason)) { [void]$reasons.Add($reason) }
                }
            }

            if ($reasons.Count -gt 0) {
                [void]$matchedProcesses.Add([ordered]@{
                    pid = $procId
                    parentPid = [int]$proc.ParentProcessId
                    name = $name
                    executablePath = $executablePath
                    commandLine = $commandLine
                    reasons = @($reasons.ToArray())
                })
            }
        }
    }
    catch {
        $scanError = $_.Exception.Message
    }

    $matchCount = $matchedProcesses.Count
    $now = (Get-Date).ToString('o')
    $check = [ordered]@{
        phase = $Phase
        time = $now
        rootRefProcessCount = $matchCount
        processes = @($matchedProcesses.ToArray())
    }
    if (-not [string]::IsNullOrWhiteSpace($scanError)) { $check.error = $scanError }
    [void]$residualChecks.Add($check)

    $passed = [string]::IsNullOrWhiteSpace($scanError) -and $matchCount -eq 0
    $payload = [ordered]@{
        schemaVersion = 2
        time = $now
        generatedAt = $now
        root = $rootFull
        runnerPid = $PID
        runnerAlive = $true
        rootRefProcessCount = $matchCount
        processes = @($matchedProcesses.ToArray())
        ignoredProcessIds = @($ignoredPids)
        passed = $passed
        checks = @($residualChecks.ToArray())
    }
    if (-not [string]::IsNullOrWhiteSpace($scanError)) { $payload.scanError = $scanError }

    $tempResidualPath = Join-Path $rootFull ("residual-check.{0}.tmp" -f $PID)
    try {
        $json = $payload | ConvertTo-Json -Depth 10
        [IO.File]::WriteAllText($tempResidualPath, $json, [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($tempResidualPath, $residualPath, $true)
    }
    catch {
        try { if (Test-Path -LiteralPath $tempResidualPath) { Remove-Item -LiteralPath $tempResidualPath -Force } } catch { }
        throw "Failed to write residual-check.txt during '$Phase': $($_.Exception.Message)"
    }

    if (-not [string]::IsNullOrWhiteSpace($scanError)) { throw "Residual process scan failed during '$Phase': $scanError" }
    if ($matchCount -gt 0) { throw "Residual process(es) detected during '$Phase': $matchCount. See $residualPath" }
}

function Add-HarnessLog([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return }
    if ($writeLogAllowed -and -not [string]::IsNullOrWhiteSpace($logPath)) {
        Add-Content -LiteralPath $logPath -Value $Text -Encoding UTF8 -ErrorAction Stop
    }
}

function Invoke-Harness([string]$Name, [string[]]$Arguments) {
    $invokeError = $null
    $result = $null
    $invokeParameters = @{
        FilePath = $harness
        Arguments = $Arguments
        WorkingDirectory = $rootFull
        TimeoutSeconds = $outerTimeoutSeconds
        CaptureOutput = $true
        ProcessMemoryLimitBytes = $outerProcessMemoryLimitBytes
        JobMemoryLimitBytes = $outerJobMemoryLimitBytes
    }
    try {
        $result = Invoke-HiddenProcess @invokeParameters
    }
    catch {
        $invokeError = $_.Exception.Message
    }

    $logError = $null
    if ($null -ne $result) {
        try {
            $stdout = [string]$result['stdout']
            $stderr = [string]$result['stderr']
            if ($stdout.Length -gt 0) { Add-HarnessLog $stdout }
            if ($stderr.Length -gt 0) { Add-HarnessLog $stderr }
            $elapsedText = ([double]$result['elapsedMs']).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
            Add-HarnessLog ("[{0}] exitCode={1} timedOut={2} memoryLimitExceeded={3} elapsedMs={4}" -f $Name, $result['exitCode'], $result['timedOut'], $result['memoryLimitExceeded'], $elapsedText)
        }
        catch {
            $logError = $_.Exception.Message
        }
    }

    if ($null -ne $invokeError) {
        try { Add-HarnessLog ("[{0}] Invoke-HiddenProcess failed: {1}" -f $Name, $invokeError) } catch { }
        try { Assert-NoResidual "after-$Name" }
        catch { throw "$Name launch failed: $invokeError; $($_.Exception.Message)" }
        throw "$Name launch failed: $invokeError"
    }
    if ($null -ne $logError) {
        try { Assert-NoResidual "after-$Name" }
        catch { throw "$Name log write failed: $logError; $($_.Exception.Message)" }
        throw "$Name log write failed: $logError"
    }

    Assert-NoResidual "after-$Name"
    if ($result['timedOut']) { throw "$Name harness outer watchdog timed out after $outerTimeoutSeconds seconds." }
    if ($result['memoryLimitExceeded']) { throw "$Name harness outer process-tree memory limit exceeded." }
    if ([int]$result['exitCode'] -ne 0) { throw "$Name harness exit $($result['exitCode'])" }
    return $result
}

try {
    if ([string]::IsNullOrWhiteSpace($Root) -or $Root -match '^__.*__$') {
        throw "Runner root placeholder was not replaced: '$Root'."
    }
    $rootFull = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
    if ([IO.Path]::GetPathRoot($rootFull) -eq $rootFull) { throw "Runner refuses a filesystem root: $rootFull" }

    $expectedRunner = Assert-Sha256Text 'ExpectedRunnerSha256' $ExpectedRunnerSha256
    $expectedProcessTreeJob = Assert-Sha256Text 'ExpectedProcessTreeJobSha256' $ExpectedProcessTreeJobSha256
    $runnerPath = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PSCommandPath))
    $runnerDirectory = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetDirectoryName($runnerPath))
    if (-not [string]::Equals($runnerDirectory, $rootFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Runner root mismatch: script directory '$runnerDirectory' does not equal -Root '$rootFull'."
    }
    $runnerSha256 = Get-RequiredFileSha256 'runner.ps1' $runnerPath
    if ($runnerSha256 -cne $expectedRunner) { throw 'runner.ps1 hash mismatch.' }
    $processTreeJob = Join-Path $rootFull 'process-tree-job.ps1'
    $processTreeJobSha256 = Get-RequiredFileSha256 'process-tree-job.ps1' $processTreeJob
    if ($processTreeJobSha256 -cne $expectedProcessTreeJob) { throw 'process-tree-job.ps1 hash mismatch.' }
    $helperText = Get-Content -Raw -LiteralPath $processTreeJob -Encoding UTF8
    if ($helperText -notmatch 'CreateNoWindow\s*=\s*\$true' -or $helperText -notmatch 'TerminateJobObject' -or $helperText -notmatch 'function\s+Stop-ProcessTreeBounded' -or $helperText -notmatch 'function\s+Invoke-HiddenProcess') {
        throw 'process-tree-job.ps1 does not expose the required hidden-process Job Object implementation.'
    }
    . $processTreeJob

    $statusPath = Join-Path $rootFull 'status.json'
    $logPath = Join-Path $rootFull 'run.log'
    $residualPath = Join-Path $rootFull 'residual-check.txt'
    $candidate = Join-Path $rootFull 'bin\candidate.exe'
    $baselineD6 = Join-Path $rootFull 'bin\baseline-d6e723b.exe'
    $baseline74 = Join-Path $rootFull 'bin\baseline-74cf97b.exe'
    $baselineV040 = Join-Path $rootFull 'bin\baseline-v040.exe'
    $baseline1c3fd91 = Join-Path $rootFull 'bin\baseline-1c3fd91.exe'
    $harness = Join-Path $rootFull 'harness\tscs-harness.exe'
    $harnessDll = Join-Path $rootFull 'harness\tscs-harness.dll'
    $harnessDeps = Join-Path $rootFull 'harness\tscs-harness.deps.json'
    $harnessRuntimeConfig = Join-Path $rootFull 'harness\tscs-harness.runtimeconfig.json'
    $reportRoot = Join-Path $rootFull 'report'
    $trackedExecutablePaths = @($candidate, $baselineD6, $baseline74, $baselineV040, $baseline1c3fd91, $harness)
    $trackedExecutableNames = @($trackedExecutablePaths | ForEach-Object { [IO.Path]::GetFileName($_) } | Select-Object -Unique)

    foreach ($stalePath in @($statusPath, $logPath, $residualPath)) {
        if (Test-Path -LiteralPath $stalePath) {
            $writeStatusAllowed = $false
            $writeLogAllowed = $false
            throw "Fresh-root guard rejected existing file: $stalePath"
        }
    }

    $pins = @(
        @{ Name = 'candidate'; Path = $candidate; Expected = $expectedCandidate },
        @{ Name = 'baselineD6'; Path = $baselineD6; Expected = $expectedBaselineD6 },
        @{ Name = 'baseline74'; Path = $baseline74; Expected = $expectedBaseline74 },
        @{ Name = 'baselineV040'; Path = $baselineV040; Expected = $expectedBaselineV040 },
        @{ Name = 'baseline1c3fd91'; Path = $baseline1c3fd91; Expected = $expectedBaseline1c3fd91 },
        @{ Name = 'harness'; Path = $harness; Expected = $expectedHarness },
        @{ Name = 'harnessDll'; Path = $harnessDll; Expected = $expectedHarnessDll },
        @{ Name = 'harnessDeps'; Path = $harnessDeps; Expected = $expectedHarnessDeps },
        @{ Name = 'harnessRuntimeConfig'; Path = $harnessRuntimeConfig; Expected = $expectedHarnessRuntimeConfig }
    )

    function Assert-PinnedFiles {
        foreach ($pin in $pins) {
            if ($pin.Expected -notmatch '^[0-9A-Fa-f]{64}$') { throw "$($pin.Name) expected SHA-256 is not normalized 64-hex." }
            if (-not (Test-Path -LiteralPath $pin.Path -PathType Leaf)) { throw "$($pin.Name) not found: $($pin.Path)" }
            if ((Get-Item -LiteralPath $pin.Path).Length -le 0) { throw "$($pin.Name) is empty: $($pin.Path)" }
            $actual = (Get-FileHash -LiteralPath $pin.Path -Algorithm SHA256).Hash.ToUpperInvariant()
            if ($actual -ne $pin.Expected.ToUpperInvariant()) { throw "$($pin.Name) hash mismatch." }
        }
    }

    $startLoad = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
    Write-Status 'running' @{ startedAt = $startedAt; startLoadPercent = $startLoad; step = 'verify-hashes' }
    Assert-PinnedFiles
    if ($null -eq $startLoad) { throw '3800X start CPU load could not be measured.' }
    if ([double]$startLoad -gt 20) { throw "3800X is not quiet at start: CPU=$startLoad" }
    if (Test-Path -LiteralPath $reportRoot) {
        if (@(Get-ChildItem -LiteralPath $reportRoot -Force).Count -gt 0) { throw "Report directory already contains data; use a fresh root: $reportRoot" }
    }
    else {
        New-Item -ItemType Directory -Force -Path $reportRoot | Out-Null
    }
    Assert-NoResidual 'start'

    $common = @(
        '--warmups', [string]$requiredWarmups,
        '--samples', [string]$requiredSamples,
        '--filter', '^(version|medium|declarations|huge-file)$',
        '--timeout-ms', [string]$expectedTimeoutMs,
        '--max-runtime-ms', [string]$expectedMaxRuntimeMs,
        '--process-memory-limit-mib', '2048',
        '--job-memory-limit-mib', '4096'
    )
    $runs = @(
        @('1c3fd91-forward', $baseline1c3fd91, $candidate, $expectedBaseline1c3fd91, $expectedCandidate),
        @('1c3fd91-reverse', $candidate, $baseline1c3fd91, $expectedCandidate, $expectedBaseline1c3fd91),
        @('d6-forward', $baselineD6, $candidate, $expectedBaselineD6, $expectedCandidate),
        @('d6-reverse', $candidate, $baselineD6, $expectedCandidate, $expectedBaselineD6),
        @('74-forward', $baseline74, $candidate, $expectedBaseline74, $expectedCandidate),
        @('74-reverse', $candidate, $baseline74, $expectedCandidate, $expectedBaseline74),
        @('v040-forward', $baselineV040, $candidate, $expectedBaselineV040, $expectedCandidate),
        @('v040-reverse', $candidate, $baselineV040, $expectedCandidate, $expectedBaselineV040)
    )
    if (($expectedRunNames -join ',') -cne (($runs | ForEach-Object { $_[0] }) -join ',')) {
        throw 'Runner workload group order drifted from the required eight-run sequence.'
    }

    $firstHarnessIdentity = $null
    foreach ($run in $runs) {
        Assert-PinnedFiles
        $name = $run[0]
        $oracleExe = $run[1]
        $candidateExe = $run[2]
        $oracleSha = $run[3]
        $candidateSha = $run[4]
        $outDir = Join-Path $reportRoot $name
        Write-Status 'running' @{ startedAt = $startedAt; startLoadPercent = $startLoad; step = $name; output = $outDir }
        $arguments = @('--oracle', $oracleExe, '--candidate', $candidateExe) + $common + @('--output', $outDir)
        $result = Invoke-Harness -Name $name -Arguments $arguments
        $summaryPath = Join-Path $outDir 'summary.json'
        if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) { throw "$name summary.json missing: $summaryPath" }
        try {
            $summary = Get-Content -Raw -LiteralPath $summaryPath -Encoding UTF8 | ConvertFrom-Json
        }
        catch {
            throw "$name summary.json invalid: $($_.Exception.Message)"
        }
        $summaryCheck = Assert-HarnessSummary -Summary $summary -GroupName $name -OracleExe $oracleExe -CandidateExe $candidateExe -OracleSha $oracleSha -CandidateSha $candidateSha
        if ($null -eq $firstHarnessIdentity) {
            $firstHarnessIdentity = $summaryCheck.Identity
        }
        else {
            foreach ($identityField in @('HarnessSchemaVersion', 'TimingProtocolVersion', 'HarnessAssemblyMvid', 'HarnessSourceCommit', 'HarnessInformationalVersion', 'HarnessAssemblyVersion', 'StopwatchFrequencyHz')) {
                if ([string]$summaryCheck.Identity.$identityField -cne [string]$firstHarnessIdentity.$identityField) {
                    throw "$name Harness identity $identityField changed between runs."
                }
            }
        }
        $noise = Get-RequiredProperty $summary 'NoiseControl' $name
        $workloadsByName = @{}
        foreach ($workloadItem in @($summary.Workloads)) { $workloadsByName[[string]$workloadItem.Name] = $workloadItem }
        $workloadRawVersion = @($workloadsByName['version'].RawSamples).Count
        $workloadRawMedium = @($workloadsByName['medium'].RawSamples).Count
        $workloadRawDeclarations = @($workloadsByName['declarations'].RawSamples).Count
        $workloadRawHugeFile = @($workloadsByName['huge-file'].RawSamples).Count
        $workloadWarmupVersion = @($workloadsByName['version'].WarmupSamples).Count
        $workloadWarmupMedium = @($workloadsByName['medium'].WarmupSamples).Count
        $workloadWarmupDeclarations = @($workloadsByName['declarations'].WarmupSamples).Count
        $workloadWarmupHugeFile = @($workloadsByName['huge-file'].WarmupSamples).Count
        $versionNoise = Get-RequiredProperty $noise 'Version' "$name NoiseControl"
        $mediumNoise = Get-RequiredProperty $noise 'Medium' "$name NoiseControl"
        $declarationsNoise = Get-RequiredProperty $noise 'Declarations' "$name NoiseControl"
        $hugeFileNoise = Get-RequiredProperty $noise 'HugeFile' "$name NoiseControl"
        $versionRaw = @((Get-RequiredProperty $versionNoise 'RawSamples' "$name NoiseControl.Version"))
        $mediumRaw = @((Get-RequiredProperty $mediumNoise 'RawSamples' "$name NoiseControl.Medium"))
        $declarationsRaw = @((Get-RequiredProperty $declarationsNoise 'RawSamples' "$name NoiseControl.Declarations"))
        $hugeFileRaw = @((Get-RequiredProperty $hugeFileNoise 'RawSamples' "$name NoiseControl.HugeFile"))
        $versionWarmup = @((Get-RequiredProperty $versionNoise 'WarmupSamples' "$name NoiseControl.Version"))
        $mediumWarmup = @((Get-RequiredProperty $mediumNoise 'WarmupSamples' "$name NoiseControl.Medium"))
        $declarationsWarmup = @((Get-RequiredProperty $declarationsNoise 'WarmupSamples' "$name NoiseControl.Declarations"))
        $hugeFileWarmup = @((Get-RequiredProperty $hugeFileNoise 'WarmupSamples' "$name NoiseControl.HugeFile"))
        [void]$runResults.Add([ordered]@{
            name = $name
            exitCode = [int]$result['exitCode']
            timedOut = [bool]$result['timedOut']
            memoryLimitExceeded = [bool]$result['memoryLimitExceeded']
            elapsedMs = [double]$result['elapsedMs']
            summaryStatus = [string]$summary.Status
            samples = [int]$summary.Samples
            warmups = [int]$summary.Warmups
            harnessSchemaVersion = [int]$summaryCheck.Identity.HarnessSchemaVersion
            timingProtocolVersion = [int]$summaryCheck.Identity.TimingProtocolVersion
            harnessAssemblyMvid = [string]$summaryCheck.Identity.HarnessAssemblyMvid
            harnessSourceCommit = [string]$summaryCheck.Identity.HarnessSourceCommit
            harnessInformationalVersion = [string]$summaryCheck.Identity.HarnessInformationalVersion
            harnessAssemblyVersion = [string]$summaryCheck.Identity.HarnessAssemblyVersion
            stopwatchFrequencyHz = [int64]$summaryCheck.Identity.StopwatchFrequencyHz
            workloadRawSamplesVersion = $workloadRawVersion
            workloadRawSamplesMedium = $workloadRawMedium
            workloadRawSamplesDeclarations = $workloadRawDeclarations
            workloadRawSamplesHugeFile = $workloadRawHugeFile
            workloadWarmupSamplesVersion = $workloadWarmupVersion
            workloadWarmupSamplesMedium = $workloadWarmupMedium
            workloadWarmupSamplesDeclarations = $workloadWarmupDeclarations
            workloadWarmupSamplesHugeFile = $workloadWarmupHugeFile
            noiseRawSamplesVersion = $versionRaw.Count
            noiseRawSamplesMedium = $mediumRaw.Count
            noiseRawSamplesDeclarations = $declarationsRaw.Count
            noiseRawSamplesHugeFile = $hugeFileRaw.Count
            noiseWarmupSamplesVersion = $versionWarmup.Count
            noiseWarmupSamplesMedium = $mediumWarmup.Count
            noiseWarmupSamplesDeclarations = $declarationsWarmup.Count
            noiseWarmupSamplesHugeFile = $hugeFileWarmup.Count
        })
        Write-Status 'running' @{ startedAt = $startedAt; startLoadPercent = $startLoad; step = "completed-$name"; output = $outDir }
        Assert-PinnedFiles
    }

    Assert-PinnedFiles
    Assert-NoResidual 'final'
    Write-Status 'complete' @{ startedAt = $startedAt; completedAt = (Get-Date).ToString('o'); startLoadPercent = $startLoad; report = $reportRoot }
}
catch {
    $failure = $_.Exception.Message
    if ($writeLogAllowed -and -not [string]::IsNullOrWhiteSpace($logPath)) {
        try { $_ | Out-String | Add-Content -LiteralPath $logPath } catch { }
    }
    if ($writeStatusAllowed) {
        try { Write-Status 'failed' @{ startedAt = $startedAt; failedAt = (Get-Date).ToString('o'); startLoadPercent = $startLoad; error = $failure } } catch { }
    }
    try { [Console]::Error.WriteLine($failure) } catch { }
    exit 1
}

