# Process-tree guard for child compilers launched by eng scripts.
# Assigning the child to a Windows Job Object with JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
# makes the OS terminate the whole tree when this driver exits or is interrupted
# (including Ctrl+C or forced termination), because the job handle is closed by the OS.
# Optional per-process and whole-job committed-memory hard limits can be passed to
# Invoke-HiddenProcess or ProcessTreeJob.TryAttach. Legacy single-argument TryAttach
# calls remain compatible and use ProcessTreeJob.DefaultProcessMemoryLimitBytes /
# DefaultJobMemoryLimitBytes (zero disables; optionally initialized from
# TSCS_PROCESS_MEMORY_LIMIT_BYTES and TSCS_JOB_MEMORY_LIMIT_BYTES).
# Zero limits are portable and request no OS memory cap; on non-Windows hosts a
# Job Object cannot be attached, so Invoke-HiddenProcess and other callers fail
# closed when a nonzero process or whole-job memory limit is requested instead of
# silently claiming an OS-enforced cap.
# Forced cleanup explicitly calls TerminateJobObject before the Process.Kill($true)
# fallback and bounded WaitForExit.
if (-not ('TypeScriptCS.Eng.ProcessTreeJob' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TypeScriptCS.Eng
{
    public sealed class ProcessTreeJobAttachResult
    {
        private ProcessTreeJobAttachResult(
            ProcessTreeJob job,
            string stage,
            int errorCode,
            bool processAlreadyExited,
            string exceptionType,
            string exceptionMessage,
            int hResult)
        {
            Job = job;
            Stage = stage;
            ErrorCode = errorCode;
            ProcessAlreadyExited = processAlreadyExited;
            ExceptionType = exceptionType ?? string.Empty;
            ExceptionMessage = exceptionMessage ?? string.Empty;
            HResult = hResult;
        }

        public ProcessTreeJob Job { get; private set; }

        public string Stage { get; private set; }

        public int ErrorCode { get; private set; }

        public bool ProcessAlreadyExited { get; private set; }

        public string ExceptionType { get; private set; }

        public string ExceptionMessage { get; private set; }

        public int HResult { get; private set; }

        public bool Succeeded
        {
            get { return Job != null; }
        }

        internal static ProcessTreeJobAttachResult Success(ProcessTreeJob job)
        {
            return new ProcessTreeJobAttachResult(job, "attached", 0, false, string.Empty, string.Empty, 0);
        }

        internal static ProcessTreeJobAttachResult Failure(
            string stage,
            int errorCode,
            bool processAlreadyExited,
            string exceptionType,
            string exceptionMessage,
            int hResult)
        {
            return new ProcessTreeJobAttachResult(
                null,
                stage,
                errorCode,
                processAlreadyExited,
                exceptionType,
                exceptionMessage,
                hResult);
        }
    }

    public sealed class ProcessTreeJob : IDisposable
    {
        private const int JobObjectAssociateCompletionPortInformationClass = 7;
        private const int JobObjectExtendedLimitInformationClass = 9;
        private const uint JobObjectLimitProcessMemory = 0x00000100;
        private const uint JobObjectLimitJobMemory = 0x00000200;
        private const uint JobObjectLimitKillOnJobClose = 0x2000;
        private const uint JobObjectMessageProcessMemoryLimit = 9;
        private const uint JobObjectMessageJobMemoryLimit = 10;

        private IntPtr handle;
        private IntPtr completionPort;
        private bool processMemoryLimitExceeded;
        private bool jobMemoryLimitExceeded;
        private bool inferredMemoryLimitExceeded;
        private bool processMemoryLimitNotificationObserved;
        private bool jobMemoryLimitNotificationObserved;
        private int completionMessageCount;
        private int lastCompletionMessageId;
        private int completionPortLastPollErrorCode;
        private int peakQueryErrorCode;

        private ProcessTreeJob(
            IntPtr handle,
            IntPtr completionPort,
            long processMemoryLimitBytes,
            long jobMemoryLimitBytes)
        {
            this.handle = handle;
            this.completionPort = completionPort;
            ProcessMemoryLimitBytes = processMemoryLimitBytes;
            JobMemoryLimitBytes = jobMemoryLimitBytes;
        }

        public static long DefaultProcessMemoryLimitBytes { get; set; } =
            ReadEnvironmentLimit("TSCS_PROCESS_MEMORY_LIMIT_BYTES");

        public static long DefaultJobMemoryLimitBytes { get; set; } =
            ReadEnvironmentLimit("TSCS_JOB_MEMORY_LIMIT_BYTES");

        public long ProcessMemoryLimitBytes { get; private set; }

        public long JobMemoryLimitBytes { get; private set; }

        public long PeakProcessMemoryUsedBytes { get; private set; }

        public long PeakJobMemoryUsedBytes { get; private set; }

        public bool HasMemoryLimits
        {
            get { return ProcessMemoryLimitBytes > 0 || JobMemoryLimitBytes > 0; }
        }

        public bool ProcessMemoryLimitExceeded
        {
            get { return processMemoryLimitExceeded; }
        }

        public bool JobMemoryLimitExceeded
        {
            get { return jobMemoryLimitExceeded; }
        }

        public bool HasMemoryLimitExceeded
        {
            get { return processMemoryLimitExceeded || jobMemoryLimitExceeded || inferredMemoryLimitExceeded; }
        }

        public bool MemoryLimitFailureInferred
        {
            get { return inferredMemoryLimitExceeded; }
        }

        public bool ProcessMemoryLimitNotificationObserved
        {
            get { return processMemoryLimitNotificationObserved; }
        }

        public bool JobMemoryLimitNotificationObserved
        {
            get { return jobMemoryLimitNotificationObserved; }
        }

        public int CompletionMessageCount
        {
            get { return completionMessageCount; }
        }

        public int LastCompletionMessageId
        {
            get { return lastCompletionMessageId; }
        }

        public int CompletionPortLastPollErrorCode
        {
            get { return completionPortLastPollErrorCode; }
        }

        public int PeakQueryErrorCode
        {
            get { return peakQueryErrorCode; }
        }

        public static ProcessTreeJob TryAttach(Process process)
        {
            return TryAttachDetailed(process).Job;
        }

        public static ProcessTreeJob TryAttach(
            Process process,
            long processMemoryLimitBytes,
            long jobMemoryLimitBytes)
        {
            return TryAttachDetailed(process, processMemoryLimitBytes, jobMemoryLimitBytes).Job;
        }

        public static ProcessTreeJobAttachResult TryAttachDetailed(Process process)
        {
            return TryAttachDetailed(process, DefaultProcessMemoryLimitBytes, DefaultJobMemoryLimitBytes);
        }

        // Diagnostics-only wrapper around the legacy null-on-failure contract.
        // Stage/error details identify whether an exit-before-attach, a Win32
        // rejection, or a child failure prevented the requested memory limit.
        public static ProcessTreeJobAttachResult TryAttachDetailed(
            Process process,
            long processMemoryLimitBytes,
            long jobMemoryLimitBytes)
        {
            if (processMemoryLimitBytes < 0)
            {
                throw new ArgumentOutOfRangeException("processMemoryLimitBytes", "Memory limits must be non-negative.");
            }

            if (jobMemoryLimitBytes < 0)
            {
                throw new ArgumentOutOfRangeException("jobMemoryLimitBytes", "Memory limits must be non-negative.");
            }

            if (!Environment.Is64BitProcess &&
                (processMemoryLimitBytes > uint.MaxValue || jobMemoryLimitBytes > uint.MaxValue))
            {
                throw new ArgumentOutOfRangeException("jobMemoryLimitBytes", "Memory limits exceed the native pointer width on this platform.");
            }

            if (!OperatingSystem.IsWindows())
            {
                return ProcessTreeJobAttachResult.Failure("precheck:non-windows", 0, false, string.Empty, string.Empty, 0);
            }

            if (process == null)
            {
                return ProcessTreeJobAttachResult.Failure("precheck:null-process", 0, false, string.Empty, string.Empty, 0);
            }

            bool processExited;
            try
            {
                processExited = process.HasExited;
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                return FailureFromException("precheck:process-exited-check", process, exception);
            }

            if (processExited)
            {
                return ProcessTreeJobAttachResult.Failure("precheck:process-exited", 0, true, string.Empty, string.Empty, 0);
            }

            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return ProcessTreeJobAttachResult.Failure(
                    "CreateJobObject",
                    Marshal.GetLastWin32Error(),
                    TryGetProcessExited(process),
                    string.Empty,
                    string.Empty,
                    0);
            }

            IntPtr limitCompletionPort = IntPtr.Zero;
            try
            {
                bool hasMemoryLimits = processMemoryLimitBytes > 0 || jobMemoryLimitBytes > 0;
                if (hasMemoryLimits)
                {
                    limitCompletionPort = CreateIoCompletionPort(new IntPtr(-1), IntPtr.Zero, UIntPtr.Zero, 1);
                    if (limitCompletionPort == IntPtr.Zero)
                    {
                        return ProcessTreeJobAttachResult.Failure(
                            "CreateIoCompletionPort",
                            Marshal.GetLastWin32Error(),
                            TryGetProcessExited(process),
                            string.Empty,
                            string.Empty,
                            0);
                    }
                }

                var info = new JobObjectExtendedLimitInformation();
                uint limitFlags = JobObjectLimitKillOnJobClose;
                if (processMemoryLimitBytes > 0)
                {
                    limitFlags |= JobObjectLimitProcessMemory;
                    info.ProcessMemoryLimit = new UIntPtr((ulong)processMemoryLimitBytes);
                }

                if (jobMemoryLimitBytes > 0)
                {
                    limitFlags |= JobObjectLimitJobMemory;
                    info.JobMemoryLimit = new UIntPtr((ulong)jobMemoryLimitBytes);
                }

                info.BasicLimitInformation.LimitFlags = limitFlags;
                int setLimitErrorCode;
                if (!SetJobInformation(job, JobObjectExtendedLimitInformationClass, info, out setLimitErrorCode))
                {
                    return ProcessTreeJobAttachResult.Failure(
                        "SetJobInformation:ExtendedLimitInformation",
                        setLimitErrorCode,
                        TryGetProcessExited(process),
                        string.Empty,
                        string.Empty,
                        0);
                }

                if (limitCompletionPort != IntPtr.Zero)
                {
                    var association = new JobObjectAssociateCompletionPort();
                    association.CompletionKey = IntPtr.Zero;
                    association.CompletionPort = limitCompletionPort;
                    int associateErrorCode;
                    if (!SetJobInformation(job, JobObjectAssociateCompletionPortInformationClass, association, out associateErrorCode))
                    {
                        return ProcessTreeJobAttachResult.Failure(
                            "SetJobInformation:AssociateCompletionPort",
                            associateErrorCode,
                            TryGetProcessExited(process),
                            string.Empty,
                            string.Empty,
                            0);
                    }
                }

                bool exitedBeforeAssign;
                try
                {
                    exitedBeforeAssign = process.HasExited;
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return FailureFromException("precheck-before-assign:process-exited-check", process, exception);
                }

                if (exitedBeforeAssign)
                {
                    return ProcessTreeJobAttachResult.Failure(
                        "precheck-before-assign:process-exited",
                        0,
                        true,
                        string.Empty,
                        string.Empty,
                        0);
                }

                IntPtr processHandle;
                try
                {
                    processHandle = process.Handle;
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
                {
                    return FailureFromException("AssignProcessToJobObject:process-handle", process, exception);
                }

                if (!AssignProcessToJobObject(job, processHandle))
                {
                    return ProcessTreeJobAttachResult.Failure(
                        "AssignProcessToJobObject",
                        Marshal.GetLastWin32Error(),
                        TryGetProcessExited(process),
                        string.Empty,
                        string.Empty,
                        0);
                }

                var result = new ProcessTreeJob(
                    job,
                    limitCompletionPort,
                    processMemoryLimitBytes,
                    jobMemoryLimitBytes);
                job = IntPtr.Zero;
                limitCompletionPort = IntPtr.Zero;
                return ProcessTreeJobAttachResult.Success(result);
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is Win32Exception)
            {
                return FailureFromException("exception:attach", process, exception);
            }
            finally
            {
                if (limitCompletionPort != IntPtr.Zero)
                {
                    CloseHandle(limitCompletionPort);
                }

                if (job != IntPtr.Zero)
                {
                    CloseHandle(job);
                }
            }
        }

        private static ProcessTreeJobAttachResult FailureFromException(
            string stage,
            Process process,
            Exception exception)
        {
            Win32Exception win32Exception = exception as Win32Exception;
            int errorCode = win32Exception != null ? win32Exception.NativeErrorCode : exception.HResult;
            return ProcessTreeJobAttachResult.Failure(
                stage,
                errorCode,
                TryGetProcessExited(process),
                exception.GetType().Name,
                exception.Message,
                exception.HResult);
        }

        private static bool TryGetProcessExited(Process process)
        {
            if (process == null)
            {
                return false;
            }

            try
            {
                return process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        public bool PollLimitNotifications()
        {
            IntPtr port = completionPort;
            if (port != IntPtr.Zero)
            {
                for (int index = 0; index < 1024; index++)
                {
                    uint message;
                    UIntPtr completionKey;
                    IntPtr overlapped;
                    if (!GetQueuedCompletionStatus(port, out message, out completionKey, out overlapped, 0))
                    {
                        completionPortLastPollErrorCode = Marshal.GetLastWin32Error();
                        break;
                    }

                    completionPortLastPollErrorCode = 0;
                    completionMessageCount++;
                    lastCompletionMessageId = unchecked((int)message);
                    if (message == JobObjectMessageProcessMemoryLimit)
                    {
                        processMemoryLimitExceeded = true;
                        processMemoryLimitNotificationObserved = true;
                    }
                    else if (message == JobObjectMessageJobMemoryLimit)
                    {
                        jobMemoryLimitExceeded = true;
                        jobMemoryLimitNotificationObserved = true;
                    }
                }
            }

            IntPtr jobHandle = handle;
            // Always refresh peaks, including after a limit notification has
            // latched, so failure diagnostics distinguish notification delivery
            // from peak-counter evidence.
            if (jobHandle != IntPtr.Zero && HasMemoryLimits)
            {
                var info = new JobObjectExtendedLimitInformation();
                uint length = (uint)Marshal.SizeOf(typeof(JobObjectExtendedLimitInformation));
                uint returnLength;
                bool queried = QueryExtendedLimitInformation(
                    jobHandle,
                    JobObjectExtendedLimitInformationClass,
                    ref info,
                    length,
                    out returnLength);
                peakQueryErrorCode = queried ? 0 : Marshal.GetLastWin32Error();
                if (queried)
                {
                    long peakProcess = checked((long)info.PeakProcessMemoryUsed.ToUInt64());
                    long peakJob = checked((long)info.PeakJobMemoryUsed.ToUInt64());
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

        public bool ClassifyMemoryLimitFailure(int exitCode, string standardError)
        {
            return ClassifyMemoryLimitFailure(exitCode, standardError, false);
        }

        public bool ClassifyMemoryLimitFailure(int exitCode, string standardError, bool outOfMemorySignatureObserved)
        {
            if (!HasMemoryLimits)
            {
                return false;
            }

            if (PollLimitNotifications())
            {
                return true;
            }

            bool confirmed = ProcessMemoryLimitDetector.IsConfirmedOutOfMemory(exitCode, standardError) ||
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

        public bool Terminate(int exitCode = 1)
        {
            return TerminateJobObject(exitCode);
        }

        public bool TerminateJobObject(int exitCode = 1)
        {
            IntPtr value = handle;
            return value != IntPtr.Zero && TerminateJobObjectNative(value, unchecked((uint)exitCode));
        }

        public void Dispose()
        {
            IntPtr job = handle;
            IntPtr port = completionPort;
            handle = IntPtr.Zero;
            completionPort = IntPtr.Zero;
            if (job != IntPtr.Zero)
            {
                CloseHandle(job);
            }

            if (port != IntPtr.Zero)
            {
                CloseHandle(port);
            }
        }

        private static bool SetJobInformation(IntPtr job, int infoClass, object value, out int errorCode)
        {
            int length = infoClass == JobObjectExtendedLimitInformationClass
                ? Marshal.SizeOf(typeof(JobObjectExtendedLimitInformation))
                : Marshal.SizeOf(typeof(JobObjectAssociateCompletionPort));
            IntPtr pointer = Marshal.AllocHGlobal(length);
            try
            {
                Marshal.StructureToPtr(value, pointer, false);
                bool succeeded = SetInformationJobObject(job, infoClass, pointer, (uint)length);
                errorCode = succeeded ? 0 : Marshal.GetLastWin32Error();
                return succeeded;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        private static long ReadEnvironmentLimit(string variableName)
        {
            string text = Environment.GetEnvironmentVariable(variableName);
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            long value;
            return long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0
                ? value
                : 0;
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
        private struct JobObjectAssociateCompletionPort
        {
            public IntPtr CompletionKey;
            public IntPtr CompletionPort;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryExtendedLimitInformation(
            IntPtr hJob,
            int infoClass,
            ref JobObjectExtendedLimitInformation info,
            uint cbJobObjectInfoLength,
            out uint returnLength);

        [DllImport("kernel32.dll", EntryPoint = "TerminateJobObject", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateJobObjectNative(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateIoCompletionPort(IntPtr fileHandle, IntPtr existingCompletionPort, UIntPtr completionKey, uint numberOfConcurrentThreads);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetQueuedCompletionStatus(IntPtr completionPort, out uint numberOfBytesTransferred, out UIntPtr completionKey, out IntPtr overlapped, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);
    }

    public static class ProcessMemoryLimitDetector
    {
        public const int ClrUnhandledExceptionExitCode = unchecked((int)0xE0434352);
        public const int StatusNoMemoryExitCode = unchecked((int)0xC0000017);
        public const int StatusInsufficientResourcesExitCode = unchecked((int)0xC000009A);
        public const int StatusCommitmentLimitExitCode = unchecked((int)0xC000012D);

        private static readonly string[] OutOfMemorySignatures = new string[]
        {
            "OutOfMemoryException",
            "OutOfMemoryError",
            "MemoryError",
            "fatal error: out of memory",
            "runtime: out of memory",
            "JavaScript heap out of memory",
            "out of memory:",
            "out of memory (",
            "out of memory allocating",
            "std::bad_alloc"
        };

        public static bool IsConfirmedOutOfMemory(int exitCode, string standardError)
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

        public static bool ContainsOutOfMemorySignature(string standardError)
        {
            // 0xE0434352 is the CLR unhandled-exception code and is not sufficient
            // alone; exit-code gating and an explicit OOM signature are both required.
            string text = standardError;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            foreach (string signature in OutOfMemorySignatures)
            {
                if (text.IndexOf(signature, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return ContainsAllocationFailure(text);
        }

        private static bool IsDefinitiveMemoryStatusExitCode(int exitCode)
        {
            return exitCode == StatusNoMemoryExitCode ||
                exitCode == StatusInsufficientResourcesExitCode ||
                exitCode == StatusCommitmentLimitExitCode;
        }

        private static bool ContainsAllocationFailure(string text)
        {
            int search = 0;
            while (search < text.Length)
            {
                int index = text.IndexOf("memory allocation of ", search, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    return false;
                }

                int lineEnd = text.Length;
                int carriageReturn = text.IndexOf('\r', index);
                int lineFeed = text.IndexOf('\n', index);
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

    public sealed class BoundedErrorCapture
    {
        private const int SignatureCarryCharacters = 128;
        private static readonly object ForwardGate = new object();
        private readonly object gate = new object();
        private readonly byte[] head;
        private readonly byte[] tail;
        private readonly int capacity;
        private int headLength;
        private int tailLength;
        private int tailWriteIndex;
        private string signatureCarry = string.Empty;
        private volatile bool hasOutOfMemorySignature;
        private Thread worker;

        public BoundedErrorCapture(int maximumCharacters)
        {
            if (maximumCharacters < 256)
            {
                throw new ArgumentOutOfRangeException("maximumCharacters", "Maximum characters must be at least 256.");
            }

            capacity = maximumCharacters;
            head = new byte[capacity];
            tail = new byte[capacity];
        }

        public bool HasOutOfMemorySignature
        {
            get { return hasOutOfMemorySignature; }
        }

        public void Start(Stream stream, bool forward)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            worker = new Thread(delegate() { Pump(stream, forward); });
            worker.IsBackground = true;
            worker.Start();
        }

        public void Start(StreamReader reader, bool forward)
        {
            if (reader == null)
            {
                throw new ArgumentNullException("reader");
            }

            Start(reader.BaseStream, forward);
        }

        public bool WaitForCompletion(int timeoutMilliseconds)
        {
            Thread current = worker;
            return current == null || current.Join(timeoutMilliseconds);
        }

        public string GetTail()
        {
            lock (gate)
            {
                byte[] ordered = GetTailBytesLocked();
                return Encoding.Latin1.GetString(ordered, 0, ordered.Length);
            }
        }

        public string GetClassificationText()
        {
            lock (gate)
            {
                string headText = Encoding.Latin1.GetString(head, 0, headLength);
                if (tailLength == 0)
                {
                    return headText;
                }

                byte[] ordered = GetTailBytesLocked();
                return headText + "\n" + Encoding.Latin1.GetString(ordered, 0, ordered.Length);
            }
        }

        private byte[] GetTailBytesLocked()
        {
            byte[] ordered = new byte[tailLength];
            if (tailLength < capacity)
            {
                Buffer.BlockCopy(tail, 0, ordered, 0, tailLength);
            }
            else
            {
                int firstCount = capacity - tailWriteIndex;
                Buffer.BlockCopy(tail, tailWriteIndex, ordered, 0, firstCount);
                if (tailWriteIndex > 0)
                {
                    Buffer.BlockCopy(tail, 0, ordered, firstCount, tailWriteIndex);
                }
            }

            return ordered;
        }

        private void Record(byte[] buffer, int count)
        {
            lock (gate)
            {
                int headRemaining = capacity - headLength;
                if (headRemaining > 0)
                {
                    int copyCount = Math.Min(headRemaining, count);
                    Buffer.BlockCopy(buffer, 0, head, headLength, copyCount);
                    headLength += copyCount;
                }

                for (int index = 0; index < count; index++)
                {
                    tail[tailWriteIndex] = buffer[index];
                    tailWriteIndex++;
                    if (tailWriteIndex == capacity)
                    {
                        tailWriteIndex = 0;
                    }

                    if (tailLength < capacity)
                    {
                        tailLength++;
                    }
                }

                string chunk = Encoding.Latin1.GetString(buffer, 0, count);
                string candidate = signatureCarry + chunk;
                if (!hasOutOfMemorySignature && ProcessMemoryLimitDetector.ContainsOutOfMemorySignature(candidate))
                {
                    hasOutOfMemorySignature = true;
                }

                signatureCarry = candidate.Length > SignatureCarryCharacters
                    ? candidate.Substring(candidate.Length - SignatureCarryCharacters)
                    : candidate;
            }
        }

        private static void ForwardRaw(byte[] buffer, int count)
        {
            try
            {
                lock (ForwardGate)
                {
                    Stream destination = Console.OpenStandardError();
                    destination.Write(buffer, 0, count);
                    destination.Flush();
                }
            }
            catch
            {
            }
        }

        private void Pump(Stream stream, bool forward)
        {
            byte[] buffer = new byte[2048];
            try
            {
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Record(buffer, count);
                    if (forward)
                    {
                        ForwardRaw(buffer, count);
                    }
                }
            }
            catch
            {
            }
        }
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

    # Explicitly terminate the job first so descendants do not escape when the
    # root has already exited. Kill(true) and the bounded wait remain fallbacks
    # for non-Windows hosts or when a job could not be attached.
    if ($null -ne $Job) {
        try { [void]$Job.TerminateJobObject(1) } catch { }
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

    if ($null -ne $Job) {
        try { $Job.Dispose() } catch { }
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

function Get-ProcessTreeJobSnapshot {
    param([AllowNull()]$Job = $null)

    if ($null -eq $Job) {
        return [ordered]@{
            available = $false
            hasMemoryLimits = $false
            processMemoryLimitBytes = 0L
            jobMemoryLimitBytes = 0L
            peakProcessMemoryUsedBytes = 0L
            peakJobMemoryUsedBytes = 0L
            processMemoryLimitExceeded = $false
            jobMemoryLimitExceeded = $false
            memoryLimitFailureInferred = $false
            memoryLimitExceeded = $false
            processMemoryLimitNotificationObserved = $false
            jobMemoryLimitNotificationObserved = $false
            completionMessageCount = 0
            lastCompletionMessageId = 0
            completionPortLastPollErrorCode = 0
            peakQueryErrorCode = 0
        }
    }

    return [ordered]@{
        available = $true
        hasMemoryLimits = [bool]$Job.HasMemoryLimits
        processMemoryLimitBytes = [int64]$Job.ProcessMemoryLimitBytes
        jobMemoryLimitBytes = [int64]$Job.JobMemoryLimitBytes
        peakProcessMemoryUsedBytes = [int64]$Job.PeakProcessMemoryUsedBytes
        peakJobMemoryUsedBytes = [int64]$Job.PeakJobMemoryUsedBytes
        processMemoryLimitExceeded = [bool]$Job.ProcessMemoryLimitExceeded
        jobMemoryLimitExceeded = [bool]$Job.JobMemoryLimitExceeded
        memoryLimitFailureInferred = [bool]$Job.MemoryLimitFailureInferred
        memoryLimitExceeded = [bool]$Job.HasMemoryLimitExceeded
        processMemoryLimitNotificationObserved = [bool]$Job.ProcessMemoryLimitNotificationObserved
        jobMemoryLimitNotificationObserved = [bool]$Job.JobMemoryLimitNotificationObserved
        completionMessageCount = [int]$Job.CompletionMessageCount
        lastCompletionMessageId = [int]$Job.LastCompletionMessageId
        completionPortLastPollErrorCode = [int]$Job.CompletionPortLastPollErrorCode
        peakQueryErrorCode = [int]$Job.PeakQueryErrorCode
    }
}

function Invoke-HiddenProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$Arguments = @(),
        [string]$WorkingDirectory = $null,
        [ValidateRange(1, 86400)][int]$TimeoutSeconds = 300,
        [switch]$CaptureOutput,
        [long]$ProcessMemoryLimitBytes = 0,
        [long]$JobMemoryLimitBytes = 0
    )

    $hasProcessMemoryLimit = $PSBoundParameters.ContainsKey('ProcessMemoryLimitBytes')
    $hasJobMemoryLimit = $PSBoundParameters.ContainsKey('JobMemoryLimitBytes')
    $effectiveProcessMemoryLimit = if ($hasProcessMemoryLimit) {
        $ProcessMemoryLimitBytes
    }
    else {
        [TypeScriptCS.Eng.ProcessTreeJob]::DefaultProcessMemoryLimitBytes
    }
    $effectiveJobMemoryLimit = if ($hasJobMemoryLimit) {
        $JobMemoryLimitBytes
    }
    else {
        [TypeScriptCS.Eng.ProcessTreeJob]::DefaultJobMemoryLimitBytes
    }
    if ($effectiveProcessMemoryLimit -lt 0 -or $effectiveJobMemoryLimit -lt 0) {
        throw 'Process-tree memory limits must be non-negative.'
    }
    $requestedMemoryLimits = $effectiveProcessMemoryLimit -gt 0 -or $effectiveJobMemoryLimit -gt 0
    $tailErrorForClassification = $requestedMemoryLimits -and -not $CaptureOutput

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
    $utf8 = [Text.UTF8Encoding]::new($false)
    if ($CaptureOutput) {
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $startInfo.StandardOutputEncoding = $utf8
        $startInfo.StandardErrorEncoding = $utf8
    }
    elseif ($tailErrorForClassification) {
        $startInfo.RedirectStandardError = $true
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
    $jobAttach = $null
    $jobAttachStage = 'not-attempted'
    $jobAttachErrorCode = 0
    $jobAttachProcessAlreadyExited = $false
    $jobAttachExceptionType = ''
    $jobAttachExceptionMessage = ''
    $jobAttachHResult = 0
    $jobAttachSucceeded = $false
    $stdoutTask = $null
    $stderrTask = $null
    $stderrPump = $null
    $cleanupAttempted = $false
    $attachFailureMessage = $null
    $processExitedBeforeAttachCleanup = $false
    $exitCodeBeforeAttachCleanup = -1
    $exitCodeBeforeCleanup = -1
    try {
        $jobState = Get-ProcessTreeJobSnapshot -Job $null
        # Start draining inherited pipes immediately so an attach failure or an
        # early child exit cannot hide buffered stdout/stderr from diagnostics.
        if ($CaptureOutput) {
            $stdoutTask = $process.StandardOutput.ReadToEndAsync()
            $stderrTask = $process.StandardError.ReadToEndAsync()
        }
        if ($tailErrorForClassification) {
            $stderrPump = [TypeScriptCS.Eng.BoundedErrorCapture]::new(65536)
            $stderrPump.Start($process.StandardError.BaseStream, $true)
        }

        try {
            if ($hasProcessMemoryLimit -or $hasJobMemoryLimit) {
                $jobAttach = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttachDetailed(
                    $process,
                    $effectiveProcessMemoryLimit,
                    $effectiveJobMemoryLimit)
            }
            else {
                $jobAttach = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttachDetailed($process)
            }
        }
        catch {
            $jobAttachStage = 'exception:TryAttachDetailed-call'
            $jobAttachExceptionType = $_.Exception.GetType().Name
            $jobAttachExceptionMessage = $_.Exception.Message
            $jobAttachHResult = $_.Exception.HResult
            try { $jobAttachProcessAlreadyExited = [bool]$process.HasExited } catch { }
        }

        if ($null -ne $jobAttach) {
            $jobAttachStage = [string]$jobAttach.Stage
            $jobAttachErrorCode = [int]$jobAttach.ErrorCode
            $jobAttachProcessAlreadyExited = [bool]$jobAttach.ProcessAlreadyExited
            $jobAttachExceptionType = [string]$jobAttach.ExceptionType
            $jobAttachExceptionMessage = [string]$jobAttach.ExceptionMessage
            $jobAttachHResult = [int]$jobAttach.HResult
            $job = $jobAttach.Job
            $jobAttachSucceeded = [bool]$jobAttach.Succeeded
        }
        elseif ($jobAttachStage -eq 'not-attempted') {
            $jobAttachStage = 'TryAttachDetailed-returned-null'
        }

        if (($effectiveProcessMemoryLimit -gt 0 -or $effectiveJobMemoryLimit -gt 0) -and $null -eq $job) {
            $attachFailureMessage = 'Failed to attach requested process-tree memory limit (Windows Job Object unavailable or rejected the request); failing closed.'
            try { $processExitedBeforeAttachCleanup = [bool]$process.HasExited } catch { }
            if ($processExitedBeforeAttachCleanup) {
                try {
                    if ($process.HasExited) {
                        $exitCodeBeforeAttachCleanup = [int]$process.ExitCode
                        $exitCodeBeforeCleanup = $exitCodeBeforeAttachCleanup
                    }
                }
                catch { }
            }
        }

        $timedOut = $false
        $memoryLimitExceeded = $false
        $exited = $false
        $memoryLimitsActive = $null -ne $job -and $job.HasMemoryLimits
        if ($null -eq $attachFailureMessage) {
            if ($memoryLimitsActive) {
                $waitStopwatch = [Diagnostics.Stopwatch]::StartNew()
                $timeoutMs = [int64]$TimeoutSeconds * 1000L
                while ($true) {
                    if ($job.PollLimitNotifications()) {
                        $memoryLimitExceeded = $true
                        break
                    }

                    try { $exited = $process.HasExited } catch { $exited = $true }
                    if ($exited) { break }

                    $remainingMs = $timeoutMs - $waitStopwatch.ElapsedMilliseconds
                    if ($remainingMs -le 0) {
                        $timedOut = $true
                        break
                    }

                    Start-Sleep -Milliseconds ([int][Math]::Min(10L, $remainingMs))
                }
                $waitStopwatch.Stop()
                [void]$job.PollLimitNotifications()
                if ($job.HasMemoryLimitExceeded) { $memoryLimitExceeded = $true }
            }
            else {
                try { $exited = $process.WaitForExit($TimeoutSeconds * 1000) } catch { }
                if (-not $exited) {
                    $timedOut = $true
                }
            }
        }

        if ($null -ne $attachFailureMessage) {
            [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
            $job = $null
            $cleanupAttempted = $true
        }
        elseif ($timedOut -or $memoryLimitExceeded -or -not $exited) {
            $jobState = Get-ProcessTreeJobSnapshot -Job $job
            try {
                if ($process.HasExited) { $exitCodeBeforeCleanup = [int]$process.ExitCode }
            }
            catch { }
            [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
            $job = $null
            $cleanupAttempted = $true
        }
        elseif ($null -ne $job) {
            # Root exited; terminate remaining descendants while keeping the job
            # handle alive so inherited stderr/stdout pipes reach EOF and the root's
            # buffered output is available for classification.
            try {
                if ($process.HasExited) { $exitCodeBeforeCleanup = [int]$process.ExitCode }
            }
            catch { }
            try { [void]$job.TerminateJobObject(1) } catch { }
        }
        $stopwatch.Stop()

        $stdout = if ($CaptureOutput) { Wait-ProcessOutputBounded -Task $stdoutTask -TimeoutMs 5000 } else { '' }
        $stderr = if ($CaptureOutput) { Wait-ProcessOutputBounded -Task $stderrTask -TimeoutMs 5000 } else { '' }
        $stderrForClassification = $stderr
        $streamingOomSignature = $false
        if (-not $CaptureOutput -and $null -ne $stderrPump) {
            [void]$stderrPump.WaitForCompletion(5000)
            $stderrForClassification = $stderrPump.GetClassificationText()
            $streamingOomSignature = $stderrPump.HasOutOfMemorySignature
        }

        $rawExitCode = -1
        if (-not $timedOut) {
            try {
                if ($process.HasExited) { $rawExitCode = $process.ExitCode }
            }
            catch { }
        }

        $stderrHasOutOfMemorySignature = $streamingOomSignature -or [TypeScriptCS.Eng.ProcessMemoryLimitDetector]::ContainsOutOfMemorySignature($stderrForClassification)
        $stderrConfirmedOutOfMemory = [TypeScriptCS.Eng.ProcessMemoryLimitDetector]::IsConfirmedOutOfMemory($rawExitCode, $stderrForClassification)

        if (-not $cleanupAttempted -and -not $timedOut -and -not $memoryLimitExceeded -and $memoryLimitsActive -and $null -ne $job) {
            if ($job.ClassifyMemoryLimitFailure($rawExitCode, $stderrForClassification, $streamingOomSignature)) {
                $memoryLimitExceeded = $true
            }
        }

        if (-not $cleanupAttempted) {
            $jobState = Get-ProcessTreeJobSnapshot -Job $job
            [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
            $job = $null
            $cleanupAttempted = $true
        }

        $elapsedMs = [Math]::Round($stopwatch.Elapsed.TotalMilliseconds, 3)
        $exitCode = -1
        if (-not $timedOut -and -not $memoryLimitExceeded) {
            $exitCode = $rawExitCode
        }

        $diagnostics = [ordered]@{
            exitCode = $exitCode
            timedOut = $timedOut
            elapsedMs = $elapsedMs
            stdout = $stdout
            stderr = $stderr
            memoryLimitExceeded = $memoryLimitExceeded
            classifiedExitCode = $exitCode
            rawExitCode = $rawExitCode
            processMemoryLimitExceeded = $jobState.processMemoryLimitExceeded
            jobMemoryLimitExceeded = $jobState.jobMemoryLimitExceeded
            memoryLimitFailureInferred = $jobState.memoryLimitFailureInferred
            hasMemoryLimits = $jobState.hasMemoryLimits
            processMemoryLimitBytes = $jobState.processMemoryLimitBytes
            jobMemoryLimitBytes = $jobState.jobMemoryLimitBytes
            peakProcessMemoryUsedBytes = $jobState.peakProcessMemoryUsedBytes
            peakJobMemoryUsedBytes = $jobState.peakJobMemoryUsedBytes
            processMemoryLimitNotificationObserved = $jobState.processMemoryLimitNotificationObserved
            jobMemoryLimitNotificationObserved = $jobState.jobMemoryLimitNotificationObserved
            completionMessageCount = $jobState.completionMessageCount
            lastCompletionMessageId = $jobState.lastCompletionMessageId
            completionPortLastPollErrorCode = $jobState.completionPortLastPollErrorCode
            peakQueryErrorCode = $jobState.peakQueryErrorCode
            jobAttachSucceeded = $jobAttachSucceeded
            jobAttachStage = $jobAttachStage
            jobAttachErrorCode = $jobAttachErrorCode
            jobAttachProcessAlreadyExited = $jobAttachProcessAlreadyExited
            jobAttachExceptionType = $jobAttachExceptionType
            jobAttachExceptionMessage = $jobAttachExceptionMessage
            jobAttachHResult = $jobAttachHResult
            stderrHasOutOfMemorySignature = $stderrHasOutOfMemorySignature
            stderrConfirmedOutOfMemory = $stderrConfirmedOutOfMemory
            stderrClassificationCharCount = $stderrForClassification.Length
            stdoutCaptured = [bool]$CaptureOutput
            streamingOomSignatureObserved = [bool]$streamingOomSignature
            processExitedBeforeAttachCleanup = $processExitedBeforeAttachCleanup
            exitCodeBeforeAttachCleanup = $exitCodeBeforeAttachCleanup
            exitCodeBeforeCleanup = $exitCodeBeforeCleanup
        }

        if ($null -ne $attachFailureMessage) {
            $diagnosticJson = $diagnostics | ConvertTo-Json -Compress -Depth 8
            throw "$attachFailureMessage Diagnostics=$diagnosticJson"
        }

        return $diagnostics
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
