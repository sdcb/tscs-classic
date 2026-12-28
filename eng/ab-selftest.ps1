[CmdletBinding()]
param(
    [string]$WorkRoot = '',
    [string]$HelperPath = '',
    [switch]$KeepWorkRoot
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$scriptsDir = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($PSScriptRoot))
$scriptsLeaf = [IO.Path]::GetFileName($scriptsDir)
$repoRoot = if ([string]::Equals($scriptsLeaf, 'eng', [StringComparison]::OrdinalIgnoreCase)) {
    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetDirectoryName($scriptsDir))
}
else {
    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath((Join-Path $scriptsDir '..\..')))
}
$runnerTemplatePath = Join-Path $scriptsDir 'ab-runner-template.ps1'
$launcherTemplatePath = Join-Path $scriptsDir 'ab-launch-template.ps1'
$verifierPath = Join-Path $scriptsDir 'ab-verify-local.ps1'
$analyzerPath = Join-Path $scriptsDir 'ab-analyze.ps1'
$thresholdsExamplePath = Join-Path $scriptsDir 'ab-thresholds.example.json'
$runFinalFreezePath = Join-Path $scriptsDir 'run-final-freeze.ps1'
$helperSourcePath = if ([string]::IsNullOrWhiteSpace($HelperPath)) { Join-Path $repoRoot 'eng\process-tree-job.ps1' } else { $HelperPath }
$pwshPath = [Environment]::ProcessPath
if ([string]::IsNullOrWhiteSpace($pwshPath) -or -not [string]::Equals([IO.Path]::GetFileName($pwshPath), 'pwsh.exe', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'ab-selftest.ps1 must run under PowerShell 7 pwsh.exe.'
}
if (-not (Test-Path -LiteralPath $helperSourcePath -PathType Leaf)) {
    throw "Existing process-tree-job.ps1 not found: $helperSourcePath"
}

$workRootFull = if ([string]::IsNullOrWhiteSpace($WorkRoot)) {
    Join-Path $scriptsDir ('ab-selftest-work-' + $PID)
}
else {
    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($WorkRoot))
}
if (-not [IO.Path]::GetFileName($workRootFull).StartsWith('ab-', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Selftest work root leaf must start with 'ab-': $workRootFull"
}
if (-not $workRootFull.StartsWith($scriptsDir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Selftest work root must be inside $scriptsDir : $workRootFull"
}
if (Test-Path -LiteralPath $workRootFull) {
    throw "Selftest work root already exists; use a fresh path: $workRootFull"
}

$invariant = [Globalization.CultureInfo]::InvariantCulture
$script:CheckCount = 0
$script:PassedCount = 0
$script:FailedChecks = [System.Collections.Generic.List[string]]::new()
$script:FakeRunnerProcess = $null
$script:FailureProbeRootPid = 0
$script:FailureProbeChildPid = 0

function Assert-True {
    param([bool]$Condition, [string]$Name, [string]$Detail = '')
    $script:CheckCount++
    if ($Condition) {
        $script:PassedCount++
        Write-Output ("SELFTEST_PASS: {0}{1}" -f $Name, $(if ($Detail.Length -gt 0) { ' (' + $Detail + ')' } else { '' }))
    }
    else {
        $message = if ($Detail.Length -gt 0) { "$Name : $Detail" } else { $Name }
        $script:FailedChecks.Add($message)
        Write-Output ("SELFTEST_FAIL: {0}" -f $message)
        throw $message
    }
}

function Get-TextSha256([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))
        return ([BitConverter]::ToString($bytes)).Replace('-', '')
    }
    finally {
        $sha.Dispose()
    }
}

function Get-FileSha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToUpperInvariant()
}

function Write-TextFile([string]$Path, [string]$Text) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        [void][IO.Directory]::CreateDirectory($parent)
    }
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
}

function Write-JsonFile([string]$Path, $Object) {
    Write-TextFile $Path ($Object | ConvertTo-Json -Depth 30)
}

