using System.Diagnostics;

var mode = Environment.GetEnvironmentVariable("TSCS_OOM_PROBE_MODE");
var pidFile = Environment.GetEnvironmentVariable("TSCS_OOM_PROBE_PIDFILE");

if (string.Equals(mode, "hold-pipes", StringComparison.Ordinal))
{
    if (!string.IsNullOrWhiteSpace(pidFile))
    {
        File.WriteAllText(pidFile, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    Thread.Sleep(60000);
    return 0;
}

if (string.Equals(mode, "fast-oom", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Unhandled exception. System.OutOfMemoryException: simulated fast exit before Job attach");
    Console.Error.Flush();
    Environment.Exit(-532462766);
}

if (string.Equals(mode, "oom-lingering-child", StringComparison.Ordinal))
{
    var childStartInfo = new ProcessStartInfo
    {
        FileName = Environment.ProcessPath!,
        UseShellExecute = false,
        CreateNoWindow = true,
    };
    childStartInfo.Environment["TSCS_OOM_PROBE_MODE"] = "hold-pipes";
    if (!string.IsNullOrWhiteSpace(pidFile))
    {
        childStartInfo.Environment["TSCS_OOM_PROBE_PIDFILE"] = pidFile;
    }

    using var child = Process.Start(childStartInfo) ?? throw new InvalidOperationException("Failed to start lingering child.");
    if (!string.IsNullOrWhiteSpace(pidFile))
    {
        var deadline = Stopwatch.StartNew();
        while (!File.Exists(pidFile) && deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            Thread.Sleep(10);
        }
    }

    Console.Error.WriteLine("Unhandled exception. System.OutOfMemoryException: simulated lingering descendant");
    Console.Error.Flush();
    Environment.Exit(-532462766);
}

if (string.Equals(mode, "oom", StringComparison.Ordinal))
{
    var bytes = new byte[384 * 1024 * 1024];
    for (var index = 0; index < bytes.Length; index += 4096)
    {
        bytes[index] = 1;
    }

    Thread.Sleep(60000);
    return 0;
}

if (args.Contains("--version"))
{
    Console.WriteLine("Version 0.6.0");
}

return 0;
