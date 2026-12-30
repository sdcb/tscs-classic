param(
    [switch]$CtrlCPipeProbe,
    [switch]$CtrlCInitialExitProbe,
    [string]$ProbeDotnet = '',
    [string]$ProbeWatchDll = '',
    [string]$ProbeRoot = ''
)

$ErrorActionPreference = 'Stop'

if ($CtrlCPipeProbe -or $CtrlCInitialExitProbe) {
    if (-not [OperatingSystem]::IsWindows()) {
        Write-Output '{"pass":false,"skipped":"windows-only"}'
        exit 2
    }
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace TypeScriptCS.WatchSmoke
{
    public static class CtrlCPipeProbe
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_ALL = 0x07;
        private const uint CREATE_ALWAYS = 2;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        private const uint HANDLE_FLAG_INHERIT = 1;
        private const uint STARTF_USESTDHANDLES = 0x100;
        private const uint STARTF_USESHOWWINDOW = 0x1;
        private const uint CREATE_NEW_CONSOLE = 0x10;
        private const uint CTRL_C_EVENT = 0;
        private const uint WAIT_OBJECT_0 = 0;

        public static int Run(string dotnetExe, string watchDll, string root)
        {
            dotnetExe = Path.GetFullPath(dotnetExe);
            watchDll = Path.GetFullPath(watchDll);
            root = Path.GetFullPath(root);
            var project = Path.Combine(root, "ctrlc-proj");
            Directory.CreateDirectory(Path.Combine(project, "src"));
            File.WriteAllText(Path.Combine(project, "tsconfig.json"), "{\"compilerOptions\":{\"strict\":false,\"noEmit\":true},\"include\":[\"src\"]}");
            File.WriteAllText(Path.Combine(project, "src", "a.ts"), "export const x: number = 1;\n");
            var stderrPath = Path.Combine(root, "ctrlc-stderr.txt");

            IntPtr readHandle = IntPtr.Zero;
            IntPtr writeHandle = IntPtr.Zero;
            IntPtr errHandle = IntPtr.Zero;
            IntPtr nulHandle = IntPtr.Zero;
            PROCESS_INFORMATION pi = default(PROCESS_INFORMATION);
            var stdoutText = "";
            var stderrText = "";
            uint exitCode = uint.MaxValue;
            var ready = false;
            var attached = false;
            var signaled = false;
            var exited = false;
            try
            {
                if (!CreatePipe(out readHandle, out writeHandle, IntPtr.Zero, 0))
                    throw new IOException("CreatePipe failed: " + Marshal.GetLastWin32Error());
                if (!SetHandleInformation(writeHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT))
                    throw new IOException("SetHandleInformation failed: " + Marshal.GetLastWin32Error());

                errHandle = CreateFileW(stderrPath, GENERIC_WRITE, FILE_SHARE_ALL, IntPtr.Zero, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                if (errHandle == new IntPtr(-1))
                {
                    errHandle = IntPtr.Zero;
                    throw new IOException("CreateFile(stderr) failed: " + Marshal.GetLastWin32Error());
                }
                nulHandle = CreateFileW("NUL", GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                if (nulHandle == new IntPtr(-1))
                {
                    nulHandle = IntPtr.Zero;
                    throw new IOException("CreateFile(NUL) failed: " + Marshal.GetLastWin32Error());
                }
                SetHandleInformation(errHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);
                SetHandleInformation(nulHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);

                var commandLine = new StringBuilder();
                foreach (var arg in new[] { dotnetExe, watchDll, project, "--debounce-ms", "50", "--idle-exit-ms", "0" })
                {
                    if (commandLine.Length > 0) commandLine.Append(' ');
                    commandLine.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
                }
                var startup = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFO>(),
                    dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW,
                    wShowWindow = 0,
                    hStdInput = nulHandle,
                    hStdOutput = writeHandle,
                    hStdError = errHandle,
                };
                if (!CreateProcessW(dotnetExe, commandLine, IntPtr.Zero, IntPtr.Zero, true, CREATE_NEW_CONSOLE, IntPtr.Zero, null, ref startup, out pi))
                    throw new IOException("CreateProcess failed: " + Marshal.GetLastWin32Error());

                CloseHandle(writeHandle);
                writeHandle = IntPtr.Zero;
                CloseHandle(errHandle);
                errHandle = IntPtr.Zero;
                CloseHandle(nulHandle);
                nulHandle = IntPtr.Zero;

                using (var stream = new FileStream(new SafeFileHandle(readHandle, ownsHandle: true), FileAccess.Read))
                {
                    readHandle = IntPtr.Zero;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    var buffer = new byte[4096];
                    while (!stdoutText.Contains("=== snapshot 1 reason=initial", StringComparison.Ordinal))
                    {
                        var count = stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token).GetAwaiter().GetResult();
                        if (count == 0) break;
                        stdoutText += Encoding.UTF8.GetString(buffer, 0, count);
                    }
                    ready = stdoutText.Contains("=== snapshot 1 reason=initial", StringComparison.Ordinal);
                    // Disposing the only read end creates a true broken stdout pipe for the child.
                }

                if (ready)
                {
                    Thread.Sleep(150);
                    FreeConsole();
                    attached = AttachConsole((int)pi.dwProcessId);
                    if (attached)
                    {
                        SetConsoleCtrlHandler(IntPtr.Zero, true);
                        signaled = GenerateConsoleCtrlEvent(CTRL_C_EVENT, 0);
                        exited = WaitForSingleObject(pi.hProcess, 8000) == WAIT_OBJECT_0;
                        if (!exited)
                        {
                            TerminateProcess(pi.hProcess, 124);
                            WaitForSingleObject(pi.hProcess, 2000);
                        }
                        GetExitCodeProcess(pi.hProcess, out exitCode);
                        FreeConsole();
                    }
                }

                if (!exited)
                {
                    TerminateProcess(pi.hProcess, 125);
                    WaitForSingleObject(pi.hProcess, 2000);
                    GetExitCodeProcess(pi.hProcess, out exitCode);
                }
            }
            finally
            {
                if (pi.hProcess != IntPtr.Zero)
                {
                    if (WaitForSingleObject(pi.hProcess, 0) != WAIT_OBJECT_0)
                    {
                        TerminateProcess(pi.hProcess, 126);
                        WaitForSingleObject(pi.hProcess, 2000);
                    }
                    CloseHandle(pi.hThread);
                    CloseHandle(pi.hProcess);
                }
                if (writeHandle != IntPtr.Zero) CloseHandle(writeHandle);
                if (errHandle != IntPtr.Zero) CloseHandle(errHandle);
                if (nulHandle != IntPtr.Zero) CloseHandle(nulHandle);
                if (readHandle != IntPtr.Zero) CloseHandle(readHandle);
            }

            if (File.Exists(stderrPath))
            {
                using var errStream = new FileStream(stderrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(errStream, Encoding.UTF8);
                stderrText = reader.ReadToEnd();
            }
            var pass = ready && attached && signaled && exited && exitCode == 1 &&
                       stderrText.Contains("tscs-watch:", StringComparison.Ordinal) &&
                       !stderrText.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase) &&
                       !stdoutText.Contains("=== watch stopped", StringComparison.Ordinal);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ready,
                attached,
                signaled,
                exited,
                exitCode,
                stderr = stderrText,
                stdout = stdoutText,
                pass,
            }));
            return pass ? 0 : 3;
        }

        public static int RunInitialExit(string dotnetExe, string watchDll, string root)
        {
            dotnetExe = Path.GetFullPath(dotnetExe);
            watchDll = Path.GetFullPath(watchDll);
            root = Path.GetFullPath(root);
            var project = Path.Combine(root, "ctrlc-initial-exit-proj");
            Directory.CreateDirectory(Path.Combine(project, "src"));
            File.WriteAllText(Path.Combine(project, "tsconfig.json"), "{\"compilerOptions\":{\"strict\":false,\"noEmit\":true},\"include\":[\"src\"]}");
            File.WriteAllText(Path.Combine(project, "src", "a.ts"), "export const x: number = \"bad\";\n");
            var stderrPath = Path.Combine(root, "ctrlc-initial-exit-stderr.txt");

            IntPtr readHandle = IntPtr.Zero;
            IntPtr writeHandle = IntPtr.Zero;
            IntPtr errHandle = IntPtr.Zero;
            IntPtr nulHandle = IntPtr.Zero;
            PROCESS_INFORMATION pi = default(PROCESS_INFORMATION);
            var stdoutText = new StringBuilder();
            var stderrText = "";
            uint exitCode = uint.MaxValue;
            var ready = false;
            var attached = false;
            var signaled = false;
            var exited = false;
            try
            {
                if (!CreatePipe(out readHandle, out writeHandle, IntPtr.Zero, 0))
                    throw new IOException("CreatePipe failed: " + Marshal.GetLastWin32Error());
                if (!SetHandleInformation(writeHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT))
                    throw new IOException("SetHandleInformation failed: " + Marshal.GetLastWin32Error());
                errHandle = CreateFileW(stderrPath, GENERIC_WRITE, FILE_SHARE_ALL, IntPtr.Zero, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                if (errHandle == new IntPtr(-1))
                {
                    errHandle = IntPtr.Zero;
                    throw new IOException("CreateFile(stderr) failed: " + Marshal.GetLastWin32Error());
                }
                nulHandle = CreateFileW("NUL", GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                if (nulHandle == new IntPtr(-1))
                {
                    nulHandle = IntPtr.Zero;
                    throw new IOException("CreateFile(NUL) failed: " + Marshal.GetLastWin32Error());
                }
                SetHandleInformation(errHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);
                SetHandleInformation(nulHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);

                var commandLine = new StringBuilder();
                foreach (var arg in new[] { dotnetExe, watchDll, project, "--debounce-ms", "50", "--idle-exit-ms", "0" })
                {
                    if (commandLine.Length > 0) commandLine.Append(' ');
                    commandLine.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
                }
                var startup = new STARTUPINFO
                {
                    cb = Marshal.SizeOf<STARTUPINFO>(),
                    dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW,
                    wShowWindow = 0,
                    hStdInput = nulHandle,
                    hStdOutput = writeHandle,
                    hStdError = errHandle,
                };
                if (!CreateProcessW(dotnetExe, commandLine, IntPtr.Zero, IntPtr.Zero, true, CREATE_NEW_CONSOLE, IntPtr.Zero, null, ref startup, out pi))
                    throw new IOException("CreateProcess failed: " + Marshal.GetLastWin32Error());

                CloseHandle(writeHandle);
                writeHandle = IntPtr.Zero;
                CloseHandle(errHandle);
                errHandle = IntPtr.Zero;
                CloseHandle(nulHandle);
                nulHandle = IntPtr.Zero;

                using var stream = new FileStream(new SafeFileHandle(readHandle, ownsHandle: true), FileAccess.Read);
                readHandle = IntPtr.Zero;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var buffer = new byte[4096];
                while (!stdoutText.ToString().Contains("error TS2322:", StringComparison.Ordinal))
                {
                    var count = stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token).GetAwaiter().GetResult();
                    if (count == 0) break;
                    stdoutText.Append(Encoding.UTF8.GetString(buffer, 0, count));
                }
                ready = stdoutText.ToString().Contains("error TS2322:", StringComparison.Ordinal);
                if (ready)
                {
                    Thread.Sleep(150);
                    FreeConsole();
                    attached = AttachConsole((int)pi.dwProcessId);
                    if (attached)
                    {
                        SetConsoleCtrlHandler(IntPtr.Zero, true);
                        signaled = GenerateConsoleCtrlEvent(CTRL_C_EVENT, 0);
                        exited = WaitForSingleObject(pi.hProcess, 8000) == WAIT_OBJECT_0;
                        if (!exited)
                        {
                            TerminateProcess(pi.hProcess, 124);
                            WaitForSingleObject(pi.hProcess, 2000);
                        }
                        GetExitCodeProcess(pi.hProcess, out exitCode);
                        SetConsoleCtrlHandler(IntPtr.Zero, false);
                        FreeConsole();
                    }
                }
                if (!exited)
                {
                    TerminateProcess(pi.hProcess, 125);
                    WaitForSingleObject(pi.hProcess, 2000);
                    GetExitCodeProcess(pi.hProcess, out exitCode);
                }
                using var drainTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    while (true)
                    {
                        var count = stream.ReadAsync(buffer, 0, buffer.Length, drainTimeout.Token).GetAwaiter().GetResult();
                        if (count == 0) break;
                        stdoutText.Append(Encoding.UTF8.GetString(buffer, 0, count));
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }
            finally
            {
                if (pi.hProcess != IntPtr.Zero)
                {
                    if (WaitForSingleObject(pi.hProcess, 0) != WAIT_OBJECT_0)
                    {
                        TerminateProcess(pi.hProcess, 126);
                        WaitForSingleObject(pi.hProcess, 2000);
                    }
                    CloseHandle(pi.hThread);
                    CloseHandle(pi.hProcess);
                }
                if (writeHandle != IntPtr.Zero) CloseHandle(writeHandle);
                if (errHandle != IntPtr.Zero) CloseHandle(errHandle);
                if (nulHandle != IntPtr.Zero) CloseHandle(nulHandle);
                if (readHandle != IntPtr.Zero) CloseHandle(readHandle);
            }

            if (File.Exists(stderrPath))
            {
                using var errStream = new FileStream(stderrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(errStream, Encoding.UTF8);
                stderrText = reader.ReadToEnd();
            }
            var stdout = stdoutText.ToString();
            var pass = ready && attached && signaled && exited && exitCode == 2 &&
                       stdout.Contains("=== snapshot 1 reason=initial exit=2 diagnostics=1 ===", StringComparison.Ordinal) &&
                       stdout.Contains("=== watch stopped snapshots=1 ===", StringComparison.Ordinal) &&
                       string.IsNullOrWhiteSpace(stderrText);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ready,
                attached,
                signaled,
                exited,
                exitCode,
                stderr = stderrText,
                stdout,
                pass,
            }));
            return pass ? 0 : 3;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, IntPtr lpPipeAttributes, uint nSize);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroupId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public uint dwFlags;
            public ushort wShowWindow;
            public ushort cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public uint dwProcessId;
            public uint dwThreadId;
        }
    }
}
'@
    if ($CtrlCPipeProbe) {
        exit ([TypeScriptCS.WatchSmoke.CtrlCPipeProbe]::Run($ProbeDotnet, $ProbeWatchDll, $ProbeRoot))
    }
    exit ([TypeScriptCS.WatchSmoke.CtrlCPipeProbe]::RunInitialExit($ProbeDotnet, $ProbeWatchDll, $ProbeRoot))
}

