using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace TypeScriptCS.Processes;

/// <summary>
/// Assigns a child process to a Windows Job Object configured with
/// JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE. If the runner exits for any reason
/// (including Ctrl+C or forced termination), the OS closes the job handle and
/// terminates every process still in the job. Callers may additionally set
/// per-process or whole-job committed-memory hard limits and explicitly call
/// <see cref="TerminateJobObject"/> for bounded tree cleanup.
///
/// The legacy one-argument TryAttach(Process) overload remains compatible and
/// uses the configurable static defaults below. Defaults are zero (disabled)
/// unless set explicitly or initialized from TSCS_PROCESS_MEMORY_LIMIT_BYTES
/// and TSCS_JOB_MEMORY_LIMIT_BYTES.
/// </summary>
/// <remarks>
/// Zero limits disable committed-memory caps and are portable across hosts.
/// Job Objects exist only on Windows: on non-Windows hosts the TryAttach methods
/// return null. Callers requesting any nonzero memory limit must treat null as
/// fail-closed instead of proceeding as if an OS-enforced cap were active.
/// </remarks>
internal sealed class ProcessTreeJob : IDisposable
{
    private const int JobObjectAssociateCompletionPortInformationClass = 7;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitProcessMemory = 0x00000100;
    private const uint JobObjectLimitJobMemory = 0x00000200;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const uint JobObjectMessageProcessMemoryLimit = 9;
    private const uint JobObjectMessageJobMemoryLimit = 10;

    private nint handle;
    private nint completionPort;
    private bool processMemoryLimitExceeded;
    private bool jobMemoryLimitExceeded;
    private bool inferredMemoryLimitExceeded;

    private ProcessTreeJob(
        nint handle,
        nint completionPort,
        long processMemoryLimitBytes,
        long jobMemoryLimitBytes)
    {
        this.handle = handle;
        this.completionPort = completionPort;
        ProcessMemoryLimitBytes = processMemoryLimitBytes;
        JobMemoryLimitBytes = jobMemoryLimitBytes;
    }

    /// <summary>
    /// Default per-process committed-memory hard limit used by
    /// TryAttach(Process). Zero disables the limit; a nonzero value requires a
    /// Windows Job Object, and callers must fail closed if attachment returns null.
    /// </summary>
    public static long DefaultProcessMemoryLimitBytes { get; set; } =
        ReadEnvironmentLimit("TSCS_PROCESS_MEMORY_LIMIT_BYTES");

    /// <summary>
    /// Default whole-job committed-memory hard limit used by
    /// TryAttach(Process). Zero disables the limit; a nonzero value requires a
    /// Windows Job Object, and callers must fail closed if attachment returns null.
    /// </summary>
    public static long DefaultJobMemoryLimitBytes { get; set; } =
        ReadEnvironmentLimit("TSCS_JOB_MEMORY_LIMIT_BYTES");

    public long ProcessMemoryLimitBytes { get; }

    public long JobMemoryLimitBytes { get; }

    public long PeakProcessMemoryUsedBytes { get; private set; }

    public long PeakJobMemoryUsedBytes { get; private set; }

    public bool HasMemoryLimits => ProcessMemoryLimitBytes > 0 || JobMemoryLimitBytes > 0;

    public bool ProcessMemoryLimitExceeded => processMemoryLimitExceeded;

    public bool JobMemoryLimitExceeded => jobMemoryLimitExceeded;

    public bool HasMemoryLimitExceeded => processMemoryLimitExceeded || jobMemoryLimitExceeded || inferredMemoryLimitExceeded;

    public bool MemoryLimitFailureInferred => inferredMemoryLimitExceeded;

    /// <summary>
    /// Attaches <paramref name="process"/> using the configured static defaults.
    /// </summary>
    public static ProcessTreeJob? TryAttach(Process process) =>
        TryAttach(process, DefaultProcessMemoryLimitBytes, DefaultJobMemoryLimitBytes);

    /// <summary>
    /// Attaches <paramref name="process"/> to a new Windows Job Object with the
    /// requested limits, returning null when Job Objects are unavailable or
    /// attachment fails.
    /// </summary>
    /// <remarks>
    /// Zero limits are supported on every host and disable the corresponding cap.
    /// Non-Windows hosts always return null because they have no Job Object; if
    /// either requested limit is nonzero, callers must fail closed and terminate
    /// the process tree rather than silently continue without the hard limit.
    /// </remarks>
    public static ProcessTreeJob? TryAttach(
        Process process,
        long processMemoryLimitBytes,
        long jobMemoryLimitBytes)
    {
        if (processMemoryLimitBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(processMemoryLimitBytes), "Memory limits must be non-negative.");
        }

