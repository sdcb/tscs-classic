using TypeScriptCS.Processes;

namespace TypeScriptCS.Tests;

public sealed class ProcessMemoryLimitDetectorTests
{
    [Theory]
    [InlineData(-532462766, "Unhandled exception. System.OutOfMemoryException: Insufficient memory.")]
    [InlineData(-1073741801, "")]
    [InlineData(-1073741670, "")]
    [InlineData(-1073741523, "")]
    [InlineData(2, "fatal error: runtime: out of memory")]
    [InlineData(2, "fatal error: out of memory treating allocation failure as fatal")]
    [InlineData(134, "FATAL ERROR: Reached heap limit Allocation failed - JavaScript heap out of memory")]
    [InlineData(1, "MemoryError: unable to allocate array")]
    [InlineData(1, "OutOfMemoryError: Java heap space")]
    [InlineData(1, "runtime: out of memory allocating 4096 bytes")]
    [InlineData(137, "Out of memory: Killed process 123")]
    [InlineData(1, "Out of memory (allocated 1024 bytes)")]
    [InlineData(134, "terminate called after throwing an instance of 'std::bad_alloc'")]
    [InlineData(134, "memory allocation of 134217728 bytes failed")]
    [InlineData(1, "Exception of type 'System.OutOfMemoryException' was thrown.")]
    public void ConfirmedNonzeroOutOfMemorySignalsAreClassified(int exitCode, string stderr)
    {
        Assert.True(ProcessMemoryLimitDetector.IsConfirmedOutOfMemory(exitCode, stderr));
    }

    [Theory]
    [InlineData(0, "test log: out of memory test passed")]
    [InlineData(0, "Unhandled exception. System.OutOfMemoryException")]
    [InlineData(0, "std::bad_alloc")]
    [InlineData(2, "error: case name out of memory failed")]
    [InlineData(1, "bad_alloc test case passed")]
    [InlineData(1, "cannot allocate memory test case report")]
    [InlineData(1, "memory allocation test failed")]
    [InlineData(-532462766, "Unhandled exception. System.NullReferenceException: Object reference not set.")]
    [InlineData(-532462766, "")]
    [InlineData(-1073740791, "")]
    [InlineData(1, "error TS2322: Type 'string' is not assignable to type 'number'.")]
    [InlineData(1, "memory allocation succeeded for 128 MiB")]
    [InlineData(0, "")]
    public void OrdinaryFailuresAreNotClassifiedAsOutOfMemory(int exitCode, string stderr)
    {
        Assert.False(ProcessMemoryLimitDetector.IsConfirmedOutOfMemory(exitCode, stderr));
    }
}