. (Join-Path $PSScriptRoot '..\..\eng\process-tree-job.ps1')
$dll = Join-Path $PSScriptRoot 'bin\Release\net11.0\tscs-watch.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw "Build tools/Watch first: missing $dll" }
$root = Join-Path $env:TEMP ('tscs-watch-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$project = Join-Path $root 'project'
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force -Path (Join-Path $project 'src'), $logs | Out-Null
$utf8 = [Text.UTF8Encoding]::new($false)
$nl = [Environment]::NewLine
$script:WatchCleanupFailures = [Collections.Generic.List[string]]::new()
$script:WatchPumpFaultObserver = $null

function Read-SharedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    try {
        $reader = [IO.StreamReader]::new($stream)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Test-FilePattern([string]$Path, [string]$Pattern) {
    return (Read-SharedText $Path) -match $Pattern
}

function Wait-Marker([string]$Path, [string]$Pattern, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $text = Read-SharedText $Path
        if ($text -match $Pattern) { return $text }
        Start-Sleep -Milliseconds 50
    }
    throw "Timed out waiting for '$Pattern' in $Path"
}

function Wait-Pattern([string]$Path, [string]$Pattern, [int]$MinimumCount = 1, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $text = Read-SharedText $Path
        if ([regex]::Matches($text, $Pattern).Count -ge $MinimumCount) { return $text }
        Start-Sleep -Milliseconds 50
    }
    throw "Timed out waiting for $MinimumCount occurrence(s) of '$Pattern' in $Path"
}

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

if (-not ('TypeScriptCS.WatchSmoke.BurstWriter' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Text;

namespace TypeScriptCS.WatchSmoke
{
    public static class BurstWriter
    {
        private static readonly byte[] Payload = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef");

        public static void CreateFiles(string directory, int count, string finalPath, string finalContent)
        {
            Directory.CreateDirectory(directory);
            for (var index = 0; index < count; index++)
            {
                File.WriteAllBytes(Path.Combine(directory, "f" + index.ToString("D5") + ".tmp"), Payload);
            }

            WriteFinal(finalPath, finalContent);
        }

        public static void RewriteFiles(
            string directory,
            int notificationCount,
            int fileCount,
            string finalPath,
            string finalContent)
        {
            Directory.CreateDirectory(directory);
            var streams = new FileStream[fileCount];
            try
            {
                for (var index = 0; index < fileCount; index++)
                {
                    streams[index] = new FileStream(
                        Path.Combine(directory, "live" + index.ToString("D3") + ".tmp"),
                        FileMode.OpenOrCreate,
                        FileAccess.ReadWrite,
                        FileShare.ReadWrite | FileShare.Delete,
                        256,
                        FileOptions.None);
                }

                for (var index = 0; index < notificationCount; index++)
                {
                    var stream = streams[index % fileCount];
                    var length = 8 + (index & 23);
                    stream.Position = 0;
                    stream.Write(Payload, 0, length);
                    stream.SetLength(length);
                    stream.Flush(flushToDisk: false);
                }
            }
            finally
            {
                foreach (var stream in streams)
                {
                    if (stream is not null)
                    {
                        stream.Dispose();
                    }
                }
            }

            WriteFinal(finalPath, finalContent);
        }

        private static void WriteFinal(string path, string content)
        {
            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
'@
}

function Write-SharedUtf8([string]$Path, [string]$Content) {
    $bytes = $utf8.GetBytes($Content)
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::Write, $share)
    try {
        $stream.SetLength(0)
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush($true)
    }
    finally { $stream.Dispose() }
}

function Start-Watch([string]$ProjectPath, [string[]]$WatchArguments, [string]$Name) {
    $outFile = Join-Path $logs ($Name + '.stdout.txt')
    $errFile = Join-Path $logs ($Name + '.stderr.txt')
    $startInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet -ErrorAction Stop).Source)
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @($dll, $ProjectPath) + $WatchArguments) {
        [void]$startInfo.ArgumentList.Add([string]$argument)
    }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        $started = $process.Start()
    }
    catch {
        $process.Dispose()
        throw
    }
    if (-not $started) {
        $process.Dispose()
        throw "Failed to start watch process for '$Name'."
    }
    $job = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($process)
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $outStream = $null
    $errStream = $null
    try {
        $outStream = [IO.FileStream]::new($outFile, [IO.FileMode]::Create, [IO.FileAccess]::Write, $share, 1)
        $errStream = [IO.FileStream]::new($errFile, [IO.FileMode]::Create, [IO.FileAccess]::Write, $share, 1)
        $outputPumps = @(
            $process.StandardOutput.BaseStream.CopyToAsync($outStream)
            $process.StandardError.BaseStream.CopyToAsync($errStream)
        )
    }
    catch {
        [void](Stop-ProcessTreeBounded -Process $process -Job $job -TimeoutMs 5000)
        if ($null -ne $outStream) { $outStream.Dispose() }
        if ($null -ne $errStream) { $errStream.Dispose() }
        $process.Dispose()
        throw
    }
    return [pscustomobject]@{
        Process = $process
        Job = $job
        OutFile = $outFile
        ErrFile = $errFile
        OutputPumps = $outputPumps
        OutputStreams = @($outStream, $errStream)
        CleanedUp = $false
        CleanupFailure = $null
    }
}

