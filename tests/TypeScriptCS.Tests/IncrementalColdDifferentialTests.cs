using TypeScriptCS.Diagnostics;
using TypeScriptCS.Session;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class IncrementalColdDifferentialTests
{
    private const string Root = "virtual-incremental-differential";

    [Fact]
    public void Compare_IdenticalSnapshots_AreAcceptedWithStableFingerprints()
    {
        var snapshot = CreateBaseSnapshot();

        var report = IncrementalReuseAcceptance.Compare(snapshot, snapshot);

        Assert.True(report.Accepted);
        Assert.Empty(report.Differences);
        Assert.Equal(report.ColdFingerprint, report.CandidateFingerprint);
        Assert.Equal(report.ColdDiagnosticCount, report.CandidateDiagnosticCount);
        Assert.Equal(3, report.CandidateDiagnosticCount);
    }

    [Fact]
    public void Compare_RejectsEveryCheckVisibleDifference()
    {
        var cold = CreateBaseSnapshot();

        AssertRejected(
            cold,
            CloneWithProjectDiagnostics(
                cold,
                [
                    cold.ProjectDiagnostics[0] with { Message = "changed message" },
                    cold.ProjectDiagnostics[1],
                ]),
            IncrementalAcceptanceDifferenceKind.ProjectDiagnostics);
        AssertRejected(
            cold,
            CloneWithProjectDiagnostics(
                cold,
                [cold.ProjectDiagnostics[1], cold.ProjectDiagnostics[0]]),
            IncrementalAcceptanceDifferenceKind.ProjectDiagnostics);
        AssertRejected(
            cold,
            CloneWithProjectDiagnostics(
                cold,
                [.. cold.ProjectDiagnostics, new Diagnostic("extra.ts", new TextSpan(1, 2), DiagnosticSeverity.Warning, 9001, "extra")]),
            IncrementalAcceptanceDifferenceKind.ProjectDiagnostics);

        var firstFile = cold.Files[0];
        var changedFileDiagnostic = new IncrementalFileDiagnosticSnapshot(
            firstFile.FilePath,
            firstFile.IsDeclarationFile,
            firstFile.IsJsonFile,
            [firstFile.Diagnostics[0] with { Span = new TextSpan(5, 2) }]);
        AssertRejected(
            cold,
            CloneWithFiles(cold, [changedFileDiagnostic, cold.Files[1]]),
            IncrementalAcceptanceDifferenceKind.FileDiagnostics);
        var changedFileCode = new IncrementalFileDiagnosticSnapshot(
            firstFile.FilePath,
            firstFile.IsDeclarationFile,
            firstFile.IsJsonFile,
            [firstFile.Diagnostics[0] with { Code = 2323 }]);
        AssertRejected(
            cold,
            CloneWithFiles(cold, [changedFileCode, cold.Files[1]]),
            IncrementalAcceptanceDifferenceKind.FileDiagnostics);
        AssertRejected(
            cold,
            CloneWithFiles(
                cold,
                [
                    new IncrementalFileDiagnosticSnapshot(
                        firstFile.FilePath,
                        !firstFile.IsDeclarationFile,
                        firstFile.IsJsonFile,
                        firstFile.Diagnostics),
                    cold.Files[1],
                ]),
            IncrementalAcceptanceDifferenceKind.FileKind);
        AssertRejected(
            cold,
            CloneWithFiles(cold, [cold.Files[1], firstFile]),
            IncrementalAcceptanceDifferenceKind.FileOrder);
        AssertRejected(
            cold,
            CloneWithFiles(cold, [firstFile]),
            IncrementalAcceptanceDifferenceKind.FileSet);

        AssertRejected(
            cold,
            CloneWith(
                cold,
                loadedLibraryFiles: ["lib.other.d.ts"]),
            IncrementalAcceptanceDifferenceKind.LoadedLibraries);
        AssertRejected(
            cold,
            CloneWith(cold, emitSkipped: !cold.EmitSkipped),
            IncrementalAcceptanceDifferenceKind.EmitSkipped);
        AssertRejected(
            cold,
            CloneWith(cold, emittedFiles: ["out/changed.js"]),
            IncrementalAcceptanceDifferenceKind.EmittedFiles);
        AssertRejected(
            cold,
            CloneWith(cold, hasErrors: !cold.HasErrors),
            IncrementalAcceptanceDifferenceKind.HasErrors);
        AssertRejected(
            cold,
            CloneWith(cold, exitCode: cold.ExitCode + 1),
            IncrementalAcceptanceDifferenceKind.ExitCode);
    }

    [Fact]
    public async Task FromCompilation_DetachesMutableDiagnosticBags()
    {
        using var workspace = new TempWorkspace("detach");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var result = await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var captured = IncrementalDiagnosticSnapshot.FromCompilation(result);
        var file = Assert.Single(result.Files);
        var before = captured.Files[0].Diagnostics.Count;

        file.Diagnostics.Report(
            file.Source,
            new TextSpan(0, 0),
            DiagnosticSeverity.Warning,
            9999,
            "mutated after capture");

        Assert.Equal(before, captured.Files[0].Diagnostics.Count);
        Assert.DoesNotContain(captured.Files[0].Diagnostics, static diagnostic => diagnostic.Code == 9999);
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<Diagnostic>>(captured.Files[0].Diagnostics).Clear());
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IList<IncrementalFileDiagnosticSnapshot>>(captured.Files).Clear());
    }

    [Fact]
    public async Task Compare_RealColdCompiles_AreAccepted()
    {
        using var workspace = new TempWorkspace("real-compare");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/value.ts", "export const value: number = 1;\n");
        workspace.Write(
            "src/main.ts",
            "import { value } from \"./value\";\nexport const text: string = value;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var cold0 = await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var cold1 = await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));

        var report = IncrementalReuseAcceptance.Compare(cold0, cold1);

        Assert.True(report.Accepted);
        Assert.Empty(report.Differences);
        Assert.Contains(cold0.Diagnostics, static diagnostic => diagnostic.Code == 2322);
        Assert.Equal(report.ColdFingerprint, report.CandidateFingerprint);
    }

    [Fact]
    public async Task EvaluateAsync_UsesColdCompilationDifferentialInterface()
    {
        using var workspace = new TempWorkspace("interface");
        workspace.Write("tsconfig.json", ConfigNoEmit);
        workspace.Write("src/main.ts", "export const value: number = 1;\n");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        var candidate = await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30));
        var cold = IncrementalDiagnosticSnapshot.FromCompilation(
            await snapshot.CompileAsync(emit: false).WaitAsync(TimeSpan.FromSeconds(30)));
        var provider = new RecordingColdDifferential(cold);

        var accepted = await IncrementalReuseAcceptance.EvaluateAsync(candidate, snapshot, provider);
        var rejected = await IncrementalReuseAcceptance.EvaluateAsync(
            candidate,
            snapshot,
            new RecordingColdDifferential(CloneWith(cold, exitCode: cold.ExitCode + 1)));

        Assert.True(accepted.Accepted);
        Assert.Equal(1, provider.CallCount);
        Assert.False(rejected.Accepted);
        Assert.True(rejected.HasDifference(IncrementalAcceptanceDifferenceKind.ExitCode));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => IncrementalReuseAcceptance.EvaluateAsync(
                candidate,
                snapshot,
                provider,
                cancellation.Token));
        Assert.Equal(1, provider.CallCount);
    }

    private static void AssertRejected(
        IncrementalDiagnosticSnapshot cold,
        IncrementalDiagnosticSnapshot candidate,
        IncrementalAcceptanceDifferenceKind expectedKind)
    {
        var report = IncrementalReuseAcceptance.Compare(candidate, cold);
        Assert.False(report.Accepted);
        Assert.True(
            report.HasDifference(expectedKind),
            "Expected " + expectedKind + "; actual=" +
            string.Join(",", report.Differences.Select(static difference => difference.Kind)));
        Assert.NotEqual(report.ColdFingerprint, report.CandidateFingerprint);
    }

    private static IncrementalDiagnosticSnapshot CreateBaseSnapshot()
    {
        var project0 = new Diagnostic(
            Path.Combine(Root, "tsconfig.json"),
            new TextSpan(1, 2),
            DiagnosticSeverity.Error,
            1005,
            "project diagnostic");
        var project1 = new Diagnostic(
            Path.Combine(Root, "tsconfig.json"),
            new TextSpan(4, 5),
            DiagnosticSeverity.Warning,
            18003,
            "warning diagnostic");
        var file0 = new IncrementalFileDiagnosticSnapshot(
            Path.Combine(Root, "src", "a.ts"),
            isDeclarationFile: false,
            isJsonFile: false,
            [new Diagnostic(Path.Combine(Root, "src", "a.ts"), new TextSpan(3, 4), DiagnosticSeverity.Error, 2322, "bad assignment")]);
        var file1 = new IncrementalFileDiagnosticSnapshot(
            Path.Combine(Root, "src", "b.d.ts"),
            isDeclarationFile: true,
            isJsonFile: false,
            []);
        return IncrementalDiagnosticSnapshot.Create(
            hasErrors: true,
            exitCode: 2,
            [project0, project1],
            [file0, file1],
            [Path.Combine(Root, "lib.d.ts")],
            emitSkipped: false,
            [Path.Combine(Root, "out", "a.js")]);
    }

    private static IncrementalDiagnosticSnapshot CloneWithProjectDiagnostics(
        IncrementalDiagnosticSnapshot source,
        IEnumerable<Diagnostic> projectDiagnostics) =>
        IncrementalDiagnosticSnapshot.Create(
            source.HasErrors,
            source.ExitCode,
            projectDiagnostics,
            source.Files,
            source.LoadedLibraryFiles,
            source.EmitSkipped,
            source.EmittedFiles);

    private static IncrementalDiagnosticSnapshot CloneWithFiles(
        IncrementalDiagnosticSnapshot source,
        IEnumerable<IncrementalFileDiagnosticSnapshot> files) =>
        CloneWith(source, files: files);

    private static IncrementalDiagnosticSnapshot CloneWith(
        IncrementalDiagnosticSnapshot source,
        bool? hasErrors = null,
        int? exitCode = null,
        IEnumerable<Diagnostic>? projectDiagnostics = null,
        IEnumerable<IncrementalFileDiagnosticSnapshot>? files = null,
        IEnumerable<string>? loadedLibraryFiles = null,
        bool? emitSkipped = null,
        IEnumerable<string>? emittedFiles = null) =>
        IncrementalDiagnosticSnapshot.Create(
            hasErrors ?? source.HasErrors,
            exitCode ?? source.ExitCode,
            projectDiagnostics ?? source.ProjectDiagnostics,
            files ?? source.Files,
            loadedLibraryFiles ?? source.LoadedLibraryFiles,
            emitSkipped ?? source.EmitSkipped,
            emittedFiles ?? source.EmittedFiles);

    private const string ConfigNoEmit = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"commonjs","types":[]},"include":["src/**/*.ts"]}
        """;

    private sealed class RecordingColdDifferential(IncrementalDiagnosticSnapshot result)
        : IColdCompilationDifferential
    {
        internal int CallCount { get; private set; }

        public Task<IncrementalDiagnosticSnapshot> CaptureAsync(
            ProjectSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            return Task.FromResult(result);
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-incremental-cold-differential",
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
