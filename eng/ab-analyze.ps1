[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Root,

    [int]$ExpectedSamples = 31,
    [int]$ExpectedWarmups = 9,

    [double]$MaxFoldedRatio = 1.05,
    [double]$MaxForwardReverseDivergence = 0.05,
    [double]$MaxNoiseP95Relative = 0.20,
    [double]$MaxNoiseP95AbsoluteMs = 0.0,

    [int]$BootstrapIterations = 100000,
    [int]$BootstrapSeed = 20261228,

    [string]$ThresholdConfig = '',

    [string]$ExpectedHarness = '',
    [string]$ExpectedHarnessDll = '',
    [string]$ExpectedHarnessDeps = '',
    [string]$ExpectedHarnessRuntimeConfig = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$BaselineOrder = @('1c3fd91', 'd6', '74', 'v040')
$DirectionOrder = @('forward', 'reverse')
$WorkloadOrder = @('version', 'medium', 'declarations', 'huge-file')
$NoiseGroups = @('version', 'medium', 'declarations', 'huge-file')
$HarnessSchemaVersion = 2
$TimingProtocolVersion = 2
$BootstrapRngName = 'xorshift32-marsaglia-v1'
$BootstrapQuantileMethod = 'log-scale-linear-type7'
$FormalHoldPairLimits = [ordered]@{
    '74|huge-file' = 1.02
    '74|declarations' = 1.02
    'd6|medium' = 1.02
}
$HarnessFileNames = @('tscs-harness.exe', 'tscs-harness.dll', 'tscs-harness.deps.json', 'tscs-harness.runtimeconfig.json')
$BaselineIndexByName = @{}
for ($index = 0; $index -lt $BaselineOrder.Count; $index++) { $BaselineIndexByName[$BaselineOrder[$index]] = $index }
$WorkloadIndexByName = @{}
for ($index = 0; $index -lt $WorkloadOrder.Count; $index++) { $WorkloadIndexByName[$WorkloadOrder[$index]] = $index }
$ExpectedTimeoutMs = [int64]120000
$ExpectedMaxRuntimeMs = [int64]1800000
$ExpectedProcessMemoryLimitBytes = [int64]2147483648
$ExpectedJobMemoryLimitBytes = [int64]4294967296
$WorkMetricsFields = @('Modules', 'Libraries', 'TopLevelStatements', 'TypeSymbols', 'ValueSymbols', 'Diagnostics', 'EmittedFiles')
$Invariant = [Globalization.CultureInfo]::InvariantCulture

$script:IssueList = [System.Collections.Generic.List[string]]::new()
$script:HardErrorCount = 0

function Add-Issue {
    param(
        [ValidateSet('ERROR', 'WARN')]
        [string]$Severity,
        [string]$Scope,
        [string]$Message
    )
    $script:IssueList.Add(('{0} [{1}] {2}' -f $Severity, $Scope, $Message))
    if ($Severity -eq 'ERROR') { $script:HardErrorCount++ }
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

function Get-MedianOfList {
    param([System.Collections.Generic.List[double]]$Values)
    $sorted = [System.Collections.Generic.List[double]]::new()
    foreach ($value in $Values) { $sorted.Add([double]$value) }
    $sorted.Sort()
    return Get-MedianValue $sorted
}

function Sha([string]$Value) {
    if ($Value -notmatch '^[0-9A-Fa-f]{64}$') { return '' }
    return $Value.ToUpperInvariant()
}

function Get-Sha256Hex([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))
        return ([BitConverter]::ToString($bytes)).Replace('-', '')
    }
    finally {
        $sha.Dispose()
    }
}

function Get-OrderedNumberMap([hashtable]$Map) {
    $ordered = [ordered]@{}
    foreach ($key in @($Map.Keys | Sort-Object)) {
        $ordered[[string]$key] = [double]$Map[$key]
    }
    return $ordered
}

function Format-Number {
    param($Value, [string]$Format = 'F4')
    if ($null -eq $Value) { return 'n/a' }
    return ([double]$Value).ToString($Format, $Invariant)
}

function Format-Pct {
    param($Value)
    if ($null -eq $Value) { return 'n/a' }
    return (([double]$Value * 100.0).ToString('F2', $Invariant) + '%')
}

function Format-PercentDelta {
    param([double]$Ratio)
    $delta = ($Ratio - 1.0) * 100.0
    if ($delta -ge 0.0) { return ('+' + $delta.ToString('F2', $Invariant) + '%') }
    return ($delta.ToString('F2', $Invariant) + '%')
}

function Get-ShortSha {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return '?' }
    if ($Value.Length -le 12) { return $Value }
    return $Value.Substring(0, 12)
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

$script:BootstrapTypeDefinition = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

public static class TscsPairedBootstrapV1
{
    private sealed class Series
    {
        public double[] Candidate;
        public double[] Baseline;
    }

    public static string Run(string payload, int iterations, int seed)
    {
        if (iterations <= 0) throw new ArgumentOutOfRangeException("iterations");
        if (seed == 0) throw new ArgumentOutOfRangeException("seed");
        const int baselines = 4;
        const int directions = 2;
        const int workloads = 4;
        string[] lines = payload.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != baselines * directions * workloads)
            throw new InvalidOperationException("Expected 32 series lines, got " + lines.Length + ".");
        Series[] series = new Series[baselines * directions * workloads];
        string[] flagsByGroup = new string[baselines * directions];
        for (int i = 0; i < lines.Length; i++)
        {
            string[] parts = lines[i].Split('|');
            if (parts.Length != 6) throw new InvalidOperationException("Malformed series line.");
            int b = int.Parse(parts[0], CultureInfo.InvariantCulture);
            int d = int.Parse(parts[1], CultureInfo.InvariantCulture);
            int w = int.Parse(parts[2], CultureInfo.InvariantCulture);
            if (b < 0 || b >= baselines || d < 0 || d >= directions || w < 0 || w >= workloads)
                throw new InvalidOperationException("Series index out of range.");
            string flags = parts[3];
            double[] candidate = ParseCsv(parts[4]);
            double[] baseline = ParseCsv(parts[5]);
            if (candidate.Length != baseline.Length || candidate.Length == 0)
                throw new InvalidOperationException("Series length mismatch.");
            if (flags.Length != candidate.Length)
                throw new InvalidOperationException("Order flags length mismatch.");
            int gi = b * directions + d;
            if (flagsByGroup[gi] == null) flagsByGroup[gi] = flags;
            else if (flagsByGroup[gi] != flags) throw new InvalidOperationException("Order flags differ within group.");
            int si = gi * workloads + w;
            if (series[si] != null) throw new InvalidOperationException("Duplicate series.");
            series[si] = new Series { Candidate = candidate, Baseline = baseline };
        }
        for (int i = 0; i < series.Length; i++)
        {
            if (series[i] == null) throw new InvalidOperationException("Missing series.");
        }
        int n = series[0].Candidate.Length;
        int groupCount = baselines * directions;
        int[][] oracleIdx = new int[groupCount][];
        int[][] candidateIdx = new int[groupCount][];
        for (int gi = 0; gi < groupCount; gi++)
        {
            List<int> oi = new List<int>();
            List<int> ci = new List<int>();
            for (int j = 0; j < n; j++)
            {
                char flag = flagsByGroup[gi][j];
                if (flag == 'O') oi.Add(j);
                else if (flag == 'C') ci.Add(j);
                else throw new InvalidOperationException("Invalid order flag.");
            }
            oracleIdx[gi] = oi.ToArray();
            candidateIdx[gi] = ci.ToArray();
        }
        double[][] dirLogs = Allocate(baselines * directions * workloads, iterations);
        double[][] foldedLogs = Allocate(baselines * workloads, iterations);
        double[][] overallLogs = Allocate(baselines, iterations);
        uint state = (uint)seed;
        int[] resampled = new int[n];
        double[] scratchC = new double[n];
        double[] scratchB = new double[n];
        double[] ratios = new double[directions * workloads];
        for (int b = 0; b < baselines; b++)
        {
            for (int k = 0; k < iterations; k++)
            {
                for (int d = 0; d < directions; d++)
                {
                    int gi = b * directions + d;
                    string flags = flagsByGroup[gi];
                    int[] oi = oracleIdx[gi];
                    int[] ci = candidateIdx[gi];
                    for (int j = 0; j < n; j++)
                    {
                        if (flags[j] == 'O') resampled[j] = oi[NextBounded(ref state, oi.Length)];
                        else resampled[j] = ci[NextBounded(ref state, ci.Length)];
                    }
                    for (int w = 0; w < workloads; w++)
                    {
                        Series s = series[gi * workloads + w];
                        double mc = MedianFrom(s.Candidate, resampled, scratchC, n);
                        double mb = MedianFrom(s.Baseline, resampled, scratchB, n);
                        double r = mc / mb;
                        ratios[d * workloads + w] = r;
                        dirLogs[gi * workloads + w][k] = Math.Log(r);
                    }
                }
                double logSum = 0.0;
                for (int w = 0; w < workloads; w++)
                {
                    double folded = Math.Sqrt(ratios[w] * ratios[workloads + w]);
                    double lf = Math.Log(folded);
                    foldedLogs[b * workloads + w][k] = lf;
                    logSum += lf;
                }
                overallLogs[b][k] = logSum / (double)workloads;
            }
        }
        StringBuilder sb = new StringBuilder();
        for (int gi = 0; gi < groupCount; gi++)
        {
            int b = gi / directions;
            int d = gi % directions;
            for (int w = 0; w < workloads; w++)
                Append(sb, "dir", b, d, w, dirLogs[gi * workloads + w]);
        }
        for (int b = 0; b < baselines; b++)
        {
            for (int w = 0; w < workloads; w++)
                Append(sb, "folded", b, 0, w, foldedLogs[b * workloads + w]);
        }
        for (int b = 0; b < baselines; b++)
            Append(sb, "overall", b, 0, 0, overallLogs[b]);
        return sb.ToString();
    }

    private static double[][] Allocate(int count, int length)
    {
        double[][] result = new double[count][];
        for (int i = 0; i < count; i++) result[i] = new double[length];
        return result;
    }

    private static double[] ParseCsv(string text)
    {
        string[] parts = text.Split(',');
        double[] values = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            double value = double.Parse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
                throw new InvalidOperationException("Elapsed values must be finite positive numbers.");
            values[i] = value;
        }
        return values;
    }

    private static double MedianFrom(double[] source, int[] indices, double[] scratch, int n)
    {
        for (int i = 0; i < n; i++) scratch[i] = source[indices[i]];
        if ((n & 1) == 1) return SelectKth(scratch, n, n / 2);
        double high = SelectKth(scratch, n, n / 2);
        for (int i = 0; i < n; i++) scratch[i] = source[indices[i]];
        double low = SelectKth(scratch, n, n / 2 - 1);
        return (low + high) * 0.5;
    }

    private static double SelectKth(double[] a, int n, int k)
    {
        int left = 0;
        int right = n - 1;
        while (left < right)
        {
            double pivot = a[(left + right) >> 1];
            int i = left;
            int j = right;
            while (i <= j)
            {
                while (a[i] < pivot) i++;
                while (a[j] > pivot) j--;
                if (i <= j)
                {
                    double tmp = a[i];
                    a[i] = a[j];
                    a[j] = tmp;
                    i++;
                    j--;
                }
            }
            if (k <= j) right = j;
            else if (k >= i) left = i;
            else return a[k];
        }
        return a[k];
    }

    private static uint Next(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return state;
    }

    private static int NextBounded(ref uint state, int bound)
    {
        if (bound <= 1) return 0;
        ulong limit = (0x100000000UL / (ulong)bound) * (ulong)bound;
        while (true)
        {
            uint value = Next(ref state);
            if ((ulong)value < limit) return (int)(value % (uint)bound);
        }
    }

    private static void Append(StringBuilder sb, string kind, int b, int d, int w, double[] logs)
    {
        double[] sorted = (double[])logs.Clone();
        Array.Sort(sorted);
        double low = Math.Exp(Quantile(sorted, 0.025));
        double high = Math.Exp(Quantile(sorted, 0.975));
        double median = Math.Exp(Quantile(sorted, 0.5));
        double mean = 0.0;
        for (int i = 0; i < logs.Length; i++) mean += logs[i];
        mean /= (double)logs.Length;
        double sumSq = 0.0;
        for (int i = 0; i < logs.Length; i++)
        {
            double diff = logs[i] - mean;
            sumSq += diff * diff;
        }
        double se = logs.Length > 1 ? Math.Sqrt(sumSq / (double)(logs.Length - 1)) : 0.0;
        sb.Append(kind).Append('|').Append(b).Append('|').Append(d).Append('|').Append(w).Append('|')
          .Append(low.ToString("R", CultureInfo.InvariantCulture)).Append('|')
          .Append(high.ToString("R", CultureInfo.InvariantCulture)).Append('|')
          .Append(median.ToString("R", CultureInfo.InvariantCulture)).Append('|')
          .Append(se.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
    }

    private static double Quantile(double[] sorted, double p)
    {
        if (sorted.Length == 1) return sorted[0];
        double pos = p * (double)(sorted.Length - 1);
        int lo = (int)Math.Floor(pos);
        int hi = (int)Math.Ceiling(pos);
        double fraction = pos - (double)lo;
        return sorted[lo] + (sorted[hi] - sorted[lo]) * fraction;
    }
}
'@

