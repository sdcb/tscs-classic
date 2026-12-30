using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Session;
using TypeScriptCS.Text;
using System.Text.Json;

namespace TypeScriptCS.Tests;

public sealed class SessionBoundaryEdgeProbes
{
    [Fact]
    public void OverlayFileSystem_SynthesizesDirectoriesDeduplicatesAndHandlesRoot()
    {
        using var workspace = new TempWorkspace("overlay-dirs");
        var root = workspace.Root;
        var existing = Path.Combine(root, "existing");
        var a = Path.Combine(root, "a.ts");
        var b = Path.Combine(root, "b.ts");
        var keep = Path.Combine(root, "keep.ts");
        var inner = new MemoryFileSystem();
        inner.AddDirectory(root);
        inner.AddDirectory(existing);
        inner.AddFile(a, "disk-a");
        inner.AddFile(b, "disk-b");
        inner.AddFile(keep, "disk-keep");
        inner.AddEnumeratedFile(root, a);
        inner.AddEnumeratedFile(root, a);
        inner.AddEnumeratedFile(root, b);
        inner.AddEnumeratedFile(root, keep);
        inner.AddEnumeratedDirectory(root, existing);
        inner.AddEnumeratedDirectory(root, existing);

        var overlay = FileOverlay.Create()
            .WithFile(a, "overlay-a")
            .WithDelete(b)
            .WithFile(Path.Combine(root, "new", "deep", "c.ts"), "c")
            .WithFile(Path.Combine(existing, "d.ts"), "d")
            .WithFile(Path.Combine(root, "deleted-only", "x.ts"), "x")
            .WithDelete(Path.Combine(root, "deleted-only", "x.ts"));
        var fs = new OverlayFileSystem(inner, overlay, root);

        var files = fs.EnumerateFiles(root).ToArray();
        Assert.Equal(2, files.Length);
        Assert.Contains(files, path => PathComparer.Equals(path, a));
        Assert.Contains(files, path => PathComparer.Equals(path, keep));
        Assert.DoesNotContain(files, path => PathComparer.Equals(path, b));

        var directories = fs.EnumerateDirectories(root).ToArray();
        Assert.Equal(2, directories.Length);
        Assert.Contains(directories, path => PathComparer.Equals(path, existing));
        Assert.Contains(directories, path => PathComparer.Equals(path, Path.Combine(root, "new")));
        Assert.DoesNotContain(directories, path => PathComparer.Equals(path, Path.Combine(root, "deleted-only")));

        Assert.True(fs.DirectoryExists(Path.Combine(root, "new")));
        Assert.True(fs.DirectoryExists(Path.Combine(root, "new", "deep")));
        Assert.False(fs.DirectoryExists(Path.Combine(root, "deleted-only")));
        Assert.Equal([Path.Combine(root, "new", "deep")], fs.EnumerateDirectories(Path.Combine(root, "new")).ToArray());
        Assert.Equal([Path.Combine(root, "new", "deep", "c.ts")], fs.EnumerateFiles(Path.Combine(root, "new", "deep")).ToArray());
        Assert.Equal([Path.Combine(existing, "d.ts")], fs.EnumerateFiles(existing).ToArray());
        Assert.Equal("overlay-a", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes(a)));
        Assert.Equal("disk-keep", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes(keep)));

        var driveRoot = Path.GetPathRoot(root)!;
        var syntheticTop = Path.Combine(driveRoot, "__tscs_verifier_synthetic__");
        var syntheticFile = Path.Combine(driveRoot, "__tscs_verifier_root_file__.ts");
        var rootInner = new MemoryFileSystem();
        rootInner.AddDirectory(driveRoot);
        var rootOverlay = FileOverlay.Create()
            .WithFile(Path.Combine(syntheticTop, "nested", "x.ts"), "x")
            .WithFile(syntheticFile, "y");
        var rootFs = new OverlayFileSystem(rootInner, rootOverlay, driveRoot);
        Assert.Equal([syntheticTop], rootFs.EnumerateDirectories(driveRoot).ToArray(), PathComparer);
        Assert.Equal([syntheticFile], rootFs.EnumerateFiles(driveRoot).ToArray(), PathComparer);
        Assert.True(rootFs.DirectoryExists(syntheticTop));
        Assert.True(rootFs.DirectoryExists(Path.Combine(syntheticTop, "nested")));
    }

    [Fact]
    public async Task CompilationFileSystem_FlowsThroughParallelAndTasksAndRestoresEverywhere()
    {
        var physical = PhysicalFileSystem.Instance;
        Assert.Same(physical, CompilationFileSystem.Current);
        var outer = new MemoryFileSystem();
        var inner = new MemoryFileSystem();
        using var outerCancellation = new CancellationTokenSource();
        using var innerCancellation = new CancellationTokenSource();

        using (CompilationFileSystem.Use(outer, outerCancellation.Token))
        {
            Assert.Same(outer, CompilationFileSystem.Current);
            Assert.Equal(outerCancellation.Token, CompilationFileSystem.CancellationToken);

            using (CompilationFileSystem.Use(inner, innerCancellation.Token))
            {
                var observed = new bool[64];
                Parallel.For(0, observed.Length, index =>
                {
                    observed[index] = ReferenceEquals(CompilationFileSystem.Current, inner) &&
                        CompilationFileSystem.CancellationToken == innerCancellation.Token;
                    using var nested = CompilationFileSystem.Use(outer, outerCancellation.Token);
                    observed[index] &= ReferenceEquals(CompilationFileSystem.Current, outer) &&
                        CompilationFileSystem.CancellationToken == outerCancellation.Token;
                });
                Assert.All(observed, static value => Assert.True(value));
                Assert.Same(inner, CompilationFileSystem.Current);

                try
                {
                    using (CompilationFileSystem.Use(outer, outerCancellation.Token))
                    {
                        throw new InvalidOperationException("probe");
                    }
                }
                catch (InvalidOperationException)
                {
                }

                Assert.Same(inner, CompilationFileSystem.Current);
                Assert.Equal(innerCancellation.Token, CompilationFileSystem.CancellationToken);
            }

            Assert.Same(outer, CompilationFileSystem.Current);
            Assert.Equal(outerCancellation.Token, CompilationFileSystem.CancellationToken);

            var task = Task.Run(() =>
            {
                var inherited = ReferenceEquals(CompilationFileSystem.Current, outer);
                using (CompilationFileSystem.Use(inner, innerCancellation.Token))
                {
                    inherited &= ReferenceEquals(CompilationFileSystem.Current, inner);
                }

                return inherited && ReferenceEquals(CompilationFileSystem.Current, outer);
            });
            Assert.True(await task);
            Assert.Same(outer, CompilationFileSystem.Current);

            var threadObserved = false;
            var thread = new Thread(() => threadObserved = ReferenceEquals(CompilationFileSystem.Current, outer));
            thread.Start();
            thread.Join();
            Assert.True(threadObserved, "AsyncLocal did not flow into a manually created Thread");
        }

        Assert.Same(physical, CompilationFileSystem.Current);
        Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
    }

    [Fact]
    public void CompilationFileSystem_PreCanceledScopeSkipsFileSystemCalls()
    {
        var memory = new MemoryFileSystem();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using (CompilationFileSystem.Use(memory, cancellation.Token))
        {
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.FileExists("x.ts"));
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.DirectoryExists("dir"));
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.ReadAllBytes("x.ts"));
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.EnumerateFiles("dir"));
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.EnumerateDirectories("dir"));
        }

        Assert.Equal(0, memory.CallCount);
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public void CompilationFileSystem_ScopeDisposeIsIdempotentAndDoesNotClobberNestedScope()
    {
        var outer = new MemoryFileSystem();
        var inner = new MemoryFileSystem();
        var nested = new MemoryFileSystem();
        using (CompilationFileSystem.Use(outer))
        {
            var innerScope = CompilationFileSystem.Use(inner);
            innerScope.Dispose();
            Assert.Same(outer, CompilationFileSystem.Current);

            using (CompilationFileSystem.Use(nested))
            {
                innerScope.Dispose();
                Assert.Same(nested, CompilationFileSystem.Current);
            }

            Assert.Same(outer, CompilationFileSystem.Current);
        }

        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public async Task CompilationFileSystem_InheritedAmbientContextSurvivesParentScopeRelease()
    {
        var fileSystem = new MemoryFileSystem();
        using var cancellation = new CancellationTokenSource();
        using var syntaxCache = new SourceSyntaxCache();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedCheckpoints = 0;

        Action<CompilationCheckpoint> observe = _ => Interlocked.Increment(ref observedCheckpoints);

        Task<(
            bool SameFileSystem,
            bool SameToken,
            bool SameObserver,
            bool SameSyntaxCache,
            int ObservedCheckpoints,
            int CanceledChecks)> child;
        using (CompilationFileSystem.Use(fileSystem, cancellation.Token, observe))
        using (CompilationFileSystem.UseSyntaxCache(syntaxCache))
        {
            child = Task.Run(async () =>
            {
                entered.SetResult();
                await release.Task.ConfigureAwait(false);

                var sameFileSystem = ReferenceEquals(CompilationFileSystem.Current, fileSystem);
                var sameToken = CompilationFileSystem.CancellationToken == cancellation.Token;
                var sameObserver = ReferenceEquals(CompilationFileSystem.CurrentCheckpointObserver, observe);
                var sameSyntaxCache = ReferenceEquals(CompilationFileSystem.CurrentSyntaxCache, syntaxCache);
                var canceledChecks = 0;
                try
                {
                    CompilationFileSystem.CheckCancellation(CompilationCheckpoint.ModuleParse);
                }
                catch (OperationCanceledException)
                {
                    canceledChecks++;
                }

                try
                {
                    CompilationFileSystem.CheckSemanticCheckEntry();
                }
                catch (OperationCanceledException)
                {
                    canceledChecks++;
                }

                return (
                    sameFileSystem,
                    sameToken,
                    sameObserver,
                    sameSyntaxCache,
                    Volatile.Read(ref observedCheckpoints),
                    canceledChecks);
            });
            await entered.Task;
        }

        cancellation.Cancel();
        release.SetResult();
        var observed = await child;

        Assert.Equal(
            (true, true, true, true, 2, 2),
            (
                observed.SameFileSystem,
                observed.SameToken,
                observed.SameObserver,
                observed.SameSyntaxCache,
                observed.ObservedCheckpoints,
                observed.CanceledChecks));
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
        Assert.Equal(CancellationToken.None, CompilationFileSystem.CancellationToken);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task CompilationFileSystem_InheritedScopeIsIndependentOfUnrelatedActiveScopes()
    {
        var inherited = new MemoryFileSystem();
        var unrelated = new MemoryFileSystem();
        var childEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runChildFirstCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var childFirstCheckFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseChildSecondCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unrelatedEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseUnrelated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<(bool WhileUnrelatedActive, bool AfterUnrelatedReleased)> child;
        using (CompilationFileSystem.Use(inherited))
        {
            child = Task.Run(async () =>
            {
                childEntered.SetResult();
                await runChildFirstCheck.Task.ConfigureAwait(false);
                var whileActive = ReferenceEquals(CompilationFileSystem.Current, inherited);
                childFirstCheckFinished.SetResult();
                await releaseChildSecondCheck.Task.ConfigureAwait(false);
                var afterReleased = ReferenceEquals(CompilationFileSystem.Current, inherited);
                return (whileActive, afterReleased);
            });
            await childEntered.Task;
        }

        var unrelatedTask = Task.Run(async () =>
        {
            using var unrelatedScope = CompilationFileSystem.Use(unrelated);
            unrelatedEntered.SetResult();
            await releaseUnrelated.Task.ConfigureAwait(false);
        });
        await unrelatedEntered.Task;

        runChildFirstCheck.SetResult();
        await childFirstCheckFinished.Task;
        releaseUnrelated.SetResult();
        await unrelatedTask;
        releaseChildSecondCheck.SetResult();

        var observed = await child;
        Assert.True(observed.WhileUnrelatedActive);
        Assert.True(observed.AfterUnrelatedReleased);
        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public void SourceText_FromFileUsesAmbientFileSystemBoundary()
    {
        var path = Path.Combine(Path.GetTempPath(), "tscs-verifier-source-text", Guid.NewGuid().ToString("N"), "input.ts");
        var memory = new MemoryFileSystem();
        memory.AddDirectory(Path.GetDirectoryName(path)!);
        memory.AddFile(path, "export const fromOverlay = 1;\n");
        using (CompilationFileSystem.Use(memory))
        {
            var source = SourceText.FromFile(path);
            Assert.Equal("export const fromOverlay = 1;\n", source.ToString(0, source.Length));
            Assert.True(memory.CallCount > 0);
        }

        Assert.Same(PhysicalFileSystem.Instance, CompilationFileSystem.Current);
    }

    [Fact]
    public async Task ConcurrentSnapshotCreation_ExercisesRecordingFileSystemThreadSafety()
    {
        using var workspace = new TempWorkspace("create-race");
        const int sourceCount = 96;
        var files = Enumerable.Range(0, sourceCount).Select(static i => $"f{i}.ts").ToArray();
        var config = JsonSerializer.Serialize(new
        {
            compilerOptions = new
            {
                target = "es2022",
                module = "nodenext",
                moduleResolution = "nodenext",
                strict = true,
                noEmit = true,
            },
            files,
        });
        workspace.Write("tsconfig.json", config);
        workspace.Write("package.json", "{\"type\":\"module\"}\n");
        for (var index = 0; index < sourceCount; index++)
        {
            workspace.Write($"f{index}.ts", $"export const value{index}: number = {index};\n");
        }

        var expectedPaths = new[] { workspace.PathOf("tsconfig.json"), workspace.PathOf("package.json") }
            .Concat(files.Select(workspace.PathOf))
            .ToArray();
        var jobs = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var iteration = 0; iteration < 3; iteration++)
            {
                using var snapshot = ProjectSnapshot.Create(workspace.Root);
                var missing = expectedPaths.Where(path => !snapshot.Files.ContainsKey(path)).ToArray();
                if (missing.Length != 0)
                {
                    throw new InvalidOperationException(
                        $"Recording lost files: captured={snapshot.Files.Count}, missing={string.Join(", ", missing.Select(Path.GetFileName))}");
                }

                if (snapshot.Project.SourceFiles.Count != sourceCount)
                {
                    throw new InvalidOperationException(
                        $"Source list corrupted: count={snapshot.Project.SourceFiles.Count}");
                }
            }
        })).ToArray();

        await Task.WhenAll(jobs);
    }

    [Fact]
    public async Task ConcurrentCompiles_DifferentOverlaysAndSameSnapshotStayIsolated()
    {
        using var workspace = new TempWorkspace("compile-race");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const value: number = 1;\n");
        var goodOverlay = FileOverlay.Create().WithFile("main.ts", "export const value: number = 2;\n");
        var badOverlay = FileOverlay.Create().WithFile("main.ts", "export const value: number = \"bad\";\n");
        using var good = ProjectSnapshot.Create(workspace.Root, goodOverlay);
        using var bad = ProjectSnapshot.Create(workspace.Root, badOverlay);

        var jobs = Enumerable.Range(0, 24).Select(async index =>
        {
            var snapshot = index % 3 == 0 ? bad : good;
            var result = await snapshot.CompileAsync(emit: false);
            if (index % 3 == 0)
            {
                Assert.Contains(result.Diagnostics, static d => d.Code == 2322);
                Assert.Contains("bad", result.Files.Single().Source.ToString(0, result.Files.Single().Source.Length));
            }
            else
            {
                Assert.False(result.HasErrors);
                Assert.Contains("2", result.Files.Single().Source.ToString(0, result.Files.Single().Source.Length));
            }
        }).ToArray();

        await Task.WhenAll(jobs);
    }

    [Fact]
    public async Task ConcurrentEmit_DifferentSnapshotsWriteOnlyTheirOwnOutDirsAndContent()
    {
        using var workspace = new TempWorkspace("emit-race");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"esnext","strict":true,"outDir":"base-out"},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "export const value = 0;\n");
        var snapshots = new List<ProjectSnapshot>();
        try
        {
            for (var index = 0; index < 8; index++)
            {
                var overlayConfig = JsonSerializer.Serialize(new
                {
                    compilerOptions = new
                    {
                        target = "es2022",
                        module = "esnext",
                        strict = true,
                        outDir = $"out-{index}",
                    },
                    files = new[] { "main.ts" },
                });
                var overlay = FileOverlay.Create(workspace.Root)
                    .WithFile("tsconfig.json", overlayConfig)
                    .WithFile("main.ts", $"export const value = {index};\n");
                snapshots.Add(ProjectSnapshot.Create(workspace.Root, overlay));
            }

            await Task.WhenAll(snapshots.Select(async (snapshot, index) =>
            {
                var result = await snapshot.CompileAsync(emit: true);
                Assert.False(result.HasErrors, string.Join(" | ", result.Diagnostics.Select(static d => $"TS{d.Code}: {d.Message}")));
                var output = File.ReadAllText(workspace.PathOf($"out-{index}/main.js"));
                Assert.Contains($"value = {index}", output);
                for (var other = 0; other < snapshots.Count; other++)
                {
                    if (other != index)
                    {
                        Assert.DoesNotContain($"value = {other}", output);
                    }
                }
            }));
            Assert.False(Directory.Exists(workspace.PathOf("base-out")));
        }
        finally
        {
            foreach (var snapshot in snapshots)
            {
                snapshot.Dispose();
            }
        }
    }

    [Fact]
    public async Task PackageJsonOverlay_ChangesActualNodeNextEmit()
    {
        using var workspace = new TempWorkspace("package-emit");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","outDir":"cjs-out"},"files":["main.ts"]}
            """);
        workspace.Write("package.json", "{\"type\":\"commonjs\"}\n");
        workspace.Write("main.ts", "export const value: number = 1;\n");
        using var baseSnapshot = ProjectSnapshot.Create(workspace.Root);
        var commonJsResult = await baseSnapshot.CompileAsync(emit: true);
        Assert.False(commonJsResult.HasErrors);
        var commonJsOutput = File.ReadAllText(workspace.PathOf("cjs-out/main.js"));
        Assert.Contains("exports.value", commonJsOutput);

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("package.json", "{\"type\":\"module\"}\n")
            .WithFile("tsconfig.json", """
                {"compilerOptions":{"target":"es2022","module":"nodenext","moduleResolution":"nodenext","outDir":"esm-out"},"files":["main.ts"]}
                """);
        using var esmSnapshot = baseSnapshot.Update(overlay);
        var esmResult = await esmSnapshot.CompileAsync(emit: true);
        Assert.False(esmResult.HasErrors);
        var esmOutput = File.ReadAllText(workspace.PathOf("esm-out/main.js"));
        Assert.Contains("export const value", esmOutput);
        Assert.DoesNotContain("exports.value", esmOutput);
        Assert.False(Directory.Exists(workspace.PathOf("base-out")));

        var baseAgain = await baseSnapshot.CompileAsync(emit: true);
        Assert.False(baseAgain.HasErrors);
        Assert.Contains("exports.value", File.ReadAllText(workspace.PathOf("cjs-out/main.js")));
    }

    [Fact]
    public async Task ConcurrentDeclarationEmit_JsonShapesDoNotShareCaches()
    {
        using var workspace = new TempWorkspace("decl-json");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"target":"es2022","module":"esnext","moduleResolution":"bundler","strict":true,"resolveJsonModule":true,"esModuleInterop":true,"declaration":true,"emitDeclarationOnly":true,"outDir":"base-out"},"files":["main.ts"]}
            """);
        workspace.Write("main.ts", "import data from \"./data.json\";\nexport const n = data.value;\n");
        workspace.Write("data.json", "{\"value\":1}\n");
        var numberOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("tsconfig.json", """
                {"compilerOptions":{"target":"es2022","module":"esnext","moduleResolution":"bundler","strict":true,"resolveJsonModule":true,"esModuleInterop":true,"declaration":true,"emitDeclarationOnly":true,"outDir":"decl-number"},"files":["main.ts"]}
                """)
            .WithFile("data.json", "{\"value\":1}\n");
        var stringOverlay = numberOverlay.WithFile(
            "tsconfig.json",
            """
            {"compilerOptions":{"target":"es2022","module":"esnext","moduleResolution":"bundler","strict":true,"resolveJsonModule":true,"esModuleInterop":true,"declaration":true,"emitDeclarationOnly":true,"outDir":"decl-string"},"files":["main.ts"]}
            """)
            .WithFile("data.json", "{\"value\":\"text\"}\n");
        using var numberSnapshot = ProjectSnapshot.Create(workspace.Root, numberOverlay);
        using var stringSnapshot = ProjectSnapshot.Create(workspace.Root, stringOverlay);

        var results = await Task.WhenAll(
            numberSnapshot.CompileAsync(emit: true),
            stringSnapshot.CompileAsync(emit: true));
        Assert.All(results, static result => Assert.False(result.HasErrors));
        var numberDeclaration = File.ReadAllText(workspace.PathOf("decl-number/main.d.ts"));
        var stringDeclaration = File.ReadAllText(workspace.PathOf("decl-string/main.d.ts"));
        Assert.Contains("number", numberDeclaration);
        Assert.Contains("string", stringDeclaration);
        Assert.NotEqual(numberDeclaration, stringDeclaration);
        Assert.False(Directory.Exists(workspace.PathOf("base-out")));
    }

    [Fact]
    public async Task RelativeAndCaseVariantProjectPaths_ResolveToSameSnapshot()
    {
        using var workspace = new TempWorkspace("relative-path");
        workspace.Write("tsconfig.json", "{\"compilerOptions\":{\"strict\":true,\"noEmit\":true},\"files\":[\"main.ts\"]}");
        workspace.Write("main.ts", "export const value: number = 1;\n");
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, workspace.Root);
        using var relativeSnapshot = ProjectSnapshot.Create(relative);
        Assert.True(Path.IsPathFullyQualified(relativeSnapshot.ProjectPath));
        Assert.True(Path.IsPathFullyQualified(relativeSnapshot.ProjectDirectory));
        Assert.False((await relativeSnapshot.CompileAsync(emit: false)).HasErrors);

        if (OperatingSystem.IsWindows())
        {
            using var caseVariant = ProjectSnapshot.Create(workspace.Root.ToUpperInvariant());
            Assert.False((await caseVariant.CompileAsync(emit: false)).HasErrors);
            Assert.True(caseVariant.FileSystem.FileExists(workspace.PathOf("MAIN.TS")));
        }
    }

    [Fact]
    public async Task LiteralBracketDirectory_CasingIsNormalizedToDiskSpelling()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TempWorkspace("literal-bracket-path");
        workspace.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true},"files":["SRC[1]/main.ts"]}
            """);
        workspace.Write("src[1]/main.ts", "export const value: number = 1;\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);

        Assert.Equal(workspace.PathOf("src[1]/main.ts"), Assert.Single(snapshot.Project.SourceFiles));
        Assert.False((await snapshot.CompileAsync(emit: false)).HasErrors);
    }

    [Fact]
    public void CreateMissingProject_ThrowsFileNotFound()
    {
        var missing = Path.Combine(Path.GetTempPath(), "tscs-session-verifier", "missing", Guid.NewGuid().ToString("N"), "tsconfig.json");
        var exception = Assert.Throws<FileNotFoundException>(() => ProjectSnapshot.Create(missing));
        Assert.Equal(missing, exception.FileName, ignoreCase: OperatingSystem.IsWindows());
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace(string label)
        {
            Root = Path.Combine(Path.GetTempPath(), "tscs-session-verifier", label, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.GetFullPath(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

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
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class MemoryFileSystem : IFileSystem
    {
        private static readonly StringComparer Comparer =
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        private readonly Dictionary<string, byte[]> _files = new(Comparer);
        private readonly HashSet<string> _directories = new(Comparer);
        private readonly Dictionary<string, List<string>> _fileChildren = new(Comparer);
        private readonly Dictionary<string, List<string>> _directoryChildren = new(Comparer);
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public void AddDirectory(string path)
        {
            var full = NormalizeDirectory(path);
            _directories.Add(full);
        }

        public void AddFile(string path, string content)
        {
            var full = Path.GetFullPath(path);
            _files[full] = System.Text.Encoding.UTF8.GetBytes(content);
            var directory = NormalizeDirectory(Path.GetDirectoryName(full)!);
            _directories.Add(directory);
            if (!_fileChildren.TryGetValue(directory, out var children))
            {
                _fileChildren[directory] = children = [];
            }

            children.Add(full);
        }

        public void AddEnumeratedFile(string directory, string file)
        {
            var key = NormalizeDirectory(directory);
            if (!_fileChildren.TryGetValue(key, out var children))
            {
                _fileChildren[key] = children = [];
            }

            children.Add(Path.GetFullPath(file));
        }

        public void AddEnumeratedDirectory(string directory, string child)
        {
            var key = NormalizeDirectory(directory);
            if (!_directoryChildren.TryGetValue(key, out var children))
            {
                _directoryChildren[key] = children = [];
            }

            children.Add(Path.GetFullPath(child));
        }

        public bool FileExists(string path)
        {
            Interlocked.Increment(ref _callCount);
            return _files.ContainsKey(Path.GetFullPath(path));
        }

        public bool DirectoryExists(string path)
        {
            Interlocked.Increment(ref _callCount);
            return _directories.Contains(NormalizeDirectory(path));
        }

        public byte[] ReadAllBytes(string path)
        {
            Interlocked.Increment(ref _callCount);
            if (_files.TryGetValue(Path.GetFullPath(path), out var bytes))
            {
                return (byte[])bytes.Clone();
            }

            throw new FileNotFoundException("Missing memory file", path);
        }

        public IEnumerable<string> EnumerateFiles(string directory)
        {
            Interlocked.Increment(ref _callCount);
            return _fileChildren.TryGetValue(NormalizeDirectory(directory), out var children)
                ? children.ToArray()
                : [];
        }

        public IEnumerable<string> EnumerateDirectories(string directory)
        {
            Interlocked.Increment(ref _callCount);
            return _directoryChildren.TryGetValue(NormalizeDirectory(directory), out var children)
                ? children.ToArray()
                : [];
        }

        private static string NormalizeDirectory(string path) =>
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
