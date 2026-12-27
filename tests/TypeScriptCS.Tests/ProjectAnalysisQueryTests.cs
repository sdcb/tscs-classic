using System.Reflection;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectAnalysisQueryTests
{
    [Fact]
    public async Task HoverUsesOneSnapshotAndReturnsTextForVariablesAndFunctions()
    {
        using var workspace = new TemporaryWorkspace("hover");
        workspace.Write("tsconfig.json", CreateConfig());
        workspace.Write("src/main.ts", """
            /*😀*/ const count: number = 41;
            function greet(name: string): string {
                return name;
            }
            const text = greet("tscs");
            const wrong: number = "bad";
            count;
            text;
            """);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var baselineDiagnostics = DescribeDiagnostics(snapshot.CompileSnapshot(emit: false).Diagnostics);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        var path = workspace.PathOf("src/main.ts");

        Assert.Equal(0, analysis.Generation);
        Assert.Equal(1, analysis.FileCount);
        Assert.Equal(1, snapshot.ActiveLeaseCount);
        Assert.Equal(baselineDiagnostics, DescribeDiagnostics(analysis.Diagnostics));
        Assert.True(analysis.GetDiagnostics().IndexedHoverCount > 0);

        using var lease = analysis.AcquireLease();
        Assert.Equal(1, analysis.GetDiagnostics().ActiveLeaseCount);

        var declaration = await lease.HoverAsync(new HoverRequest(path, Line: 0, Character: 14));
        Assert.NotNull(declaration);
        Assert.Equal(new HoverRange(0, 13, 0, 18), declaration.Range);
        Assert.Equal("count: number", declaration.PlainText);

        var variableUse = await lease.HoverAsync(new HoverRequest(path, Line: 6, Character: 2));
        Assert.NotNull(variableUse);
        Assert.Equal(new HoverRange(6, 0, 6, 5), variableUse.Range);
        Assert.Equal("count: number", variableUse.PlainText);

        var functionUse = await lease.HoverAsync(new HoverRequest(path, Line: 4, Character: 14));
        Assert.NotNull(functionUse);
        Assert.Equal(new HoverRange(4, 13, 4, 18), functionUse.Range);
        Assert.Equal("function greet: (name: string) => string", functionUse.PlainText);

        var parameterUse = await lease.HoverAsync(new HoverRequest(path, Line: 2, Character: 12));
        Assert.NotNull(parameterUse);
        Assert.Equal(new HoverRange(2, 11, 2, 15), parameterUse.Range);
        Assert.Equal("name: string", parameterUse.PlainText);

        var stringUse = await lease.HoverAsync(new HoverRequest(path, Line: 7, Character: 1));
        Assert.NotNull(stringUse);
        Assert.Equal("text: string", stringUse.PlainText);

        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 6, Character: 5)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(path, Line: 99, Character: 0)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(workspace.PathOf("src/other.ts"), 0, 0)));

        lease.Dispose();
        lease.Dispose();
        Assert.Equal(0, analysis.GetDiagnostics().ActiveLeaseCount);
        Assert.Equal(1, snapshot.ActiveLeaseCount);
    }

    [Fact]
    public async Task OldGenerationRequestLeaseSurvivesOwnerRetirementAndSnapshotDisposal()
    {
        using var workspace = new TemporaryWorkspace("generation");
        workspace.Write("tsconfig.json", CreateConfig());
        workspace.Write("src/main.ts", "const value: number = 1;\nvalue;\n");
        var updatedOverlay = FileOverlay.Create(workspace.Root)
            .WithFile("src/main.ts", "const value: string = \"new\";\nvalue;\n");

        using var originalSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var updatedSnapshot = originalSnapshot.Update(updatedOverlay);
        using var oldAnalysis = await ProjectAnalysis.CreateAsync(originalSnapshot);
        using var newAnalysis = await ProjectAnalysis.CreateAsync(updatedSnapshot);
        var oldLease = oldAnalysis.AcquireLease();
        var newLease = newAnalysis.AcquireLease();
        var request = new HoverRequest(workspace.PathOf("src/main.ts"), Line: 1, Character: 2);

        Assert.Equal(0, oldAnalysis.Generation);
        Assert.Equal(1, newAnalysis.Generation);

        originalSnapshot.Dispose();
        updatedSnapshot.Dispose();
        oldAnalysis.Dispose();
        newAnalysis.Dispose();

        Assert.True(oldAnalysis.IsDisposeRequested);
        Assert.False(oldAnalysis.IsDisposed);
        Assert.Equal(1, oldAnalysis.GetDiagnostics().ActiveLeaseCount);
        Assert.True(originalSnapshot.IsDisposeRequested);
        Assert.False(originalSnapshot.IsDisposed);
        Assert.Equal(1, originalSnapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => oldAnalysis.AcquireLease());

        var oldHover = await oldLease.HoverAsync(request);
        var newHover = await newLease.HoverAsync(request);
        Assert.Equal(new HoverRange(1, 0, 1, 5), oldHover!.Range);
        Assert.Equal("value: number", oldHover.PlainText);
        Assert.Equal(new HoverRange(1, 0, 1, 5), newHover!.Range);
        Assert.Equal("value: string", newHover.PlainText);
        Assert.False(originalSnapshot.IsDisposed);
        Assert.False(updatedSnapshot.IsDisposed);

        oldLease.Dispose();
        oldLease.Dispose();
        Assert.True(oldLease.IsDisposed);
        Assert.True(oldAnalysis.IsDisposed);
        Assert.True(originalSnapshot.IsDisposed);
        Assert.Equal(0, originalSnapshot.ActiveLeaseCount);
        Assert.Throws<ObjectDisposedException>(() => _ = oldLease.Analysis);
        Assert.Throws<ObjectDisposedException>(() => { _ = oldLease.HoverAsync(request); });

        Assert.Equal("value: string", (await newLease.HoverAsync(request))!.PlainText);
        Assert.False(updatedSnapshot.IsDisposed);
        newLease.Dispose();
        Assert.True(newAnalysis.IsDisposed);
        Assert.True(updatedSnapshot.IsDisposed);
        Assert.Equal(0, updatedSnapshot.ActiveLeaseCount);
    }

    [Fact]
    public async Task CancellationWaitsAtSerialGateAndDisposalReleasesAllLeases()
    {
        using var workspace = new TemporaryWorkspace("cancel");
        workspace.Write("tsconfig.json", CreateConfig());
        workspace.Write("src/main.ts", "const value: number = 1;\nvalue;\n");
        var request = new HoverRequest(workspace.PathOf("src/main.ts"), Line: 1, Character: 2);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ProjectAnalysis.CreateAsync(snapshot, preCancelled.Token));
        Assert.Equal(0, snapshot.ActiveLeaseCount);

        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        Assert.Equal(1, snapshot.ActiveLeaseCount);
        var firstLease = analysis.AcquireLease();
        var cancelledLease = analysis.AcquireLease();
        var gateField = typeof(ProjectAnalysis).GetField(
            "_queryGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(gateField);
        var gate = Assert.IsType<SemaphoreSlim>(gateField.GetValue(analysis));
        Assert.True(gate.Wait(TimeSpan.FromSeconds(5)));

        var gateHeld = true;
        try
        {
            var firstTask = firstLease.HoverAsync(request);
            Assert.False(firstTask.IsCompleted);
            Assert.Equal(1, snapshot.ActiveLeaseCount);

            using var cancellation = new CancellationTokenSource();
            var cancelledTask = cancelledLease.HoverAsync(request, cancellation.Token);
            Assert.False(cancelledTask.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledTask);

            Assert.Equal(0, analysis.GetDiagnostics().CompletedQueryCount);
            Assert.Equal(0, analysis.GetDiagnostics().ActiveQueryCount);
            cancelledLease.Dispose();
            Assert.Equal(1, analysis.GetDiagnostics().ActiveLeaseCount);

            gate.Release();
            gateHeld = false;
            var firstResult = await firstTask;
            Assert.Equal("value: number", firstResult!.PlainText);
        }
        finally
        {
            if (gateHeld)
            {
                gate.Release();
            }
        }

        var parallelLease = analysis.AcquireLease();
        var queries = Enumerable.Range(0, 8)
            .Select(index => (index % 2 == 0 ? firstLease : parallelLease).HoverAsync(request))
            .ToArray();
        var results = await Task.WhenAll(queries);
        Assert.All(results, result => Assert.Equal("value: number", result!.PlainText));

        var diagnostics = analysis.GetDiagnostics();
        Assert.Equal(1, diagnostics.PeakConcurrentQueryCount);
        Assert.Equal(0, diagnostics.ActiveQueryCount);
        Assert.Equal(9, diagnostics.CompletedQueryCount);
        Assert.Equal(2, diagnostics.ActiveLeaseCount);

        firstLease.Dispose();
        parallelLease.Dispose();
        Assert.Equal(0, analysis.GetDiagnostics().ActiveLeaseCount);
        Assert.False(analysis.IsDisposed);
        Assert.Equal(1, snapshot.ActiveLeaseCount);

        analysis.Dispose();
        Assert.True(analysis.IsDisposed);
        Assert.Equal(0, snapshot.ActiveLeaseCount);
        Assert.False(snapshot.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => analysis.AcquireLease());
    }

    private static string CreateConfig() => """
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
          "files": ["src/main.ts"]
        }
        """;

    private static string[] DescribeDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics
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
                "typescriptcs-project-analysis",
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
