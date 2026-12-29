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

[Collection("SerializedStress")]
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
    public void ProgramBindingDoesNotLeakThreadStaticFlowState()
    {
        using var worker = new DedicatedThread("tscs-checker-binding-leak");

        var capture = worker.Run(() =>
        {
            using var workspace = new TemporaryWorkspace("binding-leak");
            workspace.WriteSimpleProject("""
                const flow = true ? 1 : 2;
                import alias = flow;
                """);
            _ = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
            var afterCompile = CaptureThreadStaticFlags();
            _ = CheckSourceOnThread("export const value: number = 1;\n");
            return new BindingThreadStateCapture(afterCompile, CaptureThreadStaticFlags());
        });

        Assert.Equal(ThreadStaticFlags.Clear, capture.AfterCompile);
        Assert.Equal(ThreadStaticFlags.Clear, capture.AfterFollowingCheck);
    }

    [Fact]
    public void ValueResolutionRestoresPreviouslyActiveFlowChecker()
    {
        using var worker = new DedicatedThread("tscs-checker-resolution-restore");

        var capture = worker.Run(RunValueResolutionRestoration);
        Assert.True(capture.RestoredOuter);
        Assert.True(capture.RestoredLastFlowResult);
        Assert.True(capture.RestoredPendingForFlowResult);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void DeferredProgramGlobalResolutionRestoresFlowStateAndKeepsLazyInference()
    {
        using var worker = new DedicatedThread("tscs-checker-global-resolution-restore");

        var capture = worker.Run(RunProgramGlobalResolutionRestoration);
        Assert.True(capture.RestoredOuter);
        Assert.True(capture.RestoredLastFlowResult);
        Assert.True(capture.RestoredPendingForFlowResult);
        Assert.True(capture.LazyInferenceRejectedStringAssignment);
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
        Assert.False(result.CacheRetainedAfter);
        Assert.True(result.CacheContainerPresentAfter);
        Assert.True(result.SameContainerAfter);
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void ClearedInstantiationKeyCacheReusesShellsAndReleasesDirectAndCompiledObjects()
    {
        using var worker = new DedicatedThread("tscs-checker-cache-reuse");

        var probe = worker.Run(RunCacheReuseProbe);
        Assert.True(probe.SameArrayAfterClear);
        Assert.True(probe.SameEntryAfterClear);
        Assert.True(probe.EmptyAfterClear);
        Assert.True(probe.SameEntryAfterReuse);
        Assert.True(probe.SameKeyAfterReuse);
        Assert.True(probe.EmptyAfterSecondClear);
        Assert.True(probe.SameArrayAcrossCheckerBoundary);
        Assert.True(probe.EmptyAfterCheckerBoundary);
        Assert.Equal(ThreadStaticFlags.Clear, probe.CheckerThreadStatics);
        Assert.True(CollectAll(probe.References), FailureMessage(probe.References));
        Assert.Equal(ThreadStaticFlags.Clear, worker.Run(CaptureThreadStaticFlags));
    }

    [Fact]
    public void ConsecutiveGenericCompilationsReuseEmptyCacheShellsWithoutRetainingTypes()
    {
        using var workspace = new TemporaryWorkspace("cache-shell-generations");
        workspace.WriteSimpleProject(GenericSource);
        using var worker = new DedicatedThread("tscs-checker-cache-shell-generations");

        var capture = worker.Run(() => CaptureCompilationGenerations(workspace.Root));
        Assert.True(capture.SameArrayAcrossGenerations);
        Assert.True(capture.EmptyAfterSecondCompilation);
        Assert.Equal([0, 0], capture.DiagnosticCounts);
        Assert.Equal([1, 1], capture.FileCounts);
        Assert.True(CollectAll(capture.References), FailureMessage(capture.References));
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
            AddGenericValueTypeReferences(file.Semantics.Values, references);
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
        var references = new List<WeakReference>
        {
            new(checker),
            new(source),
            new(syntax),
            new(model),
            new(diagnostics),
        };
        AddGenericValueTypeReferences(model.Values, references);
        return new CheckerCapture(
            references.ToArray(),
            CaptureThreadStaticFlags(),
            codes);
    }

    private static void AddGenericValueTypeReferences(
        IReadOnlyDictionary<string, ValueSymbol> values,
        List<WeakReference> references)
    {
        foreach (var name in new[] { "example", "box", "pair" })
        {
            if (values.TryGetValue(name, out var symbol))
            {
                references.Add(new WeakReference(symbol.Type));
            }
        }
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

    private static FlowResolutionRestorationCapture RunValueResolutionRestoration()
    {
        var initialActive = GetCheckerThreadStatic("t_activeFlowChecker");
        var initialLastFlow = GetCheckerThreadStatic("t_lastConstructedFlowResult");
        var initialPendingFor = GetCheckerThreadStatic("t_pendingForIncrementorFlowResult");
        var outerDiagnostics = new DiagnosticBag();
        var outerSource = SourceText.FromString("export const outer: number = 1;\n", "outer.ts");
        var outerSyntax = Parser.ParseSourceFile(outerSource, outerDiagnostics);
        var outer = new Checker(outerSyntax, outerDiagnostics);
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

            using var workspace = new TemporaryWorkspace("resolution-restore");
            workspace.WriteSimpleProject("""
                const flow = true ? 1 : 2;
                import alias = flow;
                """);
            _ = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);

            return new FlowResolutionRestorationCapture(
                ReferenceEquals(GetActiveFlowChecker(), outer),
                ReferenceEquals(GetCheckerThreadStatic("t_lastConstructedFlowResult"), sentinelLast),
                ReferenceEquals(GetCheckerThreadStatic("t_pendingForIncrementorFlowResult"), sentinelPending));
        }
        finally
        {
            SetCheckerThreadStatic("t_activeFlowChecker", initialActive);
            SetCheckerThreadStatic("t_lastConstructedFlowResult", initialLastFlow);
            SetCheckerThreadStatic("t_pendingForIncrementorFlowResult", initialPendingFor);
        }
    }

    private static DeferredProgramGlobalResolutionCapture RunProgramGlobalResolutionRestoration()
    {
        var initialActive = GetCheckerThreadStatic("t_activeFlowChecker");
        var initialLastFlow = GetCheckerThreadStatic("t_lastConstructedFlowResult");
        var initialPendingFor = GetCheckerThreadStatic("t_pendingForIncrementorFlowResult");
        var outerDiagnostics = new DiagnosticBag();
        var outerSource = SourceText.FromString("export const outer: number = 1;\n", "outer.ts");
        var outerSyntax = Parser.ParseSourceFile(outerSource, outerDiagnostics);
        var outer = new Checker(outerSyntax, outerDiagnostics);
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

            using var workspace = new TemporaryWorkspace("global-resolution-restore");
            workspace.WriteGlobalScriptResolutionProject();
            var result = Compiler.CompileProject(ProjectLoader.Load(workspace.Root), emit: false);
            var diagnostic = Assert.Single(result.Diagnostics);
            var lazyInferenceRejectedStringAssignment =
                diagnostic.Code == 2322 &&
                Path.GetFileName(diagnostic.FilePath) == "b.ts" &&
                diagnostic.Message == "Type 'number' is not assignable to type 'string'.";

            return new DeferredProgramGlobalResolutionCapture(
                ReferenceEquals(GetActiveFlowChecker(), outer),
                ReferenceEquals(GetCheckerThreadStatic("t_lastConstructedFlowResult"), sentinelLast),
                ReferenceEquals(GetCheckerThreadStatic("t_pendingForIncrementorFlowResult"), sentinelPending),
                lazyInferenceRejectedStringAssignment);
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
        var cacheBefore = GetInstantiationKeyCache();
        var populatedBefore = GetInstantiationKeyCacheHasRetainedState();
        var ensure = typeof(Checker).GetMethod(
            "EnsureProgramGlobalScope",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        ensure.Invoke(checker, null);
        var cacheAfter = GetInstantiationKeyCache();
        return new GlobalScopeCacheProbe(
            populatedBefore,
            GetInstantiationKeyCacheHasRetainedState(),
            cacheAfter is not null,
            ReferenceEquals(cacheBefore, cacheAfter));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CacheReuseProbe RunCacheReuseProbe()
    {
        var direct = ExerciseDirectCacheReuse();
        var cacheBeforeCheck = GetInstantiationKeyCache();
        var check = CheckSourceOnThread(GenericSource);
        var cacheAfterCheck = GetInstantiationKeyCache();
        return new CacheReuseProbe(
            direct.SameArrayAfterClear,
            direct.SameEntryAfterClear,
            direct.EmptyAfterClear,
            direct.SameEntryAfterReuse,
            direct.SameKeyAfterReuse,
            direct.EmptyAfterSecondClear,
            cacheBeforeCheck is not null && ReferenceEquals(cacheBeforeCheck, cacheAfterCheck),
            !GetInstantiationKeyCacheHasRetainedState(),
            check.ThreadStatics,
            [.. direct.References, .. check.References]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DirectCacheReuseProbe ExerciseDirectCacheReuse()
    {
        var argument = new TrackedCacheType("cache-reuse-argument");
        var arguments = new TsType[] { argument };
        var firstKey = InvokeBuildInstantiationKey(arguments);
        var cache = (Array)GetInstantiationKeyCache()!;
        var slotIndex = FindCacheSlot(cache, argument);
        Assert.True(slotIndex >= 0);
        var entry = cache.GetValue(slotIndex)!;
        var references = new WeakReference[]
        {
            new(argument),
            new(firstKey),
        };

        InvokeClearInstantiationKeyThreadCache();
        var sameArrayAfterClear = ReferenceEquals(cache, GetInstantiationKeyCache());
        var sameEntryAfterClear = ReferenceEquals(entry, cache.GetValue(slotIndex));
        var emptyAfterClear = IsInstantiationKeyCacheEntryEmpty(entry);

        var secondKey = InvokeBuildInstantiationKey(arguments);
        var sameEntryAfterReuse = ReferenceEquals(entry, cache.GetValue(slotIndex));
        var sameKeyAfterReuse = string.Equals(firstKey, secondKey, StringComparison.Ordinal);

        InvokeClearInstantiationKeyThreadCache();
        var emptyAfterSecondClear = IsInstantiationKeyCacheEntryEmpty(entry);
        return new DirectCacheReuseProbe(
            sameArrayAfterClear,
            sameEntryAfterClear,
            emptyAfterClear,
            sameEntryAfterReuse,
            sameKeyAfterReuse,
            emptyAfterSecondClear,
            references);
    }

    private static string InvokeBuildInstantiationKey(IReadOnlyList<TsType> arguments)
    {
        var buildKey = typeof(TypeSymbol).GetMethod(
            "BuildInstantiationKey",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        return (string)buildKey.Invoke(null, [arguments])!;
    }

    private static void InvokeClearInstantiationKeyThreadCache()
    {
        var clear = typeof(TypeSymbol).GetMethod(
            "ClearInstantiationKeyThreadCache",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        clear.Invoke(null, null);
    }

    private static int FindCacheSlot(Array cache, TsType firstArgument)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (var index = 0; index < cache.Length; index++)
        {
            var slot = cache.GetValue(index);
            if (slot is not null &&
                ReferenceEquals(slot.GetType().GetField("First", flags)!.GetValue(slot), firstArgument))
            {
                return index;
            }
        }

        return -1;
    }

    private static CompilationGenerationsCapture CaptureCompilationGenerations(string directory)
    {
        var first = CaptureCompilation(directory);
        var cacheAfterFirst = GetInstantiationKeyCache();
        var second = CaptureCompilation(directory);
        var cacheAfterSecond = GetInstantiationKeyCache();
        return new CompilationGenerationsCapture(
            cacheAfterFirst is not null && ReferenceEquals(cacheAfterFirst, cacheAfterSecond),
            !GetInstantiationKeyCacheHasRetainedState(),
            [first.DiagnosticCodes.Length, second.DiagnosticCodes.Length],
            [first.FileCount, second.FileCount],
            [.. first.References, .. second.References]);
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

    private static bool GetInstantiationKeyCacheHasRetainedState()
    {
        if (GetInstantiationKeyCache() is not Array cache)
        {
            return false;
        }

        foreach (var slot in cache)
        {
            if (slot is not null && !IsInstantiationKeyCacheEntryEmpty(slot))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInstantiationKeyCacheEntryEmpty(object slot)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var type = slot.GetType();
        return (int)type.GetField("Count", flags)!.GetValue(slot)! == 0 &&
               type.GetField("First", flags)!.GetValue(slot) is null &&
               type.GetField("Second", flags)!.GetValue(slot) is null &&
               type.GetField("Third", flags)!.GetValue(slot) is null &&
               type.GetField("Fourth", flags)!.GetValue(slot) is null &&
               type.GetField("Rest", flags)!.GetValue(slot) is null &&
               type.GetField("Key", flags)!.GetValue(slot) is null;
    }

    private static ThreadStaticFlags CaptureThreadStaticFlags() => new(
        GetActiveFlowChecker() is not null,
        GetCheckerThreadStatic("t_lastConstructedFlowResult") is not null,
        GetCheckerThreadStatic("t_pendingForIncrementorFlowResult") is not null,
        GetLastStrictFunctionTypesContext() is not null,
        GetInstantiationKeyCacheHasRetainedState());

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
        bool CacheRetainedAfter,
        bool CacheContainerPresentAfter,
        bool SameContainerAfter);

    private sealed record CacheReuseProbe(
        bool SameArrayAfterClear,
        bool SameEntryAfterClear,
        bool EmptyAfterClear,
        bool SameEntryAfterReuse,
        bool SameKeyAfterReuse,
        bool EmptyAfterSecondClear,
        bool SameArrayAcrossCheckerBoundary,
        bool EmptyAfterCheckerBoundary,
        ThreadStaticFlags CheckerThreadStatics,
        WeakReference[] References);

    private sealed record DirectCacheReuseProbe(
        bool SameArrayAfterClear,
        bool SameEntryAfterClear,
        bool EmptyAfterClear,
        bool SameEntryAfterReuse,
        bool SameKeyAfterReuse,
        bool EmptyAfterSecondClear,
        WeakReference[] References);

    private sealed record CompilationGenerationsCapture(
        bool SameArrayAcrossGenerations,
        bool EmptyAfterSecondCompilation,
        int[] DiagnosticCounts,
        int[] FileCounts,
        WeakReference[] References);

    private sealed record BindingThreadStateCapture(
        ThreadStaticFlags AfterCompile,
        ThreadStaticFlags AfterFollowingCheck);

    private sealed record FlowResolutionRestorationCapture(
        bool RestoredOuter,
        bool RestoredLastFlowResult,
        bool RestoredPendingForFlowResult);

    private sealed record DeferredProgramGlobalResolutionCapture(
        bool RestoredOuter,
        bool RestoredLastFlowResult,
        bool RestoredPendingForFlowResult,
        bool LazyInferenceRejectedStringAssignment);

    private sealed class TrackedCacheType(string name) : TsType
    {
        public override string DisplayName { get; } = name;
    }

    private readonly record struct ThreadStaticFlags(
        bool ActiveFlowChecker,
        bool LastConstructedFlowResult,
        bool PendingForIncrementorFlowResult,
        bool StrictFunctionTypesContext,
        bool InstantiationKeyCacheRetainsReferences)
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

        public void WriteGlobalScriptResolutionProject()
        {
            Write("tsconfig.json", CreateConfig(["src/a.ts", "src/b.ts"]));
            Write("src/a.ts", """
                const box = (() => {
                  let total = 0;
                  for (let i = 0; i < 2; i++) {
                    if (i > 0) total += i;
                  }
                  return { n: total };
                })();
                """);
            Write("src/b.ts", """
                const value: number = box.n;
                const wrong: string = box.n;
                """);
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
