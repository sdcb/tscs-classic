using System.Reflection;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectAnalysisLifecycleRegressionTests
{
    private const string SingleFileSource = "const value: number = 1;\nvalue;\n";

    [Fact]
    public async Task ActiveOperationKeepsAnalysisAndSnapshotAliveAfterLeaseDisposal()
    {
        using var workspace = new TemporaryWorkspace("active-op");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", SingleFileSource);
        var request = new HoverRequest(workspace.PathOf("src/main.ts"), Line: 1, Character: 2);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        var lease = analysis.AcquireLease();
        var gate = GetQueryGate(analysis);
        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;

        try
        {
            var operations = Enumerable.Range(0, 4)
                .Select(_ => lease.HoverAsync(request))
                .ToArray();
            Assert.All(operations, operation => Assert.False(operation.IsCompleted));

            lease.Dispose();
            analysis.Dispose();
            snapshot.Dispose();

            Assert.True(analysis.IsDisposeRequested);
            Assert.False(analysis.IsDisposed);
            Assert.True(snapshot.IsDisposeRequested);
            Assert.False(snapshot.IsDisposed);
            Assert.Equal(1, snapshot.ActiveLeaseCount);
            Assert.Throws<ObjectDisposedException>(() => { _ = lease.HoverAsync(request); });

            gate.Release();
            gateHeld = false;
            var results = await Task.WhenAll(operations);
            Assert.All(results, result => Assert.NotNull(result));
            Assert.All(results, result => Assert.Equal("value: number", result!.PlainText));
        }
        finally
        {
            if (gateHeld)
            {
                gate.Release();
            }
        }

        Assert.True(analysis.IsDisposed);
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
    }

    [Fact]
    public async Task OldGenerationStaysStableAcrossPostCreationDiskChangesAndImports()
    {
        using var workspace = new TemporaryWorkspace("disk-stability");
        workspace.Write("tsconfig.json", CreateConfig("src/a.ts", "src/b.ts"));
        workspace.Write("src/a.ts", "export const value: number = 41;\nexport function greet(name: string): string { return name; }\n");
        workspace.Write("src/b.ts", "import { value, greet } from \"./a\";\nconst text = greet(\"x\");\nvalue;\ntext;\n");
        var bPath = workspace.PathOf("src/b.ts");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var baselineDiagnostics = DescribeDiagnostics(snapshot.CompileSnapshot(emit: false).Diagnostics);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        Assert.Equal(baselineDiagnostics, DescribeDiagnostics(analysis.Diagnostics));

        using var lease = analysis.AcquireLease();
        var imported = await lease.HoverAsync(new HoverRequest(bPath, Line: 2, Character: 1));
        Assert.NotNull(imported);
        Assert.Equal(new HoverRange(2, 0, 2, 5), imported.Range);
        Assert.Equal("value: number", imported.PlainText);

        var importedFunction = await lease.HoverAsync(new HoverRequest(bPath, Line: 1, Character: 15));
        Assert.NotNull(importedFunction);
        Assert.Equal(new HoverRange(1, 13, 1, 18), importedFunction.Range);
        Assert.Equal("function greet: (name: string) => string", importedFunction.PlainText);

        var aPath = workspace.PathOf("src/a.ts");
        File.WriteAllText(aPath, "export const value: string = \"changed\";\nexport function greet(name: boolean): boolean { return name; }\n");
        File.Delete(aPath);

        var afterDelete = await lease.HoverAsync(new HoverRequest(bPath, Line: 2, Character: 1));
        Assert.NotNull(afterDelete);
        Assert.Equal("value: number", afterDelete.PlainText);
        Assert.Equal(baselineDiagnostics, DescribeDiagnostics(analysis.Diagnostics));
    }

    [Fact]
    public async Task ConcurrentQueriesStaySerializedPerAnalysisAcrossGenerations()
    {
        using var workspace = new TemporaryWorkspace("cross-generation");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", SingleFileSource);
        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/main.ts", "const value: string = \"new\";\nvalue;\n");
        var request = new HoverRequest(workspace.PathOf("src/main.ts"), Line: 1, Character: 2);

        using var oldSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var newSnapshot = oldSnapshot.Update(overlay);
        using var oldAnalysis = await ProjectAnalysis.CreateAsync(oldSnapshot);
        using var newAnalysis = await ProjectAnalysis.CreateAsync(newSnapshot);
        using var oldLease = oldAnalysis.AcquireLease();
        using var newLease = newAnalysis.AcquireLease();

        var tasks = Enumerable.Range(0, 32)
            .Select(index => Task.Run(async () =>
                await (index % 2 == 0 ? oldLease : newLease).HoverAsync(request)))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        for (var index = 0; index < results.Length; index++)
        {
            Assert.NotNull(results[index]);
            Assert.Equal(index % 2 == 0 ? "value: number" : "value: string", results[index]!.PlainText);
        }

        Assert.Equal(1, oldAnalysis.GetDiagnostics().PeakConcurrentQueryCount);
        Assert.Equal(1, newAnalysis.GetDiagnostics().PeakConcurrentQueryCount);
        Assert.Equal(16, oldAnalysis.GetDiagnostics().CompletedQueryCount);
        Assert.Equal(16, newAnalysis.GetDiagnostics().CompletedQueryCount);
    }

    [Fact]
    public async Task QueryEnabledDiagnosticsMatchNormalCompilationForParallelEligibleModules()
    {
        using var workspace = new TemporaryWorkspace("diagnostic-parity");
        var files = Enumerable.Range(0, 6)
            .Select(index => $"src/m{index}.ts")
            .ToArray();
        workspace.Write("tsconfig.json", CreateConfig(files));
        for (var index = 0; index < files.Length; index++)
        {
            var source = index == 4
                ? "export const value: number = \"bad\";\n"
                : $"export const value: number = {index};\n";
            workspace.Write(files[index], source);
        }

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var normalDiagnostics = DescribeDiagnostics(snapshot.CompileSnapshot(emit: false).Diagnostics);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        var queryDiagnostics = DescribeDiagnostics(analysis.Diagnostics);

        Assert.Equal(normalDiagnostics, queryDiagnostics);
        Assert.Contains(
            normalDiagnostics,
            static diagnostic => diagnostic.Contains("|2322|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HoverUtf16MappingHandlesCjkCrlfSurrogatesAndInvalidCoordinates()
    {
        using var workspace = new TemporaryWorkspace("utf16-boundaries");
        const string source = "/*😀*/ const first: number = 1;\r\n/*中文*/ const second: string = \"x\";\nconst third: boolean = true;\n/*a😀b*/ first; second; third;\n";
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        var lines = source.Split('\n')
            .Select(static line => line.EndsWith('\r') ? line[..^1] : line)
            .ToArray();

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var firstStart = Utf16IndexOf(lines[0], "first");
        var first = await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: firstStart + 1));
        Assert.NotNull(first);
        Assert.Equal(new HoverRange(0, firstStart, 0, firstStart + 5), first.Range);
        Assert.Equal("first: number", first.PlainText);

        var emojiStart = Utf16IndexOf(lines[0], "😀");
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: emojiStart + 1)));
        Assert.NotNull(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: firstStart)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: firstStart + 5)));

        var secondStart = Utf16IndexOf(lines[1], "second");
        var second = await lease.HoverAsync(new HoverRequest(path, Line: 1, Character: secondStart + 2));
        Assert.NotNull(second);
        Assert.Equal(new HoverRange(1, secondStart, 1, secondStart + 6), second.Range);
        Assert.Equal("second: string", second.PlainText);

        var thirdStart = Utf16IndexOf(lines[2], "third");
        var third = await lease.HoverAsync(new HoverRequest(path, Line: 2, Character: thirdStart + 1));
        Assert.NotNull(third);
        Assert.Equal("third: boolean", third.PlainText);

        var useLine = lines[3];
        var firstUse = Utf16IndexOf(useLine, "first");
        var secondUse = Utf16IndexOf(useLine, "second");
        var firstUseHover = await lease.HoverAsync(new HoverRequest(path, Line: 3, Character: firstUse + 1));
        var secondUseHover = await lease.HoverAsync(new HoverRequest(path, Line: 3, Character: secondUse + 1));
        Assert.NotNull(firstUseHover);
        Assert.Equal("first: number", firstUseHover.PlainText);
        Assert.NotNull(secondUseHover);
        Assert.Equal("second: string", secondUseHover.PlainText);

        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: -1, Character: 0)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: -1)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 99, Character: 0)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: lines[0].Length)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: lines[0].Length + 1)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(string.Empty, Line: 0, Character: 0)));
        Assert.Null(await lease.HoverAsync(new HoverRequest("bad\0path.ts", Line: 0, Character: 0)));
    }

    [Fact]
    public async Task PostAcquireCreateCancellationAndPreCanceledHoverLeaveNoStickyState()
    {
        using var workspace = new TemporaryWorkspace("cancellation");
        var files = Enumerable.Range(0, 48)
            .Select(index => $"src/f{index}.ts")
            .ToArray();
        workspace.Write("tsconfig.json", CreateConfig(files));
        for (var index = 0; index < files.Length; index++)
        {
            workspace.Write(files[index], $"export const value{index}: number = {index};\n");
        }

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using (var cancellation = new CancellationTokenSource())
        using (var release = new ManualResetEventSlim(false))
        {
            var entered = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var checkpointHits = 0;
            void Observe(CompilationCheckpoint checkpoint)
            {
                if (!CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint))
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref checkpointHits, 1, 0) != 0)
                {
                    return;
                }

                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException("Project analysis cancellation checkpoint was not released.");
                }
            }

            var outerFileSystem = new MarkerFileSystem();
            using (CompilationFileSystem.Use(outerFileSystem, cancellation.Token, Observe))
            {
                var createTask = ProjectAnalysis.CreateAsync(snapshot, cancellation.Token);
                try
                {
                    var winner = await Task.WhenAny(entered.Task, createTask);
                    Assert.Same(entered.Task, winner);
                    Assert.False(
                        createTask.IsCompleted,
                        "Project analysis completed before reaching the cancellation checkpoint.");

                    cancellation.Cancel();
                    Assert.False(
                        createTask.IsCompleted,
                        "Project analysis completed while the cancellation checkpoint was held.");
                }
                finally
                {
                    release.Set();
                }

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => createTask);
                Assert.Equal(1, Volatile.Read(ref checkpointHits));
                Assert.Same(outerFileSystem, CompilationFileSystem.Current);
                Assert.Equal(cancellation.Token, CompilationFileSystem.CancellationToken);
            }
        }

        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposeRequested);

        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        var path = workspace.PathOf("src/f0.ts");
        var valueStart = Utf16IndexOf("export const value0: number = 0;", "value0");
        var request = new HoverRequest(path, Line: 0, Character: valueStart + 1);

        using (var preCanceled = new CancellationTokenSource())
        {
            preCanceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => lease.HoverAsync(request, preCanceled.Token));
        }

        Assert.Equal(1, snapshot.ActiveLeaseCount);
        var result = await lease.HoverAsync(request);
        Assert.NotNull(result);
        Assert.Equal("value0: number", result.PlainText);
    }

    [Fact]
    public async Task ConcurrentLeaseDisposalRacesWithHoverAndOwnerDisposalIsIdempotent()
    {
        using var workspace = new TemporaryWorkspace("dispose-races");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", SingleFileSource);
        var request = new HoverRequest(workspace.PathOf("src/main.ts"), Line: 1, Character: 2);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);

        for (var iteration = 0; iteration < 128; iteration++)
        {
            var lease = analysis.AcquireLease();
            var query = Task.Run(async () =>
            {
                try
                {
                    return await lease.HoverAsync(request);
                }
                catch (ObjectDisposedException)
                {
                    return null;
                }
            });
            lease.Dispose();

            var result = await query;
            Assert.True(result is null || result.PlainText == "value: number");
            Assert.Equal(1, snapshot.ActiveLeaseCount);
        }

        var sharedLease = analysis.AcquireLease();
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(sharedLease.Dispose)));
        Assert.True(sharedLease.IsDisposed);
        Assert.Equal(1, snapshot.ActiveLeaseCount);

        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(analysis.Dispose)));
        Assert.True(analysis.IsDisposed);
        Assert.False(snapshot.IsDisposed);

        analysis.Dispose();
        snapshot.Dispose();
        Assert.True(snapshot.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
    }

    [Fact]
    public async Task PublicQueryApiDoesNotExposeInternalSemanticObjectsAndDiagnosticsAreReadOnly()
    {
        var publicTypes = new[]
        {
            typeof(HoverRequest),
            typeof(HoverRange),
            typeof(HoverResult),
            typeof(ProjectAnalysisDiagnostics),
            typeof(ProjectAnalysis),
            typeof(ProjectAnalysisLease),
        };
        var forbiddenNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "SyntaxNode",
            "TsSymbol",
            "TsType",
            "Checker",
            "SemanticModel",
            "ModuleGraph",
            "CompilationResult",
            "FileCompilation",
            "IFileSystem",
            "SnapshotFileSystem",
            "JsonNode",
        };

        foreach (var type in publicTypes)
        {
            Assert.True(type.IsPublic, $"{type.Name} must remain public.");
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertBoundaryType(property.PropertyType, $"{type.Name}.{property.Name}");
            }

            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertBoundaryType(field.FieldType, $"{type.Name}.{field.Name}");
            }

            foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    AssertBoundaryType(parameter.ParameterType, $"{type.Name}..ctor({parameter.Name})");
                }
            }

            foreach (var method in type.GetMethods(
                         BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                AssertBoundaryType(method.ReturnType, $"{type.Name}.{method.Name}.Return");
                foreach (var parameter in method.GetParameters())
                {
                    AssertBoundaryType(parameter.ParameterType, $"{type.Name}.{method.Name}.{parameter.Name}");
                }
            }
        }

        void AssertBoundaryType(Type type, string location)
        {
            if (type.IsByRef || type.IsPointer || type.IsArray)
            {
                AssertBoundaryType(type.GetElementType()!, location);
                return;
            }

            if (type.IsGenericType)
            {
                foreach (var argument in type.GetGenericArguments())
                {
                    AssertBoundaryType(argument, location);
                }

                type = type.GetGenericTypeDefinition();
            }

            Assert.False(forbiddenNames.Contains(type.Name), $"Public API exposes {type.Name} at {location}.");
            var namespaces = type.Namespace is { } ns ? ns : string.Empty;
            Assert.False(
                namespaces.StartsWith("TypeScriptCS.Semantic", StringComparison.Ordinal) ||
                namespaces.StartsWith("TypeScriptCS.Syntax", StringComparison.Ordinal) ||
                namespaces.StartsWith("TypeScriptCS.Compilation", StringComparison.Ordinal),
                $"Public API exposes {type.FullName} at {location}.");
        }

        using var workspace = new TemporaryWorkspace("public-api");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", "const value: number = \"bad\";\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);

        Assert.NotEmpty(analysis.Diagnostics);
        var diagnostics = Assert.IsAssignableFrom<ICollection<Diagnostic>>(analysis.Diagnostics);
        Assert.True(diagnostics.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => diagnostics.Add(analysis.Diagnostics[0]));
    }

    private static SemaphoreSlim GetQueryGate(ProjectAnalysis analysis)
    {
        var gateField = typeof(ProjectAnalysis).GetField(
            "_queryGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(gateField);
        return Assert.IsType<SemaphoreSlim>(gateField.GetValue(analysis));
    }

    private sealed class MarkerFileSystem : IFileSystem
    {
        public bool FileExists(string path) => throw UnexpectedUse();

        public bool DirectoryExists(string path) => throw UnexpectedUse();

        public byte[] ReadAllBytes(string path) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateFiles(string directory) => throw UnexpectedUse();

        public IEnumerable<string> EnumerateDirectories(string directory) => throw UnexpectedUse();

        private static InvalidOperationException UnexpectedUse() =>
            new("The outer test file system must not be used during project analysis creation.");
    }

    private static int Utf16IndexOf(string line, string value)
    {
        var index = line.IndexOf(value, StringComparison.Ordinal);
        Assert.True(index >= 0, $"Expected '{value}' in '{line}'.");
        return index;
    }

    private static string CreateConfig(params string[] files)
    {
        var entries = string.Join(",\n", files.Select(static file => $"    \"{file}\""));
        return $$"""
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "lib": ["es2022"],
                "types": [],
                "strict": true,
                "noEmit": true
              },
              "files": [
            {{entries}}
              ]
            }
            """;
    }

    private static string[] DescribeDiagnostics(IEnumerable<Diagnostic> diagnostics) => diagnostics
        .Select(static diagnostic =>
            $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}")
        .Order(StringComparer.Ordinal)
        .ToArray();

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-project-analysis-regression",
                label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