function Read-JsonFile([string]$Path) {
    return (Get-Content -Raw -LiteralPath $Path -Encoding UTF8 | ConvertFrom-Json)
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

function Get-HarnessAssemblyMetadata([string]$Path) {
    if (-not ('TypeScriptCS.Ab.HarnessAssemblyMetadataV1' -as [type])) {
        Add-Type -TypeDefinition $script:HarnessMetadataTypeDefinition
    }
    return [TypeScriptCS.Ab.HarnessAssemblyMetadataV1]::Read($Path)
}

function New-SyntheticHarnessAssembly([string]$Path, [string]$SourceCommit) {
    $assemblyVersion = '0.4.0.0'
    $informationalVersion = '0.4.0+' + $SourceCommit
    $suffix = [Guid]::NewGuid().ToString('N')
    $source = @"
using System.Reflection;
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$informationalVersion")]
namespace SyntheticHarness$suffix
{
    public static class Marker
    {
        public static int Value => 1;
    }
}
"@
    Add-Type -TypeDefinition $source -Language CSharp -OutputAssembly $Path -OutputType Library
}

function Copy-DirectoryTree([string]$Source, [string]$Destination) {
    [void][IO.Directory]::CreateDirectory($Destination)
    foreach ($directory in @(Get-ChildItem -LiteralPath $Source -Directory -Recurse -Force)) {
        $relative = $directory.FullName.Substring($Source.Length).TrimStart('\', '/')
        [void][IO.Directory]::CreateDirectory((Join-Path $Destination $relative))
    }
    foreach ($file in @(Get-ChildItem -LiteralPath $Source -File -Recurse -Force)) {
        $relative = $file.FullName.Substring($Source.Length).TrimStart('\', '/')
        $target = Join-Path $Destination $relative
        $parent = [IO.Path]::GetDirectoryName($target)
        if (-not [string]::IsNullOrWhiteSpace($parent)) { [void][IO.Directory]::CreateDirectory($parent) }
        [IO.File]::Copy($file.FullName, $target, $true)
    }
}

. $helperSourcePath
$helperSha = Get-FileSha256 $helperSourcePath
$helperText = Get-Content -Raw -LiteralPath $helperSourcePath -Encoding UTF8
Assert-True ($helperText -match 'CreateNoWindow\s*=\s*\$true') 'existing-helper-create-no-window'
Assert-True ($helperText -match 'function\s+Stop-ProcessTreeBounded' -and $helperText -match 'function\s+Invoke-HiddenProcess' -and $helperText -match 'TerminateJobObject') 'existing-helper-job-tree-kill'

function Assert-ParseClean([string]$Name, [string]$Path) {
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
    Assert-True ($errors.Count -eq 0) ("parse-" + $Name) ("tokens=" + $tokens.Count)
}

function Invoke-TestPwsh {
    param(
        [Parameter(Mandatory = $true)][string]$ScriptPath,
        [string[]]$ScriptArguments = @(),
        [int]$TimeoutSeconds = 90
    )
    $arguments = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath) + $ScriptArguments
    $invokeParameters = @{
        FilePath = $pwshPath
        Arguments = $arguments
        WorkingDirectory = $repoRoot
        TimeoutSeconds = $TimeoutSeconds
        CaptureOutput = $true
        ProcessMemoryLimitBytes = 0
        JobMemoryLimitBytes = 0
    }
    return Invoke-HiddenProcess @invokeParameters
}

function Get-IntResult([hashtable]$Result) {
    return [int]$Result['exitCode']
}

function Get-CombinedOutput([hashtable]$Result) {
    return ([string]$Result['stdout']) + [Environment]::NewLine + ([string]$Result['stderr'])
}

function Get-MetricSummaryFromValues([double[]]$Values) {
    if ($null -eq $Values -or $Values.Count -eq 0) { throw 'At least one metric value is required.' }
    $sorted = @($Values | Sort-Object)
    $sum = 0.0
    foreach ($value in $Values) { $sum += [double]$value }
    $middle = [int][Math]::Floor($sorted.Count / 2)
    $median = if (($sorted.Count % 2) -eq 1) { [double]$sorted[$middle] } else { ([double]$sorted[$middle - 1] + [double]$sorted[$middle]) / 2.0 }
    return [ordered]@{
        Median = $median
        Mean = $sum / [double]$sorted.Count
        Min = [double]$sorted[0]
        Max = [double]$sorted[$sorted.Count - 1]
    }
}

function New-NoiseRawSample([int]$Index, [string]$Phase, [string]$Order, [double]$BaseElapsed, [double]$Step) {
    $absolute = $Step * ($Index + 1)
    $first = $BaseElapsed
    $second = $first + $absolute
    $relative = $absolute / $first
    $oracleFirst = $Order -eq 'oracle-first'
    return [ordered]@{
        Iteration = $Index
        Phase = $Phase
        Order = $Order
        FirstBackend = if ($oracleFirst) { 'oracle' } else { 'control' }
        SecondBackend = if ($oracleFirst) { 'control' } else { 'oracle' }
        FirstElapsedMs = $first
        SecondElapsedMs = $second
        FirstCpuMs = 1.25 + (($Index % 4) * 0.25)
        SecondCpuMs = 1.25 + (($Index % 4) * 0.25)
        FirstPeakWorkingSetBytes = [int64](10485760 + ($Index * 1024))
        SecondPeakWorkingSetBytes = [int64](10485760 + ($Index * 1024))
        FirstJobAttachMs = 0.05 + ($Index * 0.0001)
        SecondJobAttachMs = 0.05 + ($Index * 0.0001)
        FirstPostExitCleanupMs = 0.02 + ($Index * 0.00005)
        SecondPostExitCleanupMs = 0.02 + ($Index * 0.00005)
        AbsoluteDifferenceMs = $absolute
        RelativeDifference = $relative
    }
}

function New-NoiseGroup([string]$Kind, [string]$OracleSha) {
    $baseElapsed = if ($Kind -eq 'Version') { 10.0 } else { 20.0 }
    $step = if ($Kind -eq 'Version') { 0.05 } else { 0.10 }
    $rawSamples = [System.Collections.Generic.List[object]]::new()
    $absolutes = [System.Collections.Generic.List[double]]::new()
    $relatives = [System.Collections.Generic.List[double]]::new()
    for ($index = 0; $index -lt 31; $index++) {
        $order = if (((9 + $index) % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
        $sample = New-NoiseRawSample $index 'measured' $order $baseElapsed $step
        $rawSamples.Add($sample)
        $absolutes.Add([double]$sample.AbsoluteDifferenceMs)
        $relatives.Add([double]$sample.RelativeDifference)
    }
    $warmupSamples = [System.Collections.Generic.List[object]]::new()
    for ($index = 0; $index -lt 9; $index++) {
        $order = if (($index % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
        $warmupSamples.Add((New-NoiseRawSample $index 'warmup' $order $baseElapsed $step))
    }
    $absolutes.Sort()
    $relatives.Sort()
    $p95Index = [int]([Math]::Ceiling($absolutes.Count * 0.95) - 1)
    return [ordered]@{
        Samples = 31
        P95RelativeDifference = $relatives[$p95Index]
        P95AbsoluteDifferenceMs = $absolutes[$p95Index]
        MedianRelativeDifference = $relatives[15]
        MedianAbsoluteDifferenceMs = $absolutes[15]
        MaxAbsoluteDifferenceMs = $absolutes[30]
        RawSamples = @($rawSamples.ToArray())
        WarmupSamples = @($warmupSamples.ToArray())
        ControlRole = 'oracle'
        ExecutableSha256 = $OracleSha
    }
}

function New-WorkloadRawPair {
    param(
        [int]$Iteration,
        [string]$Phase,
        [string]$Order,
        [string]$WorkloadName,
        [string]$Fingerprint,
        [double]$OracleElapsedMs,
        [double]$CandidateElapsedMs
    )
    $oracleFirst = $Order -eq 'oracle-first'
    $stdoutSha = Get-TextSha256 ("synthetic-stdout-$WorkloadName")
    $stderrSha = Get-TextSha256 ("synthetic-stderr-$WorkloadName")
    $artifactsSha = Get-TextSha256 ("synthetic-artifacts-$WorkloadName")
    return [ordered]@{
        Iteration = $Iteration
        Phase = $Phase
        Order = $Order
        FirstBackend = if ($oracleFirst) { 'oracle' } else { 'candidate' }
        SecondBackend = if ($oracleFirst) { 'candidate' } else { 'oracle' }
        FirstExitCode = 0
        SecondExitCode = 0
        FirstElapsedMs = if ($oracleFirst) { $OracleElapsedMs } else { $CandidateElapsedMs }
        SecondElapsedMs = if ($oracleFirst) { $CandidateElapsedMs } else { $OracleElapsedMs }
        FirstCpuMs = 1.5
        SecondCpuMs = 1.5
        FirstPeakWorkingSetBytes = [int64]33554432
        SecondPeakWorkingSetBytes = [int64]33554432
        FirstJobAttachMs = 0.05
        SecondJobAttachMs = 0.05
        FirstPostExitCleanupMs = 0.02
        SecondPostExitCleanupMs = 0.02
        FirstOutputFingerprint = $Fingerprint
        SecondOutputFingerprint = $Fingerprint
        FirstStdoutSha256 = $stdoutSha
        SecondStdoutSha256 = $stdoutSha
        FirstStderrSha256 = $stderrSha
        SecondStderrSha256 = $stderrSha
        FirstArtifactsDigest = $artifactsSha
        SecondArtifactsDigest = $artifactsSha
        OracleElapsedMs = $OracleElapsedMs
        CandidateElapsedMs = $CandidateElapsedMs
        PairEquivalent = $true
    }
}

function New-SyntheticRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$Variant = 'base',
        [hashtable]$TargetOverrides = @{},
        [string]$InconclusivePair = ''
    )
    [void][IO.Directory]::CreateDirectory($Path)
    $binDir = Join-Path $Path 'bin'
    $harnessDir = Join-Path $Path 'harness'
    $reportDir = Join-Path $Path 'report'
    [void][IO.Directory]::CreateDirectory($binDir)
    [void][IO.Directory]::CreateDirectory($harnessDir)
    [void][IO.Directory]::CreateDirectory($reportDir)

    $fileContents = @{
        'candidate' = "synthetic-candidate-$Variant"
        '1c3fd91' = "synthetic-baseline-1c3fd91-$Variant"
        'd6' = "synthetic-baseline-d6-$Variant"
        '74' = "synthetic-baseline-74-$Variant"
        'v040' = "synthetic-baseline-v040-$Variant"
    }
    $fileNames = @{
        candidate = 'candidate.exe'
        '1c3fd91' = 'baseline-1c3fd91.exe'
        d6 = 'baseline-d6e723b.exe'
        '74' = 'baseline-74cf97b.exe'
        v040 = 'baseline-v040.exe'
    }
    $binaryPaths = @{}
    $binaryHashes = @{}
    $binarySizes = @{}
    foreach ($key in @('candidate', '1c3fd91', 'd6', '74', 'v040')) {
        $binaryPath = Join-Path $binDir $fileNames[$key]
        Write-TextFile $binaryPath $fileContents[$key]
        $binaryPaths[$key] = $binaryPath
        $binaryHashes[$key] = Get-FileSha256 $binaryPath
        $binarySizes[$key] = [int64](Get-Item -LiteralPath $binaryPath).Length
    }

    $harnessNames = @('tscs-harness.exe', 'tscs-harness.dll', 'tscs-harness.deps.json', 'tscs-harness.runtimeconfig.json')
    $harnessHashes = @{}
    $harnessSizes = @{}
    $harnessSourceCommit = '8d03760' + ('0' * 33)
    foreach ($harnessName in $harnessNames) {
        $harnessPath = Join-Path $harnessDir $harnessName
        if ($harnessName -eq 'tscs-harness.dll') {
            New-SyntheticHarnessAssembly $harnessPath $harnessSourceCommit
        }
        else {
            Write-TextFile $harnessPath ("synthetic-harness-$harnessName-$Variant")
        }
        $harnessHashes[$harnessName] = Get-FileSha256 $harnessPath
        $harnessSizes[$harnessName] = [int64](Get-Item -LiteralPath $harnessPath).Length
    }
    $harnessMetadata = Get-HarnessAssemblyMetadata (Join-Path $harnessDir 'tscs-harness.dll')
    $harnessMvid = [Guid]::Parse([string]$harnessMetadata[0]).ToString('D')
    $harnessAssemblyVersion = [string]$harnessMetadata[1]
    $harnessInformationalVersion = [string]$harnessMetadata[2]
    $plusIndex = $harnessInformationalVersion.IndexOf('+')
    $harnessSourceCommit = if ($plusIndex -ge 0 -and $plusIndex + 1 -lt $harnessInformationalVersion.Length) {
        $harnessInformationalVersion.Substring($plusIndex + 1).Trim()
    }
    else {
        'unknown'
    }
    $stopwatchFrequencyHz = [int64][Diagnostics.Stopwatch]::Frequency

    $rootHelperPath = Join-Path $Path 'process-tree-job.ps1'
    [IO.File]::Copy($helperSourcePath, $rootHelperPath, $true)
    $rootHelperSha = Get-FileSha256 $rootHelperPath

    $templateText = Get-Content -Raw -LiteralPath $runnerTemplatePath -Encoding UTF8
    $replacements = [ordered]@{
        '__ROOT__' = $Path
        '__EXPECTED_CANDIDATE__' = $binaryHashes['candidate']
        '__EXPECTED_BASED6__' = $binaryHashes['d6']
        '__EXPECTED_BASE74__' = $binaryHashes['74']
        '__EXPECTED_BASEV040__' = $binaryHashes['v040']
        '__EXPECTED_BASE1C3FD91__' = $binaryHashes['1c3fd91']
        '__EXPECTED_HARNESS__' = $harnessHashes['tscs-harness.exe']
        '__EXPECTED_HARNESS_DLL__' = $harnessHashes['tscs-harness.dll']
        '__EXPECTED_HARNESS_DEPS__' = $harnessHashes['tscs-harness.deps.json']
        '__EXPECTED_HARNESS_RUNTIMECONFIG__' = $harnessHashes['tscs-harness.runtimeconfig.json']
    }
    $runnerText = $templateText
    foreach ($token in $replacements.Keys) {
        $runnerText = $runnerText.Replace($token, [string]$replacements[$token])
    }
    if ($runnerText -match '__[A-Z0-9_]+__') {
        throw "Generated synthetic runner still contains placeholders in $Path"
    }
    $runnerPath = Join-Path $Path 'runner.ps1'
    Write-TextFile $runnerPath $runnerText
    $runnerSha = Get-FileSha256 $runnerPath

    $rootLauncherPath = Join-Path $Path 'ab-launch-template.ps1'
    [IO.File]::Copy($launcherTemplatePath, $rootLauncherPath, $true)
    $launcherSha = Get-FileSha256 $rootLauncherPath

    $workloadOrder = @('version', 'medium', 'declarations', 'huge-file')
    $runNames = @(
        '1c3fd91-forward', '1c3fd91-reverse',
        'd6-forward', 'd6-reverse',
        '74-forward', '74-reverse',
        'v040-forward', 'v040-reverse'
    )
    $workMetricsByWorkload = @{
        medium = [ordered]@{ Modules = 64; Libraries = 0; TopLevelStatements = 3072; TypeSymbols = 1536; ValueSymbols = 1536; Diagnostics = 0; EmittedFiles = 128 }
        declarations = [ordered]@{ Modules = 65; Libraries = 0; TopLevelStatements = 3075; TypeSymbols = 1539; ValueSymbols = 1536; Diagnostics = 0; EmittedFiles = 65 }
        'huge-file' = [ordered]@{ Modules = 1; Libraries = 0; TopLevelStatements = 16384; TypeSymbols = 0; ValueSymbols = 16384; Diagnostics = 0; EmittedFiles = 2 }
    }
    $fingerprints = @{}
    foreach ($workloadName in $workloadOrder) {
        $fingerprints[$workloadName] = Get-TextSha256 ("synthetic-fingerprint-$workloadName")
    }
    $targets = @{
        '1c3fd91|version' = 0.99
        '1c3fd91|medium' = 0.99
        '1c3fd91|declarations' = 0.99
        '1c3fd91|huge-file' = 0.99
        'd6|version' = 1.00
        'd6|medium' = 1.01
        'd6|declarations' = 1.00
        'd6|huge-file' = 1.00
        '74|version' = 0.99
        '74|medium' = 0.99
        '74|declarations' = 0.99
        '74|huge-file' = 1.02
        'v040|version' = 1.00
        'v040|medium' = 1.00
        'v040|declarations' = 1.00
        'v040|huge-file' = 1.00
    }
    foreach ($overrideKey in $TargetOverrides.Keys) {
        $targets[[string]$overrideKey] = [double]$TargetOverrides[$overrideKey]
    }
    if (-not [string]::IsNullOrWhiteSpace($InconclusivePair)) {
        $targets[$InconclusivePair] = 1.049
    }
    $noisyRaw = $Variant -like '*noisy*'

    foreach ($baseline in @('1c3fd91', 'd6', '74', 'v040')) {
        foreach ($direction in @('forward', 'reverse')) {
            $groupName = "$baseline-$direction"
            $oracleKey = if ($direction -eq 'forward') { $baseline } else { 'candidate' }
            $candidateKey = if ($direction -eq 'forward') { 'candidate' } else { $baseline }
            $oracleSha = $binaryHashes[$oracleKey]
            $candidateSha = $binaryHashes[$candidateKey]
            $workloads = [System.Collections.Generic.List[object]]::new()
            foreach ($workloadName in $workloadOrder) {
                $folded = [double]$targets["$baseline|$workloadName"]
                $oracleMedian = if ($direction -eq 'forward') { 100.0 } else { 100.0 * $folded }
                $candidateMedian = if ($direction -eq 'forward') { 100.0 * $folded } else { 100.0 }
                $measuredPairs = [System.Collections.Generic.List[object]]::new()
                $warmupPairs = [System.Collections.Generic.List[object]]::new()
                $oracleValues = [System.Collections.Generic.List[double]]::new()
                $candidateValues = [System.Collections.Generic.List[double]]::new()
                for ($index = 0; $index -lt 31; $index++) {
                    $offset = if ($noisyRaw) { ($index - 15) * 0.5 } else { 0.0 }
                    $oracleElapsed = $oracleMedian + $offset
                    $candidateElapsed = $candidateMedian + $offset
                    if ($InconclusivePair -ceq "$baseline|$workloadName") {
                        # 16/31 samples sit at 1.049 and 15/31 above 1.05: the point
                        # estimate passes, while Order-stratified bootstrap tails cross 1.05.
                        $wideElapsed = if ($index -lt 16) { 104.9 } else { 107.0 }
                        if ($direction -eq 'forward') {
                            $oracleElapsed = 100.0
                            $candidateElapsed = $wideElapsed
                        }
                        else {
                            $oracleElapsed = $wideElapsed
                            $candidateElapsed = 100.0
                        }
                    }
                    $order = if (((9 + $index) % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
                    $measuredPairs.Add((New-WorkloadRawPair $index 'measured' $order $workloadName $fingerprints[$workloadName] $oracleElapsed $candidateElapsed))
                    $oracleValues.Add($oracleElapsed)
                    $candidateValues.Add($candidateElapsed)
                }
                for ($index = 0; $index -lt 9; $index++) {
                    $order = if (($index % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
                    $warmupPairs.Add((New-WorkloadRawPair $index 'warmup' $order $workloadName $fingerprints[$workloadName] $oracleMedian $candidateMedian))
                }
                $oracleSummary = Get-MetricSummaryFromValues $oracleValues.ToArray()
                $candidateSummary = Get-MetricSummaryFromValues $candidateValues.ToArray()
                $cpuSummary = Get-MetricSummaryFromValues ([double[]](@(1.5) * 31))
                $rssSummary = Get-MetricSummaryFromValues ([double[]](@(33554432.0) * 31))
                $ratio = [double]$candidateSummary.Median / [double]$oracleSummary.Median
                $workloadEntry = [ordered]@{
                    Name = $workloadName
                    OracleElapsedMs = $oracleSummary
                    CandidateElapsedMs = $candidateSummary
                    OracleCpuMs = $cpuSummary
                    CandidateCpuMs = $cpuSummary
                    OraclePeakWorkingSetBytes = $rssSummary
                    CandidatePeakWorkingSetBytes = $rssSummary
                    ElapsedRatio = $ratio
                    OutputFingerprint = $fingerprints[$workloadName]
                    RawSamples = @($measuredPairs.ToArray())
                    WarmupSamples = @($warmupPairs.ToArray())
                }
                if ($workMetricsByWorkload.ContainsKey($workloadName)) {
                    $workloadEntry.WorkMetrics = $workMetricsByWorkload[$workloadName]
                }
                $workloads.Add($workloadEntry)
            }

            $summary = [ordered]@{
                TimestampUtc = '2026-12-28T06:00:00.0000000+00:00'
                HarnessSchemaVersion = 2
                TimingProtocolVersion = 2
                HarnessExecutableSha256 = $harnessHashes['tscs-harness.exe']
                HarnessDllSha256 = $harnessHashes['tscs-harness.dll']
                HarnessDepsSha256 = $harnessHashes['tscs-harness.deps.json']
                HarnessRuntimeConfigSha256 = $harnessHashes['tscs-harness.runtimeconfig.json']
                HarnessExecutableBytes = $harnessSizes['tscs-harness.exe']
                HarnessDllBytes = $harnessSizes['tscs-harness.dll']
                HarnessDepsBytes = $harnessSizes['tscs-harness.deps.json']
                HarnessRuntimeConfigBytes = $harnessSizes['tscs-harness.runtimeconfig.json']
                HarnessAssemblyMvid = $harnessMvid
                HarnessSourceCommit = $harnessSourceCommit
                HarnessInformationalVersion = $harnessInformationalVersion
                HarnessAssemblyVersion = $harnessAssemblyVersion
                HarnessIdentityUnchangedDuringRun = $true
                StopwatchFrequencyHz = $stopwatchFrequencyHz
                OracleExecutable = $binaryPaths[$oracleKey]
                CandidateExecutable = $binaryPaths[$candidateKey]
                OracleExecutableBytes = $binarySizes[$oracleKey]
                CandidateExecutableBytes = $binarySizes[$candidateKey]
                OracleExecutableSha256 = $oracleSha
                CandidateExecutableSha256 = $candidateSha
                OraclePayloadDigest = Get-TextSha256 ("synthetic-payload-" + $oracleSha)
                CandidatePayloadDigest = Get-TextSha256 ("synthetic-payload-" + $candidateSha)
                OraclePayload = @([ordered]@{ Name = [IO.Path]::GetFileName($binaryPaths[$oracleKey]); SizeBytes = $binarySizes[$oracleKey]; Sha256 = $oracleSha })
                CandidatePayload = @([ordered]@{ Name = [IO.Path]::GetFileName($binaryPaths[$candidateKey]); SizeBytes = $binarySizes[$candidateKey]; Sha256 = $candidateSha })
                OraclePayloadUnchangedDuringRun = $true
                CandidatePayloadUnchangedDuringRun = $true
                Samples = 31
                Warmups = 9
                ServerGc = $false
                CandidateUsesDotnet = $false
                Machine = [ordered]@{
                    MachineName = 'FIXTURE'
                    OperatingSystem = 'SyntheticOS 1.0'
                    ProcessArchitecture = 'X64'
                    LogicalProcessorCount = 8
                    DotnetVersion = '99.0.0'
                }
                Workloads = @($workloads.ToArray())
                NoiseControl = [ordered]@{
                    Version = New-NoiseGroup 'Version' $oracleSha
                    Medium = New-NoiseGroup 'Medium' $oracleSha
                    Declarations = New-NoiseGroup 'Declarations' $oracleSha
                    HugeFile = New-NoiseGroup 'HugeFile' $oracleSha
                }
                Status = 'pass'
                Passed = $true
                TimedOut = $false
                RuntimeBudgetExceeded = $false
                MemoryLimitExceeded = $false
                TimeoutMs = 120000
                MaxRuntimeMs = 1800000
                ProcessMemoryLimitBytes = [int64]2147483648
                JobMemoryLimitBytes = [int64]4294967296
            }
            Write-JsonFile (Join-Path $reportDir "$groupName\summary.json") $summary
        }
    }

    $runs = [System.Collections.Generic.List[object]]::new()
    $logLines = [System.Collections.Generic.List[string]]::new()
    for ($index = 0; $index -lt $runNames.Count; $index++) {
        $runName = $runNames[$index]
        $elapsed = 1000.0 + $index
        $runs.Add([ordered]@{
            name = $runName
            exitCode = 0
            timedOut = $false
            memoryLimitExceeded = $false
            elapsedMs = $elapsed
            summaryStatus = 'pass'
            samples = 31
            warmups = 9
            harnessSchemaVersion = 2
            timingProtocolVersion = 2
            harnessAssemblyMvid = $harnessMvid
            harnessSourceCommit = $harnessSourceCommit
            harnessInformationalVersion = $harnessInformationalVersion
            harnessAssemblyVersion = $harnessAssemblyVersion
            stopwatchFrequencyHz = $stopwatchFrequencyHz
            workloadRawSamplesVersion = 31
            workloadRawSamplesMedium = 31
            workloadRawSamplesDeclarations = 31
            workloadRawSamplesHugeFile = 31
            workloadWarmupSamplesVersion = 9
            workloadWarmupSamplesMedium = 9
            workloadWarmupSamplesDeclarations = 9
            workloadWarmupSamplesHugeFile = 9
            noiseRawSamplesVersion = 31
            noiseRawSamplesMedium = 31
            noiseRawSamplesDeclarations = 31
            noiseRawSamplesHugeFile = 31
            noiseWarmupSamplesVersion = 9
            noiseWarmupSamplesMedium = 9
            noiseWarmupSamplesDeclarations = 9
            noiseWarmupSamplesHugeFile = 9
        })
        $logLines.Add("[$runName] synthetic harness output")
        $logLines.Add(('[{0}] exitCode=0 timedOut=False memoryLimitExceeded=False elapsedMs={1}' -f $runName, $elapsed.ToString('R', $invariant)))
    }
    Write-TextFile (Join-Path $Path 'run.log') (($logLines.ToArray()) -join [Environment]::NewLine)

    $status = [ordered]@{
        schemaVersion = 3
        state = 'complete'
        pid = 4242
        updatedAt = '2026-12-28T06:01:00.0000000+00:00'
        root = $Path
        candidateSha256 = $binaryHashes['candidate']
        baselineD6Sha256 = $binaryHashes['d6']
        baseline74Sha256 = $binaryHashes['74']
        baselineV040Sha256 = $binaryHashes['v040']
        baseline1c3fd91Sha256 = $binaryHashes['1c3fd91']
        harnessSha256 = $harnessHashes['tscs-harness.exe']
        harnessDllSha256 = $harnessHashes['tscs-harness.dll']
        harnessDepsSha256 = $harnessHashes['tscs-harness.deps.json']
        harnessRuntimeConfigSha256 = $harnessHashes['tscs-harness.runtimeconfig.json']
        runnerSha256 = $runnerSha
        processTreeJobSha256 = $rootHelperSha
        samples = 31
        warmups = 9
        harnessSchemaVersion = 2
        timingProtocolVersion = 2
        noiseGroupOrder = @($workloadOrder)
        timeoutMs = 120000
        maxRuntimeMs = 1800000
        processMemoryLimitBytes = [int64]2147483648
        jobMemoryLimitBytes = [int64]4294967296
        outerTimeoutSeconds = 1860
        outerProcessMemoryLimitBytes = [int64]2684354560
        outerJobMemoryLimitBytes = [int64]4831838208
        workloadOrder = @($workloadOrder)
        runOrder = @($runNames)
        runs = @($runs.ToArray())
        startedAt = '2026-12-28T06:00:00.0000000+00:00'
        completedAt = '2026-12-28T06:01:00.0000000+00:00'
        startLoadPercent = 3.5
        report = $reportDir
    }
    Write-JsonFile (Join-Path $Path 'status.json') $status

    $pidRecord = [ordered]@{
        schemaVersion = 1
        ProcessId = 4242
        ReturnValue = 0
        pid = 4242
        runnerSha256 = $runnerSha
        processTreeJobSha256 = $rootHelperSha
        launcherSha256 = $launcherSha
        launcherPath = $rootLauncherPath
        startedAtUtc = '2026-12-28T06:00:00.0000000+00:00'
        createNoWindow = $true
        detached = $true
    }
    Write-JsonFile (Join-Path $Path 'runner.pid') $pidRecord

    $checks = [System.Collections.Generic.List[object]]::new()
    $phases = [System.Collections.Generic.List[string]]::new()
    $phases.Add('start')
    foreach ($runName in $runNames) { $phases.Add("after-$runName") }
    $phases.Add('final')
    foreach ($phase in $phases) {
        $checks.Add([ordered]@{
            phase = $phase
            time = '2026-12-28T06:00:30.0000000+00:00'
            rootRefProcessCount = 0
            processes = @()
        })
    }
    $residual = [ordered]@{
        schemaVersion = 2
        time = '2026-12-28T06:00:30.0000000+00:00'
        generatedAt = '2026-12-28T06:00:30.0000000+00:00'
        root = $Path
        runnerPid = 4242
        runnerAlive = $true
        rootRefProcessCount = 0
        processes = @()
        ignoredProcessIds = @(4242)
        passed = $true
        checks = @($checks.ToArray())
    }
    Write-JsonFile (Join-Path $Path 'residual-check.txt') $residual

    return [pscustomobject]@{
        Root = $Path
        CandidateSha = $binaryHashes['candidate']
        Baseline1c3fd91Sha = $binaryHashes['1c3fd91']
        BaselineD6Sha = $binaryHashes['d6']
        Baseline74Sha = $binaryHashes['74']
        BaselineV040Sha = $binaryHashes['v040']
        HarnessSha = $harnessHashes['tscs-harness.exe']
        HarnessDllSha = $harnessHashes['tscs-harness.dll']
        HarnessDepsSha = $harnessHashes['tscs-harness.deps.json']
        HarnessRuntimeConfigSha = $harnessHashes['tscs-harness.runtimeconfig.json']
        RunnerSha = $runnerSha
        HelperSha = $rootHelperSha
        LauncherSha = $launcherSha
        ReportRoot = $reportDir
    }
}

function Get-VerifierArguments {
    param($Fixture, [string]$ExpectedRoot = '', [hashtable]$Overrides = @{}, [switch]$OmitHarnessPins, [switch]$OmitAllExpectedPins)
    $values = @{
        ExpectedCandidate = $Fixture.CandidateSha
        Expected1c3fd91 = $Fixture.Baseline1c3fd91Sha
        ExpectedD6 = $Fixture.BaselineD6Sha
        Expected74 = $Fixture.Baseline74Sha
        ExpectedV040 = $Fixture.BaselineV040Sha
        ExpectedRunnerSha256 = $Fixture.RunnerSha
        ExpectedProcessTreeJobSha256 = $Fixture.HelperSha
        ExpectedLauncherSha256 = $Fixture.LauncherSha
        ExpectedHarness = $Fixture.HarnessSha
        ExpectedHarnessDll = $Fixture.HarnessDllSha
        ExpectedHarnessDeps = $Fixture.HarnessDepsSha
        ExpectedHarnessRuntimeConfig = $Fixture.HarnessRuntimeConfigSha
    }
    foreach ($key in $Overrides.Keys) { $values[$key] = $Overrides[$key] }
    $arguments = [System.Collections.Generic.List[string]]::new()
    $arguments.Add('-Root')
    $arguments.Add($Fixture.Root)
    foreach ($key in @('ExpectedCandidate', 'Expected1c3fd91', 'ExpectedD6', 'Expected74', 'ExpectedV040', 'ExpectedRunnerSha256', 'ExpectedProcessTreeJobSha256', 'ExpectedLauncherSha256', 'ExpectedHarness', 'ExpectedHarnessDll', 'ExpectedHarnessDeps', 'ExpectedHarnessRuntimeConfig')) {
        if ($OmitAllExpectedPins -or ($OmitHarnessPins -and $key.StartsWith('ExpectedHarness', [StringComparison]::Ordinal))) { continue }
        $arguments.Add('-' + $key)
        $arguments.Add([string]$values[$key])
    }
    if (-not [string]::IsNullOrWhiteSpace($ExpectedRoot)) {
        $arguments.Add('-ExpectedRoot')
        $arguments.Add($ExpectedRoot)
    }
    $arguments.Add('-ExpectedMachineName')
    $arguments.Add('FIXTURE')
    $arguments.Add('-ExpectedLogicalProcessorCount')
    $arguments.Add('8')
    return $arguments.ToArray()
}

function Invoke-VerifierForFixture {
    param($Fixture, [string]$ExpectedRoot = '', [hashtable]$Overrides = @{}, [switch]$OmitHarnessPins, [switch]$OmitAllExpectedPins)
    $arguments = Get-VerifierArguments $Fixture $ExpectedRoot $Overrides -OmitHarnessPins:$OmitHarnessPins -OmitAllExpectedPins:$OmitAllExpectedPins
    return Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $arguments -TimeoutSeconds 90
}

function Assert-VerifierFails {
    param([string]$Name, $Fixture, [string]$ExpectedOutputPattern, [hashtable]$Overrides = @{})
    $result = Invoke-VerifierForFixture $Fixture '' $Overrides
    $output = Get-CombinedOutput $result
    $exit = Get-IntResult $result
    Assert-True ($exit -ne 0) ("negative-verifier-" + $Name + "-exit") ("exit=" + $exit)
    Assert-True ($output -match 'AB_ADAPTED_VERIFY_FAIL') ("negative-verifier-" + $Name + "-marker")
    Assert-True ($output -match $ExpectedOutputPattern) ("negative-verifier-" + $Name + "-reason") $ExpectedOutputPattern
}

function Assert-ManifestVerifyFails {
    param([string]$Name, $Fixture, [string]$ManifestPath, [string]$ExpectedOutputPattern)
    $arguments = Get-VerifierArguments $Fixture '' @{} -OmitAllExpectedPins
    $arguments += @('-FreezeManifest', $ManifestPath)
    $result = Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $arguments -TimeoutSeconds 90
    $output = Get-CombinedOutput $result
    $exit = Get-IntResult $result
    Assert-True ($exit -ne 0) ("negative-manifest-" + $Name + "-exit") ("exit=" + $exit)
    Assert-True ($output -match 'AB_ADAPTED_VERIFY_FAIL') ("negative-manifest-" + $Name + "-marker") $output
    Assert-True ($output -match $ExpectedOutputPattern) ("negative-manifest-" + $Name + "-reason") $ExpectedOutputPattern
}

function Update-JsonFixtureFile {
    param([string]$Path, [scriptblock]$Mutator)
    $doc = Read-JsonFile $Path
    & $Mutator $doc
    Write-JsonFile $Path $doc
}

function New-FixtureContextCopy {
    param($Fixture, [string]$NewRoot)
    return [pscustomobject]@{
        Root = $NewRoot
        CandidateSha = $Fixture.CandidateSha
        Baseline1c3fd91Sha = $Fixture.Baseline1c3fd91Sha
        BaselineD6Sha = $Fixture.BaselineD6Sha
        Baseline74Sha = $Fixture.Baseline74Sha
        BaselineV040Sha = $Fixture.BaselineV040Sha
        HarnessSha = $Fixture.HarnessSha
        HarnessDllSha = $Fixture.HarnessDllSha
        HarnessDepsSha = $Fixture.HarnessDepsSha
        HarnessRuntimeConfigSha = $Fixture.HarnessRuntimeConfigSha
        RunnerSha = $Fixture.RunnerSha
        HelperSha = $Fixture.HelperSha
        LauncherSha = $Fixture.LauncherSha
        ReportRoot = Join-Path $NewRoot 'report'
    }
}

function Set-AllHarnessIdentity {
    param(
        [string]$Root,
        [hashtable]$SummaryValues,
        [hashtable]$StatusValues
    )
    foreach ($baseline in @('1c3fd91', 'd6', '74', 'v040')) {
        foreach ($direction in @('forward', 'reverse')) {
            $summaryPath = Join-Path $Root "report\$baseline-$direction\summary.json"
            $summary = Read-JsonFile $summaryPath
            foreach ($key in $SummaryValues.Keys) {
                $summary | Add-Member -NotePropertyName $key -NotePropertyValue $SummaryValues[$key] -Force
            }
            Write-JsonFile $summaryPath $summary
        }
    }
    $statusPath = Join-Path $Root 'status.json'
    if (Test-Path -LiteralPath $statusPath -PathType Leaf) {
        $status = Read-JsonFile $statusPath
        foreach ($run in @($status.runs)) {
            foreach ($key in $StatusValues.Keys) {
                $run | Add-Member -NotePropertyName $key -NotePropertyValue $StatusValues[$key] -Force
            }
        }
        Write-JsonFile $statusPath $status
    }
}

function Invoke-RunnerSummaryProbe {
    param($Fixture, [string]$GroupName, [string]$SummaryPath = '')
    $runnerText = Get-Content -Raw -LiteralPath (Join-Path $Fixture.Root 'runner.ps1') -Encoding UTF8
    $normalizedRunnerText = $runnerText.Replace("`r`n", "`n")
    $marker = "try {`n    if ([string]::IsNullOrWhiteSpace(`$Root)"
    $markerIndex = $normalizedRunnerText.IndexOf($marker, [StringComparison]::Ordinal)
    if ($markerIndex -lt 0) { throw 'Unable to locate runner main block for summary validation probe.' }
    $prefix = $normalizedRunnerText.Substring(0, $markerIndex)
    $probeSummaryPath = if ([string]::IsNullOrWhiteSpace($SummaryPath)) { Join-Path $Fixture.Root "report\$GroupName\summary.json" } else { $SummaryPath }
    $safeSummaryPath = $probeSummaryPath.Replace("'", "''")
    $safeGroupName = $GroupName.Replace("'", "''")
    $probeBody = @"
`$ProbeSummaryPath = '$safeSummaryPath'
`$ProbeGroupName = '$safeGroupName'
`$probeParts = `$ProbeGroupName.Split('-')
`$probeBaseline = `$probeParts[0]
`$probeDirection = `$probeParts[1]
`$probeOracleRole = if (`$probeDirection -eq 'forward') { `$probeBaseline } else { 'candidate' }
`$probeCandidateRole = if (`$probeDirection -eq 'forward') { 'candidate' } else { `$probeBaseline }
`$probeBinNames = @{ candidate = 'candidate.exe'; '1c3fd91' = 'baseline-1c3fd91.exe'; d6 = 'baseline-d6e723b.exe'; '74' = 'baseline-74cf97b.exe'; v040 = 'baseline-v040.exe' }
`$probePins = @{ candidate = `$expectedCandidate; '1c3fd91' = `$expectedBaseline1c3fd91; d6 = `$expectedBaselineD6; '74' = `$expectedBaseline74; v040 = `$expectedBaselineV040 }
`$harness = Join-Path `$Root 'harness\tscs-harness.exe'
`$harnessDll = Join-Path `$Root 'harness\tscs-harness.dll'
`$harnessDeps = Join-Path `$Root 'harness\tscs-harness.deps.json'
`$harnessRuntimeConfig = Join-Path `$Root 'harness\tscs-harness.runtimeconfig.json'
`$probeSummary = Get-Content -Raw -LiteralPath `$ProbeSummaryPath -Encoding UTF8 | ConvertFrom-Json
`$probeCheck = Assert-HarnessSummary -Summary `$probeSummary -GroupName `$ProbeGroupName -OracleExe (Join-Path `$Root ('bin\' + `$probeBinNames[`$probeOracleRole])) -CandidateExe (Join-Path `$Root ('bin\' + `$probeBinNames[`$probeCandidateRole])) -OracleSha `$probePins[`$probeOracleRole] -CandidateSha `$probePins[`$probeCandidateRole]
Write-Output ('RUNNER_SUMMARY_VALIDATION_OK raw=' + `$probeCheck.WorkloadRawSamples['version'] + ' warmups=' + `$probeCheck.WorkloadWarmupSamples['version'])
"@
    $probePath = Join-Path $workRootFull ('runner-summary-probe-' + [Guid]::NewGuid().ToString('N') + '.ps1')
    Write-TextFile $probePath ($prefix + $probeBody)
    return Invoke-TestPwsh -ScriptPath $probePath -ScriptArguments @('-Root', $Fixture.Root) -TimeoutSeconds 45
}

function Start-HiddenProcessDetachedForTest {
    param([string]$FilePath, [string[]]$ArgumentList, [string]$WorkingDirectory)
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $FilePath
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $ArgumentList) { [void]$startInfo.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    if (-not $process.Start()) { throw "Failed to start test process: $FilePath" }
    try { $process.StandardInput.Close() } catch { }
    return $process
}

$exitCode = 0
try {
    [void][IO.Directory]::CreateDirectory($workRootFull)

    foreach ($spec in @(
        @('runner-template', $runnerTemplatePath),
        @('launcher-template', $launcherTemplatePath),
        @('verifier', $verifierPath),
        @('analyzer', $analyzerPath),
        @('selftest', $PSCommandPath)
    )) {
        Assert-ParseClean $spec[0] $spec[1]
    }
    $hasRunFinalFreeze = Test-Path -LiteralPath $runFinalFreezePath -PathType Leaf
    if ($hasRunFinalFreeze) { Assert-ParseClean 'run-final-freeze' $runFinalFreezePath }

    $runnerText = Get-Content -Raw -LiteralPath $runnerTemplatePath -Encoding UTF8
    $launcherText = Get-Content -Raw -LiteralPath $launcherTemplatePath -Encoding UTF8
    $verifierText = Get-Content -Raw -LiteralPath $verifierPath -Encoding UTF8
    $analyzerText = Get-Content -Raw -LiteralPath $analyzerPath -Encoding UTF8
    $runFinalFreezeText = if ($hasRunFinalFreeze) { Get-Content -Raw -LiteralPath $runFinalFreezePath -Encoding UTF8 } else { '' }

    $expectedPlaceholders = @(
        '__ROOT__', '__EXPECTED_CANDIDATE__', '__EXPECTED_BASED6__', '__EXPECTED_BASE74__',
        '__EXPECTED_BASEV040__', '__EXPECTED_BASE1C3FD91__', '__EXPECTED_HARNESS__',
        '__EXPECTED_HARNESS_DLL__', '__EXPECTED_HARNESS_DEPS__', '__EXPECTED_HARNESS_RUNTIMECONFIG__'
    )
    $allPlaceholders = @([regex]::Matches($runnerText, '__[A-Z0-9_]+__') | ForEach-Object { $_.Value })
    Assert-True ($allPlaceholders.Count -eq $expectedPlaceholders.Count) 'runner-template-ten-placeholders' ("count=" + $allPlaceholders.Count)
    foreach ($placeholder in $expectedPlaceholders) {
        Assert-True ($runnerText.Contains($placeholder)) ("runner-template-token-" + $placeholder.Trim('_').ToLowerInvariant())
    }
    Assert-True ($runnerText -match '\$requiredSamples\s*=\s*31\b' -and $runnerText -match '\$requiredWarmups\s*=\s*9\b') 'runner-template-fixed-31-9'
    Assert-True ($runnerText.IndexOf("'--warmups', [string]", [StringComparison]::Ordinal) -ge 0 -and $runnerText.IndexOf("'--samples', [string]", [StringComparison]::Ordinal) -ge 0) 'runner-template-warmups-samples-arguments'
    Assert-True (-not ($runnerText -match "'--samples',\s*'15'") -and -not ($runnerText -match "'--warmups',\s*'7'")) 'runner-template-no-old-15-7'
    Assert-True ($runnerText.Contains("'^(version|medium|declarations|huge-file)$'")) 'runner-template-workload-order'
    Assert-True ($runnerText.Contains('120000') -and $runnerText.Contains('1800000') -and $runnerText.Contains('2048') -and $runnerText.Contains('4096')) 'runner-template-budgets'
    Assert-True ($runnerText.Contains('Invoke-HiddenProcess @invokeParameters') -and $runnerText.Contains('Assert-NoResidual')) 'runner-template-hidden-job-and-residual'
    Assert-True ($runnerText.Contains('Write-Status') -and $runnerText.Contains("'status.json'") -and $runnerText.Contains("'run.log'") -and $runnerText.Contains("'report'")) 'runner-template-separate-status-log-report'

    Assert-True ($launcherText.Contains('ProcessStartInfo') -and $launcherText.Contains('UseShellExecute = $false') -and $launcherText.Contains('CreateNoWindow = $true')) 'launcher-create-no-window'
    Assert-True ($launcherText.Contains('Stop-ProcessTreeBounded') -and -not ($launcherText -match 'Win32_Process[^\r\n]*Create') -and -not ($launcherText -match 'taskkill')) 'launcher-helper-kill-no-wmi'
    Assert-True ($launcherText.Contains('Stop-LaunchedTreeFallback') -and $launcherText.Contains('Win32_Process') -and $launcherText.Contains('ParentProcessId')) 'launcher-cim-descendant-fallback'
    Assert-True ($launcherText.Contains('ClearStandardHandleInheritance') -and $launcherText.Contains('RestoreStandardHandleInheritance')) 'launcher-detach-handle-isolation'
    Assert-True ($verifierText -match '\$RequiredSamples\s*=\s*31\b' -and $verifierText -match '\$RequiredWarmups\s*=\s*9\b') 'verifier-fixed-31-9'
    Assert-True ($verifierText.Contains('RequiredHarnessSchemaVersion') -and $verifierText.Contains('Get-WorkloadRawAnalysis') -and $verifierText.Contains('Get-NoiseGroupAnalysis')) 'verifier-v2-raw-schema' 
    Assert-True ($verifierText.Contains('P95AbsoluteDifferenceMs') -and $verifierText.Contains('RawSamples') -and $verifierText.Contains('ExpectedLauncherSha256')) 'verifier-raw-p95-and-pins'
    Assert-True ($verifierText.Contains('runs') -and $verifierText.Contains('run.log') -and $verifierText.Contains('MemoryLimitExceeded') -and $verifierText.Contains('residual-check')) 'verifier-exit-exception-limits-and-residual'
    Assert-True ($analyzerText -match '\[int\]\$ExpectedSamples\s*=\s*31\b' -and $analyzerText -match '\[int\]\$ExpectedWarmups\s*=\s*9\b') 'analyzer-configurable-default-31-9'
    Assert-True (-not ($analyzerText -match 'Samples\s+-ne\s+15|Warmups\s+-ne\s+7|must be 15/7')) 'analyzer-no-old-15-7-hardcode'
    Assert-True ($analyzerText.Contains('RawSamples') -and $analyzerText.Contains('ANALYZER_PASS') -and $analyzerText.Contains('ANALYZER_FAIL')) 'analyzer-raw-p95-pass-fail'
    Assert-True ($analyzerText.Contains('TscsPairedBootstrapV1') -and $analyzerText.Contains('BootstrapIterations') -and $analyzerText.Contains('Get-WorkloadRawAnalysis') -and $analyzerText.Contains('PREFLIGHT_FAIL')) 'analyzer-v2-raw-bootstrap-fail-closed'
    Assert-True ($analyzerText.Contains('maxFoldedRatioByPair') -and $analyzerText.Contains('FoldedLimitByPair')) 'analyzer-threshold-config'
    Assert-True ($verifierText.Contains('FreezeManifest missing required abPerformance 31/9 toolchain record') -and $verifierText.Contains('Get-DerivedRunnerSha256') -and $verifierText.Contains('abPerformance.scripts')) 'verifier-manifest-ab-binding'
    Assert-True ($runnerText.Contains('requiredHarnessSchemaVersion = 2') -and $runnerText.Contains('HarnessSchemaVersion') -and $runnerText.Contains('Assert-HarnessIdentity') -and $runnerText.Contains('Assert-WorkloadRawSamples') -and $runnerText.Contains("'Declarations', 'HugeFile'")) 'runner-v2-raw-schema'
    if ($hasRunFinalFreeze) {
        Assert-True ($runFinalFreezeText.Contains('Get-AbPerformanceManifestRecord') -and $runFinalFreezeText.Contains('abPerformance = $abPerformanceManifest') -and $runFinalFreezeText.Contains('$abPerformanceBaselinePins')) 'freeze-records-ab-performance-manifest'
        foreach ($requiredFreezeText in @(
            '983729F8DB6D26E83C352ED03EE8AFBE0CE354D24EED1055D84AA815EAE928AE',
            '1A4EF9045E8FA98A583A3F91E00D26E158C39AF71D2E8701A83A111B60FF1BC9',
            '8B87FEA3C37D6C1CB6E9559F0BDBCEEC8C0FA95A0077E73588677B0229FDDCF4',
            '7616557E51DC2169B3B404370FBE0751822F400E8BCD1DDEE2429ECDC8E9C680',
            'ab-runner-template.ps1', 'ab-launch-template.ps1', 'ab-verify-local.ps1',
            'ab-analyze.ps1', 'ab-thresholds.example.json', 'ab-selftest.ps1'
        )) {
            Assert-True ($runFinalFreezeText.Contains($requiredFreezeText)) ("freeze-ab-record-" + $requiredFreezeText.Substring(0, [Math]::Min(12, $requiredFreezeText.Length)))
        }
        Assert-True (-not $runFinalFreezeText.Contains('launch-ab-template.ps1') -and -not $runFinalFreezeText.Contains('perf\analyze-ab.ps1') -and -not $runFinalFreezeText.Contains('perf\verify-ab-local.ps1')) 'freeze-no-legacy-ab-as-only-record'
    }

    $fixture = New-SyntheticRoot -Path (Join-Path $workRootFull 'ab-fixture-valid') -Variant 'valid'
    Assert-True (Test-Path -LiteralPath (Join-Path $fixture.Root 'runner.ps1')) 'fixture-runner-generated'
    Assert-ParseClean 'generated-runner' (Join-Path $fixture.Root 'runner.ps1')

    $validVerify = Invoke-VerifierForFixture $fixture
    $validVerifyOut = Get-CombinedOutput $validVerify
    Assert-True ((Get-IntResult $validVerify) -eq 0) 'verifier-valid-fixture-exit' ("exit=" + (Get-IntResult $validVerify))
    Assert-True ($validVerifyOut -match 'AB_ADAPTED_VERIFY_PASS reports=8 baselines=4 samples=31 warmups=9 pins=12') 'verifier-valid-fixture-output'
    Assert-True (-not $validVerify['timedOut'] -and -not $validVerify['memoryLimitExceeded']) 'verifier-valid-fixture-process-flags'
    $runnerProbeValid = Invoke-RunnerSummaryProbe $fixture '1c3fd91-forward'
    $runnerProbeValidOut = Get-CombinedOutput $runnerProbeValid
    Assert-True ((Get-IntResult $runnerProbeValid) -eq 0 -and $runnerProbeValidOut -match 'RUNNER_SUMMARY_VALIDATION_OK raw=31 warmups=9') 'runner-summary-validation-probe-valid'

    $archiveRoot = Join-Path $workRootFull 'ab-fixture-relocated'
    $archiveFixture = [pscustomobject]@{
        Root = $archiveRoot
        CandidateSha = $fixture.CandidateSha
        Baseline1c3fd91Sha = $fixture.Baseline1c3fd91Sha
        BaselineD6Sha = $fixture.BaselineD6Sha
        Baseline74Sha = $fixture.Baseline74Sha
        BaselineV040Sha = $fixture.BaselineV040Sha
        HarnessSha = $fixture.HarnessSha
        HarnessDllSha = $fixture.HarnessDllSha
        HarnessDepsSha = $fixture.HarnessDepsSha
        HarnessRuntimeConfigSha = $fixture.HarnessRuntimeConfigSha
        RunnerSha = $fixture.RunnerSha
        HelperSha = $fixture.HelperSha
        LauncherSha = $fixture.LauncherSha
        ReportRoot = Join-Path $archiveRoot 'report'
    }
    Copy-DirectoryTree $fixture.Root $archiveFixture.Root
    $archiveVerify = Invoke-VerifierForFixture $archiveFixture -ExpectedRoot $fixture.Root
    Assert-True ((Get-IntResult $archiveVerify) -eq 0) 'verifier-relocated-archive-expected-root' ("exit=" + (Get-IntResult $archiveVerify))

    $manifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest.json'
    $harnessEntries = @(
        [ordered]@{ name = 'tscs-harness.exe'; sha256 = $fixture.HarnessSha },
        [ordered]@{ name = 'tscs-harness.dll'; sha256 = $fixture.HarnessDllSha },
        [ordered]@{ name = 'tscs-harness.deps.json'; sha256 = $fixture.HarnessDepsSha },
        [ordered]@{ name = 'tscs-harness.runtimeconfig.json'; sha256 = $fixture.HarnessRuntimeConfigSha }
    )
    $toolHashes = [ordered]@{
        runnerTemplate = Get-FileSha256 $runnerTemplatePath
        launcher = Get-FileSha256 $launcherTemplatePath
        verifier = Get-FileSha256 $verifierPath
        analyzer = Get-FileSha256 $analyzerPath
        thresholds = Get-FileSha256 $thresholdsExamplePath
        processTreeJob = $fixture.HelperSha
        selftest = Get-FileSha256 $PSCommandPath
    }
    $abScriptRecords = @(
        [ordered]@{ name = 'ab-runner-template'; exists = $true; sha256 = $toolHashes.runnerTemplate },
        [ordered]@{ name = 'ab-launch-template'; exists = $true; sha256 = $toolHashes.launcher },
        [ordered]@{ name = 'ab-verify-local'; exists = $true; sha256 = $toolHashes.verifier },
        [ordered]@{ name = 'ab-analyze'; exists = $true; sha256 = $toolHashes.analyzer },
        [ordered]@{ name = 'ab-thresholds'; exists = $true; sha256 = $toolHashes.thresholds },
        [ordered]@{ name = 'process-tree-job'; exists = $true; sha256 = $toolHashes.processTreeJob },
        [ordered]@{ name = 'ab-selftest'; exists = $true; sha256 = $toolHashes.selftest }
    )
    $manifest = [ordered]@{
        schemaVersion = 1
        kind = 'synthetic-test'
        passed = $true
        failures = @()
        fatalError = $null
        expected = [ordered]@{ aotSha256 = $fixture.CandidateSha }
        harnessFiles = @($harnessEntries)
        harnessFilesAfter = @($harnessEntries)
        scripts = @($abScriptRecords)
        scriptsAfter = @($abScriptRecords)
        abPerformance = [ordered]@{
            schemaVersion = 1
            complete = $true
            missingScripts = @()
            contract = [ordered]@{
                samples = 31
                warmups = 9
                budget = [ordered]@{
                    timeoutMs = 120000
                    maxRuntimeMs = 1800000
                    processMemoryLimitMiB = 2048
                    jobMemoryLimitMiB = 4096
                }
                outerTimeoutSeconds = 1860
                outerMemoryHeadroomMiB = 512
                workloadOrder = @('version', 'medium', 'declarations', 'huge-file')
                runOrder = @(
                    '1c3fd91-forward', '1c3fd91-reverse',
                    'd6-forward', 'd6-reverse',
                    '74-forward', '74-reverse',
                    'v040-forward', 'v040-reverse'
                )
            }
            baselines = [ordered]@{
                '1c3fd91' = $fixture.Baseline1c3fd91Sha
                d6 = $fixture.BaselineD6Sha
                '74' = $fixture.Baseline74Sha
                v040 = $fixture.BaselineV040Sha
            }
            scripts = [ordered]@{
                runnerTemplate = $toolHashes.runnerTemplate
                launcher = $toolHashes.launcher
                verifier = $toolHashes.verifier
                analyzer = $toolHashes.analyzer
                thresholds = $toolHashes.thresholds
                processTreeJob = $toolHashes.processTreeJob
                selftest = $toolHashes.selftest
            }
        }
    }
    Write-JsonFile $manifestPath $manifest
    $manifestArgs = Get-VerifierArguments $fixture '' @{} -OmitAllExpectedPins
    $manifestArgs += @('-FreezeManifest', $manifestPath)
    $manifestVerify = Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $manifestArgs -TimeoutSeconds 90
    Assert-True ((Get-IntResult $manifestVerify) -eq 0) 'verifier-freeze-manifest-only-mode' ("exit=" + (Get-IntResult $manifestVerify))

    $manifestExplicitArgs = Get-VerifierArguments $fixture '' @{}
    $manifestExplicitArgs += @('-FreezeManifest', $manifestPath)
    $manifestExplicitVerify = Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $manifestExplicitArgs -TimeoutSeconds 90
    Assert-True ((Get-IntResult $manifestExplicitVerify) -eq 0) 'verifier-freeze-manifest-explicit-consistent' ("exit=" + (Get-IntResult $manifestExplicitVerify))

    $badManifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-bad.json'
    $badManifest = Read-JsonFile $manifestPath
    $badManifest.expected.aotSha256 = ('0' * 64)
    Write-JsonFile $badManifestPath $badManifest
    $badManifestArgs = Get-VerifierArguments $fixture '' @{}
    $badManifestArgs += @('-FreezeManifest', $badManifestPath)
    $badManifestVerify = Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $badManifestArgs -TimeoutSeconds 90
    Assert-True ((Get-IntResult $badManifestVerify) -ne 0 -and (Get-CombinedOutput $badManifestVerify) -match 'FreezeManifest expected\.aotSha256 mismatch') 'verifier-freeze-manifest-hash-mismatch'

    $badAbScriptManifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-bad-ab-script.json'
    $badAbScriptManifest = Read-JsonFile $manifestPath
    $badAbScriptManifest.abPerformance.scripts.analyzer = ('0' * 64)
    Write-JsonFile $badAbScriptManifestPath $badAbScriptManifest
    Assert-ManifestVerifyFails 'ab-script-pin' $fixture $badAbScriptManifestPath 'abPerformance\.scripts\.analyzer'

    $badBaselineManifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-bad-baseline.json'
    $badBaselineManifest = Read-JsonFile $manifestPath
    $badBaselineManifest.abPerformance.baselines.d6 = ('0' * 64)
    Write-JsonFile $badBaselineManifestPath $badBaselineManifest
    Assert-ManifestVerifyFails 'baseline-pin' $fixture $badBaselineManifestPath 'baseline-d6|expectedBaselineD6'

    $oldManifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-old.json'
    $oldManifest = Read-JsonFile $manifestPath
    $oldManifest.PSObject.Properties.Remove('abPerformance')
    Write-JsonFile $oldManifestPath $oldManifest
    Assert-ManifestVerifyFails 'old-manifest-missing-ab-performance' $fixture $oldManifestPath 'missing required abPerformance'

    $badScriptsRecordPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-bad-scripts-record.json'
    $badScriptsRecordManifest = Read-JsonFile $manifestPath
    $badAnalyzerRecord = @($badScriptsRecordManifest.scripts | Where-Object { $_.name -ceq 'ab-analyze' })[0]
    $badAnalyzerRecord.sha256 = ('0' * 64)
    Write-JsonFile $badScriptsRecordPath $badScriptsRecordManifest
    Assert-ManifestVerifyFails 'scripts-record-pin' $fixture $badScriptsRecordPath 'scripts record ab-analyze'

    $badPassedManifestPath = Join-Path $workRootFull 'ab-fixture-freeze-manifest-not-passed.json'
    $badPassedManifest = Read-JsonFile $manifestPath
    $badPassedManifest.passed = $false
    Write-JsonFile $badPassedManifestPath $badPassedManifest
    Assert-ManifestVerifyFails 'manifest-not-passed' $fixture $badPassedManifestPath 'passed must be true'

    $explicitMismatchArgs = Get-VerifierArguments $fixture '' @{} -OmitAllExpectedPins
    $explicitMismatchArgs += @('-FreezeManifest', $manifestPath, '-ExpectedD6', ('1' * 64))
    $explicitMismatchVerify = Invoke-TestPwsh -ScriptPath $verifierPath -ScriptArguments $explicitMismatchArgs -TimeoutSeconds 90
    $explicitMismatchOutput = Get-CombinedOutput $explicitMismatchVerify
    Assert-True ((Get-IntResult $explicitMismatchVerify) -ne 0 -and $explicitMismatchOutput -match 'ExpectedD6 disagrees with FreezeManifest abPerformance\.baselines\.d6') 'verifier-freeze-manifest-explicit-mismatch'

    $validAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $fixture.Root) -TimeoutSeconds 90
    $validAnalyzeOut = Get-CombinedOutput $validAnalyze
    Assert-True ((Get-IntResult $validAnalyze) -eq 0) 'analyzer-valid-fixture-exit' ("exit=" + (Get-IntResult $validAnalyze))
    Assert-True ($validAnalyzeOut -match 'ANALYZER_PASS') 'analyzer-valid-fixture-pass-marker'
    Assert-True ($validAnalyzeOut -match 'NoiseControl raw-sample p95' -and $validAnalyzeOut -match 'P95 abs ms recomputed' -and $validAnalyzeOut -match 'Raw p95 rel') 'analyzer-outputs-raw-p95'
    Assert-True ($validAnalyzeOut -match '\| 1c3fd91 \| version \|' -and $validAnalyzeOut -match '\| 74 \| huge-file \|' -and $validAnalyzeOut -match 'Overall folded') 'analyzer-outputs-all-paired-rows'
    Assert-True ($validAnalyzeOut -match 'Expected contract: samples=31, warmups=9') 'analyzer-outputs-contract'
    Assert-True ($validAnalyzeOut -match 'Harness schema contract: HarnessSchemaVersion=2, TimingProtocolVersion=2, workload_raw=4x31, noise_groups=4') 'analyzer-outputs-v2-schema-contract'
    Assert-True ($validAnalyzeOut -match 'Bootstrap: B=100000, seed=20261228, rng=xorshift32-marsaglia-v1, strata=Order, quantile=log-scale-linear-type7') 'analyzer-outputs-bootstrap-metadata'
    Assert-True ($validAnalyzeOut -match '## Paired bootstrap 95% CI' -and $validAnalyzeOut -match 'Overall 95% CI') 'analyzer-outputs-bootstrap-section'
    Assert-True ($validAnalyzeOut -match '\| 74 \| huge-file \| 1\.0200 \[1\.0200, 1\.0200\] \| 1\.0200 \[1\.0200, 1\.0200\] \| 1\.0200 \[1\.0200, 1\.0200\] \| PASS \|') 'analyzer-bootstrap-exact-constant-ci'
    Assert-True ($validAnalyzeOut -match 'CI inconclusive rows: 0') 'analyzer-bootstrap-ci-no-inconclusive'
    Assert-True ($validAnalyzeOut -match 'ThresholdConfigSha256: built-in' -and $validAnalyzeOut -match 'EffectiveThresholdsSha256: [0-9A-F]{64}' -and $validAnalyzeOut -match 'EffectiveThresholdsJson: ') 'analyzer-outputs-threshold-provenance'
    $validHugeRow = @($validAnalyzeOut -split '\r?\n' | Where-Object { $_ -match '^\| 74 \| huge-file \|' })[0]
    Assert-True ($null -ne $validHugeRow -and $validHugeRow -match '\| 1\.0200 \| PASS \| PASS \|$') 'analyzer-default-enforces-formal-hold-limit' $validHugeRow

    $strictAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $fixture.Root, '-MaxFoldedRatio', '0.5', '-BootstrapIterations', '2000') -TimeoutSeconds 90
    Assert-True ((Get-IntResult $strictAnalyze) -ne 0 -and (Get-CombinedOutput $strictAnalyze) -match 'ANALYZER_FAIL') 'analyzer-cli-threshold-fails'

    $thresholdConfigPath = Join-Path $workRootFull 'ab-thresholds-strict.json'
    Write-TextFile $thresholdConfigPath (@'
{
  "maxFoldedRatioByPair": {
    "74|huge-file": 1.015
  }
}
'@)
    $configAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $fixture.Root, '-ThresholdConfig', $thresholdConfigPath, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $configAnalyzeOut = Get-CombinedOutput $configAnalyze
    Assert-True ((Get-IntResult $configAnalyze) -ne 0 -and $configAnalyzeOut -match 'ANALYZER_FAIL' -and $configAnalyzeOut -match 'folded 1\.0200 > limit 1\.0150') 'analyzer-config-threshold-pair-fails'

    $wrongContractAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $fixture.Root, '-ExpectedSamples', '15', '-ExpectedWarmups', '7') -TimeoutSeconds 90
    $wrongContractOut = Get-CombinedOutput $wrongContractAnalyze
    Assert-True ((Get-IntResult $wrongContractAnalyze) -ne 0 -and $wrongContractOut -match 'Samples must be 15' -and $wrongContractOut -match 'Warmups must be 7') 'analyzer-expected-contract-is-parameterized'

    $exampleConfigPath = Join-Path $scriptsDir 'ab-thresholds.example.json'
    $exampleConfig = Read-JsonFile $exampleConfigPath
    Assert-True ([int]$exampleConfig.expectedSamples -eq 31 -and [int]$exampleConfig.expectedWarmups -eq 9 -and [int]$exampleConfig.bootstrapIterations -eq 100000 -and [int]$exampleConfig.bootstrapSeed -eq 20261228 -and @($exampleConfig.maxNoiseP95RelativeByGroup.PSObject.Properties).Count -eq 4) 'threshold-example-contract'
    $examplePairLimits = @{}
    foreach ($pairProperty in $exampleConfig.maxFoldedRatioByPair.PSObject.Properties) {
        $examplePairLimits[$pairProperty.Name.ToLowerInvariant()] = [double]$pairProperty.Value
    }
    Assert-True ($examplePairLimits.ContainsKey('74|huge-file') -and $examplePairLimits.ContainsKey('74|declarations') -and $examplePairLimits.ContainsKey('d6|medium') -and [Math]::Abs($examplePairLimits['74|huge-file'] - 1.02) -lt 1e-12 -and [Math]::Abs($examplePairLimits['74|declarations'] - 1.02) -lt 1e-12 -and [Math]::Abs($examplePairLimits['d6|medium'] - 1.02) -lt 1e-12) 'threshold-example-hold-contract'
    $exampleAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $fixture.Root, '-ThresholdConfig', $exampleConfigPath, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $exampleAnalyzeOut = Get-CombinedOutput $exampleAnalyze
    Assert-True ((Get-IntResult $exampleAnalyze) -eq 0 -and $exampleAnalyzeOut -match 'ANALYZER_PASS') 'analyzer-threshold-example-passes-fixture'
    Assert-True ($exampleAnalyzeOut -match ('ThresholdConfigSha256: ' + (Get-FileSha256 $exampleConfigPath)) -and $exampleAnalyzeOut -match 'EffectiveThresholdsSha256: [0-9A-F]{64}') 'analyzer-example-threshold-config-hash'

    $holdGapFixture = New-SyntheticRoot -Path (Join-Path $workRootFull 'ab-fixture-hold-gap') -Variant 'hold-gap' -TargetOverrides @{
        'd6|medium' = 1.03
        '74|declarations' = 1.03
        '74|huge-file' = 1.02
    }
    $holdDefaultAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $holdGapFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $holdDefaultOut = Get-CombinedOutput $holdDefaultAnalyze
    Assert-True ((Get-IntResult $holdDefaultAnalyze) -ne 0 -and $holdDefaultOut -match 'Workload rows: 14/16 PASS' -and $holdDefaultOut -match 'Baseline overalls: 2/4 PASS' -and $holdDefaultOut -match 'ANALYZER_FAIL') 'analyzer-default-hold-gap-fails-14-of-16' ($holdDefaultOut -replace "`r?`n", ' / ')
    $holdExampleAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $holdGapFixture.Root, '-ThresholdConfig', $exampleConfigPath, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $holdExampleOut = Get-CombinedOutput $holdExampleAnalyze
    Assert-True ((Get-IntResult $holdExampleAnalyze) -ne 0 -and $holdExampleOut -match 'Workload rows: 14/16 PASS' -and $holdExampleOut -match 'ANALYZER_FAIL' -and $holdExampleOut -match '\| 74 \| declarations \| .*\| 1\.0200 \| FAIL \| FAIL \|' -and $holdExampleOut -match '\| d6 \| medium \| .*\| 1\.0200 \| FAIL \| FAIL \|') 'analyzer-example-hold-gap-fails-14-of-16'
    Assert-True ($holdExampleOut -match ('ThresholdConfigSha256: ' + (Get-FileSha256 $exampleConfigPath))) 'analyzer-hold-gap-example-config-hash'
    $holdOverallSection = [regex]::Match($holdDefaultOut, '(?s)## Overall geomean.*?(?=## Integrity findings)').Value
    $hold74Overall = @($holdOverallSection -split '\r?\n' | Where-Object { $_ -match '^\| 74 \|' })[0]
    Assert-True ($null -ne $hold74Overall -and $hold74Overall -match '\| FAIL \| FAIL \| PASS \| FAIL \|$') 'analyzer-hold-gap-overall-row-not-pass' $hold74Overall

    $loosenConfigPath = Join-Path $workRootFull 'ab-thresholds-loosen-hold.json'
    Write-TextFile $loosenConfigPath (@'
{
  "maxFoldedRatio": 1.05,
  "maxFoldedRatioByPair": {
    "74|huge-file": 1.05,
    "74|declarations": 1.05,
    "d6|medium": 1.05
  }
}
'@)
    $holdLoosenAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $holdGapFixture.Root, '-ThresholdConfig', $loosenConfigPath, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $holdLoosenOut = Get-CombinedOutput $holdLoosenAnalyze
    Assert-True ((Get-IntResult $holdLoosenAnalyze) -ne 0 -and $holdLoosenOut -match 'Workload rows: 14/16 PASS' -and $holdLoosenOut -match 'ANALYZER_FAIL' -and $holdLoosenOut -match '\| 1\.0200 \| FAIL \| FAIL \|') 'analyzer-cannot-loosen-formal-hold-limits'

    $inconclusiveFixture = New-SyntheticRoot -Path (Join-Path $workRootFull 'ab-fixture-inconclusive') -Variant 'inconclusive-valid' -InconclusivePair '74|medium'
    $inconclusiveAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $inconclusiveFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $inconclusiveOut = Get-CombinedOutput $inconclusiveAnalyze
    Assert-True ((Get-IntResult $inconclusiveAnalyze) -ne 0 -and $inconclusiveOut -match 'Workload rows: 15/16 PASS' -and $inconclusiveOut -match 'Baseline overalls: 3/4 PASS' -and $inconclusiveOut -match 'CI inconclusive rows: 1' -and $inconclusiveOut -match 'CI inconclusive overalls: 1' -and $inconclusiveOut -match 'ANALYZER_FAIL') 'analyzer-inconclusive-row-and-overall-fail-closed' ($inconclusiveOut -replace "`r?`n", ' / ')
    $inconclusivePairSection = [regex]::Match($inconclusiveOut, '(?s)## Per-workload paired metrics.*?(?=## Paired bootstrap)').Value
    $inconclusiveHugeRow = @($inconclusivePairSection -split '\r?\n' | Where-Object { $_ -match '^\| 74 \| medium \|' })[0]
    Assert-True ($null -ne $inconclusiveHugeRow -and $inconclusiveHugeRow -match '\| INCONCLUSIVE \| INCONCLUSIVE \|$') 'analyzer-inconclusive-pair-row-display' $inconclusiveHugeRow
    $inconclusiveOverallSection = [regex]::Match($inconclusiveOut, '(?s)## Overall geomean.*?(?=## Integrity findings)').Value
    $inconclusiveOverallRow = @($inconclusiveOverallSection -split '\r?\n' | Where-Object { $_ -match '^\| 74 \|' })[0]
    Assert-True ($null -ne $inconclusiveOverallRow -and $inconclusiveOverallRow -match '\| INCONCLUSIVE \| FAIL \| PASS \| INCONCLUSIVE \|$') 'analyzer-inconclusive-overall-row-display' $inconclusiveOverallRow

    $badSamplesFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-wrong-samples')
    Copy-DirectoryTree $fixture.Root $badSamplesFixture.Root
    Update-JsonFixtureFile (Join-Path $badSamplesFixture.Root 'report\74-forward\summary.json') { param($doc) $doc.Samples = 15 }
    Assert-VerifierFails 'wrong-samples' $badSamplesFixture 'Samples must be 31'

    $badRawCountFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-raw-count')
    Copy-DirectoryTree $fixture.Root $badRawCountFixture.Root
    Update-JsonFixtureFile (Join-Path $badRawCountFixture.Root 'report\1c3fd91-forward\summary.json') { param($doc) $doc.NoiseControl.Version.RawSamples = @($doc.NoiseControl.Version.RawSamples | Select-Object -First 30) }
    Assert-VerifierFails 'raw-count' $badRawCountFixture 'RawSamples count=30'

    $badP95Fixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-p95-claim')
    Copy-DirectoryTree $fixture.Root $badP95Fixture.Root
    Update-JsonFixtureFile (Join-Path $badP95Fixture.Root 'report\v040-reverse\summary.json') { param($doc) $doc.NoiseControl.Version.P95AbsoluteDifferenceMs = 1.55 }
    Assert-VerifierFails 'p95-claim' $badP95Fixture 'P95AbsoluteDifferenceMs=.*disagrees'

    $badFormulaFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-raw-formula')
    Copy-DirectoryTree $fixture.Root $badFormulaFixture.Root
    Update-JsonFixtureFile (Join-Path $badFormulaFixture.Root 'report\d6-forward\summary.json') { param($doc) $doc.NoiseControl.Medium.RawSamples[0].AbsoluteDifferenceMs = 9.99 }
    Assert-VerifierFails 'raw-formula' $badFormulaFixture 'AbsoluteDifferenceMs disagrees'

    $badRatioFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-ratio-claim')
    Copy-DirectoryTree $fixture.Root $badRatioFixture.Root
    Update-JsonFixtureFile (Join-Path $badRatioFixture.Root 'report\74-reverse\summary.json') { param($doc) $doc.Workloads[3].ElapsedRatio = 0.42 }
    Assert-VerifierFails 'ratio-claim' $badRatioFixture 'ElapsedRatio'

    $badFailureFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-failure-flags')
    Copy-DirectoryTree $fixture.Root $badFailureFixture.Root
    Update-JsonFixtureFile (Join-Path $badFailureFixture.Root 'report\d6-reverse\summary.json') { param($doc) $doc.Status = 'fail'; $doc.Passed = $false; $doc | Add-Member -NotePropertyName Failure -NotePropertyValue 'synthetic exception' -Force; $doc.TimedOut = $true; $doc.MemoryLimitExceeded = $true }
    Assert-VerifierFails 'failure-flags' $badFailureFixture 'synthetic exception'

    $badPinFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-binary-pin')
    Copy-DirectoryTree $fixture.Root $badPinFixture.Root
    [IO.File]::AppendAllText((Join-Path $badPinFixture.Root 'bin\candidate.exe'), 'tamper')
    Assert-VerifierFails 'binary-hash' $badPinFixture 'SHA-256 mismatch'

    $badRunnerPin = Invoke-VerifierForFixture $fixture '' @{ ExpectedRunnerSha256 = ('0' * 64) }
    Assert-True ((Get-IntResult $badRunnerPin) -ne 0 -and (Get-CombinedOutput $badRunnerPin) -match 'runner\.ps1') 'negative-verifier-runner-pin'
    $badLauncherPin = Invoke-VerifierForFixture $fixture '' @{ ExpectedLauncherSha256 = ('F' * 64) }
    Assert-True ((Get-IntResult $badLauncherPin) -ne 0 -and (Get-CombinedOutput $badLauncherPin) -match 'ab-launch-template\.ps1') 'negative-verifier-launcher-pin'

    $badEmbeddedPinFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-embedded-pin')
    Copy-DirectoryTree $fixture.Root $badEmbeddedPinFixture.Root
    $embeddedRunnerPath = Join-Path $badEmbeddedPinFixture.Root 'runner.ps1'
    $dollarSign = [char]36
    $candidatePinNeedle = $dollarSign + "expectedCandidate = '" + $fixture.CandidateSha + "'"
    $candidateZeroPin = $dollarSign + "expectedCandidate = '" + ('0' * 64) + "'"
    $badEmbeddedRunnerText = (Get-Content -Raw -LiteralPath $embeddedRunnerPath -Encoding UTF8).Replace($candidatePinNeedle, $candidateZeroPin)
    Write-TextFile $embeddedRunnerPath $badEmbeddedRunnerText
    $badEmbeddedRunnerSha = Get-FileSha256 $embeddedRunnerPath
    $badEmbeddedPinFixture.RunnerSha = $badEmbeddedRunnerSha
    Update-JsonFixtureFile (Join-Path $badEmbeddedPinFixture.Root 'status.json') { param($doc) $doc.runnerSha256 = $badEmbeddedRunnerSha }
    Update-JsonFixtureFile (Join-Path $badEmbeddedPinFixture.Root 'runner.pid') { param($doc) $doc.runnerSha256 = $badEmbeddedRunnerSha }
    Assert-VerifierFails 'embedded-pin' $badEmbeddedPinFixture 'embedded pin expectedCandidate'

    $badStatusFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-status-exit')
    Copy-DirectoryTree $fixture.Root $badStatusFixture.Root
    Update-JsonFixtureFile (Join-Path $badStatusFixture.Root 'status.json') { param($doc) $doc.runs[2].exitCode = 7 }
    Assert-VerifierFails 'status-exit' $badStatusFixture 'status\.runs\[2\]\.exitCode'

    $badLogFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-log-exit')
    Copy-DirectoryTree $fixture.Root $badLogFixture.Root
    $logPath = Join-Path $badLogFixture.Root 'run.log'
    $badLogText = (Get-Content -Raw -LiteralPath $logPath -Encoding UTF8).Replace('[d6-forward] exitCode=0', '[d6-forward] exitCode=7')
    Write-TextFile $logPath $badLogText
    Assert-VerifierFails 'log-exit' $badLogFixture 'exitCode is not 0'

    $badResidualFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-residual-phase')
    Copy-DirectoryTree $fixture.Root $badResidualFixture.Root
    Update-JsonFixtureFile (Join-Path $badResidualFixture.Root 'residual-check.txt') { param($doc) $doc.checks[9].phase = 'after-final' }
    Assert-VerifierFails 'residual-phase' $badResidualFixture 'residual-check phase\[9\]'

    $badFingerprintFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-fingerprint')
    Copy-DirectoryTree $fixture.Root $badFingerprintFixture.Root
    Update-JsonFixtureFile (Join-Path $badFingerprintFixture.Root 'report\1c3fd91-reverse\summary.json') { param($doc) $doc.Workloads[1].OutputFingerprint = ('A' * 64) }
    Assert-VerifierFails 'fingerprint-cross-report' $badFingerprintFixture 'OutputFingerprint differs'

    $badNoiseAnalyzeFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-analyzer-p95')
    Copy-DirectoryTree $fixture.Root $badNoiseAnalyzeFixture.Root
    Update-JsonFixtureFile (Join-Path $badNoiseAnalyzeFixture.Root 'report\1c3fd91-forward\summary.json') { param($doc) $doc.NoiseControl.Medium.P95AbsoluteDifferenceMs = 8.0 }
    $badAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $badNoiseAnalyzeFixture.Root) -TimeoutSeconds 90
    $badAnalyzeOut = Get-CombinedOutput $badAnalyze
    Assert-True ((Get-IntResult $badAnalyze) -ne 0 -and $badAnalyzeOut -match 'ANALYZER_FAIL' -and $badAnalyzeOut -match 'P95AbsoluteDifferenceMs=.*disagrees') 'analyzer-rejects-raw-p95-mismatch'

    $badWorkloadRawFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-workload-raw-missing')
    Copy-DirectoryTree $fixture.Root $badWorkloadRawFixture.Root
    Update-JsonFixtureFile (Join-Path $badWorkloadRawFixture.Root 'report\74-forward\summary.json') { param($doc) $doc.Workloads[3].PSObject.Properties.Remove('RawSamples') }
    Assert-VerifierFails 'workload-raw-missing' $badWorkloadRawFixture 'RawSamples missing'
    $badWorkloadRawAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $badWorkloadRawFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $badWorkloadRawAnalyzeOut = Get-CombinedOutput $badWorkloadRawAnalyze
    Assert-True ((Get-IntResult $badWorkloadRawAnalyze) -ne 0 -and $badWorkloadRawAnalyzeOut -match 'PREFLIGHT_FAIL' -and $badWorkloadRawAnalyzeOut -match 'RawSamples missing' -and $badWorkloadRawAnalyzeOut -match 'ANALYZER_FAIL') 'analyzer-fails-before-thresholds-on-missing-workload-raw'

    $badWorkloadCountFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-workload-raw-count')
    Copy-DirectoryTree $fixture.Root $badWorkloadCountFixture.Root
    Update-JsonFixtureFile (Join-Path $badWorkloadCountFixture.Root 'report\74-forward\summary.json') { param($doc) $doc.Workloads[3].RawSamples = @($doc.Workloads[3].RawSamples | Select-Object -First 30) }
    Assert-VerifierFails 'workload-raw-count' $badWorkloadCountFixture 'RawSamples count=30'
    $runnerProbeBadCount = Invoke-RunnerSummaryProbe $fixture '74-forward' (Join-Path $badWorkloadCountFixture.Root 'report\74-forward\summary.json')
    $runnerProbeBadCountOut = Get-CombinedOutput $runnerProbeBadCount
    Assert-True ((Get-IntResult $runnerProbeBadCount) -ne 0 -and $runnerProbeBadCountOut -match 'RawSamples count=30') 'runner-rejects-workload-raw-count'

    $badWarmupCountFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-workload-warmup-count')
    Copy-DirectoryTree $fixture.Root $badWarmupCountFixture.Root
    Update-JsonFixtureFile (Join-Path $badWarmupCountFixture.Root 'report\d6-reverse\summary.json') { param($doc) $doc.Workloads[1].WarmupSamples = @($doc.Workloads[1].WarmupSamples | Select-Object -First 8) }
    Assert-VerifierFails 'workload-warmup-count' $badWarmupCountFixture 'WarmupSamples count=8'

    $badWorkloadOrderFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-workload-order')
    Copy-DirectoryTree $fixture.Root $badWorkloadOrderFixture.Root
    Update-JsonFixtureFile (Join-Path $badWorkloadOrderFixture.Root 'report\1c3fd91-forward\summary.json') { param($doc) $doc.Workloads[0].RawSamples[0].Order = 'oracle-first' }
    Assert-VerifierFails 'workload-order' $badWorkloadOrderFixture 'Order must be candidate-first'
    $runnerProbeBadOrder = Invoke-RunnerSummaryProbe $fixture '1c3fd91-forward' (Join-Path $badWorkloadOrderFixture.Root 'report\1c3fd91-forward\summary.json')
    $runnerProbeBadOrderOut = Get-CombinedOutput $runnerProbeBadOrder
    Assert-True ((Get-IntResult $runnerProbeBadOrder) -ne 0 -and $runnerProbeBadOrderOut -match 'Order must be candidate-first') 'runner-rejects-workload-order'

    $badWorkloadHashFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-workload-hash')
    Copy-DirectoryTree $fixture.Root $badWorkloadHashFixture.Root
    Update-JsonFixtureFile (Join-Path $badWorkloadHashFixture.Root 'report\v040-forward\summary.json') { param($doc) $doc.Workloads[2].RawSamples[0].FirstOutputFingerprint = ('F' * 64) }
    Assert-VerifierFails 'workload-output-hash' $badWorkloadHashFixture 'output fingerprints disagree'
    $badWorkloadHashAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $badWorkloadHashFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $badWorkloadHashAnalyzeOut = Get-CombinedOutput $badWorkloadHashAnalyze
    Assert-True ((Get-IntResult $badWorkloadHashAnalyze) -ne 0 -and $badWorkloadHashAnalyzeOut -match 'PREFLIGHT_FAIL' -and $badWorkloadHashAnalyzeOut -match 'output fingerprints disagree' -and $badWorkloadHashAnalyzeOut -match 'ANALYZER_FAIL') 'analyzer-fails-before-thresholds-on-workload-hash-tamper'

    $badIdentityFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-identity')
    Copy-DirectoryTree $fixture.Root $badIdentityFixture.Root
    Update-JsonFixtureFile (Join-Path $badIdentityFixture.Root 'report\74-reverse\summary.json') { param($doc) $doc.HarnessAssemblyMvid = '99999999-8888-7777-6666-555555555555' }
    Assert-VerifierFails 'harness-identity-mvid' $badIdentityFixture 'Harness identity AssemblyMvid inconsistent'
    $badIdentityAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $badIdentityFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $badIdentityAnalyzeOut = Get-CombinedOutput $badIdentityAnalyze
    Assert-True ((Get-IntResult $badIdentityAnalyze) -ne 0 -and $badIdentityAnalyzeOut -match 'PREFLIGHT_FAIL' -and $badIdentityAnalyzeOut -match 'Harness identity AssemblyMvid differs' -and $badIdentityAnalyzeOut -match 'ANALYZER_FAIL') 'analyzer-fails-before-thresholds-on-harness-identity'

    $badMvid = '00000000-0000-0000-0000-000000000001'
    $badMvidAllFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-mvid-all')
    Copy-DirectoryTree $fixture.Root $badMvidAllFixture.Root
    Set-AllHarnessIdentity -Root $badMvidAllFixture.Root -SummaryValues @{ HarnessAssemblyMvid = $badMvid } -StatusValues @{ harnessAssemblyMvid = $badMvid }
    Assert-VerifierFails 'harness-mvid-consistent-forgery' $badMvidAllFixture 'HarnessAssemblyMvid .* differs from pinned DLL metadata'

    $badVersionAllFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-version-all')
    Copy-DirectoryTree $fixture.Root $badVersionAllFixture.Root
    Set-AllHarnessIdentity -Root $badVersionAllFixture.Root -SummaryValues @{ HarnessAssemblyVersion = '9.9.9.9' } -StatusValues @{ harnessAssemblyVersion = '9.9.9.9' }
    Assert-VerifierFails 'harness-version-consistent-forgery' $badVersionAllFixture 'HarnessAssemblyVersion .* differs from pinned DLL metadata'

    $badCommit = 'deadbeef' * 5
    $badInformationalVersion = '9.9.9+' + $badCommit
    $badCommitAllFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-commit-all')
    Copy-DirectoryTree $fixture.Root $badCommitAllFixture.Root
    Set-AllHarnessIdentity -Root $badCommitAllFixture.Root -SummaryValues @{ HarnessSourceCommit = $badCommit; HarnessInformationalVersion = $badInformationalVersion } -StatusValues @{ harnessSourceCommit = $badCommit; harnessInformationalVersion = $badInformationalVersion }
    Assert-VerifierFails 'harness-commit-consistent-forgery' $badCommitAllFixture 'HarnessSourceCommit .* differs from pinned DLL metadata'

    $hostFrequency = [int64][Diagnostics.Stopwatch]::Frequency
    $badClock = if ($hostFrequency -eq 1) { [int64]2 } else { [int64]1 }
    $badClockAllFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-clock-all')
    Copy-DirectoryTree $fixture.Root $badClockAllFixture.Root
    Set-AllHarnessIdentity -Root $badClockAllFixture.Root -SummaryValues @{ StopwatchFrequencyHz = $badClock } -StatusValues @{ stopwatchFrequencyHz = $badClock }
    Assert-VerifierFails 'harness-clock-consistent-forgery' $badClockAllFixture 'StopwatchFrequencyHz .* differs from trusted host Stopwatch\.Frequency'

    $badCombinedIdentityFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-identity-combined')
    Copy-DirectoryTree $fixture.Root $badCombinedIdentityFixture.Root
    Set-AllHarnessIdentity -Root $badCombinedIdentityFixture.Root -SummaryValues @{
        HarnessAssemblyMvid = $badMvid
        HarnessAssemblyVersion = '9.9.9.9'
        HarnessSourceCommit = $badCommit
        HarnessInformationalVersion = $badInformationalVersion
        StopwatchFrequencyHz = $badClock
    } -StatusValues @{
        harnessAssemblyMvid = $badMvid
        harnessAssemblyVersion = '9.9.9.9'
        harnessSourceCommit = $badCommit
        harnessInformationalVersion = $badInformationalVersion
        stopwatchFrequencyHz = $badClock
    }
    $badCombinedAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $badCombinedIdentityFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $badCombinedAnalyzeOut = Get-CombinedOutput $badCombinedAnalyze
    Assert-True ((Get-IntResult $badCombinedAnalyze) -ne 0 -and $badCombinedAnalyzeOut -match 'PREFLIGHT_FAIL' -and $badCombinedAnalyzeOut -match 'ANALYZER_FAIL' -and $badCombinedAnalyzeOut -match 'HarnessAssemblyMvid .* differs from pinned DLL metadata' -and $badCombinedAnalyzeOut -match 'HarnessAssemblyVersion .* differs from pinned DLL metadata' -and $badCombinedAnalyzeOut -match 'HarnessSourceCommit .* differs from pinned DLL metadata' -and $badCombinedAnalyzeOut -match 'StopwatchFrequencyHz .* differs from trusted host Stopwatch\.Frequency') 'analyzer-rejects-consistent-forged-dll-identity-and-clock'
    $runnerProbeBadIdentity = Invoke-RunnerSummaryProbe $badCombinedIdentityFixture '74-reverse'
    $runnerProbeBadIdentityOut = Get-CombinedOutput $runnerProbeBadIdentity
    Assert-True ((Get-IntResult $runnerProbeBadIdentity) -ne 0 -and $runnerProbeBadIdentityOut -match 'HarnessAssemblyMvid differs from pinned DLL metadata') 'runner-rejects-consistent-forged-dll-identity'

    $badHarnessHashFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-harness-exec-sha')
    Copy-DirectoryTree $fixture.Root $badHarnessHashFixture.Root
    Update-JsonFixtureFile (Join-Path $badHarnessHashFixture.Root 'report\74-reverse\summary.json') { param($doc) $doc.HarnessExecutableSha256 = ('0' * 64) }
    Assert-VerifierFails 'harness-identity-exec-sha' $badHarnessHashFixture 'disagrees with pinned harness file'
    $runnerProbeBadHarness = Invoke-RunnerSummaryProbe $fixture '74-reverse' (Join-Path $badHarnessHashFixture.Root 'report\74-reverse\summary.json')
    $runnerProbeBadHarnessOut = Get-CombinedOutput $runnerProbeBadHarness
    Assert-True ((Get-IntResult $runnerProbeBadHarness) -ne 0 -and $runnerProbeBadHarnessOut -match 'HarnessExecutableSha256 mismatch') 'runner-rejects-harness-identity-sha'

    $badReconcileFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-summary-raw-reconcile')
    Copy-DirectoryTree $fixture.Root $badReconcileFixture.Root
    Update-JsonFixtureFile (Join-Path $badReconcileFixture.Root 'report\74-forward\summary.json') { param($doc) $doc.Workloads[3].OracleElapsedMs.Median = 123.45 }
    Assert-VerifierFails 'summary-raw-reconcile' $badReconcileFixture 'OracleElapsedMs.Median=123.45 disagrees with raw recomputation'

    $legacyFixture = New-FixtureContextCopy $fixture (Join-Path $workRootFull 'ab-negative-legacy-v1')
    Copy-DirectoryTree $fixture.Root $legacyFixture.Root
    Update-JsonFixtureFile (Join-Path $legacyFixture.Root 'report\1c3fd91-forward\summary.json') { param($doc)
        $doc.PSObject.Properties.Remove('HarnessSchemaVersion')
        $doc.PSObject.Properties.Remove('TimingProtocolVersion')
        foreach ($workload in $doc.Workloads) {
            $workload.PSObject.Properties.Remove('RawSamples')
            $workload.PSObject.Properties.Remove('WarmupSamples')
        }
        foreach ($noiseGroup in @('Version', 'Medium', 'Declarations', 'HugeFile')) {
            $group = $doc.NoiseControl.$noiseGroup
            $group.PSObject.Properties.Remove('WarmupSamples')
            $group.PSObject.Properties.Remove('ControlRole')
            $group.PSObject.Properties.Remove('ExecutableSha256')
        }
    }
    Assert-VerifierFails 'legacy-v1-summary' $legacyFixture 'legacy v1'
    $legacyAnalyze = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $legacyFixture.Root, '-BootstrapIterations', '2000') -TimeoutSeconds 90
    $legacyAnalyzeOut = Get-CombinedOutput $legacyAnalyze
    Assert-True ((Get-IntResult $legacyAnalyze) -ne 0 -and $legacyAnalyzeOut -match 'PREFLIGHT_FAIL' -and $legacyAnalyzeOut -match 'legacy v1' -and $legacyAnalyzeOut -match 'ANALYZER_FAIL') 'analyzer-explicitly-rejects-legacy-v1'

    $noisyFixture = New-SyntheticRoot -Path (Join-Path $workRootFull 'ab-fixture-noisy') -Variant 'noisy-valid' -TargetOverrides @{ '74|huge-file' = 1.015 }
    $noisyAnalyze1 = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $noisyFixture.Root, '-BootstrapIterations', '2000', '-BootstrapSeed', '12345') -TimeoutSeconds 90
    $noisyOut1 = Get-CombinedOutput $noisyAnalyze1
    Assert-True ((Get-IntResult $noisyAnalyze1) -eq 0 -and $noisyOut1 -match 'ANALYZER_PASS') 'analyzer-noisy-bootstrap-fixture-passes'
    $noisyAnalyze2 = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $noisyFixture.Root, '-BootstrapIterations', '2000', '-BootstrapSeed', '12345') -TimeoutSeconds 90
    $noisyOut2 = Get-CombinedOutput $noisyAnalyze2
    $noisyAnalyze3 = Invoke-TestPwsh -ScriptPath $analyzerPath -ScriptArguments @('-Root', $noisyFixture.Root, '-BootstrapIterations', '2000', '-BootstrapSeed', '54321') -TimeoutSeconds 90
    $noisyOut3 = Get-CombinedOutput $noisyAnalyze3
    Assert-True ((Get-IntResult $noisyAnalyze2) -eq 0 -and (Get-IntResult $noisyAnalyze3) -eq 0) 'analyzer-noisy-bootstrap-seeded-runs-exit'
    $noisyBootstrap1 = [regex]::Match($noisyOut1, '(?s)## Paired bootstrap 95% CI.*?(?=## Overall geomean)').Value
    $noisyBootstrap2 = [regex]::Match($noisyOut2, '(?s)## Paired bootstrap 95% CI.*?(?=## Overall geomean)').Value
    $noisyBootstrap3 = [regex]::Match($noisyOut3, '(?s)## Paired bootstrap 95% CI.*?(?=## Overall geomean)').Value
    Assert-True ($noisyBootstrap1.Length -gt 0 -and $noisyBootstrap1 -ceq $noisyBootstrap2) 'bootstrap-deterministic-seed-repeat'
    Assert-True ($noisyBootstrap1 -cne $noisyBootstrap3) 'bootstrap-seed-changes-ci'
    $noisyHugeRow = @($noisyBootstrap1 -split "`n" | Where-Object { $_ -match '^\| 74 \| huge-file \|' })[0]
    Assert-True ($null -ne $noisyHugeRow -and $noisyHugeRow -match '1\.0150 \[1\.0[0-9]+, 1\.0[0-9]+\]') 'bootstrap-noisy-ci-populated' $noisyHugeRow

    $detachRoot = Join-Path $workRootFull 'ab-launch-detach'
    [void][IO.Directory]::CreateDirectory($detachRoot)
    $detachHelper = Join-Path $detachRoot 'process-tree-job.ps1'
    [IO.File]::Copy($helperSourcePath, $detachHelper, $true)
    $detachHelperSha = Get-FileSha256 $detachHelper
    $detachLauncher = Join-Path $detachRoot 'ab-launch-template.ps1'
    [IO.File]::Copy($launcherTemplatePath, $detachLauncher, $true)
    $detachLauncherSha = Get-FileSha256 $detachLauncher
    $fakeRunnerText = @'
param(
    [string]$Root = '__FAKE_ROOT__',
    [string]$ExpectedRunnerSha256 = '',
    [string]$ExpectedProcessTreeJobSha256 = ''
)
$ErrorActionPreference = 'Stop'
$requiredSamples = 31
$requiredWarmups = 9
$unusedArguments = @('--warmups', [string]$requiredWarmups, '--samples', [string]$requiredSamples, '--filter', '^(version|medium|declarations|huge-file)$')
$unusedGroups = @('1c3fd91-forward', '1c3fd91-reverse', 'd6-forward', 'd6-reverse', '74-forward', '74-reverse', 'v040-forward', 'v040-reverse')
$deadline = (Get-Date).AddSeconds(30)
$release = Join-Path $Root 'release.flag'
while (-not (Test-Path -LiteralPath $release)) {
    if ((Get-Date) -ge $deadline) { exit 3 }
    Start-Sleep -Milliseconds 50
}
[IO.File]::WriteAllText((Join-Path $Root 'detached.marker'), 'done', [Text.UTF8Encoding]::new($false))
'@
    $fakeRunnerText = $fakeRunnerText.Replace('__FAKE_ROOT__', $detachRoot)
    $detachRunner = Join-Path $detachRoot 'runner.ps1'
    Write-TextFile $detachRunner $fakeRunnerText
    $detachRunnerSha = Get-FileSha256 $detachRunner
    Assert-ParseClean 'detach-fake-runner' $detachRunner

    $launcherArgs = @(
        '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
        '-File', $detachLauncher,
        '-Root', $detachRoot,
        '-ExpectedRunnerSha256', $detachRunnerSha,
        '-ExpectedProcessTreeJobSha256', $detachHelperSha,
        '-ExpectedLauncherSha256', $detachLauncherSha,
        '-PwshPath', $pwshPath
    )
    $script:FakeRunnerProcess = Start-HiddenProcessDetachedForTest -FilePath $pwshPath -ArgumentList $launcherArgs -WorkingDirectory $detachRoot
    $launcherExited = $script:FakeRunnerProcess.WaitForExit(15000)
    Assert-True $launcherExited 'launcher-returns-detached' '15s bound'
    $launcherStdout = $script:FakeRunnerProcess.StandardOutput.ReadToEnd()
    $launcherStderr = $script:FakeRunnerProcess.StandardError.ReadToEnd()
    Assert-True ($script:FakeRunnerProcess.ExitCode -eq 0) 'launcher-detach-exit-zero' $launcherStderr
    $detachPid = 0
    Assert-True ([int]::TryParse($launcherStdout.Trim(), [ref]$detachPid) -and $detachPid -gt 0) 'launcher-detach-prints-pid' $launcherStdout
    $script:FakeRunnerProcess.Dispose()
    $script:FakeRunnerProcess = $null

    $pidRecord = Read-JsonFile (Join-Path $detachRoot 'runner.pid')
    Assert-True ([int]$pidRecord.ProcessId -eq $detachPid -and [int]$pidRecord.pid -eq $detachPid) 'launcher-pid-record-matches'
    Assert-True ($pidRecord.runnerSha256 -eq $detachRunnerSha -and $pidRecord.processTreeJobSha256 -eq $detachHelperSha -and $pidRecord.launcherSha256 -eq $detachLauncherSha) 'launcher-pid-record-hashes'
    Assert-True ($pidRecord.createNoWindow -eq $true -and $pidRecord.detached -eq $true) 'launcher-pid-record-flags'

    Start-Sleep -Milliseconds 250
    $detachedProcess = Get-Process -Id $detachPid -ErrorAction SilentlyContinue
    Assert-True ($null -ne $detachedProcess) 'launcher-runner-survives-launcher-exit' ("pid=" + $detachPid)
    $detachedProcess.Refresh()
    Assert-True ($detachedProcess.MainWindowHandle -eq [IntPtr]::Zero) 'launcher-runner-no-window' ("hwnd=" + $detachedProcess.MainWindowHandle)
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $detachRoot 'detached.marker'))) 'launcher-runner-not-yet-released'
    Write-TextFile (Join-Path $detachRoot 'release.flag') 'go'

    $markerDeadline = (Get-Date).AddSeconds(10)
    while (-not (Test-Path -LiteralPath (Join-Path $detachRoot 'detached.marker')) -and (Get-Date) -lt $markerDeadline) {
        Start-Sleep -Milliseconds 50
    }
    Assert-True (Test-Path -LiteralPath (Join-Path $detachRoot 'detached.marker')) 'launcher-detached-runner-completes'
    [void]$detachedProcess.WaitForExit(10000)
    Assert-True ($detachedProcess.HasExited) 'launcher-detached-runner-exits-after-release'
    $detachedProcess.Dispose()

    $failureRoot = Join-Path $workRootFull 'ab-launch-pid-failure'
    [void][IO.Directory]::CreateDirectory($failureRoot)
    $failureHelper = Join-Path $failureRoot 'process-tree-job.ps1'
    [IO.File]::Copy($helperSourcePath, $failureHelper, $true)
    $failureHelperSha = Get-FileSha256 $failureHelper
    $failureLauncher = Join-Path $failureRoot 'ab-launch-template.ps1'
    [IO.File]::Copy($launcherTemplatePath, $failureLauncher, $true)
    $failureLauncherSha = Get-FileSha256 $failureLauncher
    $failureRunnerText = @'
param(
    [string]$Root = '__FAIL_ROOT__',
    [string]$ExpectedRunnerSha256 = '',
    [string]$ExpectedProcessTreeJobSha256 = ''
)
$ErrorActionPreference = 'Stop'
$requiredSamples = 31
$requiredWarmups = 9
$unusedArguments = @('--warmups', [string]$requiredWarmups, '--samples', [string]$requiredSamples, '--filter', '^(version|medium|declarations|huge-file)$')
$unusedGroups = @('1c3fd91-forward', '1c3fd91-reverse', 'd6-forward', 'd6-reverse', '74-forward', '74-reverse', 'v040-forward', 'v040-reverse')
$sink = Join-Path $Root 'failure-pids'
[void][IO.Directory]::CreateDirectory($sink)
$childStart = [Diagnostics.ProcessStartInfo]::new()
$childStart.FileName = [Environment]::ProcessPath
$childStart.WorkingDirectory = $Root
$childStart.UseShellExecute = $false
$childStart.CreateNoWindow = $true
$childStart.RedirectStandardInput = $true
$childStart.RedirectStandardOutput = $true
$childStart.RedirectStandardError = $true
foreach ($argument in @('-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 60')) {
    [void]$childStart.ArgumentList.Add($argument)
}
$child = [Diagnostics.Process]::new()
$child.StartInfo = $childStart
if (-not $child.Start()) { exit 5 }
try { $child.StandardInput.Close() } catch { }
[IO.File]::WriteAllText((Join-Path $sink 'child.pid'), [string]$child.Id, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $sink 'root.pid'), [string]$PID, [Text.UTF8Encoding]::new($false))
$child.Dispose()
exit 0
'@
    $failureRunnerText = $failureRunnerText.Replace('__FAIL_ROOT__', $failureRoot)
    $failureRunner = Join-Path $failureRoot 'runner.ps1'
    Write-TextFile $failureRunner $failureRunnerText
    $failureRunnerSha = Get-FileSha256 $failureRunner
    Assert-ParseClean 'failure-probe-fake-runner' $failureRunner
    $failurePidBlockDir = Join-Path $workRootFull 'ab-launcher-pid-block'
    [void][IO.Directory]::CreateDirectory($failurePidBlockDir)
    $blockedPidPath = Join-Path $failurePidBlockDir 'runner.pid'
    [void][IO.Directory]::CreateDirectory($blockedPidPath)
    $failureLauncherArgs = @(
        '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
        '-File', $failureLauncher,
        '-Root', $failureRoot,
        '-ExpectedRunnerSha256', $failureRunnerSha,
        '-ExpectedProcessTreeJobSha256', $failureHelperSha,
        '-ExpectedLauncherSha256', $failureLauncherSha,
        '-PwshPath', $pwshPath,
        '-SelfTestPidPath', $blockedPidPath,
        '-SelfTestDelayBeforePidWriteMs', '3500'
    )
    $script:FakeRunnerProcess = Start-HiddenProcessDetachedForTest -FilePath $pwshPath -ArgumentList $failureLauncherArgs -WorkingDirectory $failureRoot
    $failureSink = Join-Path $failureRoot 'failure-pids'
    $childPidFile = Join-Path $failureSink 'child.pid'
    $rootPidFile = Join-Path $failureSink 'root.pid'
    $pidDeadline = (Get-Date).AddSeconds(10)
    while ((-not ((Test-Path -LiteralPath $childPidFile) -and (Test-Path -LiteralPath $rootPidFile))) -and (Get-Date) -lt $pidDeadline -and -not $script:FakeRunnerProcess.HasExited) {
        Start-Sleep -Milliseconds 50
    }
    Assert-True ((Test-Path -LiteralPath $childPidFile) -and (Test-Path -LiteralPath $rootPidFile)) 'launcher-failure-root-and-child-started'
    $failureRootPid = 0
    $failureChildPid = 0
    Assert-True ([int]::TryParse((Get-Content -Raw -LiteralPath $rootPidFile).Trim(), [ref]$failureRootPid) -and $failureRootPid -gt 0) 'launcher-failure-root-pid'
    Assert-True ([int]::TryParse((Get-Content -Raw -LiteralPath $childPidFile).Trim(), [ref]$failureChildPid) -and $failureChildPid -gt 0) 'launcher-failure-child-pid'
    $script:FailureProbeRootPid = $failureRootPid
    $script:FailureProbeChildPid = $failureChildPid
    $rootExitDeadline = (Get-Date).AddSeconds(3)
    while (($null -ne (Get-Process -Id $failureRootPid -ErrorAction SilentlyContinue)) -and (Get-Date) -lt $rootExitDeadline) {
        Start-Sleep -Milliseconds 25
    }
    Assert-True ($null -eq (Get-Process -Id $failureRootPid -ErrorAction SilentlyContinue)) 'launcher-failure-root-exited-before-cleanup' ("rootPid=" + $failureRootPid)
    $failureChildCim = Get-CimInstance Win32_Process -Filter "ProcessId = $failureChildPid" -ErrorAction Stop
    $failureChildParentPid = if ($null -ne $failureChildCim) { [int]$failureChildCim.ParentProcessId } else { -1 }
    Assert-True ($null -ne $failureChildCim -and $failureChildParentPid -eq $failureRootPid) 'launcher-failure-child-parent-is-exited-root' ("childPid=$failureChildPid parentPid=$failureChildParentPid rootPid=$failureRootPid")
    Assert-True ($null -ne (Get-Process -Id $failureChildPid -ErrorAction SilentlyContinue)) 'launcher-failure-child-alive-before-cleanup'
    Assert-True (-not $script:FakeRunnerProcess.HasExited) 'launcher-failure-cleanup-trigger-pending'
    $failureLauncherExited = $script:FakeRunnerProcess.WaitForExit(15000)
    Assert-True $failureLauncherExited 'launcher-failure-returns'
    $failureStdout = $script:FakeRunnerProcess.StandardOutput.ReadToEnd()
    $failureStderr = $script:FakeRunnerProcess.StandardError.ReadToEnd()
    Assert-True ($script:FakeRunnerProcess.ExitCode -ne 0) 'launcher-failure-exit-nonzero' ("exit=" + $script:FakeRunnerProcess.ExitCode)
    $failureCombined = $failureStdout + [Environment]::NewLine + $failureStderr
    Assert-True ($failureCombined -match 'Failed to launch detached runner:') 'launcher-failure-preserves-original-exception' $failureCombined
    Assert-True ($failureCombined -match 'runner\.pid|RunnerPid|pid') 'launcher-failure-original-pid-write-error' $failureCombined
    $script:FakeRunnerProcess.Dispose()
    $script:FakeRunnerProcess = $null
    $childCleanupDeadline = (Get-Date).AddSeconds(5)
    while (($null -ne (Get-Process -Id $failureChildPid -ErrorAction SilentlyContinue)) -and (Get-Date) -lt $childCleanupDeadline) {
        Start-Sleep -Milliseconds 50
    }
    $failureChildAfter = Get-Process -Id $failureChildPid -ErrorAction SilentlyContinue
    Assert-True ($null -eq $failureChildAfter) 'launcher-failure-child-killed-when-root-exited' ("rootPid=$failureRootPid childPid=$failureChildPid")
    $script:FailureProbeRootPid = 0
    $script:FailureProbeChildPid = 0
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $failurePidBlockDir 'runner.pid.tmp'))) 'launcher-failure-temp-pid-cleaned'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $failureRoot 'runner.pid'))) 'launcher-failure-root-pid-not-written'

    $treeRoot = Join-Path $workRootFull 'ab-tree-kill'
    [void][IO.Directory]::CreateDirectory($treeRoot)
    $treeToolPath = Join-Path $treeRoot 'tree-tool.ps1'
    $treeToolText = @'
