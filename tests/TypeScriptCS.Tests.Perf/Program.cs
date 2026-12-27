using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests.Perf;

internal static class Program
{
    private const int BenchmarkWarmupIterations = 512;
    private const int BenchmarkIterations = 20_000;
    private const int KeyBenchmarkWarmupIterations = 4_096;
    private const int KeyBenchmarkIterations = 100_000;
    private const int ColdKeyBenchmarkIterations = 2_000;
    private const int ConstituentCount = 16;

    private static readonly Func<IntersectionType, object> CreateIntersectionComparisonKey = CompileIntersectionComparisonKey();

    private static void Main()
    {
        RunWideIntersectionRelationBenchmark();
        RunRepeatedIntersectionComparisonKeyBenchmark();
        RunColdIntersectionComparisonKeyBenchmark();
    }

    private static void RunWideIntersectionRelationBenchmark()
    {
        const string scenario = "intersection-relation-benchmark";
        var target = CreateWideAnonymousIntersection(ConstituentCount);
        var source = new ObjectType("Source", () => []);

        for (var i = 0; i < BenchmarkWarmupIterations; i++)
        {
            if (!TypeRelations.IsAssignableTo(source, target))
            {
                throw new InvalidOperationException($"{scenario} warmup returned false.");
            }
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        var related = false;
        for (var i = 0; i < BenchmarkIterations; i++)
        {
            related = TypeRelations.IsAssignableTo(source, target);
        }

        stopwatch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        if (!related)
        {
            throw new InvalidOperationException($"{scenario} measured call returned false.");
        }

        Report(
            scenario,
            BenchmarkWarmupIterations,
            BenchmarkIterations,
            stopwatch.Elapsed.TotalMilliseconds,
            allocated);
    }

    private static void RunRepeatedIntersectionComparisonKeyBenchmark()
    {
        const string scenario = "intersection-comparison-key-benchmark";
        var constituents = Enumerable.Range(0, ConstituentCount)
            .Select(static i => (TsType)new OpaqueType($"member_{i}"))
            .ToArray();
        var intersection = new IntersectionType(constituents);

        object? expectedKey = null;
        for (var i = 0; i < KeyBenchmarkWarmupIterations; i++)
        {
            expectedKey = CreateIntersectionComparisonKey(intersection);
        }

        if (expectedKey is null)
        {
            throw new InvalidOperationException($"{scenario} warmup returned null.");
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        object? comparisonKey = null;
        for (var i = 0; i < KeyBenchmarkIterations; i++)
        {
            comparisonKey = CreateIntersectionComparisonKey(intersection);
        }

        stopwatch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        if (comparisonKey is null)
        {
            throw new InvalidOperationException($"{scenario} measured call returned null.");
        }

        if (!expectedKey.Equals(comparisonKey) || expectedKey.GetHashCode() != comparisonKey.GetHashCode())
        {
            throw new InvalidOperationException($"{scenario} changed canonical key equality or hash code.");
        }

        Report(
            scenario,
            KeyBenchmarkWarmupIterations,
            KeyBenchmarkIterations,
            stopwatch.Elapsed.TotalMilliseconds,
            allocated);
    }

    private static void RunColdIntersectionComparisonKeyBenchmark()
    {
        const string scenario = "cold-intersection-comparison-key-benchmark";
        var intersections = Enumerable.Range(0, ColdKeyBenchmarkIterations)
            .Select(static _ => new IntersectionType(
                Enumerable.Range(0, ConstituentCount)
                    .Select(static i => (TsType)new OpaqueType($"member_{i}"))
                    .ToArray()))
            .ToArray();
        if (CreateIntersectionComparisonKey(intersections[0]) is null)
        {
            throw new InvalidOperationException($"{scenario} warmup returned null.");
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        object? comparisonKey = null;
        for (var i = 1; i < intersections.Length; i++)
        {
            comparisonKey = CreateIntersectionComparisonKey(intersections[i]);
        }

        stopwatch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        if (comparisonKey is null)
        {
            throw new InvalidOperationException($"{scenario} measured call returned null.");
        }

        var replayKey = CreateIntersectionComparisonKey(intersections[^1]);
        if (replayKey is null ||
            !comparisonKey.Equals(replayKey) ||
            comparisonKey.GetHashCode() != replayKey.GetHashCode())
        {
            throw new InvalidOperationException($"{scenario} cache replay changed canonical key equality or hash code.");
        }

        Report(
            scenario,
            warmupIterations: 1,
            intersections.Length - 1,
            stopwatch.Elapsed.TotalMilliseconds,
            allocated,
            createdIntersections: intersections.Length);
    }

    private static IntersectionType CreateWideAnonymousIntersection(int constituentCount)
    {
        var constituents = new TsType[constituentCount];
        for (var i = 0; i < constituents.Length; i++)
        {
            var name = $"optional_{i}";
            constituents[i] = new ObjectType(
                null,
                () => [new TsProperty(name, PrimitiveType.String, IsOptional: true, IsReadonly: false)]);
        }

        return new IntersectionType(constituents);
    }

    private static Func<IntersectionType, object> CompileIntersectionComparisonKey()
    {
        var method = typeof(TypeRelations).GetMethod(
            "CreateIntersectionComparisonKey",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("CreateIntersectionComparisonKey was not found.");
        var parameter = Expression.Parameter(typeof(IntersectionType), "intersection");
        var call = Expression.Call(method, parameter);
        return Expression.Lambda<Func<IntersectionType, object>>(call, parameter).Compile();
    }

    private static void Report(
        string scenario,
        int warmupIterations,
        int measuredIterations,
        double elapsedMs,
        long allocatedBytes,
        int createdIntersections = 0)
    {
        var created = createdIntersections > 0
            ? string.Format(CultureInfo.InvariantCulture, " created_intersections={0}", createdIntersections)
            : string.Empty;
        var line = string.Format(
            CultureInfo.InvariantCulture,
            "{0} warmup_iterations={1} iterations={2}{3} elapsed_ms={4:F3} allocated_bytes={5} bytes_per_call={6:F2} verified=true",
            scenario,
            warmupIterations,
            measuredIterations,
            created,
            elapsedMs,
            allocatedBytes,
            (double)allocatedBytes / measuredIterations);
        Console.WriteLine(line);
    }
}
