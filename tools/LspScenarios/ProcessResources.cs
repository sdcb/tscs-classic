using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TypeScriptCS.LspScenarios;

internal sealed class ProcessResourceGuard : IDisposable
{
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const int JobObjectBasicAccountingInformationClass = 1;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessTerminate = 0x0001;

    private readonly Process _process;
    private readonly HashSet<int> _descendants = [];
    private IntPtr _jobHandle;
    private bool _jobAttached;

    private ProcessResourceGuard(Process process, IntPtr jobHandle, bool jobAttached)
    {
        _process = process;
        _jobHandle = jobHandle;
        _jobAttached = jobAttached;
    }

    public string GuardKind => _jobAttached
        ? "windows-job-object-kill-on-close"
        : OperatingSystem.IsLinux()
            ? "dotnet-process-tree-fallback+proc-descendants"
            : "dotnet-process-tree-fallback";

    public static ProcessResourceGuard Attach(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
        }

        var job = IntPtr.Zero;
        try
        {
            job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
            }

            var extended = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose,
                },
            };
            if (!SetInformationJobObject(
                    job,
                    JobObjectExtendedLimitInformationClass,
                    ref extended,
                    (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>()))
            {
                CloseHandle(job);
                return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
            }

            var processHandle = OpenProcess(ProcessSetQuota | ProcessTerminate, inheritHandle: false, (uint)process.Id);
            if (processHandle == IntPtr.Zero)
            {
                CloseHandle(job);
                return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
            }

            bool assigned;
            try
            {
                assigned = AssignProcessToJobObject(job, processHandle);
            }
            finally
            {
                CloseHandle(processHandle);
            }

            if (!assigned)
            {
                CloseHandle(job);
                return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
            }

            return new ProcessResourceGuard(process, job, jobAttached: true);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            if (job != IntPtr.Zero)
            {
                CloseHandle(job);
            }

            return new ProcessResourceGuard(process, IntPtr.Zero, jobAttached: false);
        }
    }

    public void RefreshTrackedDescendants()
    {
        if (!OperatingSystem.IsLinux() || _process.HasExited)
        {
            return;
        }

        try
        {
            var parents = new Dictionary<int, int>();
            foreach (var directory in Directory.EnumerateDirectories("/proc"))
            {
                var name = Path.GetFileName(directory);
                if (!int.TryParse(name, out var pid) || pid <= 0)
                {
                    continue;
                }

                try
                {
                    var stat = File.ReadAllText(Path.Combine(directory, "stat"));
                    var closeParen = stat.LastIndexOf(')');
                    if (closeParen < 0 || closeParen + 2 >= stat.Length)
                    {
                        continue;
                    }

                    var fields = stat[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length >= 2 && int.TryParse(fields[1], out var parentPid))
                    {
                        parents[pid] = parentPid;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            var frontier = new Queue<int>();
            frontier.Enqueue(_process.Id);
            while (frontier.Count > 0)
            {
                var parent = frontier.Dequeue();
                foreach (var pair in parents)
                {
                    if (pair.Value != parent || !_descendants.Add(pair.Key))
                    {
                        continue;
                    }

                    frontier.Enqueue(pair.Key);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    public int? GetActiveProcessCount()
    {
        if (!OperatingSystem.IsWindows() || !_jobAttached || _jobHandle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (QueryInformationJobObject(
                    _jobHandle,
                    JobObjectBasicAccountingInformationClass,
                    out var accounting,
                    (uint)Marshal.SizeOf<JobObjectBasicAccountingInformation>(),
                    IntPtr.Zero))
            {
                return checked((int)accounting.ActiveProcesses);
            }
        }
        catch (OverflowException)
        {
        }

        return null;
    }

    public IReadOnlyList<int> GetResidualDescendantPids()
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        var residual = new List<int>();
        foreach (var pid in _descendants)
        {
            if (pid != _process.Id && Directory.Exists($"/proc/{pid}"))
            {
                residual.Add(pid);
            }
        }

        residual.Sort();
        return residual;
    }

    public void TerminateTrackedTree()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }

        if (OperatingSystem.IsLinux())
        {
            foreach (var pid in _descendants)
            {
                if (pid == _process.Id || !Directory.Exists($"/proc/{pid}"))
                {
                    continue;
                }

                try
                {
                    using var process = Process.GetProcessById(pid);
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
                {
                }
            }
        }
    }

    public void KillViaJobClose()
    {
        if (_jobHandle == IntPtr.Zero)
        {
            return;
        }

        CloseHandle(_jobHandle);
        _jobHandle = IntPtr.Zero;
        _jobAttached = false;
    }

    public void Dispose()
    {
        KillViaJobClose();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicAccountingInformation
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodTotalUserTime;
        public long ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TotalTerminatedProcesses;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob,
        int infoClass,
        ref JobObjectExtendedLimitInformation info,
        uint infoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(
        IntPtr hJob,
        int infoClass,
        out JobObjectBasicAccountingInformation info,
        uint infoLength,
        IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class ProcessMonitor : IDisposable
{
    private readonly Process _process;
    private readonly ProcessResourceGuard _guard;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public ProcessMonitor(Process process)
    {
        _process = process;
        _guard = ProcessResourceGuard.Attach(process);
    }

    public int ProcessId => _process.Id;
    public double NowMs => _clock.Elapsed.TotalMilliseconds;
    public bool HasExited => _process.HasExited;
    public string GuardKind => _guard.GuardKind;

    public int? GetActiveProcessCount() => _guard.GetActiveProcessCount();
    public IReadOnlyList<int> GetResidualDescendantPids() => _guard.GetResidualDescendantPids();

    public ResourceSample Sample(string label)
    {
        long? workingSet = null;
        long? privateMemory = null;
        long? peakWorkingSet = null;
        double? cpuMs = null;
        int? threadCount = null;
        int? handleCount = null;

        try
        {
            _process.Refresh();
            if (!_process.HasExited)
            {
                workingSet = SafeRead(() => _process.WorkingSet64);
                privateMemory = SafeRead(() => _process.PrivateMemorySize64);
                peakWorkingSet = SafeRead(() => _process.PeakWorkingSet64);
                cpuMs = SafeRead(() => _process.TotalProcessorTime.TotalMilliseconds);
                threadCount = SafeRead(() => _process.Threads.Count);
                handleCount = SafeRead(() => _process.HandleCount);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }

        _guard.RefreshTrackedDescendants();
        return new ResourceSample(
            label,
            Math.Round(NowMs, 4),
            workingSet,
            privateMemory,
            peakWorkingSet,
            cpuMs.HasValue ? Math.Round(cpuMs.Value, 4) : null,
            threadCount,
            handleCount,
            _guard.GetActiveProcessCount());
    }

    public ProcessExitRecord QueryExit(bool shutdownTimedOut, bool forcedTreeCleanup)
    {
        var exited = _process.HasExited;
        int? exitCode = null;
        if (exited)
        {
            try
            {
                exitCode = _process.ExitCode;
            }
            catch (InvalidOperationException)
            {
            }
        }

        var active = _guard.GetActiveProcessCount();
        var residual = _guard.GetResidualDescendantPids();
        var resourceReclaimed = exited &&
            (!active.HasValue || active.Value == 0) &&
            residual.Count == 0;
        return new ProcessExitRecord(
            exited,
            exitCode,
            shutdownTimedOut,
            forcedTreeCleanup,
            resourceReclaimed,
            active,
            residual,
            GuardKind);
    }

    public void TerminateTrackedTree() => _guard.TerminateTrackedTree();
    public void KillViaJobClose() => _guard.KillViaJobClose();

    public void Dispose()
    {
        _guard.Dispose();
        _process.Dispose();
    }

    private static T? SafeRead<T>(Func<T> reader) where T : struct
    {
        try
        {
            return reader();
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}