        if (jobMemoryLimitBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(jobMemoryLimitBytes), "Memory limits must be non-negative.");
        }

        if (!Environment.Is64BitProcess &&
            (processMemoryLimitBytes > uint.MaxValue || jobMemoryLimitBytes > uint.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(jobMemoryLimitBytes), "Memory limits exceed the native pointer width on this platform.");
        }

        // Non-Windows hosts have no Job Object. Zero-limited callers may proceed
        // without a job, but a nonzero limit is fail-closed at the caller boundary.
        if (!OperatingSystem.IsWindows() || process.HasExited)
        {
            return null;
        }

        var job = CreateJobObject(0, null);
        if (job == 0)
        {
            return null;
        }

        nint limitCompletionPort = 0;
        try
        {
            var hasMemoryLimits = processMemoryLimitBytes > 0 || jobMemoryLimitBytes > 0;
            if (hasMemoryLimits)
            {
                limitCompletionPort = CreateIoCompletionPort(new nint(-1), 0, 0, 1);
                if (limitCompletionPort == 0)
                {
                    return null;
                }
            }

            var info = new JobObjectExtendedLimitInformation();
            var limitFlags = JobObjectLimitKillOnJobClose;
            if (processMemoryLimitBytes > 0)
            {
                limitFlags |= JobObjectLimitProcessMemory;
                info.ProcessMemoryLimit = (nuint)processMemoryLimitBytes;
            }

            if (jobMemoryLimitBytes > 0)
            {
                limitFlags |= JobObjectLimitJobMemory;
                info.JobMemoryLimit = (nuint)jobMemoryLimitBytes;
            }

            info.BasicLimitInformation.LimitFlags = limitFlags;
            if (!SetJobInformation(job, JobObjectExtendedLimitInformationClass, ref info))
            {
                return null;
            }

            if (limitCompletionPort != 0)
            {
                var association = new JobObjectAssociateCompletionPort
                {
                    CompletionKey = 0,
                    CompletionPort = limitCompletionPort,
                };
                if (!SetJobInformation(job, JobObjectAssociateCompletionPortInformationClass, ref association))
                {
                    return null;
                }
            }

            if (process.HasExited || !AssignProcessToJobObject(job, process.Handle))
            {
                return null;
            }

            var result = new ProcessTreeJob(
                job,
                limitCompletionPort,
                processMemoryLimitBytes,
                jobMemoryLimitBytes);
            job = 0;
            limitCompletionPort = 0;
            return result;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return null;
        }
        finally
        {
            if (limitCompletionPort != 0)
            {
                CloseHandle(limitCompletionPort);
            }

            if (job != 0)
            {
                CloseHandle(job);
            }
        }
    }

    /// <summary>
    /// Drains pending job memory-limit notifications. The messages are latched
    /// so callers can poll the job while a capped process is running and act
    /// promptly even if the process catches its allocation failure.
    /// </summary>
    public bool PollLimitNotifications()
    {
        var port = completionPort;
        if (port != 0)
        {
            for (var index = 0; index < 1024; index++)
            {
                if (!GetQueuedCompletionStatus(port, out var message, out _, out _, 0))
                {
                    break;
                }

                if (message == JobObjectMessageProcessMemoryLimit)
                {
                    processMemoryLimitExceeded = true;
                }
                else if (message == JobObjectMessageJobMemoryLimit)
                {
                    jobMemoryLimitExceeded = true;
                }
            }
        }

        var jobHandle = handle;
        if (!HasMemoryLimitExceeded && jobHandle != 0 && HasMemoryLimits)
        {
            var info = new JobObjectExtendedLimitInformation();
            var length = (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>();
            if (QueryExtendedLimitInformation(
                    jobHandle,
                    JobObjectExtendedLimitInformationClass,
                    ref info,
                    length,
                    out _))
            {
                var peakProcess = checked((long)info.PeakProcessMemoryUsed);
                var peakJob = checked((long)info.PeakJobMemoryUsed);
                PeakProcessMemoryUsedBytes = Math.Max(PeakProcessMemoryUsedBytes, peakProcess);
                PeakJobMemoryUsedBytes = Math.Max(PeakJobMemoryUsedBytes, peakJob);
                if (ProcessMemoryLimitBytes > 0 && peakProcess >= ProcessMemoryLimitBytes)
                {
                    processMemoryLimitExceeded = true;
                }

                if (JobMemoryLimitBytes > 0 && peakJob >= JobMemoryLimitBytes)
                {
                    jobMemoryLimitExceeded = true;
                }
            }
        }

        return HasMemoryLimitExceeded;
    }

    /// <summary>
    /// Classifies a completed process as memory-limit-failed using the existing
    /// Job notifications/peak counters first, then a confirmed out-of-memory exit
    /// code or stderr signature while memory limits are active. Ordinary nonzero
    /// exits and unlimited jobs are never inferred as memory failures.
    /// </summary>
    public bool ClassifyMemoryLimitFailure(int exitCode, string? standardError) =>
        ClassifyMemoryLimitFailure(exitCode, standardError, outOfMemorySignatureObserved: false);

    public bool ClassifyMemoryLimitFailure(
        int exitCode,
        string? standardError,
        bool outOfMemorySignatureObserved)
    {
        if (!HasMemoryLimits)
        {
            return false;
        }

        if (PollLimitNotifications())
        {
            return true;
        }

        var confirmed = IsConfirmedOutOfMemoryExit(exitCode, standardError) ||
            (exitCode != 0 && outOfMemorySignatureObserved);
        if (!confirmed)
        {
            return false;
        }

        if (ProcessMemoryLimitBytes > 0 && JobMemoryLimitBytes <= 0)
        {
            processMemoryLimitExceeded = true;
        }
        else if (JobMemoryLimitBytes > 0 && ProcessMemoryLimitBytes <= 0)
        {
            jobMemoryLimitExceeded = true;
        }
        else
        {
            inferredMemoryLimitExceeded = true;
        }

        return true;
    }

    public static bool IsConfirmedOutOfMemoryExit(int exitCode, string? standardError) =>
        ProcessMemoryLimitDetector.IsConfirmedOutOfMemory(exitCode, standardError);

    public bool Terminate(int exitCode = 1) => TerminateJobObject(exitCode);

    public bool TerminateJobObject(int exitCode = 1)
    {
        var value = handle;
        return value != 0 && TerminateJobObjectNative(value, unchecked((uint)exitCode));
    }

    public static void KillIfRunning(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (process.HasExited)
            {
                return;
            }

            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }
    }

    public void Dispose()
    {
        var job = handle;
        var port = completionPort;
        handle = 0;
        completionPort = 0;
        if (job != 0)
        {
            CloseHandle(job);
        }

        if (port != 0)
        {
            CloseHandle(port);
        }
    }

    private static bool SetJobInformation<T>(nint job, int infoClass, ref T info)
        where T : struct
    {
        var length = Marshal.SizeOf<T>();
        var pointer = Marshal.AllocHGlobal(length);
        try
        {
            Marshal.StructureToPtr(info, pointer, false);
            return SetInformationJobObject(job, infoClass, pointer, (uint)length);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static long ReadEnvironmentLimit(string variableName)
    {
        var text = Environment.GetEnvironmentVariable(variableName);
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        return long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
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
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectAssociateCompletionPort
    {
        public nint CompletionKey;
        public nint CompletionPort;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(nint hJob, int infoClass, nint lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryExtendedLimitInformation(
        nint hJob,
        int infoClass,
        ref JobObjectExtendedLimitInformation info,
        uint cbJobObjectInfoLength,
        out uint returnLength);

    [DllImport("kernel32.dll", EntryPoint = "TerminateJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObjectNative(nint hJob, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateIoCompletionPort(nint fileHandle, nint existingCompletionPort, nuint completionKey, uint numberOfConcurrentThreads);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetQueuedCompletionStatus(nint completionPort, out uint numberOfBytesTransferred, out nuint completionKey, out nint overlapped, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);
}

/// <summary>
/// Identifies definitive out-of-memory failure signals after a capped process
/// exits. Keep this logic in sync with the embedded copy in
/// eng/process-tree-job.ps1.
/// </summary>
internal static class ProcessMemoryLimitDetector
{
    public const int ClrUnhandledExceptionExitCode = unchecked((int)0xE0434352);
    public const int StatusNoMemoryExitCode = unchecked((int)0xC0000017);
    public const int StatusInsufficientResourcesExitCode = unchecked((int)0xC000009A);
    public const int StatusCommitmentLimitExitCode = unchecked((int)0xC000012D);

    private static readonly string[] OutOfMemorySignatures =
    [
        "OutOfMemoryException",
        "OutOfMemoryError",
        "MemoryError",
        "fatal error: out of memory",
        "runtime: out of memory",
        "JavaScript heap out of memory",
        "out of memory:",
        "out of memory (",
        "out of memory allocating",
        "std::bad_alloc",
    ];

    public static bool IsConfirmedOutOfMemory(int exitCode, string? standardError)
    {
        if (IsDefinitiveMemoryStatusExitCode(exitCode))
        {
            return true;
        }

        if (exitCode == 0)
        {
            return false;
        }

        return ContainsOutOfMemorySignature(standardError);
    }

    public static bool ContainsOutOfMemorySignature(string? standardError)
    {
        // 0xE0434352 is the CLR unhandled-exception code and is not sufficient
        // alone; exit-code gating and an explicit OOM signature are both required.
        var text = standardError;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var signature in OutOfMemorySignatures)
        {
            if (text.Contains(signature, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return ContainsAllocationFailure(text);
    }

    private static bool IsDefinitiveMemoryStatusExitCode(int exitCode) =>
        exitCode == StatusNoMemoryExitCode ||
        exitCode == StatusInsufficientResourcesExitCode ||
        exitCode == StatusCommitmentLimitExitCode;

    private static bool ContainsAllocationFailure(string text)
    {
        var search = 0;
        while (search < text.Length)
        {
            var index = text.IndexOf("memory allocation of ", search, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            var lineEnd = text.Length;
            var carriageReturn = text.IndexOf('\r', index);
            var lineFeed = text.IndexOf('\n', index);
            if (carriageReturn >= 0 && carriageReturn < lineEnd)
            {
                lineEnd = carriageReturn;
            }

            if (lineFeed >= 0 && lineFeed < lineEnd)
            {
                lineEnd = lineFeed;
            }

            if (text.IndexOf("failed", index, lineEnd - index, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            search = lineEnd < text.Length ? lineEnd + 1 : text.Length;
        }

        return false;
    }
}