function Invoke-PairedBootstrap {
    param([string]$Payload, [int]$Iterations, [int]$Seed)
    if ($null -eq ('TscsPairedBootstrapV1' -as [type])) {
        Add-Type -TypeDefinition $script:BootstrapTypeDefinition -Language CSharp
    }
    return [TscsPairedBootstrapV1]::Run($Payload, $Iterations, $Seed)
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
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0.0) { $Errors.Add("$sampleScope.$field missing or invalid") }
        else { $numericValues[$field] = $fieldNumber.Value }
    }
    foreach ($field in @('FirstPeakWorkingSetBytes', 'SecondPeakWorkingSetBytes')) {
        $fieldState = Get-PropertyState $Sample $field
        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) { $Errors.Add("$sampleScope.$field missing or invalid") }
    }
    foreach ($optionalField in @('FirstJobAttachMs', 'SecondJobAttachMs', 'FirstPostExitCleanupMs', 'SecondPostExitCleanupMs')) {
        $optionalState = Get-PropertyState $Sample $optionalField
        if ($optionalState.Exists -and $null -ne $optionalState.Value) {
            $optionalNumber = Get-FiniteNumber $optionalState.Value
            if (-not $optionalNumber.Ok -or $optionalNumber.Value -lt 0.0) { $Errors.Add("$sampleScope.$optionalField invalid") }
        }
    }
    if (-not ($numericValues.ContainsKey('FirstElapsedMs') -and $numericValues.ContainsKey('SecondElapsedMs') -and $numericValues.ContainsKey('AbsoluteDifferenceMs') -and $numericValues.ContainsKey('RelativeDifference'))) { return $null }
    $absoluteExpected = [Math]::Abs($numericValues['FirstElapsedMs'] - $numericValues['SecondElapsedMs'])
    $relativeExpected = $absoluteExpected / [Math]::Max($numericValues['FirstElapsedMs'], 0.001)
    if (-not (Test-NumbersClose $numericValues['AbsoluteDifferenceMs'] $absoluteExpected 0.001 1e-5)) { $Errors.Add("$sampleScope.AbsoluteDifferenceMs disagrees with elapsed pair") }
    if (-not (Test-NumbersClose $numericValues['RelativeDifference'] $relativeExpected 1e-5 1e-5)) { $Errors.Add("$sampleScope.RelativeDifference disagrees with elapsed pair") }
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
    $firstFingerprintState = Get-PropertyState $Sample 'FirstOutputFingerprint'
    $secondFingerprintState = Get-PropertyState $Sample 'SecondOutputFingerprint'
    $firstFingerprint = Get-Hex64OrEmpty $sampleScope 'FirstOutputFingerprint' $(if ($firstFingerprintState.Exists) { $firstFingerprintState.Value } else { $null }) $Errors
    $secondFingerprint = Get-Hex64OrEmpty $sampleScope 'SecondOutputFingerprint' $(if ($secondFingerprintState.Exists) { $secondFingerprintState.Value } else { $null }) $Errors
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
    param($Workload, [string]$WorkloadName, [string]$ExpectedFingerprint, [int]$RequiredSamples, [int]$RequiredWarmups, [string]$Scope)
    $errors = [System.Collections.Generic.List[string]]::new()
    $result = [ordered]@{
        Workload = $WorkloadName
        Valid = $false
        RawCount = 0
        WarmupCount = 0
        OracleMedian = $null
        CandidateMedian = $null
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
    if ($rawSamples.Count -ne $RequiredSamples) { $errors.Add("$Scope.RawSamples count=$($rawSamples.Count), expected $RequiredSamples") }
    if ($warmupSamples.Count -ne $RequiredWarmups) { $errors.Add("$Scope.WarmupSamples count=$($warmupSamples.Count), expected $RequiredWarmups") }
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
        $expectedOrder = if ((($RequiredWarmups + $index) % 2) -eq 0) { 'oracle-first' } else { 'candidate-first' }
        $pair = Get-WorkloadPairAnalysis $rawSamples[$index] $index $expectedOrder 'measured' $ExpectedFingerprint "$Scope.RawSamples" $errors
        if ($null -eq $pair) { continue }
        $oracleElapsed.Add($pair.OracleElapsed); $candidateElapsed.Add($pair.CandidateElapsed)
        $oracleCpu.Add($pair.OracleCpu); $candidateCpu.Add($pair.CandidateCpu)
        $oracleRss.Add($pair.OracleRss); $candidateRss.Add($pair.CandidateRss)
        $orders.Add($expectedOrder)
    }
    if ($errors.Count -gt 0 -or $oracleElapsed.Count -ne $RequiredSamples) {
        if ($oracleElapsed.Count -ne $RequiredSamples -and $errors.Count -eq 0) { $errors.Add("$Scope could not derive $RequiredSamples raw pairs") }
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
        $result.OracleMedian = $medians['OracleElapsedMs']
        $result.CandidateMedian = $medians['CandidateElapsedMs']
    }
    $result.OracleElapsed = @($oracleElapsed.ToArray())
    $result.CandidateElapsed = @($candidateElapsed.ToArray())
    $result.Orders = @($orders.ToArray())
    $result.Errors = @($errors.ToArray())
    $result.Valid = ($errors.Count -eq 0)
    return [pscustomobject]$result
}