function Register-WatchPumpFaultObserver([System.Threading.Tasks.Task]$Pump) {
    if ($null -eq $Pump) { return }

    $isCompleted = $Pump.IsCompleted
    if ($isCompleted) {
        if ($Pump.IsFaulted) {
            $null = $Pump.Exception
        }
        return
    }

    if ($null -eq $script:WatchPumpFaultObserver) {
        # Mirrors Harness/Conformance ObserveFault without invoking a PowerShell
        # runspace callback from a thread-pool continuation.
        $exceptionGetter = [System.Threading.Tasks.Task].GetProperty('Exception').GetMethod
        $script:WatchPumpFaultObserver = [System.Delegate]::CreateDelegate(
            [System.Func[System.Threading.Tasks.Task, System.AggregateException]],
            $exceptionGetter)
    }

    [void]$Pump.ContinueWith(
        $script:WatchPumpFaultObserver,
        [System.Threading.CancellationToken]::None,
        [System.Threading.Tasks.TaskContinuationOptions]::OnlyOnFaulted -bor
            [System.Threading.Tasks.TaskContinuationOptions]::ExecuteSynchronously,
        [System.Threading.Tasks.TaskScheduler]::Default)
}

function Wait-WatchPipeInitialSnapshot($Process, [int]$TimeoutMs = 10000) {
    $lines = [Collections.Generic.List[string]]::new()
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    $pendingRead = $Process.StandardOutput.ReadLineAsync()
    try {
        while ($true) {
            $remainingMs = ($deadline - [DateTime]::UtcNow).TotalMilliseconds
            if ($remainingMs -le 0) {
                throw "broken-pipe initial snapshot not observed within $TimeoutMs ms."
            }

            $waitMs = [int][Math]::Min(50, [Math]::Ceiling($remainingMs))
            $completed = $false
            try {
                $completed = $pendingRead.Wait($waitMs)
            }
            catch {
                if ($null -ne $pendingRead.Exception) {
                    throw "broken-pipe stdout read failed: $($pendingRead.Exception.GetBaseException().Message)"
                }
                throw
            }
            if (-not $completed) { continue }

            $line = $pendingRead.GetAwaiter().GetResult()
            $pendingRead = $null
            if ($null -eq $line) {
                throw 'broken-pipe stdout reached EOF before the initial snapshot.'
            }
            $lines.Add($line)
            if (($lines -join [Environment]::NewLine) -match '=== snapshot 1 reason=initial') {
                return @($lines)
            }
            $pendingRead = $Process.StandardOutput.ReadLineAsync()
        }
    }
    finally {
        if ($null -ne $pendingRead) {
            try { Register-WatchPumpFaultObserver $pendingRead } catch { }
        }
    }
}

function Wait-WatchOutput($Watch, [int]$TimeoutMs = 5000) {
    if ($null -eq $Watch -or $null -eq $Watch.OutputPumps) { return }
    $deadline = [DateTime]::UtcNow.AddMilliseconds($TimeoutMs)
    $pumps = @($Watch.OutputPumps)
    $streams = if ($null -ne $Watch.OutputStreams) { @($Watch.OutputStreams) } else { @() }
    $Watch.OutputPumps = $null
    $Watch.OutputStreams = $null

    $failures = [Collections.Generic.List[string]]::new()
    try {
        for ($index = 0; $index -lt $pumps.Count; $index++) {
            $pump = $pumps[$index]
            if ($null -eq $pump) { continue }

            $isCompleted = $pump.IsCompleted
            if ($isCompleted) {
                if ($pump.IsFaulted) {
                    $fault = $pump.Exception.GetBaseException()
                    $null = $pump.Exception
                    $failures.Add("Watch output pump $index faulted: $($fault.Message)")
                }
                elseif ($pump.IsCanceled) {
                    $failures.Add("Watch output pump $index was canceled.")
                }
                continue
            }

            $remainingMs = ($deadline - [DateTime]::UtcNow).TotalMilliseconds
            if ($remainingMs -le 0) {
                $failures.Add("Watch output pump $index did not drain within the shared $TimeoutMs ms deadline.")
                continue
            }

            $waitMs = [int][Math]::Ceiling($remainingMs)
            $completed = $false
            try {
                $completed = $pump.Wait($waitMs)
            }
            catch {
                if ($pump.IsFaulted) {
                    $fault = $pump.Exception.GetBaseException()
                    $null = $pump.Exception
                    $failures.Add("Watch output pump $index faulted: $($fault.Message)")
                }
                elseif ($pump.IsCanceled) {
                    $failures.Add("Watch output pump $index was canceled.")
                }
                else {
                    $failures.Add("Watch output pump $index failed: $($_.Exception.GetBaseException().Message)")
                }
                continue
            }

            if (-not $completed) {
                $failures.Add("Watch output pump $index did not drain within the shared $TimeoutMs ms deadline.")
                continue
            }
            if ($pump.IsFaulted) {
                $fault = $pump.Exception.GetBaseException()
                $null = $pump.Exception
                $failures.Add("Watch output pump $index faulted: $($fault.Message)")
            }
            elseif ($pump.IsCanceled) {
                $failures.Add("Watch output pump $index was canceled.")
            }
        }
    }
    finally {
        for ($streamIndex = 0; $streamIndex -lt $streams.Count; $streamIndex++) {
            $stream = $streams[$streamIndex]
            if ($null -eq $stream) { continue }
            try {
                $stream.Flush()
            }
            catch {
                $failures.Add("Watch output stream $streamIndex flush failed: $($_.Exception.GetBaseException().Message)")
            }
            try {
                $stream.Dispose()
            }
            catch {
                $failures.Add("Watch output stream $streamIndex dispose failed: $($_.Exception.GetBaseException().Message)")
            }
        }
        if ($null -ne $Watch.Process) {
            try {
                $Watch.Process.StandardOutput.Dispose()
            }
            catch {
                $failures.Add("Watch standard output dispose failed: $($_.Exception.GetBaseException().Message)")
            }
            try {
                $Watch.Process.StandardError.Dispose()
            }
            catch {
                $failures.Add("Watch standard error dispose failed: $($_.Exception.GetBaseException().Message)")
            }
        }
        foreach ($pump in $pumps) {
            if ($null -ne $pump) {
                try { Register-WatchPumpFaultObserver $pump } catch {
                    $failures.Add("Watch output pump fault observation failed: $($_.Exception.GetBaseException().Message)")
                }
            }
        }
    }

    if ($failures.Count -gt 0) {
        throw ($failures -join ' ')
    }
}

function Stop-Watch($Watch) {
    if ($null -eq $Watch) { return }
    if ($Watch.CleanedUp) { return }
    $Watch.CleanedUp = $true

    $failures = [Collections.Generic.List[string]]::new()
    try {
        try {
            $stopped = Stop-ProcessTreeBounded -Process $Watch.Process -Job $Watch.Job -TimeoutMs 5000
            if (-not $stopped) {
                $failures.Add('process-tree stop did not confirm exit within 5000 ms')
            }
        }
        catch {
            $failures.Add("process-tree stop failed: $($_.Exception.GetBaseException().Message)")
        }
        finally {
            if ($null -ne $Watch.Job) {
                try { $Watch.Job.Dispose() } catch {
                    $failures.Add("job dispose failed: $($_.Exception.GetBaseException().Message)")
                }
            }
            $Watch.Job = $null
        }

        try {
            Wait-WatchOutput $Watch -TimeoutMs 5000
        }
        catch {
            $failures.Add($_.Exception.GetBaseException().Message)
        }
    }
    finally {
        if ($null -ne $Watch.Process) {
            try { $Watch.Process.Dispose() } catch {
                $failures.Add("process dispose failed: $($_.Exception.GetBaseException().Message)")
            }
        }
    }

    if ($failures.Count -gt 0) {
        $message = "watch cleanup failed: $($failures -join '; ')"
        $Watch.CleanupFailure = $message
        if ($null -eq $script:WatchCleanupFailures) {
            $script:WatchCleanupFailures = [Collections.Generic.List[string]]::new()
        }
        $script:WatchCleanupFailures.Add($message)
        Write-Warning -Message $message -WarningAction Continue
    }
}

