using System.Runtime.CompilerServices;
using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class IncrementalSyntaxReuseVerifierTests
{
    private const string ConfigNoEmit = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    private const string ConfigJsonNoEmit = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[],"resolveJsonModule":true,"esModuleInterop":true},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task DefaultPath_DoesNotInstallCacheOrReuseSyntax()
    {
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        using var workspace = new TempWorkspace("d2-reuse-verifier-default");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var first = await snapshot.CompileAsync(emit: false);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        var second = await snapshot.CompileAsync(emit: false);

        var firstMain = FindFile(first, "main.ts");
        var secondMain = FindFile(second, "main.ts");
        Assert.NotSame(firstMain.Source, secondMain.Source);
        Assert.NotSame(firstMain.Syntax, secondMain.Syntax);

        using var session = new SyntaxReuseSession();
        using var cachedSnapshot = session.CreateSnapshot(workspace.Root);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        var cachedFirst = await session.CompileAsync(cachedSnapshot, emit: false);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        var cachedSecond = await session.CompileAsync(cachedSnapshot, emit: false);

        Assert.Same(FindFile(cachedFirst, "main.ts").Syntax, FindFile(cachedSecond, "main.ts").Syntax);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public void CacheKeys_TrackExactPathFlagsAndRawBytes()
    {
        var fileSystem = new MemoryFileSystem();
        using var cache = new SourceSyntaxCache();
        using var generation = cache.BeginGeneration();

        const string text = "export const value: string = \"é\";\n";
        var expectedBytes = Encoding.UTF8.GetBytes(text);
        var root = Path.Combine(Path.GetTempPath(), "tscs-d2-reuse-verifier-virtual");
        var path = Path.Combine(root, "Case.ts");
        var differentCasePath = Path.Combine(root, "case.ts");

        fileSystem.SetFile(path, expectedBytes);
        var first = ParseWithCache(cache, fileSystem, path);
        Assert.False(first.Hit);
        Assert.Empty(first.Diagnostics);
        Assert.Equal(path, first.Source.FilePath);
        Assert.Equal(expectedBytes, first.Source.Bytes.ToArray());

        var second = ParseWithCache(cache, fileSystem, path);
        Assert.True(second.Hit);
        Assert.Same(first.Source, second.Source);
        Assert.Same(first.Syntax, second.Syntax);
        Assert.Empty(second.Diagnostics);
        Assert.Equal(1, cache.EntryCount);

        fileSystem.SetFile(differentCasePath, Encoding.UTF8.GetBytes("export const other = 1;\n"));
        var differentCase = ParseWithCache(cache, fileSystem, differentCasePath);
        Assert.False(differentCase.Hit);
        Assert.Equal(differentCasePath, differentCase.Source.FilePath);
        Assert.Equal(2, cache.EntryCount);

        var rawVariants = new[]
        {
            Prepend(expectedBytes, [0xEF, 0xBB, 0xBF]),
            EncodeUtf16WithBom(text, littleEndian: true),
            EncodeUtf16WithBom(text, littleEndian: false),
        };
        foreach (var rawBytes in rawVariants)
        {
            fileSystem.SetFile(path, rawBytes);
            var parsed = ParseWithCache(cache, fileSystem, path);
            Assert.False(parsed.Hit);
            Assert.Empty(parsed.Diagnostics);
            Assert.Equal(expectedBytes, parsed.Source.Bytes.ToArray());

            var repeated = ParseWithCache(cache, fileSystem, path);
            Assert.True(repeated.Hit);
            Assert.Same(parsed.Source, repeated.Source);
            Assert.Same(parsed.Syntax, repeated.Syntax);
        }

        // Distinct malformed encodings can decode to the same replacement character; the raw
        // bytes must still be part of the key so the old AST is not reused.
        var loneHighSurrogate = new byte[] { 0xFF, 0xFE, 0x00, 0xD8 };
        var loneLowSurrogate = new byte[] { 0xFF, 0xFE, 0x00, 0xDC };
        fileSystem.SetFile(path, loneHighSurrogate);
        var malformedHigh = ParseWithCache(cache, fileSystem, path);
        Assert.False(malformedHigh.Hit);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBD }, malformedHigh.Source.Bytes.ToArray());

        fileSystem.SetFile(path, loneLowSurrogate);
        var malformedLow = ParseWithCache(cache, fileSystem, path);
        Assert.False(malformedLow.Hit);
        Assert.Equal(new byte[] { 0xEF, 0xBF, 0xBD }, malformedLow.Source.Bytes.ToArray());
        Assert.NotSame(malformedHigh.Source, malformedLow.Source);

        var decoratorPath = Path.Combine(root, "decorator.ts");
        fileSystem.SetFile(
            decoratorPath,
            Encoding.UTF8.GetBytes("@dec class C { constructor(@dec x: number) {} }\n"));
        var decoratorsOff = ParseWithCache(cache, fileSystem, decoratorPath, experimentalDecorators: false);
        Assert.False(decoratorsOff.Hit);
        Assert.True(ParseWithCache(cache, fileSystem, decoratorPath, experimentalDecorators: false).Hit);

        var decoratorsOn = ParseWithCache(cache, fileSystem, decoratorPath, experimentalDecorators: true);
        Assert.False(decoratorsOn.Hit);
        Assert.NotSame(decoratorsOff.Source, decoratorsOn.Source);
        Assert.NotSame(decoratorsOff.Syntax, decoratorsOn.Syntax);

        var jsonModePath = Path.Combine(root, "payload.ts");
        fileSystem.SetFile(jsonModePath, Encoding.UTF8.GetBytes("{\"value\":1}\n"));
        var sourceMode = ParseWithCache(cache, fileSystem, jsonModePath, isJson: false);
        Assert.False(sourceMode.Hit);
        Assert.True(ParseWithCache(cache, fileSystem, jsonModePath, isJson: false).Hit);

        var jsonMode = ParseWithCache(cache, fileSystem, jsonModePath, isJson: true);
        Assert.False(jsonMode.Hit);
        Assert.NotSame(sourceMode.Source, jsonMode.Source);
        Assert.NotSame(jsonMode.Source, jsonMode.Syntax.Source);

        var jsonModeRepeat = ParseWithCache(cache, fileSystem, jsonModePath, isJson: true);
        Assert.True(jsonModeRepeat.Hit);
        Assert.Same(jsonMode.Source, jsonModeRepeat.Source);
        Assert.Same(jsonMode.Syntax, jsonModeRepeat.Syntax);
    }

    [Fact]
    public void CacheKeys_DoNotHitMissingFilesAndPreserveCachedEntry()
    {
        var fileSystem = new MemoryFileSystem();
        using var cache = new SourceSyntaxCache();
        using var generation = cache.BeginGeneration();
        var path = Path.Combine(Path.GetTempPath(), "tscs-d2-reuse-verifier-virtual", "missing.ts");
        var bytes = Encoding.UTF8.GetBytes("export const ok = 1;\n");
        fileSystem.SetFile(path, bytes);

        var first = ParseWithCache(cache, fileSystem, path);
        Assert.False(first.Hit);
        var statsBeforeMissingRead = cache.Stats;

        fileSystem.Remove(path);
        Assert.Throws<FileNotFoundException>(() => ParseWithCache(cache, fileSystem, path));
        Assert.Equal(statsBeforeMissingRead, cache.Stats);

        fileSystem.SetFile(path, bytes);
        var restored = ParseWithCache(cache, fileSystem, path);
        Assert.True(restored.Hit);
        Assert.Same(first.Source, restored.Source);
        Assert.Same(first.Syntax, restored.Syntax);
    }

    [Fact]
    public void CacheEntries_DoNotAliasMutableFileSystemBuffers()
    {
        var path = Path.Combine(Path.GetTempPath(), "tscs-d2-reuse-verifier-virtual", "mutable.ts");
        var original = Encoding.UTF8.GetBytes("export const value = 1;\n");
        var replacement = Encoding.UTF8.GetBytes("export const value = 2;\n");
        Assert.Equal(original.Length, replacement.Length);

        var mutableBuffer = (byte[])original.Clone();
        var fileSystem = new MemoryFileSystem(returnSharedArrays: true);
        fileSystem.SetOwnedBuffer(path, mutableBuffer);
        using var cache = new SourceSyntaxCache();
        using var generation = cache.BeginGeneration();

        var first = ParseWithCache(cache, fileSystem, path);
        Assert.False(first.Hit);
        Assert.Equal(original, first.Source.Bytes.ToArray());

        Array.Copy(replacement, mutableBuffer, replacement.Length);
        Assert.Equal(original, first.Source.Bytes.ToArray());
        Assert.Equal(original, first.Syntax.Source.Bytes.ToArray());

        var second = ParseWithCache(cache, fileSystem, path);
        Assert.False(second.Hit);
        Assert.Equal(replacement, second.Source.Bytes.ToArray());
        Assert.Equal(original, first.Source.Bytes.ToArray());
        Assert.Equal(original, first.Syntax.Source.Bytes.ToArray());
    }

    [Fact]
    public async Task SyntaxReuseSession_PreservesParseAndJsonDiagnosticsWithoutAccumulation()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-parse-json");
        workspace.Write("tsconfig.json", ConfigJsonNoEmit);
        workspace.Write("src/broken.ts", "export const = ;\n");
        workspace.Write("src/bad.json", "{\"value\" 1}\n");
        workspace.Write("src/good.json", "{\"value\": 41}\n");
        workspace.Write(
            "src/main.ts",
            "import good from \"./good.json\";\nimport bad from \"./bad.json\";\nexport const total: number = good.value + (bad as any).value;\n");

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snapshot0, emit: false);
        Assert.Contains(result0.Diagnostics, static diagnostic =>
            diagnostic.FilePath.EndsWith("broken.ts", StringComparison.Ordinal) && diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains(result0.Diagnostics, static diagnostic =>
            diagnostic.FilePath.EndsWith("bad.json", StringComparison.Ordinal) && diagnostic.Severity == DiagnosticSeverity.Error);

        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        var coldResult0 = await cold0.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0));

        var result0Again = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0Again));
        var main0 = FindFile(result0, "main.ts");

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/broken.ts", "export const fixed = 1;\n")
            .WithFile("src/bad.json", "{\"value\": 2}\n");
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        var result1 = await session.CompileAsync(snapshot1, emit: false);
        Assert.DoesNotContain(result1.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var main1 = FindFile(result1, "main.ts");
        Assert.Same(main0.Source, main1.Source);
        Assert.Same(main0.Syntax, main1.Syntax);

        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult1 = await cold1.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult1), DiagnosticSignature(result1));

        var result0Restored = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0Restored));
    }

    [Fact]
    public async Task SyntaxReuseSession_PreservesExpectErrorSuppressionAndUnusedDirectives()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-expect-error");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write(
            "src/suppressed.ts",
            """
            abstract class Example {
              // @ts-expect-error 'accessor' modifier cannot be used with 'declare' modifier.
              declare accessor value: number;
            }
            """);
        workspace.Write("src/semantic.ts", "// @ts-expect-error\nexport const wrong: number = \"bad\";\n");
        workspace.Write("src/unused.ts", "// @ts-expect-error\nexport const ok: number = 1;\n");
        workspace.Write("src/other.ts", "export const tag = 1;\n");

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snapshot0, emit: false);
        Assert.Contains(result0.Diagnostics, static diagnostic =>
            diagnostic.FilePath.EndsWith("unused.ts", StringComparison.Ordinal) && diagnostic.Code == 2578);
        Assert.DoesNotContain(result0.Diagnostics, static diagnostic =>
            diagnostic.FilePath.EndsWith("semantic.ts", StringComparison.Ordinal));
        Assert.DoesNotContain(result0.Diagnostics, static diagnostic =>
            diagnostic.FilePath.EndsWith("suppressed.ts", StringComparison.Ordinal));

        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        var coldResult0 = await cold0.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0));
        var result0Again = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0Again));

        var suppressed0 = FindFile(result0, "suppressed.ts");
        var semantic0 = FindFile(result0, "semantic.ts");
        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/other.ts", "export const tag = 2;\n");
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        var result1 = await session.CompileAsync(snapshot1, emit: false);
        Assert.Same(suppressed0.Syntax, FindFile(result1, "suppressed.ts").Syntax);
        Assert.Same(semantic0.Syntax, FindFile(result1, "semantic.ts").Syntax);

        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult1 = await cold1.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult1), DiagnosticSignature(result1));
    }

    [Fact]
    public async Task SyntaxReuseSession_HandlesDeepNestingAndReusesParsedSyntax()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-deep");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        const int nesting = 600;
        workspace.Write(
            "src/deep.ts",
            "export const deep = " + new string('(', nesting) + "1" + new string(')', nesting) + ";\n");
        workspace.Write("src/main.ts", "import { deep } from \"./deep\";\nexport const total: number = deep + 1;\n");
        workspace.Write("src/other.ts", "export const tag = 1;\n");

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snapshot0, emit: false);
        Assert.DoesNotContain(result0.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        var coldResult0 = await cold0.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0));
        var deep0 = FindFile(result0, "deep.ts");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/other.ts", "export const tag = 2;\n");
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        var result1 = await session.CompileAsync(snapshot1, emit: false);
        var deep1 = FindFile(result1, "deep.ts");
        Assert.Same(deep0.Source, deep1.Source);
        Assert.Same(deep0.Syntax, deep1.Syntax);

        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult1 = await cold1.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult1), DiagnosticSignature(result1));
    }

    [Fact]
    public async Task SyntaxReuseSession_CancellationAndObserverExceptionsLeaveCacheReusable()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-cancellation");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/a.ts", "export const value = 1;\n");
        workspace.Write("src/main.ts", "import { value } from \"./a\";\nexport const total: number = value + 1;\n");

        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        var coldResult0 = await cold0.CompileAsync(emit: false);

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);

        using var cancellation = new CancellationTokenSource();
        var cts = cancellation;
        var observedCheckpoint = 0;
        var cancellationScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            checkpoint =>
            {
                if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint) &&
                    Interlocked.Exchange(ref observedCheckpoint, 1) == 0)
                {
                    cts.Cancel();
                }
            });
        try
        {
            var canceledTask = session.CompileAsync(snapshot0, emit: false, cancellation.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledTask);
        }
        finally
        {
            cancellationScope.Dispose();
        }

        Assert.Equal(1, Volatile.Read(ref observedCheckpoint));
        Assert.Equal(2, session.Cache.EntryCount);

        var recovered0 = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(recovered0));
        Assert.True(session.Cache.HitCount >= 2);

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/a.ts", "export const value = 2;\n");
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult1 = await cold1.CompileAsync(emit: false);

        var exceptionScope = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            _ => throw new InvalidOperationException("synthetic checkpoint failure"));
        try
        {
            var failedTask = session.CompileAsync(snapshot1, emit: false);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failedTask);
        }
        finally
        {
            exceptionScope.Dispose();
        }

        Assert.Equal(2, session.Cache.EntryCount);
        var recovered1 = await session.CompileAsync(snapshot1, emit: false);
        Assert.Equal(DiagnosticSignature(coldResult1), DiagnosticSignature(recovered1));
    }

    [Fact]
    public async Task SyntaxReuseSession_PrunesDeletedFilesAndDoesNotRetainPriorVersion()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-prune");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/a.ts", "export const a = 1;\n");
        workspace.Write("src/b.ts", "export const b = 2;\n");
        workspace.Write("src/c.ts", "export const c = 3;\n");

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(3, session.Cache.EntryCount);
        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        var coldResult0 = await cold0.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0));

        var overlay = FileOverlay.Create(workspace.Root).WithDelete("src/c.ts");
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        var result1 = await session.CompileAsync(snapshot1, emit: false);
        Assert.Equal(2, session.Cache.EntryCount);
        Assert.DoesNotContain(result1.Files, static file => file.Source.FilePath.EndsWith("c.ts", StringComparison.Ordinal));
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var coldResult1 = await cold1.CompileAsync(emit: false);
        Assert.Equal(DiagnosticSignature(coldResult1), DiagnosticSignature(result1));

        var missesBeforeOldSnapshot = session.Cache.MissCount;
        var result0Again = await session.CompileAsync(snapshot0, emit: false);
        Assert.Equal(3, session.Cache.EntryCount);
        Assert.True(session.Cache.MissCount > missesBeforeOldSnapshot);
        Assert.Equal(DiagnosticSignature(coldResult0), DiagnosticSignature(result0Again));
    }

    [Fact]
    public async Task SyntaxReuseSession_DisposeDropsEntriesAndRejectsFurtherUse()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-dispose");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");

        var session = new SyntaxReuseSession();
        using var snapshot = session.CreateSnapshot(workspace.Root);
        var cachedResult = await session.CompileAsync(snapshot, emit: false);
        Assert.Equal(1, session.Cache.EntryCount);
        var cachedMain = FindFile(cachedResult, "main.ts");

        session.Dispose();
        session.Dispose();
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.Equal(0, session.Cache.Stats.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.CompileAsync(snapshot, emit: false));
        Assert.Throws<ObjectDisposedException>(() => session.CompileSnapshot(snapshot, emit: false));
        Assert.Throws<ObjectDisposedException>(() => session.CreateSnapshot(workspace.Root));
        Assert.Throws<ObjectDisposedException>(() => session.UpdateSnapshot(snapshot));

        var fallback = await snapshot.CompileAsync(emit: false);
        Assert.NotSame(cachedMain.Syntax, FindFile(fallback, "main.ts").Syntax);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public void SyntaxReuseSession_CreateSnapshotFailureRestoresScopeAndCacheState()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-create-failure");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");

        using var session = new SyntaxReuseSession();
        Assert.Throws<ArgumentNullException>(() => session.CreateSnapshot(null!));
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.Equal(0, session.Cache.EntryCount);

        using var snapshot = session.CreateSnapshot(workspace.Root);
        var result = session.CompileSnapshot(snapshot, emit: false);
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.Equal(1, session.Cache.EntryCount);
    }

    [Fact]
    public void SourceSyntaxCache_ConcurrentGenerationsDoNotPruneActiveEntries()
    {
        var fileSystem = new MemoryFileSystem();
        var root = Path.Combine(Path.GetTempPath(), "tscs-d2-reuse-verifier-virtual");
        var a = Path.Combine(root, "a.ts");
        var b = Path.Combine(root, "b.ts");
        fileSystem.SetFile(a, Encoding.UTF8.GetBytes("export const a = 1;\n"));
        fileSystem.SetFile(b, Encoding.UTF8.GetBytes("export const b = 2;\n"));
        using var cache = new SourceSyntaxCache();

        using (cache.BeginGeneration())
        {
            Assert.False(ParseWithCache(cache, fileSystem, a).Hit);
            Assert.False(ParseWithCache(cache, fileSystem, b).Hit);
        }

        Assert.Equal(2, cache.EntryCount);

        using (cache.BeginGeneration())
        {
            Assert.True(ParseWithCache(cache, fileSystem, a).Hit);

            using (cache.BeginGeneration())
            {
                Assert.True(ParseWithCache(cache, fileSystem, b).Hit);
            }

            var outerStillActive = ParseWithCache(cache, fileSystem, a);
            Assert.True(
                outerStillActive.Hit,
                "An inner generation pruned an entry touched by another still-active generation.");
        }

        Assert.Equal(2, cache.EntryCount);

        using (cache.BeginGeneration())
        {
            Assert.True(ParseWithCache(cache, fileSystem, a).Hit);
        }

        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public void SourceSyntaxCache_RequiresActiveGenerationForLookups()
    {
        var fileSystem = new MemoryFileSystem();
        var path = Path.Combine(Path.GetTempPath(), "tscs-d2-reuse-verifier-virtual", "unguarded.ts");
        fileSystem.SetFile(path, Encoding.UTF8.GetBytes("export const value = 1;\n"));
        using var cache = new SourceSyntaxCache();
        using var fileScope = CompilationFileSystem.Use(fileSystem);
        using var cacheScope = CompilationFileSystem.UseSyntaxCache(cache);
        var diagnostics = new DiagnosticBag();

        Assert.Throws<InvalidOperationException>(() =>
        {
            cache.TryParseModule(path, false, false, diagnostics, out _, out _);
        });
        Assert.Equal(0, cache.EntryCount);
        Assert.Equal(0, cache.MissCount);

        using (cache.BeginGeneration())
        {
            Assert.False(ParseWithCache(cache, fileSystem, path).Hit);
        }

        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public async Task SyntaxReuseSession_DiagnosticCaptureUpdateRefreshReuseSyntaxAndMatchColdFullCompile()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-diagnostic-entries");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/shared.ts", "export const shared: number = 1;\n");
        workspace.Write("src/extra.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { shared } from \"./shared\";\nimport { value } from \"./extra\";\nexport const total: number = shared + value;\n");

        using var session = new SyntaxReuseSession();
        var captured0 = await session.CreateForDiagnosticsAsync(workspace.Root).WaitAsync(TimeSpan.FromSeconds(30));
        using var snapshot0 = captured0.Snapshot;
        var stats0 = session.Cache.Stats;
        Assert.Equal(3, stats0.Misses);
        Assert.Equal(3, stats0.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
        Assert.DoesNotContain(captured0.Result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var initialMain = FindFile(captured0.Result, "main.ts");
        var initialShared = FindFile(captured0.Result, "shared.ts");
        var initialExtra = FindFile(captured0.Result, "extra.ts");

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/extra.ts", "export const value: string = \"bad\";\n");
        var captured1 = session.UpdateForDiagnostics(snapshot0, overlay);
        using var snapshot1 = captured1.Snapshot;
        var updatedMain = FindFile(captured1.Result, "main.ts");
        var updatedShared = FindFile(captured1.Result, "shared.ts");
        var updatedExtra = FindFile(captured1.Result, "extra.ts");
        Assert.Same(initialMain.Syntax, updatedMain.Syntax);
        Assert.Same(initialShared.Syntax, updatedShared.Syntax);
        Assert.NotSame(initialExtra.Syntax, updatedExtra.Syntax);
        Assert.Contains(
            captured1.Result.Diagnostics,
            static diagnostic => diagnostic.Code == 2322 && diagnostic.FilePath.EndsWith("main.ts", StringComparison.Ordinal));

        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        AssertDiagnosticParity(
            await cold1.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30)),
            captured1.Result,
            "diagnostics-only overlay update");
        var stats1 = session.Cache.Stats;
        Assert.Equal(3, stats1.EntryCount);
        Assert.Equal(stats0.Misses + 1, stats1.Misses);
        Assert.True(stats1.Hits >= stats0.Hits + 2, $"Expected unchanged syntax hits after update; stats={stats1}.");
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        workspace.Write("src/shared.ts", "export const shared: number = 2;\n");
        var captured2 = await session.RefreshForDiagnosticsAsync(snapshot1).WaitAsync(TimeSpan.FromSeconds(30));
        using var snapshot2 = captured2.Snapshot;
        Assert.Same(initialMain.Syntax, FindFile(captured2.Result, "main.ts").Syntax);
        Assert.NotSame(updatedShared.Syntax, FindFile(captured2.Result, "shared.ts").Syntax);
        Assert.NotSame(updatedExtra.Syntax, FindFile(captured2.Result, "extra.ts").Syntax);
        Assert.DoesNotContain(captured2.Result.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        using var cold2 = ProjectSnapshot.Create(workspace.Root);
        AssertDiagnosticParity(
            await cold2.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30)),
            captured2.Result,
            "diagnostics-only disk refresh");
        var stats2 = session.Cache.Stats;
        Assert.Equal(3, stats2.EntryCount);
        Assert.Equal(stats1.Misses + 2, stats2.Misses);
        Assert.True(stats2.Hits >= stats1.Hits + 1, $"Expected unchanged syntax hit after refresh; stats={stats2}.");

        var oldAgain = session.CompileSnapshot(snapshot0, emit: false);
        AssertDiagnosticParity(captured0.Result, oldAgain, "old diagnostics-only snapshot after refresh");
        Assert.DoesNotContain(oldAgain.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);

        session.Dispose();
        Assert.Equal(0, session.Cache.EntryCount);
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public void SyntaxReuseSession_DisposeReleasesCachedSyntaxReferences()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-dispose-gc");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");

        var reference = CaptureCachedSyntaxThenDispose(workspace.Root);
        for (var attempt = 0; attempt < 10 && reference.IsAlive; attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(reference.IsAlive, "Disposed syntax reuse session retained a cached syntax tree.");
        Assert.Null(CompilationFileSystem.CurrentSyntaxCache);
    }

    [Fact]
    public async Task SharedSyntax_TypeResolverRoutesToOwningProgram()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-resolver");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/dep.ts", "export type Alias = number;\n");
        workspace.Write(
            "src/shared.ts",
            "import { Alias } from \"./dep\";\nexport namespace Inner {\n  export const value: Alias = 1 as unknown as Alias;\n}\n");
        workspace.Write("src/main.ts", "import { Inner } from \"./shared\";\nexport const n: number = Inner.value;\n");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/dep.ts", "export type Alias = string;\n");
        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var expected0 = await cold0.CompileAsync(emit: false);
        var expected1 = await cold1.CompileAsync(emit: false);
        Assert.DoesNotContain(expected0.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains(expected1.Diagnostics, static diagnostic => diagnostic.Code == 2322);

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        var checkpointCount = 0;
        var ambient = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            checkpoint =>
            {
                if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint) &&
                    Interlocked.Exchange(ref checkpointCount, 1) == 0)
                {
                    entered.TrySetResult();
                    release.Wait(TimeSpan.FromSeconds(20));
                }
            });

        Task<CompilationResult> pausedCompile;
        try
        {
            pausedCompile = session.CompileAsync(snapshot0, emit: false);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch
        {
            release.Set();
            throw;
        }
        finally
        {
            ambient.Dispose();
        }

        CompilationResult result0;
        CompilationResult result1;
        try
        {
            result1 = await session.CompileAsync(snapshot1, emit: false);
            release.Set();
            result0 = await pausedCompile;
        }
        finally
        {
            release.Set();
        }

        Assert.Same(FindFile(result0, "shared.ts").Syntax, FindFile(result1, "shared.ts").Syntax);
        AssertDiagnosticParity(expected0, result0, "paused program 0");
        AssertDiagnosticParity(expected1, result1, "overlap program 1");
    }

    [Fact]
    public async Task SharedSyntax_DeclaringClassLookupStaysWithinOwningProgram()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-declaring-class");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write(
            "src/classes.ts",
            """
            export class Base {
              protected value = 1;
            }
            export class Mid extends Base {}
            export class Leaf extends Mid {
              read(): number {
                return this.value;
              }
            }
            """);
        workspace.Write("src/other.ts", "export const tag = 1;\n");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/other.ts", "export const tag = 2;\n");
        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var expected0 = await cold0.CompileAsync(emit: false);
        var expected1 = await cold1.CompileAsync(emit: false);
        Assert.DoesNotContain(expected0.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(expected1.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        var checkpointCount = 0;
        var ambient = CompilationFileSystem.Use(
            PhysicalFileSystem.Instance,
            CancellationToken.None,
            checkpoint =>
            {
                if (CompilationCheckpointKinds.IsSemanticCheckEntry(checkpoint) &&
                    Interlocked.Exchange(ref checkpointCount, 1) == 0)
                {
                    entered.TrySetResult();
                    release.Wait(TimeSpan.FromSeconds(20));
                }
            });

        Task<CompilationResult> pausedCompile;
        try
        {
            pausedCompile = session.CompileAsync(snapshot0, emit: false);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch
        {
            release.Set();
            throw;
        }
        finally
        {
            ambient.Dispose();
        }

        CompilationResult result0;
        CompilationResult result1;
        try
        {
            result1 = await session.CompileAsync(snapshot1, emit: false);
            release.Set();
            result0 = await pausedCompile;
        }
        finally
        {
            release.Set();
        }

        Assert.Same(FindFile(result0, "classes.ts").Syntax, FindFile(result1, "classes.ts").Syntax);
        AssertDiagnosticParity(expected0, result0, "paused class program 0");
        AssertDiagnosticParity(expected1, result1, "overlap class program 1");
    }

    [Fact]
    public async Task SharedSyntax_InheritanceChainRemainsStableWhenPriorResultIsRetained()
    {
        using var workspace = new TempWorkspace("d2-reuse-verifier-inheritance");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write(
            "src/classes.ts",
            """
            export class Base {
              protected value = 1;
            }
            export class Mid extends Base {}
            export class Leaf extends Mid {
              read(): number {
                return this.value;
              }
            }
            """);
        workspace.Write("src/other.ts", "export const tag = 1;\n");

        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/other.ts", "export const tag = 2;\n");
        using var cold0 = ProjectSnapshot.Create(workspace.Root);
        using var cold1 = ProjectSnapshot.Create(workspace.Root, overlay);
        var expected0 = await cold0.CompileAsync(emit: false);
        var expected1 = await cold1.CompileAsync(emit: false);

        using var session = new SyntaxReuseSession();
        using var snapshot0 = session.CreateSnapshot(workspace.Root);
        var result0 = await session.CompileAsync(snapshot0, emit: false);
        AssertDiagnosticParity(expected0, result0, "retained program 0");

        using var snapshot1 = session.UpdateSnapshot(snapshot0, overlay);
        var result1 = await session.CompileAsync(snapshot1, emit: false);
        Assert.Same(FindFile(result0, "classes.ts").Syntax, FindFile(result1, "classes.ts").Syntax);
        AssertDiagnosticParity(expected1, result1, "program 1 after retained program 0");

        // Keep the first program's semantic model strongly reachable until the second program
        // has been checked so weak-keyed static symbol tables cannot be dismissed as GC noise.
        GC.KeepAlive(result0);
    }

    private static ParsedModule ParseWithCache(
        SourceSyntaxCache cache,
        IFileSystem fileSystem,
        string path,
        bool isJson = false,
        bool experimentalDecorators = false)
    {
        using var fileScope = CompilationFileSystem.Use(fileSystem);
        using var cacheScope = CompilationFileSystem.UseSyntaxCache(cache);
        var diagnostics = new DiagnosticBag();
        var hit = cache.TryParseModule(
            path,
            isJson,
            experimentalDecorators,
            diagnostics,
            out var source,
            out var syntax);
        return new ParsedModule(hit, source, syntax, diagnostics.Diagnostics.ToArray());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureCachedSyntaxThenDispose(string projectRoot)
    {
        var session = new SyntaxReuseSession();
        var compilation = session.CreateForDiagnostics(projectRoot);
        var syntax = FindFile(compilation.Result, "main.ts").Syntax;
        var reference = new WeakReference(syntax);
        compilation.Snapshot.Dispose();
        session.Dispose();
        return reference;
    }

    private static byte[] Prepend(byte[] body, byte[] prefix)
    {
        var result = new byte[prefix.Length + body.Length];
        prefix.CopyTo(result, 0);
        body.CopyTo(result, prefix.Length);
        return result;
    }

    private static byte[] EncodeUtf16WithBom(string text, bool littleEndian)
    {
        var encoding = new UnicodeEncoding(
            bigEndian: !littleEndian,
            byteOrderMark: false,
            throwOnInvalidBytes: false);
        var body = encoding.GetBytes(text);
        return littleEndian ? Prepend(body, [0xFF, 0xFE]) : Prepend(body, [0xFE, 0xFF]);
    }

    private static FileCompilation FindFile(CompilationResult result, string fileName) =>
        Assert.Single(result.Files, file => file.Source.FilePath.EndsWith(fileName, StringComparison.Ordinal));

    private static string DiagnosticSignature(CompilationResult result) =>
        string.Join(
            "\n",
            result.Diagnostics
                .Select(static diagnostic =>
                    $"{diagnostic.FilePath}|{diagnostic.Span.Start}|{diagnostic.Span.Length}|{diagnostic.Severity}|{diagnostic.Code}|{diagnostic.Message}")
                .Order(StringComparer.Ordinal));

    private static void AssertDiagnosticParity(
        CompilationResult expected,
        CompilationResult actual,
        string context)
    {
        var expectedSignature = DiagnosticSignature(expected);
        var actualSignature = DiagnosticSignature(actual);
        Assert.True(
            string.Equals(expectedSignature, actualSignature, StringComparison.Ordinal),
            $"{context} diverged from the cold compile.\nCold:\n{expectedSignature}\nWarm:\n{actualSignature}");
    }

    private readonly record struct ParsedModule(
        bool Hit,
        SourceText Source,
        SourceFileSyntax Syntax,
        Diagnostic[] Diagnostics);

    private sealed class MemoryFileSystem(bool returnSharedArrays = false) : IFileSystem
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public bool FileExists(string path) => _files.ContainsKey(path);

        public bool DirectoryExists(string directory) => false;

        public byte[] ReadAllBytes(string path) =>
            _files.TryGetValue(path, out var bytes)
                ? returnSharedArrays ? bytes : bytes.ToArray()
                : throw new FileNotFoundException($"The file does not exist: '{path}'.", path);

        public IEnumerable<string> EnumerateFiles(string directory) => [];

        public IEnumerable<string> EnumerateDirectories(string directory) => [];

        public void SetFile(string path, byte[] bytes) => _files[path] = bytes.ToArray();

        public void SetOwnedBuffer(string path, byte[] buffer) => _files[path] = buffer;

        public void Remove(string path) => _files.Remove(path);
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-d2-reuse-verifier",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