function Get-NoiseGroupAnalysis {
    param($NoiseRoot, [string]$GroupName, [int]$RequiredSamples, [int]$RequiredWarmups, [string]$Scope, [string]$OracleExecutableSha256)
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
        ComputedMedianRelativeDifference = $null
        ComputedMedianAbsoluteDifferenceMs = $null
        ComputedMaxAbsoluteDifferenceMs = $null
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
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $RequiredSamples) { $errors.Add("$groupScope.Samples must be $RequiredSamples") }
    $controlRoleState = Get-PropertyState $group 'ControlRole'
    if (-not $controlRoleState.Exists -or [string]$controlRoleState.Value -cne 'oracle') { $errors.Add("$groupScope.ControlRole must be oracle") }
    else { $result.ControlRole = [string]$controlRoleState.Value }
    $execShaState = Get-PropertyState $group 'ExecutableSha256'
    $execSha = Get-Hex64OrEmpty $groupScope 'ExecutableSha256' $(if ($execShaState.Exists) { $execShaState.Value } else { $null }) $errors
    if ($execSha.Length -eq 64 -and $execSha -cne $OracleExecutableSha256.ToUpperInvariant()) { $errors.Add("$groupScope.ExecutableSha256 disagrees with OracleExecutableSha256") }
    $result.ExecutableSha256 = $execSha
    $rawState = Get-PropertyState $group 'RawSamples'
    $warmupState = Get-PropertyState $group 'WarmupSamples'
    if (-not $rawState.Exists -or $null -eq $rawState.Value) { $errors.Add("$groupScope.RawSamples missing") }
    if (-not $warmupState.Exists -or $null -eq $warmupState.Value) { $errors.Add("$groupScope.WarmupSamples missing") }
    if (-not $rawState.Exists -or $null -eq $rawState.Value -or -not $warmupState.Exists -or $null -eq $warmupState.Value) {
        $result.Errors = @($errors.ToArray())
        return [pscustomobject]$result
    }
    $rawSamples = @($rawState.Value)
    $warmupSamples = @($warmupState.Value)
    $result.RawCount = $rawSamples.Count
    $result.WarmupCount = $warmupSamples.Count
    if ($rawSamples.Count -ne $RequiredSamples) { $errors.Add("$groupScope.RawSamples count=$($rawSamples.Count), expected $RequiredSamples") }
    if ($warmupSamples.Count -ne $RequiredWarmups) { $errors.Add("$groupScope.WarmupSamples count=$($warmupSamples.Count), expected $RequiredWarmups") }
    $absoluteValues = [System.Collections.Generic.List[double]]::new()
    $relativeValues = [System.Collections.Generic.List[double]]::new()
    if ($rawSamples.Count -eq $RequiredSamples -and $warmupSamples.Count -eq $RequiredWarmups) {
        for ($index = 0; $index -lt $warmupSamples.Count; $index++) {
            $expectedWarmupOrder = if (($index % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
            [void](Get-NoisePairAnalysis $warmupSamples[$index] $index $expectedWarmupOrder 'warmup' "$groupScope.WarmupSamples" $errors)
        }
        for ($index = 0; $index -lt $rawSamples.Count; $index++) {
            $expectedOrder = if ((($RequiredWarmups + $index) % 2) -eq 0) { 'oracle-first' } else { 'control-first' }
            $sampleValues = Get-NoisePairAnalysis $rawSamples[$index] $index $expectedOrder 'measured' "$groupScope.RawSamples" $errors
            if ($null -ne $sampleValues) { $absoluteValues.Add($sampleValues.Absolute); $relativeValues.Add($sampleValues.Relative) }
        }
    }
    if ($errors.Count -gt 0 -or $absoluteValues.Count -ne $RequiredSamples) {
        if ($absoluteValues.Count -ne $RequiredSamples -and $errors.Count -eq 0) { $errors.Add("$groupScope could not derive $RequiredSamples paired samples") }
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
        if (-not $claimedNumber.Ok -or $claimedNumber.Value -lt 0.0) { $errors.Add("$groupScope.$field missing or invalid"); continue }
        $tolerance = if ($field.EndsWith('Ms')) { 1e-4 } else { 1e-6 }
        if (-not (Test-NumbersClose $claimedNumber.Value $computed[$field] $tolerance 1e-6)) {
            $errors.Add("$groupScope.$field=$($claimedNumber.Value) disagrees with raw-sample recomputation $($computed[$field])")
        }
        $result[$field] = $claimedNumber.Value
    }
    $result.ComputedP95RelativeDifference = $computed.P95RelativeDifference
    $result.ComputedP95AbsoluteDifferenceMs = $computed.P95AbsoluteDifferenceMs
    $result.ComputedMedianRelativeDifference = $computed.MedianRelativeDifference
    $result.ComputedMedianAbsoluteDifferenceMs = $computed.MedianAbsoluteDifferenceMs
    $result.ComputedMaxAbsoluteDifferenceMs = $computed.MaxAbsoluteDifferenceMs
    $result.Errors = @($errors.ToArray())
    $result.Valid = ($errors.Count -eq 0)
    return [pscustomobject]$result
}

function Read-MetricSummary {
    param($Metric, [string]$Scope, [switch]$RequirePositiveMedian)
    if ($null -eq $Metric) {
        Add-Issue 'ERROR' $Scope 'missing'
        return $null
    }
    $values = @{}
    foreach ($field in @('Median', 'Mean', 'Min', 'Max')) {
        $state = Get-PropertyState $Metric $field
        $number = if ($state.Exists) { Get-FiniteNumber $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
        if (-not $number.Ok -or $number.Value -lt 0.0) {
            Add-Issue 'ERROR' $Scope "$field missing or invalid"
            return $null
        }
        $values[$field] = $number.Value
    }
    if ($RequirePositiveMedian -and $values['Median'] -le 0.0) {
        Add-Issue 'ERROR' $Scope 'Median must be positive'
        return $null
    }
    if ($values['Max'] -lt $values['Min']) {
        Add-Issue 'ERROR' $Scope 'Max < Min'
        return $null
    }
    $span = [Math]::Max(1.0, [Math]::Abs($values['Max']))
    foreach ($middle in @('Median', 'Mean')) {
        if ($values[$middle] -lt ($values['Min'] - 1e-9 * $span) -or $values[$middle] -gt ($values['Max'] + 1e-9 * $span)) {
            Add-Issue 'ERROR' $Scope "$middle outside Min/Max"
            return $null
        }
    }
    return [pscustomobject]$values
}

function Get-ConfigPropertyState {
    param([object]$Object, [string]$Name)
    return Get-PropertyState $Object $Name
}

$cliBoundExpectedSamples = $PSBoundParameters.ContainsKey('ExpectedSamples')
$cliBoundExpectedWarmups = $PSBoundParameters.ContainsKey('ExpectedWarmups')
$cliBoundMaxFoldedRatio = $PSBoundParameters.ContainsKey('MaxFoldedRatio')
$cliBoundMaxDivergence = $PSBoundParameters.ContainsKey('MaxForwardReverseDivergence')
$cliBoundMaxNoiseRelative = $PSBoundParameters.ContainsKey('MaxNoiseP95Relative')
$cliBoundMaxNoiseAbsolute = $PSBoundParameters.ContainsKey('MaxNoiseP95AbsoluteMs')
$cliBoundBootstrapIterations = $PSBoundParameters.ContainsKey('BootstrapIterations')
$cliBoundBootstrapSeed = $PSBoundParameters.ContainsKey('BootstrapSeed')

$FoldedLimitByBaseline = @{}
$FoldedLimitByWorkload = @{}
$FoldedLimitByPair = @{}
foreach ($formalPair in $FormalHoldPairLimits.Keys) {
    $FoldedLimitByPair[[string]$formalPair] = [double]$FormalHoldPairLimits[$formalPair]
}
$NoiseP95RelativeByGroup = @{}
$NoiseP95AbsoluteByGroup = @{}

function Read-NumberMap {
    param($MapValue, [string]$MapName, [ValidateSet('folded', 'noise')][string]$Kind)
    $map = @{}
    if ($null -eq $MapValue -or $MapValue -isnot [System.Management.Automation.PSCustomObject]) {
        throw "ThresholdConfig.$MapName must be an object."
    }
    foreach ($property in $MapValue.PSObject.Properties) {
        if ($property.Name.StartsWith('_')) { continue }
        $key = ([string]$property.Name).ToLowerInvariant()
        $number = Get-FiniteNumber $property.Value
        if (-not $number.Ok -or ($Kind -eq 'folded' -and $number.Value -le 0.0) -or ($Kind -eq 'noise' -and $number.Value -lt 0.0)) {
            throw "ThresholdConfig.$MapName.$($property.Name) must be a valid numeric threshold."
        }
        if ($MapName -eq 'maxFoldedRatioByBaseline' -and $key -notin $BaselineOrder) {
            throw "ThresholdConfig.$MapName contains unknown baseline '$key'."
        }
        elseif ($MapName -eq 'maxFoldedRatioByWorkload' -and $key -notin $WorkloadOrder) {
            throw "ThresholdConfig.$MapName contains unknown workload '$key'."
        }
        elseif ($MapName -eq 'maxFoldedRatioByPair') {
            $parts = $key.Split('|')
            if ($parts.Count -ne 2 -or $parts[0] -notin $BaselineOrder -or ($parts[1] -notin $WorkloadOrder -and $parts[1] -cne 'overall')) {
                throw "ThresholdConfig.$MapName key '$key' must be '<baseline>|<workload-or-overall>'."
            }
        }
        elseif (($MapName -eq 'maxNoiseP95RelativeByGroup' -or $MapName -eq 'maxNoiseP95AbsoluteMsByGroup') -and $key -notin $NoiseGroups) {
            throw "ThresholdConfig.$MapName contains unknown noise group '$key'."
        }
        $map[$key] = $number.Value
    }
    return $map
}

if (-not [string]::IsNullOrWhiteSpace($ThresholdConfig)) {
    if (-not (Test-Path -LiteralPath $ThresholdConfig -PathType Leaf)) {
        throw "ThresholdConfig not found: $ThresholdConfig"
    }
    try {
        $config = Get-Content -Raw -LiteralPath $ThresholdConfig -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        throw "ThresholdConfig is not valid JSON: $ThresholdConfig"
    }
    if ($null -eq $config -or $config -isnot [System.Management.Automation.PSCustomObject]) {
        throw 'ThresholdConfig root must be a JSON object.'
    }
    $allowedConfigKeys = @(
        'expectedSamples', 'expectedWarmups', 'maxFoldedRatio',
        'maxForwardReverseDivergence', 'maxNoiseP95Relative', 'maxNoiseP95AbsoluteMs',
        'bootstrapIterations', 'bootstrapSeed',
        'maxFoldedRatioByBaseline', 'maxFoldedRatioByWorkload', 'maxFoldedRatioByPair',
        'maxNoiseP95RelativeByGroup', 'maxNoiseP95AbsoluteMsByGroup'
    )
    foreach ($property in $config.PSObject.Properties) {
        if ($property.Name.StartsWith('_')) { continue }
        if ($property.Name -notin $allowedConfigKeys) {
            throw "ThresholdConfig contains unknown key '$($property.Name)'."
        }
    }

    if (-not $cliBoundExpectedSamples) {
        $state = Get-PropertyState $config 'expectedSamples'
        if ($state.Exists) {
            $number = Get-StrictInteger $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.expectedSamples must be an integer.' }
            $ExpectedSamples = [int]$number.Value
        }
    }
    if (-not $cliBoundExpectedWarmups) {
        $state = Get-PropertyState $config 'expectedWarmups'
        if ($state.Exists) {
            $number = Get-StrictInteger $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.expectedWarmups must be an integer.' }
            $ExpectedWarmups = [int]$number.Value
        }
    }
    if (-not $cliBoundMaxFoldedRatio) {
        $state = Get-PropertyState $config 'maxFoldedRatio'
        if ($state.Exists) {
            $number = Get-FiniteNumber $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.maxFoldedRatio must be numeric.' }
            $MaxFoldedRatio = $number.Value
        }
    }
    if (-not $cliBoundMaxDivergence) {
        $state = Get-PropertyState $config 'maxForwardReverseDivergence'
        if ($state.Exists) {
            $number = Get-FiniteNumber $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.maxForwardReverseDivergence must be numeric.' }
            $MaxForwardReverseDivergence = $number.Value
        }
    }
    if (-not $cliBoundMaxNoiseRelative) {
        $state = Get-PropertyState $config 'maxNoiseP95Relative'
        if ($state.Exists) {
            $number = Get-FiniteNumber $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.maxNoiseP95Relative must be numeric.' }
            $MaxNoiseP95Relative = $number.Value
        }
    }
    if (-not $cliBoundMaxNoiseAbsolute) {
        $state = Get-PropertyState $config 'maxNoiseP95AbsoluteMs'
        if ($state.Exists) {
            $number = Get-FiniteNumber $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.maxNoiseP95AbsoluteMs must be numeric.' }
            $MaxNoiseP95AbsoluteMs = $number.Value
        }
    }
    if (-not $cliBoundBootstrapIterations) {
        $state = Get-PropertyState $config 'bootstrapIterations'
        if ($state.Exists) {
            $number = Get-StrictInteger $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.bootstrapIterations must be an integer.' }
            $BootstrapIterations = [int]$number.Value
        }
    }
    if (-not $cliBoundBootstrapSeed) {
        $state = Get-PropertyState $config 'bootstrapSeed'
        if ($state.Exists) {
            $number = Get-StrictInteger $state.Value
            if (-not $number.Ok) { throw 'ThresholdConfig.bootstrapSeed must be an integer.' }
            $BootstrapSeed = [int]$number.Value
        }
    }
    foreach ($mapSpec in @(
        @('maxFoldedRatioByBaseline', 'folded'),
        @('maxFoldedRatioByWorkload', 'folded'),
        @('maxFoldedRatioByPair', 'folded'),
        @('maxNoiseP95RelativeByGroup', 'noise'),
        @('maxNoiseP95AbsoluteMsByGroup', 'noise')
    )) {
        $state = Get-PropertyState $config $mapSpec[0]
        if (-not $state.Exists) { continue }
        $map = Read-NumberMap $state.Value $mapSpec[0] $mapSpec[1]
        switch ($mapSpec[0]) {
            'maxFoldedRatioByBaseline' { $FoldedLimitByBaseline = $map }
            'maxFoldedRatioByWorkload' { $FoldedLimitByWorkload = $map }
            'maxFoldedRatioByPair' {
                foreach ($pairKey in $map.Keys) {
                    $FoldedLimitByPair[$pairKey] = $map[$pairKey]
                }
            }
            'maxNoiseP95RelativeByGroup' { $NoiseP95RelativeByGroup = $map }
            'maxNoiseP95AbsoluteMsByGroup' { $NoiseP95AbsoluteByGroup = $map }
        }
    }
}

# The pre-existing hold limits are a floor on permissiveness: a config or CLI
# override may tighten them, but can never relax the formal 1.02 gates.
foreach ($formalPair in $FormalHoldPairLimits.Keys) {
    $formalKey = [string]$formalPair
    $formalLimit = [double]$FormalHoldPairLimits[$formalKey]
    if (-not $FoldedLimitByPair.ContainsKey($formalKey) -or [double]$FoldedLimitByPair[$formalKey] -gt $formalLimit) {
        $FoldedLimitByPair[$formalKey] = $formalLimit
    }
}

function Assert-FiniteThreshold([string]$Name, [double]$Value, [switch]$Positive) {
    if ([double]::IsNaN($Value) -or [double]::IsInfinity($Value)) { throw "$Name must be finite." }
    if ($Positive -and $Value -le 0.0) { throw "$Name must be positive." }
    if (-not $Positive -and $Value -lt 0.0) { throw "$Name must be non-negative." }
}

if ($ExpectedSamples -le 0) { throw 'ExpectedSamples must be positive.' }
if ($ExpectedWarmups -lt 0) { throw 'ExpectedWarmups must be non-negative.' }
Assert-FiniteThreshold 'MaxFoldedRatio' $MaxFoldedRatio -Positive
Assert-FiniteThreshold 'MaxForwardReverseDivergence' $MaxForwardReverseDivergence
Assert-FiniteThreshold 'MaxNoiseP95Relative' $MaxNoiseP95Relative
Assert-FiniteThreshold 'MaxNoiseP95AbsoluteMs' $MaxNoiseP95AbsoluteMs
if ($BootstrapIterations -lt 1000) { throw 'BootstrapIterations must be at least 1000.' }
if ($BootstrapSeed -le 0) { throw 'BootstrapSeed must be a positive 32-bit integer.' }

function Resolve-FoldedLimit([string]$Baseline, [string]$WorkloadName) {
    $pairKey = ($Baseline + '|' + $WorkloadName).ToLowerInvariant()
    if ($FoldedLimitByPair.ContainsKey($pairKey)) { return [double]$FoldedLimitByPair[$pairKey] }
    $workloadKey = $WorkloadName.ToLowerInvariant()
    if ($FoldedLimitByWorkload.ContainsKey($workloadKey)) { return [double]$FoldedLimitByWorkload[$workloadKey] }
    $baselineKey = $Baseline.ToLowerInvariant()
    if ($FoldedLimitByBaseline.ContainsKey($baselineKey)) { return [double]$FoldedLimitByBaseline[$baselineKey] }
    return [double]$MaxFoldedRatio
}

function Resolve-NoiseRelativeLimit([string]$GroupName) {
    $key = $GroupName.ToLowerInvariant()
    if ($NoiseP95RelativeByGroup.ContainsKey($key)) { return [double]$NoiseP95RelativeByGroup[$key] }
    return [double]$MaxNoiseP95Relative
}

function Resolve-NoiseAbsoluteLimit([string]$GroupName) {
    $key = $GroupName.ToLowerInvariant()
    if ($NoiseP95AbsoluteByGroup.ContainsKey($key)) { return [double]$NoiseP95AbsoluteByGroup[$key] }
    return [double]$MaxNoiseP95AbsoluteMs
}

$thresholdConfigSha256 = 'built-in'
if (-not [string]::IsNullOrWhiteSpace($ThresholdConfig)) {
    $thresholdConfigSha256 = (Get-FileHash -LiteralPath $ThresholdConfig -Algorithm SHA256).Hash.ToUpperInvariant()
}
$effectiveThresholds = [ordered]@{
    expectedSamples = $ExpectedSamples
    expectedWarmups = $ExpectedWarmups
    maxFoldedRatio = [double]$MaxFoldedRatio
    maxForwardReverseDivergence = [double]$MaxForwardReverseDivergence
    maxNoiseP95Relative = [double]$MaxNoiseP95Relative
    maxNoiseP95AbsoluteMs = [double]$MaxNoiseP95AbsoluteMs
    bootstrapIterations = $BootstrapIterations
    bootstrapSeed = $BootstrapSeed
    maxFoldedRatioByBaseline = Get-OrderedNumberMap $FoldedLimitByBaseline
    maxFoldedRatioByWorkload = Get-OrderedNumberMap $FoldedLimitByWorkload
    maxFoldedRatioByPair = Get-OrderedNumberMap $FoldedLimitByPair
    maxNoiseP95RelativeByGroup = Get-OrderedNumberMap $NoiseP95RelativeByGroup
    maxNoiseP95AbsoluteMsByGroup = Get-OrderedNumberMap $NoiseP95AbsoluteByGroup
}
$effectiveThresholdsJson = ($effectiveThresholds | ConvertTo-Json -Depth 8 -Compress)
$effectiveThresholdsSha256 = Get-Sha256Hex $effectiveThresholdsJson

try {
    $rootFull = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Root))
}
catch {
    Write-Output "ERROR: invalid Root path: $Root"
    exit 2
}
$reportRoot = Join-Path $rootFull 'report'
if (-not (Test-Path -LiteralPath $reportRoot -PathType Container)) {
    Write-Output "ERROR: report directory not found: $reportRoot"
    exit 2
}

$actualHarnessFiles = @{}
$harnessDir = Join-Path $rootFull 'harness'
foreach ($harnessName in $HarnessFileNames) {
    $harnessPath = Join-Path $harnessDir $harnessName
    if (-not (Test-Path -LiteralPath $harnessPath -PathType Leaf)) {
        Add-Issue 'ERROR' 'HARNESS' "Harness file missing: $harnessPath"
        continue
    }
    $item = Get-Item -LiteralPath $harnessPath
    if ($item.Length -le 0) {
        Add-Issue 'ERROR' 'HARNESS' "Harness file is empty: $harnessPath"
        continue
    }
    $actualHarnessFiles[$harnessName] = [pscustomobject]@{
        Sha256 = (Get-FileHash -LiteralPath $harnessPath -Algorithm SHA256).Hash.ToUpperInvariant()
        Bytes = [int64]$item.Length
    }
}

$harnessAnchorParts = [System.Collections.Generic.List[string]]::new()
$runnerPath = Join-Path $rootFull 'runner.ps1'
if (Test-Path -LiteralPath $runnerPath -PathType Leaf) {
    $runnerText = Get-Content -Raw -LiteralPath $runnerPath -Encoding UTF8
    $runnerPinSpecs = @(
        @('tscs-harness.exe', '$expectedHarness'),
        @('tscs-harness.dll', '$expectedHarnessDll'),
        @('tscs-harness.deps.json', '$expectedHarnessDeps'),
        @('tscs-harness.runtimeconfig.json', '$expectedHarnessRuntimeConfig')
    )
    $runnerPinValidCount = 0
    foreach ($pinSpec in $runnerPinSpecs) {
        $harnessName = [string]$pinSpec[0]
        $runnerVariable = [string]$pinSpec[1]
        $pattern = '(?m)^\s*' + [regex]::Escape($runnerVariable) + '\s*=\s*''([0-9A-Fa-f]{64})''\s*,?\s*$'
        $pinMatch = [regex]::Match($runnerText, $pattern)
        if (-not $pinMatch.Success) {
            Add-Issue 'ERROR' 'HARNESS' "runner.ps1 is missing or has an invalid embedded $runnerVariable pin"
            continue
        }
        $runnerPinValidCount++
        $embeddedSha = $pinMatch.Groups[1].Value.ToUpperInvariant()
        if ($actualHarnessFiles.ContainsKey($harnessName) -and [string]$actualHarnessFiles[$harnessName].Sha256 -cne $embeddedSha) {
            Add-Issue 'ERROR' 'HARNESS' "$harnessName SHA-256 '$([string]$actualHarnessFiles[$harnessName].Sha256)' disagrees with runner.ps1 embedded $runnerVariable pin '$embeddedSha'"
        }
    }
    if ($runnerPinValidCount -eq $runnerPinSpecs.Count) { $harnessAnchorParts.Add('runner-embedded') }
}
else {
    Add-Issue 'WARN' 'HARNESS' 'runner.ps1 is absent; root harness is not cross-checked against runner-embedded pins'
}