param(
    [string]$Root,
    [string]$ChildPidPath
)
$ErrorActionPreference = 'Stop'
$startInfo = [Diagnostics.ProcessStartInfo]::new()
$startInfo.FileName = [Environment]::ProcessPath
$startInfo.WorkingDirectory = $Root
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.RedirectStandardInput = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
foreach ($argument in @('-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 60')) {
    [void]$startInfo.ArgumentList.Add($argument)
}
$child = [Diagnostics.Process]::new()
$child.StartInfo = $startInfo
if (-not $child.Start()) { exit 4 }
try { $child.StandardInput.Close() } catch { }
[IO.File]::WriteAllText($ChildPidPath, [string]$child.Id, [Text.UTF8Encoding]::new($false))
$child.Dispose()
Start-Sleep -Seconds 60
'@
    Write-TextFile $treeToolPath $treeToolText
    Assert-ParseClean 'tree-tool' $treeToolPath
    $childPidPath = Join-Path $treeRoot 'child.pid'
    $treeInvoke = @{
        FilePath = $pwshPath
        Arguments = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $treeToolPath, '-Root', $treeRoot, '-ChildPidPath', $childPidPath)
        WorkingDirectory = $treeRoot
        TimeoutSeconds = 1
        CaptureOutput = $true
        ProcessMemoryLimitBytes = 0
        JobMemoryLimitBytes = 0
    }
    $treeResult = Invoke-HiddenProcess @treeInvoke
    Assert-True ([bool]$treeResult['timedOut']) 'helper-timeout-triggers-tree-kill'
    Assert-True (Test-Path -LiteralPath $childPidPath) 'helper-tree-child-started'
    $childPid = 0
    Assert-True ([int]::TryParse((Get-Content -Raw -LiteralPath $childPidPath).Trim(), [ref]$childPid) -and $childPid -gt 0) 'helper-tree-child-pid'
    Start-Sleep -Milliseconds 300
    $childStillAlive = Get-Process -Id $childPid -ErrorAction SilentlyContinue
    if ($null -ne $childStillAlive) {
        try { [void](Stop-ProcessTreeBounded -Process $childStillAlive -Job $null -TimeoutMs 5000) } catch { }
    }
    Assert-True ($null -eq $childStillAlive) 'helper-job-kills-descendant-tree' ("childPid=" + $childPid)

    Assert-True ($script:FailedChecks.Count -eq 0) 'selftest-no-failures'
    Write-Output ("SELFTEST_PASS checks={0} full_correctness_gate=not_run benchmark=not_run 3800x=not_accessed" -f $script:PassedCount)
}
catch {
    $exitCode = 1
    Write-Output ("SELFTEST_FAIL: {0}" -f $_.Exception.Message)
}
finally {
    if ($null -ne $script:FakeRunnerProcess) {
        try { [void](Stop-ProcessTreeBounded -Process $script:FakeRunnerProcess -Job $null -TimeoutMs 5000) } catch { }
        try { $script:FakeRunnerProcess.Dispose() } catch { }
    }
    foreach ($probePid in @($script:FailureProbeChildPid, $script:FailureProbeRootPid)) {
        if ($probePid -gt 0) {
            $probeProcess = Get-Process -Id ([int]$probePid) -ErrorAction SilentlyContinue
            if ($null -ne $probeProcess) {
                try { [void](Stop-ProcessTreeBounded -Process $probeProcess -Job $null -TimeoutMs 5000) } catch { }
                try { $probeProcess.Dispose() } catch { }
            }
        }
    }
    if (-not $KeepWorkRoot -and (Test-Path -LiteralPath $workRootFull)) {
        if ($workRootFull.StartsWith($scriptsDir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($workRootFull).StartsWith('ab-', [StringComparison]::OrdinalIgnoreCase)) {
            try { Remove-Item -LiteralPath $workRootFull -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        }
    }
}
exit $exitCode

