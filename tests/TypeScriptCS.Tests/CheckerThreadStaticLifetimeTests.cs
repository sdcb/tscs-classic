using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class CheckerThreadStaticLifetimeTests
{
    private const string ControlFlowSource = """
        export function sumPositive(values: number[]): number {
          let total = 0;
          for (let i = 0; i < values.length; i++) {
            if (values[i] > 0) {
              total += values[i];
            }
          }
          return total;
        }
        export const checked: boolean = sumPositive([1, -2, 3]) === 4;
        """;

    private const string GenericSource = """
        export interface Box<T> { value: T; }
        export type Pair<T> = { first: T; second: T };
        export type Nested<A, B> = { box: Box<A>; pair: Pair<B>; };
        export function build(limit: number): number {
          let total = 0;
          for (let i = 0; i < limit; i++) {
            if (i > 1) total += i;
          }
          return total;
        }
        export declare const example: Nested<Box<string>, Pair<number>>;
        export declare const box: Box<string>;
        export declare const pair: Pair<number>;
        """;

    [Fact]
    public void PersistentWorkerReleasesCompilationResultAndReusesThreadAfterCheck()
    {
        using var workspace = new TemporaryWorkspace("compile-lifetime");
        workspace.WriteSimpleProject("export const value: number = 1;\n");
        using var worker = new DedicatedThread("tscs-checker-compile-lifetime");

        var capture = worker.Run(() => CaptureCompilation(workspace.Root));
        Assert.False(capture.ActiveFlowCheckerAfterCompile);
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => SummarizeSimpleProject(workspace.Root));
        Assert.Equal(1, followUp.FileCount);
        Assert.Equal(0, followUp.DiagnosticCount);
        Assert.False(followUp.HasErrors);
        Assert.Equal("number", followUp.ValueType);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void PersistentWorkerReleasesControlFlowCompilationGraphAndReusesThreadAfterCheck()
    {
        using var workspace = new TemporaryWorkspace("control-flow-compile-lifetime");
        workspace.WriteSimpleProject(ControlFlowSource);
        using var worker = new DedicatedThread("tscs-checker-control-flow-compile");

        var capture = worker.Run(() => CaptureCompilation(workspace.Root));
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.Equal(1, capture.FileCount);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => SummarizeControlFlowProject(workspace.Root));
        Assert.Equal(1, followUp.FileCount);
        Assert.Equal(0, followUp.DiagnosticCount);
        Assert.False(followUp.HasErrors);
        Assert.True(followUp.FunctionPresent);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void PersistentWorkerReleasesDirectCheckerStateIncludingSourceAndDiagnostics()
    {
        using var worker = new DedicatedThread("tscs-checker-direct-lifetime");

        var capture = worker.Run(() => CheckSourceOnThread("export const value: number = 1;\n"));
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => CheckMismatchedSourceOnThread("const value: number = \"bad\";\n"));
        Assert.Equal([2322], followUp.DiagnosticCodes);
        Assert.Equal(ThreadStaticFlags.Clear, followUp.ThreadStatics);
    }

    [Fact]
    public void PersistentWorkerReleasesControlFlowDirectCheckerState()
    {
        using var worker = new DedicatedThread("tscs-checker-control-flow-direct");

        var capture = worker.Run(() => CheckSourceOnThread(ControlFlowSource));
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => CheckMismatchedSourceOnThread(ControlFlowSource + "const wrong: number = \"bad\";\n"));
        Assert.Equal([2322], followUp.DiagnosticCodes);
        Assert.Equal(ThreadStaticFlags.Clear, followUp.ThreadStatics);
    }

    [Fact]
    public void PersistentWorkerReleasesGenericCompilationGraphAndReusesThreadAfterCheck()
    {
        using var workspace = new TemporaryWorkspace("generic-compile-lifetime");
        workspace.WriteSimpleProject(GenericSource);
        using var worker = new DedicatedThread("tscs-checker-generic-compile");

        var capture = worker.Run(() => CaptureCompilation(workspace.Root));
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.Equal(1, capture.FileCount);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => SummarizeGenericProject(workspace.Root));
        Assert.Equal(1, followUp.FileCount);
        Assert.Equal(0, followUp.DiagnosticCount);
        Assert.False(followUp.HasErrors);
        Assert.True(followUp.FunctionPresent);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void PersistentWorkerReleasesGenericDirectCheckerState()
    {
        using var worker = new DedicatedThread("tscs-checker-generic-direct");

        var capture = worker.Run(() => CheckSourceOnThread(GenericSource));
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Empty(capture.DiagnosticCodes);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));

        var followUp = worker.Run(() => CheckMismatchedSourceOnThread(GenericSource + "const wrong: number = \"bad\";\n"));
        Assert.Equal([2322], followUp.DiagnosticCodes);
        Assert.Equal(ThreadStaticFlags.Clear, followUp.ThreadStatics);
    }

    [Fact]
    public void PersistentWorkerReleasesFiveGenericGenerationsAcrossCompileAndDirectCheck()
    {
        var workspaces = Enumerable.Range(0, 5)
            .Select(index => new TemporaryWorkspace($"generic-generation-{index}"))
            .ToArray();
        try
        {
            for (var index = 0; index < workspaces.Length; index++)
            {
                workspaces[index].WriteSimpleProject(CreateGenericSource($"Generation{index}", index));
            }

            using var worker = new DedicatedThread("tscs-checker-generic-generations");
            var references = new List<WeakReference>();
            for (var index = 0; index < workspaces.Length; index++)
            {
                var capture = worker.Run(() => CaptureCompilation(workspaces[index].Root));
                Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
                Assert.Empty(capture.DiagnosticCodes);
                references.AddRange(capture.References);
            }

            for (var index = 0; index < 5; index++)
            {
                var capture = worker.Run(() => CheckSourceOnThread(CreateGenericSource($"Direct{index}", index)));
                Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
                Assert.Empty(capture.DiagnosticCodes);
                references.AddRange(capture.References);
            }

            Assert.True(CollectAll([.. references]), FailureMessage([.. references]));
            var followUp = worker.Run(() => SummarizeGenericProject(workspaces[4].Root));
            Assert.Equal(1, followUp.FileCount);
            Assert.Equal(0, followUp.DiagnosticCount);
            Assert.True(followUp.FunctionPresent);
            Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
        }
        finally
        {
            foreach (var workspace in workspaces)
            {
                workspace.Dispose();
            }
        }
    }

    [Fact]
    public void NestedOnDemandGenericImportCheckReleasesWholeGraphAndPreservesSemantics()
    {
        using var workspace = new TemporaryWorkspace("nested-lifetime");
        workspace.WriteGenericNestedProject();
        using var worker = new DedicatedThread("tscs-checker-nested-lifetime");

        var capture = worker.Run(() => CaptureCompilation(workspace.Root));
        Assert.False(capture.ActiveFlowCheckerAfterCompile);
        Assert.Equal(ThreadStaticFlags.Clear, capture.ThreadStatics);
        Assert.Equal([2322], capture.DiagnosticCodes);
        Assert.Equal(2, capture.FileCount);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void NestedCheckRestoresPreviouslyActiveFlowChecker()
    {
        using var worker = new DedicatedThread("tscs-checker-nested-restore");

        var result = worker.Run(RunNestedRestoration);
        Assert.True(result.RestoredOuter);
        Assert.True(result.RestoredLastFlowResult);
        Assert.True(result.RestoredPendingForFlowResult);
        Assert.True(result.StrictFunctionTypesCacheCleared);
        Assert.Equal(0, result.InnerDiagnosticCount);
        Assert.True(CollectAll(result.References), FailureMessage(result.References));
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void ParallelChecksKeepActiveFlowCheckerThreadLocalAndClean()
    {
        var failures = new ConcurrentQueue<string>();
        Parallel.For(
            0,
            12,
            new ParallelOptions { MaxDegreeOfParallelism = 8 },
            index =>
            {
                var diagnostics = new DiagnosticBag();
                var source = SourceText.FromString(
                    CreateGenericSource($"Parallel{index}", index),
                    $"parallel-{index}.ts");
                var syntax = Parser.ParseSourceFile(source, diagnostics);
                var model = new Checker(syntax, diagnostics).Check();
                if (diagnostics.Diagnostics.Count != 0 ||
                    !model.Values.ContainsKey("build") ||
                    CaptureThreadStaticFlags() != ThreadStaticFlags.Clear)
                {
                    failures.Enqueue($"index={index} diagnostics={diagnostics.Diagnostics.Count} statics={CaptureThreadStaticFlags()}");
                }
            });

        Assert.Empty(failures);
    }

    [Fact]
    public void EnsureProgramGlobalScopeClearsInstantiationKeyCache()
    {
        using var worker = new DedicatedThread("tscs-checker-global-scope-cache");

        var result = worker.Run(RunGlobalScopeCacheProbe);
        Assert.True(result.CachePopulatedBefore);
        Assert.False(result.CachePresentAfter);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    private static CompilationCapture CaptureCompilation(string directory)
    {
        var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
        var files = result.Files;
        var references = new List<WeakReference> { new(result), new(files) };
        foreach (var file in files)
        {
            references.Add(new WeakReference(file));
            references.Add(new WeakReference(file.Source));
            references.Add(new WeakReference(file.Syntax));
            references.Add(new WeakReference(file.Semantics));
            references.Add(new WeakReference(file.Diagnostics));
        }

        var diagnosticCodes = result.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray();
        var activeAfterCompile = GetActiveFlowChecker() is not null;
        return new CompilationCapture(
            references.ToArray(),
            activeAfterCompile,
            CaptureThreadStaticFlags(),
            diagnosticCodes,
            files.Count);
    }

    private static SimpleCompilationSummary SummarizeSimpleProject(string directory)
    {
        var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
        var file = Assert.Single(result.Files);
        return new SimpleCompilationSummary(
            result.Files.Count,
            result.HasErrors,
            result.Diagnostics.Count(),
            file.Semantics.Values["value"].Type.DisplayName,
            FunctionPresent: false);
    }

    private static SimpleCompilationSummary SummarizeControlFlowProject(string directory)
    {
        var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
        var file = Assert.Single(result.Files);
        return new SimpleCompilationSummary(
            result.Files.Count,
            result.HasErrors,
            result.Diagnostics.Count(),
            ValueType: null,
            FunctionPresent: file.Semantics.Values.ContainsKey("sumPositive"));
    }

    private static SimpleCompilationSummary SummarizeGenericProject(string directory)
    {
        var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
        var file = Assert.Single(result.Files);
        return new SimpleCompilationSummary(
            result.Files.Count,
            result.HasErrors,
            result.Diagnostics.Count(),
            ValueType: null,
            FunctionPresent: file.Semantics.Values.ContainsKey("build"));
    }

    private static string CreateGenericSource(string typePrefix, int generation) => $$"""
        export interface Box{{typePrefix}}{{generation}}<T> { value: T; }
        export type Pair{{typePrefix}}{{generation}}<T> = { first: T; second: T };
        export type Nested{{typePrefix}}{{generation}}<A, B> = { box: Box{{typePrefix}}{{generation}}<A>; pair: Pair{{typePrefix}}{{generation}}<B>; };
        export function build(limit: number): number {
          let total = 0;
          for (let i = 0; i < limit; i++) {
            if (i > 1) total += i;
          }
          return total;
        }
        export declare const example: Nested{{typePrefix}}{{generation}}<Box{{typePrefix}}{{generation}}<string>, Pair{{typePrefix}}{{generation}}<number>>;
        export declare const box: Box{{typePrefix}}{{generation}}<string>;
        export declare const pair: Pair{{typePrefix}}{{generation}}<number>;
        """;

    private static CheckerCapture CheckSourceOnThread(string sourceText)
    {
        var diagnostics = new DiagnosticBag();
        var source = SourceText.FromString(sourceText, "main.ts");
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        var checker = new Checker(syntax, diagnostics);
        var model = checker.Check();
        var codes = diagnostics.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray();
        return new CheckerCapture(
            [
                new WeakReference(checker),
                new WeakReference(source),
                new WeakReference(syntax),
                new WeakReference(model),
                new WeakReference(diagnostics),
            ],
            CaptureThreadStaticFlags(),
            codes);
    }

    private static CheckerFollowUp CheckMismatchedSourceOnThread(string sourceText)
    {
        var diagnostics = new DiagnosticBag();
        var source = SourceText.FromString(sourceText, "main.ts");
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        var model = new Checker(syntax, diagnostics).Check();
        Assert.NotNull(model);
        return new CheckerFollowUp(
            diagnostics.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray(),
            CaptureThreadStaticFlags());
    }

    private static NestedRestorationCapture RunNestedRestoration()
    {
        var initialActive = GetCheckerThreadStatic("t_activeFlowChecker");
        var initialLastFlow = GetCheckerThreadStatic("t_lastConstructedFlowResult");
        var initialPendingFor = GetCheckerThreadStatic("t_pendingForIncrementorFlowResult");
        var outerDiagnostics = new DiagnosticBag();
        var outerSource = SourceText.FromString("export const outer: number = 1;\n", "outer.ts");
        var outerSyntax = Parser.ParseSourceFile(outerSource, outerDiagnostics);
        var outer = new Checker(outerSyntax, outerDiagnostics);
        var innerDiagnostics = new DiagnosticBag();
        var innerSource = SourceText.FromString(ControlFlowSource, "inner.ts");
        var innerSyntax = Parser.ParseSourceFile(innerSource, innerDiagnostics);
        var inner = new Checker(innerSyntax, innerDiagnostics);
        var flowResultType = typeof(Checker).GetNestedType("FlowResult", BindingFlags.NonPublic)!;
        var sentinelLast = RuntimeHelpers.GetUninitializedObject(flowResultType);
        var sentinelPending = RuntimeHelpers.GetUninitializedObject(flowResultType);
        try
        {
            var activate = typeof(Checker).GetMethod(
                "ActivateFlowChecker",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            activate.Invoke(outer, null);
            SetCheckerThreadStatic("t_lastConstructedFlowResult", sentinelLast);
            SetCheckerThreadStatic("t_pendingForIncrementorFlowResult", sentinelPending);
            var innerModel = inner.Check();
            return new NestedRestorationCapture(
                ReferenceEquals(GetActiveFlowChecker(), outer),
                ReferenceEquals(GetCheckerThreadStatic("t_lastConstructedFlowResult"), sentinelLast),
                ReferenceEquals(GetCheckerThreadStatic("t_pendingForIncrementorFlowResult"), sentinelPending),
                GetLastStrictFunctionTypesContext() is null,
                innerDiagnostics.Diagnostics.Count,
                [
                    new WeakReference(outer),
                    new WeakReference(inner),
                    new WeakReference(innerSource),
                    new WeakReference(innerSyntax),
                    new WeakReference(innerModel),
                    new WeakReference(innerDiagnostics),
                    new WeakReference(sentinelLast),
                    new WeakReference(sentinelPending),
                ]);
        }
        finally
        {
            SetCheckerThreadStatic("t_activeFlowChecker", initialActive);
            SetCheckerThreadStatic("t_lastConstructedFlowResult", initialLastFlow);
            SetCheckerThreadStatic("t_pendingForIncrementorFlowResult", initialPendingFor);
        }
    }

    private static GlobalScopeCacheProbe RunGlobalScopeCacheProbe()
    {
        var diagnostics = new DiagnosticBag();
        var source = SourceText.FromString(
            "interface Box<T> { value: T; }\nexport declare const box: Box<string>;\n",
            "global-scope.ts");
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        var checker = new Checker(syntax, diagnostics);
        var buildKey = typeof(TypeSymbol).GetMethod(
            "BuildInstantiationKey",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        buildKey.Invoke(null, [new TsType[] { PrimitiveType.String }]);
        var populatedBefore = GetInstantiationKeyCache() is not null;
        var ensure = typeof(Checker).GetMethod(
            "EnsureProgramGlobalScope",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        ensure.Invoke(checker, null);
        return new GlobalScopeCacheProbe(populatedBefore, GetInstantiationKeyCache() is not null);
    }

    private static Checker? GetActiveFlowChecker() =>
        (Checker?)GetCheckerThreadStatic("t_activeFlowChecker");

    private static object? GetCheckerThreadStatic(string name) =>
        typeof(Checker)
            .GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null);

    private static void SetCheckerThreadStatic(string name, object? value) =>
        typeof(Checker)
            .GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, value);

    private static object? GetLastStrictFunctionTypesContext() =>
        typeof(Checker).Assembly
            .GetType("TypeScriptCS.Semantic.TypeRelations", throwOnError: true)!
            .GetField("t_lastStrictFunctionTypesContext", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null);

    private static object? GetInstantiationKeyCache() =>
        typeof(TypeSymbol)
            .GetField("t_instantiationKeyCache", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null);

    private static ThreadStaticFlags CaptureThreadStaticFlags() => new(
        GetActiveFlowChecker() is not null,
        GetCheckerThreadStatic("t_lastConstructedFlowResult") is not null,
        GetCheckerThreadStatic("t_pendingForIncrementorFlowResult") is not null,
        GetLastStrictFunctionTypesContext() is not null,
        GetInstantiationKeyCache() is not null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CollectAll(WeakReference[] references)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (references.All(static reference => !reference.IsAlive))
            {
                return true;
            }
        }

        return references.All(static reference => !reference.IsAlive);
    }

    private static string FailureMessage(WeakReference[] references) =>
        string.Join(",", references.Select((reference, index) => $"{index}:{reference.IsAlive}"));

    private sealed record CompilationCapture(
        WeakReference[] References,
        bool ActiveFlowCheckerAfterCompile,
        ThreadStaticFlags ThreadStatics,
        int[] DiagnosticCodes,
        int FileCount);

    private sealed record SimpleCompilationSummary(
        int FileCount,
        bool HasErrors,
        int DiagnosticCount,
        string? ValueType,
        bool FunctionPresent);

    private sealed record CheckerCapture(
        WeakReference[] References,
        ThreadStaticFlags ThreadStatics,
        int[] DiagnosticCodes);

    private sealed record CheckerFollowUp(
        int[] DiagnosticCodes,
        ThreadStaticFlags ThreadStatics);

    private sealed record NestedRestorationCapture(
        bool RestoredOuter,
        bool RestoredLastFlowResult,
        bool RestoredPendingForFlowResult,
        bool StrictFunctionTypesCacheCleared,
        int InnerDiagnosticCount,
        WeakReference[] References);

    private sealed record GlobalScopeCacheProbe(
        bool CachePopulatedBefore,
        bool CachePresentAfter);

    private readonly record struct ThreadStaticFlags(
        bool ActiveFlowChecker,
        bool LastConstructedFlowResult,
        bool PendingForIncrementorFlowResult,
        bool StrictFunctionTypesContext,
        bool InstantiationKeyCache)
    {
        public static ThreadStaticFlags Clear { get; } = new(false, false, false, false, false);
    }

    private sealed class DedicatedThread : IDisposable
    {
        private readonly BlockingCollection<Action> _work = new();
        private readonly Thread _thread;

        public DedicatedThread(string name)
        {
            _thread = new Thread(() =>
            {
                foreach (var action in _work.GetConsumingEnumerable())
                {
                    action();
                }
            })
            {
                IsBackground = true,
                Name = name,
            };
            _thread.Start();
        }

        public T Run<T>(Func<T> action)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() =>
            {
                try
                {
                    completion.SetResult(action());
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            });
            return completion.Task.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            _work.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("Dedicated checker lifetime worker did not exit.");
            }

            _work.Dispose();
        }
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-checker-lifetime",
                label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void WriteSimpleProject(string source)
        {
            Write("tsconfig.json", CreateConfig(["src/main.ts"]));
            Write("src/main.ts", source);
        }

        public void WriteGenericNestedProject()
        {
            Write("tsconfig.json", CreateConfig(["src/consumer.ts", "src/provider.ts"]));
            Write("src/consumer.ts", """
                import { compute, Box, Pair, Nested } from "./provider";
                export declare const nested: Nested<Box<string>, Pair<number>>;
                export declare const box: Box<string>;
                export declare const pair: Pair<number>;
                export const answer: string = compute(3);
                """);
            Write("src/provider.ts", """
                export interface Box<T> { value: T; }
                export type Pair<T> = { first: T; second: T };
                export type Nested<A, B> = { box: Box<A>; pair: Pair<B>; };
                export declare const providerBox: Box<string>;
                export declare const providerPair: Pair<number>;
                export function compute(limit: number) {
                  let count = 0;
                  for (let i = 0; i < limit; i++) {
                    if (i > 1) {
                      count += i;
                    }
                  }
                  return count;
                }
                """);
        }

        private static string CreateConfig(IReadOnlyList<string> files) =>
            JsonSerializer.Serialize(new
            {
                compilerOptions = new
                {
                    target = "es2022",
                    module = "esnext",
                    moduleResolution = "bundler",
                    lib = new[] { "es2022" },
                    types = Array.Empty<string>(),
                    strict = true,
                    noEmit = true,
                },
                files,
            });

        private void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
            }
        }
    }
}