$externalHarnessPinSpecs = @(
    @('tscs-harness.exe', 'ExpectedHarness', $ExpectedHarness),
    @('tscs-harness.dll', 'ExpectedHarnessDll', $ExpectedHarnessDll),
    @('tscs-harness.deps.json', 'ExpectedHarnessDeps', $ExpectedHarnessDeps),
    @('tscs-harness.runtimeconfig.json', 'ExpectedHarnessRuntimeConfig', $ExpectedHarnessRuntimeConfig)
)
$externalHarnessPinSummary = [System.Collections.Generic.List[string]]::new()
$externalHarnessPinsSupplied = 0
$externalHarnessPinsValid = 0
foreach ($pinSpec in $externalHarnessPinSpecs) {
    $harnessName = [string]$pinSpec[0]
    $paramName = [string]$pinSpec[1]
    $rawPin = [string]$pinSpec[2]
    if ([string]::IsNullOrWhiteSpace($rawPin)) { continue }
    $externalHarnessPinsSupplied++
    if ($rawPin -notmatch '^[0-9A-Fa-f]{64}$') {
        Add-Issue 'ERROR' 'HARNESS' "$paramName must be a 64-hex SHA-256; got '$rawPin'"
        continue
    }
    $expectedSha = $rawPin.ToUpperInvariant()
    $externalHarnessPinsValid++
    $externalHarnessPinSummary.Add($harnessName + '=' + $expectedSha)
    if ($actualHarnessFiles.ContainsKey($harnessName) -and [string]$actualHarnessFiles[$harnessName].Sha256 -cne $expectedSha) {
        Add-Issue 'ERROR' 'HARNESS' "$harnessName SHA-256 '$([string]$actualHarnessFiles[$harnessName].Sha256)' disagrees with external $paramName pin '$expectedSha'"
    }
}
if ($externalHarnessPinsSupplied -gt 0 -and $externalHarnessPinsValid -eq $externalHarnessPinsSupplied) {
    $harnessAnchorParts.Add('external-sha256')
}
$harnessAnchorMode = if ($harnessAnchorParts.Count -gt 0) { $harnessAnchorParts -join '+' } else { 'unanchored-root-only' }

$expectedHarnessIdentity = $null
$harnessDllPath = Join-Path $harnessDir 'tscs-harness.dll'
if (Test-Path -LiteralPath $harnessDllPath -PathType Leaf) {
    try {
        $expectedHarnessIdentity = Get-PinnedHarnessIdentity $harnessDllPath
    }
    catch {
        Add-Issue 'ERROR' 'HARNESS' "Harness DLL metadata is unreadable: $($_.Exception.Message)"
    }
}

$reports = @{}
$payloadDigestBySha = @{}
$candidateShaMap = @{}