function Wait-WatchExit($Watch, [int]$TimeoutMs = 15000) {
    if ($null -eq $Watch -or $null -eq $Watch.Process) {
        throw 'watch process is not available.'
    }

    try {
        if (-not $Watch.Process.WaitForExit($TimeoutMs)) {
            throw "watch process did not exit within $TimeoutMs ms"
        }
        Wait-WatchOutput $Watch
    }
    catch {
        $failure = $_
        try {
            try {
                $stopped = Stop-ProcessTreeBounded -Process $Watch.Process -Job $Watch.Job -TimeoutMs 5000
                if (-not $stopped) {
                    Write-Warning -Message 'watch cleanup after failure did not confirm process-tree exit within 5000 ms' -WarningAction Continue
                }
            }
            catch {
                Write-Warning -Message "watch cleanup after failure could not stop process tree: $($_.Exception.GetBaseException().Message)" -WarningAction Continue
            }
            finally {
                if ($null -ne $Watch.Job) {
                    try { $Watch.Job.Dispose() } catch {
                        Write-Warning -Message "watch cleanup after failure could not dispose job: $($_.Exception.GetBaseException().Message)" -WarningAction Continue
                    }
                }
                $Watch.Job = $null
            }

            try {
                Wait-WatchOutput $Watch -TimeoutMs 5000
            }
            catch {
                Write-Warning -Message "watch cleanup after failure could not drain output: $($_.Exception.GetBaseException().Message)" -WarningAction Continue
            }
        }
        finally {
            try {
                $Watch.Process.Dispose()
            }
            catch {
                Write-Warning -Message "watch cleanup after failure could not dispose process: $($_.Exception.GetBaseException().Message)" -WarningAction Continue
            }
            $Watch.CleanedUp = $true
        }
        throw $failure
    }
}

function Assert-NoStderr($Watch) {
    $stderr = [IO.File]::ReadAllText($Watch.ErrFile)
    if ($stderr.Trim().Length -ne 0) {
        throw "unexpected watch stderr: $stderr"
    }
}

