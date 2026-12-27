# Process-tree guard for child compilers launched by eng scripts.
# Assigning the child to a Windows Job Object with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
# makes the OS terminate the whole tree when this driver exits or is interrupted
# (including Ctrl+C or forced termination), because the job handle is closed by the OS.
# Callers keep a Process.Kill($true) fallback in finally for non-Windows hosts or if
# job assignment is unavailable.
if (-not ('TypeScriptCS.Eng.ProcessTreeJob' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TypeScriptCS.Eng
{
    public sealed class ProcessTreeJob : IDisposable
    {
        private const int JobObjectExtendedLimitInformationClass = 9;
        private const uint JobObjectLimitKillOnJobClose = 0x2000;
        private IntPtr handle;

        private ProcessTreeJob(IntPtr handle)
        {
            this.handle = handle;
        }

        public static ProcessTreeJob TryAttach(Process process)
        {
            if (!OperatingSystem.IsWindows() || process == null || process.HasExited)
            {
                return null;
            }

            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var info = new JobObjectExtendedLimitInformation();
                info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
                int length = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
                IntPtr pointer = Marshal.AllocHGlobal(length);
                try
                {
                    Marshal.StructureToPtr(info, pointer, false);
                    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformationClass, pointer, (uint)length))
                    {
                        return null;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pointer);
                }

                if (process.HasExited || !AssignProcessToJobObject(job, process.Handle))
                {
                    return null;
                }

                var result = new ProcessTreeJob(job);
                job = IntPtr.Zero;
                return result;
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                return null;
            }
            finally
            {
                if (job != IntPtr.Zero)
                {
                    CloseHandle(job);
                }
            }
        }

        public void Dispose()
        {
            IntPtr value = handle;
            handle = IntPtr.Zero;
            if (value != IntPtr.Zero)
            {
                CloseHandle(value);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
'@
}

function Stop-ProcessTreeBounded {
    param(
        [AllowNull()][Diagnostics.Process]$Process = $null,
        [AllowNull()]$Job = $null,
        [ValidateRange(1, 60000)][int]$TimeoutMs = 5000
    )

    $exited = $true
    if ($null -ne $Process) {
        try { $exited = $Process.HasExited } catch { $exited = $false }
    }

    # Closing the job first triggers KILL_ON_JOB_CLOSE for the whole tree; the
    # Kill(true) call remains a fallback when a job could not be attached.
    if ($null -ne $Job) {
        try { $Job.Dispose() } catch { }
    }

    if ($null -ne $Process) {
        if (-not $exited) {
            try { $Process.Kill($true) } catch { }
        }
        try {
            $waitResult = $Process.WaitForExit($TimeoutMs)
            if ($waitResult) { $exited = $true }
        }
        catch { }
    }

    return $exited
}

function Wait-ProcessOutputBounded {
    param(
        [AllowNull()][System.Threading.Tasks.Task]$Task = $null,
        [ValidateRange(1, 60000)][int]$TimeoutMs = 5000
    )

    if ($null -eq $Task) { return '' }
    try {
        if (-not $Task.Wait($TimeoutMs)) { return '' }
        if ($Task.IsCanceled -or $Task.IsFaulted) { return '' }
        return [string]$Task.GetAwaiter().GetResult()
    }
    catch {
        return ''
    }
}

function Invoke-HiddenProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$Arguments = @(),
        [string]$WorkingDirectory = $null,
        [ValidateRange(1, 86400)][int]$TimeoutSeconds = 300,
        [switch]$CaptureOutput
    )

    $resolvedFile = $FilePath
    if (-not [IO.Path]::IsPathRooted($FilePath)) {
        if ($FilePath.IndexOfAny([char[]]@('\', '/')) -ge 0) {
            $resolvedFile = [IO.Path]::GetFullPath($FilePath)
        }
        else {
            $command = Get-Command -Name $FilePath -CommandType Application -ErrorAction Stop | Select-Object -First 1
            $resolvedFile = $command.Source
        }
    }

    $resolvedWorkingDirectory = if ([string]::IsNullOrWhiteSpace($WorkingDirectory)) {
        (Get-Location).ProviderPath
    }
    else {
        [IO.Path]::GetFullPath($WorkingDirectory)
    }

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $resolvedFile
    $startInfo.WorkingDirectory = $resolvedWorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    if ($CaptureOutput) {
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $utf8 = [Text.UTF8Encoding]::new($false)
        $startInfo.StandardOutputEncoding = $utf8
        $startInfo.StandardErrorEncoding = $utf8
    }
    foreach ($argument in @($Arguments)) {
        if ($null -ne $argument) {
            [void]$startInfo.ArgumentList.Add([string]$argument)
        }
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $stopwatch = [Diagnostics.Stopwatch]::StartNew()
    try {
        $started = $process.Start()
    }
    catch {
        $stopwatch.Stop()
        $process.Dispose()
        throw
    }
    if (-not $started) {
        $stopwatch.Stop()
        $process.Dispose()
        throw "Failed to start '$FilePath'."
    }

    $job = $null
    $cleanupAttempted = $false
    try {
        $job = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($process)
        $stdoutTask = if ($CaptureOutput) { $process.StandardOutput.ReadToEndAsync() } else { $null }
        $stderrTask = if ($CaptureOutput) { $process.StandardError.ReadToEndAsync() } else { $null }

        $timedOut = $false
        $exited = $false
        try { $exited = $process.WaitForExit($TimeoutSeconds * 1000) } catch { }
        if (-not $exited) {
            $timedOut = $true
        }

        [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
        $job = $null
        $cleanupAttempted = $true
        $stopwatch.Stop()

        $stdout = if ($CaptureOutput) { Wait-ProcessOutputBounded -Task $stdoutTask -TimeoutMs 5000 } else { '' }
        $stderr = if ($CaptureOutput) { Wait-ProcessOutputBounded -Task $stderrTask -TimeoutMs 5000 } else { '' }
        $exitCode = -1
        if (-not $timedOut) {
            try {
                if ($process.HasExited) { $exitCode = $process.ExitCode }
            }
            catch { }
        }

        return [ordered]@{
            exitCode = $exitCode
            timedOut = $timedOut
            elapsedMs = [Math]::Round($stopwatch.Elapsed.TotalMilliseconds, 3)
            stdout = $stdout
            stderr = $stderr
        }
    }
    finally {
        if (-not $cleanupAttempted) {
            [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
            $job = $null
        }
        elseif ($null -ne $job) {
            try { $job.Dispose() } catch { }
        }
        try { $process.Dispose() } catch { }
    }
}