function Validate-GroupDocument {
    param(
        [string]$GroupName,
        [string]$Baseline,
        [string]$Direction,
        [object]$Doc
    )
    $entry = $reports[$GroupName]
    $scope = $GroupName
    if ($null -eq $Doc) {
        Add-Issue 'ERROR' $scope 'summary.json is null'
        $entry.Valid = $false
        return
    }
    $startErrors = $script:HardErrorCount

    $statusState = Get-PropertyState $Doc 'Status'
    if (-not $statusState.Exists -or [string]$statusState.Value -cne 'pass') { Add-Issue 'ERROR' $scope 'Status must be pass' }
    $passedState = Get-PropertyState $Doc 'Passed'
    if (-not $passedState.Exists -or $passedState.Value -isnot [bool] -or -not $passedState.Value) { Add-Issue 'ERROR' $scope 'Passed must be true' }
    $failureState = Get-PropertyState $Doc 'Failure'
    if ($failureState.Exists -and $null -ne $failureState.Value -and -not [string]::IsNullOrWhiteSpace([string]$failureState.Value)) {
        Add-Issue 'ERROR' $scope "Failure is non-empty: $($failureState.Value)"
    }
    foreach ($flag in @('TimedOut', 'RuntimeBudgetExceeded', 'MemoryLimitExceeded', 'ServerGc', 'CandidateUsesDotnet')) {
        $state = Get-PropertyState $Doc $flag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or $state.Value) { Add-Issue 'ERROR' $scope "$flag must be false" }
    }
    foreach ($flag in @('OraclePayloadUnchangedDuringRun', 'CandidatePayloadUnchangedDuringRun')) {
        $state = Get-PropertyState $Doc $flag
        if (-not $state.Exists -or $state.Value -isnot [bool] -or -not $state.Value) { Add-Issue 'ERROR' $scope "$flag must be true" }
    }
    $samplesState = Get-PropertyState $Doc 'Samples'
    $samplesNumber = if ($samplesState.Exists) { Get-StrictInteger $samplesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if ($samplesNumber.Ok) { $entry.Samples = $samplesNumber.Value }
    if (-not $samplesNumber.Ok -or $samplesNumber.Value -ne $ExpectedSamples) { Add-Issue 'ERROR' $scope "Samples must be $ExpectedSamples" }
    $warmupsState = Get-PropertyState $Doc 'Warmups'
    $warmupsNumber = if ($warmupsState.Exists) { Get-StrictInteger $warmupsState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if ($warmupsNumber.Ok) { $entry.Warmups = $warmupsNumber.Value }
    if (-not $warmupsNumber.Ok -or $warmupsNumber.Value -ne $ExpectedWarmups) { Add-Issue 'ERROR' $scope "Warmups must be $ExpectedWarmups" }
    foreach ($spec in @(
        @('TimeoutMs', $ExpectedTimeoutMs),
        @('MaxRuntimeMs', $ExpectedMaxRuntimeMs),
        @('ProcessMemoryLimitBytes', $ExpectedProcessMemoryLimitBytes),
        @('JobMemoryLimitBytes', $ExpectedJobMemoryLimitBytes)
    )) {
        $state = Get-PropertyState $Doc $spec[0]
        $number = if ($state.Exists) { Get-StrictInteger $state.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $number.Ok -or $number.Value -ne $spec[1]) { Add-Issue 'ERROR' $scope "$($spec[0]) must be $($spec[1])" }
    }

    $timestampState = Get-PropertyState $Doc 'TimestampUtc'
    $parsedTimestamp = [DateTimeOffset]::MinValue
    if (-not $timestampState.Exists -or -not [DateTimeOffset]::TryParse([string]$timestampState.Value, $Invariant, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsedTimestamp)) {
        Add-Issue 'ERROR' $scope 'TimestampUtc missing or invalid'
    }

    $schemaState = Get-PropertyState $Doc 'HarnessSchemaVersion'
    $schemaNumber = if ($schemaState.Exists) { Get-StrictInteger $schemaState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $schemaNumber.Ok -or $schemaNumber.Value -ne $HarnessSchemaVersion) {
        Add-Issue 'ERROR' $scope "HarnessSchemaVersion=$($schemaState.Value), expected $HarnessSchemaVersion (legacy v1 summary is unsupported for raw/CI analysis)"
    }
    $timingState = Get-PropertyState $Doc 'TimingProtocolVersion'
    $timingNumber = if ($timingState.Exists) { Get-StrictInteger $timingState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $timingNumber.Ok -or $timingNumber.Value -ne $TimingProtocolVersion) {
        Add-Issue 'ERROR' $scope "TimingProtocolVersion=$($timingState.Value), expected $TimingProtocolVersion"
    }
    $harnessShas = @{}
    foreach ($spec in @(
        @('HarnessExecutableSha256', 'tscs-harness.exe'),
        @('HarnessDllSha256', 'tscs-harness.dll'),
        @('HarnessDepsSha256', 'tscs-harness.deps.json'),
        @('HarnessRuntimeConfigSha256', 'tscs-harness.runtimeconfig.json')
    )) {
        $shaState = Get-PropertyState $Doc $spec[0]
        $sha = if ($shaState.Exists) { Sha ([string]$shaState.Value) } else { '' }
        if ($sha.Length -ne 64) { Add-Issue 'ERROR' $scope "$($spec[0]) missing or invalid" }
        if ($actualHarnessFiles.ContainsKey($spec[1]) -and $sha.Length -eq 64 -and $sha -cne [string]$actualHarnessFiles[$spec[1]].Sha256) {
            Add-Issue 'ERROR' $scope "$($spec[0]) disagrees with actual harness file $($spec[1])"
        }
        $bytesField = $spec[0].Replace('Sha256', 'Bytes')
        $bytesState = Get-PropertyState $Doc $bytesField
        $bytesNumber = if ($bytesState.Exists) { Get-StrictInteger $bytesState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
        if (-not $bytesNumber.Ok -or $bytesNumber.Value -le 0) { Add-Issue 'ERROR' $scope "$bytesField invalid" }
        elseif ($actualHarnessFiles.ContainsKey($spec[1]) -and $bytesNumber.Value -ne [int64]$actualHarnessFiles[$spec[1]].Bytes) {
            Add-Issue 'ERROR' $scope "$bytesField disagrees with actual harness file $($spec[1])"
        }
        $harnessShas[$spec[1]] = $sha
    }
    $mvidState = Get-PropertyState $Doc 'HarnessAssemblyMvid'
    $mvid = if ($mvidState.Exists) { [string]$mvidState.Value } else { '' }
    $parsedMvid = [Guid]::Empty
    if ([string]::IsNullOrWhiteSpace($mvid) -or -not [Guid]::TryParse($mvid, [ref]$parsedMvid)) { Add-Issue 'ERROR' $scope 'HarnessAssemblyMvid missing or invalid' }
    foreach ($textField in @('HarnessSourceCommit', 'HarnessInformationalVersion', 'HarnessAssemblyVersion')) {
        $textState = Get-PropertyState $Doc $textField
        if (-not $textState.Exists -or [string]::IsNullOrWhiteSpace([string]$textState.Value)) { Add-Issue 'ERROR' $scope "$textField missing" }
    }
    $frequencyState = Get-PropertyState $Doc 'StopwatchFrequencyHz'
    $frequencyNumber = if ($frequencyState.Exists) { Get-StrictInteger $frequencyState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
    if (-not $frequencyNumber.Ok -or $frequencyNumber.Value -le 0) { Add-Issue 'ERROR' $scope 'StopwatchFrequencyHz missing or invalid' }
    $unchangedState = Get-PropertyState $Doc 'HarnessIdentityUnchangedDuringRun'
    if (-not $unchangedState.Exists -or $unchangedState.Value -isnot [bool] -or -not $unchangedState.Value) { Add-Issue 'ERROR' $scope 'HarnessIdentityUnchangedDuringRun must be true' }
    $entry.HarnessIdentity = [pscustomobject]@{
        HarnessSchemaVersion = if ($schemaNumber.Ok) { [int64]$schemaNumber.Value } else { [int64]0 }
        TimingProtocolVersion = if ($timingNumber.Ok) { [int64]$timingNumber.Value } else { [int64]0 }
        ExecutableSha256 = if ($harnessShas.ContainsKey('tscs-harness.exe')) { [string]$harnessShas['tscs-harness.exe'] } else { '' }
        DllSha256 = if ($harnessShas.ContainsKey('tscs-harness.dll')) { [string]$harnessShas['tscs-harness.dll'] } else { '' }
        DepsSha256 = if ($harnessShas.ContainsKey('tscs-harness.deps.json')) { [string]$harnessShas['tscs-harness.deps.json'] } else { '' }
        RuntimeConfigSha256 = if ($harnessShas.ContainsKey('tscs-harness.runtimeconfig.json')) { [string]$harnessShas['tscs-harness.runtimeconfig.json'] } else { '' }
        AssemblyMvid = $mvid
        SourceCommit = if ((Get-PropertyState $Doc 'HarnessSourceCommit').Exists) { [string]$Doc.HarnessSourceCommit } else { '' }
        InformationalVersion = if ((Get-PropertyState $Doc 'HarnessInformationalVersion').Exists) { [string]$Doc.HarnessInformationalVersion } else { '' }
        AssemblyVersion = if ((Get-PropertyState $Doc 'HarnessAssemblyVersion').Exists) { [string]$Doc.HarnessAssemblyVersion } else { '' }
        StopwatchFrequencyHz = if ($frequencyNumber.Ok) { [int64]$frequencyNumber.Value } else { [int64]0 }
    }
    if ($null -ne $expectedHarnessIdentity) {
        $expectedMvid = [Guid]::Parse([string]$expectedHarnessIdentity.AssemblyMvid)
        if ($parsedMvid -ne [Guid]::Empty -and $parsedMvid -ne $expectedMvid) {
            Add-Issue 'ERROR' $scope "HarnessAssemblyMvid '$mvid' differs from pinned DLL metadata '$($expectedHarnessIdentity.AssemblyMvid)'"
        }
        $expectedVersion = [string]$expectedHarnessIdentity.AssemblyVersion
        $reportedVersion = [string]$entry.HarnessIdentity.AssemblyVersion
        if (-not [string]::IsNullOrWhiteSpace($reportedVersion) -and $reportedVersion -cne $expectedVersion) {
            Add-Issue 'ERROR' $scope "HarnessAssemblyVersion '$reportedVersion' differs from pinned DLL metadata '$expectedVersion'"
        }
        $expectedCommit = [string]$expectedHarnessIdentity.SourceCommit
        $reportedCommit = [string]$entry.HarnessIdentity.SourceCommit
        if (-not [string]::IsNullOrWhiteSpace($reportedCommit) -and $reportedCommit -cne $expectedCommit) {
            Add-Issue 'ERROR' $scope "HarnessSourceCommit '$reportedCommit' differs from pinned DLL metadata '$expectedCommit'"
        }
        $expectedInfo = [string]$expectedHarnessIdentity.InformationalVersion
        $reportedInfo = [string]$entry.HarnessIdentity.InformationalVersion
        if (-not [string]::IsNullOrWhiteSpace($reportedInfo) -and $reportedInfo -cne $expectedInfo) {
            Add-Issue 'ERROR' $scope "HarnessInformationalVersion '$reportedInfo' differs from pinned DLL metadata '$expectedInfo'"
        }
        $expectedFrequency = [int64]$expectedHarnessIdentity.StopwatchFrequencyHz
        if ($frequencyNumber.Ok -and $frequencyNumber.Value -gt 0 -and $frequencyNumber.Value -ne $expectedFrequency) {
            Add-Issue 'ERROR' $scope "StopwatchFrequencyHz '$($frequencyNumber.Value)' differs from trusted host Stopwatch.Frequency '$expectedFrequency'"
        }
    }

    $machineState = Get-PropertyState $Doc 'Machine'
    if (-not $machineState.Exists -or $null -eq $machineState.Value) {
        Add-Issue 'ERROR' $scope 'Machine missing'
    }
    else {
        $machine = $machineState.Value
        $nameState = Get-PropertyState $machine 'MachineName'
        $cpuState = Get-PropertyState $machine 'LogicalProcessorCount'
        $osState = Get-PropertyState $machine 'OperatingSystem'
        $archState = Get-PropertyState $machine 'ProcessArchitecture'
        $dotnetState = Get-PropertyState $machine 'DotnetVersion'
        $cpuNumber = if ($cpuState.Exists) { Get-StrictInteger $cpuState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]0 } }
        $entry.Machine = [pscustomobject]@{
            MachineName = if ($nameState.Exists) { [string]$nameState.Value } else { '' }
            LogicalProcessorCount = if ($cpuNumber.Ok) { $cpuNumber.Value } else { [int64]0 }
            OperatingSystem = if ($osState.Exists) { [string]$osState.Value } else { '' }
            ProcessArchitecture = if ($archState.Exists) { [string]$archState.Value } else { '' }
            DotnetVersion = if ($dotnetState.Exists) { [string]$dotnetState.Value } else { '' }
        }
        if ([string]::IsNullOrWhiteSpace($entry.Machine.MachineName)) { Add-Issue 'ERROR' $scope 'Machine.MachineName missing' }
        if ($entry.Machine.LogicalProcessorCount -le 0) { Add-Issue 'ERROR' $scope 'Machine.LogicalProcessorCount invalid' }
        foreach ($field in @('OperatingSystem', 'ProcessArchitecture', 'DotnetVersion')) {
            if ([string]::IsNullOrWhiteSpace([string]$entry.Machine.$field)) { Add-Issue 'ERROR' $scope "Machine.$field missing" }
        }
    }

    $oracleRole = if ($Direction -eq 'forward') { $Baseline } else { 'candidate' }
    $candidateRole = if ($Direction -eq 'forward') { 'candidate' } else { $Baseline }
    $oracleShaState = Get-PropertyState $Doc 'OracleExecutableSha256'
    $candidateShaState = Get-PropertyState $Doc 'CandidateExecutableSha256'
    $oracleSha = if ($oracleShaState.Exists) { Sha ([string]$oracleShaState.Value) } else { '' }
    $candidateSha = if ($candidateShaState.Exists) { Sha ([string]$candidateShaState.Value) } else { '' }
    if ($oracleSha.Length -ne 64) { Add-Issue 'ERROR' $scope 'OracleExecutableSha256 missing or invalid' }
    if ($candidateSha.Length -ne 64) { Add-Issue 'ERROR' $scope 'CandidateExecutableSha256 missing or invalid' }
    $entry.OracleSha = $oracleSha
    $entry.CandidateSha = $candidateSha

    foreach ($spec in @(
        @('OracleExecutable', $oracleSha, 'OraclePayload', 'OraclePayloadDigest'),
        @('CandidateExecutable', $candidateSha, 'CandidatePayload', 'CandidatePayloadDigest')
    )) {
        $pathState = Get-PropertyState $Doc $spec[0]
        $exePath = if ($pathState.Exists) { [string]$pathState.Value } else { '' }
        if ([string]::IsNullOrWhiteSpace($exePath)) { Add-Issue 'ERROR' $scope "$($spec[0]) missing" }
        $digestState = Get-PropertyState $Doc $spec[3]
        $digest = if ($digestState.Exists) { Sha ([string]$digestState.Value) } else { '' }
        if ($digest.Length -ne 64) {
            Add-Issue 'ERROR' $scope "$($spec[3]) missing or invalid"
        }
        elseif ($spec[1].Length -eq 64) {
            if ($payloadDigestBySha.ContainsKey($spec[1])) {
                if ($payloadDigestBySha[$spec[1]] -cne $digest) { Add-Issue 'ERROR' $scope "$($spec[3]) differs from the same executable in another report" }
            }
            else {
                $payloadDigestBySha[$spec[1]] = $digest
            }
        }
        $payloadState = Get-PropertyState $Doc $spec[2]
        if (-not $payloadState.Exists -or $null -eq $payloadState.Value -or @($payloadState.Value).Count -lt 1) {
            Add-Issue 'ERROR' $scope "$($spec[2]) missing or empty"
        }
        else {
            $leaf = if ([string]::IsNullOrWhiteSpace($exePath)) { '' } else { [IO.Path]::GetFileName($exePath) }
            foreach ($payloadEntry in @($payloadState.Value)) {
                $entryNameState = Get-PropertyState $payloadEntry 'Name'
                $entrySizeState = Get-PropertyState $payloadEntry 'SizeBytes'
                $entryShaState = Get-PropertyState $payloadEntry 'Sha256'
                $entrySize = if ($entrySizeState.Exists) { Get-StrictInteger $entrySizeState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
                $entrySha = if ($entryShaState.Exists) { Sha ([string]$entryShaState.Value) } else { '' }
                if (-not $entryNameState.Exists -or [string]::IsNullOrWhiteSpace([string]$entryNameState.Value) -or -not $entrySize.Ok -or $entrySize.Value -lt 0 -or $entrySha.Length -ne 64) {
                    Add-Issue 'ERROR' $scope "$($spec[2]) contains an incomplete entry"
                }
                elseif ($leaf.Length -gt 0 -and [string]::Equals([string]$entryNameState.Value, $leaf, [StringComparison]::OrdinalIgnoreCase) -and $spec[1].Length -eq 64) {
                    if ($entrySha -cne $spec[1]) { Add-Issue 'ERROR' $scope "$($spec[2]) executable entry SHA disagrees with executable SHA" }
                }
            }
        }
    }

    $workloadsState = Get-PropertyState $Doc 'Workloads'
    if (-not $workloadsState.Exists -or $null -eq $workloadsState.Value) {
        Add-Issue 'ERROR' $scope 'Workloads missing'
    }
    else {
        $workloads = @($workloadsState.Value)
        if ($workloads.Count -ne $WorkloadOrder.Count) {
            Add-Issue 'ERROR' $scope "Workloads count=$($workloads.Count), expected $($WorkloadOrder.Count)"
        }
        else {
            for ($index = 0; $index -lt $WorkloadOrder.Count; $index++) {
                $workloadName = $WorkloadOrder[$index]
                $workload = $workloads[$index]
                $workloadScope = "$scope|$workloadName"
                if ($null -eq $workload) { Add-Issue 'ERROR' $workloadScope 'workload is null'; continue }
                $nameState = Get-PropertyState $workload 'Name'
                if (-not $nameState.Exists -or [string]$nameState.Value -cne $workloadName) {
                    Add-Issue 'ERROR' $workloadScope "workload Name must be $workloadName"
                }
                $oracleElapsedState = Get-PropertyState $workload 'OracleElapsedMs'
                $candidateElapsedState = Get-PropertyState $workload 'CandidateElapsedMs'
                $oracleElapsed = Read-MetricSummary $(if ($oracleElapsedState.Exists) { $oracleElapsedState.Value } else { $null }) "$workloadScope OracleElapsedMs" -RequirePositiveMedian
                $candidateElapsed = Read-MetricSummary $(if ($candidateElapsedState.Exists) { $candidateElapsedState.Value } else { $null }) "$workloadScope CandidateElapsedMs" -RequirePositiveMedian
                foreach ($metricName in @('OracleCpuMs', 'CandidateCpuMs', 'OraclePeakWorkingSetBytes', 'CandidatePeakWorkingSetBytes')) {
                    $metricState = Get-PropertyState $workload $metricName
                    [void](Read-MetricSummary $(if ($metricState.Exists) { $metricState.Value } else { $null }) "$workloadScope $metricName")
                }
                $ratio = $null
                if ($null -ne $oracleElapsed -and $null -ne $candidateElapsed) {
                    $ratio = $candidateElapsed.Median / $oracleElapsed.Median
                    $ratioState = Get-PropertyState $workload 'ElapsedRatio'
                    $ratioNumber = if ($ratioState.Exists) { Get-FiniteNumber $ratioState.Value } else { [pscustomobject]@{ Ok = $false; Value = [double]0 } }
                    if (-not $ratioNumber.Ok -or $ratioNumber.Value -le 0.0 -or -not (Test-NumbersClose $ratioNumber.Value $ratio 1e-9 1e-7)) {
                        Add-Issue 'ERROR' $workloadScope 'ElapsedRatio disagrees with candidate/oracle medians'
                    }
                }
                $fingerprintState = Get-PropertyState $workload 'OutputFingerprint'
                $fingerprint = if ($fingerprintState.Exists) { Sha ([string]$fingerprintState.Value) } else { '' }
                if ($fingerprint.Length -ne 64) { Add-Issue 'ERROR' $workloadScope 'OutputFingerprint missing or invalid' }
                $rawAnalysis = Get-WorkloadRawAnalysis $workload $workloadName $fingerprint $ExpectedSamples $ExpectedWarmups $workloadScope
                foreach ($rawError in @($rawAnalysis.Errors)) { Add-Issue 'ERROR' $workloadScope $rawError }
                $workMetricsState = Get-PropertyState $workload 'WorkMetrics'
                $workMetricsKey = ''
                if ($workloadName -eq 'version') {
                    if ($workMetricsState.Exists -and $null -ne $workMetricsState.Value) { Add-Issue 'WARN' $workloadScope 'WorkMetrics present for version' }
                }
                elseif (-not $workMetricsState.Exists -or $null -eq $workMetricsState.Value) {
                    Add-Issue 'ERROR' $workloadScope 'WorkMetrics missing'
                }
                else {
                    $parts = [System.Collections.Generic.List[string]]::new()
                    foreach ($field in $WorkMetricsFields) {
                        $fieldState = Get-PropertyState $workMetricsState.Value $field
                        $fieldNumber = if ($fieldState.Exists) { Get-StrictInteger $fieldState.Value } else { [pscustomobject]@{ Ok = $false; Value = [int64]-1 } }
                        if (-not $fieldNumber.Ok -or $fieldNumber.Value -lt 0) {
                            Add-Issue 'ERROR' $workloadScope "WorkMetrics.$field missing or invalid"
                            continue
                        }
                        if ($field -eq 'Diagnostics' -and $fieldNumber.Value -ne 0) { Add-Issue 'ERROR' $workloadScope "WorkMetrics.Diagnostics=$($fieldNumber.Value), expected 0" }
                        if ($field -eq 'EmittedFiles' -and $fieldNumber.Value -le 0) { Add-Issue 'ERROR' $workloadScope 'WorkMetrics.EmittedFiles must be > 0' }
                        $parts.Add($field + '=' + $fieldNumber.Value)
                    }
                    if ($parts.Count -eq $WorkMetricsFields.Count) { $workMetricsKey = $parts -join ';' }
                }
                $entry.Workloads[$workloadName] = [pscustomobject]@{
                    OracleMedian = if ($null -ne $rawAnalysis.OracleMedian) { $rawAnalysis.OracleMedian } elseif ($null -ne $oracleElapsed) { $oracleElapsed.Median } else { $null }
                    CandidateMedian = if ($null -ne $rawAnalysis.CandidateMedian) { $rawAnalysis.CandidateMedian } elseif ($null -ne $candidateElapsed) { $candidateElapsed.Median } else { $null }
                    Ratio = $ratio
                    Fingerprint = $fingerprint
                    WorkMetricsKey = $workMetricsKey
                    RawValid = [bool]$rawAnalysis.Valid
                    OracleElapsed = @($rawAnalysis.OracleElapsed)
                    CandidateElapsed = @($rawAnalysis.CandidateElapsed)
                    Orders = @($rawAnalysis.Orders)
                }
            }
        }
    }

    $noiseState = Get-PropertyState $Doc 'NoiseControl'
    if (-not $noiseState.Exists -or $null -eq $noiseState.Value) {
        Add-Issue 'ERROR' $scope 'NoiseControl missing'
    }
    else {
        foreach ($noiseSpec in @(
            @('Version', 'version'),
            @('Medium', 'medium'),
            @('Declarations', 'declarations'),
            @('HugeFile', 'huge-file')
        )) {
            $noiseGroup = $noiseSpec[0]
            $noiseWorkload = $noiseSpec[1]
            $analysis = Get-NoiseGroupAnalysis $noiseState.Value $noiseGroup $ExpectedSamples $ExpectedWarmups $scope $oracleSha
            foreach ($noiseError in @($analysis.Errors)) { Add-Issue 'ERROR' $scope $noiseError }
            $entry.NoiseGroups[$noiseWorkload] = $analysis
            if ($noiseGroup -ceq 'Version') { $entry.NoiseVersion = $analysis }
            elseif ($noiseGroup -ceq 'Medium') { $entry.NoiseMedium = $analysis }
        }
    }

    $entry.Valid = ($script:HardErrorCount -eq $startErrors)
}

foreach ($baseline in $BaselineOrder) {
    foreach ($direction in $DirectionOrder) {
        $groupName = "$baseline-$direction"
        $entry = @{
            GroupName = $groupName
            Baseline = $baseline
            Direction = $direction
            SummaryPath = Join-Path $reportRoot "$groupName\summary.json"
            State = 'MISSING_SUMMARY'
            Valid = $false
            Doc = $null
            Workloads = @{}
            Samples = $null
            Warmups = $null
            Machine = $null
            OracleSha = ''
            CandidateSha = ''
            HarnessIdentity = $null
            NoiseGroups = @{}
            NoiseVersion = $null
            NoiseMedium = $null
        }
        $reports[$groupName] = $entry
        if (-not (Test-Path -LiteralPath $entry.SummaryPath -PathType Leaf)) {
            Add-Issue 'ERROR' $groupName 'summary.json missing'
            continue
        }
        try {
            $doc = Get-Content -Raw -LiteralPath $entry.SummaryPath -Encoding UTF8 | ConvertFrom-Json
        }
        catch {
            Add-Issue 'ERROR' $groupName "summary.json invalid JSON: $($_.Exception.Message)"
            $entry.State = 'INVALID_JSON'
            continue
        }
        $entry.State = 'LOADED'
        $entry.Doc = $doc
        Validate-GroupDocument $groupName $baseline $direction $doc
    }
}

$machineRows = @($reports.Values | Where-Object { $_.State -eq 'LOADED' -and $null -ne $_.Machine } | ForEach-Object { $_.Machine })
if ($machineRows.Count -eq 8) {
    foreach ($field in @('MachineName', 'LogicalProcessorCount', 'OperatingSystem', 'ProcessArchitecture', 'DotnetVersion')) {
        $values = @($machineRows | ForEach-Object { [string]$_.$field } | Sort-Object -Unique)
        if ($values.Count -ne 1) { Add-Issue 'ERROR' 'ALL' "Machine.$field differs across reports: $($values -join ', ')" }
    }
}

$harnessRows = @($reports.Values | Where-Object { $_.State -eq 'LOADED' -and $null -ne $_.HarnessIdentity } | ForEach-Object { $_.HarnessIdentity })
if ($harnessRows.Count -ne 8) {
    Add-Issue 'ERROR' 'ALL' "Harness identity metadata count=$($harnessRows.Count), expected 8"
}
else {
    foreach ($field in @(
        'HarnessSchemaVersion', 'TimingProtocolVersion',
        'ExecutableSha256', 'DllSha256', 'DepsSha256', 'RuntimeConfigSha256',
        'AssemblyMvid', 'SourceCommit', 'InformationalVersion', 'AssemblyVersion', 'StopwatchFrequencyHz'
    )) {
        $values = @($harnessRows | ForEach-Object { [string]$_.$field } | Sort-Object -Unique)
        if ($values.Count -ne 1) { Add-Issue 'ERROR' 'ALL' "Harness identity $field differs across reports: $($values -join ', ')" }
    }
    if ($harnessRows | Where-Object { $_.HarnessSchemaVersion -ne $HarnessSchemaVersion -or $_.TimingProtocolVersion -ne $TimingProtocolVersion }) {
        Add-Issue 'ERROR' 'ALL' 'Harness schema/timing version mismatch across reports'
    }
}

$candidateShas = @($reports.Values | Where-Object { $_.State -eq 'LOADED' } | ForEach-Object {
    if ($_.Direction -eq 'forward') { $_.CandidateSha } else { $_.OracleSha }
} | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
if ($candidateShas.Count -gt 1) {
    Add-Issue 'ERROR' 'ALL' "New-candidate SHA differs across reports: $($candidateShas -join ', ')"
}

foreach ($baseline in $BaselineOrder) {
    $forward = $reports["$baseline-forward"]
    $reverse = $reports["$baseline-reverse"]
    if ($forward.State -ne 'LOADED' -or $reverse.State -ne 'LOADED') { continue }
    if ($forward.CandidateSha.Length -eq 64 -and $reverse.OracleSha.Length -eq 64 -and $forward.CandidateSha -cne $reverse.OracleSha) {
        Add-Issue 'ERROR' $baseline 'forward candidate SHA differs from reverse oracle SHA'
    }
    if ($forward.OracleSha.Length -eq 64 -and $reverse.CandidateSha.Length -eq 64 -and $forward.OracleSha -cne $reverse.CandidateSha) {
        Add-Issue 'ERROR' $baseline 'forward oracle/baseline SHA differs from reverse candidate/baseline SHA'
    }
}

foreach ($workloadName in $WorkloadOrder) {
    $fingerprints = [System.Collections.Generic.List[string]]::new()
    $workMetrics = [System.Collections.Generic.List[string]]::new()
    foreach ($baseline in $BaselineOrder) {
        foreach ($direction in $DirectionOrder) {
            $entry = $reports["$baseline-$direction"]
            if ($entry.State -ne 'LOADED' -or -not $entry.Workloads.ContainsKey($workloadName)) { continue }
            $item = $entry.Workloads[$workloadName]
            if ($item.Fingerprint.Length -eq 64) { $fingerprints.Add($item.Fingerprint) }
            if ($workloadName -ne 'version' -and -not [string]::IsNullOrWhiteSpace($item.WorkMetricsKey)) { $workMetrics.Add($item.WorkMetricsKey) }
        }
    }
    if ($fingerprints.Count -gt 0 -and @($fingerprints | Sort-Object -Unique).Count -ne 1) {
        Add-Issue 'ERROR' "ALL|$workloadName" 'OutputFingerprint differs across loaded reports'
    }
    if ($workloadName -ne 'version' -and $workMetrics.Count -gt 0 -and @($workMetrics | Sort-Object -Unique).Count -ne 1) {
        Add-Issue 'ERROR' "ALL|$workloadName" 'WorkMetrics differ across loaded reports'
    }
}

if ($script:HardErrorCount -gt 0) {
    Write-Output 'tsc# adapted bidirectional A/B analyzer (raw NoiseControl p95)'
    Write-Output ('Root: {0}' -f $rootFull)
    Write-Output ('HarnessAnchor: {0}' -f $harnessAnchorMode)
    if ($externalHarnessPinSummary.Count -gt 0) { Write-Output ('HarnessExternalPins: {0}' -f ($externalHarnessPinSummary -join ', ')) }
    Write-Output ('Expected contract: samples={0}, warmups={1}, timeoutMs={2}, maxRuntimeMs={3}, processMemoryLimitBytes={4}, jobMemoryLimitBytes={5}' -f $ExpectedSamples, $ExpectedWarmups, $ExpectedTimeoutMs, $ExpectedMaxRuntimeMs, $ExpectedProcessMemoryLimitBytes, $ExpectedJobMemoryLimitBytes)
    Write-Output ''
    Write-Output '## Report coverage'
    Write-Output '| Group | State | Local integrity | Samples/Warmups | Oracle SHA | Candidate SHA | Summary |'
    Write-Output '| --- | --- | --- | --- | --- | --- | --- |'
    foreach ($baseline in $BaselineOrder) {
        foreach ($direction in $DirectionOrder) {
            $entry = $reports["$baseline-$direction"]
            $samplesText = if ($null -eq $entry.Samples) { '?' } else { [string]$entry.Samples }
            $warmupsText = if ($null -eq $entry.Warmups) { '?' } else { [string]$entry.Warmups }
            Write-Output ('| {0} | {1} | {2} | {3}/{4} | {5} | {6} | {7} |' -f $entry.GroupName, $entry.State, $(if ($entry.Valid) { 'PASS' } else { 'FAIL' }), $samplesText, $warmupsText, (Get-ShortSha $entry.OracleSha), (Get-ShortSha $entry.CandidateSha), $entry.SummaryPath)
        }
    }
    Write-Output ''
    Write-Output '## Integrity findings'
    foreach ($issue in $script:IssueList) { Write-Output ('- ' + $issue) }
    Write-Output ''
    Write-Output '## Verdict'
    Write-Output '- Preflight: PREFLIGHT_FAIL (INVALID; workload raw/identity/schema checks failed before threshold evaluation)'
    Write-Output ('- Integrity: FAIL (errors={0}, warnings={1})' -f $script:HardErrorCount, (@($script:IssueList | Where-Object { $_.StartsWith('WARN') }).Count))
    Write-Output 'ANALYZER_FAIL'
    exit 1
}

$noiseTableRows = [System.Collections.Generic.List[object]]::new()
foreach ($baseline in $BaselineOrder) {
    foreach ($direction in $DirectionOrder) {
        $entry = $reports["$baseline-$direction"]
        foreach ($noiseWorkload in $NoiseGroups) {
            $analysis = if ($entry.NoiseGroups.ContainsKey($noiseWorkload)) { $entry.NoiseGroups[$noiseWorkload] } else { $null }
            $noiseTableRows.Add([pscustomobject]@{
                GroupName = $entry.GroupName
                NoiseGroup = $noiseWorkload
                Analysis = $analysis
            })
        }
    }
}

$bootstrapPayloadLines = [System.Collections.Generic.List[string]]::new()
$pairedDiagnostics = @{}
for ($bIndex = 0; $bIndex -lt $BaselineOrder.Count; $bIndex++) {
    $baseline = $BaselineOrder[$bIndex]
    for ($dIndex = 0; $dIndex -lt $DirectionOrder.Count; $dIndex++) {
        $direction = $DirectionOrder[$dIndex]
        $entry = $reports["$baseline-$direction"]
        $sharedFlags = $null
        for ($wIndex = 0; $wIndex -lt $WorkloadOrder.Count; $wIndex++) {
            $workloadName = $WorkloadOrder[$wIndex]
            $item = $entry.Workloads[$workloadName]
            if ($direction -eq 'forward') {
                $semanticCandidate = @($item.CandidateElapsed)
                $semanticBaseline = @($item.OracleElapsed)
            }
            else {
                $semanticCandidate = @($item.OracleElapsed)
                $semanticBaseline = @($item.CandidateElapsed)
            }
            if ($semanticCandidate.Count -ne $ExpectedSamples -or $semanticBaseline.Count -ne $ExpectedSamples) {
                throw "Internal error: raw series for $baseline $direction $workloadName has unexpected count."
            }
            $flagBuilder = [System.Text.StringBuilder]::new()
            $deltas = [System.Collections.Generic.List[double]]::new()
            $oracleDeltas = [System.Collections.Generic.List[double]]::new()
            $candidateDeltas = [System.Collections.Generic.List[double]]::new()
            for ($sampleIndex = 0; $sampleIndex -lt $ExpectedSamples; $sampleIndex++) {
                $order = [string]$item.Orders[$sampleIndex]
                if ($order -ceq 'oracle-first') { [void]$flagBuilder.Append('O') }
                elseif ($order -ceq 'candidate-first') { [void]$flagBuilder.Append('C') }
                else { throw "Internal error: invalid order '$order'." }
                $candidateElapsed = [double]$semanticCandidate[$sampleIndex]
                $baselineElapsed = [double]$semanticBaseline[$sampleIndex]
                $delta = [Math]::Log($candidateElapsed / $baselineElapsed)
                $deltas.Add($delta)
                if ($order -ceq 'oracle-first') { $oracleDeltas.Add($delta) }
                else { $candidateDeltas.Add($delta) }
            }
            $orderFlags = $flagBuilder.ToString()
            if ($null -eq $sharedFlags) { $sharedFlags = $orderFlags }
            elseif ($sharedFlags -cne $orderFlags) { throw "Internal error: order sequence differs across workloads for $baseline $direction." }
            $candidateCsv = (($semanticCandidate | ForEach-Object { ([double]$_).ToString('R', $Invariant) }) -join ',')
            $baselineCsv = (($semanticBaseline | ForEach-Object { ([double]$_).ToString('R', $Invariant) }) -join ',')
            $bootstrapPayloadLines.Add(('{0}|{1}|{2}|{3}|{4}|{5}' -f $bIndex, $dIndex, $wIndex, $orderFlags, $candidateCsv, $baselineCsv))
            $pairedDiagnostics["$bIndex|$dIndex|$wIndex"] = [pscustomobject]@{
                GeoMedian = [Math]::Exp((Get-MedianOfList $deltas))
                OracleFirstGeo = if ($oracleDeltas.Count -gt 0) { [Math]::Exp((Get-MedianOfList $oracleDeltas)) } else { $null }
                CandidateFirstGeo = if ($candidateDeltas.Count -gt 0) { [Math]::Exp((Get-MedianOfList $candidateDeltas)) } else { $null }
            }
        }
    }
}

$bootstrapDir = @{}
$bootstrapFolded = @{}
$bootstrapOverall = @{}
$bootstrapRaw = Invoke-PairedBootstrap -Payload ($bootstrapPayloadLines -join "`n") -Iterations $BootstrapIterations -Seed $BootstrapSeed
foreach ($bootstrapLine in ($bootstrapRaw -split "`n")) {
    if ([string]::IsNullOrWhiteSpace($bootstrapLine)) { continue }
    $fields = $bootstrapLine.Trim().Split('|')
    if ($fields.Count -ne 8) { throw "Internal error: malformed bootstrap result line '$bootstrapLine'." }
    $stat = [pscustomobject]@{
        Low = [double]::Parse($fields[4], $Invariant)
        High = [double]::Parse($fields[5], $Invariant)
        Median = [double]::Parse($fields[6], $Invariant)
        Se = [double]::Parse($fields[7], $Invariant)
    }
    switch ($fields[0]) {
        'dir' { $bootstrapDir[('{0}|{1}|{2}' -f $fields[1], $fields[2], $fields[3])] = $stat }
        'folded' { $bootstrapFolded[('{0}|{1}' -f $fields[1], $fields[3])] = $stat }
        'overall' { $bootstrapOverall[[string]$fields[1]] = $stat }
        default { throw "Internal error: unknown bootstrap result kind '$($fields[0])'." }
    }
}

$pairRows = [System.Collections.Generic.List[object]]::new()
foreach ($baseline in $BaselineOrder) {
    foreach ($workloadName in $WorkloadOrder) {
        $forward = $reports["$baseline-forward"]
        $reverse = $reports["$baseline-reverse"]
        $fItem = if ($forward.Workloads.ContainsKey($workloadName)) { $forward.Workloads[$workloadName] } else { $null }
        $rItem = if ($reverse.Workloads.ContainsKey($workloadName)) { $reverse.Workloads[$workloadName] } else { $null }

        $fwdCand = $null
        $fwdBase = $null
        $fwdRatio = $null
        $revCand = $null
        $revBase = $null
        $revRatio = $null
        $folded = $null
        $direction = 'incomplete'
        $divergence = $null
        $thresholdReasons = [System.Collections.Generic.List[string]]::new()
        $baselineIndex = [int]$BaselineIndexByName[$baseline]
        $workloadIndex = [int]$WorkloadIndexByName[$workloadName]
        $fwdCi = if ($bootstrapDir.ContainsKey("$baselineIndex|0|$workloadIndex")) { $bootstrapDir["$baselineIndex|0|$workloadIndex"] } else { $null }
        $revCi = if ($bootstrapDir.ContainsKey("$baselineIndex|1|$workloadIndex")) { $bootstrapDir["$baselineIndex|1|$workloadIndex"] } else { $null }
        $foldedCi = if ($bootstrapFolded.ContainsKey("$baselineIndex|$workloadIndex")) { $bootstrapFolded["$baselineIndex|$workloadIndex"] } else { $null }
        $fwdDiag = if ($pairedDiagnostics.ContainsKey("$baselineIndex|0|$workloadIndex")) { $pairedDiagnostics["$baselineIndex|0|$workloadIndex"] } else { $null }
        $revDiag = if ($pairedDiagnostics.ContainsKey("$baselineIndex|1|$workloadIndex")) { $pairedDiagnostics["$baselineIndex|1|$workloadIndex"] } else { $null }

        if ($null -ne $fItem -and $null -ne $rItem -and $null -ne $fItem.OracleMedian -and $null -ne $fItem.CandidateMedian -and $null -ne $rItem.OracleMedian -and $null -ne $rItem.CandidateMedian) {
            $fwdBase = [double]$fItem.OracleMedian
            $fwdCand = [double]$fItem.CandidateMedian
            $revBase = [double]$rItem.CandidateMedian
            $revCand = [double]$rItem.OracleMedian
            if ($fwdBase -gt 0.0 -and $revBase -gt 0.0) {
                $fwdRatio = $fwdCand / $fwdBase
                $revRatio = $revCand / $revBase
                $folded = [Math]::Sqrt($fwdRatio * $revRatio)
                $divergence = [Math]::Abs(($fwdRatio / $revRatio) - 1.0)
                $epsilon = 1e-9
                if ([Math]::Abs($fwdRatio - 1.0) -le $epsilon -and [Math]::Abs($revRatio - 1.0) -le $epsilon) { $direction = 'flat' }
                elseif ($fwdRatio -lt 1.0 -and $revRatio -lt 1.0) { $direction = 'consistent-faster' }
                elseif ($fwdRatio -gt 1.0 -and $revRatio -gt 1.0) { $direction = 'consistent-slower' }
                else { $direction = 'mixed' }
            }
        }

        $foldedLimit = Resolve-FoldedLimit $baseline $workloadName
        if ($null -eq $folded) {
            $thresholdReasons.Add('incomplete/invalid pair')
        }
        else {
            if ($folded -gt $foldedLimit) {
                $thresholdReasons.Add(('folded {0} > limit {1}' -f (Format-Number $folded 'F4'), (Format-Number $foldedLimit 'F4')))
            }
            if ($divergence -gt ($MaxForwardReverseDivergence + 1e-12)) {
                $thresholdReasons.Add(('divergence {0} > {1}' -f (Format-Pct $divergence), (Format-Pct $MaxForwardReverseDivergence)))
            }
        }

        $rawPairsText = 'n/a'
        $rawP95Rel = $null
        $rawP95Abs = $null
        if ($workloadName -in $NoiseGroups) {
            $fNoise = if ($forward.NoiseGroups.ContainsKey($workloadName)) { $forward.NoiseGroups[$workloadName] } else { $null }
            $rNoise = if ($reverse.NoiseGroups.ContainsKey($workloadName)) { $reverse.NoiseGroups[$workloadName] } else { $null }
            if ($null -ne $fNoise -and $null -ne $rNoise) {
                $rawPairsText = ('{0}+{1}' -f $fNoise.RawCount, $rNoise.RawCount)
                $fRel = if ($null -ne $fNoise.ComputedP95RelativeDifference) { $fNoise.ComputedP95RelativeDifference } else { $fNoise.P95RelativeDifference }
                $rRel = if ($null -ne $rNoise.ComputedP95RelativeDifference) { $rNoise.ComputedP95RelativeDifference } else { $rNoise.P95RelativeDifference }
                $fAbs = if ($null -ne $fNoise.ComputedP95AbsoluteDifferenceMs) { $fNoise.ComputedP95AbsoluteDifferenceMs } else { $fNoise.P95AbsoluteDifferenceMs }
                $rAbs = if ($null -ne $rNoise.ComputedP95AbsoluteDifferenceMs) { $rNoise.ComputedP95AbsoluteDifferenceMs } else { $rNoise.P95AbsoluteDifferenceMs }
                if ($null -ne $fRel -and $null -ne $rRel) {
                    $rawP95Rel = [Math]::Max([double]$fRel, [double]$rRel)
                    $relLimit = Resolve-NoiseRelativeLimit $workloadName
                    if ($relLimit -gt 0.0 -and $rawP95Rel -gt $relLimit) {
                        $thresholdReasons.Add(('noise p95 rel {0} > {1}' -f (Format-Pct $rawP95Rel), (Format-Pct $relLimit)))
                    }
                }
                if ($null -ne $fAbs -and $null -ne $rAbs) {
                    $rawP95Abs = [Math]::Max([double]$fAbs, [double]$rAbs)
                    $absLimit = Resolve-NoiseAbsoluteLimit $workloadName
                    if ($absLimit -gt 0.0 -and $rawP95Abs -gt $absLimit) {
                        $thresholdReasons.Add(('noise p95 abs {0} ms > {1} ms' -f (Format-Number $rawP95Abs 'F4'), (Format-Number $absLimit 'F4')))
                    }
                }
            }
        }

        $pointPassed = ($thresholdReasons.Count -eq 0 -and $null -ne $folded)
        $foldedCiHigh = if ($null -ne $foldedCi) { [double]$foldedCi.High } else { $null }
        $ciPassed = ($null -ne $foldedCiHigh -and $foldedCiHigh -le ($foldedLimit + 1e-12))
        if (-not $ciPassed) {
            if ($null -eq $foldedCiHigh) { $thresholdReasons.Add('folded 95% CI missing') }
            else { $thresholdReasons.Add(('folded 95% CI upper {0} > limit {1}' -f (Format-Number $foldedCiHigh 'F4'), (Format-Number $foldedLimit 'F4'))) }
        }
        $thresholdPassed = ($pointPassed -and $ciPassed)
        $thresholdResult = if (-not $pointPassed) { 'FAIL' } elseif (-not $ciPassed) { 'INCONCLUSIVE' } else { 'PASS' }
        $localIntegrity = ($forward.Valid -and $reverse.Valid)
        $pairRows.Add([pscustomobject]@{
            Baseline = $baseline
            Workload = $workloadName
            FwdCandMs = $fwdCand
            FwdBaseMs = $fwdBase
            FwdRatio = $fwdRatio
            RevCandMs = $revCand
            RevBaseMs = $revBase
            RevRatio = $revRatio
            Folded = $folded
            BaselineMs = if ($null -ne $fwdBase -and $null -ne $revBase) { [Math]::Sqrt($fwdBase * $revBase) } else { $null }
            Direction = $direction
            Divergence = $divergence
            RawPairs = $rawPairsText
            RawP95Rel = $rawP95Rel
            RawP95AbsMs = $rawP95Abs
            FoldedLimit = $foldedLimit
            PointPassed = $pointPassed
            CiPassed = $ciPassed
            ThresholdResult = $thresholdResult
            FoldedCiLow = if ($null -ne $foldedCi) { $foldedCi.Low } else { $null }
            FoldedCiHigh = $foldedCiHigh
            FwdCiLow = if ($null -ne $fwdCi) { $fwdCi.Low } else { $null }
            FwdCiHigh = if ($null -ne $fwdCi) { $fwdCi.High } else { $null }
            RevCiLow = if ($null -ne $revCi) { $revCi.Low } else { $null }
            RevCiHigh = if ($null -ne $revCi) { $revCi.High } else { $null }
            PairedFwdGeo = if ($null -ne $fwdDiag) { $fwdDiag.GeoMedian } else { $null }
            PairedFwdOracleFirst = if ($null -ne $fwdDiag) { $fwdDiag.OracleFirstGeo } else { $null }
            PairedFwdCandidateFirst = if ($null -ne $fwdDiag) { $fwdDiag.CandidateFirstGeo } else { $null }
            PairedRevGeo = if ($null -ne $revDiag) { $revDiag.GeoMedian } else { $null }
            PairedRevOracleFirst = if ($null -ne $revDiag) { $revDiag.OracleFirstGeo } else { $null }
            PairedRevCandidateFirst = if ($null -ne $revDiag) { $revDiag.CandidateFirstGeo } else { $null }
            ThresholdPassed = $thresholdPassed
            LocalIntegrity = $localIntegrity
            Reasons = $thresholdReasons.ToArray()
        })
    }
}

$overallRows = [System.Collections.Generic.List[object]]::new()
foreach ($baseline in $BaselineOrder) {
    $rows = @($pairRows | Where-Object { $_.Baseline -eq $baseline })
    $baselineIndex = [int]$BaselineIndexByName[$baseline]
    $overall = $null
    $overallLimit = Resolve-FoldedLimit $baseline 'overall'
    if ($rows.Count -eq $WorkloadOrder.Count -and @($rows | Where-Object { $null -eq $_.Folded }).Count -eq 0) {
        $logSum = 0.0
        foreach ($row in $rows) { $logSum += [Math]::Log([double]$row.Folded) }
        $overall = [Math]::Exp($logSum / [double]$WorkloadOrder.Count)
    }
    $overallCi = if ($bootstrapOverall.ContainsKey("$baselineIndex")) { $bootstrapOverall["$baselineIndex"] } else { $null }
    $overallCiHigh = if ($null -ne $overallCi) { [double]$overallCi.High } else { $null }
    $overallCiPassed = ($null -ne $overallCiHigh -and $overallCiHigh -le ($overallLimit + 1e-12))
    $rowsPointPassed = ($rows.Count -eq $WorkloadOrder.Count -and @($rows | Where-Object { -not $_.PointPassed }).Count -eq 0 -and $null -ne $overall -and $overall -le $overallLimit)
    $rowsCiPassed = ($rows.Count -eq $WorkloadOrder.Count -and @($rows | Where-Object { -not $_.CiPassed }).Count -eq 0)
    $allThresholdsPassed = ($rowsPointPassed -and $rowsCiPassed -and $overallCiPassed)
    $thresholdResult = if (-not $rowsPointPassed) { 'FAIL' } elseif (-not ($rowsCiPassed -and $overallCiPassed)) { 'INCONCLUSIVE' } else { 'PASS' }
    $localIntegrity = (@($rows | Where-Object { -not $_.LocalIntegrity }).Count -eq 0)
    $overallRows.Add([pscustomobject]@{
        Baseline = $baseline
        Overall = $overall
        OverallLimit = $overallLimit
        PointPassed = $rowsPointPassed
        RowsCiPassed = $rowsCiPassed
        CiPassed = $overallCiPassed
        ThresholdResult = $thresholdResult
        OverallCiLow = if ($null -ne $overallCi) { $overallCi.Low } else { $null }
        OverallCiHigh = $overallCiHigh
        ThresholdPassed = $allThresholdsPassed
        LocalIntegrity = $localIntegrity
    })
}

Write-Output 'tsc# adapted bidirectional A/B analyzer (raw NoiseControl p95)'
Write-Output ('Root: {0}' -f $rootFull)
Write-Output ('HarnessAnchor: {0}' -f $harnessAnchorMode)
if ($externalHarnessPinSummary.Count -gt 0) { Write-Output ('HarnessExternalPins: {0}' -f ($externalHarnessPinSummary -join ', ')) }
Write-Output ('Expected contract: samples={0}, warmups={1}, timeoutMs={2}, maxRuntimeMs={3}, processMemoryLimitBytes={4}, jobMemoryLimitBytes={5}' -f $ExpectedSamples, $ExpectedWarmups, $ExpectedTimeoutMs, $ExpectedMaxRuntimeMs, $ExpectedProcessMemoryLimitBytes, $ExpectedJobMemoryLimitBytes)
Write-Output ('Thresholds: maxFoldedRatio={0}, maxForwardReverseDivergence={1}, maxNoiseP95Relative={2}, maxNoiseP95AbsoluteMs={3}' -f (Format-Number $MaxFoldedRatio 'F4'), (Format-Pct $MaxForwardReverseDivergence), (Format-Pct $MaxNoiseP95Relative), (Format-Number $MaxNoiseP95AbsoluteMs 'F4'))
Write-Output 'Paired formula: forward=candidate_median/baseline_median; reverse=candidate_median/baseline_median; folded=sqrt(forward*reverse); overall=geomean(folded over four workloads).'
Write-Output ('Harness schema contract: HarnessSchemaVersion={0}, TimingProtocolVersion={1}, workload_raw={2}x{3}, noise_groups={4}' -f $HarnessSchemaVersion, $TimingProtocolVersion, $WorkloadOrder.Count, $ExpectedSamples, $NoiseGroups.Count)
Write-Output ('Bootstrap: B={0}, seed={1}, rng={2}, strata=Order, quantile={3}, blocks=per-baseline-direction conditional' -f $BootstrapIterations, $BootstrapSeed, $BootstrapRngName, $BootstrapQuantileMethod)
if ($ThresholdConfig.Length -gt 0) { Write-Output ('ThresholdConfig: {0}' -f $ThresholdConfig) }
Write-Output ('ThresholdConfigSha256: {0}' -f $thresholdConfigSha256)
Write-Output ('EffectiveThresholdsSha256: {0}' -f $effectiveThresholdsSha256)
Write-Output ('EffectiveThresholdsJson: {0}' -f $effectiveThresholdsJson)
Write-Output ('FormalHoldPairLimits: 74|huge-file={0}, 74|declarations={1}, d6|medium={2} (permissiveness floor enforced)' -f (Format-Number $FormalHoldPairLimits['74|huge-file'] 'F4'), (Format-Number $FormalHoldPairLimits['74|declarations'] 'F4'), (Format-Number $FormalHoldPairLimits['d6|medium'] 'F4'))
Write-Output ''

Write-Output '## Report coverage'
Write-Output '| Group | State | Local integrity | Samples/Warmups | Oracle SHA | Candidate SHA | Summary |'
Write-Output '| --- | --- | --- | --- | --- | --- | --- |'
foreach ($baseline in $BaselineOrder) {
    foreach ($direction in $DirectionOrder) {
        $entry = $reports["$baseline-$direction"]
        $samplesText = if ($null -eq $entry.Samples) { '?' } else { [string]$entry.Samples }
        $warmupsText = if ($null -eq $entry.Warmups) { '?' } else { [string]$entry.Warmups }
        Write-Output ('| {0} | {1} | {2} | {3}/{4} | {5} | {6} | {7} |' -f $entry.GroupName, $entry.State, $(if ($entry.Valid) { 'PASS' } else { 'FAIL' }), $samplesText, $warmupsText, (Get-ShortSha $entry.OracleSha), (Get-ShortSha $entry.CandidateSha), $entry.SummaryPath)
    }
}
Write-Output ''

Write-Output '## NoiseControl raw-sample p95'
Write-Output '| Group | Noise group | Raw pairs | Samples field | P95 rel summary | P95 rel recomputed | P95 abs ms summary | P95 abs ms recomputed | Median rel | Median abs ms | Max abs ms | Integrity |'
Write-Output '| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |'
foreach ($row in $noiseTableRows) {
    $a = $row.Analysis
    if ($null -eq $a) {
        Write-Output ('| {0} | {1} | missing | missing | n/a | n/a | n/a | n/a | n/a | n/a | n/a | FAIL |' -f $row.GroupName, $row.NoiseGroup)
        continue
    }
    $medianRel = if ($null -ne $a.ComputedMedianRelativeDifference) { $a.ComputedMedianRelativeDifference } else { $a.MedianRelativeDifference }
    $medianAbs = if ($null -ne $a.ComputedMedianAbsoluteDifferenceMs) { $a.ComputedMedianAbsoluteDifferenceMs } else { $a.MedianAbsoluteDifferenceMs }
    $maxAbs = if ($null -ne $a.ComputedMaxAbsoluteDifferenceMs) { $a.ComputedMaxAbsoluteDifferenceMs } else { $a.MaxAbsoluteDifferenceMs }
    Write-Output ('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} | {11} |' -f $row.GroupName, $row.NoiseGroup, $a.RawCount, (Format-Number $a.Samples 'F0'), (Format-Pct $a.P95RelativeDifference), (Format-Pct $a.ComputedP95RelativeDifference), (Format-Number $a.P95AbsoluteDifferenceMs 'F4'), (Format-Number $a.ComputedP95AbsoluteDifferenceMs 'F4'), (Format-Pct $medianRel), (Format-Number $medianAbs 'F4'), (Format-Number $maxAbs 'F4'), $(if ($a.Valid) { 'PASS' } else { 'FAIL' }))
}
Write-Output ''

Write-Output '## Per-workload paired metrics and thresholds'
Write-Output '| Baseline | Workload | Fwd cand ms | Fwd base ms | Fwd ratio | Rev cand ms | Rev base ms | Rev ratio | Paired folded | Delta | Direction | Divergence | Noise raw pairs | Raw p95 rel | Raw p95 abs ms | Folded limit | Threshold | Result |'
Write-Output '| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | ---: | --- | ---: | ---: | ---: | --- | --- |'
foreach ($row in $pairRows) {
    $delta = if ($null -ne $row.Folded) { Format-PercentDelta $row.Folded } else { 'n/a' }
    $thresholdResult = $row.ThresholdResult
    $finalPassed = ($row.ThresholdPassed -and $row.LocalIntegrity -and $script:HardErrorCount -eq 0)
    $resultText = if ($finalPassed) { 'PASS' } elseif ($row.PointPassed -and -not $row.CiPassed) { 'INCONCLUSIVE' } else { 'FAIL' }
    $reasonText = if ($row.Reasons.Count -gt 0) { ($row.Reasons -join '; ') } else { '' }
    Write-Output ('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} | {11} | {12} | {13} | {14} | {15} | {16} | {17} |' -f $row.Baseline, $row.Workload, (Format-Number $row.FwdCandMs 'F2'), (Format-Number $row.FwdBaseMs 'F2'), (Format-Number $row.FwdRatio 'F4'), (Format-Number $row.RevCandMs 'F2'), (Format-Number $row.RevBaseMs 'F2'), (Format-Number $row.RevRatio 'F4'), (Format-Number $row.Folded 'F4'), $delta, $row.Direction, (Format-Pct $row.Divergence), $row.RawPairs, (Format-Pct $row.RawP95Rel), (Format-Number $row.RawP95AbsMs 'F4'), (Format-Number $row.FoldedLimit 'F4'), $thresholdResult, $resultText)
    if ($reasonText.Length -gt 0) {
        Write-Output ('|  |  | reason: {0} |  |  |  |  |  |  |  |  |  |  |  |  |  |  |  |' -f $reasonText)
    }
}
Write-Output ''
Write-Output 'Note: HarnessSchemaVersion=2 persists raw measured and warmup pairs for all four workloads and same-binary NoiseControl raw/warmup pairs for all four workloads. Legacy v1 summary-only archives are rejected during preflight before thresholds are evaluated.'
Write-Output ''

Write-Output ('## Paired bootstrap 95% CI (B={0}, seed={1}, RNG={2}, stratified by Order, conditional on the single forward/reverse block)' -f $BootstrapIterations, $BootstrapSeed, $BootstrapRngName)
Write-Output '| Baseline | Workload | Fwd ratio [95% CI] | Rev ratio [95% CI] | Folded [95% CI] | Folded CI upper <= limit | Paired fwd geomedian (oracle-first / candidate-first) | Paired rev geomedian (oracle-first / candidate-first) |'
Write-Output '| --- | --- | --- | --- | --- | --- | --- | --- |'
foreach ($row in $pairRows) {
    $fwdCiText = if ($null -ne $row.FwdCiLow -and $null -ne $row.FwdCiHigh) { '{0} [{1}, {2}]' -f (Format-Number $row.FwdRatio 'F4'), (Format-Number $row.FwdCiLow 'F4'), (Format-Number $row.FwdCiHigh 'F4') } else { 'n/a' }
    $revCiText = if ($null -ne $row.RevCiLow -and $null -ne $row.RevCiHigh) { '{0} [{1}, {2}]' -f (Format-Number $row.RevRatio 'F4'), (Format-Number $row.RevCiLow 'F4'), (Format-Number $row.RevCiHigh 'F4') } else { 'n/a' }
    $foldedCiText = if ($null -ne $row.FoldedCiLow -and $null -ne $row.FoldedCiHigh) { '{0} [{1}, {2}]' -f (Format-Number $row.Folded 'F4'), (Format-Number $row.FoldedCiLow 'F4'), (Format-Number $row.FoldedCiHigh 'F4') } else { 'n/a' }
    $ciGateText = if ($row.CiPassed) { 'PASS' } else { 'FAIL' }
    $fwdDiagText = if ($null -ne $row.PairedFwdGeo) { '{0} ({1} / {2})' -f (Format-Number $row.PairedFwdGeo 'F4'), (Format-Number $row.PairedFwdOracleFirst 'F4'), (Format-Number $row.PairedFwdCandidateFirst 'F4') } else { 'n/a' }
    $revDiagText = if ($null -ne $row.PairedRevGeo) { '{0} ({1} / {2})' -f (Format-Number $row.PairedRevGeo 'F4'), (Format-Number $row.PairedRevOracleFirst 'F4'), (Format-Number $row.PairedRevCandidateFirst 'F4') } else { 'n/a' }
    Write-Output ('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |' -f $row.Baseline, $row.Workload, $fwdCiText, $revCiText, $foldedCiText, $ciGateText, $fwdDiagText, $revDiagText)
}
Write-Output ''

Write-Output '## Overall geomean across the four workloads'
Write-Output '| Baseline | Overall folded | Overall 95% CI | Delta | Overall limit | Threshold | Workload CI all pass | CI upper <= limit | Result |'
Write-Output '| --- | ---: | --- | ---: | ---: | --- | --- | --- | --- |'
foreach ($row in $overallRows) {
    $delta = if ($null -ne $row.Overall) { Format-PercentDelta $row.Overall } else { 'n/a' }
    $thresholdResult = $row.ThresholdResult
    $overallCiText = if ($null -ne $row.OverallCiLow -and $null -ne $row.OverallCiHigh) { '[{0}, {1}]' -f (Format-Number $row.OverallCiLow 'F4'), (Format-Number $row.OverallCiHigh 'F4') } else { 'n/a' }
    $rowCiGate = if ($row.RowsCiPassed) { 'PASS' } else { 'FAIL' }
    $overallCiGate = if ($row.CiPassed) { 'PASS' } else { 'FAIL' }
    $finalPassed = ($row.ThresholdPassed -and $row.LocalIntegrity -and $script:HardErrorCount -eq 0)
    $resultText = if ($finalPassed) { 'PASS' } elseif ($row.PointPassed -and (-not $row.RowsCiPassed -or -not $row.CiPassed)) { 'INCONCLUSIVE' } else { 'FAIL' }
    Write-Output ('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8} |' -f $row.Baseline, (Format-Number $row.Overall 'F4'), $overallCiText, $delta, (Format-Number $row.OverallLimit 'F4'), $thresholdResult, $rowCiGate, $overallCiGate, $resultText)
}
Write-Output ''

Write-Output '## Integrity findings'
if ($script:IssueList.Count -eq 0) {
    Write-Output '- (none)'
}
else {
    foreach ($issue in $script:IssueList) { Write-Output ('- ' + $issue) }
}
Write-Output ''

$passedRows = @($pairRows | Where-Object { $_.ThresholdPassed -and $_.LocalIntegrity -and $script:HardErrorCount -eq 0 }).Count
$passedOveralls = @($overallRows | Where-Object { $_.ThresholdPassed -and $_.LocalIntegrity -and $script:HardErrorCount -eq 0 }).Count
$inconclusiveRows = @($pairRows | Where-Object { $_.PointPassed -and -not $_.CiPassed }).Count
$inconclusiveOveralls = @($overallRows | Where-Object { $_.PointPassed -and -not $_.ThresholdPassed }).Count
$allPassed = ($script:HardErrorCount -eq 0 -and $passedRows -eq $pairRows.Count -and $passedOveralls -eq $overallRows.Count -and $pairRows.Count -eq 16 -and $overallRows.Count -eq 4)

Write-Output '## Verdict'
Write-Output ('- Integrity: {0} (errors={1}, warnings={2})' -f $(if ($script:HardErrorCount -eq 0) { 'PASS' } else { 'FAIL' }), $script:HardErrorCount, (@($script:IssueList | Where-Object { $_.StartsWith('WARN') }).Count))
Write-Output ('- Workload rows: {0}/{1} PASS' -f $passedRows, $pairRows.Count)
Write-Output ('- Baseline overalls: {0}/{1} PASS' -f $passedOveralls, $overallRows.Count)
Write-Output ('- CI inconclusive rows: {0}' -f $inconclusiveRows)
Write-Output ('- CI inconclusive overalls: {0}' -f $inconclusiveOveralls)
Write-Output ('- Samples/Warmups contract: {0}/{1}' -f $ExpectedSamples, $ExpectedWarmups)
if ($allPassed) {
    Write-Output 'ANALYZER_PASS'
    exit 0
}
Write-Output 'ANALYZER_FAIL'
exit 1