try {
    # Core source/config lifecycle: modify, fix, create, delete, rename, config.
    [IO.File]::WriteAllText((Join-Path $project 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $a = Join-Path $project 'src\a.ts'
    [IO.File]::WriteAllText($a, 'export const x: number = 1;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $project 'src\loose.ts'), 'export function f(x) { return x; }' + $nl, $utf8)

    $mainWatch = $null
    try {
        $mainWatch = Start-Watch $project @('--idle-exit-ms', '450', '--debounce-ms', '80') 'main'
        $null = Wait-Marker $mainWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText($a, 'export const x: number = "bad";' + $nl, $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        [IO.File]::WriteAllText($a, 'export const x: number = 2;' + $nl, $utf8)
        $null = Wait-Pattern $mainWatch.OutFile 'exit=0 diagnostics=0 ===' 2
        $newFile = Join-Path $project 'src\newfile.ts'
        [IO.File]::WriteAllText($newFile, 'export const y: string = 1;' + $nl, $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/newfile\.ts\(1,14\): error TS2322:'
        [IO.File]::Delete($newFile)
        $null = Wait-Pattern $mainWatch.OutFile 'exit=0 diagnostics=0 ===' 3
        $beforeRename = [regex]::Matches((Read-SharedText $mainWatch.OutFile), '=== snapshot (\d+) reason=').Count
        [IO.File]::Move($a, (Join-Path $project 'src\b.ts'))
        $null = Wait-Pattern $mainWatch.OutFile '=== snapshot (\d+) reason=' ($beforeRename + 1)
        [IO.File]::WriteAllText((Join-Path $project 'tsconfig.json'), '{"compilerOptions":{"strict":true,"noEmit":true},"include":["src"]}', $utf8)
        $null = Wait-Marker $mainWatch.OutFile 'src/loose\.ts\(1,19\): error TS7006:'
        Wait-WatchExit $mainWatch 15000
        $stdout = [IO.File]::ReadAllText($mainWatch.OutFile)
        Assert-NoStderr $mainWatch
        Assert-True ($mainWatch.Process.ExitCode -eq 2) "main watch exit code $($mainWatch.Process.ExitCode)"
        Assert-True ($stdout -match '=== watch stopped snapshots=(\d+) ===') 'missing watch stopped marker'
        Assert-True ($stdout -match "src/a\.ts\(1,14\): error TS2322: Type 'string' is not assignable to type 'number'") 'missing initial error diagnostic'
        Assert-True ($stdout -match 'src/loose\.ts\(1,19\): error TS7006:') 'missing config-triggered strict diagnostic'
    }
    finally {
        Stop-Watch $mainWatch
        if ($null -ne $mainWatch) { $mainWatch.Process.Dispose() }
    }

    # --idle-exit-ms 0 disables idle exit.
    $idleZeroWatch = $null
    try {
        $idleZeroWatch = Start-Watch $project @('--idle-exit-ms', '0', '--debounce-ms', '30') 'idle-zero'
        $null = Wait-Marker $idleZeroWatch.OutFile '=== snapshot 1 reason=initial' 5000
        Start-Sleep -Milliseconds 350
        Assert-True (-not $idleZeroWatch.Process.HasExited) 'idle-exit-ms 0 exited unexpectedly'
    }
    finally {
        Stop-Watch $idleZeroWatch
        if ($null -ne $idleZeroWatch) { $idleZeroWatch.Process.Dispose() }
    }

    # --events 0 compiles once and exits; --events 2 counts change-triggered rebuilds.
    $eventsZeroWatch = $null
    try {
        $eventsZeroWatch = Start-Watch $project @('--events', '0') 'events-zero'
        Wait-WatchExit $eventsZeroWatch 10000
        Assert-NoStderr $eventsZeroWatch
        Assert-True ($eventsZeroWatch.Process.ExitCode -eq 2) "events-0 watch exit code $($eventsZeroWatch.Process.ExitCode)"
        $eventsZeroStdout = [IO.File]::ReadAllText($eventsZeroWatch.OutFile)
        Assert-True ($eventsZeroStdout -match '=== snapshot 1 reason=initial exit=2') 'events-0 did not stop after the initial snapshot'
        Assert-True ($eventsZeroStdout -match '=== watch stopped snapshots=1 ===') 'events-0 stopped marker mismatch'
    }
    finally {
        Stop-Watch $eventsZeroWatch
        if ($null -ne $eventsZeroWatch) { $eventsZeroWatch.Process.Dispose() }
    }

    $eventsProject = Join-Path $root 'events'
    New-Item -ItemType Directory -Force -Path (Join-Path $eventsProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $eventsProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $eventsSource = Join-Path $eventsProject 'src\a.ts'
    [IO.File]::WriteAllText($eventsSource, 'export const x: number = 1;' + $nl, $utf8)
    $eventsTwoWatch = $null
    try {
        $eventsTwoWatch = Start-Watch $eventsProject @('--events', '2', '--debounce-ms', '100') 'events-two'
        $null = Wait-Marker $eventsTwoWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText($eventsSource, 'export const x: number = "bad";' + $nl, $utf8)
        $null = Wait-Marker $eventsTwoWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        Start-Sleep -Milliseconds 250
        [IO.File]::WriteAllText($eventsSource, 'export const x: number = 2;' + $nl, $utf8)
        $null = Wait-Marker $eventsTwoWatch.OutFile '=== snapshot 3 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $eventsTwoWatch 15000
        Assert-NoStderr $eventsTwoWatch
        Assert-True ($eventsTwoWatch.Process.ExitCode -eq 0) "events-2 watch exit code $($eventsTwoWatch.Process.ExitCode)"
        $eventsTwoStdout = [IO.File]::ReadAllText($eventsTwoWatch.OutFile)
        Assert-True ([regex]::Matches($eventsTwoStdout, '=== snapshot \d+ reason=').Count -eq 3) 'events-2 did not stop after exactly two change rebuilds'
        Assert-True ($eventsTwoStdout -match '=== watch stopped snapshots=3 ===') 'events-2 stopped marker mismatch'
    }
    finally {
        Stop-Watch $eventsTwoWatch
        if ($null -ne $eventsTwoWatch) { $eventsTwoWatch.Process.Dispose() }
    }

    # Resolved dependency outside the project directory: modify, fix, delete/recreate the
    # unique file, then delete/recreate its directory. Every transition must auto-refresh.
    $externalBase = Join-Path $root 'external'
    $externalProject = Join-Path $externalBase 'project'
    $externalShared = Join-Path $externalBase 'shared'
    New-Item -ItemType Directory -Force -Path (Join-Path $externalProject 'src'), $externalShared | Out-Null
    [IO.File]::WriteAllText((Join-Path $externalProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":false,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $externalProject 'src\main.ts'), 'import { outside } from "../../shared/outside";' + $nl + 'export const mainValue: number = outside;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $externalShared 'outside.ts'), 'export const outside: number = 1;' + $nl, $utf8)

    $externalWatch = $null
    try {
        $externalWatch = Start-Watch $externalProject @('--events', '6', '--debounce-ms', '60') 'external'
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::WriteAllText((Join-Path $externalShared 'outside.ts'), 'export const outside: string = "bad";' + $nl, $utf8)
        $null = Wait-Marker $externalWatch.OutFile 'src/main\.ts\(2,14\): error TS2322:'
        $externalDep = Join-Path $externalShared 'outside.ts'
        [IO.File]::WriteAllText($externalDep, 'export const outside: number = 1;' + $nl, $utf8)
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 3 reason=change exit=0 diagnostics=0 ==='
        [IO.File]::Delete($externalDep)
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 4 reason=change exit=2 diagnostics=1 ==='
        $null = Wait-Marker $externalWatch.OutFile 'src/main\.ts\(1,25\): error TS2307:'
        [IO.File]::WriteAllText($externalDep, 'export const outside: number = 2;' + $nl, $utf8)
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 5 reason=change exit=0 diagnostics=0 ==='
        Remove-Item -LiteralPath $externalShared -Recurse -Force
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 6 reason=change exit=2 diagnostics=1 ==='
        $null = Wait-Marker $externalWatch.OutFile 'src/main\.ts\(1,25\): error TS2307:'
        New-Item -ItemType Directory -Force -Path $externalShared | Out-Null
        [IO.File]::WriteAllText($externalDep, 'export const outside: number = 3;' + $nl, $utf8)
        $null = Wait-Marker $externalWatch.OutFile '=== snapshot 7 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $externalWatch 15000
        Assert-NoStderr $externalWatch
        Assert-True ($externalWatch.Process.ExitCode -eq 0) "external watch exit code $($externalWatch.Process.ExitCode)"
        $externalStdout = [IO.File]::ReadAllText($externalWatch.OutFile)
        Assert-True ($externalStdout -match 'src/main\.ts\(2,14\): error TS2322:') 'missing external dependency diagnostic'
        Assert-True ($externalStdout -match 'src/main\.ts\(1,25\): error TS2307:') 'missing external deletion diagnostic'
        Assert-True ($externalStdout -match '=== watch stopped snapshots=7 ===') 'external watch stopped marker mismatch'
    }
    finally {
        Stop-Watch $externalWatch
        if ($null -ne $externalWatch) { $externalWatch.Process.Dispose() }
    }

    # Initially missing external candidates must become visible without in-project edits:
    # relative import, tsconfig extends, and a bare package in an ancestor node_modules.
    $missingBase = Join-Path $root 'missing-candidates'
    New-Item -ItemType Directory -Force -Path $missingBase | Out-Null

    $missingImportProject = Join-Path $missingBase 'import-project'
    New-Item -ItemType Directory -Force -Path (Join-Path $missingImportProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $missingImportProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":true,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $missingImportProject 'src\main.ts'), 'import { outside } from "../../shared/outside";' + $nl + 'export const v: number = outside;' + $nl, $utf8)
    $missingImportWatch = $null
    try {
        $missingImportWatch = Start-Watch $missingImportProject @('--events', '1', '--debounce-ms', '50') 'missing-import'
        $null = Wait-Marker $missingImportWatch.OutFile '=== snapshot 1 reason=initial exit=2 diagnostics=1 ==='
        $null = Wait-Marker $missingImportWatch.OutFile 'error TS2307:'
        $missingShared = Join-Path $missingBase 'shared'
        New-Item -ItemType Directory -Force -Path $missingShared | Out-Null
        [IO.File]::WriteAllText((Join-Path $missingShared 'outside.ts'), 'export const outside: number = 1;' + $nl, $utf8)
        $null = Wait-Marker $missingImportWatch.OutFile '=== snapshot 2 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $missingImportWatch 15000
        Assert-NoStderr $missingImportWatch
        Assert-True ($missingImportWatch.Process.ExitCode -eq 0) "missing-import watch exit code $($missingImportWatch.Process.ExitCode)"
    }
    finally {
        Stop-Watch $missingImportWatch
        if ($null -ne $missingImportWatch) { $missingImportWatch.Process.Dispose() }
    }

    $missingExtendsProject = Join-Path $missingBase 'extends-project'
    New-Item -ItemType Directory -Force -Path (Join-Path $missingExtendsProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $missingExtendsProject 'tsconfig.json'), '{"extends":"../cfg/missing.json","compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $missingExtendsProject 'src\main.ts'), 'export const v: number = 1;' + $nl, $utf8)
    $missingExtendsWatch = $null
    try {
        $missingExtendsWatch = Start-Watch $missingExtendsProject @('--events', '1', '--debounce-ms', '50') 'missing-extends'
        $null = Wait-Marker $missingExtendsWatch.OutFile '=== snapshot 1 reason=initial exit=2 diagnostics=1 ==='
        $null = Wait-Marker $missingExtendsWatch.OutFile 'TS5083:'
        $missingConfigDir = Join-Path $missingBase 'cfg'
        New-Item -ItemType Directory -Force -Path $missingConfigDir | Out-Null
        [IO.File]::WriteAllText((Join-Path $missingConfigDir 'missing.json'), '{"compilerOptions":{"strict":false}}' + $nl, $utf8)
        $null = Wait-Marker $missingExtendsWatch.OutFile '=== snapshot 2 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $missingExtendsWatch 15000
        Assert-NoStderr $missingExtendsWatch
        Assert-True ($missingExtendsWatch.Process.ExitCode -eq 0) "missing-extends watch exit code $($missingExtendsWatch.Process.ExitCode)"
    }
    finally {
        Stop-Watch $missingExtendsWatch
        if ($null -ne $missingExtendsWatch) { $missingExtendsWatch.Process.Dispose() }
    }

    $missingPackageProject = Join-Path $missingBase 'package-project'
    New-Item -ItemType Directory -Force -Path (Join-Path $missingPackageProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $missingPackageProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":true,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $missingPackageProject 'src\main.ts'), 'import { x } from "missing-pkg";' + $nl + 'export const v: number = x;' + $nl, $utf8)
    $missingPackageWatch = $null
    try {
        $missingPackageWatch = Start-Watch $missingPackageProject @('--events', '1', '--debounce-ms', '50') 'missing-package'
        $null = Wait-Marker $missingPackageWatch.OutFile '=== snapshot 1 reason=initial exit=2 diagnostics=1 ==='
        $null = Wait-Marker $missingPackageWatch.OutFile 'error TS2307:'
        $missingPackageDir = Join-Path $missingBase 'node_modules\missing-pkg'
        New-Item -ItemType Directory -Force -Path $missingPackageDir | Out-Null
        [IO.File]::WriteAllText((Join-Path $missingPackageDir 'package.json'), '{"name":"missing-pkg","version":"1.0.0","types":"index.ts","main":"index.ts"}' + $nl, $utf8)
        [IO.File]::WriteAllText((Join-Path $missingPackageDir 'index.ts'), 'export const x: number = 1;' + $nl, $utf8)
        $null = Wait-Marker $missingPackageWatch.OutFile '=== snapshot 2 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $missingPackageWatch 15000
        Assert-NoStderr $missingPackageWatch
        Assert-True ($missingPackageWatch.Process.ExitCode -eq 0) "missing-package watch exit code $($missingPackageWatch.Process.ExitCode)"
    }
    finally {
        Stop-Watch $missingPackageWatch
        if ($null -ne $missingPackageWatch) { $missingPackageWatch.Process.Dispose() }
    }

    # Projects near %TEMP% / drive / deep roots must still watch external shared dependencies
    # outside the project's parent chain, both delete -> recreate and initial missing -> create.
    $scopeBase = Join-Path $root 'scope-boundary'
    $scopeProject = Join-Path $scopeBase 'project'
    $scopeMissingProject = Join-Path $scopeBase 'missing-project'
    New-Item -ItemType Directory -Force -Path (Join-Path $scopeProject 'src'), (Join-Path $scopeMissingProject 'src') | Out-Null
    $outsideLeaf = 'tscs-watch-outside-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $outsideDir = Join-Path $env:TEMP $outsideLeaf
    $missingOutsideLeaf = 'tscs-watch-missing-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    $missingOutsideDir = Join-Path $env:TEMP $missingOutsideLeaf
    New-Item -ItemType Directory -Force -Path $outsideDir | Out-Null
    [IO.File]::WriteAllText((Join-Path $outsideDir 'outside.ts'), 'export const outside: number = 1;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $scopeProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":true,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $scopeProject 'src\main.ts'), 'import { outside } from "../../../../' + $outsideLeaf + '/outside";' + $nl + 'export const v: number = outside;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $scopeMissingProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":true,"noEmit":true},"include":["src"]}', $utf8)
    [IO.File]::WriteAllText((Join-Path $scopeMissingProject 'src\main.ts'), 'import { outside } from "../../../../' + $missingOutsideLeaf + '/outside";' + $nl + 'export const v: number = outside;' + $nl, $utf8)
    $scopeWatch = $null
    $scopeMissingWatch = $null
    try {
        $scopeWatch = Start-Watch $scopeProject @('--events', '2', '--debounce-ms', '50') 'scope-outside-recreate'
        $null = Wait-Marker $scopeWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [IO.File]::Delete((Join-Path $outsideDir 'outside.ts'))
        $null = Wait-Marker $scopeWatch.OutFile '=== snapshot 2 reason=change exit=2 diagnostics=1 ==='
        $null = Wait-Marker $scopeWatch.OutFile 'error TS2307:'
        [IO.File]::WriteAllText((Join-Path $outsideDir 'outside.ts'), 'export const outside: number = 2;' + $nl, $utf8)
        $null = Wait-Marker $scopeWatch.OutFile '=== snapshot 3 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $scopeWatch 15000
        Assert-NoStderr $scopeWatch
        Assert-True ($scopeWatch.Process.ExitCode -eq 0) "scope-outside-recreate exit $($scopeWatch.Process.ExitCode)"

        $scopeMissingWatch = Start-Watch $scopeMissingProject @('--events', '1', '--debounce-ms', '50') 'scope-outside-missing'
        $null = Wait-Marker $scopeMissingWatch.OutFile '=== snapshot 1 reason=initial exit=2 diagnostics=1 ==='
        $null = Wait-Marker $scopeMissingWatch.OutFile 'error TS2307:'
        New-Item -ItemType Directory -Force -Path $missingOutsideDir | Out-Null
        Start-Sleep -Milliseconds 20
        [IO.File]::WriteAllText((Join-Path $missingOutsideDir 'outside.ts'), 'export const outside: number = 3;' + $nl, $utf8)
        $null = Wait-Marker $scopeMissingWatch.OutFile '=== snapshot 2 reason=change exit=0 diagnostics=0 ===' 20000
        Wait-WatchExit $scopeMissingWatch 15000
        Assert-NoStderr $scopeMissingWatch
        Assert-True ($scopeMissingWatch.Process.ExitCode -eq 0) "scope-outside-missing exit $($scopeMissingWatch.Process.ExitCode)"
    }
    finally {
        Stop-Watch $scopeMissingWatch
        if ($null -ne $scopeMissingWatch) { $scopeMissingWatch.Process.Dispose() }
        Stop-Watch $scopeWatch
        if ($null -ne $scopeWatch) { $scopeWatch.Process.Dispose() }
        Remove-Item -LiteralPath $outsideDir -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $missingOutsideDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    # Broken stdout must terminate with exit 1 and a stderr report rather than retrying output.
    $pipeProject = Join-Path $root 'broken-pipe'
    New-Item -ItemType Directory -Force -Path (Join-Path $pipeProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $pipeProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $pipeSource = Join-Path $pipeProject 'src\a.ts'
    [IO.File]::WriteAllText($pipeSource, 'export const x: number = 1;' + $nl, $utf8)
    $pipePsi = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    foreach ($argument in @($dll, $pipeProject, '--events', '1', '--debounce-ms', '50')) {
        [void]$pipePsi.ArgumentList.Add($argument)
    }
    $pipePsi.UseShellExecute = $false
    $pipePsi.CreateNoWindow = $true
    $pipePsi.RedirectStandardOutput = $true
    $pipePsi.RedirectStandardError = $true
    $pipeProcess = [Diagnostics.Process]::Start($pipePsi)
    $pipeJob = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($pipeProcess)
    $pipeStderrTask = $pipeProcess.StandardError.ReadToEndAsync()
    $pipeWatch = [pscustomobject]@{
        Process = $pipeProcess
        Job = $pipeJob
        OutFile = ''
        ErrFile = ''
        OutputPumps = @($pipeStderrTask)
        OutputStreams = @()
        CleanedUp = $false
        CleanupFailure = $null
    }
    try {
        $pipeLines = @(Wait-WatchPipeInitialSnapshot -Process $pipeProcess -TimeoutMs 10000)
        Assert-True (($pipeLines -join [Environment]::NewLine) -match '=== snapshot 1 reason=initial') 'broken-pipe initial snapshot not observed'
        $pipeProcess.StandardOutput.Dispose()
        Start-Sleep -Milliseconds 100
        [IO.File]::WriteAllText($pipeSource, 'export const x: number = "bad";' + $nl, $utf8)
        Assert-True ($pipeProcess.WaitForExit(5000)) 'broken-pipe watch did not exit within 5s'
        Assert-True ($pipeStderrTask.Wait(5000)) 'broken-pipe stderr drain did not complete within 5s'
        $pipeStderr = $pipeStderrTask.GetAwaiter().GetResult()
        Assert-True ($pipeProcess.ExitCode -eq 1) "broken-pipe watch exit code $($pipeProcess.ExitCode)"
        Assert-True ($pipeStderr -match 'tscs-watch:') "broken-pipe stderr missing report: $pipeStderr"
    }
    finally {
        Stop-Watch $pipeWatch
    }

    # Ctrl+C during refresh with a broken stdout pipe must still return 1 through the controlled
    # OCE/error path (no CLR stack trace, no retry loop, no stopped marker to the dead pipe).
    if ([OperatingSystem]::IsWindows()) {
        $ctrlCRoot = Join-Path $root 'ctrlc-broken-pipe'
        New-Item -ItemType Directory -Force -Path $ctrlCRoot | Out-Null
        $ctrlCHelperPath = (Get-Process -Id $PID).Path
        if ([string]::IsNullOrWhiteSpace($ctrlCHelperPath)) {
            $ctrlCHelperPath = Join-Path $PSHOME 'pwsh.exe'
        }
        $ctrlCPsi = [Diagnostics.ProcessStartInfo]::new($ctrlCHelperPath)
        foreach ($argument in @(
            '-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath,
            '-CtrlCPipeProbe', '-ProbeDotnet', (Get-Command dotnet).Source,
            '-ProbeWatchDll', $dll, '-ProbeRoot', $ctrlCRoot)) {
            [void]$ctrlCPsi.ArgumentList.Add([string]$argument)
        }
        $ctrlCPsi.UseShellExecute = $false
        $ctrlCPsi.CreateNoWindow = $true
        $ctrlCPsi.RedirectStandardOutput = $true
        $ctrlCPsi.RedirectStandardError = $true
        $ctrlCHelper = [Diagnostics.Process]::Start($ctrlCPsi)
        $ctrlCJob = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($ctrlCHelper)
        try {
            $ctrlCOutTask = $ctrlCHelper.StandardOutput.ReadToEndAsync()
            $ctrlCErrTask = $ctrlCHelper.StandardError.ReadToEndAsync()
            Assert-True ($ctrlCHelper.WaitForExit(30000)) 'ctrl-c broken-pipe helper did not exit within 30s'
            $ctrlCOut = $ctrlCOutTask.GetAwaiter().GetResult()
            $ctrlCErr = $ctrlCErrTask.GetAwaiter().GetResult()
            Assert-True ($ctrlCHelper.ExitCode -eq 0) "ctrl-c broken-pipe helper exit $($ctrlCHelper.ExitCode): stdout=$ctrlCOut stderr=$ctrlCErr"
            $ctrlCResult = $ctrlCOut | ConvertFrom-Json
            Assert-True ($ctrlCResult.ready -eq $true) "ctrl-c pipe initial snapshot missing: $ctrlCOut"
            Assert-True ($ctrlCResult.attached -eq $true) "ctrl-c helper could not attach to watch console: $ctrlCOut"
            Assert-True ($ctrlCResult.signaled -eq $true) "ctrl-c helper could not signal watch console: $ctrlCOut"
            Assert-True ($ctrlCResult.exited -eq $true) "ctrl-c broken-pipe watch did not exit: $ctrlCOut"
            Assert-True ($ctrlCResult.exitCode -eq 1) "ctrl-c broken-pipe exit code $($ctrlCResult.exitCode): $ctrlCOut"
            Assert-True ($ctrlCResult.stderr -match 'tscs-watch:') "ctrl-c broken-pipe stderr missing report: $($ctrlCResult.stderr)"
            Assert-True ($ctrlCResult.stderr -notmatch 'Unhandled exception') "ctrl-c broken-pipe leaked a CLR exception: $($ctrlCResult.stderr)"
            Assert-True ($ctrlCResult.stdout -notmatch '=== watch stopped') "ctrl-c broken-pipe unexpectedly wrote a stopped marker: $($ctrlCResult.stdout)"
            Assert-True ($ctrlCResult.pass -eq $true) "ctrl-c broken-pipe probe failed: $ctrlCOut"
        }
        finally {
            [void](Stop-ProcessTreeBounded -Process $ctrlCHelper -Job $ctrlCJob -TimeoutMs 5000)
            $ctrlCJob = $null
            $ctrlCHelper.Dispose()
        }

        # Ctrl+C after an initial failing snapshot must return that snapshot's exit code (2),
        # not the pre-loop steadyExitCode default (0).
        $ctrlCInitialRoot = Join-Path $root 'ctrlc-initial-exit'
        New-Item -ItemType Directory -Force -Path $ctrlCInitialRoot | Out-Null
        $ctrlCInitialPsi = [Diagnostics.ProcessStartInfo]::new($ctrlCHelperPath)
        foreach ($argument in @(
            '-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath,
            '-CtrlCInitialExitProbe', '-ProbeDotnet', (Get-Command dotnet).Source,
            '-ProbeWatchDll', $dll, '-ProbeRoot', $ctrlCInitialRoot)) {
            [void]$ctrlCInitialPsi.ArgumentList.Add([string]$argument)
        }
        $ctrlCInitialPsi.UseShellExecute = $false
        $ctrlCInitialPsi.CreateNoWindow = $true
        $ctrlCInitialPsi.RedirectStandardOutput = $true
        $ctrlCInitialPsi.RedirectStandardError = $true
        $ctrlCInitialHelper = [Diagnostics.Process]::Start($ctrlCInitialPsi)
        $ctrlCInitialJob = [TypeScriptCS.Eng.ProcessTreeJob]::TryAttach($ctrlCInitialHelper)
        try {
            $ctrlCInitialOutTask = $ctrlCInitialHelper.StandardOutput.ReadToEndAsync()
            $ctrlCInitialErrTask = $ctrlCInitialHelper.StandardError.ReadToEndAsync()
            Assert-True ($ctrlCInitialHelper.WaitForExit(30000)) 'ctrl-c initial-exit helper did not exit within 30s'
            $ctrlCInitialOut = $ctrlCInitialOutTask.GetAwaiter().GetResult()
            $ctrlCInitialErr = $ctrlCInitialErrTask.GetAwaiter().GetResult()
            Assert-True ($ctrlCInitialHelper.ExitCode -eq 0) "ctrl-c initial-exit helper exit $($ctrlCInitialHelper.ExitCode): stdout=$ctrlCInitialOut stderr=$ctrlCInitialErr"
            $ctrlCInitialResult = $ctrlCInitialOut | ConvertFrom-Json
            Assert-True ($ctrlCInitialResult.ready -eq $true) "ctrl-c initial-error snapshot missing: $ctrlCInitialOut"
            Assert-True ($ctrlCInitialResult.attached -eq $true) "ctrl-c initial-exit helper could not attach: $ctrlCInitialOut"
            Assert-True ($ctrlCInitialResult.signaled -eq $true) "ctrl-c initial-exit helper could not signal: $ctrlCInitialOut"
            Assert-True ($ctrlCInitialResult.exited -eq $true) "ctrl-c initial-exit watch did not exit: $ctrlCInitialOut"
            Assert-True ($ctrlCInitialResult.exitCode -eq 2) "ctrl-c initial-exit watch return code $($ctrlCInitialResult.exitCode): $ctrlCInitialOut"
            Assert-True ($ctrlCInitialResult.stdout -match '=== watch stopped snapshots=1 ===') "ctrl-c initial-exit stopped marker mismatch: $($ctrlCInitialResult.stdout)"
            Assert-True ([string]::IsNullOrWhiteSpace($ctrlCInitialResult.stderr)) "ctrl-c initial-exit unexpected stderr: $($ctrlCInitialResult.stderr)"
            Assert-True ($ctrlCInitialResult.pass -eq $true) "ctrl-c initial-exit probe failed: $ctrlCInitialOut"
        }
        finally {
            [void](Stop-ProcessTreeBounded -Process $ctrlCInitialHelper -Job $ctrlCInitialJob -TimeoutMs 5000)
            $ctrlCInitialJob = $null
            $ctrlCInitialHelper.Dispose()
        }
    }
    else {
        Write-Output 'WATCH_CTRLC_PIPE_SKIP non-windows'
    }

    # Negative package probes watch bounded external ancestors, but unrelated siblings in the
    # project parent / scope root must not trigger rebuilds.
    $noiseBase = Join-Path $root 'ancestor-noise'
    $noiseProject = Join-Path $noiseBase 'project'
    New-Item -ItemType Directory -Force -Path (Join-Path $noiseProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $noiseProject 'tsconfig.json'), '{"compilerOptions":{"target":"ES2022","module":"ESNext","strict":true,"noEmit":true},"include":["src"]}', $utf8)
    $noiseMain = Join-Path $noiseProject 'src\main.ts'
    [IO.File]::WriteAllText($noiseMain, 'import { x } from "missing-pkg";' + $nl + 'export const v: number = x;' + $nl, $utf8)
    $noiseWatch = $null
    try {
        $noiseWatch = Start-Watch $noiseProject @('--events', '1', '--debounce-ms', '60') 'ancestor-noise'
        $null = Wait-Marker $noiseWatch.OutFile '=== snapshot 1 reason=initial exit=2 diagnostics=1 ==='
        $null = Wait-Marker $noiseWatch.OutFile 'error TS2307:'
        for ($index = 0; $index -lt 16; $index++) {
            $noiseParent = Join-Path $noiseBase ('unrelated-parent-' + $index)
            $noiseRoot = Join-Path $root ('unrelated-root-' + $index)
            New-Item -ItemType Directory -Force -Path $noiseParent, $noiseRoot | Out-Null
            [IO.File]::WriteAllText((Join-Path $noiseParent 'noise.txt'), [string]$index, $utf8)
            [IO.File]::WriteAllText((Join-Path $noiseRoot 'noise.txt'), [string]$index, $utf8)
        }
        Start-Sleep -Milliseconds 600
        $noiseBefore = [regex]::Matches((Read-SharedText $noiseWatch.OutFile), '=== snapshot \d+ reason=').Count
        Assert-True ($noiseBefore -eq 1) "unrelated ancestor siblings triggered $noiseBefore snapshots"
        [IO.File]::WriteAllText($noiseMain, 'export const v: number = 1;' + $nl, $utf8)
        $null = Wait-Marker $noiseWatch.OutFile '=== snapshot 2 reason=change exit=0 diagnostics=0 ==='
        Wait-WatchExit $noiseWatch 15000
        Assert-NoStderr $noiseWatch
        Assert-True ($noiseWatch.Process.ExitCode -eq 0) "ancestor-noise watch exit code $($noiseWatch.Process.ExitCode)"
        $noiseStdout = [IO.File]::ReadAllText($noiseWatch.OutFile)
        Assert-True ([regex]::Matches($noiseStdout, '=== snapshot \d+ reason=').Count -eq 2) 'ancestor-noise published unexpected snapshots'
    }
    finally {
        Stop-Watch $noiseWatch
        if ($null -ne $noiseWatch) { $noiseWatch.Process.Dispose() }
    }

    # Transient sharing violation during refresh must survive, retry, and converge.
    $lockProject = Join-Path $root 'lock'
    New-Item -ItemType Directory -Force -Path (Join-Path $lockProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $lockProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $lockedSource = Join-Path $lockProject 'src\a.ts'
    [IO.File]::WriteAllText($lockedSource, 'export const x: number = 1;' + $nl, $utf8)
    [IO.File]::WriteAllText((Join-Path $lockProject 'src\trigger.ts'), 'export const trigger = 1;' + $nl, $utf8)

    $lockWatch = $null
    $lockedStream = $null
    try {
        $lockWatch = Start-Watch $lockProject @('--idle-exit-ms', '650', '--debounce-ms', '60') 'lock'
        $null = Wait-Marker $lockWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        $lockedStream = [IO.FileStream]::new($lockedSource, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $badBytes = $utf8.GetBytes('export const x: number = "bad";' + $nl)
        $lockedStream.SetLength(0)
        $lockedStream.Write($badBytes, 0, $badBytes.Length)
        $lockedStream.Flush($true)
        $lockTrigger = Join-Path $lockProject 'src\trigger.ts'
        [IO.File]::WriteAllText($lockTrigger, 'export const trigger = 2;' + $nl, $utf8)
        Start-Sleep -Milliseconds 350
        # The first batch is now in RefreshAsync's retry loop; this version must remain
        # pending and produce another snapshot after the locked read recovers.
        [IO.File]::WriteAllText((Join-Path $lockProject 'src\trigger-second.ts'), 'export const triggerSecond = 1;' + $nl, $utf8)
        Start-Sleep -Milliseconds 200
        Assert-True (-not $lockWatch.Process.HasExited) 'watch exited on transient sharing violation'
        $lockedStream.Dispose()
        $lockedStream = $null
        $null = Wait-Marker $lockWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:'
        Wait-WatchExit $lockWatch 15000
        Assert-NoStderr $lockWatch
        Assert-True ($lockWatch.Process.ExitCode -eq 2) "lock watch exit code $($lockWatch.Process.ExitCode)"
        $lockStdout = [IO.File]::ReadAllText($lockWatch.OutFile)
        Assert-True ($lockStdout -match 'src/a\.ts\(1,14\): error TS2322: Type ''string'' is not assignable to type ''number''') 'missing post-lock diagnostic'
        $lockSnapshots = [regex]::Matches($lockStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($lockSnapshots -ge 3) "lock watch dropped an event received during rebuild (snapshots=$lockSnapshots)"
    }
    finally {
        if ($null -ne $lockedStream) { $lockedStream.Dispose() }
        Stop-Watch $lockWatch
        if ($null -ne $lockWatch) { $lockWatch.Process.Dispose() }
    }

    # File event during the initial snapshot/compile window must trigger reconciliation.
    $startupProject = Join-Path $root 'startup'
    New-Item -ItemType Directory -Force -Path (Join-Path $startupProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $startupProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $heavyBuilder = [Text.StringBuilder]::new()
    for ($index = 0; $index -lt 500; $index++) {
        [void]$heavyBuilder.AppendLine("export function heavyFn$index(x: number): number { return x + $index; }")
    }
    [IO.File]::WriteAllText((Join-Path $startupProject 'src\heavy.ts'), $heavyBuilder.ToString(), $utf8)
    $startupMain = Join-Path $startupProject 'src\main.ts'
    [IO.File]::WriteAllText($startupMain, 'export const answer: number = 1;' + $nl, $utf8)

    $startupWatch = $null
    try {
        $startupWatch = Start-Watch $startupProject @('--events', '1', '--debounce-ms', '40') 'startup'
        $startupClock = [Diagnostics.Stopwatch]::StartNew()
        $mainWritten = $false
        $initialSeen = $false
        while ($startupClock.ElapsedMilliseconds -lt 10000) {
            if (Test-FilePattern $startupWatch.OutFile '=== snapshot 1 reason=initial') {
                $initialSeen = $true
                break
            }
            if (-not $mainWritten) {
                try {
                    Write-SharedUtf8 $startupMain ('export const answer: number = "bad";' + $nl)
                    $mainWritten = $true
                }
                catch [IO.IOException] { }
            }
            try {
                Write-SharedUtf8 (Join-Path $startupProject 'trigger.tmp') ([string]$startupClock.ElapsedMilliseconds)
            }
            catch [IO.IOException] { }
            Start-Sleep -Milliseconds 12
        }
        Assert-True $initialSeen 'startup initial snapshot did not appear'
        Assert-True $mainWritten 'could not write main.ts during startup'
        Wait-WatchExit $startupWatch 20000
        Assert-NoStderr $startupWatch
        Assert-True ($startupWatch.Process.ExitCode -eq 2) "startup watch exit code $($startupWatch.Process.ExitCode)"
        $startupStdout = [IO.File]::ReadAllText($startupWatch.OutFile)
        $startupSnapshots = [regex]::Matches($startupStdout, '=== snapshot (\d+) reason=')
        Assert-True ($startupSnapshots.Count -ge 2) 'startup event did not produce a reconciliation snapshot'
        Assert-True ($startupStdout -match 'src/main\.ts\(1,14\): error TS2322:') 'startup edit was not reflected in diagnostics'
    }
    finally {
        Stop-Watch $startupWatch
        if ($null -ne $startupWatch) { $startupWatch.Process.Dispose() }
    }

    # A 2500-notification burst must coalesce into a bounded number of rebuilds,
    # survive any watcher overflow, and converge on the final edit.
    $burstProject = Join-Path $root 'burst'
    New-Item -ItemType Directory -Force -Path (Join-Path $burstProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $burstProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $burstSource = Join-Path $burstProject 'src\a.ts'
    [IO.File]::WriteAllText($burstSource, 'export const burstValue: number = 1;' + $nl, $utf8)
    $burstWatch = $null
    try {
        $burstWatch = Start-Watch $burstProject @('--idle-exit-ms', '650', '--debounce-ms', '500') 'burst-2500'
        $null = Wait-Marker $burstWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        [TypeScriptCS.WatchSmoke.BurstWriter]::CreateFiles(
            (Join-Path $burstProject 'burst-tmp'),
            2500,
            $burstSource,
            'export const burstValue: number = "bad";' + $nl)
        $null = Wait-Marker $burstWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:' 30000
        Wait-WatchExit $burstWatch 30000
        Assert-NoStderr $burstWatch
        Assert-True ($burstWatch.Process.ExitCode -eq 2) "burst-2500 watch exit code $($burstWatch.Process.ExitCode)"
        $burstStdout = [IO.File]::ReadAllText($burstWatch.OutFile)
        $burstSnapshots = [regex]::Matches($burstStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($burstSnapshots -ge 2) 'burst-2500 did not publish a reconciliation snapshot'
        Assert-True ($burstSnapshots -le 24) "burst-2500 was not coalesced: $burstSnapshots snapshots"
        Assert-True ($burstStdout -match '=== watch stopped snapshots=\d+ ===') 'burst-2500 stopped marker missing'
        Assert-True ($burstStdout -match 'src/a\.ts\(1,14\): error TS2322:') 'burst-2500 lost the final edit after overflow/coalescing'
    }
    finally {
        Stop-Watch $burstWatch
        if ($null -ne $burstWatch) { $burstWatch.Process.Dispose() }
    }

    # A 100,000-write burst must keep retained memory bounded while still converging.
    $memoryProject = Join-Path $root 'burst-memory'
    New-Item -ItemType Directory -Force -Path (Join-Path $memoryProject 'src') | Out-Null
    [IO.File]::WriteAllText((Join-Path $memoryProject 'tsconfig.json'), '{"compilerOptions":{"strict":false,"noEmit":true},"include":["src"]}', $utf8)
    $memorySource = Join-Path $memoryProject 'src\a.ts'
    [IO.File]::WriteAllText($memorySource, 'export const burstValue: number = 1;' + $nl, $utf8)
    $memoryWatch = $null
    try {
        $memoryWatch = Start-Watch $memoryProject @('--idle-exit-ms', '600', '--debounce-ms', '2500') 'burst-memory'
        $null = Wait-Marker $memoryWatch.OutFile '=== snapshot 1 reason=initial exit=0 diagnostics=0 ==='
        $memoryWatch.Process.Refresh()
        $memoryWorkingSetBaseline = $memoryWatch.Process.WorkingSet64
        $memoryPeakBaseline = $memoryWatch.Process.PeakWorkingSet64
        [TypeScriptCS.WatchSmoke.BurstWriter]::RewriteFiles(
            (Join-Path $memoryProject 'burst-tmp'),
            100000,
            64,
            $memorySource,
            'export const burstValue: number = "bad";' + $nl)
        $null = Wait-Marker $memoryWatch.OutFile 'src/a\.ts\(1,14\): error TS2322:' 60000
        $memoryWatch.Process.Refresh()
        $memoryWorkingSetAfter = $memoryWatch.Process.WorkingSet64
        $memoryPeakAfter = $memoryWatch.Process.PeakWorkingSet64
        Wait-WatchExit $memoryWatch 30000
        Assert-NoStderr $memoryWatch
        Assert-True ($memoryWatch.Process.ExitCode -eq 2) "burst-memory watch exit code $($memoryWatch.Process.ExitCode)"
        $memoryStdout = [IO.File]::ReadAllText($memoryWatch.OutFile)
        $memorySnapshots = [regex]::Matches($memoryStdout, '=== snapshot \d+ reason=').Count
        Assert-True ($memorySnapshots -ge 2 -and $memorySnapshots -le 24) "burst-memory rebuilt $memorySnapshots times"
        Assert-True ($memoryStdout -match 'src/a\.ts\(1,14\): error TS2322:') 'burst-memory lost the final edit'
        $memoryPeakGrowth = $memoryPeakAfter - $memoryPeakBaseline
        if ($memoryPeakGrowth -lt 0) { $memoryPeakGrowth = 0 }
        $memoryWorkingSetGrowth = $memoryWorkingSetAfter - $memoryWorkingSetBaseline
        if ($memoryWorkingSetGrowth -lt 0) { $memoryWorkingSetGrowth = 0 }
        $memoryBoundBytes = 96MB
        Assert-True ($memoryPeakGrowth -le $memoryBoundBytes) ("burst-memory peak working set grew by {0:N1} MiB" -f ($memoryPeakGrowth / 1MB))
        Assert-True ($memoryWorkingSetGrowth -le $memoryBoundBytes) ("burst-memory end working set grew by {0:N1} MiB" -f ($memoryWorkingSetGrowth / 1MB))
    }
    finally {
        Stop-Watch $memoryWatch
        if ($null -ne $memoryWatch) { $memoryWatch.Process.Dispose() }
    }

    Assert-True ($script:WatchCleanupFailures.Count -eq 0) ("watch cleanup failures: " + ($script:WatchCleanupFailures -join ' | '))
    Write-Output ("WATCH_BURST_METRICS snapshots2500={0} snapshots100k={1} peakGrowthMiB={2:N1} workingSetGrowthMiB={3:N1}" -f $burstSnapshots, $memorySnapshots, ($memoryPeakGrowth / 1MB), ($memoryWorkingSetGrowth / 1MB))
    Write-Output 'WATCH_SMOKE_PASS changes=modify->fix->create->delete->rename->config regressions=idle0->events->external-delete-recreate->missing-external->scope-outside->broken-pipe->ctrlc-broken-pipe->ctrlc-initial-exit->ancestor-noise->lock->initial-race bursts=2500->large-memory'
}
finally {
    $resolved = [IO.Path]::GetFullPath($root)
    $tempRoot = [IO.Path]::GetFullPath($env:TEMP)
    if ($resolved.StartsWith($tempRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
