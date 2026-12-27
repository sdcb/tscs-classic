using System.Text;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectLoaderFilteredPathCasingTests
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    [Fact]
    public void PhysicalFileSystem_FindFileAndFindDirectory_MatchMixedCaseAndExactNames()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TemporaryWorkspace("physical-mixed-case");
        var root = workspace.Root;
        workspace.CreateDirectory("Src");
        workspace.CreateDirectory("SrcExtra");
        workspace.CreateDirectory("Src-2");
        workspace.CreateDirectory("src[1]");
        workspace.CreateDirectory("TargetDir");
        for (var index = 0; index < 128; index++)
        {
            workspace.CreateDirectory($"Sibling-{index:D3}");
        }

        workspace.Write("Src/Main.ts", "export const main = 1;\n");
        workspace.Write("Module.ts", "export const moduleValue = 1;\n");
        workspace.Write("Module.tsx", "export const moduleValue = 2;\n");
        workspace.Write("Module.ts.bak", "export const moduleValue = 3;\n");
        workspace.Write("ReadMe.Md", "readme\n");
        workspace.Write("TargetFile.Ts", "export const target = 1;\n");
        workspace.Write("OnlyTsx.tsx", "export const onlyTsx = 1;\n");
        for (var index = 0; index < 128; index++)
        {
            workspace.Write($"SiblingFile-{index:D3}.txt", "sibling\n");
        }

        var physical = PhysicalFileSystem.Instance;
        Assert.Equal(Path.Combine(root, "Src"), physical.FindDirectory(root, "sRc"));
        Assert.Equal(Path.Combine(root, "src[1]"), physical.FindDirectory(root, "SRC[1]"));
        Assert.Equal(Path.Combine(root, "TargetDir"), physical.FindDirectory(root, "targetdir"));
        Assert.Equal(Path.Combine(root, "Module.ts"), physical.FindFile(root, "MODULE.TS"));
        Assert.Equal(Path.Combine(root, "ReadMe.Md"), physical.FindFile(root, "readme.md"));
        Assert.Equal(Path.Combine(root, "TargetFile.Ts"), physical.FindFile(root, "TARGETFILE.TS"));
        Assert.Null(physical.FindFile(root, "OnlyTsx.ts"));
        Assert.Null(physical.FindDirectory(root, "missing"));
        Assert.Null(physical.FindFile(root, "missing.ts"));
        Assert.Null(physical.FindDirectory(root, "ReadMe.Md"));
        Assert.Null(physical.FindFile(root, "Src"));
    }

    [Fact]
    public void DefaultInterfaceFindMethods_FilterCaseInsensitivelyAndStopAtFirstMatch()
    {
        var root = Path.Combine(Path.GetTempPath(), "tscs-lane1-default-interface");
        var directories = new List<string>();
        for (var index = 0; index < 200; index++)
        {
            directories.Add(Path.Combine(root, $"SiblingDir-{index:D3}"));
        }

        directories.Insert(37, Path.Combine(root, "MixedCaseDir"));
        directories.Add(Path.Combine(root, "BracketDir[1]"));
        var files = new List<string>();
        for (var index = 0; index < 200; index++)
        {
            files.Add(Path.Combine(root, $"sibling-{index:D3}.ts"));
        }

        files.Insert(51, Path.Combine(root, "MixedCaseFile.TS"));
        files.Add(Path.Combine(root, "BracketFile[1].TS"));

        var counting = new CountingFileSystem(directories, files);
        IFileSystem fileSystem = counting;

        Assert.Equal(Path.Combine(root, "MixedCaseDir"), fileSystem.FindDirectory(root, "mixedcasedir"));
        Assert.Equal(38, counting.DirectoriesYielded);
        Assert.Equal(1, counting.DirectoryEnumerations);

        Assert.Equal(Path.Combine(root, "MixedCaseFile.TS"), fileSystem.FindFile(root, "MIXEDCASEFILE.ts"));
        Assert.Equal(52, counting.FilesYielded);
        Assert.Equal(1, counting.FileEnumerations);

        Assert.Equal(Path.Combine(root, "BracketDir[1]"), fileSystem.FindDirectory(root, "bracketdir[1]"));
        Assert.Equal(Path.Combine(root, "BracketFile[1].TS"), fileSystem.FindFile(root, "BRACKETFILE[1].ts"));
        var beforeDirectoryKindMismatch = counting.FilesYielded;
        Assert.Null(fileSystem.FindFile(root, "MIXEDCASEDIR"));
        Assert.Equal(files.Count, counting.FilesYielded - beforeDirectoryKindMismatch);
        var beforeAbsent = counting.FilesYielded;
        Assert.Null(fileSystem.FindFile(root, "absent.ts"));
        Assert.Equal(files.Count, counting.FilesYielded - beforeAbsent);
    }

    [Fact]
    public void ProjectLoader_NormalizesMixedCaseLiteralFilesAndIncludeRootsToDiskSpelling()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TemporaryWorkspace("loader-mixed-case");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["SRC/FEATUREDIR/ENTRY.TS"],
              "include": ["LIBDIR[1]/GLOBDIR/**/*.ts"]
            }
            """);
        workspace.Write("Src/FeatureDir/Entry.ts", "export const entry: number = 1;\n");
        workspace.Write("Src/FeatureDir/Entry.ts.bak", "not a source file\n");
        workspace.Write("LibDir[1]/GlobDir/First.ts", "export const first: number = 1;\n");
        workspace.Write("LibDir[1]/GlobDir/Deep/Second.ts", "export const second: number = 2;\n");
        workspace.Write("LibDir[1]/GlobDir/Deep/Ignored.TXT", "ignored\n");

        var expected = new[]
        {
            workspace.PathOf("LibDir[1]/GlobDir/Deep/Second.ts"),
            workspace.PathOf("LibDir[1]/GlobDir/First.ts"),
            workspace.PathOf("Src/FeatureDir/Entry.ts"),
        }.OrderBy(static path => path, StringComparer.Ordinal).ToArray();

        var project = ProjectLoader.Load(workspace.Root);
        Assert.Equal(expected, project.SourceFiles.ToArray());
        Assert.False(Compiler.CompileProject(project, emit: false).HasErrors);

        var caseVariant = ProjectLoader.Load(workspace.Root.ToUpperInvariant());
        Assert.Equal(expected, caseVariant.SourceFiles.ToArray());
        Assert.False(Compiler.CompileProject(caseVariant, emit: false).HasErrors);
    }

    [Fact]
    public async Task PathCasingProbe_IsNotObservedAndReplaysFromSnapshotWithoutPhysicalFallback()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TemporaryWorkspace("probe-replay");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": ["SRC/SUBDIR/ENTRY.TS"]
            }
            """);
        workspace.Write("Src/SubDir/Entry.ts", """
            import { dep } from "./Dep";
            export const entry: number = dep;
            """);
        workspace.Write("Src/SubDir/Dep.ts", "export const dep: number = 1;\n");

        var root = workspace.Root;
        var entryPath = workspace.PathOf("Src/SubDir/Entry.ts");
        var probeRoot = Path.Combine(root, "SRC");
        var probeSubDir = Path.Combine(root, "SRC", "SUBDIR");
        var diskRoot = workspace.PathOf("Src");
        var diskSubDir = workspace.PathOf("Src/SubDir");

        using var snapshot = ProjectSnapshot.Create(root);
        Assert.Equal(entryPath, Assert.Single(snapshot.Project.SourceFiles));
        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);

        // Ancestor listings performed only while recovering disk casing stay out of D1 observation.
        Assert.DoesNotContain(
            snapshot.Observation.Queries,
            query => query.Kind == SnapshotQueryKind.DirectoryExists && PathComparer.Equals(query.Path, probeRoot));
        Assert.DoesNotContain(
            snapshot.Observation.Queries,
            query => (query.Kind == SnapshotQueryKind.EnumerateDirectories || query.Kind == SnapshotQueryKind.EnumerateFiles) &&
                (PathComparer.Equals(query.Path, root) ||
                 PathComparer.Equals(query.Path, probeRoot) ||
                 PathComparer.Equals(query.Path, probeSubDir) ||
                 PathComparer.Equals(query.Path, diskRoot) ||
                 PathComparer.Equals(query.Path, diskSubDir)));
        Assert.Contains(
            snapshot.Observation.Queries,
            query => query.Kind == SnapshotQueryKind.ReadAllBytes && PathComparer.Equals(query.Path, workspace.PathOf("tsconfig.json")));

        // Removing the physical tree proves the recorded casing probes replay from the snapshot base.
        Directory.Delete(root, recursive: true);
        Assert.False(Directory.Exists(root));

        CompilerProject replayed;
        using (CompilationFileSystem.Use(snapshot.FileSystem))
        {
            replayed = ProjectLoader.Load(root);
        }

        Assert.Equal(entryPath, Assert.Single(replayed.SourceFiles));
        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.False(snapshot.CompileSnapshot(emit: false).HasErrors);
        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
    }

    [Fact]
    public async Task SnapshotAndOverlayMixedCasePaths_MatchOneShotLoaderAndReplay()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new TemporaryWorkspace("snapshot-overlay-parity");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true
              },
              "files": [
                "SRC/FEATUREDIR/ENTRY.TS",
                "SRC/FEATUREDIR/DEP.TS",
                "SRC/FEATUREDIR/OVERLAYDIR/EXTRA.TS"
              ]
            }
            """);
        workspace.Write("Src/FeatureDir/Entry.ts", """
            import { dep } from "./Dep";
            import { extra } from "./OverlayDir/Extra";
            export const entry: number = dep + extra;
            """);
        workspace.Write("Src/FeatureDir/Dep.ts", "export const dep: number = 1;\n");

        var overlay = FileOverlay.Create(workspace.Root)
            .WithFile("Src/FeatureDir/OverlayDir/Extra.ts", "export const extra: number = 2;\n");
        var modifiedOverlay = overlay.WithFile(
            "Src/FeatureDir/OverlayDir/Extra.ts",
            "export const extra: string = \"two\";\n");

        var expectedSources = new[]
        {
            workspace.PathOf("Src/FeatureDir/Dep.ts"),
            workspace.PathOf("Src/FeatureDir/Entry.ts"),
            workspace.PathOf("Src/FeatureDir/OverlayDir/Extra.ts"),
        }.OrderBy(static path => path, StringComparer.Ordinal).ToArray();

        CompilerProject oneShotProject;
        CompilationResult oneShotResult;
        using (CompilationFileSystem.Use(new OverlayFileSystem(PhysicalFileSystem.Instance, overlay, workspace.Root)))
        {
            oneShotProject = ProjectLoader.Load(workspace.Root);
            oneShotResult = Compiler.CompileProject(oneShotProject, emit: false);
        }

        Assert.Equal(expectedSources, oneShotProject.SourceFiles.ToArray());
        Assert.False(oneShotResult.HasErrors);

        using var snapshot = ProjectSnapshot.Create(workspace.Root, overlay);
        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);
        Assert.Equal(oneShotProject.SourceFiles, snapshot.Project.SourceFiles);
        Assert.Equal(DiagnosticSignature(oneShotResult), DiagnosticSignature(snapshot.CompileSnapshot(emit: false)));
        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);

        Assert.Equal(workspace.PathOf("Src"), snapshot.FileSystem.FindDirectory(workspace.Root, "sRc"));
        Assert.Equal(
            workspace.PathOf("Src/FeatureDir/OverlayDir"),
            snapshot.FileSystem.FindDirectory(workspace.PathOf("Src/FeatureDir"), "overlaydir"));
        Assert.Equal(
            workspace.PathOf("Src/FeatureDir/OverlayDir/Extra.ts"),
            snapshot.FileSystem.FindFile(workspace.PathOf("Src/FeatureDir/OverlayDir"), "EXTRA.TS"));

        using (CompilationFileSystem.Use(snapshot.FileSystem))
        {
            var replayed = ProjectLoader.Load(workspace.Root);
            Assert.Equal(expectedSources, replayed.SourceFiles.ToArray());
        }

        Assert.Equal(0, snapshot.FileSystemDiagnostics.NotCapturedQueryCount);

        CompilerProject modifiedOneShotProject;
        CompilationResult modifiedOneShotResult;
        using (CompilationFileSystem.Use(new OverlayFileSystem(PhysicalFileSystem.Instance, modifiedOverlay, workspace.Root)))
        {
            modifiedOneShotProject = ProjectLoader.Load(workspace.Root);
            modifiedOneShotResult = Compiler.CompileProject(modifiedOneShotProject, emit: false);
        }

        using var modified = snapshot.Update(modifiedOverlay);
        Assert.Equal(modifiedOneShotProject.SourceFiles, modified.Project.SourceFiles);
        Assert.True(modifiedOneShotResult.HasErrors);
        Assert.Equal(DiagnosticSignature(modifiedOneShotResult), DiagnosticSignature(modified.CompileSnapshot(emit: false)));
        Assert.Equal(0, modified.FileSystemDiagnostics.NotCapturedQueryCount);

        using var refreshed = await snapshot.RefreshAsync(overlay);
        Assert.Equal(oneShotProject.SourceFiles, refreshed.Project.SourceFiles);
        Assert.Equal(DiagnosticSignature(oneShotResult), DiagnosticSignature(refreshed.CompileSnapshot(emit: false)));
        Assert.Equal(0, refreshed.FileSystemDiagnostics.NotCapturedQueryCount);
        var quietDiff = refreshed.ComputeDiff(snapshot);
        Assert.True(
            quietDiff.IsNoOp,
            string.Join("; ", quietDiff.Reasons.Select(static reason => $"{reason.Kind}:{reason.Path}:{reason.Detail}")));
    }

    [Fact]
    public void FindMethodsObserveNormallyButSkipObservationDuringPathCasingProbe()
    {
        using var workspace = new TemporaryWorkspace("observation-probe");
        workspace.CreateDirectory("ChildDir");
        workspace.Write("Target.ts", "export const target = 1;\n");
        var observation = new ObservationFileSystem(PhysicalFileSystem.Instance);
        using (CompilationFileSystem.Use(observation))
        {
            Assert.Equal(workspace.PathOf("ChildDir"), CompilationFileSystem.FindDirectory(workspace.Root, "CHILDDIR"));
            Assert.Equal(workspace.PathOf("Target.ts"), CompilationFileSystem.FindFile(workspace.Root, "TARGET.TS"));
            var observed = observation.GetQueries();
            Assert.Contains(
                observed,
                query => query.Kind == SnapshotQueryKind.EnumerateDirectories && PathComparer.Equals(query.Path, workspace.Root));
            Assert.Contains(
                observed,
                query => query.Kind == SnapshotQueryKind.EnumerateFiles && PathComparer.Equals(query.Path, workspace.Root));

            var before = observation.GetQueries().Count;
            using (CompilationFileSystem.BeginPathCasingProbe())
            {
                Assert.Equal(workspace.PathOf("ChildDir"), CompilationFileSystem.FindDirectory(workspace.Root, "childdir"));
                Assert.Equal(workspace.PathOf("Target.ts"), CompilationFileSystem.FindFile(workspace.Root, "target.ts"));
            }

            Assert.Equal(before, observation.GetQueries().Count);
        }
    }

    [Fact]
    public void FindMethodsHonorPreCanceledCompilationFileSystemScope()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using (CompilationFileSystem.Use(new CountingFileSystem([], []), cancellation.Token))
        {
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.FindDirectory("any", "name"));
            Assert.Throws<OperationCanceledException>(() => CompilationFileSystem.FindFile("any", "name"));
        }
    }

    private static (string FilePath, int Start, int Length, DiagnosticSeverity Severity, int Code, string Message)[] DiagnosticSignature(
        CompilationResult result) =>
        result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(static diagnostic => (
                diagnostic.FilePath,
                diagnostic.Span.Start,
                diagnostic.Span.Length,
                diagnostic.Severity,
                diagnostic.Code,
                diagnostic.Message))
            .ToArray();

    private sealed class CountingFileSystem(IEnumerable<string> directories, IEnumerable<string> files) : IFileSystem
    {
        private readonly string[] _directories = directories.ToArray();
        private readonly string[] _files = files.ToArray();

        public int DirectoryEnumerations { get; private set; }

        public int FileEnumerations { get; private set; }

        public int DirectoriesYielded { get; private set; }

        public int FilesYielded { get; private set; }

        public bool FileExists(string path) => _files.Contains(path, PathComparer);

        public bool DirectoryExists(string path) => _directories.Contains(path, PathComparer);

        public byte[] ReadAllBytes(string path) => throw new NotSupportedException();

        public IEnumerable<string> EnumerateFiles(string directory)
        {
            FileEnumerations++;
            foreach (var file in _files)
            {
                FilesYielded++;
                yield return file;
            }
        }

        public IEnumerable<string> EnumerateDirectories(string directory)
        {
            DirectoryEnumerations++;
            foreach (var directoryPath in _directories)
            {
                DirectoriesYielded++;
                yield return directoryPath;
            }
        }
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-lane1-path-casing",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void CreateDirectory(string relativePath) =>
            Directory.CreateDirectory(PathOf(relativePath));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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
